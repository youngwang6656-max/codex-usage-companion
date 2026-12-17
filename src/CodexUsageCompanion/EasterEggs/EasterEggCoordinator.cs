using System.Diagnostics;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CodexUsageCompanion.EasterEggs;

/// <summary>UI-thread-only interaction owner. No polling or rendering subscription while idle.</summary>
internal sealed class EasterEggCoordinator : IDisposable
{
    private readonly UsageWindow _owner;
    private readonly FrameworkElement _dotTarget;
    private readonly FrameworkElement _dotVisual;
    private readonly FrameworkElement _capsuleTarget;
    private readonly FrameworkElement _capsuleVisual;
    private readonly LongPressGesture _press = new();
    private readonly ClickBurst _clicks = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _holdTimer;
    private EasterEggOverlay? _overlay;
    private SpringMotion? _spring;
    private CapsuleAnimation? _capsule;
    private CapsuleAnimation? _secondaryCapsule;
    private bool _synced;
    private bool _known;
    private bool _dragging;
    private bool _capsulePressed;
    private bool _rendering;
    private bool _applyingFrame;
    private bool _disposed;
    private double _fill;
    private double? _secondaryFill;
    private double _scale = 1;
    private double _lastFrame;
    private double _nextFrame;
    private double _started;
    private Vector2 _position;
    private Vector2 _velocity;
    private Vector2 _grabOffset;

    public EasterEggCoordinator(UsageWindow owner, FrameworkElement dotTarget,
        FrameworkElement dotVisual, FrameworkElement capsuleTarget, FrameworkElement capsuleVisual)
    {
        _owner = owner;
        _dotTarget = dotTarget;
        _dotVisual = dotVisual;
        _capsuleTarget = capsuleTarget;
        _capsuleVisual = capsuleVisual;
        _holdTimer = new DispatcherTimer(DispatcherPriority.Input, owner.Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(2),
        };
        _holdTimer.Tick += OnHeld;
        _dotTarget.MouseLeftButtonDown += OnDotDown;
        _dotTarget.MouseMove += OnDotMove;
        _dotTarget.MouseLeftButtonUp += OnDotUp;
        _dotTarget.LostMouseCapture += OnCaptureLost;
        _capsuleTarget.MouseLeftButtonDown += OnCapsuleDown;
        _capsuleTarget.MouseLeftButtonUp += OnCapsuleUp;
        _capsuleTarget.LostMouseCapture += OnCapsuleCaptureLost;
    }

    private bool Busy => _press.IsPending || _dragging || _spring is not null || _capsule is not null;
    private double Now => _clock.Elapsed.TotalSeconds;

    public void UpdateData(bool synced, bool known, double fill, double? secondaryFill = null)
    {
        _synced = synced;
        _known = known;
        _fill = Math.Clamp(fill, 0, 1);
        if (_secondaryFill.HasValue != secondaryFill.HasValue && _capsule is not null) Cancel();
        _secondaryFill = secondaryFill is double value ? Math.Clamp(value, 0, 1) : null;
        if ((!synced && (_press.IsPending || _dragging || _spring is not null))
            || (!known && _capsule is not null)) Cancel();
        if (!known) _clicks.Reset();
    }

    private void OnDotDown(object sender, MouseButtonEventArgs e)
    {
        if (_disposed || Busy || !_synced || !_owner.IsVisible || !SystemParameters.ClientAreaAnimation) return;
        _scale = VisualTreeHelper.GetDpi(_owner).DpiScaleX;
        Vector2 cursor = ToDips(EasterEggNative.Cursor());
        _grabOffset = cursor - ToDips(Center(_dotVisual));
        _press.Begin(Now, cursor);
        _clicks.Reset();
        if (!Mouse.Capture(_dotTarget)) { _press.Cancel(); return; }
        _holdTimer.Interval = TimeSpan.FromSeconds(2);
        _holdTimer.Start();
        e.Handled = true;
    }

    private void OnDotMove(object sender, MouseEventArgs e)
    {
        if (_press.IsPending)
        {
            bool ready = _press.Update(Now, ToDips(EasterEggNative.Cursor()));
            if (ready) BeginDrag();
            else if (!_press.IsPending) Cancel();
        }
        if (Busy) e.Handled = true;
    }

    private void OnHeld(object? sender, EventArgs e)
    {
        _holdTimer.Stop();
        // A queued timer can outlive a mouse-move activation. It must not cancel that drag.
        if (!_press.IsPending) return;
        if (!EasterEggNative.LeftButtonDown) { Cancel(); return; }
        if (_press.Update(Now, ToDips(EasterEggNative.Cursor()))) BeginDrag();
        else if (_press.IsPending)
        {
            // DispatcherTimer rounds its due time. An early tick is still a valid hold.
            _holdTimer.Interval = TimeSpan.FromMilliseconds(10);
            _holdTimer.Start();
        }
        else Cancel();
    }

    private void BeginDrag()
    {
        _holdTimer.Stop();
        _press.Cancel();
        _dragging = true;
        _position = ToDips(EasterEggNative.Cursor()) - _grabOffset;
        _velocity = Vector2.Zero;
        _dotVisual.Opacity = 0;
        StartRendering();
    }

    private void OnDotUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging) ReleaseDot();
        else if (_press.IsPending) Cancel();
        e.Handled = true;
    }

    private void OnCaptureLost(object sender, MouseEventArgs e)
    {
        if (_dragging) ReleaseDot();
        else if (_press.IsPending) Cancel();
    }

    private void ReleaseDot()
    {
        _dragging = false;
        _spring = new SpringMotion(_position, _velocity);
        if (Mouse.Captured == _dotTarget) Mouse.Capture(null);
    }

    private void OnCapsuleDown(object sender, MouseButtonEventArgs e)
    {
        if (_disposed || Busy || !_known || !SystemParameters.ClientAreaAnimation) return;
        _capsulePressed = Mouse.Capture(_capsuleTarget);
        e.Handled = true;
    }

    private void OnCapsuleUp(object sender, MouseButtonEventArgs e)
    {
        bool complete = _capsulePressed && new Rect(_capsuleTarget.RenderSize).Contains(e.GetPosition(_capsuleTarget));
        _capsulePressed = false;
        if (Mouse.Captured == _capsuleTarget) Mouse.Capture(null);
        if (!complete || Busy || !_known) return;
        if (_clicks.Click(Now))
        {
            _capsule = new CapsuleAnimation(_fill);
            _secondaryCapsule = _secondaryFill is double fill ? new CapsuleAnimation(fill) : null;
            _started = Now;
            _capsuleVisual.Opacity = 0;
            StartRendering();
        }
        e.Handled = true;
    }

    private void OnCapsuleCaptureLost(object sender, MouseEventArgs e) => _capsulePressed = false;

    private void StartRendering()
    {
        _lastFrame = Now;
        _nextFrame = _lastFrame;
        if (_rendering) return;
        _rendering = true;
        CompositionTarget.Rendering += OnRender;
        SafeRenderFrame(0);
    }

    private void OnRender(object? sender, EventArgs e)
    {
        double now = Now;
        if (now < _nextFrame) return;
        _nextFrame = Math.Max(_nextFrame + 1d / 60, now);
        double dt = now - _lastFrame;
        _lastFrame = now;
        SafeRenderFrame(dt);
    }

    private void SafeRenderFrame(double dt)
    {
        // Creating a WPF HWND can pump messages and re-enter CompositionTarget.Rendering.
        // Serialize frames before creating the overlay, otherwise ??= can create many windows.
        if (_applyingFrame || !_rendering) return;
        _applyingFrame = true;
        try { RenderFrame(dt); }
        catch (InvalidOperationException) { Cancel(); }
        catch (System.ComponentModel.Win32Exception) { Cancel(); }
        finally
        {
            _applyingFrame = false;
            if (!_rendering)
            {
                _overlay?.Close();
                _overlay = null;
            }
        }
    }

    private void RenderFrame(double dt)
    {
        if (!_owner.IsVisible || _disposed) { Cancel(); return; }
        if (_capsule is not null)
        {
            double elapsed = Now - _started;
            CapsuleFrame frame = _capsule.Sample(elapsed, _fill);
            if (frame.Completed) { Cancel(); return; }
            _overlay ??= new EasterEggOverlay(_owner.Handle);
            _overlay.DrawCapsule(Center(_capsuleVisual), VisualScale(_capsuleVisual), frame, elapsed,
                _secondaryCapsule?.Sample(elapsed, _secondaryFill.GetValueOrDefault()));
            return;
        }

        Vector2 anchor = ToDips(Center(_dotVisual));
        if (_dragging)
        {
            if (!EasterEggNative.LeftButtonDown) ReleaseDot();
            else
            {
                Vector2 next = ToDips(EasterEggNative.DraggedCenter(EasterEggNative.Cursor(), _grabOffset, _scale));
                if (dt > .001)
                    _velocity = Vector2.Lerp(_velocity,
                        SpringMotion.LimitVelocity((next - _position) / (float)dt), .55f);
                _position = next;
            }
        }

        if (_spring is not null)
        {
            _spring.Step(dt, anchor);
            _position = _spring.Position;
            if (_spring.IsSettled(anchor)) { Cancel(); return; }
        }

        _overlay ??= new EasterEggOverlay(_owner.Handle);
        _overlay.DrawSpring(anchor * (float)_scale, _position * (float)_scale, VisualScale(_dotVisual));
    }

    private Vector2 ToDips(Vector2 pixels) => pixels / (float)_scale;

    private static double VisualScale(FrameworkElement element)
    {
        double width = element.ActualWidth;
        Point left = element.PointToScreen(new Point());
        Point right = element.PointToScreen(new Point(width, 0));
        double physicalWidth = right.X - left.X;
        return width > 0 && physicalWidth > 0
            ? physicalWidth / width
            : VisualTreeHelper.GetDpi(element).DpiScaleX;
    }

    private static Vector2 Center(FrameworkElement element)
    {
        Point point = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        return new Vector2((float)point.X, (float)point.Y);
    }

    public void Cancel()
    {
        _holdTimer.Stop();
        _press.Cancel();
        _dragging = false;
        _capsulePressed = false;
        _spring = null;
        _capsule = null;
        _secondaryCapsule = null;
        _clicks.Reset();
        if (Mouse.Captured == _dotTarget || Mouse.Captured == _capsuleTarget) Mouse.Capture(null);
        if (_rendering) CompositionTarget.Rendering -= OnRender;
        _rendering = false;
        _overlay?.Close();
        _overlay = null;
        _dotVisual.Opacity = 1;
        _capsuleVisual.Opacity = 1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Cancel();
        _holdTimer.Tick -= OnHeld;
        _dotTarget.MouseLeftButtonDown -= OnDotDown;
        _dotTarget.MouseMove -= OnDotMove;
        _dotTarget.MouseLeftButtonUp -= OnDotUp;
        _dotTarget.LostMouseCapture -= OnCaptureLost;
        _capsuleTarget.MouseLeftButtonDown -= OnCapsuleDown;
        _capsuleTarget.MouseLeftButtonUp -= OnCapsuleUp;
        _capsuleTarget.LostMouseCapture -= OnCapsuleCaptureLost;
    }
}

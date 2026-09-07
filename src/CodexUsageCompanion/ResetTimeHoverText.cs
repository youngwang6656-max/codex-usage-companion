using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CodexUsageCompanion.Usage;

namespace CodexUsageCompanion;

public sealed class ResetTimeHoverText : UserControl, IDisposable
{
    public static readonly DependencyProperty TimeMixProperty =
        DependencyProperty.Register(
            nameof(TimeMix),
            typeof(double),
            typeof(ResetTimeHoverText),
            new FrameworkPropertyMetadata(0d, OnTimeMixChanged));

    private readonly ResetTimeHoverStateMachine _machine = new();
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private readonly DispatcherTimer _timer;
    private readonly TextBlock _dateLayer;
    private readonly TextBlock _timeLayer;
    private TimeSpan? _scheduledDeadline;
    private ResetTimeDisplayMode _renderTarget = ResetTimeDisplayMode.Date;
    private bool _hasResetTime;
    private bool _interactionEnabled;
    private bool _disposed;
    private int _animationVersion;

    public ResetTimeHoverText()
    {
        Focusable = false;
        IsTabStop = false;
        Background = Brushes.Transparent;
        HorizontalContentAlignment = HorizontalAlignment.Left;
        VerticalContentAlignment = VerticalAlignment.Center;

        _dateLayer = CreateTextLayer();
        _timeLayer = CreateTextLayer();
        _timeLayer.Opacity = 0;

        var layers = new Grid
        {
            Background = Brushes.Transparent,
        };
        layers.Children.Add(_dateLayer);
        layers.Children.Add(_timeLayer);
        Content = layers;

        _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        _timer.Tick += OnTimerTick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
        MouseEnter += OnMouseEnter;
        MouseLeave += OnMouseLeave;
    }

    public double TimeMix
    {
        get => (double)GetValue(TimeMixProperty);
        set => SetValue(TimeMixProperty, value);
    }

    public void ApplyDisplay(UsageDisplayModel display)
    {
        ArgumentNullException.ThrowIfNull(display);
        Dispatcher.VerifyAccess();
        if (_disposed)
        {
            return;
        }

        if (!string.Equals(_dateLayer.Text, display.WeeklyResetText, StringComparison.Ordinal))
        {
            _dateLayer.Text = display.WeeklyResetText;
        }

        if (!string.Equals(_timeLayer.Text, display.WeeklyResetTimeText, StringComparison.Ordinal))
        {
            _timeLayer.Text = display.WeeklyResetTimeText;
        }

        _hasResetTime = display.IsWeeklyResetKnown;
        Reconcile();
    }

    public void SetInteractionEnabled(bool enabled)
    {
        Dispatcher.VerifyAccess();
        if (_disposed || _interactionEnabled == enabled)
        {
            return;
        }

        _interactionEnabled = enabled;
        Reconcile();
    }

    public void Dispose()
    {
        Dispatcher.VerifyAccess();
        if (_disposed)
        {
            return;
        }

        SuspendPresentation();
        _disposed = true;
        _timer.Tick -= OnTimerTick;
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        IsVisibleChanged -= OnIsVisibleChanged;
        MouseEnter -= OnMouseEnter;
        MouseLeave -= OnMouseLeave;
    }

    private static TextBlock CreateTextLayer() =>
        new()
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
            IsHitTestVisible = false,
        };

    private static void OnTimeMixChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs eventArgs)
    {
        var control = (ResetTimeHoverText)dependencyObject;
        double mix = Math.Clamp((double)eventArgs.NewValue, 0, 1);
        control._dateLayer.Opacity = 1 - mix;
        control._timeLayer.Opacity = mix;
    }

    private void OnLoaded(object sender, RoutedEventArgs eventArgs) => Reconcile();

    private void OnUnloaded(object sender, RoutedEventArgs eventArgs) => SuspendPresentation();

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs eventArgs)
    {
        if (IsVisible)
        {
            Reconcile();
        }
        else
        {
            SuspendPresentation();
        }
    }

    private void OnMouseEnter(object sender, MouseEventArgs eventArgs) => Reconcile();

    private void OnMouseLeave(object sender, MouseEventArgs eventArgs) => Reconcile();

    private void Reconcile()
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.VerifyAccess();
        TimeSpan now = _elapsed.Elapsed;
        bool active = _interactionEnabled && IsLoaded && IsVisible;
        ResetTimeHoverDecision decision = _machine.UpdateContext(
            _hasResetTime,
            active,
            IsMouseOver,
            now);
        if (!active || !_hasResetTime)
        {
            SnapToDate();
        }
        else if (decision.Target != _renderTarget)
        {
            AnimateTo(decision.Target);
        }

        Arm(decision.Deadline, now);
    }

    private void Arm(TimeSpan? deadline, TimeSpan now)
    {
        if (_scheduledDeadline == deadline
            && (deadline is null || _timer.IsEnabled))
        {
            return;
        }

        _timer.Stop();
        _scheduledDeadline = deadline;
        if (deadline is not TimeSpan due)
        {
            return;
        }

        TimeSpan remaining = due - now;
        _timer.Interval = remaining > TimeSpan.Zero
            ? remaining
            : TimeSpan.FromMilliseconds(1);
        _timer.Start();
    }

    private void OnTimerTick(object? sender, EventArgs eventArgs)
    {
        _timer.Stop();
        _scheduledDeadline = null;
        Reconcile();
    }

    private void AnimateTo(ResetTimeDisplayMode mode)
    {
        _renderTarget = mode;
        double target = mode == ResetTimeDisplayMode.Time ? 1 : 0;
        double start = Math.Clamp(TimeMix, 0, 1);
        int version = ++_animationVersion;

        BeginAnimation(TimeMixProperty, null);
        SetCurrentValue(TimeMixProperty, target);
        if (!SystemParameters.ClientAreaAnimation || Math.Abs(target - start) < 0.001)
        {
            return;
        }

        var animation = new DoubleAnimation
        {
            From = start,
            To = target,
            Duration = TimeSpan.FromMilliseconds(160 * Math.Abs(target - start)),
            EasingFunction = new CubicEase
            {
                EasingMode = EasingMode.EaseInOut,
            },
            FillBehavior = FillBehavior.Stop,
        };
        animation.Completed += (_, _) =>
        {
            if (_disposed || version != _animationVersion)
            {
                return;
            }

            BeginAnimation(TimeMixProperty, null);
            SetCurrentValue(TimeMixProperty, target);
        };
        BeginAnimation(TimeMixProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void SnapToDate()
    {
        ++_animationVersion;
        _renderTarget = ResetTimeDisplayMode.Date;
        BeginAnimation(TimeMixProperty, null);
        SetCurrentValue(TimeMixProperty, 0d);
    }

    private void SuspendPresentation()
    {
        _timer.Stop();
        _scheduledDeadline = null;
        _machine.Reset();
        SnapToDate();
    }
}

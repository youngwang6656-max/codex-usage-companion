using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CodexUsageCompanion.Usage;

namespace CodexUsageCompanion.EasterEggs;

/// <summary>A short-lived, input-transparent owned window. All drawing coordinates are physical pixels.</summary>
internal sealed class EasterEggOverlay : Window
{
    private readonly EffectVisual _visual = new();
    private readonly nint _handle;
    private Rect _bounds;

    public EasterEggOverlay(nint owner)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Width = Height = 1;
        Content = _visual;
        var helper = new WindowInteropHelper(this) { Owner = owner };
        _handle = helper.EnsureHandle();
        nint style = GetWindowLongPtr(_handle, -20);
        // Layered + transparent means hit testing passes through even across process boundaries.
        _ = SetWindowLongPtr(_handle, -20, style | (nint)0x080000A0L);
        HwndSource.FromHwnd(_handle)?.AddHook(Hook);
    }

    public void DrawSpring(Vector2 anchor, Vector2 position, double scale)
    {
        double pad = 8 * scale;
        var bounds = new Rect(
            Math.Floor(Math.Min(anchor.X, position.X) - pad),
            Math.Floor(Math.Min(anchor.Y, position.Y) - pad),
            Math.Ceiling(Math.Abs(anchor.X - position.X) + 2 * pad),
            Math.Ceiling(Math.Abs(anchor.Y - position.Y) + 2 * pad));
        Position(bounds);
        _visual.SetSpring(_bounds.TopLeft, anchor, position, scale);
    }

    public void DrawCapsule(Vector2 center, double scale, CapsuleFrame frame, double elapsed, CapsuleFrame? secondary = null)
    {
        Position(new Rect(Math.Floor(center.X - 76 * scale), Math.Floor(center.Y - 42 * scale),
            Math.Ceiling(152 * scale), Math.Ceiling(214 * scale)));
        _visual.SetCapsule(_bounds.TopLeft, center, scale, frame, elapsed, secondary);
    }

    private void Position(Rect bounds)
    {
        if (_bounds != bounds)
        {
            _bounds = bounds;
            _ = SetWindowPos(_handle, 0, (int)bounds.X, (int)bounds.Y,
                Math.Max(1, (int)bounds.Width), Math.Max(1, (int)bounds.Height), 0x14);
        }
        if (!IsVisible)
        {
            Show();
            // Show can apply WPF's DIP-based initial placement. Reapply physical bounds afterwards.
            _ = SetWindowPos(_handle, 0, (int)bounds.X, (int)bounds.Y,
                Math.Max(1, (int)bounds.Width), Math.Max(1, (int)bounds.Height), 0x54);
        }
    }

    private static nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x84) { handled = true; return -1; } // HTTRANSPARENT
        if (message == 0x21) { handled = true; return 3; } // MA_NOACTIVATE
        return 0;
    }

    private sealed class EffectVisual : FrameworkElement
    {
        private static readonly Brush Track = (Brush)Application.Current.FindResource("CapsuleTrackBrush");
        private static readonly Brush Liquid = (Brush)Application.Current.FindResource("ProgressBrush");
        private static readonly Brush Shade = (Brush)Application.Current.FindResource("ProgressShadeBrush");
        private static readonly Brush Chrome = (Brush)Application.Current.FindResource("ProgressChromeBrush");
        private static readonly Brush Rubber = FrozenBrush(0x89, 0x89, 0x90);
        private static readonly Brush Green = FrozenBrush(0x70, 0xD8, 0x9A);
        private Point _origin;
        private Vector2 _anchor;
        private Vector2 _position;
        private double _scale;
        private CapsuleFrame? _capsule;
        private double _elapsed;
        private double _initialFill;
        private CapsuleFrame _secondary;
        private bool _dual;

        public void SetSpring(Point origin, Vector2 anchor, Vector2 position, double scale)
        {
            _origin = origin;
            _anchor = anchor;
            _position = position;
            _scale = scale;
            _capsule = null;
            InvalidateVisual();
        }

        public void SetCapsule(Point origin, Vector2 center, double scale, CapsuleFrame frame, double elapsed, CapsuleFrame? secondary)
        {
            _origin = origin;
            _anchor = center;
            _scale = scale;
            _capsule = frame;
            _dual = secondary is not null;
            _secondary = secondary ?? new CapsuleFrame(frame.Open, 0, 0, frame.Completed);
            _elapsed = elapsed;
            _initialFill = Math.Max(_initialFill, Math.Max(Math.Max(frame.Fill, frame.Liquid), Math.Max(_secondary.Fill, _secondary.Liquid)));
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            dc.PushTransform(new ScaleTransform(1 / dpi.DpiScaleX, 1 / dpi.DpiScaleY));
            dc.PushTransform(new TranslateTransform(_anchor.X - _origin.X, _anchor.Y - _origin.Y));
            dc.PushTransform(new ScaleTransform(_scale, _scale));
            if (_capsule is { } capsule) DrawCapsule(dc, capsule);
            else DrawSpring(dc);
            dc.Pop(); dc.Pop(); dc.Pop();
        }

        private void DrawSpring(DrawingContext dc)
        {
            Vector2 displacement = (_position - _anchor) / (float)_scale;
            double length = displacement.Length();
            var pen = new Pen(Rubber, Math.Clamp(1.1 - length / 2500, .45, 1.1));
            dc.PushOpacity(.65);
            dc.DrawLine(pen, new Point(), new Point(displacement.X, displacement.Y));
            dc.Pop();
            dc.DrawEllipse(Green, null, new Point(displacement.X, displacement.Y), 3.5, 3.5);
        }

        private void DrawCapsule(DrawingContext dc, CapsuleFrame frame)
        {
            double gap = 3 * frame.Open;
            UsageProgressGeometry geometry = UsageProgressGeometry.Create(
                (int)Math.Round(frame.Fill * 100), _dual ? (int)Math.Round(_secondary.Fill * 100) : null);
            DrawHalf(dc, -1, gap, frame, geometry);
            DrawHalf(dc, 1, gap, frame, geometry);
            int count = (int)Math.Ceiling(16 * _initialFill);
            for (int i = 0; i < count; i++)
            {
                double born = .25 + .65 * i / Math.Max(1, count);
                double age = _elapsed - born;
                if (age < 0 || age > .46) continue;
                double y = 16 * age + 650 * age * age;
                double x = Math.Sin(i * 2.4) * (1 + age * 9);
                double radius = (1.25 + .3 * (i % 3)) * Math.Sqrt(_initialFill);
                dc.PushOpacity(Math.Clamp((.46 - age) / .13, 0, 1));
                dc.DrawEllipse(Liquid, null, new Point(x, y + 3), radius, radius * (1.1 + age));
                dc.Pop();
            }
            double liquidAmount = Math.Max(frame.Liquid, _secondary.Liquid);
            if (liquidAmount > 0)
            {
                double length = Math.Min(32, (_elapsed - .25) * 130);
                dc.PushOpacity(.8);
                var stream = new StreamGeometry();
                using (StreamGeometryContext c = stream.Open())
                {
                    double width = 1.6 * Math.Sqrt(liquidAmount);
                    c.BeginFigure(new Point(-width, 0), true, true);
                    c.BezierTo(new Point(-width, length * .4), new Point(-.3, length), new Point(0, length), true, false);
                    c.BezierTo(new Point(.3, length), new Point(width, length * .4), new Point(width, 0), true, false);
                }
                dc.DrawGeometry(Liquid, null, stream);
                dc.Pop();
            }
        }

        private static void DrawHalf(DrawingContext dc, int side, double gap, CapsuleFrame frame, UsageProgressGeometry geometry)
        {
            dc.PushTransform(new TranslateTransform(side * gap, 0));
            dc.PushTransform(new RotateTransform(-side * 28 * frame.Open));
            dc.PushClip(new RectangleGeometry(new Rect(side < 0 ? -66 : 0, -5.5, 66, 11)));
            dc.PushTransform(new TranslateTransform(-66, -5.5));
            dc.DrawRoundedRectangle(Track, null, new Rect(.75, .75, 130.5, 9.5), 4.75, 4.75);
            // Reuse the live capsule geometry, including both quota layers and its outline.
            // Liquid in the left half collects at the lower (central) opening as the shell tilts.
            dc.PushTransform(new TranslateTransform(side < 0 ? Math.Max(0, 66 - geometry.WeeklyEndpointX) * frame.Open : 0, 0));
            dc.DrawGeometry(Liquid, null, UsageProgressGeometryFactory.CreateFillGeometry(geometry, geometry.WeeklyEndpointX));
            dc.Pop();
            if (geometry.IsFiveHourKnown)
            {
                dc.PushOpacity(.34);
                dc.PushTransform(new TranslateTransform(side < 0 ? Math.Max(0, 66 - geometry.FiveHourEndpointX) * frame.Open : 0, 0));
                dc.DrawGeometry(Shade, null, UsageProgressGeometryFactory.CreateFillGeometry(geometry, geometry.FiveHourEndpointX));
                dc.Pop(); dc.Pop();
            }
            dc.PushClip(UsageProgressGeometryFactory.CreateChromeClipGeometry(geometry));
            dc.PushOpacity(.76);
            dc.DrawGeometry(null, new Pen(Chrome, 1.5), UsageProgressGeometryFactory.CreateProgressChromeGeometry(geometry));
            dc.Pop(); dc.Pop();
            dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
        }

        private static Brush FrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}

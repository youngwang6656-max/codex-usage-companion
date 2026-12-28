using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using CodexUsageCompanion;
using CodexUsageCompanion.EasterEggs;
using CodexUsageCompanion.Protocol;
using CodexUsageCompanion.Usage;
using CodexUsageCompanion.Windows;

internal static partial class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--live-plan")) return CheckLivePlanAsync().GetAwaiter().GetResult();
        if (args is ["--background"]) return RunSetupPeerAsync().GetAwaiter().GetResult();
        // Simulate closing the maintenance window without changing any user data.
        if (args is ["--manage"] or ["--uninstall"]) return 0;
        if (args is ["--live-desktop"]) return CheckLiveDesktop();
        if (args is ["--installation-cycle", string peer, string package])
            return TestWindowsInstallation(peer, package);
        string root = args[0];
        string output = args[1];
        Directory.CreateDirectory(output);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (XElement brush in XDocument.Load(Path.Combine(root, "src/CodexUsageCompanion/App.xaml"))
            .Descendants().Where(e => e.Name.LocalName == "SolidColorBrush"))
            app.Resources[(string)brush.Attribute(x + "Key")!] = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString((string)brush.Attribute("Color")!));

        nint foreground = GetForegroundWindow();
        var owner = new UsageWindow { Left = -10000, Top = -10000 };
        owner.ApplySnapshot(new UsageSnapshot("Plus", 46, DateTimeOffset.Now, 1, SyncState.Synced, DateTimeOffset.Now));
        owner.Show();
        Pump();
        Check(GetForegroundWindow() == foreground, "Owner must not steal focus");
        try
        {
            TestOriginalPalette(owner);
            TestSetupWindow(output, foreground);
            TestCollapsedToggleFollow(owner, foreground);
            TestReadingLayout(owner, output);
            TestPlanChanges(owner, output);
            foreach (double scale in new[] { 1d, 1.25, 1.5, 2 })
            {
                var overlay = new EasterEggOverlay(owner.Handle);
                try
                {
                    overlay.DrawSpring(new Vector2(-9500, -9500), new Vector2(-9200, -9300), scale);
                    Pump();
                    nint handle = new WindowInteropHelper(overlay).Handle;
                    long styles = GetWindowLongPtr(handle, -20).ToInt64();
                    Check((styles & 0x080000A0L) == 0x080000A0L, "Transparent, tool, noactivate styles");
                    Check((styles & 8) == 0, "Not globally topmost");
                    Check(GetForegroundWindow() == foreground, "Overlay must not steal focus");
                    Check(SendMessage(handle, 0x84, 0, 0) == -1, "Overlay must pass through input");
                    Save(overlay, Path.Combine(output, $"spring-{scale}.png"));
                    var animation = new CapsuleAnimation(.46);
                    overlay.DrawCapsule(new Vector2(-9400, -9400), scale, animation.Sample(0), 0);
                    Pump();
                    overlay.DrawCapsule(new Vector2(-9400, -9400), scale, animation.Sample(.6), .6);
                    Pump();
                    Save(overlay, Path.Combine(output, $"capsule-{scale}.png"));
                }
                finally { overlay.Close(); }
            }
            owner.Hide();
            Pump();
            Check(MouseCapture() == 0, "No residual capture");
            Check(Application.Current.Windows.Count == 1, "All temporary overlays closed");
            if (args.Contains("--interactive")) TestInput(owner, output);
            Console.WriteLine("PASS: 4 scales; negative coordinates; transparent/noactivate/non-topmost; render; cleanup.");
            return 0;
        }
        finally { owner.Close(); app.Shutdown(); }
    }

    private static void TestCollapsedToggleFollow(UsageWindow owner, nint foreground)
    {
        var toggle = new CollapsedToggleWindow { Left = -10000, Top = -10000 };
        var native = new Win32ManagedWindowNative();
        uint dpi = (uint)Math.Round(VisualTreeHelper.GetDpi(owner).PixelsPerInchX);
        try
        {
            foreach (int width in new[] { 1210, 1080, 900, 720, 1210 })
            {
                var window = new PixelRect(-10000, -10000,
                    -10000 + ComposerAnchorPlacement.Scale(width, dpi), -9000);
                PixelRect expected = ComposerAnchorPlacement.CreateFallback(window, dpi).ButtonBounds;
                toggle.ShowAt(expected, owner.Handle);
                Pump();
                PixelRect actual = native.GetExtendedBounds(toggle.Handle);
                Check(actual.Left == expected.Left && actual.Top == expected.Top,
                    $"Collapsed toggle at width {width}: expected {expected}, got {actual}");
                Check(GetForegroundWindow() == foreground, "Collapsed toggle must not steal focus");
            }
        }
        finally { toggle.Close(); }
    }

    private static void TestOriginalPalette(UsageWindow owner)
    {
        static void ColorIs(Brush brush, string expected) =>
            Check(brush is SolidColorBrush solid && solid.Color == (Color)ColorConverter.ConvertFromString(expected),
                $"Expected original color {expected}.");
        System.Windows.Shapes.Path GetPath(string name) => (System.Windows.Shapes.Path)owner.FindName(name);
        ColorIs(owner.Background, "#171719");
        ColorIs(((System.Windows.Controls.TextBlock)owner.FindName("WeeklyPercentText")).Foreground, "#F0F0F2");
        ColorIs(((System.Windows.Controls.TextBlock)owner.FindName("StatusText")).Foreground, "#9B9BA1");
        ColorIs(GetPath("UsageTrack").Fill, "#29292E");
        ColorIs(GetPath("WeeklyProgressFill").Fill, "#B8B8BE");
        ColorIs(GetPath("FiveHourProgressShade").Fill, "#8D8D94");
        ColorIs(GetPath("UsageProgressChrome").Stroke, "#F1F1F4");
        Check(GetPath("FiveHourProgressShade").Opacity == .34 && GetPath("UsageProgressChrome").Opacity == .76,
            "Original shade and outline opacity");
    }

    private static async Task<int> CheckLivePlanAsync()
    {
        var cli = CodexExecutableLocator.Find() ?? throw new InvalidOperationException("Codex CLI unavailable.");
        await using var client = new CodexUsageClient(
            new StdioCodexAppServerSession(cli), new SystemClock(), TimeSpan.FromMinutes(1));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State != SyncState.Syncing) ready.TrySetResult();
        };
        await client.StartAsync(timeout.Token);
        await ready.Task.WaitAsync(timeout.Token);
        var display = UsageDisplayModel.FromSnapshot(client.CurrentSnapshot, TimeZoneInfo.Local);
        Console.WriteLine($"{display.AccountText}, {display.StatusText}, weekly={display.IsWeeklyProgressKnown}, short={display.IsFiveHourProgressKnown}");
        return display.IsSynced ? 0 : 1;
    }

    private static void TestReadingLayout(UsageWindow owner, string output)
    {
        var now = new DateTimeOffset(2026, 12, 21, 14, 30, 0, TimeSpan.FromHours(8));
        owner.ApplySnapshot(new UsageSnapshot("Business", 46, now, 1, SyncState.Synced, now)
        {
            FiveHourLimit = new UsageLimitSnapshot(82, now),
            Credits = new AccountCreditsSnapshot("955.75", false),
        });

        var reading = (FrameworkElement)owner.FindName("ReadingPanel");
        var viewport = (FrameworkElement)owner.FindName("ReadingViewport");
        var resets = (FrameworkElement)owner.FindName("ResetCreditsText");
        var actions = (FrameworkElement)owner.FindName("ActionPanel");
        var content = (FrameworkElement)owner.FindName("ContentGrid");
        foreach (int width in new[] { 900, 460 })
        {
            owner.Width = width;
            Pump();
            Save(owner, Path.Combine(output, $"usage-{width}.png"));
            Console.WriteLine($"Width {width}, available {viewport.ActualWidth}, readings {reading.RenderSize}");
            var weekly = (System.Windows.Controls.StackPanel)owner.FindName("WeeklyGroup");
            double usedWidth = weekly.Children.Cast<UIElement>().Sum(child => child.DesiredSize.Width);
            Check(Math.Abs(weekly.ActualWidth - usedWidth) < 1.5,
                "Changing to two periods must release space from the longer weekly label");
            Point resetBottom = resets.TranslatePoint(new Point(resets.ActualWidth, resets.ActualHeight), reading);
            Check(resetBottom.X <= reading.ActualWidth && resetBottom.Y <= reading.ActualHeight,
                $"Reset count must fit at {width} DIP");
            Check((resetBottom.Y > 24) == (width == 460), $"Unexpected row count at {width} DIP");
            Point visibleBottom = resets.TranslatePoint(new Point(resets.ActualWidth, resets.ActualHeight), viewport);
            Check(visibleBottom.X <= viewport.ActualWidth + 1 && visibleBottom.Y <= viewport.ActualHeight + 1,
                $"Reset count must be inside the visible viewport at {width} DIP");
            Point actionRight = actions.TranslatePoint(new Point(actions.ActualWidth, 0), content);
            Check(Math.Abs(actionRight.X - content.ActualWidth) < 1.5, "Actions stay right aligned");
        }
    }

    private static void TestPlanChanges(UsageWindow owner, string output)
    {
        var now = new DateTimeOffset(2026, 12, 21, 14, 30, 0, TimeSpan.FromHours(8));
        var weekly = new UsageSnapshot("Pro Lite", 83, now, 0, SyncState.Synced, now)
        {
            FiveHourLimit = new(48, now),
            Credits = new("125.97", false),
        };
        var empty = new UsageSnapshot(null, null, null, null, SyncState.Synced, now);
        var viewport = (FrameworkElement)owner.FindName("ReadingViewport");
        var panel = (UsageReadingPanel)owner.FindName("ReadingPanel");
        var refresh = (System.Windows.Controls.Button)owner.FindName("RefreshButton");
        var collapse = (System.Windows.Controls.Button)owner.FindName("VisibilityButton");
        bool Visible(string name) => ((FrameworkElement)owner.FindName(name)).IsVisible;
        foreach (var (name, snapshot, week, shortWindow) in new[]
        {
            ("pro", weekly, true, false),
            ("plus", weekly with { PlanLabel = "Plus" }, true, true),
            ("short", empty with { PlanLabel = "Go", FiveHourLimit = new(0, now) }, false, true),
            ("weekly", weekly with { PlanLabel = "Free", FiveHourLimit = UsageLimitSnapshot.Unknown,
                AvailableResetCount = null, Credits = null }, true, false),
            ("empty", empty, false, false),
            ("login", empty with { State = SyncState.AuthenticationRequired }, false, false),
            ("offline", empty with { State = SyncState.Offline }, false, false),
            ("cli-missing", empty with { State = SyncState.Offline, Problem = SyncProblem.CliMissing }, false, false),
            ("cli-start", empty with { State = SyncState.Offline, Problem = SyncProblem.CliStart }, false, false),
            ("service", empty with { State = SyncState.Offline, Problem = SyncProblem.Service }, false, false),
            ("timeout", empty with { State = SyncState.Offline, Problem = SyncProblem.Timeout }, false, false),
            ("connection", empty with { State = SyncState.Offline, Problem = SyncProblem.Connection }, false, false),
            ("retry-empty", empty with { State = SyncState.Syncing, Problem = SyncProblem.Timeout }, false, false),
            ("retry", weekly with { State = SyncState.Syncing, Problem = SyncProblem.Timeout }, true, false),
            ("retry-dual", weekly with { PlanLabel = "Business", State = SyncState.Syncing,
                Problem = SyncProblem.Connection }, true, true),
            ("syncing", empty with { State = SyncState.Syncing }, false, false),
            ("business", weekly with { PlanLabel = "Enterprise", RemainingPercent = 100,
                FiveHourLimit = new(100, now), Credits = new("1234567.88", false) }, true, true),
        })
        {
            owner.ApplySnapshot(snapshot);
            foreach (int width in new[] { 360, 460, 640, 900, 1200 })
            {
                owner.Width = width;
                Pump();
                Check(Visible("WeeklyGroup") == week && Visible("FiveHourGroup") == shortWindow, name);
                Check(Visible("UsageProgressBar") == (week || shortWindow), $"Progress {name}");
                Check(Visible("FiveHourProgressShade") == (week && shortWindow), $"Dual marker {name}");
                Check(Visible("UsageProgressChrome") == (week || shortWindow), $"Outline {name}");
                if (name == "pro")
                {
                    Check(((System.Windows.Controls.TextBlock)owner.FindName("PlanText")).Text == "Pro",
                        $"Short plan name at {width}");
                    Check(System.Windows.Automation.AutomationProperties.GetName(
                        (FrameworkElement)owner.FindName("AccountGroup")) == "Codex · Pro", "Accessible account name");
                }
                Check(Visible("NoUsageText") == (name == "empty"), $"Empty state {name}");
                Check(Visible("ResetCreditsText") == snapshot.AvailableResetCount.HasValue, $"Reset count {name}");
                Check(refresh.IsEnabled == (name != "syncing"), $"Refresh {name}");
                if (snapshot.Problem is SyncProblem.Timeout or SyncProblem.Connection)
                {
                    var status = (System.Windows.Controls.TextBlock)owner.FindName("StatusText");
                    var target = (FrameworkElement)owner.FindName("SyncHitTarget");
                    string accessible = System.Windows.Automation.AutomationProperties.GetName(target);
                    Check(status.IsVisible && status.Text.Contains("重试"), $"Retry label missing at {width}");
                    Check(accessible.Contains("重试") && accessible.Contains(
                        snapshot.Problem == SyncProblem.Timeout ? "超时" : "连接失败"), $"Retry reason at {width}");
                    Check((string)target.ToolTip == accessible, $"Retry explanation at {width}");
                    Check(status.Text.Contains("14:30") == week, $"Last successful reading at {width}");
                    Check(((System.Windows.Shapes.Ellipse)owner.FindName("SyncDot")).Fill
                        == owner.FindResource("InactiveBrush"), $"Retry must not look synced at {width}");
                }
                foreach (FrameworkElement group in panel.Children)
                {
                    if (!group.IsVisible) continue;
                    var bounds = group.TransformToAncestor(viewport).TransformBounds(new Rect(group.RenderSize));
                    Check(bounds.Left >= -1 && bounds.Top >= -1 && bounds.Right <= viewport.ActualWidth + 1
                        && bounds.Bottom <= viewport.ActualHeight + 1, $"Clipped {name} at {width}: {bounds}");
                }
                Save(owner, Path.Combine(output, $"{name}-{width}.png"));
            }
        }

        int refreshes = 0;
        int toggles = 0;
        owner.RefreshRequested += () => refreshes++;
        owner.VisibilityToggleRequested += () => toggles++;
        ((IInvokeProvider)new ButtonAutomationPeer(refresh)).Invoke();
        ((IInvokeProvider)new ButtonAutomationPeer(collapse)).Invoke();
        Pump();
        Check(refreshes == 1 && toggles == 1, "Automation invokes refresh and collapse");
        Console.WriteLine("PASS: plan changes, 5 widths, empty/auth states and accessible actions.");
    }

    private static void TestInput(UsageWindow owner, string output)
    {
        GetCursorPos(out NativePoint original);
        nint foreground = GetForegroundWindow();
        try
        {
            owner.ApplySnapshot(new UsageSnapshot("Plus", 46, DateTimeOffset.Now, 1, SyncState.Synced, DateTimeOffset.Now));
            owner.Left = SystemParameters.WorkArea.Left + 40;
            owner.Top = SystemParameters.WorkArea.Top + 200;
            owner.Width = Math.Min(1100, SystemParameters.WorkArea.Width - 80);
            // Interactive fixture only: keep other apps from covering the test target.
            // Production style assertions above run with a normal non-topmost owner.
            owner.Topmost = true;
            owner.Show();
            Pump();
            SetWindowPos(owner.Handle, 0, 0, 0, 0, 0, 0x53);
            Wait(250);
            var dot = (FrameworkElement)owner.FindName("SyncDot");
            var dotTarget = (FrameworkElement)owner.FindName("SyncHitTarget");
            var capsule = (FrameworkElement)owner.FindName("UsageProgressBar");
            Point target = dotTarget.PointToScreen(new Point(dotTarget.ActualWidth / 2, dotTarget.ActualHeight / 2));
            MoveTo(target, owner.Handle);
            Button(true);
            WaitUntil(() => dot.Opacity == 0, 4000);
            DumpIfInactive(owner, dot);
            Check(dot.Opacity == 0, "Real long press starts dot effect");
            Check(GetForegroundWindow() == foreground, "Long press must not activate owner");
            SetCursorPos((int)target.X + 280, (int)target.Y + 120);
            Wait(120);
            Check(Application.Current.Windows.OfType<EasterEggOverlay>().Count() == 1, "Single live spring overlay");
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            TimeSpan cpuStart = process.TotalProcessorTime;
            var measurement = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 120; i++)
            {
                SetCursorPos((int)target.X + 280 + i, (int)target.Y + 100 + i % 30);
                Wait(17);
            }
            process.Refresh();
            double cpu = (process.TotalProcessorTime - cpuStart).TotalSeconds / measurement.Elapsed.TotalSeconds
                / Environment.ProcessorCount * 100;
            Console.WriteLine($"Drag CPU: {cpu:F2}% across {Environment.ProcessorCount} logical processors");
            Save(Application.Current.Windows.OfType<EasterEggOverlay>().Single(), Path.Combine(output, "real-drag.png"));
            Button(false);
            Wait(2000);
            Check(dot.Opacity == 1, "Release settles back to original dot");
            Check(Application.Current.Windows.Count == 1, "Spring overlay disposed after settling");

            var capsuleTarget = (FrameworkElement)owner.FindName("CapsuleHitTarget");
            target = capsuleTarget.PointToScreen(new Point(capsuleTarget.ActualWidth / 2, capsuleTarget.ActualHeight / 2));
            MoveTo(target, owner.Handle);
            int clicks = 0;
            while (capsule.Opacity != 0 && clicks < 30)
            {
                Button(true); Wait(25); Button(false); Wait(25); clicks++;
            }
            Check(capsule.Opacity == 0 && clicks >= 5, "Real clicks trigger weighted threshold");
            owner.ApplySnapshot(new UsageSnapshot("Plus", 81, DateTimeOffset.Now, 1, SyncState.Synced, DateTimeOffset.Now));
            Wait(500);
            Save(Application.Current.Windows.OfType<EasterEggOverlay>().Single(), Path.Combine(output, "real-liquid.png"));
            Wait(3900);
            Check(capsule.Opacity == 1, "Capsule restored after animation");
            Check(Math.Abs(((System.Windows.Shapes.Path)owner.FindName("WeeklyProgressFill")).Data.Bounds.Right - 106.455) < .01,
                "Latest quota preserved");
            Check(GetForegroundWindow() == foreground, "Clicks must not steal focus");

            target = dotTarget.PointToScreen(new Point(dotTarget.ActualWidth / 2, dotTarget.ActualHeight / 2));
            MoveTo(target, owner.Handle);
            Button(true); WaitUntil(() => dot.Opacity == 0, 4000);
            Check(dot.Opacity == 0, "Second long press starts");
            owner.Hide(); Pump(); Button(false);
            Check(Application.Current.Windows.Count == 1 && MouseCapture() == 0, "Hide cancels effect and capture");
            Console.WriteLine($"PASS: real mouse long-press, external drag, spring release, capsule {clicks} clicks, latest data, hide cleanup.");
        }
        finally
        {
            Button(false);
            owner.CancelEasterEggs();
            owner.Topmost = false;
            SetCursorPos(original.X, original.Y);
            owner.Hide();
        }
    }

    private static void MoveTo(Point point, nint owner)
    {
        SetCursorPos((int)point.X, (int)point.Y);
        Wait(80);
        nint actual = WindowFromPoint(new NativePoint { X = (int)point.X, Y = (int)point.Y });
        var title = new System.Text.StringBuilder(256);
        GetWindowText(actual, title, title.Capacity);
        Check(actual == owner, $"Refusing to click outside test window: point={point}, actual={actual} ({title}), owner={owner}, fg={GetForegroundWindow()}");
    }

    private static void Button(bool down)
    {
        var inputs = new[] { new Input { Type = 0, Mouse = new MouseInput { Flags = down ? 2u : 4u } } };
        Check(SendInput(1, inputs, Marshal.SizeOf<Input>()) == 1, "SendInput must succeed");
    }

    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void WaitUntil(Func<bool> condition, int timeout)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && clock.ElapsedMilliseconds < timeout) Wait(20);
    }

    private static void DumpIfInactive(UsageWindow owner, FrameworkElement dot)
    {
        if (dot.Opacity == 0) return;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        object coordinator = typeof(UsageWindow).GetField("_easterEggs", flags)!.GetValue(owner)!;
        foreach (string name in new[] { "_synced", "_dragging", "_rendering", "_applyingFrame", "_scale", "_overlay" })
            Console.WriteLine($"{name}={coordinator.GetType().GetField(name, flags)!.GetValue(coordinator)}");
        GetCursorPos(out NativePoint cursor);
        Console.WriteLine($"cursor={cursor.X},{cursor.Y} left={EasterEggNative.LeftButtonDown} capture={MouseCapture()}");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public MouseInput Mouse; }
    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hwnd, System.Text.StringBuilder text, int count);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void Save(Window window, string path)
    {
        var visual = (FrameworkElement)window.Content;
        visual.UpdateLayout();
        DpiScale dpi = VisualTreeHelper.GetDpi(visual);
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(visual.ActualWidth * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(visual.ActualHeight * dpi.DpiScaleY)),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream stream = File.Create(path);
        encoder.Save(stream);
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, int message, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "GetCapture")]
    private static extern nint MouseCapture();
}

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using CodexUsageCompanion.Usage;
using CodexUsageCompanion.Windows;
using CodexUsageCompanion.EasterEggs;

namespace CodexUsageCompanion;

public partial class UsageWindow : Window
{
    private const int GwlExstyle = -20;
    private const long WsExToolwindow = 0x00000080L;
    private const long WsExNoactivate = 0x08000000L;
    private const uint SwpNoactivate = 0x0010;
    private const uint SwpNozorder = 0x0004;
    private const uint SwpShowwindow = 0x0040;
    private const int SwShownoactivate = 4;
    private const uint GwHwndPrev = 3;
    private nint _windowHandle;
    private int _regionWidth = -1;
    private int _regionHeight = -1;
    private int _regionVisibleHeight = -1;
    private readonly EasterEggCoordinator _easterEggs;
    private UsageDisplayModel? _display;
    private (bool Narrow, bool Compact, bool ShortBalance)? _density;

    public UsageWindow()
    {
        InitializeComponent();
        ReadingViewport.SizeChanged += (_, _) => ApplyReadingDensity();
        _easterEggs = new EasterEggCoordinator(this, SyncHitTarget, SyncDot, CapsuleHitTarget, UsageProgressBar);
        SourceInitialized += OnSourceInitialized;
        IsVisibleChanged += (_, _) => { if (!IsVisible) _easterEggs.Cancel(); };
        Closed += (_, _) => _easterEggs.Dispose();
    }

    public event Action? VisibilityToggleRequested;

    public event Action? RefreshRequested;

    public nint Handle => Interlocked.CompareExchange(ref _windowHandle, 0, 0);

    public void ApplySnapshot(UsageSnapshot snapshot)
    {
        TimeZoneInfo chinaTime = TryGetChinaTimeZone();
        UsageDisplayModel display = UsageDisplayModel.FromSnapshot(snapshot, chinaTime);
        _display = display;
        _density = null;

        bool weekly = display.IsWeeklyProgressKnown;
        bool fiveHour = display.IsFiveHourProgressKnown;
        bool hasCredits = snapshot.Credits is { Unlimited: true } or { Balance: not null };
        bool hasResets = snapshot.AvailableResetCount.HasValue;

        PlanText.Text = display.PlanText ?? string.Empty;
        PlanText.Visibility = VisibleIf(display.PlanText is not null);
        AutomationProperties.SetName(AccountGroup, display.AccountText);
        StatusText.Text = display.StatusText;
        SyncHitTarget.ToolTip = display.StatusDetail;
        AutomationProperties.SetName(SyncHitTarget, display.StatusDetail);
        RefreshButton.IsEnabled = snapshot.State != SyncState.Syncing || snapshot.Problem != SyncProblem.None
            || weekly || fiveHour || hasCredits || hasResets;
        WeeklyGroup.Visibility = VisibleIf(weekly);
        WeeklyPercentText.Text = display.WeeklyPercentText;
        WeeklyResetPresenter.ApplyDisplay(display);
        WeeklyResetPresenter.Visibility = VisibleIf(display.IsWeeklyResetKnown);
        AutomationProperties.SetName(WeeklyResetPresenter,
            $"周额度恢复时间 {display.WeeklyResetText} {display.WeeklyResetTimeText}");
        FiveHourGroup.Visibility = VisibleIf(fiveHour);
        FiveHourPercentText.Text = display.FiveHourPercentText;
        FiveHourResetText.Text = display.FiveHourResetText;
        FiveHourResetText.Visibility = VisibleIf(snapshot.FiveHourLimit.ResetsAt.HasValue && fiveHour);
        ResetCreditsText.Visibility = VisibleIf(hasResets);
        ResetCreditsText.Text = display.ResetCreditsText;
        RemainingCreditsText.Visibility = VisibleIf(hasCredits);
        ApplyReadingDensity();
        NoUsageText.Visibility = VisibleIf(display.IsSynced && !weekly && !fiveHour && !hasCredits && !hasResets);
        SyncDot.Fill = (Brush)FindResource(display.IsSynced ? "SyncedBrush" : "InactiveBrush");

        ApplyProgress(display);
    }

    private void ApplyProgress(UsageDisplayModel display)
    {
        bool weekly = display.IsWeeklyProgressKnown;
        bool fiveHour = display.IsFiveHourProgressKnown;
        bool dual = weekly && fiveHour;
        CapsuleHitTarget.Visibility = VisibleIf(weekly || fiveHour);
        CapsuleHitTarget.ToolTip = (weekly, fiveHour) switch
        {
            (true, true) => $"每周剩余 {display.WeeklyPercentText}，5 小时剩余 {display.FiveHourPercentText}",
            (true, false) => $"每周剩余 {display.WeeklyPercentText}",
            (false, true) => $"5 小时剩余 {display.FiveHourPercentText}",
            _ => null,
        };
        // A single window uses the full-contrast fill, even if only the short window exists.
        int? primary = weekly ? (int)display.WeeklyProgressValue
            : fiveHour ? (int)display.FiveHourProgressValue : null;
        int? secondary = dual ? (int)display.FiveHourProgressValue : null;
        UsageProgressGeometry geometry = UsageProgressGeometry.Create(primary, secondary);
        FiveHourProgressShade.Visibility = VisibleIf(dual);
        WeeklyProgressFill.Data = UsageProgressGeometryFactory.CreateFillGeometry(
            geometry,
            geometry.WeeklyEndpointX);
        FiveHourProgressShade.Data = dual
            ? UsageProgressGeometryFactory.CreateFillGeometry(geometry, geometry.FiveHourEndpointX)
            : Geometry.Empty;
        UsageProgressChrome.Data = UsageProgressGeometryFactory.CreateProgressChromeGeometry(geometry);
        UsageProgressChrome.Clip = UsageProgressGeometryFactory.CreateChromeClipGeometry(geometry);
        _easterEggs.UpdateData(display.IsSynced, primary.HasValue, (primary ?? 0) / 100d, secondary / 100d);
    }

    private void ApplyReadingDensity()
    {
        if (_display is not { } display) return;
        bool dual = display.IsWeeklyProgressKnown && display.IsFiveHourProgressKnown;
        bool narrow = ReadingViewport.ActualWidth < 320;
        bool compact = narrow || (dual && ReadingViewport.ActualWidth < 410);
        bool shortBalance = ReadingViewport.ActualWidth < (dual ? 840 : 580);
        if (_density == (narrow, compact, shortBalance)) return;
        _density = (narrow, compact, shortBalance);
        CodexText.Visibility = VisibleIf(!compact || display.PlanText is null);
        PlanSeparator.Visibility = VisibleIf(!compact && display.PlanText is not null);
        PlanText.Foreground = (Brush)FindResource(compact ? "PrimaryTextBrush" : "SecondaryTextBrush");
        StatusText.Visibility = VisibleIf(!compact || !display.IsSynced);
        WeeklyLabel.Text = dual || narrow ? "每周" : "每周剩余";
        FiveHourLabel.Text = narrow ? "5h" : dual ? "5 小时" : "5 小时剩余";
        RemainingCreditsText.Text = shortBalance ? display.CompactCreditsText : display.RemainingCreditsText;

        // A label can shrink while a subscription change and a resize share the same layout pass.
        WeeklyGroup.InvalidateMeasure();
        FiveHourGroup.InvalidateMeasure();
    }

    private static Visibility VisibleIf(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    public void CancelEasterEggs() => _easterEggs.Cancel();

    public void SetVisibilityButtonVisible(bool visible) =>
        VisibilityButton.Visibility = visible ? Visibility.Visible : Visibility.Hidden;

    public void ShowAt(CompanionPlacement placement, nint codexWindow)
    {
        if (!IsVisible)
        {
            Show();
        }

        EnsureHandle();
        _ = PositionNative(placement, codexWindow, showWindow: true);
        ApplyRoundedRegion(placement, placement.Height);
        _ = ShowWindow(_windowHandle, SwShownoactivate);
        WeeklyResetPresenter.SetInteractionEnabled(true);
    }

    public void ShowForAnimation(
        CompanionPlacement placement,
        int visibleHeight,
        nint codexWindow)
    {
        WeeklyResetPresenter.SetInteractionEnabled(false);
        if (!IsVisible)
        {
            Show();
        }

        EnsureHandle();
        SetVisibilityButtonVisible(false);
        _ = PositionNative(placement, codexWindow, showWindow: true);
        ApplyRoundedRegion(placement, visibleHeight);
        _ = ShowWindow(_windowHandle, SwShownoactivate);
    }

    protected override void OnClosed(EventArgs eventArgs)
    {
        WeeklyResetPresenter.Dispose();
        base.OnClosed(eventArgs);
    }

    public bool TryAnimateReveal(
        CompanionPlacement placement,
        int visibleHeight)
    {
        nint handle = Interlocked.CompareExchange(ref _windowHandle, 0, 0);
        if (handle == 0
            || !SetWindowPos(
                handle,
                0,
                placement.Left,
                placement.Top,
                placement.Width,
                placement.Height,
                SwpNoactivate | SwpNozorder))
        {
            return false;
        }

        ApplyRoundedRegion(placement, visibleHeight);
        return true;
    }

    public bool TryFastReposition(CompanionPlacement placement, nint codexWindow)
    {
        nint handle = Interlocked.CompareExchange(ref _windowHandle, 0, 0);
        return handle != 0
            && SetWindowPos(
                handle,
                0,
                placement.Left,
                placement.Top,
                placement.Width,
                placement.Height,
                SwpNoactivate | SwpNozorder);
    }

    protected override void OnActivated(EventArgs eventArgs)
    {
        base.OnActivated(eventArgs);
        if (_windowHandle != 0)
        {
            _ = ShowWindow(_windowHandle, SwShownoactivate);
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs eventArgs)
    {
        EnsureHandle();
        nint extendedStyle = GetWindowLongPtr(_windowHandle, GwlExstyle);
        _ = SetWindowLongPtr(
            _windowHandle,
            GwlExstyle,
            extendedStyle | (nint)(WsExToolwindow | WsExNoactivate));
    }

    private void EnsureHandle()
    {
        if (_windowHandle == 0)
        {
            _windowHandle = new WindowInteropHelper(this).EnsureHandle();
        }
    }

    private bool PositionNative(
        CompanionPlacement placement,
        nint codexWindow,
        bool showWindow,
        nint handle = 0)
    {
        handle = handle == 0
            ? Interlocked.CompareExchange(ref _windowHandle, 0, 0)
            : handle;
        if (handle == 0)
        {
            return false;
        }

        nint previousWindow = GetWindow(codexWindow, GwHwndPrev);
        bool alreadyImmediatelyAboveCodex = previousWindow == handle;
        uint flags = SwpNoactivate
            | (showWindow ? SwpShowwindow : 0)
            | (alreadyImmediatelyAboveCodex ? SwpNozorder : 0);
        return SetWindowPos(
            handle,
            alreadyImmediatelyAboveCodex ? 0 : previousWindow,
            placement.Left,
            placement.Top,
            placement.Width,
            placement.Height,
            flags);
    }

    private void OnVisibilityClicked(object sender, RoutedEventArgs eventArgs)
    {
        _easterEggs.Cancel();
        VisibilityToggleRequested?.Invoke();
    }

    private void OnRefreshClicked(object sender, RoutedEventArgs eventArgs) =>
        RefreshRequested?.Invoke();

    private static TimeZoneInfo TryGetChinaTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("China Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Local;
        }
    }

    private void ApplyRoundedRegion(CompanionPlacement placement, int visibleHeight)
    {
        int clippedHeight = Math.Clamp(visibleHeight, 1, placement.Height);
        if (_regionWidth == placement.Width
            && _regionHeight == placement.Height
            && _regionVisibleHeight == clippedHeight)
        {
            return;
        }

        RoundRegionGeometry geometry = WindowRegionGeometry.FromPlacement(placement);
        int regionBottom = Math.Min(geometry.Bottom, clippedHeight + 1);
        nint region = CreateRoundRectRgn(
            0,
            0,
            geometry.Right,
            regionBottom,
            Math.Min(geometry.EllipseWidth, geometry.Right),
            Math.Min(geometry.EllipseHeight, regionBottom));
        if (region == 0)
        {
            return;
        }

        if (SetWindowRgn(_windowHandle, region, redraw: true) == 0)
        {
            _ = DeleteObject(region);
            return;
        }

        _regionWidth = placement.Width;
        _regionHeight = placement.Height;
        _regionVisibleHeight = clippedHeight;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint windowHandle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint windowHandle, int index, nint newLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        nint windowHandle,
        nint insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint windowHandle, int command);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint windowHandle, uint command);

    [DllImport("gdi32.dll")]
    private static extern nint CreateRoundRectRgn(
        int left,
        int top,
        int right,
        int bottom,
        int ellipseWidth,
        int ellipseHeight);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint windowHandle, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint graphicsObject);
}

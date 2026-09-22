using CodexUsageCompanion.Windows;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class WindowStateDispatchPlannerTests
{
    [Theory]
    [InlineData(CompanionVisibilityState.Expanded, WindowChangeKind.Location)]
    [InlineData(CompanionVisibilityState.Expanded, WindowChangeKind.Poll)]
    [InlineData(CompanionVisibilityState.Collapsed, WindowChangeKind.Location)]
    [InlineData(CompanionVisibilityState.Collapsed, WindowChangeKind.Poll)]
    public void Plan_PureTranslationAfterSuccessfulNativeMove_ReturnsNativeOnly(
        CompanionVisibilityState visibility,
        WindowChangeKind changeKind)
    {
        CodexWindowState previous = State();
        CodexWindowState current = State(
            bounds: new PixelRect(120, 140, 1120, 840),
            changeKind: changeKind);

        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            previous,
            current,
            visibility,
            nativeMoveSucceeded: true);

        Assert.Equal(WindowStateDispatchDecision.NativeOnly, result);
    }

    [Fact]
    public void Plan_DifferentWindow_ReturnsDispatcher()
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(handle: (nint)1),
            State(handle: (nint)2, changeKind: WindowChangeKind.Location),
            CompanionVisibilityState.Expanded,
            nativeMoveSucceeded: true);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Theory]
    [InlineData(1001, 700)]
    [InlineData(1000, 701)]
    public void Plan_Resize_ReturnsDispatcher(int width, int height)
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(),
            State(
                bounds: new PixelRect(120, 140, 120 + width, 140 + height),
                changeKind: WindowChangeKind.Location),
            CompanionVisibilityState.Expanded,
            nativeMoveSucceeded: true);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Fact]
    public void Plan_DpiChange_ReturnsDispatcher()
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(),
            State(dpi: 144, changeKind: WindowChangeKind.Location),
            CompanionVisibilityState.Expanded,
            nativeMoveSucceeded: true);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Fact]
    public void Plan_MaximizedStateChange_ReturnsDispatcher()
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(isMaximized: false),
            State(isMaximized: true, changeKind: WindowChangeKind.Location),
            CompanionVisibilityState.Expanded,
            nativeMoveSucceeded: true);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Theory]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, true)]
    public void Plan_VisibilityOrMinimizedStateChange_ReturnsDispatcher(
        bool previousVisible,
        bool previousMinimized,
        bool currentVisible,
        bool currentMinimized)
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(isVisible: previousVisible, isMinimized: previousMinimized),
            State(
                isVisible: currentVisible,
                isMinimized: currentMinimized,
                changeKind: WindowChangeKind.Location),
            CompanionVisibilityState.Expanded,
            nativeMoveSucceeded: true);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Theory]
    [InlineData(CompanionVisibilityState.Expanding)]
    [InlineData(CompanionVisibilityState.Collapsing)]
    [InlineData(CompanionVisibilityState.DeferredFullscreenExpand)]
    public void Plan_UnstableVisibilityState_ReturnsDispatcher(
        CompanionVisibilityState visibility)
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(),
            State(changeKind: WindowChangeKind.Location),
            visibility,
            nativeMoveSucceeded: true);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Theory]
    [InlineData(WindowChangeKind.Foreground)]
    [InlineData(WindowChangeKind.MoveSizeStarted)]
    [InlineData(WindowChangeKind.MoveSizeEnded)]
    [InlineData(WindowChangeKind.Visibility)]
    [InlineData(WindowChangeKind.Destroyed)]
    public void Plan_ControlEvent_ReturnsDispatcher(WindowChangeKind changeKind)
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(),
            State(changeKind: changeKind),
            CompanionVisibilityState.Expanded,
            nativeMoveSucceeded: true);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Fact]
    public void Plan_NativeMoveFailure_ReturnsDispatcher()
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(),
            State(changeKind: WindowChangeKind.Location),
            CompanionVisibilityState.Expanded,
            nativeMoveSucceeded: false);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Fact]
    public void Plan_MissingPreviousState_ReturnsDispatcher()
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            previous: null,
            State(changeKind: WindowChangeKind.Location),
            CompanionVisibilityState.Expanded,
            nativeMoveSucceeded: true);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Fact]
    public void Plan_SameHwndWithNewProcessLifetime_ReturnsDispatcher()
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(processId: 101, processStartTimeUtcTicks: 1001),
            State(
                processId: 101,
                processStartTimeUtcTicks: 1002,
                changeKind: WindowChangeKind.Location),
            CompanionVisibilityState.Expanded,
            nativeMoveSucceeded: true);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Fact]
    public void Plan_DerivedLayoutModeChange_ReturnsDispatcher()
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(),
            State(changeKind: WindowChangeKind.Location),
            CompanionVisibilityState.Collapsed,
            nativeMoveSucceeded: true,
            previousLayout: CompanionLayoutMode.BottomAttached,
            currentLayout: CompanionLayoutMode.FullscreenOverlay,
            dispatcherCaughtUp: true);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Fact]
    public void Plan_PendingDispatcherWork_ReturnsDispatcher()
    {
        WindowStateDispatchDecision result = WindowStateDispatchPlanner.Plan(
            State(),
            State(changeKind: WindowChangeKind.Location),
            CompanionVisibilityState.Expanded,
            nativeMoveSucceeded: true,
            previousLayout: CompanionLayoutMode.BottomAttached,
            currentLayout: CompanionLayoutMode.BottomAttached,
            dispatcherCaughtUp: false);

        Assert.Equal(WindowStateDispatchDecision.Dispatcher, result);
    }

    [Fact]
    public void ResolveMoveSizeStarted_UsesLatestSameWindowState()
    {
        CodexWindowState moveStart = State(
            bounds: new PixelRect(100, 100, 1100, 800),
            changeKind: WindowChangeKind.MoveSizeStarted);
        CodexWindowState latest = State(
            bounds: new PixelRect(180, 220, 1180, 920),
            dpi: 144,
            changeKind: WindowChangeKind.Location);

        CodexWindowState result = WindowStateDispatchPlanner.ResolveMoveSizeStarted(
            moveStart,
            latest,
            managedRestoreSuppliedBounds: false);

        Assert.Equal(latest.Bounds, result.Bounds);
        Assert.Equal(latest.Dpi, result.Dpi);
        Assert.Equal(WindowChangeKind.MoveSizeStarted, result.ChangeKind);
    }

    [Fact]
    public void ResolveMoveSizeStarted_DifferentWindow_KeepsMoveStartState()
    {
        CodexWindowState moveStart = State(
            handle: (nint)1,
            bounds: new PixelRect(100, 100, 1100, 800),
            changeKind: WindowChangeKind.MoveSizeStarted);
        CodexWindowState latest = State(
            handle: (nint)2,
            bounds: new PixelRect(180, 220, 1180, 920),
            changeKind: WindowChangeKind.Location);

        CodexWindowState result = WindowStateDispatchPlanner.ResolveMoveSizeStarted(
            moveStart,
            latest,
            managedRestoreSuppliedBounds: false);

        Assert.Same(moveStart, result);
    }

    [Fact]
    public void ResolveMoveSizeStarted_ReusedHandleWithNewLifetime_KeepsMoveStartState()
    {
        CodexWindowState moveStart = State(
            bounds: new PixelRect(100, 100, 1100, 800),
            changeKind: WindowChangeKind.MoveSizeStarted,
            processId: 101,
            processStartTimeUtcTicks: 1002);
        CodexWindowState staleLatest = State(
            bounds: new PixelRect(180, 220, 1180, 920),
            changeKind: WindowChangeKind.Location,
            processId: 101,
            processStartTimeUtcTicks: 1001);

        CodexWindowState result = WindowStateDispatchPlanner.ResolveMoveSizeStarted(
            moveStart,
            staleLatest,
            managedRestoreSuppliedBounds: false);

        Assert.Same(moveStart, result);
    }

    [Fact]
    public void ResolveMoveSizeStarted_ManagedRestoreBoundsTakePrecedence()
    {
        CodexWindowState restored = State(
            bounds: new PixelRect(90, 80, 1090, 780),
            changeKind: WindowChangeKind.MoveSizeStarted);
        CodexWindowState latest = State(
            bounds: new PixelRect(180, 220, 1180, 920),
            changeKind: WindowChangeKind.Location);

        CodexWindowState result = WindowStateDispatchPlanner.ResolveMoveSizeStarted(
            restored,
            latest,
            managedRestoreSuppliedBounds: true);

        Assert.Same(restored, result);
    }

    private static CodexWindowState State(
        nint? handle = null,
        PixelRect? bounds = null,
        uint dpi = 96,
        bool isVisible = true,
        bool isMinimized = false,
        bool isMaximized = false,
        WindowChangeKind changeKind = WindowChangeKind.Poll,
        uint processId = 0,
        long processStartTimeUtcTicks = 0) =>
        new(
            handle ?? (nint)1,
            bounds ?? new PixelRect(100, 100, 1100, 800),
            dpi,
            isVisible,
            isMinimized,
            @"C:\Program Files\WindowsApps\OpenAI.Codex\app\ChatGPT.exe",
            isMaximized,
            changeKind,
            processId,
            processStartTimeUtcTicks);
}

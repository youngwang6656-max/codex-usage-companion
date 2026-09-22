namespace CodexUsageCompanion.Windows;

public enum WindowStateDispatchDecision
{
    NativeOnly,
    Dispatcher,
}

public static class WindowStateDispatchPlanner
{
    public static WindowStateDispatchDecision Plan(
        CodexWindowState? previous,
        CodexWindowState current,
        CompanionVisibilityState visibility,
        bool nativeMoveSucceeded,
        CompanionLayoutMode previousLayout = CompanionLayoutMode.BottomAttached,
        CompanionLayoutMode currentLayout = CompanionLayoutMode.BottomAttached,
        bool dispatcherCaughtUp = true)
    {
        if (!nativeMoveSucceeded
            || !dispatcherCaughtUp
            || previous is null
            || previous.Lifetime != current.Lifetime
            || previousLayout != currentLayout
            || current.ChangeKind is not (
                WindowChangeKind.Location or WindowChangeKind.Poll)
            || visibility is not (
                CompanionVisibilityState.Expanded or CompanionVisibilityState.Collapsed)
            || !previous.IsVisible
            || previous.IsMinimized
            || !current.IsVisible
            || current.IsMinimized
            || previous.Bounds.Width != current.Bounds.Width
            || previous.Bounds.Height != current.Bounds.Height
            || previous.Dpi != current.Dpi
            || previous.IsMaximized != current.IsMaximized)
        {
            return WindowStateDispatchDecision.Dispatcher;
        }

        return WindowStateDispatchDecision.NativeOnly;
    }

    public static CodexWindowState ResolveMoveSizeStarted(
        CodexWindowState moveStart,
        CodexWindowState? latest,
        bool managedRestoreSuppliedBounds)
    {
        if (managedRestoreSuppliedBounds
            || latest is null
            || latest.Lifetime != moveStart.Lifetime)
        {
            return moveStart;
        }

        return latest with
        {
            ChangeKind = WindowChangeKind.MoveSizeStarted,
        };
    }
}

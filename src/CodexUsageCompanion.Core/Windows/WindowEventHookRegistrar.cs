using System.Runtime.InteropServices;

namespace CodexUsageCompanion.Windows;

public readonly record struct WindowEventHookTarget(
    uint ProcessId,
    long ProcessStartTimeUtcTicks);

public delegate void WindowEventCallback(
    nint hook,
    uint eventType,
    nint windowHandle,
    int objectId,
    int childId,
    uint eventThread,
    uint eventTime);

public interface IWindowEventHookDispatcher
{
    bool CheckAccess { get; }

    void Invoke(Action action);
}

public interface IWindowEventHookNative
{
    nint Install(
        WindowEventSubscription subscription,
        WindowEventCallback callback);

    bool Unhook(nint hook);
}

public sealed class SynchronizationContextWindowEventHookDispatcher
    : IWindowEventHookDispatcher
{
    private readonly SynchronizationContext _context;
    private readonly int _ownerThreadId;

    private SynchronizationContextWindowEventHookDispatcher(
        SynchronizationContext context,
        int ownerThreadId)
    {
        _context = context;
        _ownerThreadId = ownerThreadId;
    }

    public bool CheckAccess => Environment.CurrentManagedThreadId == _ownerThreadId;

    public static SynchronizationContextWindowEventHookDispatcher CaptureCurrent()
    {
        SynchronizationContext context = SynchronizationContext.Current
            ?? throw new InvalidOperationException(
                "WinEvent hooks must be started from a message-loop synchronization context.");
        return new SynchronizationContextWindowEventHookDispatcher(
            context,
            Environment.CurrentManagedThreadId);
    }

    public void Invoke(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (CheckAccess)
        {
            action();
            return;
        }

        _context.Send(static state => ((Action)state!).Invoke(), action);
    }
}

public sealed class Win32WindowEventHookNative : IWindowEventHookNative
{
    private const uint WineventOutOfContext = 0x0000;
    private const uint WineventSkipOwnProcess = 0x0002;

    public nint Install(
        WindowEventSubscription subscription,
        WindowEventCallback callback) =>
        SetWinEventHook(
            subscription.EventMin,
            subscription.EventMax,
            0,
            callback,
            subscription.ProcessId,
            0,
            WineventOutOfContext | WineventSkipOwnProcess);

    public bool Unhook(nint hook) => UnhookWinEvent(hook);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(
        uint eventMin,
        uint eventMax,
        nint eventHook,
        WindowEventCallback callback,
        uint processId,
        uint threadId,
        uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);
}

public sealed class WindowEventHookRegistrar : IDisposable
{
    private readonly IWindowEventHookDispatcher _dispatcher;
    private readonly IWindowEventHookNative _native;
    private readonly WindowEventCallback _callback;
    private readonly List<nint> _globalHooks = [];
    private readonly List<nint> _processHooks = [];
    private readonly Dictionary<nint, int> _unhookFailures = [];
    private ProcessHookBinding? _processBinding;
    private int _globalHooksHealthy;
    private int _possiblyOrphanedHooks;
    private int _disposeRequested;

    public WindowEventHookRegistrar(
        IWindowEventHookDispatcher dispatcher,
        IWindowEventHookNative native,
        WindowEventCallback callback)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _native = native ?? throw new ArgumentNullException(nameof(native));
        _callback = callback ?? throw new ArgumentNullException(nameof(callback));
    }

    public WindowEventHookTarget BoundProcessTarget =>
        Volatile.Read(ref _processBinding)?.Target ?? default;

    public bool ProcessHooksHealthy =>
        Volatile.Read(ref _processBinding)?.Healthy == true;

    public bool GlobalHooksHealthy => Volatile.Read(ref _globalHooksHealthy) != 0;

    public bool PossiblyOrphanedHooks =>
        Volatile.Read(ref _possiblyOrphanedHooks) != 0;

    public bool EnsureGlobalHooks(IReadOnlyList<WindowEventSubscription> subscriptions)
    {
        ObjectDisposedException.ThrowIf(IsDisposeRequested, this);
        ArgumentNullException.ThrowIfNull(subscriptions);
        if (GlobalHooksHealthy)
        {
            return true;
        }

        bool result = false;
        InvokeOnOwner(() =>
        {
            if (!IsDisposeRequested)
            {
                result = EnsureHooksCore(
                    _globalHooks,
                    subscriptions,
                    retainExisting: true);
                Volatile.Write(ref _globalHooksHealthy, result ? 1 : 0);
            }
        });
        return result;
    }

    public bool EnsureProcessHooks(WindowEventHookTarget target)
    {
        ObjectDisposedException.ThrowIf(IsDisposeRequested, this);
        ProcessHookBinding? binding = Volatile.Read(ref _processBinding);
        if (binding is { Healthy: true } && binding.Target == target)
        {
            return true;
        }

        bool result = false;
        InvokeOnOwner(() =>
        {
            if (!IsDisposeRequested)
            {
                result = EnsureProcessHooksCore(target);
            }
        });
        return result;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeRequested, 1) != 0)
        {
            return;
        }

        InvokeOnOwner(() =>
        {
            _ = TryUnhookAll(_processHooks);
            _ = TryUnhookAll(_processHooks);
            _ = TryUnhookAll(_globalHooks);
            _ = TryUnhookAll(_globalHooks);
            Volatile.Write(ref _globalHooksHealthy, 0);
            Volatile.Write(ref _processBinding, null);
        });
    }

    private bool EnsureProcessHooksCore(WindowEventHookTarget target)
    {
        ProcessHookBinding? binding = _processBinding;
        if (binding is { Healthy: true } && binding.Target == target)
        {
            return true;
        }

        WindowEventHookTarget previousTarget = binding?.Target ?? default;
        if (!TryUnhookAll(_processHooks))
        {
            Volatile.Write(
                ref _processBinding,
                new ProcessHookBinding(previousTarget, Healthy: false));
            return false;
        }

        if (target.ProcessId == 0)
        {
            Volatile.Write(
                ref _processBinding,
                new ProcessHookBinding(target, Healthy: true));
            return true;
        }

        IReadOnlyList<WindowEventSubscription> subscriptions =
            WindowEventSubscriptionPlanner.ForCodexProcess(target.ProcessId);
        if (!EnsureHooksCore(
                _processHooks,
                subscriptions,
                retainExisting: false))
        {
            Volatile.Write(ref _processBinding, null);
            return false;
        }

        Volatile.Write(
            ref _processBinding,
            new ProcessHookBinding(target, Healthy: true));
        return true;
    }

    private bool EnsureHooksCore(
        List<nint> hooks,
        IReadOnlyList<WindowEventSubscription> subscriptions,
        bool retainExisting)
    {
        if (retainExisting && hooks.Count == subscriptions.Count)
        {
            return true;
        }

        if (!TryUnhookAll(hooks))
        {
            return false;
        }

        foreach (WindowEventSubscription subscription in subscriptions)
        {
            nint hook = _native.Install(subscription, _callback);
            if (hook != 0)
            {
                hooks.Add(hook);
            }
        }

        if (hooks.Count == subscriptions.Count)
        {
            return true;
        }

        _ = TryUnhookAll(hooks);
        return false;
    }

    private bool TryUnhookAll(List<nint> hooks)
    {
        for (int index = hooks.Count - 1; index >= 0; index--)
        {
            if (_native.Unhook(hooks[index]))
            {
                _unhookFailures.Remove(hooks[index]);
                hooks.RemoveAt(index);
            }
            else
            {
                nint hook = hooks[index];
                int failures = _unhookFailures.GetValueOrDefault(hook) + 1;
                if (failures >= 2)
                {
                    Volatile.Write(ref _possiblyOrphanedHooks, 1);
                    _unhookFailures.Remove(hook);
                    hooks.RemoveAt(index);
                }
                else
                {
                    _unhookFailures[hook] = failures;
                }
            }
        }

        return hooks.Count == 0;
    }

    private void InvokeOnOwner(Action action)
    {
        if (_dispatcher.CheckAccess)
        {
            action();
        }
        else
        {
            _dispatcher.Invoke(action);
        }
    }

    private bool IsDisposeRequested => Volatile.Read(ref _disposeRequested) != 0;

    private sealed record ProcessHookBinding(
        WindowEventHookTarget Target,
        bool Healthy);
}

using System.Collections.Concurrent;
using CodexUsageCompanion.Windows;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class WindowEventHookRegistrarTests
{
    private static readonly WindowEventCallback Callback =
        (_, _, _, _, _, _, _) => { };

    [Fact]
    public void EnsureProcessHooks_MarshalsInstallAndRebindToOwnerThread()
    {
        var dispatcher = new FakeHookDispatcher();
        var native = new FakeWindowEventHookNative(dispatcher, [11, 12, 13, 21, 22, 23]);
        using var registrar = new WindowEventHookRegistrar(dispatcher, native, Callback);

        Assert.True(registrar.EnsureProcessHooks(new WindowEventHookTarget(101, 1001)));
        Assert.True(registrar.EnsureProcessHooks(new WindowEventHookTarget(202, 2002)));

        Assert.Equal(2, dispatcher.Invocations);
        Assert.All(native.InstallCalls, call => Assert.True(call.OnOwnerThread));
        Assert.All(native.UnhookCalls, call => Assert.True(call.OnOwnerThread));
        Assert.Equal(new WindowEventHookTarget(202, 2002), registrar.BoundProcessTarget);
        Assert.True(registrar.ProcessHooksHealthy);
    }

    [Fact]
    public void EnsureProcessHooks_SamePidWithNewGeneration_Rebinds()
    {
        var dispatcher = new FakeHookDispatcher();
        var native = new FakeWindowEventHookNative(dispatcher, [11, 12, 13, 21, 22, 23]);
        using var registrar = new WindowEventHookRegistrar(dispatcher, native, Callback);

        Assert.True(registrar.EnsureProcessHooks(new WindowEventHookTarget(101, 1001)));
        Assert.True(registrar.EnsureProcessHooks(new WindowEventHookTarget(101, 1002)));

        Assert.Equal(6, native.InstallCalls.Count);
        Assert.Equal(3, native.UnhookCalls.Count);
        Assert.Equal(new WindowEventHookTarget(101, 1002), registrar.BoundProcessTarget);
    }

    [Fact]
    public void EnsureProcessHooks_PartialInstallIsNotHealthyAndRetries()
    {
        var dispatcher = new FakeHookDispatcher();
        var native = new FakeWindowEventHookNative(dispatcher, [11, 0, 13, 21, 22, 23]);
        using var registrar = new WindowEventHookRegistrar(dispatcher, native, Callback);
        var target = new WindowEventHookTarget(101, 1001);

        Assert.False(registrar.EnsureProcessHooks(target));
        Assert.False(registrar.ProcessHooksHealthy);
        Assert.Equal(default, registrar.BoundProcessTarget);

        Assert.True(registrar.EnsureProcessHooks(target));

        Assert.True(registrar.ProcessHooksHealthy);
        Assert.Equal(target, registrar.BoundProcessTarget);
        Assert.Equal(6, native.InstallCalls.Count);
        Assert.Contains(native.UnhookCalls, call => call.Hook == 11);
        Assert.Contains(native.UnhookCalls, call => call.Hook == 13);
    }

    [Fact]
    public void EnsureProcessHooks_FailedUnhookIsRetainedAndRetriedBeforeRebind()
    {
        var dispatcher = new FakeHookDispatcher();
        var native = new FakeWindowEventHookNative(dispatcher, [11, 12, 13, 21, 22, 23]);
        native.UnhookOutcomes[11] = new Queue<bool>([false, true]);
        using var registrar = new WindowEventHookRegistrar(dispatcher, native, Callback);
        var first = new WindowEventHookTarget(101, 1001);
        var second = new WindowEventHookTarget(202, 2002);
        Assert.True(registrar.EnsureProcessHooks(first));

        Assert.False(registrar.EnsureProcessHooks(second));

        Assert.False(registrar.ProcessHooksHealthy);
        Assert.Equal(first, registrar.BoundProcessTarget);
        Assert.Equal(3, native.InstallCalls.Count);

        Assert.True(registrar.EnsureProcessHooks(second));

        Assert.Equal(6, native.InstallCalls.Count);
        Assert.Equal(2, native.UnhookCalls.Count(call => call.Hook == 11));
        Assert.Equal(second, registrar.BoundProcessTarget);
    }

    [Fact]
    public void EnsureProcessHooks_DisposeBeforeOwnerExecutionDoesNotInstall()
    {
        var dispatcher = new FakeHookDispatcher();
        var native = new FakeWindowEventHookNative(dispatcher, [11, 12, 13]);
        using var registrar = new WindowEventHookRegistrar(dispatcher, native, Callback);
        dispatcher.BeforeNextInvocation = registrar.Dispose;

        bool installed = registrar.EnsureProcessHooks(
            new WindowEventHookTarget(101, 1001));

        Assert.False(installed);
        Assert.Empty(native.InstallCalls);
        Assert.False(registrar.ProcessHooksHealthy);
    }

    [Fact]
    public void EnsureProcessHooks_PermanentlyFailedUnhookDoesNotBlockForever()
    {
        var dispatcher = new FakeHookDispatcher();
        var native = new FakeWindowEventHookNative(dispatcher, [11, 12, 13, 21, 22, 23]);
        native.AlwaysFailUnhooks.Add(11);
        using var registrar = new WindowEventHookRegistrar(dispatcher, native, Callback);
        Assert.True(registrar.EnsureProcessHooks(new WindowEventHookTarget(101, 1001)));

        Assert.False(registrar.EnsureProcessHooks(new WindowEventHookTarget(202, 2002)));
        Assert.True(registrar.EnsureProcessHooks(new WindowEventHookTarget(202, 2002)));

        Assert.True(registrar.ProcessHooksHealthy);
        Assert.True(registrar.PossiblyOrphanedHooks);
        Assert.Equal(new WindowEventHookTarget(202, 2002), registrar.BoundProcessTarget);
        Assert.Equal(2, native.UnhookCalls.Count(call => call.Hook == 11));
        Assert.Equal(6, native.InstallCalls.Count);
    }

    [Fact]
    public void EnsureGlobalHooks_FailedInstallRetries()
    {
        var dispatcher = new FakeHookDispatcher();
        var native = new FakeWindowEventHookNative(dispatcher, [0, 11]);
        using var registrar = new WindowEventHookRegistrar(dispatcher, native, Callback);
        IReadOnlyList<WindowEventSubscription> subscriptions =
            WindowEventSubscriptionPlanner.ForStartup();

        Assert.False(registrar.EnsureGlobalHooks(subscriptions));
        Assert.False(registrar.GlobalHooksHealthy);
        Assert.True(registrar.EnsureGlobalHooks(subscriptions));

        Assert.True(registrar.GlobalHooksHealthy);
        Assert.Equal(2, native.InstallCalls.Count);
    }

    [Fact]
    public void EnsureProcessHooks_FromWorkerUsesActualOwnerThread()
    {
        using var dispatcher = new DedicatedThreadHookDispatcher();
        var native = new FakeWindowEventHookNative(dispatcher, [11, 12, 13, 21, 22, 23]);
        using var registrar = new WindowEventHookRegistrar(dispatcher, native, Callback);
        int callerThreadId = Environment.CurrentManagedThreadId;

        Assert.True(registrar.EnsureProcessHooks(new WindowEventHookTarget(101, 1001)));
        Assert.True(registrar.EnsureProcessHooks(new WindowEventHookTarget(202, 2002)));

        Assert.NotEqual(callerThreadId, dispatcher.OwnerThreadId);
        Assert.All(
            native.InstallCalls,
            call => Assert.Equal(dispatcher.OwnerThreadId, call.ThreadId));
        Assert.All(
            native.UnhookCalls,
            call => Assert.Equal(dispatcher.OwnerThreadId, call.ThreadId));
    }

    private sealed class FakeHookDispatcher : IWindowEventHookDispatcher
    {
        public bool CheckAccess { get; private set; }

        public int Invocations { get; private set; }

        public Action? BeforeNextInvocation { get; set; }

        public void Invoke(Action action)
        {
            Action? before = BeforeNextInvocation;
            BeforeNextInvocation = null;
            before?.Invoke();
            Invocations++;
            bool previous = CheckAccess;
            CheckAccess = true;
            try
            {
                action();
            }
            finally
            {
                CheckAccess = previous;
            }
        }
    }

    private sealed class FakeWindowEventHookNative : IWindowEventHookNative
    {
        private readonly IWindowEventHookDispatcher _dispatcher;
        private readonly Queue<nint> _installResults;

        public FakeWindowEventHookNative(
            IWindowEventHookDispatcher dispatcher,
            IEnumerable<nint> installResults)
        {
            _dispatcher = dispatcher;
            _installResults = new Queue<nint>(installResults);
        }

        public List<(
            WindowEventSubscription Subscription,
            bool OnOwnerThread,
            int ThreadId)> InstallCalls { get; } = [];

        public List<(nint Hook, bool OnOwnerThread, int ThreadId)> UnhookCalls { get; } = [];

        public Dictionary<nint, Queue<bool>> UnhookOutcomes { get; } = [];

        public HashSet<nint> AlwaysFailUnhooks { get; } = [];

        public nint Install(
            WindowEventSubscription subscription,
            WindowEventCallback callback)
        {
            InstallCalls.Add((
                subscription,
                _dispatcher.CheckAccess,
                Environment.CurrentManagedThreadId));
            return _installResults.Count == 0 ? 0 : _installResults.Dequeue();
        }

        public bool Unhook(nint hook)
        {
            UnhookCalls.Add((
                hook,
                _dispatcher.CheckAccess,
                Environment.CurrentManagedThreadId));
            return !AlwaysFailUnhooks.Contains(hook)
                && (!UnhookOutcomes.TryGetValue(hook, out Queue<bool>? outcomes)
                || outcomes.Count == 0
                || outcomes.Dequeue());
        }
    }

    private sealed class DedicatedThreadHookDispatcher :
        IWindowEventHookDispatcher,
        IDisposable
    {
        private readonly BlockingCollection<WorkItem> _queue = [];
        private readonly ManualResetEventSlim _started = new();
        private readonly Thread _thread;

        public DedicatedThreadHookDispatcher()
        {
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "WinEvent hook test owner",
            };
            _thread.Start();
            _started.Wait();
        }

        public int OwnerThreadId { get; private set; }

        public bool CheckAccess =>
            Environment.CurrentManagedThreadId == OwnerThreadId;

        public void Invoke(Action action)
        {
            if (CheckAccess)
            {
                action();
                return;
            }

            using var completed = new ManualResetEventSlim();
            var item = new WorkItem(action, completed);
            _queue.Add(item);
            completed.Wait();
            if (item.Exception is not null)
            {
                throw new InvalidOperationException(
                    "Owner-thread test action failed.",
                    item.Exception);
            }
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            _thread.Join();
            _queue.Dispose();
            _started.Dispose();
        }

        private void Run()
        {
            OwnerThreadId = Environment.CurrentManagedThreadId;
            _started.Set();
            foreach (WorkItem item in _queue.GetConsumingEnumerable())
            {
                try
                {
                    item.Action();
                }
                catch (Exception exception)
                {
                    item.Exception = exception;
                }
                finally
                {
                    item.Completed.Set();
                }
            }
        }

        private sealed record WorkItem(
            Action Action,
            ManualResetEventSlim Completed)
        {
            public Exception? Exception { get; set; }
        }
    }
}

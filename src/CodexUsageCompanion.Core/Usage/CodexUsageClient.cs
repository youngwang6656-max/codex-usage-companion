using CodexUsageCompanion.Protocol;

namespace CodexUsageCompanion.Usage;

public sealed class CodexUsageClient : ICodexUsageClient
{
    private readonly ICodexAppServerSession _session;
    private readonly IClock _clock;
    private readonly TimeSpan _refreshInterval;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _pollingTask;
    private readonly object _accountGate = new();
    private int _accountVersion;
    private WindowDurations _durations;
    private bool _hasSuccessfulSnapshot;
    private bool _disposed;

    public CodexUsageClient(
        ICodexAppServerSession session,
        IClock clock,
        TimeSpan refreshInterval)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _refreshInterval = refreshInterval > TimeSpan.Zero
            ? refreshInterval
            : throw new ArgumentOutOfRangeException(nameof(refreshInterval));
        CurrentSnapshot = EmptySnapshot(SyncState.Syncing, _clock.Now);
    }

    public event EventHandler<UsageSnapshot>? SnapshotChanged;

    public UsageSnapshot CurrentSnapshot { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.RateLimitsUpdated += OnRateLimitsUpdated;
        _session.AccountUpdated += OnAccountUpdated;

        try
        {
            await _session.StartAsync(cancellationToken).ConfigureAwait(false);
            await RefreshAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            Publish(EmptySnapshot(SyncState.Offline, _clock.Now) with
            {
                Problem = Cause(e) == SyncProblem.CliMissing ? SyncProblem.CliMissing : SyncProblem.CliStart,
            }, _accountVersion);
        }

        _pollingTask ??= PollAsync(_lifetime.Token);
    }

    public Task RefreshAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ReadUsageAsync(Volatile.Read(ref _accountVersion), null, cancellationToken);
    }

    private async Task ReadUsageAsync(int version, string? notifiedPlan, CancellationToken cancellationToken)
    {
        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? accountPlan = notifiedPlan;
        try
        {
            if (version != Volatile.Read(ref _accountVersion)) return;

            if (notifiedPlan is null)
            {
                AccountResult account = CodexProtocolParser.ParseAccount(
                    await _session.ReadAccountAsync(cancellationToken).ConfigureAwait(false));
                if (version != Volatile.Read(ref _accountVersion)) return;
                if (account.AuthenticationRequired)
                {
                    Publish(UsageFreshness.AuthenticationRequired(CurrentSnapshot, _clock.Now), version);
                    return;
                }

                accountPlan = account.PlanType;
            }

            RateLimitsResult limits = CodexProtocolParser.ParseRateLimits(
                await _session.ReadRateLimitsAsync(cancellationToken).ConfigureAwait(false));

            UsageSnapshot snapshot = UsageProjection.Create(
                UsageProjection.GetPlanLabel(limits.PlanType) is null ? accountPlan : limits.PlanType,
                limits.Windows,
                limits.AvailableResetCount,
                _clock.Now,
                limits.Credits);

            Publish(snapshot, version, limits.Durations);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            string? plan = UsageProjection.GetPlanLabel(accountPlan);
            UsageSnapshot previous = CurrentSnapshot;
            bool samePlan = plan is null || previous.PlanLabel == plan;
            UsageSnapshot failed = _hasSuccessfulSnapshot && samePlan
                ? UsageFreshness.OnConnectionFailure(previous, _clock.Now)
                : EmptySnapshot(SyncState.Offline, _clock.Now) with { PlanLabel = plan ?? previous.PlanLabel };
            Publish(failed with { Problem = Cause(e) }, version);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private static SyncProblem Cause(Exception e) => e switch
    {
        FileNotFoundException or DirectoryNotFoundException => SyncProblem.CliMissing,
        System.ComponentModel.Win32Exception { NativeErrorCode: 2 or 3 } => SyncProblem.CliMissing,
        System.ComponentModel.Win32Exception or UnauthorizedAccessException or BadImageFormatException
            => SyncProblem.CliStart,
        _ => SyncProblem.Service,
    };

    public async ValueTask DisposeAsync()
    {
        lock (_accountGate)
        {
            if (_disposed) return;
            _disposed = true;
        }

        _session.RateLimitsUpdated -= OnRateLimitsUpdated;
        _session.AccountUpdated -= OnAccountUpdated;
        _lifetime.Cancel();

        if (_pollingTask is not null)
        {
            try
            {
                await _pollingTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        // Drain any notification-triggered read before disposing the session and semaphore.
        await _refreshLock.WaitAsync().ConfigureAwait(false);
        await _session.DisposeAsync().ConfigureAwait(false);
        _lifetime.Dispose();
        _refreshLock.Dispose();
    }

    private async Task PollAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_refreshInterval);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            await ReadUsageAsync(Volatile.Read(ref _accountVersion), null, cancellationToken).ConfigureAwait(false);
        }
    }

    private async void OnRateLimitsUpdated(object? sender, string notificationJson)
    {
        int version;
        CancellationToken token;
        lock (_accountGate)
        {
            if (_disposed) return;
            version = _accountVersion;
            token = _lifetime.Token;
        }

        try
        {
            await _refreshLock.WaitAsync(token).ConfigureAwait(false);
            try
            {
                WindowDurations previous;
                lock (_accountGate)
                {
                    if (version != _accountVersion || CurrentSnapshot.State == SyncState.AuthenticationRequired) return;
                    previous = _durations;
                }
                RateLimitsResult limits = CodexProtocolParser.ParseRateLimits(notificationJson, previous);
                bool hasUpdate = limits.Windows.Count > 0
                    || limits.Credits is not null
                    || limits.AvailableResetCount.HasValue
                    || !string.IsNullOrWhiteSpace(limits.PlanType);
                if (!hasUpdate)
                {
                    return;
                }

                UsageSnapshot current = CurrentSnapshot;
                bool planChanged = UsageProjection.GetPlanLabel(limits.PlanType) is string label
                    && label != current.PlanLabel;
                if (planChanged)
                {
                    limits = CodexProtocolParser.ParseRateLimits(notificationJson);
                }

                UsageSnapshot projected = UsageProjection.Create(
                    limits.PlanType,
                    limits.Windows,
                    limits.AvailableResetCount,
                    _clock.Now,
                    limits.Credits);
                if (planChanged)
                {
                    Publish(projected, version, limits.Durations);
                    return;
                }

                UsageSnapshot merged = projected with
                {
                    PlanLabel = projected.PlanLabel ?? current.PlanLabel,
                    Credits = projected.Credits ?? current.Credits,
                    RemainingPercent = projected.RemainingPercent ?? current.RemainingPercent,
                    ResetsAt = projected.ResetsAt ?? current.ResetsAt,
                    FiveHourLimit = MergeLimit(
                        current.FiveHourLimit,
                        projected.FiveHourLimit),
                    AvailableResetCount = projected.AvailableResetCount
                        ?? current.AvailableResetCount,
                };

                Publish(merged, version, limits.Durations);
            }
            finally
            {
                _refreshLock.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ProtocolException)
        {
        }
    }

    private async void OnAccountUpdated(object? sender, string? planType)
    {
        int version;
        CancellationToken token;
        lock (_accountGate)
        {
            if (_disposed) return;
            version = ++_accountVersion;
            _hasSuccessfulSnapshot = false;
            _durations = default;
            token = _lifetime.Token;
            if (string.IsNullOrWhiteSpace(planType))
            {
                Publish(UsageFreshness.AuthenticationRequired(CurrentSnapshot, _clock.Now), version);
                return;
            }

            // Account notifications carry no identity. Even a same-tier switch invalidates old balances.
            Publish(EmptySnapshot(SyncState.Syncing, _clock.Now) with
            {
                PlanLabel = UsageProjection.GetPlanLabel(planType),
            }, version);
        }

        try
        {
            await ReadUsageAsync(version, planType, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    private void Publish(UsageSnapshot snapshot, int version, WindowDurations durations = default)
    {
        lock (_accountGate)
        {
            // A slow read from the previous account must never undo a logout or account switch.
            if (_disposed || version != _accountVersion) return;
            if (snapshot.State != SyncState.Syncing)
            {
                _hasSuccessfulSnapshot = snapshot.State == SyncState.Synced;
                _durations = durations;
            }

            CurrentSnapshot = snapshot;
            SnapshotChanged?.Invoke(this, snapshot);
        }
    }

    private static UsageLimitSnapshot MergeLimit(
        UsageLimitSnapshot current,
        UsageLimitSnapshot update) =>
        new(
            update.RemainingPercent ?? current.RemainingPercent,
            update.ResetsAt ?? current.ResetsAt);

    private static UsageSnapshot EmptySnapshot(SyncState state, DateTimeOffset now) =>
        new(null, null, null, null, state, now);
}

using CodexUsageCompanion.Protocol;

namespace CodexUsageCompanion.Usage;

public sealed class CodexUsageClient : ICodexUsageClient
{
    private static readonly int[] RetrySeconds = [5, 15, 30];
    private readonly ICodexAppServerSession _session;
    private readonly IClock _clock;
    private readonly TimeSpan _refreshInterval;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ITimer _pollTimer;
    private readonly ITimer _expiryTimer;
    private int _retryIndex;
    private int _pollGeneration;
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
        _pollTimer = clock.CreateTimer(Poll);
        _expiryTimer = clock.CreateTimer(ExpireReading);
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
    }

    public Task RefreshAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ReadUsageAsync(Volatile.Read(ref _accountVersion), null, cancellationToken);
    }

    private async Task ReadUsageAsync(int version, string? notifiedPlan, CancellationToken cancellationToken)
    {
        int generation = Volatile.Read(ref _pollGeneration);
        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? accountPlan = notifiedPlan;
        try
        {
            if (version != Volatile.Read(ref _accountVersion)) return;
            // A concurrent read already published its result and scheduled the next
            // poll. Do not drain a backlog of identical foreground/timer reads.
            if (notifiedPlan is null && generation != Volatile.Read(ref _pollGeneration)) return;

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
        TimeoutException or CodexAppServerException { Failure: AppServerFailure.Timeout } => SyncProblem.Timeout,
        IOException or CodexAppServerException { Failure: AppServerFailure.Connection } => SyncProblem.Connection,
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
        await _pollTimer.DisposeAsync().ConfigureAwait(false);
        await _expiryTimer.DisposeAsync().ConfigureAwait(false);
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

    private void Poll(object? state)
    {
        lock (_accountGate)
        {
            if (_disposed) return;
            _pollingTask = ReadUsageAsync(_accountVersion, null, _lifetime.Token);
        }
    }

    private void SchedulePoll(SyncProblem problem)
    {
        // One outstanding timer. The delay starts after the completed request,
        // so a slow CLI cannot accumulate missed ticks during an outage.
        TimeSpan delay = _refreshInterval;
        Interlocked.Increment(ref _pollGeneration);
        if (problem is not (SyncProblem.Timeout or SyncProblem.Connection)) _retryIndex = 0;
        else if (_retryIndex < RetrySeconds.Length)
        {
            var retry = TimeSpan.FromSeconds(RetrySeconds[_retryIndex++]);
            if (retry < delay) delay = retry;
        }
        _pollTimer.Change(delay, Timeout.InfiniteTimeSpan);
    }

    private void ExpireReading(object? state)
    {
        lock (_accountGate)
        {
            if (_disposed || !_hasSuccessfulSnapshot || CurrentSnapshot.State != SyncState.Syncing) return;
            var expired = UsageFreshness.OnConnectionFailure(CurrentSnapshot, _clock.Now);
            Publish(expired, _accountVersion, schedulePoll: false);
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
                if (current.Problem != SyncProblem.None)
                {
                    // A sparse push cannot renew earlier readings after a failed
                    // poll. Only use fresh fields and keep retrying for missing data.
                    if (limits.Windows.Count == 0)
                    {
                        if (planChanged)
                            Publish(EmptySnapshot(SyncState.Offline, _clock.Now) with
                            {
                                PlanLabel = projected.PlanLabel,
                                Problem = current.Problem,
                            }, version, schedulePoll: false);
                        return;
                    }
                    Publish(projected with { PlanLabel = projected.PlanLabel ?? current.PlanLabel },
                        version, limits.Durations, schedulePoll: false);
                    return;
                }
                if (planChanged)
                {
                    Publish(projected, version, limits.Durations, schedulePoll: false);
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

                Publish(merged, version, limits.Durations, schedulePoll: false);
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

    private void Publish(UsageSnapshot snapshot, int version, WindowDurations durations = default,
        bool schedulePoll = true)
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

            // Ordinary pushes should not postpone the next account check. A
            // successful recovery does cancel the shorter retry deadline.
            if (schedulePoll || (snapshot.State == SyncState.Synced && _retryIndex != 0))
                SchedulePoll(snapshot.Problem);
            TimeSpan expiry = Timeout.InfiniteTimeSpan;
            if (_hasSuccessfulSnapshot && snapshot.State == SyncState.Syncing)
            {
                var remaining = UsageFreshness.StaleAfter - (_clock.Now - snapshot.UpdatedAt);
                expiry = TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(remaining.TotalMilliseconds)));
            }
            _expiryTimer.Change(expiry, Timeout.InfiniteTimeSpan);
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

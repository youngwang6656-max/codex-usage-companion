using CodexUsageCompanion.Protocol;
using CodexUsageCompanion.Usage;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class CodexUsageClientTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task StartAsync_InitializesSessionAndPublishesCombinedSnapshot()
    {
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        UsageSnapshot? observed = null;
        client.SnapshotChanged += (_, snapshot) => observed = snapshot;

        await client.StartAsync(CancellationToken.None);

        Assert.True(session.Started);
        Assert.Equal(1, session.AccountReads);
        Assert.Equal(1, session.RateLimitReads);
        Assert.NotNull(observed);
        Assert.Equal("Plus", observed.PlanLabel);
        Assert.Equal(46, observed.RemainingPercent);
        Assert.Equal(1, observed.AvailableResetCount);
        Assert.Equal(SyncState.Synced, observed.State);
    }

    [Fact]
    public async Task RateLimitNotification_UpdatesSnapshotWithoutRefetching()
    {
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(CancellationToken.None);
        var refreshed = new TaskCompletionSource<UsageSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.RemainingPercent == 40)
            {
                refreshed.TrySetResult(snapshot);
            }
        };

        session.NotifyRateLimitsUpdated(FakeSession.RateLimitsNotificationJsonFor(usedPercent: 60));
        UsageSnapshot result = await refreshed.Task.WaitAsync(
            TimeSpan.FromSeconds(2),
            TestContext.Current.CancellationToken);

        Assert.Equal(1, session.AccountReads);
        Assert.Equal(1, session.RateLimitReads);
        Assert.Equal("Plus", result.PlanLabel);
        Assert.Equal(40, result.RemainingPercent);
        Assert.Equal(80, result.FiveHourLimit.RemainingPercent);
        Assert.Equal(Now.AddHours(2), result.FiveHourLimit.ResetsAt);
        Assert.Equal(1, result.AvailableResetCount);
    }

    [Fact]
    public async Task FiveHourOnlyNotification_PreservesWeeklyAndMissingResetWithoutRefetching()
    {
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        var refreshed = new TaskCompletionSource<UsageSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.FiveHourLimit.RemainingPercent == 65)
            {
                refreshed.TrySetResult(snapshot);
            }
        };

        session.NotifyRateLimitsUpdated(FakeSession.FiveHourOnlyNotificationJsonFor(usedPercent: 35));
        UsageSnapshot result = await refreshed.Task.WaitAsync(
            TimeSpan.FromSeconds(2),
            TestContext.Current.CancellationToken);

        Assert.Equal(1, session.AccountReads);
        Assert.Equal(1, session.RateLimitReads);
        Assert.Equal(46, result.WeeklyLimit.RemainingPercent);
        Assert.Equal(Now.AddDays(7), result.WeeklyLimit.ResetsAt);
        Assert.Equal(65, result.FiveHourLimit.RemainingPercent);
        Assert.Equal(Now.AddHours(2), result.FiveHourLimit.ResetsAt);
        Assert.Equal(1, result.AvailableResetCount);
    }

    [Fact]
    public async Task StartAsync_PublishesAuthenticationRequiredWhenAccountIsMissing()
    {
        var session = new FakeSession { AccountJson = "{\"account\":null}" };
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        UsageSnapshot? observed = null;
        client.SnapshotChanged += (_, snapshot) => observed = snapshot;

        await client.StartAsync(CancellationToken.None);

        Assert.NotNull(observed);
        Assert.Equal(SyncState.AuthenticationRequired, observed.State);
        Assert.Equal(0, session.RateLimitReads);
    }

    [Fact]
    public async Task RateLimitPlanType_TakesPriorityOverStaleAccountPlan()
    {
        var session = new FakeSession
        {
            AccountJson = "{\"account\":{\"type\":\"chatgpt\",\"planType\":\"free\"}}",
            RateLimitsJson = FakeSession.RateLimitsJsonFor(54, planType: "plus"),
        };
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));

        await client.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Plus", client.CurrentSnapshot.PlanLabel);
    }

    [Fact]
    public async Task AccountUpdated_ImmediatelyReplacesConfirmedStalePlan()
    {
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);

        session.NotifyAccountUpdated("pro");

        Assert.Equal("Pro", client.CurrentSnapshot.PlanLabel);
    }

    [Fact]
    public async Task Refresh_UsesCurrentAccountWhenUsagePlanIsUnknownAndForgetsOldNotification()
    {
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        session.NotifyAccountUpdated("prolite");
        Assert.Equal("Pro Lite", client.CurrentSnapshot.PlanLabel);

        session.RateLimitsJson = FakeSession.RateLimitsJsonFor(30, "unknown");
        await client.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Plus", client.CurrentSnapshot.PlanLabel);
        session.RateLimitsJson = FakeSession.RateLimitsJsonFor(30);
        await client.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Plus", client.CurrentSnapshot.PlanLabel);
    }

    [Fact]
    public async Task NewPlanInSparseUpdate_ClearsUnrelatedValuesAndIgnoresOtherBuckets()
    {
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        session.NotifyRateLimitsUpdated("""{"rateLimits":{"limitId":"other","planType":"free","primary":{"usedPercent":100}}}""");
        Assert.Equal("Plus", client.CurrentSnapshot.PlanLabel);
        session.NotifyRateLimitsUpdated("""{"rateLimits":{"planType":"prolite","primary":{"usedPercent":15,"windowDurationMins":10080}}}""");
        Assert.Equal("Pro Lite", client.CurrentSnapshot.PlanLabel);
        Assert.Equal(85, client.CurrentSnapshot.RemainingPercent);
        Assert.Null(client.CurrentSnapshot.ResetsAt);
        Assert.Null(client.CurrentSnapshot.AvailableResetCount);
        Assert.Null(client.CurrentSnapshot.FiveHourLimit.RemainingPercent);
        session.NotifyRateLimitsUpdated("""{"rateLimits":{"planType":"plus","credits":{"balance":"230"}}}""");
        Assert.Null(client.CurrentSnapshot.RemainingPercent);
        Assert.Null(client.CurrentSnapshot.FiveHourLimit.RemainingPercent);
    }

    [Fact]
    public async Task SparsePrimary_UsesLastConfirmedWeeklyPeriodUntilAccountChanges()
    {
        var session = new FakeSession
        {
            RateLimitsJson = """{"rateLimits":{"planType":"prolite","primary":{"usedPercent":12,"windowDurationMins":10080}}}""",
        };
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        session.NotifyRateLimitsUpdated("""{"rateLimits":{"credits":{"balance":"42"}}}""");
        session.NotifyRateLimitsUpdated("""{"rateLimits":{"primary":{"usedPercent":39}}}""");
        Assert.Equal(61, client.CurrentSnapshot.RemainingPercent);
        Assert.Null(client.CurrentSnapshot.FiveHourLimit.RemainingPercent);
        session.NotifyRateLimitsUpdated("""{"rateLimits":{"planType":"plus","primary":{"usedPercent":60}}}""");
        Assert.Null(client.CurrentSnapshot.RemainingPercent);
        Assert.Equal(40, client.CurrentSnapshot.FiveHourLimit.RemainingPercent);
        Assert.Null(client.CurrentSnapshot.Credits);
    }

    [Fact]
    public async Task FailedUsageRead_WithNewAccountPlan_KeepsPlanOnly()
    {
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        session.AccountJson = """{"account":{"type":"chatgpt","planType":"prolite"}}""";
        session.RateLimitsJson = "invalid";
        await client.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SyncState.Offline, client.CurrentSnapshot.State);
        Assert.Equal("Pro Lite", client.CurrentSnapshot.PlanLabel);
        Assert.Null(client.CurrentSnapshot.FiveHourLimit.RemainingPercent);
        Assert.Null(client.CurrentSnapshot.RemainingPercent);
    }

    [Fact]
    public async Task AccountChange_RefreshesWindowsWithoutWaitingForPoll()
    {
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        session.RateLimitsJson = """{"rateLimits":{"primary":{"usedPercent":15,"windowDurationMins":10080}}}""";
        session.NotifyAccountUpdated("prolite");
        Assert.Equal("Pro Lite", client.CurrentSnapshot.PlanLabel);
        Assert.Equal(85, client.CurrentSnapshot.RemainingPercent);
        Assert.Null(client.CurrentSnapshot.FiveHourLimit.RemainingPercent);
        session.RateLimitsJson = FakeSession.RateLimitsJsonFor(22);
        session.NotifyAccountUpdated("plus");
        Assert.Equal("Plus", client.CurrentSnapshot.PlanLabel);
        Assert.Equal(80, client.CurrentSnapshot.FiveHourLimit.RemainingPercent);
    }

    [Fact]
    public async Task SignOutDuringRefresh_DoesNotRestorePreviousUsage()
    {
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        session.PendingLimits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task refresh = client.RefreshAsync(TestContext.Current.CancellationToken);
        session.NotifyAccountUpdated(null);
        session.PendingLimits.SetResult(FakeSession.RateLimitsJsonFor(10, "pro"));
        await refresh;
        session.NotifyRateLimitsUpdated(FakeSession.FiveHourOnlyNotificationJsonFor(90));
        Assert.Equal(SyncState.AuthenticationRequired, client.CurrentSnapshot.State);
        Assert.Null(client.CurrentSnapshot.PlanLabel);
        Assert.Null(client.CurrentSnapshot.FiveHourLimit.RemainingPercent);
    }

    [Fact]
    public async Task AccountUpdatedWithNoPlan_ClearsStaleDataAsAuthenticationRequired()
    {
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);

        session.NotifyAccountUpdated(null);

        Assert.Equal(SyncState.AuthenticationRequired, client.CurrentSnapshot.State);
        Assert.Null(client.CurrentSnapshot.PlanLabel);
        Assert.Null(client.CurrentSnapshot.RemainingPercent);
    }

    [Fact]
    public async Task CreditOnlyNotificationUpdatesBalanceAndSparseNotificationPreservesItWithoutRpc()
    {
        var session = new FakeSession
        {
            RateLimitsJson = "{\"rateLimits\":{\"credits\":{\"balance\":\"250\",\"hasCredits\":true,\"unlimited\":false}}}",
        };
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        Assert.Equal("250", client.CurrentSnapshot.Credits?.Balance);
        session.NotifyRateLimitsUpdated("{\"rateLimits\":{\"credits\":{\"balance\":\"200\",\"hasCredits\":true,\"unlimited\":false}}}");
        Assert.Equal("200", client.CurrentSnapshot.Credits?.Balance);
        session.NotifyRateLimitsUpdated(FakeSession.FiveHourOnlyNotificationJsonFor(35));
        Assert.Equal("200", client.CurrentSnapshot.Credits?.Balance);
        Assert.Equal(1, session.AccountReads);
        Assert.Equal(1, session.RateLimitReads);
        session.NotifyRateLimitsUpdated("{\"rateLimits\":{\"credits\":null}}");
        Assert.Null(client.CurrentSnapshot.Credits?.Balance);
    }

    [Fact]
    public async Task StartupFailureIsNotOverwrittenByAnAccountRead()
    {
        var session = new FakeSession { StartError = new System.ComponentModel.Win32Exception(5) };
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, session.AccountReads);
        Assert.Equal(SyncProblem.CliStart, client.CurrentSnapshot.Problem);
        session.StartError = null;
        await client.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SyncState.Synced, client.CurrentSnapshot.State);
        Assert.Equal(SyncProblem.None, client.CurrentSnapshot.Problem);
    }

    [Theory]
    [InlineData("{}", SyncProblem.Service)]
    [InlineData("{\"account\":null,\"requiresOpenaiAuth\":false}", SyncProblem.Service)]
    [InlineData("{\"account\":null}", SyncProblem.None)]
    public async Task OnlyExplicitMissingAccountRequiresSignIn(string json, SyncProblem problem)
    {
        var session = new FakeSession { AccountJson = json };
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromHours(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        Assert.Equal(problem, client.CurrentSnapshot.Problem);
        Assert.Equal(problem == SyncProblem.None ? SyncState.AuthenticationRequired : SyncState.Offline,
            client.CurrentSnapshot.State);
    }

    [Theory]
    [InlineData(true, "Codex app-server request timed out.")]
    [InlineData(false, "operation timed out")]
    public async Task TimeoutIsVisibleWithoutSuggestingLoginOrPublishingInventedUsage(
        bool accountRead, string error)
    {
        var failure = new CodexAppServerException(error);
        var session = new FakeSession();
        if (accountRead) session.AccountError = failure;
        else session.LimitsError = failure;
        await using var client = new CodexUsageClient(session, new FixedClock(Now), TimeSpan.FromMinutes(1));

        await client.StartAsync(TestContext.Current.CancellationToken);

        var display = UsageDisplayModel.FromSnapshot(client.CurrentSnapshot, TimeZoneInfo.Utc);
        Assert.Equal("连接超时，自动重试", display.StatusText);
        Assert.Equal(SyncState.Offline, client.CurrentSnapshot.State);
        Assert.False(display.IsSynced);
        Assert.False(display.IsWeeklyProgressKnown);
        Assert.False(display.IsFiveHourProgressKnown);
        Assert.Equal(accountRead ? null : "Plus", display.PlanText);
    }

    [Fact]
    public async Task ShortOutageLabelsPreviousReadingWithoutRenewingOrLosingIt()
    {
        var session = new FakeSession();
        var clock = new FixedClock(Now);
        await using var client = new CodexUsageClient(session, clock, TimeSpan.FromMinutes(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        session.LimitsError = new TimeoutException();
        clock.Now = Now.AddMinutes(4);
        await client.RefreshAsync(TestContext.Current.CancellationToken);

        var display = UsageDisplayModel.FromSnapshot(client.CurrentSnapshot, TimeZoneInfo.Utc);
        Assert.False(display.IsSynced);
        Assert.Equal("上次 08:00 · 重试中", display.StatusText);
        Assert.Equal("46%", display.WeeklyPercentText);
        Assert.Equal(Now, client.CurrentSnapshot.UpdatedAt);

        clock.Now = Now.AddMinutes(5);
        await client.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SyncState.Offline, client.CurrentSnapshot.State);
        Assert.Null(client.CurrentSnapshot.RemainingPercent);
        Assert.Null(client.CurrentSnapshot.AvailableResetCount);

        session.LimitsError = null;
        session.RateLimitsJson = FakeSession.RateLimitsJsonFor(69);
        await client.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SyncProblem.None, client.CurrentSnapshot.Problem);
        Assert.Equal(SyncState.Synced, client.CurrentSnapshot.State);
        Assert.Equal(31, client.CurrentSnapshot.RemainingPercent);
    }

    [Fact]
    public async Task ColdTimeoutBacksOffAndRecoversWithoutWaitingForForegroundOrManualRefresh()
    {
        var clock = new FixedClock(Now);
        var session = new FakeSession { AccountError = new TimeoutException() };
        await using var client = new CodexUsageClient(session, clock, TimeSpan.FromMinutes(1));
        await client.StartAsync(TestContext.Current.CancellationToken);

        int reads = 1;
        foreach (int delay in new[] { 5, 15, 30, 60, 60 })
        {
            clock.AdvanceSeconds(delay - 1);
            Assert.Equal(reads, session.AccountReads);
            clock.AdvanceSeconds(1);
            Assert.Equal(++reads, session.AccountReads);
            Assert.Equal(SyncState.Offline, client.CurrentSnapshot.State);
        }
        session.AccountError = null;
        clock.AdvanceSeconds(60);
        Assert.Equal(SyncState.Synced, client.CurrentSnapshot.State);
        Assert.Equal(46, client.CurrentSnapshot.RemainingPercent);
        Assert.Equal(1, session.RateLimitReads);

        session.LimitsError = new TimeoutException();
        clock.AdvanceSeconds(59);
        Assert.Equal(SyncState.Synced, client.CurrentSnapshot.State);
        clock.AdvanceSeconds(1);
        Assert.Equal(SyncState.Syncing, client.CurrentSnapshot.State);
        session.LimitsError = null;
        session.RateLimitsJson = FakeSession.RateLimitsJsonFor(73);
        clock.AdvanceSeconds(5);
        Assert.Equal(27, client.CurrentSnapshot.RemainingPercent);
        Assert.Equal(SyncState.Synced, client.CurrentSnapshot.State);
    }

    [Fact]
    public async Task ForegroundTimeoutReplacesOldPollAndDoesNotRunAgainAfterRecovery()
    {
        var clock = new FixedClock(Now);
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, clock, TimeSpan.FromMinutes(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        clock.AdvanceSeconds(58);
        session.LimitsError = new TimeoutException();
        await client.RefreshAsync(TestContext.Current.CancellationToken);
        session.LimitsError = null;
        session.RateLimitsJson = FakeSession.RateLimitsJsonFor(18);
        clock.AdvanceSeconds(4);
        Assert.Equal(46, client.CurrentSnapshot.RemainingPercent);
        clock.AdvanceSeconds(1);
        Assert.Equal(82, client.CurrentSnapshot.RemainingPercent);
        Assert.Equal(3, session.AccountReads);
        clock.AdvanceSeconds(59);
        Assert.Equal(3, session.AccountReads);
        clock.AdvanceSeconds(1);
        Assert.Equal(4, session.AccountReads);
    }

    [Fact]
    public async Task TimeoutRetryIsCancelledByLogoutAndDisposal()
    {
        var clock = new FixedClock(Now);
        var session = new FakeSession { LimitsError = new TimeoutException() };
        await using var client = new CodexUsageClient(session, clock, TimeSpan.FromMinutes(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        clock.AdvanceSeconds(5);
        Assert.Equal(2, session.RateLimitReads);
        session.LimitsError = null;
        session.NotifyAccountUpdated(null);
        clock.AdvanceSeconds(30);
        Assert.Equal(SyncState.AuthenticationRequired, client.CurrentSnapshot.State);
        Assert.Null(client.CurrentSnapshot.RemainingPercent);
        Assert.Equal(2, session.RateLimitReads);
        await client.DisposeAsync();
        clock.AdvanceSeconds(120);
        Assert.Equal(2, session.AccountReads);
    }

    [Fact]
    public async Task StaleReadingsDisappearAtFiveMinutesEvenBetweenRetries()
    {
        var clock = new FixedClock(Now);
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, clock, TimeSpan.FromMinutes(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        session.LimitsError = new TimeoutException();
        clock.AdvanceSeconds(299);
        Assert.Equal(SyncState.Syncing, client.CurrentSnapshot.State);
        Assert.Equal(46, client.CurrentSnapshot.RemainingPercent);
        Assert.Equal(Now, client.CurrentSnapshot.UpdatedAt);
        clock.AdvanceSeconds(1);
        Assert.Equal(SyncState.Offline, client.CurrentSnapshot.State);
        Assert.Null(client.CurrentSnapshot.RemainingPercent);
        Assert.Null(client.CurrentSnapshot.FiveHourLimit.RemainingPercent);
        Assert.Null(client.CurrentSnapshot.Credits);
        Assert.Null(client.CurrentSnapshot.AvailableResetCount);
        session.LimitsError = null;
        clock.AdvanceSeconds(50);
        Assert.Equal(SyncState.Synced, client.CurrentSnapshot.State);
    }

    [Fact]
    public async Task ADelayedForegroundReadAndItsScheduledPollShareOneRefresh()
    {
        var clock = new FixedClock(Now);
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, clock, TimeSpan.FromMinutes(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        clock.AdvanceSeconds(59);
        session.PendingLimits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = client.RefreshAsync(TestContext.Current.CancellationToken);
        clock.AdvanceSeconds(2);
        var duplicate = client.RefreshAsync(TestContext.Current.CancellationToken);
        session.PendingLimits.SetResult(FakeSession.RateLimitsJsonFor(31));
        await Task.WhenAll(pending, duplicate);
        Assert.Equal(69, client.CurrentSnapshot.RemainingPercent);
        Assert.Equal(2, session.RateLimitReads);
        clock.AdvanceSeconds(60);
        Assert.Equal(3, session.RateLimitReads);
    }

    [Fact]
    public async Task APartialPushCannotMakeTimedOutReadingsCurrentOrCancelRecovery()
    {
        var clock = new FixedClock(Now);
        var session = new FakeSession();
        await using var client = new CodexUsageClient(session, clock, TimeSpan.FromMinutes(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        session.LimitsError = new TimeoutException();
        clock.AdvanceSeconds(60);
        session.NotifyRateLimitsUpdated("""{"rateLimits":{"credits":{"balance":"12"}}}""");
        Assert.Equal(SyncState.Syncing, client.CurrentSnapshot.State);
        Assert.Equal(Now, client.CurrentSnapshot.UpdatedAt);
        Assert.Equal(46, client.CurrentSnapshot.RemainingPercent);
        session.LimitsError = null;
        session.RateLimitsJson = FakeSession.RateLimitsJsonFor(99);
        clock.AdvanceSeconds(5);
        Assert.Equal(SyncState.Synced, client.CurrentSnapshot.State);
        Assert.Equal(1, client.CurrentSnapshot.RemainingPercent);
    }

    [Theory]
    [InlineData("error sending request for url (private-details)")]
    [InlineData("workspace routing discovery failed")]
    public async Task TransportFailureCanRecoverQuicklyWithoutDisplayingRawServerText(string error)
    {
        var clock = new FixedClock(Now);
        var session = new FakeSession
        {
            AccountError = new CodexAppServerException(error),
        };
        await using var client = new CodexUsageClient(session, clock, TimeSpan.FromMinutes(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        var display = UsageDisplayModel.FromSnapshot(client.CurrentSnapshot, TimeZoneInfo.Utc);
        Assert.Equal("连接失败，自动重试", display.StatusText);
        Assert.False(display.IsSynced);
        session.AccountError = null;
        clock.AdvanceSeconds(5);
        Assert.Equal(SyncState.Synced, client.CurrentSnapshot.State);
        Assert.Equal(46, client.CurrentSnapshot.RemainingPercent);
    }

    [Theory]
    [InlineData("internal error")]
    [InlineData("unauthorized")]
    [InlineData("429 too many requests")]
    [InlineData("invalid timeout setting")]
    public async Task OtherRpcErrorsDoNotTriggerFastRetriesOrLoginPrompts(string error)
    {
        var clock = new FixedClock(Now);
        var session = new FakeSession { AccountError = new CodexAppServerException(error) };
        await using var client = new CodexUsageClient(session, clock, TimeSpan.FromMinutes(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        clock.AdvanceSeconds(59);
        Assert.Equal(1, session.AccountReads);
        Assert.Equal(SyncProblem.Service, client.CurrentSnapshot.Problem);
        Assert.Equal(SyncState.Offline, client.CurrentSnapshot.State);
        session.AccountError = null;
        clock.AdvanceSeconds(1);
        Assert.Equal(SyncState.Synced, client.CurrentSnapshot.State);
    }

    [Fact]
    public async Task MovingToSameTierDuringOutageCannotReusePreviousBalance()
    {
        var clock = new FixedClock(Now);
        var session = new FakeSession
        {
            RateLimitsJson = """{"rateLimits":{"credits":{"balance":"70"},"primary":{"usedPercent":17}}}""",
        };
        await using var client = new CodexUsageClient(session, clock, TimeSpan.FromMinutes(1));
        await client.StartAsync(TestContext.Current.CancellationToken);
        session.LimitsError = new TimeoutException();
        clock.AdvanceSeconds(60);
        Assert.Equal("70", client.CurrentSnapshot.Credits?.Balance);
        session.NotifyAccountUpdated("plus");
        Assert.Null(client.CurrentSnapshot.Credits);
        Assert.Null(client.CurrentSnapshot.FiveHourLimit.RemainingPercent);
        session.RateLimitsJson = FakeSession.RateLimitsJsonFor(25);
        session.LimitsError = null;
        clock.AdvanceSeconds(5);
        Assert.Equal(75, client.CurrentSnapshot.RemainingPercent);
        Assert.Null(client.CurrentSnapshot.Credits);
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
        private readonly List<ManualTimer> _timers = [];

        public ITimer CreateTimer(TimerCallback callback)
        {
            var timer = new ManualTimer(this, callback);
            _timers.Add(timer);
            return timer;
        }

        public void AdvanceSeconds(int seconds)
        {
            DateTimeOffset until = Now.AddSeconds(seconds);
            while (_timers.MinBy(t => t.Due) is { } timer && timer.Due <= until)
            {
                Now = timer.Due;
                timer.Fire();
            }
            Now = until;
        }

        private sealed class ManualTimer(FixedClock clock, TimerCallback callback) : ITimer
        {
            public DateTimeOffset Due { get; private set; } = DateTimeOffset.MaxValue;
            private TimeSpan _period;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                Due = dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : clock.Now + dueTime;
                _period = period;
                return true;
            }

            public void Fire()
            {
                Change(_period, _period);
                callback(null);
            }

            public void Dispose() => clock._timers.Remove(this);
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private sealed class FakeSession : ICodexAppServerSession
    {
        public event EventHandler<string>? RateLimitsUpdated;

        public event EventHandler<string?>? AccountUpdated;

        public bool Started { get; private set; }
        public Exception? StartError { get; set; }
        public Exception? AccountError { get; set; }
        public Exception? LimitsError { get; set; }

        public int AccountReads { get; private set; }

        public int RateLimitReads { get; private set; }

        public string AccountJson { get; set; } = "{\"account\":{\"type\":\"chatgpt\",\"planType\":\"plus\"}}";

        public string RateLimitsJson { get; set; } = RateLimitsJsonFor(54);

        public TaskCompletionSource<string>? PendingLimits { get; set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (StartError is not null) throw StartError;
            Started = true;
            return Task.CompletedTask;
        }

        public Task<string> ReadAccountAsync(CancellationToken cancellationToken)
        {
            AccountReads++;
            if (AccountError is not null) throw AccountError;
            return Task.FromResult(AccountJson);
        }

        public Task<string> ReadRateLimitsAsync(CancellationToken cancellationToken)
        {
            RateLimitReads++;
            if (LimitsError is not null) throw LimitsError;
            return PendingLimits?.Task ?? Task.FromResult(RateLimitsJson);
        }

        public void NotifyRateLimitsUpdated(string notificationJson) =>
            RateLimitsUpdated?.Invoke(this, notificationJson);

        public void NotifyAccountUpdated(string? planType) => AccountUpdated?.Invoke(this, planType);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public static string RateLimitsJsonFor(
            double usedPercent,
            string? planType = null,
            double fiveHourUsedPercent = 20) => $$"""
            {
              "rateLimits": {
                "planType": {{(planType is null ? "null" : $"\"{planType}\"")}},
                "primary": {
                  "usedPercent": {{fiveHourUsedPercent}},
                  "resetsAt": {{Now.AddHours(2).ToUnixTimeSeconds()}},
                  "windowDurationMins": 300
                },
                "secondary": {
                  "usedPercent": {{usedPercent}},
                  "resetsAt": {{Now.AddDays(7).ToUnixTimeSeconds()}},
                  "windowDurationMins": 10080
                }
              },
              "rateLimitResetCredits": {"availableCount": 1}
            }
            """;

        public static string RateLimitsNotificationJsonFor(
            double usedPercent,
            string? planType = null) => $$"""
            {
              "rateLimits": {
                "planType": {{(planType is null ? "null" : $"\"{planType}\"")}},
                "primary": null,
                "secondary": {
                  "usedPercent": {{usedPercent}},
                  "resetsAt": {{Now.AddDays(7).ToUnixTimeSeconds()}},
                  "windowDurationMins": 10080
                }
              }
            }
            """;

        public static string FiveHourOnlyNotificationJsonFor(double usedPercent) => $$"""
            {
              "rateLimits": {
                "planType": null,
                "primary": {
                  "usedPercent": {{usedPercent}}
                },
                "secondary": null
              }
            }
            """;
    }
}

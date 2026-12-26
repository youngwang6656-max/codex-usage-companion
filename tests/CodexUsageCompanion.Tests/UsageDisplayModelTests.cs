using CodexUsageCompanion.Usage;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class UsageDisplayModelTests
{
    private static readonly TimeZoneInfo China = TimeZoneInfo.CreateCustomTimeZone(
        "China",
        TimeSpan.FromHours(8),
        "China",
        "China");

    [Theory]
    [InlineData("pro")]
    [InlineData("prolite")]
    [InlineData("pro_lite")]
    public void PrimaryWeeklyOnly_UsesShortProNameAndSingleProgress(string plan)
    {
        var result = Protocol.CodexProtocolParser.ParseRateLimits($$"""
            {
              "rateLimits": {
                "planType": "{{plan}}",
                "primary": {"windowDurationMins":10080,"usedPercent":17},
                "secondary": null
              }
            }
            """);
        var snapshot = UsageProjection.Create(result.PlanType, result.Windows, null, DateTimeOffset.UtcNow);
        var model = UsageDisplayModel.FromSnapshot(snapshot, China);

        Assert.Equal("Codex · Pro", model.AccountText);
        Assert.Equal("Pro", model.PlanText);
        Assert.Equal("83%", model.WeeklyPercentText);
        Assert.False(model.IsFiveHourProgressKnown);
    }

    [Theory]
    [InlineData("pro", false)]
    [InlineData("prolite", false)]
    [InlineData("pro_max", false)]
    [InlineData("plus", true)]
    [InlineData("free", true)]
    [InlineData("go", true)]
    [InlineData("self_serve_business_prolite", true)]
    [InlineData("enterprise", true)]
    [InlineData("edu_pro", true)]
    [InlineData("unknown", true)]
    public void FiveHourDisplay_DependsOnPersonalPlanAndActualWindow(string plan, bool visible)
    {
        var now = DateTimeOffset.UtcNow;
        var snapshot = UsageProjection.Create(plan,
            [new(42, null, 10080), new(100, now.ToUnixTimeSeconds(), 300)], null, now);
        var model = UsageDisplayModel.FromSnapshot(snapshot, China);

        Assert.Equal(0, snapshot.FiveHourLimit.RemainingPercent);
        Assert.Equal(visible, model.IsFiveHourProgressKnown);
        Assert.Equal(visible ? "0%" : "—", model.FiveHourPercentText);
        Assert.Equal(visible, model.FiveHourResetText != "—");
        Assert.True(model.IsWeeklyProgressKnown);
        Assert.False(UsageDisplayModel.FromSnapshot(
            snapshot with { FiveHourLimit = UsageLimitSnapshot.Unknown }, China).IsFiveHourProgressKnown);
    }

    [Fact]
    public void FromSnapshot_FormatsApprovedSingleLineCopy()
    {
        var snapshot = new UsageSnapshot(
            "Plus",
            46,
            new DateTimeOffset(2026, 7, 21, 16, 0, 0, TimeSpan.Zero),
            1,
            SyncState.Synced,
            DateTimeOffset.UtcNow)
        {
            FiveHourLimit = new UsageLimitSnapshot(
                82,
                new DateTimeOffset(2026, 7, 22, 6, 30, 0, TimeSpan.Zero)),
        };

        UsageDisplayModel model = UsageDisplayModel.FromSnapshot(snapshot, China);

        Assert.Equal("Codex · Plus", model.AccountText);
        Assert.Equal("已同步", model.StatusText);
        Assert.True(model.IsSynced);
        Assert.Equal("46%", model.WeeklyPercentText);
        Assert.Equal("7月22日", model.WeeklyResetText);
        Assert.Equal(46, model.WeeklyProgressValue);
        Assert.True(model.IsWeeklyProgressKnown);
        Assert.Equal("82%", model.FiveHourPercentText);
        Assert.Equal("14:30", model.FiveHourResetText);
        Assert.Equal(82, model.FiveHourProgressValue);
        Assert.True(model.IsFiveHourProgressKnown);
        Assert.Equal("可用重置 1 次", model.ResetCreditsText);
    }

    [Theory]
    [InlineData(2026, 9, 7, 1, 7, "9月7日", "09:07")]
    [InlineData(2026, 12, 31, 16, 5, "1月1日", "00:05")]
    [InlineData(2026, 9, 7, 15, 59, "9月7日", "23:59")]
    public void FromSnapshot_WeeklyDateAndTimeUseSameChinaResetInstant(
        int year,
        int month,
        int day,
        int hour,
        int minute,
        string expectedDate,
        string expectedTime)
    {
        var snapshot = new UsageSnapshot(
            "Plus",
            46,
            new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero),
            1,
            SyncState.Synced,
            new DateTimeOffset(2020, 1, 1, 12, 34, 0, TimeSpan.Zero));

        UsageDisplayModel model = UsageDisplayModel.FromSnapshot(snapshot, China);

        Assert.Equal(expectedDate, model.WeeklyResetText);
        Assert.Equal(expectedTime, model.WeeklyResetTimeText);
        Assert.True(model.IsWeeklyResetKnown);
    }

    [Fact]
    public void FromSnapshot_MissingWeeklyResetCannotRevealATime()
    {
        var snapshot = new UsageSnapshot(
            "Plus",
            46,
            null,
            0,
            SyncState.Synced,
            DateTimeOffset.UtcNow);

        UsageDisplayModel model = UsageDisplayModel.FromSnapshot(snapshot, China);

        Assert.Equal("—", model.WeeklyResetText);
        Assert.Equal("—", model.WeeklyResetTimeText);
        Assert.False(model.IsWeeklyResetKnown);
    }

    [Fact]
    public void FromSnapshot_DistinguishesZeroCreditsFromUnknownCredits()
    {
        UsageSnapshot basis = new("Plus", 46, null, 0, SyncState.Synced, DateTimeOffset.UtcNow);

        UsageDisplayModel zero = UsageDisplayModel.FromSnapshot(basis, China);
        UsageDisplayModel unknown = UsageDisplayModel.FromSnapshot(
            basis with { AvailableResetCount = null },
            China);

        Assert.Equal("可用重置 0 次", zero.ResetCreditsText);
        Assert.Equal("可用重置 —", unknown.ResetCreditsText);
    }

    [Theory]
    [InlineData(SyncState.Syncing, "同步中")]
    [InlineData(SyncState.Offline, "未同步")]
    [InlineData(SyncState.AuthenticationRequired, "请先登录 Codex")]
    [InlineData(SyncState.Disabled, "已关闭")]
    public void FromSnapshot_UsesGrayStatusForAnythingOtherThanSynced(
        SyncState state,
        string expectedStatus)
    {
        var snapshot = new UsageSnapshot(null, null, null, null, state, DateTimeOffset.UtcNow);

        UsageDisplayModel model = UsageDisplayModel.FromSnapshot(snapshot, China);

        Assert.Equal("Codex", model.AccountText);
        Assert.Equal(expectedStatus, model.StatusText);
        Assert.False(model.IsSynced);
        Assert.Equal("—", model.WeeklyPercentText);
        Assert.Equal("—", model.WeeklyResetText);
        Assert.Equal("—", model.WeeklyResetTimeText);
        Assert.Equal("—", model.FiveHourPercentText);
        Assert.Equal("—", model.FiveHourResetText);
        Assert.Equal("可用重置 —", model.ResetCreditsText);
        Assert.False(model.IsWeeklyProgressKnown);
        Assert.False(model.IsWeeklyResetKnown);
        Assert.False(model.IsFiveHourProgressKnown);
    }
}

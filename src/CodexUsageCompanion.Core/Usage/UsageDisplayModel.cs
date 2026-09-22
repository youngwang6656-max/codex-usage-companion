using System.Globalization;

namespace CodexUsageCompanion.Usage;

public sealed record UsageDisplayModel(
    string AccountText,
    string StatusText,
    bool IsSynced,
    string WeeklyPercentText,
    string WeeklyResetText,
    double WeeklyProgressValue,
    bool IsWeeklyProgressKnown,
    string FiveHourPercentText,
    string FiveHourResetText,
    double FiveHourProgressValue,
    bool IsFiveHourProgressKnown,
    string ResetCreditsText)
{
    public string WeeklyResetTimeText { get; init; } = "—";

    public bool IsWeeklyResetKnown { get; init; }

    public static UsageDisplayModel FromSnapshot(UsageSnapshot snapshot, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(timeZone);

        string accountText = snapshot.PlanLabel is null
            ? "Codex"
            : $"Codex · {snapshot.PlanLabel}";
        string statusText = snapshot.State switch
        {
            SyncState.Synced => "已同步",
            SyncState.Syncing => "同步中",
            SyncState.AuthenticationRequired => "请先登录 Codex",
            SyncState.Disabled => "已关闭",
            _ => "未同步",
        };
        UsageLimitSnapshot weekly = snapshot.WeeklyLimit;
        UsageLimitSnapshot fiveHour = snapshot.FiveHourLimit;
        string resetCreditsText = snapshot.AvailableResetCount is int credits
            ? $"可用重置 {credits}次"
            : "可用重置 —";

        return new UsageDisplayModel(
            accountText,
            statusText,
            snapshot.State == SyncState.Synced,
            FormatPercent(weekly.RemainingPercent),
            FormatWeeklyReset(weekly.ResetsAt, timeZone),
            weekly.RemainingPercent ?? 0,
            weekly.RemainingPercent is not null,
            FormatPercent(fiveHour.RemainingPercent),
            FormatFiveHourReset(fiveHour.ResetsAt, timeZone),
            fiveHour.RemainingPercent ?? 0,
            fiveHour.RemainingPercent is not null,
            resetCreditsText)
        {
            WeeklyResetTimeText = FormatFiveHourReset(weekly.ResetsAt, timeZone),
            IsWeeklyResetKnown = weekly.ResetsAt is not null,
        };
    }

    private static string FormatPercent(int? remainingPercent) =>
        remainingPercent is int remaining ? $"{remaining}%" : "—";

    private static string FormatWeeklyReset(DateTimeOffset? resetsAt, TimeZoneInfo timeZone)
    {
        if (resetsAt is not DateTimeOffset value)
        {
            return "—";
        }

        DateTimeOffset local = TimeZoneInfo.ConvertTime(value, timeZone);
        return $"{local.Month}月{local.Day}日";
    }

    private static string FormatFiveHourReset(DateTimeOffset? resetsAt, TimeZoneInfo timeZone)
    {
        if (resetsAt is not DateTimeOffset value)
        {
            return "—";
        }

        DateTimeOffset local = TimeZoneInfo.ConvertTime(value, timeZone);
        return local.ToString("HH:mm", CultureInfo.InvariantCulture);
    }
}

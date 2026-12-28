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
    public string? PlanText { get; init; }
    public string StatusDetail { get; init; } = StatusText;
    public string WeeklyResetTimeText { get; init; } = "—";

    public bool IsWeeklyResetKnown { get; init; }
    private string BalanceText { get; init; } = "—";
    public string RemainingCreditsText => $"剩余额度：{BalanceText}";
    public string CompactCreditsText => $"余额 {BalanceText}";

    public static UsageDisplayModel FromSnapshot(UsageSnapshot snapshot, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(timeZone);

        // Keep distinct subscription identifiers in the sync layer, use a short public name here.
        string? planText = string.Equals(snapshot.PlanLabel, "Pro Lite", StringComparison.OrdinalIgnoreCase)
            ? "Pro" : snapshot.PlanLabel;
        string accountText = planText is null ? "Codex" : $"Codex · {planText}";
        string statusText = snapshot.Problem switch
        {
            SyncProblem.CliMissing => "未找到 Codex CLI",
            SyncProblem.CliStart => "CLI 无法启动",
            SyncProblem.Timeout => "连接超时，自动重试",
            SyncProblem.Connection => "连接失败，自动重试",
            SyncProblem.Service => "额度服务暂不可用",
            _ => snapshot.State switch
            {
                SyncState.Synced => "已同步",
                SyncState.Syncing => "同步中",
                SyncState.AuthenticationRequired => "请先登录 Codex",
                SyncState.Disabled => "已关闭",
                _ => "未同步",
            },
        };
        UsageLimitSnapshot weekly = snapshot.WeeklyLimit;
        // Personal Pro defaults to a weekly view. Preserve any reported short window in the snapshot.
        UsageLimitSnapshot fiveHour = planText is "Pro" or "Pro Max"
            ? UsageLimitSnapshot.Unknown
            : snapshot.FiveHourLimit;
        bool previousReading = snapshot.State == SyncState.Syncing
            && snapshot.Problem is SyncProblem.Timeout or SyncProblem.Connection or SyncProblem.Service
            && (weekly.RemainingPercent.HasValue || fiveHour.RemainingPercent.HasValue
                || snapshot.AvailableResetCount.HasValue
                || snapshot.Credits is { Unlimited: true } or { Balance: not null });
        string? lastSync = previousReading ? FormatTime(snapshot.UpdatedAt, timeZone) : null;
        string resetCount = snapshot.AvailableResetCount is int credits ? $"{credits} 次" : "—";

        return new UsageDisplayModel(
            accountText,
            lastSync is null ? statusText : $"上次 {lastSync} · 重试中",
            snapshot.State == SyncState.Synced,
            FormatPercent(weekly.RemainingPercent),
            FormatWeeklyReset(weekly.ResetsAt, timeZone),
            weekly.RemainingPercent ?? 0,
            weekly.RemainingPercent is not null,
            FormatPercent(fiveHour.RemainingPercent),
            FormatTime(fiveHour.ResetsAt, timeZone),
            fiveHour.RemainingPercent ?? 0,
            fiveHour.RemainingPercent is not null,
            $"可用重置 {resetCount}")
        {
            PlanText = planText,
            StatusDetail = lastSync is null ? statusText : $"{statusText}。显示的是 {lastSync} 的读数。",
            WeeklyResetTimeText = FormatTime(weekly.ResetsAt, timeZone),
            IsWeeklyResetKnown = weekly.ResetsAt is not null,
            BalanceText = FormatCredits(snapshot.Credits),
        };
    }

    private static string FormatCredits(AccountCreditsSnapshot? credits)
    {
        if (credits?.Unlimited == true)
        {
            return "不限";
        }

        return decimal.TryParse(credits?.Balance, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal balance)
            && balance >= 0
                ? decimal.Truncate(balance).ToString("0", CultureInfo.InvariantCulture)
                : "—";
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

    private static string FormatTime(DateTimeOffset? timestamp, TimeZoneInfo timeZone)
    {
        if (timestamp is not DateTimeOffset value)
        {
            return "—";
        }

        DateTimeOffset local = TimeZoneInfo.ConvertTime(value, timeZone);
        return local.ToString("HH:mm", CultureInfo.InvariantCulture);
    }
}

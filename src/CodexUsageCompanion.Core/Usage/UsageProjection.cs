namespace CodexUsageCompanion.Usage;

public static class UsageProjection
{
    private const int WeeklyWindowMinutes = 7 * 24 * 60;
    private const int FiveHourWindowMinutes = 5 * 60;

    private static readonly IReadOnlyDictionary<string, string> PlanLabels =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["free"] = "Free",
            ["go"] = "Go",
            ["plus"] = "Plus",
            ["pro"] = "Pro",
            ["prolite"] = "Pro Lite",
            ["pro_lite"] = "Pro Lite",
            ["promax"] = "Pro Max",
            ["pro_max"] = "Pro Max",
            ["team"] = "Team",
            ["self_serve_business"] = "Business",
            ["self_serve_business_prolite"] = "Business",
            ["self_serve_business_usage_based"] = "Business",
            ["business"] = "Business",
            ["ent26"] = "Enterprise",
            ["enterprise"] = "Enterprise",
            ["enterprise_cbp_automation"] = "Enterprise",
            ["enterprise_cbp_usage_based"] = "Enterprise",
            ["enterprise_usage_based"] = "Enterprise",
            ["edu"] = "Edu",
            ["edu_plus"] = "Edu Plus",
            ["edu_pro"] = "Edu Pro",
        };

    public static UsageSnapshot Create(
        string? planType,
        IEnumerable<RateLimitWindow> windows,
        int? availableResetCount,
        DateTimeOffset now,
        AccountCreditsSnapshot? credits = null)
    {
        ArgumentNullException.ThrowIfNull(windows);

        RateLimitWindow? weeklyWindow = null;
        RateLimitWindow? fiveHourWindow = null;
        foreach (RateLimitWindow window in windows)
        {
            // A single weekly window can be primary. Prefer the exact period, regardless of slot.
            if (window.WindowDurationMinutes == FiveHourWindowMinutes)
            {
                fiveHourWindow ??= window;
            }
            else if (window.WindowDurationMinutes is int minutes
                && Math.Abs((long)minutes - WeeklyWindowMinutes) <= 24 * 60
                && (weeklyWindow is null || minutes == WeeklyWindowMinutes))
            {
                weeklyWindow = window;
            }
        }

        UsageLimitSnapshot weekly = ProjectLimit(weeklyWindow);
        return new UsageSnapshot(
            GetPlanLabel(planType),
            weekly.RemainingPercent,
            weekly.ResetsAt,
            availableResetCount,
            SyncState.Synced,
            now)
        {
            FiveHourLimit = ProjectLimit(fiveHourWindow),
            Credits = credits,
        };
    }

    public static string? GetPlanLabel(string? planType) =>
        planType is not null && PlanLabels.TryGetValue(planType.Trim(), out string? label)
            ? label
            : null;

    private static UsageLimitSnapshot ProjectLimit(RateLimitWindow? window)
    {
        if (window is null)
        {
            return UsageLimitSnapshot.Unknown;
        }

        int remainingPercent = (int)Math.Round(
            Math.Clamp(100 - window.UsedPercent, 0, 100),
            MidpointRounding.AwayFromZero);
        DateTimeOffset? resetsAt = window.ResetsAtUnixSeconds is long unixSeconds
            && unixSeconds >= DateTimeOffset.MinValue.ToUnixTimeSeconds()
            && unixSeconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
            ? DateTimeOffset.FromUnixTimeSeconds(unixSeconds)
            : null;
        return new UsageLimitSnapshot(remainingPercent, resetsAt);
    }
}

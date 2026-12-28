namespace CodexUsageCompanion.Usage;

public enum SyncProblem { None, CliMissing, CliStart, Service, Timeout, Connection }

public enum SyncState
{
    Syncing,
    Synced,
    Offline,
    AuthenticationRequired,
    Disabled,
}

public sealed record UsageSnapshot(
    string? PlanLabel,
    int? RemainingPercent,
    DateTimeOffset? ResetsAt,
    int? AvailableResetCount,
    SyncState State,
    DateTimeOffset UpdatedAt)
{
    public SyncProblem Problem { get; init; }
    public UsageLimitSnapshot WeeklyLimit => new(RemainingPercent, ResetsAt);

    public UsageLimitSnapshot FiveHourLimit { get; init; } = UsageLimitSnapshot.Unknown;
    public AccountCreditsSnapshot? Credits { get; init; }
}

public sealed record AccountCreditsSnapshot(string? Balance, bool Unlimited);

public sealed record UsageLimitSnapshot(
    int? RemainingPercent,
    DateTimeOffset? ResetsAt)
{
    public static UsageLimitSnapshot Unknown { get; } = new(null, null);
}

public sealed record RateLimitWindow(
    double UsedPercent,
    long? ResetsAtUnixSeconds,
    int? WindowDurationMinutes);

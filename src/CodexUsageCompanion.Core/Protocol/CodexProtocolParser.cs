using System.Text.Json;
using CodexUsageCompanion.Usage;

namespace CodexUsageCompanion.Protocol;

public static class CodexProtocolParser
{
    private const int PrimaryWindowDurationMinutes = 5 * 60;
    private const int SecondaryWindowDurationMinutes = 7 * 24 * 60;

    public static AccountResult ParseAccount(string json)
    {
        using JsonDocument document = Parse(json, "account/read");
        JsonElement root = document.RootElement;

        if (!root.TryGetProperty("account", out JsonElement account)
            || account.ValueKind is not (JsonValueKind.Null or JsonValueKind.Object))
            throw new ProtocolException("Codex account/read has no valid account field.");
        if (account.ValueKind == JsonValueKind.Null)
        {
            if (root.TryGetProperty("requiresOpenaiAuth", out JsonElement required)
                && required.ValueKind == JsonValueKind.False)
                throw new ProtocolException("The service did not request account authentication.");
            return new AccountResult(null, AuthenticationRequired: true);
        }

        return new AccountResult(ReadPlanType(account), AuthenticationRequired: false);
    }

    public static RateLimitsResult ParseRateLimits(string json, WindowDurations previous = default)
    {
        using JsonDocument document = Parse(json, "account/rateLimits/read");
        JsonElement root = document.RootElement;
        // Do not splice together windows, credits or plans from separately metered models.
        JsonElement limits = default;
        if (root.TryGetProperty("rateLimitsByLimitId", out JsonElement buckets)
            && buckets.ValueKind == JsonValueKind.Object
            && buckets.TryGetProperty("codex", out JsonElement codex)
            && codex.ValueKind == JsonValueKind.Object)
        {
            limits = codex;
        }
        else if (root.TryGetProperty("rateLimits", out JsonElement legacy)
            && legacy.ValueKind == JsonValueKind.Object
            && (!legacy.TryGetProperty("limitId", out JsonElement id)
                || id.ValueKind != JsonValueKind.String
                || string.IsNullOrEmpty(id.GetString())
                || string.Equals(id.GetString(), "codex", StringComparison.OrdinalIgnoreCase)))
        {
            limits = legacy;
        }

        var windows = new List<RateLimitWindow>(2);
        WindowDurations durations = previous;
        if (limits.ValueKind == JsonValueKind.Object)
        {
            durations = new WindowDurations(
                ReadWindow(limits, "primary", previous.Primary, PrimaryWindowDurationMinutes, windows),
                ReadWindow(limits, "secondary", previous.Secondary, SecondaryWindowDurationMinutes, windows));
        }

        int? availableResetCount = null;
        if (root.TryGetProperty("rateLimitResetCredits", out JsonElement credits)
            && credits.ValueKind == JsonValueKind.Object
            && credits.TryGetProperty("availableCount", out JsonElement count)
            && count.ValueKind == JsonValueKind.Number
            && count.TryGetInt32(out int parsedCount))
        {
            availableResetCount = parsedCount;
        }

        return new RateLimitsResult(windows, availableResetCount, ReadPlanType(limits) ?? ReadPlanType(root))
        {
            Credits = ReadCredits(limits) ?? ReadCredits(root),
            Durations = durations,
        };
    }

    public static string? ParseAccountUpdated(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ProtocolException("Missing account notification.");

        using JsonDocument document = Parse(json, "account/updated");
        JsonElement root = document.RootElement;
        // Only an explicit null auth mode confirms sign-out. A partial update
        // must never prompt the user to log in or resurrect an old plan.
        string? plan = ReadPlanType(root);
        if (root.TryGetProperty("authMode", out JsonElement mode))
        {
            if (mode.ValueKind == JsonValueKind.Null) return null;
            if (mode.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(mode.GetString()))
                return plan ?? "unknown";
        }
        return plan ?? throw new ProtocolException("Incomplete account notification.");
    }

    private static JsonDocument Parse(string json, string method)
    {
        try
        {
            JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document;
            }

            document.Dispose();
            throw new ProtocolException($"Codex {method} expected an object.");
        }
        catch (JsonException exception)
        {
            throw new ProtocolException($"Codex {method} returned malformed JSON.", exception);
        }
    }

    private static int? ReadWindow(
        JsonElement limits,
        string slot,
        int? previousDuration,
        int legacyDuration,
        List<RateLimitWindow> windows)
    {
        if (!limits.TryGetProperty(slot, out JsonElement window)
            || window.ValueKind != JsonValueKind.Object
            || !window.TryGetProperty("usedPercent", out JsonElement used)
            || used.ValueKind != JsonValueKind.Number
            || !used.TryGetDouble(out double percent)
            || !double.IsFinite(percent))
        {
            return previousDuration;
        }

        long? resetsAt = window.TryGetProperty("resetsAt", out JsonElement reset)
            && reset.ValueKind == JsonValueKind.Number && reset.TryGetInt64(out long seconds)
            ? seconds : null;
        // A weekly-only plan can use the primary slot. Carry its period across sparse updates.
        int? duration = !window.TryGetProperty("windowDurationMins", out JsonElement field)
            ? previousDuration ?? legacyDuration
            : field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out int minutes) ? minutes : null;
        var parsed = new RateLimitWindow(percent, resetsAt, duration);
        if (!windows.Contains(parsed))
        {
            windows.Add(parsed);
        }
        return duration;
    }

    private static AccountCreditsSnapshot? ReadCredits(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("credits", out JsonElement credits))
        {
            return null;
        }

        string? balance = credits.ValueKind == JsonValueKind.Object
            && credits.TryGetProperty("balance", out JsonElement value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
        bool unlimited = credits.ValueKind == JsonValueKind.Object
            && credits.TryGetProperty("unlimited", out JsonElement flag)
            && flag.ValueKind == JsonValueKind.True;
        return new AccountCreditsSnapshot(balance, unlimited);
    }

    private static string? ReadPlanType(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty("planType", out JsonElement plan)
        && plan.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(plan.GetString())
            ? plan.GetString() : null;
}

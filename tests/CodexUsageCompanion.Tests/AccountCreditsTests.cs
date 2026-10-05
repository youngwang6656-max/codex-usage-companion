using CodexUsageCompanion.Protocol;
using CodexUsageCompanion.Usage;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class AccountCreditsTests
{
    [Fact]
    public void MissingCreditsRemainUnknownAndExpiredOrUnauthenticatedBalancesAreCleared()
    {
        var now = DateTimeOffset.UtcNow;
        var missing = CodexProtocolParser.ParseRateLimits("{\"rateLimits\":{}}");
        Assert.Null(missing.Credits);
        var snapshot = new UsageSnapshot("Plus", 46, null, 1, SyncState.Synced, now)
        {
            Credits = new AccountCreditsSnapshot("125", false),
        };
        Assert.Equal("125", UsageFreshness.OnConnectionFailure(snapshot, now.AddMinutes(4)).Credits?.Balance);
        Assert.Null(UsageFreshness.OnConnectionFailure(snapshot, now.AddMinutes(5)).Credits);
        Assert.Null(UsageFreshness.AuthenticationRequired(snapshot, now).Credits);
    }

    [Theory]
    [InlineData("\"125.50\"", false, "剩余额度：125")]
    [InlineData("\"955.99\"", false, "剩余额度：955")]
    [InlineData("\"955.00\"", false, "剩余额度：955")]
    [InlineData("\"0.99\"", false, "剩余额度：0")]
    [InlineData("\"0\"", false, "剩余额度：0")]
    [InlineData("null", false, "剩余额度：—")]
    [InlineData("null", true, "剩余额度：不限")]
    public void AccountBalanceFlowsFromProtocolToDisplay(string balance, bool unlimited, string expected)
    {
        var limits = CodexProtocolParser.ParseRateLimits(
            "{\"rateLimits\":{\"credits\":{\"balance\":" + balance
            + ",\"hasCredits\":true,\"unlimited\":" + unlimited.ToString().ToLowerInvariant() + "}}}");
        var snapshot = UsageProjection.Create("plus", limits.Windows, 1, DateTimeOffset.UtcNow, limits.Credits);
        var display = UsageDisplayModel.FromSnapshot(snapshot, TimeZoneInfo.Utc);
        Assert.Equal(expected, display.RemainingCreditsText);
    }
}

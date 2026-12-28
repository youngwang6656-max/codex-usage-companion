using CodexUsageCompanion.Protocol;
using System.Text.Json;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class CodexAppServerProtocolSessionTests
{
    [Fact]
    public async Task StartAsync_InitializesExperimentalApiThenSendsInitializedNotification()
    {
        var connection = new FakeConnection();
        await using var session = new CodexAppServerProtocolSession(connection);

        await session.StartAsync(TestContext.Current.CancellationToken);

        Assert.True(connection.Started);
        Assert.Collection(
            connection.Calls,
            call =>
            {
                Assert.Equal("request:initialize", call.Method);
                Assert.Contains("codex-usage-companion", call.SerializedParameters, StringComparison.Ordinal);
                Assert.Contains("\"experimentalApi\":true", call.SerializedParameters, StringComparison.Ordinal);
            },
            call => Assert.Equal("notify:initialized", call.Method));
    }

    [Fact]
    public async Task ReadMethods_UseSchemaDefinedParameters()
    {
        var connection = new FakeConnection();
        await using var session = new CodexAppServerProtocolSession(connection);
        await session.StartAsync(TestContext.Current.CancellationToken);
        connection.Calls.Clear();

        _ = await session.ReadAccountAsync(TestContext.Current.CancellationToken);
        _ = await session.ReadRateLimitsAsync(TestContext.Current.CancellationToken);

        Assert.Collection(
            connection.Calls,
            call =>
            {
                Assert.Equal("request:account/read", call.Method);
                Assert.Equal("{\"refreshToken\":false}", call.SerializedParameters);
            },
            call =>
            {
                Assert.Equal("request:account/rateLimits/read", call.Method);
                Assert.Equal("null", call.SerializedParameters);
            });
    }

    [Fact]
    public async Task RateLimitNotification_ForwardsOnlyRelevantMethod()
    {
        var connection = new FakeConnection();
        await using var session = new CodexAppServerProtocolSession(connection);
        int notifications = 0;
        string? notificationJson = null;
        session.RateLimitsUpdated += (_, json) =>
        {
            notifications++;
            notificationJson = json;
        };
        await session.StartAsync(TestContext.Current.CancellationToken);

        connection.Notify("thread/started");
        connection.Notify(
            "account/rateLimits/updated",
            """{"rateLimits":{"planType":"plus"}}""");

        Assert.Equal(1, notifications);
        Assert.Equal("""{"rateLimits":{"planType":"plus"}}""", notificationJson);
    }

    [Fact]
    public async Task AccountUpdatedNotification_ForwardsNewPlanType()
    {
        var connection = new FakeConnection();
        await using var session = new CodexAppServerProtocolSession(connection);
        string? planType = null;
        session.AccountUpdated += (_, value) => planType = value;
        await session.StartAsync(TestContext.Current.CancellationToken);

        connection.Notify("account/updated", """{"authMode":"chatgpt","planType":"plus"}""");

        Assert.Equal("plus", planType);
    }

    [Fact]
    public async Task IncompleteNotificationsNeverTriggerLoginAndExplicitLogoutClearsEvenAStalePlan()
    {
        var connection = new FakeConnection();
        await using var session = new CodexAppServerProtocolSession(connection);
        var changes = new List<string?>();
        session.AccountUpdated += (_, value) => changes.Add(value);
        await session.StartAsync(TestContext.Current.CancellationToken);
        connection.Notify("account/updated");
        connection.Notify("account/updated", "{}");
        connection.Notify("account/updated", "[]");
        connection.Notify("account/updated", """{"planType":null}""");
        Assert.Empty(changes);
        connection.Notify("account/updated", """{"authMode":"chatgpt","planType":"plus"}""");
        connection.Notify("account/updated", """{"authMode":null,"planType":"plus"}""");
        Assert.Equal(["plus", null], changes);
    }

    [Fact]
    public async Task StartAsync_TimesOutWhenAppServerDoesNotRespond()
    {
        var connection = new FakeConnection { HangRequests = true };
        await using var session = new CodexAppServerProtocolSession(
            connection,
            requestTimeout: TimeSpan.FromMilliseconds(20));

        CodexAppServerException exception = await Assert.ThrowsAsync<CodexAppServerException>(
            async () => await session.StartAsync(TestContext.Current.CancellationToken));

        Assert.Equal("Codex app-server request timed out.", exception.Message);
        Assert.Equal(AppServerFailure.Timeout, exception.Failure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlowReadHasAnExtendedRetryButReturnsToTheNormalDeadlineAfterSuccess(bool account)
    {
        var connection = new FakeConnection();
        await using var session = new CodexAppServerProtocolSession(connection, TimeSpan.FromMilliseconds(600));
        CancellationToken token = TestContext.Current.CancellationToken;
        await session.StartAsync(token);
        Task<string> Read() => account ? session.ReadAccountAsync(token) : session.ReadRateLimitsAsync(token);
        connection.HangRequests = true;
        await Assert.ThrowsAsync<CodexAppServerException>(Read);
        connection.HangRequests = false;
        if (!account) _ = await session.ReadAccountAsync(token);
        connection.ResponseDelay = TimeSpan.FromMilliseconds(850);

        Assert.Equal("{}", await Read());
        var next = await Assert.ThrowsAsync<CodexAppServerException>(Read);
        Assert.Equal(AppServerFailure.Timeout, next.Failure);
    }

    [Fact]
    public async Task CallerCancellationDoesNotTurnIntoAConnectionWarning()
    {
        var connection = new FakeConnection();
        await using var session = new CodexAppServerProtocolSession(connection);
        await session.StartAsync(TestContext.Current.CancellationToken);
        connection.HangRequests = true;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var read = session.ReadAccountAsync(source.Token);
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await read);
    }

    [Fact]
    public async Task ASlowAccountCheckDoesNotDiscardAnOutstandingSlowLimitsRetry()
    {
        var connection = new FakeConnection();
        await using var session = new CodexAppServerProtocolSession(connection, TimeSpan.FromMilliseconds(600));
        var token = TestContext.Current.CancellationToken;
        await session.StartAsync(token);
        connection.HangRequests = true;
        await Assert.ThrowsAsync<CodexAppServerException>(() => session.ReadRateLimitsAsync(token));
        await Assert.ThrowsAsync<CodexAppServerException>(() => session.ReadAccountAsync(token));
        connection.HangRequests = false;
        connection.ResponseDelay = TimeSpan.FromMilliseconds(850);
        Assert.Equal("{}", await session.ReadAccountAsync(token));
        Assert.Equal("{}", await session.ReadRateLimitsAsync(token));
    }

    private sealed class FakeConnection : IJsonRpcConnection
    {
        public bool IsClosed => false;

        public event EventHandler<JsonRpcNotification>? NotificationReceived;

        public bool Started { get; private set; }

        public List<Call> Calls { get; } = [];

        public bool HangRequests { get; set; }
        public TimeSpan ResponseDelay { get; set; }

        public void Start() => Started = true;

        public async Task<string> RequestAsync(string method, object? parameters, CancellationToken cancellationToken)
        {
            Calls.Add(new Call($"request:{method}", JsonSerializer.Serialize(parameters)));
            if (HangRequests)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            if (ResponseDelay > TimeSpan.Zero) await Task.Delay(ResponseDelay, cancellationToken);
            return "{}";
        }

        public Task NotifyAsync(string method, object? parameters, CancellationToken cancellationToken)
        {
            Calls.Add(new Call($"notify:{method}", JsonSerializer.Serialize(parameters)));
            return Task.CompletedTask;
        }

        public void Notify(string method, string? paramsJson = null)
        {
            JsonElement? parameters = paramsJson is null
                ? null
                : JsonDocument.Parse(paramsJson).RootElement.Clone();
            NotificationReceived?.Invoke(this, new JsonRpcNotification(method, parameters));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed record Call(string Method, string SerializedParameters);
}

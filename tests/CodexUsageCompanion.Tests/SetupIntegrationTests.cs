using System.Xml.Linq;
using CodexUsageCompanion.Installation;
using CodexUsageCompanion.Usage;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class SetupIntegrationTests
{
    [Fact]
    public void TaskRequiresCorrectUserPathAndOnlyOneBackgroundAction()
    {
        var p = new InstallPaths(@"D:\中文 A&B\Test");
        string xml = WindowsStartup.Definition(p, "S-1-5-21-100");
        bool Owned(string text) => WindowsStartup.Matches(text, p.Executable, "S-1-5-21-100", @"PC\Owner");
        Assert.True(Owned(xml));
        Assert.False(Owned(xml.Replace("S-1-5-21-100", "S-1-5-21-101", StringComparison.Ordinal)));
        Assert.False(Owned(xml.Replace("A&amp;B", "another", StringComparison.Ordinal)));
        Assert.False(Owned(xml.Replace("--background", "--setup", StringComparison.Ordinal)));
        var task = XDocument.Parse(xml);
        var action = task.Descendants().Single(x => x.Name.LocalName == "Exec");
        action.AddAfterSelf(new XElement(action));
        Assert.False(Owned(task.ToString()));
        Assert.Contains("LeastPrivilege", xml);
        Assert.Contains("EventID=201", xml);
        Assert.Contains("OpenAI.Codex_2p2nqsd0c76g0!App", xml);
    }

    [Fact, Trait("Category", "WindowsDesktop")]
    public async Task CurrentUserPipeSupportsMoreThanOneCommandAndStopsCleanly()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var seen = new List<ControlRequest>();
        var server = CompanionControl.ListenAsync(request =>
        {
            seen.Add(request);
            return Task.FromResult(new HostReport(HostStatus.Collapsed, AccountStatus.SignIn));
        }, timeout.Token);
        try
        {
            foreach (var command in new[] { ControlRequest.Status, ControlRequest.Expand, ControlRequest.Refresh })
            {
                var response = await CompanionControl.QueryAsync(Environment.ProcessId, command);
                Assert.Equal(new HostReport(HostStatus.Collapsed, AccountStatus.SignIn), response);
            }
            Assert.Equal([ControlRequest.Status, ControlRequest.Expand, ControlRequest.Refresh], seen);
        }
        finally
        {
            await timeout.CancelAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        }
        Assert.Null(await CompanionControl.QueryAsync(Environment.ProcessId, ControlRequest.Status, 80));
    }

    [Theory]
    [InlineData(SyncState.Synced, SyncProblem.None, AccountStatus.Synced, "已同步")]
    [InlineData(SyncState.Offline, SyncProblem.CliMissing, AccountStatus.MissingCli, "未找到 Codex CLI")]
    [InlineData(SyncState.Offline, SyncProblem.CliStart, AccountStatus.CannotStart, "CLI 无法启动")]
    [InlineData(SyncState.AuthenticationRequired, SyncProblem.None, AccountStatus.SignIn, "请先登录 Codex")]
    [InlineData(SyncState.Syncing, SyncProblem.Service, AccountStatus.Unavailable, "额度服务暂不可用")]
    [InlineData(SyncState.Offline, SyncProblem.Timeout, AccountStatus.Unavailable, "连接超时，自动重试")]
    [InlineData(SyncState.Syncing, SyncProblem.Timeout, AccountStatus.Unavailable, "连接超时，自动重试")]
    [InlineData(SyncState.Offline, SyncProblem.Connection, AccountStatus.Unavailable, "连接失败，自动重试")]
    public void SetupAndCompanionCommunicateTheSameProblem(SyncState state, SyncProblem problem,
        AccountStatus expected, string expectedText)
    {
        var snapshot = new UsageSnapshot(null, null, null, null, state, DateTimeOffset.UtcNow) { Problem = problem };
        Assert.Equal(expected, HostReport.AccountFor(snapshot));
        Assert.Equal(expectedText, UsageDisplayModel.FromSnapshot(snapshot, TimeZoneInfo.Utc).StatusText);
    }
}

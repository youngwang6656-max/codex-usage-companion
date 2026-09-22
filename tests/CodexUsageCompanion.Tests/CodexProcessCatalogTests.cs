using CodexUsageCompanion.Windows;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class CodexProcessCatalogTests
{
    [Fact]
    public void GetKnownProcesses_CachesResolvedCodexPathsUntilInvalidated()
    {
        var provider = new FakeProcessProvider
        {
            Snapshots =
            [
                new(
                    101,
                    @"C:\Program Files\WindowsApps\OpenAI.Codex_1\app\ChatGPT.exe",
                    ProcessStartTimeUtcTicks: 1234),
                new(
                    102,
                    @"C:\Program Files\WindowsApps\OpenAI.ChatGPT_1\app\ChatGPT.exe",
                    ProcessStartTimeUtcTicks: 2234),
            ],
        };
        var catalog = new CodexProcessCatalog(provider);

        IReadOnlyDictionary<uint, CodexProcessInfo> first = catalog.GetKnownProcesses();
        IReadOnlyDictionary<uint, CodexProcessInfo> second = catalog.GetKnownProcesses();

        Assert.Equal(1, provider.Reads);
        Assert.Single(first);
        Assert.Equal(first, second);
        Assert.Equal(
            @"C:\Program Files\WindowsApps\OpenAI.Codex_1\app\ChatGPT.exe",
            first[101].ExecutablePath);
        Assert.Equal(1234, first[101].ProcessStartTimeUtcTicks);
        Assert.False(first.ContainsKey(102));
    }

    [Fact]
    public void Invalidate_ForcesOneFreshProcessResolution()
    {
        var provider = new FakeProcessProvider
        {
            Snapshots =
            [
                new(
                    101,
                    @"C:\Program Files\WindowsApps\OpenAI.Codex_1\app\ChatGPT.exe",
                    ProcessStartTimeUtcTicks: 1001),
            ],
        };
        var catalog = new CodexProcessCatalog(provider);
        _ = catalog.GetKnownProcesses();
        catalog.Invalidate();
        provider.Snapshots =
        [
            new(
                202,
                @"C:\Program Files\WindowsApps\OpenAI.Codex_2\app\ChatGPT.exe",
                ProcessStartTimeUtcTicks: 2002),
        ];

        IReadOnlyDictionary<uint, CodexProcessInfo> refreshed = catalog.GetKnownProcesses();

        Assert.Equal(2, provider.Reads);
        Assert.False(refreshed.ContainsKey(101));
        Assert.True(refreshed.ContainsKey(202));
    }

    [Fact]
    public void TryRefreshKnownProcess_SamePidWithNewStartTimeReplacesGeneration()
    {
        var provider = new FakeProcessProvider
        {
            Snapshots =
            [
                new(
                    101,
                    @"C:\Program Files\WindowsApps\OpenAI.Codex_1\app\ChatGPT.exe",
                    ProcessStartTimeUtcTicks: 1001),
            ],
        };
        var catalog = new CodexProcessCatalog(provider);
        Assert.Equal(1001, catalog.GetKnownProcesses()[101].ProcessStartTimeUtcTicks);
        provider.Snapshots =
        [
            new(
                101,
                @"C:\Program Files\WindowsApps\OpenAI.Codex_2\app\ChatGPT.exe",
                ProcessStartTimeUtcTicks: 1002),
        ];

        bool found = catalog.TryRefreshKnownProcess(101, out CodexProcessInfo? refreshed);

        Assert.True(found);
        Assert.NotNull(refreshed);
        Assert.Equal(1002, refreshed.ProcessStartTimeUtcTicks);
        Assert.Equal(refreshed, catalog.GetKnownProcesses()[101]);
    }

    [Fact]
    public void GetKnownProcesses_ZeroStartTimeIsNotAStableGeneration()
    {
        var provider = new FakeProcessProvider
        {
            Snapshots =
            [
                new(
                    101,
                    @"C:\Program Files\WindowsApps\OpenAI.Codex_1\app\ChatGPT.exe",
                    ProcessStartTimeUtcTicks: 0),
            ],
        };
        var catalog = new CodexProcessCatalog(provider);

        IReadOnlyDictionary<uint, CodexProcessInfo> processes =
            catalog.GetKnownProcesses();

        Assert.Empty(processes);
    }

    [Fact]
    public void TryRefreshKnownProcess_UnchangedGenerationDoesNotResolvePathAgain()
    {
        var provider = new FakeProcessProvider
        {
            Snapshots =
            [
                new(
                    101,
                    @"C:\Program Files\WindowsApps\OpenAI.Codex_1\app\ChatGPT.exe",
                    ProcessStartTimeUtcTicks: 1001),
            ],
        };
        var catalog = new CodexProcessCatalog(provider);
        _ = catalog.GetKnownProcesses();

        Assert.True(catalog.TryRefreshKnownProcess(101, out _));

        Assert.Equal(1, provider.GenerationReads);
        Assert.Equal(0, provider.ExactReads);
    }

    private sealed class FakeProcessProvider : IProcessSnapshotProvider
    {
        public int Reads { get; private set; }

        public int ExactReads { get; private set; }

        public int GenerationReads { get; private set; }

        public IReadOnlyList<ProcessSnapshot> Snapshots { get; set; } = [];

        public IReadOnlyList<ProcessSnapshot> GetChatGptProcesses()
        {
            Reads++;
            return Snapshots;
        }

        public ProcessSnapshot? GetChatGptProcess(uint processId)
        {
            ExactReads++;
            return Snapshots.FirstOrDefault(snapshot => snapshot.ProcessId == processId);
        }

        public long? GetProcessStartTimeUtcTicks(uint processId)
        {
            GenerationReads++;
            return Snapshots.FirstOrDefault(snapshot => snapshot.ProcessId == processId)
                ?.ProcessStartTimeUtcTicks;
        }
    }
}

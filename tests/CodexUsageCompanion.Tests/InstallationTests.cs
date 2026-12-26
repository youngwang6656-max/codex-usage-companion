using CodexUsageCompanion.Installation;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class InstallationTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("伴随组件 setup ");
    private readonly InstallPaths _paths;
    private readonly string _source;
    private readonly FakeSystem _system = new();
    private readonly SetupEngine _engine;

    public InstallationTests()
    {
        _paths = new InstallPaths(_root.FullName);
        _source = Path.Combine(_root.FullName, "安装 包.exe");
        File.WriteAllBytes(_source, [77, 90, 1, 2, 3]);
        PackageIntegrity.Seal(_source);
        _engine = new SetupEngine(_paths, _source, _system);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private void Previous(bool running = true, bool enabled = true)
    {
        Directory.CreateDirectory(_paths.Directory);
        File.WriteAllText(_paths.Executable, "old");
        File.WriteAllText(Path.Combine(_paths.Directory, "wpfgfx_cor3.dll"), "old dll");
        File.WriteAllText(Path.Combine(_paths.Directory, "notes.txt"), "unrelated");
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.Settings)!);
        File.WriteAllText(_paths.Settings, "collapsed");
        _system.Current = new("old definition", enabled);
        _system.ActivePath = running ? _paths.Executable : null;
    }

    private void AssertPrevious(bool running = true, bool enabled = true)
    {
        Assert.Equal("old", File.ReadAllText(_paths.Executable));
        Assert.Equal("old dll", File.ReadAllText(Path.Combine(_paths.Directory, "wpfgfx_cor3.dll")));
        Assert.Equal("unrelated", File.ReadAllText(Path.Combine(_paths.Directory, "notes.txt")));
        Assert.Equal("collapsed", File.ReadAllText(_paths.Settings));
        Assert.Equal(new StartupBackup("old definition", enabled), _system.Current);
        Assert.Equal(running ? _paths.Executable : null, _system.ActivePath);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("short")]
    [InlineData("changed")]
    public void InvalidPackageDoesNotTouchWorkingInstallation(string fault)
    {
        Previous();
        if (fault == "missing") File.Delete(_source);
        else if (fault == "short") File.WriteAllText(_source, "MZ");
        else using (var stream = File.OpenWrite(_source)) stream.WriteByte(0);
        var result = _engine.Install();
        Assert.Equal(SetupStep.Package, result.Failure);
        Assert.False(result.AllowTemporary);
        Assert.Empty(_system.Events);
        AssertPrevious();
    }

    [Fact]
    public void FirstInstallConfirmsRunningWithoutNeedingAnOpenHost()
    {
        var result = _engine.Install();
        Assert.True(result.Success);
        Assert.Equal(File.ReadAllBytes(_source), File.ReadAllBytes(_paths.Executable));
        Assert.Equal(_paths.Executable, _system.ActivePath);
        Assert.True(_system.Current!.Enabled);
        Assert.True(_system.Listed);
        Assert.Equal(["capture", "register", "start-task", "list"], _system.Events);
    }

    [Theory]
    [InlineData("capture")]
    [InlineData("register")]
    public void RestrictedFirstInstallationNeedsExplicitConsentAndCanRetry(string failure)
    {
        _system.FailAt = failure;
        var denied = _engine.Install();
        Assert.Equal(SetupStep.Startup, denied.Failure);
        Assert.True(denied.AllowTemporary);
        Assert.Null(_system.Current);
        Assert.Null(_system.ActivePath);
        Assert.False(File.Exists(_paths.Executable));
        var result = _engine.RunTemporary();
        Assert.True(result.Success);
        Assert.True(result.Temporary);
        Assert.Equal(_source, _system.ActivePath);
        Assert.Null(_system.Current);
        Assert.False(_system.Listed);
        _system.FailAt = null;
        Assert.True(_engine.Install().Success);
        Assert.Equal(_paths.Executable, _system.ActivePath);
    }

    [Fact]
    public void RestrictedUpgradeDoesNotStopTheOldInstance()
    {
        Previous();
        _system.FailAt = "capture";
        var failure = _engine.Install();
        Assert.False(failure.AllowTemporary);
        Assert.Equal(["capture"], _system.Events);
        AssertPrevious();
    }

    [Theory]
    [InlineData("register", true, true)]
    [InlineData("start-task", true, true)]
    [InlineData("list", true, true)]
    [InlineData("start-task", false, false)]
    [InlineData("register", true, false)]
    public void FailedUpgradeRestoresFilesSettingsTaskAndPriorProcess(string failure, bool running, bool enabled)
    {
        Previous(running, enabled);
        _system.FailAt = failure;
        _system.OnStartTask = () => File.WriteAllText(_paths.Settings, "changed");
        var result = _engine.Install();
        Assert.False(result.Success);
        Assert.True(result.Restored);
        Assert.False(result.AllowTemporary);
        AssertPrevious(running, enabled);
    }

    [Fact]
    public void LockedLibraryDoesNotLeaveMixedVersions()
    {
        Previous();
        using var handle = File.OpenRead(Path.Combine(_paths.Directory, "wpfgfx_cor3.dll"));
        var result = _engine.Install();
        Assert.Equal(SetupStep.Files, result.Failure);
        Assert.True(result.Restored);
        AssertPrevious();
    }

    [Fact]
    public void UninstallRemovesOnlyOwnedFilesAndKeepsPersonalSettings()
    {
        Previous();
        Assert.True(_engine.Install().Success);
        Assert.False(File.Exists(Path.Combine(_paths.Directory, "wpfgfx_cor3.dll")));
        Assert.True(_engine.Uninstall().Success);
        Assert.False(File.Exists(_paths.Executable));
        Assert.Equal("unrelated", File.ReadAllText(Path.Combine(_paths.Directory, "notes.txt")));
        Assert.Equal("collapsed", File.ReadAllText(_paths.Settings));
        Assert.Null(_system.Current);
        Assert.Null(_system.ActivePath);
        Assert.False(_system.Listed);
    }

    [Fact]
    public void FailedRemovalRestoresOriginalInstallation()
    {
        Previous();
        _system.FailAt = "remove";
        Assert.False(_engine.Uninstall().Success);
        AssertPrevious();
    }

    [Fact]
    public void TaskRestoreErrorStillReopensKnownGoodFilesAndIsReported()
    {
        Previous();
        _system.FailAt = "restore";
        _system.OnStartTask = () => throw new IOException("launch failed");
        var result = _engine.Install();
        Assert.Equal(SetupStep.Process, result.Failure);
        Assert.False(result.Restored);
        Assert.NotNull(result.RecoveryError);
        Assert.False(_system.Current!.Enabled);
        Assert.Equal("old", File.ReadAllText(_paths.Executable));
        Assert.Equal(_paths.Executable, _system.ActivePath);
        Assert.True(result.CleanupPending);
    }

    [Fact]
    public void FailedFileRecoveryPreservesBackupAndDoesNotStartMixedFiles()
    {
        Previous();
        _system.OnStartTask = () =>
        {
            File.WriteAllText(Path.Combine(_paths.Directory, "wpfgfx_cor3.dll"), "unexpected file");
            throw new IOException("launch failed");
        };
        var result = _engine.Install();
        Assert.Equal(SetupStep.Process, result.Failure);
        Assert.NotNull(result.RecoveryError);
        Assert.False(result.Restored);
        Assert.False(_system.Current!.Enabled);
        Assert.Null(_system.ActivePath);
        string backup = Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(_paths.Directory)!, "*.update-*"));
        Assert.Equal("old", File.ReadAllText(Path.Combine(backup, InstallPaths.FileName)));
        Assert.Equal("old dll", File.ReadAllText(Path.Combine(backup, "wpfgfx_cor3.dll")));
    }

    [Fact]
    public void ReadOnlyUnchangedSettingsDoNotBlockRestorationOrCleanup()
    {
        Previous();
        _system.FailAt = "register";
        File.SetAttributes(_paths.Settings, FileAttributes.ReadOnly);
        try
        {
            var result = _engine.Install();
            Assert.True(result.Restored);
            Assert.False(result.CleanupPending);
            Assert.True(File.GetAttributes(_paths.Settings).HasFlag(FileAttributes.ReadOnly));
            AssertPrevious();
        }
        finally { File.SetAttributes(_paths.Settings, FileAttributes.Normal); }
    }

    private sealed class FakeSystem : ISetupSystem
    {
        public string? FailAt;
        public string? ActivePath;
        public StartupBackup? Current;
        public bool Listed;
        public Action? OnStartTask;
        public List<string> Events { get; } = [];

        private void Step(string name)
        {
            Events.Add(name);
            if (name == FailAt) throw new UnauthorizedAccessException("never show personal info");
        }

        public StartupBackup? Capture() { Step("capture"); return Current; }
        public void Disable() { Step("disable"); Current = Current! with { Enabled = false }; }
        public void Register() { Step("register"); Current = new("new definition", true); }
        public void Restore(StartupBackup? original) { Step("restore"); Current = original; }
        public void Remove() { Step("remove"); Current = null; }
        public void UpdateRegistration(bool install) { Step(install ? "list" : "unlist"); Listed = install; }
        public bool Running(string path) => ActivePath == path;
        public void Stop(string path)
        {
            Assert.Equal(ActivePath, path);
            Step("stop");
            ActivePath = null;
        }
        public void Start(string path, bool viaTask)
        {
            Assert.Null(ActivePath);
            if (viaTask) OnStartTask?.Invoke();
            Step(viaTask ? "start-task" : "start");
            ActivePath = path;
        }
    }
}

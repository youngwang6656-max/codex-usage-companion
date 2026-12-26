namespace CodexUsageCompanion.Installation;

public sealed record InstallPaths(string LocalData)
{
    public const string Product = "CodexUsageCompanion";
    public const string FileName = Product + ".exe";
    public string Directory => Path.Combine(LocalData, "Programs", Product);
    public string Executable => Path.Combine(Directory, FileName);
    public string Settings => Path.Combine(LocalData, Product, "settings.json");

    public static InstallPaths Current()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(local) || !System.IO.Directory.Exists(local)
            || local.Contains(@"\AC\#!sandbox.", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Use the desktop user's local application data directory.");
        return new InstallPaths(local);
    }
}

public enum SetupStep { Package, Files, Startup, Process, Registration, Uninstall }
public sealed record StartupBackup(string Xml, bool Enabled);
internal sealed class StartupRequestException : Exception
{
    public StartupRequestException(Exception cause) : base("Windows rejected the task launch.", cause)
        => HResult = cause.HResult;
}

public interface ISetupSystem
{
    StartupBackup? Capture();
    void Disable();
    void Register();
    void Restore(StartupBackup? original);
    void Remove();
    void UpdateRegistration(bool install);
    bool Running(string path);
    void Stop(string path);
    void Start(string path, bool viaTask);
}

public sealed record SetupResult(SetupStep? Failure = null, int ErrorCode = 0,
    bool Restored = false, int? RecoveryError = null, bool AllowTemporary = false,
    bool Temporary = false, bool CleanupPending = false)
{
    public bool Success => Failure is null;
}

// All Windows integrations are behind the same boundary. The state transitions and
// file rollback run unchanged in the isolated installer tests.
public sealed class SetupEngine(InstallPaths paths, string source, ISetupSystem system)
{
    public SetupResult Install(IProgress<SetupStep>? progress = null) => Change(true, progress);
    public SetupResult Uninstall(IProgress<SetupStep>? progress = null) => Change(false, progress);

    public SetupResult RunTemporary()
    {
        var step = SetupStep.Package;
        try
        {
            PackageIntegrity.Verify(source);
            if (File.Exists(paths.Executable)) throw new InvalidOperationException();
            step = SetupStep.Process;
            system.Start(source, viaTask: false);
            return new(Temporary: true);
        }
        catch (Exception e) { return new(step, e.HResult); }
    }

    private SetupResult Change(bool install, IProgress<SetupStep>? progress)
    {
        var step = SetupStep.Package;
        void Report(SetupStep value) { step = value; progress?.Report(step); }
        bool hadInstall = File.Exists(paths.Executable);
        bool sameBinary = string.Equals(Path.GetFullPath(source), paths.Executable, StringComparison.OrdinalIgnoreCase);
        StartupBackup? startup = null;
        bool changedTask = false, wasRunning = false, wasTemporary = false, startAttempted = false;
        var files = new InstallFiles(paths);
        try
        {
            if (install)
            {
                Report(SetupStep.Package);
                PackageIntegrity.Verify(source);
            }

            Report(SetupStep.Files);
            files.CheckTarget();
            if (!install && !hadInstall) throw new FileNotFoundException();

            Report(SetupStep.Startup);
            startup = system.Capture();
            if (install && !sameBinary)
            {
                Report(SetupStep.Files);
                files.Stage(source);
            }
            Report(SetupStep.Process);
            wasRunning = hadInstall && system.Running(paths.Executable);
            wasTemporary = install && !sameBinary && system.Running(source);

            if (startup is { Enabled: true } && !sameBinary)
            {
                Report(SetupStep.Startup);
                changedTask = true;
                system.Disable();
            }

            Report(SetupStep.Process);
            if (wasTemporary) system.Stop(source);
            if (wasRunning && !sameBinary) system.Stop(paths.Executable);

            Report(install ? SetupStep.Files : SetupStep.Uninstall);
            if (!sameBinary)
            {
                files.Switch(install);
            }
            else if (!install)
            {
                // A running image must first hand off to an external copy.
                throw new IOException("The running installer is inside the target directory.");
            }

            Report(SetupStep.Startup);
            changedTask = true;
            if (install)
            {
                system.Register();
                Report(SetupStep.Process);
                startAttempted = !sameBinary || !wasRunning;
                system.Start(paths.Executable, viaTask: true);
            }
            else
            {
                system.Remove();
            }

            Report(SetupStep.Registration);
            system.UpdateRegistration(install);
            return new(CleanupPending: !files.Cleanup());
        }
        catch (Exception error)
        {
            if (error is StartupRequestException) step = SetupStep.Startup;
            int? recoveryError = null;
            void Recover(Action action)
            {
                try { action(); }
                catch (Exception e) { recoveryError ??= e.HResult; }
            }

            bool mayHaveStarted = install && files.Changed && changedTask;
            if (mayHaveStarted)
                Recover(() => { if (system.Capture()?.Enabled == true) system.Disable(); });
            if (startAttempted || mayHaveStarted)
                Recover(() => { if (system.Running(paths.Executable)) system.Stop(paths.Executable); });
            Recover(files.Rollback);
            // Never re-enable a task pointing at a partial set of files. If only
            // the scheduler is unavailable we can still reopen the original app.
            if (changedTask && files.OriginalFilesReady) Recover(() => system.Restore(startup));
            if (wasRunning && files.OriginalFilesReady)
                Recover(() => { if (!system.Running(paths.Executable)) system.Start(paths.Executable, viaTask: false); });
            if (wasTemporary && recoveryError is null)
                Recover(() => { if (!system.Running(source)) system.Start(source, viaTask: false); });

            bool cleaned = recoveryError is null && files.Cleanup();
            return new(step, error.HResult,
                Restored: hadInstall && recoveryError is null && (changedTask || files.Changed),
                RecoveryError: recoveryError,
                AllowTemporary: install && !hadInstall && startup is null && step == SetupStep.Startup
                    && recoveryError is null && !File.Exists(paths.Executable),
                CleanupPending: !cleaned);
        }
    }
}

using System.Diagnostics;

namespace CodexUsageCompanion.Installation;

public sealed record InstallationStatus(bool Installed, bool Temporary, bool? StartupEnabled,
    bool Running, HostReport? Report, int? SchedulerError = null);

public interface ISetupSession
{
    bool Installed { get; }
    string? InstalledVersion { get; }
    SetupResult Change(bool install, IProgress<SetupStep> progress);
    SetupResult RunTemporary();
    Task<InstallationStatus> CheckAsync(bool temporary, ControlRequest request);
}

public sealed class SetupSession(InstallPaths paths, string source) : ISetupSession
{
    public bool Installed => File.Exists(paths.Executable);
    public string? InstalledVersion
    {
        get
        {
            try { return Installed ? FileVersionInfo.GetVersionInfo(paths.Executable).ProductVersion?.Split('+')[0] : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            { return null; }
        }
    }

    public SetupResult Change(bool install, IProgress<SetupStep> progress)
    {
        if (install && Version.TryParse(InstalledVersion, out var previous) &&
            previous > typeof(SetupSession).Assembly.GetName().Version)
            return new(SetupStep.Package, unchecked((int)0x80070666)); // ERROR_PRODUCT_VERSION
        var engine = new SetupEngine(paths, source, new WindowsSetupSystem(paths));
        return install ? engine.Install(progress) : engine.Uninstall(progress);
    }

    public SetupResult RunTemporary() => new SetupEngine(paths, source, new WindowsSetupSystem(paths)).RunTemporary();

    public async Task<InstallationStatus> CheckAsync(bool temporary, ControlRequest request)
    {
        bool? enabled = null;
        int? error = null;
        if (!temporary)
        {
            try { enabled = new WindowsStartup(paths).Capture()?.Enabled ?? false; }
            catch (Exception e) { error = e.HResult; }
        }

        using Process? process = ProcessOwner.Find(temporary ? source : paths.Executable);
        HostReport? report = process is not null
            ? await CompanionControl.QueryAsync(process.Id, request).ConfigureAwait(false) : null;
        return new(Installed, temporary, enabled, process is not null && !process.HasExited, report, error);
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace CodexUsageCompanion.Installation;

public static class ProcessOwner
{
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    public static bool IsCurrentUserAndSession(Process process)
    {
        using Process self = Process.GetCurrentProcess();
        if (process.SessionId != self.SessionId || !OpenProcessToken(process.SafeHandle, 0x0008, out var token))
            return false;
        using (token)
        using (var owner = new WindowsIdentity(token.DangerousGetHandle()))
        using (var current = WindowsIdentity.GetCurrent())
            return current.User is not null && current.User == owner.User;
    }

    public static Process? Find(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        foreach (int pid in Candidates(name))
        {
            Process? candidate = null;
            try
            {
                candidate = Process.GetProcessById(pid);
                if (candidate.Id != Environment.ProcessId &&
                    string.Equals(candidate.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase) &&
                    IsCurrentUserAndSession(candidate) && !candidate.HasExited)
                {
                    Process match = candidate;
                    candidate = null;
                    return match;
                }
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or ArgumentException) { }
            finally { candidate?.Dispose(); }
        }
        return null;
    }

    private static int[] Candidates(string name) => Process.GetProcessesByName(name)
        .Select(p => { using (p) return p.Id; }).ToArray();
}

public sealed class WindowsSetupSystem : ISetupSystem
{
    private readonly InstallPaths paths;
    private readonly WindowsStartup _startup;
    private readonly string _registrationName;
    public WindowsSetupSystem(InstallPaths paths) : this(paths, InstallPaths.Product) { }
    internal WindowsSetupSystem(InstallPaths paths, string registrationName)
    {
        this.paths = paths;
        _registrationName = registrationName;
        _startup = new(paths, registrationName);
    }
    public StartupBackup? Capture() => _startup.Capture();
    public void Disable() => _startup.Disable();
    public void Register() => _startup.Register();
    public void Restore(StartupBackup? original) => _startup.Restore(original);
    public void Remove() => _startup.Remove();

    public bool Running(string path)
    {
        using var process = ProcessOwner.Find(path);
        return process is not null;
    }

    public void Stop(string path)
    {
        using Process? process = ProcessOwner.Find(path);
        if (process is null) return;
        var receipt = CompanionControl.QueryAsync(process.Id, ControlRequest.Stop, 700).GetAwaiter().GetResult();
        if (receipt is null && !process.HasExited && IsLegacy(path))
        {
            // Only a verified, installed 1.0 instance used the session-wide event.
            using var shutdown = EventWaitHandle.OpenExisting(@"Local\CodexUsageCompanion.Shutdown");
            shutdown.Set();
        }
        if (!process.WaitForExit(12000) || Running(path))
            throw new TimeoutException("The old process did not release its files.");
    }

    private static bool IsLegacy(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return info.FileMajorPart == 1 && info.FileMinorPart == 0
            && string.Equals(info.OriginalFilename, "CodexUsageCompanion.dll", StringComparison.OrdinalIgnoreCase);
    }

    public void Start(string path, bool viaTask)
    {
        // A logon or Desktop event can race registration. Always require a
        // sustained response, even if Windows already started the new image.
        bool alreadyRunning = Running(path);
        using var launched = viaTask || alreadyRunning ? null : Process.Start(new ProcessStartInfo(path)
        {
            WorkingDirectory = Path.GetDirectoryName(path)!,
            UseShellExecute = false,
            Arguments = "--background",
        }) ?? throw new InvalidOperationException("No process was created.");
        if (viaTask && !alreadyRunning)
        {
            try { _startup.Run(); }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or FileNotFoundException)
            {
                throw new StartupRequestException(e);
            }
        }
        bool requireAnswer = viaTask || !IsLegacy(path);
        var watch = Stopwatch.StartNew();
        int? pid = null;
        var alive = TimeSpan.Zero;
        while (watch.Elapsed < TimeSpan.FromSeconds(15))
        {
            if (launched?.HasExited == true) throw new InvalidOperationException("The component exited.");
            using Process? process = ProcessOwner.Find(path);
            if (process is not null)
            {
                if (pid != process.Id) { pid = process.Id; alive = watch.Elapsed; }
                if (watch.Elapsed - alive >= TimeSpan.FromSeconds(1) &&
                    (!requireAnswer || CompanionControl.QueryAsync(process.Id, ControlRequest.Status, 600)
                        .GetAwaiter().GetResult() is not null) && !process.HasExited) return;
            }
            else if (pid is not null) throw new InvalidOperationException("The component exited.");
            Thread.Sleep(150);
        }
        throw new TimeoutException("No startup acknowledgement.");
    }

    public void UpdateRegistration(bool install)
    {
        string uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + _registrationName;
        const string legacy = @"Software\Microsoft\Windows\CurrentVersion\Run";
        using var previous = Registry.CurrentUser.OpenSubKey(uninstall);
        var saved = previous?.GetValueNames().ToDictionary(n => n, n =>
            (Value: previous.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!,
             Kind: previous.GetValueKind(n)));
        previous?.Dispose();
        try
        {
            if (install)
            {
                using var entry = Registry.CurrentUser.CreateSubKey(uninstall);
                entry.SetValue("DisplayName", "Codex 用量伴随组件");
                entry.SetValue("DisplayVersion", typeof(WindowsSetupSystem).Assembly.GetName().Version!.ToString(3));
                entry.SetValue("DisplayIcon", paths.Executable);
                entry.SetValue("InstallLocation", paths.Directory);
                entry.SetValue("UninstallString", $"\"{paths.Executable}\" --uninstall");
                entry.SetValue("ModifyPath", $"\"{paths.Executable}\" --manage");
                entry.SetValue("NoRepair", 1);
            }
            else Registry.CurrentUser.DeleteSubKey(uninstall, throwOnMissingSubKey: false);

            // The old Run value is removed last, once task registration AND launch succeeded.
            using var run = Registry.CurrentUser.OpenSubKey(legacy);
            if (run?.GetValue(_registrationName) is string old &&
                (old.Trim('"').Equals(paths.Executable, StringComparison.OrdinalIgnoreCase)
                 || old.StartsWith($"\"{paths.Executable}\" ", StringComparison.OrdinalIgnoreCase)
                 || old.StartsWith(paths.Executable + " ", StringComparison.OrdinalIgnoreCase)))
            {
                using var writable = Registry.CurrentUser.OpenSubKey(legacy, writable: true);
                writable?.DeleteValue(_registrationName, throwOnMissingValue: false);
            }
        }
        catch
        {
            if (saved is null) Registry.CurrentUser.DeleteSubKey(uninstall, false);
            else
            {
                using var entry = Registry.CurrentUser.CreateSubKey(uninstall);
                foreach (string name in entry.GetValueNames().Except(saved.Keys)) entry.DeleteValue(name);
                foreach (var (key, value) in saved) entry.SetValue(key, value.Value, value.Kind);
            }
            throw;
        }
    }
}

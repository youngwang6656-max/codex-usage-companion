using System.Diagnostics;
using System.IO;
using System.Xml.Linq;
using System.Windows.Threading;
using CodexUsageCompanion;
using CodexUsageCompanion.Installation;
using CodexUsageCompanion.Windows;
using Microsoft.Win32;

internal static partial class Program
{
    private static int CheckLiveDesktop()
    {
        try
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var paths = InstallPaths.Current();
            var startup = new WindowsStartup(paths).Capture();
            using var component = ProcessOwner.Find(paths.Executable);
            using var source = new Win32WindowSnapshotSource();
            source.Start();
            var state = CodexWindowSelector.Select(source.GetCandidates(), source.GetForegroundWindow());
            Console.WriteLine($"User task enabled={startup?.Enabled}, owned running component={component is not null}, " +
                $"recognized={state is not null}, visible={state?.IsVisible}, minimized={state?.IsMinimized}");
            return state is null ? 1 : 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Desktop check failed: {ex.GetType().Name} 0x{ex.HResult:X8}");
            foreach (var frame in new StackTrace(ex, false).GetFrames().Take(8))
                Console.Error.WriteLine($"{frame.GetMethod()?.DeclaringType?.Name}.{frame.GetMethod()?.Name}");
            return 1;
        }
    }

    // This peer is compiled into the test harness only. It exercises the production
    // current-user pipe without competing with the user's real desktop singleton.
    private static async Task<int> RunSetupPeerAsync()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await CompanionControl.ListenAsync(request =>
        {
            if (request == ControlRequest.Stop) stop.CancelAfter(100);
            return Task.FromResult(new HostReport(HostStatus.Waiting, AccountStatus.NotChecked));
        }, stop.Token);
        return 0;
    }

    private static int TestWindowsInstallation(string peer, string package)
    {
        string id = "CodexUsageCompanion.Test." + Guid.NewGuid().ToString("N");
        string root = Path.Combine(Environment.CurrentDirectory, "artifacts", "安装 验证 " + id);
        string input = Path.GetFullPath(peer);
        string release = Path.GetFullPath(package);
        PackageIntegrity.Verify(release);
        Check(FileVersionInfo.GetVersionInfo(release).OriginalFilename == "CodexUsageCompanion.dll",
            "Expected a real product package.");
        Check(Path.GetFileName(input) == "CodexUsageCompanion.UiSmoke.exe" &&
            FileVersionInfo.GetVersionInfo(input).OriginalFilename == "CodexUsageCompanion.UiSmoke.dll",
            "Expected the separately published smoke peer.");
        Directory.CreateDirectory(root);
        var paths = new InstallPaths(root);
        var system = new WindowsSetupSystem(paths, id);
        var desktop = InstallPaths.Current();
        var original = new WindowsStartup(desktop).Capture();
        using var originalProcess = ProcessOwner.Find(desktop.Executable);
        string key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + id;
        bool Listed() { using var k = Registry.CurrentUser.OpenSubKey(key); return k is not null; }
        Check(system.Capture() == null && !Listed(), "Refusing to modify an existing entry.");
        // Keep the real download's long dotted basename for process discovery.
        string source = Path.Combine(root, Path.GetFileName(release));
        File.Copy(input, source);
        PackageIntegrity.Seal(source);
        var engine = new SetupEngine(paths, source, system);
        void Require(SetupResult result, string step)
        {
            Check(result.Success && !result.CleanupPending, $"{step} failed {result.Failure} " +
                $"0x{result.ErrorCode:X8} rollback={result.Restored} recovery={result.RecoveryError:X8}");
            Console.WriteLine("PASS: " + step);
        }
        try
        {
            var temporary = engine.RunTemporary();
            Require(temporary, "run temporarily from the downloaded file");
            Check(temporary.Temporary && system.Running(source) && system.Capture() is null && !Listed() &&
                !File.Exists(paths.Executable), "Temporary mode changed the installation.");
            Require(engine.Install(), "install isolated peer, register and run real interactive task");
            Check(!system.Running(source), "The temporary instance was not stopped.");
            var initial = system.Capture()!;
            var xml = XDocument.Parse(initial.Xml);
            Check(initial.Enabled && xml.Descendants().Count(n => n.Name.LocalName.EndsWith("Trigger",
                StringComparison.Ordinal)) == 2 && Listed(), "Task triggers or registration missing.");
            Check(system.Running(paths.Executable), "Task did not start the target.");
            foreach (bool uninstall in new[] { false, true })
            {
                string copy = MaintenanceCopy.Open(paths.Executable, uninstall);
                Check(SpinWait.SpinUntil(() => !Directory.Exists(copy), TimeSpan.FromSeconds(20)),
                    "Temporary maintenance copy was not removed.");
                Check(system.Running(paths.Executable) && system.Capture() == initial && Listed(),
                    "Closing maintenance must preserve installation and running process.");
            }
            Console.WriteLine("PASS: management and removal handoff copies cleaned up after cancellation.");
            Directory.CreateDirectory(Path.GetDirectoryName(paths.Settings)!);
            File.WriteAllText(paths.Settings, "keep");
            Require(engine.Install(), "repeat installation with running process");
            Check(File.ReadAllText(paths.Settings) == "keep", "User settings changed.");
            string legacy = Path.Combine(paths.Directory, "wpfgfx_cor3.dll");
            File.WriteAllText(legacy, "locked");
            using (File.OpenRead(legacy))
            {
                var failed = engine.Install();
                Check(failed.Failure == SetupStep.Files && failed.Restored &&
                    system.Capture()?.Enabled == true && system.Running(paths.Executable) &&
                    File.ReadAllText(paths.Settings) == "keep", $"Locked upgrade recovery: {failed}");
            }
            Console.WriteLine("PASS: real file lock, task restore, process restart and settings preservation");
            // Hold a reference to the real singleton so the release must exit before
            // constructing a host. This exercises a failed launch without attaching
            // another bar to the user's window or stopping their current component.
            if (originalProcess is not null && Mutex.TryOpenExisting(@"Local\CodexUsageCompanion.SingleInstance",
                out var instance))
            {
                using (instance)
                {
                    var duplicate = new SetupEngine(paths, release, system).Install();
                    Check(duplicate.Failure == SetupStep.Process && duplicate.Restored &&
                        system.Capture()?.Enabled == true && system.Running(paths.Executable) &&
                        FileVersionInfo.GetVersionInfo(paths.Executable).OriginalFilename == "CodexUsageCompanion.UiSmoke.dll"
                        && !originalProcess.HasExited, $"Duplicate launch rollback: {duplicate}");
                }
                Console.WriteLine("PASS: actual release duplicate exited, detected, rolled back, original desktop PID retained.");
            }
            Require(engine.Uninstall(), "remove isolated peer");
            Check(!system.Running(paths.Executable) && !Listed() && system.Capture() is null &&
                !File.Exists(paths.Executable) && File.ReadAllText(paths.Settings) == "keep", "Cleanup mismatch.");
            return 0;
        }
        finally
        {
            // Only this run's full GUID name and exact target are ever passed to the test system.
            if (system.Capture() is not null) { system.Disable(); system.Remove(); }
            if (system.Running(paths.Executable)) system.Stop(paths.Executable);
            if (system.Running(source)) system.Stop(source);
            if (Listed()) system.UpdateRegistration(false);
            Check(system.Capture() is null && !system.Running(paths.Executable) && !system.Running(source)
                && !Listed(), "Test residue.");
            Check(original == new WindowsStartup(InstallPaths.Current()).Capture(), "Original task changed.");
            File.Delete(source);
            Console.WriteLine("PASS: no test task, process or uninstall registration left; original task unchanged.");
        }
    }
}

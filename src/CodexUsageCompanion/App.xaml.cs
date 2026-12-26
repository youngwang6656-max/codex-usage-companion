using System.Threading;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CodexUsageCompanion.Installation;

namespace CodexUsageCompanion;

public partial class App : Application
{
    private const string MutexName = @"Local\CodexUsageCompanion.SingleInstance";
    private const string ShutdownEventName = @"Local\CodexUsageCompanion.Shutdown";
    private Mutex? _singleInstance;
    private EventWaitHandle? _shutdownEvent;
    private RegisteredWaitHandle? _shutdownRegistration;
    private Timer? _workingSetTimer;
    private CompanionHost? _host;
    private readonly CancellationTokenSource _control = new();
    private bool _closing;

    protected override void OnStartup(StartupEventArgs eventArgs)
    {
        base.OnStartup(eventArgs);

        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        if (eventArgs.Args.Contains("--verify-package"))
        {
            try
            {
                PackageIntegrity.Verify(Environment.ProcessPath!);
                var checkPaths = new InstallPaths(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
                var setup = new SetupWindow(checkPaths, Environment.ProcessPath!, false, false);
                setup.Measure(new Size(540, 556));
                setup.Arrange(new Rect(0, 0, 540, 556));
                if (setup.Checks.Items.Count != 5) throw new InvalidDataException();
                setup.Close();
                // Force WPF native rendering to load outside the developer's publish tree.
                var window = new UsageWindow();
                window.Measure(new Size(640, 50));
                window.Arrange(new Rect(0, 0, 640, 50));
                new System.Windows.Media.Imaging.RenderTargetBitmap(640, 50, 96, 96, PixelFormats.Pbgra32)
                    .Render(window);
                window.Close();
                Shutdown(0);
            }
            catch { Shutdown(12); }
            return;
        }

        if (!eventArgs.Args.Contains("--background") &&
            (eventArgs.Args.Length > 0 || !File.Exists(Path.ChangeExtension(Environment.ProcessPath, ".runtimeconfig.json"))))
        {
            OpenInstaller(eventArgs.Args);
            return;
        }

        _singleInstance = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        _host = CompanionHost.CreateDefault();
        _host.Start();
        _shutdownEvent = new EventWaitHandle(
            initialState: false,
            mode: EventResetMode.AutoReset,
            name: ShutdownEventName);
        _shutdownRegistration = ThreadPool.RegisterWaitForSingleObject(
            _shutdownEvent,
            (_, timedOut) =>
            {
                if (!timedOut)
                {
                    _ = Dispatcher.BeginInvoke(new Action(StopBackground));
                }
            },
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: true);
        _workingSetTimer = new Timer(
            _ => WorkingSetTrimmer.Trim(),
            null,
            TimeSpan.FromSeconds(15),
            TimeSpan.FromMinutes(5));
        _ = CompanionControl.ListenAsync(command => Dispatcher.InvokeAsync(() =>
        {
            if (_closing || _host is null) throw new InvalidOperationException();
            if (command == ControlRequest.Stop)
            {
                _ = Dispatcher.BeginInvoke(new Action(StopBackground));
                return new HostReport(HostStatus.Waiting, AccountStatus.NotChecked);
            }
            return _host.Inspect(command);
        }).Task, _control.Token);
    }

    private async void StopBackground()
    {
        if (_closing) return;
        _closing = true;
        try
        {
            if (_host is not null) await _host.DisposeAsync();
        }
        finally
        {
            _host = null;
            Shutdown();
        }
    }

    private void OpenInstaller(string[] args)
    {
        try
        {
            InstallPaths paths = InstallPaths.Current();
            string source = Environment.ProcessPath!;
            bool removing = args.Contains("--uninstall");
            if (paths.Executable.Equals(source, StringComparison.OrdinalIgnoreCase))
            {
                MaintenanceCopy.Open(source, removing);
                Shutdown();
                return;
            }
            _singleInstance = new Mutex(true, @"Local\CodexUsageCompanion.Setup", out bool created);
            if (!created)
            {
                _singleInstance.Dispose();
                _singleInstance = null;
                MessageBox.Show("安装窗口已打开，请回到该窗口继续。", "Codex 用量伴随组件");
                Shutdown(2);
                return;
            }
            var setup = new SetupWindow(paths, source, removing, args.Contains("--manage"));
            MainWindow = setup;
            setup.Closed += (_, _) => Shutdown(setup.ExitCode);
            setup.Show();
        }
        catch (Exception e)
        {
            MessageBox.Show($"无法启动安装程序。请在当前 Windows 桌面账户下重试。\n错误码 0x{e.HResult:X8}",
                "Codex 用量伴随组件", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs eventArgs)
    {
        _control.Cancel();
        _control.Dispose();
        _shutdownRegistration?.Unregister(null);
        _shutdownRegistration = null;
        _shutdownEvent?.Dispose();
        _shutdownEvent = null;
        _workingSetTimer?.Dispose();
        _workingSetTimer = null;

        if (_host is not null)
        {
            _host.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _host = null;
        }

        if (_singleInstance is not null)
        {
            _singleInstance.ReleaseMutex();
            _singleInstance.Dispose();
            _singleInstance = null;
        }

        base.OnExit(eventArgs);
    }
}

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using CodexUsageCompanion;
using CodexUsageCompanion.Installation;

internal static partial class Program
{
    private static void TestSetupWindow(string output, nint foreground)
    {
        var backend = new SimulatedSetup();
        var window = new SetupWindow(backend, manage: true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false,
        };
        void Capture(string name)
        {
            Pump();
            window.UpdateLayout();
            foreach (var b in window.SecondaryActions.Children.OfType<Button>().Append(window.PrimaryAction)
                .Where(b => b.IsVisible))
            {
                var point = b.TranslatePoint(new Point(), window.LayoutRoot);
                Check(point.X >= 0 && point.Y >= 0 && point.X + b.ActualWidth <= window.LayoutRoot.ActualWidth + 1
                    && point.Y + b.ActualHeight <= window.LayoutRoot.ActualHeight + 1, $"Overflow: {name}/{b.Name}");
                Check(b.Focusable && b.IsTabStop, "Setup actions must be reachable by keyboard");
            }
            var primaryPosition = window.PrimaryAction.TranslatePoint(new Point(), window.LayoutRoot);
            Check(window.LayoutRoot.ActualWidth - primaryPosition.X - window.PrimaryAction.ActualWidth < 32,
                "The primary action must stay at the lower right");
            Save(window, Path.Combine(output, "setup-" + name + ".png"));
        }
        void Click(Button button)
        {
            Check(button.IsEnabled && button.IsVisible, $"{button.Name} is not available");
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
            var watch = Stopwatch.StartNew();
            do { Pump(); Thread.Sleep(10); }
            while (!window.Actions.IsEnabled && watch.Elapsed < TimeSpan.FromSeconds(6));
            Check(window.Actions.IsEnabled, "Setup operation timed out");
        }

        try
        {
            window.Show();
            Capture("welcome");
            Check(window.Checks.Items.Count == 5, "Expected all five setup results");
            Click(window.PrimaryAction);
            Check(window.CopyAction.IsVisible && window.ExtraAction.IsVisible, "Missing temporary run choice");
            window.Width = 380;
            Capture("permission-narrow");
            Click(window.ExtraAction);
            Check(window.Heading.Text.Contains("本次可用"), "Temporary run must not claim startup");
            Capture("temporary");
            backend.Denied = false;
            Click(window.PrimaryAction);
            Check(backend.Installed && window.Heading.Text == "安装完成", "Retry must install");
            window.Width = 540;
            Capture("waiting");
            backend.Running = false;
            Click(window.CheckAction);
            Check(window.Heading.Text == "组件未运行" && window.ExitCode == 1 && window.CopyAction.IsVisible
                && window.Guidance.Text.Contains("修复") && !window.Guidance.Text.Contains("底栏右侧"),
                "A component that exited must not be reported as installed and running.");
            Capture("exited");
            backend.Running = true;
            backend.Responsive = false;
            Click(window.CheckAction);
            Check(window.Heading.Text != "安装完成" && window.Summary.Text.Contains("未响应") && window.ExitCode == 1,
                "No completion message without a health response.");
            backend.Responsive = true;
            backend.Window = HostStatus.Minimized;
            Click(window.CheckAction);
            Check(window.Guidance.Text.Contains("还原") && window.ExitCode == 0, "Minimized host guidance missing.");
            Capture("minimized");
            backend.Window = HostStatus.Collapsed;
            backend.Account = AccountStatus.Synced;
            Click(window.CheckAction);
            Capture("collapsed");
            Click(window.ExtraAction);
            Check(backend.LastRequest == ControlRequest.Status && backend.Window == HostStatus.Visible,
                "Expand should query the settled state");
            Capture("expanded");
            backend.Account = AccountStatus.SignIn;
            Click(window.CheckAction);
            Check(window.ExtraAction.Content as string == "登录 Codex", "Only confirmed sign-out offers login");
            Capture("sign-in");
            Click(window.ExtraAction);
            Check(backend.LastRequest == ControlRequest.Login, "Login must use the running component");
            backend.Account = AccountStatus.CannotStart;
            Click(window.ExtraAction);
            Check(window.Guidance.Text.Contains("可运行") && window.ExtraAction.Content as string == "刷新同步",
                "Failed login launch must not direct the user to a nonexistent login window");
            Capture("cannot-start");
            backend.Account = AccountStatus.SignIn;
            Click(window.ExtraAction);
            Click(window.CheckAction);
            Check(backend.Refreshed, "Refresh reconnect was not requested");
            backend.Account = AccountStatus.Unavailable;
            window.Width = 380;
            Click(window.CheckAction);
            Check(window.Guidance.Text.Contains("自动重试") && window.ExtraAction.Content as string == "刷新同步"
                && window.CopyAction.IsVisible, "Connection failure should explain retry and allow manual refresh");
            Capture("unavailable-narrow");
            backend.Account = AccountStatus.Synced;
            Click(window.ExtraAction);
            Check(!window.ExtraAction.IsVisible && !window.CopyAction.IsVisible, "Recovery clears the warning");
            backend.Account = AccountStatus.MissingCli;
            window.Width = 380;
            Click(window.CheckAction);
            Check(window.ExtraAction.Content as string == "刷新同步", "Missing CLI must not request login");
            Capture("missing-cli-narrow");
            backend.Window = HostStatus.NotRecognized;
            backend.Account = AccountStatus.NotChecked;
            Click(window.ExtraAction);
            Capture("unrecognized");
            window.Width = 540;
            Click(window.RemoveAction);
            Check(backend.Installed, "Uninstall must require a confirmation");
            Capture("confirm-uninstall");
            Click(window.ExtraAction);
            Check(!backend.Installed && window.Heading.Text == "卸载完成", "Removal confirmation failed");
            Capture("uninstalled");
            Check(GetForegroundWindow() == foreground, "Setup smoke must not steal foreground focus");
            Console.WriteLine("PASS: WPF setup flow at 380/540 DIPs, temporary, retry, inspect, expand, login, refresh, uninstall.");
        }
        finally { window.Close(); Pump(); }
    }

    private sealed class SimulatedSetup : ISetupSession
    {
        public bool Installed { get; private set; }
        public string? InstalledVersion => Installed ? typeof(SetupWindow).Assembly.GetName().Version!.ToString(3) : null;
        public bool Denied = true;
        public bool Running = true;
        public bool Responsive = true;
        public HostStatus Window = HostStatus.Waiting;
        public AccountStatus Account = AccountStatus.NotChecked;
        public bool Refreshed;
        public ControlRequest LastRequest;

        public SetupResult Change(bool install, IProgress<SetupStep> progress)
        {
            progress.Report(SetupStep.Files);
            if (Denied)
                return new(SetupStep.Startup, unchecked((int)0x80070005), AllowTemporary: true);
            Installed = install;
            return new();
        }
        public SetupResult RunTemporary() => new(Temporary: true);
        public Task<InstallationStatus> CheckAsync(bool temporary, ControlRequest request)
        {
            LastRequest = request;
            if (request == ControlRequest.Expand) Window = HostStatus.Visible;
            if (request == ControlRequest.Refresh) Refreshed = true;
            return Task.FromResult(new InstallationStatus(Installed, temporary, !temporary, Running,
                Running && Responsive ? new(Window, Account) : null));
        }
    }
}

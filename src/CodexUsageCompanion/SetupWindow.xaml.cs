using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using CodexUsageCompanion.Installation;

namespace CodexUsageCompanion;

public partial class SetupWindow : Window
{
    private enum ActionKind { Install, Temporary, Uninstall, Back, Repair, Check, Refresh, Expand, Login, Close }
    private enum Tone { Muted, Good, Warning, Error }
    private sealed record Line(string Label, string Detail, Brush Color, string Symbol);
    private static readonly string[] Labels = ["安装文件", "自动启动", "组件进程", "Codex 窗口", "账户同步"];
    private static readonly string Version = typeof(SetupWindow).Assembly.GetName().Version!.ToString(3);
    private readonly ISetupSession _session;
    private readonly bool _manage;
    private bool _busy, _temporary, _finished;
    private bool _checkRefresh;
    private string? _diagnostic;
    private ActionKind _primary, _extra;
    internal int ExitCode { get; private set; } = 2;

    public SetupWindow(InstallPaths paths, string source, bool uninstall, bool manage)
        : this(new SetupSession(paths, source), uninstall, manage) { }

    internal SetupWindow(ISetupSession session, bool uninstall = false, bool manage = false)
    {
        _session = session;
        _manage = manage;
        InitializeComponent();
        VersionText.Text = "v" + Version;
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height);
        if (uninstall && session.Installed) ShowRemoval();
        else
        {
            Welcome();
            if (manage && session.Installed)
                Loaded += async (_, _) => await ExecuteAsync(ActionKind.Check);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        int dark = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    private Line Row(int index, string text, Tone tone = Tone.Muted)
    {
        string color = tone switch
        {
            Tone.Good => "SyncedBrush", Tone.Warning => "Caution", Tone.Error => "Error", _ => "Muted",
        };
        string icon = tone switch
        {
            Tone.Good => "M 2.5,9 L 7,13.5 L 15.5,4.5",
            Tone.Error => "M 4,4 L 14,14 M 14,4 L 4,14",
            Tone.Warning => "M 9,2 L 16.5,15 L 1.5,15 Z M 9,7 L 9,10 M 9,12.5 L 9,12.6",
            _ => "M 2,9 A 7,7 0 1 0 16,9 A 7,7 0 1 0 2,9 M 6,9 L 12,9",
        };
        return new(Labels[index], text, (Brush)FindResource(color), icon);
    }

    private void Page(string heading, string summary, string hint, params Line[] lines)
    {
        Heading.Text = heading;
        Summary.Text = summary;
        Guidance.Text = hint;
        Checks.ItemsSource = lines;
        Body.ScrollToTop();
    }

    private void Options(ActionKind primary, string label, ActionKind? extra = null, string? extraLabel = null,
        bool check = false, bool remove = false, string? diagnostic = null)
    {
        _primary = primary;
        _extra = extra ?? ActionKind.Close;
        PrimaryAction.Content = label;
        ExtraAction.Content = extraLabel;
        ExtraAction.Visibility = VisibleIf(extra is not null);
        RemoveAction.Visibility = VisibleIf(remove);
        CheckAction.Visibility = VisibleIf(check);
        _checkRefresh = false;
        CheckAction.Content = "检查状态";
        CopyAction.Visibility = VisibleIf(diagnostic is not null);
        CopyAction.Content = "复制诊断";
        _diagnostic = diagnostic;
    }

    private void Welcome()
    {
        bool installed = _session.Installed;
        string? previous = _session.InstalledVersion;
        bool update = installed && previous != Version;
        string title = installed ? update ? "更新用量伴随组件" : "管理用量伴随组件" : "安装用量伴随组件";
        string intro = installed ? $"检测到已安装版本 {previous ?? "未知"}。将保留原有设置，更新失败时自动还原。"
            : "为当前账户安装。打开 Codex 后，在窗口下方查看剩余额度。";
        Page(title, intro, "安装位置  %LOCALAPPDATA%\\Programs\\CodexUsageCompanion",
            Row(0, installed ? "先校验安装包，再备份旧版" : "包含 Windows x64 运行依赖"),
            Row(1, "登录 Windows 或打开 Codex 时启动"),
            Row(2, "安装后检查运行状态"),
            Row(3, "自动识别主窗口"),
            Row(4, "识别窗口后检查登录状态"));
        Options(ActionKind.Install, installed ? update ? "更新并启动" : "修复安装" : "安装并启动",
            check: installed, remove: installed);
    }

    private void ShowRemoval()
    {
        Page("卸载用量伴随组件？", "将退出本账户安装的组件，移除自动启动任务和程序文件。",
            "保留底栏的展开、收起等个人设置。不会修改 Codex 或其登录信息。",
            Row(0, "移除组件文件"), Row(1, "删除本账户的计划任务"), Row(2, "等待组件退出"),
            Row(3, "恢复原窗口边界"), Row(4, "不更改登录状态"));
        Options(ActionKind.Back, "取消", ActionKind.Uninstall, "确认卸载");
    }

    private void Progress(SetupStep step, bool uninstall)
    {
        int stage = Index(step);
        string[] details = ["正在处理文件…", "正在检查任务…", "正在检查进程…", "等待识别", "尚未检查"];
        if (step == SetupStep.Package) details[0] = "正在校验安装包…";
        Page(uninstall ? "正在卸载" : "正在安装", "请保持窗口打开，操作完成后会显示各项结果。",
            "正在处理当前 Windows 账户的组件。", Enumerable.Range(0, 5)
                .Select(i => Row(i, i == stage ? details[i] : "等待检查")).ToArray());
    }

    private void Failed(SetupResult result)
    {
        ExitCode = 1;
        int index = Index(result.Failure!.Value);
        string reason = result.Failure.Value switch
        {
            SetupStep.Package when result.ErrorCode == unchecked((int)0x80070666) =>
                "已安装的版本更新。为保护现有功能，请使用最新安装包。",
            SetupStep.Package => "安装包校验失败，请重新下载完整的安装程序。",
            SetupStep.Files => "无法写入安装目录，请关闭占用文件的程序后重试。",
            SetupStep.Startup when result.ErrorCode == unchecked((int)0x80070005) =>
                "当前账户无权配置自动启动。请检查任务计划程序的访问权限。",
            SetupStep.Startup => "无法配置自动启动，请检查 Windows 任务计划程序后重试。",
            SetupStep.Process => "组件未能按预期启动或退出。请检查是否有另一个副本正在运行。",
            SetupStep.Registration => "无法更新 Windows 应用列表，请检查当前账户的写入权限。",
            _ => "无法移除组件文件，请关闭占用文件的程序后重试。",
        };
        string rollback = result.RecoveryError is not null ? "自动还原未完成，请保留更新目录以便恢复。"
            : result.Restored ? "已恢复旧版本和原启动状态。"
            : result.AllowTemporary ? "可仅本次运行，重新登录后需手动启动。" : "请复制诊断信息后重试。";
        string code = $"0x{result.ErrorCode:X8}";
        Page(result.AllowTemporary ? "自动启动未配置" : "操作未完成", reason,
            rollback + "\n错误码 " + code, Enumerable.Range(0, 5)
                .Select(i => i == index ? Row(i, "未完成", Tone.Error) :
                    Row(i, result.Restored && i <= 2 ? "已还原" :
                        result.AllowTemporary && i == 0 ? "已校验，尚未安装" :
                        result.AllowTemporary && i == 2 ? "尚未启动" : "尚未检查")).ToArray());
        string diagnostic = $"CodexUsageCompanion {Version} | {result.Failure} | {code}" +
            (result.RecoveryError is int error ? $" | rollback 0x{error:X8}" : "");
        Options(_removing ? ActionKind.Uninstall : ActionKind.Install, "重试",
            result.AllowTemporary ? ActionKind.Temporary : null, "仅本次运行", diagnostic: diagnostic);
    }

    private static int Index(SetupStep step) => step switch
    {
        SetupStep.Startup => 1, SetupStep.Process => 2, _ => 0,
    };

    private void ShowStatus(InstallationStatus status)
    {
        var host = status.Report;
        bool canRead = status.Running && host is not null;
        bool auto = status.StartupEnabled == true;
        bool temporary = status.Temporary;
        bool confirmed = status.Installed && auto && canRead;
        if (_finished) ExitCode = confirmed ? 0 : 1;
        else if (temporary) ExitCode = canRead ? 3 : 1;
        string title = !status.Running ? "组件未运行"
            : temporary && canRead ? "本次可用，自动启动未配置"
            : _finished && confirmed ? "安装完成" : "组件运行状态";
        string intro = !status.Running ? "组件进程已退出。请尝试重新启动组件。"
            : !canRead ? "组件正在运行，但未响应状态检查。旧版本请先更新。"
            : temporary ? "已临时启动。组件退出后，请重新运行安装包。"
            : !auto ? "组件正在运行，自动启动尚未确认。可重试配置。"
            : "关闭此窗口后，组件会继续在后台运行。";

        var window = canRead ? host!.Window : (HostStatus?)null;
        var account = canRead ? host!.Account : (AccountStatus?)null;
        string windowText = window switch
        {
            HostStatus.Waiting => "等待打开 Codex",
            HostStatus.Minimized => "主窗口已最小化",
            HostStatus.NotRecognized => "发现 Codex，未识别主窗口",
            HostStatus.Collapsed => "已识别，底栏已收起",
            HostStatus.Deferred => "退出全屏后展开",
            HostStatus.Visible => "已识别主窗口",
            _ => "尚未检查",
        };
        string syncText = account switch
        {
            AccountStatus.Synced => "已同步",
            AccountStatus.Syncing => "同步中",
            AccountStatus.SignIn => "需要登录 Codex",
            AccountStatus.MissingCli => "未找到可用 CLI",
            AccountStatus.CannotStart => "CLI 无法启动",
            AccountStatus.Unavailable => "同步失败，自动重试",
            _ => "尚未检查",
        };

        string guidance = account switch
        {
            AccountStatus.SignIn => "组件选用的 Codex CLI 尚未登录。完成官方登录后，点击“刷新同步”。",
            AccountStatus.MissingCli => "请检查 Codex CLI 安装位置，或将 CODEX_CLI_PATH 指向可用的 codex.exe。",
            AccountStatus.CannotStart => "请检查当前账户是否可运行 Codex CLI。修复后点击“刷新同步”。",
            AccountStatus.Unavailable => "检查网络后可点击“刷新同步”，或等待自动重试。",
            _ => window switch
            {
                HostStatus.Collapsed => "点击“展开底栏”，也可以使用 Codex 输入栏内的开关。",
                HostStatus.Minimized => "请还原 Codex 窗口，再检查底栏和同步状态。",
                HostStatus.Waiting => "打开 Codex 后，组件会自动检查账户。",
                HostStatus.NotRecognized => "请打开 Codex 主窗口并切到前台，再检查状态。",
                HostStatus.Deferred => "为保持全屏布局，返回窗口模式后底栏会自动展开。",
                _ => "下次可重新打开安装程序检查状态，或使用底栏右侧的刷新按钮。",
            },
        };
        if (!status.Running)
            guidance = temporary ? "选择“重试安装”。如果仍无法配置自动启动，可以再次选择“仅本次运行”。"
                : "请用最新安装包修复或更新组件。如果再次退出，请复制诊断信息。";
        else if (!canRead)
            guidance = "稍后再次检查状态。如果仍未响应，请复制诊断信息并使用最新安装包。";
        if (status.SchedulerError is int error) guidance += $"  自动启动检查错误码 0x{error:X8}";
        if (_cleanupPending) guidance += "  部分临时备份仍被占用。";
        Page(title, intro, guidance,
            Row(0, temporary ? "仅本次运行" : status.Installed ? "已安装" : "未找到",
                status.Installed ? Tone.Good : Tone.Muted),
            Row(1, temporary ? "未配置" : auto ? "已配置" : status.StartupEnabled is null ? "无法检查" : "未启用",
                auto ? Tone.Good : Tone.Warning),
            Row(2, canRead ? "正在运行" : status.Running ? "运行中，未响应" : "已退出",
                canRead ? Tone.Good : Tone.Warning),
            Row(3, windowText, window == HostStatus.Visible ? Tone.Good :
                window == HostStatus.NotRecognized ? Tone.Warning : Tone.Muted),
            Row(4, syncText, account == AccountStatus.Synced ? Tone.Good :
                account is null or AccountStatus.NotChecked or AccountStatus.Syncing ? Tone.Muted : Tone.Warning));

        bool signIn = account == AccountStatus.SignIn;
        bool refresh = account is AccountStatus.CannotStart or AccountStatus.MissingCli or AccountStatus.Unavailable;
        bool repair = temporary || !auto || !canRead || !status.Installed;
        bool update = !_manage && status.Installed && _session.InstalledVersion != Version;
        ActionKind? extra = window == HostStatus.Collapsed ? ActionKind.Expand
            : signIn ? ActionKind.Login : refresh ? ActionKind.Refresh : null;
        string? extraText = extra switch
        {
            ActionKind.Expand => "展开底栏", ActionKind.Login => "登录 Codex",
            ActionKind.Refresh => "刷新同步", _ => null,
        };
        Options(repair || update ? ActionKind.Repair : ActionKind.Close,
            temporary ? "重试安装" : update ? "更新并启动" : repair ? "修复安装" : "完成",
            extra, extraText, check: !refresh || window == HostStatus.Collapsed,
            remove: status.Installed && !temporary,
            diagnostic: !canRead || !auto || refresh || window == HostStatus.NotRecognized
                ? $"CodexUsageCompanion {Version} | startup {status.StartupEnabled} {status.SchedulerError:X8} | running {status.Running} | {window} | {account}"
                : null);
        _checkRefresh = signIn;
        CheckAction.Content = signIn ? "刷新同步" : "检查状态";
    }

    private bool _removing, _cleanupPending;
    private async Task ExecuteAsync(ActionKind action)
    {
        if (_busy) return;
        if (action == ActionKind.Close) { Close(); return; }
        if (action == ActionKind.Back) { Welcome(); return; }
        _busy = true;
        Actions.IsEnabled = false;
        CheckAction.Content = "检查状态";
        _removing = action == ActionKind.Uninstall;
        try
        {
            if (action is ActionKind.Install or ActionKind.Repair or ActionKind.Uninstall or ActionKind.Temporary)
            {
                Progress(SetupStep.Package, _removing);
                var progress = new Progress<SetupStep>(step => { if (_busy) Progress(step, _removing); });
                SetupResult result = await Task.Run(() => action == ActionKind.Temporary
                    ? _session.RunTemporary() : _session.Change(!_removing, progress));
                if (!result.Success) { Failed(result); return; }
                _cleanupPending = result.CleanupPending;
                ExitCode = result.Temporary ? 3 : 0;
                if (_removing)
                {
                    Page("卸载完成", "已移除组件和自动启动任务。",
                        _cleanupPending ? "个人设置已保留。部分临时备份仍被占用。" : "已保留个人设置，下次安装时将继续使用。",
                        Row(0, "已移除", Tone.Good), Row(1, "已移除", Tone.Good), Row(2, "已退出", Tone.Good));
                    Options(ActionKind.Close, "完成");
                    return;
                }
                _temporary = result.Temporary;
                _finished = !result.Temporary;
            }

            var command = action switch
            {
                ActionKind.Expand => ControlRequest.Expand, ActionKind.Refresh => ControlRequest.Refresh,
                ActionKind.Login => ControlRequest.Login, _ => ControlRequest.Status,
            };
            InstallationStatus status = await Task.Run(() => _session.CheckAsync(_temporary, command));
            if (command is ControlRequest.Expand or ControlRequest.Refresh ||
                status.Report?.Account == AccountStatus.Syncing)
            {
                ShowStatus(status);
                await Task.Delay(700);
                status = await Task.Run(() => _session.CheckAsync(_temporary, ControlRequest.Status));
            }
            ShowStatus(status);
            if (action == ActionKind.Login && status.Report?.Account == AccountStatus.SignIn)
                Guidance.Text = "请在官方登录窗口完成认证，随后点击“刷新同步”。";
        }
        catch (Exception e)
        {
            Failed(new(SetupStep.Process, e.HResult));
        }
        finally
        {
            _busy = false;
            Actions.IsEnabled = true;
        }
    }

    private static Visibility VisibleIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
    private async void PrimaryClicked(object sender, RoutedEventArgs e) => await ExecuteAsync(_primary);
    private async void ExtraClicked(object sender, RoutedEventArgs e) => await ExecuteAsync(_extra);
    private async void CheckStatus(object sender, RoutedEventArgs e) =>
        await ExecuteAsync(_checkRefresh ? ActionKind.Refresh : ActionKind.Check);
    private void ConfirmRemoval(object sender, RoutedEventArgs e) => ShowRemoval();
    private void CopyDiagnostic(object sender, RoutedEventArgs e)
    {
        if (_diagnostic is null) return;
        try { Clipboard.SetText(_diagnostic); CopyAction.Content = "已复制"; }
        catch (COMException) { Guidance.Text = _diagnostic; }
    }
    private void OnClosing(object? sender, CancelEventArgs e) => e.Cancel = _busy;
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_busy) Close();
        if (e.Key == Key.PageDown) Body.PageDown();
        if (e.Key == Key.PageUp) Body.PageUp();
    }
}

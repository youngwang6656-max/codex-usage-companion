# Codex 用量伴随组件

Windows 11 x64 原生 WPF 组件，在 Codex Desktop 窗口下方显示当前订阅、剩余用量、周期日期和账户余额。

## 安装

**[下载 Windows x64 安装包](https://github.com/youngwang6656-max/codex-usage-companion/releases/download/v1.1.1/CodexUsageCompanion-v1.1.1-win-x64-Setup.exe)** · [版本说明和 SHA-256 校验文件](https://github.com/youngwang6656-max/codex-usage-companion/releases/latest)

1. 在日常使用 Codex 的 Windows 账户下下载 `CodexUsageCompanion-v1.1.1-win-x64-Setup.exe`。GitHub 的 **Download ZIP** 和 **Source code** 只包含源码。
2. 双击安装包，选择 **安装并启动**。安装包自带 .NET 运行时和 WPF 原生依赖，无需安装 SDK、配置 NuGet 或运行脚本。安装目录为 `%LOCALAPPDATA%\Programs\CodexUsageCompanion`。
3. 打开或还原 Codex Desktop。看到 **等待打开 Codex** 时可以先关闭安装窗口。组件会留在后台，识别到窗口后再检查账户。

<p>
  <img src="docs/images/setup-welcome.png" width="390" alt="首次安装时选择安装并启动">
  <img src="docs/images/setup-expanded.png" width="390" alt="安装完成后，五项检查均已通过的示例">
</p>

安装包未附 Windows 代码签名。请从本仓库的 Releases 下载，可在下载目录运行以下命令，并与同版本的 `.sha256` 文件核对。如果结果不同，请不要运行该文件。

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\CodexUsageCompanion-v1.1.1-win-x64-Setup.exe
```

## 安装后没有底栏或额度

重新打开安装包，选择 **检查状态**。安装窗口分别检查文件、自动启动、组件进程、Codex 窗口和账户同步。也可以双击安装目录里的 `CodexUsageCompanion.exe` 打开管理窗口。

| 看到的提示 | 接下来怎么做 |
| --- | --- |
| 自动启动未配置 | 初次安装可以选择 **仅本次运行**，保留下载的安装包。Windows 注销后需手动重开。当前用户可使用任务计划程序后，选择 **重试安装**。 |
| 组件未运行或进程退出 | 先关闭重复的安装窗口。用最新安装包修复，若仍失败，请复制诊断信息。 |
| 等待打开、已最小化或未识别主窗口 | 打开 Codex 桌面主窗口并切到前台，再检查状态。此时账户可能仍显示“尚未检查”。 |
| 已识别，底栏已收起 | 选择 **展开底栏**，或点击输入栏上下文按钮左侧的开关。全屏下可能要等到退出全屏才会展开。 |
| 未找到可用 CLI 或 CLI 无法启动 | 检查当前账户是否可运行 Codex 命令行程序。需要指定版本时，将用户环境变量 `CODEX_CLI_PATH` 设为可执行文件的完整路径，重新启动组件。 |
| 需要登录 Codex | 组件使用本机 CLI 的账户。仅在出现此提示时，选择 **登录 Codex**，完成官方授权后点击 **刷新同步**。无需复制另一台电脑的认证文件。 |
| 连接超时，自动重试 / 连接失败，自动重试 | 组件会先在 5 秒后重试。检查网络连接，也可点击底栏右侧的刷新按钮。无需重装或重新登录。 |
| 上次 14:30 · 重试中 | 仍在显示上次成功同步的读数。悬停在灰点上可查看原因。读数满 5 分钟后会隐藏。 |
| 额度服务暂不可用 / 同步失败，自动重试 | 管理窗口会把读取失败归入“同步失败”。检查网络，稍后点击 **刷新同步**。若只有底栏显示通用错误，请检查本机 CLI 是否能正常读取额度。 |

组件优先使用明确指定的 CLI，再检查当前用户运行的程序、本地安装目录、PATH 中的原生程序及 npm 附带的原生版本，最后检查用户目录下的备用副本。登录操作使用组件实际选中的同一份 CLI。

## 更新与卸载

- **更新**可直接运行新版安装包。安装器先校验文件并检查任务权限，再备份旧文件和启动设置。更新失败时会尝试恢复旧文件、原任务的启用状态、原运行状态和个人设置。若提示还原未完成，请保留安装目录旁的 `CodexUsageCompanion.update-*` 备份，复制诊断信息。
- **卸载**可在 Windows 设置的“应用 → 已安装的应用”中选择“Codex 用量伴随组件”，或从安装包选择“卸载…”。确认后会移除组件和本账户的启动项，保留 `%LOCALAPPDATA%\CodexUsageCompanion\settings.json`。重新安装后底栏可能仍处于收起状态。
- **诊断**仅包含版本、阶段、状态和错误码。组件不记录令牌、邮箱、原始账号响应和额度明细。

## 连接恢复

- 首次读取账户或额度最多等 10 秒。某项读取在本机超时后，重试该项时最多等 20 秒，成功后恢复原时限。手动刷新会重新建立会话。
- 发生超时或已识别的连接错误时，从每次请求失败算起，依次等待 5、15、30 秒再试。若仍未恢复，改为每分钟一次。成功后恢复正常轮询。切回前台或手动刷新也能触发读取。
- 只有同一会话中最近成功读取的数据可在断连时暂时保留。组件不会把失败时间当成新的同步时间。换号或退出登录时立即清空旧读数，首次连接失败时不显示猜测的额度。不会将额度写入磁盘。

## 订阅与额度

- 自动读取本机 Codex 登录状态和 Codex 主额度。初始化、每分钟轮询和手动刷新都会核对套餐。收到账号变更通知时立即清空旧读数并重新同步。
- 个人 Pro 系列默认只显示周额度，隐藏 5 小时读数和分界线。此设置只影响伴随条，实际额度由 Codex 服务决定。
- Free、Go、Plus、Team、Business、Enterprise、Edu 及未知套餐按返回的周期显示。只有周额度或只有 5 小时额度时，进度条只表示这一个周期。双周期时，浅灰色填充表示周剩余量，分界线表示 5 小时剩余量。悬停可查看读数。
- 按周期时长识别每周和 5 小时窗口，支持周额度出现在主窗口。单独计量的其他模型不会补进 Codex 主额度。未提供的周期、余额和可用重置次数不占位，明确返回的 0 仍显示。

## 行为

- 由当前用户的最低权限计划任务在 Windows 登录和 Codex Desktop 启动时拉起。第二个触发器依赖系统记录匹配的 AppModel-Runtime 事件 201。后台运行不占任务栏或托盘。
- Codex 打开时显示，移动、缩放、最小化、恢复和关闭时同步跟随。
- 普通窗口底栏与 Codex 重叠 2 个物理像素，不根据任务栏或屏幕边缘回退。
- 跟随由 WinEvent 事件驱动。拖动期间最高 60 FPS，按 CPU 与丢帧率在 60/30/20/15 FPS 间自适应。
- 右侧刷新按钮重建 `codex app-server` 会话。电源按钮只控制伴随底栏展开或收起，不停止后台用量同步。
- 收起后，开关位于输入栏上下文按钮左侧，与工具栏图标垂直居中对齐。根据 Codex 窗口宽度和显示缩放计算位置，不执行截图识别、UI Automation 或周期重定位。
- 展开动画约 180 ms，收起动画约 160 ms。中途反向点击从当前进度继续。
- 收起状态进入全屏时 Codex 填满工作区。全屏内请求展开时不改动 Codex 边界，按钮无提示收起，返回窗口化后自动展开。
- 全屏窗口的正常还原点在动画前冻结，二次点击最大化后仍恢复全屏前的位置与尺寸。
- 可见性偏好与全屏展开策略保存在 `%LOCALAPPDATA%\CodexUsageCompanion\settings.json`。不保存截图、定位缓存、账户或额度数据。
- 文字使用 `Segoe UI, Microsoft YaHei UI`，突出剩余百分比。窄窗口优先使用两行并简化标签，同步状态可悬停查看。刷新和收起按钮固定在右侧。
- 鼠标停留在周额度日期上 0.5 秒后显示具体时刻，移开 2 秒后恢复日期，切换时保持布局稳定。
- 账户剩余额度读取自 `codex app-server`，只显示整数部分，不进位。无限额度显示“不限”。
- 长按“已同步”绿点 2 秒可拖拽，松开后弹性回位。连续点击胶囊进度条达到随机次数后，会播放打开、漏液与恢复动画。彩蛋不修改真实额度。
- 关闭 Windows 动画效果时，组件直接切换展开、收起和日期状态，跳过彩蛋动画。
- 不读取 `~/.codex/auth.json`，不保存令牌、邮箱或 app-server 响应。

## 开发者从源码构建

需要 Windows 11 x64、.NET 8 x64 SDK 和 NuGet 依赖。脚本检查用户安装、系统安装与 PATH，优先选用满足 `global.json` 的 SDK。依赖未缓存时需访问 NuGet。以下命令均在仓库根目录执行。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\installer\Build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\installer\Install.ps1
```

正式安装包和校验文件输出到 `artifacts\release\v1.1.1\`。构建只接受原生依赖已打入单文件的发布结果。开发者安装脚本会打开同一个安装界面，支持 `-SourceDirectory` 指向新格式的发布目录。开发者卸载入口如下。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\installer\Uninstall.ps1
```

### 开发验证

```powershell
$env:DOTNET_CLI_HOME = "$PWD\.dotnet-cli-home"
. .\installer\DotNetSdk.ps1
$dotnet = Find-CompanionSdk
& $dotnet test .\CodexUsageCompanion.sln -c Release
Get-ChildItem .\tests\Installer\*.Tests.ps1 | ForEach-Object { & $_.FullName }
& .\tests\Installer\Test-Package.ps1 -Package .\artifacts\release\v1.1.1\CodexUsageCompanion-v1.1.1-win-x64-Setup.exe
```

使用模拟数据验证安装流程、窄屏、套餐切换和按钮，并将截图写入 `artifacts\ui-v1.1.1`。当前用户专用的命名管道测试需要普通 Windows 桌面权限，受限进程可能无法连接。

```powershell
& $dotnet run --project .\tests\CodexUsageCompanion.UiSmoke -c Release -- "$PWD" "$PWD\artifacts\ui-v1.1.1"
```

可选的 `--live-plan` 检查只读连接当前 Codex 会话，只输出套餐、同步状态和可见周期。

```powershell
& $dotnet run --project .\tests\CodexUsageCompanion.UiSmoke -c Release -- --live-plan
& $dotnet run --project .\tests\CodexUsageCompanion.UiSmoke -c Release -- --live-desktop
```

以下集成测试会在当前 Windows 桌面账户下创建独立的临时计划任务、进程和卸载条目。测试使用 `artifacts` 下的目录，结束后检查这些测试项已清除。只有检测到原组件正在运行且能打开其单实例锁时，才会额外验证真实安装包重复启动后自动回滚。

```powershell
$smoke = '.\tests\CodexUsageCompanion.UiSmoke'
& $dotnet publish $smoke -p:BuildSetupPeer=true -c Release -o .\artifacts\setup-peer
& $dotnet run --project $smoke -c Release -- --installation-cycle `
    .\artifacts\setup-peer\CodexUsageCompanion.UiSmoke.exe `
    .\artifacts\release\v1.1.1\CodexUsageCompanion-v1.1.1-win-x64-Setup.exe
```

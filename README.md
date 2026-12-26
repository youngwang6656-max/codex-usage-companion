# Codex 用量伴随组件

Windows 11 x64 原生 WPF 组件，在 Codex Desktop 窗口下方显示当前订阅、剩余用量、周期日期和账户余额。

## 订阅与额度

- 自动读取本机 Codex 登录状态和 Codex 主额度。初始化、每分钟轮询和手动刷新都会核对套餐。收到账号变更通知时立即清空旧读数并重新同步。
- 个人 Pro 系列默认只显示周额度，隐藏 5 小时读数和分界线。此设置只影响伴随条，实际额度由 Codex 服务决定。
- Free、Go、Plus、Team、Business、Enterprise、Edu 及未知套餐按返回的周期显示。只有周额度或只有 5 小时额度时，进度条只表示这一个周期。双周期时，浅灰色填充表示周剩余量，分界线表示 5 小时剩余量。悬停可查看读数。
- 按周期时长识别每周和 5 小时窗口，支持周额度出现在主窗口。单独计量的其他模型不会补进 Codex 主额度。未提供的周期、余额和可用重置次数不占位，明确返回的 0 仍显示。

## 行为

- 由当前用户的最低权限计划任务在 Windows 登录以及 Codex Desktop 启动时拉起；Codex 更新并重新启动后会自动恢复，无任务栏或托盘图标。
- Codex 打开时显示；移动、缩放、最小化、恢复和关闭时同步跟随。
- 普通窗口底栏与 Codex 重叠 2 个物理像素，不根据任务栏或屏幕边缘回退。
- 跟随由 WinEvent 事件驱动：拖动期间最高 60 FPS，按 CPU 与丢帧率在 60/30/20/15 FPS 间自适应。
- 右侧刷新按钮重建 `codex app-server` 会话；电源按钮只控制伴随底栏展开或收起，不停止后台用量同步。
- 收起后，开关位于输入栏上下文按钮左侧，与工具栏图标垂直居中对齐。根据 Codex 窗口宽度和显示缩放计算位置，不执行截图识别、UI Automation 或周期重定位。
- 展开动画约 180 ms，收起动画约 160 ms；中途反向点击从当前进度继续。
- 收起状态进入全屏时 Codex 填满工作区；全屏内请求展开时不改动 Codex 边界，按钮无提示收起，返回窗口化后自动展开。
- 全屏窗口的正常还原点在动画前冻结，二次点击最大化后仍恢复全屏前的位置与尺寸。
- 可见性偏好与全屏展开策略保存在 `%LOCALAPPDATA%\CodexUsageCompanion\settings.json`；不保存截图、定位缓存、账户或额度数据。
- 文字使用 `Segoe UI, Microsoft YaHei UI`，突出剩余百分比。窄窗口优先使用两行并简化标签，同步状态可悬停查看。刷新和收起按钮固定在右侧。
- 鼠标停留在周额度日期上 0.5 秒后显示具体时刻，移开 2 秒后恢复日期，切换时保持布局稳定。
- 账户剩余额度读取自 `codex app-server`，只显示整数部分，不进位。无限额度显示“不限”。
- 隐藏彩蛋：长按“已同步”绿点 2 秒可拖拽，松开后弹性回位；连续点击胶囊进度条达到随机次数后，会播放打开、漏液与恢复动画。彩蛋不修改真实额度。
- 关闭 Windows 动画效果时，组件直接切换展开、收起和日期状态，跳过彩蛋动画。
- 不读取 `~/.codex/auth.json`，不保存令牌、邮箱或 app-server 响应。

## 首次认证

组件使用 Codex CLI 的官方认证。首次使用时在终端执行：

```powershell
codex login
```

完成后点击伴随条右侧的顺时针刷新按钮。

## 构建与安装

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\installer\Build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\installer\Install.ps1
```

安装位置：`%LOCALAPPDATA%\Programs\CodexUsageCompanion`。

卸载：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\installer\Uninstall.ps1
```

## 开发验证

```powershell
$env:DOTNET_CLI_HOME = "$PWD\.dotnet-cli-home"
& "$env:USERPROFILE\.dotnet\dotnet.exe" test .\CodexUsageCompanion.sln --no-restore
& "$env:USERPROFILE\.dotnet\dotnet.exe" build .\CodexUsageCompanion.sln --no-restore
```

使用模拟数据验证窄屏、套餐切换和按钮，并将截图写入 `artifacts\subscription-ui`。

```powershell
& "$env:USERPROFILE\.dotnet\dotnet.exe" run --project .\tests\CodexUsageCompanion.UiSmoke -- "$PWD" "$PWD\artifacts\subscription-ui"
```

可选的 `--live-plan` 检查只读连接当前 Codex 会话，只输出套餐、同步状态和可见周期。

```powershell
& "$env:USERPROFILE\.dotnet\dotnet.exe" run --project .\tests\CodexUsageCompanion.UiSmoke -- --live-plan
```

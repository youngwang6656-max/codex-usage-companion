# 每周重置日期悬停显示具体时间：执行验收报告

执行日期：2026-09-07（Asia/Shanghai）

## 源码与发布物

- 分支：`codex/feat-weekly-reset-hover-time`
- 候选对应的功能源码提交：`0cc4736c3794b5c771a2bdaf693ec272f532f2da`
- 状态机提交：`cec7047`
- 候选文件：`artifacts/candidates/0cc4736/CodexUsageCompanion.exe`
- 候选/安装版本：`1.0.0+0cc4736c3794b5c771a2bdaf693ec272f532f2da`
- 候选/安装 SHA-256：`B493B2E84F4DEA5AAAD73BE81956D8E06D6FFAF6E3A6B0652824E79A3BAE5FE0`
- 候选文件大小：`179098257` bytes
- 安装路径：`C:\Users\WangYan\AppData\Local\Programs\CodexUsageCompanion\CodexUsageCompanion.exe`
- 回滚副本：`artifacts/rollback/8965899-before-0cc4736`

## 自动化验证

| 检查 | 结果 |
| --- | --- |
| `dotnet test CodexUsageCompanion.sln -c Release --no-restore` | 280/280 通过 |
| `dotnet build CodexUsageCompanion.sln -c Release --no-restore` | 0 警告、0 错误 |
| `tests/Installer/CompanionStartupTask.Tests.ps1` | 通过 |
| `tests/Installer/Start-CompanionDetached.Tests.ps1` | 通过 |
| `git diff --check` | 通过 |
| WPF STA 文本层测试 | 4/4 通过 |
| 状态机与格式化筛选测试 | 24/24 通过 |

状态机覆盖：500ms 到期、2000ms 恢复、提前离开、重复事件不重置、到期边界先结算、快速重入、未知数据、数据丢失、隐藏恢复、旧 Tick 拒绝和幂等 Reset。

## 安装后只读核验

- 候选与安装 SHA-256 相同。
- 安装后等待 5 秒，组件进程数量为 1，进程响应正常。
- 计划任务数量为 1，状态 `Running`，`Enabled=True`，`MultipleInstances=IgnoreNew`。
- 任务主体为当前用户，`LogonType=Interactive`，`RunLevel=Limited`。
- 任务包含 1 个登录触发器和 1 个精确 Codex `AppModel-Runtime/Admin` Event ID 201 触发器。
- `RestartOnFailure` 不存在，HKCU Run 项不存在。
- `%LOCALAPPDATA%\CodexUsageCompanion\settings.json` 仍为：

```json
{
  "visibility": "expanded",
  "fullscreenReveal": "deferredUntilWindowed"
}
```

## 人工验收状态

未在本轮重启 Codex Desktop。以下项目由自动化测试覆盖逻辑，但需要用户在实际组件上观察：

- 日期停留 500ms 后交叉淡化为北京时间 `HH:mm`。
- 保持悬停时持续显示时间，移开 2 秒后淡回日期。
- 快速进出、刷新、最小化/恢复、展开/收起期间不跳字、不推动右侧胶囊和按钮。
- 既有普通拖动、DPI、全屏和自启动行为无回归。

当前安装已保持运行，未中断用户的 Codex 会话。

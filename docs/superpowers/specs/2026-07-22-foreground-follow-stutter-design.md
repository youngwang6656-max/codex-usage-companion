# Codex 前台误刷新与窗口跟随卡顿修复设计

## 问题与证据

页面切换期间，Codex Desktop 自身仍可能进行渲染或数据加载；组件开关 A/B 表明这部分固有卡顿不应归因于组件。本次只消除已定位、可重复的组件附加工作：错误的前台刷新和窗口平移的过期坐标回写。

### 前台误刷新

全局 `EVENT_SYSTEM_FOREGROUND` 目前会无条件使 `CodexProcessCatalog` 缓存失效。随后 `CodexWindowTracker` 对前台事件进行枚举；当事件 HWND 实际属于其他应用或 Codex 的临时窗口时，枚举可能仍选择当前可见 Codex 主窗口并强制发布 `Foreground`。`CompanionHost` 将每一个已发布的 `Foreground` 都当作完整使用量刷新的理由，因此会发起 `account/read` 和 `account/rateLimits/read`。

这条路径把与真实 Codex 主窗口无关的全局前台切换错误地转化为 app-server 完整读取，并可能与 Codex 页面切换竞争资源。

### 窗口跟随卡顿

对 `Location` 和兜底 `Poll` 的纯平移，宿主已先通过原生 `SetWindowPos` 快速定位；同一帧却仍进入 WPF 的 `DispatcherPriority.Render` 队列。若队列中的旧帧晚于新的原生定位执行，旧坐标会覆盖较新的坐标，表现为反向跳帧或拖动不丝滑。

## 设计决策

### 只接受真实 Codex 主窗口的前台事件

`CodexWindowTracker` 对 `Foreground` 事件先直接调用 `IWindowSnapshotSource.TryGetCandidate(signal.Handle, ...)`：

- 只有该 HWND 被识别为真实 Codex 顶层主窗口时，才选中并发布 `Foreground`。
- 非 Codex 或临时窗口前台事件不枚举、不发布，因而不会触发使用量刷新。
- 多个真实 Codex 主窗口切换时，同样直接采样新的 HWND，不依赖全局枚举。

`Win32WindowSnapshotSource.OnWinEvent` 不再因每一条全局前台事件无条件调用 `CodexProcessCatalog.Invalidate()`。`TryGetCandidate` 在遇到未知 PID 的缓存未命中时仍按既有机制失效并重建目录，所以新出现的真实 Codex 进程仍可被发现。

### 明确区分原生平移与 WPF 状态处理

在 Core 新增 `WindowStateDispatchPlanner`，输出 `NativeOnly` 或 `Dispatcher`。只有同时满足以下条件，帧才允许为 `NativeOnly`：

- 同一 HWND；
- 组件处于稳定的 `Expanded` 或 `Collapsed` 状态；
- Codex 窗口可见、未最小化；
- 尺寸、DPI、最大化状态未变化；
- 本次原生定位成功；
- 事件类型为 `Location` 或兜底 `Poll`。

尺寸、DPI、可见性、窗口模式、动画状态、控制事件或原生定位失败一律改走 `Dispatcher`。`MoveSizeStarted` 与 `MoveSizeEnded` 都属于控制事件，始终经由 Dispatcher；前者需要执行还原/布局分支，后者记录正常还原点并执行最终精确校准。

`CompanionHost` 对 `NativeOnly` 帧只调用原生定位，不再把该帧压入 WPF 渲染队列。`MoveSizeStarted` 若因队列延迟而落地，必须在普通布局前采用 Tracker 中同 HWND 的最新状态；但已由受管还原流程产生的还原结果不能被这个替换覆盖。展开和收起动画仍走完整状态路径，确保动画帧使用当前窗口坐标。

## 保持不变的边界

- UI、字体、确定性收起按钮锚点和设置 JSON 不变。
- `DeferredUntilWindowed` 全屏策略、全屏/普通窗口还原语义和相邻 Z 序不变。
- app-server 接口、序列化格式、60 秒补充刷新和手动刷新不变。
- 稀疏 `account/rateLimits/updated` 通知仍直接合并；不得恢复通知后的完整 RPC 重读。
- 不恢复 UI Automation、截图识别、标题栏 fallback、旧 5 小时额度或任何认证数据读取。

## 测试与验收

先以测试固定行为：

- 非 Codex 前台 HWND 不枚举且不发布。
- 切换到另一真实 Codex 主窗口直接采样该 HWND。
- 成功的纯原生平移得到 `NativeOnly`；尺寸、DPI、动画和原生失败得到 `Dispatcher`。
- 延迟的 `MoveSizeStarted` 使用同 HWND 最新坐标，并且 `MoveSizeStarted`/`MoveSizeEnded` 始终得到 `Dispatcher` 决策。
- 既有通知测试继续断言 `account/read` 与 `account/rateLimits/read` 计数不增加。

交付前运行完整 Release 测试、零警告构建和 win-x64 自包含单文件发布。安装前保存当前 EXE 回滚副本，使用 `Local\\CodexUsageCompanion.Shutdown` 优雅结束，替换后核验候选与安装哈希一致、自启动值和设置未变，并在隐藏启动后持续运行至少五秒。实机验收覆盖页面切换 A/B、拖动与停止贴合、缩放、跨 DPI、收起按钮、最大化/还原和 Deferred 全屏；不将 Codex 固有页面渲染卡顿误报为组件回归。

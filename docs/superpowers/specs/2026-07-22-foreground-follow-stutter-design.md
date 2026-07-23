# Codex 前台误刷新与窗口跟随卡顿修复设计

## 问题与证据

页面切换期间，Codex Desktop 自身仍可能进行渲染或数据加载；组件开关 A/B 表明这部分固有卡顿不应归因于组件。本次只消除已定位、可重复的组件附加工作：错误的前台刷新和窗口平移的过期坐标回写。

### 前台误刷新

全局 `EVENT_SYSTEM_FOREGROUND` 目前会无条件使 `CodexProcessCatalog` 缓存失效。随后 `CodexWindowTracker` 对前台事件进行枚举；当事件 HWND 实际属于其他应用或 Codex 的临时窗口时，枚举可能仍选择当前可见 Codex 主窗口并强制发布 `Foreground`。`CompanionHost` 将每一个已发布的 `Foreground` 都当作完整使用量刷新的理由，因此会发起 `account/read` 和 `account/rateLimits/read`。

这条路径把与真实 Codex 主窗口无关的全局前台切换错误地转化为 app-server 完整读取，并可能与 Codex 页面切换竞争资源。

### 窗口跟随卡顿

对 `Location` 和兜底 `Poll` 的纯平移，宿主已先通过原生 `SetWindowPos` 快速定位；同一帧却仍进入 WPF 的 `DispatcherPriority.Render` 队列。若队列中的旧帧晚于新的原生定位执行，旧坐标会覆盖较新的坐标，表现为反向跳帧或拖动不丝滑。

实机进一步复现出一个只在 Codex 更新/重启后出现的生命周期故障：同一窗口做可逆的 120px 往返移动时，故障态平均滞后 48.08px、P95 100px、最大 110px、停止后约 171ms 才贴合；只优雅重启组件、不改动 Codex 窗口后，同一探针降为平均 3.04px、P95/最大 6px、停止即贴合。这证明重启后的不跟手不是主观感受，也不是 Codex 停止发送位置事件。

根因是 WinEvent 生命周期的线程归属被破坏。初次 hook 在 WPF 消息循环线程安装，但 Codex 进程重启后的每秒兜底采样会从帧泵工作线程执行旧 hook 的卸载和新 hook 的安装。Windows 要求 out-of-context WinEvent hook 的安装线程具有消息循环，且 `UnhookWinEvent` 必须由安装它的同一线程调用。旧实现还在确认所有 hook 安装成功之前记录已绑定 PID，并忽略安装/卸载失败；于是进程重启后可能留下“不再投递、但被误认为已绑定”的 hook，只剩 1 秒轮询跟随。PID 或 HWND 被系统复用时，仅比较数值也不足以识别新生命周期。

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

`CompanionHost` 对 `NativeOnly` 帧只调用原生定位，不再把该帧压入 WPF 渲染队列。每个必须由 Dispatcher 处理的序列先建立屏障；只有最新必需序列已经完成，下一帧才允许回到原生快路径。这样控制事件、提前返回、异步全屏处理和被合并的位置帧都不会被后来的原生帧越过。规划快照只发布已完成的 WPF 状态，且同时比较派生布局模式与窗口生命周期，而不是让帧泵线程读写 WPF 使用的 `_lastWindowState`。

`MoveSizeStarted` 若因队列延迟而落地，必须在普通布局前采用 Tracker 中同一窗口生命周期的最新状态；但已由受管还原流程产生的还原结果不能被这个替换覆盖。展开和收起动画仍走完整状态路径，确保动画帧使用当前窗口坐标。

### 在消息循环线程维护 WinEvent 生命周期

新增集中式 WinEvent hook 注册器，并由 WPF Dispatcher 显式提供 owner 线程：

- 全局 hook、进程 hook 的安装、重绑和卸载全部同步封送到同一 WPF 消息循环线程。
- 只有一组进程 hook 全部安装成功后，绑定才标记为健康；部分安装会清理并在下次采样重试。
- 卸载失败的句柄继续保留，下一次重绑前先重试，不能遗失仍需由 owner 线程释放的句柄。
- 绑定身份使用 `PID + 进程启动时间`；窗口状态使用 `HWND + PID + 进程启动时间`，同 PID/HWND 的新生命周期必须走完整 Dispatcher 初始化。
- 真实前台采样会实时校验当前 PID 的启动时间；每秒兜底也校验被选中的主窗口。启动时间未变化时只做轻量代际读取，不重复解析跨进程可执行路径；变化时才刷新该 PID 的完整信息。启动时间为 0 或读取失败不作为可信代际。
- 直接采样新的真实 Codex 前台 HWND 时立即确保进程 hook；每秒兜底枚举优先选择真实前台候选后再重绑。
- Ensure 与 Dispose 都在 owner 线程再次检查退出状态，防止已经排队的重绑在释放后重新安装。全局 hook 初装失败由兜底采样重试；进程 hook 卸载失败先保留并重试，连续两次 owner 线程失败后按已失效句柄终止等待，避免永久退化为轮询。

`CodexWindowTracker.Current` 使用锁发布，展开状态机使用原子状态值，使帧泵与 WPF Dispatcher 看到一致的跨线程状态。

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
- Codex 进程重启后的 hook 重绑、同 PID 新启动时间、部分安装失败和卸载失败重试都固定在 owner 线程测试中。
- 测试同时覆盖真实线程切换、Ensure/Dispose 交错、持续卸载失败的有限恢复、全局 hook 重试和启动时间为 0 的拒绝路径。
- 有未完成 Dispatcher 序列时禁止 `NativeOnly`；旧序列完成不能越过更新的必需序列。
- 既有通知测试继续断言 `account/read` 与 `account/rateLimits/read` 计数不增加。

交付前运行完整 Release 测试、零警告构建和 win-x64 自包含单文件发布。安装前保存当前 EXE 回滚副本，使用 `Local\\CodexUsageCompanion.Shutdown` 优雅结束，替换后核验候选与安装哈希一致、自启动值和设置未变，并在隐藏启动后持续运行至少五秒。实机验收覆盖页面切换 A/B、拖动与停止贴合、缩放、跨 DPI、收起按钮、最大化/还原和 Deferred 全屏；不将 Codex 固有页面渲染卡顿误报为组件回归。

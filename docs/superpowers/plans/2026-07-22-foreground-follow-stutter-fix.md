# Foreground Refresh and Window Follow Stutter Fix Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use `superpowers:executing-plans` to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Eliminate false-foreground usage refreshes, repair WinEvent delivery after Codex process restarts, and prevent stale WPF work from overwriting successful native window translations.

**Architecture:** `CodexWindowTracker` directly samples foreground HWNDs and publishes only genuine Codex main windows. A Core hook registrar owns all WinEvent install/rebind/unhook calls on the WPF message-loop thread and identifies process generations by PID plus start time. A Core `WindowStateDispatchPlanner` and sequence barrier decide whether a frame is native-only or needs full WPF state processing. `CompanionHost` performs native-only movement synchronously and uses Dispatcher for all other state.

**Tech Stack:** .NET 8, C# 12, WPF, xUnit v3, Win32 events, Codex app-server JSON-RPC.

## Global Constraints

- Work from `origin/main@154f0e8` on isolated `codex/fix-foreground-follow-stutter`; retain the root checkout, old branches, user files, old artifacts, settings, and installed executable.
- Do not change app-server interfaces, serialized protocol, sparse notification merging, the 60-second refresh, UI, settings JSON, deterministic anchor, `DeferredUntilWindowed`, full-screen policy, or restore semantics.
- Do not restore UI Automation, screenshot detection, titlebar fallback, the retired 5-hour rate, notification-triggered full reads, or authentication-data access.
- Use test-first red/green verification. Preserve notification tests that assert the account and rate-limit complete-read counters do not increase.
- Use `C:\\Users\\WangYan\\.dotnet\\dotnet.exe` for .NET commands. Keep Release builds warning-free. Do not push or create a PR.

---

### Task 1: Record the Design and Delivery Plan

**Files:**

- Add: `docs/superpowers/specs/2026-07-22-foreground-follow-stutter-design.md`
- Add: `docs/superpowers/plans/2026-07-22-foreground-follow-stutter-fix.md`

**Interfaces:** Documents `IWindowSnapshotSource.TryGetCandidate`, `CodexWindowTracker`, `CompanionHost`, and the new Core dispatch decision.

- [ ] **Step 1: Document root causes and preserved boundaries**

Describe the global foreground invalidation/enumeration/forced-publication chain, the duplicate native-plus-Dispatcher placement chain, and the residual Codex-owned page rendering observed in A/B.

- [ ] **Step 2: Validate and commit the documentation**

```powershell
git diff --check
git add docs/superpowers/specs/2026-07-22-foreground-follow-stutter-design.md docs/superpowers/plans/2026-07-22-foreground-follow-stutter-fix.md
git commit -m "docs: plan foreground and follow stutter fix"
```

Expected: only the two UTF-8 documentation files are committed.

### Task 2: Filter False Foreground Refreshes

**Files:**

- Modify: `src/CodexUsageCompanion.Core/Windows/Win32WindowSnapshotSource.cs`
- Modify: `src/CodexUsageCompanion.Core/Windows/CodexWindowTracker.cs`
- Modify: `tests/CodexUsageCompanion.Tests/CodexWindowTrackerTests.cs`

**Interfaces:** Consumes `WindowChangeSignal`, `WindowChangeKind.Foreground`, and `IWindowSnapshotSource.TryGetCandidate`; produces `WindowChanged` only for a genuine directly sampled foreground Codex main window.

- [ ] **Step 1: Add focused regression tests and verify RED**

Add counted source doubles. Assert a non-Codex/transient foreground HWND neither enumerates nor publishes. Assert a second genuine Codex window is directly sampled and published.

```powershell
& 'C:\\Users\\WangYan\\.dotnet\\dotnet.exe' test .\\tests\\CodexUsageCompanion.Tests\\CodexUsageCompanion.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~CodexWindowTrackerTests" --nologo
```

Expected: new tests fail before the implementation.

- [ ] **Step 2: Gate foreground events on direct sampling**

For `Foreground`, first sample `signal.Handle`. Return with no enumeration or publication if it is not a candidate. For a valid candidate, build and publish it directly, including a change to another genuine Codex main window.

- [ ] **Step 3: Retain cache-miss discovery but remove global invalidation**

Delete only the unconditional foreground `CodexProcessCatalog.Invalidate()` in `Win32WindowSnapshotSource.OnWinEvent`; leave the existing unknown-PID invalidation/rebuild path in `TryGetCandidate`.

- [ ] **Step 4: Verify GREEN and commit**

Run the focused command above, then commit the three files with `Fix false foreground usage refresh`.

Expected: unrelated foreground changes cannot reach `CompanionHost` and cannot request complete usage reads.

### Task 3: Keep Pure Translations out of the Dispatcher Queue

**Files:**

- Add: `src/CodexUsageCompanion.Core/Windows/WindowStateDispatchPlanner.cs`
- Modify: `src/CodexUsageCompanion/CompanionHost.cs`
- Add or modify: `tests/CodexUsageCompanion.Tests/WindowStateDispatchPlannerTests.cs`

**Interfaces:** Produces a Core decision type with `NativeOnly` and `Dispatcher`, plus a testable Core planner/helper decision for choosing the queued or latest same-HWND move-start state without discarding managed-restore bounds. It consumes previous/current `CodexWindowState`, `CompanionVisibilityState`, native-move success, and the latest same-HWND state when resolving a delayed move start. It preserves `LatestWindowFramePump`, `ManagedWindowPlacementCoordinator`, `NormalWindowRestorePoint`, `CompanionVisibilityStateMachine`, and `EnsureUsageForVisibleWindowAsync`.

- [ ] **Step 1: Add dispatch-matrix and delayed MoveStart tests, then verify RED**

In `WindowStateDispatchPlannerTests.cs`, assert `NativeOnly` only for same HWND, stable expanded/collapsed state, visible/non-minimized window, unchanged size/DPI/maximized state, successful native movement, and `Location` or fallback `Poll`. Assert `Dispatcher` for resize, DPI, visibility, mode, animation, controls, `MoveSizeStarted`, `MoveSizeEnded`, and native failure. Test the Core delayed-move-start helper/decision there: it adopts latest same-HWND tracker bounds unless managed restore has already supplied bounds.

```powershell
& 'C:\\Users\\WangYan\\.dotnet\\dotnet.exe' test .\\tests\\CodexUsageCompanion.Tests\\CodexUsageCompanion.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~WindowStateDispatchPlannerTests" --nologo
```

Expected: new tests fail before planner and host queue gating exist.

- [ ] **Step 2: Implement `WindowStateDispatchPlanner`**

Place a testable planner and delayed-move-start state-resolution helper/decision in `CodexUsageCompanion.Core.Windows`. The dispatch decision must default conservatively to `Dispatcher` unless every pure-translation invariant is true.

- [ ] **Step 3: Apply the decision in `CompanionHost`**

Include fallback `Poll` in native fast reposition. After a successful native move, do not queue a `NativeOnly` frame. Require every Dispatcher sequence to complete before native-only planning can resume, and publish only completed WPF planning snapshots. Keep the full Dispatcher path for expanding/collapsing animation and all non-translation events. `MoveSizeStarted` and `MoveSizeEnded` always dispatch. Wire the Core delayed-move-start state-resolution behavior into the host before `MoveSizeStarted` layout, so it uses the tracker’s latest same-lifetime state without replacing bounds already provided by managed restore. `MoveSizeEnded` records the normal restore point and performs final calibration.

- [ ] **Step 3a: Rebind WinEvent hooks safely after a Codex restart**

Marshal WinEvent install, process rebind, and unhook to the WPF message-loop owner. Mark a process binding healthy only after all subscriptions install; retry incomplete work without allowing a permanently invalid handle to block all future bindings. Recheck disposed state on the owner to close queued Ensure/Dispose races, and retry a failed global hook from fallback sampling. Propagate process start time into candidates and states so reused PID/HWND values start a fresh dispatcher lifecycle. Validate the selected PID generation on real foreground events and fallback polls; unchanged generations must avoid a second full path lookup, and zero start times are untrusted. Add real owner-thread, process-generation, partial-install, failed-unhook, dispose-race, global-retry, tracker-lifetime, and dispatch-barrier regression tests.

- [ ] **Step 4: Verify GREEN and commit**

Run the focused command above. Commit the planner, host, and tests with `Fix native window follow ordering`.

Expected: a pure translation has no stale WPF render callback capable of moving the companion backwards.

### Task 4: Release Candidate and Live Acceptance

**Files:**

- Generated and ignored: `artifacts/publish/**`
- Generated and ignored: `artifacts/rollback/**`

**Interfaces:** Consumes `Local\\CodexUsageCompanion.Shutdown`, the current-user installation, `HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run`, and `%LOCALAPPDATA%\\CodexUsageCompanion\\settings.json`; produces a locally installed self-contained win-x64 single-file candidate.

- [ ] **Step 1: Run full Release verification**

```powershell
& 'C:\\Users\\WangYan\\.dotnet\\dotnet.exe' test .\\CodexUsageCompanion.sln -c Release --nologo
& 'C:\\Users\\WangYan\\.dotnet\\dotnet.exe' build .\\CodexUsageCompanion.sln -c Release --no-restore --nologo
& 'C:\\Users\\WangYan\\.dotnet\\dotnet.exe' publish .\\src\\CodexUsageCompanion\\CodexUsageCompanion.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\\artifacts\\publish
```

Expected: all tests pass, the build has zero warnings, and the candidate is self-contained/single-file.

- [ ] **Step 2: Preserve rollback and install gracefully**

Commit implementation before publish so product version matches the final commit. Copy the exact installed EXE to ignored `artifacts/rollback`, signal the named shutdown event, wait for process/mutex/event release, and replace only the installed companion EXE. Do not kill a process that may manage full-screen state.

- [ ] **Step 3: Verify persisted state and startup**

Compare candidate and installed SHA-256 hashes. Verify the Run value and settings JSON are byte-for-byte unchanged. Start hidden outside the sandbox and wait at least five seconds for continued operation.

- [ ] **Step 4: Perform live acceptance without over-claiming**

Check that unrelated foreground changes do not cause full reads during conversation switching or back/forward navigation. Check ordinary dragging for no reverse jumps, about two-pixel alignment, and final alignment within 50 ms. Cover resize, cross-DPI, collapsed button, maximize/restore, and Deferred full-screen. Repeat component-on/off page-switch A/B: success is no reproducible component-added difference; residual Codex rendering remains a separate observation. Recheck idle CPU, working set, and sustained-drag targets of `<0.5%`, `<60 MB`, and `<5%`.

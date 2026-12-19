# V9 空闲开销（I4）

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
基线：`c3eb33d` + 本轮 W3 工作区改动
平台：Windows Standalone Development Player（`StandaloneWindows64`，`-screen-width 1280 -screen-height 720 -screen-fullscreen 0`）

## 门槛（DESIGN §2.2）

- 面板收起且 HUD 关闭时稳态 **0 B/帧 GC Alloc**、无每帧文本/布局刷新；调度器空队列 O(1)。
- `UiViewportWatcher` 稳态 0 分配且不重复调用 `ResponsiveLayoutController.Apply`。

## 测量方法

- 临时 `PlayerVerifyProbe` 挂入仅含 Prefab 实例的临时场景并构建 Development Player（构建摘要 `GDC_VERIFY_BUILD result=Succeeded errors=0 size=164480940`；临时探针/场景/构建输出与原始日志测后已删除）。
- 启动后关闭面板展开态、关闭 HUD，等待 45 帧让启动与字体/布局收敛；再采 30 帧：
  - 每帧 `System.GC.GetAllocatedBytesForCurrentThread()` 差分（主线程托管分配）；
  - `Unity.Profiling.ProfilerRecorder(ProfilerCategory.Memory, "GC Allocated In Frame")`；
  - 记录采样前后 `ResponsiveLayoutController.ApplyCount` 差值；
  - 帧间隔由 `Time.realtimeSinceStartup` 差分近似。
- 每个分辨率切换后（面板收起、HUD 关）额外采 10 帧稳态（`GDC_R8_*`），同时检查 `ApplyCount`。

## 结果（1280×720，dpi=168，Canvas scale=0.667，vsync=1）

| 指标 | 实际值 | 门槛 | 判定 |
|---|---|---|---|
| 30 帧托管分配合计 / 帧均值 / 帧最大 | 0 / 0 / 0 B | 0 B/帧 | ✅ |
| 托管分配非零帧数 | 0 / 30 | 0 | ✅ |
| Profiler `GC Allocated In Frame` 合计 / 最大 | 0 / 0 B | ≤ 噪声 | ✅ |
| 30 帧内布局重算次数（`watcherApplyDelta`） | 0 | 0 | ✅ |
| 30 帧平均帧间隔 / 最大帧间隔 | 16.644 ms / 17.039 ms | 无卡顿（60Hz vsync ≈16.67ms） | ✅ |
| 5 轮分辨率切换后 10 帧稳态托管分配 | 0 B（全部 5 轮） | 0 B | ✅ |
| 5 轮分辨率切换后 10 帧额外布局重算 | 0（全部 5 轮） | 0 | ✅ |

原始摘录（Player 日志）：

```text
GDC_V9 frames=30 collapsed=True hudOff=True managedAllocSum=0 managedAllocAvg=0 managedAllocMax=0 managedNonZeroFrames=0 profilerGcValid=True profilerGcSum=0 profilerGcMax=0 watcherApplyDelta=0 avgFrameMs=16.644 maxFrameMs=17.039
GDC_CHECK v9_idle_managed_zero=PASS sum=0 max=0 nonZeroFrames=0
GDC_CHECK v9_idle_no_layout_recalc=PASS applyDelta=0
GDC_CHECK v9_idle_state=PASS panelCollapsed=True hudOff=True
GDC_R8_1280x720 steady10ManagedAlloc=0 extraApplies=0
GDC_R8_1024x768 steady10ManagedAlloc=0 extraApplies=0
GDC_R8_800x600 steady10ManagedAlloc=0 extraApplies=0
GDC_R8_600x800 steady10ManagedAlloc=0 extraApplies=0
```

完整 GDC 行见 `validation/V12/PlayerVerify.log`。

## 归因与修复（W3 首轮测量前的优化）

W2 结束时“面板收起 + HUD 关”并非 0 分配，定位到并修复三处来源：

1. `CommandCoalescer.DrainPhase` 每帧 Tick 分配临时列表/数组 → 空队列提前返回并复用静态 `EmptyCommands`，保持同 Key last-write-wins 与阶段顺序（`Tests/EditMode/WP-A/IdleOverheadCoreTests.EmptyDrainPhaseDoesNotAllocate`）。
2. `DebugConsoleScheduler.PublishState` 每帧无条件组装 `DebugStateBuilder` → 改为仅在状态脏、Busy 变化或首次发布时构建并发布；稳态不再每帧构建快照。
3. `DebugSchedulerCore` 4Hz 周期失效在面板收起且 HUD 关时仍持续触发 → 新增 `PeriodicRefreshEnabled`，仅在面板展开、Perf HUD 开启或性能采样请求（Tools 页可见）时启用（`DebugUiInstaller` 通过 `SetPanelExpanded`/`SetPerfSampling` 即时联动）；`IdleOverheadCoreTests.PeriodicRefreshHonorsIntervalAndCanBeDisabled` / `TickWithPeriodicRefreshDisabledDoesNotInvalidateOrAllocate` 覆盖。
4. `UiViewportWatcher` 使用值类型 `ViewportMetrics` 比较 + 1 帧合并；稳态不调用 `Apply`。`IdleLayoutTests.SteadyStateDoesNotReapplyLayout` 在 Editor PlayMode 断言 30 帧 `ApplyCount` 不变。

## 结论

V9 通过：收起态稳态托管分配 0 B/帧、Profile GC 0 B、布局重算 0，耗时与 60Hz vsync 一致；无需要进一步归因的残余开销。

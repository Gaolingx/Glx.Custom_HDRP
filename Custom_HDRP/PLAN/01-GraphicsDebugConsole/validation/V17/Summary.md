# V17 展开态稳态开销（V9b）

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
基线：`b9e55f4` + W4 工作区改动
平台：Windows Standalone Development Player（`StandaloneWindows64`，1280×720 窗口）
构建结果：`GDC_W4_BUILD result=Succeeded errors=0 warnings=1 size=165562172`

## 执行方式

- 临时 `PlayerVerifyW4Harness` 构建仅含 Prefab 实例与 `PlayerVerifyW4Probe` 的测试场景；临时探针/场景/构建输出/原始日志已在测后删除。
- Player 运行参数：`-screen-width 1280 -screen-height 720 -screen-fullscreen 0`；进程退出码 0；结果行 `GDC_RESULT=PASS v17=PASS v18=PASS errorLogs=0`，异常/NullReference 计数 0。
- 采集对象：面板展开、Pipeline 页、字段树 29 个字段、4Hz 周期刷新开启（`GDC_V17_DIAG panelExpanded=True periodic=True`）。
- 分配采集：`ProfilerRecorder(ProfilerCategory.Memory, "GC Allocated In Frame")`。本 Player 构建中 `GC.GetAllocatedBytesForCurrentThread()` 即使对 64KB 自测分配也恒返回 0，不能作为判据；改用 ProfilerRecorder 并通过自测确认有效性（见下）。

## 结果

### 自测（验证 ProfilerRecorder 读数有效）

`GDC_V17_SELFTEST allocBytes=65536 totalMemDelta=114688 profilerFrame1=80752 profilerFrame2=0`

- 探针主动分配 64KB 后，下一帧 `GC Allocated In Frame` 记录到 80752 B（约一帧延迟），随后归零；与 `totalMemDelta=114688` 一致，证明记录器可用。

### 展开态 120 帧（含 4Hz 刷新，无操作）

`GDC_V17 frames=120 fields=29 expanded=True profilerGcValid=True gcAllocatedSum=124786 gcAllocatedMax=15023 nonZeroFrames=9 zeroFrames=111 zeroAllocMax=0 largeFrames=9 largeSum=124786 largeStrideAvgMs=245.8 avgFrameMs=16.667 maxFrameMs=16.683 zeroAvgMs=16.666 zeroMaxMs=16.683 refreshAvgMs=16.672 refreshMaxMs=16.683 totalMemDelta=155648 stateChanges=0 applyDelta=0`

- 刷新间隔帧（111 帧）：全部 0 B 分配（`zeroAllocMax=0`）；平均帧间隔 16.666ms，最大 16.683ms。
- 非零帧 9 帧：首帧 4602 B + 8 次 4Hz 刷新各 15023 B（平均间隔 245.8ms ≈ 4Hz）。
- 刷新帧耗时：平均 16.672ms，最大 16.683ms，未出现可见卡顿；每次刷新约 15KB 分配（约 60KB/s），非泄漏，`totalMemDelta=155648` 与累计分配同量级。
- 状态/布局稳定：`stateChanges=0`（快照相等比较含 NaN 处理后，4Hz 无变化不重复发布）、`applyDelta=0`（无布局重算）。
- 检查行：`v17_profiler_valid`、`v17_between_refresh_frames_zero_alloc`、`v17_refresh_isolated`、`v17_no_state_churn`、`v17_no_layout_recalc` 全部 PASS。
- 强制刷新对照：`GDC_V17_FORCED_REFRESH frame1=18113 frame2=14643`（确认刷新路径开销仅出现在刷新帧，第二帧回到 0 背景）。

### 滚动 60 帧

`GDC_V17_SCROLL frames=60 gcAllocatedSum=64251 nonZeroFrames=4 zeroFrames=56 avgFrameMs=16.667 maxFrameMs=16.750 refreshMaxMs=16.650 zeroMaxMs=16.750`

- 56/60 帧 0 B 分配；4 个非零帧为首帧 19182 B 与 3 次 15023 B 刷新；平均帧间隔 16.667ms、最大 16.750ms（维持 60fps，滚动平滑）。
- 检查行 `v17_scroll_smooth=PASS maxFrameMs=16.750`。

### 空闲对照 60 帧（面板收起/无刷新）

`GDC_V17_IDLE frames=60 gcAllocatedSum=984 min=0 max=984 nonZeroFrames=1 avgFrameMs=16.674 maxFrameMs=17.133 series=0,984,0,...`

- 仅首帧 984 B，其余 59 帧 0 B；平均 16.674ms。

## 结论

V17 通过：展开 Pipeline 字段树（29 字段）且 4Hz 刷新开启时，刷新间隔帧 0 B/帧分配、无布局重算、无状态重复发布；4Hz 刷新开销被隔离在刷新帧（单次约 15KB、帧时间 16.672ms 平均/16.683ms 最大）；连续滚动 60 帧最大 16.750ms、56/60 帧 0 分配。完整脱敏 GDC 行见 `PlayerVerify.log`。

## 清理

- 临时探针 `Runtime/Verify/PlayerVerifyW4Probe.cs`、临时 harness `Editor/PlayerVerifyW4Harness.cs`、临时场景/材质 `VerifyTemp/`、构建输出 `Logs/PlayerVerifyW4/` 与原始日志均已删除；仅保留本摘要与脱敏 GDC 行。

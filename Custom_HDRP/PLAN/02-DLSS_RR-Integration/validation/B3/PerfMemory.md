# PerfCapture 内存/GC 尾部离线分析（2026-12-27）

**判定：PARTIAL（离线分析完成，T12 GC/无泄漏口径仍未证实）。** 对既有 PerfCapture 会话（`f0b8c552…`，[Perf.csv](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/Perf.csv)）做第二半段与最后四分之一段的分配/托管/显存尾部统计，用于判断已有数据是否支持“无泄漏”结论；不改生产接线、不重跑既有切片、不代替 Player/SR/隔离 GPU/1000 个已评估 RR 帧验收。

## 工具与命令

- 脚本：[Analyze-PerfMemory.py](Analyze-PerfMemory.py)（stdlib-only，只读既有 `Perf.csv`）。
- 命令：`python validation/B3/Analyze-PerfMemory.py --json validation/B3/PerfMemory.json --txt validation/B3/PerfMemory.txt`。
- 输出：[PerfMemory.json](PerfMemory.json) / [PerfMemory.txt](PerfMemory.txt)，文件内 verdict 固定为 `PARTIAL`。

## 结果

| lane | 尾窗 | 帧数 | gcAlloc mean/max (B) | totalAllocatedDelta (B/f) | monoUsedDelta (B/f) | graphicsDriver span (B) | gen0Delta |
|---|---|---:|---:|---:|---:|---:|---:|
| Classic | lastQuarter | 249 | 0 / 0 | 227,082 (912.0) | 12,828,672 (51,520.8) | 59,832 | 0 |
| Classic | secondHalf | 499 | 0 / 0 | 558,106 | 25,710,592 | 59,832 | 0 |
| RR | lastQuarter | 174 | 0 / 0 | 681,750 (3,918.1) | 7,704,576 (44,279.2) | 59,832 | 0 |
| RR | secondHalf | 349 | 0 / 0 | 1,554,110 | 11,497,472 | 59,832 | 0 |

findings（全部为工具计算的布尔事实）：

- `gcAllocObservedZero=true`：两条 lane 尾窗 `GC.GetAllocatedBytesForCurrentThread` 每帧均 0。
- `graphicsDriverStableInTail=true`：尾窗 graphics driver 显存跨度 59,832 B，未显示单调增长。
- `monoUsedStillGrowingInBothLanes=true`：两条 lane 的 monoUsed 在尾窗仍单调增长（Classic 约 51.5 KB/帧，RR 约 44.3 KB/帧）。
- `classicMonoGrowthHigherThanRr=true`：Classic 每帧托管增量高于 RR。
- `rrSpecificMonoLeakNotIndicated=true`：RR 尾窗每帧增量不高于 Classic；现有数据未指示 RR 专属托管泄漏，但两条 lane 均有增长，与 `GC.GetAllocatedBytesForCurrentThread=0` 的口径矛盾（可能来自非当前线程/原生侧分配或计数器口径差异），不能用此脚本宣称 GC/无泄漏达标。

## 范围与结论

- 本分析仅为既有 Editor PerfCapture 的离线尾部证据（limited/negative evidence），**不改变 T12 判定：仍为 PARTIAL**。
- 仍缺：1000 个已评估 RR 帧（尝试已被冻结 B2 `evaluateLimit=700` 拦截，见 [PerfSteady1000Attempt.md](PerfSteady1000Attempt.md)）、SR/Player 对比、隔离 GPU 计时、`slDLSSDGetState` VRAM 序列、可解释的 GC 计量与无泄漏证实；`unloadResult=1` 继续 PARTIAL 延后。

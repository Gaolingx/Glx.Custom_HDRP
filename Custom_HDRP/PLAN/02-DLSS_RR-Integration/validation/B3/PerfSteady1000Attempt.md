# B3 PerfSteady1000 尝试记录（2026-12-27，未得到 PASS）

**判定：FAIL（尝试未完成，T12 维持 PARTIAL）。** 为补齐 T12 “1000 个已评估 RR 帧”缺口，本轮新增临时验证分支 `-glxRRPerfSteady1000`（Classic 1000 帧 + RR 1000 次 evaluate、warmup 20），运行独立会话后在 **第 700 次 RR evaluate（ordinal 700）**被冻结的原生 B2 阶段预算 `Stage::B2 evaluateLimit=700`（`Assets/Plugins/Glx.DLSSRR/Native/GlxDLSSRR.cpp:1428`）拒绝，驱动随即失败并中止；未修改原生预算、未放宽 B2 700 evaluate 口径、未伪造 1000 帧 PASS。临时验证分支已回退，失败证据保留。

## 会话与失败事实

- 证据目录 `E:/DLSSRR-Evidence/RR-B3PerfSteady1000-20261227-1/`（会话 `2cbefdc6a0604ce88c16eec9879f9942`；[Control.xml](file:///E:/DLSSRR-Evidence/RR-B3PerfSteady1000-20261227-1/Control.xml)、[PerfCapture.xml](file:///E:/DLSSRR-Evidence/RR-B3PerfSteady1000-20261227-1/PerfCapture.xml)、[RenderBudget.jsonl](file:///E:/DLSSRR-Evidence/RR-B3PerfSteady1000-20261227-1/RenderBudget.jsonl)、[Editor.log](file:///E:/DLSSRR-Evidence/RR-B3PerfSteady1000-20261227-1/Editor.log)、[Command.txt](file:///E:/DLSSRR-Evidence/RR-B3PerfSteady1000-20261227-1/Command.txt)、[Env.txt](file:///E:/DLSSRR-Evidence/RR-B3PerfSteady1000-20261227-1/Env.txt)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3PerfSteady1000-20261227-1/Evidence.sha256)）。
- 运行参数：`-force-d3d12 -force-d3d12-debug -glxRRLocalEditorHost -glxRRLiveEvaluation -glxRRB2Capture -glxRRPerfCapture -glxRRPerfSteady1000 -executeMethod GlxRREditorHostControl.Start`。
- 规模：`1776` 相机帧、已记录 `700` 次 RR evaluate（`700/700 Success`、`0 fallback`）；Classic 1000 帧 lane 已完成（`perfSummary`：frameIntervalMs p50 12.835 / p95 14.1366 / max 22.0048、renderCallMs p50 11.4999 / p95 12.5643 / max 18.1172、gcAllocBytesPerFrameMean 0），随后 RR lane 在 ordinal 700 处 `sdkOk=false`，触发 `Perf RR evaluate did not succeed at ordinal 700.`，`PerfCapture.xml` 保持 `result=Incomplete`，无 `Perf.csv`、无 RELEASE。
- 根因：原生执行阶段硬限制 `case Stage::B2: frameLimit = 2100; evaluateLimit = 700;` 且 `if (!beforeEvaluate && calls == evaluateLimit) { stop(); return false; }`；B2 的 700 evaluate 是冻结预算口径（与 R5b/B2 会话约束一致），因此 1000 次 RR evaluate 不能在当前 B2 阶段内完成。`Control.xml` 同时记录失败后的 `stage SDK stop; native lease retained: 8 supported`。
- `Editor.log`：失败前 700 个 InfoQueue 窗口全部 `observedCorruption=0 observedError=0 observed708=0`、无 Error 527；失败点仅由冻结预算停止产生，不是 D3D12/RR 画质错误。

## 离线审计

- 脚本：[Verify-PerfSteady1000Attempt.py](Verify-PerfSteady1000Attempt.py)（stdlib-only，只读失败证据与原生源码预算行）。
- 命令：`python validation/B3/Verify-PerfSteady1000Attempt.py --json validation/B3/PerfSteady1000AttemptAudit.json --txt validation/B3/PerfSteady1000AttemptAudit.txt`
- 结果：**21/21 检查通过，`verdict=BLOCKED_BY_FROZEN_B2_EVALUATE_LIMIT`**；产出 [PerfSteady1000AttemptAudit.json](PerfSteady1000AttemptAudit.json) / [PerfSteady1000AttemptAudit.txt](PerfSteady1000AttemptAudit.txt)。该 verdict 明确是失败尝试证据，不是 T12 PASS。

## 影响与后续

- T12 仍为 **PARTIAL**：Classic 1000 帧 + RR 700 evaluate 的既有会话（[Perf.md](Perf.md)）仍有效；1000 个已评估 RR 帧因冻结 B2 evaluate 700 上限无法在单会话内完成，需要 owner 授权新的非 B2 阶段预算或调整测试口径（不在本轮擅自修改冻结预算）。VRAM/GC/Player/SR lane 缺口保持原样。
- 临时驱动分支 `-glxRRPerfSteady1000` 已从 `validation/Run-EditorHostControl.cs` 回退；失败证据中的 `Run-EditorHostControl.cs` 快照保留当时版本，便于复算。冻结阈值/ROI/水印/原始画面与既有会话证据未改。

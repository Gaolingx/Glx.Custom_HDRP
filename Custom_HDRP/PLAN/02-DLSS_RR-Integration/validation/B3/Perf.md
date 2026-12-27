# B3 性能 / VRAM / 稳态验收状态（任务 V9 / T12）

**判定：PARTIAL（已取得真实 Editor 补充测量数据；T12 正式验收口径仍未完全满足，不宣告 PASS）。** 基线 `1109b3b`，2026-12-27。此前“未测量”状态已由独立 PerfCapture 会话 `f0b8c552f8f445ef8dbb1131b92edc30` 补齐为真实可复算数据；但该会话是 Editor D3D12 debug-layer、640×360 固定曝光、Classic 1000 帧 + RR 700 次真实 evaluate 的补充稳态/开销测量，不是 Player 性能、不含 SR lane、不是 1000 个已评估 RR 帧、也不是 GPU 级隔离计时。

## 已测会话与证据

- 证据目录 `E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/`（[Command.txt](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/Command.txt)、[Env.txt](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/Env.txt)、[Control.xml](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/Control.xml)、[PerfCapture.xml](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/PerfCapture.xml)、[Perf.csv](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/Perf.csv)、[RenderBudget.jsonl](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/RenderBudget.jsonl)、[Editor.log](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/Editor.log)、[SdkStop.xml](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/SdkStop.xml)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/Evidence.sha256)、[Protected.before.sha256](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/Protected.before.sha256) / [Protected.after.sha256](file:///E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/Protected.after.sha256)）。
- 运行参数：`-force-d3d12 -force-d3d12-debug -glxRRLocalEditorHost -glxRRB2Capture -glxRRLiveEvaluation -glxRRPerfCapture -executeMethod GlxRREditorHostControl.Start`。
- 会话 `f0b8c552f8f445ef8dbb1131b92edc30`：`1798` 相机帧 / `700` 真实 evaluate（`700/700 Success`、`0 fallback`）；预算上限 `2100` 帧 / `700` evaluate，未超限。Classic lane 30 预热 + 1000 实测帧（0 evaluate，`finishWaitMs=0`）；RR lane 30 预热（Noisy 绘制，0 evaluate）+ 700 实测帧（每帧 evaluate，Success）。
- 受保护文件 `Protected.before == Protected.after` 6/6；`Evidence.sha256` 15 条逐条校验一致（清单 SHA-256 `6eddd4b6c51c1cf7f386828046671ca5e475e787d1a5cf90be4e1d339a459dfa`）。
- D3D12/InfoQueue：700 个 evaluate 窗口全部 `observedCorruption=0 observedError=0 observed708=0`，`Editor.log` 无 `Error 527` / `severity=Error`。`RELEASE` ticket 703，lastWork 5526 → target 5529 / completed 5530 精确 ACK。SDK shutdown 0（5535/5537）、Present restore 0、`unloadResult=1`（`nvngx_dlssd.dll` 仍驻留，已知 PARTIAL 延后项）；`Control.xml` 的 `Incomplete` 仅记录该已知卸载错误。

## 测量结果（Editor D3D12 debug layer，640×360，固定曝光）

| 指标 | Classic（1000 帧） | RR（700 次 evaluate） |
|---|---|---|
| frameIntervalMs mean / p50 / p95 / max | 13.0655 / 12.9306 / 13.9640 / 24.8854 | 16.2729 / 15.7876 / 17.8520 / 96.0358 |
| renderCallMs mean | 11.6702 | 14.1458 |
| finishWaitMs mean / p50 / p95 / max | 0 / 0 / 0 / 0 | 0.380686 / 0.3362 / 0.4829 / 13.5073 |
| `GC.GetAllocatedBytesForCurrentThread` 每帧均值 | 0.0 B | 0.0 B |
| graphicsDriverBytes first → last（min / max） | 870,451,716 → 870,415,536（870,415,536 / 870,475,368） | 887,968,260 → 887,932,712（887,932,080 / 887,992,544） |
| totalAllocatedBytes first → last | 404,384,642 → 405,358,442（+973,800） | 405,432,494 → 406,787,767（+1,355,273） |
| monoUsedBytes first → last（峰值） | 702,349,312 → 748,384,256（峰值 748,384,256） | 750,305,280 → 728,326,144（峰值 779,264,000，后回落） |
| tempAllocatorBytes | 全程恒 28,897,280 | 全程恒 28,897,280 |

- 整会话 `gcGen0Delta=1`、`gcGen1Delta=1`、`gcGen2Delta=1`；`totalReservedStart == totalReservedEnd == 1,065,984,000`；`totalAllocatedStart 404,236,402 → totalAllocatedEnd 406,614,710`；`monoUsedStart 701,575,168 → monoUsedEnd 728,530,944`；`graphicsDriverStart 889,598,852 → graphicsDriverEnd 887,850,280`；`graphicsMemorySize=16052 MB`；`unityVersion=2022.3.62f1`；`graphicsDevice=NVIDIA GeForce RTX 5060 Ti`。
- 原始逐帧数据见 `Perf.csv`（1700 行 + 表头，列含 lane/index/unityFrame/admission/renderCallMs/finishWaitMs/frameIntervalMs/gcAllocBytes/gen0–2/totalAllocated/totalReserved/monoUsed/tempAllocator/graphicsDriver/sdkSuccess）；聚合值与 CSV 逐项复算一致。

## 可复算审计

- 脚本：[Verify-PerfCapture.py](Verify-PerfCapture.py)（stdlib-only，只读证据目录；不修改冻结 `Audit-RRRunBudget.py`）。
- 命令：`python validation/B3/Verify-PerfCapture.py --json validation/B3/PerfCaptureAudit.json --txt validation/B3/PerfCaptureAudit.txt`
- 结果：**49/49 检查通过，`verdict=PASS`**（仅表示该会话数据完整性/预算/计数/摘要/兼容性审计通过，不等于 T12 正式验收 PASS）。产出 [PerfCaptureAudit.json](PerfCaptureAudit.json) / [PerfCaptureAudit.txt](PerfCaptureAudit.txt)。
- 说明：冻结 `Audit-RRRunBudget.py b2` 的正式 B2 分支要求三路齐备，本会话是单会话 Classic+RR 性能补充会话，故由其独立脚本核对预算（1 会话 / 1798 ≤ 2100 帧 / 700 ≤ 700 evaluate），不冒充正式 B2 三路。

## 未满足的 T12 正式口径（保持 PARTIAL）

1. **GC Alloc / 无泄漏证据不充分**：`GC.GetAllocatedBytesForCurrentThread` 每帧记录为 0，但 `totalAllocatedBytes` 两 lane 分别增长约 0.97 MB / 1.36 MB、`monoUsedBytes` 在 Classic 段增长约 46 MB 后在 RR 段回落、`totalAllocated` 整会话增长 2.38 MB；不能据此宣称“稳定段 GC Alloc/frame 与基线差 ≤1 KB、无每帧托管泄漏”。需在 Player/非 debug 环境用 Profiler 或更可靠计量复测并解释增长来源。
2. **RR 稳态仅 700 个已评估帧**：受 B2 每会话 700 evaluate 预算上限约束，未达到“1000 个已评估 RR 帧”稳态；Classic 1000 帧已测，RR 另含 30 帧 Noisy 预热。
3. **非隔离 GPU 计时**：Editor D3D12 debug layer + 验证驱动/probes 开销计入 `renderCallMs`/`frameIntervalMs`，未分离 GPU 主要开销、无 `slDLSSDGetState` VRAM 序列（当前显存为 Unity graphics driver 统计）、无 SR lane。
4. **非 Player 环境**：未做 Development Player/Release Player 性能对比，也未覆盖更高分辨率/场景复杂度。

## 下一步

- 若需 T12 PASS：按冻结口径补 1000 个已评估 RR 帧、SlDLSSDGetState/GPU 级开销、可靠 GC 计量与 Player 对比；或由 owner 明确补充测量范围。当前不伪造数值、不以本补充会话直接签署 T12 PASS；`unloadResult=1` 维持已知 PARTIAL 延后。

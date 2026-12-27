# Active RR 真实 evaluate 失败 → 整幅 fallback → service 锁存探针（2026-12-27）

**判定：PASS（受控真实 slEvaluateFeature 失败 fallback/latch slice）。** 独立探针会话 `dd8151411d3e4d2b847a3e087e74a2d1` 在 active RR 中第一次真实 evaluate 成功（`sdkResult=0`）后，让第二次真实 `slEvaluateFeature` 调用返回失败（`sdkResult=26`、`failure=6`、`outcome=SpatialFallback`）；同一帧原生 fallback 整幅复制到输出并逐位进入 HDRP Uber，随后驱动将真实回执报告给 `DLSSRRRuntimeService`，下一帧 `guardCalls=0`、evaluate 增量 0，service 保持 `ActiveMode=Off` / `Availability=Faulted` / `LastExecutionOutcome=SpatialFallback` / `FailureCode=6` / `FailureReason="Execution failure"`（锁存，不重放、不回退到 RR）。本条补真实 evaluate 失败的同帧 fallback 与锁存运行切片；生产宿主（`DlssRREditorHost` / `DlssRRPlayerHost`）已在失败回执路径先自动调用 `ReportCameraState(Off/Faulted, ...)` 再停止（本轮代码接线，尚未以生产宿主实跑会话复验），因此 Hard Gate 5 与 Gate 10 维持 **PARTIAL**。

## 工具与命令

- 审计脚本：[Verify-FailEvalLive.py](Verify-FailEvalLive.py)（stdlib-only，校验清单、XML、预算、原始 fallback 像素与日志事实，**79/79 通过**）。
- 命令：`python validation/B3/Verify-FailEvalLive.py --json validation/B3/FailEvalLiveAudit.json --txt validation/B3/FailEvalLiveAudit.txt`。
- 输出：[FailEvalLiveAudit.json](FailEvalLiveAudit.json) / [FailEvalLiveAudit.txt](FailEvalLiveAudit.txt)，verdict `REAL_EVALUATE_FALLBACK_LATCH_LIVE_PASS`。
- 外置证据：`E:/DLSSRR-Evidence/RR-B3FailEvalLive-20261227-1/`（`Evidence.sha256` 16/16 一致，含 `Control.xml`、`B2Capture.xml`、`RenderBudget.jsonl`、`Editor.log`、`SdkStop.xml`、`FirstRR.xml`、临时驱动快照 `Run-EditorHostControl.cs`、`NativeProbe.diff`、`ProbeBuild.txt`）。
- 探针运行参数：`-glxRRLocalEditorHost -glxRRLiveEvaluation -glxRRB2Capture -glxRRB2Smoke -glxRRFailEvalLive -glxRRFailEvaluateOnce`。
- 临时 native 注入：`-glxRRFailEvaluateOnce` 时第二次 `slEvaluateFeature` 使用无效 viewport handle，真实 SDK 返回 `sdkResult=26`；所有 tag/输入与生产路径不变，native fallback 复制路径为未修改生产路径。运行后 `GlxDLSSRR.cpp` 已 `git checkout` 还原，生产 `GlxDLSSRREditorHost.dll` 已从运行前备份恢复（SHA-256 `e279cfbc…`，探针构建 `d42b81e8…` 仅留在外置 Build 目录）；临时 `Assets/Editor/GlxRREditorHostControl.cs` 已删除。

## 会话事实

| 项 | 值 |
|---|---|
| 会话 | `dd8151411d3e4d2b847a3e087e74a2d1`（单会话） |
| 帧/evaluate | 41 `cameraFrame`、2 `evaluateCall`（1 成功 + 1 真实失败）；3 capture |
| 注册 | generation 1、ticket 1、target 131 / completed 132 |
| 首票 RR | static ordinal 0 / admission 38 / unityFrame 39：`sdkResult=0`、`outcome=Success`、`reset=true`、`sdkImageVerified=true`；首帧 `FirstRR.xml` admission 38 / unityFrame 39 / ticket 3 / boundary 145 / completed 151 / SDK 0 / reset true |
| 失败票 RR | static ordinal 1 / admission 39 / unityFrame 40：`sdkResult=26`、`failure=6`、`outcome=SpatialFallback`、`sdkImageVerified=false`、`fallbackProven=true`；`handoffAccepted=true`、`handoffEntries=1`、target 156 / boundary 156 / completed 162 |
| fallback 像素 | `execution/39/{Fallback,NativeOutput,BeforePost,PostChainInput}.rgba16f` 四个文件 SHA-256 完全一致（同帧整幅 fallback 逐位进入实际 Uber）；`BeforeNative` 全 0；fallback 非零且变化；各 1,843,200 B（640×360 RGBA16F） |
| 锁存下一帧 | admission 40 / unityFrame 41：`guardCalls=0`、evaluate before/after 2/2；snapshot `ActiveMode=Off`、`Availability=Faulted`、`LastExecutionOutcome=SpatialFallback`、`FailureCode=6`、`FailureReason="Execution failure"`、`latched=true` |
| RELEASE/ACK | ticket 5：lastWork 156 → target 167 / completed 168（精确） |
| InfoQueue | 3 个分配/退役窗口全部 `observedCorruption=0 observedError=0 observed708=0`，无 Error 527、无 descriptor rejection；`sdkReset=1`（首票）与 `sdkReset=0`（失败票）均出现 |
| 退出 | `SdkStop.xml` shutdownResult 0 / presentRestoreResult 0（target 173 / completed 174）；`unloadResult=1`（`nvngx_dlssd.dll` 驻留，已知延后项） |
| 控制结果 | `Control.xml result=Incomplete` `cameraRenders=41`/`evaluate=2`，仅记录已知 `nvngx_dlssd.dll` 卸载错误，无驱动未完成错误 |

## 结论与边界

- 真实 `slEvaluateFeature` 失败时：原生路径在同帧把 FallbackColor 整幅复制到 OutputColor 并交接，NativeOutput 与 Fallback、BeforePost、PostChainInput 逐位一致；真实失败回执为 `SpatialFallback`（sdkCalled=1、sdkResult=26、failure=6）。
- 失败回执报告给 service 后，锁存为 `Off/Faulted/SpatialFallback`；下一帧 HDRP 在 RR preflight 入口即拒绝（`guardCalls=0`、evaluate 不增加），Classic 正常渲染（cameraFrame 41 lane Classic），无重放。
- 本条是**受控真实失败运行切片**：失败由临时验证性 native 注入触发，且失败回执到 service 的 `ReportCameraState` 由验证驱动执行；生产 `DlssRREditorHost` 与 `DlssRRPlayerHost` 已补失败回执自动 `ReportCameraState` 接线后再停止（尚未以生产宿主实跑会话复验），因此 Gate 5/Gate 10 完整正反例仍为 **PARTIAL**，不据此宣告全部失败门通过。
- 不修改生产接线、不修改冻结阈值/ROI/水印/原始证据，不伪造 PASS。

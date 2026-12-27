# Active RR cut/reset 受控探针（2026-12-27）

**判定：PASS（受控 HDRP cut reset 输入 slice）。** 独立探针会话 `ff48468e…` 在 active RR 连续帧中触发 HDRP `resetPostProcessingHistory`，下一次真实 evaluate 提交 `reset=true` 并成功，随后恢复常规 `reset=false`；三路 static/moving smoke 全部完成（63 帧 / 5 次真实 evaluate 全 Success、0 D3D12 错误、RELEASE/ACK 精确）。本条只补受控 cut/reset 输入切片，不替代真实场景切镜/pose 改变的 cut，也不解除 active RR resize 自动重建缺口；Hard Gate 7 维持 **PARTIAL**。

## 工具与命令

- 审计脚本：[Verify-CutLive.py](Verify-CutLive.py)（stdlib-only，校验证据清单与 XML/预算/日志事实，**46/46 通过**）。
- 命令：`python validation/B3/Verify-CutLive.py --json validation/B3/CutLiveAudit.json --txt validation/B3/CutLiveAudit.txt`。
- 输出：[CutLiveAudit.json](CutLiveAudit.json) / [CutLiveAudit.txt](CutLiveAudit.txt)，verdict `CUT_RESET_ACTIVE_RR_PASS`。
- 外置证据：`E:/DLSSRR-Evidence/RR-B3CutLive-20261227-1/`（`Evidence.sha256` 14/14 一致，含 `Control.xml`、`B2Capture.xml`、`RenderBudget.jsonl`、`Editor.log`、`SdkStop.xml`、`FirstRR.xml`、临时驱动快照 `Run-EditorHostControl.cs`）；临时 `-glxRRCutLive` 分支已回退，当前 `validation/Run-EditorHostControl.cs` 与 `Assets/Editor` 干净。

## 会话事实

| 项 | 值 |
|---|---|
| 会话 | `ff48468e63624d84a8f718eb48c5bf09`（单会话） |
| 帧/evaluate | 63 `cameraFrame`、5 `evaluateCall`（全部 `sdkResult=0` / Success / size `[640, 360]` / preExposure 0.208333328） |
| 注册 | generation 1、ticket 1、target 133 / completed 134 |
| cut 探针 | static RR ordinal 1 前记录 `liveCut`：`kind=camera-cut-simulated-reset`、`resetRequested=true` |
| RR static | 3 次 evaluate：`sdkImageVerified=true` 全过、`submittedReset=true,true,false`；`rrInput` 均 `guards=1`/`inputCalls=1` |
| RR moving | 2 次 evaluate：`sdkImageVerified=true` 全过、`submittedReset=true,false`；`rrInput` 均 `guards=1`/`inputCalls=1` |
| 三路完成 | static Noisy/Classic evaluates 0，static RR 3；moving Noisy/Classic 累计 3，moving RR 5；`B2Capture.xml result=CapturedNotMeasured`（smoke 完成，不做三路画质指标） |
| 首帧 | `FirstRR.xml` admission 48 / unityFrame 49 / ticket 3 / boundary 183 / completed 189 / SDK 0 / reset true |
| RELEASE/ACK | ticket 8：lastWork 259 → target 266 / completed 267（精确） |
| InfoQueue | 6 个分配/退役窗口全部 `observedError=0 observedCorruption=0 observed708=0`，无 Error 527、无 descriptor rejection |
| 退出 | `SdkStop.xml` shutdownResult 0 / presentRestoreResult 0（target 272 / completed 273）；`unloadResult=1`（`nvngx_dlssd.dll` 驻留，已知延后项） |
| 控制结果 | `Control.xml result=Incomplete` 仅记录已知 `nvngx_dlssd.dll` 卸载错误，无驱动未完成错误 |

## 结论与边界

- active RR 在连续真实 evaluate 中收到 HDRP cut reset 输入时，下一票正确带上 `reset=true`（避免跨 cut 混用 history），之后回到 `reset=false`，全部 evaluate 成功；说明当前生产路径的 cut/reset 单帧链与描述符复用可工作。
- 本条是受控 reset 输入切片，**不是**实际场景 cut（相机/pose/对象/state 切换）的完整验收，也不解决 active resize 自动重建；Gate 7 仍为 **PARTIAL**（见 [ResizeLiveAttempt.md](ResizeLiveAttempt.md) active resize fail-closed 无自动重建）。
- 临时驱动快照保留于外置证据，仓库驱动已恢复，不改生产接线、冻结阈值/ROI/水印/原始证据，不伪造 PASS。

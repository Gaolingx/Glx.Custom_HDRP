# Active RR 真实相机 pose cut 探针（2026-12-27）

**判定：PASS（受控真实相机 pose cut slice）。** 独立探针会话 `22d98bd5…` 在 active RR 连续帧中真实改变相机位置与旋转（位置 `(1.0000,5.7500,7.5000)` → `(0.7636,5.8300,7.5814)`、欧拉角 `(0.00,199.00,0.00)` → `(5.00,213.00,0.00)`）并同时触发 HDRP `resetPostProcessingHistory`；下一帧真实 evaluate 提交 `reset=true` 且 `sdkImageVerified=true`，随后恢复 `reset=false`；三路 static/moving smoke 全部完成（64 帧 / 5 次真实 evaluate 全 Success、0 D3D12 错误、RELEASE/ACK 精确）。本条补真实相机 pose cut/reset 输入切片，不替代完整场景/对象 state cut，也不解决 active RR resize 自动重建缺口；Hard Gate 7 维持 **PARTIAL**。

## 工具与命令

- 审计脚本：[Verify-PoseCutLive.py](Verify-PoseCutLive.py)（stdlib-only，校验证据清单与 XML/预算/日志事实，**48/48 通过**）。
- 命令：`python validation/B3/Verify-PoseCutLive.py --json validation/B3/PoseCutLiveAudit.json --txt validation/B3/PoseCutLiveAudit.txt`。
- 输出：[PoseCutLiveAudit.json](PoseCutLiveAudit.json) / [PoseCutLiveAudit.txt](PoseCutLiveAudit.txt)，verdict `POSE_CUT_ACTIVE_RR_PASS`。
- 外置证据：`E:/DLSSRR-Evidence/RR-B3PoseCutLive-20261227-2/`（`Evidence.sha256` 14/14 一致，含 `Control.xml`、`B2Capture.xml`、`RenderBudget.jsonl`、`Editor.log`、`SdkStop.xml`、`FirstRR.xml`、临时驱动快照 `Run-EditorHostControl.cs`）；临时 `-glxRRPoseCutLive` 分支已回退，当前 `validation/Run-EditorHostControl.cs` 与 `Assets/Editor` 干净。

## 会话事实

| 项 | 值 |
|---|---|
| 会话 | `22d98bd5cef7452eab27da703f790d39`（单会话） |
| 帧/evaluate | 64 `cameraFrame`、5 `evaluateCall`（全部 `sdkResult=0` / Success / size `[640, 360]` / preExposure 0.208333328） |
| 注册 | generation 1、ticket 1、target 127 / completed 128 |
| pose cut 探针 | static RR ordinal 1 前记录 `liveCut`：`kind=camera-pose-cut`、unityFrame 50、`resetRequested=true`，真实位置与旋转改变 |
| RR static | 3 次 evaluate：`sdkImageVerified=true` 全过、`submittedReset=true,true,false`；`rrInput` 均 `guards=1`/`inputCalls=1` |
| RR moving | 2 次 evaluate：`sdkImageVerified=true` 全过、`submittedReset=true,false`；`rrInput` 均 `guards=1`/`inputCalls=1` |
| 三路完成 | static Noisy/Classic evaluates 0，static RR 3；moving Noisy/Classic 累计 3，moving RR 5；`B2Capture.xml result=CapturedNotMeasured`（smoke 完成，不做三路画质指标） |
| 首帧 | `FirstRR.xml` admission 48 / unityFrame 49 / ticket 3 / boundary 177 / completed 183 / SDK 0 / reset true |
| RELEASE/ACK | ticket 8：lastWork 253 → target 260 / completed 261（精确） |
| InfoQueue | 6 个分配/退役窗口全部 `observedError=0 observedCorruption=0 observed708=0`，无 Error 527、无 descriptor rejection |
| 退出 | `SdkStop.xml` shutdownResult 0 / presentRestoreResult 0（target 268 / completed 269）；`unloadResult=1`（`nvngx_dlssd.dll` 驻留，已知延后项） |
| 控制结果 | `Control.xml result=Incomplete` `cameraRenders=64`/`evaluate=5`，仅记录已知 `nvngx_dlssd.dll` 卸载错误，无驱动未完成错误 |

## 结论与边界

- active RR 在连续真实 evaluate 中遇到真实相机 pose 切换并同时收到 HDRP cut reset 输入时，下一票正确带上 `reset=true` 且真实 RR evaluate 成功，之后回到 `reset=false`；说明当前生产路径在真实相机位姿切换下可正确重置并继续执行。
- 本条是受控真实相机 pose cut 切片，**不是**完整场景/对象 state cut 或 active resize 自动重建的完整验收；Gate 7 仍为 **PARTIAL**（见 [ResizeLiveAttempt.md](ResizeLiveAttempt.md) active resize fail-closed 无自动重建）。
- 临时驱动快照保留于外置证据，仓库驱动已恢复，不改生产接线、冻结阈值/ROI/水印/原始证据，不伪造 PASS。

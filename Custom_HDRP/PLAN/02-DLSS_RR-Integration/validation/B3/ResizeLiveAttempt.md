# Active RR resize 探针尝试（2026-12-27，失败/无自动重建）

**判定：FAIL（active RR 运行中 resize 后未自动重建；仅证 fail-closed）。** 独立探针会话 `07e4de98…` 在 640×360 已成功执行一次真实 RR evaluate 后，将相机目标切到 768×432；下一帧 preflight 以 `RR resource descriptors not validated.` 拒绝 RR，`guards=0` / `inputCalls=0`，没有安全复用旧资源、没有自动重建，也没有回退到可持续的 Classic 会话（驱动因 smoke 三路未完成报告 `EvidenceRejected`）。Hard Gate 7 维持 **PARTIAL**；本条只补充 active RR resize 的失败事实，不改生产接线，不重跑既有切片。

## 工具与命令

- 审计脚本：[Verify-ResizeLiveAttempt.py](Verify-ResizeLiveAttempt.py)（stdlib-only，校验外置证据清单与 XML/预算/日志事实，**40/40 通过**）。
- 命令：`python validation/B3/Verify-ResizeLiveAttempt.py --json validation/B3/ResizeLiveAttemptAudit.json --txt validation/B3/ResizeLiveAttemptAudit.txt`。
- 输出：[ResizeLiveAttemptAudit.json](ResizeLiveAttemptAudit.json) / [ResizeLiveAttemptAudit.txt](ResizeLiveAttemptAudit.txt)，verdict `ACTIVE_RESIZE_REJECTED_NO_AUTO_REBUILD`。
- 外置证据：`E:/DLSSRR-Evidence/RR-B3ResizeLive-20261227-1/`（`Evidence.sha256` 14/14 一致，含 `Control.xml`、`B2Capture.xml`、`RenderBudget.jsonl`、`Editor.log`、`Command.txt`、`Env.txt`、临时驱动快照 `Run-EditorHostControl.cs` 等）；临时 `-glxRRResizeLive` 分支已回退，当前 `validation/Run-EditorHostControl.cs` 与 `Assets/Editor` 干净。

## 会话事实

| 项 | 值 |
|---|---|
| 会话 | `07e4de983147469a95feb3be37b507ba`（单会话） |
| 帧/evaluate | 51 `cameraFrame`、1 `evaluateCall`（Success、size `[640, 360]`、reset true、preExposure 0.208333328） |
| 首帧 RR（resize 前） | `rrInput` static ordinal 0：`guards=1`、`inputCalls=1`、phase 3；`rrSample` ordinal 0：`sdkImageVerified=true`、`submittedReset=true` |
| resize 事件 | static ordinal 1：640×360 → 768×432（unityFrame 50） |
| resize 后下一帧 | `rrInput` static ordinal 1：`guards=0`、`inputCalls=0`、phase 4；`rrSample` ordinal 1：`sdkImageVerified=false`、`submittedReset=false` |
| preflight 拒绝 | `RR resource descriptors not validated.`（`RRPreflight.Evaluate` → `FinalizeRRPreflight`） |
| 控制结果 | `Control.xml result=Incomplete`、`cameraRenders=51`、`evaluate=1`；错误 `B2 driver did not complete the required three-lane sequence.` + 既有 `nvngx_dlssd.dll` 驻留 |
| B2 采集 | `B2Capture.xml stage=smoke result=EvidenceRejected`，RR lane `evaluates=1` |
| RELEASE/ACK | ticket 4：lastWork 182 → target 195 / completed 196（精确） |
| InfoQueue | 分配/退役窗口 `observedError=0`、`observedCorruption=0`、`observed708=0`，无 Error 527 |
| 退出 | SDK shutdown 0 / Present restore 0；`unloadResult=1`（`nvngx_dlssd.dll` 驻留，已知延后项） |

## 失败根因（代码定位）

- `PrepareRRProductionCapture`（[RRGuideCapture.cs](../../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/RR/RRGuideCapture.cs#L128)）在 `m_RREditorAllocationLease != 0` 且当前帧 `MatchesAllocation(...)` 为真时，强制复用旧 `lease` 并检查 `Layout(lease).Matches(layout)`；目标 640×360 → 768×432 后新 `layout` 与旧 lease 布局不再匹配，直接返回 `false`，没有走 `TryAcquire(layout)` 重建新世代。
- `DlssRREditorRegistrationBackend.WantsRegistration` 仅在 `!attempted` 时成立（[DlssRRDevelopmentProbe.cs:306](../../../../Assets/Plugins/Glx.DLSSRR/Runtime/DlssRRDevelopmentProbe.cs#L306)），而首次 `Register` 即置 `attempted = true`（[DlssRRDevelopmentProbe.cs:383](../../../../Assets/Plugins/Glx.DLSSRR/Runtime/DlssRRDevelopmentProbe.cs#L383)），因此同一 active RR 会话内不存在第二次注册/新描述符构建路径；`MatchesAllocation` 在已准入帧继续为真（[DlssRRDevelopmentProbe.cs:328](../../../../Assets/Plugins/Glx.DLSSRR/Runtime/DlssRRDevelopmentProbe.cs#L328)）。
- 现有 `DlssRRResetCoordinator` 能记录 `Resize` 历史 reset 请求（[DlssRRViewPolicy.cs:48](../../../../Assets/Plugins/Glx.DLSSRR/Runtime/DlssRRViewPolicy.cs#L48)），但历史 reset 不会重建已注册资源描述符；preflight 因 `descriptorsValid=false` 在 evaluate 之前拒绝（[HDRenderPipeline.RRDispatch.cs:294](../../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.RRDispatch.cs#L294)）。
- 因此 active RR resize 恢复需要扩展 Editor host 的租赁/注册生命周期（释放旧世代、重建新布局、重新注册并 reset），不属于已验证根因的最小改动；本轮不冒险改写生产接入，保留失败证据并将 Gate 7 维持 PARTIAL。

## 结论与边界

- 当前生产路径在 active RR 运行中改变目标尺寸时，不会用旧世代描述符继续提交（安全侧），但**也不会自动 rebuild/reset 恢复 RR**：preflight 拒绝后该帧没有进入 `RRPreflight.Evaluate` 的输入提交/守卫链，随后驱动按 smoke 失败收尾。此结果证明的是 fail-closed，不是 resize 恢复 PASS。
- Gate 7 仍为 **PARTIAL**：已有 0 evaluate 控制下 640×360→768×432 真实重建证据（[ResizeRebuild.md](ResizeRebuild.md)），仍缺 active RR 连续 evaluate 中 resize/模式切换的自动重建/reset 恢复与 SDK reset 对照；本失败尝试不改变冻结阈值/ROI/水印/原始证据。
- `Run-EditorHostControl.cs` 为本次临时探针构建快照（含 `-glxRRResizeLive` 分支），仅作证据归档；仓库驱动已恢复，不新增生产 gate，不回退既有接入。

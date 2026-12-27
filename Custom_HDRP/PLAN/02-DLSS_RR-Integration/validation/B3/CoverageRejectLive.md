# Coverage reject -> Classic -> RR recovery 受控探针（2026-12-27 追加）

**判定：受控探针 PASS（`COVERAGE_REJECT_CLASSIC_PASS`，54/54 离线审计通过）；仅补 Gate 10 / T9 的 unsupported coverage 拒绝→Classic 同链证据，不替代真实 Forward/StackLit/LayeredLit 材质渲染覆盖，T9 维持 PARTIAL。** 基线 `e47db4b`；未改生产接线、冻结阈值、ROI、水印或原始画面。

## 范围与假设

- 验证驱动临时分支 `-glxRRCoverageRejectLive`（仅 B2 smoke 验证夹具，已回退）：在 static RR lane 3 帧真实 RR 成功后，将当前 `DlssRRContentProfile.supportedClasses` 临时加入 `StackLit` 并 `Rebind` + `CertifyContent`，在 Deferred 相机上制造 `StackLit` 已声明但当前 `RRGuideCoverageBuilder` 未支持 `StackLitGuideCertified` 的受控 coverage 失败。
- 期望：该 RR 请求帧在 `HDRP FinalizeRRPreflight` 被 coverage 拒绝，`ActiveMode=Off`、`LastExecutionOutcome=NotSubmitted`、`FailureReason` 含 `Unsupported RR renderable classes: StackLit`、真实 SDK evaluate 增量为 0、RR guard/input 未被调用，并仍有非空 Classic 画面输出。
- 恢复：恢复原 `supportedClasses` 并 `Rebind` + `CertifyContent`，下一次 RR 请求应恢复真实 RR evaluate 成功，形成拒绝→Classic→恢复闭环。

## 会话与命令

- 外部证据：`E:/DLSSRR-Evidence/RR-B3CoverageRejectLive-20261227-4/`，会话 `c5a7ea0c4db045aa9447855415ec49ef`；`Evidence.sha256` 14/14 一致。
- 命令（同时设置 `GLX_RR_EDITOR_CONTROL_EVIDENCE` / `GLX_RR_EDITOR_CONTROL_PROJECT` / `GLX_RR_EDITOR_CONTROL_SDK`）：
  `Unity.exe -projectPath E:\GitHub\Glx.Custom_HDRP\Custom_HDRP -force-d3d12 -force-d3d12-debug -glxRRLocalEditorHost -glxRRLiveEvaluation -glxRRB2Capture -glxRRB2Smoke -glxRRCoverageRejectLive -executeMethod GlxRREditorHostControl.Start -logFile ...\Editor.log`
- 证据目录包含 `Control.xml`、`B2Capture.xml`、`RenderBudget.jsonl`、`Editor.log`、`FirstRR.xml/png`、`SdkStop.xml`、`DlssdModules.xml`、`Lifecycle.csv`、`Dxgi.csv`、`sl.log`、`captures/`、`execution/` 与驱动快照。

## 结果摘要

- 总量：66 相机帧 / 6 真实 evaluate（全 `sdkResult=0`、`Success`、size `[640,360]`、readbacksComplete=true）/ 17 capture；单会话。
- 拒绝帧（`coverage-reject`，admission 51 / unityFrame 52）：`ActiveMode=Off`、`Availability=Unsupported`、`Outcome=NotSubmitted`、`evaluateDelta=0`、`guardCalls=0`、`inputCalls=0`；`failureReason=RR coverage rejected: Unsupported RR renderable classes: StackLit visible=B3 unsupported=2 unknown=0 materials=4294967295 required=DF ready=5F`；Classic 读回 921,600 字节非空，SHA-256 `6962b1f4…c2329c6ed` 与 `captures/coverage-reject/rr/000-LDR.raw` 逐字节一致。
- 恢复帧（`coverage-recover`，admission 52 / unityFrame 53）：`sdkImageVerified=true`、`actualExposure=0.208333328`、`evaluateDelta=1`、`submittedReset=false`，真实 RR 重新进入 Uber。
- 三路 smoke lane 完整：static Noisy/Classic 0 evaluate、RR 3；moving Noisy/Classic 4（累计）、RR 6（累计）；RR 样本 reset 序列 `true,false,false,true,false`。
- RELEASE/ACK：`release ticket=9 lastWork=266 target=273 completed=274`；`SdkStop.xml` `shutdownResult=0`、`presentRestoreResult=0`、`unloadResult=1`（既有 `nvngx_dlssd.dll` 驻留已知问题）；`Control.xml result=Incomplete` 仅记录该卸载错误。
- D3D12：`GlxRR allocation/retirement InfoQueue` 全部窗口 `observedCorruption=0 observedError=0 observed708=0`，无 Error 527/descriptor rejection；`Editor.log` 精确记录上述 coverage 拒绝日志。

## 离线审计

```bash
python PLAN/02-DLSS_RR-Integration/validation/B3/Verify-CoverageRejectLive.py \
  --json PLAN/02-DLSS_RR-Integration/validation/B3/CoverageRejectLiveAudit.json \
  --txt PLAN/02-DLSS_RR-Integration/validation/B3/CoverageRejectLiveAudit.txt
```

结果：**54/54 通过，`verdict=COVERAGE_REJECT_CLASSIC_PASS`**，产出 [CoverageRejectLiveAudit.json](CoverageRejectLiveAudit.json) / [CoverageRejectLiveAudit.txt](CoverageRejectLiveAudit.txt)。

## 限制与边界

- 这是受控 profile 声明不符导致的 coverage gate 拒绝路径证据，不是真实场景中出现 Forward/StackLit/LayeredLit 材质或实际 unsupported 内容渲染的覆盖验收；不证明通用 Forward/StackLit/LayeredLit 的 RR-active 支持，也不扩大为 T9 全通过，T9/Gate 10 仍为 **PARTIAL**。
- 临时验证分支与 staged `Assets/Editor` 在封存后已回退/删除；驱动快照随外部证据保留。
- 探针调试过程中的两次无效尝试（`RR-B3CoverageRejectLive-20261227-1` 编译失败、`-2` 未进入 RR ledger admission、`-3` 缺少环境变量）不纳入密封证据与 PASS 计数。

# B3 RR/SR 互斥注入门控往返受控探针（2026-12-27）

**判定：注入门控往返切片 PASS（仅限验证夹具把平台能力探针临时置真后的门控断言）；Hard Gate 6 维持 PARTIAL。** 本会话补齐 active RR 帧无 SR 注入、RR 关闭后 SR 门控重新打开、再切回 active RR 后 SR 门控再次关闭的往返状态证据；**当前工程未安装 NVIDIA Unity 模块，`DLSSPass` 无 SR 设备（`m_Device=null`，`DLSSDetected` 初始为 false），本会话没有真实 SR 帧执行**，因此不把本次结果写成真实 SR↔RR 双执行往返 PASS。既有 Variant 工程真实 SR 证据（`B1-SR`，输入 320×240 → 输出 640×480）仍作为独立前置证据保留。冻结阈值/ROI/水印/原始画面未改，未修改生产接线。

## 会话与证据

- 证据目录 `E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2/`（会话 `6441e32885884b76b715db35ca272ad8`；[Command.txt](file:///E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2/Command.txt)、[Env.txt](file:///E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2/Env.txt)、[SrMutual.xml](file:///E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2/SrMutual.xml)、[Control.xml](file:///E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2/Control.xml)、[SdkStop.xml](file:///E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2/SdkStop.xml)、[FirstRR.xml](file:///E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2/FirstRR.xml)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2/Evidence.sha256)、[Protected.before.sha256](file:///E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2/Protected.before.sha256) / [Protected.after.sha256](file:///E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2/Protected.after.sha256)）。
- 运行参数：`-force-d3d12 -force-d3d12-debug -glxRRLocalEditorHost -glxRRLiveEvaluation -glxRRB2Capture -glxRRSrMutual -glxRRReleaseInfoQueueProbe -executeMethod GlxRREditorHostControl.Start`。
- 预算/规模：单会话 45 相机帧 / 3 次真实 RR evaluate 全 `Success`（`static` 2 + `srreturn` 1）、3 次 capture；无 DRS/固定 640×360 输出；失败尝试 `RR-B3SrMutual-20261227-1/` 保留（未强制能力探针，结果 `DLSSDetected=false`，仅作对照，不计 PASS）。
- 受保护文件 6/6 校验一致；D3D12 InfoQueue 4 个窗口（allocation ticket 3/4/5、retirement ticket 6）全部 `observedCorruption=0 observedError=0 observed708=0`，`Editor.log` 无 Error 527 / `severity=Error`；RELEASE ticket 6 lastWork 167 → target 178 / completed 179 精确 ACK；SDK shutdown `0`、Present restore `0`、`unloadResult=1`（`nvngx_dlssd.dll` 驻留，已知 PARTIAL 延后项），`Control.xml` 的 `Incomplete` 仅记录该已知卸载错误。

## 夹具与限制

- 验证驱动 `-glxRRSrMutual` 分支在 clone 的 HDRP asset 上打开动态分辨率与 DLSS SR 注入点（`enabled=true`、`enableDLSS=true`、`DLSSInjectionPoint=BeforePost`、`DLSSUseOptimalSettings=false`、`forceResolution=true`、`forcedPercentage=50`、`DynamicResolutionType.Software`），并打开 `HDAdditionalCameraData.allowDynamicResolution` / `allowDeepLearningSuperSampling`。
- `HDDynamicResolutionPlatformCapabilities.DLSSDetected` 初始为 `false`（当前项目 manifest 无 NVIDIA Unity 模块；`DLSSPass` 实例存在但 SR feature 未启用、设备为 `null`）。夹具通过反射调用 `ActivateDLSS()` 临时置真，用于单独检验 `SetupDLSSForCameraDataAndDynamicResHandler` / `IsDLSSEnabled()` / `m_DLSSPassEnabled` 的互斥门控。该置真只存在于验证驱动进程内，不改工程设置/资产/生产代码。
- 因无真实 SR 设备，本会话 SR 阶段只证明门控选中 `IsDLSSEnabled=true` 与 `m_DLSSPassEnabled=true`，不证明 SR 实际输出；真实 SR 渲染仍引用既有 `E:/DLSSRR-Evidence/B1-SR/Run-20261222-221447-771/SR-PlayMode.xml`（Variant 工程）。

## 往返门控实测（`SrMutual.xml` 的 `srMutualState`）

| 阶段 | requestedMode | RR candidate | cameraCanRenderDLSS | IsDLSSEnabled | IsDLSSRREnabled | m_DLSSPassEnabled | evaluateCalls |
|---|---|---|---|---|---|---|---|
| `rr-registration` | RayReconstruction | true | false | false | false | false | 0 |
| `rr-warmup`（2 次） | RayReconstruction | true | false | false | false | false | 0 |
| `rr-static`（2 帧真实 evaluate） | RayReconstruction | true | false | false | false | false | 0 → 2 |
| `sr-1` / `sr-2`（关闭 RR） | Off | false | true | true | false | true | 2 / 2 |
| `rr-warmup`（返回 RR） | RayReconstruction | true | true | false | false | false | 2 |
| `rr-srreturn`（第 3 次真实 evaluate） | RayReconstruction | true | true | false | false | false | 2 → 3 |
| `sr-after-return` | Off | false | true | true | false | true | 3 |

- 关键互斥断言：SR 阶段把 `cameraCanRenderDLSS` 置为 `true` 后，切回 RR 的预热与真实 evaluate 帧中 `cameraCanRenderDLSS` 仍保留 `true`，但 `RRRequestedCandidate=true` 使 `IsDLSSEnabled()` 返回 `false`、`m_DLSSPassEnabled=false`，SR 注入不再执行；`rr-srreturn` 的真实 RR evaluate `sdkImageVerified=true`（`submittedReset=true`），随后切回 Off 时门控恢复为 `IsDLSSEnabled=true` / `m_DLSSPassEnabled=true`，全程 `evaluateCalls` 不在 SR 阶段增长。
- 真实 RR 三次 evaluate：`static` 序号 0/1 与 `srreturn` 序号 0 全部 `sdkImageVerified=true`、`actualExposure=0.208333328`；reset 模式 `true/false/true`；RELEASE lastWork=167（等于最后一次 evaluate target）→ target 178 / completed 179。

## 离线审计

- 脚本：[Verify-SrMutual.py](Verify-SrMutual.py)（stdlib-only，只读证据目录）。
- 命令：`python validation/B3/Verify-SrMutual.py --evidence E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2 --json validation/B3/SrMutualAudit.json --txt validation/B3/SrMutualAudit.txt`
- 结果：**全部检查通过，`verdict=PASS`**；产出 [SrMutualAudit.json](SrMutualAudit.json) / [SrMutualAudit.txt](SrMutualAudit.txt)。`scope` 明确记录仅门控往返、无真实 SR 设备。

## 范围与未覆盖

- 本切片只补 Hard Gate 6 的“active RR 帧无 SR 注入 + 关闭 RR 后 SR 门控恢复 + 再切回 RR”门控往返证据；**不代表真实 SR 与 RR 两端都实际出帧的往返矩阵通过**。
- Hard Gate 6 仍为 **PARTIAL**：需要带 NVIDIA Unity 模块（或把 SR Variant 工程与 RR 生产路径合并）的会话完成真实 SR → RR → SR 输出/画面往返，不含于本轮范围；当前工程 manifest 无 NVIDIA Unity 模块是实测限制。
- 其余 B3 缺口（active RR resize/rebuild、真实 evaluate 失败 fallback/latch、SSS/Forward、T11/T12）见 [Summary.md](Summary.md)。

# 02-DLSS_RR-Integration 任务实施计划

**2026-12-28 当前口径更新：** Owner 已批准简化方案：DLSS-RR 现由 pipeline asset（`allowDLSSRayReconstruction` / `allowDLSSRRPresent` / `dlssRRRenderScale` / `dlssRRPreset`）直接驱动 Editor Play Mode 与 Windows Standalone Player；观察窗降级为独立 Debug EditorWindow；移除 RR 生产门控、内容认证与签名前置（见 [DESIGN 2026-12-28 增补](DESIGN.md#2026-12-28-owner-approved-production-host-simplification当前生效)）。本页下方及 PLAN/02 历史文档中“普通宿主保持关闭 / 生产默认关闭 / Player 仅显式 opt-in / 认证签名前置 / 必须专用 Editor 路径”等描述均为 2026-12-27 及以前的旧口径，现已被本条取代。历史 R5b/D10/ B2/B3 的 FAIL/NOT PASSED 判定与旧宿主证据保留不变；**P0 最小真实首帧闭环（Editor LocalAcceptance 与 Windows Standalone Player 非 Development 构建）已于 2026-12-28 实跑通过并封存**，见 [NewHostP0-Acceptance](../validation/B2/NewHostP0-Acceptance.md)；**P1 配置矩阵（optimal/固定 scale、Default/D/E/F、Present 拒绝、CLI 优先级、Inspector 序列化路径）、受控管线资产 Release Player 与独立 Debug EditorWindow 实跑也已通过并封存**，见 [NewHostP1-Acceptance](../validation/B2/NewHostP1-Acceptance.md)；新宿主防御/失败路径、SR 真实设备互斥、可选 profile 兼容、Player 性能定量、厂商支持与发布/再分发许可仍未建立，待补验收见 [HANDOFF 2026-12-28 验收缺口](HANDOFF.md#2026-12-28-新宿主验收缺口尚未实跑)。

**2026-12-29 新宿主生命周期验收：** 按 [Run04](../validation/B2/RunSummary.md#rr-lifecycle-2026-12-29) 关闭本机 Windows D3D12 Editor 的在途退出后重进 Play、active RR 连续两次 resize、暂停中停止 RR 宿主、停止后 RR 资源归还四项。设备失效回归只关闭 WARP 软移除/模拟世代失效和 DRED 查询链路；物理设备移除与非空 DRED、禁用 domain reload 的 Explicit 用例、真机 SR↔RR 双向出帧、同版本 Player 生命周期和长稳资源趋势仍待补证。下方 resize/模式切换缺口是旧构建或正式 Gate 7 口径，不覆盖本机已通过项；正式 R5b/D10、B2/B3 判定不改。

**历史进度（2026-12-27 及以前）：B1 PASS（本机开发范围）；[B2 NOT PASSED](../validation/B2/Summary.md)。** 专用 Editor 已取得真实 RR 首帧，但正式 R5b/D10 未通过 C-VAL-01 item 8。普通 Editor 自动曝光的 LocalPass 只覆盖运行链路。**本机 Development Player 开发宿主（2026-12-27）**已按 DESIGN 扩展裁决接通生产宿主 ABI 与 Player 后端，显式启动 `-glxRRPlayerHost -glxRRMode=RayReconstruction -force-d3d12-debug` 实测注册、首帧与连续 1370 RR 帧并完成退出清理；无 opt-in 保持 Classic。该结果仅本机开发验证，不进入 Release/再分发，不改变 B2/R5b/D10 与生产默认门禁。**B3 真实证据已补齐一轮**：R5b/D10 `0xC0` 会话真实 evaluate 0 D3D12 错误但仍 item 8 FAIL；B2 单会话三路采集完成但 item 1 PASS、item 2/3 FAIL、item 5 透明贡献受控子项 PASS，固定透明粒子探针另行补测 PASS（[Item5Particles.md](../validation/B3/Item5Particles.md)，12 粒子、coverage 4/4 PASS、78/78 审计；SSS/通用 Forward 未测）；**根因诊断（2026-12-27 追加）**已定位上述亮度比/运动/Laplacian FAIL 来自锁定开发版 SDK 绘制在 RR 输出的 544×13 授权水印（7,072 px = 3.0694%，见 [B3 RootCause-Watermark](../validation/B3/RootCause-Watermark.md)），生产路径框外无曝光/色调映射/guide 缺陷，冻结全帧判定仍 FAIL 且 PASS 复验需正式授权生产版 SDK（本轮范围外）；详见 [B3 Summary](../validation/B3/Summary.md)。正式复验与后续验收顺序见 [HANDOFF](HANDOFF.md#恢复执行清单不是启动授权)。

**B3 验收推进（2026-12-27，基线 `1109b3b`）：** [B3 状态表](../validation/B3/Summary.md)已归档当前通过/FAIL/PARTIAL 与证据路径；真实会话 R5b/D10 `0xC0`（`a73cc5e1…`，112 帧/8 evaluate）已消除旧 D3D12 Error 527 且自动帧间 0.252% 达标，但 item 8 亮度比 0.9713–0.9717 / 0.9612–0.9630 仍 FAIL；B2 单会话（`2f890f88…`，756/2100 帧、180/700 evaluate）已完成三路同会话采集并测得 item 1 PASS、item 2/3 FAIL（MAD ~2.93%、Laplacian 比 35–43）、补充静态曝光比 FAIL；item 5 透明贡献受控子项已另行补测 PASS（[Item5.md](../validation/B3/Item5.md)，面积差 0.0、保留率 1.0），固定透明粒子探针已另行补测 PASS（[Item5Particles.md](../validation/B3/Item5Particles.md)，12 粒子、coverage 4/4 PASS、新增 6,030–6,120 px、78/78 审计；SSS/通用 Forward 仍未测）；当前构建 resize/重建控制已另行完成（[ResizeRebuild.md](../validation/B3/ResizeRebuild.md)，640×360→768×432、generation 1→2、sdkReset=1、0 evaluate；active RR 连续 evaluate 下 resize/模式切换仍缺；[ResizeLiveAttempt.md](../validation/B3/ResizeLiveAttempt.md) 已实测 active RR resize 触发 preflight 拒绝 `RR resource descriptors not validated.`、fail-closed 但无自动重建，40/40 失败尝试审计保留，Gate 7 维持 PARTIAL）；移动刚体真实 RR 与运行时 MV/jitter 日志已另开单 RR lane 会话 `0d93eaf2…` 补齐（[RigidLive.md](../validation/B3/RigidLive.md)，108 帧/60 evaluate、0 fallback、60 个 InfoQueue 窗口全 0、RELEASE/ACK 精确、295/295 离线审计 PASS；T8 因冻结 item 2/3 FAIL 仍 FAIL）；T12 已由 PerfCapture 会话 `f0b8c552…` 补 Editor 补充稳态测量（Classic 1000 帧 + RR 700 真实 evaluate、1798/2100 帧、700 个 InfoQueue 窗口全 0、RELEASE/ACK 精确、`Perf.csv`/`PerfCaptureAudit` 49/49 PASS，[Perf.md](../validation/B3/Perf.md)），仍 **PARTIAL**; DoF+独立 UI 顺序受控会话 `0b57d6a7…` 已补 active RR 正例（[DofUi.md](../validation/B3/DofUi.md)，67 帧/2 evaluate、DoF 在 RR 后、UI 不入输入、640×360 输出、124/124 离线审计 PASS），Hard Gate 2/T10 更新为受控 Editor active RR 切片 PASS（非 Player/非隔离 GPU 计时、无 SR、RR 未到 1000 个已评估帧、GC/显存口径未全满足）；三路对照与离线验证器 16/16、33/33、新证据清单 97/97 与 1,658/1,658、提交卫生预检查通过；**B3 总体仍 NOT PASSED**，B4 未启动。本轮只补证据与状态表，不重做接线、不改冻结口径。**根因诊断（2026-12-27 追加）**：[RootCause-Watermark.md](../validation/B3/RootCause-Watermark.md) 与 [Diagnose-Watermark.py](../validation/B3/Diagnose-Watermark.py) 复算证明 R5b item 8 与 B2 item 2/3 的 FAIL 均来自锁定开发版 SDK 水印（544×13、7,072 px = 3.0694%；已在 `NativeOutput` 内并逐位传递到 Final）；排除框后固定/自动亮度比 0.99989–1.00022 / 0.98365–0.98562、运动 MAD ≈0.001、Laplacian 比 0.51–0.72、遮挡解除 |ΔY|>0.10 峰值 0.05%。原生产接线/阈值/ROI/水印/原始帧未改，原 FAIL 保留；在锁定开发版 + App ID 0 范围内不新开会话重复同源结果、不伪造 PASS。 DoF+独立 UI 顺序受控会话 `0b57d6a7…` 已补 active RR 正例（[DofUi.md](../validation/B3/DofUi.md)）；RR/SR 互斥门控往返探针 `6441e328…` 已补受控切片（[SrMutual.md](../validation/B3/SrMutual.md)，45 帧/3 真实 RR evaluate、门控往返、44/44 离线审计 PASS；当前工程无真实 SR 设备，Gate 6 仍 PARTIAL）。 item 5 固定 HDRP/Lit SSS 探针会话 `f8eba501…` 已补同帧三路贡献 mask（[Item5Sss.md](../validation/B3/Item5Sss.md)，冻结 coverage 4/4 PASS、90/90 离线审计 PASS；通用 Forward/StackLit/LayeredLit 仍缺，T9 保持 PARTIAL）。 T12 1000 RR evaluate 尝试 `2cbefdc6…` 被冻结 B2 700 evaluate 上限拦截（[PerfSteady1000Attempt.md](../validation/B3/PerfSteady1000Attempt.md)，21/21 失败尝试审计），T12 仍 PARTIAL。 T11 Player Present1 定量已补（[PlayerQuant.md](../validation/B3/PlayerQuant.md)，7/7 PASS，仅节奏/CPU 时长；T11 仍 PARTIAL）。 Player 退出内存快照已补（[PlayerMemory.md](../validation/B3/PlayerMemory.md)，8/8 检查、verdict PARTIAL：111,003 B 标签快照，无逐帧序列；T11/T12 仍 PARTIAL）。 证据清单可复算校验已补（[Verify-EvidenceHashes.py](../validation/B3/Verify-EvidenceHashes.py)，220/220 一致，PASS）。 既有 PerfCapture 内存尾部离线分析已补（[PerfMemory.md](../validation/B3/PerfMemory.md)，verdict PARTIAL：gcAlloc 0/显存尾部稳定但 monoUsed 两 lane 仍增长、Classic 每帧高于 RR，未证实无泄漏；T12 仍 PARTIAL）。 Active RR resize 探针失败留档已补（[ResizeLiveAttempt.md](../validation/B3/ResizeLiveAttempt.md)，会话 `07e4de98…`：640×360 成功一次 evaluate 后切 768×432 被 preflight 拒绝，fail-closed 无自动重建/reset，[Verify-ResizeLiveAttempt.py](../validation/B3/Verify-ResizeLiveAttempt.py) 40/40 审计、`verdict=ACTIVE_RESIZE_REJECTED_NO_AUTO_REBUILD`；临时分支已回退，Gate 7 维持 PARTIAL）。 Active RR cut/reset 受控探针已补（[CutLive.md](../validation/B3/CutLive.md)，会话 `ff48468e…`：mid-run HDRP reset 输入后下一票 `reset=true` 并成功、随后恢复 `reset=false`，63 帧/5 真实 evaluate 全 Success、RELEASE/ACK 精确、InfoQueue 全 0，[Verify-CutLive.py](../validation/B3/Verify-CutLive.py) 46/46 审计、`verdict=CUT_RESET_ACTIVE_RR_PASS`；临时分支已回退，仅受控 slice，真实场景 cut/pose 改变与 active resize 自动重建仍缺；2026-12-27 追加 [PoseCutLive.md](../validation/B3/PoseCutLive.md)（会话 `22d98bd5…`，active RR 中真实改变相机位置/旋转并触发 HDRP reset，下一票 `reset=true` 且 `sdkImageVerified=true`，64 帧/5 真实 evaluate 全 Success、RELEASE/ACK 精确、InfoQueue 全 0、[Verify-PoseCutLive.py](../validation/B3/Verify-PoseCutLive.py) 48/48 审计、`verdict=POSE_CUT_ACTIVE_RR_PASS`，临时分支已回退；仅受控真实相机 pose slice，完整场景/对象 state cut 与 active resize 自动重建仍缺，Gate 7 维持 PARTIAL）。

**2026-12-27 追加 Coverage reject→Classic→RR 受控探针：** 会话 `c5a7ea0c…` 在 `E:/DLSSRR-Evidence/RR-B3CoverageRejectLive-20261227-4/` 完成 66 帧/6 次真实 evaluate 全 Success；受控将 `StackLit` 加入 profile 声明后，下一 RR 请求被 coverage preflight 以 `Unsupported RR renderable classes: StackLit` 拒绝（`ActiveMode=Off`/`Availability=Unsupported`/`NotSubmitted`、evaluate/guard/input 增量 0、Classic 921,600 字节非空且哈希与 capture raw 一致），恢复 profile 后下一票真实 RR 成功（`evaluateDelta=1`）；RELEASE ticket 9 lastWork 266→273/274 精确 ACK、InfoQueue 全 0、清单 14/14、shutdown 0/Present restore 0、`unloadResult=1`；[CoverageRejectLive.md](../validation/B3/CoverageRejectLive.md) / [Verify-CoverageRejectLive.py](../validation/B3/Verify-CoverageRejectLive.py) 54/54 审计 PASS（`verdict=COVERAGE_REJECT_CLASSIC_PASS`），临时 `-glxRRCoverageRejectLive` 分支与 staged `Assets/Editor` 已回退/清理。仅受控 coverage gate 路径证据，不替代真实 Forward/StackLit/LayeredLit 材质覆盖，T9/Gate 10 维持 PARTIAL；不改冻结阈值/ROI/水印/原始证据，B3 总体仍 NOT PASSED。

**2026-12-27 追加 Active RR 真实 evaluate 失败 fallback/latch 探针：** 会话 `dd815141…` 在 `E:/DLSSRR-Evidence/RR-B3FailEvalLive-20261227-1/` 完成 41 帧/2 真实 evaluate（首票 Success，第二票真实 SDK 失败 `sdkResult=26`/failure 6/SpatialFallback），失败帧 `Fallback==NativeOutput==BeforePost==PostChainInput` 逐位进实际 Uber，失败回执报告 service 后下一帧 `guardCalls=0`/evaluate 不增并锁存 `Off/Faulted/SpatialFallback`（FailureCode 6）；RELEASE ticket 5 lastWork 156→167/168 精确 ACK、3 个 InfoQueue 窗口全 0、shutdown 0/Present restore 0、`unloadResult=1`；[FailEvalLive.md](../validation/B3/FailEvalLive.md) / [Verify-FailEvalLive.py](../validation/B3/Verify-FailEvalLive.py) 79/79 审计 PASS（`verdict=REAL_EVALUATE_FALLBACK_LATCH_LIVE_PASS`）；临时 native 注入与 staged `Assets/Editor` 已回退/清理，生产 DLL 已恢复。受控真实失败 slice，生产宿主仍对失败回执抛异常，Gate 5/Gate 10 维持 PARTIAL，不改冻结口径、B3 总体仍 NOT PASSED。

历史 W2a P0–P2 补充：[单 lobe StackLit 混合诊断](../validation/evidence/V5/Run-01/Summary.md) 通过 RTX D3D12 正／负例；[Sponza 候选清单](../validation/B2/WP-G/G8-GuideContract.md#sponza-候选内容盘点w2a) 对上 217 个槽位；[Opaque Alpha Cutout](../validation/evidence/V5/Run-02/Fixed01.xml) 通过 Deferred/Forward 两条路径的可见区域、镂空和背景对照。G2/G8 生产内容认证、生产资源交接、V4a/V4b 仍开放。[阴影采样复测](../validation/B2/WP-B/B7-Sampling.md#方向光点光聚光-soft-shadow-方向采样) 关闭三个夹具的旧周期问题；[RTAO/RTSSS 发射点实测](../validation/B2/WP-B/B7-Sampling.md#rtao-与-rtsss-发射点随机输入) 修复了这对效果的共享输入和旧周期。其它跨效果组合仍开放。B6 的历史 SSGI 和面光路径等待 DESIGN 审查，不扩大 B5。N3 仍未运行。

**基线：rev6（2026-12-22）；B0 owner 已签收；W0.5 skeleton、HDRP Editor camera color format measurement（`B10G11R11_UFloatPack32`）、Streamline v2.14.16 SDK/许可证据、开发限定 NGX App ID 0 范围均已记录；SDK-independent N0 probe 在 Editor 与 StandaloneWindows64 Development Player 均通过 2/2；official signed development SL-diagnostic 在更新后的 driver `595.97` 上于 Editor/Player 均通过 1/1，所有 API 结果码为 0 且 D3D12 supported，Editor NGX log 无 RR2 driver-floor disablement。完整 N0 对本机 owner-approved development scope PASS；production runtime 对 temporary App ID 0 的拒绝保留为历史证据；没有调用 `slEvaluateFeature(kFeatureDLSS_RR)`。按阶段门进入 N1/W1；N2/W2 仍需后续 Barrier 验收。** Streamline SDK/DLL 证据、许可范围、App ID 范围、运行命令与原始结果见 `validation/B0/Environment.md` 和 `validation/B1/N0/Report.md`；项目未实现 RR 渲染行为。本文来自 [DESIGN.md](DESIGN.md) 与 [research.md](research.md)，只定义“怎么拆、谁负责、何时合并（Barrier）、怎么验收、何时停止”。**契约（C-ABI-01、C-STATE-01、C-MODE-01、C-ORD-01、C-RT-01..10、C-JIT-01、C-FAIL-01、C-VAL-01 等）只在 DESIGN §0.1 的 `C-*` 定义处定义；本文只引用 ID，不复述/重排；如冲突以 DESIGN 为准。** 任何接口变更必须先由集成者更新 DESIGN 并通知同波次任务。

---

## 1. 实施主线

```text
W0 文档/事实/契约草案完成
  ▼ Barrier B0（集成者审查；owner 指令授权本次文档复核/提交）
W0.5 集成者建骨架并冻结 C0 Contracts；冻结已确认的本地许可/App ID 范围和最终 runtime 路径/组件集，记录 Unity/RTX/test 环境；兼容性与 Editor/Player applicability 由后续 N0 运行证据确认
  ▼
W1a Native N0 preparation（WP-N，不含 Streamline header/link/API） || 其他 WP 并行准备 mock/不依赖 Native 的任务
  ▼ C-ENV-01 全部关闭后，集成者在 Unity 2022.3.62f1 + D3D12 环境执行 N0 runtime；通过才启动 N1
W1b 并行准备：Native N1（仅 N0 runtime pass 后启动） || facade+SR（C1/C2） | Bypass+门控（B1-B5/B8） | Guide（G0/G1；G3a contract/mock） | Runtime（R0/R2a/R1a/R5a）
  ▼ Barrier B1：编译 + EditMode + SR/Classic 回归 + mock RR + N0/N1 结论审查
W2a 合约/mock 并行：Native N2/N3 ABI | RR facade fake adapter（C3） | Guide G2/G4-G8 + G3b | B6 + B7a sampling audit | Runtime R2b/R3/R4a/R6a/V1-V4a；N2 ABI 就绪后 R1b
  ▼ W2b 受依赖接入：N4 完成 → C3 real/C4、R4b/R6b；随后接 B7b reset/history integration（C4→R4b/B7b，C3 real→R6b）
  ▼ W2.5 顺序：R5a 契约冻结 → C5 → V4b/G8 guide gate → R5b 最小真实 RR evaluate 曝光验证
  ▼ Barrier B2：RTX 真机最小 RR 帧 + guide 契约 + MVP hard gates 初验
W3 集成/验证：任务 V5–任务 V9（视觉/运动/回退/Player/性能）+ 修复 + UI + 覆盖缺口分类
  ▼ Barrier B3：RR MVP 验收
W4 收尾/可选增强：Phase2（TransparencyLayer/Quality RTR hit/XR 等，另批） + 清理/审查/证据归档
  ▼ Barrier B4：最终冻结
```

四条不可协商的边界：

- `Glx.DLSSRR.Native` 不得被 HDRP 直接引用；HDRP 只依赖 `Glx.DLSSRR.Contracts`。
- RR active 时不得运行 HDRP 经典光追降噪器或 DLSS-SR；RR off 时必须能无痛回到原路径。
- 状态/回退/失败语义以 C-STATE-01、C-FAIL-01 为准（Requested/Active/Availability/Outcome 分离，route-selected 不得报告为 RR 成功）；三模式 pass 开关以 C-MODE-01 为准。
- 任何“先跑起来”的捷径若违反 guide 完整性、current-frame fresh noisy、无 DRS、DOF/UI 顺序，直接判失败，不降门槛。

---

## 2. 任务分解

### 2.1 WS-N：Native Plugin / Streamline 桥（所有者：WP-N）

| 任务 | 交付物（落点） | 依赖 | 验收要点 |
|---|---|---|---|
| **N0 Native 启动/命令流 spike** | WP-N 提交 SDK-independent 的 `Native/spike/**` harness/执行步骤/报告模板；集成者先运行并单独归档 probe 子证据，再在 C-ENV-01 的 SL-diagnostic 文件集/许可/App ID 门关闭后运行 Editor/Player SL-diagnostic 并把分层结果归档到 `validation/B1/N0/Report.md` | W0.5 冻结 harness；SL-diagnostic runtime 依赖环境门 | WP-N 可在 SDK/App ID 门关闭前准备 no-op/copy harness，但不得 include/link Streamline 或调用任何 Streamline API；probe 子证据不得替代 SL-diagnostic N0。SL-diagnostic N0 由集成者检查 `slInit` 早期加载候选、`slSetD3DDevice`/support/requirements/version、device/queue/command list、`IssuePluginEventAndData` 中 no-op/copy+restore、Editor/Player 差异、返回码/验证层结果。两层 N0 都不执行 `slEvaluateFeature(kFeatureDLSS_RR)`。通过/失败由集成者签字；**完整 runtime N0 通过前不启动 N1/N2** |
| **N1 SDK 接入与能力查询** | `Glx.DLSSRR.Native` 工程（CMake/MSBuild）、`glx_rr_init/shutdown/set_d3d12_device/query_support`；C ABI 头文件；版本/构建脚本 | N0、W0.5 | 锁定的 Streamline SDK 路径/版本/许可记录；支持查询区分 OS/驱动/GPU/插件缺失；`DllNotFound`/失败可回退；不在仓库提交 NDA/dev DLL 或 SDK 全量源码 |
| **N2 Viewport/Options/OptimalSettings** | Native `create/update/destroy_viewport`、`get_optimal_settings`、`get_state`；`DLSSDOptions` 映射（HDR/mode/preset/preExposure/exposureScale/normalRoughnessMode/worldToCameraView/cameraViewToWorld）；矩阵 row-major 校正 | N1 | 与 `sl_dlss_d.h` 字段一致；`colorBuffersHDR=true` 硬校验；`get_optimal_settings` 返回值与 `slDLSSDGetOptimalSettings` 结果逐字段一致（误差 0），无效 output/mode 返回非 OK 且不产生 0 尺寸；state VRAM 可读；模式/预设/resolution 变更重建次数=1 |
| **N3 Native synthetic-resource smoke evaluate / Tag / Constants / Restore** | Native frame 队列 + `IssuePluginEvent` 渲染回调；以合成但格式/尺寸/内容均有效的测试资源调用 `slGetNewFrameToken`/`slSetConstants`/`slDLSSDSetOptions`/`slSetTagForFrame`/`slEvaluateFeature(kFeatureDLSS_RR)`；验证 evaluate 后 command list 状态恢复 + Unity 全局重绑 | N2 | **N3 是 Native API/command-stream smoke，不是 HDRP 生产链路验收**；同一 frame token/viewport，资源生命周期/格式合法，evaluate 和后续 Unity pass 无崩溃/花屏/NaN，状态恢复与 fallback 可观测。首次 production/HDRP RR evaluate 另由 W2.5 R5b 在 V4a/V4b 与 G8 guide gate 通过后执行曝光验证；B2 再做完整 MVP 首验与 Hard Gates。 |
| **N4 Native 队列与生命周期** | Native submission id/ring、render event 消费、frame token、viewport 生命周期；日志、错误码、XML/fence/回执/退出轨迹 | N3 | **2026-12-23 隔离范围 PASS（证据见 [B2 Summary](../validation/B2/Summary.md#L22) 与 [HANDOFF](HANDOFF.md#L9)；生产门禁仍关闭）**；[C-LIFE-01](DESIGN.md#L526) / [C-ORD-01](DESIGN.md#L920) 已签收且无跨线程悬空数据；实际 Unity 中至少两帧同时未达各自 fence，票据/token/世代不错配；相机销毁和测试 SRP 重建均须验证旧世代停收、排空、实际 fence、匹配 RELEASE、RTHandle 退役后才启用新世代；全部退役后才正常 `slShutdown`。永久无回执、活跃票据遇域卸载/设备丢失、不支持环境均须有负例；Unity 和 WARP/模拟证据分列。托管 P/Invoke wrapper 由 WP-R 的 R0/R2b 负责，WP-N 不改 Runtime C# |
| **N5 诊断/VRAM/打包** | `GetLastError`/日志、VRAM 读取、dev/release DLL 区分、插件目录/署名校验与构建说明；WP-N 提供 DLL/SDK 组件名称、版本、hash 与许可来源清单；集成者/许可 owner 在 W0.5 确认 canonical notices 文件路径，默认 `Assets/Plugins/Glx.DLSSRR/THIRD-PARTY-NOTICES.txt` | N4、R2b | 发布路径不包含 dev DLL；插件缺失/签名不合法明确日志；构建可复现；日志可定位 sl::Result；B4 前 notices/版本/hash/release DLL 清单与发布检查结果经 owner 确认 |

### 2.2 WS-C：双模式 DLSSPass（所有者：WP-C；C0 Contracts 行由集成者执行，见文件所有权矩阵）

| 任务 | 交付物（落点） | 依赖 | 验收要点 |
|---|---|---|---|
| **C0 Contracts 冻结（owner：集成者）** | `Assets/Plugins/Glx.DLSSRR/Runtime/Contracts/Glx.DLSSRR.Contracts.asmdef` 及 DTO/接口/状态注册表：`RequestedMode`/`ActiveMode`/`Availability`、`ExecutionOutcome`、`Revision`、failure code/reason、frame/submission id、Native render-event ticket（callback/eventId/submissionId/frameIndex）、viewport command、`IDlssRRRuntimeService`、`IDlssRRBackend`、`DlssRRViewportDesc`/`DlssRRFrameSubmission`、resource semantic/format/state/lifecycle、content profile snapshot + current-frame guide coverage report | B0 | 无 HDRP/Unity 渲染内部类型依赖；纯逻辑可 EditMode 测试；HDRP 仅引用 RuntimeService，不直接调用 Backend；backend enqueue 与 GPU completion 状态分离；接口变更需集成者签收；命名全仓一致 |
| **C1 DLSSPass facade 拆分** | `DLSSPass.cs`（facade + 公共资源 helper）拆出 `DLSSPass.SR.cs`（原 `NVIDIA.DLSSContext` 逻辑等价迁移）、`DLSSPass.RR.cs`（stub/接口对接）、共用 `CameraState`/`ViewStateBase`；`DLSSPass.SetupFeatures/Create` 分能力 | C0 | facade 与 SR 迁移可编译；无 RR 能力时门面仍可建；`ENABLE_NVIDIA_MODULE` 开/关编译零错误；SR/Classic 回归签收由依赖 C1 的 C2/V2 完成，不作为 C1 前置或验收依赖 |
| **C2 SR 回归锁** | 现有 SR 相关 EditMode/PlayMode 测试基线；模式切换不破坏 SR context；SR 注入点/DRS/sharpness/bias mask 行为 | C1 | 基线设备/资产下 SR 路径测试通过；RR 关闭时日志/行为不变；后续所有波次跑回归 |
| **C3 RR 后端接入 + final preflight** | `DLSSPass.RR.cs` 只调用 Contracts 的 `IDlssRRRuntimeService`；W2a 在集成者 W0.5 提供的 `HDRenderPipeline.RRDispatch.cs` 签名 stub 上实现 fake/profile final preflight，W2b 在 N4/G3b 后接真实 backend；提交 frame constants/options/resources descriptor、viewport event ticket、frame result polling；view 生命周期与 reset | C1、B1 hook、N4（真实 backend）、G0、G3a/G3b、G2 coverage contract、R0 | final preflight 顺序/状态/失败语义按 C-STATE-01、C-ORD-01、C-COV-01、C-FAIL-01；仅 preflight 通过才选 ActiveMode=RR；D3D12 state/order validation error=0；失败不执行 SR |
| **C4 模式切换/固定分辨率/回退** | `DLSSPass` + HDRP 协作：SR↔RR↔Off 重建释放顺序；RR 固定输入尺寸、无动态 DRS；`mode=eOff` vs release；相机销毁/管线重建清理；AA/TAA 关闭联动；rebuild 按 C-LIFE-01 flush → RELEASE → CREATE → ALLOCATE → EVALUATE（不用 Update） | C3、B1、R1b | 切换不混用 history/feature；关闭后经典/SR 恢复；resize/分辨率变化触发 flush + rebuild + reset，旧资源在新 EVALUATE 前不被复用；不出现 SR+RR 双跑 |
| **C5 PostProcess 注入与 DOF/UI 顺序** | `HDRenderPipeline.PostProcess.cs`：`DoDLSSPasses` 按 mode 分流；RR 只 `BeforePost`，覆盖 asset `DLSSInjectionPoint` gate；`m_DLSSPassEnabled` 纳入 RR route；RR-only 环境仍创建 facade；跳过 SR `DoDLSSColorMaskPass`；阻止 AfterPost/FinalPass SR upsample 抢路径；实现 `BeforePostSpatialFallbackPass`，在 preflight failure 时接在经典 denoise 后将 pinned input 尺寸空间放大到 output；必须接入 `RenderPostProcess` 正常分支与 PostProcess/AA 均关闭分支，后一分支不依赖 StopNaNs/DynamicExposure；默认不进入 `stabilizeCoC` 的 SR `BeforePost` 专属分支（C-MODE-01 冻结）；验证 RR 后 DOF 输出分辨率/对齐，如需启用只能按 C-MODE-01 变更流程；不把既有 StopNaNsPass/DynamicExposurePass 并入 RRBeforePostPass render func。WP-C 调用 WP-G guide/coverage API，负责主线程 final preflight 后 `TryQueueViewportCommand`/`TryQueueFrame` ticket 准备与 input/fallbackColor prefill/evaluate callsite（`RRBeforePostPass` 单一 render func 只发 ticket/record commands，C-LIFE-01）；输出后切 `AfterDynamicResUpscale` | C4、R5a、G3b、G5、G6 | 门控/互斥/顺序断言符合 C-MODE-01 与 C-ORD-01；PostProcess disabled 时 preflight fail-closed；fallback copy 覆盖与 validation 按 C-FAIL-01/C-VAL-01 |

### 2.3 WS-B：HDRP Bypass / 相机门控（所有者：WP-B）

| 任务 | 交付物（落点） | 依赖 | 验收要点 |
|---|---|---|---|
| **B1 相机门控/分辨率/Jitter/AA** | `HDRenderPipeline.cs`（`SetupDLSS...` 邻接 early eligibility/fixed DRS；在 `Resize(hdCamera)` 后、`BeginPostProcessFrame` 前调用 W0.5 集成者建立的 `FinalizeRRPreflight(hdCamera, cullingResults)` stub；当前由 stub 恒返回 Off，C3 W2a 再实现 fake/profile 逻辑）、`HDCamera.cs`（`RRRequestedCandidate`、`IsDLSSRREnabled/IsAnyDLSSEnabled`、RequiresCameraJitter、`UpsampleSyncPoint()` 按 candidate 返回 BeforePost）、`HDAdditionalCameraData.cs`（仅必要字段）；不在无相机参数的 `RayTracingHalfResAllowed()` 内隐含 RR gate，调用方显式判定 | C0、W0.5 | W1 stub 恒返回 Off 保证可编译且不旁路；B1 验证 callsite 次序、early candidate/尺寸 pin、SR/Classic 回归；final preflight 功能测试由 C3 fake 补齐；`actualWidth/Height == optimal`（误差 0）、DRS 动态百分比变化次数=0、PathTracing/XR/次级相机回退断言通过（状态语义 C-STATE-01，开关 C-MODE-01，jitter C-JIT-01） |
| **B2 RTAO 旁路** | `HDRenderPipeline.RaytracingAmbientOcclusion.cs`：`RenderRTAO` 在 RR active 时跳过 `DenoiseAO`，保留 `ComposeAO` | B1 | RR active 时 raw AO 进入光照；不调用 temporal/diffuse/history propagate；RR off 完全恢复原路径；测试/日志可确认 bypass 状态 |
| **B3 RTGI 旁路** | `HDRenderPipeline.RaytracingIndirectDiffuse.cs`：Performance 强制 fullres、跳过 `UpscaleRTGI` 与 `DenoiseRTGI`，返回 `DeferredLightingRT` 的 `lightingBuffer`；Quality 跳过 `DenoiseRTGI`（走 raw） | B1 | 不能只跳 `DenoiseRTGI` 保留 `UpscaleRTGI`；RR active 时无 HDTemporalFilter/HDDiffuseDenoiser；raw HDR 结果进入 DeferredLighting；RR off 回归 |
| **B4 RTR 旁路 + fullres** | `HDRenderPipeline.RaytracingReflection.cs`：Performance RR active 时跳过 `DenoiseReflection`、跳过 `UpscaleRTR`、强制 fullres；保留 `AdjustWeightRTR`；transparent 路径策略记录。Quality RTR 在 MVP 无 hit-distance producer，永不进入 RR active：preflight 先判 `ActiveMode=Off`，Classic Quality RTR 原样执行 `DenoiseReflection`（不进入 RR bypass） | B1 | `AdjustWeightRTR` 不被误删；RR active 不产生半分辨率上采样；兼容 G4 后续 hit-distance 输出；Quality 无法出 hit distance 时 `ActiveMode=Off`、不跳过 `DenoiseReflection`、不伪造 guide |
| **B5 屏幕空间阴影旁路** | `HDRenderPipeline.ScreenSpaceShadowsDirectional.cs` / `HDRenderPipeline.ScreenSpaceShadowsPunctual.cs`：denoise 条件增加 `&& !rrActive`；保留 raw shadow + velocity/distance；仍执行 `WriteScreenSpaceShadow` | B1 | 方向光/点光/聚光软阴影 raw 进入 light loop；不调用 `Denoise*ScreenSpaceShadow`/history；RR off 保持原逻辑 |
| **B6 SSGI/SSR/其他效果审计** | 审计 SSGI、SSR、GTAO/contact shadows；在 Guide 租约前按 C-MODE-01 裁决历史 SSGI；归档 `validation/B2/WP-B/B6-Audit.md` | B1、G0 | 零 evaluate 覆盖 SSGI/DXR 回落冷暖帧、保留 Classic GI、独立 RTGI 不误拒；验证 SSR 禁用造成的反射/透明/coverage/fallback 影响，重新启用条件以 C-MODE-01 为准 |
| **B7a 采样/噪声审计** | W2a 审查 RT 采样（blue noise/DitheredTextureSet/半分辨率/jitter）并返回 audit；WP-B 返回 audit evidence，由集成者归档 Barrier 附属文件 `validation/B2/WP-B/B7-Sampling.md` | B2-B6、B8（W2a 前置中的 B1-B5/B8） | 按 DESIGN §5.4 采样约束；无 checkerboard/共享模板/半res 上采样污染；无自身/循环依赖 |
| **B7b 历史切换/重置集成** | W2b 在 C4/R4b 后接入 reset 触发（mode/camera/resolution/preset/guide）与经典/RR history 协调；WP-B 不改 C/G-owned 文件 | B7a、C4、R4b | reset 触发正确（C-STATE-01/§5.5）；切换后 HDRP 经典/RR history 不拖影；与 R4b/C4 单一触发源 |
| **B8 RTSSS temporal denoiser bypass** | `HDRenderPipeline.RaytracingSubsurfaceScattering.cs`：RR active 时 `TraceRTSSS -> CombineRTSSS` 保持，跳过 `DenoiseRTSSS`；WP-G G6 另负责普通/RT SSS 合成前后 guide capture 的调用点 | B1 | RTSSS raw 结果不经过 `HDTemporalFilter.Denoise`；RR off 恢复原路径；与 G6 SSS guide 的 producer/consumer 顺序一致 |

### 2.4 WS-G：Guide Resource 契约与生成（所有者：WP-G）

| 任务 | 交付物（落点） | 依赖 | 验收要点 |
|---|---|---|---|
| **G0 RR 持久资源与生命周期** | `Runtime/RenderPipeline/RR/RRGuideResources.cs`（RTHandle 分配/尺寸/格式/清理），RR `ViewResourceHandles`/`RRGuideResourceHandles`；与 RenderGraph `ImportTexture` 协作；native pointer 获取与资源描述 | C0、W0.5 | 尺寸变化/模式切换/管线销毁正确释放；资源在 evaluate 完成前不销毁；格式/分辨率/clear 值集中可查；无每帧 GC/重复分配 |
| **G1 GBuffer 解包 Guide Pack** | `Runtime/RenderPipeline/RR/RRGuideUnpack.compute`（或等价 pass）+ C# pass 包装：diffuse/specular albedo、normal+linear roughness（packed）、天空默认值；复用 HDRP `Lit.hlsl`/`NormalBuffer.hlsl` 解码语义 | G0、C0 | C-RT-05/06/07 逐字段 dump 匹配（默认值/格式/非线性/精度/分辨率；测试向量 perceptual 0.25/0.5/0.75）；GBuffer Standard/SSS/Anisotropy 解码用例通过；guide debug dump 文件完整可读 |
| **G2 Coverage report 与 Forward/特殊材质** | WP-G 按 C-COV-01 实现/生成 `DlssRRGuideCoverageReport` 与 `RRGuideCoverageBuilder`；Forward guide 优先 HDRP shader RR keyword MRT/mask 或同阶段独立 pass；覆盖清单（Lit/Unlit/ForwardOnly/Hair/Fabric/Eye/AxF/Decal）与缺口记录；Content profile 资产/绑定/registry 由 WP-R 实现 | G1、C0、R0、B1 callsite | 按 C-COV-01 fail-closed 用例全通过（缺 profile/未认证/动态内容未登记/unsupported class/producer 未 ready）；`CullingResults` 枚举验证结果写入报告；非 RR shader variants 回归通过；变体数量记录；G8/B3 实际 mask/coverage 验证 |
| **G3a 输入资源 descriptor/mock（W1）** | WP-G 冻结 `RRInputCapture` helper/resource descriptor 契约，提供 mock producer 与 depth/MV metadata；不改现有 RenderGraph/PostProcess 文件 | G0 contract、C0 | descriptor 包含 semantic/format/size/state/lifecycle；能供 C5/WP-V 编译和 fake 测试 |
| **G3b 输入资源 producer helper（W2）** | WP-G 在 `Runtime/RenderPipeline/RR/RRGuideResources.cs`/输入 helper 内实现 persistent input resource、depth/MV import/copy descriptor、reversed-Z/depthInverted、MV 单位/符号/jitter metadata（C-RT-01/03/04；copy 归零 `forceNoMotion` 哨兵 `x>1`）；**在 `HDRenderPipeline.RenderGraph.cs` 插入独立 depth/MV capture pass，精确调用点固定在 `RenderCustomPass(BeforePostProcess,310)` 之后、`RenderAfterPostProcessObjects(318)` 之前（即 `ResolveMotionVector(232-235)` → `RenderDistortion(273-277)` → `RenderCustomPass(BeforePostProcess,310)` → capture pass → `RenderPostProcess(320)`；显式 `ReadTexture` 最终 resolved depth/MV）；不写 PostProcess callsite**；BeforePost color input capture 由 C5 调用 helper | G3a、B1、R5a | helper 单测/fake 通过；RenderGraph capture pass 在 `RenderCustomPass(BeforePostProcess,310)` 之后、`RenderAfterPostProcessObjects(318)` 之前执行且依赖/顺序断言通过；descriptor 与 C-RT-01/03/04 一致、同相机/jitter、MV 哨兵归零用例、NaN 清理、format/resolution 记录、transient 不在 evaluate 前复用；BeforePost 边界集成结果由 C5/任务 V4 验证 |
| **G4 Specular Hit Distance（RTR）** | `HDRenderPipeline.RaytracingDeferredLightLoop.cs`（RR active 时暴露/写入持久 distanceBuffer 或输出）、`RRSpecularHitDistance.compute`（0/miss→MAX、命中保留 world distance）、RTR Performance 路径接入；Quality RTR 限制/输出方案文档化 | G0、B4 | 按 C-RT-08 dump 逐字段匹配（格式/默认值/world 距离/MAX）；Quality 无 producer 时按 C-MODE-01 回退；debug view/数值记录 |
| **G5 ColorBeforeTransparency Snapshot** | WP-G owns `HDRenderPipeline.RenderGraph.cs` producer：在 `RenderTransparency` 前捕获 `colorBuffer` 到同格式 persistent guide + resource descriptor；WP-C 只接收 handle bundle；透明/粒子场景验证 | G0、G3b | 按 C-RT-09/C-ORD-01（step 8 捕获点）验证格式/分辨率/顺序；透明/粒子场景按 C-VAL-01 阈值判定；无透明也生成 |
| **G6 SSS Guide** | WP-G owns `HDRenderPipeline.SubsurfaceScattering.cs` callsite + 新 pass：普通 SSS/RTSSS 前后捕获/差值（C-ORD-01 step 6）；按 C-RT-10 冻结公式与无 SSS omission 规则 | G0、G1、B8 | 按 C-RT-10 dump 逐字段匹配（格式/无 SSS=0/公式数值）；`FrameSettingsField.SubsurfaceScattering` 门控测试通过；与 B8 RTSSS bypass 顺序断言一致 |
| **G7 可选 Guide 策略与 Debug Views** | DOF guide/TransparencyLayer/Alpha/Spec MV 的明确不做/后置文档；guide 可视化/导出开关（diffuse/spec albedo/normal-roughness/hit distance/color before transparency/SSS/MV/depth/jitter）；shader 调试通道 | G1-G6 | 每个可选 guide 有决策记录/默认 omission；debug view 可在开发构建中查看/导出；不在发布路径引入额外开销/泄漏 |
| **G8 Guide 契约测试与文档** | EditMode/PlayMode 资源格式/默认值/尺寸/生命周期测试及 guide dump 工具（交付给任务 V4a/V4b 的 WP-V 执行）；WP-G 返回资源表/探针/缺口报告，集成者归档 Barrier 附属文件 `validation/B2/WP-G/G8-GuideContract.md` | G1-G7 | C-RT-01..10 逐字段测试全通过（阈值/判定按 C-VAL-01 item4）；resize/清理测试通过；缺口记录齐全；缺少 producer/coverage 时 preflight 拒绝 RR 的用例通过；V4a/V4b 执行所需的测试/工具/探针可直接运行 |

### 2.5 WS-R：Runtime 服务、曝光/配置、UI（所有者：WP-R）

| 任务 | 交付物（落点） | 依赖 | 验收要点 |
|---|---|---|---|
| **R0 Runtime 服务、P/Invoke wrapper、profile registry 与状态机** | `Glx.DLSSRR.Runtime.asmdef` + managed C ABI P/Invoke wrapper + `DLSSRRRuntimeService`：RequestedMode/Quality/Preset、Backend capability/fault、content profile asset/camera binding/registry、HDRP-reported per-camera ActiveMode/Availability/ExecutionOutcome snapshot、Revision、failure reason/code、VRAM 查询（`TryGetVram`/snapshot `estimatedVramBytes`）、render-event tickets/submission result polling、日志、CLI/配置入口、服务注册；Runtime 不计算 per-camera ActiveMode | C0、W0.5 | 无 Native/不支持时服务仍可用且返回原因；profile 未绑定/失效明确 fail closed；request/active/outcome 分离；fault latch/retry/revision revalidation 可用 fake 覆盖；main-thread API 不调用 Streamline command-list API；每帧查询无 GC；启动/退出/重复初始化幂等；EditMode 状态机/interop failure/profile/VRAM tests；WP-R 独占所有 Runtime C# 文件 |
| **R1a 固定分辨率模型（W1 mock）** | 使用 fake optimal-settings backend 建立 output/mode/preset 到固定 input 尺寸的决策模型；输出尺寸/mode/preset 变化检测与重建通知；与 HDRP pinned DRS 约定对齐；禁止动态变化 | R0、C0 | fake 尺寸精确；变化触发 revision/reset；不依赖 Native；不支持 mode/preset 拒绝或回退 |
| **R1b 固定分辨率 Native 接入（W2）** | 以真实 Native optimal settings 替换 fake；缓存 input/output 尺寸并与 HDRP fixed DRS gate 对齐 | R1a、N2 | 输入尺寸精确；Native failure 可回退；切换/resize 重建和 reset |
| **R2a 能力/回退契约与 fake（W1）** | Service API、Support/requirements DTO、fallback reason/error code snapshot、fake backend injection 与错误路径测试；先不接 Native symbols。N0 pass 前只做 C ABI/Runtime contract 与 fake，不链接/调用 Native | R0、C0 | 缺失/Unsupported/failed 状态无异常且原因明确；错误码 mapping 可由 fake 验证 |
| **R2b Native 能力接入（W2）** | 接入 DLL/version/plugin path、真实 support/requirements/VRAM/error API；`DllNotFound`/异常保护与 Native result mapping | R2a、N1 | 插件缺失/无 RTX/旧驱动/初始化失败等可明确回退；无异常；Native 错误码映射清楚 |
| **R3 调试 UI（可选/非阻塞）** | 在现有 `GraphicsDebugConsole` 加 DLSS 组/页或独立 UGUI+TMP 调试面板：Requested/Active、mode/quality/preset、分辨率、fallback、Reset、Guide debug、VRAM（经 `IDlssRRRuntimeService.TryGetVram`/`DlssRRServiceSnapshot.estimatedVramBytes`）；遵循 RTX UI 指南（禁用冲突选项、状态不误导）；Prefab/测试如涉及由 Editor builder 生成 | R0、C0 | 只在开发/调试可见或明确开关；不直接接触 Native/HDRP；UI 状态与服务一致；不阻塞 B2/B3；与 `GraphicsDebugConsole` 现有测试/布局兼容 |
| **R4a Reset API（W2a）** | 冻结 reset inputs/API；不改 HDRP 文件 | R1a、B1 | reset 触发条件与单次触发按 C-STATE-01/§5.5；fake tests 覆盖 mode/camera cut/resize/preset/guide format/device/显式 Reset 每类输入（触发计数=1，不误清无关状态） |
| **R4b Reset service integration（W2b）** | C4 ready 后把 service reset requests 与 HDRP mode/camera/reset report 协调；HDRP 文件接线由 WP-C 在 C4/C5 完成，WP-R 不改 HDRP | R4a、C4 | 所有触发源合并且只产生一次 reset；不误清无关场景状态；测试覆盖切换/resize/首帧 |
| **R5a 曝光域契约冻结** | 在 C5 开工前，基于 HDRP PostProcess 顺序冻结 RR 注入边界处颜色域与 `DLSSDOptions.preExposure/exposureScale` 映射；说明 `DynamicExposurePass` reset/ApplyExposure 条件、无法判定时本帧 fallback 规则；只提交契约/测试输入，不改 PostProcess；WP-R 将草案交集成者回填 DESIGN D10 | C0 | C5/G3b 可直接消费无歧义 exposure contract；固定/自动/reset 三种预期写清；集成者回填 DESIGN D10 |
| **R5b 曝光验证** | 在 C5 接入且任务 V4a/V4b 与 G8 guide gate 通过后，于 W2.5 跑最小真实 RR evaluate 的固定/自动曝光/首帧/reset/camera cut/mode toggle 验证；如果契约未通过，提交变更请求，由 WP-C 修改 `DynamicExposurePass`/RR injection，再复跑；WP-R 把结论交集成者回填 DESIGN D10 | C5、G3b、N4、C3 real、任务 V4a/V4b + G8 gate | 按 C-VAL-01 item8 判定（RR vs Classic 平均 luminance 比值、帧间变化阈值与 reset/cut 规则见该条目）；首次最小真实 RR evaluate 仅用于本验证，不替代 B2 完整 Hard Gates；由集成者更新 DESIGN D10 |
| **R6a 多相机策略/API（W2a）** | 冻结主游戏相机限定、次级视角/XR/PathTracing 回退、相机 key 与 viewport mapping contract；使用 fake handle 测策略 | C0、R0 | 多相机策略实现 DESIGN §4.6（单主相机/其他回退）；fake tests 覆盖 camera isolation、SceneView/探针/XR/PathTracing 回退断言 |
| **R6b Native viewport 集成（W2b）** | 把 R6a 策略接入真实 Native viewport handle/create/release 生命周期 | R6a、N2、C3 | 多相机/SceneView/探针不崩溃不抢资源；active 状态按相机记录；测试覆盖 |

### 2.6 WS-V：验证、Barrier、证据（集成者 + 各 WP 测试）

| 任务 | 交付物 | 依赖 | 验收要点 |
|---|---|---|---|
| **V0 测试基础设施** | 项目插件 `Assets/Plugins/Glx.DLSSRR/Tests/{EditMode,PlayMode}/` asmdef + `Tests/Shared/Fakes`（FakeBackend/FakeRuntimeService）；HDRP internal integration tests 扩展现有 `Packages/.../Tests/Runtime/Unity.RenderPipelines.HighDefinition.Runtime.Tests.asmdef`，在 `Tests/Runtime/RayTracingRR/<WP>/` 新建测试；捕获/日志工具/确定性场景；Editor Windows Player build entrypoint | W0.5 | WP-V 只建基础设施，不抢各 WP test 子目录；fakes 与 build entrypoint 指定单一 owner；B0 固定并记录 Contracts/Runtime EditMode、项目 PlayMode、HDRP Runtime.Tests 三类独立 filter 命令及各自 XML/log 路径；HDRP Runtime.Tests 使用现有程序集，不新建重复 asmdef |
| **V1 静态/依赖/编译检查** | 检查 HDRP 不直接引用 Native/Runtime、Contracts 无 HDRP 类型、asmdef/平台编译（`ENABLE_NVIDIA_MODULE` 开/关）、C++ Native 构建 | C0/C1/N1 | 编译零错误；依赖矩阵与 DESIGN §3.2 一致；无 Dev DLL 被提交 |
| **V2 SR/Classic 回归** | 现有 SR 功能、经典 HDRP 降噪/AA/DRS、模式 Off 行为测试；`validation/B1/SRRegression.md` | C2/B1 | RR 未启用时无行为回归；错误路径不误触发 RR bypass |
| **V3 Bypass 单元/集成验证** | HDRP Runtime.Tests/EditMode/PlayMode 断言 RTAO/RTGI/RTR/RTSSS/Shadow bypass 条件、fullres、无 Upscale/Denoise 调用；历史 SSGI 按 C-MODE-01 验证 Classic 回退 | B2-B8 | 每个分支有可验证证据；RR off 恢复；不要用“画面看起来对”替代调用断言 |
| **V4 Guide 契约验证（V4a/V4b）** | **执行/报告 owner：WP-V**；测试/工具产出 owner：WP-G（G8 提供 C-RT dump 测试与 guide debug 工具）。**V4a（W2a）**：运行 G8 静态 guide 测试，检查 C-RT-03..10（depth/MV/guides/hit distance/SSS/ColorBeforeTransparency，含 MV forceNoMotion 哨兵、适用像素覆盖率/default）与 C3 fake/G2 preflight 拒绝测试；**V4b（W2.5，C5 接入后）**：补齐全量 C-RT-01..10 验收，检查 C-RT-01 color input capture（格式/分辨率/StopNaNs/曝光边界/fresh noisy）、C-RT-02 output descriptor/format/fallback prefill 与 C3 real/preflight 拒绝，并汇总完整 V4 gate 报告 | G1-G8、G3b、C3 fake（V4a）；C5、G3b、C3 real、G5、G6（V4b） | V4a 覆盖静态 guides/preflight 拒绝；V4b 覆盖 C-RT-01/02 与完整 C-RT-01..10 dump/数值/默认值/尺寸/生命周期；两者与 G8 全部通过才允许 W2.5 R5b 最小真实 RR evaluate；阈值按 C-VAL-01 item4；产出 owner 不重叠 |
| **V5 真实 RR E2E（RTX）** | 确定性场景多模式捕获（Noisy/Classic/RR/参考如可用）、日志、dev overlay 截图/记录；`validation/B2`/`B3` | N4/C5/G* | 满足 DESIGN §10.2 MVP hard gates；noisy/classic/RR 对比有记录；无崩溃/资源错误 |
| **V6 运动/Jitter/MV 验证** | 移动相机/移动对象/蒙皮测试；jitter/MV scale/日志；投影/jitter 不重复；`motionVectorsJittered` 对齐 | V5 | 按 C-VAL-01 阈值判定（item2/3 的 MAD/Laplacian/disocclusion 阈值）；jitter/MV 约定日志齐全；至少一个 moving object 通过 |
| **V7 回退/不支持/生命周期** | 无插件/无 RTX/旧驱动/初始化失败/viewport create-allocate、queue 或 evaluate 失败/相机销毁/管线重建/模式切换；验证 fault latch、显式 retry 与 backend/config revision 变化后的再尝试；`validation/B2/Fallback.md` | N4/R0/R2b/C4 | 按 C-STATE-01/C-FAIL-01 断言（preflight/queue/create-allocate/evaluate 各类失败各自 outcome、fallback 覆盖、下一帧 Off、retry/revision 前不重复提交、日志与 snapshot 一致）；`slFreeResources`/cleanup 顺序按 C-LIFE-01；不崩溃/不假报 RR success |
| **V8 Windows Player 冒烟** | Development/Standalone Player 构建运行：RR active/fallback/SR 回归/退出清理；构建产物不入库；记录 GUID/命令 | V5、V7 | Player 可运行/退出干净；日志与 Editor 一致；无 Dev DLL |
| **V9 性能/VRAM/稳态** | 对比 Classic/SR/RR 帧时间、GPU 主要开销、`slDLSSDGetState` VRAM、guide/副本显存；记录非确定性场景/分辨率 | V5 | 有量化记录/归因；无每帧托管 GC 泄漏/资源重复分配；不以性能为由跳功能 gate |
| **V10 清理/审查/交接** | 按 DESIGN §10.6 分类清理：canonical Summary/test XML/selected log excerpts/compressed captures/metrics 保留；仅删本任务新建且不复用的 spike/build/temp/duplicate raw outputs；核对 `git status`；代码审查（资源生命周期/异常/线程/许可）；更新 HANDOFF/DESIGN | V1-V9 | 无 Dev DLL/SDK/Player build/临时 dump 入库；canonical 证据索引齐全；未复用 spike source 按规则处理；文档/代码/状态一致；不删用户数据 |

---

## 3. 并行波次与 Barrier 协议

### 3.0 Barrier B0：文档基线/Contract Freeze（集成者）

**签收方**：集成者；本 Barrier 只冻结设计/接口/执行规则，不代表 Native 或 RR 已实现。D9 preset、D10 exposure 映射等已明确分配给 N/C/R/G 的 spike/validation 时，允许作为开放项进入 W1/W2；不得在实现中由各 WP 自行猜测。

**B0 入口**：DESIGN/research/todolist/HANDOFF 四份文档完整；源码/Streamline 事实核对完成；工作区无与计划目录无关的用户改动。

**B0 出口**：

1. C-STATE-01/C-MODE-01/C-ABI-01/C-COV-01/C-JIT-01 定义唯一且自洽：状态语义、三模式矩阵、ABI/ticket、C0 业务 DTO（`DlssRRResourceDesc/DlssRRConstants/DlssRRViewportDesc/DlssRRFrameSubmission`）字段与 `NativeRR*` 映射、coverage fail-closed、jitter/MV 值均有唯一 ID/定义处；HDRP-only RuntimeService facade/Runtime-owned Backend 与资源/RenderGraph owners 一致。
2. early eligibility 与 Resize 后 final preflight 分开；依赖图无环（含 G3b/C5 边界）、W1/W2 fake contract work 不等待真实 Native；每个共享 HDRP 文件单一阶段 owner。
3. PostProcess RR-only/asset injection/SR mask/AfterPost/FinalPass 门控与 PostProcess disabled 策略按 C-MODE-01；测试落点/命令模板、失败处理、evidence 与临时产物清理规则明确。
4. D9/D10 保持显式开放验证项（owner/验收写清）；SDK/NGX App ID 作为 W0.5 内关闭的阻塞项，不混入 B0 签收。门关闭前可准备 SDK-independent 的 N0 harness；**未关闭不得执行 N0 runtime（`slInit`/support query/Streamline API）**。
5. 更新 HANDOFF 与 B0 签收记录；rev5 修订以状态头所列当前基线为准。B0 owner 已于 2026-12-22 签收，允许进入 W0.5；C-ENV-01 的本地许可、NGX App ID 范围、runtime 文件集/路径与诊断 harness 已记录。原始 unsigned set 与 production/App-ID 失败均留档；official signed development candidate 在 driver `595.97` 下的 no-evaluate API diagnostics 在 Editor/Player 通过，Editor NGX log 无 RR2 driver-floor disablement；完整 N0 对本机 owner-approved development scope PASS，production App ID 与 RR evaluate 仍未授权/执行；N1/W1 依门禁开放，N2/W2 仍待后续 Barrier。

### 3.1 W0.5：骨架准备（集成者，单线程）

只有 B0 文档基线通过后才执行。任何子代理并行前由集成者完成：

1. 创建 `Assets/Plugins/Glx.DLSSRR/Runtime/Contracts/` 及 `Glx.DLSSRR.Contracts.asmdef` 与最小 C0 契约（仅 DTO/接口/注册表）；明确 HDRP 只解析 `IDlssRRRuntimeService`，service 内部持有 backend，HDRP 自己计算 per-camera ActiveMode。
2. 创建 `Runtime/Glx.DLSSRR.Runtime.asmdef`、`Native/`、项目侧 `Tests/EditMode`/`Tests/PlayMode` asmdef 与共享 `Tests/Shared/Fakes`；HDRP Runtime.Tests asmdef 已存在，仅创建 `Packages/.../Tests/Runtime/RayTracingRR/` 文件夹，不重复造 test asmdef。
3. 创建 HDRP 新 partial/guide 文件占位；集成者在 `HDRenderPipeline.RRDispatch.cs` 建立已冻结签名的 `FinalizeRRPreflight(HDCamera, CullingResults)` compile stub，W1 恒返回 Off、不允许 RR bypass，W2a 由 WP-C 在 C3 fake 阶段替换为可测实现；在 HDRP runtime asmdef **及现有 `Unity.RenderPipelines.HighDefinition.Runtime.Tests.asmdef`** 增加必要 Contracts reference（仅集成者改 asmdef）；确保测试仍使用现有 TestAssemblies/`UNITY_INCLUDE_TESTS` 配置。
4. 已记录本机 Unity 2022.3.62f1 executable/project path、OS build、MSVC/Windows SDK/CMake、batch commands/filter/XML/log output、RTX GPU/driver、uGUI/TMP/Test Framework 版本，以及 git worktree 外 `E:\DLSSRR-Evidence` raw evidence 根路径；HDRP camera `graphicsFormat` 已由 D3D12 Editor 真实场景测得。Streamline v2.14.16 source/build/header hashes 与本地开发 license scope 已记录，NGX App ID 0 已批准用于本机 Editor/Development Player N0；SDK-independent N0-prep/probe Editor/Player 两边均已通过。仍待冻结：SL-diagnostic runtime 文件集与实际部署路径，以及独立诊断 harness。它们闭合前不得执行 `slInit`/support query/任何 Streamline API；完整 N0 运行后再判定组件兼容性。
5. 为 W1 各 WP 指定单文件 owner/禁止路径；创建 Editor Windows Player build entrypoint 或明确复用路径。

**进入 W1 的条件**：Contracts 空壳可编译、目录/asmdef 无同名冲突、Environment/test command 可复跑、各 WP brief 已按本计划签发。

### 3.2 W1 并行波次

| WP | 任务 | 交付/范围 | 运行约束 |
|---|---|---|---|
| WP-N | N0 preparation only before environment gate; N1 starts only after integrator records N0 runtime pass | SDK-independent Native event/no-op/copy harness and steps first; after gate/N0 pass, Streamline SDK/ABI/support-query work; no HDRP edits | Never starts Unity. Before C-ENV-01 closes, no Streamline headers/link/API in N0 prep. Integrator executes N0 runtime Editor/Player evidence. N1 cannot start before recorded N0 runtime pass |
| WP-C | C1, C2 | Dual-mode facade/SR regression baseline; RR backend mock only | No Unity launch; no B1-owned files |
| WP-B | B1-B5, B8 | Camera gates/AA/fixed scale/jitter + RTAO/RTGI/RTR/RT Shadow/RTSSS bypass | No Unity launch; no PostProcess/guide/Contracts |
| WP-G | G0/G1 contracts + G3a in W1; G3b after B1/R5a in W2 | Persistent RR resources/deferred guide decode/depth-MV/input producer contracts, then real input producers | No Unity launch; no C/B-owned files; use mock resource descriptors until W2b |
| WP-R | R0/R1a/R2a/R5a in W1; R1b/R2b/R3/R4a/R6a in W2a; R4b/R6b after gates | Runtime service/managed PInvoke contract/fixed-settings model/fake tests/exposure contract, then Native capability and viewport integration | No Unity launch; no HDRP/Native C++ edits |
| WP-V | V0 | Shared fakes/test asmdef/build entrypoint/capture tool skeleton only | No Unity launch; integrator runs B0/B1 commands |

**W1 并发注意**：

- `HDRenderPipeline.RenderGraph.cs`、`HDRenderPipeline.PostProcess.cs`、`HDRenderPipeline.cs`、`HDCamera.cs`、`DLSSPass*.cs` 分别由单一所有者持有；WP-G 的 W1 G0/G1 只建新文件/新 shader，不改现有 RenderGraph（G3b/G5 插入在 W2 由 G 负责）。
- WP-N 仅准备 spike source/步骤；Unity 实测是集成者独占任务。N0 通过后集成者书面标记 gate，WP-N 才开始 N1；若不通过，集成者立即停掉 RR Native/RR backend 分支，其他 W1 mock/SR 回归任务可完成后归档，不启动 N2/W2 RR 集成。

### 3.3 Barrier B1（W1 合并）

**入口**：WP-N/C/B/G/R/V 的 W1 任务全部 ready；每份交付附 changed files/自测说明；无跨 WP 未解决冲突。

**集成者执行（按 B0 Environment 固定命令，Unity batchmode）**：

1. C# 编译/静态依赖检查；Native C++ build（N1 已启动时）；`ENABLE_NVIDIA_MODULE` 开/关至少做 asmdef/conditional compile 检查并记录实际采用的 define/build target。
2. EditMode：分别运行 Contracts/Runtime pure tests 与 HDRP Runtime.Tests（filter=`Unity.RenderPipelines.HighDefinition.Runtime.Tests`）；分别归档 XML/log，读取 `total/passed/failed/skipped`。
3. PlayMode：运行 SR/Classic baseline + RR off + fake backend mode-switch/resource lifecycle tests（D3D12、非 `-nographics`）；保存独立 XML/log。所有精确命令及程序集/类别 filter 在 W0.5 写入 `validation/B0/Environment.md`。
4. N0 不是 B1 才开始：集成者在 W1a 已执行 Unity Editor/Player spike；B1 审阅并签收附属报告 `validation/B1/N0/Report.md`。只有 N0 pass 且 N1 C ABI 可编译，B1 才可通过。
5. 输出 `validation/B1/Summary.md`，引用具体 command lines、hardware/driver/SDK/Unity versions、test XML/log paths 和失败项；注明 W1 stub 恒返回 Off，final-preflight allow/fallback 功能测试由 W2a C3 fake 阶段完成；更新 HANDOFF/todolist 状态。

**B1 不通过/阻断条件**：

- 编译失败或 SR 回归失败；
- HDRP 出现对 Native/Runtime 的直接依赖；
- N0 明确证明当前 Unity 无法安全初始化/提交 Streamline 且无可行候选 → 停止 W2 的 Native 实现，召开方案重评（不要继续写无效集成）。

### 3.4 W2 并行波次

| WP | 任务 | 交付/范围 | 依赖/约束 |
|---|---|---|---|
| WP-N | W2a N2/N3 ABI + mockable queue contract; W2b N4/N5 real queue/lifecycle/packaging | Options/optimal/tag/constants/evaluate/restore、native queue/diagnostics/package staging | N1/B1; C ABI frozen; N4 follows N3; no Unity launch; no Runtime C# edits |
| WP-C | W2a C3 fake/service adapter; W2b C3 real backend + C4; C5 in W2.5 | Fake interface integration may parallel native work; real submission waits for N4 and G3b | C3 fake: C1/G0/G3a/R0/B1. C3 real/C4: N4/C3 fake/G3b/R1b. C5: C4/G3b/G5/G6/R5a. No Unity launch |
| WP-G | G2, G4-G8; G3b after B1/R5a | Forward guide, hit distance, transparency snapshot, ordinary+ray-traced SSS guide, guide debug/tests | G0/G1/G3a/B4/B8; G owns `HDRenderPipeline.RenderGraph.cs`, `HDRenderPipeline.SubsurfaceScattering.cs`, and gets `RaytracingReflection.cs` after B4; no Unity launch |
| WP-B | W2a B6 + B7a sampling audit; W2b B7b reset/history integration after C4/R4b | SSGI/SSR/GTAO audit, sampling/noise review, then history reset wiring | B6/B7a: B1-B5/B8; B7b: B7a/C4/R4b; no C/G-owned files; no Unity launch |
| WP-R | R1b/R2b/R3/R4a/R6a in W2a; R4b/R6b after gates; R5b in W2.5 after C5 | Native settings/capability integration, optional debug UI, reset/viewport service, post-integration exposure tests | R1b/R2b: N2; R4b: C4; R6b: N2/C3; R5b: C5 + V4a/V4b + G8 gate. UI does not block B2; no Unity launch |
| WP-V | V1-V4a（W2a）；V4b 在 W2.5 C5 接入后（V4 执行/报告；G8 提供测试与 dump 工具） | Dependency/build review, SR/Classic regression source, bypass/guide assertions and capture runners | C/B/G/R interfaces frozen; no Unity launch; integrator executes GPU tests |

**B2 前必须先完成的专项决策（不要让实现猜）**：

- N2/C3 对齐 C-ABI-01 描述符格式/D3D12 state 映射；G4 按 C-RT-08 确认 `_RaytracingDistanceBuffer` 语义；R5a 曝光映射在 C5 前冻结（D10）、R5b 在 C5 与 V4a/V4b/G8 gate 后验证；G6 按 C-RT-10 冻结公式实现；D9 preset 决策在 B2；R6 多相机按 DESIGN §4.6。新增结论必须回填 DESIGN 对应 C-* 定义或 B2 Summary。

### 3.5 Barrier B2（W2 合并 / 真实最小 RR）

#### 下一轮交付顺序

**Goal（2026-12-27 历史专用 Editor 计划口径；现行 2026-12-28 宿主口径见文首与 DESIGN 增补）：在主工程 `Sponza_2 / Camera_1` 的本机专用 D3D12 Editor 中，先交付第一帧真实 RR 可见输出，再完成 R5b/D10 与正式 B2，直至 11 项 Hard Gates 全部有证据、B2 PASS。** 第一帧是 R5b/D10 会话内的首个交付点，不另开实跑会话，不替代 C-VAL-01。当时普通 Play Mode、Player、生产默认值及扩展 Present 不在此次范围；2026-12-28 起 pipeline-asset 驱动的 Editor/Player 宿主接入已获 owner 批准，但仍需按新宿主补跑真实验收。

| 并行线 | 下一项可交付工作 | 验收边界 |
|---|---|---|
| Native／场景驱动（主线） | 编写专用 Editor Opt-in 场景驱动，接入已实现的 Native 批次、账本与实际 Uber 读回，先零 evaluate 干跑；就绪后在真实试验的首个合格帧交付主工程可见画面及匹配回执。 | 零 evaluate 时只验证票据、交接、预算、纹理身份及回退准备。真实 SDK 成功码、实际 GPU fence、非回退/非哨兵输出进入 Uber 必须同帧；后续 SDK 失败、Classic latch、post/UI、使用后退役按 [C-FAIL-01 / Hard Gates](DESIGN.md#L1040) 分项取证。 |
| Guide／曝光（前置门） | 复用已签收的固定/物理曝光、Guide 和回退子项；审定自动/继承来源如何在承诺前成为同一当前绑定的合法标量；补混合 ForwardOnly、StackLit、透明折射及签收相机的 CoverageReport。 | 在首次真实 evaluate 前结清 C5、V4a/V4b、G8 的零 evaluate 要求；不把曝光来源、夹具或数值容差内的差异当失败，也不把它们当完整门禁通过；自动 cut/reset 继续按现行契约 fail-closed。 |
| 测量（并行） | 把三路采样驱动接到账本，验相机轨迹、帧号、ROI、尺寸/曝光一致和硬停，不重用 Unity 帧；完成零 evaluate 干跑。 | 正式采样的 RR 行须有同帧成功回执及 FP16 取证；失败仍耗额度，不作为 RR 样本。保留原样本数、阈值、校准和产物要求。 |
| 稳定性（独立） | 用已有报告与公开 API 核对 tag 引用、匹配 RELEASE/ACK、卸载、CTS、历史挂起。 | 不增加分配诊断阻挡主线，不省卸载/安全退役检查；缺因果证据记待核对。 |

**执行顺序：** 已签收切片不重跑。前置门通过后，仅在授权的 **R5b/D10 1 会话／128 帧／16 evaluate** 内先交付可见首帧，再完成 D10；R5b/D10 通过后运行 **B2 1 会话／2100 帧／700 evaluate**。不能用固定曝光单帧代替完整 R5b，也不能用首图代替 B2。只有 11 项硬门与原 C-VAL-01 全部按正式证据通过才更新 PASS。

**入口**：N2-N5、C3/C4、G0-G8 的最小可用切片（至少 Deferred Lit + RTR Performance hit distance + depth/MV + input/output + ColorBeforeTransparency + SSS/RTSSS 若场景开启）、B2-B8 主逻辑、R1b/R2b/R4b/R5a/R5b/R6b、V1-V4a/V4b 就绪；C5 已在 W2.5 接入前置；在 RTX D3D12 机器上（Editor PlayMode 首选）可加载 Streamline 插件/驱动；**任务 V4a/V4b 与 G8 guide gate（C-VAL-01）已在 W2.5 通过，并已完成 R5b 最小真实 RR evaluate 曝光验证；B2 做完整最小 RR 首验与 Hard Gates**。

**集成者执行**：

1. 编译/静态 + EditMode + PlayMode 回归（SR/Classic/mock）。
2. 在 RTX 机器启动最小 RR 场景：检查请求/active 日志、`slDLSSDGetOptimalSettings`、frame token/constants/options、guide 资源齐全、`slEvaluateFeature(kFeatureDLSS_RR)` 成功、输出全分辨率、post/UI 正常。
3. 用 dev DLL debug overlay 检查 color/depth/MV/jitter/normal/roughness/albedo/spec albedo/spec hit distance；保存截图/日志。
4. 验证至少：静态帧、移动相机、移动刚体；NOISY/CLASSIC/RR 至少三条路径可切换；模式切换/回退/DRS pinned/DOF 顺序。
5. 写入 `validation/B2/Summary.md`、捕获/日志/overlay 证据；更新现状。

**B2 硬失败条件（出现即回滚修复，不得进入 B3）**：

- 输入不是 fresh noisy HDR（误用经典降噪结果/旧 history/半分辨率上采样）；
- DOF/UI/most post 在 RR 前裸跑；
- 必需 guide producer 缺失、coverage preflight 漏过 unsupported visible content、全零有效 guide/天空未清、tag resource state 不正确；
- MV/jitter/exposure 约定错误导致 C-VAL-01 item1–3/5/8（含 R5b exposure）失败（拖影/重影/亮度跳变）；
- RR active 时 SR 也被执行；
- 输入分辨率动态变化 / resize 不 reset / 输出后续 post 以错误分辨率运行；
- 任一路径的 fallback copy 未完整覆盖 `rrOutput`（后续 consumer 读到未初始化/部分写入内容），或 D3D12 copy/state/order validation error>0；
- 任一失败帧不满足 C-STATE-01/C-FAIL-01 的状态/outcome/fallback/下一帧 Off/latch 语义。

### 3.6 W3 与 Barrier B3（MVP 验收）

**任务**：任务 V5–任务 V9（真实 RR E2E 矩阵、运动/jitter、fallback/lifecycle、Player 冒烟、性能/VRAM）、R3 UI 完善（若采用）、G2 特殊材质补充/缺口文档、B6/B7a/B7b 修复、文档回填。

**B3 通过门槛**：

- DESIGN §10.2 MVP Hard Gates 全部有证据；
- 核心 supported profile 的静态/移动相机/移动 opaque object/Deferred Lit/RTR Performance/sky/SSS（若启用）场景必须 RR active 且通过 guide/temporal 检查；
- 代表性透明/粒子与 Forward 材质要么在 `RRGuideCoverageReport=Supported` 时通过 ColorBeforeTransparency/guide 验证，要么被 coverage preflight 归类 unsupported 并验证该相机 `ActiveMode=Off`/经典路径。不能把带错误 guide 的 RR-active capture 计为“已支持”；未知内容默认 unsupported。
- 验证自动曝光、reset、resize、unsupported GPU/plugin fallback；SR/Classic 回归通过；Windows Player 通过。
- **B3 提交卫生预检查通过**：无 Dev DLL/未批准 SDK/Player build/大体积 raw logs/dumps 入库；canonical Summary/test XML/选定截图/CSV 仍保留，B2/B3 后续仍需的 raw evidence 不在此阶段删除。B4 再执行最终清理：只删本任务新建且不复用的临时产物，复核 canonical evidence 与第三方声明/发布清单，并再次检查 `git status`。
- 文档与实现状态一致（没有“计划当已支持”表述）。

### 3.7 W4 与 Barrier B4（收尾/可选增强）

- 可选 Phase2（另立范围并单独估计）：`TransparencyLayer` 拆层、Quality RTR hit distance、Specular Motion Vectors、DOF guide、Preset/alpha、XR、更多特殊材质/Refactoring 性能优化。
- 必须完成：V10 清理/审查/交接、HANDOFF/证据索引、第三方许可/发布清单、局部 HDRP 改动升级文档。
- B4 输出最终总结；未完成 Phase2 必须是明确未列为 MVP 的范围，不得留半成品接缝。

---

## 4. 文件所有权矩阵（并行期强制）

| 路径/范围 | 所有者 | 规则 |
|---|---|---|
| `PLAN/02-DLSS_RR-Integration/**` | **集成者（主代理）** | 子代理只回报，不直接改计划/证据 |
| `Assets/Plugins/Glx.DLSSRR/Runtime/Contracts/**` | 集成者（C0 唯一 owner；WP-C 不拥有 Contracts，仅消费；冻结后变更由集成者签收） | C0 按 DESIGN C-ABI-01/C-STATE-01/C-COV-01 冻结；WP-C 只消费，不改 |
| `Assets/Plugins/Glx.DLSSRR/Native/**`、`x86_64/**`（构建产物按规则） | WP-N | 不提交 SDK 源码/NDA/dev DLL；发布清单由集成者核对 |
| `Assets/Plugins/Glx.DLSSRR/Runtime/**`（非 Contracts） | WP-R | managed P/Invoke wrapper/服务/UI/配置；Runtime service 内持有 backend；Native C++ ABI/queue 由 WP-N；不改 Contracts |
| `DlssRRContentProfile` asset/camera binding/registry | WP-R | 管理显式内容声明与登记；不生成 HDRP 可见性/producer coverage report |
| `RRGuideCoverageReport` builder/API（WP-G）与 final preflight/ActiveMode consumer（WP-C） | WP-G 负责 builder；WP-C 负责 `HDRenderPipeline.RRDispatch.cs` 中的 final preflight | 语义/字段/失败条件按 C-COV-01（WP-G 生成 report，WP-C 消费）；WP-C 在 Resize 后、RenderGraph pass 构建/执行前结合 dimensions/resources/exposure 选择本帧 route；WP-B 负责 early eligibility/DRS target；W0.5 stub 恒返回 Off |
| `Assets/Plugins/Glx.DLSSRR/Tests/EditMode/<WP>/`、`PlayMode/<WP>/` | 各 WP 自己的子目录 | 不写别人子目录；共享 fakes/测试基础设施由 V0 指定 owner 维护 |
| HDRP `Tests/Runtime/RayTracingRR/<WP>/` | C/B/G 按各自 WP 子目录 | 扩展现有 `Unity.RenderPipelines.HighDefinition.Runtime.Tests`；asmdef/Runtime.Tests 引用由集成者维护；测试不新增 public test-only API |
| `Assets/Plugins/Glx.DLSSRR/Tests/Shared/Fakes/**` | WP-V（唯一 owner；W0.5 由集成者建骨架后移交） | 变更通知所有 WP |
| `Assets/Plugins/Glx.GraphicsDebugConsole/**` | WP-R（仅 R3，若采用） | 其他 WP 不改；Existing tests/layout 保持 |
| HDRP `Runtime/RenderPipeline/RenderPass/DLSSPass*.cs` | WP-C | B/G/R 不改；C 独占 |
| HDRP `Runtime/RenderPipeline/HDRenderPipeline.PostProcess.cs` | WP-C | C5 owns `BeforePost` guide-call/rr-input/fallback/evaluate integration；R5a 提供 preExposure contract，R5b 只测/提 change request；修改由 C 落盘 |
| HDRP `Runtime/RenderPipeline/HDRenderPipeline.cs`、`Runtime/RenderPipeline/Camera/HDCamera.cs`、`HDAdditionalCameraData.cs` | WP-B（B1） | Early eligibility/DRS pin、Resize 后尺寸 gate、透传 `CullingResults`、`UpsampleSyncPoint()` RR schedule、AA/jitter 由 B1 独占；C/G/R 不改，需变更时提请求 |
| HDRP `Runtime/RenderPipeline/HDRenderPipeline.RRDispatch.cs` | W0.5–W1：集成者（stub）；W2a 起：WP-C（实现） | 单阶段唯一 owner：W1 由集成者建 stub 恒返回 Off，不 bypass；W2a 由 WP-C 替换为 C3 fake/final preflight 实现；WP-G 提供 coverage report；不得依赖 producer-written GPU mask |
| HDRP `Runtime/RenderPipeline/Raytracing/HDRaytracingManager.cs` | WP-B（B1） | 不给无参 `RayTracingHalfResAllowed()` 添加隐式相机 gate；B3/B4 调用点显式检查当前相机 `rrActive` |
| HDRP `Runtime/RenderPipeline/Raytracing/HDRenderPipeline.RaytracingAmbientOcclusion.cs` | WP-B（B2） | 仅旁路 |
| HDRP `Runtime/RenderPipeline/Raytracing/HDRenderPipeline.RaytracingIndirectDiffuse.cs` | WP-B（B3） | 仅旁路/全res |
| HDRP `Runtime/RenderPipeline/Raytracing/HDRenderPipeline.RaytracingReflection.cs` | W1：WP-B（任务 B4：RTR bypass）；任务 B4 合并并经集成者签收后，W2 交给 WP-G（任务 G4） | 单阶段唯一 owner；交接后 G4 保留 B4 改动并追加 hit distance；集成者 review |
| HDRP `Runtime/RenderPipeline/Raytracing/HDRenderPipeline.RaytracingDeferredLightLoop.cs`、`Shaders/RayMarching.compute`、`RaytracingDeferred.compute`（仅 hit distance 相关） | WP-G（G4） | WP-B 不修改；改动最小化并测试 |
| HDRP `Runtime/Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsDirectional.cs` / `HDRenderPipeline.ScreenSpaceShadowsPunctual.cs` | WP-B（B5） | 仅 denoise 条件旁路 |
| HDRP `Runtime/Lighting/ScreenSpaceLighting/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs`、`HDRenderPipeline.LightLoop.cs`（SSR 审计） | WP-B（B6） | 若需改 SSR 行为先报集成者；默认只审计/记录 |
| HDRP `Runtime/RenderPipeline/Raytracing/HDRenderPipeline.RaytracingSubsurfaceScattering.cs` | WP-B（B8） | 只 bypass `DenoiseRTSSS`；与 G6 guide pass 通过 RenderGraph contract 协作 |
| HDRP `Runtime/RenderPipeline/HDRenderPipeline.SubsurfaceScattering.cs` | WP-G（G6） | SSS/RTSSS before/after capture + guide callsite；保留原 RTSSS producer/combine |
| HDRP `Runtime/RenderPipeline/HDRenderPipeline.RenderGraph.cs` | WP-G（G3b/G5） | W1 不改；W2 由 G 独占；只插入 deferred/forward guide producers、**G3b 独立 depth/MV capture pass（精确调用点在 `RenderCustomPass(BeforePostProcess,310)` 之后、`RenderAfterPostProcessObjects(318)` 之前；调用链 `ResolveMotionVector(232-235)` → `RenderDistortion(273-277)` → `RenderCustomPass(BeforePostProcess,310)` → capture → `RenderAfterPostProcessObjects(318)` → `RenderPostProcess(320)`）**与 ColorBeforeTransparency；C 的 BeforePost color input callsite 在 PostProcess 文件 |
| HDRP `Runtime/RenderPipeline/RR/**`、新建 RR compute/shader/HLSL（`RRGuide*` 等） | WP-G | 新建文件；若需改 `Lit.hlsl` 等现有大 shader（G2）由 WP-G 独占并记录 variant 影响；不改 `NormalBuffer.hlsl` 语义（复用） |
| HDRP `Runtime/Unity.RenderPipelines.HighDefinition.Runtime.asmdef` | **集成者** | 添加 Contracts 引用/平台条件 |
| HDRP `Runtime/Lighting/ScreenSpaceLighting/*`（除 B6 审计指定文件） | 未分配 | 默认禁止改；需要时由集成者批准 |
| `ProjectSettings/**`、`Packages/manifest.json`、`Assets/ThirdParty/**`、其他现有资产/场景 | **禁止修改**（除非集成者批准并记录） | 避免无关回归；测试场景放测试专用目录/运行时生成 |
| `PLAN/02-DLSS_RR-Integration/validation/**` | 集成者 | 子代理回传日志/摘要，由集成者归档 |

> 任何跨所有权修改必须先发给集成者做变更请求；禁止多人同时改同一 HDRP 文件。

---

## 5. 验证矩阵（任务/门禁映射）

| 验证项 | 覆盖任务 | 类型 | 验收标准 | 证据位置 |
|---|---|---|---|---|
| **T1 依赖/编译** | C0/C1/N1/R0 | 静态/编译 | Contracts 无 HDRP 类型；HDRP 不引用 Native/Runtime；`ENABLE_NVIDIA_MODULE` 开/关编译；C++ 构建 | `validation/B1/Summary.md` + `validation/evidence/V1/Run-nn/` |
| **T2 SR/Classic 回归** | C2/B1-B8 | EditMode/PlayMode | RR 关闭时 SR/经典行为不变；旁路不生效；无异常 | `validation/B1/SRRegression/` |
| **T3 状态机/回退** | R0/R2b/C4/R6b | EditMode/PlayMode | 按 C-STATE-01/C-FAIL-01：Requested≠Active；无插件/无 RTX/失败/相机销毁/切换均回退且日志原因；不假 Active | `validation/B1`、`B2/Fallback` |
| **T4 分辨率/DRS/Jitter/MV** | B1/C4/R1a/R1b/R4a/R4b | EditMode/PlayMode + 日志 | 按 C-JIT-01/C-RT-04：输入=optimal（误差 0）；active 期间固定；AA 关闭；jitter/MV 值等于 C-JIT-01 冻结值；`motionVectorsJittered` 一致；相位覆盖 ≥32 | `validation/B2/Contracts` |
| **T5 Bypass 调用断言** | B2-B8 | EditMode/PlayMode/测试钩子 | 按 C-MODE-01 矩阵逐行断言（调用/未调用、返回 raw buffer、保留项）；RR off/SR 回归通过 | `validation/B2/Bypass` |
| **T6 Guide 契约** | G1-G8 | EditMode + debug view/PlayMode | 按 C-RT-01..10 逐项 dump/断言（阈值/默认值/精度/线性/坐标/分辨率/当前帧，见 C-VAL-01 item4） | `validation/B2`、`B3/Guides` |
| **T7 真实 RR Hard Gates** | N4/C3-C5/G*/R5a/R5b | PlayMode RTX + dev overlay | DESIGN §10.2 全项；noisy/classic/RR 对照按 C-VAL-01 阈值；coverage preflight/overlay 检查；崩溃/validation error=0 | `validation/B2`、`B3` |
| **T8 运动/Jitter** | B1/G3b/G4/R4b | PlayMode + captured sequences | 按 C-VAL-01 item2/3 阈值判定；jitter 相位 ≥32/符号首帧验证（C-JIT-01）；MV 方向/`mvecScale=1`/`motionVectorsJittered=eFalse`/`forceNoMotion` 哨兵归零断言（C-RT-04） | `validation/B3/Motion` |
| **T9 透明/SSS/材质覆盖** | G2/G5/G6/G7 | PlayMode/捕获 | 按 C-VAL-01 item2/3/5 阈值与 C-COV-01 report 一致性；缺口记录 | `validation/B3/Coverage` |
| **T10 DOF/UI/Post 顺序** | C5/G7 | 受控 Editor active RR 捕获（2026-12-27 补充） | 按 C-MODE-01/C-ORD-01 顺序断言（DOF 在 RR 后、UI 不进 input、post 输出分辨率）；受控切片已 PASS | `validation/B3/DofUi.md`、`E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/` |
| **T11 Player 冒烟/清理** | V8/N5/V10 | Windows Standalone | 构建成功、启动/退出 exit code=0；rel DLL 路径；无 Dev DLL/临时文件入库 | `validation/B3/Player`、`B4/Cleanup` |
| **T12 性能/VRAM/回归** | V9 | Profiler/日志 | 按 C-VAL-01：帧时间/VRAM CSV；稳定段 GC Alloc/frame 与 baseline 差 ≤1KB；无每帧泄漏 | `validation/B3/Perf` |

### 5.1 验证证据版本 V1–V9（与 V1–V10 工作项分开）

Barrier 文件夹 `validation/B0`–`B4` 记录门禁结果及附属报告（例如 `B1/N0/Report.md`、`B2/WP-G/G8-GuideContract.md`、`B2/WP-B/B6-Audit.md`）；这些是 Barrier 附件，不是第二套验证包。按项目既定追溯要求，canonical evidence bundle 固定另存到 `validation/evidence/V1`–`V9`。这些 V 编号是证据版本，不是本计划 V1–V10 任务 ID；正文引用时写“任务 V4”或 `validation/evidence/V4`，不得只写裸 `V4`（任务 V4=Guide 契约验证，evidence V4=HDRP bypass）。每个 evidence version 至少包含：`Summary.md`（环境/命令/配置/结果）、`Issues.md`（问题与根因；通过时写“未发现”及观察范围）、Unity 测试 XML（有自动化测试时必须保留）、一张可判读的 overlay/status screenshot。`validation/evidence/V5`/`validation/evidence/V6` 还要有 guide 值/coverage 记录；`validation/evidence/V7`–`validation/evidence/V9` 要有按模式命名的 representative capture。

| evidence version | 固定范围 | 主关联 |
|---|---|---|
| `V1` | N0/N1 初始化、Streamline support、SDK/驱动/错误回退 | N0/N1、B1 |
| `V2` | Native device/viewport/render event/frame token/tag/state restore/fallback copy | N2–N4、B2 |
| `V3` | SR/Classic/RR facade、模式切换、PostProcess/DRS schedule | C1–C5、B1/B2 |
| `V4` | HDRP RTGI/RTAO/RTR/RTSSS/shadow bypass、历史 SSGI Classic 回退、fixed resolution/reset | B1–B8、C4 |
| `V5` | Guide 静态格式/值/天空默认/producer coverage | G0–G4/G8 |
| `V6` | 当前帧 guide 一致性、jitter/MV/depth/exposure/SSS | G3/G6/B7a/B7b/R5 |
| `V7` | 静态场景、相机平移/旋转与 history 稳定性 | evidence V5/evidence V6 |
| `V8` | 移动物体、反射移动、specular hit distance | G4/evidence V6 |
| `V9` | 透明/粒子/SSS/Forward/特殊材质通过 RR 或明确 classic fallback | G2/G5/G6/B6 |

**证据命名**：`validation/evidence/Vn/Run-01/`；后续重测递增 Run，不覆盖已签收结果。B Summary 引用对应 Vn/Run。完整 Unity/Player logs、连续截图、视频/RenderDoc dump 默认放在 git worktree 外的本机 `validation-local/Vn/Run-nn/`（绝对根路径记入 `validation/B0/Environment.md`），与仓库内 `validation/evidence/Vn/Run-nn/` 对应，在 Summary 写文件名、大小、SHA-256；仓库内只留 XML、总结、问题分析和选取/压缩的代表截图/metrics。若 staging 只能放在 worktree 内，先设定精确本地 ignore 并用 `git check-ignore -v` 验证。B4 清理只删本任务新建的临时文件，不能清除既有用户数据。

---

## 6. 停止条件与升级规则

出现以下任一情况，停止相关波次并升级给 owner（不得降门槛继续）：

1. **N0 阻塞**：无法在 Unity D3D12 环境安全完成 `slInit` 或取得可记录 command list → 停止 N2+ 与 RR 集成；产出方案报告。
2. **依赖违例**：HDRP 直接引用 Native/Runtime，或 Contracts 引入 HDRP 类型 → 立即修复，不进入下一 Barrier。
3. **SR/Classic 回归**：RR 关闭时 SR/经典行为/注入点/DRS 被改变且无法解释 → 回滚/修复。
4. **Hard Gate 失败**：fresh noisy/guide/barrier/MV/jitter/DRS/DOF-UI/SR-RR 互斥任一项失败 → 不进入 B3。
5. **连续 2 次 Barrier 失败**：记录失败证据，暂停该波，重新评估范围/设计；禁止跳过验证或伪造 fallback。
6. **安全/许可**：发现需要提交受限制 SDK/Dev DLL、未授权二进制、或无法满足签名/许可 → 停止打包，走 owner 决策。
7. **资源生命周期崩溃/花屏**：停止当前验证波，优先修复生命周期/状态恢复；不在未清理状态下做性能调优。

---

## 7. 状态台账（W0 初始）

| 任务 | 状态 | 证据/备注 |
|---|---|---|
| W0 设计文档（DESIGN/research/todolist/HANDOFF） | rev5 B0 已签收；当前工作树有待审查的文档状态同步 | B0 owner 于 2026-12-22 签收；不包含产品代码修改 |
| W0.5 骨架准备 | 完成 N0 环境记录；本机 development scope N0 已通过 | Unity/VS/CMake、HDRP Editor camera-format measurement、SDK/version/license 与本地 App ID 0 范围已记录；N0-prep/probe Editor/Player 各 2/2，official signed development SL-diagnostic Editor/Player 各 1/1，driver `595.97`；原始 unsigned、production/App-ID 与旧 driver-floor 失败各自留档；XML/log 见外部证据根 |
| N0-N5 | N0-prep/probe Editor/Player 子证据通过；SL-diagnostic API checks 在官方 signed development candidate 下 Editor/Player 各 1/1 通过；完整 N0 对本机 owner-approved development scope PASS | SDK-independent Editor 与 StandaloneWindows64 probe 均有通过 XML；driver `595.97` 下 official development SL-diagnostic XML/log 记录 `init/device/requirements/support/version/shutdown=0`、D3D12Supported=1；Editor NGX log 无 driver-floor disablement；production App-ID 与原始 unsigned/旧 driver 失败分别保留。N1/W1 依门禁开放，B1 通过后才能进入 W2 |
| C0-C5 | 未开始 | C0 Contracts 先冻结 |
| B1-B8 | 未开始 | 旁路/门控按 DESIGN §5 |
| G0-G8 | 未开始 | Guide 契约按 DESIGN §7 |
| R0-R6 | 未开始 | Runtime 服务/UI/曝光 |
| V0-V10 | 未开始 | 每个 Barrier 扩展证据 |

**更新规则**：每次 Barrier 后由集成者更新本表、`HANDOFF.md` 状态段和 `validation/Bn/Summary.md`；任务完成必须附可复跑命令/测试结果/证据路径，不能只写“完成”。

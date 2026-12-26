# Barrier B3 — DLSS-RR MVP 验收推进状态（2026-12-27，基线 1109b3b）

**总体结论：B3 NOT PASSED（未完全关闭）；本轮按“现有生产级接入不倒退、证据优先、局部 FAIL/PARTIAL 不阻塞”完成当前状态表与可复算证据归档。** 基线 `1109b3b` 已贯通 Editor / Development Player host / RR host preview / Guide assets 的生产级接入骨架；本轮在原生产路径上实际运行了两次真实采集会话（R5b/D10 `0xC0` 实时复验 + B2 单会话三路采集），并复用既有首帧、Development Player host、Editor LocalPass、InputColor=`0xC0` 状态契约与 Guide 证据；不重做接线、不回退已完成路径、不重新加回已放行/已移除的 gate，不修改冻结的 C-VAL-01 阈值/ROI/水印/原始画面。

**范围边界：** 本机 Windows x64、Unity 2022.3.62f1、D3D12、RTX 5060 Ti / driver 595.97、Streamline 2.14.16（锁版 dev）、NGX App ID 0 开发范围。Development Player 仅显式 opt-in（`-glxRRPlayerHost -glxRRMode=RayReconstruction -force-d3d12-debug`）；Release、生产 Present 支持、发布/再分发不在本轮范围。

## 当前状态表

| 项 | 判定 | 证据路径 | 说明 / 边界 |
|---|---|---|---|
| Dedicated Editor 首帧真实 HDRP RR（实际 Uber） | **PASS** | [FormalVerdict.json](file:///E:/DLSSRR-Evidence/RR-FormalR5bD10-SponzaCamera1/FormalVerdict.json)、[FirstRR.png](file:///E:/DLSSRR-Evidence/RR-FormalR5bD10-SponzaCamera1/FirstRR.png)、新版首帧 [FirstRR.png](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/FirstRR.png) / [FirstRR.xml](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/FirstRR.xml) | 原正式首帧 SDK 返回 0、fence `178/178/184`、230,400 有限像素、230,398 RGB 异于独立空间回退；新 R5b/D10 会话首帧 admission 52/unity 53/ticket 3/boundary 188/completed 194、SDK 0、reset true、230,400 有限像素、230,399 RGB 异于回退，PNG 与 `execution/52/Final.png` 一致；B2 会话首帧 admission 246/unity 247、SDK 0、230,400 RGB 异于回退，PNG 与 `execution/246/Final.png` 一致（SHA-256 `eabb9564…`）。均只证首帧/交接，不替代 item 8 或 B2 |
| 普通 Editor Game View 自动曝光 LocalPass | **PASS（仅运行链路）** | [Acceptance.xml](file:///E:/DLSSRR-Evidence/RR-UserAutoFinal-C90YGV/Acceptance.xml)、[Command.txt](file:///E:/DLSSRR-Evidence/RR-UserAutoFinal-C90YGV/Command.txt) | 2 轮启停各 4 个成功 RR 帧；末帧 SDK 返回 0；`preExposure` 0.00195913669 / 0.00195917045、scale=1；可见证明通过；Present restore 0；`sdkUnloadStatus=1`。无 fixed/auto 配对全帧 LDR → 不代 item 8 |
| 本机 Development Player host（显式 opt-in） | **PASS（仅本机开发）** | [PlayerBuild05.log](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerBuild05.log)、[PlayerRun05.log](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05.log#L68)、[PlayerRun06-Fallback.log](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun06-Fallback.log#L34)、[GuideAssets-PlayMode.xml](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/GuideAssets-PlayMode.xml) | 资源注册 + 首帧（frame=9, reset=True）+ 连续 1370 成功 RR 帧 + 退出码 0；无 opt-in 时 `RR Player host is off`、Classic 退出 0；需 D3D12 debug layer。未做 Player 画面/亮度/三路；`unloadResult=1` |
| Guide assets / RRGuideAssets 随包资源 | **PASS** | 基线 `1109b3b`（`RRGuideAssets.asset` 与 `RRGuideAssetsTests`）；[GuideAssets-PlayMode.xml](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/GuideAssets-PlayMode.xml) 1/1 | 资源资产化并进入 Player 包；Inspector 的 Allow DLSS Ray Reconstruction 选项已接入（不声明人工手点验收） |
| 专用路径 InputColor=`0xC0` 状态契约（零调用） | **PASS（零调用范围）** | [VerifiedDedicatedState.json](file:///E:/DLSSRR-Evidence/RR-DedicatedInputStateContract-spyv453p/VerifiedDedicatedState.json)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-DedicatedInputStateContract-spyv453p/Evidence.sha256) | 固定 50 帧/自动 86 帧，0 evaluate；执行与退役窗口 0 Error/Corruption/708；RELEASE/ACK 精确；旧 `0x40` 在 Native/WARP 13/13 负例中拒绝 |
| R5b/D10 固定/自动曝光（item 8） | **FAIL** | [R5bD10.md](R5bD10.md)、[R5bD10-C0-Verdict.json](R5bD10-C0-Verdict.json)、[R5bD10-C0-Fixed.json](R5bD10-C0-Fixed.json)、[R5bD10-C0-Auto.json](R5bD10-C0-Auto.json)、原正式 [FormalVerdict.json](file:///E:/DLSSRR-Evidence/RR-FormalR5bD10-SponzaCamera1/FormalVerdict.json) | 原正式会话 FAIL 保留。新 `0xC0` 会话 `a73cc5e1…` 112/128 帧、8/16 evaluate（全部 Success）：固定比 0.971331–0.971653，自动比 0.961213–0.963029（均低于 0.98）→ 仍 FAIL；自动 RR 帧间变化 0.252% ≤ 0.5%（已达标）；B2 静态曝光辅助比 0.971309–0.971720 与之一致。阈值/ROI/水印未改 |
| D3D12 状态（真实 evaluate 窗口） | **PASS（新会话）；旧正式 527 保留** | [R5bD10-C0-Verdict.json](R5bD10-C0-Verdict.json)、[B2-Verdict.json](B2-Verdict.json)、[Editor.log](file:///E:/DLSSRR-Evidence/RR-B3R5bD10-C0-20261227-2/Editor.log)、[Editor.log](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/Editor.log) | 新 R5b `0xC0` 会话 8 次真实 evaluate 窗口（9 个 InfoQueue 窗口）0 severity Error/Corruption、0 Error 527、observedError/Corruption/708 全 0；B2 会话 180 个 evaluate 窗口全 0、无 527，RELEASE/ACK 干净。旧正式会话 8 条 Error 527 的原结论仅保留给旧证据，不再代表新构建 |
| 退役 / shutdown / Present restore | **PARTIAL** | [SdkStop.xml](file:///E:/DLSSRR-Evidence/RR-B3R5bD10-C0-20261227-2/SdkStop.xml)、[B2 SdkStop.xml](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/SdkStop.xml)、[B2-Verdict.json](B2-Verdict.json)、PlayerRun05 日志 | 新 R5b：RELEASE 11 lastWork 451 target/completed 459/461 精确 ACK、退役窗口干净；shutdown 0（465/466）、Present restore 0，`unloadResult=1`。B2：RELEASE 183 lastWork 3944 target/completed 3951/3953 精确 ACK，shutdown 0（3957/3958）、Present restore 0，`unloadResult=1`（`nvngx_dlssd.dll` 仍驻留）→ 已知延后项，不阻塞主流程、不强制卸载 |
| B2 单会话真实采集（Noisy/Classic/RR） | **FAIL（已执行，局部指标未达标）** | [B2-Verdict.json](B2-Verdict.json)、[B2-BudgetAndFrameAudit.json](B2-BudgetAndFrameAudit.json)、[B2Capture.xml](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/B2Capture.xml)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/Evidence.sha256) | 会话 `2f890f88…`：756/2100 相机帧、180/700 真实 evaluate（180 Success、0 fallback），单会话三路 static 60×3 + moving-camera 120×3 采集；首帧/输出/退役/审计通过；item 1 PASS，item 2/3 FAIL，item 5 缺 mask。B2 预算未超限 |
| 三路对照（C-VAL-01 items 1/2/3/6/8） | **FAIL（item 1 PASS；2/3/8 FAIL）** | [ThreeWayAndItem5.md](ThreeWayAndItem5.md)、[B2-Static.json](B2-Static.json)、[B2-Moving.json](B2-Moving.json)、[B2-Disocclusion.json](B2-Disocclusion.json)、[B2-StaticExposure.json](B2-StaticExposure.json) | 同会话/同帧/同 ROI：item 1 静态闪烁三路 PASS（RR max rel luma 0.0223%、MAD 0.0436%，无全黑）；item 2 运动 FAIL（RR-vs-Classic MAD 均值 2.9247% > 2%，最大 2.9465% ≤4%；Laplacian 比 35.02–43.12 远超 0.7–1.3，RR mean 0.009866 vs Classic 0.000245 / Noisy 0.001624）；item 3 遮挡解除窗口 0–7 FAIL（MAD 2.9452% >2%、|ΔY|>0.10 像素占比 3.1176% >0.5%、8/8 连续超阈）；item 6 输出无全黑/无 D3D12 错误；补充静态曝光比 0.971309–0.971720 FAIL |
| item 5 透明/粒子贡献 mask | **PARTIAL** | [ThreeWayAndItem5.md](ThreeWayAndItem5.md)、[Contribution02 Verified.txt](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorNoTransparency01/Contribution02/Verified.txt) | Classic mask 方法与原材质/玻璃/粒子数据（42 / 3,600 / 3,600 / 合并 7,200 像素）齐全；本次 B2 会话未导出 RR/Noisy 贡献 mask 与固定透明/粒子探针场景数据，无法计算覆盖面积差/保留率，如实 PARTIAL |
| 离线验证器 | **PASS** | [OfflineChecks.md](OfflineChecks.md) | `Test-CVal01Offline.py` 16/16、`Test-RRRunBudgetOffline.py` 33/33；新 R5b 清单 97/97、B2 清单 1,658/1,658 哈希一致；B2 预算审计退出 0 |
| 提交卫生（B3 预检查） | **PASS** | [OfflineChecks.md](OfflineChecks.md) | 无跟踪 `dll/exe/pdb/raw`；`Builds` 未跟踪；PLAN 下无 >1 MiB 文件；原始大证据在外置目录；本轮改动仅文档/校验脚本/测试驱动，保留未提交 |

## 一、DESIGN §10.2 11 项 Hard Gates（B3 核心门槛）

依据 [DESIGN §10.2](../../docs/DESIGN.md#L1040) 与 B2 停靠表逐项更新；本轮不改变既有门禁口径。

| Gate | 当前判定 | 证据 / 仍缺 |
|---|---|---|
| 1 当前帧新鲜带噪 HDR | **PARTIAL** | 生产同帧 Handler/InputColor 与 RTR/RTAO/RTGI/RTSSS/阴影/Quality RTGI fresh-noisy 单项证据齐全；B2 每票真实 fresh-noisy 输入与 180 次执行通过，首帧保存回执。缺：各适用场景入票前源与分支对照的完整归档 |
| 2 post/DoF/UI 顺序 | **PARTIAL** | 首帧 Native → BeforePost → 实际 Uber → LDR（新 R5b 与 B2 首帧均验证 Native==BeforePost==PostChainInput）；`C5UberInput01` 等隔离同帧；LocalPass 输出进入后处理。缺：DoF + 独立 UI 的 active RR 正例与 UI 不入输入 |
| 3 Guide 状态/尺寸/默认值 | **PARTIAL** | V4a/V4b/G8 审定；生产 9 raw + 6 mask、C-RT-01/03–10；InputColor 0xC0 零调用；新 R5b/B2 真实 evaluate 逐槽交接与 0 错误通过。缺：更广内容覆盖与逐槽独立参考回填 |
| 4 相机与物体同动 / MV / jitter | **PARTIAL / FAIL（画质项）** | 三路刚体零调用排演 489 帧；B2 已真实采集移动相机 120 帧三路并完成 item 2/3 判定，但 item 2/3 均 **FAIL**（见三路对照）；缺移动刚体真实 RR 与 MV/jitter 运行时日志、切镜/重建 |
| 5 失败状态/回退/锁存 | **PARTIAL** | fake 生命周期、隔离 GPU 回退、零调用未交接/确认抑制、自动 cut reset（B2 每会话首帧 reset true）。缺：真实 evaluate 失败的同帧整幅 fallback、`ActiveMode/LastExecutionOutcome/Availability` 与下一帧 Off/latch |
| 6 RR 与 SR 互斥 | **PARTIAL** | Classic/SR 回归与关闭路径真实 SR；RR 与 SR 注入门控测试。缺：active RR 帧无 SR 执行与 RR↔SR 往返矩阵的实际证据 |
| 7 DRS/固定输入/resize/重建/reset | **PARTIAL** | 固定尺寸 fake 回放、格式重建/旧描述符拒绝、双尺寸隔离对照；新会话 cut 后首票带 reset。缺：active RR 下尺寸/模式切换及恢复的实际重建、SDK reset 对照 |
| 8 evaluate 后恢复与安全退役 | **PARTIAL（D3D12 部分已 PASS；驻留延后）** | 新 R5b 8 次 evaluate 与 B2 180 次 evaluate 窗口均 0 validation error/0 Error 527，RELEASE/ACK 精确；post/UI 输出交接已证；仅 `unloadResult=1` 已知延后 PARTIAL。旧正式 527 仅保留给旧证据 |
| 9 C-VAL-01 三路定量 | **FAIL** | 已完成单会话三路采集与冻结测量：item 1 PASS；item 2/3/8 FAIL；item 5 PARTIAL（缺 mask）；item 6 输出/日志通过。总体仍 FAIL，根因是 RR 画面清晰度/噪声与亮度比未达冻结阈值，不改阈值/不伪造 PASS |
| 10 CoverageReport 与两条回退 | **PARTIAL** | 签收相机同帧 coverage 正例、撤销/缺 profile/Decal/Custom/折射拒绝负例、未交接回退与实际 Uber 正例、正式 RELEASE/ACK。缺：同一验收链两条回退全部正反例与真实 evaluate 失败恢复证据 |
| 11 V4a/V4b/G8 → R5b → B2 | **FAIL** | 专用范围 Guide 前置审定与多会话真实首帧存在；R5b/D10 新 `0xC0` 会话仍 FAIL（item 8 亮度比），B2 已按新口径真实执行但结果为 FAIL；缺：修复/定位 item 8 亮度比与 item 2/3 画质异常后重测通过 |

## 二、B3 通过门槛逐项核对（todolist §3.6）

| B3 门槛 | 判定 | 证据 / 缺口 |
|---|---|---|
| DESIGN §10.2 MVP Hard Gates 全部有证据 | **FAIL/PARTIAL** | 见上表：Gate 4/9/11 FAIL，Gate 8 仅驻留 PARTIAL，其余 PARTIAL；无可宣告全门通过 |
| 核心 supported profile 真实 RR active 且通过 Guide/temporal | **FAIL** | 静态 `Sponza_2 / Camera_1` 真实 RR 已有 180 次 evaluate、静态闪烁 PASS，但移动相机 item 2/3 FAIL、曝光比 FAIL；移动 opaque 刚体真实 RR、SSS 皮肤、RTR Performance 全矩阵未采/未通过 |
| 代表性透明/粒子/Forward 材质的 Supported 验证或 unsupported→ActiveMode=Off/经典路径 | **PARTIAL** | 拒绝负例与 Classic 诊断齐全（[Coverage.md](Coverage.md)）；缺 RR-active 支持样本与同链 `ActiveMode=Off` 经典路径正式验收；item 5 缺 RR/Noisy mask |
| 自动曝光、reset、resize、unsupported GPU/plugin fallback、SR/Classic 回归 | **PARTIAL** | LocalPass 自动曝光运行通过；固定/自动 reset（新会话首票 reset true）、resize/格式、unsupported/fallback、SR/Classic 回归有隔离/零调用/单测证据；active RR 全矩阵未采 |
| Windows Player 通过 | **PARTIAL** | Development Player 显式 opt-in 1370 帧、无 opt-in Classic 退出 0（[Player.md](Player.md)）；无 Player 画质/亮度定量、无 Release/再分发、`unloadResult=1` |
| B3 提交卫生预检查通过 | **PASS** | [OfflineChecks.md](OfflineChecks.md)：无 Dev DLL/未批准 SDK/Player build/大体积 raw 入库；canonical Summary/XML/小体积指标保留 |
| 文档与实现状态一致 | **PARTIAL → 本轮已同步** | 本文件与子报告以及 HANDOFF/todolist/B2 Summary 已按最新真实会话状态更新；不将计划或运行链路写成已支持/已通过 |

## 三、B3 专项状态（T8–T12 / evidence V6–V9）

| 项 | 判定 | 证据文件 |
|---|---|---|
| T8 运动/Jitter/MV（V6） | **FAIL（已测；画质未达标）** | [Motion.md](Motion.md)：移动相机 120 帧三路已真实采集，item 2/3 FAIL；无移动刚体真实 RR |
| T9 透明/SSS/材质覆盖（V9） | **PARTIAL** | [Coverage.md](Coverage.md)、[ThreeWayAndItem5.md](ThreeWayAndItem5.md)；item 5 贡献 mask 仍缺 RR/Noisy |
| T10 DOF/UI/Post 顺序 | **PARTIAL** | 见 Hard Gate 2；缺 DoF + 独立 UI 的 active RR 正例 |
| T11 Player 冒烟/清理（V8） | **PARTIAL** | [Player.md](Player.md)（Development Player 显式 opt-in 通过；Release 与画质定量未验证；DLL 驻留 PARTIAL） |
| T12 性能/VRAM/稳态（V9） | **FAIL（未测量）** | [Perf.md](Perf.md)；无帧时间/VRAM/GC CSV，缺 1000 帧稳态证据 |

**证据版本包现状（DESIGN §10.7）：** 仓内现有 [V5/Run-01](../evidence/V5/Run-01/Summary.md)（Forward StackLit 诊断）与 [V9/Run-01](../evidence/V9/Run-01/Transparency05.xml)（Classic 透明诊断）的局部记录；**V6/V7/V8 尚无正式 evidence/Run 包**；本轮 B2/R5b 结果以 [validation/B3](.) 与外置证据目录归档，不冒充完整版本包。

## 四、已知延后项（PARTIAL，暂从主流程跳过）

- **`nvngx_dlssd.dll` 停机后仍驻留（`unloadResult=1`）**：在原正式 R5b/D10、新 `0xC0` 会话（[SdkStop.xml](file:///E:/DLSSRR-Evidence/RR-B3R5bD10-C0-20261227-2/SdkStop.xml)）、B2 单会话（[SdkStop.xml](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/SdkStop.xml)）、Game View LocalPass 与 Development Player 均可复现；SDK shutdown 与 Present restore 本身成功。按既定口径标记为 **PARTIAL/延后研究**，不作为纹理泄漏或安全退役失败，不阻塞 B3 主线，不强制卸载；后续单独研究。真实 evaluate 后的 RELEASE/ACK 与退役窗口在本轮两个会话中均已复核干净。

## 五、本轮推进结果（可复算证据）

1. **R5b/D10 `0xC0` 真实复验**：会话 `a73cc5e1…` 使用含 InputColor=`0xC0` 契约的构建，112 帧/8 次真实 evaluate 全 Success；旧 Error 527 已消失（0 validation errors），自动 RR 帧间变化 0.252% 达标；固定/自动亮度比仍低于 0.98 → item 8 **FAIL**。见 [R5bD10.md](R5bD10.md)、[R5bD10-C0-Verdict.json](R5bD10-C0-Verdict.json)、`E:/DLSSRR-Evidence/RR-B3R5bD10-C0-20261227-2/`（97 条 Evidence 清单全匹配）。
2. **B2 单会话三路真实采集**：会话 `2f890f88…` 756/2100 帧、180/700 evaluate 全 Success；三路同会话同帧 static 60/lane + moving-camera 120/lane；用冻结 `Measure-CVal01.py` 测得 item 1 PASS、item 2/3 FAIL、补充静态曝光比 FAIL、item 6 输出与 D3D12 干净。见 [ThreeWayAndItem5.md](ThreeWayAndItem5.md)、[B2-Verdict.json](B2-Verdict.json)、`E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/`（1,658 条 Evidence 清单全匹配；预算审计退出 0）。
3. **异常记录（不改阈值）**：RR 移动/静态帧 Laplacian 方差（~0.00987）约为 Classic（~0.000245）的 40 倍、Noisy（~0.001624）的 6 倍，RR 与 Classic 亮度比稳定在 ~0.9713–0.9717；属于需定位的 RR 输出清晰度/噪声/亮度偏差，已如实 FAIL 留档，后续单独定位根因，不通过改阈值或改水印规避。
4. **离线验证器与卫生**：`Test-CVal01Offline.py` 16/16、`Test-RRRunBudgetOffline.py` 33/33；新证据清单 97/97 与 1,658/1,658 校验一致；受保护文件 before/after 哈希未变；无二进制/raw 入库。见 [OfflineChecks.md](OfflineChecks.md)。
5. **文档同步**：更新 [R5bD10.md](R5bD10.md)、[ThreeWayAndItem5.md](ThreeWayAndItem5.md)、[Motion.md](Motion.md)、[Coverage.md](Coverage.md)、[OfflineChecks.md](OfflineChecks.md)、[EvidenceHashes.txt](EvidenceHashes.txt) 及 HANDOFF/todolist/B2 Summary。

## 六、下一步（按优先级，均不重做接线）

1. **定位 R5b/D10 item 8 亮度比与 B2 item 2/3 画质异常**：在现有生产路径上排查 RR 输出为何相对 Classic 偏暗 ~2.9% 且 Laplacian 方差显著偏高；用新会话复测固定/自动亮度比 ∈ `[0.98,1.02]`、帧间变化 ≤ 0.5%、移动 MAD/Laplacian 与遮挡解除回到阈值内；保留原始帧与冻结口径。
2. **补 item 5 贡献 mask**：在固定透明/粒子测试场景或等效受控内容下，为 Noisy/Classic/RR 导出同判定、同 ROI 的贡献 mask，并用冻结 `Measure-CVal01.py coverage` 判定；当前如实 PARTIAL。
3. **补齐 Hard Gates 缺口**：active RR 的移动刚体 MV/jitter 日志、cut/resize/重建/reset、SR↔RR 互斥、真实 evaluate 失败 fallback/latch、透明/Forward/SSS 支持或 unsupported→Classic 同链、DoF+独立 UI 顺序。
4. **T11/T12 收尾**：Player 画质/亮度定量（如纳入范围）与性能/VRAM/GC/1000 帧稳态 CSV；最后进入 B4 清理与交接；`unloadResult=1` 继续作为延后研究项记录。

## 修订记录

- 2026-12-27（第二轮）：新增 R5b/D10 `0xC0` 真实会话（会话 `a73cc5e1…`，item 8 仍 FAIL，真实 evaluate 0 D3D12 错误/无 527）与 B2 单会话三路真实采集（会话 `2f890f88…`，756 帧/180 evaluate；item 1 PASS、item 2/3 FAIL、item 5 PARTIAL）；更新状态表/Hard Gates/专项状态/离线审计；未重做接线、未改冻结阈值/ROI/水印。
- 2026-12-27：基于 `1109b3b` 建立 B3 状态表与专项报告；原正式 R5b/D10 复算 FAIL 复核；B2/三路/item 5/运动/覆盖/Player/性能状态归档；提交卫生审计通过。

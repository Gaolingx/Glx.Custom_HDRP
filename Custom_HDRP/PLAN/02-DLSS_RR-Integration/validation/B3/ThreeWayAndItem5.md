# B2 单会话真实采集、三路对照与 item 5 贡献 mask 状态

**判定：B2 单会话真实采集已执行但总体 FAIL（item 1 PASS；item 2/3 FAIL；补充静态曝光 FAIL）；item 5 贡献 mask 仍 PARTIAL（不能计算 RR/Classic 覆盖面积与保留率）。** 基线 `1109b3b`，2026-12-27；只记录证据与验收结果，不修改冻结阈值/ROI/水印，不重做接线。

## B2 单会话真实采集（已完成）

- 会话 `2f890f8838f848139dde29de6cab4781`（证据目录 `E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/`，[B2Verdict.json](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/B2Verdict.json)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/Evidence.sha256) 1,658 条、[B2Capture.xml](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/B2Capture.xml)、[BudgetAndFrameAudit.json](file:///E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/BudgetAndFrameAudit.json)）。
- 预算：**1 会话 / 756 相机帧（上限 2,100）/ 180 真实 evaluate（上限 700）**，180 次全部 Success、0 fallback；`B2Capture.xml` 结果 `CapturedNotMeasured`，审计退出 0，`nativeEvaluateCalls=180`。
- 采集：固定曝光 0.208333328、640×360 RGBA8 sRGB、全帧 ROI；同会话三路（Noisy/Classic/RR）`static` 60 帧/路（固定相机）+ `moving` 120 帧/路（相机平移采样），共 540 张 LDR capture；RR 静态 60 + 运动 120 个样本均有回执与 SDK 成功。
- 首帧/输出：admission 246 / unity 247 / ticket 3 / boundary 884 / completed 890、SDK 返回 0、reset true；5 个 FP16 读回各 230,400 像素全有限、230,400 RGB 异于独立回退、225,581 非零；`FirstRR.png` SHA-256 `eabb9564fab380ad5ccf1c8268e6705a55e9e8b1c8e555aaced40e37a8fa492b` 与 `execution/246/Final.png` 一致。
- 退役/状态：180 个 evaluate 窗口 InfoQueue 全 0（0 Error/Corruption/708）、无 Error 527；RELEASE 183 lastWork 3944 → target/completed 3951/3953 精确 ACK；SDK shutdown 0（3957/3958）、Present restore 0，`unloadResult=1`（已知延后 PARTIAL）；`Control.xml` 的 `Incomplete` 仅因该已知卸载错误。
- 受保护文件 before/after 一致；冻结工具 `Measure-CVal01.py` SHA-256 `b3de39e0…`；离线自测 16/16 与预算审计 33/33。

### C-VAL-01 测量结果（冻结口径）

| item | 判定 | 数值（均为同会话三路/全帧 ROI） | 文件 |
|---|---|---|---|
| item 1 静态闪烁 | **PASS** | RR maxRelativeLumaChange 0.00022299（0.0223%）、maxTemporalMAD 0.00043573（0.0436%）；Noisy 0.0000851 / 0.0028709；Classic 0.0001119 / 0.0012311；三路均 ≤0.5% 且无全黑帧 | [B2-Static.json](B2-Static.json)、[B2-Static.txt](B2-Static.txt) |
| item 2 运动相机 | **FAIL** | RR-vs-Classic MAD 均值 0.02924697（2.9247% > 2%）、最大 0.02946502（2.9465% ≤ 4%）；Laplacian 方差比 35.024–43.125（阈值 0.7–1.3）；Laplacian 均值 RR 0.009866 / Classic 0.000245 / Noisy 0.001624；坏帧 120/120 | [B2-Moving.json](B2-Moving.json)、[B2-Moving.txt](B2-Moving.txt) |
| item 3 遮挡解除窗口 0–7 | **FAIL** | MAD 最大 0.02945234（>2%）；亮度差 >0.10 像素占比最大 0.0311762（3.1176% >0.5%）；超阈帧 8/8，最多连续 8（≥3 即 fail），ghostingFail true | [B2-Disocclusion.json](B2-Disocclusion.json)、[B2-Disocclusion.txt](B2-Disocclusion.txt) |
| item 6 输出/日志 | **PASS** | 无全黑帧（0）；RGBA8 LDR 无 NaN/Inf 可表达，FP16 读回全有限；D3D12 validation error 0、无 Error 527；日志/回执齐全 | [B2-Verdict.json](B2-Verdict.json) |
| 补充静态曝光（item 8 参考） | **FAIL** | RR/Classic 亮度比 0.9713089–0.9717205（<0.98）；maxFrameChangeRR 0.00022299（≤0.5%）、Classic 0.00011192；与 R5b/D10 新会话 0.9713–0.9717 一致；不改 item 8 冻结结论 | [B2-StaticExposure.json](B2-StaticExposure.json)、[B2-StaticExposure.txt](B2-StaticExposure.txt) |

**异常记录（不规避、不改阈值）**：RR 画面在运动/遮挡解除下相对 Classic 的 Laplacian 方差高约 40 倍、MAD 约 2.93%，同时亮度稳定偏暗约 2.87%（比值 ~0.9713–0.9717）。两者为当前生产路径真实输出特性，需定位根因后重测；本轮按冻结口径如实 FAIL。

## 三路对照（Noisy / Classic / RR）

| 路 | 本轮真实证据 | 仍缺 |
|---|---|---|
| Noisy | 同会话 static 60 帧 + moving 120 帧，640×360 RGBA8 sRGB，全帧 ROI；`RRBranchProbe.noisy` 真实分支 | 固定透明/粒子探针场景与 item 5 mask |
| Classic | 同会话同帧 static 60 + moving 120，真实 Classic 后处理（RTR 降噪） | 同上 |
| RR | 同会话同帧 static 60 + moving 120，180 次真实 SDK evaluate 全 Success；item 1 PASS、item 2/3 FAIL、静态曝光比 FAIL | 同上；需定位画质/亮度根因 |
| 旧证据 | 原正式 R5b/D10 固定/自动各 4 对、Game View LocalPass、Development Player 1370 帧运行链路等仅复用不重跑 | 不拼入本 B2 会话 |

结论：三路同会话/同帧/同 ROI 采集已补齐，三路定量判定已给出（总体 **FAIL**）；C-VAL-01 测量工具（[Measure-CVal01.py](../Measure-CVal01.py)，冻结定义，`static`/`moving`/`disocclusion`/`exposure`/`coverage` 子命令，离线 16/16）已实际用于本轮结果。

## item 5 贡献 mask（透明/粒子/SSS）

冻结定义（[DESIGN §10.3 C-VAL-01 item 5](../../docs/DESIGN.md#L1071)）：固定透明/粒子测试场景中由测试 harness 导出透明/粒子贡献 mask（仅透明/粒子层有贡献或 alpha coverage > 0），Noisy/Classic/RR 使用同一判定与同一 ROI；覆盖面积 = mask 像素数 / 全帧像素数；面积差 = `|coverage_RR − coverage_Classic|`（百分点）≤ 2；不消失要求 `coverage_Classic > 0` 时 `coverage_RR > 0` 且 `coverage_RR ≥ 0.98 × coverage_Classic`；拖影/重影按第 2/3 条；SSS 按第 2 条且符合 C-RT-10。

已具备：
- **mask 判定方法与 Classic 实测**：[Contribution02 Verified.txt](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorNoTransparency01/Contribution02/Verified.txt) 在同一 640×360 Sponza 相机、同一次渲染的 `RenderTransparency` 前后 RGBA16F 中按实际改变 RGB 定义 mask；原透明材质组 42 像素、单玻璃 3,600（1.5625%）、单真实 `ParticleSystemRenderer` 3,600（1.5625%）、两者合并 7,200（3.125%），探针 50% 混合与 FP16 参考差 0 ULP；未启用 RR/SR/SDK/evaluate。
- **生产同帧透明几何**：[C5SponzaTransparencyGeometry01.xml](../B2/WP-G/C5SponzaTransparencyGeometry01.xml#L23) 在签收 `Sponza_2 / Camera_1` 验证 4 个原透明挂链槽组级 4 个 RGB 变化像素、透明前后深度/MV 逐位不变；`ColorBeforeTransparency` / `InputColor` 与同帧源逐位一致；`Off/NotSubmitted`、零真实 evaluate。
- **AlphaTest 同帧分组**：[C5SponzaAlphaTest01.xml](../B2/WP-G/C5SponzaAlphaTest01.xml) 定位 192 个 Ivy 与 37 个 Vase_Round_Plants 像素；组级 net 变化，不按槽分摊；`Off/NotSubmitted`。
- **SSS Guide**：C-RT-10 同帧公式与关闭省略已在隔离/生产同帧独立参考中通过（见 [G8-GuideContract.md](../B2/WP-G/G8-GuideContract.md)）。
- **测量子命令**：`python validation/Measure-CVal01.py coverage --size WxH --classic-mask <file> --rr-mask <file>`；阈值 `areaDeltaPoints=2.0`、`retain=0.98`；离线自测 16/16 包含 coverage 边界用例。

仍缺（导致 PARTIAL，不能算 PASS）：
- 本轮 B2 会话只导出最终 LDR capture（`captures/{static,moving}/{noisy,classic,rr}/*.raw`）与执行 FP16 读回，没有导出透明/粒子贡献 mask；冻结 `RRGuideCapture` 生产路径当前只在 RR 请求时采集 guide，Noisy/Classic 尚无同判定 mask 导出，且本轮未构建固定透明/粒子探针场景；
- 因此没有同一次采集/同判定/同 ROI 的 **RR 贡献 mask** 与 **Noisy 贡献 mask**，无法计算 `coverage_RR`、`areaDeltaPoints`、`retainRatio`，item 5 维持 PARTIAL（不伪造 mask，不用跨事件差异生成 mask）；
- 透明/粒子/SSS 的真实 RR-active 场景（含固定透明/粒子探针或等效内容）与 coverage preflight / `RRGuideCoverageReport` 的同链一致性证据仍缺。

## 建议补齐方式（只补证据与验收）

1. 基于当前生产路径，在独立采集会话中建立固定透明/粒子探针场景（或等效受控内容），为 Noisy/Classic/RR 导出同帧、同判定、同 ROI 的贡献 mask，保留执行回执/FP16 取证/预算审计。
2. 用冻结 `Measure-CVal01.py coverage` 计算 item 5，并附 SHA-256 归档到 `validation/B3`；不得用跨事件两张 Guide 或 `StopNaNs` 差异生成 mask。
3. 保持 `Sponza_2 / Camera_1` 静态签收范围与 `expectedDynamicKeys` 空集不变；若需固定透明/粒子测试场景，按 DESIGN 场景规则独立记录，不改变正式 Profile。

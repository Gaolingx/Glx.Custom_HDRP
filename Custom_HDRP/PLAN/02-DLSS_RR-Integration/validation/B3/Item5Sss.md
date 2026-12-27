# C-VAL-01 item 5 固定 SSS 贡献 mask 实测（2026-12-27）

**判定：item 5 固定 HDRP/Lit SSS 受控子项 PASS（受控内容 = Sponza_2 / Camera_1 固定相机 + 1 个固定 HDRP/Lit 亚表面散射球体探针，640×360 全帧 ROI）；冻结阈值/ROI/水印/原始画面未改，未用跨事件或 StopNaNs 差异生成 mask。** 与 [Item5.md](Item5.md)（Sponza 挂链透明几何）和 [Item5Particles.md](Item5Particles.md)（固定透明粒子）共同覆盖透明/粒子/SSS 贡献；通用 Forward/StackLit/LayeredLit 的 RR-active 支持仍未补，T9 总体保持 **PARTIAL**。

## 会话与采集

- 会话 `f8eba50125094493a960e6535203dcb2`，证据目录 `E:/DLSSRR-Evidence/RR-B3Item5Sss-20261227-4/`（[Item5Capture.xml](file:///E:/DLSSRR-Evidence/RR-B3Item5Sss-20261227-4/Item5Capture.xml)、[Item5SssCapture.xml](file:///E:/DLSSRR-Evidence/RR-B3Item5Sss-20261227-4/Item5SssCapture.xml)、[FirstRR.xml](file:///E:/DLSSRR-Evidence/RR-B3Item5Sss-20261227-4/FirstRR.xml)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3Item5Sss-20261227-4/Evidence.sha256) 131 条全部校验一致）。
- 运行参数：`-force-d3d12 -force-d3d12-debug -glxRRLocalEditorHost -glxRRLiveEvaluation -glxRRB2Capture -glxRRItem5Capture -glxRRItem5Sss -glxRRReleaseInfoQueueProbe -executeMethod GlxRREditorHostControl.Start`（[Command.txt](file:///E:/DLSSRR-Evidence/RR-B3Item5Sss-20261227-4/Command.txt)、[Env.txt](file:///E:/DLSSRR-Evidence/RR-B3Item5Sss-20261227-4/Env.txt)）。
- 采集范围：固定曝光 0.208333328、640×360 RGBA16F 回读（8 bytes/px）、静态相机 640×360 RGBA8 LDR；同会话三路 Noisy / Classic / RR 各 4 帧（8 帧预热后、每路 4 个样本），共 72 相机帧 / 4 次真实 evaluate（均 Success，0 fallback；[RenderBudget.jsonl](file:///E:/DLSSRR-Evidence/RR-B3Item5Sss-20261227-4/RenderBudget.jsonl) 与 `Item5Capture.xml` 一致）。
- 受控 SSS 探针：验证驱动在固定相机前 1.2 m、右偏 0.18 m 处创建 1 个 HDRP/Lit 球体（scale 0.55、`_MaterialID=0`（LitSSS）、`_MATERIAL_FEATURE_SUBSURFACE_SCATTERING=true`、`_DiffusionProfileHash=3.66244841`（默认 profile 的克隆副本注册到全局 Volume `DiffusionProfileList`）、renderQueue 2000、不透明）。仅验证夹具，不改变生产 RR 接线。
- 执行窗口：4 次 evaluate 的 InfoQueue 均 `observedError=0 observedCorruption=0 observed708=0`、无 Error 527；RELEASE ticket 7，lastWork 318 → target 329 / completed 332 精确 ACK；`Editor.log` 无 `severity=Error`。
- 退出：SDK shutdown `0`（target 335 / completed 336）、Present restore `0`、`unloadResult=1`（`nvngx_dlssd.dll` 仍驻留，已知 PARTIAL 延后项）；`Control.xml` 的 `Incomplete` 仅记录该已知卸载错误。
- 受保护文件：`Protected.before.sha256 == Protected.after.sha256`（6/6 一致）。

## 同判定、同 ROI 的贡献 mask

- 方法：在 HDRP `RenderSubsurfaceScattering` 前后对同一渲染的 `colorBuffer` 各做一次同帧显式 640×360 范围 AsyncGPUReadback（RGBA16F）；逐像素比较 before/after 前 6 字节（RGB），任一字节变化记为 SSS 贡献 `1`。Noisy / Classic / RR 使用完全相同的判定、渲染事件与全帧 ROI，不跨事件、不使用 StopNaNs 差异。
- 导出结果（`Item5Capture.xml` 12 个 `<item5SssMask>`，三路各 4 帧，640×360，`bytesPerPixel=8`）：
  - 12/12 mask 与独立复算的前后 RGB 差异集合逐像素一致；同 ordinal 的三路 mask 逐字节相等（`Noisy == Classic == RR`）。
  - mask 像素数：ordinal 0/1/2/3 = 26,099 / 26,087 / 26,100 / 26,085 px（coverage 11.3277% / 11.3225% / 11.3281% / 11.3216%），首末像素位于球体投影区域（firstPixel 18,090–18,092、lastPixel 172,549–173,188）。
  - 与透明基线会话 `E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2/` 同 ordinal 对比：新增 SSS 覆盖 26,093 / 26,081 / 26,097 / 26,079 px；证明 SSS 探针确实进入同帧 SSS 贡献 mask。

## 冻结 Measure-CVal01.py coverage 判定

工具 SHA-256 `b3de39e024f458b08edf9624a79d3d90a53385ebcde38b163fafd3044bef9fd4`（未修改），命令（ordinal `NNN`）：

```text
python validation/Measure-CVal01.py coverage --size 640x360 \
  --classic-mask <evidence>/masksSss/static/Classic/NNN-Contribution.mask \
  --rr-mask      <evidence>/masksSss/static/RR/NNN-Contribution.mask \
  --json validation/B3/B3-Item5Sss-Coverage-NNN.json
```

| ordinal | coverageClassic | coverageRR | areaDeltaPoints | retainRatio | survived | verdict | 归档 |
|---|---|---|---|---|---|---|---|
| 000 | 0.11327690972 | 0.11327690972 | 0.0 | 1.0 | true | **PASS** | [B3-Item5Sss-Coverage-000.json](B3-Item5Sss-Coverage-000.json) / [.txt](B3-Item5Sss-Coverage-000.txt) |
| 001 | 0.11322482639 | 0.11322482639 | 0.0 | 1.0 | true | **PASS** | [B3-Item5Sss-Coverage-001.json](B3-Item5Sss-Coverage-001.json) / [.txt](B3-Item5Sss-Coverage-001.txt) |
| 002 | 0.11328125 | 0.11328125 | 0.0 | 1.0 | true | **PASS** | [B3-Item5Sss-Coverage-002.json](B3-Item5Sss-Coverage-002.json) / [.txt](B3-Item5Sss-Coverage-002.txt) |
| 003 | 0.11321614583 | 0.11321614583 | 0.0 | 1.0 | true | **PASS** | [B3-Item5Sss-Coverage-003.json](B3-Item5Sss-Coverage-003.json) / [.txt](B3-Item5Sss-Coverage-003.txt) |

阈值保持冻结值：`areaDeltaPoints ≤ 2.0`（实测 0.0）、`retainRatio ≥ 0.98`（实测 1.0）。`Measure-CVal01.py` 未修改。

## 离线审计

- 脚本：[Verify-Item5Sss.py](Verify-Item5Sss.py)（stdlib-only，只读证据目录；独立复算 12 个 mask、同帧三路逐字节相等、SSS 相对透明基线新增覆盖、冻结 coverage 结果、预算/Release/InfoQueue/受保护文件）。
- 命令：`python validation/B3/Verify-Item5Sss.py --json validation/B3/Item5SssAudit.json --txt validation/B3/Item5SssAudit.txt`
- 结果：**90/90 检查通过，`verdict=PASS`**；产出 [Item5SssAudit.json](Item5SssAudit.json) / [Item5SssAudit.txt](Item5SssAudit.txt)。

## 失败尝试与修正（保留不覆盖）

- `RR-B3Item5Sss-20261227-1/`：默认 DiffusionProfile 资产按包路径加载失败（`Item5 SSS default diffusion profile missing.`），无 `Item5Capture.xml`。
- `RR-B3Item5Sss-20261227-2/`：改用 `HDMaterial.SetDiffusionProfile` 时对临时材质调用 `MaterialExternalReferences.AddObjectToAsset` 失败（`Adding asset to object GLX Item5 SSS Fixture failed.`），无 mask。
- `RR-B3Item5Sss-20261227-3/`：跳过外部引用并直接写 hash，但 `_MaterialID` 仍为默认 Standard，`HDMaterial.ValidateMaterial` 关闭了 SSS 关键字（`keyword="false"`），SSS 贡献仅 173–177 px（背景残留），不作正式证据。
- `RR-B3Item5Sss-20261227-4/`：补 `_MaterialID=0`（LitSSS）后 SSS 关键字为 true、SSS 覆盖 26,085–26,100 px，coverage 4/4 PASS，正式签收。

## 范围与未覆盖

- 本结果是 item 5 固定 SSS 探针的真实同会话三路测量；与透明几何、固定透明粒子共同支持 item 5 透明/粒子/SSS 贡献，不扩大为 T9 全通过。
- 通用 Forward / StackLit / LayeredLit 的 RR-active 支持与同链 `ActiveMode=Off` 恢复仍未验证；[Coverage.md](Coverage.md) T9 与 [Summary.md](Summary.md) T9 维持 **PARTIAL**。
- 未改动冻结阈值/ROI/水印/原始画面；未改变生产 RR 路径；item 8 与 item 2/3 冻结 FAIL 结论与开发版 SDK 水印根因保持不变（见 [RootCause-Watermark.md](RootCause-Watermark.md)）。

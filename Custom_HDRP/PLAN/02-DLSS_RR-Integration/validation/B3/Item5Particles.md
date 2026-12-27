# C-VAL-01 item 5 固定透明粒子贡献 mask 实测（2026-12-27）

**判定：item 5 固定透明粒子受控子项 PASS（受控内容 = Sponza_2 / Camera_1 固定相机 + 12 个固定透明 HDRP/Unlit 粒子探针，640×360 全帧 ROI）；冻结阈值/ROI/水印/原始画面未改，未用跨事件或 StopNaNs 差异生成 mask。** 与 [Item5.md](Item5.md) 的 Sponza 挂链透明几何子项共同覆盖透明贡献；SSS 皮肤与通用 Forward/StackLit/LayeredLit 仍缺，T9 总体保持 **PARTIAL**。

## 会话与采集

- 会话 `de50eef46668412db13949379c9818ce`，证据目录 `E:/DLSSRR-Evidence/RR-B3Item5Particles-20261227-4/`（[Item5Capture.xml](file:///E:/DLSSRR-Evidence/RR-B3Item5Particles-20261227-4/Item5Capture.xml)、[B2Capture.xml](file:///E:/DLSSRR-Evidence/RR-B3Item5Particles-20261227-4/B2Capture.xml)、[FirstRR.xml](file:///E:/DLSSRR-Evidence/RR-B3Item5Particles-20261227-4/FirstRR.xml)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3Item5Particles-20261227-4/Evidence.sha256) 93 条全部校验一致）。
- 运行参数：`-force-d3d12 -force-d3d12-debug -glxRRLocalEditorHost -glxRRLiveEvaluation -glxRRB2Capture -glxRRItem5Capture -glxRRItem5Particles -glxRRReleaseInfoQueueProbe -executeMethod GlxRREditorHostControl.Start`（[Command.txt](file:///E:/DLSSRR-Evidence/RR-B3Item5Particles-20261227-4/Command.txt)、[Env.txt](file:///E:/DLSSRR-Evidence/RR-B3Item5Particles-20261227-4/Env.txt)）。
- 采集范围：固定曝光 0.208333328、640×360 RGBA16F 回读（8 bytes/px）、静态相机 640×360 RGBA8 LDR；同会话三路 Noisy / Classic / RR 各 4 帧（8 帧预热后、每路 4 个样本），共 72 相机帧 / 4 次真实 evaluate（均 Success，0 fallback；[RenderBudget.jsonl](file:///E:/DLSSRR-Evidence/RR-B3Item5Particles-20261227-4/RenderBudget.jsonl) 与 `Item5Capture.xml` 一致）。
- 受控粒子探针：验证驱动在固定相机前 1.2 m 处创建 12 个固定透明 Billboard 粒子（`HDRP/Unlit`，`_SurfaceType=1`、`_BlendMode=0` 透明 alpha 混合、`_SrcBlend=SrcAlpha/5`、`_DstBlend=OneMinusSrcAlpha/10`、`_ZWrite=0`、`renderQueue=3000`、`particles=12 / emitted=12 / playing=true`、速度 0、生命周期 100000 s）。仅验证驱动夹具，不改变生产 RR 接线。
- 执行窗口：4 次 evaluate 的 InfoQueue 均 `observedError=0 observedCorruption=0 observed708=0`、无 Error 527；RELEASE ticket 7，lastWork 292 → target 301 / completed 303 精确 ACK；`Editor.log` 无 `severity=Error`。
- 退出：SDK shutdown `0`（target 307 / completed 308）、Present restore `0`、`unloadResult=1`（`nvngx_dlssd.dll` 仍驻留，已知 PARTIAL 延后项）；`Control.xml` 的 `Incomplete` 仅记录该已知卸载错误。
- 受保护文件：`Protected.before.sha256 == Protected.after.sha256`（6/6 一致）。

## 同判定、同 ROI 的贡献 mask

- 方法：与 [Item5.md](Item5.md) 相同，在 HDRP `RenderTransparency` 前后对同一渲染的 `colorBuffer` 各做一次同帧显式 640×360 范围 AsyncGPUReadback（RGBA16F）；逐像素比较 before/after 前 6 字节（RGB），任一字节变化记为透明贡献 `1`。Noisy / Classic / RR 使用完全相同的判定、渲染事件与全帧 ROI，不跨事件、不使用 StopNaNs 差异。
- 导出结果（`Item5Capture.xml` 12 个 `<item5Mask>`，三路各 4 帧，640×360，`bytesPerPixel=8`）：
  - 12/12 mask 与独立复算的前后 RGB 差异集合逐像素一致；同 ordinal 的三路 mask 逐字节相等（`Noisy == Classic == RR`）。
  - mask 像素数：ordinal 0/3 = 6,150 px（coverage `0.0266927083` = 2.6693%），ordinal 1 = 6,049 px（`0.0262543403` = 2.6254%），ordinal 2 = 6,139 px（`0.0266449653` = 2.6645%）。
  - 与透明基线会话 `E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2/` 同 ordinal 对比：新增粒子覆盖 6,120 / 6,030 / 6,120 / 6,120 px，缺失基线像素 0；证明粒子探针确实进入同帧透明贡献 mask。
  - 三路 `000-LDR.raw` 均与透明基线不同，粒子已进入最终画面。

## 冻结 Measure-CVal01.py coverage 判定

工具 SHA-256 `b3de39e024f458b08edf9624a79d3d90a53385ebcde38b163fafd3044bef9fd4`（未修改），命令（ordinal `NNN`）：

```text
python validation/Measure-CVal01.py coverage --size 640x360 \
  --classic-mask <evidence>/masks/static/Classic/NNN-Contribution.mask \
  --rr-mask      <evidence>/masks/static/RR/NNN-Contribution.mask \
  --json validation/B3/B3-Item5Particles-Coverage-NNN.json
```

| ordinal | coverageClassic | coverageRR | areaDeltaPoints | retainRatio | survived | verdict | 归档 |
|---|---|---|---|---|---|---|---|
| 000 | 0.02669270833 | 0.02669270833 | 0.0 | 1.0 | true | **PASS** | [B3-Item5Particles-Coverage-000.json](B3-Item5Particles-Coverage-000.json) / [.txt](B3-Item5Particles-Coverage-000.txt) |
| 001 | 0.02625434028 | 0.02625434028 | 0.0 | 1.0 | true | **PASS** | [B3-Item5Particles-Coverage-001.json](B3-Item5Particles-Coverage-001.json) / [.txt](B3-Item5Particles-Coverage-001.txt) |
| 002 | 0.02664496528 | 0.02664496528 | 0.0 | 1.0 | true | **PASS** | [B3-Item5Particles-Coverage-002.json](B3-Item5Particles-Coverage-002.json) / [.txt](B3-Item5Particles-Coverage-002.txt) |
| 003 | 0.02669270833 | 0.02669270833 | 0.0 | 1.0 | true | **PASS** | [B3-Item5Particles-Coverage-003.json](B3-Item5Particles-Coverage-003.json) / [.txt](B3-Item5Particles-Coverage-003.txt) |

阈值保持冻结值：`areaDeltaPoints ≤ 2.0`（实测 0.0）、`retainRatio ≥ 0.98`（实测 1.0）。`Measure-CVal01.py` 未修改。

## 离线审计

- 脚本：[Verify-Item5Particles.py](Verify-Item5Particles.py)（stdlib-only，只读证据目录；独立复算 12 个 mask、同帧三路逐字节相等、粒子相对透明基线新增覆盖、冻结 coverage 结果、预算/Release/InfoQueue/受保护文件）。
- 命令：`python validation/B3/Verify-Item5Particles.py --json validation/B3/Item5ParticlesAudit.json --txt validation/B3/Item5ParticlesAudit.txt`
- 结果：**78/78 检查通过，`verdict=PASS`**；产出 [Item5ParticlesAudit.json](Item5ParticlesAudit.json) / [Item5ParticlesAudit.txt](Item5ParticlesAudit.txt)。

## 失败尝试与修正（保留不覆盖）

- `RR-B3Item5Particles-20261227-1/`：首次夹具编译失败（`ParticleSystemRenderer` 属性拼写/`receipt` 作用域），无 `Control.xml`。
- `RR-B3Item5Particles-20261227-2/`：运行时 `Item5 HDRP particle template missing.`（`@14.0.12` 程序包路径未解析），随后增加无版本包路径与 `HDRP/Unlit` 回退。
- `RR-B3Item5Particles-20261227-3/`：72 帧/4 evaluate/12 mask 执行成功，但粒子材质只设 surface/blend 关键字，未设 `_SrcBlend/_DstBlend/_ZWrite` 且粒子处于 Pause，导致 Noisy/Classic LDR 与透明基线逐字节相同、mask 仍仅 30/19/19/30 px（粒子未渲染）。保留为未采到粒子的失败尝试，不作正式证据。
- `RR-B3Item5Particles-20261227-4/`：补透明混合状态值与 `Play` 后重跑成功，粒子覆盖新增 ≥6,030 px、coverage 4/4 PASS。

## 范围与未覆盖

- 本结果是 item 5 固定透明粒子受控子项的真实同会话三路测量；与 [Item5.md](Item5.md) 挂链透明内容共同支持 item 5 透明/粒子贡献，不扩大为 T9 全通过。
- SSS 皮肤、通用 Forward/StackLit/LayeredLit 的 RR-active 支持与同链 `ActiveMode=Off` 恢复仍未验证；[Coverage.md](Coverage.md) T9 与 [Summary.md](Summary.md) T9 维持 **PARTIAL**。
- 未改动冻结阈值/ROI/水印/原始画面；未改变生产 RR 路径；item 8 与 item 2/3 冻结 FAIL 结论与开发版 SDK 水印根因保持不变（见 [RootCause-Watermark.md](RootCause-Watermark.md)）。

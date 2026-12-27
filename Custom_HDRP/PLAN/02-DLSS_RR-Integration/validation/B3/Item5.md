# C-VAL-01 item 5 透明贡献 mask 实测（2026-12-27）

**判定：item 5 透明贡献子项 PASS（受控内容 = Sponza_2 / Camera_1 固定相机下的挂链透明几何，640×360 全帧 ROI）；粒子 / SSS 仍未测试，T9 总体保持 PARTIAL。** 冻结阈值/ROI/水印/原始画面未改；不用跨事件差异或 StopNaNs 差异生成 mask。

## 会话与采集

- 会话 `df297c1c828644259a385ada90d67cd3`，证据目录 `E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2/`（[Item5Capture.xml](file:///E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2/Item5Capture.xml)、[B2Capture.xml](file:///E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2/B2Capture.xml)、[FirstRR.xml](file:///E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2/FirstRR.xml)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2/Evidence.sha256) 90 条全部校验一致）。
- 运行参数：`-force-d3d12 -force-d3d12-debug -glxRRLocalEditorHost -glxRRLiveEvaluation -glxRRB2Capture -glxRRItem5Capture -glxRRReleaseInfoQueueProbe -executeMethod GlxRREditorHostControl.Start`（[Command.txt](file:///E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2/Command.txt)、[Env.txt](file:///E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2/Env.txt)）。
- 采集范围：固定曝光 0.208333328、640×360 RGBA16F 回读（8 bytes/px）、静态相机 640×360 RGBA8 LDR；同会话三路 Noisy / Classic / RR 各 4 帧（8 帧预热后、每路 4 个样本），共 72 相机帧 / 4 次真实 evaluate（均 Success，0 fallback；[RenderBudget.jsonl](file:///E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2/RenderBudget.jsonl) 与 `B2Capture.xml` 一致）。
- 执行窗口：4 次 evaluate 的 InfoQueue 均 `observedError=0 observedCorruption=0 observed708=0`、无 Error 527；RELEASE/retirement 窗口 0 错误；首帧 `admission=68 ticket=3 boundary=256 completed=264 sdkResult=0 reset=true`；`FirstRR.png` SHA-256 `300c596a…`。
- 退出：SDK shutdown `0`（target 308 / completed 309）、Present restore `0`、`unloadResult=1`（`nvngx_dlssd.dll` 仍驻留，已知 PARTIAL 延后项）；`Control.xml` 的 `Incomplete` 仅记录该已知卸载错误，不影响采集与测量。
- 受保护文件：`Protected.before.sha256 == Protected.after.sha256`（6/6 一致）。

## 同判定、同 ROI 的贡献 mask

- 方法：在 HDRP `RenderTransparency` 前后对同一渲染的 `colorBuffer` 各做一次同帧显式范围 AsyncGPUReadback（640×360、RGBA16F）；对每像素比较 before/after 的前 6 个字节（RGB），任一字节变化即记为透明贡献 `1`，否则 `0`。三路使用完全相同的判定与全帧 ROI，mask 直接由同一次渲染事件的前后颜色差异产生，不是跨事件或 StopNaNs 差异。
- 实现位置（仅 Editor 验证挂钩，不影响生产路径，仅当验证驱动设置 hook 时生效）：
  - [RRGuideCapture.cs](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/RR/RRGuideCapture.cs)：`#if UNITY_EDITOR` 下新增 `ProductionTransparencyMaskCamera`、`ProductionTransparencyMask`、`ReadTransparencyMaskReference(graph, color, stage, size)`；显式 8 参数矩形读回 `RequestAsyncReadback(src, 0, 0, size.x, 0, size.y, 0, 1, cb)`。
  - [HDRenderPipeline.RenderGraph.cs](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.RenderGraph.cs)：在 `RenderTransparency` 前/后调用上述 hook，传入 `hdCamera.actualWidth/Height`。
  - 驱动 [Run-EditorHostControl.cs](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/02-DLSS_RR-Integration/validation/Run-EditorHostControl.cs) 的 `-glxRRItem5Capture` 分支导出每路每样本的 `Before.raw` / `After.raw` / `Contribution.mask`（`masks/static/{Noisy,Classic,RR}/NNN-*`）并写入 `<item5Mask>` 回执。
- 导出结果（`Item5Capture.xml` 12 个 `<item5Mask>`，三路各 4 帧，640×360，`bytesPerPixel=8`）：
  - 每帧 mask 与独立复算的前后 RGB 差异集合逐像素一致（12/12）。
  - 同 ordinal 的三路 mask 逐字节相等：`Noisy == Classic == RR`。
  - mask 像素数：ordinal 0/3 = 30 px（coverage `0.00013020833333333333` = 0.0130%），ordinal 1/2 = 19 px（coverage `0.00008246527777777778` = 0.00825%）；像素位于挂链透明几何区域。

## 冻结 Measure-CVal01.py coverage 判定

工具 SHA-256 `b3de39e024f458b08edf9624a79d3d90a53385ebcde38b163fafd3044bef9fd4`，命令（ordinal `NNN`）：

```text
python validation/Measure-CVal01.py coverage --size 640x360 \
  --classic-mask <evidence>/masks/static/Classic/NNN-Contribution.mask \
  --rr-mask      <evidence>/masks/static/RR/NNN-Contribution.mask \
  --json validation/B3/B3-Item5-Coverage-NNN.json
```

| ordinal | coverageClassic | coverageRR | areaDeltaPoints | retainRatio | survived | verdict | 归档 |
|---|---|---|---|---|---|---|---|
| 000 | 0.00013020833 | 0.00013020833 | 0.0 | 1.0 | true | **PASS** | [B3-Item5-Coverage-000.json](B3-Item5-Coverage-000.json) / [.txt](B3-Item5-Coverage-000.txt) |
| 001 | 0.00008246528 | 0.00008246528 | 0.0 | 1.0 | true | **PASS** | [B3-Item5-Coverage-001.json](B3-Item5-Coverage-001.json) / [.txt](B3-Item5-Coverage-001.txt) |
| 002 | 0.00008246528 | 0.00008246528 | 0.0 | 1.0 | true | **PASS** | [B3-Item5-Coverage-002.json](B3-Item5-Coverage-002.json) / [.txt](B3-Item5-Coverage-002.txt) |
| 003 | 0.00013020833 | 0.00013020833 | 0.0 | 1.0 | true | **PASS** | [B3-Item5-Coverage-003.json](B3-Item5-Coverage-003.json) / [.txt](B3-Item5-Coverage-003.txt) |

阈值保持冻结值：`areaDeltaPoints ≤ 2.0`（实测 0.0）、`retainRatio ≥ 0.98`（实测 1.0）。`Measure-CVal01.py` 未修改。

## 固定粒子探针补充

- 固定透明粒子探针子项已在独立会话 `de50eef4…` 完成（12 个固定透明 HDRP/Unlit 粒子、72 帧/4 evaluate、三路同帧 mask 逐字节一致、冻结 coverage 4/4 PASS、离线审计 78/78），详见 [Item5Particles.md](Item5Particles.md)。

## 范围与未覆盖

- 本页记录 **item 5 透明贡献** 在固定相机、受控挂链透明内容上的真实三路测量（固定粒子子项见 [Item5Particles.md](Item5Particles.md)）；Noisy/Classic/RR 使用同判定、同 ROI、同渲染事件的前后颜色差异 mask。
- 固定透明粒子探针已由 [Item5Particles.md](Item5Particles.md) 补测 PASS；SSS 皮肤、通用 Forward/StackLit/LayeredLit 的 RR-active 支持与同链 `ActiveMode=Off` 恢复仍未验证，因此 [Coverage.md](Coverage.md) 的 T9 与 [Summary.md](Summary.md) 的 T9 仍记 PARTIAL（不把透明子项通过扩大为 T9 全通过）。
- 未改动冻结阈值/ROI/水印/原始画面；未伪造 PASS；item 8 与 item 2/3 的冻结 FAIL 结论保持（根因见 [RootCause-Watermark.md](RootCause-Watermark.md)）。
- 记录：首次尝试目录 `RR-B3Item5Capture-20261227/` 因 2 参数整纹理读回返回 stride 72 失败（`Control.xml` 记录 `Item5 unexpected color readback stride 72.`），随后改为显式 640×360 矩形读回并重跑成功；失败尝试保留不覆盖。

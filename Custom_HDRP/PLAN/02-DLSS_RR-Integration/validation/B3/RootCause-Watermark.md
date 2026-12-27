# B3 根因诊断：亮度比 ~0.9713 与 Laplacian 比 ~40× 来自开发版 SDK 水印

**结论：R5b/D10 item 8 亮度比、B2 item 2 MAD/Laplacian、item 3 遮挡解除三项 FAIL 的根因是开发版 Streamline SDK 在 RR 输出缓冲中绘制的授权水印，不是曝光/色调映射/颜色空间/guide/降噪器或生产路径缺陷。** 基线 `e47db4b`，2026-12-27。冻结的 C-VAL-01 全帧 ROI、阈值、水印与原始画面均未修改，原判定保持 **FAIL**；本文件只记录根因证据与可复算结果，不将排除水印后的诊断数值冒充 PASS。

## 1. 根因证据（可复算）

诊断脚本：[Diagnose-Watermark.py](Diagnose-Watermark.py)（stdlib-only，只读 `E:/DLSSRR-Evidence` 归档帧，不启动 Unity/SDK）  
输出证据：[RootCause-Watermark.json](RootCause-Watermark.json)、[RootCause-Watermark.txt](RootCause-Watermark.txt)、水印裁剪放大 [Watermark-Crop.png](Watermark-Crop.png)（脚本 `--crop-png` 生成）

复现命令：

```
python validation/B3/Diagnose-Watermark.py --json validation/B3/RootCause-Watermark.json \
  --txt validation/B3/RootCause-Watermark.txt --crop-png validation/B3/Watermark-Crop.png
```

### 1.1 水印事实

- 在归档 RAW 帧（640×360 RGBA8，按 harness 写入的 top-down 字节序）中，水印是位于 **x 0..543、y 296..308** 的 **544×13 = 7,072 像素** 矩形，占全帧 **3.0694%**；由 SDK 几何（608×13、距右边缘 96 px、第 51–63 行，按帧宽裁剪为 544 列）与读回方向翻转后的坐标一致。
- 水印像素为黑底（0）与灰字（约 127）组合；放大并翻转后可辨认为开发版授权文字 `... - DO NOT DISTRIBUTE - CONTACT NVIDIA TO OBTAIN NGS SDK LICENSE`（原图在存储方向为镜像，见 [Watermark-Crop.png](Watermark-Crop.png)）。
- **仅 RR 帧存在水印**：B2 static/moving（首末帧）、R5b `0xC0` fixed/auto（首末帧）、原正式 R5b fixed 帧中 RR lane 的框内 `darkLt200=7072`，且像素模式哈希一致（fixed 路径 `dee32eed5a9fb0cf…`，auto 路径 `d019a82491b1fdd0…`）；Noisy/Classic lane 与空间回退均无水印（框内 `darkLt200=0` 或仅场景暗部）。
- **水印由 SDK evaluate 写入 RR HDR 输出**：B2 执行转储 admission 246 中，`NativeOutput.rgba16f` 框内均值 `0.06634`（全帧均值约 `192.09`），`BeforePost`/`PostChainInput` 逐位相同；`Fallback` 为 `148.44`，`BeforeNative` 为清零哨兵。即水印在进入 HDRP 后处理/Uber 之前已在 RR 输出缓冲内，不由 HDRP 后处理或宿主 Overlay 产生。
- 载入的 SDK 为锁定开发版：`E:/DLSSRR-Evidence/Build/N3UnityPreflight01/SignedFive/` 下是 `sl.dlss_d.dll`（`_d` 开发版）与 NGX App ID `0`；与本仓《开发版Streamline SDK在RR输出绘制的固定水印条》结论一致。水印不可由集成代码合法去除，消除方式是改用 NVIDIA 正式授权生产版 SDK 与获批 App ID（本轮范围外，见 [Summary.md](Summary.md) 范围边界）。

### 1.2 水印对三个 FAIL 指标的定量贡献

| 指标 | 冻结全帧值（原判定 FAIL） | 排除水印框后的诊断值 | 说明 |
|---|---|---|---|
| R5b `0xC0` 固定曝光 RR/Classic 亮度比 | 0.971331–0.971653 | **0.999888–1.000219**（∈[0.98,1.02]） | 框内 RR 均值 luma 0.0656 vs Classic 0.9932（比值 0.066），框外两侧一致 |
| R5b `0xC0` 自动曝光 RR/Classic 亮度比 | 0.961213–0.963029 | **0.983647–0.985621**（∈[0.98,1.02]） | 框内 RR 近似全黑（luma ~9.7e-5，code 均值 0.32）vs Classic 0.0935 |
| B2 静态曝光辅助比 | 0.971309–0.971720 | **0.99994–1.00028**（样本帧） | 与 R5b 固定曝光一致 |
| B2 item 2 RR-vs-Classic MAD | 2.9247%（>2%） | **0.0708%–0.1014%**（样本帧） | 全帧 MAD ≈ 水印占比 3.07% × 框内亮度差 |
| B2 item 3 遮挡解除窗口 MAD / `|ΔY|>0.10` 占比 | 2.95% / 3.1176% | **0.078%–0.102% / 0.018%–0.050%**（8 帧） | 超阈像素即水印框像素 |
| B2 item 2 Laplacian 方差比 RR/Classic | 35.02–43.12（>1.3） | **0.513–0.715**（样本帧；RR 反而比 Classic 更平滑） | 排除水印后 RR 方差不高于 Classic；~40× 完全由水印硬边/字符纹理产生 |
| RR 全帧 Laplacian 方差中水印占比 | — | **98.7%**（moving f0：全帧 0.009887 → 框外 0.000125） | 全帧 40× 不是清晰度/噪声异常 |

补充：
- 进入 B2/R5b fixed 的整帧本就接近饱和白（Classic 平均 code ~254.5、luma 0.997），框外 RR 与 Classic 的相对差仅 ~0.01–0.03%；因此“稳定偏暗 ~2.87%”的观感完全来自 3.07% 水印像素把均值拉低，而不是全局曝光/色调映射偏移。
- 原正式 R5b 固定曝光会话的归档帧也包含同一水印（`darkLt200=7072`，框位/模式相同），因此原 FAIL 与后续会话的差值口径同源。
- 自动曝光已通过的指标（帧间变化 0.252% ≤0.5%）与静态闪烁 item 1 PASS 不受影响。

## 2. 生产路径结论与最小修复判定

- **无生产路径缺陷可修**：排除 SDK 水印框后，固定/自动亮度比、MAD、遮挡解除像素占比与 Laplacian 比均回到冻结阈值内（自动曝光框外比值 0.9836–0.9856 仍 ∈[0.98,1.02]）；执行转储证明 RR 输出在 Uber 前与后逐位一致、guide/曝光标量契约（`preExposure`、`exposureScale=1`、InputColor=`0xC0`）无异常。因此不修改生产接线、曝光标量、后处理或 guide 代码，也不修改冻结阈值/ROI/水印/原始帧。
- **冻结判定保持不变**：C-VAL-01 规定 ROI 默认全帧、不裁剪不缩放，开发版水印在框内，故 R5b/D10 item 8、B2 item 2/3 及三路对照仍按冻结口径 **FAIL**；框外数值仅作为根因诊断，不作为验收 PASS 依据，也不据此重跑已封存切片。
- **复验通过的前提（本轮范围外）**：换用 NVIDIA 正式授权的生产版 Streamline SDK 与获批 NGX App ID（不再使用 `sl.dlss_d.dll` 开发版 + App ID `0`），或在评测链中合法取得无水印输出；在那之前用同一锁定开发版再次新开会话只会复现同一 7,072 像素水印与同样的 0.9713/0.961 比值。`nvngx_dlssd.dll` 驻留 `unloadResult=1` 继续作为已知 PARTIAL 延后项。

## 3. 对剩余 B3 缺口的影响

- **item 5 贡献 mask**：coverage 判定基于测试 harness 导出的透明/粒子贡献 mask（非最终 LDR 差值），开发版水印对 mask 指标本身不构成同一偏差；**2026-12-27 后续 Item5 会话 `df297c1c…` 已补齐透明贡献受控子项（Sponza 挂链内容）**：Noisy/Classic/RR 同帧同判定同 ROI mask 一致，冻结 `Measure-CVal01.py coverage` 4/4 PASS（面积差 0.0、保留率 1.0，见 [Item5.md](Item5.md)）；粒子/SSS 贡献 mask 仍未测，T9 保持 PARTIAL。
- **其余 Hard Gates / T8/T10/T11/T12**：与本根因无关的缺口（cut/resize/重建/reset、SR↔RR 互斥、真实 evaluate 失败 fallback/latch、DoF+独立 UI 顺序、透明/SSS/Forward 同链、Player 定量、性能/VRAM/GC/1000 帧稳态）继续按原状态表推进；移动刚体真实 RR 与运行时 MV/jitter 日志已由 [RigidLive.md](RigidLive.md) 补为单 RR lane 受控切片（108 帧/60 evaluate，295/295 离线审计通过），T8 因冻结口径 item 2/3 FAIL 与水印根因仍维持 FAIL；未测量项如实记 FAIL/PARTIAL。

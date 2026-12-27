# B3 根因诊断：亮度比 ~0.9713 与 Laplacian 比 ~40× 来自开发版 SDK 水印

**结论：R5b/D10 item 8 的亮度比偏低，以及 B2 item 2/3 的全帧差值和 Laplacian 方差比偏高，主要来自开发版 Streamline SDK 写入 RR 输出的授权水印。** 原采集基线 `e47db4b`，2026-12-27。水印的上下倒置另见 §1.1；方向修复不移除水印，不改原始画面、冻结的 C-VAL-01 全帧 ROI 或阈值。原判定保持 **FAIL**，框外结果仅用于诊断。

## 1. 根因证据（可复算）

诊断脚本：[Diagnose-Watermark.py](Diagnose-Watermark.py)（stdlib-only，只读 `E:/DLSSRR-Evidence` 归档帧，不启动 Unity/SDK）  
输出证据：[RootCause-Watermark.json](RootCause-Watermark.json)、[RootCause-Watermark.txt](RootCause-Watermark.txt)、水印裁剪放大 [Watermark-Crop.png](Watermark-Crop.png)（脚本 `--crop-png` 生成）

复算命令（在集成目录执行；默认仅输出到标准输出，不覆盖归档。新版脚本只修订说明，自报的 `toolSha256` 会变化）：

```
python validation/B3/Diagnose-Watermark.py
```

### 1.1 水印位置与字形方向

- 修复前的 640×360 RGBA8 RAW 按 GPU 读回行序直接写盘。水印位于 **x 0..543、y 296..308**，可见面积 **544×13 = 7,072 像素**，占全帧 **3.0694%**。水印宽 608 px、右内缩 96 px，640 px 的帧宽使左端超出 64 px；贴到左边缘是裁切，不是 X 轴镜像。
- 按 RAW 行序看，水印字形正立，但 Classic 与 RR 的场景均上下倒置。把场景转正后，水印移到从顶部计的 **y 51..63**，字形上下倒置、文字顺序不变。归档 [FirstRR.png](file:///E:/DLSSRR-Evidence/RR-B3R5bD10-C0-20261227-2/FirstRR.png) 显示的是转正后的画面；[Watermark-Crop.png](Watermark-Crop.png) 也按此方向导出，并不是 RAW 行序的直接展示。
- **仅 RR 帧存在水印**：B2 static/moving（首末帧）、R5b `0xC0` fixed/auto（首末帧）、原正式 R5b fixed 帧中 RR lane 的框内 `darkLt200=7072`，且像素模式哈希一致（fixed 路径 `dee32eed5a9fb0cf…`，auto 路径 `d019a82491b1fdd0…`）；Noisy/Classic lane 与空间回退均无水印（框内 `darkLt200=0` 或仅场景暗部）。
- **水印由 SDK evaluate 写入 RR HDR 输出**：B2 执行转储 admission 246 中，`NativeOutput.rgba16f` 框内均值 `0.06634`（全帧均值约 `192.09`），`BeforePost`/`PostChainInput` 逐位相同；`Fallback` 为 `148.44`，`BeforeNative` 为清零哨兵。即水印在进入 HDRP 后处理/Uber 之前已在 RR 输出缓冲内，不由 HDRP 后处理或宿主 Overlay 产生。
- 该批证据使用锁定的签名开发版 Streamline SDK 与 NGX App ID `0`。方向修复保留开发版授权水印；生产 SDK 和获批 App ID 不在本轮范围（见 [Summary.md](Summary.md)）。

### 1.2 水印对三个 FAIL 指标的定量贡献

| 指标 | 冻结全帧值（原判定 FAIL） | 排除水印框后的诊断值 | 说明 |
|---|---|---|---|
| R5b `0xC0` 固定曝光 RR/Classic 亮度比 | 0.971331–0.971653 | **0.999888–1.000219**（∈[0.98,1.02]） | 框内 RR 均值 luma 0.0656 vs Classic 0.9932（比值 0.066），框外两侧一致 |
| R5b `0xC0` 自动曝光 RR/Classic 亮度比 | 0.961213–0.963029 | **0.983647–0.985621**（∈[0.98,1.02]） | 框内 RR 近似全黑（luma ~9.7e-5，code 均值 0.32）vs Classic 0.0935 |
| B2 静态曝光辅助比 | 0.971309–0.971720 | **0.99994–1.00028**（样本帧） | 与 R5b 固定曝光一致 |
| B2 item 2 RR-vs-Classic MAD | 2.9247%（>2%） | **0.0708%–0.1014%**（样本帧） | 全帧 MAD ≈ 水印占比 3.07% × 框内亮度差 |
| B2 item 3 遮挡解除窗口 MAD / `\|ΔY\|>0.10` 占比 | 2.95% / 3.1176% | **0.078%–0.102% / 0.018%–0.050%**（8 帧） | 超阈像素主要集中在水印框内 |
| B2 item 2 Laplacian 方差比 RR/Classic | 35.02–43.12（>1.3） | **0.513–0.715**（样本帧；RR 反而比 Classic 更平滑） | ~40× 主要由水印硬边和字形产生；框外部分样本仍低于 0.7 |
| RR 全帧 Laplacian 方差中水印占比 | — | **98.7%**（moving f0：全帧 0.009887 → 框外 0.000125） | 全帧 40× 不是清晰度/噪声异常 |

补充：
- 进入 B2/R5b fixed 的整帧本就接近饱和白（Classic 平均 code ~254.5、luma 0.997），框外 RR 与 Classic 的相对差仅 ~0.01–0.03%；因此“稳定偏暗 ~2.87%”的观感完全来自 3.07% 水印像素把均值拉低，而不是全局曝光/色调映射偏移。
- 原正式 R5b 固定曝光会话的归档帧也包含同一水印（`darkLt200=7072`，框位/模式相同），因此原 FAIL 与后续会话的差值口径同源。
- 自动曝光已通过的指标（帧间变化 0.252% ≤0.5%）与静态闪烁 item 1 PASS 不受影响。

## 2. 方向修复与验收边界

- **只补偿 RR 指示器的 Y 轴**：[Native `options()`](../../../../Assets/Plugins/Glx.DLSSRR/Native/GlxDLSSRR.cpp#L1006) 设置 `indicatorInvertAxisY = eTrue`，X 保持 SDK 默认 `eFalse`。这是锁版 Streamline 传给 NGX 的指示器选项，不翻转 RR 颜色、guide 或 MV，不修改曝光、jitter 或 HDRP 最终呈现。原生离线用例断言所有 RR mode/preset 的 X/Y 选项；实际画面右下正立仍需在单独授权的 D3D12 实跑中验证。验证应使用至少 704 px 宽的输出以避免左裁切，并确认水印仍完整可见。
- **冻结判定保持不变**：[C-VAL-01](../../docs/DESIGN.md#L1061) 仍按全帧、不裁剪、不缩放判定。历史 R5b/D10 item 8 与 B2 item 2/3 保持 **FAIL**；框外数值只作诊断，且 Laplacian 比的部分样本仍低于 0.7，不得据此判 PASS。方向修复不重跑已封存切片，也不能推断移动后的水印会怎样影响全帧指标。
- **正式画质复验另行授权**：使用 NVIDIA 正式授权的生产版 Streamline SDK 和获批 NGX App ID 后再按原契约复验，本轮不替换 SDK、不改原始帧或阈值。`nvngx_dlssd.dll` 驻留 `unloadResult=1` 继续作为已知 PARTIAL 延后项。

## 3. 对剩余 B3 缺口的影响

- **item 5 贡献 mask**：coverage 判定基于测试 harness 导出的透明/粒子贡献 mask（非最终 LDR 差值），开发版水印对 mask 指标本身不构成同一偏差；**2026-12-27 后续 Item5 会话 `df297c1c…` 已补齐透明贡献受控子项（Sponza 挂链内容）**：Noisy/Classic/RR 同帧同判定同 ROI mask 一致，冻结 `Measure-CVal01.py coverage` 4/4 PASS（面积差 0.0、保留率 1.0，见 [Item5.md](Item5.md)）；粒子/SSS 贡献 mask 仍未测，T9 保持 PARTIAL。
- **其余 Hard Gates / T8/T10/T11/T12**：与本根因无关的缺口（cut/resize/重建/reset、SR↔RR 互斥、真实 evaluate 失败 fallback/latch、DoF+独立 UI 顺序、透明/SSS/Forward 同链、Player 定量、性能/VRAM/GC/1000 帧稳态）继续按原状态表推进；移动刚体真实 RR 与运行时 MV/jitter 日志已由 [RigidLive.md](RigidLive.md) 补为单 RR lane 受控切片（108 帧/60 evaluate，295/295 离线审计通过），T8 因冻结口径 item 2/3 FAIL 与水印根因仍维持 FAIL；未测量项如实记 FAIL/PARTIAL。

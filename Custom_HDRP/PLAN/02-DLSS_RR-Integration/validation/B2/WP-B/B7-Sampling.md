# B7a — 采样审计

HDRP 14.0.12 `Runtime/` 静态审计。B7b 未启动，噪声独立性未签收。

- `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingIndirectDiffuse.cs` 与 `HDRenderPipeline.RaytracingReflection.cs` 的 Performance 分支在 RR active 下使用 full resolution。`Shaders/IndirectDiffuse/RaytracingIndirectDiffuse.compute:112–113` 和 `Shaders/Reflections/RaytracingReflections.compute:54–74,211–248` 以像素坐标及帧序号采样。Quality RTR 仍须拒绝。
- RTAO、RTSSS、阴影着色器分别检查 `Shaders/RaytracingAmbientOcclusion.raytrace:86–91`、`Shaders/SubSurface.hlsl:74–81` 和 `Shaders/Shadows/RaytracingShadow.compute:102–107,317`。逐像素采样不能证明跨效果噪声独立。SSGI 使用逐像素蓝噪声，帧索引周期与 RT 不同，历史辐照度限制见 [B6](B6-Audit.md)。
- `RenderPipeline/Raytracing/Shaders/RaytracingSampling.hlsl:60–73` 将 pixelCoord 与 127 按位与，存在 128×128 模板；`HDRaytracingManager.cs:711–729` 默认帧索引模 8。`RenderPipeline/Camera/HDCamera.cs` 的 32 相位 Halton 是投影 jitter，不是 32 帧独立 RT 噪声。
- `Lighting/Shadow/HDRenderPIpeline.ScreenSpaceShadowsArea.cs:129–142` 有单独历史滤波。不能从方向光、点光、聚光旁路推定面光旁路；未证实场景必须保持拒绝。

## 2026-12-23 Performance RTGI 方向实测

[Period01](../Period01/RTGI.xml) 为改动前测量，探针通过不代表采样合格。静态正对相机的 Lit 平面，中央 256×256，33 帧逐帧读回全分辨率方向生成后的 RGBA16F（xyz 方向，w 为余弦倒数）。帧 1682–1714 仅 8 个不同的二进制图；间隔 8/16/32 帧的相同图对为 25/25、17/17、1/1。横纵各平移 128 像素完全重复。

按 [DESIGN §5.4](../../../docs/DESIGN.md) 在 Performance RTGI 全分辨率 RR 分支使用 PCG3D 的前两个分量，输入完整像素坐标、相机帧计数低 31 位及 GI 专用常量。使用高 16 位区间中点避免半球端点；Classic 全分辨率显式传 -1 使用原序列，半分辨率不改。Editor 探针选择 noisy 分支，断言相机 RR 未激活。

[Period02](../Period02/Run-20261223-021315-871/HDRPRuntime-PlayMode.xml) 帧 1506–1538 共 33 个不同图，三个间隔相同图对均为零。逐图用 Python `struct.iter_unpack('<4e', raw)` 解码，`statistics.correlation` 比较 1/w：首帧与其余各帧最大绝对相关系数 0.006493；每帧左右、上下半区分别配对，最大绝对相关系数 0.013396（原序列均为 1）。平均余弦 0.666950，最大方向长度平方误差 0.001657。数值为观测，不定义验收阈值。

未证明任意时空统计独立、跨效果独立或实际 RR 视觉质量；新序列不保留蓝噪声频谱。RTAO、RTSSS、阴影、SSGI 历史与最终辐照度仍待审查，非 V6 或 B7b 签收。

## Performance RTR 与 RTGI 配对 — 2026-12-23

[Period03](../Period03/Pair.xml) 失败，原 RTR 在相机帧 2–34 只有 8 张不同方向图，lag 8/16/32 重复 25/17/1 对。[Period05](../Period05/Pair.xml) 独立测试 1/1，同样相机帧 33 张不同图，lag 1/8/16/32 重复均为零。两次 GI 输出逐帧字节一致。仅 noisy 全分辨率不透明 RTR 使用 PCG3D，效果常量最高位隔离 GI，重试号放在像素 x 的高 16 位；其余显式传 -1，保留原采样策略。Period04 全套设备移除见 [Summary](../Summary.md)，孤立通过不消除失败。

用 [Measure-B7Pair.py](../../Measure-B7Pair.py) 传入外置 `E:\DLSSRR-Evidence\B2-W2a-02` 下 Period03、Period05 各自的 Pair.xml，按同帧同像素重建 N·normalize(V+L)，与 GI 的 1/w 配对。视线导出自上而下，读回配对时反转视线行；基线首帧每 16 像素采样，GGX 线性粗糙度 0.010–0.500 步长 0.001 拟合，反转后逆 PDF 最小中位相对误差 0.00427，未反转 1.31755。

最大绝对 Pearson（首帧与随后帧、x127、x128、y128、同帧 GI）基线为 1 / 0.058638 / 0.900259 / 0.898729 / 0.006921，改后 0.010030 / 0.014431 / 0.010837 / 0.021827 / 0.011268。仅为该静态平面标量观测，非随机输入全维度或最终辐照度独立性证明。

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

## 方向光、点光、聚光 soft-shadow 方向采样

[九份 XML](../ShadowSampling/) 对应 `E:/DLSSRR-Evidence/B2-W2a-03` 下 `ShadowBaseline02`、`ShadowNoisy01`、`ShadowClassic01`。各次均为独立 D3D12 Unity Editor PlayMode，串行执行三个精确测试名；读回方向 compute 写入、且实际 Trace 使用的 256×256 RGBA16F 中心区域，固定几何和相机、每光源一条 ray sample，33 个连续相机帧各 65,536 有效像素。基线用旧采样 + noisy 诊断滤波门，Classic 复测开原滤波；当前测试另断言绑定帧号、预期 denoise 调用和 RR 未激活。`ShadowBaseline01` 曾因从错误的常量缓冲取 legacy 帧号而编译失败，无 XML（外置 Directional/Unity.log）。

| 光源 | 基线／修复后 noisy 独立图数 | lag 8 相同像素对（旧 → 新，总 1,638,400） | x128/y128 相同对（旧 → 新，各 1,081,344） | 当前 Classic 与旧采样逐帧 |
|---|---:|---:|---:|---:|
| Directional | 8 → 33 | 1,638,400 → 15 | 1,081,344/1,081,344 → 7/10 | 33/33 字节相同 |
| Point | 8 → 33 | 1,638,400 → 0 | 0/0 → 0/0 | 33/33 字节相同 |
| Spot | 8 → 33 | 1,638,400 → 2 | 0/0 → 0/0 | 33/33 字节相同 |

改变仅限同一 camera RR/noisy gate 下的三种方向生成核：取完整像素坐标、相机帧低 31 位和 sample ordinal；PCG3D 的 stream 高位分隔 GI/RTR、方向光及按类型和本帧 light index 分配的点光/聚光。Classic 显式绑定 −1 并使用原 BND 表、帧相位和过滤路径；面光仍用原序列和路径。点光/聚光的世界空间变换会隐去重复输入，表中零空间相同对不能证明输入独立。当前证据不证明任意时空/跨效果统计独立、多光源列表重排下的分布或最终辐照度；RTAO/RTSSS 见下节，B7b 仍开放。

复核：`python Measure-B7Shadow.py <Directional|Point|Spot> <ShadowBaseline02/light/Shadow.xml> <ShadowNoisy01/light/Shadow.xml> --classic <ShadowClassic01/light/Shadow.xml>`，保留该轮各 XML 同目录 raw、command、source SHA 和 Comparison.txt；raw 不入仓。

## RTAO 与 RTSSS 发射点随机输入

[六份 Unity XML](../RaygenSampling/) 来自 `E:/DLSSRR-Evidence/B2-W2a-03` 的 `AOSSSBaseline02`、`AOSSSNoisy01`、`AOSSSClassic01`。每组在固定相机、静态不透明 `Vase_Round` 厚板上测 33 帧（相机帧 2–34），256×256 RGBA32F，使用实际光线发射前的数值，不用积分 AO 或成功退出的 RTSSS 方向推断随机输入。RTAO 读取两个光线序号的方向二元组；RTSSS 读取两个 light-path sample 各自 walk step 0、1 的方向、距离、通道数值，并计入未到达 step 1 的显式哨兵。探针只在 SDK-free 隔离工程插入，`Probe.patch` 和源 SHA-256 保留，结束后移除；测试断言 RR 不激活、各自分支过滤预期和实际 dispatch/readback 次数。`AOSSSBaseline01` 调度前因着色器插桩锚点缩进不匹配停止，未启动 Unity、无 XML；`AOSSSBaseline02` 为旧采样失败数据。

- 六路旧输入每路仅 8 张不同图；lag 8/16/32 和横纵偏移 128 的共同有效像素全部重复。修复后每路 33 张不同图；lag 8 及横纵 128 匹配均为 0。每个首步保留所有 65,536 个有效像素，RTSSS 后续步按实际到达掩码比较。
- 跨效果以相机帧、像素、sample ordinal 匹配：旧路径两个 ordinal 的 RTSSS 首步方向随机输入各与 RTAO 精确相同 2,162,688/2,162,688，最大绝对 Pearson 1；修复后两个 ordinal 均 0/2,162,688，按每 17 像素抽样的最大绝对 Pearson 为 0.008175。Classic 66 + 132 = 198 张输入图全部逐字节等于旧采样。证据不覆盖任意场景、完整路径深度、最终辐照度，也不证明所有效果组合独立。
- Classic 显式绑定 −1，保留原蓝噪声纹理、相位和取样维度；RR/noisy 同原滤波门只切换采样输入。RTAO 与 RTSSS 使用各自的高位 stream 域；RTSSS 的方向与距离/通道对分两条 stream，并由 walk step 和 ray ordinal 分离。合成与归一化未改。

复核入口：[Measure-B7Raygen.py](../../Measure-B7Raygen.py)，传 `<AOSSSBaseline02> --noisy <AOSSSNoisy01> --classic <AOSSSClassic01>`。外置 raw、执行命令和校验结果不纳入仓库；历史反馈、其它效果组合和 B7b 仍开放。

## Quality RTGI 滤波旁路与采样限制

[三帧 D3D12 对照](C5FreshNoisyQualityRTGI01.xml)证明 Quality 的 Noisy 分支把原始 DXR 光照直接交给后续光照链，不写 Classic HF/LF。该实验不验证发射随机输入。源码中 `HDRaytracingManager.cs:711–718` 的普通 `_RaytracingFrameIndex` 取相机帧计数 `% 8`；`RayTracingIndirectDiffuse.hlsl:138–168` 的 Quality 首发使用该索引与 sample ordinal 查询 `GetBNDSequenceSample`，并将同一序号写入 payload；`ShaderPassRaytracingIndirect.hlsl:51–52,77` 的递归采样也沿用序号。该封存基线尚未接入 Quality RR 专用采样；固定样本数和同一像素下首发采样索引按八相位重复，不等于真实画面每八帧逐位相同。B7 仍需独立验证首发与实际到达的后续步，并保留 Classic 对照，不能用这三个滤波帧关闭。

随后 Quality RR/Noisy 使用完整像素坐标、26 位相机帧、5 位 sample ordinal 和递归深度区分方向样本，沿用现有 PCG3D 计算但使用独立域。帧与 ordinal 写入现有 `sampleIndex` 的标记分支，无 payload 布局变化；Classic Quality 与反射的旧索引只存 BND 本来读取的低 8 位，避免普通索引被误当作 RR 标记。代表性离线复算中，固定 64×64、两个 ordinal 与两个深度（每项 16,384 对）的 lag 8、横/纵 128 像素偏移、ordinal 与深度切换均无逐对相同的双分量结果；这是 helper 算术对照，不是实际发射输入或统计独立性证明。

[D3D12 最终 1/1](C5QualityGISampling03.xml) 的 Quality 相机帧 `-1/3/-1` 绑定到对应 DXR dispatch；与封存旧实现相比，两帧 Classic 的 raw、resolved、HF、LF 共八份 raw 逐位一致，Noisy raw 有 75,394 个 texel 改变，且与该帧 resolved 逐位一致、两张历史未变。[源码顺序 1/1](C5QualityGISamplingCallsite03.xml)另核对首发与递归 payload 连接。中间一次在 Sponza 预热 `Submit` 原生访问异常（Windows Application 1000、`0xc0000005`），无 XML；当轮未查到配对 153/4101，不据此归因，后续复跑通过也不签收稳定性。外置清单：`E:/DLSSRR-Evidence/B2-C5QualityGISampling03/Evidence.sha256`。全程零真实 RR evaluate；实际首发与递归的样本读回、长序列、跨效果统计和 B7 签收仍待验证。

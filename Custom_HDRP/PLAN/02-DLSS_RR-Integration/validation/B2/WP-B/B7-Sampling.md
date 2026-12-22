# B7a — 采样审计

HDRP 14.0.12 `Runtime/` 静态审计。B7b 未启动，噪声独立性未签收。

- `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingIndirectDiffuse.cs` 与 `HDRenderPipeline.RaytracingReflection.cs` 的 Performance 分支在 RR active 下使用 full resolution。`Shaders/IndirectDiffuse/RaytracingIndirectDiffuse.compute:112–113` 和 `Shaders/Reflections/RaytracingReflections.compute:54–74,211–248` 以像素坐标及帧序号采样。Quality RTR 仍须拒绝。
- RTAO、RTSSS、阴影着色器分别检查 `Shaders/RaytracingAmbientOcclusion.raytrace:86–91`、`Shaders/SubSurface.hlsl:74–81` 和 `Shaders/Shadows/RaytracingShadow.compute:102–107,317`。逐像素采样不能证明跨效果噪声独立。SSGI 使用逐像素蓝噪声，帧索引周期与 RT 不同，历史辐照度限制见 [B6](B6-Audit.md)。
- `RenderPipeline/Raytracing/Shaders/RaytracingSampling.hlsl:60–73` 将 pixelCoord 与 127 按位与，存在 128×128 模板；`HDRaytracingManager.cs:711–729` 默认帧索引模 8。`RenderPipeline/Camera/HDCamera.cs` 的 32 相位 Halton 是投影 jitter，不是 32 帧独立 RT 噪声。
- `Lighting/Shadow/HDRenderPIpeline.ScreenSpaceShadowsArea.cs:129–142` 有单独历史滤波。不能从方向光、点光、聚光旁路推定面光旁路；未证实场景必须保持拒绝。

下一步：V6 在受控场景检查 8/16/32 帧差分、128 像素平移相关性、跨效果相关性及历史输入；核对面光源和半分辨率分支。`RRCallsiteTests.FullResolutionDirectionsUsePixelAndFrameNotHalfResolutionCoordinates` 只覆盖源码结构。无 GPU 独立性证据，XML 见 B2 Summary 的测试记录。

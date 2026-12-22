# B6 — 屏幕空间链路审计

范围：HDRP 14.0.12 `Runtime/`，依据 DESIGN C-MODE-01。代码审查，不是 RR GPU 验收。

| 路径 | 实际行为与源码位置 | 未关闭项 |
|---|---|---|
| SSGI | `Lighting/ScreenSpaceLighting/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs:175–208,472–486`：RR active 时 dispatch、trace、reproject 均选全分辨率，直接返回 trace 输出，不经过 DenoiseSSGI/UpscaleSSGI。非 RR 仍取 Volume 设置。 | `ScreenSpaceGlobalIllumination.compute:264–284` 仍取上帧颜色金字塔。旁路时空降噪不等于去除历史辐照度输入，不能据此认定 fresh noisy 合格。 |
| 非 RT SSR | `RenderPipeline/HDRenderPipeline.LightLoop.cs:1203–1232`：保留 RTR；RR active 时 raster SSR 在透明 resolve、上帧颜色读取、accumulation 前返回黑纹理，透明和不透明共用此门。 | 缺失反射贡献须检查玻璃、镜面、粒子和探针回退；依赖 raster SSR 的内容必须拒绝整相机 RR。透明折射/合成未改。 |
| GTAO、Contact Shadows | `Lighting/ScreenSpaceLighting/HDRenderPipeline.AmbientOcclusion.cs:153–182`、`RenderPipeline/HDRenderPipeline.LightLoop.cs:1545–1637`：维持原屏幕空间路径，RTAO 独立旁路。 | 不推断所有阴影路径已通过；面光见 B7。 |

验证入口：HDRP Runtime.Tests `RRCallsiteTests.SSGIUsesOneResolutionForDispatchAndBothKernelsBeforeBypass`、`RasterSSRStopsBeforeTransparentResolveAndHistoryButKeepsRTR`。测试只验证源码顺序；运行记录由 B2 Summary 引用。未做 active RR 对照或视觉签收。

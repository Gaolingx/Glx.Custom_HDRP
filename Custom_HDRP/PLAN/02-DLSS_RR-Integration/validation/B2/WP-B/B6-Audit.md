# B6 — 屏幕空间链路审计

范围：HDRP 14.0.12 `Runtime/`，依据 DESIGN C-MODE-01。代码审查，不是 RR GPU 验收。

| 路径 | 实际行为与源码位置 | 未关闭项 |
|---|---|---|
| SSGI | `Lighting/ScreenSpaceLighting/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs:175–208,472–486`：RR active 时 dispatch、trace、reproject 均选全分辨率，直接返回 trace 输出，不经过 DenoiseSSGI/UpscaleSSGI。非 RR 仍取 Volume 设置。 | `ScreenSpaceGlobalIllumination.compute:264–284` 仍取上帧颜色金字塔。旁路时空降噪不等于去除历史辐照度输入，不能据此认定 fresh noisy 合格。 |
| 非 RT SSR | `RenderPipeline/HDRenderPipeline.LightLoop.cs:1203–1232`：保留 RTR；RR active 时 raster SSR 在透明 resolve、上帧颜色读取、accumulation 前返回黑纹理，透明和不透明共用此门。 | 缺失反射贡献须检查玻璃、镜面、粒子和探针回退；依赖 raster SSR 的内容必须拒绝整相机 RR。透明折射/合成未改。 |
| GTAO、Contact Shadows | `Lighting/ScreenSpaceLighting/HDRenderPipeline.AmbientOcclusion.cs:153–182`、`RenderPipeline/HDRenderPipeline.LightLoop.cs:1545–1637`：维持原屏幕空间路径，RTAO 独立旁路。 | 不推断所有阴影路径已通过；面光见 B7。 |

### 上帧颜色输入的 D3D12 实测

[实测 2/2 XML](../SSGIHistory/Measured.xml) 包含原 SSGI 分支回归和新 `SSGIReadsPreviousFrameColor`。测试在 Sponza 手动静态相机上，将上一次渲染生成的颜色金字塔 mip 1 依次覆盖为红、绿、黑，再渲染当前帧。测试断言该 RTHandle 在渲染时轮换为 previous，且并非本帧 current；关闭曝光、反射探针/天空 miss 回退、Probe Volume，确认一次全分辨率 dispatch 和读回、零降噪与上采样、生产 RR 未激活。640×480 原始 B10G11R11 独立解码结果：帧 1465 红 53,577 像素，帧 1466 绿 53,067 像素，帧 1467 黑对照 307,200 像素全零。红/绿主通道均精确为 1，其余通道约 0.0001，来自 HDRP `RgbToHsv` 的 epsilon；没有其它值。测试控制颜色输入，证明 GPU 确实消费上帧颜色，不只是保留未使用的资源绑定；不推断实景历史污染比例，也未验证 RR 输出。

### 生产路径冲突（待 owner 审查）

- `HDRenderPipeline.ScreenSpaceGlobalIllumination.cs:232–236,491–494`：即使返回旁路后的全分辨率 trace 输出，仍从相机导入上一帧 `ColorBufferMipChain`。`ScreenSpaceGlobalIllumination.compute:255–284,319–324` 通过命中点运动矢量重投影、深度拒绝，在有效命中上读取上帧颜色并撤销上一帧曝光，再应用当前帧曝光。曝光变换不移除历史辐照度。
- `HDRenderPipeline.RenderGraph.cs:191,207–211,1409–1416,1703`：SSGI 作为本帧 lighting buffer 参与 opaque lighting；opaque 和 pre-refraction transparent 之后才生成 Gaussian 颜色金字塔供下一帧使用。这形成跨帧辐照度反馈：Classic 的金字塔可能含已降噪的上帧 SSGI；旁路也仍读取旧帧。直接把当前帧现有金字塔接到 SSGI 会形成依赖环，不是可用的替换。需要一个不依赖 SSGI、在其消费前已生成的当前帧辐照度源，且需单独验证曝光与内容覆盖。
- 提请 owner 决定：在独立 current-frame producer 验证前，对会走历史 SSGI 的相机做整相机 Classic 回退；不要静默去掉 GI，也不要把独立 RTGI 路径一并拒绝。`GetIndirectDiffuseMode` 在首帧或颜色历史无效时可返回 Off；候选判定不能把这类暂时 Off 当成安全，否则第二帧或 DXR 回落后会重新进入历史 SSGI。拟以最终 Volume/FrameSettings 和实际 DXR 路由条件判定，并验证冷启动、次帧、无效 DXR、切回 Classic 和 RTGI 不误拒；Mixed 另按其实际 trace 链核查。本提议不改变 C-MODE-01；生产拒绝规则须先修订并审查 DESIGN。
- Area Shadow 对照：`HDRenderPIpeline.ScreenSpaceShadowsArea.cs:129–210,287–312,360–361` 保留两种历史的 allocation/import；手动关闭 filter 仅阻止 TAA、历史写入、噪声估计和两轮滤波，仍调用 `AreaShadowNoDenoise`。`RaytracingShadowFilter.compute:508–523` 以 `x/y`（`y<=0` 时零）归一化当前帧样本并保留 analytic 通道；直接跳过会把未归一化的积分值送给后续 shadow 写入。C-MODE-01 的 B5 仅覆盖 Directional/Punctual，未授权扩展面光旁路。若纳入，需要经 DESIGN 审查，明确不读写历史的图依赖、保留 resolve，以及 W2b 首次返回 Classic 时历史失效；现有手动 toggle 证据不关闭这些门。

### Sponza 最终预检的 SSGI 路由对照

[D3D12 PlayMode 1/1](C5SsgiSource01.xml) 在同一相机连续六帧观察当前路由与「颜色历史有效」条件下的同一选路。主动使历史无效后，普通 SSGI 与模拟 DXR 不可用的回落首帧均为 `Off`、屏幕空间 dispatch 为 0，但历史有效时两者均会选 `ScreenSpace`；下一帧实际各录制一次 SSGI dispatch。重新允许 DXR 后选 `RayTraced`，关闭 GI 后两种判定均为 `Off`，均无 SSGI dispatch。复用上节已封存的 GPU 历史辐照度证据，不再重跑标记纹理对照。这里是预检观察，不是新增生产拒绝规则，也不证明 Mixed 或任意 RTGI 配置的 fresh-noisy。全程 `Off/NotSubmitted`、零真实 evaluate。外置清单：`E:/DLSSRR-Evidence/B2-C5SsgiSource01/Evidence.sha256`。

### SSGI 恢复实施与验收（提案，未批准、未执行）

批准并更新 C-MODE-01 后，首个切点是 [HDRP 最终预检](../../../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.RRDispatch.cs#L24)，在为候选帧准备 Guide 租约之前，复用 [GI 路由解析器](../../../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/Lighting/ScreenSpaceLighting/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs#L39) 以 `allowSsgi: true` 预测历史有效时的路由。仅当预测为 `ScreenSpace`，按既有预检拒绝语义整相机保持 `Off/NotSubmitted`，不取得本帧 RR Guide 租约、不预约批次；不得修改 Volume、FrameSettings 或 SSGI 的实际选路。此提案不放行任何其它硬门。

| 复用的输入条件 | 新验收必须断言 |
|---|---|
| 普通 SSGI：历史冷、暖各一帧 | 冷帧实际 `Off` 但预测 `ScreenSpace`，不得漏拒；暖帧同样拒绝，Classic SSGI 仍实际录制。 |
| 请求 RTGI 但该帧 DXR 不可用：历史冷、暖各一帧 | 回退到历史 SSGI 的两帧都拒绝；不关闭 GI，不制造 RR 批次，暖帧继续 Classic SSGI。 |
| DXR 恢复，独立 RTGI；GI 关闭对照 | 不被 SSGI 理由拒绝，继续走原有下一门；用具体拒绝原因区分仍关闭的 fallback 门，不能只检查 `Off`。 |

所有用例要求零真实 evaluate；不重做已封存的标记纹理对照。Mixed 不能因通过这个单一判据而计为完整 fresh-noisy 签收；普通宿主 Present、C5、V4a/V4b/G8、R5b/D10 和真实 B2 的前置关系不变。

### 面光无历史滤波路径的数值对照

[AreaResolve 实测 XML](../AreaResolve/Measured.xml) 验证 Classic → 手动关闭滤波 → Classic。中间帧 1435 在同一个 GPU pass 中读回 resolve 前的积分和 analytic，以及 resolve 后输出。独立解码 640×480 RGBA16F：91,374 个正分母像素按 `x/y` 归一化，其中 89,605 个与直接使用原积分的结果不同（差值 > 0.001）；215,826 个非正分母像素输出 0。全屏 analytic 通道逐值保留，B/A 为 0/1，最大绝对量化误差 0.00048828125。关闭滤波时一次 resolve、零 history writes；恢复滤波时 history write 和 denoise 恢复。未验证绕过期间移除历史 allocation/import，也未验证恢复后旧历史是否符合 reset 契约。生产 C-MODE-01 路由未变更。

### 面光历史的每槽连续性

两张持久历史与其他屏幕空间阴影共享，按 `slot / 4` 选切片。`HDCamera.ValidShadowHistory` 同时检查灯实例、灯类型和相机上一帧；只有开启滤波的面光帧才调用 `PropagateShadowHistory`。原面光 pass 只用 `EvaluateHistoryValidity` 的全局值，未查询该槽的连续性，因此不能把恢复滤波等同于拒绝间隔前的样本。`AreaShadowApplyTAA` 还检查 analytic 相似度、重投影与深度：证明传入有效值错误，不等于证明所有像素都消费旧历史。无滤波帧无需销毁共享历史；不能为一盏面光清空其它灯的通道。`AreaShadowHistoryAcrossFilterGap` 单项验证槽追踪和两张历史 GPU 读回，不启用生产 RR。`AreaHistory01` 在预热阶段触发 DXR PSO `0x80070057` 后崩溃，未到断言或读回；见 [运行摘要](../RunSummary.md#device-removal-follow-up--windows-event-correlation)。目前上述连续性差异仍是源码证据，不能宣称实测了间隔前历史的消费。

[隔离 compute 实测](../AreaTemporal/Measured.xml) 在 D3D12 直接执行未修改的 `AreaShadowApplyTAA`，不加载 Sponza、不提交 DXR。32×32 当前积分、固定深度/零运动、匹配 analytic，历史取两组不同值。`_HistoryValidity=0` 的两张 RGBA32F 输出逐字节一致，2,048 个像素精确等于当前积分参考；设为 1 后所有 1,024 个像素的两个累积通道均受历史影响，analytic 与 alpha 保持不变。可据此确认错误传入 1 在条件满足时有实际影响；不能将其当作 `AreaHistory01` 的相机、RG 导入、真实槽重用或 RR 路由验收。该 compute 轮次未改 Classic 历史判定或正式 RR 路由。

随后 [AreaPolicy01](../AreaPolicy/Baseline.xml) 0/2、[AreaPolicy02](../AreaPolicy/Fixed.xml) 2/2 在 `Null Device` 配对验证。Classic 已改为仅在 `filterTracedShadow` 打开时请求并导入两张历史及读入运动矢量，保留其他灯共享的历史资源；过滤恢复首帧、槽位复用到另一盏灯或灯类型改变时，按相机上一帧的槽位记录拒绝旧历史。连续有效时保留全局有效值，未改无滤波 resolve 或最终阴影写入。配对测试分别覆盖 CPU 灯实例、槽位、灯类型、跳帧、重获连续性及源码依赖边界；不是 RenderGraph 实帧导入、GPU 无滤波停更或画面对照。该配对当时未覆盖完整相机 DXR。

随后 [AreaHistoryMinimal01](../AreaPolicy/MinimalDXR.xml) 通过 1/1：256×192 独立运行时场景，一盏矩形面光、两个使用默认 Lit 的几何体，无 Sponza、无 RR。相机帧 2/3/4 使用同一槽 0，历史导入数为 2/0/2，历史更新分支计数为 1/0/1，时间有效值为 1/0/0。关闭滤波时，两张 RGBA16F 历史切片各 49,152 像素逐字节不变；恢复后 Shadow/Analytic 分别有 49,065 / 49,152 个像素变化。无滤波 resolve 独立验证 48,759 个正分母像素、41,938 个非平凡归一化像素及保留的 analytic，最大误差 .00048828125。原始文件在 `E:/DLSSRR-Evidence/B2-W2a-03/AreaHistoryMinimal01`。同一个最小场景中的一帧间隔已实测；不覆盖 Sponza 或多光源、此前 PSO 崩溃根因、生产 RR 旁路与 W2b reset。

验证入口：HDRP Runtime.Tests `RRCallsiteTests.SSGIUsesOneResolutionForDispatchAndBothKernelsBeforeBypass`、`RasterSSRStopsBeforeTransparentResolveAndHistoryButKeepsRTR`。测试只验证源码顺序；运行记录由 B2 Summary 引用。未做 active RR 对照或视觉签收。

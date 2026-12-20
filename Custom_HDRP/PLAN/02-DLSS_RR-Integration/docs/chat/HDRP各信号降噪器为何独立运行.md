# HDRP各信号降噪器为何独立运行

## 🧑‍💻 User

为什么hdrp自己的降噪器是ao shadow rtr rtgi各跑一套而不是把光照结果合并再统一降噪？
（可以看看hdrp14的源码 https://github.com/Unity-Technologies/Graphics/tree/2022.3/staging）

---
## 😀 默认助手 (7)

先说结论：**HDRP 的降噪器实际由两个可复用的基础模块和按信号类型特化的滤波核组成，并不是四套互相独立的实现；这些模块之所以没有合并成“合成光照后统一降噪”，是因为这四种信号在物理含义、时域复用域、滤波几何、噪声统计和组合顺序上都不一样。** 合并到同一张 lighting buffer 之后，这些信息就丢失了。

下面结合 `2022.3/staging` 的源码（在 `Packages/com.unity.render-pipelines.high-definition/Runtime/` 下）说明。

---

## 1. 源码中实际的分法：共享代码，不共享 pass

| 效果 | 时域 | 空域 | 入口 |
|---|---|---|---|
| RTAO | `HDTemporalFilter.Denoise`（单通道） | `HDDiffuseDenoiser.Denoise`（单通道） | `Raytracing/HDRenderPipeline.RaytracingAmbientOcclusion.cs` `DenoiseAO` |
| RTGI / SSGI | `HDTemporalFilter.Denoise`（颜色，可选第二轮） | `HDDiffuseDenoiser.Denoise`（颜色，可半分辨率/抖动） | `Raytracing/HDRenderPipeline.RaytracingIndirectDiffuse.cs` `DenoiseRTGI`；`ScreenSpaceLighting/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs` `DenoiseSSGI` |
| RTR | `ReflectionDenoiser.compute` 里自带的 temporal accumulation | 可分离 H/V bilateral，半径由 roughness/N·V LUT 决定 | `HDReflectionDenoiser.cs` `DenoiseRTR`；`HDRenderPipeline.RaytracingReflection.cs` `DenoiseReflection` |
| RT 阴影（并入 screen-space shadow 通路） | `HDTemporalFilter.DenoiseBuffer`（数组 history，每灯 slice/mask） | `HDDiffuseShadowDenoiser`（directional/point/spot 分离 kernel） | `Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsDirectional.cs` / `...Punctual.cs` |
| GTAO（非 RT，对照） | `GTAOTemporalDenoise.compute` | `GTAOSpatialDenoise.compute` | `ScreenSpaceLighting/HDRenderPipeline.AmbientOcclusion.cs` |

也就是说：**AO 和 GI 共用 `HDTemporalFilter` + `HDDiffuseDenoiser` 的代码，但每次调用都是独立的 pass、独立的 history、独立的半径和分辨率设置**；RTR 和阴影则因为信号性质差得更远，连滤波核都是单独的 compute shader。此外，每种效果还有自己的 history 槽位（`HDCameraFrameHistoryType`：`RaytracedAmbientOcclusion`、`RaytracedShadowHistory[Validity/Distance]`、`RaytracedReflection`、`RaytracedIndirectDiffuseHF/LF`），`HDCamera.HistoryEffectSlot` 也按效果分别记录 history 是否有效。

<details>
<summary>源码索引（可展开）</summary>

- `RenderPipeline/Raytracing/HDTemporalFilter.cs`（`Denoise` / `DenoiseBuffer` / `HistoryValidity`）
- `RenderPipeline/Raytracing/Shaders/Denoising/TemporalFilter.compute`（`ValidateHistory`、`TemporalAccumulation*`、array 版）
- `RenderPipeline/Raytracing/HDDiffuseDenoiser.cs` + `Shaders/Denoising/DiffuseDenoiser.compute`（16 点低差异盘采样、half-res 4 点、`Gather*`、按帧抖动）
- `RenderPipeline/Raytracing/HDReflectionDenoiser.cs` + `Shaders/Denoising/ReflectionDenoiser.compute`
- `RenderPipeline/Raytracing/HDDiffuseShadowDenoiser.cs` + `Shaders/Denoising/DiffuseShadowDenoiser.compute`
- `RenderPipeline/Raytracing/Shaders/Denoising/BilateralFilter.hlsl`（normal/depth/plane 权重）、`DenoisingUtils.hlsl`
- `Lighting/ScreenSpaceLighting/HDRenderPipeline.AmbientOcclusion.cs`（GTAO 空间/时域降噪）
- `RenderPipeline/PathTracing/PathTracing.cs`（路径追踪的统一图像降噪：OIDN/OptiX）

</details>

---

## 2. 为什么不能“合并光照再统一降噪”

### 2.1 信号语义不同：可见性与 radiance 不能混

- **AO**：半球余弦加权可见性，标量，$[0,1]$；
- **阴影**：**每盏灯**的可见性 $V_l$，标量；而且灯有不同角直径、位置和范围；
- **RTGI**：间接漫反射 radiance（RGB、HDR）；
- **RTR**：镜面反射 radiance（RGB、HDR，且随视角和 roughness 剧烈变化）。

HDRP 里的组合关系大致是：

$$L_o \approx f_d\cdot\left(L_{\text{direct}}\cdot V_{\text{shadow}} + L_{\text{indirect,diffuse}}\cdot \mathrm{AO}\right) + f_s\cdot L_{\text{reflection}}$$

可见性类信号（AO/阴影）和 radiance 类信号（GI/反射）在光照方程里处于不同位置、需要**先后乘不同的量**。HDRP 把降噪放在“乘材质/BRDF 之前”：

- 阴影在 light loop 里按灯参与直接光（每灯独立）；
- AO 在 `ComposeAO` 之后作为可见性参与间接光；
- RTGI 输出进 `_IndirectDiffuseTexture`，在 `LightLoop.hlsl` 里作为 `bakeDiffuseLighting`，之后才乘 `diffuseColor`；
- RTR 输出作为间接高光。

这正是“先解调、后调制”（demodulation）的思路：**降噪的是不含 albedo/BRDF 的信号，不是最终颜色**。如果先合成再降噪，高对比纹理（albedo 边缘）和直射光就会混进滤波邻域，filter 分不清“边缘是纹理还是噪声”，要么糊纹理，要么需要额外做 albedo 解调，等于绕回原地。

### 2.2 时域复用域不同

- **AO / GI（漫反射）**是（大体）视角无关的量，可以放心用表面 motion vector 重投影，“同一个表面点”即有效。HDRP 的 `TemporalFilter.compute` 用当前/历史深度、法线、motion vector 做 `ValidateHistory`，失效原因有专门的 flag（`HISTORYREJECTIONFLAGS_POSITION/NORMAL/MOTION/...`），并且可选 `occluderMotionRejection` / `receiverMotionRejection`。
- **RTR 是视角相关信号**。`ReflectionDenoiser.compute` 里对 roughness 做了**分段**处理：`ROUGHNESS_ACCUMULATION_THRESHOLD 0.5`，rough 时用样本计数式累积（`accumulationFactor = sampleCount >= 8 ? 0.93 : n/(n+1)`），smooth 时改用邻域 AABB 裁剪 + fast tonemap 后按亮度反馈（0.91–0.96）；还要处理 `_AffectSmoothSurfaces`（完美镜面是否降噪）、`_RaytracingReflectionMinSmoothness` 等。因为镜面反射的历史更容易 ghosting（视角一变，反射内容就变），粗暴累积就会拖影。

合并后只有一个 history：移动一盏灯只该让阴影历史失效，不该拖累 GI/AO；roughness 变化只该影响反射。混在一起时，任何一条失效条件都会把所有信号一起丢弃，噪声立即大幅增加；用同一套 motion vector 和 rejection 阈值也会顾此失彼。

### 2.3 滤波核和几何先验完全不同（这是最硬的一条）

每个降噪器都用了只有该信号才有的元数据：

- **阴影**（`DiffuseShadowDenoiser.compute`）：用灯的**立体角**反推半影在屏幕上的像素半径，从而决定 filter 半径和 sigma。方向光的角直径 `_RaytracingLightAngle` 由 C# 侧从 `additionalLightData.angularDiameter` 传入；点/聚光换算为 $\Omega \approx \arctan(r/d)$，再投影成像素半径，并 clamp 到 `_DenoiserFilterRadius`。它还有 directional / point / spot 三套 kernel，spot/point 会用 `PositionInSpotRange` / `PositionInPointRange` 剔除灯范围外的 tap，可选 `DISTANCE_BASED_DENOISER`。**合并后灯的身份和半影几何信息都没有了**，一盏大角直径太阳和一盏小点光源的半影宽度完全不同，不可能共用一个半径。
- **反射**（`ReflectionDenoiser.compute`）：filter 半径从 `_ReflectionFilterMapping` LUT 采样，输入是 $(\mathbf{n}\cdot\mathbf{v}, \text{roughness})$；sigma 与半径挂钩（`BILATERAL_FILTER_SIGMA 0.9`）；roughness 还决定时域策略。这些都必须针对反射信号。
- **AO / GI**（`DiffuseDenoiser.compute`）：世界空间圆盘内 16 个低差异采样点（Owen-scrambled 序列，按帧抖动）；滤波半径是经验式 $r = d\cdot\text{radius}/\operatorname{lerp}(5,50,\operatorname{saturate}(d/500))$；半分辨率时 4 点 + `Gather` 共享内存 pass；单通道（AO）与颜色（GI）分开。漫反射是视角无关的低频信号，这种“世界空间盘 + 法线局部坐标系”的采样才合适。

如果合成一张 lighting buffer，一个 denoiser 只能选一种滤波拓扑、一套权重、一个半径。要么过度模糊（镜面反射被糊掉、半影变脏），要么降噪不足（GI/AO 残留噪点）。

### 2.4 噪声统计与动态范围不同

- AO/阴影是“二元可见性”的方差（0/1，方差由 $p(1-p)$ 决定，值域 $[0,1]$，不会出现 firefly）。`HDTemporalFilter` 在 AO 里传 `exposureControl = false`（见 `DenoiseAO`）；
- RTGI/RTR 是 HDR radiance，方差随光照/反照率变化，有离群亮点，需要 clamp/tonemap/亮度反馈（反射里就是 `FastTonemap` + AABB clip + 亮度权重反馈）。

合并后，$X = X_{\text{AO}} + X_{\text{shad}} + X_{\text{GI}} + X_{\text{refl}}$，方差是

$$\operatorname{Var}(X)=\sum_i \operatorname{Var}(X_i) + 2\sum_{i<j}\operatorname{Cov}(X_i,X_j)$$

各分量的方差量级差很多（直射光根本不噪，二元可见性是另一类），用同一个裁剪阈值或同一个反馈权重一定会错：对反射“够用”的 clamp 会把 GI 的细节裁掉；对可见性合适的滤波范围对高光反射又会拖影。

### 2.5 分辨率、格式、带宽和独立设置都不同

- AO/阴影是单通道，在 `[0,1]` 内，可以 `R8/R16` 或打包；GI/RTR 是 3 通道 HDR（`R11G11B10` / `RGBA16F`）；
- RTGI/SSGI 有 `halfResolutionDenoiser`、`secondDenoiserPass` 这类独立开关；RTR 有 `fullResolution`、`bounceCount`、`affectSmoothSurfaces`；AO 有自己的 `denoiserRadius` 与 motion rejection 开关。它们还各自读 `LightingQualitySettings` 的独立档位（`RTAODenoise`、`RTGIDenoise`、`RTRDenoise`、`SSGIDenoise` 等）；
- history 也是各自按需分配，例如 RTGI 的 history 分辨率倍率、shadow history 是 per-light 的数组 slice。

合并会迫使所有信号用同一分辨率、同一 HDR 精度、同一时长和同一 history；带宽与显存不降反升，独立开关和独立质量档位也没了。

### 2.6 组合顺序和消费者不同

AO 要在光照组合之前由 `ComposeAO` 产出；阴影在 light loop 里按灯使用（`HDTemporalFilter.DenoiseBuffer` 就是给 screen-space shadow 数组按灯 slice 做时域的）；RTGI 和 SSGI 进 `_IndirectDiffuseTexture`；RTR 进反射通路。各自在 RenderGraph 里都是“trace 后立刻 denoise，再交给消费者”。如果统一在光照之后降噪，就等于把降噪推迟到所有这些组合之后，前面的所有依赖与调度都得重排，而且必须先把所有信号都算出来，没法单独关闭某个效果。

---

## 3. 什么时候 HDRP 会用“统一降噪”？

- **路径追踪器**：`PathTracing.cs` 用的是 Unity Denoising 插件的**整帧图像降噪器**（OIDN / OptiX），因为路径追踪是把所有光照项累积成一张收敛的 HDR 图再降噪，属于“离线式”质量模式；即便如此，它也会传入 **albedo / normal AOV** 作为引导（`useAOVs`），还可以开 temporal 模式做时序稳定。这恰好说明：**统一降噪需要一个“已经是完整 radiance”的单一信号，并依赖 guide buffer 才成立**，不适用于实时的分项效果。
- **NRD 这类通用降噪库**同样是把 diffuse / specular / shadow 作为**不同输入信号分别降噪**，而不是让调用者把四者相加后只喂一张图。
- 帧末的 TAA 是对最终颜色的轻量时域滤波，但它没有半影几何、roughness、per-light 信息，也无法替代这些专用降噪器。

HDRP 已经做的“统一”，是**实现层面的复用**：AO/RTGI/SSGI 共用 `HDTemporalFilter` + `HDDiffuseDenoiser`（只换 `singleChannel`、半径、半分辨率、第二轮等参数），阴影共用 `HDTemporalFilter.DenoiseBuffer` 的数组 history 机制。这是可以共享的部分；**pass 级、history 级、滤波核级别不合并**，才是合理的设计。

---

## 4. 一句话总结

降噪不是单纯的图像处理，而是**带有信号先验的估计问题**：AO/阴影是可见性（标量、每灯、半影几何），RTGI/RTR 是待乘 BRDF 的 HDR radiance（视角相关、roughness 相关），它们需要不同的滤波核、不同的重投影、不同的历史有效性与不同的分辨率。HDRP 把它们分别降噪，是在“乘材质之前”保留信号的物理含义，用最少的先验把每一类噪声用对的滤波器消掉；合并成一张 lighting buffer 再统一降噪，等于把这些先验全部扔掉、用一个 compromise 的滤波器同时处理四类统计性质不同的噪声，结果必然是过糊或降不干净。

---
## 🧑‍💻 User

如果要做神经式统一重建，理论上仍可像 DLSS-RR 那样先准备完整引导和统一噪声输入；这正是它要求一整套 albedo、normal/roughness、spec motion/hit distance、历史契约和上游联合设计的原因。HDRP 现有经典降噪器没有走这条路，它选择的是“共用组件、按效果滤波、在光照中各自合成”，这样更适合它的延迟/前向混合渲染架构和独立回退机制。

看下streamline 集成文档，这种混合管线到底怎么接dlss-rr

---
## 😀 默认助手 (7)

我把 Streamline 当前主分支上相关文档都看了一遍：`docs/ProgrammingGuideDLSS_RR.md`、`docs/DLSS-RR Integration Guide.pdf`、`docs/ProgrammingGuideDLSS.md`，以及头文件 `include/sl_dlss_d.h`、`sl_core_types.h`、`sl_consts.h`。先说结论：

> **DLSS-RR 并不是替换 HDRP 中四个经典降噪器中的某一个；它会把“逐效果降噪 + TAA/Upscale”这一整段替换成一次 `slEvaluateFeature(kFeatureDLSS_RR)` 调用。** 渲染端负责产出一张“带噪声的统一 HDR 颜色 + 一整套 guide buffer + 一致的常量/历史约定”，降噪、时域累积、抗锯齿、上采样全由这一个神经网络 pass 完成。原来按效果的降噪器、history、TAA 都只保留为 fallback。

下面按“Streamline 调用骨架 → RR 的输入约定如何映射到你的混合管线 → 混合管线要改什么”来讲。

---

## 1. 一帧总览：管线前后变化

```text
经典 HDRP-like 混合管线：
  GBuffer(延迟) + Forward 透明/ForwardOnly
    → light loop：RTAO/RTGI/RTR/shadow 各自 trace → 各自 temporal+spatial denoise → 各自合成
    → HDR color (render res) → TAA/Upscale → Post → UI

接 DLSS-RR 后：
  GBuffer(延迟) + Forward(透明/ForwardOnly) + Guide Pack
    → light loop：所有 RT 项用“未降噪的 raw 信号”合成
    → noisy HDR color（render res、jittered、pre-tonemap）
    → [ slEvaluateFeature(kFeatureDLSS_RR) ]  ← 降噪 + upscale + AA 一次完成
    → 全分辨率 HDR → Post（此时在输出分辨率）→ UI
```

文档明确要求：RR **放在后处理阶段、tone mapping 之前，越靠近 post 开头越好**；`Depth of Field 绝对必须在 RR 之后`（或用 Preset E/F 的 DoF guide）；RR 之后的所有 post 效果都必须能在输出分辨率下工作。这意味着 HDRP 的 post stack（bloom、曝光、tone mapping、grading、DoF、motion blur 等）整体要挪到 RR 之后，在 display res 上运行。

---

## 2. Streamline 接入骨架（按 `ProgrammingGuideDLSS_RR.md`）

<details>
<summary><b>Streamline API 调用顺序（可展开看伪代码）</b></summary>

```cpp
// ===== 1) 启动：slInit 必须在任何 DXGI / D3D12 / Vulkan 调用之前 =====
sl::Preferences pref{};
pref.showConsole = false; pref.logLevel = sl::eLogLevelDefault;
pref.pathsToPlugins = ...; pref.numPathsToPlugins = ...;
pref.applicationId = myId;              // NGX 组件（DLSS）需要
pref.engineType = myEngine;             // Unity 等
SL_CHECK(slInit(pref));                 // 失败要区分 driver/OS/GPU
// 链接/加载 sl.interposer（proxy），或按 ProgrammingGuideManualHooking.md 手动 hook

// ===== 2) 设备 =====
SL_CHECK(slSetD3DDevice(nativeDevice)); // 或 slSetVulkanInfo

// ===== 3) 支持性检查 → fallback 分支 =====
sl::AdapterInfo ai{ /* deviceLUID 等 */ };
if (SL_FAILED(res, slIsFeatureSupported(sl::kFeatureDLSS_RR, ai)))
    goto classicHDRPpath;               // 驱动旧/OS旧/非支持 GPU
// 还可用 slGetFeatureRequirements(kFeatureDLSS_RR, req) 看 flags / maxNumViewports / Vulkan 扩展

// ===== 4) 分辨率 + 选项 =====
sl::DLSSDOptions opt{};
opt.mode = sl::DLSSMode::eBalanced;     // RR 与 DLSS-SR 共用 mode
opt.outputWidth = outW;  opt.outputHeight = outH;
opt.colorBuffersHDR = sl::Boolean::eTrue;                  // RR 必须 HDR
opt.normalRoughnessMode = sl::DLSSDNormalRoughnessMode::ePacked;
opt.worldToCameraView = ...; opt.cameraViewToWorld = ...;  // 走 hit-distance 路径时用
opt.preExposure = ...; opt.exposureScale = ...;
opt.qualityPreset = sl::DLSSDPreset::eDefault;             // 默认推荐；另有 D/E/F
sl::DLSSDOptimalSettings os{};
SL_CHECK(slDLSSDGetOptimalSettings(opt, os));              // → os.optimalRenderWidth/Height
setRenderResolution(os.optimalRenderWidth, os.optimalRenderHeight);
SL_CHECK(slDLSSDSetOptions(viewport, opt));

// ===== 5) 每帧：Constants =====
sl::Constants c{};
c.cameraViewToClip = ...; c.clipToCameraView = ...;        // row-major，不含 jitter
c.clipToPrevClip  = ...; c.prevClipToClip  = ...;
c.jitterOffset = {jx, jy};                                 // render-res 像素，[-0.5, +0.5]
c.mvecScale = {1.0f/renderW, 1.0f/renderH};                // 若 MV 是像素单位；HDRP 按其编码换算
c.cameraPos/Up/Right/Fwd, cameraNear/Far/FOV/AspectRatio...
c.depthInverted = sl::Boolean::eTrue;                      // HDRP 是 reversed-Z
c.cameraMotionIncluded = eTrue;
c.motionVectorsJittered = eFalse;                          // 按实际约定
c.reset = eFalse;                                          // 切镜头/瞬移时置 eTrue
SL_CHECK(slSetConstants(c, frameToken, viewport));

// ===== 6) 每帧：Tag 资源（SL 管理被 tag 资源的 state，不用手动 transition）=====
sl::ResourceTag tags[] = {
  { &colorIn,    sl::kBufferTypeScalingInputColor,  sl::ResourceLifecycle::eOnlyValidNow, &inExtent  },
  { &colorOut,   sl::kBufferTypeScalingOutputColor, sl::ResourceLifecycle::eOnlyValidNow, &outExtent },
  { &depth,      sl::kBufferTypeDepth,              ... },
  { &mvec,       sl::kBufferTypeMotionVectors,      ... },
  { &albedo,     sl::kBufferTypeAlbedo,             ... },
  { &specAlbedo, sl::kBufferTypeSpecularAlbedo,     ... },
  { &normRough,  sl::kBufferTypeNormalRoughness,    ... },  // alpha=roughness, ePacked
  { &specHitDis, sl::kBufferTypeSpecularHitDistance,... },  // 或 kBufferTypeSpecularMotionVectors
  // 可选：TransparencyLayer / ColorBeforeTransparency / SSS guide / DoF guide / ResponsivityMask
};
SL_CHECK(slSetTagForFrame(frameToken, viewport, tags, _countof(tags), cmdList));

// ===== 7) 执行（放在 post 开头、tonemap 之前）=====
const sl::BaseStructure* ins[] = { &viewport };
SL_CHECK(slEvaluateFeature(sl::kFeatureDLSS_RR, frameToken, ins, 1, cmdList));
restoreCommandListState(cmdList);  // manual-hook 模式必须；常规 interposer 模式由 SL 代管

// ===== 8) 状态/资源 =====
sl::DLSSDState st{}; slDLSSDGetState(viewport, st);   // estimatedVRAMUsageInBytes
slAllocateResources(sl::kFeatureDLSS_RR, viewportId); // 多 viewport 时显式分配
slFreeResources(sl::kFeatureDLSS_RR, viewportId);     // 关闭相机/释放
// opt.mode = eOff 是“关 RR 不释放资源”；slShutdown() 在销毁 device 前调用
```
注意：`slSetTagForFrame` / `slSetConstants` / `slDLSSDSetOptions` 与 `slEvaluateFeature` 必须使用**同一个 frame token 和 viewport**。

</details>

补充几个“模式”层面的点：
- RR 是 DLSS-SR 的**扩展**：要先按 DLSS 的方式设置好 mode/output 等，再打开 RR；**RR 打开时覆盖 DLSS-SR**（SR 不再执行）。支持的 mode 与缩放比：Performance 0.50×、Balanced 0.58×、Quality 0.66×、UltraPerformance 0.33×、DLAA 1.0×（不放大）。
- **RR 不支持 Dynamic Resolution Scaling**：运行中改输入分辨率会触发 denoiser 重新初始化。HDRP 的动态分辨率在 RR 开启时必须禁用。
- RR 忽略 DLSS 的 `sharpness` 与 `useAutoExposure`；`preExposure` / `exposureScale` 仍可传。
- RR 发行版 = `sl.dlss_d.dll`（Streamline 的 DLSS-RR 插件）包装 `nvngx_dlssd.dll`。

---

## 3. RR 的输入约定及其在混合管线中的映射

文档（3.4 节）列的必需/可选 buffer 如下。右列是一个 HDRP-like 延迟+前向混合管线里对应的产出方式：

| Streamline BufferType | 内容 / 格式约定 | 混合管线里怎么来（HDRP 对照） |
|---|---|---|
| `kBufferTypeScalingInputColor` | **Noisy** RT 输入颜色；标准 3 通道；输入分辨率（render res）；HDR linear | 关闭所有 RT 降噪后 light loop 合成的 HDR 颜色：`shadow×direct + AO×indirect + RTGI + RTR` 全部用 raw 信号 |
| `kBufferTypeScalingOutputColor` | 降噪+上采样后的全分辨率颜色；3/4 通道 | RR 写；之后才进入 tonemap/post |
| `kBufferTypeDepth` / `kBufferTypeLinearDepth` | HW depth 或 view-space depth；单通道；near 0/far 1 可反 | HDRP depth buffer；reversed-Z → `Constants::depthInverted = eTrue` |
| `kBufferTypeMotionVectors` | dense MV（相机+动态物体），RG16F/RG32F，输入分辨率 | HDRP motion vectors；用 `Constants::mvecScale` 归一化到 [-1,1]；注意 `motionVectorsJittered` 是否置位 |
| `kBufferTypeAlbedo` | **Diffuse** albedo；**linear（sRGB 不支持）**；3 通道；天空默认 `(0.5,0.5,0.5)` | 从 GBuffer 解算：metallic workflow 是 `baseColor×(1−metallic)`；forward-only 材质需要额外 MRT/guide pass；透明强反射可向透明表面值 blend |
| `kBufferTypeSpecularAlbedo` | 平均镜面反射率（给视角方向）；linear 3 通道；天空 `(0,0,0)` | 按文档 Appendix：`EnvBRDFApprox2(F0, roughness², N·V)`（需要 F0、roughness、N·V） |
| `kBufferTypeNormals` 或 `kBufferTypeNormalRoughness` | 归一化 shading normal；RGB16F（默认）/RGB32F/RGB8_SN；用 hit-distance 路径时**必须 world-space**；若 packed，roughness 在 alpha + `normalRoughnessMode=ePacked`；天空 `(0,0,0)` | HDRP 法线是 octahedral 编码 + roughness 在 alpha → 需要一个 decode/repack 的 guide pass；延迟法线是 view 还是 world 要按路径选 |
| `kBufferTypeRoughness` | “linear roughness”；独立时建议单通道（R8/R16）；天空 `0` | HDRP `perceptualRoughness`（文档附录算 spec albedo 时再平方当 α——与 HDRP 的 `α = perceptualRoughness²` 一致，不要直接传 α） |
| `kBufferTypeSpecularMotionVectors` | 反射的 dense MV（“virtual reflected geometry”），RG16F/32F，输入分辨率 | 需要自己算：用上一帧矩阵重投影反射命中点/反射向量（RTR 有命中距离可用；SSR/混合反射较难） |
| **或** `kBufferTypeSpecularHitDistance` | world-space `origin→hit` 距离（原点必须在 primary surface 上）；FP16/FP32；天空 `FP16_MAX/FP32_MAX`；同时需要 `DLSSDOptions::worldToCameraView`、`cameraViewToWorld`（+世界空间法线 + depth） | RR 用 hit distance + 矩阵自行算 reflection motion。RTR/SSR 需要导出 hit distance（目前要新增/确认）；probe/sky 回退用大值 |
| `kBufferTypeTransparencyLayer`（+ `...Opacity`） | 可选：粒子/透明层；4 通道 premultiplied（RGB×A，A=混合因子）或两路 3 通道；**只 upscale 不 denoise** | HDRP 的 forward 透明/粒子可以单独渲染到这一层；或继续进 noisy color（见下） |
| `kBufferTypeColorBeforeTransparency` | 可选：透明之前的 noisy color 快照；**格式必须与 noisy color 相同**；防粒子 ghosting（Preset E/F） | 如果透明物体进 color input，用这个 guide 帮 RR 区分 |
| `kBufferTypeScreenSpaceSubsurfaceScatteringGuide` | 可选：`luminance(colorAfterSSS−colorBeforeSSS)`（或 `(diffuseAfter−before)*diffuseAlbedo`）；1ch FP16；无 SSS 像素 0 | HDRP SSS 若在 RR 之前做，需要这个 guide |
| `kBufferTypeDepthOfFieldGuide` | 可选（Preset E/F）：`luminance(colorAfterDOF−colorBeforeDOF)`；1ch FP16；blur 不能有位移 | 文档要求 DoF 在 RR 之后；若必须在前则用这个 guide |
| `kBufferTypeResponsivityMask` | 可选（仅 Preset F）：响应度提示 [-1,1]，默认 0 | 极端情况用（雨滴水洼等） |
| `kBufferTypeAlpha` / `kBufferTypeScalingOutputAlpha` | 可选（Preset E/F）：alpha 上采样（`alphaUpscalingEnabled=eTrue`） | 需要 alpha 时用；否则只上采样 RGB |

**历史/一致性约定**也在这里：`Constants::reset`（切镜头/瞬移/场景切换，对应 HDRP 的 `EvaluateHistoryValidity` / `HistoryEffectSlot` 那套失效条件）、jitter、MVs、曝光，全部要跟 RR 的假设保持一致。

---

## 4. 混合管线（HDRP-like）具体要改什么

### 4.1 关掉“按效果降噪”和 TAA，保留 fallback 路径

- 把 `DenoiseAO` / `DenoiseRTGI` / `DenoiseSSGI` / `DenoiseReflection` / screen-space shadow 的 `HDTemporalFilter`+空间降噪整条链在 RR 开启时短路掉，直接拿 trace 后的 raw 信号进 light loop 合成（`HDRenderPipeline.RaytracingAmbientOcclusion.cs` 的 `traceAOResult.signalBuffer`、`DenoiseRTGI` 之前的 `rtGIBuffer`、`DenoiseReflection` 之前的 `rtrResult`、shadow 的 noisy buffer 都还在，正好当 noisy 输入）。
- 解析式/非采样的滤波保留（shadow map + PCSS、贴图过滤等），它们不是 Monte-Carlo 噪声，直接留在 color input 里。
- TAA 必须关（RR 自己做时域累积+AA）。HDRP 的 `TemporalAntialiasing` 和 history 不再走；原来的 `HistoryEffectSlot` 失效逻辑转为 `Constants::reset` 的输入。
- 这些设置（AO/GI/RTR/SSR 的 `denoise` 开关、`denoiserRadius`、`secondDenoiserPass`、`halfResolutionDenoiser`、history buffer）在 RR off 时仍然照旧用——这就是 fallback。

### 4.2 渲染分辨率、jitter 与常量

- 用 `slDLSSDGetOptimalSettings` 得到的 `optimalRenderWidth/Height` 决定渲染分辨率（替换掉 HDRP 的 TAAU/缩放比例）；**禁用 dynamic resolution**。
- Jitter 换成 DLSS 规范的 Halton 序列：RR 文档建议**至少 32 个 jitter 位置**（DLSS 指南的最小相位表：UltraPerf 72 / Perf 32 / Balanced 24 / Quality 18 / DLAA 8；公式 $\text{TotalPhases} = \text{Base} \times (\text{TargetRes}/\text{RenderRes})^2$）。
- jitter 以 render-res 像素为单位、范围 $[-0.5, 0.5]$，通过 `Constants::jitterOffset` 传给 SL；`Constants` 里的矩阵**不能含 jitter**；如果 MV 含 jitter 要置 `motionVectorsJittered`。HDRP 原本 TAA 的 jitter 相位/序列要替换。
- 矩阵 row-major、左乘；`mvecScale` 按 HDRP motion vector 的编码方式换算；reversed-Z 记着 `depthInverted=true`。

### 4.3 新增 guide 产出（这是最大的“上游联合设计”工作量）

- **GBuffer 解包/重打包 pass**：HDRP 的 normal buffer 是 octahedral 编码 + roughness 在 alpha，要 decode 成 world normal，再按 `kBufferTypeNormalRoughness`（RGB16F + alpha=roughness）或分别 `kBufferTypeNormals` + `kBufferTypeRoughness` 输出。同时算 diffuse albedo（按 HDRP 材质模型：baseColor/metallic/specularColor 解成 diffuse albedo 与 F0）和 specular albedo（`EnvBRDFApprox2`，需要 N·V，所以要么在 lighting 时顺手写，要么 guide pass 里带相机矩阵/深度重算）。
- **forward-only / 透明物体也要有 guide**：延迟 GBuffer 不覆盖 forward 材质的（HDRP 的 forward-only、透明、粒子、decal 等）要么在 forward pass 里加 MRT 写 guide，要么单独 guide prepass。文档允许对强反射透明（窗/水）把 albedo/normal/roughness 向透明表面值 blend；但走 hit-distance 路径时 normals 必须 world-space 且不能 blend（depth/normal/hit distance 要与 opaque 或透明表面保持一致）。
- **guide 必须干净**：不能有 dithering/随机 alpha 噪声；天空按默认值清（albedo 0.5 灰、spec albedo 0、normal 0、roughness 0、hit distance FP16_MAX）。文档原话：noisy guide buffers 会让 RR 结果 grain/ghosting。
- **specular motion vectors 或 hit distance 二选一**：
  - hit-distance 路径：导出 `SpecularHitDistance`（RTR/SSR 的命中距离，world-space，原点在主表面）+ 世界空间法线 + depth + 在 `DLSSDOptions` 里传 `worldToCameraView`/`cameraViewToWorld`（配合 `Constants` 的 `cameraViewToClip`/`clipToCameraView`）。这是相对省事的路径，因为 RR 自己算反射运动。
  - spec MV 路径：自己算反射的屏幕空间运动（用上一帧 VP 重投影 `position + reflect(-view, normal) * hitDistance`）；SSR/混合反射/sky 回退要设计一致语义。
  - 这两条路 HDRP 今天都没有现成统一 buffer，需要新增导出/计算，这跟上一轮说的一样是“上游联合设计”。

### 4.4 采样要求（会反过来约束 HDRP 的 RT 采样器）

RR 文档 3.5 明确：**RR 假设空间和时间上独立的样本**——
- 不要 checkerboard rendering、不要屏幕空间 dithering、不要全屏共享采样模板（初始 pixel jitter 除外，因为那是单独喂的）；
- 用高质量 hash（如 xxhash32）/白噪声；蓝噪声可以用但周期要足够大；ReSTIR 要随机化 temporal/spatial reuse（permutation sampling）；
- 采样噪声越少越好（ReSTIR DI/GI 受益）；
- **HDRP 的现有做法需要检查**：半分辨率 RTGI/RTR 里基于 frame index / 合作组共享的固定 pattern/checkerboard 与“独立样本”假设冲突，要么改全分辨率独立随机采样，要么承担 RR 重建质量下降；blue-noise dither texture 是逐像素的通常没问题，但“全屏共享序列”要小心。

### 4.5 透明、粒子、SSS、DoF 与 post 顺序

- **透明/粒子**：两条路——(a) 继续画进 noisy color input（需要 guide 匹配，或对强反射透明做 guide blending；防 ghosting 用 `ColorBeforeTransparency`，Preset E/F）；(b) 渲染到 `TransparencyLayer`（只 upscale 不降噪，适合粒子/不受降噪的透明层，还可配 `TransparencyLayerOpacity`）。
- **SSS**：HDRP 的 screen-space SSS 若在 RR 前做，要给 `ScreenSpaceSubsurfaceScatteringGuide`（否则 SSS 之后 RR 看到的是已经模糊过的信号）。
- **DoF**：必须移到 RR 之后；或者用 `DepthOfFieldGuide`（Preset E/F）。文档特别强调 DoF 绝对不能在 RR 之前裸跑。
- **屏幕空间折射（resampling color）**：文档专门点名这是最难的情况（resampling 破坏样本独立性、motion vector 难算）；处理办法是让 guides 与折射后的颜色匹配、MV 尽量跟随折射背景、无位移模糊可用 DoF guide、极端情况 dropout 或预降噪（简单 TAA 也行但有时域滞后）。HDRP 的折射/SSR-transparent 走这条路要特别注意。
- **Post stack 全部在 RR 输出之后、输出分辨率下运行**；UI/HUD 最后叠加（不要进 color input）。

### 4.6 曝光、HDR 与格式

- `colorBuffersHDR = eTrue` 是**强制**的（RR 只支持 HDR 输入、且输入是低分辨率 render res）；HDRP 在 tonemap 前本来就是线性 HDR，这点契合。
- RR 忽略 sharpness / auto exposure；用 `preExposure`/`exposureScale` 对齐曝光（避免历史亮度不一致）；HDRP 如果是在 post 里统一乘 exposure，要确认 RR 输入使用的曝光与历史一致。
- albedo / specular albedo **不能是 sRGB**；normal 推荐 RGB16F；roughness 单通道；depth 单通道或 depth-stencil。
- 被 tag 的资源 SL 会管理 state；但 evaluate 之后命令列表状态要恢复（常规 interposer 由 SL 恢复，manual hook 要自己按 `restorePipeline` 做，否则会崩或行为异常）。

---

## 5. 混合管线的 RenderGraph 落地顺序（概念）

```text
[render res，按 DLSS Halton 序列 jitter]
1) Prepass / GBuffer（deferred）+ Forward-only / transparents
2) Guide pack：decode HDRP normal buffer(octahedral+roughness) → world normal/roughness
               计算 diffuse albedo / F0 / specular albedo
               导出 specular hit distance（或 spec MV）
3) Light loop（RR 开启时关闭 RTAO/RTGI/RTR/SS shadow 的经典 denoise）：
        noisy color = f(直接光×noisy shadow, AO×间接, RTGI, RTR…)
        （可选：TransparencyLayer / ColorBeforeTransparency）
4) slSetConstants / slDLSSDSetOptions / slSetTagForFrame
5) slEvaluateFeature(kFeatureDLSS_RR, …)   // 输出全分辨率 HDR
6) Post：Exposure / Bloom / Tonemap / Grading / DoF / MotionBlur / …（输出分辨率）
7) UI / HUD
```

---

## 6. 回退、多相机与工程细节

- **Fallback**：`slIsFeatureSupported(kFeatureDLSS_RR, adapterInfo)` 检查失败（旧驱动/旧 OS/不支持 GPU）就走经典 HDRP 路径（逐效果降噪 + TAA/自己的上采样）。运行中切换：`DLSSDOptions::mode = eOff` 关闭 RR 但**不释放资源**；彻底释放用 `slFreeResources`。两套路径的 jitter 序列、分辨率缩放、guide pass 开关、TAA 开关都要互斥切换，并重置 history。
- **多 viewport**：SL 是 per-`ViewportHandle` 的；RR 主要给主游戏相机/场景视图用，反射探针、cubemap、planar reflection 之类次级视角建议走经典路径（或单独 viewport + `slAllocateResources`/`slFreeResources` 管理）；VR 参考 DLSS 指南 3.16。
- **VRAM/状态**：`slDLSSDGetState().estimatedVRAMUsageInBytes`；guide buffer 本身也是额外全分辨率显存（albedo/spec albedo/normal roughness/hit distance 等），不能忽略。
- **Presets**：A–C 已删除；现有 `ePresetD/E/F`（Transformer 模型；F 是最新默认），文档建议一般用 `eDefault`；`ColorBeforeTransparency`/`DoF guide` 支持 E/F，`ResponsivityMask` 仅 F，alpha upscaling 支持 E/F。Preset 按缩放比例设置（`dlaaPreset/qualityPreset/balancedPreset/performancePreset/ultraPerformancePreset`）。
- **调试**：SDK dev 版 `nvngx_dlssd.dll` 带 debug overlay（Ctrl+Alt+F12），可逐个查看 color/MV/depth/jitter 散点/normal/hit distance/roughness/albedo/spec albedo/spec MV；jitter 图里如果旧点是黄色说明相位数量没达到推荐值。开发期用 dev DLL，发布必须换 rel DLL。

<details>
<summary><b>文档里容易踩的坑（速查）</b></summary>

- 天空像素默认值没清：albedo `(0.5,0.5,0.5)`、spec albedo `(0,0,0)`、normal `(0,0,0)`、roughness `0`、hit distance `FP16_MAX/FP32_MAX`；漏清是最常见的 guide 错误。
- albedo/spec albedo 用了 sRGB 格式 → 不支持。
- 用 hit-distance 路径时法线不是 world-space，或对 normal 做了 guide blending → 文档明确不允许。
- 用 hit distance 路径却忘了在 `DLSSDOptions` 里传 `worldToCameraView`/`cameraViewToWorld`（以及 `Constants` 里的 clip 矩阵）。
- 矩阵带 jitter；或 `jitterOffset` 用输出分辨率/范围不在 `[-0.5,0.5]`。
- `mvecScale` 没按 MV 的实际单位设置（像素 vs 归一化）；MV 有 jitter 没置 `motionVectorsJittered`。
- 没在切镜头/瞬移时置 `Constants::reset`；RR 没有动态分辨率（DRS），输入分辨率一变就要 re-init。
- guide buffer 有噪声/dithering；半分辨率 checkerboard / 屏幕空间 dither / 共享采样模板违反“独立样本”假设。
- 把透明层作为 `TransparencyLayer` 时忘了 RGB 是 premultiplied、或没用同一格式的 `ColorBeforeTransparency`（文档说格式不同会被 RR 当成有透明）。
- DoF 在 RR 之前裸跑；RR 之后还有效果误以为是在 render res 下工作。
- manual hooking 模式下 evaluate 后没恢复 command list state。
- 用 `mode=eOff` 关了 RR 却以为资源已释放（要 `slFreeResources`）。

</details>

---

## 7. 结论

把这套接法套回上一轮的讨论：**DLSS-RR 的接入本质上是把混合管线从“每效果降噪、各自合成”改造成“统一 noisy radiance 合成 + 完整 guide AOV + 单一重建 pass”**。Streamline 的文档把最后一公里标准化了：

- 生命周期/能力检查/分辨率查询：`slInit` → `slSetD3DDevice` → `slIsFeatureSupported(kFeatureDLSS_RR)` → `slDLSSDGetOptimalSettings` / `slDLSSDSetOptions`；
- 每帧契约：`slSetConstants`（矩阵/jitter/MV scale/`reset`/depthInverted…）+ `slSetTagForFrame`（noisy color、depth、MV、albedo、spec albedo、normal+roughness、spec MV 或 spec hit distance…）+ `slEvaluateFeature(kFeatureDLSS_RR)`；
- 上游约束：jitter/MV 约定、独立采样哈希、guide 干净且覆盖 deferred+forward+transparent、spec hit distance/反射运动、post 顺序与输出分辨率、`reset` 与 DRS 限制、fallback 路径。

难点几乎都不在 Streamline 调用本身，而在**上游数据契约**：把 HDRP 的 GBuffer/forward/透明/SSS/DoF/曝光/历史失效逐项改造成 RR 能吃的 guide 与常量。这也印证了第一轮的判断：经典路线（共享组件、按效果滤波）容易保持架构独立与回退；神经统一重建路线要求的是整条管线的联合设计。顺带一提，目前公开的 Unity 官方 DLSS 文档主要覆盖 DLSS SR，要在 HDRP 上接 RR，基本需要自己通过 Streamline 做一层 native 插件桥接（并有社区项目在做类似尝试）；如果哪天官方 HDRP 接入，改动面也会是上面 4.x 这一整串，而不是只加一个 pass。

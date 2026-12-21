# 02 · DLSS-RR Integration 最终设计文档

**状态：终稿（2026-12-21 rev4，待 Barrier B0 签收）；尚未修改任何 HDRP/Native/运行时产品代码。** 本文是后续实现与验收的唯一契约定义处；与实测/权威文档冲突时，先记录证据、更新本文，再改代码。不要为了“让 RR 跑起来”而绕过本文的硬门禁。

| 阅读顺序 | 内容归属 |
|---|---|
| **本文** | 总体架构、五条解耦子系统（Native Plugin / HDRP Bypass / 双模式 DLSSPass / Guide 契约 / Runtime+UI）、渲染顺序、状态机、回退与验收 |
| [research.md](research.md) | 需要引用的第三方资源、Streamline 文档/头文件、HDRP 源码行号证据、Unity API、UI 规范与许可 |
| [todolist.md](todolist.md) | 任务拆分（N/C/B/G/R/V 编号）、并行波次、Barrier、文件所有权、测试矩阵、停止条件 |
| [HANDOFF.md](HANDOFF.md) | 当前状态、冻结决策、如何继续、开放风险、证据台账 |

### 0.1 契约索引与单一定义规则

契约先行：每条契约只在本表指定位置定义一次（字段、枚举值、格式、默认值、顺序、owner）；research / todolist / HANDOFF 只引用 ID，不复述数值或规则；若引用处与定义处不一致，以 DESIGN 定义处为准并回改引用处；定义处含糊必须在 B0 前在本文件补全，不得留到实现阶段。

| 契约 ID | 内容 | 唯一定义处 |
|---|---|---|
| C-DEP-01 | 五层依赖方向与不变量 | §3.2 |
| C-ENV-01 | 环境、版本与外部依赖冻结（含 Streamline SDK / NGX App ID） | §2.2 |
| C-ABI-01 | Native C ABI、托管 DTO 布局、事件 ID 与回调签名 | §4.3 |
| C-LIFE-01 | device/queue/cmdlist/viewport 生命周期与线程同步点 | §4.6 |
| C-STATE-01 | Requested/Active/Availability/LastExecutionOutcome、两阶段 preflight、fault latch | §5.1 |
| C-MODE-01 | RR/SR/Classic 三模式逐 pass 行为矩阵（含 RR 禁用清单） | §5.3 |
| C-MOD-01 | HDRP 14.0.12 改造符号点（无 `IUpscaler`，按具体类/函数） | §6.1.1 |
| C-RT-01..C-RT-10 | 输入/输出/必需引导 buffer 的逐字段契约 | §7.2 |
| C-COV-01 | Content profile 完整性认证与 guide coverage report | §6.5 |
| C-ORD-01 | RR active 渲染顺序与 pass 插入点 | §7.5 |
| C-JIT-01 | Jitter/MV 归属、符号、单位与模式互斥 | §8.3 |
| C-FAIL-01 | 失败分类、帧内回退行为、日志与可观测字段 | §9.1.1 |
| C-VAL-01 | 固定验证输入、guide dump 开关、artifact 判定清单与 gate | §10.3 |

---

## 0. 结论摘要

**可以在不把 HDRP 重构成纯 Path Tracer、不做整管线重写的前提下接入 DLSS-RR；但改动面不是“加一个后处理 pass”，而是五个彼此解耦、通过显式契约连接的部分：**

1. **Native Plugin（Streamline/D3D12 桥接）**：HDRP 的 `DLSSPass` 当前只接 NVIDIA Unity 插件（SR-only）。RR 必须走 Streamline 的 `kFeatureDLSS_RR`，需要原生 D3D12 资源、原生命令列表和 `slInit`/`slSetD3DDevice`/`slSetConstants`/`slSetTagForFrame`/`slEvaluateFeature` 生命周期。新增 `Glx.DLSSRR.Native` 薄 C ABI DLL，HDRP 不直接 P/Invoke。
2. **HDRP Bypass（原始噪声聚合）**：RR 开启时跳过 HDRP 各光追效果的时域/空域降噪与半分辨率上采样，保留 `trace -> raw signal -> light loop` 合成路径；强制 RTGI/RTR 相对 RR 输入分辨率全分辨率；关闭 TAA/AA 和动态 DRS 变化；保留经典降噪器作为关闭 RR 时的 fallback。
3. **双模式 `DLSSPass`**：保留现有 SR 实现作为 `DLSSSRViewState`，新增 `DLSSRRViewState`；共用 HDRP 侧的相机/视图生命周期、RenderGraph 接入、注入点、分辨率组切换、reset/preExposure 和清理流程；SR 与 RR 的 feature/context/options/history 严格分开，不允许 RR 后再跑 SR。
4. **Guide Resource Contract（引导资源契约）**：把 HDRP GBuffer/Forward/透明/SSS/反射命中距离等转换为 RR 需要的当前帧、干净、同分辨率、同 jitter/曝光域的 HDR 输入与 guides；天空必须清默认值；缺失或半成品 guide 直接视为失败/回退，不能“先跑起来再说”。
5. **Runtime/UI 与验证**：请求状态、每帧选定路线与执行结果分离；preflight 失败时本帧不选 RR 路线，queue/evaluate 失败时记录失败结果并输出 fallback；用确定性场景与多模式捕获矩阵验证 noisy/classic/RR/参考，不使用“看起来不糊”作为通过标准。

最终调用位置固定为：**所有不透明/透明/SSS/Sky 光照合成完成、ToneMapping 与 Bloom 等后处理之前（`BeforePost`）**；DOF 与后续 Post 全部在 RR 输出分辨率执行；UI/HUD 保持在 RR 之后，不进入 RR 输入。RR 开启时完全覆盖 DLSS-SR，且 **不支持运行中的 Dynamic Resolution Scaling**。

---

## 1. 范围与硬约束

### 1.1 目标（MVP 必须达成）

- 在 Windows 64-bit + Direct3D 12 + NVIDIA RTX 支持环境（Editor PlayMode + Windows Player）中，通过 Streamline `kFeatureDLSS_RR` 完成 DLSS-RR 的降噪 + 超分。
- 不重写 HDRP 的 Deferred/Forward/Lighting/Post 架构；不引入新的 Path Tracer；所有改动按可开关、可回退方式接入。
- 保留现有 HDRP `DLSS-SR` 路径：RR 关闭时行为、画质、注入点、DRS 行为不回归；RR 开启时 SR 不执行。
- 每个 RR 必需资源都在当前帧、统一分辨率、统一 jitter/深度/MV 约定下产出；支持至少以下验证场景：静态、移动相机、移动刚体、带动画/蒙皮物体、透明/粒子存在、SSS 存在（若开启 SSS）、天空/反射、模式切换/回退。
- 请求（Requested）与实际（Active）状态分离并记录日志；不满足支持条件时回退经典路径，不能崩溃或假装 RR active。

### 1.2 非目标（MVP 不做）

- 不把 HDRP 改造成纯 Path Tracer，不支持 Path Tracing 相机同时启用 RR（检测到 Path Tracing 时 RR 不可用/回退）。
- 不迁移现有 DLSS-SR 到 Streamline（第一阶段保留旧 NVIDIA Unity 插件；若后续统一再立迁移任务）。
- 不做 Frame Generation / Reflex / DLSS-G。
- 不做透明物体的完整 `TransparencyLayer` 拆层重渲染（MVP 采用“透明保留在 noisy color + `ColorBeforeTransparency` 快照”）；不承诺所有透明/折射材质在 MVP 完美。
- 不做 DOF Guide（MVP 把 DOF 放到 RR 之后）；不支持 DOF 在 RR 之前裸跑。
- 不做 XR/VR、Android、Vulkan、非 Windows 平台；不把 RR 用于反射探针/Planar Reflection 等次级视角（回退经典路径）。
- 不修改 HDRP 资产、Volume 或 Quality 的磁盘数据来切换 RR；运行时状态由独立 Runtime 服务管理。
- 不做全量特殊材质全覆盖：MVP 覆盖 Deferred Lit/StackLit 及 Forward Opaque 的 Lit/基础材质；Hair/Fabric/Eye/AxF/Decal/自定义 Shader 作为明确的后续覆盖项并记录缺口。MVP 不宣称能对任意场景自动推断材质 coverage；RR-enabled camera 必须绑定经验证的 `DlssRRContentProfile`，缺 profile 或动态 renderer 未注册时走经典路径。
- 不把 Streamline dev DLL（带调试 overlay 的版本）放入发布路径。

### 1.3 Streamline / RR 硬约束（详见 research.md）

- RR 是 DLSS-SR 的扩展：开启后覆盖 SR，使用同一套 DLSS mode/输出分辨率；但 RR 的输入/输出/history 与 SR 完全独立。
- 输入颜色必须是**当前帧带噪 HDR 颜色**，位于输入渲染分辨率；RR 只接受 HDR，`colorBuffersHDR = eTrue` 必须设置。
- 运行中的 DRS 不支持；输入分辨率变化会触发 denoiser 重新初始化并清空历史。
- 必需 guides：noisy HDR color、depth（或 linear depth）、dense primary MV、diffuse albedo、specular albedo、normal + roughness、output，以及 **specular motion vectors 或 specular hit distance + 所需矩阵** 二选一。
- 可选 guides（按场景启用/显式省略）：transparency layer/opacity、color before transparency、SSS guide、DOF guide、alpha 等。
- RR 忽略 DLSS 的 `sharpness` / auto-exposure；预曝光必须和历史亮度域一致。
- Jitter 以 render-res 像素传入 RR；传给 RR 的投影矩阵不带 jitter；MV 归属/是否含 jitter/`mvecScale` 按 C-JIT-01（§8.3）。
- 资源在被 tag 到 `slEvaluateFeature` 完成前不得销毁/复用；`slFreeResources` 前需 flush 挂起的 evaluate command list；evaluate 后需恢复命令列表状态与引擎全局状态。
- Host 不能把已经经典降噪/积累过的颜色当作 fresh noisy input；指南缓冲不得含噪点或与颜色链不一致。

---

## 2. 已核实环境与源码锚点

### 2.1 已核实事实

| 项 | 事实 | 证据 |
|---|---|---|
| Unity | 2022.3.62f1 | `ProjectSettings/ProjectVersion.txt` |
| HDRP/Core | 14.0.12，内嵌包源码可用 | `Packages/com.unity.render-pipelines.high-definition@14.0.12/`、`Packages/com.unity.render-pipelines.core@14.0.12/` |
| 色彩 | Linear（HDRP 要求 Linear） | 项目设置 + `HDRenderPipeline` 启动检查 |
| 现有 DLSS | SR-only，NVIDIA Unity 插件路径：`SetupFeature` 查询 `NVIDIA.GraphicsDeviceFeature.DLSS`，`ViewState` 持有 `NVIDIA.DLSSContext`，`SubmitDlssCommands` 使用 `DLSSTextureTable`（color/depth/MV/bias mask） | `DLSSPass.cs:136,289,337,380,406,415,612,657,687` |
| 现有 DLSS 注入 | `BeforePost` 在 `StopNaNsPass`、`DynamicExposurePass` 之后；SR 还允许 `AfterDepthOfField`/`AfterPost`；`DoDLSSPasses` 切 `AfterDynamicResUpscale` | `HDRenderPipeline.PostProcess.cs:479,522,524,526,552,596-604,708,720` |
| AA 关闭 | `cameraCanRenderDLSS` 时强制 `FrameSettingsField.Antialiasing=false` | `HDRenderPipeline.cs:2517` |
| Jitter | `RequiresCameraJitter` 对 TAA/DLSS/TAAU 为真；Halton 2/3 序列；`taaJitter` 存像素和归一化分量；矩阵加 jitter | `HDCamera.cs:766,773,807,1872-1899` |
| DRS | `SetupDLSSForCameraDataAndDynamicResHandler` 调用 `SetupDRSScaling`；`InternalNVIDIASetupDRSScaling` 设置 min/max 与 `ScaleFn`；`DynamicResolutionHandler` 为每相机更新 | `HDRenderPipeline.cs:1215-1237,2050-2093`、`DLSSPass.cs:612` |
| 时间/亮度 | `DLSSPass.Parameters.preExposure` 来自 `Mathf.Clamp(hdCamera.GpuExposureValue(), 0.35f, 2.0f)`；`DynamicExposurePass` 计算曝光纹理并在 reset 时可能 ApplyExposure | `HDRenderPipeline.PostProcess.cs:726-733,1308-1400` |
| RenderGraph 顺序 | 光照缓冲 -> DeferredLighting -> ForwardOpaque -> SSS -> Sky/Atmosphere/VolumetricClouds -> Transparency -> TransparentUI -> BeforePostProcess -> RenderPostProcess -> FinalPass（UI 合入） | `HDRenderPipeline.RenderGraph.cs:169-230,320` |
| 光追数据结构 | `LightingBuffers` 分别持有 AO/RTR/SSGI/SSGI/Shadow 等，`BindGlobalLightingBuffers` 分别绑定 `_AmbientOcclusionTexture`/`_SsrLightingTexture`/`_IndirectDiffuseTexture`/`_ScreenSpaceShadowsTexture` | `HDRenderPipeline.LightLoop.cs:10-41` |
| RTGI | Performance：`DirGenRTGI -> DeferredLightingRT -> UpscaleRTGI -> DenoiseRTGI`；`fullResolution = settings.fullResolution || !RayTracingHalfResAllowed()`；Quality 也调用 `DenoiseRTGI` | `HDRenderPipeline.RaytracingIndirectDiffuse.cs:277-301,460,479` |
| RTAO | `TraceAO -> DenoiseAO -> ComposeAO`；`DenoiseAO` 仅在 `aoSettings.denoise` 时执行 temporal+diffuse；`ComposeAO` 做 intensity 组合 | `HDRenderPipeline.RaytracingAmbientOcclusion.cs:47,169` |
| RTR | Performance：`DirGenRTR -> DeferredLightingRT -> AdjustWeightRTR -> [DenoiseReflection] -> [UpscaleRTR]`；Quality：`QualityRTR -> [DenoiseReflection]`；transparent 路径跳过 denoise | `HDRenderPipeline.RaytracingReflection.cs:408-445,593-611,614` |
| RT 阴影 | 方向光/点光在 `filterTracedShadow && softShadow` 时调用 `DenoiseDirectional/PunctualScreenSpaceShadow`，再把结果写入 screen-space shadow array | `HDRenderPipeline.ScreenSpaceShadowsDirectional.cs:33,246-253`、`HDRenderPipeline.ScreenSpaceShadowsPunctual.cs:41,283-291` |
| 半分辨率开关 | `RayTracingHalfResAllowed()` 取 DRS 当前 scale 与阈值比较 | `HDRaytracingManager.cs:787` |
| 法线编码 | HDRP NormalBuffer 存 octahedral normal + `perceptualRoughness`；不是 RR 的 linear roughness + world normal RGB16F | `NormalBuffer.hlsl:20-44` |
| GBuffer Lit | Standard 写 `GBuffer0=diffuseColor`、`GBuffer1=normal+perceptualRoughness`、`GBuffer2=fresnel0(编码)+feature/coat`；SSS 变体重排 GBuffer0/2 | `Lit.hlsl:488-555,640-690,780-905` |
| Run 流程 | `RenderRTAO` 在 `RenderAmbientOcclusion`；RTR/SSGI/Shadow 在 `RenderSSR/RenderScreenSpaceIndirectDiffuse/RenderScreenSpaceShadows`；SSS 在 ForwardOpaque 之后、Sky 之前 | `HDRenderPipeline.RenderGraph.cs:169-211` |
| DeferredLightingRT 距离 | 内部创建瞬时 `R32_SFloat distanceBuffer`，Raytracing Shader/Compute 写入 `_RaytracingDistanceBuffer`；RayMarching 初始写 0、命中写 `length(hit - origin)` | `HDRenderPipeline.RaytracingDeferredLightLoop.cs:271,342`、`RayMarching.compute:58,77,133` |
| DLSS 资源辅助 | `ViewResourceHandles` 仅 source/output/depth/motionVectors/biasColorMask；`CreateCameraResources`/`GetCameraResources` 支持 XR 临时 view 拷贝 | `DLSSPass.cs:13-104` |
| Runtime 包现状 | 项目无本地 Streamline 源码/头文件/插件（仅 `Library/ShaderCache` 有 DLSS mask 缓存）；需要引入 SDK/插件并建立桥接 | 仓库检索结果 |

### 2.2 环境与版本冻结（C-ENV-01）

| 项 | 冻结值 / 要求 | 状态与记录位置 |
|---|---|---|
| Unity | `2022.3.62f1` | 冻结；`ProjectSettings/ProjectVersion.txt` |
| HDRP / Core | `14.0.12` 内嵌包 | 冻结 |
| 渲染后端 / 平台 / OS | Windows x64 + Direct3D 12；Editor PlayMode + StandaloneWindows64 Player；不启用 XR/Vulkan/Android；具体 Windows OS build 在 W0.5 记录 | 平台冻结；OS build W0.5 记录 |
| 色彩 | Linear + HDR；noisy color 格式按运行期 `HDRenderPipeline.GetColorBufferFormat()`，具体格式契约见 C-RT-01 | 冻结 |
| Streamline SDK | 文档/头文件研究快照为 `2.14.16`（仅证据）；实际引入的 SDK 版本、头文件、许可、`nvn`/`sl.common`/`sl.dlss_d` 文件路径必须在 W0.5（N0 前）锁定并写入 `validation/B0/Environment.md` | **W0.5 前置阻塞（N0/N1 依赖）；owner 提供 SDK/许可，集成者记录** |
| NGX App ID / 审批状态 | `GlxRRInitDesc.appId` 必须来自外部配置；需记录 App ID 值/审批状态/有效期/可用环境（Editor/Player）；状态字段：`STATE`（approved/pending/rejected/missing）、`DATE`、`OWNER` | **W0.5 前置阻塞（N0 前）；owner 提供 App ID/审批，集成者写入 Environment.md；缺失/未获批时 N0 停止且 RR 按 unavailable 回退经典路径** |
| GPU / 驱动 | RTX GPU 型号、驱动版本、OS build、支持查询结果；硬件/驱动不满足直接走 C-FAIL-01 | W0.5 写入 `validation/B0/Environment.md` |
| 插件目录 | `Assets/Plugins/Glx.DLSSRR/x86_64/` 放运行时 `GlxDLSSRR`/`sl.common`/`sl.dlss_d`/`nvngx_dlssd`（条件手动 hook 路径再放 `sl.interposer`）；dev DLL 仅外部调试 staging | 布局冻结；实际 staging 按许可 |
| 构建工具 | MSVC / Windows SDK 具体版本；C++ 运行时（/MT 或 /MD）与 Unity 进程兼容性 | W0.5 记录版本，N1 记录兼容性/N5 打包 |
| 现有包版本 | uGUI `1.0.0`、TMP `3.0.7`、Test Framework（随 Unity 开发包）；Unity executable/project path | W0.5 写入 Environment.md |
| 工程配置 | `Packages/manifest.json`、ProjectSettings、资产默认不修改（除集成者批准的 asmdef/测试目录） | 冻结 |

---

## 3. 总体架构与依赖规则

### 3.1 五层解耦

```text
┌──────────────────────────────────────────────────────────────────────┐
│ HDRP Runtime（被定制包内）                                          │
│  - HDRenderPipeline.RRGates / Bypass hooks                           │
│  - DLSSPass（facade + SR backend + RR backend）                     │
│  - RR Guide passes / RenderGraph 插入 / PostProcess 注入             │
└───────────────▲──────────────────────────────────────────────────────┘
                │ 只引用 Contracts（DTO + 接口 + 状态注册表）
┌───────────────┴──────────────────────────────────────────────────────┐
│ Glx.DLSSRR.Contracts（无 HDRP/Unity 渲染类型依赖）                  │
│  - RequestedMode / ActiveMode / Availability / Options DTO           │
│  - IDlssRRRuntimeService / IDlssRRBackend / ResourceDescriptor       │
│  - DLSSRRServiceRegistry（Runtime 启动时注册实现）                  │
└───────────────▲───────────────────────────────┬──────────────────────┘
                │                               │ 引用 Contracts
┌───────────────┴─────────────────┐   ┌─────────▼──────────────────────┐
│ Glx.DLSSRR.Runtime               │   │ 可选 Debug UI / GraphicsDebug  │
│  - P/Invoke 到 Native DLL        │   │  - 只读写 IDlssRRRuntimeService│
│  - Requested/Active 状态机       │   │  - 不直接碰 HDRP/Native        │
│  - 能力查询/最优分辨率/错误日志  │   └────────────────────────────────┘
└───────────────▲──────────────────┘
                │ DllImport（C ABI）
┌───────────────┴──────────────────────────────────────────────────────┐
│ Glx.DLSSRR.Native（C++/D3D12/Streamline，薄封装）                   │
│  - slInit/slShutdown、slSetD3DDevice、support/requirements           │
│  - viewport/options/constants/frame token/tag/evaluate               │
│  - Unity IssuePluginEvent 渲染线程入口，状态恢复，资源生命周期校验   │
└──────────────────────────────────────────────────────────────────────┘
```

### 3.2 依赖不变量

- **HDRP 不直接依赖 Native DLL，也不直接引用 `Glx.DLSSRR.Runtime`**；只引用 `Glx.DLSSRR.Contracts`，通过注册的 `IDlssRRRuntimeService` 获取能力/请求配置并提交 RR frame。
- `Glx.DLSSRR.Contracts` 不引用 HDRP/Core/UnityEngine 渲染内部类型；全部使用 POD/纯 DTO/枚举/接口，避免循环依赖并方便 EditMode 单元测试。
- `Glx.DLSSRR.Runtime` 不引用 HDRP；通过 P/Invoke 调用 Native；通过 `DLSSRRServiceRegistry` 提供实现；可被 UI 层引用。
- Native ACL 不暴露 STL/Unity/Streamline 类型；错误返回码 + 固定大小 POD；托管层负责生命周期与日志。
- 所有改动有模式开关：RR 关闭时走原 HDRP/原 SR 路径；任何 layer 不可用都向上返回“不可用/回退原因”，不抛出未捕获异常到渲染线程。
- 线程模型：HDRP/RenderGraph/托管状态只在主线程（游戏线程）读写；Native 渲染事件只在 Unity 渲染线程执行；Native 资源/feature 只由 Native 在渲染线程/受控初始化路径创建释放；不在工作线程直接调用 Streamline。

### 3.3 程序集布局（实现目标）

```text
Assets/Plugins/Glx.DLSSRR/
  Native/                           # C++ 源码与构建脚本（不提交 SDK 源码/NDA DLL）
  Runtime/Contracts/                # Glx.DLSSRR.Contracts.asmdef
  Runtime/                          # Glx.DLSSRR.Runtime.asmdef（含 P/Invoke、服务、CoverageProfile/Registry、可选 UI）
    Content/DlssRRContentProfile.cs  # profile data + camera binding/renderer registration
  Editor/                           # Windows Player build entrypoint（V0，优先复用现有入口）
  Tests/EditMode/                   # Contracts/状态机/分辨率/MV/Jitter 纯逻辑测试
  Tests/PlayMode/                   # 真实相机/模式切换/回退/捕获测试
  x86_64/                           # 运行时插件放置目录（sl.common/sl.dlss_d/GlxDLSSRR 等，按许可管理）
```

HDRP 包内改动按 partial 文件拆开，避免多人冲突：

```text
Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/RenderPass/
  DLSSPass.cs                       # facade + 公共参数/资源 helper（保持 internal 入口）
  DLSSPass.SR.cs                    # 现有 NVIDIA.DLSSContext 路径迁入，行为等价
  DLSSPass.RR.cs                    # RRViewState + Contracts 调用 + RR 资源绑定
  DLSSPass.Resources.cs             # shared camera/view lifecycle、XR copy helper（可选拆分）
Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/
  HDRenderPipeline.RRDispatch.cs    # W0.5 integrator signature stub; C3 final preflight (WP-C)
  HDRenderPipeline.RRGates.cs       # guide/resource preflight helper（WP-C，可并入 RRDispatch）
  HDRenderPipeline.RRGuides.cs      # RenderGraph 中的 guide 生成/捕获入口（新 partial）
  HDRenderPipeline.SubsurfaceScattering.cs # SSS before/after guide capture（WP-G）
  HDRenderPipeline.PostProcess.cs   # 注入点/DOF/分辨率组（仅 C 工作流修改）
Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/Raytracing/
  HDRenderPipeline.RaytracingAmbientOcclusion.cs       # 旁路开关
  HDRenderPipeline.RaytracingIndirectDiffuse.cs        # 旁路开关
  HDRenderPipeline.RaytracingReflection.cs             # RTR 旁路开关
  HDRenderPipeline.RaytracingSubsurfaceScattering.cs    # RTSSS temporal denoiser bypass
  HDRenderPipeline.RaytracingDeferredLightLoop.cs      # 可选 hit distance 输出
Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/Lighting/Shadow/
  HDRenderPipeline.ScreenSpaceShadowsDirectional.cs    # 旁路开关
  HDRenderPipeline.ScreenSpaceShadowsPunctual.cs       # 旁路开关
Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/Camera/
  HDCamera.cs                       # IsDLSSRREnabled/AA/jitter 约定
  HDAdditionalCameraData.cs         # 仅在需要时扩展字段；优先复用 Runtime 服务
Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/
  HDRenderPipeline.cs               # 相机 setup/AA/DRS 互斥
  HDRenderPipeline.RenderGraph.cs   # G owns deferred/forward guide insertion and producer ordering
  HDRenderPipeline.LightLoop.cs     # B6 SSR accumulation audit; changes require integrator approval
  HDRenderPipeline.ScreenSpaceGlobalIllumination.cs # B6 SSGI denoise/upscale bypass audit
Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/RR/
  RRGuideResources.cs               # persistent RTHandle 所有权/尺寸/格式/清理
  RRGuidePack.shader / RRGuideUnpack.compute / RRSpecularHitDistance.compute ...
```

> 注：路径是目标布局；W1 开始前由集成者创建 Contracts/asmdef/骨架，避免子代理竞争同名文件。

---

## 4. 子系统 A：Native Plugin（Streamline/D3D12 桥）

### 4.1 职责边界

Native Plugin 只做五件事：

1. **早期初始化与设备绑定**：`slInit`、`slSetD3DDevice`、Streamline 插件加载、支持性/版本查询。
2. **Viewport / RR feature 生命周期**：按 viewport 维护 `DLSSDOptions`、`slDLSSDSetOptions`、`slDLSSDGetOptimalSettings`、`slDLSSDGetState`、资源分配/释放。
3. **每帧提交**：`slGetNewFrameToken`、`slSetConstants`、`slSetTagForFrame` / local tags、`slEvaluateFeature(kFeatureDLSS_RR, ...)`。
4. **渲染线程适配**：通过 Unity `IssuePluginEventAndData`（或经 S0 验证的更优路径）在正确命令列表上执行；evaluate 后恢复 D3D12/Unity 全局状态。
5. **诊断与安全**：返回错误码/日志/VRAM/支持信息；资源生命周期与线程约束由 Native 断言/拒绝而非静默使用。

Native **不**决定 HDRP 的 pass 顺序、不生成 guide 内容、不修改 HDRP Volume/资产，也不知道 `HDCamera`/`RenderGraph` 类型。

### 4.2 最大的前置风险：初始化时机与命令列表访问（S0/N0 Spike）

Streamline 文档要求 `slInit` 尽可能早，最好在任何 DXGI/D3D12 API 调用之前；设备创建后调用 `slSetD3DDevice`。但 Unity 在脚本启动前已创建 D3D12 device/queue，因此必须先用独立 spike 验证以下候选路径，任何一条通过才进入正式实现：

| 候选 | 说明 | 验证点 |
|---|---|---|
| A. 原生插件加载时机 | 把 `GlxDLSSRR.dll` 作为 Unity native plugin；在 `DllMain`/插件加载期或 Unity 第一个 `RuntimeInitializeOnLoadMethod` 中调用 `slInit` | `slInit` 是否在 Unity 创建设备前完成；是否有重入/加载顺序风险；Editor 与 Player 是否一致 |
| B. 手动 hooking / interposer | 按 Streamline `ProgrammingGuideManualHooking.md` 用 `sl.interposer` 或手动 hook 管理 DXGI/D3D12；确认 Unity 的 `d3d12.dll` 加载路径能否被替换或有更安全的 hook | 是否可加载签名校验通过的正规模块；是否要求部署 `sl.interposer.dll`；是否有兼容性/崩溃风险 |
| C. 延迟初始化兜底 | 若无法在设备前 `slInit`，记录失败原因并让 RR unavailable（不强行调用） | 不崩溃、明确日志、经典路径正常 |

**S0 还要验证命令列表入口**：HDRP/Unity 的 `CommandBuffer` 没有公开托管 `ID3D12GraphicsCommandList`；需要在原生渲染事件回调内从 Unity 原生接口取得当前 command list/queue/device（例如 `IUnityGraphicsD3D12` 提供的 device/queue/command list 接口，具体以本机 Unity 2022.3 头文件为准）。若拿不到可记录的 command list，则评估：

- 使用 Unity 原生渲染事件回调提供的 command list（首选）；
- 或在同一 queue 上提交明确同步的独立 command list（高复杂度、必须证明与 Unity command list 顺序一致）；
- 以上都不可行 → **阻塞 RR 接入**，回到方案评审，不能假装在 Unity 主 command buffer 内执行。

N0 报告作为 B1 的附属证据写到 `validation/B1/N0/Report.md`：Unity 版本、D3D12、GPU/驱动、`slInit` 时机、`slSetD3DDevice`/support-query 返回码、日志、Unity render event 中是否能取得当前 command list 并记录/执行 D3D12 no-op/copy + restore、Editor/Player 差异、崩溃/验证层结果。N0 **不执行** `slEvaluateFeature(kFeatureDLSS_RR)`：真实 RR evaluate 必须等必需 guides 与 viewport resources 完整后在 B2 验证。

### 4.3 C ABI 契约（C-ABI-01）

```c
// 所有顶层结构（InitDesc/AdapterInfo/Support/ViewportDesc/FrameDesc）以 structSize 开头，调用前由调用方填入 sizeof；嵌套结构随外层 structSize 版本化；不使用 STL/虚函数/平台异常。
// 所有排队 API（create/update/allocate/destroy/submit_frame）都返回 outSubmissionId，须与 IssuePluginEventAndData 的 eventId/data 配对；eventId 只使用 GlxRRRenderEventId。
typedef void (GLX_RR_CALL *GlxRRRenderEventFunc)(int eventId, void* data); // 与 Unity IssuePluginEventAndData 回调签名一致
typedef enum GlxRRResult {
  GLX_RR_OK = 0,
  GLX_RR_E_UNAVAILABLE = 1,
  GLX_RR_E_NOT_INITIALIZED = 2,
  GLX_RR_E_UNSUPPORTED = 3,
  GLX_RR_E_INVALID_ARG = 4,
  GLX_RR_E_DEVICE = 5,
  GLX_RR_E_STREAMLINE = 6,
  GLX_RR_E_INTERNAL = 7
} GlxRRResult;

typedef struct GlxRRInitDesc {
  uint32_t structSize;
  const char* pluginDir;       // sl.*.dll 所在目录
  const char* logDir;
  const char* appId;           // NGX 组件所需；来自外部配置
  const char* engineVersion;
  uint32_t logLevel;
  uint32_t flags;
} GlxRRInitDesc;

typedef enum GlxRRRenderEventId {
  GLX_RR_EVENT_VIEWPORT_CREATE = 1,
  GLX_RR_EVENT_VIEWPORT_UPDATE = 2,
  GLX_RR_EVENT_VIEWPORT_ALLOCATE = 3,
  GLX_RR_EVENT_VIEWPORT_RELEASE = 4,
  GLX_RR_EVENT_EVALUATE = 5
} GlxRRRenderEventId;
typedef enum GlxRRBufferSemantic {
  GLX_RR_SEMANTIC_INPUT_COLOR = 1, GLX_RR_SEMANTIC_OUTPUT_COLOR = 2,
  GLX_RR_SEMANTIC_DEPTH = 3, GLX_RR_SEMANTIC_MOTION_VECTORS = 4,
  GLX_RR_SEMANTIC_ALBEDO = 5, GLX_RR_SEMANTIC_SPECULAR_ALBEDO = 6,
  GLX_RR_SEMANTIC_NORMAL_ROUGHNESS = 7, GLX_RR_SEMANTIC_SPECULAR_HIT_DISTANCE = 8,
  GLX_RR_SEMANTIC_COLOR_BEFORE_TRANSPARENCY = 9, GLX_RR_SEMANTIC_SSS = 10,
  GLX_RR_SEMANTIC_FALLBACK_COLOR = 11
} GlxRRBufferSemantic;
typedef enum GlxRRResourceLifetime {
  GLX_RR_LIFETIME_ONLY_VALID_NOW = 0,
  GLX_RR_LIFETIME_VALID_UNTIL_EVALUATE = 1,
  GLX_RR_LIFETIME_VALID_UNTIL_PRESENT = 2
} GlxRRResourceLifetime;
typedef enum GlxRRMode {
  GLX_RR_MODE_OFF = 0, GLX_RR_MODE_QUALITY = 1, GLX_RR_MODE_BALANCED = 2,
  GLX_RR_MODE_PERFORMANCE = 3, GLX_RR_MODE_ULTRA_PERFORMANCE = 4,
  GLX_RR_MODE_DLAA = 5
} GlxRRMode;
typedef enum GlxRRPreset {
  GLX_RR_PRESET_DEFAULT = 0, GLX_RR_PRESET_D = 1,
  GLX_RR_PRESET_E = 2, GLX_RR_PRESET_F = 3
} GlxRRPreset;
typedef enum GlxRRExecutionOutcome {
  GLX_RR_OUTCOME_NOT_SUBMITTED = 0, GLX_RR_OUTCOME_QUEUED = 1,
  GLX_RR_OUTCOME_SUCCESS = 2, GLX_RR_OUTCOME_SPATIAL_FALLBACK = 3,
  GLX_RR_OUTCOME_QUEUE_FAILED = 4
} GlxRRExecutionOutcome;
typedef struct GlxRRAdapterInfo { uint32_t structSize; uint8_t deviceLuid[8]; uint32_t luidSize; } GlxRRAdapterInfo;
typedef struct GlxRRSupport {
  uint32_t structSize;
  int32_t supported;           // 1/0
  int32_t result;              // GlxRRResult / Streamline 映射
  uint32_t maxViewports;
  uint64_t driverVersion;      // 可选
  char reason[256];
} GlxRRSupport;

typedef struct GlxRRViewportDesc {
  uint32_t structSize;
  uint32_t viewportId;
  uint32_t inputWidth, inputHeight;
  uint32_t outputWidth, outputHeight;
  int32_t  dlssMode;           // GlxRRMode 的固定值域
  int32_t  preset;             // GlxRRPreset 的固定值域
  int32_t  normalRoughnessMode;// 0=unpacked, 1=packed
  int32_t  colorBuffersHDR;    // 必须 1
  int32_t  alphaUpscaling;     // MVP 0
  float    worldToCameraView[16]; // row-major，无 jitter
  float    cameraViewToWorld[16];
} GlxRRViewportDesc;

typedef struct GlxRRConstants {
  float cameraViewToClip[16];
  float clipToCameraView[16];
  float prevClipToClip[16];
  float clipToPrevClip[16];
  float cameraViewToClipPrev[16]; // 如 Streamline 版本需要，按头文件核对
  float jitterOffsetX, jitterOffsetY;
  float mvecScaleX, mvecScaleY;
  float cameraPos[3], cameraUp[3], cameraRight[3], cameraForward[3];
  float cameraNear, cameraFar, cameraFOV, aspectRatio;
  int32_t depthInverted;
  int32_t motionVectorsJittered;
  int32_t reset;
} GlxRRConstants;

typedef struct GlxRRResourceDesc {
  uint64_t nativeResource;     // ID3D12Resource*
  uint64_t resourceGeneration; // pointer lifetime generation; increment on recreation
  uint32_t width, height;
  uint32_t dxgiFormat;         // numeric DXGI_FORMAT value
  uint32_t semantic;           // GlxRRBufferSemantic fixed values; Native maps to sl::BufferType
  int32_t  resourceState;      // D3D12_RESOURCE_STATES
  int32_t  lifecycle;          // GlxRRResourceLifetime fixed values
  int32_t  optional;           // 0/1
} GlxRRResourceDesc;

typedef struct GlxRRFrameDesc {
  uint32_t structSize;
  uint32_t viewportId;
  uint32_t frameIndex;         // sole frame index; not duplicated in constants
  float preExposure;
  float exposureScale;
  GlxRRConstants constants;
  const GlxRRResourceDesc* resources;
  uint32_t resourceCount;
  GlxRRResourceDesc fallbackColor; // spatial-upscaled noisy color; not tagged to SL
  GlxRRResourceDesc rrOutput;      // tagged SL output; event overwrites with fallback if evaluate fails
} GlxRRFrameDesc;

GlxRRResult glx_rr_init(const GlxRRInitDesc* desc);
GlxRRResult glx_rr_shutdown(void);
GlxRRResult glx_rr_set_d3d12_device(void* d3d12Device);
GlxRRResult glx_rr_query_support(const GlxRRAdapterInfo* adapter, GlxRRSupport* out);
GlxRRResult glx_rr_create_viewport(const GlxRRViewportDesc* desc, uint32_t* outHandle, int32_t* outSubmissionId);
GlxRRResult glx_rr_allocate_viewport(uint32_t handle, int32_t* outSubmissionId);
GlxRRResult glx_rr_update_viewport(uint32_t handle, const GlxRRViewportDesc* desc, int32_t* outSubmissionId);
GlxRRResult glx_rr_destroy_viewport(uint32_t handle, int32_t* outSubmissionId);
GlxRRResult glx_rr_get_optimal_settings(const GlxRRViewportDesc* desc, uint32_t* outW, uint32_t* outH);
GlxRRResult glx_rr_get_state(uint32_t handle, uint64_t* outEstimatedVramBytes);
GlxRRResult glx_rr_submit_frame(const GlxRRFrameDesc* frame, int32_t* outSubmissionId);
GlxRRResult glx_rr_get_submission_result(int32_t submissionId, GlxRRExecutionOutcome* outOutcome, int32_t* outFailureCode);
GlxRRResult glx_rr_get_last_error(char* buffer, uint32_t bufferSize);
GlxRRRenderEventFunc glx_rr_get_render_event_func(void);
```

**托管 interop 布局（C-ABI-01）**：Runtime 只 P/Invoke `NativeRRInitDesc`、`NativeRRAdapterInfo`、`NativeRRSupport`、`NativeRRViewportDesc`、`NativeRRConstants`、`NativeRRResourceDesc`、`NativeRRFrameDesc`；均使用 `StructLayout.Sequential`，字段顺序/宽度与本节同名 C 结构逐字段一致。`uint32_t/int32_t/uint64_t/float` 对应 `uint/ int/ ulong/ float`；UTF-8 字符串只在 `glx_rr_init` 调用期间固定，Native 不保存托管地址。`NativeRRRenderEventFunc` 为 `delegate void NativeRRRenderEventFunc(int eventId, IntPtr data)`，调用约定固定为 `GLX_RR_CALL`；`data` 由 Native 解释为正值 `int32_t submissionId`，ID 在 Native ring 中全局唯一、不得复用到旧 ticket 完成之前。`GlxRRRenderEventId` 是唯一 eventId 值域；每个排队 API 都返回 `outSubmissionId`，托管 `DlssRRRenderEventTicket.submissionId` 同为 `int`，`IssuePluginEventAndData` 的 data 与 ticket 使用同一 ID。`GlxRRFrameDesc.frameIndex` 是唯一 frame index；资源 generation 由 `GlxRRResourceDesc.resourceGeneration` 携带。实际运行时 DTO 可有业务字段，但必须显式转换到上述 interop structs，不依赖自动布局猜测。

```csharp
// C# interop structs (field order must match C exactly; compile-time SizeOf assertions required)
[StructLayout(LayoutKind.Sequential, Pack = 8)] internal unsafe struct NativeRRInitDesc
{ public uint structSize; public IntPtr pluginDir, logDir, appId, engineVersion; public uint logLevel, flags; }
[StructLayout(LayoutKind.Sequential, Pack = 8)] internal unsafe struct NativeRRAdapterInfo
{ public uint structSize; public fixed byte deviceLuid[8]; public uint luidSize; }
[StructLayout(LayoutKind.Sequential, Pack = 8)] internal unsafe struct NativeRRSupport
{ public uint structSize; public int supported, result; public uint maxViewports; public ulong driverVersion; public fixed byte reason[256]; }
[StructLayout(LayoutKind.Sequential, Pack = 8)] internal unsafe struct NativeRRViewportDesc
{ public uint structSize, viewportId, inputWidth, inputHeight, outputWidth, outputHeight;
  public int dlssMode, preset, normalRoughnessMode, colorBuffersHDR, alphaUpscaling;
  public fixed float worldToCameraView[16]; public fixed float cameraViewToWorld[16]; }
[StructLayout(LayoutKind.Sequential, Pack = 8)] internal unsafe struct NativeRRConstants
{ public fixed float cameraViewToClip[16];
  public fixed float clipToCameraView[16];
  public fixed float prevClipToClip[16];
  public fixed float clipToPrevClip[16];
  public fixed float cameraViewToClipPrev[16];
  public float jitterOffsetX, jitterOffsetY, mvecScaleX, mvecScaleY;
  public fixed float cameraPos[3];
  public fixed float cameraUp[3];
  public fixed float cameraRight[3];
  public fixed float cameraForward[3];
  public float cameraNear, cameraFar, cameraFOV, aspectRatio;
  public int depthInverted, motionVectorsJittered, reset; }
[StructLayout(LayoutKind.Sequential, Pack = 8)] internal struct NativeRRResourceDesc
{ public ulong nativeResource, resourceGeneration; public uint width, height, dxgiFormat, semantic;
  public int resourceState, lifecycle, optional; }
[StructLayout(LayoutKind.Sequential, Pack = 8)] internal unsafe struct NativeRRFrameDesc
{ public uint structSize, viewportId, frameIndex; public float preExposure, exposureScale;
  public NativeRRConstants constants; public NativeRRResourceDesc* resources; public uint resourceCount;
  public NativeRRResourceDesc fallbackColor, rrOutput; }
```

资源生命周期实现策略：**MVP 不接受任意 RenderGraph 瞬时纹理直接长期 tag**。HDRP 侧把 RR 需要的输入/guides/output 放入 `RRGuideResources` 管理的 persistent `RTHandle`（或导入同一持久纹理），在 frame 内由 Unity 正常写/拷贝完成后，再以 native pointer + 当前 state tag。`slAllocateResources`/`slFreeResources` 必须在有效 Unity render event/command list 上执行；逻辑 `create_viewport` 只排队，不假设有可用 command list。Native 在 evaluate 完成及资源生命周期结束前不得释放/复用这些资源。Streamline `ResourceLifecycle` 初始按实际复用窗口选择，优先从 `eValidUntilPresent` 试起；只有证明资源在 evaluate 结束后即可复用/销毁且不会触发多余 copy 时，才改为 `eValidUntilEvaluate`/`eOnlyValidNow`。

**ABI/指针生命周期冻结（C-ABI-01）**：`GlxRRResourceDesc.nativeResource` 是 Unity 主线程确认 persistent `RTHandle` 已分配后取得的 `ID3D12Resource*`，按 resource generation 缓存；resize/device reset/重建后旧指针立即失效。提交时 Runtime 把 `GlxRRFrameDesc` 及资源描述复制进 Native 自有 submission ring（连同提交的 generation/state 快照），render event 只读 Native 自有内存；dequeue 后不得再访问托管内存或旧 `RTHandle` 指针。Native 必须校验 `structSize`、必填 viewportId/frameIndex、资源 width/height/format/state 与 C-RT 契约一致；不一致返回 `GLX_RR_E_INVALID_ARG` 并写 last error，不得静默替换格式。

### 4.4 每帧提交顺序（Native 内部）

对每个 active viewport：

1. `slGetNewFrameToken`（同一 `frameIndex` 的 constants/tags/evaluate 复用同一 token；多帧 in flight 用 ring/table 维护）。
2. `slSetConstants(constants, token, viewport)`：尽量早；矩阵 row-major、无 jitter；`jitterOffset` 为 render-res 像素；`depthInverted = true`（HDRP reversed-Z）；`motionVectorsJittered`/`mvecScale` 按 C-JIT-01（§8.3）；`reset` 来自 HDRP RR reset coordinator。
3. `slDLSSDSetOptions(viewport, options)`：RR 扩展 DLSS options；`mode`、output 尺寸、`preExposure`/`exposureScale`、`colorBuffersHDR=eTrue`、`normalRoughnessMode=ePacked`；使用 hit-distance 路径时 `worldToCameraView`/`cameraViewToWorld`；preset 配置与文档一致（见 §8）。
4. `slSetTagForFrame(token, viewport, tags, count, cmdList)`（或 local tags）。
5. `slEvaluateFeature(kFeatureDLSS_RR, token, inputs={&viewport}, 1, cmdList)`。
6. 恢复 command list 状态；重新绑定 Unity 需要的 PSO/root signature/descriptor heap/viewport/scissor；清理临时状态。
7. 失败时：记录 `sl::Result` + 上下文（viewport/分辨率/资源缺失/资源格式不支持）；恢复 Streamline/Unity 状态后，用同一 render event 把未 tag 的 `fallbackColor` 完整复制到 tagged `rrOutput`，并确保后续 RenderGraph consumer 仍读取 `rrOutput`。若 `TryQueueFrame` 在 render event 尚未入队时就失败，HDRP 的 RR render pass 直接把 fallbackColor copy 到 rrOutput（不能切回已在本帧 graph 中跳过的经典降噪结果）。两条 copy 路径的 state/order 都需在 N0/N3 通过 D3D12 validation；任一路径未验证前不允许 final preflight 通过。下一帧关闭 RR active、走经典路径并 reset，不重复提交坏帧。

### 4.5 托管侧与 Native 的关联

- `Glx.DLSSRR.Runtime` 持有 `GlxRRInitDesc`、Adapter/Support 缓存、viewport handle 映射（由 HDRP 传入的 `viewportId` 映射到 native handle）、日志回调。
- `Glx.DLSSRR.Runtime` 通过 `DllImport("GlxDLSSRR")` 调用 C ABI；在 `DllNotFoundException`/`EntryPointNotFoundException`/`BadImageFormatException` 时捕获并标记 `ActiveMode=Off, Availability=Unsupported/Faulted`，不得影响 HDRP 启动。
- Native 返回的 `GlxRRRenderEventFunc` 通过签名固定的 `NativeRRRenderEventFunc` delegate 注册；`CommandBuffer.IssuePluginEventAndData` 传 `GlxRRRenderEventId` 与正值 `int32_t submissionId`，不传托管内存指针。`glx_rr_submit_frame` 先复制 frame/资源描述到 Native ring 并返回该 ID，HDRP 再排入对应 Evaluate event；Native 只从 ring 取该 ID 的 frame，event 结束后释放 slot。
- 如果 S0 证明必须在 RenderGraph 外/更早阶段设置 constants，则增加早帧事件 `SetConstants`；但**同一 frame token 必须保持一致**，且 evaluate event 必须在所有 producer pass 之后。

### 4.6 多相机/多 viewport 策略

- MVP 只支持**主游戏相机**（CameraType.Game + 支持 RR 的相机）；相机级 key 使用 `camera.GetInstanceID()`，XR view 暂不支持。
- 反射探针、cubemap、planar reflection、Preview、SceneView 默认回退经典路径；SceneView 可后续单独验证。
- 每个 active 相机对应一个 Native viewport handle；相机禁用/销毁/过期沿用 `DLSSPass` 的 `WeakReference<Camera>` + frame expiration 清理策略，但 Native 释放前必须确保 command list flush。
- 多相机同时 active 时限制一个主相机；其他相机记录日志并走经典路径（MVP 明确策略，避免混淆资源和 frame token）。

**生命周期与同步点（C-LIFE-01）**：

| 阶段 | 触发与线程 | Native 动作 | 同步/失败约束 |
|---|---|---|---|
| init / device | N0 验证的早期时机；Unity 主线程设置 `IUnityGraphicsD3D12` 提供 device/queue（具体接口版本 N0 记录） | `slInit`（`pluginDir`/`appId`/log）、`slSetD3DDevice`、support/requirements 查询 | 早于任何 RR viewport；失败/缺 NGX App ID → 不进入 RR，`Availability=Unsupported/Faulted` |
| viewport create/allocate | Early gate 只保留逻辑 handle/候选尺寸（不 allocate）；final preflight 通过后由 C5/服务排队 CREATE/ALLOCATE，Unity render event 执行 | 逻辑 handle → `slDLSSDSetOptions` → `slAllocateResources`（有效 command list） | 不在任意线程直接调用 Streamline；viewportId 用 `camera.GetInstanceID()` 映射；preflight 失败或 unavailable 不 allocate；失败帧不重复 allocate/free |
| frame submit/evaluate | HDRP `BeforePost` RenderGraph pass 的 render func 内 `IssuePluginEventAndData(callback, eventId, submissionId)`；仅在 command list 执行期消费 | `slGetNewFrameToken` → `slSetConstants` → `slDLSSDSetOptions` → `slSetTagForFrame` → `slEvaluateFeature(kFeatureDLSS_RR)` → restore state | 主线程只 enqueue/poll；submission ring 有界（多帧 in flight 不得错配 token/viewport）；evaluate 失败由 Native copy fallback → C-FAIL-01 |
| 复用/重建 | 同一 viewport/input/output/mode/preset/guide 规格不变则复用；resolution/mode/preset/guide/device/profile revision 变化触发重建 | 释放旧 feature/资源（先 drain/flush 挂起 evaluate）→ 新建 → `reset=true` | 历史/资源不跨 revision 混用；重建期间该画面按 preflight 失败或 off 处理 |
| destroy / shutdown | 相机销毁、管线重建、进程退出；Unity 主线程发命令，render event 执行；`slShutdown` 挂在 Unity D3D12 device/queue 销毁之前（N0 记录具体钩子，如 `Application.quitting`/Editor domain unload） | flush → `slFreeResources` → 销毁 viewport 逻辑句柄；最后 `slShutdown` | flush 定义为：向 Unity D3D12 command queue 提交当前 command list 并等待该队列 fence 完成（或 N0 验证的等价同步），不得仅记录事件；顺序不可反；释放前不得使 Unity RTHandle/native pointer 悬空；日志记录 flush/free 结果 |

C-LIFE-01 的 submission ring 只接受 `int32_t submissionId`（由 Native 分配、全局单调），event 的 `eventId` 必须落在 `GlxRRRenderEventId`；`glx_rr_get_submission_result` 只能查询已完成 render event 的结果，未完成返回 `GLX_RR_E_DEVICE`/pending 语义并在下一帧重试。

---

## 5. 子系统 B：HDRP Bypass 与管线改动

### 5.1 模式门控与状态（C-STATE-01）

引入统一相机级状态（枚举名/语义在 C0 冻结，所有文档与代码使用同一模型）：

```text
RequestedMode:   Off | SuperResolution | RayReconstruction
ActiveMode:      Off | SuperResolution | RayReconstruction
Availability:    Ready | Initializing | WaitingForResources | Unsupported | Faulted
FailureReason:   optional diagnostic string/code; RequestedMode 不因失败而被改写
```

`ActiveMode` 表示 Resize 后 final preflight 为本帧选定的渲染路线；`ActiveMode=RayReconstruction` 不表示 frame event 已排队，也不表示 GPU evaluate 成功。`LastExecutionOutcome` 单独记录 `NotSubmitted/Queued/Success/SpatialFallback/QueueFailed` 与 frame/submission id。preflight 失败时本帧 `ActiveMode=Off`；`TryQueueFrame` 未入队时 outcome=`QueueFailed`，RenderGraph RR pass 执行已预排的 fallback copy；event 已入队但 evaluate 失败时 outcome=`SpatialFallback`，Native 恢复状态后 copy fallback。两种提交失败均锁存 camera/viewport fault，设 `Availability=Faulted`，下一帧 ActiveMode=Off 并恢复经典路径；只有显式 retry 或 backend/device/profile/requested mode-quality-preset-resolution revision 变化并重新验证后才解除锁存。`Availability` 描述能力/资格/错误，不代表用户是否请求；用户请求 Off 时可为 Ready 且 `ActiveMode=Off`。Runtime service 是 snapshot 的单一写者：HDRP 通过 `ReportCameraState` 报告 route/preflight outcome，Runtime 通过结果轮询更新 backend fault 与 latch；HDRP 报告不得清除未 retry 的 fault latch。

RR eligibility 分两阶段计算，避免在实际输入尺寸和 guide coverage 尚未确定时提前旁路：

1. **Early gate / 尺寸 pin**：在 `SetupDLSSForCameraDataAndDynamicResHandler` 前后，由 WP-B 按 RequestedMode、相机类型/Path Tracing/XR、Runtime support 与 `slDLSSDGetOptimalSettings` 决定是否可尝试 RR，并设置 per-camera 固定尺寸。该阶段只写 `RRRequestedCandidate/eligibility/target`，不把 `ActiveMode` 设为 RR；candidate 供相机 jitter、AA 与 `UpsampleSyncPoint=BeforePost` 的早期配置使用。
2. **Resize 后 final preflight**：在 `HDRenderPipeline.cs` 的 `Resize(hdCamera)` 紧接点、`BeginPostProcessFrame` 和任何 RenderGraph pass 构建/执行之前，由 WP-B 提供 callsite，并从当前 `ExecuteRenderRequest` 调用链显式传入已有的 `CullingResults`；WP-C 实现 final-preflight 方法。WP-G 的 coverage builder 按 C-COV-01 生成 `RRGuideCoverageReport`（fail-closed 与 `CullingResults` 边界以 C-COV-01 为准；本阶段不得读取 producer-written GPU masks）。Preflight 同时检查 `actualWidth/Height == optimalRenderWidth/Height`、Native/device/viewport、资源与本帧 exposure contract。仅通过后写本帧 `ActiveMode=RayReconstruction`，表示选定 RR route，不代表 event 已入队或 GPU evaluate 成功；失败则本帧 `ActiveMode=Off` 且不 bypass，经典 denoiser 后由 C5 的 `BeforePostSpatialFallbackPass` 把当前颜色从固定输入尺寸空间放大到输出尺寸，再切换 resolution group。该 pass 是本项目显式实现，不依赖 HDRP 只在 `AfterPost` 调用的现有 spatial upsampler。final-preflight 失败必须通过 `ReportCameraState` 记录本帧 `ActiveMode=Off` 与 `Availability`/reason；下一帧 early gate 在显式 retry 或 device/profile/requested mode-quality-preset-resolution/资源就绪状态变化并重新验证前不得再次 pin RR candidate，避免逐帧在 candidate pin 与回退间振荡。MVP 不承诺对任意未登记场景自动推断完整材质 coverage。
3. `IDlssRRRuntimeService` 是 HDRP 唯一服务入口；它内部持有 `IDlssRRBackend` 并封装 support/optimal-settings/coverage-profile/viewport command/frame queue/result polling 操作。HDRP 负责相机级 eligibility/final preflight 与 ActiveMode 决策，Runtime 保存 requested/capability/backend 状态并接收 HDRP 的相机状态报告，不维护第二套 ActiveMode 决策。
4. 若 PostProcess 未启用，RR preflight 失败并走经典路径；当前 RR input capture 契约依赖 PostProcess 边界的 StopNaNs/DynamicExposure 顺序，未定义独立 NaN/exposure 处理前不得 bypass。C5 的 `BeforePostSpatialFallbackPass` 必须同时接入 `RenderPostProcess` 的正常分支与 PostProcess/AA 均关闭的分支，后者只做 spatial upscale，不依赖 StopNaNs/DynamicExposure；否则 candidate pin 的低分辨率画面会漏掉输出分辨率恢复。
5. HDRP 内显示/日志始终区分 requested/active/availability/last execution outcome/reason；RequestedMode 不因回退而清掉。
6. 若 render-event enqueue 在 final preflight 后失败（此时本帧上游已经按 RR bypass），`RREvaluatePass` 在 render func 中把独立 `fallbackColor`（raw-color spatial upscale）copy 到 `rrOutput`，后续 RenderGraph consumer 仍读 `rrOutput`。若 event 已执行但 evaluate 失败，Native 恢复 Unity command-list state 后把 fallback 完整复制到 `rrOutput`，覆盖任何部分 evaluate 写入。两条 copy 的 state/order 必须在 N0/N3 以 D3D12 validation 证实；任一路径未验证，final preflight 不得通过。本帧 queue 未入队时 outcome 记为 `QueueFailed`，event 已入队但 evaluate 失败时记为 `SpatialFallback`；两者都输出完整、带噪且已空间放大的颜色，下一帧 `ActiveMode=Off`、恢复经典降噪并 reset 经典/RR history，同时锁存 fault，直到显式 retry 或相关 revision 变化后重新验证。不得把未初始化 output 或被 bypass 的经典 denoise output 当作 fallback。

`HDCamera` 需要提供清晰查询（实现可合并为一个枚举 + helper）：

- `IsDLSSEnabled()`：保持现有 SR 语义，仅 SR active 时 true（不应在 RR active 时误触发 SR 路径）。
- `IsDLSSRREnabled()`：仅 RR active 时 true。
- `IsAnyDLSSEnabled()`：SR/RR 任一 active。
- `RequiresCameraJitter()`：TAA/DLSS(SR)/DLSS-RR/TAAU 为 true；在 final preflight 前由 RR candidate 保证 jitter，候选失败帧也保留投影 jitter 但不用 TAA history。
- `IsTAAUEnabled()`：RR candidate pin 期间与 SR/RR active 时不允许 TAAU 抢上采样；candidate final-preflight 失败帧由 C5 的 `BeforePostSpatialFallbackPass` 执行非时域 spatial upscale；该 pass 在固定输入尺寸的经典 denoise 之后、输出分辨率 post 之前运行，并切换到 `AfterDynamicResUpscale` resolution group。
- `m_DLSSPassEnabled` / PostProcess 判断：按 active mode 分支；RR active 即使 NVIDIA SR 插件不可用也必须创建并进入 DLSSPass RR facade。C5 覆盖 asset `DLSSInjectionPoint` 检查强制 RR 只走 `BeforePost`；跳过 SR 专用 `DoDLSSColorMaskPass`，并阻止 `AfterPost`/`FinalPass` 的 SR 上采样判断抢路径。DOF 的 `stabilizeCoC` 不得因 RR 位于 BeforePost 就沿用 SR 的 upsampled-depth 假设；WP-C 必须验证 RR 后 DOF 使用的 depth 分辨率/对齐，再决定该分支是否适用。

### 5.2 渲染分辨率、固定缩放与 AA

- **AA/TAA**：RR early candidate pin 后，直到 final preflight 结论前强制关闭 HDRP TAA/SMAA/FXAA 等抗锯齿与 TAAU（`FrameSettingsField.Antialiasing` 关闭，`m_AntialiasingFS=false` 对应路径）；RR final preflight 失败时由 C5 的 `BeforePostSpatialFallbackPass` 在经典 denoise 后把固定输入尺寸颜色非时域放大到输出尺寸，下一帧恢复原 AA 设置；不要在候选帧运行 TAA history。
- **固定输入分辨率**：Streamline 禁止 RR active 期间改变输入尺寸，但 HDRP 仍需按 `slDLSSDGetOptimalSettings` 的尺寸渲染。可以复用 `DynamicResolutionHandler` 作为**固定比例渲染尺寸 plumbing**，不允许启用随帧变化的 scaler：
  - RR active 相机使用 per-camera `drsSettings` 副本，设定 `enabled=true`、`forceResolution=true`、固定 `forcedPercentage`，并用软件固定 scale（或经 N0/B1 验证的等价机制）；强制 `cameraRequestedDynamicRes=true` 仅为让 HDRP 使用该固定输入尺寸，不读取/调用 SR 的 `InternalNVIDIASetupDRSScaling` / `ScaleFn`。
  - 不要求用户预先开启 Quality/Camera DRS；不得修改 asset 上的全局设置。`allowDynamicResolution`/资产 `dynamicResolutionSettings.enabled` 不是预设前置条件；RR 自己在相机级覆盖为固定比例。若 HDRP 14.0.12 的 per-camera handler 无法在不改 asset 的情况下可靠 pin 到目标尺寸，则该相机 RR unavailable，保留经典路径。
  - `upsamplerSchedule = BeforePost`；抑制 HDRP DRS 自身的 upscale（类似 `runUpscalerFilterOnFullResolution`），只由 RR 输出放大；每帧校验 `hdCamera.actualWidth/Height == optimalRenderWidth/Height`，若不一致立即停止 bypass/关闭 RR 并 reset。
  - 输出尺寸/模式/预设/相机变化时重建 Native viewport + `reset=true` + HDRP 历史复位；输入尺寸 active 期间不变。
- **Jitter**：按 C-JIT-01（§8.3）——唯一生成者为 `HDCamera.GetJitteredProjectionMatrix`（Halton `(taaFrameIndex & 1023)+1` 序列 2/3，`taaJitter.xy` 为 render-res 像素偏移）；RR `jitterOffset`、`mvecScale`、`motionVectorsJittered` 已在该表冻结固定值，B2 只做 overlay/pan 验证，不引入实现内翻转；不得照抄 SR 的 `-taaJitter.x/y` 与 `invertYAxis=1`。
- **矩阵**：传入 RR 的 constants/options 矩阵为 row-major，**不含投影 jitter**；MV 的来源/单位/是否含 jitter 及 `mvecScale`/`motionVectorsJittered` 按 C-JIT-01 与 C-RT-04 冻结（由 jittered 投影计算）。
- **后处理分辨率/调度**：WP-B 在 `HDCamera.UpsampleSyncPoint()` 按 RR early candidate 返回 `BeforePost`（不能等 final ActiveMode，因为该函数在 Resize 前参与相机/history setup），并确保 `DynamicResolutionHandler.upsamplerSchedule` 在 history allocation 前已设好；WP-C RR pass 执行后调用 `SetCurrentResolutionGroup(..., ResolutionGroup.AfterDynamicResUpscale)`。所有后续 post 使用输出分辨率视图/xy mapping；`FinalPass` 的 UI/HUD 在 RR 之后合成。`RayTracingHalfResAllowed()` 无相机参数，不在该方法内暗含 RR gate；B3/B4 每个相关调用点显式以当前相机 `|| rrActive` 强制全分辨率。

### 5.3 三模式逐 pass 矩阵与 RR 禁用清单（C-MODE-01）

本表是 RR / SR / Classic(Off) 三模式逐 pass 开关的唯一权威；“RR active”列中标记“跳过/禁用/不执行”的项即 RR 路径禁用清单。所有 bypass 条件使用统一的 camera/active gate（`IsRRRenderingActive(HDCamera)` 或 `hdCamera.IsDLSSRREnabled()`），不修改用户 Volume 的 `denoise` 字段。`NoisyCaptureOverride` 是验证模式，不属于产品三模式，其行为见 C-VAL-01。

| 效果 / 切点 | RR active | SR active | Classic / Off | owner / 备注 |
|---|---|---|---|---|
| RTGI Performance（`RaytracingIndirectDiffuse.cs:277-301,460,479`） | 强制 `fullResolution=true`；跳过 `UpscaleRTGI`、`DenoiseRTGI`，返回 `DirGenRTGI`/`DeferredLightingRT` 的 raw `lightingBuffer` | 原样（经典 RTGI 降噪/上采样） | 原样 | B3；`UpscaleRTGI` 即使 fullres 也做滤波，不能只跳 `DenoiseRTGI` |
| RTGI Quality（同文件 `:460`） | 跳过 `DenoiseRTGI`，raw 进入 light loop | 原样 | 原样 | B3 |
| RTAO（`RaytracingAmbientOcclusion.cs:47,169`） | 保留 `TraceAO`/`ComposeAO`，跳过 `DenoiseAO`；不更新 HDRP AO history | 原样 | 原样 | B2 |
| RTR Performance（`RaytracingReflection.cs:408-445,614`） | 强制 `fullResolution=true`；跳过 `DenoiseReflection`、`UpscaleRTR`；保留 `AdjustWeightRTR`；`transparent=false` 输出 spec hit distance | 原样 | 原样 | B4/G4；`transparent=true` 按透明策略回退/不提供 guide |
| RTR Quality（同文件 `:593-611`） | 跳过 `DenoiseReflection`；无 hit-distance producer 时该相机 `ActiveMode=Off`，回退 Classic Quality RTR（不自动降 Performance、不用假 guide） | 原样 | 原样 | B4；Quality hit distance 留 Phase 2 |
| RT Shadows Directional/Punctual（`ScreenSpaceShadowsDirectional.cs:33,246-253`、`Punctual.cs:41,283-291`） | denoise 条件加 `!rrActive`，跳过 `DenoiseDirectional/PunctualScreenSpaceShadow`；保留 raw shadow+velocity+distance 并执行 `WriteScreenSpaceShadow` | 原样 | 原样 | B5 |
| RTSSS（`RaytracingSubsurfaceScattering.cs:203-219,301-316`） | 保留 `TraceRTSSS`/`CombineRTSSS`，跳过 `DenoiseRTSSS`；SSS guide 按 C-RT-10 | 原样 | 原样 | B8/G6 |
| SSGI（`ScreenSpaceGlobalIllumination.cs:392-465`） | 强制 fullres；跳过 `DenoiseSSGI`、`UpscaleSSGI` | 原样 | 原样 | B6 |
| SSR 非 RT accumulation（`LightLoop.cs:1181-1385`） | 默认保留现有实现；B6 审计拖影/冲突；若验证失败则禁用并记录 | 原样 | 原样 | B6；透明 SSR/折射按 C-RT-09 审计 |
| GTAO / Contact Shadows | 保留现有屏幕空间实现（不属于 RT raw 链） | 原样 | 原样 | B6 |
| HDRP TAA / SMAA / FXAA / TAAU（`HDRenderPipeline.cs:2517`；`HDCamera.cs:771,807`） | candidate/active 全部关闭 TAA/SMAA/FXAA/TAAU history/resolve；不跑 TAA history | 原样（现有 SR 门控） | 按用户设置原样 | B1/C5 |
| DLSS-SR backend/mask/upsample（`DLSSPass.cs` SR 路径、`PostProcess.cs:708,720,716`、`DoDLSSColorMaskPass`、AfterPost/FinalPass SR upsample） | 不执行 SR backend、bias mask、AfterPost/FinalPass SR upsample；RR 固定只走 `BeforePost` | 现有 NVIDIA 插件路径、asset `DLSSInjectionPoint` 与行为不变 | 无 DLSS | C5；`m_DLSSPassEnabled` 纳入 RR route |
| 动态 DRS（`DLSSPass.cs:612` `InternalNVIDIASetupDRSScaling`/`ScaleFn`、每相机 DRS 更新） | 禁用动态变化；只用 per-camera pinned 固定输入尺寸；`UpsampleSyncPoint`/`upsamplerSchedule=BeforePost`；不修改 asset 全局设置 | 原样（现有 DRS/SR scaling） | 原样 | B1/R1 |
| 注入点 / DOF（`PostProcess.cs:550`、`stabilizeCoC`） | 忽略 asset `DLSSInjectionPoint`；DOF 在 RR 之后，不传 DOF guide；`stabilizeCoC` 仅 C5 验证后适用 | 现有 asset injection（BeforePost/AfterDOF/AfterPost）与 DOF 不变 | 原样 | C5 |
| 运动模糊 / Bloom / Tonemap / ColorGrading（`PostProcess.cs:561` 及之后） | 保持在 RR 之后、输出分辨率执行；RR 前不得运行或移到前面 | 原样 | 原样 | C5 |
| Transparent UI / uiBuffer（`RenderTransparentUI`、FinalPass） | 在 RR 之后由 FinalPass 合成，不进入 noisy color | 原样 | 原样 | C5/G5 |
| Path Tracing / XR / 次级视角 | RR unavailable，回退原路径/经典路径 | 原样 | 原样 | early gate |

实现约束：

- 所有 bypass/guide/hit-distance 都读同一个 `IsRRRenderingActive`/`IsDLSSRREnabled` 查询；`HDRaytracingManager.RayTracingHalfResAllowed()` 无相机参数，不在该方法内暗含 RR gate，B3/B4 在每个相关调用点显式以当前相机 `|| rrActive` 强制全分辨率。
- 旁路改动只在 `RR active` 分支生效；RR inactive 时保留所有原始参数/行为，并用 SR/Classic 回归测试锁定。
- 切点符号与源码行号见 C-MOD-01（§6.1.1）；本表不再拆出第二张 RR-only 禁用表。

#### 5.3.1 切点索引（引用）

逐符号切点与 owner 见 C-MOD-01；逐 pass 行为开关见 §5.3 的 C-MODE-01，不在本节重复定义。

### 5.4 采样/噪声审查（必须做）

- RR 假设空间/时间独立样本：不得使用 checkerboard / 屏幕空间 dither / 全屏共享采样模板（初始 pixel jitter 除外）。HDRP 的 `DitheredTextureSet8SPP`/蓝噪声/帧索引 pattern 需要审查：确认在 full-res 下不被当作共享模板或半分辨率交错；必要时在 RR active 时切换采样模式或增大样本预算。
- 半分辨率 RTGI/RTR 在 RR active 时关闭；避免把半分辨率 noisy 结果先经过 `UpscaleRTGI`/`UpscaleRTR` 的双边滤波再送 RR。
- 保持 HDRP sampling 的 jitter 与 RR 的 pixel jitter 不重复计数；不要给 RR 的输入再叠加额外的全屏 dither。
- 这一步作为 B7 任务与验证 gate，不以“RR 能出图”跳过。

### 5.5 历史重置与切换时序

RR reset 触发条件（写入 `RRResetCoordinator`，合并为下一帧 `Constants::reset=true`）：

- RR 从 `ActiveMode=Off/Availability=Unsupported|Faulted` 切到 `ActiveMode=RayReconstruction`，或从 Active 切回 Off；
- SR ↔ RR 模式切换；
- 输出/输入分辨率、显示模式、相机 FOV/切换/传送（`hdCamera.resetPostProcessingHistory` / `isFirstFrame`）；
- preset/quality/normalRoughnessMode/guide 格式/资源重建；
- HDRP 判定相机 cut / history invalid（`resetPostProcessingHistory`、`EvaluateHistoryValidity` 相关条件）；
- device/session 重建。

同时：

- 关闭/切换 RR 时，HDRP 经典降噪 history 也不能直接沿用停更期间的旧历史 → 调用/触发经典侧 history reset（避免回退首帧拖影）。
- `reset` 只能影响 RR/MV history 语义，不应清空无关的 accel structure/场景状态；每帧仍更新相机、上一帧 MV 状态、AS。
- 曝光域（preExposure）变化/自动曝光收敛必须在 RR 中保持历史一致性：R5a 先冻结注入边界颜色域与 `DLSSDOptions.preExposure/exposureScale` 映射；随后固定曝光/自动曝光/`resetPostProcessingHistory`/mode 切换场景验证。若 reset 帧无法在 RR preflight 阶段判定 source 是否经过 `ApplyExposure`，该帧不 bypass、走经典路径并置 RR reset；不允许带着不匹配亮度域提交 RR。

---

## 6. 子系统 C：双模式 DLSSPass 改造

### 6.1 现状与目标

现状 `DLSSPass` 是 `internal class`，所有 SR 逻辑与 `NVIDIA.DLSSContext` 交织：

- `Parameters`、`ViewResources`、`ViewResourceHandles`、`CameraResources`/`CameraResourcesHandles`；
- `ViewState`（`NVIDIA.DLSSContext`/`DlssViewData`/`UpdateViewState`/`SubmitDlssCommands`/`Cleanup`）；
- `CameraState`（相机弱引用、view 列表、XR copy、DRS `ScaleFn`）；
- `SetupFeature`/`Create`（只查 `NVIDIA.GraphicsDeviceFeature.DLSS`）；
- `InternalNVIDIASetupDRSScaling`、`InternalNVIDIABeginFrame`、`InternalNVIDIARender`。

目标：`DLSSPass` 成为 HDRP 侧门面（共享生命周期与注入），内部明确分 SR/RR 两套 ViewState/Backend；**RR 不通过 `NVIDIA.DLSSContext` 执行，SR 不在 RR active 时执行**。

#### 6.1.1 HDRP 14.0.12 改造符号点（C-MOD-01）

HDRP 14.0.12 **没有** URP 式 `IUpscaler` 扩展点；upscale/RR 接入必须落在下列具体符号上（行号以当前内嵌包为准）：

| 目的 | 符号 / 位置 | 改造方案 | owner |
|---|---|---|---|
| DLSS 注入与输出切换 | `HDRenderPipeline.PostProcess.cs: DoDLSSPasses:708`、`DoDLSSPass:720`、`BeginPostProcessFrame:318/369`、`DoDLSSColorMaskPass`；`SetCurrentResolutionGroup:716` | RR 走独立分支：忽略 asset `DLSSInjectionPoint`、只允许 `BeforePost`；跳过 SR color mask/SR backend；输出后切 `AfterDynamicResUpscale`；RR-only 也创建 facade | WP-C（C5） |
| 双模式 facade/backend | `DLSSPass.cs: SetupFeature:136`、`Create:170`、`BeginFrame/InternalNVIDIABeginFrame`、`InternalNVIDIARender`、`InternalNVIDIASetupDRSScaling:612` | 拆 `DLSSPass.SR.cs`/`DLSSPass.RR.cs`/共享生命周期；`SetupFeatures` 分能力；RR 不依赖 `NVIDIA.GraphicsDeviceFeature.DLSS` | WP-C（C1/C3） |
| 相机 gate / 尺寸 / jitter / AA | `HDRenderPipeline.cs: SetupDLSSForCameraDataAndDynamicResHandler:1215`、per-camera DRS 段 `:2050-2093`、AA 关闭 `:2517`；`HDCamera.cs: IsDLSSEnabled:766`、`IsTAAUEnabled:771`、`UpsampleSyncPoint:782`、`RequiresCameraJitter:807`、`GetJitteredProjectionMatrix:1872`（含 `:1893` 的 `taaJitterScale` 条件）、`Update/upsamplerSchedule:900`；`DynamicResolutionHandler.UpdateAndUseCamera` | early candidate/固定 DRS target；`UpsampleSyncPoint` 对 RR candidate 返回 `BeforePost`；`RequiresCameraJitter`/`IsTAAUEnabled`/`GetJitteredProjectionMatrix:1893` 纳入 RR candidate/active；关闭 AA/TAAU | WP-B（B1） |
| final preflight callsite | `HDRenderPipeline.cs:2339 Resize(hdCamera)` 与 `:2340 BeginPostProcessFrame` 之间；W0.5 stub `HDRenderPipeline.RRDispatch.cs: FinalizeRRPreflight(HDCamera, CullingResults)` | Resize 后、任何 RenderGraph pass 构建/执行前调用唯一 final preflight；按结果写本帧 ActiveMode | WP-B 接线 / WP-C 实现 |
| bypass 切点 | `RaytracingAmbientOcclusion.cs:47/169`；`RaytracingIndirectDiffuse.cs:277-301/460/479`；`RaytracingReflection.cs:408-445/593-611/614`；`RaytracingSubsurfaceScattering.cs:203-219`；`ScreenSpaceShadowsDirectional.cs:33/246-253`；`ScreenSpaceShadowsPunctual.cs:41/283-291`；`ScreenSpaceGlobalIllumination.cs:392-465` | 按 §5.3 表在 denoise/upscale 调用前加 `rrActive` 分支；保留 trace/合成 helper | WP-B（B2-B6/B8） |
| guide 生产/捕获 | `HDRenderPipeline.RenderGraph.cs:150-230,320`；`HDRenderPipeline.SubsurfaceScattering.cs:125,288`；`RaytracingDeferredLightLoop.cs:271,342`；`New RRGuideResources/RRGuide*.compute`（PostProcess 内 capture callsite 归 C5） | 在 RenderGraph 显式插入 guide producer 与 ColorBeforeTransparency；PostProcess input capture 只由 C5 调用 WP-G helper | WP-G（G3b/G4-G6） |

### 6.2 共享部分（可直接复用）

| 能力 | 处理 |
|---|---|
| `Parameters` 公共字段 | 保留 `resetHistory`、`preExposure`、`hdCamera`；SR 的 `drsSettings` 保留在 SR 路径；新增 RR 专用 `RRParameters`/`RRGuideHandles`，避免 SR 每帧携带空 guide |
| RenderGraph 资源 helper | `ViewResourceHandles` 保留 SR 字段；新增可选 `RRGuideResourceHandles`（见 §7）；`CreateCameraResources`/`GetCameraResources` 的 XR copy 流程先仅 SR 使用，RR 明确拒绝 XR |
| 相机/视图生命周期 | `CameraState` 的 WeakReference 存活、`HasCameraStateExpired`、`ProcessInvalidCameras`、`CleanupCameraStates`、`GenericPool`/`ListPool` 复用；`ViewStates` 改为基类/接口列表 |
| 帧/清理入口 | `BeginFrame`、`InternalNVIDIABeginFrame` 的每帧过期清理；`m_FrameId` 递增；在 `CleanupCameraStates` 中按模式走 SR `DestroyFeature` 或 RR `ReleaseViewport` |
| 注入/分辨率 | `HDRenderPipeline.PostProcess` 的 `BeforePost` 分支、`GetPostprocessUpsampledOutputHandle` 框架、`SetCurrentResolutionGroup(AfterDynamicResUpscale)`；RR 固定只走 `BeforePost` |
| 曝光/reset | `preExposure` 从 HDRP 传递；`resetHistory` 从 `hdCamera.resetPostProcessingHistory` / RR reset coordinator 传入；SR 的 clamp 行为保留，RR 复核后使用统一曝光域 |
| 日志/Profiling/清理 | ProfilingSampler、错误日志、相机销毁/管线清理、模式切换重建的外层编排 |
| SetupFeature/Create | 改为 `SetupFeatures(pipelineSettings)` 查询 SR 与 RR 能力并分开缓存；`Create` 创建门面，不依赖 NVIDIA SR 插件或 RR 支持才可创建（RR-only 环境即使 SR SetupFeature 失败也必须创建；RR 运行时不支持则门面存在但 RR unavailable） |

### 6.3 必须分开的部分

| 部分 | SR 后端 | RR 后端 |
|---|---|---|
| 设备/上下文 | 现有 `NVIDIA.GraphicsDevice` / `NVIDIA.DLSSContext` | `IDlssRRRuntimeService` + Native `GlxRRViewport`（Streamline `kFeatureDLSS_RR`） |
| 视图数据 | `DlssViewData`、`DLSSCommandInitializationData` | RR 常量/options DTO、矩阵/jitter/MV 约定、guide 状态 |
| 输入资源 | color/depth/MV/biasColorMask | color/depth/MV/albedo/specAlbedo/normalRoughness/specHitDistance/colorBeforeTransparency/SSS guide/... |
| 选项 | sharpness、auto/optimal settings、SR DRS | `DLSSDOptions`（HDR、mode、preset、preExposure、exposureScale、normalRoughnessMode、worldToCameraView/cameraToWorld） |
| 执行 | `m_Device.ExecuteDLSS(cmdBuffer, context, textureTable)` | `slSetConstants/slSetTagForFrame/slEvaluateFeature(kFeatureDLSS_RR)` via Native event |
| 历史/生命周期 | SR context destroy/recreate；DRS `ScaleFn` | RR viewport/feature release/recreate；固定输入分辨率；`slFreeResources` 前 flush |
| 注入点 | 仍允许 HDRP 配置的 BeforePost/AfterDOF/AfterPost | **只允许 BeforePost**；DOF/其他 post 必须在之后 |
| 失败语义 | 现有 SR 回退/禁用 | preflight 失败时本帧走经典 denoiser + 固定输入尺寸下的 spatial upsampler；preflight 通过后的 enqueue/evaluate 失败使用独立 fallbackColor 覆盖 rrOutput，记录 SpatialFallback/QueueFailed 与 Availability=Faulted，下一帧恢复经典/重置 history；fault latch 阻止逐帧重复提交，显式 retry 或 backend/config revision 变化后重新验证；copy state/order 需经 D3D12 validation |

### 6.4 模式切换与资源所有权

- `RequestedMode` 由 `IDlssRRRuntimeService` 提供（UI/配置/CLI 可写）；HDRenderPipeline 在 early gate 只计算每相机 eligibility/target，在 final preflight 决定本帧 ActiveMode；`DLSSPass` 只消费该帧已确定的 ActiveMode 并选择对应 backend。
- 模式切换时序（同一帧内不混用）：HDRenderPipeline final preflight 决定本帧 ActiveMode；`DLSSPass` 按该结果释放/创建对应模式资源（SR context 或 RR viewport/feature）并设置 `resetHistory=true` → 若新 mode 为 RR，确认 guide resources/DRS pinned 已就绪后分派 RR；若新 mode 为 SR，不触碰 RR 资源，恢复原 SR 路径。
- **禁止**：RR active 时运行 `DoDLSSPasses` 的 SR 分支；SR 与 RR 的 `ViewState` 列表不能共享 feature/context；`DLSSPass.Render` 只能分派到一个 backend。
- RR 资源（persistent RTHandle）由 HDRP 侧 `RRGuideResources` 管理尺寸/格式/生命周期；`DLSSRRViewState` 只持有引用/许可，不自行释放仍在 Native submission 队列中的资源。管线销毁/相机失效时：先 flush/drain Native submissions，再释放 RTHandle，再调用 Native `DestroyViewport`/`slFreeResources`（顺序由 Native/Unity 生命周期验证确定）。

### 6.5 C# 接口与 Content Profile / Coverage 契约（C-COV-01）

```csharp
public enum DlssRRRequestedMode { Off, SuperResolution, RayReconstruction }
public enum DlssRRActiveMode { Off, SuperResolution, RayReconstruction }
public enum DlssRRAvailability { Ready, Initializing, WaitingForResources, Unsupported, Faulted }
public enum DlssRRQualityMode { UltraPerformance, Performance, Balanced, Quality, DLAA }
public enum DlssRRPreset { Default, D, E, F }

public enum DlssRRExecutionOutcome
{
    NotSubmitted, Queued, Success, SpatialFallback, QueueFailed
}
public enum DlssRRViewportCommand { Create, Allocate, Update, Release }
[Flags] public enum DlssRRRenderableClass : ulong
{
    DeferredLit = 1UL << 0, StackLit = 1UL << 1, ForwardLit = 1UL << 2,
    Unlit = 1UL << 3, AlphaTest = 1UL << 4, Transparent = 1UL << 5,
    Particle = 1UL << 6, Sss = 1UL << 7, RtSss = 1UL << 8,
    Decal = 1UL << 9, Custom = 1UL << 10
}

public enum DlssRRTransparencyPolicy { Unsupported, ColorBeforeTransparency }

public readonly struct DlssRRContentProfileSnapshot
{
    public readonly ulong profileId;
    public readonly uint version;
    public readonly uint producerVersion;
    public readonly DlssRRRenderableClass supportedClasses;
    public readonly DlssRRTransparencyPolicy transparencyPolicy;
    public readonly bool sssGuideExpected;
    public readonly bool rtSssGuideExpected;
    public readonly bool specularHitDistanceExpected;
}

public readonly struct DlssRRGuideCoverageReport
{
    public readonly ulong profileId;
    public readonly uint profileVersion;
    public readonly uint frameIndex;
    public readonly ulong visibleClasses;
    public readonly ulong unsupportedClasses;
    public readonly uint unknownRendererCount;
    public readonly uint unsupportedMaterialCount;
    public readonly uint requiredProducerMask;
    public readonly uint readyProducerMask; // static CPU-side capability/readiness; not a current-frame GPU write mask
    public readonly int failureCode;
    public readonly string failureReason;
}

public readonly struct DlssRRRenderEventTicket
{
    public readonly IntPtr callback; // Native rendering event function
    public readonly int eventId;
    public readonly int submissionId;
    public readonly uint frameIndex;
}

public readonly struct DlssRRServiceSnapshot
{
    public readonly DlssRRRequestedMode requestedMode;
    public readonly DlssRRActiveMode activeMode; // route selected by this frame's final preflight
    public readonly DlssRRAvailability availability;
    public readonly DlssRRExecutionOutcome lastExecutionOutcome;
    public readonly uint lastCompletedFrame;
    public readonly int failureCode;
    public readonly string failureReason;
    public readonly uint revision;
}

public interface IDlssRRRuntimeService
{
    DlssRRRequestedMode RequestedMode { get; set; }
    DlssRRQualityMode RequestedQuality { get; set; }
    DlssRRPreset RequestedPreset { get; set; }
    bool QuerySupport(out int failureCode, out string reason);
    bool TryGetOptimalSettings(uint outputW, uint outputH, DlssRRQualityMode mode,
        out uint renderW, out uint renderH, out int failureCode, out string reason);
    bool TryGetCoverageProfile(int cameraInstanceId, out DlssRRContentProfileSnapshot profile,
        out int failureCode, out string reason);
    bool TryQueueViewportCommand(DlssRRViewportCommand command, uint cameraInstanceId,
        in DlssRRViewportDesc desc, out DlssRRRenderEventTicket ticket,
        out int failureCode, out string reason);
    bool TryQueueFrame(in DlssRRFrameSubmission submission,
        out DlssRRRenderEventTicket ticket, out int failureCode, out string reason);
    bool TryGetSubmissionResult(int submissionId, out DlssRRExecutionOutcome outcome,
        out int failureCode, out string reason);
    DlssRRServiceSnapshot GetCameraSnapshot(int cameraInstanceId);
    void RequestResetHistory(int cameraInstanceId);
    void RequestRetry(int cameraInstanceId); // clears latched fault only after backend/config revision is revalidated
    void ReportCameraState(int cameraInstanceId, DlssRRActiveMode activeMode,
        DlssRRAvailability availability, DlssRRExecutionOutcome outcome,
        int failureCode, string reason);
}

public interface IDlssRRBackend
{
    bool TryInitialize(out int failureCode, out string reason);
    bool QuerySupport(out int failureCode, out string reason);
    bool TryGetOptimalSettings(uint outputW, uint outputH, DlssRRQualityMode mode,
        out uint renderW, out uint renderH, out int failureCode, out string reason);
    bool TryQueueViewportCommand(DlssRRViewportCommand command, uint cameraInstanceId,
        in DlssRRViewportDesc desc, out DlssRRRenderEventTicket ticket,
        out int failureCode, out string reason);
    bool TryQueueFrame(in DlssRRFrameSubmission submission,
        out DlssRRRenderEventTicket ticket, out int failureCode, out string reason);
    bool TryGetSubmissionResult(int submissionId, out DlssRRExecutionOutcome outcome,
        out int failureCode, out string reason);
}
```

**C-COV-01（Content Profile / Coverage）**：以上 `DlssRRContentProfileSnapshot`/`DlssRRGuideCoverageReport` 字段是唯一 schema。`DlssRRContentProfile`（WP-R 提供的 ScriptableObject/显式内容声明）、camera binding component 与 registry 是项目 owner 对该相机完整内容类别的显式认证；动态 renderer/material 必须登记 class 与 guide capability。WP-G 的 `RRGuideCoverageBuilder` 在 Resize 后、任何 RenderGraph pass 构建/执行前消费 profile snapshot 与静态 producer capability/readiness，生成 report，不读取尚未写入的本帧 GPU producer mask。`CullingResults` 仅在 G2 证明 HDRP 14.0.12 能可靠枚举 visible renderer/material 后作为额外审计输入，不能替代完整性认证。Fail-closed 规则：profile 缺失/未认证、未知/未登记 renderer、unsupported class、必需 producer 未 ready 或 `readyProducerMask` 缺少 `requiredProducerMask` 位时，report 必须给出非 0 `failureCode` + `failureReason`，final preflight 拒绝 RR；不得把 unknown 当零。`requiredProducerMask/readyProducerMask` 仅表 CPU 静态能力，不表示本帧像素写入；本帧 mask/coverage 验证归 G8/B3。

**Contracts 到 Native 的映射**：`IDlssRRRuntimeService`/`IDlssRRBackend` 是业务 API；它们使用的 DTO 在 Runtime 内显式转换为 §4.3 的 `NativeRR*` interop structs。布局、事件 ID、submissionId、资源 generation 与 Streamline 枚举映射均以 C-ABI-01 为准；状态单写者、preflight 与 fault latch 以 C-STATE-01 为准。

---

## 7. 子系统 D：Guide Resource Contract

### 7.1 分辨率/生命周期总则

- **输入分辨率**：`optimalRenderWidth/Height`，所有 RR 必需输入（color/depth/MV/albedo/spec albedo/normal roughness/spec hit distance/colorBeforeTransparency/SSS guide）必须在此分辨率，且为当前帧同一相机/jitter/曝光域。
- **输出分辨率**：输出最终 viewport 尺寸；RR 输出后 HDRP 切换到 `AfterDynamicResUpscale`。
- **格式/精度/坐标/默认值**：唯一契约见下表 `C-RT-01..C-RT-10`，本节不重复定义；总原则：albedo/spec albedo 必须 linear（不可 sRGB）、normal 为归一化 world-space、roughness 为 linear 值、guide 必须干净（无 dither/noise/错误 alpha/未初始化内容），所有必需输入为当前帧同相机/同 jitter/同曝光域。
- **生命周期**：所有 RR 输入/output/guides 由 `RRGuideResources` 持久分配并在尺寸/格式变化时重建；在 RenderGraph 中通过 `ImportTexture` 参与生产/消费，确保 producer-to-RR 的状态由 Unity/RenderGraph 设置；向 Native 提交前获取 native pointer 并声明状态/lifecycle；在 Native evaluate 完成前不得复用/销毁。MVP 优先使用 persistent RTHandle + 显式 copy 作为输入/output，避免对 RenderGraph transient 直接 native tag。
- **资源状态**：HDRP/RenderGraph 必须保证 producer 写入在 tag/evaluate 前按 command order 完成，并向 Streamline 提供 tag 时真实有效的 resource state；RR 集成指南说明 Streamline 会管理已 tag 资源在 feature 内部使用时的状态转换，host 不应重复做无依据的手动 transition。对未 tag 资源或 Native 自己提交的 copy/fallback pass，仍按 Unity/D3D12 规则维护状态。evaluate 后恢复 Unity 需要的全局状态/描述符/pipeline/viewport/scissor。完整审核仍覆盖 producer、tag、Streamline use、RR output 与后续 consumer；具体状态行为按锁定 SDK 文档和 D3D12 validation 复核。

### 7.2 必需资源契约表（C-RT-01..C-RT-10）

本表是 RR 输入/输出/guide 的唯一格式契约；Streamline 枚举名与格式接受度以锁定 SDK header 在 N2 映射验证，但任何实际差异必须先改本表再改实现，不得静默替换。

| ID | Streamline BufferType | 来源 / 写入者 | 格式 / 精度 | 坐标系 / 单位 / 符号 / jittered | 分辨率 / 默认值 / 规则 |
|---|---|---|---|---|---|
| C-RT-01 | `kBufferTypeScalingInputColor` | `BeforePost` 注入边界最终合成 HDR 颜色（opaque/forward/SSS/sky/transparency，不含 UI/post）；WP-C `RRCaptureInputPass` 写入/导入 persistent input | HDRP `GetColorBufferFormat()`（运行期读取；当前 asset 值 Balanced/Performant=74、High Fidelity=48，实际格式以运行期结果为准），linear HDR，禁止 tonemap/sRGB | 屏幕空间像素网格；已含本帧投影 jitter（与 C-JIT-01 同帧）；HDR 线性值，处于注入边界实际曝光域（D10） | 输入分辨率 `optimalRenderWidth/Height`；当前帧新鲜带噪；StopNaNs 后无 NaN；不得为经典降噪/history 结果 |
| C-RT-02 | `kBufferTypeScalingOutputColor` | Native `slEvaluateFeature` 输出；失败时预排 fallback copy 覆盖；作为 `RenderPostProcess` source 导入 | 同 C-RT-01 的 HDRP color format（linear HDR；alpha upscaling 关闭，MVP 仅 RGB） | 屏幕空间像素；与 C-RT-01 同帧/同曝光域/同相机 | 输出分辨率 `outputWidth/Height`；RR 后立即 `SetCurrentResolutionGroup(AfterDynamicResUpscale)`；UI 不进此 buffer |
| C-RT-03 | `kBufferTypeDepth` | `prepassOutput.resolvedDepthBuffer`（HDRP `CreateDepthBuffer`，`DepthBits.Depth32`）在 C-ORD-01 step 11（透明与 `ResolveMotionVector` 之后）copy 到 persistent guide；WP-G G3b；若源格式非 `D32_SFLOAT` 由 copy 转换并记录 | persistent guide 固定 `D32_SFLOAT`（若改用 `kBufferTypeLinearDepth` 则为 `R32_SFloat` 线性深度，需先改本表）；`depthInverted=eTrue`（reversed-Z） | 硬件深度；使用当前相机 jittered 投影；与 C-RT-04 同 prepass/相机 | 输入分辨率；捕获点为透明后的 resolved depth（不剔除透明写入；透明深度限制由 G3b 记录并由 B3 验证）；不得用 depth pyramid |
| C-RT-04 | `kBufferTypeMotionVectors` | `prepassOutput.resolvedMotionVectorsBuffer` 在 `ResolveMotionVector`（`RenderGraph.cs:232-235`）之后 copy/import；WP-G G3b；不重算 | `Builtin.GetMotionVectorFormat()` = `R16G16_SFloat`（FP16×2）；dense primary camera+dynamic objects | `CalculateMotionVector`：clip-space delta `positionCS.xy/w - previousPositionCS.xy/w`，clamp `[-2,2]`，`UNITY_UV_STARTS_AT_TOP` 时 y 取反；`motionVectorsJittered=eTrue`（当前/上一帧投影含相机 jitter）；`mvecScaleX/Y=1.0f`（C-JIT-01 冻结） | 输入分辨率；捕获点为透明 MV resolve 之后（包含透明写 MV 的最终结果）；若 `NeedMotionVectorForTransparent` 分支改变格式/范围，G3b 记录并由 B3 验证 |
| C-RT-05 | `kBufferTypeAlbedo` | `RRGuideUnpackPass` 按 `Lit.hlsl` feature 解 Deferred GBuffer0/2 为 `bsdfData.diffuseColor`；Forward Opaque 以 guide MRT/guide pass 覆盖；G1/G2 | linear `RGBA16F`（alpha=1.0）；sRGB 禁止 | 线性 diffuse reflectance；无坐标系；当前帧一致、无 dither/noise | 输入分辨率；天空/无效像素 `(0.5,0.5,0.5,1)`；有效表面不得全零 |
| C-RT-06 | `kBufferTypeSpecularAlbedo` | 同一 guide pack：`fresnel0`（GBuffer2 解码）+ `NdotV` + `linearRoughness`；rev4 冻结公式 `EnvBRDFApprox2(fresnel0, alpha, NdotV)`，其中 `linearRoughness = PerceptualRoughnessToRoughness(perceptual) = perceptual²`、`alpha = linearRoughness²`（对齐 RR Appendix 示例 `fRoughness * fRoughness`）；G1/G2 | linear `RGBA16F`（alpha=1.0） | 线性 specular reflectance；无坐标系；与 albedo 同像素/同帧 | 输入分辨率；天空 `(0,0,0,1)`；G1 以固定测试向量（perceptual 0.25/0.5/0.75）验证并记录数值；若锁定 SDK 文档证明公式不同，先改本表再改实现；ClearCoat/Anisotropy/Iridescence 以 HDRP 最终 `bsdfData` 为准，MVP 记录覆盖缺口 |
| C-RT-07 | `kBufferTypeNormalRoughness`（packed） | `RRGuideUnpackPass`：`NormalBuffer.hlsl` 解码 world normal（归一化）+ `PerceptualRoughnessToRoughness(p)=p²` 转 linear roughness；Forward 补写；G1/G2 | `RGBA16F`；RGB = normal，A = roughness | **world-space** normal（Unity 左手系 x 右/y 上/z 前，与 HDRP 解码一致，不做 view 变换、不翻转、不对 normal 做 guide blending）；roughness 为 linear 而非 perceptual；`normalRoughnessMode=ePacked` | 输入分辨率；天空 `(0,0,0,0)`；hit-distance 路径强制 world-space；特殊材质（Hair/Fabric/Eye/AxF）MVP 记录覆盖缺口 |
| C-RT-08 | `kBufferTypeSpecularHitDistance` | RTR Performance `DeferredLightingRT._RaytracingDistanceBuffer` 导出 → `RRSpecularHitDistancePass` 把 0/miss/无效转为 MAX；G4 | `R32_SFloat`（FP32 单通道） | world-space 距离（primary surface → hit，世界单位）；天空/无反射/无效 = `FP32_MAX`；transparent RTR 不产出；Quality RTR 无 producer → 该相机 RR unavailable | 输入分辨率；同时传 `worldToCameraView`/`cameraViewToWorld`（row-major unjittered）；不允许恒 MAX/全零/半覆盖假数据 |
| C-RT-09 | `kBufferTypeColorBeforeTransparency` | WP-G G5 在 `RenderGraph.cs` 的 `RenderTransparency` 前捕获 `colorBuffer`（opaque+sky+atmosphere/clouds 后），WP-C 只接收 handle | 与 C-RT-01 **完全相同**的 HDRP color format（linear HDR） | 屏幕空间；与 noisy color 同帧、同分辨率、同曝光域 | 输入分辨率；MVP RR active 时**始终生成**（无透明也写同色快照）；格式不得与 noisy color 不同 |
| C-RT-10 | `kBufferTypeScreenSpaceSubsurfaceScatteringGuide` | G6 在 C-ORD-01 step 6（普通 SSS/RTSSS 合成前后）捕获计算；`HDRenderPipeline.SubsurfaceScattering.cs`；rev4 冻结公式：`luminance(colorAfterSSS - colorBeforeSSS)`（final color 差值版）；若锁定 SDK/实测证明 HDRP 仅 diffuse 路径可用，必须先改本表再改 G6 | `R16_SFloat`（1ch FP16）标量 | 亮度差（luminance）；无坐标系；与 SSS 合成顺序一致 | 输入分辨率；无 SSS 像素 `0`；`FrameSettingsField.SubsurfaceScattering` 关闭时整个 guide omitted 并记录；开启时不能留未初始化 buffer |

### 7.3 可选/后续 guide 决策

| 可选资源 | MVP 策略 | 后续条件 |
|---|---|---|
| `kBufferTypeTransparencyLayer` / `Opacity` | 不实现；透明继续在 noisy color + `ColorBeforeTransparency` | 粒子/透明导致鬼影且 snapshot 无法消除时，再拆透明层（大改 `RenderTransparency`，另立任务） |
| `kBufferTypeDepthOfFieldGuide` | 不实现；DOF 必须在 RR 之后 | 若未来必须 RR 前 DOF，使用 Preset E/F + 正确 DOF guide，另立验证 |
| `kBufferTypeAlpha` / `ScalingOutputAlpha` | 不启用（`alphaUpscalingEnabled=false`）；UI alpha/最终合成沿用 HDRP 路径 | 需要 alpha 上采样时再评估性能/格式 |
| `kBufferTypeResponsivityMask` | 不实现 | 仅 Preset F 的极端场景；需要明确 mask 生成者 |
| `kBufferTypeSpecularMotionVectors` | 不实现；使用 hit distance 路径 | 若 hit distance 无法覆盖复杂反射/质量模式，再评测 spec MV 生成（利用上帧 VP 重投影反射命中点） |

### 7.4 Guide 生成策略与覆盖顺序

1. **Deferred Guide Producer**：`RenderPrepass` 产出 GBuffer/NormalBuffer 后、`RenderDeferredLighting` 消费/RenderGraph 生命周期结束前，运行 `RRGuideUnpackPass`；按 material feature 解码 diffuse/spec albedo/normalRoughness，depth 无效/天空像素写默认值。该点在 RenderGraph 图中显式 `ReadTexture` GBuffer/NormalBuffer，保证依赖/生命周期。
2. **Forward Guide Producer**：ForwardOpaque 材质在 `RenderForwardOpaque` 同步写 RR guide MRT/mask（或同阶段独立 guide draw）；合并/覆盖 Deferred guide 中对应像素。不要把 Forward guide 延迟到 GBuffer 已释放之后再尝试解码。
3. **RTR spec hit distance**：Performance RTR 的 `DeferredLightingRT` 把 `distanceBuffer` 暴露为 RenderGraph output（RR active 时写 persistent guide 或由后继 pass copy）；miss/0 映射为 `FP32_MAX`；非反射/透明表面按策略处理。
4. **SSS/RTSSS**：按 C-RT-10 在 SSS/RTSSS 合成前后捕获 `colorBeforeSSS`/`colorAfterSSS`，用冻结公式 `luminance(colorAfterSSS - colorBeforeSSS)` 生成同一个 per-pixel SSS guide；无 SSS 像素 0。RR active 时按 C-MODE-01 跳 `DenoiseRTSSS`；若实测证明需改为 diffuse 公式，必须先改 C-RT-10 再改 G6。
5. **ColorBeforeTransparency**：在 `RenderTransparency` 之前把 `colorBuffer` copy 到同格式 persistent snapshot（MVP 在 RR active 时始终生成，见 C-RT-09）。
6. **Final Input Capture**：在 `BeforePost` RR 注入点把最终颜色（包含 transparent）copy/import 到 persistent RR color input；同时提供 depth/MV/guides 的 persistent 引用。该 capture callsite 由 WP-C 在 `HDRenderPipeline.PostProcess.cs` 接入；WP-G 只拥有 guide producer/resource helper。
7. **Sky/无效像素**：Deferred guide producer 先按 depth 有效性写默认，Forward producer 只覆盖其实际覆盖的像素；之后按 FrameSettings/producer coverage 检查所有有效表面，不依赖未初始化内容。
8. **Debug Views**：增加 guide 可视化/导出开关（diffuse/spec albedo/normal-roughness/spec hit distance/color before transparency/SSS/MV/depth/jitter）；至少 dev/editor 可读，用于排查格式/清零/噪声/漏写。

### 7.5 渲染顺序（C-ORD-01，RR active 时）

```text
[输入分辨率 = optimalRenderWidth/Height，active 期间固定]
1  RenderPrepass (RenderGraph.cs:101) / GBuffer / Depth / MotionVectors
2  RRGuideUnpackDeferred：读取 GBuffer/NormalBuffer 写 persistent guides；
   由 WP-G 在 RenderGraph 方法中插入调用，位置固定在 RenderPrepass(101) 之后、
   RenderAmbientOcclusion(169) 之前（不得等 GBuffer 生命周期结束）
3  Pre-post lighting signals（按 HDRP 原调用顺序；各 pass 模式开关见 C-MODE-01）：
     RenderAmbientOcclusion(169)（RTAO；ComposeAO 保留）
     RenderContactShadows(170)
     RenderShadows(174)
     RenderSSR(180)（含 RTR raw；SpecularHitDistance guide 在 RTR 输出后生成）
     RenderScreenSpaceIndirectDiffuse(181)（含 RTGI/SSGI raw）
     RenderScreenSpaceShadows(189)（RT raw shadow）
     VolumetricLightingPass(195)
4  RenderDeferredLighting(197)
5  RenderForwardOpaque(201)（Forward RR guide MRT/mask 同阶段写）
6  RenderSubsurfaceScattering(208) / RTSSS（SSS guide 在合成前后捕获，公式见 C-RT-10）
7  RenderSky(211) -> RenderCustomPass(AfterOpaqueAndSky, 213) -> DoUserAfterOpaqueAndSky(214)
   -> RenderOpaqueAtmosphericScattering(216) -> RenderVolumetricClouds(218)
8  ColorBeforeTransparency snapshot（G5；固定在 RenderTransparency(227) 调用之前、
   218 之后捕获 colorBuffer 到同格式 persistent guide）
9  RenderTransparency(227)（透明 SSR/折射；可能改 depth/MV）
10 RenderTransparentUI(230) -> uiBuffer（不进 noisy color）；
   随后 ResolveMotionVector(232-235)（若 NeedMotionVectorForTransparent）
11 BeforePost（RenderPostProcess）：
     StopNaNs(522) -> DynamicExposure(524)
     depth/MV guide 捕获固定在 ResolveMotionVector(232-235) 之后、BeforePost 之前，
     取最终 resolved depth/MV（C-RT-03/C-RT-04）
     RRInputCapture：最终当前帧 HDR color 写 persistent input（options exposure 对应当前颜色域）
     spatial-upscale noisy input 到独立 fallbackColor（C5）
     RR event: constants/options/tags/evaluate(kFeatureDLSS_RR) -> 成功写 rrOutput；
     失败恢复状态后 copy fallbackColor 覆盖 rrOutput
     SetCurrentResolutionGroup(AfterDynamicResUpscale)（PostProcess.cs:716）
12 Post（输出分辨率）：DoF(550)、MotionBlur(561)、Bloom、Tonemap/ColorGrading、...
   （TAA/AA/FXAA 关闭；MotionBlur 保持在此处，不得移到 RR 前）
13 FinalPass(614)：合成 uiBuffer（UI/HUD 在 RR 之后）
```

MSAA 不在此设计中断言为 RR 的普遍不支持项；RR preflight 要求实际提交的 color/depth/MV/guides 为有效、同尺寸的单采样资源。若 HDRP MSAA resolve 不能保证它们彼此一致，则 RR 对该相机 unavailable（不改全局 MSAA asset）。HDRP `RenderTransparency` 内部包含透明 SSR/折射，透明可能写 depth/MV 并触发 `ResolveMotionVector`（RenderGraph.cs:232-235）；MV/depth guide 的捕获点固定在这些调用之后（step 11），不能提前用 transparent 之前的 resolved buffer。`TransparentUI` 在 RenderGraph 中单独渲染到 `uiBuffer`。

> 顺序契约（C-ORD-01）只在本节定义；todolist 的依赖/Barrier 不复述或重排 pass 顺序，HANDOFF 不复述顺序；如需调整，先改本节并更新相关 ID 引用。

---

## 8. 曝光、Jitter、MV 与选项契约

### 8.1 Options（`DLSSDOptions`）

- `mode`：来自 UI 的 Perf Quality mode，MVP 支持 DLAA/Quality/Balanced/Performance/UltraPerformance；`outputWidth/Height` 为最终输出像素尺寸；输入尺寸由 `slDLSSDGetOptimalSettings` 计算并在 active 期间固定。
- `colorBuffersHDR = eTrue`（强制）；`normalRoughnessMode = ePacked`（MVP packed）。
- `preExposure` / `exposureScale`：必须描述 RR 注入边界处 noisy color 的实际亮度域。RR 输入定义为 `BeforePost` 的当前帧 HDR color；HDRP `DynamicExposurePass` 位于 RR 前，在 `resetPostProcessingHistory` 时可能通过 `ApplyExposure` 改写 source。因此 R5a 必须冻结“该边界颜色域 ↔ DLSSDOptions/Constants 参数”的映射，不能笼统称为未曝光颜色。若该帧的 exposure transform 无法确定，preflight 将该相机本帧设为 `ActiveMode=Off` 并保留经典路径，下一帧重新评估。**现有 HDRP SR 对 `preExposure` 有 `[0.35, 2.0]` clamp；RR 不得未经固定/自动曝光测试直接照搬。**
- `worldToCameraView` / `cameraViewToWorld`：使用 row-major、不含 jitter 的世界/视图矩阵；仅在 hit-distance 路径必需，但要与 `Constants` 的 `cameraViewToClip/clipToCameraView` 一致。
- `sharpness`：RR 忽略；UI 在 RR 模式下禁用/隐藏 sharpness 控件（按 RTX UI 指南）。
- Presets：MVP 初值使用 `eDefault`，但最终 preset 必须按锁定的 SDK header、RR 集成指南与 dev overlay 在 B2 冻结。当前快照 header 标注 `ePresetF` 为 latest transformer；RR checklist 对 DOF guide 明确提 `Preset E`，而集成指南称 ColorBeforeTransparency 对 E 受益较大、F 对其依赖较低。MVP 把 DOF 放 RR 后且不传 DOF guide，因此不以 DOF guide 兼容性推断 preset；不宣称 F 已验证支持所有可选 guides。不要使用已删除的 A–C。
- `alphaUpscalingEnabled=false`（MVP 仅 RGB）。

### 8.2 Constants

- 矩阵：`cameraViewToClip`、`clipToCameraView`、`clipToPrevClip`、`prevClipToClip`（及当前 Streamline 头要求的所有矩阵）row-major，且**不带 jitter**（unjittered 原始投影）。
- `jitterOffset` / `mvecScale` / `motionVectorsJittered`：按 C-JIT-01（§8.3）唯一定义，本节不复述；`mvecScale` 不再使用“若…则…”的待定描述，最终映射只在 §8.3 冻结。
- `depthInverted`：HDRP reversed-Z → `eTrue`；`motionVectorsJittered`/`mvecScale`：按 C-JIT-01；`reset`：按 §5.5。
- `cameraNear/Far/FOV/AspectRatio/Pos/Up/Right/Fwd`：与 HDRP 相机参数一致；非对称投影注意 `cameraViewToClip` 使用原始（unjittered）投影。
- 每帧日志（至少首帧/reset/分辨率变化）：render/output 尺寸、jitter、mvecScale、depthInverted、motionVectorsJittered、reset、preExposure/exposureScale、active mode、缺失 guide 列表。

### 8.3 Jitter / MV 归属与模式互斥（C-JIT-01）

| 事项 | 冻结契约 |
|---|---|
| 唯一生成者 | `HDCamera.GetJitteredProjectionMatrix`（`HDCamera.cs:1872-1943`）是唯一 jitter 生成/施加点：`HaltonSequence.Get((taaFrameIndex & 1023)+1, 2/3) - 0.5`，写入 `taaJitter=(x, y, x/W, y/H)`，并构造 jittered 投影矩阵。RR Native/SR/Post/任何 guide producer 不得再生成或叠加第二套 jitter。 |
| 投影与矩阵 | 渲染 color/depth/MV 使用 jittered projection 矩阵；传给 RR 的 `cameraViewToClip/clipToCameraView/clipToPrevClip/prevClipToClip` 与 `worldToCameraView/cameraViewToWorld` 全部使用同一帧的 **unjittered** 原始矩阵（row-major）。 |
| taaJitterScale / AA / 同步点门控 | RR candidate/active 必须与 SR 同级跳过 `HDCamera.cs:1893` 的 `taaJitterScale` 乘法（B1 将 RR candidate/active 纳入该条件，否则 jitter 被自定义 TAA 缩放）；`RequiresCameraJitter()`（`HDCamera.cs:807`）与 `IsTAAUEnabled()`（`:771`）必须包含 RR candidate/active；`UpsampleSyncPoint()`（`:782`）对 RR candidate 返回 `BeforePost`，确保 `DynamicResolutionHandler.instance.upsamplerSchedule` 在 history allocation 前设置。 |
| RR `jitterOffset` | 固定映射（rev4 冻结）：`jitterOffsetX = taaJitter.x`，`jitterOffsetY = taaJitter.y`（render-res 像素，中心 0，不额外乘 scale、不翻转轴；`taaJitter.zw` 是 UV 偏移，不直接传）。与 C-RT-01/03/04 同帧同源；B2 dev overlay/pan 作为验证：若验证不匹配，只能先修改本表并记录，再改实现，禁止实现内私有 `-` 翻转或照抄 SR 的 `-taaJitter.x`/`invertYAxis=1`。 |
| MV 归属与单位 | MV 唯一来源是 HDRP prepass（C-RT-04：`R16G16_SFloat`、clip-space delta `positionCS.xy/w - previousPositionCS.xy/w`、clamp `[-2,2]`、`UNITY_UV_STARTS_AT_TOP` 时 y 取反）。固定映射（rev4 冻结）：`motionVectorsJittered=eTrue`；`mvecScaleX=1.0f`，`mvecScaleY=1.0f`（HDRP MV 已是 clip-space 归一化 delta，不再乘 `1/width` 或 `-width`；Y 轴由 C-RT-04 的 y 取反对齐）。B2 overlay/pan 不匹配时按上行的契约变更流程处理，不引入实现内分支翻转。 |
| 模式归属 | 各模式逐 pass 开关以 C-MODE-01 为准。本行只锁 jitter/MV 归属：RR candidate/active 使用同一 `HDCamera` jitter 并禁用 TAA/SR；Off/Classic 走原始 HDRP；SR 保留现有 NVIDIA 插件约定（`jitterX=-taaJitter.x`、`mvScaleX=-width`、`invertYAxis=1` 仅属 SR）；NoisyCaptureOverride 按 C-VAL-01 复用同一 HDRP jitter 且不 evaluate RR。 |
| 相位覆盖 | 每相机至少覆盖 32 个 jitter 相位（`(taaFrameIndex & 1023)+1` 连续递增，Halton 2/3 前 32 点无重复）；dev overlay/jitter dump 在 reset/切换后重新计数；相位不足或复用旧相位判 B2 fail。 |

---

## 9. 子系统 E：Runtime 服务、配置与 UI

### 9.1 Runtime 服务状态

- Content profile / coverage 契约（字段、完整性认证、fail-closed、`CullingResults` 边界）以 C-COV-01 为准；WP-R 提供 asset/binding/registry，WP-G 生成 report，WP-C 消费。
- `DLSSRRRuntimeService`（`Glx.DLSSRR.Runtime`）维护：
  - `RequestedMode/Quality/Preset`（默认 Off；可经配置/CLI/UI 修改）；
  - 能力缓存（Native `query_support` 结果，附 reason）；插件/版本/驱动/OS 检查；
  - `DlssRRContentProfile` asset + camera binding/registry（profile id/version/允许材质类/透明/SSS/producer 预期）；
  - per-camera HDRP-reported `ActiveMode`/`Availability` 与 execution outcome（NotSubmitted/Queued/Success/SpatialFallback/QueueFailed）、frame/submission id、failure code/reason；Runtime 不决定相机 ActiveMode；
  - Viewport command 与 frame submission 的 native ring ticket；主线程只 enqueue/poll，Unity render event 内 Native 执行 Streamline；
  - `Revision` 计数器、`ResetHistory`/`Retry` 命令；queue/evaluate fault 均按 camera/viewport latch，直到显式 retry 或 device/profile/requested mode-quality-preset-resolution revision 改变并重新验证，避免每帧重复失败；Runtime 持有 fault latch，HDRP 的状态报告不能清除它；
  - `EstimatedVramBytes`（`slDLSSDGetState`）与最近帧 stats（可选）；
  - 初始化失败/切换/回退日志前缀 `[Glx.DLSSRR]`。
- **降级/回退**：状态语义与每类失败的帧内行为以 C-STATE-01/C-FAIL-01 为准；`mode=eOff` 只关闭 evaluate 不释放资源，释放走 C-LIFE-01；不因回退修改用户 Volume/质量资产，所有 bypass 属于 C-MODE-01。
- 外部状态源：优先级 CLI/测试 override > 运行时 UI > 默认配置；配置资产仅保存请求模式/质量/preset/调试开关，不保存 native handle。MVP 可先实现配置 + 服务 API，UI 由可选调试面板提供。

#### 9.1.1 失败分类、回退与可观测契约（C-FAIL-01）

任何失败不得静默；均需记录 reason/code，并通过 `DlssRRServiceSnapshot`（requested/active/availability/outcome/failureCode/failureReason/revision）与 `[Glx.DLSSRR]` 日志可观测。`EstimatedVramBytes`、最近帧 submission/frame id 作为调试诊断字段。

| 失败类别 | 检测点 | 本帧行为 | Availability / Outcome | 日志与可观测 | 解除/重试条件 |
|---|---|---|---|---|---|
| 缺插件 / 初始化失败 / 旧驱动 / 无 RTX / OS 不支持 | N0/N1 support query、`QuerySupport`、`TryInitialize` | 不进入 RR，不 bypass，经典路径 | `Unsupported`（初始化失败可 `Faulted`）；`ActiveMode=Off`；`NotSubmitted` | 一次 `[Glx.DLSSRR]` error；code/reason（区分 OS/Driver/Adapter/Plugin 缺失）；UI 显示不可用原因 | 显式 retry 或 device/backend revision 变化并重新验证 |
| optimal settings 失败 / 分辨率超限（`renderWidthMin/Max`、output 0/过大） | R1/N2 `TryGetOptimalSettings`、final preflight | 不 bypass；若已 early pin 固定尺寸但 preflight 失败 → C5 `BeforePostSpatialFallbackPass` | `ActiveMode=Off`；`NotSubmitted`；记录 reason | 日志记录 output/input 尺寸与 min/max；不输出坏尺寸 | resolution/mode revision 变化或 retry 后重新 preflight |
| coverage/profile 未认证 / unsupported class / 动态内容未注册 / 未知内容 | C3 final preflight（G2 report） | preflight 失败：不 bypass，经典 denoise + C5 空间 fallback；不读未写 GPU mask | `Availability` 对应（`Faulted`/`Unsupported`）；`ActiveMode=Off`；`NotSubmitted` | report 的 visible/unsupported/unknown/producer mask 字段 + failureCode/reason；日志列出缺失/未知类别 | profile/content/renderer 注册 revision 变化或 retry |
| 资源格式/尺寸/state 不合法、guide producer 缺失、输入不合法 | preflight 校验、N3 evaluate 前校验 | preflight 阶段拒绝（Off）；evaluate 阶段 Native 拒绝 → evaluate failure fallback 路径 | preflight：`ActiveMode=Off`/`NotSubmitted`；evaluate 阶段：`ActiveMode=RayReconstruction`（route 已选）、`SpatialFallback`、`Faulted` | 日志含 resource semantic/format/size/state、viewport/frame/submission id、`sl::Result`；D3D12 validation 结果 | 修复资源/revision 变化 + retry；不可静默忽略 |
| queue failure（render event 未入队 / ring 拒收 / `TryQueueFrame` false） | C3 `TryQueueFrame` | 本帧已选 RR route（上游已 bypass）；预排 RR pass 将独立 `fallbackColor` 完整 copy 到 `rrOutput` | `ActiveMode=RayReconstruction`（route 已选）；`Outcome=QueueFailed`；`Availability=Faulted` | 日志记录 submissionId/frame/reason 与 fallback copy 路径；copy state/order 经 D3D12 validation | 下一帧 `ActiveMode=Off` 并恢复经典；fault latch 到 retry/revision 重新验证 |
| evaluate failure（`slEvaluateFeature` 返回非 OK 或执行后检测失败） | Native render event 返回结果 | 恢复 Unity/Streamline command-list state 后 Native 将 `fallbackColor` 完整 copy 覆盖 `rrOutput`（含部分写入） | 本帧 `ActiveMode=RayReconstruction`（route 已选）；`Outcome=SpatialFallback`；`Availability=Faulted` | 日志记录 `sl::Result`、viewport/frame/submission/资源上下文；copy state/order D3D12 validation 结果 | 下一帧 `ActiveMode=Off` 且 fault latch；retry/revision 变化后才重新 preflight |
| PostProcess disabled / Path Tracing / XR / 次级相机 / Quality RTR 无 hit-distance / 不支持平台 | early gate / final preflight | 不 bypass，经典路径/原路径 | `ActiveMode=Off`；`Unsupported`；`NotSubmitted` | 日志 reason code（含明确类别） | 配置/相机/asset 变化后重新评估 |
| `mode=eOff`（requested off） | 服务/UI | 仅关闭 evaluate，不释放资源 | `ActiveMode=Off`；`Availability` 可 `Ready`；`NotSubmitted` | 记录 mode off；不误报 fault | 需要释放时按 C-LIFE-01 生命周期执行 |

### 9.2 UI 规范与最小调试面

遵循 NVIDIA `RTX UI Developer Guidelines`（见 research）与项目已有 `GraphicsDebugConsole` 风格（UGUI + TMP）：

- 提供清晰的 DLSS 总开关/模式选择：Off、DLSS-SR、DLSS-RR（或按产品最终 UI 合并为 DLSS 总开关 + 增强模式）；preflight 不通过时显示 `ActiveMode=Off` 与原因。`ActiveMode=RayReconstruction` 只表示本帧 route 已选，必须同时显示 `LastExecutionOutcome`；queue/evaluate 失败时显示 fallback/Faulted，不得显示为 RR 输出成功。
- RR 开启时，按指南禁用/隐藏与之冲突的选项：DLSS-SR、TAA/其他抗锯齿、分辨率缩放/DRS、sharpness（RR 忽略）、以及不支持的 RR 未覆盖平台。DOF 作为 RR 后处理选项不再标记为前置。
- 模式顺序与文案参考 RTX UI 指南（Off 后可选模式顺序、质量/性能/平衡/超质量/DLAA 的命名），但本项目不引入未定义 Auto 行为；若增加 Auto，需由 Runtime 明确选择并记录，不让 HDRP 猜。
- 调试 UI 最小字段：RequestedMode、本帧 ActiveMode route、Availability、LastExecutionOutcome、模式/Quality/Preset、输入/输出分辨率、fallback reason、Reset History、Guide debug 选择、VRAM 估算、日志开关。
- UI 只是服务的消费者：不直接读 `NVIDIA.*`/Streamline，不直接调用 Native；不阻塞核心集成（可先 CLI/测试接口，后接 UI）。

---

## 10. 验证、Barrier 与证据要求

### 10.1 验证分层

| 层级 | 内容 | 通过标准 |
|---|---|---|
| L0 编译/静态 | C++ Native 构建；C# asmdef 引用/平台编译；无 HDRP 对 Native 直接依赖；无 Debug DLL 入发布 | 编译零错误；依赖图检查通过 |
| L1 纯逻辑/EditMode | Contracts 状态机、请求/active、分辨率计算、mvec/jitter 转换、guide table 默认值/格式校验、fallback reason | 单元测试全绿；不依赖 GPU |
| L2 集成 PlayMode | 双模式 SR/RR 切换、DRS pinned、AA/jitter、注入点/DOF/UI 顺序、bypass 条件、reset、资源生命周期 | 相关测试全绿；SR/Classic 回归通过；连续 300 帧无未处理异常/崩溃且 D3D12 validation error=0；RR 首帧起至少 1 次 evaluate 请求（outcome != NotSubmitted） |
| L3 真实 RR 输出（RTX） | N0 native spike + 最小 guide 全链路；dev overlay 检查 inputs；noisy/classic/RR 对比；moving camera/object | 满足 §10.2 MVP hard gates；崩溃次数=0；资源/validation 错误=0；artifact 判定按 C-VAL-01 阈值 |
| L4 覆盖/边界 | 透明/粒子/SSS/forward/特殊材质/多相机/模式切换/窗口 resize/非支持 GPU/旧驱动/插件缺失 | 每种失败在日志中具有 C-FAIL-01 的 code/reason 并回退；无错误 guide 通过 preflight 的样本 |
| L5 Player/性能/回归 | Windows Player 开发/发布构建；经典/SR/RR 性能与 VRAM；长期稳定性 | Player 构建成功且启动/退出 exit code=0；1000 帧稳态无崩溃/device removed；帧时间与 VRAM 记录为 CSV；稳定段托管 GC Alloc/frame 与 baseline 差值 ≤ 1 KB |

### 10.2 MVP Hard Gates（缺一不可）

1. RR 输入是**当前帧新鲜带噪 HDR 颜色**（不是 HDRP 降噪后的结果或累积 history）。
2. RR 在 **tonemap/UI/most post 之前**运行；DOF 在 RR 之后（或按文档具备正确 guide）；UI 不进输入。
3. 所有必需 guides 都在输入分辨率、当前帧一致、有效状态可读；天空/无效像素符合默认；producer 到 RR 的 barrier/状态无缺失。
4. 至少验证 **moving camera + moving object**；MV 的单位/符号/是否含 jitter/mvecScale 按 C-JIT-01/C-RT-04 记录并验证；jitter 与 noisy color/guides 一致。
5. 状态字段符合 C-STATE-01/C-FAIL-01：preflight/queue/evaluate 失败时的帧内 `ActiveMode`、`LastExecutionOutcome`、`Availability`、fallback 覆盖与下一帧 Off/latch 均有测试/日志证据；不得把 route-selected 报告为 RR 输出成功。
6. RR 与 DLSS-SR 互斥；RR active 时 SR 不执行（C-MODE-01 矩阵断言通过）。
7. DRS 不被动态改变；输入分辨率 active 期间固定；resize/切换会重建并 reset。
8. evaluate 后命令列表/全局状态恢复，后续 post/UI 正常；`slFreeResources`/清理顺序安全。
9. 至少有一次 RR 与经典路径/noisy 输入的可比较捕获（确定性场景/相机/曝光），并按 C-VAL-01 指标输出 pass/fail，不以主观截图判定。
10. `RRGuideCoverageReport` 按 C-COV-01 在本帧 bypass 前通过且失败时 fail-closed；后续消费 `rrOutput` 的 pass 读到完整覆盖的输出；两条 fallback copy 的 D3D12 state/order 验证通过。
11. **Guide 契约 gate（C-VAL-01）**：B2 首次真实 `slEvaluateFeature(kFeatureDLSS_RR)` 之前，任务 V4（Guide 契约验证）与 G8 的 guide buffer 数值/格式/默认值 dump 检查必须按 C-RT-01..10 逐项通过；此处 V4 指任务，不是 `validation/evidence/V4`。`NoisyCaptureOverride`、`Classic`、`RR` 对照按 C-VAL-01 固定输入与阈值判定，不可用“RR 能出图”代替。

### 10.3 捕获/对照矩阵

- 模式：`NoisyCaptureOverride`（仅 Editor/Development/test harness；关闭经典 denoisers/AA、保留 raw composite、不 evaluate RR）、`Classic`（现有 HDRP denoise）、`RR`（RR active）；如成本允许 `Reference`（高样本/长期累积/Path Tracing 对照，不要求实时）。`NoisyCaptureOverride` 是独立 validation flag，不加入产品 `RequestedMode` enum。
- 场景：静态 Sponza/测试场景；移动相机；移动对象；透明/粒子；SSS 场景（若启用）；高光反射/RTR；天空/低光/自动曝光；分辨率切换。
- 每个捕获记录：模式、requested/active、输入/输出分辨率、quality/preset、jitter/MV 约定、reset 状态、RTR/RTGI/RTAO/Shadow denoise bypass 状态、guide debug/PNG 路径、日志摘要、GPU/驱动/Unity 版本。
- 对照观察：结构保留、反射/边缘/粒子/SSS 是否被洗掉、拖影/鬼影、闪烁、过度模糊、天空异常、低频噪声残留；不能仅以“更平滑”判优。

**C-VAL-01 可复现输入、dump 与 artifact 判定**：

- **固定输入**：确定性测试场景 + 固定相机轨迹（预置关键帧或录制输入）、固定分辨率/曝光/帧号；同一次 Run 内 Noisy/Classic/RR/Reference 使用同一相机路径与相同帧；禁止手动摆拍对比；场景/轨迹/曝光版本随 Summary 记录。
- **逐阶段 dump 开关**：G7 提供运行时/Development 可用的 guide dump（导出 color/depth/MV/albedo/specAlbedo/normalRoughness/specHitDistance/colorBeforeTransparency/SSS 与覆盖 mask），文件名带 mode/frame/尺寸；用于 B2/B3 与 V4/V5/V6；发布构建默认关闭且不增加发布开销。
- **Gate**：V4/G8 guide 契约检查全部通过后才允许 B2 接入首次真实 RR evaluate；失败按 B2 硬失败处理，不降门槛。
- **Artifact 判定清单（逐项 pass/fail + 证据路径；以下阈值为 rev4 冻结判据，超阈即 fail 或必须写入 Issues 并给出归因；修改阈值只能通过更新 C-VAL-01）**：
  1. 静态闪烁：固定相机/固定曝光，暖机 30 帧后连续 60 帧，全帧平均 luminance 帧间变化 ≤ 0.5%，全帧平均绝对帧差（MAD，normalized luma）≤ 0.5%；NaN/Inf 像素数=0。任一超阈 fail，并保存前后帧直方图/差值图。
  2. 移动相机/刚体：同一轨迹捕获 120 帧 Noisy/Classic/RR，RR vs Classic 全帧 MAD 均值 ≤ 2%、单帧 ≤ 4%；Laplacian variance 比值满足 RR/Noisy ≥ 0.7（低于判过度模糊）且 RR/Classic ≤ 1.3；拖影/重影按第 3 条判定。
  3. disocclusion：遮挡解除后 8 帧窗口内 RR vs Classic 全帧 MAD ≤ 2%；单帧 >10% 亮度差像素占屏 ≤ 0.5%；连续 ≥ 3 帧超阈判拖影 fail（窗口在 B2 Summary 记录）。
  4. 天空/无效像素/有效表面：guide dump 对 C-RT 默认值逐字段匹配（同格式逐像素相等或 FP 误差 ≤ 1 ULP）；有效表面非全零像素占比 100%；NaN/Inf=0。
  5. 透明/粒子/SSS：透明/粒子相对 Classic 的覆盖面积差 ≤ 2% 且不消失；拖影/重影按第 2/3 条阈值；SSS 肤色测试按第 2 条阈值且 SSS guide 符合 C-RT-10；Forward/特殊材质 coverage 记录与 C-COV-01 report 一致。
  6. 输出与日志：NaN/Inf 像素=0、全黑帧=0；日志字段齐全（C-STATE-01/C-JIT-01/C-FAIL-01）；D3D12 validation error=0。
  7. 每次 Run 的 Summary 引用捕获、guide dump、测试 XML、日志路径与 SHA-256（raw 文件留存遵循 §10.6）。

### 10.4 Barrier 与并行纪律（对应 todolist.md）

- 子代理**不启动 Unity**，只写代码、测试源码与报告；集成者独占 Unity 批处理/PlayMode/Player 证据和 `PLAN/**`。
- Barrier 入口：本波任务 ready、文件所有权无冲突、接口未变更、静态检查/自测说明齐全。
- Barrier 出口：编译通过、对应 EditMode/PlayMode 测试通过、证据写入 `validation/Bn/`、更新 HANDOFF/todolist 状态；失败按任务回退，不降门槛。
- 任何 Barrier 连续 2 次失败 → 停止该波、记录阻塞原因，由 owner 重新裁定范围/方案；禁止绕过 Hard Gates。

---

### 10.5 测试代码落点与可复跑命令

| 测试层 | 代码落点 | 测试内容 |
|---|---|---|
| Contracts/Native-wrapper 纯逻辑 | `Assets/Plugins/Glx.DLSSRR/Tests/EditMode/`（独立 asmdef） | Requested/Active/Availability 状态转换；固定分辨率计算；jitter/MV scale 转换；guide 默认值/格式/尺寸描述；Fake backend 初始化/evaluate 失败与 reset 行为 |
| HDRP 内部 RenderGraph/bypass | 扩展现有 `Packages/com.unity.render-pipelines.high-definition@14.0.12/Tests/Runtime/Unity.RenderPipelines.HighDefinition.Runtime.Tests.asmdef` 下新增 `Tests/Runtime/RayTracingRR/`；W0.5 由集成者给该 asmdef 增加 Contracts reference；已有 `Runtime/AssemblyInfo.cs` 允许测试程序集访问 internal API | RR-only（NVIDIA SR unavailable）仍创建 facade；early gate 与 Resize 后 final preflight 顺序；PostProcess disabled fail closed；asset injection point 不拦 RR；skip bias mask/AfterPost SR upsample；`UpsampleSyncPoint=BeforePost`；bypass 分支/fixed DRS；failure fallback output 已完整覆盖 |
| 项目 PlayMode/mock | `Assets/Plugins/Glx.DLSSRR/Tests/PlayMode/`（独立 asmdef，引用 Runtime + HDRP） | camera mode toggle/resize/cut；fake Native 支持/失败；guide 资源创建/释放；透明/SSS frame settings readiness；UI 结果；SR/Classic 恢复 |
| 真实 GPU/Streamline | `Assets/Plugins/Glx.DLSSRR/Tests/PlayMode/` 的确定性场景/runner + `validation/evidence/Vn/Run-nn/`（Barrier Summary 引用） | RTX D3D12 Editor/Player 真实 evaluate；noisy/classic/RR 对照；移动相机/对象；overlay guides/jitter/MV；窗口/输入尺寸变化 |
| Windows Player | `Assets/Plugins/Glx.DLSSRR/Editor/` 的可复跑 build entrypoint（若项目已有 entrypoint 则复用） | StandaloneWindows64 Development/Release 构建；plugin inclusion/排除 dev DLL；启动/退出/状态日志 |

W0.5/V0 冻结 batch command 模板（执行机具体路径与 build method 在 `validation/B0/Environment.md` 记录；不能省略 XML 与 log）：

```bash
"$UNITY_EXE" -batchmode -projectPath "$PROJECT_PATH" -force-d3d12 \
  -runTests -testPlatform EditMode -testFilter "Glx.DLSSRR.Tests.EditMode" \
  -testResults "$RESULT_DIR/EditMode.xml" -logFile "$RESULT_DIR/EditMode.log" -quit

"$UNITY_EXE" -batchmode -projectPath "$PROJECT_PATH" -force-d3d12 \
  -runTests -testPlatform PlayMode -testFilter "Glx.DLSSRR.Tests.PlayMode" \
  -testResults "$RESULT_DIR/PlayMode.xml" -logFile "$RESULT_DIR/PlayMode.log" -quit

"$UNITY_EXE" -batchmode -projectPath "$PROJECT_PATH" -force-d3d12 \
  -runTests -testPlatform EditMode -testFilter "Unity.RenderPipelines.HighDefinition.Runtime.Tests" \
  -testResults "$RESULT_DIR/HDRPRuntimeTests.xml" -logFile "$RESULT_DIR/HDRPRuntimeTests.log" -quit

"$UNITY_EXE" -batchmode -projectPath "$PROJECT_PATH" -buildTarget StandaloneWindows64 \
  -executeMethod "<project-owned deterministic Windows build entrypoint>" \
  -logFile "$RESULT_DIR/WindowsPlayerBuild.log" -quit
```

- RR 真机 PlayMode 不加 `-nographics`；必须在 D3D12 RTX GPU/已核实驱动上运行。若 Unity batchmode 无法创建所需 graphics context，记录实际限制并改用可复现的 Editor/Player runner，不把 mock 结果算作真实 RR。
- 每个测试过滤器都要记录 `total/passed/failed/skipped`；XML 缺失、Unity 非零退出码、unexpected skip 或 failed != 0 都判失败。`-force-d3d12` 仅用于 Windows D3D12 目标，实际命令在 B0 固定。
- 添加独立的 **NoisyCaptureOverride**（仅 Editor/Development/test harness，不是产品 RequestedMode）：关闭 HDRP 经典 denoise/TAA、保留 current-frame noisy composite、但不调用 RR；与 Classic/RR/Reference capture 分开命名。

### 10.6 验证产物留存与清理规则

| 类别 | 留存位置/时机 | 处理规则 |
|---|---|---|
| Barrier Summary/附属记录 | `PLAN/02-DLSS_RR-Integration/validation/<Barrier>/` | 保留 `Summary.md`、确切命令/环境/SDK/driver/Unity 版本、Barrier 专属报告与索引；它们是门禁记录和附件，不另建第二套 canonical evidence bundle。Summary 必须引用下列 Vn/Run 包 |
| Canonical evidence bundle | `PLAN/02-DLSS_RR-Integration/validation/evidence/Vn/Run-nn/` | 保留 Summary、Issues、自动化测试 XML、可判读 overlay/status screenshot、必要的代表 capture/metrics；Barrier Summary 引用该包。 |
| Full raw logs/captures | **默认放在 git worktree 外**的本机 `validation-local/Vn/Run-nn/`；B0 `Environment.md` 记录绝对根路径 | 与 `validation/evidence/Vn/Run-nn/` 对应；B4 期间保留原始 Editor/Player logs、dev overlay 连续截图、大视频/RenderDoc capture、全量 dump；在 Summary 记录文件名/大小/SHA-256。若执行机只能把 staging 放在 worktree 内，先由集成者设定精确的本地 ignore 规则并用 `git check-ignore -v` 验证，再写入文件；不得依赖宽泛忽略。B4 后由 owner 决定是否继续归档；不自动删除外部文件 |
| Native spike source | `Assets/Plugins/Glx.DLSSRR/Native/spike/` 或外部 spike workspace | 若复用则迁入正式 Native 并保留；未复用则只保留可复现步骤/头文件版本/日志摘要到 N0 report，删除本任务创建的临时 source/build output；不删任何原有用户文件 |
| Unity/Native 构建临时产物 | `Library`/`Temp`/`obj`/`bin`/临时 Player build/拷贝出来的 DLL | 只清理本任务新生成且已确认属于本任务的临时目录；Player build 和未跟踪大文件不进提交。不要自动清理整个 Unity `Library` 或用户已有构建 |
| Streamline SDK/Dev DLL | 外部 SDK 路径或受控插件 staging | 不进入公开提交/Release；依许可处理；发布包只放批准的 rel DLL；临时 dev DLL/overlay 证据不能留在 Player 输出 |

B4 前由集成者执行 `git status --short` 与文件清单检查；只保留预期源/asmdef/必要 shader/小型验证记录，移除本任务新生成的临时文件。完整原始日志/大体积 capture 留在外部；Summary/测试 XML/代表性压缩证据留在仓库。清理不包含任何非本任务创建的用户数据。

### 10.7 验证版本包 V1–V9

Barrier 摘要用 `validation/B0`–`validation/B4`；以下 `validation/evidence/V1`–`V9` 是用户可追溯的验证版本包，不是 todolist 的 V1–V10 工作项。每个版本包保留 `Summary.md`、问题分析/`Issues.md`、测试结果 XML（有自动化测试时必须有）和至少一张可判读的 overlay/status screenshot；无 RR overlay 的早期版本使用 native status/debug view 截图。只追加 `Run-01`、`Run-02` 等迭代，不覆盖已签收证据。

| 证据版本 | 固定主题 | 关联任务/Barrier |
|---|---|---|
| `V1` | N0–N1 初始化、支持查询、SDK/驱动/错误回退 | N0/N1、B1 |
| `V2` | Native device/viewport/render-event、frame token、资源状态/restore、enqueue/evaluate failure fallback | N2–N4、B2 |
| `V3` | RR-only facade、SR/Classic 回归、模式切换、PostProcess/DRS schedule | C1–C5、B1/B2 |
| `V4` | HDRP bypass/fullres/reset/固定尺寸/unsupported fallback | B1–B8、C4、B2 |
| `V5` | Guide 静态数值/格式/默认值/producer coverage（deferred/forward/depth/albedo/normal/roughness/hit distance） | G0–G4/G8、B2 |
| `V6` | Guide 当前帧一致性、jitter/MV/depth/曝光、SSS/RTSSS producer | G3/G6/B7/R5、B2/B3 |
| `V7` | 静态场景与相机平移/旋转时序 | V5/V6、B3 |
| `V8` | 移动物体/反射移动/反射 hit-distance | G4/V6、B3 |
| `V9` | 透明/粒子/SSS/Forward 与特殊材质覆盖或明确 fallback | G2/G5/G6/B6、B3 |

B0–B4 Summary 只引用对应 V 包路径/Run id；不要把任务编号 V1（静态/依赖测试工作项）和 `validation/evidence/V1`（Native 初始化证据版）当成同一概念。

---

## 11. 已冻结/待确认决策

| 编号 | 决策 | 状态 |
|---|---|---|
| D1 | 混合管线旁路 + 统一 noisy HDR + 完整引导；不改纯 Path Tracer | 冻结（rev4） |
| D2 | RR 仅走 Streamline `kFeatureDLSS_RR`；第一阶段 SR 保留现有 NVIDIA 插件，不迁移 | 冻结（rev4） |
| D3 | HDRP 只依赖 `Glx.DLSSRR.Contracts`；Native 封装在 `Glx.DLSSRR.Native` + `Glx.DLSSRR.Runtime` | 冻结（rev4） |
| D4 | Requested/Active 分离；所有失败可回退且日志可诊断 | 冻结（rev4） |
| D5 | RR 只允许 `BeforePost`；DOF 后置；UI 后置；关闭 TAA/其他 AA；不使用 DRS 动态变化 | 冻结（rev4） |
| D6 | MVP 反射引导走 `SpecularHitDistance` + 矩阵；`SpecularMotionVectors` 后置；RTR 先支持 Performance 路径；Quality RTR 无 hit-distance 时该相机 RR unavailable | 冻结（rev4） |
| D7 | 透明保留在 noisy color + `ColorBeforeTransparency`；不拆 `TransparencyLayer` | 冻结（rev4，MVP） |
| D8 | Guide 覆盖顺序：Deferred 解包优先，Forward 用 MRT/guide pass；特殊材质诚实列缺口 | 冻结（rev4，MVP） |
| D9 | RR preset 初值使用 `eDefault`，最终值按 §8.1 在 B2 以锁定 SDK header/dev overlay 确认；不引入 A–C；不据 F latest 断言支持所有 optional guides | **开放验证项（B2）** |
| D10 | 曝光域映射按 §8.1/§5.5：R5a 冻结注入边界颜色域与 `preExposure/exposureScale` 映射，C5 消费，R5b 集成后验证；不确定帧走经典 fallback | **开放验证项（R5a/R5b）** |
| D11 | XR/Android/Vulkan/Path Tracing/次级相机不支持 RR（回退） | 冻结（rev4，MVP） |
| D12 | 子代理不跑 Unity；集成者跑 Barrier；Dev DLL 不入发布 | 冻结（rev4） |

---

## 12. 主要风险与未决问题

| 风险 | 影响 | 缓解/验证 |
|---|---|---|
| `slInit` 必须早于 DXGI/D3D12，而 Unity 先建 device | 可能阻塞整个接入 | N0 首先 spike 三种初始化路径；失败则停止并重评，不假跑 |
| NGX App ID / 审批状态未确认 | 直接阻塞 `slInit`/NGX 初始化与 RR 可用性 | W0.5（N0 前）由 owner 提供有效 App ID/审批状态并记入 `validation/B0/Environment.md`；缺失/未获批时 N0 停止、RR 按 `Unsupported` 回退经典路径 |
| Unity 不暴露托管 `ID3D12GraphicsCommandList` | Native evaluate 无法插入正确命令流 | N0 验证原生事件/Unity D3D12 接口；不通过不改主链 |
| Native 资源指针/生命周期与 RenderGraph 瞬时缓冲冲突 | 崩溃/黑帧/花屏 | 持久 `RTHandle` + Import/copy；标签生命周期严格校验；flush 后再释放 |
| HDRP guide 覆盖不全（Forward/特殊材质/透明/SSS） | RR 糊/鬼影/错误去噪 | Guide debug views + renderable inventory + 分阶段覆盖；未覆盖时回退/日志，不静默 |
| PerceptualRoughness vs LinearRoughness / spec albedo 参数 | 反射/粗糙度错误 | 公式已按 C-RT-06 冻结；G1 固定测试向量验证，B2 overlay 复核；不匹配按 C-RT-06 变更流程 |
| preExposure/ApplyExposure/auto exposure 历史域不一致 | 闪烁/亮度漂移 | 固定/自动曝光场景专项测试；必要时调整 pass 顺序/参数并回填 |
| Jitter 符号/单位、MV 是否含 jitter、mvecScale 错 | 拖影/重影/严重模糊 | C-JIT-01 已冻结 `jitterOffset`/`mvecScale`/`motionVectorsJittered` 值；dev overlay/pan 只做验证，失败先改契约；与 SR 负号约定区分 |
| DRS pinned 实现细节/实际分辨率偏差 | RR 反复重建/不支持 | 校验 `actualWidth/Height == optimal`；输出/窗口变化重建并 reset |
| RTR Quality 无法输出 hit distance / transparent RTR | guide 缺失或假数据 | MVP 限制/降级 RTR 路径；禁止用全 0/MAX 假 hit distance 冒充有效 |
| 透明/折射/SSR 积累与 guide 不一致 | 重影/洗掉粒子 | 验证 colorBeforeTransparency + 透明策略；必要时后续拆 TransparencyLayer 或禁用 SSR |
| 采样相关性（blue noise/共享模板/半 res） | RR 质量下降 | 全分辨率迫使 + 采样审计；需要时自定义 hash/sample |
| Preset/Streamline 版本漂移 | 行为不同/构建失败 | 锁定 SDK/头版本，记录版本与许可；B2 核对实际 header/overlay |
| 性能/VRAM（额外 guide/副本/全res RT） | 帧率下降 | 记录 `slDLSSDGetState` 与 guide 显存；优化 copy/pass 仅在验证后做 |
| HDRP 包局部改动升级维护 | 未来合并成本 | 改动集中 partial/helper，不做全管线重构；记录文件清单 |

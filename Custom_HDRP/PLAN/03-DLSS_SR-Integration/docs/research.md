# 03 · DLSS-SR Streamline 迁移研究与引用

**研究基线：`f3e1531a45be39b58d48aee0eae16d368190e2f8`。**  
**复核时 HEAD：`cf19a6dcd001dae6b62a72c6abe2cae725e15d60`；相对基线仅 `PLAN/02-DLSS_RR-Integration/validation/B2/RunSummary.md` 增加 12 行隔离展示记录，RR B2 仍 NOT PASSED。**  
本文件只记录第三方出处、版本差异、仓库源码事实和需要实测确认的开放项。SR 迁移契约以同目录 `DESIGN.md` 为唯一来源；本文件不重新定义 `SR-*` 的数值、顺序或成功判据。

---

## 1. 研究问题

1. Streamline `kFeatureDLSS` 能否在不改变 RR `kFeatureDLSS_RR` 契约的前提下复用现有 native bridge？
2. NVUnityPlugin 目前替 HDRP SR 负责了哪些功能，迁移时哪些必须由项目接管？
3. HDRP 14.0.12 的 SR 调用点、DRS、PostProcess、XR、UI 和 debug view 的隐式依赖在哪里？
4. SR 与 RR 如何共用 session/device/queue/lifecycle，但保持 options/resources/history/bypass 分离？
5. Editor/Player/Present/resize 的 Streamline 限制如何影响 SR 生产 gate？
6. 需要哪些第三方资料、SDK 头文件、官方说明和本地源码证据来支撑设计？

---

## 2. 第三方资料目录

### 2.1 NVIDIA Streamline

| 资料 | 重点 | 使用位置 |
|---|---|---|
| [NVIDIA-RTX/Streamline](https://github.com/NVIDIA-RTX/Streamline) | Streamline 2.14.16 仓库、README、General Programming Guide/feature programming guide 入口、版本和构建说明 | Native session、feature load、manual hooking、发布/签名边界 |
| [Streamline releases](https://github.com/NVIDIA-RTX/Streamline/releases) | 官方 release zip、预构建 DLL、版本产物和发布包 | SDK/runtime staging、production/development binary 分离 |
| Streamline 仓库 `include/`、`docs/`、`source/` | `sl.h`、`sl_core_types.h`、`sl_dlss.h`、`sl_dlss_d.h`、`sl_consts.h`、programming guide 和 sample plugin | 需要以锁定 SDK checkout 的具体文件/哈希作为实现时权威；GitHub 页面只作公开出处 |
| Streamline README 的安全说明 | production build 使用要求、签名 DLL/自有签名校验、SDK binary 不默认随源码仓库提供 | `SR-INIT-01`、C-ENV-01 联动、打包 barrier |

Streamline 官方仓库明确将自身定位为跨 IHV 的集成框架，并提供应用接入 SDK；同时说明 release 产物中的 feature DLL 与 Streamline DLL 不一定随 GitHub 源码仓库提供，应用需要使用相应 release artifact。具体 API 字段必须以项目锁定的 `2.14.16` headers 为准，不能只按最新 main 分支推断。

### 2.2 NVIDIA DLSS

| 资料 | 重点 | 使用位置 |
|---|---|---|
| [NVIDIA/DLSS](https://github.com/NVIDIA/DLSS) | NVIDIA DLSS SDK 公共仓库、release/sample 文档入口 | SR feature/SDK 版本背景 |
| NVIDIA DLSS release 包中的 include/lib/doc | DLSS SR API、options、optimal settings 和示例 | 必须以锁定 SDK 文件做 ABI review |
| Streamline DLSS plugin headers | `sl::DLSSOptions`、`slDLSSGetOptimalSettings`、`kFeatureDLSS` feature function | SR native adapter |
| Streamline DLSS-D headers | `DLSSDOptions`、RR feature API | 仅作为既有 RR 参考，SR 不复制其 guide contract |

### 2.3 Unity/HDRP 官方资料

| 资料 | 重点 | 使用位置 |
|---|---|---|
| [Unity Deep Learning Super Sampling](https://docs.unity.cn/ja/2023.2/Manual/deep-learning-super-sampling.html) | Unity DLSS 框架由 Unity Core 提供，HDRP 使用它实现 DLSS | NVUnityPlugin baseline 的外部描述 |
| [HDRP Dynamic Resolution](https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@15.0/manual/Dynamic-Resolution.html) | HDRP dynamic resolution、upscale filter、DLSS 作为 HDRP advanced upscaler 的配置背景 | SR DRS/injection point 对照 |
| Unity `NVIDIA.DLSSCommandExecutionData` API | 旧插件 sharpness、jitter/MV/执行数据的公开 API 描述 | baseline 字段和迁移差异 |
| Unity HDRP 14.0.12 内嵌源码 | 本项目 `Packages/com.unity.render-pipelines.high-definition@14.0.12` | 设计的主要事实来源，优先级高于其他版本文档 |

### 2.4 许可、部署和安全

- Streamline 仓库的 license/third-party notices 和具体 SDK release license 必须由 owner 审核；本任务不把第三方 DLL/SDK 源码复制进 Git。
- development DLL、temporary App ID、local staging 和 production signed set 必须分开记录，不能将开发通过结果写成发布支持结论。
- Native bridge 的签名/SHA 校验是安全边界，不是可选调试逻辑。

---

## 3. 本地源码事实

### 3.1 现有 HDRP SR 实现

| 文件/位置 | 事实 | 迁移影响 |
|---|---|---|
| `Packages/.../Runtime/RenderPipeline/RenderPass/DLSSPass.cs` | `Features` 已有 `superResolution` 与 `rayReconstruction` 字段；`Create` 固定 RR=false，仅在 `ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE` 下创建 SR；constructor 只取已有 NVIDIA device 并创建 `CommandBuffer`；`BeginFrame/SetupDRSScaling/Render` 受宏控制 | facade 可保留；backend 需要分离；device 创建/获取在 `DLSSPass.SR.cs` 的 `SetupSuperResolution` |
| `DLSSPass.cs:13-104` | SR 资源 helper 只有 source/output/depth/MV/biasColorMask，XR single-pass 会创建临时 per-view texture | SR resource descriptor 必须扩展 native 语义，但保留 helper 结构 |
| `DLSSPass.SR.cs:9-41` | `SetupSuperResolution` 依赖 `NVUnityPlugin.IsLoaded`、设备版本、NVIDIA vendor 和 `GraphicsDeviceFeature.DLSS`，并创建/获取 `NVIDIA.GraphicsDevice` | capability 改到 Streamline SR service；不在 Streamline facade 创建 NVIDIA device |
| `Packages/manifest.json` | 当前未声明 NVIDIA 模块；NVUnityPlugin 是条件编译源码依赖，现有 SR baseline 需在隔离副本/配置中安装并封存后才可复跑 | B0 必须封存可复跑 baseline；不得把旧证据当作 Streamline 对照通过 |
| `DLSSPass.SR.cs:132-216` | `ViewState` 持有 `NVIDIA.DLSSContext`、创建/销毁 `DLSSCommandInitializationData`，质量/输出尺寸变化会 recreate | 迁移为 SR viewport lifecycle，不改 RR backend |
| `DLSSPass.SR.cs:223-258` | 旧插件 execution 写入 sharpness、MV scale、subrect、jitter、preExposure、invert flags 和 texture table | 作为 baseline mapping；Streamline constants 需要独立验证 |
| `DLSSPass.SR.cs:278-373` | `SRCameraState` 维护 camera views、XR copy、per-view execution | SR Streamline 要保留同等行为或显式降级 |
| `DLSSPass.SR.cs:413-451` | `GetOptimalSettings` 驱动 DRS min/max 和 `ScaleFn` | 替换为 Streamline SR optimal settings |
| `DLSSPass.SR.cs:453-508` | `BeginFrame` 维护过期 camera；Render 组装 quality/input/output/jitter/reset | 资源 frame ticket 由 runtime/native shared queue 接管 |

### 3.2 HDRP SR 调用点

| 文件/位置 | 事实 | 迁移影响 |
|---|---|---|
| `HDRenderPipeline.cs:783-795` | `SetupDLSSFeature` 通过 `DLSSPass.SetupFeature` 激活 `DLSSDetected` | 改为 Streamline SR support，不引入 RR capability 误判 |
| `HDRenderPipeline.cs:1285-1307` | `cameraCanRenderDLSS` 取决于 DRS、asset/camera 设置和 `DLSSDetected`，再调用 `SetupDRSScaling` | 保留外部逻辑，换 backend |
| `HDRenderPipeline.cs:2414-2434` | RR final preflight 在 Resize 后执行，随后 `ApplyRRPreflight`；当前 RR 候选限制为 `WindowsEditor && D3D12` 的主 Game 相机，`DLSSPass.Create` 固定 RR=false，`DLSSPass.RR.cs` 仅上报 `NotSubmitted`，公开 callback/submit 未接通 | SR 不插入 RR preflight；必须确保 RR candidate 不误跑 SR；不能假设 RR active 已可用 |
| `HDCamera.cs:768-834` | RR candidate/active 与 SR 状态互斥；`UpsampleSyncPoint` 对 RR 固定 BeforePost，对 SR 使用 asset injection point | 这是双路径裁决的关键事实 |
| `HDRenderPipeline.PostProcess.cs:479-616` | post 顺序含 StopNaNs、DynamicExposure、BeforePost DLSS、DoF、AfterDoF DLSS、AfterPost DLSS、FinalPass | SR 接入点保留；RR 顺序服从 PLAN/02 |
| `HDRenderPipeline.PostProcess.cs:640-665` | RR candidate 但未 active 时运行 BeforePost spatial fallback，并切 resolution group | RR fallback 不能被 SR backend 误消费 |
| `HDRenderPipeline.PostProcess.cs:744-791` | `DoDLSSPasses` 组织注入点；`DoDLSSPass` 在声明阶段登记 source/output/depth/MV，保存 reset、preExposure 和句柄，`SetRenderFunc` 执行时调用 `GetCameraResources` 并经 facade `Render` 录制 | 区分声明和执行；新后端的实际交接与消费边界以 `SR-HDRP-01` 为准 |
| `HDRenderPipeline.PostProcess.cs:5199` | `FinalPass` 对 DLSS 路由/active 布尔值做跳过额外 spatial upsample 的判断；该判断不是 SDK evaluate 成功结果 | Streamline SR 必须区分选择/已录制/同帧输出有效/GPU 完成，仅输出有效时跳过 |

### 3.3 NVUnityPlugin 隐式依赖

| 文件 | 依赖 |
|---|---|
| `Editor/RenderPipeline/Camera/HDCameraUI.Rendering.Drawers.cs` | `UnityEngine.NVIDIA.DLSSQuality` enum、DLSS camera fields、检测提示 |
| `Editor/RenderPipeline/HDRenderPipelineUI.cs` | Asset DLSS enable/quality/injection/optimal/sharpness UI，宏 `ENABLE_NVIDIA_MODULE` |
| `Editor/RenderPipeline/Settings/HDRenderPipelineGlobalSettingsUI.Drawers.cs` | 旧 DLSS Project ID/custom ID UI |
| `Editor/RenderPipeline/Settings/RenderPipelineSettingsUtilities.cs` | DLSS keyword 过滤；退役审计必须包含此隐式依赖 |
| `Runtime/Debug/NVIDIADebugView.cs` | `NVIDIA.GraphicsDevice`、`NVUnityPlugin.IsLoaded`、NGX/插件版本 debug view |
| `Runtime/Debug/DebugDisplay.cs` | `UnityEngine.NVIDIA.DebugView` 注册和更新 |
| `Runtime/Unity.RenderPipelines.HighDefinition.Runtime.asmdef` | `ENABLE_NVIDIA_MODULE` define |
| `Editor/Unity.RenderPipelines.HighDefinition.Editor.asmdef` | `ENABLE_NVIDIA_MODULE` define |
| `Core/Unity.RenderPipelines.Core.Runtime.asmdef` | NVIDIA module define和全局动态分辨率注释/字段关联 |

### 3.4 现有 RR native/runtime 可复用事实

| 文件 | 可复用部分 | SR 不能直接复用的部分 |
|---|---|---|
| `Assets/Plugins/Glx.DLSSRR/Native/GlxDLSSRR.cpp` | trusted loader、session、D3D12 device binding、LUID、support query、command-state restore、queue/lifecycle primitives | `feature=kFeatureDLSS_RR`、DLSSD options、RR tags、RR frame descriptor |
| `Assets/Plugins/Glx.DLSSRR/Native/GlxDLSSRR.h` | POD ABI 风格、result/outcome、resource descriptor/lifetime、render event ticket 形状 | 不得给 `GlxRRFrameDesc` 追加 SR 字段；SR 用新 ABI |
| `Assets/Plugins/Glx.DLSSRR/Runtime/NativeRR.cs` | Pack=8 mapping、P/Invoke 风格、convert/validation pattern | RR naming/semantic 不能成为 SR resource schema |
| `DLSSRRRuntimeService.cs` | support state、revision、fault latch、retry、camera snapshot、logging | RR coverage/preflight/profile 不能套到 SR |
| `DlssRRSubmissions.cs` | ticket pending/result/failure ownership | SR ticket 要有 feature namespace 和 SR resource count |
| `DlssRRContracts.cs` | mode/active/availability/outcome enum 形状；已有 `SuperResolution` 枚举值 | SR-specific options/resource/viewport descriptor 需独立 DTO |
| `RRGuideResources.cs`、`RRInputCapture.cs` | resource lease/generation/fence 习惯 | RR guide producer、coverage 和 guide default 不属于 SR |

**现状边界（勘误）：** RR 当前是可复用的隔离原生队列/生命周期基础设施，不是已接通的生产后端：普通构建公开业务 callback 为空、submit 未接通，HDRP RR 仅 preflight 且限制 Windows D3D12 Editor 主 Game 相机，RR B2 仍 NOT PASSED。SR 可独立实现 fake/模拟路径，但不得以“RR 已经可用”为前提，也不得修改 RR gate 让 SR 联调变绿。

### 3.5 当前状态与限制事实

- 迁移基线 `f3e1531`；复核时 HEAD `cf19a6d`，二者之间仅 `PLAN/02` 的 B2 `RunSummary.md` 增加 12 行隔离展示记录；当前工作区另有用户未提交的 `ProjectSettings/ProjectSettings.asset`、`QualitySettings.asset` 修改，本任务不触碰。
- 当前 `Packages/manifest.json` 未声明 NVIDIA 模块；NVUnityPlugin 是条件源码依赖。现有 `B1SR`/`W2SRFallback` 是 NVUnityPlugin baseline 测试，不等于 Streamline SR 失败回退；`Tests/PlayMode/WP-V/CameraRegressionTests.cs` 的 `RequireSRContext` 通过反射读旧 `DLSSContext`，backend 切换后会失效。
- 本目录只创建/修订四份文档；RR 现有 native/Runtime/ticket/lifecycle 隔离证据可复用，但生产 SR backend、Streamline SR feature 和最终宿主/Player gates 不能由本文件假设通过。
- Unity Editor/Player 的宿主/Present 证据必须分开统计；隔离 synthetic evaluate、经授权的隔离 HDRP 对照、生产 active 三种范围分别标记。

---

## 4. 关键技术差异和迁移判断

### 4.1 NVUnityPlugin 到 Streamline

| 旧插件能力 | Streamline 迁移责任 |
|---|---|
| `GraphicsDevice` 创建与 DLSS capability | shared session + `kFeatureDLSS` support query |
| `DLSSContext` 生命周期 | SR viewport create/allocate/release/rebuild |
| `GetOptimalSettings` | `slDLSSGetOptimalSettings` adapter + DRS integration |
| Unity `Texture` table | native resource descriptor + Streamline tags |
| command buffer execute | render-event/native command-list evaluate |
| flags/sharpness/exposure | `DLSSOptions` + `sl::Constants` + 曝光 tag 契约；锁定 SDK `sharpness` 已 deprecated（`SR_DEPRECATED_SHARPENING`），`useAutoExposure`/`kBufferTypeExposure` 缺失时自动曝光行为需实测；preset 默认 J/K/L/M，E/F deprecated |
| context reset | frame reset/revision/history policy（范围内尺寸复用与越界重建的 reset 分别实测） |
| plugin 内部 fallback/错误 | explicit SR fallback copy + outcome/fault latch |
| XR copy | retain HDRP helper or per-view SR viewport policy |
| NVIDIA debug view | Streamline status/diagnostic UI |

### 4.2 SR 与 RR 的共享点/分离点

**共享：** session、device、trusted loader、native queue、host callback、resource generation、fence/receipt、state restoration、binary staging、logs。  
**分离：** feature ID、options、quality/preset mapping、resource semantic、guide set、preflight、DRS policy、injection point、history、fallback source、evidence matrix。

### 4.3 需要真机确认的开放问题

1. Streamline 2.14.16 的 `sl::DLSSOptions` 实际字段与当前 SR sharpness/exposure 语义并非一一对应：`sharpness` 已 deprecated；`useAutoExposure`、`preExposure`、`kBufferTypeExposure` 的组合需实测（未绑定 Exposure tag 时即使 `useAutoExposure=false` 也进入自动曝光模式）；旧 `BiasColorMask` 是否等价于 `kBufferTypeBiasCurrentColorHint`、其极性和范围需实测。
2. HDRP MV 存储单位、Y 方向和 `motionVectorsJittered` 在 Streamline SR path 的最终映射。
3. HDRP color/depth/MV 的底层 typeless resource、逻辑 view 和 Streamline tag format 的兼容性；锁定 SDK 指南声明管理资源状态，但项目仍需验证实际录制状态/恢复。
4. SR 动态 input resize 时，锁定 SDK 要求为每个 tagged resource 传实际 extent；范围内尺寸是否允许安全 update，还是必须 viewport release/create，需按 SDK/实测证据决定（默认保守 rebuild）。
5. Unity Editor 是否存在可被 owner 批准的 `presentCommon`/frame bookkeeping path；若没有，Editor 仅保留 diagnostic/isolated scope，Player 作为 production gate；Editor `GetSwapChain()` 为空、Player getter 不等于 `presentCommon`。
6. Streamline SR 的 XR/multi-view 支持和 Unity XR 临时 copy 的性能/资源状态要求。
7. SR evaluate 失败时 SDK/Streamline 是否改变 output resource；fallback 必须以实际读回而不是返回码猜测，并区分状态安全（全输出尺寸 fallback）、录制前拒绝（Classic）和交接未知/不可恢复（停消费、不承诺写出）。

---

## 5. 研究结论

1. **可行性**：SR 迁移不需要改成 RR；Streamline `kFeatureDLSS` 可以作为独立 feature adapter 接入现有 shared bridge。
2. **主要风险不在算法 API，而在 host/command/resource/lifecycle**：NVUnityPlugin 过去隐藏的 DRS、XR、资源状态、jitter/MV、fallback 和 debug 行为都需要显式契约；Present 门还必须区分 B2 隔离、B3 诊断/隔离对照和生产宿主准入（Editor/Player 分开）。
3. **最安全的路径**：保留 `glx_rr_*` 和 RR backend，新增 `glx_sr_*`/SR service/`DLSSSRViewBackend`，先 synthetic/fake，再 HDRP SR，再联合 SR/RR，最后退役 baseline。
4. **不能做的捷径**：复制 RR frame descriptor、直接改 RR ABI、在同一 session 两次 `slInit`、把 RR 的 fixed-resolution/BeforePost/bypass 规则套给 SR、用 SR success 替代 RR 回归、先删 NVUnityPlugin 再补 Streamline。
5. **第三方资料优先级**：锁定 SDK 的 headers/Program Guide > Streamline release/runtime diagnostics > Unity 公开文档 > 旧插件行为推断。源码和实测优先于跨版本文档。

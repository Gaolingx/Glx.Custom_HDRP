# 02 · DLSS-RR Integration：交接与状态入口

**状态（2026-12-21 rev2）：针对复核清单修订四份计划文档；本次修订尚待 B0 签收，未修改 HDRP、Native、Runtime 或 UI 产品代码。** D9 preset 与 D10 exposure map 仍是有 owner/验收标准的开放验证项。签收后执行 W0.5 Contracts/测试骨架与 N0 spike 准备；集成者在 Unity 环境执行 N0，通过后才允许 N1/RR Native 实现。

| 阅读顺序 | 内容归属 |
|---|---|
| [DESIGN.md](DESIGN.md) | 最终设计：五条解耦子系统（Native Plugin / HDRP Bypass / 双模式 DLSSPass / Guide 契约 / Runtime+UI）、渲染顺序、状态机、Hard Gates |
| [research.md](research.md) | 第三方引用与可复查证据：Streamline 文档/头文件、RTX UI 指南、HDRP 源码行号、Unity API、UI/许可结论与待复核项 |
| [todolist.md](todolist.md) | 任务拆分（N/C/B/G/R/V）、并行波次、Barrier B0-B4、文件所有权、验证矩阵、停止条件 |
| **本文** | 当前状态、已冻结/待确认决策、如何继续、开放风险、验收台账、变更记录 |

---

## 1. 当前结论（TL;DR）

- **可行，但必须走最小侵入的混合管线改造**：不把 HDRP 改成 Path Tracer，不重写整条 HDRP；实现“旁路经典光追降噪 + 合成当前帧 noisy HDR color + 补齐 guides/常量/历史契约 + 在 `BeforePost` 执行 Streamline `kFeatureDLSS_RR`”。
- **现有 `DLSSPass` 不能直接跑 RR**：它绑定 NVIDIA Unity 插件（`NVIDIA.GraphicsDevice` / `NVIDIA.DLSSContext` / `DLSSTextureTable` / `ExecuteDLSS`），只支持 SR；RR 需要 Streamline native D3D12 桥和一整套新 guides。允许改 `DLSSPass` 做 SR/RR 双模式时，共用 HDRP 侧的门面/生命周期/RenderGraph/注入/清理框架，**不共用 SR 的 feature/context/options/tag/evaluate 路径**。
- **最大前置风险**：Streamline 文档要求 `slInit` 尽可能早于 DXGI/D3D12 API，且需要原生 `ID3D12GraphicsCommandList`；Unity 在脚本前已创建设备并隐藏原生 command list。必须先用 **N0 spike** 验证可行的初始化时机/命令列表入口；如果验证不通过，RR 集成阻塞，不能靠猜测硬写。
- **第二风险是 Guide 契约**：HDRP 的 GBuffer/NormalBuffer/Forward/透明/SSS/RTSSS/RTR hit distance 与 RR 要求并非一一对应；必须补齐 `albedo/specular albedo/normal+linear roughness/depth/MV/colorBeforeTransparency/SSS guide/spec hit distance`，天空清默认值，guide 干净且当前帧一致。当前可见材质/内容必须先通过 `RRGuideCoverageReport` preflight；未知/未覆盖类别 fail closed，不能假装 Active。
- **失败时序已冻结**：early gate 只确定 eligibility/target；Resize 后、RenderGraph bypass 前 final preflight 通过才写本帧 ActiveMode；失败走经典路径。evaluate 失败时 Native 在同一 event 中以独立 `fallbackColor` 覆盖 `rrOutput`，本帧有效但带噪，下一帧恢复经典并 reset；copy state/order 需经 N0/N3 D3D12 validation。PostProcess disabled 时 preflight 拒绝 RR。
- **MVP 范围边界明确**：Windows D3D12 + NVIDIA RTX、Editor PlayMode + Windows Player、主游戏相机、Deferred Lit/基础 Forward、RTR Performance hit-distance 路径、透明走 `ColorBeforeTransparency`、DOF 后置；XR/Android/Vulkan/Path Tracing/次级视角/TransparencyLayer/DOF guide/Spec MV/Quality RTR hit distance 后置或回退。SR 保留现有路径，不迁移 Streamline。

---

## 2. 已冻结/待确认决策（详见 DESIGN §11）

| 编号 | 决策 | 状态 |
|---|---|---|
| D1 | 混合管线旁路 + 统一 noisy HDR + guide 契约；不改纯 Path Tracer、不重写 HDRP | rev2 待 B0 签收 |
| D2 | RR 仅走 Streamline `kFeatureDLSS_RR`；第一阶段 SR 保持现有 NVIDIA 插件，不迁移 | rev2 待 B0 签收 |
| D3 | 依赖反转：HDRP 只依赖 `Glx.DLSSRR.Contracts`；Native 封装在 `Glx.DLSSRR.Native` + `Glx.DLSSRR.Runtime` | rev2 待 B0 签收 |
| D4 | RequestedMode / ActiveMode / Availability 三字段；early gate 不设 ActiveMode；Resize 后 final preflight 决定本帧 ActiveMode；失败 reason/code 保留；evaluate 失败 fallbackColor 覆盖 rrOutput，copy state/order 经 D3D12 validation | rev2 待 B0 签收 |
| D5 | RR 只允许 `BeforePost`；DOF 后置；UI 后置；关闭 TAA/其他 AA/TAAU；使用固定 per-camera 输入尺寸，不允许动态变化、不改 global DRS asset | rev2 待 B0 签收 |
| D6 | MVP 反射走 `SpecularHitDistance` + 矩阵；Spec MV 后置；RTR 先支持 Performance 路径；Quality RTR 无 hit-distance 时该 camera RR unavailable，不自动降低 RTR quality | rev2 待 B0 签收 |
| D7 | 透明保留在 noisy color + `ColorBeforeTransparency`；MVP 不拆 TransparencyLayer | W0 建议冻结 |
| D8 | Guide 覆盖：Deferred 解包优先，Forward MRT/guide pass；特殊材质按覆盖清单，未覆盖诚实记录/回退 | W0 建议冻结 |
| D9 | RR preset 初值暂用 `eDefault`；按锁定 SDK/header/dev overlay 决定最终值。DOF 不用 guide；不能据 F latest 断言 F 支持所有 optional guides | **B2 实测/版本确认** |
| D10 | `DynamicExposurePass` reset 可能变换 RR 注入边界颜色；R5a 先冻结颜色域映射，C5 消费，R5b 集成后验证；不确定帧走经典 fallback | **R5a/R5b** |
| D11 | XR/Android/Vulkan/Path Tracing/次级相机不支持 RR，回退经典 | W0 建议冻结 |
| D12 | 子代理不启动 Unity；集成者独占 Unity/Barrier/证据；Dev DLL 不发布 | W0 建议冻结 |

---

## 3. 仓库当前状态（交接必须知道的锚点）

- **本次已修改/创建**：
  - `Custom_HDRP/PLAN/02-DLSS_RR-Integration/docs/DESIGN.md`
  - `Custom_HDRP/PLAN/02-DLSS_RR-Integration/docs/research.md`
  - `Custom_HDRP/PLAN/02-DLSS_RR-Integration/docs/todolist.md`
  - `Custom_HDRP/PLAN/02-DLSS_RR-Integration/docs/HANDOFF.md`
  - 附件已有：`docs/chat/HDRP各信号降噪器为何独立运行.md`
  - 目录中未创建 `validation/`（按 B0/W0.5 后创建）；当前没有产品实现或验证证据文件。
- **未修改**：HDRP 包源码、`Assets/Plugins`、`Packages/manifest.json`、`ProjectSettings`、场景/资产/第三方插件均未动。
- **环境**：Unity `2022.3.62f1`（`ProjectSettings/ProjectVersion.txt` 提交 `4af31df58517`）；HDRP/Core `14.0.12` 内嵌包；Linear；uGUI 1.0.0 + TMP 3.0.7；Test Framework 通过开发包可用。
- **现有 DLSS**：HDRP `DLSSPass.cs` 是 SR-only，依赖 `ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE`、`NVIDIA.NVUnityPlugin`、`GraphDevice`、`DLSSContext`；项目当前**没有** Streamline SDK/插件源码或 DLL（仅 `Library/ShaderCache` 有 DLSS 缓存文件），需要后续引入/锁定版本并在 Runtime/Player 配置插件目录。
- **现有参考实现（不要破坏）**：`PLAN/01-GraphicsDebugConsole/docs/*` 与 `Assets/Plugins/Glx.GraphicsDebugConsole/**`（UGUI/TMP 调试台，仅作为可选 RR 调试 UI 参考/宿主）；`Assets/ThirdParty/UnityIngameDebugConsole/**` 与本任务无关，不修改。
- **Git**：当前分支 `main`；已提交的计划文档基线为 `558cd19 docs(dlss-rr): freeze integration plan and validation flow`，当前 HEAD 曾追加聊天附件提交 `0efbcfc docs(dlss-rr): include denoiser architecture discussion`；本次 rev2 文档修订尚未提交。

---

## 4. 关键设计/实现锚点（给下一次会话）

### 4.1 HDRP 源码地图

所有路径相对于 `Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/`：

- 现有双模式改造入口：`RenderPipeline/RenderPass/DLSSPass.cs`（LS 136 `SetupFeature`；LS 289 `ViewState`；LS 337 `UpdateViewState`；LS 380 `SubmitDlssCommands`；LS 435 `CameraState`；LS 612 `InternalNVIDIASetupDRSScaling`；LS 657 `InternalNVIDIABeginFrame`；LS 687 `InternalNVIDIARender`）。
- PostProcess 注入：`RenderPipeline/HDRenderPipeline.PostProcess.cs`（LS 522 StopNaNs、524 DynamicExposure、526 BeforePost DLSS、550 DoF、552 AfterDoF DLSS、561 MotionBlur、600-605 AfterPost、708 DoDLSSPasses、720 DoDLSSPass）。
- 相机/门控：`RenderPipeline/HDRenderPipeline.cs`（LS 1215-1237 DLSS setup/DRS、2050-2093 DRS 每相机、2517 强制关 AA）；`RenderPipeline/Camera/HDCamera.cs`（LS 766 `IsDLSSEnabled`、807 `RequiresCameraJitter`、1872-1899 jitter 生成/写入）；`RenderPipeline/Camera/HDAdditionalCameraData.cs`（376-403 DLSS 字段）。
- 光追/旁路：
  - `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingAmbientOcclusion.cs`（47 RenderRTAO、169 DenoiseAO）。
  - `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingIndirectDiffuse.cs`（277 Performance、460 Quality Denoise、479 DenoiseRTGI）。
  - `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingReflection.cs`（408 Performance、593 Quality、614 DenoiseReflection；219 AdjustWeightRTR、298 UpscaleRTR）。
  - `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingSubsurfaceScattering.cs`（203-219 `DenoiseRTSSS`；301-316 `Trace -> Denoise -> Combine`，RR active 时跳 temporal denoise）。
  - `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingDeferredLightLoop.cs`（271 distanceBuffer R32F、342/390 绑定 `_RaytracingDistanceBuffer`）；`RaytracingDeferred.compute:53,82`；`RayMarching.compute:58,77,133`。
  - `Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsDirectional.cs`（33/246-253）；`HDRenderPipeline.ScreenSpaceShadowsPunctual.cs`（41/283-291）。
  - `RenderPipeline/Raytracing/HDRaytracingManager.cs:787` `RayTracingHalfResAllowed`。
  - `Lighting/ScreenSpaceLighting/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs:392-465`（DenoiseSSGI/Upscale）；`HDRenderPipeline.LightLoop.cs:1181-1385`（SSR accumulation）。
- 引导来源：`Material/NormalBuffer.hlsl:20-44`（octahedral+perceptualRoughness）；`Material/Lit/Lit.hlsl:488-555,640-690,780-905`（GBuffer Layout/Encode/Decode）；`HDRenderPipeline.LightLoop.cs:10-53`（LightingBuffers 分离绑定）；`HDRenderPipeline.RenderGraph.cs:150-230,320`（渲染顺序）；`HDRenderPipeline.SubsurfaceScattering.cs:125,288`。
- 现有 `DLSSPass` 资源 helper：`DLSSPass.cs:13-104`（ViewResourceHandles/CreateCameraResources 等，仅 5 个 SR 输入）。

### 4.2 外部/第三方锚点

- Streamline 文档/头文件快照在研究环境 `/tmp/streamline_docs/`（非仓库持久文件）：`rr.md`（版本 2.14.16）、`main.md`、`hook.md`、`sl_core_types.h`、`sl_consts.h`、`sl_dlss_d.h`、`dlss_dEntry.cpp`、`dlss_d.json`、`rr_checklist.md`、`rr_validation.md`、`rr_skill.md`、`dlss_rr_integration.pdf/txt`；详细引用见 `research.md §1`。
- `research.md §7` 列出了所有实施前必须复核项及所属 Barrier；开工前先看该表，不要假设已解决。

---

## 5. 如何继续（下一次会话直接执行）

### 5.1 B0 文档基线（本次复核已完成）

1. rev2 已按复核清单修订执行依赖、PostProcess 门控、两阶段 preflight、service/backend 边界、coverage owner、资源 descriptor 和状态台账；仍待 B0 owner 签收。
2. D9 preset 与 D10 exposure mapping 仍为明确开放验证项，有 owner/task/acceptance；实现不能自行猜。
3. Streamline SDK 路径/实际版本/许可仍需在 W0.5 确认；不要把 SDK 全量/Dev DLL 直接提交。
4. Unity executable/project path、batch test commands、D3D12 RTX GPU/driver 尚待 W0.5 写入 `validation/B0/Environment.md`。

### 5.2 第二步：W0.5 骨架（集成者，不能交给并行子代理抢）

按 `todolist.md §3.1` 创建：

- C0 Contracts：`RequestedMode / ActiveMode / Availability` 三字段、failure code/reason、`IDlssRRRuntimeService`/`IDlssRRBackend`、viewport/frame/resource DTO；HDRP 只引用 Contracts。
- `Runtime/Glx.DLSSRR.Runtime.asmdef`（WP-R owns managed P/Invoke/service）、Native 目录（WP-N owns C++ ABI/queue）、项目侧 EditMode/PlayMode test asmdef、Shared Fakes；HDRP Runtime.Tests asmdef 已存在，在其 `Tests/Runtime/RayTracingRR/<WP>/` 增测试，不建重复 asmdef。
- HDRP new partial/guide 文件骨架；HDRP Runtime asmdef 的 Contracts reference 由集成者独占；创建/复用 Windows Player build entrypoint。
- 记录 exact Unity executable/project path、EditMode/PlayMode filter/XML/log commands、Windows build target、RTX GPU/driver、Streamline SDK version/path 到 B0 Environment。
- 下发 W1 brief：WP-N 只准备 N0，集成者跑 Unity N0；N0 pass 后 WP-N 才做 N1；WP-C（C1/C2）、WP-B（B1-B5/B8）、WP-G（G0/G1/G3a）、WP-R（R0/R1a/R2a/R5a）、WP-V（V0）。G3b、R1b/R2b 与 Native 实接放 W2；所有子代理不启动 Unity，不直接写 `PLAN/**`；Unity/Barrier/证据归档由集成者执行。

### 5.3 第一轮需要做的事情（按顺序）

1. **B0 收口**：owner 签收 rev2 的 C0 命名/service facade、owner/文件矩阵、两阶段 preflight、fallback copy、测试/清理规则；基线 `558cd19` 已提交，当前修订签收后再提交。
2. **W0.5 骨架**：建立 Contracts/Runtime/Native/测试目录与 asmdef；给 HDRP Runtime 与现有 Runtime.Tests asmdef 增加 Contracts reference；固定 `validation/B0/Environment.md` 的 Unity batch commands、test filters、XML/log 统计规则、Player build entrypoint；不改渲染行为。
3. **N0 spike preparation + integrator run**：WP-N 准备最小 C++/步骤；集成者在 Unity 2022.3.62f1 D3D12 Editor/Player 验证 `slInit` 时机、device/queue/command list、render event、最小 evaluate/restore；输出 pass/fail Report。N0 fail 时停止 N1/N2/RR Native 主线。
4. **W1 受门控准备**：WP-C（C1/C2）、WP-B（B1-B5/B8）、WP-G（G0/G1/G3a）、WP-R（R0/R1a/R2a/R5a）、WP-V（V0）；N0 pass 后 WP-N 才做 N1。G3a/R1a/R2a 只做 contract/mock，不等待真实 Native。
5. **B1 Barrier**：集成者按 B0 命令跑编译、EditMode、PlayMode mock/SR regression；审阅 N0/N1；仅 B1 通过后启动 W2 Native/real integration。
6. **W2a/W2b**：W2a 并行 Native N2/N3、fake C3、G2/G3b/G4-G8、B6/B7、R2b/R3/R4a/R6a/V1-V4，N2 ABI 就绪后接 R1b；N4 完成后 W2b 才接 C3 real/C4/R4b/R6b（C4→R4b，C3 real→R6b）。
7. **W2.5 顺序**：R5a 已冻结后由 C 接 C5（BeforePost capture/fallback prefill/evaluate callsite），C5 完成后再跑 R5b 曝光验证；不能让 R5/C5 互相等待。
8. **B2/B3**：在 RTX 真机执行真实 RR/guide/motion/coverage/fallback/Player/perf 证据；B3 对 unsupported content 使用 coverage preflight + classic fallback 证据，不把错误 guide capture 算作支持。

任何跨文件改动走文件所有权矩阵；`RaytracingReflection.cs` 由 B4 完成旁路后交接给 G4，`PostProcess.cs` 的 RR callsite 归 C，`RenderGraph.cs`/`SubsurfaceScattering.cs` guide producers 归 G。

### 5.4 Barrier 操作与产物规则（摘要）

- **B0**：事实/接口/owner/测试/cleanup baseline 完成；D9/D10 保持有明确 owner 的开放验证项。
- **B1**：WP ready → 集成者按 `validation/B0/Environment.md` 固定命令跑编译/EditMode/PlayMode/SR regression；N0 已由集成者实测并签收；输出 XML/log/summary。
- **B2**：C5 + R5b 完成后，RTX 真机 Editor PlayMode + dev overlay 真实首帧/多帧验证；满足 Hard Gates 初验；否则修复，不得带病进 B3。
- **B3**：V5-V9 通过；Player 冒烟/coverage preflight/fallback/cleanliness/perf 证据齐全；确认 SR/Classic 回归。
- **B4**：最终代码审查、许可/发布清单、文档回填、产物清理/留存、owner handoff；Phase2 另批。
- WPs 不直接写 `PLAN/**`；向集成者返回报告内容/测试 XML/log/capture metadata，集成者只归档审核后的 canonical evidence 到 `validation/<Barrier>/`。
- Canonical Summary/test XML/选定 log excerpt/压缩截图/metrics CSV 永久留在 validation；大体积 raw logs/videos/RenderDoc dumps/dev overlay 连拍留在项目外或 gitignore staging，并在 Summary 记录路径/大小/hash；B4 后不自动删除外部文件。只清理本任务创建的临时 build/spike output/重复日志，不删除用户已有数据。

---

## 6. 实现时必须牢记的坑（交接提示）

1. **`DLSSPass` 里不要用 `if (isRR)` 把 guide 全塞进 `SubmitDlssCommands`**：`NVIDIA.DLSSContext`/`DLSSTextureTable`/`DlssViewData` 是 SR 专用；RR 应走独立 backend/state，公共部分仅保留 facade/生命周期/RenderGraph/注入/清理。
2. **不要让 RR 与 SR 同时执行**：C5 必须把 `m_DLSSPassEnabled` 扩展到 RR active，绕过 asset `DLSSInjectionPoint` gate 强制 `BeforePost`，跳过 SR bias color mask，并阻止 AfterPost/FinalPass SR upsample；RR-only 环境即使 NVIDIA SR plugin 不可用也须创建 facade。DOF stabilizeCoC 是否适用须按 RR 后 depth 分辨率/对齐验证，不能沿用 SR before-post upsampled-depth 假设。
3. **`UpscaleRTGI` 即使 fullResolution 也在滤波**：RTGI 旁路必须返回 `DeferredLightingRT` 的 `lightingBuffer`，不能只跳过 `DenoiseRTGI`；RTR 旁路跳过 `UpscaleRTR` 和 `DenoiseReflection`，但保留 `AdjustWeightRTR`。
4. **RTAO 旁路只跳 `DenoiseAO`，保留 `ComposeAO`**；Shadow 旁路只在 denoise 条件前加 `!rrActive`，仍写 raw shadow 到 screen-space shadow array；SSGI 如果启用需同样处理。
5. **不要用半分辨率/经典降噪后的结果作为 RR noisy color**：必须 raw trace 信号在 light loop 合成；全res 相对 RR 输入；采样要满足独立样本约束（blue noise/共享模板需 audit）。
6. **Jitter/MV 的符号/单位不要照抄 SR**：现有 SR `jitterX=-taaJitter.x`、`mvScale=-width`、`invertYAxis=1` 是 SR 约定；RR 需传递 unjittered 矩阵 + render-res pixel jitter + 正确 `mvecScale`/`motionVectorsJittered`，用 dev overlay/pan 测试验证。
7. **Guide 默认值与格式**：天空 albedo `(0.5,0.5,0.5)`、spec albedo `(0,0,0)`、normal `(0,0,0)`、roughness `0`、hit distance `FP16_MAX/FP32_MAX`；albedo 必须 linear；NormalRoughness world-space normal + linear roughness（不要传 HDRP perceptualRoughness）；没有 SSS 像素 guide=0。
8. **HDRP normal/GBuffer 不是 RR guide**：`NormalBuffer.hlsl` 是 octahedral+perceptualRoughness；`Lit.hlsl` 的 GBuffer 变体（SSS/anisotropy/iridescence/specular workflow）有不同布局；guide pack 要复用 HDRP 解码语义，Forward/特殊材质需补写。
9. **Spec hit distance 不能永远是 0/MAX/半覆盖**：Performance RTR 的 `_RaytracingDistanceBuffer` 初始 0、命中写长度；需要持久化 + miss/无效→MAX + 覆盖验证；Quality RTR/transparent RTR 没有现成路径，MVP 不能伪造。
10. **透明/SSS/DOF 顺序**：透明留在 color + 同格式 `ColorBeforeTransparency`（顺序在 `RenderTransparency` 前）；SSS 在 RR 前时必须有 SSS guide；DOF 放 RR 之后；TransparentUI 通过 `uiBuffer` 在 FinalPass 后合成，不进 noisy color。
11. **DRS 不是“完全不用”，而是“复用固定缩放但不允许动态变化”**：HDRP 需要以 optimal 输入分辨率渲染后再 RR 放大；确保 `actualWidth/Height` 精确等于 optimal，输出/窗口/模式变化重建+reset；不要把 DRS 变成每帧变化。
12. **曝光域**：`preExposure` 现有 SR clamp [0.35,2] 和 `DynamicExposurePass` 的 ApplyExposure/reset 路径可能影响 history；R5a 先定颜色域映射，R5b 在 C5 后验证；不确定帧走经典 fallback。
13. **RTSSS 不能遗漏**：`RaytracingSubsurfaceScattering.cs` 有独立 temporal `DenoiseRTSSS`；RR active 跳它但保留 Trace/Combine，并纳入 SSS guide coverage。
14. **原生资源/命令列表安全**：RenderGraph transient 不能长期 native tag；MVP 用 persistent `RTHandle` + Import/copy；`slAllocateResources/slFreeResources` 只能在有效 render event/command list 排队执行；evaluate 后恢复 Unity state；`slInit` 时机/命令列表入口先 N0 spike 验证。
15. **回退与状态**：preflight 失败时本帧不 bypass、走经典；render-event evaluate 失败时 Native 用独立 fallbackColor 覆盖 rrOutput，本帧有效但带噪，下一帧恢复经典并 reset；copy state/order 经 N0/N3 D3D12 validation；不支持 GPU/旧驱动/缺插件/初始化失败/缺 guide 一律 `ActiveMode=Off` + Availability/reason，不能显示 Active。

---

## 7. 待确认风险/开放问题（交接首要清单）

| 项 | 状态/影响 | 负责/解决 Barrier |
|---|---|---|
| N0：`slInit` 与 Unity DXGI/D3D12 时序 + 原生 command list 获取 | **最高阻塞风险**，未验证 | WP-N / B1（N0） |
| Streamline SDK 版本/许可/放置路径与 Dev DLL 策略 | 未获取进仓库；需 owner 确认 | 集成者 / B0 |
| `eDefault` vs `Preset F` 与 ColorBeforeTransparency 兼容 | 决定 D9 未冻结 | B2 实测（C/G/R） |
| `preExposure` clamp / ApplyExposure / 自动曝光历史域 | D10；先 R5a 契约，后 R5b 验证 | R5a/C5/R5b / B2-B3 |
| RTSSS temporal denoiser + SSS guide 公式/顺序 | 新增 bypass/guide coverage gate | B8/G6 / B2-B3 |
| HDRP jitter 符号/单位、MV 单位/是否含 jitter | 需 dev overlay/pan 验证 | B1/G3b / B2 |
| `EnvBRDFApprox2` roughness 参数与 HDRP `PerceptualRoughnessToRoughness` 对齐 | 影响 specular albedo/roughness | G1 / B2 |
| RTR Performance `_RaytracingDistanceBuffer` 语义与 miss 值；Quality RTR 无输出 | 影响 G4/MVP 范围 | G4 / B2 |
| Forward/特殊材质 guide 覆盖（Hair/Fabric/Eye/AxF/Decal） | 影响画面保真/覆盖范围 | G2 / B3 |
| SSS 公式（final color vs diffuse）与 HDRP SSS 顺序 | 影响皮肤效果 | G6 / B2-B3 |
| 透明/折射/SSR accumulation 与 depth/MV 覆盖策略 | 影响粒子/反射鬼影 | G5/B6 / B3-B4 |
| 本机 Unity 2022.3 批处理路径 / RTX 测试机 / Editor+Player | 未记录；影响 Barrier 执行 | 集成者 / W0.5 |
| Native 资源生命周期/D3D12 state/命令列表恢复 | 高风险，需反复测试 | N0/N3/C4 / B2 |
| PostProcess SR-only gates / RR-only facade creation / PostProcess disabled | 可能静默跳过 RR 或在错误颜色域执行 | C5 + B1；RR-only/mock 验证 / B1-B2 |
| Early eligibility 与 Resize 后 final preflight 的状态交接 | 若提前写 ActiveMode，会在尺寸/coverage 未确认时 bypass | B1 定义 early eligibility 并提供 hook/尺寸数据；WP-C 汇总 WP-G coverage/resources/exposure，在 RenderGraph 前完成 final preflight 并唯一写入 / B1-B2 |
| HDRP Service 与 Backend 双状态机 | ActiveMode 可能由 HDRP/Runtime 重复计算 | C0：HDRP 只调用 RuntimeService，HDRP 决定 per-camera ActiveMode，Runtime 保存 backend 状态并接收 report / B0-B1 |

---

## 8. 验收台账与证据索引

- 当前：`validation/` 尚未创建；B0 尚未由 owner 签收（本次复核已把 B0 出口条件补齐）；目前只有四份计划文档与聊天附件，无产品/测试实现证据。
- 预期目录（按 Barrier 建立）：
  - `validation/B0/Summary.md`：设计评审/决策冻结。
  - `validation/N0/Report.md`：早期初始化/命令列表 spike 结论。
  - `validation/B1/Summary.md` + 测试日志/XML + SR 回归 + 依赖矩阵。
  - `validation/B2/Summary.md` + `Fallback.md`/`Contracts`/`Bypass`/`Post` + RTX 真机日志/overlay/捕获。
  - `validation/B3/Summary.md` + `Motion`/`Coverage`/`Guides`/`Player`/`Perf`。
  - `validation/B4/Cleanup.md` + 最终审查/许可/发布清单。
- 证据要求：命令可复跑、测试结果明确、日志包含 requested/active/渲染尺寸/jitter/MV scale/reset/guide 缺失/fallback reason；不得只附主观截图。

---

## 9. 变更记录

- **2026-12-21 rev0**：基于聊天附件、HDRP 14.0.12 源码核对、Streamline 文档/头文件快照（2.14.16）与调研结论，完成 `DESIGN.md`、`research.md`、`todolist.md`、`HANDOFF.md`；确定五条解耦子系统、双模式 `DLSSPass` 复用边界、MVP 范围/回退/Barrier 与 N0 前置风险；无产品代码改动。
- **2026-12-21 rev1**：完成初轮事实与执行复核；修正 N0/N1 顺序、R5a→C5→R5b 依赖、Contracts 状态命名、Native/managed ownership、RenderGraph guide producer/callsite owner、RTSSS bypass、fixed per-camera resolution gate、preflight/当前帧 fallback、test 落点/批处理命令模板、canonical evidence 与临时产物清理规则；无产品代码改动。
- **2026-12-21 rev2**：按复核附件拆分 R1/R2/R4/R6、G3 的 mock 与 Native/管线接入阶段；补齐 PostProcess RR-only/asset injection/SR mask/AfterPost/FinalPass/disabled 门控、`HDCamera.UpsampleSyncPoint()` 和无参 half-res helper 边界；明确 early eligibility 与 Resize 后 final preflight、HDRP-only RuntimeService facade、coverage report owner、fallback/output descriptors、Runtime.Tests asmdef reference 和 Git 状态；仍无产品代码改动，待 B0 签收。

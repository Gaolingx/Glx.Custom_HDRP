# 02 · 研究：第三方资源、Streamline 文档与 HDRP 源码证据

**状态：rev5（2026-12-22；B0 owner 已签收；W0.5 event-only preparation 提交于 `b87578a`；D3D12 inspection/copy/state-restore preparation 与 HDRP Editor color-format fixture 已提交于 `128e2b0`；SDK-independent N0-prep/probe 已在 Editor 与 StandaloneWindows64 Development Player 各通过 2/2）。** Streamline SDK、许可与 App ID 0 的本机范围已记录；官方 NVIDIA v2.14.16 package 的 SHA-256/Authenticode 及 production/development candidate diagnostics 均已记录。Owner 更新 driver 至 `595.97` 后，official signed development no-evaluate API diagnostics 在 Editor/Player 均通过，Editor NGX log 不再报告 RR2 driver-floor disablement；完整 N0 对本机 authorized development scope PASS，production App ID 与 RR evaluation 仍未授权/执行。本文只记录“采用/参考/不引入”的依据、可复查的源码行号/上游文档位置、以及仍需 spike 验证的未知项。**本文不定义项目契约**：所有契约（状态、顺序、引导 buffer、jitter/MV、ABI、失败回退、验证判定）以 [DESIGN.md](DESIGN.md) §0.1 的 `C-*` 索引为唯一权威；本文引用相关证据，不复述/重定义契约。与 DESIGN 配合阅读。引用抓取/核对日期为 **2026-12-21**；Streamline 文档快照标识版本 **2.14.16**（以快照文件头为准，实施前需按实际 SDK 版本复核）。

---

## 0. 资源结论总表

| 资源 | 类别 | 结论 | 使用方式/边界 |
|---|---|---|---|
| NVIDIA Streamline SDK / 文档 / 头文件 | 第三方渲染中间件（NVIDIA） | **采用（仅 RR 路径）** | 通过 `Glx.DLSSRR.Native` 薄包装；使用 `kFeatureDLSS_RR`、`slDLSSD*`、Streamline 通用 API；不把 SDK 类型泄漏到 HDRP |
| NGX App ID / 审批状态 | 外部配置/审批依赖 | **App ID 0 仅获本机范围确认，但 production runtime 实测无效** | 通过 `GlxRRInitDesc.appId` 外部配置注入；官方 production package 在 Editor diagnostic 中将 0 判为临时 ID 并禁用 NGX，故需有效且获授权的 application ID 或 project ID 后才能关闭 N0；生产/发布用途仍未授权。审批状态/可用环境与运行证据记录到 `validation/B0/Environment.md`（冻结项见 DESIGN C-ENV-01） |
| Streamline DLSS-RR 集成指南与检查清单 | 官方集成文档/Agent 检查清单 | **采用为设计与验证门禁** | 用作 §0 硬约束与 §12 验证标准；检查清单可作为 review 清单 |
| NVIDIA `RTX UI Developer Guidelines` | 官方 UI 规范（随 DLSS SDK 提供） | **参考 UI 约束** | 用于 DLSS/RR 模式 UI、互斥选项、状态提示；不照搬全部产品 UI |
| 现有 HDRP `DLSSPass` / NVIDIA Unity 插件 | 引擎内置/已接入插件 | **保留 SR；不用于 RR** | 现有路径只支持 SR；RR 不能塞进 `NVIDIA.DLSSContext`；双模式共用外层 HDRP 生命周期 |
| HDRP 14.0.12 内嵌包源码 | 引擎管线源码（Unity Companion License） | **修改（最小侵入，局部 partial/helper）** | 旁路/注入/guide 落点；所有改动受开关控制、保留 SR/Classic 回退 |
| UnityEngine / Core RenderGraph / DRS | Unity 官方 API/包 | **采用** | RenderGraph 资源导入、RTHandle/Texture 原生指针、DRS pinned、相机 jitter；具体原生桥接口需 S0 验证 |
| 项目现有 `GraphicsDebugConsole`（UGUI+TMP） | 项目自有调试 UI | **可选复用/参考** | 若做 RR 调试面板，沿用其 UGUI/TMP/主题/命令模式，不直接耦合 HDRP；也可独立调试 UI |
| uGUI 1.0.0 / TextMeshPro 3.0.7 | Unity 官方 UI 包（项目已有） | **可选采用** | 若做 UI；不引入新的 UI/补间/InputSystem 包 |
| Streamline dev DLL（带调试 overlay） | NVIDIA 开发版二进制 | **仅开发调试，不发布** | 用于 overlay 检查 jitter/MV/albedo/roughness/hit distance；发布前换 rel DLL |
| HDRP 经典降噪器（RTAO/RTGI/RTR/Shadow/SSGI） | HDRP 现有实现 | **保留但不用于 RR 输入** | RR active 时 bypass；RR off 时原样恢复 fallback |

---

## 1. Streamline / DLSS-RR 官方文档与头文件

> 本节 §1.2–§1.6 是上游文档/头文件事实摘录与出处，**不是本项目契约**。涉及本项目的格式、默认值、坐标/符号、jitter/MV 映射、guide 公式与捕获点，一律以 DESIGN 的 C-RT-01..10、C-JIT-01、C-MODE-01、C-ORD-01 为准；此处不复述或重定义。

### 1.1 来源与快照

- 上游仓库：`https://github.com/NVIDIA-RTX/Streamline`（main 分支；研究时抓取的文档/头文件快照位于临时目录 `/tmp/streamline_docs/`，不随仓库提交）。
- 已抓取/核对文件（名称与内容）：
  - `docs/ProgrammingGuideDLSS_RR.md` → 快照 `rr.md`（版本 `2.14.16`）
  - `docs/ProgrammingGuide.md` → 快照 `main.md`（版本 `2.14.16`）
  - `docs/ProgrammingGuideManualHooking.md` → 快照 `hook.md`（命令列表状态恢复/手动 hook 参考）
  - `docs/DLSS-RR Integration Guide.pdf` → 快照 `dlss_rr_integration.pdf` / 文本 `dlss_rr_integration.txt`（38 页；§3.1 注入位置、§3.3 DRS、§3.4 必需 buffer、§3.5 采样/噪声、§3.6 jitter、§3.7 曝光、§3.8 reset、§3.14 Streamline 集成、Appendix specular albedo）
  - `include/sl_core_types.h` → 快照 `sl_core_types.h`
  - `include/sl_consts.h` → 快照 `sl_consts.h`
  - `include/sl_dlss_d.h` → 快照 `sl_dlss_d.h`
  - `source/plugins/sl.dlss_d/dlss_dEntry.cpp` → 快照 `dlss_dEntry.cpp`（RR 插件实现/输入检查/NGX 包装）
  - `source/plugins/sl.dlss_d/sl.dlss_d.json`（或同目录插件描述）→ 快照 `dlss_d.json`（独立插件，依赖 `sl.common`，支持 d3d11/d3d12/vk）
  - `docs/ProgrammingGuideDLSS_RR.md` / Agent skills: `integrate-dlss-rr` 的 `SKILL.md`、`integration-checklist.md`、`validation-checklist.md` → 快照 `rr_skill.md`、`rr_checklist.md`、`rr_validation.md`（来自 `plugins/streamline-agent-skills/skills/integrate-dlss-rr/` 路径）
- 可直接定位的上游文档/源码（GitHub raw；实施时以实际分支/版本复核）：
  - `https://raw.githubusercontent.com/NVIDIA-RTX/Streamline/main/docs/ProgrammingGuideDLSS_RR.md`
  - `https://raw.githubusercontent.com/NVIDIA-RTX/Streamline/main/docs/ProgrammingGuide.md`
  - `https://raw.githubusercontent.com/NVIDIA-RTX/Streamline/main/docs/ProgrammingGuideManualHooking.md`
  - `https://raw.githubusercontent.com/NVIDIA-RTX/Streamline/main/include/sl_core_types.h`
  - `https://raw.githubusercontent.com/NVIDIA-RTX/Streamline/main/include/sl_consts.h`
  - `https://raw.githubusercontent.com/NVIDIA-RTX/Streamline/main/include/sl_dlss_d.h`
  - `https://raw.githubusercontent.com/NVIDIA-RTX/Streamline/main/source/plugins/sl.dlss_d/dlss_dEntry.cpp`
  - 仓库树：`https://github.com/NVIDIA-RTX/Streamline`
- NVIDIA DLSS 官方页面（文档内引用）：`https://developer.nvidia.com/rtx/dlss`
- NVIDIA Streamline 官方页面/FAQ（`sl::Constants::mvecScale` 单位约定：像素空间 `{1/renderW,1/renderH}`，归一化 `[-1,1]` 空间 `{1,1}`；复核日期 2026-12-21）：`https://developer.nvidia.com/rtx/streamline/get-started`

### 1.2 生命周期与 API 证据

来源：`main.md` / `rr.md` / `ProgrammingGuideManualHooking.md` 快照。

| 事项 | 文档事实 | 对本项目的影响 |
|---|---|---|
| 初始化 | `slInit` 尽可能早，`before any dxgi/d3d11/d3d12 APIs are invoked`；`slShutdown` 在销毁 DXGI/D3D 实例/设备前调用 | Unity 先建 D3D12 device，这是最大阻塞风险；必须做 S0/N0 spike（见 DESIGN §4.2） |
| 设备 | 设备创建后 `slSetD3DDevice(void* d3d12Device)` | Native 需从 Unity 原生接口取得 `ID3D12Device*` |
| 支持查询 | `slIsFeatureSupported(kFeatureDLSS_RR, AdapterInfo)`；`slGetFeatureRequirements(kFeatureDLSS_RR, req)` 可查 flags/最大 viewport/OS/驱动/API 要求 | Support 查询失败必须回退，区分 OS/驱动/无适配器 |
| 资源分配/释放 | `slAllocateResources(cmdBuffer, feature, viewport)` 需要有效 command buffer/list，且相关 API 非线程安全；`rr.md §8.0` / `main.md` multi-viewport 示例均在 `slAllocateResources` 前先调用 `slDLSSDSetOptions(viewport, dlssdOptions)`（注释注明需先设置 options，让 DLSSD 插件获得足够信息）；`slFreeResources(feature, viewport)`；**若 command list 上有 pending `slEvaluateFeature`，必须先 flush 该 command list 再 `slFreeResources`** | Native `create_viewport` 只能创建逻辑 handle/排队；allocate/free 必须在经 Unity spike 验证的渲染事件/命令列表内执行；ALLOCATE event 必须先初始 `slDLSSDSetOptions` 再 `slAllocateResources`；具体排队/生命周期/flush 契约见 C-ABI-01/C-LIFE-01 |
| Frame token | `slGetNewFrameToken(&token, optional frameIndex)`；constants/tags/evaluate 必须用同一 token 与同一 viewport | Native 提交队列需按 `frameIndex` 管理 token；多帧 in flight 不能错配 |
| 资源 tag/state/lifecycle | 推荐 `slSetTagForFrame(frameToken, viewport, tags, count, cmdList)`；local tags 可随 `slEvaluateFeature` 传入；`slSetTag` 已废弃。RR Guide §4 注明 Streamline 管理已 tag 资源在 feature 内的 state transition。`ResourceLifecycle` 有 `eOnlyValidNow/eValidUntilPresent/eValidUntilEvaluate`；头文件提示短生命周期可能导致不必要 copy，并建议先从 `eValidUntilPresent` 开始 | Host 必须保证 producer 写入先于 tag/evaluate，并给出 tag 时真实有效的 resource state；不要重复手动 transition tagged resource。按资源实际复用窗口选 lifecycle；未 tag 资源/host copy pass 仍由 host 正确管理；evaluate 后恢复引擎 state |
| Constants | `slSetConstants(constants, frameToken, viewport)` 尽量早；矩阵 row-major 且**不含 jitter**；Streamline `rr.md:424-426,549-551`/`main.md:1174,1216` 说明：MV 在像素空间用 `mvecScale={1/renderW,1/renderH}`，在归一化 `[-1,1]` 空间用 `{1,1}`；jitter 为 pixel space，`motionVectorsJittered` 必须与实际 MV 矩阵一致 | HDRP `BuiltinUtilities.hlsl:6-29 CalculateMotionVector` 返回 clip delta，但写 RT 的 shader 均 `EncodeMotionVector(motionVector * 0.5)`（`ShaderPassMotionVectors.hlsl:100-105`、`CameraMotionVectors.shader:76-77`、`ShaderPassForward.hlsl:238`），实际存储 NDC `0..1` delta 名义 `[-1,1]`；MV 使用 unjittered current/prev 矩阵（`MotionVectorVertexShaderCommon.hlsl:121,161`、`ShaderVariablesGlobal.cs:58`），故 C-JIT-01/C-RT-04 冻结 `mvecScale=1.0f`、`motionVectorsJittered=eFalse`；`forceNoMotion` 哨兵 `(2,0,0,0)`（`BuiltinData.hlsl:57-65`、`ShaderPassMotionVectors.hlsl:107-118`）须在 G3b copy 归零；`jitterOffset` 符号为待 B2 首帧验证的冻结假设 |
| Evaluate | `slEvaluateFeature(kFeatureDLSS_RR, frameToken, inputs, count, cmdList)`；evaluate 后 **host 负责恢复 command list state**，manual hook 需按 `restorePipeline` 恢复 PSO/root signature/descriptor heap/viewport/scissor 等 | Native 渲染事件必须包含 restore 逻辑并回绑 Unity 全局状态 |
| 多 viewport | 每个 viewport 独立 options/state/resources；`slAllocateResources/slFreeResources` 可按 viewport | MVP 只支持主游戏相机；次级视角回退 |
| 状态/VRAM | `slDLSSDGetState(viewport, state).estimatedVRAMUsageInBytes` | 可作运行时诊断/性能记录；不作为唯一显存估算（guide 本身另计） |
| 关闭 | `DLSSDOptions.mode=eOff` 关闭 RR 但不释放资源；释放用 `slFreeResources` | 模式切换/回退与彻底释放分离；不要以为 `eOff` 已释放 |

### 1.3 DLSSDOptions / 头文件证据

来源：`sl_dlss_d.h` 快照。

```cpp
enum class DLSSDNormalRoughnessMode : uint32_t { eUnpacked, ePacked };
struct DLSSDOptions {
  DLSSMode mode = DLSSMode::eOff;
  uint32_t outputWidth, outputHeight;
  float sharpness;
  float preExposure;
  float exposureScale;
  Boolean colorBuffersHDR = Boolean::eTrue;
  Boolean indicatorInvertAxisX/Y;
  DLSSDNormalRoughnessMode normalRoughnessMode;
  float4x4 worldToCameraView;
  float4x4 cameraViewToWorld;
  Boolean alphaUpscalingEnabled = Boolean::eFalse;
  DLSSDPreset dlaaPreset/qualityPreset/balancedPreset/performancePreset/ultraPerformancePreset/ultraQualityPreset;
};
struct DLSSDOptimalSettings {
  uint32_t optimalRenderWidth, optimalRenderHeight;
  float optimalSharpness;
  uint32_t renderWidthMin/Max, renderHeightMin/Max;
};
struct DLSSDState { uint64_t estimatedVRAMUsageInBytes; };
```

- 函数：`slDLSSDGetOptimalSettings(DLSSDOptions, DLSSDOptimalSettings&)`、`slDLSSDGetState(viewport, DLSSDState&)`、`slDLSSDSetOptions(viewport, DLSSDOptions)`；实现绑定 `kFeatureDLSS_RR`（`sl_dlss_d.h` 内 inline wrapper）。
- Preset：`DLSSDPreset` 注释显示 `ePresetA/B/C` 已移除；`ePresetD/E/F` 可用，当前快照注释 `ePresetF = 6` 为 latest/default transformer，`eDefault` 表示默认行为（可能随 OTA 变化）；文档/清单建议默认 `eDefault`，但 `ColorBeforeTransparency`/DOF guide/alpha upscaling 需要 E/F 兼容预设（见 §1.5）。**实现前需按实际 SDK header 与 dev overlay 确认 `eDefault` 行为并固定产品 Preset 决策。**
- RR 忽略 `sharpness`/`useAutoExposure`；`colorBuffersHDR` 必须 `eTrue`；RR 不支持 DRS。

### 1.4 BufferType 清单证据

来源：`sl_core_types.h` 快照（含现代版本新增项）。与本项目相关的类型及行号：

| 常量 | 值 | 用途 |
|---|---:|---|
| `kBufferTypeDepth` | 0 | HW depth |
| `kBufferTypeMotionVectors` | 1 | dense primary MV |
| `kBufferTypeScalingInputColor` | 3 | 低分辨率 noisy HDR 输入 |
| `kBufferTypeScalingOutputColor` | 4 | 全分辨率输出 |
| `kBufferTypeNormals` | 5 | 法线（独立） |
| `kBufferTypeRoughness` | 6 | 线性 roughness（独立） |
| `kBufferTypeAlbedo` | 7 | diffuse albedo |
| `kBufferTypeSpecularAlbedo` | 8 | specular albedo |
| `kBufferTypeSpecularMotionVectors` | 10 | specular/反射 MV |
| `kBufferTypeNormalRoughness` | 14 | packed normal+roughness |
| `kBufferTypeColorBeforeTransparency` | 40 | 透明前颜色快照 |
| `kBufferTypeSpecularHitDistance` | 42 | specular hit distance（与 1/2 矩阵配合） |
| `kBufferTypeLinearDepth` | 49 | linear depth 替代 HW depth |
| `kBufferTypeTransparencyLayer` / `TransparencyLayerOpacity` | 51 / 52 | 透明层/不透明度 |
| `kBufferTypeScreenSpaceSubsurfaceScatteringGuide` | 58 | SSS guide |
| `kBufferTypeDepthOfFieldGuide` | 64 | DOF guide |
| `kBufferTypeScalingOutputAlpha` | 67 | alpha 输出覆盖 |
| `kBufferTypeResponsivityMask` | 68 | responsivity mask（Preset F） |
| `kBufferTypeHiResDepth` / `ColorBefore/After*` 等 | 48/55-66 | 新版可选 guides；MVP 未用，需按 SDK 版本确认 |
| `kFeatureDLSS` / `kFeatureDLSS_RR` | 0 / 1001 | SR/ RR 特性 ID（`sl_core_types.h:224,247`） |

> 说明：头文件版本包含比文档示例更多可选 buffer；实际实现必须以项目锁定的 Streamline SDK 版本的 `sl_core_types.h` 与 `slGetFeatureRequirements` 为准，不随意 tag 不支持的 buffer。

### 1.5 RR 资源/流程文档要点（`rr.md` 快照）

> 以下条目为上游文档摘录；项目的必需/可选 buffer、格式、默认值、公式与捕获点以 C-RT-01..10 与 C-MODE-01 为唯一契约，本节仅提供出处与背景。

- §2.0：支持性检查需在适配器枚举/初始化后检查；区分 `eErrorOSOutOfDate` / `eErrorDriverOutOfDate` / `eErrorNoSupportedAdapterFound` 等错误并回退。
- §3.0：RR 是 DLSS 的扩展；先配置 DLSS mode/output，再打开 RR；**RR 开启后完全覆盖 SR**；用 `slDLSSDGetOptimalSettings` 得到 `optimalRenderWidth/Height` 作为输入分辨率。
- §4.1.1–§4.1.14（必需/可选输入）：
  - diffuse albedo / specular albedo：linear 3 通道，**sRGB 不支持**。
  - normal：normalized shading normal，可 view/world（**hit-distance 路径用 world-space**，文档明确）；可 packed 到 `NormalRoughness` alpha，必须设置 `normalRoughnessMode=ePacked`。
  - roughness：**linear roughness**；独立时建议单通道，或 packed。
  - color input：noisy ray-traced input at input resolution。
  - MV：dense（camera + dynamic objects），RG16F/RG32F，input resolution。
  - depth：view-space depth 或 HW depth（`kBufferTypeLinearDepth`/`Depth`），与 MV 生成深度一致；input resolution。
  - spec MV 或 spec hit distance：hit distance 为 world-space，从 primary surface 的 ray origin 到 hit 的距离，FP16/FP32；需同时提供 `worldToCameraView`/`cameraViewToWorld`（并配合 clip 矩阵）。
  - transparency overlay：可选，premultiplied RGB/Alpha 或两路；color before transparency：与 noisy color **同格式**，用于防粒子鬼影。
  - SSS guide：上游提供 final color 与 diffuse 两种写法；无 SSS 像素为 0；1ch FP16。**项目已按 C-RT-10 冻结 final color 差值公式 `luminance(colorAfterSSS - colorBeforeSSS)`；diffuse 变体仅作为上游背景，改为其他公式必须先改 C-RT-10。**
  - DOF guide：`luminance(colorAfterDOF - colorBeforeDOF)`；无 DOF 像素 0；**DOF 也可以放到 RR 之后而省略该 guide**。
  - output：全分辨率标准 3/4 通道。
- §4.2.1：specular albedo 生成函数 `EnvBRDFApprox2(SpecularColor, alpha, NoV)`；文档示例调用为 `EnvBRDFApprox2(GBuffer.SpecularAlbedo, GBuffer.fRoughness * GBuffer.fRoughness, NdotV)`，并注明 `fRoughness` 为 linear roughness、`alpha` 参数含义按示例；**HDRP 的 perceptualRoughness 不能直接代入；项目已按 C-RT-06 冻结 `linearRoughness=PerceptualRoughnessToRoughness(perceptual)=perceptual²`、`alpha=linearRoughness²` 与固定测试向量，上游命名歧义仅作背景保留。**
- §5.0：
  - `colorBuffersHDR=eTrue` 必填；RR 只支持 HDR + low-resolution 输入。
  - `dlssdOptions.alphaUpscalingEnabled=false` 只上采样 RGB；需要 alpha 才开。
  - `sharpness`/`useAutoExposure` 被忽略；`preExposure`/`exposureScale` 仍可传。
  - `mode=eOff` 不释放资源；释放用 `slFreeResources`。
  - **RR 不支持 DRS，运行中改输入分辨率会触发 denoiser re-init。**
- §6.0：所有 SL 矩阵 row-major、不含 jitter；`mvecScale` 按 MV 范围设置；`slSetConstants` 尽量早。
- §7.0：`slSetConstants/slSetTag/slDLSSDSetOptions` 与 `slEvaluateFeature` 的 `frameToken`/`viewport` 必须一致；evaluate 后 host 恢复 command list state。
- §8.0：多 viewport 显式 `slDLSSDSetOptions` → `slSetTag` → `slAllocateResources` → `slEvaluateFeature` 示例；`slFreeResources` 释放顺序。项目冻结为 ALLOCATE event 中初始 `slDLSSDSetOptions` 必须先于 `slAllocateResources`，Evaluate event 继续逐帧 `slDLSSDSetOptions`（C-LIFE-01/C-FAIL-01）。
- §10：故障排查——MV 像素/归一化 scale、jitter 像素空间、`slFreeResources` 替代旧 NGX 参数、MVLowRes 由 tag buffer size/extent 自动处理；debug overlay 参考集成指南 8.1。

### 1.6 采样、噪声、几何/透明/SSS/DOF 约束（`rr.md` / 指南 PDF / 清单）

- RR 假设空间/时间独立样本：不要 checkerboard、screen-space dither、全屏共享采样模板（像素 jitter 单独传入除外）；蓝噪声周期需足够大；ReSTIR 需随机化 reuse；采样噪声越少越好。
- Streamline RR 集成指南确认 `jitterOffset` 以 pixel space 传入、矩阵不含 jitter，并建议至少 32 个 jitter positions；在当前抓取的 RR guide/Programming Guide 文本中没有核到 `[-0.5,+0.5]` 数值范围。**项目映射与相位要求以 C-JIT-01 为唯一契约（`jitterOffsetX/Y=taaJitter.x/y` render-res 像素、中心 0、不额外 scale/flip；相位覆盖 ≥32 Halton 相位并重新计数）；本文不冻结该值。** 附件 `docs/chat/HDRP各信号降噪器为何独立运行.md` 中的 `[-0.5,+0.5]` 是此前研究假设，不作为冻结依据。
- 指南缓冲必须干净（noisy guide 会导致 grain/ghosting）；guide 的生成链必须与 noisy color 一致（同帧、同 camera/jitter、同分辨率）。
- 透明/粒子：可渲染到 `TransparencyLayer`（只 upscale 不 denoise）或保留在 noisy color + `ColorBeforeTransparency` 快照；强反射透明可向透明表面值 blend guide；hit-distance 路径 normals 必须 world-space 且不能 blend。
- SSS：SSS 在 RR 之前时必须给 `ScreenSpaceSubsurfaceScatteringGuide`（否则 SSS 后被当噪声洗掉/错误处理）；无 SSS 像素 0。
- DOF：**必须在 RR 之后**，除非用正确 DOF guide/Preset；否则会被当噪声或导致重影。
- 屏幕空间折射/resampling color：文档点名最难情况（破坏样本独立、MV 难算）；需要 guide 匹配、MV 跟随背景、无位移模糊用 DOF guide、严重时 dropout/预降噪（但有时域滞后）。
- 多 viewport/VR：参考指南 3.16 与 Streamline viewport 语义；MVP 不启用 XR。
- Preset A–C 已删除；头文件标注 F 为 latest transformer；`rr_checklist.md` 对 DOF guide 明确写 Preset E；集成指南 §4.1.11 说明 ColorBeforeTransparency 对 E 受益较大、F 对该 guide 依赖较低；这不等价于证明 F 支持所有可选 guides。ResponsivityMask 仅 F。开发期 dev DLL 可开 debug overlay（Ctrl+Alt+F12）检查 color/MV/depth/jitter/normal/hit distance/roughness/albedo/spec albedo/spec MV；实际键位/版本需按 SDK 核对。

### 1.7 RR 检查清单（`rr_checklist.md` / `rr_validation.md`）

用作 §10 验证门禁的关键条目（原文要点）：

- **MVP Hard Gates**：
  - RR input color 是 fresh current-frame noisy HDR ray/path-traced color，不是 accumulated renderer history / existing denoiser output；
  - RR 在 tonemap、UI/HUD、大多数 post 之前；
  - 所有必需 guides 在期望分辨率、当前帧一致；producer 写入走合法 resource state/barriers；SDK 读取可读状态、输出可写状态，后续 pass 使用恢复后的状态；
  - MV 约定明确（单位、符号、是否含 jitter、scale、分辨率、当前/上一帧归属）；
  - moving camera + 至少一个 moving object 测试（或明确报告缺 object motion 支持）；
  - jitter 与 noisy color/guides 一致，projection/ray/post jitter 不重复计数；
  - requested/active 分离、记录日志、fallback safe；
  - resize 和 RR on/off toggle 重建/校验 feature handles/resources/histories/reset。
- **Guide Buffer Anti-Patterns**：有效像素全零 normal/albedo/spec albedo；天空/背景未清默认值；guide 与 noisy color 累积方式不同；raster GBuffer guide 与 ray-traced color 混用时未验证 jitter/depth/visibility/content coverage；spec hit distance 恒 0/恒 max/stale/只覆盖部分路径；placeholder/dummy 代替必需 guide。
- **Resource State Audit**：不仅看 evaluate 调用，还要看每个 guide 从分配到 clear/producer write/producer-to-RR transition/RR read/write/RR-to-post/later consumer/aliasing/resize 全链；最常见错误：guide 以 SR/read-only 创建，被 producer 当 UAV/RT 绑定但没有显式 transition。
- **Logging**：至少每 run 记录一次 jitter/MV scale/reset/frame delta/render/out 尺寸/depth 约定/MV 是否 jittered；每帧或切换时记录 requested/active/缺失 guide/fallback reason。
- **Validation Harness**：确定性场景、固定分辨率/曝光/相机路径、按模式命名的输出、噪声/经典/RR/参考对照（如可用），最好含差异/指标矩阵；不依赖主观截图。

---

## 2. NVIDIA RTX UI Developer Guidelines（UI 资源）

- 来源：DLSS SDK 随附的 `RTX UI Developer Guidelines.pdf`（`rr.md` 在开头推荐）；本地研究快照为 `/tmp/streamline_docs/rtx_ui_guidelines.pdf`，提取文本 `rtx_ui_guidelines.txt`（页眉显示 "GUIDELINES FOR GEFORCE RTX TECHNOLOGIES"，含 DLSS 4.5 套件说明；研究中同时参考“Developer UI Checklist”“DLSS Ray Reconstruction Options”“DLSS Super Resolution Options”“DLSS Super Resolution & Dynamic Resolution Systems”章节）。
- 参考结论（只用于本项目 UI 约束，不照搬未实现功能）：
  - 建议有一个全局 DLSS 开关/清晰入口，统一管理 DLSS 组件；不支持硬件/驱动时禁用并解释原因。
  - DLSS-SR 开启时，UI 应禁用/关闭竞争性的抗锯齿与分辨率缩放设置；应用使用 DLSS optimal settings 的渲染目标尺寸。
  - RR 依赖/属于 DLSS 模式体系：需要 Super Resolution 开启（RR 覆盖 SR）；显示清晰 Off/模式列表/工具提示；错误/不可用状态不得显示为 active。
  - 当启用 DRS 时，UI 应按指南限制可用模式/提示用户（本项目 RR 直接禁止 DRS 动态变化，因此 UI 应禁用/隐藏冲突选项）。
  - 具体模式顺序/命名参考指南，但本项目 MVP 不实现 Auto/Frame Generation/Reflex；UI 只暴露真实支持项。
- 本项目 UI 承载：
  - 现有 `GraphicsDebugConsole`（UGUI 1.0.0 + TMP 3.0.7，项目自有）可承载调试面板；其设计/资源见 `PLAN/01-GraphicsDebugConsole/docs/DESIGN.md` 与 `Assets/Plugins/Glx.GraphicsDebugConsole/Runtime/UI/**`。
  - 或独立 `Glx.DLSSRR` 调试覆盖层，仅依赖 UGUI/TMP；核心集成不依赖 UI 完成。
- 官方/本地 UI 约束引用：
  - uGUI 文档：`https://docs.unity3d.com/Packages/com.unity.ugui@1.0/manual/index.html`
  - TMP 文档：`https://docs.unity3d.com/Packages/com.unity.textmeshpro@3.0/manual/index.html`
  - 项目依赖证据：`Packages/manifest.json:5,7`（`com.unity.textmeshpro:3.0.7`、`com.unity.ugui:1.0.0`）。
- 注意：RTX UI 指南是产品级 UI 品牌/交互建议；本项目当前阶段以“可验证/可诊断/不误导状态”为优先，不因 UI 指南引入 Frame Generation 等无关功能。

---

## 3. HDRP 14.0.12 源码证据（项目内嵌包）

路径根：`Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/`（下文相对该根，除特别说明）。

### 3.1 现有 `DLSSPass`（SR-only 耦合点）

| 位置 | 事实 | 对本设计的意义 |
|---|---|---|
| `RenderPipeline/RenderPass/DLSSPass.cs:9` | `internal class DLSSPass` | HDRP 包内部可改，但不是公开 API；需稳定 facade |
| `:13-104` | `ViewResourceHandles` 仅 source/output/depth/motionVectors/biasColorMask；`CreateCameraResources`/`GetCameraResources`/`WriteResources` 只处理这 5 个输入，支持 XR 单 pass 临时拷贝 | 可复用资源 helper 模式，必须扩展 RR guide 结构而不破坏 SR |
| `:107-120` | `Parameters { resetHistory; preExposure; hdCamera; drsSettings; }`；`ViewResources` 只有 5 个 SR texture | RR 需要独立 `RRParameters`/`RRGuideResourceHandles` |
| `:136-167` | `SetupFeature`：检查 `NVIDIA.NVUnityPlugin.IsLoaded()`、GPU vendor 包含 nvidia、创建 `NVIDIA.GraphicsDevice`、返回 `device.IsFeatureAvailable(NVIDIA.GraphicsDeviceFeature.DLSS)` | SR-only；RR 必须独立支持查询，不能复用该布尔值 |
| `:170-181` | `Create` 仅在 SetupFeature 通过时 `new DLSSPass(NVIDIA.GraphicsDevice.device)` | 双模式门面创建逻辑需允许 SR/RR 能力独立 |
| `:186-209` | `BeginFrame` / `SetupDRSScaling` / `Render` 入口全部在 `#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE` 内 | RR 不应被 NVIDIA Unity 模块编译条件绑死；需独立编译/运行时门控 |
| `:289-433` | `ViewState`：`NVIDIA.DLSSContext`、`DlssViewData`、`UpdateViewState`（创建 feature；设 `IsHDR/MVLowRes/DepthInverted/DoSharpening` 标志）、`SubmitDlssCommands`（`DLSSTextureTable` + `ExecuteDLSS`） | SR 后端；RR 不复用 context/texture table、sharpness/bias mask 语义 |
| `:337-378` | 输入/输出/质量变化时销毁并重建 `NVIDIA.DLSSContext`；设置 `reset=isNew||viewData.reset` | 模式/分辨率/preset 变更重建 + reset 的参考模式 |
| `:406-415` | `mvScaleX = -inputRes.width`、`invertYAxis=1`、`jitterX=-taaJitter.x`、`preExposure` | 这是 SR 的符号约定，**不要直接作为 RR 约定**；需独立验证 |
| `:435-580` | `CameraState`：相机弱引用、`ViewStates`、`ScaleFn`、XR `copyToViews`（tmpView0/tmpView1 拷贝）、`SubmitCommands` | 相机/视图生命周期可复用；XR 路径 MVP 不支持 RR；DRS ScaleFn 只 SR |
| `:612-655` | `InternalNVIDIASetupDRSScaling`：`GetOptimalSettings`、设置 `max/minPercentage`、`SetSystemDynamicResScaler(ScaleFn)` | SR 动态缩放策略；RR 需独立固定缩放入口，禁止动态变化 |
| `:657-685` | `InternalNVIDIABeginFrame`：相机 active 时创建 `CameraState`，非 active 过期清理，`m_FrameId++` | 可复用生命周期框架；需按模式分支 |
| `:687-715` | `InternalNVIDIARender`：从 HDRP 相机/DRS 构造 `DlssViewData`（input=actualWidth/Height，output=finalViewport，quality/sharpness/jitter/reset） | RR 的常量/options/资源创建在此分派给 `DLSSRRViewState` |

### 3.2 PostProcess 注入与分辨率组

`RenderPipeline/HDRenderPipeline.PostProcess.cs`：

- `:479` `RenderPostProcess` 入口；`:499` postprocess history sizes；`:515` 断言语义：进入时 resolution group 必须为 `BeforeDynamicResUpscale`。
- `:522` `StopNaNsPass`；`:524` `DynamicExposurePass`；`:526` `DoDLSSPasses(..., BeforePost, source, depthBuffer, motionVectors)`。
- `:531-545` TAA/SMAA 在 `BeforePost` DLSS 之后；`:550` `DepthOfFieldPass`；`:552` `DoDLSSPasses(..., AfterDepthOfField, ...)`；`:561` MotionBlur；Bloom/Uber/FXAA 后续；`:600-605` `AfterPost` DLSS 分支。
- `:708-718` `DoDLSSPasses`：只在 `m_DLSSPassEnabled` 且 schedule 等于 asset `DLSSInjectionPoint` 时执行；调用 `DoDLSSColorMaskPass`（SR bias mask）→ `DoDLSSPass` → `SetCurrentResolutionGroup(AfterDynamicResUpscale)`。RR 必须覆盖 asset injection gate 并跳过 SR color-mask pass。
- `:720-758` `DoDLSSPass`：`RequestGpuExposureValue`；`Parameters.preExposure = Mathf.Clamp(GpuExposureValue(), 0.35f, 2.0f)`；builder 读/写 source/output/depth/motionVectors/biasMask；`CreateCameraResources`；RenderFunc 调 `pass.Render(...)`。
- `:2991-3015` `DepthOfFieldPass` 将 `stabilizeCoC` 设为 true 的一条条件是 `m_DLSSPassEnabled && DLSSInjectionPoint == BeforePost`；这是 SR upsampled-depth 假设，C-MODE-01 已冻结 RR active 默认不进入该分支（如需启用须先更新 C-MODE-01 并由 C5 验证输出分辨率/depth 对齐）。
- `:369` `BeginPostProcessFrame`：`m_DLSSPassEnabled = m_DLSSPass != null && camera.IsDLSSEnabled()`；`:394-395` `m_DLSSPass.BeginFrame(camera)`。RR active 必须纳入 pass enabled 语义。
- `:596-612` 还在 BeforePost/AfterDepthOfField/AfterPost 调度 `DoDLSSPasses`；`:602-605` 以 `IsDLSSEnabled()` 决定 AfterPost SR upsample。`:600-611` 的 HDRP 空间 upsampling（CAS + EASU）仅在 `upsamplerSchedule == AfterPost` 分支运行，`:5132` `FinalPass.performUpsampling` 同样要求 `AfterPost`；RR candidate 使用 `BeforePost` 时 preflight 失败不会自动得到空间放大，必须由 C5 显式实现 `BeforePostSpatialFallbackPass`。`:4787`、`:5132` 的 FinalPass/after-post 分支也有 SR 判断，C5 需确保 RR active 不进入 SR 路径。
- `:520-524` PostProcess disabled 分支不运行 StopNaNs/DynamicExposure，但仍可能进入 `BeforePost` DLSS 调度（`:596`）；RR preflight 因 input contract 依赖这两步，必须在 PostProcess disabled 时 fail closed，除非实现另有已验证的输入清理/曝光契约。
- `:1308-1400` `DynamicExposurePass`：计算 exposure texture；当 `resetPostProcessingHistory` 时走 `ApplyExposure` 对源颜色应用曝光。**这是 RR 曝光域/重置验证的重点。**

### 3.3 相机、AA、DRS、Jitter

- `RenderPipeline/HDRenderPipeline.cs:792`：启动时 `DLSSPass.SetupFeature` 成功才 `HDDynamicResolutionPlatformCapabilities.ActivateDLSS()`；RR 不能依赖这项 NVIDIA SR capability 才创建/启用 facade。`HDRenderPipeline.PostProcess.cs:253` 创建 `m_DLSSPass`；RR-only 环境必须允许创建 RR facade，即使 SR SetupFeature 失败。
- `:1215-1237` `SetupDLSSForCameraDataAndDynamicResHandler`：`cameraCanRenderDLSS = cameraRequestedDynamicRes && DLSSDetected && hdCam.allowDeepLearningSuperSampling && asset.dynamicResolutionSettings.enableDLSS && ...enabled`；若 `m_DLSSPass != null && cameraCanRenderDLSS` 调用 `SetupDRSScaling`。**RR early eligibility/fixed-resolution setup 必须在此邻接独立执行，不依赖 `cameraCanRenderDLSS`。**
- `:2050-2093` 每相机渲染前：取 `drsSettings = asset.dynamicResolutionSettings`（值副本）；`DynamicResolutionHandler.UpdateAndUseCamera(camera)`；`SetCurrentCameraRequest(cameraRequestedDynamicRes)`；`runUpscalerFilterOnFullResolution = cameraCanRenderDLSS || ...TAAU`；`dynResHandler.Update(drsSettings)`。RR 要在该次 update 前覆盖 per-camera request/settings；`HDCamera.Update` 中 `UpsampleSyncPoint()`（`HDCamera.cs:782-795`）决定 schedule，且在 history allocation 前写入（`:899-900`），所以必须让其为 RR 返回 `BeforePost`。
- `HDRenderPipeline.cs:2339-2340` 先执行 `Resize(hdCamera)`，再 `BeginPostProcessFrame`/`m_DLSSPass.BeginFrame`；最终 RR preflight 应在 Resize 后、RenderGraph bypass producer 之前做尺寸/coverage/resources/exposure 检查。`HDRaytracingManager.RayTracingHalfResAllowed()` 无相机参数（`:787-790`），RR 全分辨率必须由具体 ray tracing 调用点传递/检查当前 `rrActive`，不能仅在该 helper 内读隐式 camera 状态。
- Core `DynamicResolutionHandler.cs:259-288,295-310,390-393`：有效缩放还要求 `settings.enabled` 与 `m_CurrentCameraRequest`；`forceResolution` 将 `forcedPercentage` 写入 `m_CurrentFraction`，软件模式用该 fraction；硬件模式则读 `ScalableBufferManager`。RR 若复用该 plumbing，应在每 camera 的 local settings 中 pinned（如强制软件固定 scale），并使 camera request 为 true；不要要求用户/asset 预先启用 DRS，也不要改 asset 全局配置。须用 HDRP 实际 `actualWidth/Height` 验证，若 local override 不可靠则本帧 RR unavailable。
- `:2517`：`FrameSettingsField.Antialiasing` 被 `!additionalCameraData.cameraCanRenderDLSS` 强制关闭；RR 需要类似强制关闭（或统一 `IsAnyDLSS`）。
- `RenderPipeline/Camera/HDCamera.cs:766-786`：`IsDLSSEnabled()` 只是 `m_AdditionalCameraData.cameraCanRenderDLSS`；`IsTAAUEnabled()` 已排除 DLSS；`IsDLSSEnabled` 决定 `GetDLSSInjectionPoint`。
- `:807-809` `RequiresCameraJitter()`：TAA / DLSS / TAAU 且非 PathTracing → true。
- `:1533-1620` 记录上一帧上采样 state；`UpdateAntialiasing` 在 `RequiresCameraJitter` 假时清零 `taaFrameIndex/taaJitter`，并在 AA 切换时 `resetPostProcessingHistory=true`。
- `:1872-1915` `GetJitteredProjectionMatrix`：Halton `(taaFrameIndex & 1023)+1` 的序列 2/3；`jitterX/Y = Halton - 0.5`；`taaJitter = (jitterX, jitterY, jitterX/actualWidth, jitterY/actualHeight)`（x/y 为 render-res 像素偏移，z/w 为 UV 偏移）；`:1893` 的 `taaJitterScale` 条件当前只排除 `IsDLSSEnabled()/IsTAAUEnabled()/SceneView`，RR candidate/active 需按 C-JIT-01 纳入。投影矩阵加入 jitter。**RR 需要 unjittered 矩阵 + render-res pixel jitter；具体映射/符号/缩放与 `taaJitterScale` 门控已在 C-JIT-01/C-RT-04 冻结，B2 仅验证。**
- `RenderPipeline/Camera/HDAdditionalCameraData.cs:376-403`：`allowDeepLearningSuperSampling`、custom quality/attributes、optimal settings、sharpness；`cameraCanRenderDLSS` 为 internal 运行时状态。
- `Packages/com.unity.render-pipelines.core@14.0.12/Runtime/Common/GlobalDynamicResolutionSettings.cs:55-135`：`GlobalDynamicResolutionSettings` 含 `enabled/enableDLSS/DLSSPerfQualitySetting/DLSSInjectionPoint/DLSSUseOptimalSettings/DLSSSharpness`、`max/minPercentage`、`forceResolution/forcedPercentage` 等。RR 的固定缩放需评估 `forceResolution/forcedPercentage` 或独立 pinned scaler，不修改资产磁盘值。

### 3.4 HDRP 光照/光追降噪与旁路位置

- `RenderPipeline/HDRenderPipeline.RenderGraph.cs:150-235,273-277,310,318,320`：顺序为 BuildGPULightList → history validation → `RenderAmbientOcclusion` → contact shadows → shadows → SSR (`transparent:false`) → SSGI → screen-space shadows → volumetric → `RenderDeferredLighting` → `RenderForwardOpaque` → `RenderSubsurfaceScattering` → `RenderSky` → opaque atmospheric scattering/volumetric clouds → `RenderTransparency` → `RenderTransparentUI` → `ResolveMotionVector(232-235)`（透明后最终 MV）→ `RenderDistortion(273-277)` → `RenderCustomPass(BeforePostProcess,310)` → `RenderAfterPostProcessObjects(318)` → `RenderPostProcess(320)`。因此 G3b depth/MV capture pass 必须固定在 `RenderCustomPass(BeforePostProcess,310)` 之后、`RenderAfterPostProcessObjects(318)` 之前（即 distortion 与 custom pass 之后、`RenderPostProcess(320)` 之前；C-ORD-01 step 11）。
- `RenderPipeline/HDRenderPipeline.LightLoop.cs:10-53`：`LightingBuffers` 独立持有 `sssBuffer/diffuseLightingBuffer/ambientOcclusionBuffer/ssrLightingBuffer/ssgiLightingBuffer/contactShadowsBuffer/screenspaceShadowBuffer`；`BindGlobalLightingBuffers` 绑定 `_AmbientOcclusionTexture`/`_SsrLightingTexture`/`_IndirectDiffuseTexture`/`_ContactShadowTexture`/`_ScreenSpaceShadowsTexture`。这是 HDRP 分信号降噪/组合的直接证据，也是 RR 必须绕过这些降噪器再把 raw 信号合成到 color 的原因。
- `RTGI`（`RenderPipeline/Raytracing/HDRenderPipeline.RaytracingIndirectDiffuse.cs`）：
  - `:277-303` Performance：`fullResolution = settings.fullResolution || !RayTracingHalfResAllowed()`；`DirGenRTGI` → `DeferredLightingRT` → `UpscaleRTGI` → `DenoiseRTGI`。
  - `:460` Quality：`DenoiseRTGI` 始终调用（内部再检查 `giSettings.denoise`）。
  - `:479-565` `DenoiseRTGI`：`giSettings.denoise` 下 temporal `HDTemporalFilter.Denoise`（HF）+ `HDDiffuseDenoiser.Denoise`；`secondDenoiserPass` 再走 LF temporal+diffuse；`exposureControl=true`；最后 `PropagateIndirectDiffuseHistoryValidity0/1`。
  - 注意：`UpscaleRTGI`（`:211-270`）即使在 fullResolution 也调用 `IndirectDiffuseIntegrationUpscaleFullRes`（`RaytracingIndirectDiffuse.compute:408` 附近），不是单纯 blit；RR active 必须返回 `DeferredLightingRT` 的 `lightingBuffer`，不能保留 `UpscaleRTGI` 结果当作 raw。
- `RTAO`（`RenderPipeline/Raytracing/HDRenderPipeline.RaytracingAmbientOcclusion.cs`）：
  - `:47-58` `RenderRTAO`：`TraceAO` → `DenoiseAO` → `ComposeAO`。
  - `:169-216` `DenoiseAO`：`if (aoSettings.denoise)` 才做 `HDTemporalFilter` + `HDDiffuseDenoiser` + history propagate；否则返回 `traceAOResult.signalBuffer`。
  - `:218+` `ComposeAO` 应用 intensity；保留不是降噪。
  - `TraceAO`（`:78-167`）使用 `GetBlueNoiseManager().DitheredTextureSet8SPP()`，输出 R8_UNorm signal + R8_SNorm velocity；旁路只跳过 `DenoiseAO`。
- `RTR`（`RenderPipeline/Raytracing/HDRenderPipeline.RaytracingReflection.cs`）：
  - `:408-445` Performance：`fullResolution = settings.fullResolution || !RayTracingHalfResAllowed()`；`DirGenRTR` → `DeferredLightingRT` → `AdjustWeightRTR`；`if (settings.denoise && !transparent)` 才 `DenoiseReflection`；`if (!fullResolution)` 才 `UpscaleRTR`。
  - `:593-611` Quality：`QualityRTR`；`if (settings.denoise && !transparent)` 才 `DenoiseReflection(fullResolution:true)`。
  - `:614-625` `DenoiseReflection`：`HDReflectionDenoiser.DenoiseRTR`（temporal accumulation + roughness/N·V LUT 的 H/V bilateral）；用 primary `motionVectors`，没有 specular hit distance/MV 输出。
- `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingSubsurfaceScattering.cs:203-219,301-316`：`RenderSubsurfaceScatteringRT` 执行 `TraceRTSSS -> DenoiseRTSSS -> CombineRTSSS`；`DenoiseRTSSS` 用 `HDTemporalFilter.Denoise` 写 SSS history。RR active 时需跳 temporal denoise，但保留 trace/combine，并为最终 SSS 贡献生成 guide。
- `Screen-space shadows`：
  - `Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsDirectional.cs:33-...` 与 `:246-253`：`if (m_CurrentSunLightAdditionalLightData.filterTracedShadow && softShadows) DenoiseDirectionalScreenSpaceShadow`，之后 `WriteScreenSpaceShadow`。
  - `Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsPunctual.cs:41-...` 与 `:283-291`：`if (additionalLightData.filterTracedShadow && props.softShadow) DenoisePunctualScreenSpaceShadow`，之后写入 screen-space shadow array。
- `HDRaytracingManager.cs:787`：`RayTracingHalfResAllowed()` 看 `DynamicResolutionHandler.instance.GetCurrentScale() >= threshold/100`；该方法无相机参数，不在其中暗含 RR gate，B3/B4 须在每个调用点显式以当前相机 `rrActive` 强制全分辨率。
- `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingDeferredLightLoop.cs:228-410`：`DeferredLightingRT` 创建瞬时 `distanceBuffer`（`R32_SFloat`，`:271`）；`:342` raytracing shader / `:390` deferred compute 绑定 `_RaytracingDistanceBuffer`；`RaytracingDeferred.compute:53,82` 读取它做 hit lighting；`RayMarching.compute:58,77,133` 初始写 0、命中写 `length(resultPosInput.positionWS - positionWS)`。**这是 MVP specular hit distance guide 的直接可复用数据源，但需持久化 + miss→MAX 转换 + 覆盖验证（尤其 RTR 路径是否实际写入有效值）。**
- `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingReflection.cs:219-275` `AdjustWeightRTR`：权重/有效性的处理，非降噪，应保留；`:298-...` `UpscaleRTR` 是半分辨率上采样，RR full-res 时跳过。
- `Lighting/ScreenSpaceLighting/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs:392-465`：`DenoiseSSGI` 在 `giSettings.denoiseSS` 时做 temporal+diffuse（可选两轮），`RenderSSGI` 在 `!fullResolutionSS` 时 `UpscaleSSGI`；如果 RR active 且走 SSGI，必须同样旁路/全分辨率或明确禁用。
- `RenderPipeline/HDRenderPipeline.LightLoop.cs:1181-1385` `RenderSSR`：非 RT 路径存在 PBR accumulation/重投影（使用上一帧 color pyramid，`previousAccumNeedClear` 等），并非纯当前帧 raw Monte-Carlo。该源码事实与 RR fresh-noisy input 硬约束冲突；项目契约 C-MODE-01 因此默认禁用非 RT SSR contribution，不把“视觉拖影阈值”作为保留历史累积的理由。若未来要重启该路径，必须先证明 fresh-noisy 语义并按 C-MODE-01 变更流程签收；此处不定义 pass 行为。

### 3.5 GBuffer/材质/法线编码证据

- `Material/NormalBuffer.hlsl:20-44`：`EncodeIntoNormalBuffer(NormalData, out float4)`：`packNormalWS` 为 octahedral 888 编码 + alpha=`normalData.perceptualRoughness`；`DecodeFromNormalBuffer` 反向还原。shader 语义证据是“oct normal + perceptual roughness”，实际 RenderTexture 格式由 HDRP GBuffer/平台配置决定；RR guide 的格式/默认值/解码规则以 C-RT-05/C-RT-07 为唯一契约，不能直接把该 packed 编码当 RGB16F guide。
- `Material/Lit/Lit.hlsl:488-555`：GBuffer 注释列出 Standard/SSS/Anisotropic/Iridescence 等不同布局；`EncodeIntoGBuffer` 先写通用数据，但后续按 material feature 覆盖 GBuffer0/2。不能把 `:488` 注释中的通用初始值当所有像素的最终语义。
- `:640-690` Standard 分支最终把 `outGBuffer0.rgb = diffuseColor`，`outGBuffer2.rgb = FastLinearToSRGB(fresnel0)`；SSS/Transmission 分支在 `:555-640` 及 decode `:780-905` 有不同 packing/reconstruction。`DecodeFromGBuffer` 还原 `diffuseColor`、`fresnel0`、`normalWS`、`perceptualRoughness`、specularOcclusion/SSS/transmission 等。**Guide pack 必须按 material feature 解码，不可对所有 GBuffer0 直接套 Standard 语义。**
- `Packages/com.unity.render-pipelines.core@14.0.12/ShaderLibrary/CommonMaterial.hlsl:29-36`：`PerceptualRoughnessToRoughness(p)=p*p`，`RoughnessToPerceptualRoughness(r)=sqrt(r)`；HDRP 法线/GBuffer 存的是 `perceptualRoughness`。RR 文档要求 linear roughness，并 `EnvBRDFApprox2(SpecularColor, linearRoughness², NdotV)`（见 §1.5）；**项目换算与公式已在 C-RT-06/C-RT-07 冻结**，G1 以固定测试向量验证。
- `Material/Lit/Lit.hlsl` 中 `FillMaterialClearCoatData`（251-266 附近）会修改 `perceptualRoughness/fresnel0`；`PostEvaluateBSDF`（1130-1165 附近）对 clearcoat/iridescence 再修改 `fresnel0`。Guide pack 需要明确采用哪个阶段的 `bsdfData`（建议采用最终着色/与 GBuffer 解码一致的结果，特殊材质作为独立覆盖验证项）。
- 现有 HDRP 的 `NormalBuffer` 与 RR `NormalRoughness` 格式不同，需要 guide pack decode/re-pack；天空/背景默认值见 C-RT-05/C-RT-07。

### 3.6 SSS 与透明/顺序证据

- `HDRenderPipeline.RenderGraph.cs:201-230`：ForwardOpaque → `RenderSubsurfaceScattering` → Sky → AtmosphericScattering → VolumetricClouds → Transparency → TransparentUI。因此：
  - SSS 在 RR 之前，Skin/SSS 必须提供 `ScreenSpaceSubsurfaceScatteringGuide`（否则 RR 会重新处理已经 SSS 过的颜色，或把 SSS 后的差当噪声）；
  - Transparency 在 RR 之前，MVP 需要 `ColorBeforeTransparency` 快照；TransparentUI 单独在 `uiBuffer` 中，经 `FinalPass` 在 post 之后合成，不进入 noisy color。
- `RenderPipeline/HDRenderPipeline.SubsurfaceScattering.cs:125,288`：SSS 由 `FrameSettingsField.SubsurfaceScattering` 控制；实现 guide 时要读取同一 frame settings，不能仅在 Volume 层判断。
- `HDRenderPipeline.RenderGraph.cs:227-280` `RenderTransparency` 内部包含透明 SSR/折射（`RenderSSR(... transparent:true)`、`RenderDistortion` 等），透明/折射会改变颜色、可能写深度/MV；MVP 的 guide/depth/MV 对齐策略需在验证中覆盖。

---

## 4. Unity/Core API 与原生桥参考

- 项目内 `RenderGraph`：`UnityEngine.Experimental.Rendering.RenderGraphModule`（Core 14.0.12 内嵌包），HDRP 使用 `AddRenderPass`/`ReadTexture`/`WriteTexture`/`ImportTexture`/`CreateTransientTexture` 等；`RenderGraph` 生命周期内的 transient texture 不适合作为 Native 长期 tag 对象，RR 采用 persistent `RTHandle` + `ImportTexture`/必要时 copy。
- `RTHandle`/`RTHandles`（Core 包）用于持久 RR 输入/guide/output 分配；需要验证在 HDRP RenderGraph 中 Import 持久 RTHandle 的尺寸/格式/slices 与 `Texture.GetNativeTexturePtr()` 返回有效 `ID3D12Resource*`（S0/S1 spike）。
- `DynamicResolutionHandler`（Core 包）与 HDRP 的 `GlobalDynamicResolutionSettings`：见 §3.3；RR 需要 pinned 固定输入，不把 DRS 变为动态缩放。
- Unity 原生渲染插件/命令缓冲（需在 S0 验证，不凭记忆定 API）：
  - `Texture.GetNativeTexturePtr` 文档：`https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Texture.GetNativeTexturePtr.html`
  - `CommandBuffer.IssuePluginEventAndData` 文档：`https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Rendering.CommandBuffer.IssuePluginEventAndData.html`
  - 本机 Unity 2022.3 的 `IUnityGraphicsD3D12` / `IUnityGraphics.h` 头文件（需从 Unity Editor 安装目录取得）用于确认 `GetDevice`/`GetCommandQueue`/当前 command list 可用性；**不要凭猜测写死接口版本**，N0 记录实际头文件接口版本与可用方法。
- 原生 DLL 构建：MSVC/Windows SDK + `d3d12.lib`/`dxgi.lib` + Streamline 静态/动态库；需明确 C++ 运行时（/MT 或 /MD）与 Unity 进程兼容，避免 CRT/异常跨 DLL；导出纯 C 函数；处理 DLL 搜索路径/pluginDir（可由 Runtime 传绝对路径）。

---

## 5. 项目内第三方/自有插件与资源现状

- `Assets/Plugins/Glx.GraphicsDebugConsole/**`：项目自有的运行时图形调试台，使用 UGUI + TMP；可参考其 `ToolsPageView`/`PipelinePageView`/`InspectorEnumFieldView`/`DebugDropdown`/`DebugConsolePrefabBuilder`/测试模式。若复用，不直接引用 HDRP RR 后端实现，只通过 `IDlssRRRuntimeService` 交互。
- `Assets/ThirdParty/UnityIngameDebugConsole/**`：已存在但本设计不依赖；不修改、不 fork。
- `Packages/manifest.json`：项目依赖 uGUI 1.0.0、TMP 3.0.7、Test Framework（由开发包提供）；无 Streamline/DLSS 第三方包。`Assets/Plugins` 目前没有 Streamline/NVIDIA 插件源码。
- 现有 NVIDIA Unity 模块：HDRP asmdef 的 `versionDefines` 有 `com.unity.modules.nvidia`→`ENABLE_NVIDIA_MODULE`；`DLSSPass.SetupFeature` 用 `NVIDIA.NVUnityPlugin`、`NVIDIA.GraphicsDevice`；该模块/插件只提供现有 SR 接口，**不是** Streamline RR。当前 HDRP SR 可能依赖 NVIDIA Unity 插件安装/模块，实现双模式时不能破坏该 SR 条件编译路径。
- HDRP Runtime tests 已有落点：`Packages/com.unity.render-pipelines.high-definition@14.0.12/Tests/Runtime/Unity.RenderPipelines.HighDefinition.Runtime.Tests.asmdef`（`TestAssemblies` + `UNITY_INCLUDE_TESTS`），`Runtime/AssemblyInfo.cs` 已 `InternalsVisibleTo("Unity.RenderPipelines.HighDefinition.Runtime.Tests")`。因此内部 DLSSPass/RenderGraph gate/bypass 单元与集成断言优先扩展该 Runtime.Tests 程序集，不另造绕过 internal 的公开 API。
- `Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/Unity.RenderPipelines.HighDefinition.Runtime.asmdef`：当前未引用 `Glx.DLSSRR.Contracts`；W1 需由集成者添加引用（注意这是本地内嵌包改动，记录到升级维护清单）。
- `Assets/Plugins/Glx.GraphicsDebugConsole/Runtime/Glx.GraphicsDebug.Runtime.asmdef`：当前引用 HDRP/Core/UGUI/TMP/IngameDebugConsole；若加 DLSS 调试 UI，新增对 `Glx.DLSSRR.Contracts` 的引用，不引用 Native/Runtime（若 Runtime 提供 service 则通过 Contracts 注册表）。

---

## 6. 从对话附件继承的架构结论

附件 `docs/chat/HDRP各信号降噪器为何独立运行.md` 的核心结论（作为设计背景，不重复全文）：

- HDRP 不是四套完全独立实现，而是共享 `HDTemporalFilter`/`HDDiffuseDenoiser` 等组件，但按效果分别调用、分别 history、分别滤波核/分辨率/质量设置。
- 不能简单合并 light buffer 统一降噪的原因：AO/Shadow 是可见性（AO 标量、阴影每灯/角直径/半影几何）；RTGI/RTR 是 HDR radiance（视角/roughness 相关）；解调/调制顺序、时域复用域、滤波核、动态范围/噪声统计、分辨率/格式/设置、消费者/组合顺序都不同。
- 神经式统一重建（DLSS-RR）之所以可行，是因为它接受“统一 noisy radiance + 完整 guide/历史契约 + 上游联合设计”；传统管线要接入它，不能只替换一个降噪 pass，而要做“旁路经典降噪 + 统一 noisy 合成 + guides/常量/历史对齐”。
- 该附件同时列出 HDRP-like 管线接 RR 的 Streamline API 骨架和混合管线修改面，与本设计 §4–§8 一致；本设计将其细化为可独立实施/验证的五条子系统。

---

## 7. 证据缺口 / 实施前必须复核

本研究中的结论必须按证据类型区分，不能把推导或实测假设写成源码事实：

1. **HDRP 源码事实**：由当前嵌入的 14.0.12 源码/行号证明。
2. **Streamline 官方文档事实**：由锁定版本的 Programming Guide/header/API 定义证明。
3. **项目契约推导**：例如 SSR accumulation 与 fresh-noisy 硬约束冲突后，DESIGN 选择默认禁用；必须引用对应 `C-*` 决策，不伪装成上游要求。
4. **GPU 实测**：jitter/MV、resource state、实际 guide coverage、exposure/preExposure、hit distance 有效性等必须由 overlay/捕获/验证层日志证明；代码公式本身不能作为通过证据。


| 待复核项 | 当前证据/假设 | 复核方式 | 所属 Barrier |
|---|---|---|---|
| Streamline 实际版本与 API | Streamline v2.14.16 checkout/tag/commit、关键 headers、Production x64 build hashes、license scope、official production/development package hashes 与外部静态 import audit 已记录；没有统一 Streamline↔NGX 静态版本表作为前提 | **N0 diagnostics 分层结果已记录**：原始 unsigned set 的 Editor run 在 `slInit` 返回 8；official production candidate 的 Editor run因 temporary App ID 0 被拒而 support=32；official signed development candidate 在 owner 更新至 driver `595.97` 后，Editor/Player no-evaluate API diagnostics 均通过并加载 DLSSD/NGX RR，Editor NGX log 无 RR2 driver-floor disablement，故完整 N0 对本机 development scope PASS；不绕过签名校验 | 集成者记录 / 达到 RR2 driver floor 后复验 N0 |
| NGX App ID / 审批状态 | App ID `0` 由 owner 确认用于本机 Windows x64 D3D12 Unity Editor PlayMode 与 StandaloneWindows64 Development Player N0；不是生产/发布授权 | **development-only 子门已按 scope 验证**：signed development diagnostics 在 Editor/Player 接受 App ID 0；production runtime 拒绝 temporary 0。driver `595.97` 下完整 N0 对本机 owner-approved development scope PASS；production 授权仍独立未关闭，证据与批准范围记入 `validation/B0/Environment.md` | owner 提供满足 driver floor 的获授权环境 / 集成者记录 / N0 runtime |
| `slInit` 早于 Unity D3D12 device 的可行性 | 文档明确要求；Unity 时序未验证 | N0 spike：NVIDIA 插件加载/手动 hook/延迟兜底；记录日志/返回码 | N0 |
| Unity 原生 D3D12 device/queue/command list 获取方式 | 需从本机 Unity 头文件确认接口版本 | N0 preparation 可先准备 SDK-independent 的 native event/no-op/copy harness；只有 SDK/App ID 环境门关闭后才执行 N0 runtime（含 `slInit`/support query），在 `IssuePluginEventAndData` 中取 command list 并记录/执行 no-op/copy + restore；不做 RR feature evaluate | N0 preparation / N0 runtime 分阶段 |
| `ID3D12Resource*` 从 RTHandle/Texture 获取与格式/resource state 对齐 | 需验证 Unity 2022.3 D3D12 上 `GetNativeTexturePtr` 返回类型与 RenderGraph/import 关系 | S1/N2：读回/日志验证；必要时使用持久 RTHandle 和显式状态记录 | N2/G0 |
| `eDefault` 与 Preset F、ColorBeforeTransparency/guide 兼容性 | 文档/头文件显示 E/F 支持部分可选 guide，头注释 F 为 latest/default | B2 dev overlay/文档核对，冻结 preset 决策 D9 | B2 |
| HDRP jitter 符号/单位、MV 单位/是否含 jitter | `mvecScale=1.0`/`motionVectorsJittered=eFalse` 已由 HDRP `0.5*clip delta` NDC 存储与 unjittered 矩阵推导冻结于 C-JIT-01/C-RT-04；`jitterOffset` 符号/轴为待 B2 首帧 overlay 验证的冻结假设；现有 SR 的 `jitterX=-taaJitter.x`、`mvScale=-width`、`invertYAxis=1` 仅属 SR，不能直接照抄 | B2 首帧/多帧用 Jitter/MV 日志 + dev overlay + pan 验证；不匹配必须先改 C-JIT-01/C-RT-04 再改实现 | B2/B3 |
| `PerceptualRoughnessToRoughness` 与 RR `EnvBRDFApprox2` alpha 参数 | 项目公式已在 C-RT-06 冻结（`linearRoughness=p²`、`alpha=linearRoughness²`）并带固定测试向量 | G1 按 C-RT-06 测试向量 dump 验证 spec albedo/roughness guide；B2 overlay 复核；不匹配先改契约表 | G1/B2 |
| `preExposure`/`exposureScale` 与 HDRP `ApplyExposure` reset 路径 | 现有 SR 有 [0.35,2] clamp；`DynamicExposurePass` 在 reset 时可能对源应用曝光 | R5a 先冻结注入边界颜色域映射；C5 消费；W2.5 C5 后先过 V4b/G8 guide gate，再由 R5b 做最小真实 RR evaluate 曝光验证（固定/自动/首帧/reset/cut/mode）；不确定帧走经典 fallback | R5a/C5/V4b/R5b/B3 |
| RTR 的 `_RaytracingDistanceBuffer` 在 RTR 路径的语义/有效覆盖 | 复用 `DeferredLightingRT` distanceBuffer，但需确认 RTR raygen 确实写入 world hit distance、miss 值为 0/其他 | G4/B3：导出 guide 调试视图，检查反射命中/天空/非反射像素；必要时改 shader/加 copy pass | G4/B3 |
| Quality RTR 的 hit distance 输出 | 当前 `QualityRTR` 没有暴露 distanceBuffer | **已冻结**：MVP Quality RTR 永不进入 RR active（preflight 先判 `ActiveMode=Off`，Classic Quality RTR 原样执行 `DenoiseReflection`，不进入 RR bypass、不伪造 guide）；Phase 2 另行评估 hit-distance producer（C-MODE-01/D6） | 已冻结（C-MODE-01） |
| Forward/特殊材质 guide 覆盖 | Deferred GBuffer 可解；Forward/特殊材质不写 GBuffer | G2 逐步实现 guide MRT/guide pass + renderable inventory；未覆盖材质显式记录/回退 | G2/B3 |
| 普通 SSS/RTSSS 计算是 final color 还是分离 diffuse；`DenoiseRTSSS` 独立 temporal history | 项目公式已在 C-RT-10 冻结为 `luminance(colorAfterSSS - colorBeforeSSS)`；HDRP RTSSS 有独立 `HDTemporalFilter`，RR active 跳 temporal denoise 见 C-MODE-01 | G6/B8 按 C-RT-10/C-ORD-01 验证 `HDRenderPipeline.SubsurfaceScattering.cs`、`HDRenderPipeline.RaytracingSubsurfaceScattering.cs` + shader 与肤色测试；若需 diffuse 版先改 C-RT-10 | B8/G6/B3 |
| 透明/折射/SSR 的 guide/深度/MV 一致性 | HDRP 透明可能写 MV/深度；非 RT SSR 使用历史 color-pyramid accumulation，DESIGN C-MODE-01 默认禁用该 contribution | 透明/粒子/折射场景测试；必要时禁用透明写 MV/深度或另立 TransparencyLayer 策略；若要恢复 SSR accumulation，必须先证明 fresh-noisy 语义并走 C-MODE-01 变更 | B3/B4 |
| UI 集成方式 | 现有 GraphicsDebugConsole 可承载；是否新增页签/独立面板未定 | 评审决定 R3 落点；核心/验证不依赖 UI | W1/W3 |
| 许可与发布打包 | Streamline 插件/dev DLL/RTX UI 文档的再分发条件 | owner/许可负责人确认许可；SDK 源码/dev DLL 不直接提交；发布只用批准的 rel DLL；B4 归档 `Assets/Plugins/Glx.DLSSRR/THIRD-PARTY-NOTICES.txt`（或项目既有 canonical notices 文件，W0.5 确认实际位置）、DLL 清单/版本/哈希与发布检查结果 | 发布前/B4 |

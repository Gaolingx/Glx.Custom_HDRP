# 02 · DLSS-RR Integration：交接与状态入口

**状态（2026-12-21 rev4 终稿）：rev4 基线为 `8f80e49f10fc1a03dfdc0836c4362effa47a2b54`；rev4 终稿自查修订已提交于 `7a7c2d23ffb80f9912865ed7f44c2fca6f7bab1f`（`7a7c2d2`，父提交为 `8f80e49`）；B0 前 refine/review-fix 为父提交 `7a7c2d2` 之上的单个未推送修订提交（见 `git log -1`）；B0 owner 签收仍待完成。** 未修改 HDRP、Native、Runtime 或 UI 产品代码。契约定义/状态/顺序/三模式矩阵/ABI/失败与验证判据以 [DESIGN.md](DESIGN.md) §0.1 的 `C-*` 索引为唯一权威；本文只报状态/阻塞/下一步，不复述设计。B0 签收后执行 W0.5 Contracts/测试骨架与 N0 spike 准备；**Streamline SDK 实际版本/许可与 NGX App ID/审批状态是 W0.5 内关闭的阻塞项（未关闭不得进入 N0/W1a）**（owner 提供，集成者写入 `validation/B0/Environment.md`）；D9/D10 保持开放验证项（B2/R5a-R5b）。集成者在 Unity 环境执行 N0，通过后才允许 N1/RR Native 实现；首次最小真实 RR feature evaluate 在 W2.5 R5b（任务 V4a/V4b 与 G8 guide gate 通过后）用于曝光验证；B2 做完整最小 RR 首验与 Hard Gates。

| 阅读顺序 | 内容归属 |
|---|---|
| [DESIGN.md](DESIGN.md) | 最终设计：五条解耦子系统（Native Plugin / HDRP Bypass / 双模式 DLSSPass / Guide 契约 / Runtime+UI）、渲染顺序、状态机、Hard Gates |
| [research.md](research.md) | 第三方引用与可复查证据：Streamline 文档/头文件、RTX UI 指南、HDRP 源码行号、Unity API、UI/许可结论与待复核项 |
| [todolist.md](todolist.md) | 任务拆分（N/C/B/G/R/V）、并行波次、Barrier B0-B4、文件所有权、验证矩阵、停止条件 |
| **本文** | 当前状态、已冻结/待确认决策、如何继续、开放风险、验收台账、变更记录 |

---

## 1. 当前结论（状态摘要，设计细节以 DESIGN 为准）

- **结论**：可行，走最小侵入混合管线；范围/非目标/硬约束见 DESIGN §0–§1，硬门禁见 DESIGN §10.2，决策见 DESIGN §11。
- **设计定义**：状态机=C-STATE-01；三模式逐 pass 矩阵=C-MODE-01；顺序=C-ORD-01；Guide=C-RT-01..10；jitter/MV=C-JIT-01；ABI/ticket=C-ABI-01；生命周期=C-LIFE-01；改造符号=C-MOD-01；coverage=C-COV-01；失败=C-FAIL-01；验证=C-VAL-01；环境冻结=C-ENV-01。
- **当前阻塞**：N0 初始化/命令列表风险与 NGX App ID/SDK 许可见 §7；N0 通过前不启动 N1/N2；首次最小真实 RR evaluate 在 W2.5 R5b（任务 V4a/V4b 与 G8 guide gate 之后）；B2 做完整最小 RR 首验与 Hard Gates。
- **MVP 边界**：见 DESIGN §1.1–§1.2 与 §11（D1–D12）；本文件不再列一份。

---

## 2. 决策状态（单一来源：DESIGN §11）

所有 D1–D12 的定义与冻结状态以 [DESIGN.md](DESIGN.md) §11 为唯一来源：D1–D8/D11/D12 已在 rev4 冻结，D9（preset）与 D10（曝光域）为开放验证项（D9: B2；D10: R5a→C5→V4b/G8→R5b 最小真实 evaluate，B2 完整首验）。阻塞项见 §7，不在此重复。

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
- **现有 DLSS**：HDRP `DLSSPass.cs` 是 SR-only，依赖 `ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE`、`NVIDIA.NVUnityPlugin`、`NVIDIA.GraphicsDevice`、`NVIDIA.DLSSContext`；项目当前**没有** Streamline SDK/插件源码或 DLL（仅 `Library/ShaderCache` 有 DLSS 缓存文件），需要后续引入/锁定版本并在 Runtime/Player 配置插件目录。
- **现有参考实现（不要破坏）**：`PLAN/01-GraphicsDebugConsole/docs/*` 与 `Assets/Plugins/Glx.GraphicsDebugConsole/**`（UGUI/TMP 调试台，仅作为可选 RR 调试 UI 参考/宿主）；`Assets/ThirdParty/UnityIngameDebugConsole/**` 与本任务无关，不修改。
- **Git**：当前分支 `main`；rev4 终稿基线 `8f80e49f10fc1a03dfdc0836c4362effa47a2b54`；rev4 终稿自查修订提交 `7a7c2d23ffb80f9912865ed7f44c2fca6f7bab1f`（父提交 `8f80e49`；前序 rev3 `63d77ab`、rev3 复核修正 `41f8d48`）；B0 前 refine/review-fix 为父提交 `7a7c2d2` 之上的单个未推送修订提交（见 `git log -1`）；B0 签收仍待完成。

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
- 引导来源：`Material/NormalBuffer.hlsl:20-44`（octahedral+perceptualRoughness）；`Material/Lit/Lit.hlsl:488-555,640-690,780-905`（GBuffer Layout/Encode/Decode）；`HDRenderPipeline.LightLoop.cs:10-53`（LightingBuffers 分离绑定）；`HDRenderPipeline.RenderGraph.cs:150-235,273-277,310,318,320`（渲染顺序；depth/MV capture pass 固定在 `RenderCustomPass(BeforePostProcess,310)` 后、`RenderAfterPostProcessObjects(318)` 前）；`HDRenderPipeline.SubsurfaceScattering.cs:125,288`。
- 现有 `DLSSPass` 资源 helper：`DLSSPass.cs:13-104`（ViewResourceHandles/CreateCameraResources 等，仅 5 个 SR 输入）。

### 4.2 外部/第三方锚点

- Streamline 文档/头文件快照在研究环境 `/tmp/streamline_docs/`（非仓库持久文件）：`rr.md`（版本 2.14.16）、`main.md`、`hook.md`、`sl_core_types.h`、`sl_consts.h`、`sl_dlss_d.h`、`dlss_dEntry.cpp`、`dlss_d.json`、`rr_checklist.md`、`rr_validation.md`、`rr_skill.md`、`dlss_rr_integration.pdf/txt`；详细引用见 `research.md §1`。
- `research.md §7` 列出了所有实施前必须复核项及所属 Barrier；开工前先看该表，不要假设已解决。

---

## 5. 如何继续（下一次会话直接执行）

### 5.1 B0 文档基线（rev4 终稿自查已完成）

1. rev4 已复核并固化 C-* 契约索引（含 C-ABI-01/C-COV-01/C-MODE-01）、N0 范围、preflight/fallback 时序、测试落点与证据目录规则；rev4 终稿自查修订已提交于 `7a7c2d2`（基线 `8f80e49`），B0 前 refine/review-fix 为父 `7a7c2d2` 之上的单个未推送修订提交（见 `git log -1`），仍待 B0 owner 签收。
2. D9 preset 与 D10 exposure 仍为明确开放验证项（owner/task/acceptance 见 DESIGN §11 与 todolist R5a/R5b）；实现不能自行猜。
3. **W0.5（N0 前）前置阻塞**：Streamline SDK 路径/实际版本/许可、NGX App ID 与审批状态（`STATE/DATE/OWNER`）由 owner 提供并写入 `validation/B0/Environment.md`；缺失/未获批时不得启动 N0，RR 回退经典路径；不要把 SDK 全量/Dev DLL 直接提交。
4. Unity executable/project path、OS build、MSVC/Windows SDK 版本、batch test commands/filters、D3D12 RTX GPU/driver 与 uGUI/TMP/Test Framework 版本尚待 W0.5 写入 `validation/B0/Environment.md`。

### 5.2 第二步：W0.5 骨架（集成者，不能交给并行子代理抢）

按 `todolist.md §3.1` 创建：

- C0 Contracts：`RequestedMode / ActiveMode / Availability` 三字段、failure code/reason、`IDlssRRRuntimeService`/`IDlssRRBackend`、viewport/frame/resource DTO；HDRP 只引用 Contracts。
- `Runtime/Glx.DLSSRR.Runtime.asmdef`（WP-R owns managed P/Invoke/service）、Native 目录（WP-N owns C++ ABI/queue）、项目侧 EditMode/PlayMode test asmdef、Shared Fakes；HDRP Runtime.Tests asmdef 已存在，在其 `Tests/Runtime/RayTracingRR/<WP>/` 增测试，不建重复 asmdef。
- HDRP new partial/guide 文件骨架；集成者建立 W1 恒返回 Off 的 `FinalizeRRPreflight(HDCamera, CullingResults)` 签名 stub，供 WP-B 接线并保证 B1 可编译；C3 fake 功能实现放 W2a；HDRP Runtime asmdef 的 Contracts reference 由集成者独占；创建/复用 Windows Player build entrypoint。
- 记录 C-ENV-01 全部字段（Unity executable/project path、OS build、MSVC/SDK 版本、EditMode/PlayMode filter/XML/log commands、Windows build target、RTX GPU/driver、Streamline SDK version/path/license、NGX App ID 审批状态）到 B0 Environment。
- 下发 W1 brief：WP-N 只准备 N0，集成者跑 Unity N0；N0 pass 后 WP-N 才做 N1；WP-C（C1/C2）、WP-B（B1-B5/B8）、WP-G（G0/G1/G3a）、WP-R（R0/R1a/R2a/R5a）、WP-V（V0）。G3b、R1b/R2b 与 Native 实接放 W2；所有子代理不启动 Unity，不直接写 `PLAN/**`；Unity/Barrier/证据归档由集成者执行。

### 5.3 第一轮需要做的事情（按顺序）

1. **B0 收口**：owner 签收 v4 的 C0 DTO/接口/状态、service/backend 边界、owner/文件矩阵、early candidate/final preflight、两类 fallback、coverage fail-closed、测试与清理规则；D9/D10 保持带 owner 的开放验证项。rev4 终稿基线 `8f80e49f10fc1a03dfdc0836c4362effa47a2b54`；rev4 终稿自查修订提交 `7a7c2d23ffb80f9912865ed7f44c2fca6f7bab1f`（`7a7c2d2`）；B0 前 refine/review-fix 为父 `7a7c2d2` 之上的单个未推送修订提交（见 `git log -1`）；不把提交本身当成 B0 签收。
2. **W0.5 骨架**：建立 Contracts/Runtime/Native/测试目录与 asmdef；给 HDRP Runtime 与现有 Runtime.Tests asmdef 增加 Contracts reference；固定 `validation/B0/Environment.md` 的 Unity batch commands、Contracts/Runtime EditMode、项目 PlayMode、HDRP Runtime.Tests 三类 filters、XML/log 统计规则、Player build entrypoint；不改渲染行为。
3. **N0 spike preparation + integrator run**：WP-N 准备最小 C++/步骤；集成者在 Unity 2022.3.62f1 D3D12 Editor/Player 验证 `slInit` 候选时机、`slSetD3DDevice`/support query、device/queue/command list、render event 与无 Streamline feature 的 no-op/copy+restore；记录 Editor/Player 差异并输出 pass/fail Report。N0 不执行 `slEvaluateFeature(kFeatureDLSS_RR)`；N0 fail 时停止 N1/N2/RR Native 主线。
4. **W1 受门控准备**：WP-C（C1/C2）、WP-B（B1-B5/B8）、WP-G（G0/G1/G3a）、WP-R（R0/R1a/R2a/R5a）、WP-V（V0）；N0 pass 后 WP-N 才做 N1。G3a/R1a/R2a 只做 contract/mock，不等待真实 Native。
5. **B1 Barrier**：集成者按 B0 命令跑编译、EditMode、PlayMode mock/SR regression；审阅 N0/N1；仅 B1 通过后启动 W2 Native/real integration。
6. **W2a/W2b**：W2a 并行 Native N2/N3、fake C3、G2/G3b/G4-G8、B6 与 B7a sampling audit、R2b/R3/R4a/R6a/任务 V1–V4a，N2 ABI 就绪后接 R1b；N4 完成后 W2b 才接 C3 real/C4/R4b/R6b，再接依赖 C4/R4b 的 B7b reset/history integration（C4→R4b/B7b，C3 real→R6b）。
7. **W2.5 顺序**：R5a 已冻结后由 C 接 C5（BeforePost capture/fallback prefill/evaluate callsite），C5 完成后依次跑 V4b/G8 guide gate 与 R5b 最小真实 RR evaluate 曝光验证；不能让 R5/C5 互相等待。B7b reset/history integration 依赖 C4+R4b，在 W2b 接线，不阻塞 W2a 的 B7a sampling audit。
8. **B2/B3**：在 RTX 真机执行真实 RR/guide/motion/coverage/fallback/Player/perf 证据；B3 对 unsupported content 使用 coverage preflight + classic fallback 证据，不把错误 guide capture 算作支持。

### 5.3.1 B0 签收检查项（引用，不复述契约）

唯一契约定义见 DESIGN §0.1，签收只核对以下 ID 是否闭合；如本文件与 DESIGN 不一致，以 DESIGN 为准：

- 依赖方向/不变量 → C-DEP-01；环境冻结与阻塞回填 → C-ENV-01。
- 状态机、preflight、fault latch → C-STATE-01；三模式逐 pass 矩阵 → C-MODE-01；改造符号 → C-MOD-01。
- ABI/C# interop、事件 ID、submissionId、资源语义 → C-ABI-01；生命周期/同步点 → C-LIFE-01。
- 引导逐字段 → C-RT-01..10；顺序/捕获点 → C-ORD-01；content profile/coverage → C-COV-01。
- jitter/MV 归属与冻结值 → C-JIT-01；失败分类/日志 → C-FAIL-01；验证输入/dump/阈值/gate → C-VAL-01。

跨文件改动走 todolist 文件所有权矩阵（单阶段唯一 owner，见矩阵注释）。

### 5.4 Barrier 操作与产物规则（摘要）

- **B0**：事实/接口/owner/测试/cleanup baseline 完成；D9/D10 保持有明确 owner 的开放验证项。
- **B1**：WP ready → 集成者按 `validation/B0/Environment.md` 固定命令跑编译/EditMode/PlayMode/SR regression；N0 已由集成者实测并签收；输出 XML/log/summary。
- **B2**：C5 + V4b/G8 guide gate + R5b 最小真实 RR evaluate 曝光验证完成后，RTX 真机 Editor PlayMode + dev overlay 完整最小 RR 首验/多帧验证；满足 Hard Gates 初验；否则修复，不得带病进 B3。
- **B3**：任务 V5–V9 通过；Player 冒烟/coverage preflight/fallback/cleanliness/perf 证据齐全；确认 SR/Classic 回归。
- **B4**：最终代码审查、许可/发布清单、文档回填、产物清理/留存、owner handoff；Phase2 另批。
- WPs 不直接写 `PLAN/**`；向集成者返回报告内容/测试 XML/log/capture metadata。Barrier 结论归档到 `validation/B0`–`B4/`；追溯证据另按 `validation/evidence/V1`–`V9/Run-nn/` 归档，Barrier Summary 必须引用对应 evidence path/Run，二者编号不可混用。
- 每个 evidence Run 保留 Summary、Issues（无问题也写明观察范围）、有自动化测试时的 XML、可判读 overlay/status screenshot；任务 V5/任务 V6 另存 guide 值/coverage，任务 V7–任务 V9 保存按模式命名的代表捕获。完整 raw logs/videos/RenderDoc dumps/dev overlay 连拍留在项目外或 gitignore staging，并记录文件名、大小、SHA-256；B4 后不自动删除外部文件。只清理本任务创建的临时 build/spike output/重复日志，不删除用户已有数据。

---

## 6. 高风险主题索引（实现前只读 DESIGN 对应契约）

| 主题 | 唯一来源 |
|---|---|
| `DLSSPass` 双后端拆分、不要混用 SR context/table | C-MOD-01、C-MODE-01 |
| RR/SR/TAA/DRS/DOF/Post 的互斥与门控 | C-MODE-01 |
| RTAO/RTGI/RTR/Shadow/SSGI/RTSSS 的保留/跳过与 raw 数据源 | C-MODE-01 |
| Guide 字段/格式/默认值/线性/world normal/roughness/hit distance/SSS | C-RT-01..10 |
| Jitter/MV 归属、单位、符号、缩放与相位 | C-JIT-01 |
| 曝光域与 `ApplyExposure`/reset | DESIGN §8.1、§5.5、D10 |
| 原生资源生命周期、submission ring、命令列表恢复、flush/shutdown | C-LIFE-01、C-ABI-01 |
| 失败、fallback copy、fault latch、状态字段 | C-STATE-01、C-FAIL-01 |
| 验证输入/dump/阈值/gate | C-VAL-01 |

---

## 7. 待确认风险/开放问题（交接首要清单）

| 项 | 状态/影响 | 负责/解决 Barrier |
|---|---|---|
| N0：`slInit` 与 Unity DXGI/D3D12 时序 + 原生 command list 获取 | **最高阻塞风险**，未验证 | WP-N / B1（N0） |
| NGX App ID 与审批状态 | **W0.5（N0 前）前置阻塞**：`STATE/DATE/OWNER` 记录于 `validation/B0/Environment.md`；缺失/未获批不得进入 N0，RR 回退经典（C-ENV-01） | owner 提供 / 集成者记录 / W0.5 |
| Streamline SDK 版本/许可/放置路径与 Dev DLL 策略 | **W0.5（N0 前）前置阻塞**：实际版本/路径/许可由 owner 确认并记录（C-ENV-01）；未关闭不得开始 N0；不提交全量/Dev DLL | owner 提供 / 集成者记录 / W0.5 |
| `eDefault` vs `Preset F` 与 ColorBeforeTransparency 兼容 | 决定 D9 未冻结 | B2 实测（C/G/R） |
| `preExposure` clamp / ApplyExposure / 自动曝光历史域 | D10；先 R5a 契约，后 R5b 验证 | R5a/C5/V4b/G8/R5b / B2-B3 |
| RTSSS temporal denoiser + SSS guide 公式/顺序 | 公式与顺序已在 C-RT-10/C-ORD-01 冻结；B8/G6 验证 | B8/G6 / B2-B3 |
| HDRP jitter 符号/轴映射、mvecScale、MV 哨兵（C-JIT-01/C-RT-04） | `jitterOffset` 符号/轴为待 B2 首帧 overlay 验证的冻结假设；`mvecScale=1.0`/`motionVectorsJittered=eFalse` 由 HDRP NDC 0..1 MV 存储与 unjittered 矩阵推导；不匹配先改契约表 | B1/G3b / B2 |
| `EnvBRDFApprox2` 与 `PerceptualRoughnessToRoughness` 对齐 | 已在 C-RT-06 冻结公式与测试向量；G1 验证 | G1 / B2 |
| RTR Performance `_RaytracingDistanceBuffer` 语义与 miss 值；Quality RTR 无输出 | 影响 G4/MVP 范围；契约见 C-RT-08/§7 | G4 / B2 |
| Forward/特殊材质 guide 覆盖（Hair/Fabric/Eye/AxF/Decal） | 完整性认证规则见 C-COV-01 | G2 / B3 |
| SSS 公式（final color vs diffuse）与 HDRP SSS 顺序 | 已在 C-RT-10/C-ORD-01 冻结；影响皮肤效果 | G6 / B2-B3 |
| 透明/折射/SSR accumulation 与 depth/MV 覆盖策略 | 影响粒子/反射鬼影 | G5/B6 / B3-B4 |
| 本机 Unity 2022.3 批处理路径 / RTX 测试机 / Editor+Player | 未记录；影响 Barrier 执行 | 集成者 / W0.5 |
| Native 资源生命周期/D3D12 state/命令列表恢复 | 高风险，需反复测试 | N0/N3/C4 / B2 |
| PostProcess SR-only gates / RR-only facade creation / PostProcess disabled | 可能静默跳过 RR 或在错误颜色域执行 | C5 + B1；RR-only/mock 验证 / B1-B2 |
| Early eligibility 与 Resize 后 final preflight 的状态交接 | 若提前写 ActiveMode，会在尺寸/coverage 未确认时 bypass；GPU producer mask 尚未执行不可用于 preflight | W0.5 stub + B1 callsite 传入 `CullingResults`；C3 fake 后由 WP-C 汇总 WP-G 的 CPU coverage/resources/exposure，在 RenderGraph 构建前选择 route；producer written mask 留给 G8/B3 验证 |
| HDRP Service 与 Backend 双状态机 | ActiveMode 可能由 HDRP/Runtime 重复计算 | C0：HDRP 只调用 RuntimeService，HDRP 决定 per-camera ActiveMode，Runtime 保存 backend 状态并接收 report / B0-B1 |

---

## 8. 验收台账与证据索引

- 当前：`validation/` 尚未创建；B0 尚未由 owner 签收（本次复核已把 B0 出口条件补齐）；目前只有四份计划文档与聊天附件，无产品/测试实现证据。
- Barrier 目录 `validation/B0`–`B4` 保存 Summary 和必要的门禁附属报告；例如 `validation/B1/N0/Report.md`、`validation/B2/WP-B/B6-Audit.md`、`validation/B2/WP-G/G8-GuideContract.md`。这些路径不构成第二套 canonical evidence bundle。
- 可追溯证据包统一存入 `validation/evidence/V1`–`V9/Run-nn/`，raw logs/视频/RenderDoc dump 默认放 git worktree 外的本机 `validation-local/Vn/Run-nn/`（绝对根路径写入 B0 Environment）；若不得不放 worktree 内，先设精确本地 ignore 并用 `git check-ignore -v` 验证。每个 Barrier Summary 引用具体 Vn/Run。包内保留环境/命令/结果 Summary、Issues、自动化测试 XML（适用时）、可判读 overlay/status 截图，以及该版本要求的代表捕获/metrics。
- 证据要求：命令可复跑、测试结果明确、日志包含 requested/active/渲染尺寸/jitter/MV scale/reset/guide 缺失/fallback reason；不得只附主观截图。

---

## 9. 变更记录

- **2026-12-21 rev0**：基于聊天附件、HDRP 14.0.12 源码核对、Streamline 文档/头文件快照（2.14.16）与调研结论，完成 `DESIGN.md`、`research.md`、`todolist.md`、`HANDOFF.md`；确定五条解耦子系统、双模式 `DLSSPass` 复用边界、MVP 范围/回退/Barrier 与 N0 前置风险；无产品代码改动。
- **2026-12-21 rev1**：完成初轮事实与执行复核；修正 N0/N1 顺序、R5a→C5→R5b 依赖、Contracts 状态命名、Native/managed ownership、RenderGraph guide producer/callsite owner、RTSSS bypass、fixed per-camera resolution gate、preflight/当前帧 fallback、test 落点/批处理命令模板、canonical evidence 与临时产物清理规则；无产品代码改动。
- **2026-12-21 rev2**：按复核附件拆分 R1/R2/R4/R6、G3 的 mock 与 Native/管线接入阶段；补齐 PostProcess RR-only/asset injection/SR mask/AfterPost/FinalPass/disabled 门控、`HDCamera.UpsampleSyncPoint()` 和无参 half-res helper 边界；明确 early eligibility 与 Resize 后 final preflight、HDRP-only RuntimeService facade、coverage report owner、fallback/output descriptors、Runtime.Tests asmdef reference 和 Git 状态；仍无产品代码改动，待 B0 签收。
- **2026-12-21 rev3**：复核 N0 不做 RR evaluate、统一 content profile snapshot 类型、补齐 HDRP Runtime.Tests 单独 filter、明确 preflight failure 与 enqueue/evaluate failure 的不同帧内行为，并统一 Barrier 与 V1–V9 evidence Run 目录及留存规则；补齐 `BeforePostSpatialFallbackPass`、`CullingResults`/CPU coverage 边界、W0.5 preflight stub、`QueueFailed`/`SpatialFallback` 与 Runtime 单写者语义、Barrier 附属记录规则；已提交于 `63d77ab6641ce3003cb0c990ecd9e30473facb0e`，无产品代码改动。
- **2026-12-21 rev3 review corrections**：统一 `ActiveMode` route 与 `LastExecutionOutcome` 成功语义；修正当前 Git/commit 状态；把 B7 sampling audit 与依赖 R4b 的 history reset 分到 W2a/W2b；明确 content profile 是内容完整性认证、`CullingResults` 仅可作经验证的额外审计；将 raw evidence 默认移出 git worktree 并补 `git check-ignore` fallback 规则；已提交于 `41f8d48e8afc4130b11f428c36709bb9338800c8`，无产品代码改动。
- **2026-12-21 rev4（终稿）**：新增 DESIGN §0.1 `C-*` 契约索引与单一定义规则；补齐 C-ENV-01 环境/版本冻结（含 Streamline 实际版本与 NGX App ID 阻塞）、C-RT-01..10 引导逐字段契约、C-JIT-01 jitter/MV 归属与 `taaJitterScale` 门控、三模式门控初稿（后合并/拆分为最终 C-MODE-01 与 C-COV-01）、C-MOD-01 改造符号（明确 HDRP 14.0.12 无 `IUpscaler`）、C-ABI-01/C-LIFE-01 生命周期、C-FAIL-01 失败分类表、C-VAL-01 固定输入/guide dump/artifact 判定清单；拆分 B7a/B7b 消除自依赖；对齐 D9/D10 单一描述；已提交于 `8f80e49f10fc1a03dfdc0836c4362effa47a2b54`，无产品代码改动。
- **2026-12-21 rev4 终稿自查修正**：已提交于 `7a7c2d23ffb80f9912865ed7f44c2fca6f7bab1f`（`7a7c2d2`，父提交 `8f80e49`，无产品代码改动）：解决契约多处定义/冲突并收敛单一定义：C-ABI-01（§4.3 全顶层 structSize、枚举值域、所有排队 API 输出 submissionId、C# interop structs）、C-LIFE-01（§4.6 early/final gate、flush/shutdown、submission ring）、合并三模式矩阵为 C-MODE-01（§5.3，移除旧独立禁用清单 ID）、新增 C-COV-01（§6.5 content profile/coverage fail-closed）、C-ORD-01 按实测 HDRP RenderGraph 顺序重写、C-JIT-01 冻结 jitterOffset/mvecScale/motionVectorsJittered、C-RT-03/04/06/10 冻结捕获点与公式、C-VAL-01 明确阈值/gate；HANDOFF/todolist/research 去除重复定义并改为 ID 引用；SDK/NGX 统一为 W0.5（N0 前）阻塞。
- **2026-12-21 rev4 B0 前 refine（历史 draft，已废止）**：历史 draft `8a71136` 已被本提交取代，不在当前 main 历史；以下 refine 内容保留于当前未推送修订提交（无产品代码改动）：修正 Git 状态元数据与引用；新增 `GLX_RR_E_PENDING` 区分 pending 与设备故障；C-MODE-01 冻结 SSR 默认保留与 `stabilizeCoC` 默认不进入 SR 专属分支（失败/变更只能走契约更新）；修正 HANDOFF C-RT-08 引用；补充 DXGI_FORMAT 固定映射与 C0 业务 DTO 字段（C-ABI-01/§6.5）；C-JIT-01 补充 `mvecScale=1.0` 的单位推导与 B2 失败流程（review-fix 修正为 `0.5*clip delta` 的 NDC 存储与 `motionVectorsJittered=eFalse`）；R5b 曝光阈值并入 C-VAL-01 item8，补充指标度量定义与一次性 baseline 校准；明确任务 V4 执行 owner 为 WP-V、G8 提供测试/工具，裸 V4/V5/V6 改为任务编号；interop 说明改为对应 `GlxRR*` 结构并补 `[UnmanagedFunctionPointer(CallingConvention.StdCall)]`。
- **2026-12-21 rev4 review-fix（当前未推送修订）**：修正 C-RT-04/C-JIT-01 的 MV 存储公式为 `0.5*(positionCS.xy/w - previousPositionCS.xy/w)`、NDC `[-1,1]`，补充 `forceNoMotion` 哨兵 `x>1` 归零与 `FrameSettingsField.MotionVectors` 关闭 fail-closed；MV 使用 unjittered 矩阵，`motionVectorsJittered=eFalse`；`jitterOffset` 符号/轴标记为待 B2 首帧 overlay 验证的冻结假设；C-LIFE-01 冻结主线程预备 ticket + `RRBeforePostPass` 同一 CommandBuffer 的 CREATE→ALLOCATE→capture/fallback→EVALUATE 顺序与可执行的入队/执行失败协议，并增加 viewport create/allocate failure 行；C-ORD-01 重排 step 11/12；N0 仅验证 D3D12 copy/state restore，N3 开工先完成同 command list `slAllocateResources`→`slEvaluateFeature` 准入验证；G3b 在 `HDRenderPipeline.RenderGraph.cs` 的 `ResolveMotionVector(232-235)` 后、`RenderPostProcess(320)` 前插入独立 depth/MV capture pass；服务/Backend/快照增加 VRAM 接口；C-VAL-01 调整 Laplacian 基准为 Classic、明确 item3 亮度差、item4 按 guide 适用像素/默认值、item5 覆盖面积定义，补充基线校准；C-MODE-01 去除重复源码行号并冻结 Quality RTR 在 MVP 永不进入 RR active；`DlssRRRenderEventTicket` 归位 §4.3，导出函数统一 `GLX_RR_CALL`/FunctionPtr；统一任务编号引用、环境文件命名与 W0.5 阻塞措辞；无产品代码改动。
- **2026-12-21 rev4 B0 冻结前补修（当前未推送修订）**：C-LIFE-01/C-FAIL-01 明确 Evaluate event 最开头检查 viewport allocate 状态，未成功则跳过全部 Streamline API（含 token/constants/options/tags）并走 Native fallback；`slDLSSDSetOptions` 统一只在 Evaluate event 每帧调用，失败归入 evaluate failure；新增 rebuild 协议（final preflight 后主线程 rebuild flush → RELEASE → CREATE → ALLOCATE → EVALUATE，MVP 不用 Update，旧资源在新 EVALUATE 前不得复用）；C-ORD-01 step 12 区分既有 StopNaNs/DynamicExposure 独立 pass 与 C5 单一 `RRBeforePostPass`，补充全部 ticket 均入队才 emit 的条件；final preflight 的 viewport 检查明确只查逻辑 handle/descriptor/候选资源，不包含 `slAllocateResources`；G3b depth/MV capture pass 精确锚定到 `RenderCustomPass(BeforePostProcess,310)` 之后、`RenderAfterPostProcessObjects(318)` 之前；统一真实 evaluate 链为 V4a/V4b+G8 gate → W2.5 R5b 最小曝光验证 → B2 完整最小 RR 首验（V4 分 V4a W2a/V4b W2.5）；无产品代码改动。

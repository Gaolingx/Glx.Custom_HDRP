# 01 · GraphicsDebugConsole：交接与状态入口

**状态（2026-12-19 rev2）：W0 设计冻结完成，B0 通过。代码、prefab、资产均未创建/修改；实现从 W1 开始。** 本目录当前只有 4 份设计/计划文档。下一步按 [todolist.md](todolist.md) §4 启动 W1 的 4 个并行子代理，优先产出 S4 技术 spike 结论；UI 按 DESIGN §5.1 详细层级/线框与 §5.1.2 参数搭建，响应式任务 U8 与 V11/V12 随 WP-C 一并进入 W1/W2 门禁。

| 阅读顺序 | 决策归属 |
|---|---|
| [DESIGN.md](DESIGN.md) | 最终设计：产品范围、三层解耦架构、冻结接口契约、UI/调度/重建保护、白名单与覆盖、验证与风险 |
| [research.md](research.md) | 引用资源：uGUI/TMP、RuntimeInspector（MIT，参考架构）、IngameDebugConsole v1.9.1（已导入 MIT）、Unity/HDRP API 源码行号证据、资产特性覆盖表 |
| [todolist.md](todolist.md) | 任务拆分（WP-A…WP-H、C/S/U/T/I 编号）、依赖、并行波次与 Barrier 协议（B0–B3）、文件所有权、验证矩阵、停止条件、状态表与执行日志 |
| **本文** | 当前结论/状态、已冻结决策、如何继续、待验证风险、开放问题、验收台账、变更日志 |

---

## 1. 当前结论（TL;DR）

- 系统**可行**，但必须按两条成本路径设计：
  - **A 层（轻量实时）**：Quality 预设切换（`QualitySettings.SetQualityLevel` + 每档绑定 RP asset）、`Application.targetFrameRate`、`QualitySettings.vSyncCount`、`Screen.SetResolution`/全屏模式——公开运行时 API，可直接做。
  - **B 层（重、需重建）**：运行时细改 HDRP RP asset，经公有属性 `HDRenderPipelineAsset.currentPlatformRenderPipelineSettings` 写回；注释明确赋值会从零重建管线，且写回仅在 `GraphicsSettings.currentRenderPipeline == this` 时才走 `base.OnValidate()`——**必须先在 S4 spike 实测确认重建行为与超时窗口**，并准备降级（只读 + 预设切换）。
- **架构已冻结**：三层程序集（`Core` 纯逻辑 / `UI` UGUI 视图 / `Runtime` 唯一 HDRP+Unity 适配层）+ `LateUpdate` 单点排空调度器 + 命令合并 + 重建状态机 + 会话快照/草稿/恢复。UI 程序集不引用 HDRP，靠 asmdef 依赖强制。
- **UI 已冻结**：拖入 prefab 即用；右侧半透明悬浮球（拖拽 + 自动吸附）；展开默认是 Quality 预设页（`GraphicsType` 枚举 ↔ 6 档），另有 Display / Pipeline / Tools 页；字段树借鉴 RuntimeInspector 的描述符 + drawer + 池化 + 4Hz 刷新，但用强类型白名单委托（不用反射访问 HDRP struct）。prefab 详细层级/线框示意/布局参数见 DESIGN §5.1、§5.1.1、§5.1.2；**响应式规范见 DESIGN §5.7**：横屏（aspect≥1.2）右侧抽屉、竖屏（<1.2）底部 Bottom Sheet（0.72H，55%~86% 夹紧）、Compact 断点（PanelW<480 或 safeH<520 或 safeW<640）、`MinTouch=clamp(48*dpiScale/scaleFactor,44,120)`、折叠/分屏/旋转统一按视口+安全区变化 1 帧合并重排（只写锚点尺寸，保留 Tab/草稿/展开态），验收标准 R1–R9（`UiViewportWatcher` 稳态 0 分配）。
- **构建约束已确认**：HDRP 打包时按质量档/默认资产/场景依赖等 HDRP 资产并集裁剪变体；本项目质量档绑定的 3 个资产 SSR/RT 均为 0，只有默认资产 `HDRenderPipelineAsset.asset` 开了 SSR/RT。因此运行时特性开关必须走 `DebugFeatureCoverage`（Editor 按构建口径生成）+ 默认拒绝，不能凭 UI 随意开。

---

## 2. 已冻结决策（详见 DESIGN §10）

| 编号 | 决策 |
|---|---|
| D1 | 三层程序集 + Editor/Tests 独立；UI 不引用 Runtime/HDRP，Core 不引用 UI/HDRP/UnityEditor |
| D2 | 单点排空在 `LateUpdate`；切档/写回只经 `DebugSchedulerCore` 状态机；重建期间命令按 Key 合并延迟到 Idle 后一次应用 |
| D3 | RP 细节编辑 = 白名单描述符 + 强类型 getter/setter 委托 + 草稿/Apply/Reset/Restore；v1 所有 RP 写回均标记需重建 |
| D4 | 特性开关默认拒绝；`FeatureCoverageGenerator` 按 HDRP 构建资产集口径生成 `Config/DebugFeatureCoverage.asset`；仅允许在覆盖范围内从关→开 |
| D5 | 日志导出优先复用 `DebugLogManager.GetAllLogs`，无实例回退自有 ring buffer；不改/不 fork IngameDebugConsole |
| D6 | Prefab 预烘焙 UGUI（由 Editor 构建器生成），运行时不代码搭建 UI；Bootstrap 做单例、`DontDestroyOnLoad`、EventSystem 自建、退出恢复 |
| D7 | v1 主验收平台 = Editor PlayMode + Windows Standalone；Android 仅保证不报错与安全区适配 |
| D8 | 响应式契约：CanvasScaler 固定 ref 1920×1080/match 0.5 不改 match；`aspect>=1.2`→LandscapeDrawer，否则 PortraitSheet；Compact 断点与 MinTouch 公式见 DESIGN §5.7；折叠/分屏按视口+安全区变化事件 1 帧合并重排，只写锚点/尺寸不重建页面；R1–R9 验收不可降低门槛（V11/V12、U8） |

---

## 3. 已核实事实（交接必须知道的锚点）

- 环境：Unity 2022.3.62f1（`ProjectSettings/ProjectVersion.txt`）、HDRP/Core 14.0.12（包源码在 `Packages/`）、uGUI 1.0.0、TMP 3.0.7、Test Framework 1.1.33、旧 Input Manager（`ProjectSettings.asset:860 activeInputHandler: 0`）、Linear 色彩空间。
- Quality：6 档，默认档 index 1（Low）；Very Low/Low→`HDRP Performant`，Medium/High→`HDRP Balanced`，Very High/Ultra→`HDRP High Fidelity`；Graphics 默认→`HDRenderPipelineAsset.asset`（`QualitySettings.asset:7,10-292`；`GraphicsSettings.asset:39`）。同资产档位间切换不触发管线重建。
- 资产特性：Performant/Balanced/HighFidelity 的 `supportSSR=0`、`supportRayTracing=0`；HighFidelity `supportSSGI=1`；默认资产 `supportSSR=1/SSGI=1/supportRayTracing=1/msaa=4`；四个资产 `allowShaderVariantStripping=1`（各资产 :17,:20,:36,:49/:52,:60/:62,:289）。
- 运行时写回：`HDRenderPipelineAsset.currentPlatformRenderPipelineSettings` 公有 get/set（`HDRenderPipelineAsset.cs:100-104`，注释：整条管线重建）；`OnValidate` 门控（同文件 :58-67）；`RenderPipelineSettings` 为 public struct（`RenderPipelineSettings.cs:24`，字段 :203-420）。
- 构建裁剪：`HDRPPreprocessShaders.cs:267-400`（`GetAllValidHDRPAssets`:327、`TryGetRenderPipelineAssets`:345、`HDRPAssetBuildLabel`:375；收集实际参与构建的 HDRP 资产）+ `HDRPShaderVariantStripper.cs:10-60`（`active`:17、`CanRemoveVariant`:41；遍历所有资产并集裁剪，任一资产需要即保留）。
- 现有插件：`IngameDebugConsole` v1.9.1（MIT，`Assets/ThirdParty/UnityIngameDebugConsole/`），`DebugLogManager.Instance`、`GetAllLogs()`（`DebugLogManager.cs:1478`）、`SaveLogsToFile(string)`（:1547）、`DebugLogConsole.LogSystemInfo()`（`DebugLogConsole.cs:296`）、`DontDestroyOnLoad`（`DebugLogManager.cs:435`）。
- 现有脚本：仅 `Assets/Scripts/Fps.cs`（`Awake` 里把 `Application.targetFrameRate` 设为 1024，第 73 行）——**新系统独立实现 PerfSampler，不复用、不修改它**。
- 参考架构：RuntimeInspector 为 MIT；核心模式是 InspectorField/ExpandableInspectorField + BindTo(getter,setter) + 池化 + 默认 4Hz 刷新 + Settings/Skin（来源：上游 README，见 research §2）。

---

## 4. 仓库当前状态

- 已有：本目录 `PLAN/01-GraphicsDebugConsole/docs/{DESIGN.md, research.md, todolist.md, HANDOFF.md}`（W0 产出）。
- 尚未创建：`Assets/GraphicsDebugConsole/` 下的全部程序集、脚本、Editor 构建器、prefab、主题、覆盖资产、测试。
- 未修改：任何现有脚本、场景、资产、`ProjectSettings`、`Packages`、`ThirdParty`。
- 提交状态：W0 文档为新增未提交内容（`PLAN/` 下，工作区其余无改动）；是否提交/如何提交由 owner 决定。

---

## 5. 如何继续（下一次会话直接执行）

### 5.1 先做的事（集成者）

1. 让 owner 知晓 **Q1–Q4**（§7），其中 Q1/Q2 影响 W2 页面范围，不阻塞 W1；若 owner 未回复，按文档推荐默认值推进。
2. 在 W1 开始前创建目录/asmdef/测试 asmdef 骨架与 `Tests/Shared/Fakes/`（DESIGN §3.2 布局），避免 4 个并行子代理建同名文件；可先不写实现。
3. 集成者先建好：目录骨架、全部 asmdef（Core/UI/Runtime/Editor/Tests，含 Editor-only 平台与 `UNITY_INCLUDE_TESTS` 约束）、`Tests/Shared/Fakes/`、`.gitignore` 如需；明确 **asmdef / prefab / Theme / Config / PLAN / validation 只归集成者**（DESIGN §3.3 模块改动清单）。再按 `todolist.md` §4.4 模板下发 4 个并行 brief：WP-A（Core）、WP-B（Runtime 后端 + S4 spike）、WP-C（UI 外壳 + prefab builder + **U8 响应式求解器/指标**，prefab 必须按 DESIGN §5.1/§5.1.2/§5.7 搭建）、WP-D（工具服务）；强调“**子代理不得启动 Unity**，只写代码与测试”。
4. 特别要求 WP-B **最先**产出 S4 spike 结论（Editor PlayMode + Windows Player 各测一次写回；记录 `RenderPipelineManager.currentPipeline`/`GraphicsSettings.currentRenderPipeline` 前后实例、帧数、`OnValidate` 门控影响、失败时的受控刷新手段），并把结论回填 DESIGN §6.2 与本文 §6。

### 5.2 Barrier 操作流程

- **B1**：4 个 WP 全部 ready 后，集成者用**一次** Unity 2022.3.62f1 运行完成：编译（Editor + Player 目标）→ EditMode V1–V5、V11（响应式求解器矩阵）→ 运行 `FeatureCoverageGenerator` → 运行 `DebugConsolePrefabBuilder` 生成骨架 prefab（核对层级/anchor/尺寸与 DESIGN §5.1/§5.1.2 一致）。把实际执行命令、结果、失败路由记录写入 `PLAN/01-GraphicsDebugConsole/validation/B1/` 并追加 `todolist.md` §9 执行日志。Unity Editor 本机绝对路径未在 W0 核实，以集成者实际环境为准并记录。
- **B2**：WP-E/F/G ready 后同一流程：编译 → EditMode 回归（含 V11）→ builder 装配最终页面 → PlayMode V6、V12 → 交互自查表（含 R1–R9：竖屏/折叠序列/安全区/触点/字号 0.9–1.2）。
- **B3**：集成者完成 I1–I7（真实资产切档 E2E、Windows Player 冒烟含窗口/分辨率切换抽检、空闲开销、负向降级、文档、**清理/留存 V13**），可并行起 1 个只读审查子代理按“声称→代码→证据”核对；证据放 `validation/V7..V13/`。
- 任何 Barrier 连续 2 次失败 → 停波并按 todolist §7 升级 owner，不得降门槛。

### 5.3 实现时容易踩的坑（交接提示）

- 手写 prefab YAML 不可靠：必须通过 `DebugConsolePrefabBuilder`（Editor 脚本）生成并入库；子代理不碰 `Prefabs/`。
- `UnityEngine.UI` / `Unity.TextMeshPro` / `Unity.RenderPipelines.HighDefinition.Runtime` / `Unity.RenderPipelines.Core.Runtime` / `IngameDebugConsole.Runtime` 是 asmdef 引用名；UI asmdef 只引 `Core`、`UnityEngine.UI`、`Unity.TextMeshPro`。
- `Resolution.refreshRate` 在 2022.3 已过时，用 `refreshRateRatio`；`QualitySettings.masterTextureLimit` 已过时，若需要纹理限制用 `globalTextureMipmapLimit`。
- Screen/Quality 写后必须回读真实值；`Screen.SetResolution` 是异步的，等 2 帧 settle。
- 不修改 HDRP 资产的磁盘文件、不运行时创建资产；会话结束恢复 baseline。
- 无 `DebugLogManager.Instance` 时导出仍要工作（ring buffer 回退）；EventSystem 与 IngameDebugConsole 共存。
- 关闭 Domain Reload 的 PlayMode 下静态状态要可重复初始化；所有事件在 Shutdown 解绑。

---

## 6. 待验证风险 / 证据债（W1 要闭环）

| 项 | 现状 | 闭环任务 | 影响 |
|---|---|---|---|
| 写回 `currentPlatformRenderPipelineSettings` 是否可靠触发重建（Editor vs Player） | 文档说会重建；`OnValidate` 有条件；未实测 | **S4 spike（W1 首个）** | 决定 Pipeline 页是“可编辑 Apply”还是降级只读 |
| 重建确认判据与超时帧数 | 暂定 `RenderPipelineManager.currentPipeline` 实例变化 或 资产切换+管线非空；timeout 15 帧 | S2/S4 实现 | 决定 Busy 遮罩时长与未确认提示 |
| 失败时受控刷新手段（是否需重赋 `QualitySettings.renderPipeline` 等） | 未验证 | S4 | 降级路径 |
| `DebugFeatureCoverage` 生成器口径是否与真实打包一致 | 已按 HDRP 源码复刻口径，未运行验证 | S3 + I5 + V8 | 决定特性开关可用性，错误会缺变体 |
| `QualitySettings.GetRenderPipelineAssetAt` 在 Player 行为 | 未实测（HDRP 源码仅 Editor 侧使用） | S1 首轮 Editor+Player 实测；兜底见 DESIGN §4.1 | 档位→资产展示 |
| 测试/清理失控（误写资产、临时产物入库、TearDown 未恢复） | 未发生（尚无测试） | V13/I7 + B1–B3 清理检查；DESIGN §8.2/§8.3 | 基线漂移/仓库污染 |
| 当前三质量资产 SSR/RT 均为 0 时，默认资产是否值得参与覆盖并集 | 取决于 HDRP 构建收集条件（某档无覆盖才含默认资产） | S3 生成时记录实际 IncludedAssetPaths | 当前项目质量档全有覆盖 → 默认资产很可能不参与，SSR/RT 开关将不可开启（见 Q2） |
| 空闲 GC/耗时 | 未测 | I4/V9 | 验收门槛 |
| 响应式（横竖屏/折叠/安全区/触控尺寸/字号缩放） | 规范与 R1–R9 已写入设计，未实现/未测；Editor 下 `Screen.SetResolution` 不可靠，实际视口切换需 Player 抽检 | U8 + V11/V12 + I3 | 布局回退/控件不可点/状态丢失风险 |
| UI 与 IngameDebugConsole 共存 | 设计已约定，未同场景验证 | V6 | 交互冲突风险 |
| Android/IL2CPP 行为 | 仅 API 约束记录 | Q4（不在 v1） | 平台范围 |

---

## 7. 开放问题（需要 owner 决策）

- **Q1**：Pipeline 页 v1 白名单深度——推荐只上 LightLoop/Shadows/PostProcess/Decals/Features；`Rendering`（`supportedLitShaderMode`/`msaaSampleCount`/`colorBufferFormat`）、`DynamicRes`、`Scalable*` 先只读展示或 P1 再做。是否接受？
- **Q2**：构建覆盖策略——推荐保持现状 `allowShaderVariantStripping=1` 并用开发包验证；这意味着在该项目当前三个质量资产 SSR/RT=0 的情况下，运行时不能从关→开 SSR/RT（只能调数值/关闭/切换已覆盖的 SSGI/Volumetrics 等）。是否需要额外加一个“功能全集”HDRP 资产/关闭 stripping 来放开？
- **Q3**：退出/销毁时是否自动恢复初始 quality 档与 RP 原始设置（**默认按自动恢复实现**，owner 可否决为可配置项）？显示分辨率/帧率是否也回滚（默认仅回滚质量档/帧率/VSync 中被系统改写过的项，不强制改回分辨率）？
- **Q4**：Android/IL2CPP 真机验收是否纳入 v1（默认不纳入，仅留存平台无关实现与安全区适配）？

---

## 8. 验收台账（待填；集成者在各 Barrier 后更新）

| 项 | 状态 | 证据/指针 |
|---|---|---|
| B0 设计冻结 | ✅ 2026-12-19 | DESIGN/research/todolist/HANDOFF |
| B1 W1 门禁（编译 + V1–V5/V11 + 生成器 + prefab 骨架 + S4 报告） | ⬜ | — |
| B2 W2 门禁（V6/V12 + R1–R9 交互自查） | ⬜ | — |
| B3 W3 验收（V7–V13 + Player 冒烟 + 文档 + 清理/留存） | ⬜ | — |
| 可选审查子代理结论 | ⬜ | — |

---

## 9. 变更日志

- **2026-12-19 · W0**：创建并冻结 `DESIGN.md`、`research.md`、`todolist.md`、`HANDOFF.md`。完成项目事实核实（Unity/HDRP 版本、Quality 映射、四资产特性、构建裁剪口径、IngameDebugConsole API、RuntimeInspector 架构与许可）。冻结三层解耦架构、Core 契约、调度/重建状态机、UI 与 prefab 结构、白名单/覆盖默认拒绝策略、并行子代理波次与 Barrier 协议。未改任何代码/资产。
- **2026-12-19 · W0 rev1**：按反馈补充 UI 线框示意与详细 prefab 层级/布局参数（DESIGN §5.1、§5.1.1、§5.1.2）；新增响应式/比例/折叠屏适配规范（§5.7：双布局模式、Compact 断点、MinTouch 公式、视口变化合并重排、状态保持）与 R1–R9 验收标准；同步新增 U8 任务、V11/V12 验证、B1–B3 门禁项与停止条件 7。未改任何代码/资产。
- **2026-12-19 · W0 rev2（自审修订）**：事实校验（修正源码行号/资产字段行号/程序集名/packages-lock 行号，确认工程无既有自动化测试、`IngameDebugConsole.Runtime.dll` 已编译）；消除 ID 冲突（WS2 任务 B1–B5→S1–S5、spike B4→S4，Barrier 保持 B0–B3）；新增 DESIGN §3.3 模块改动清单、§8.1 验证与收尾流程、§8.2 测试改动、§8.3 清理与留存、§8.4 善后；新增 I7/V13、清理检查项、v1 可编辑/只读组冻结、`GetRenderPipelineAssetAt` Player 兜底与测试误写资产风险；修正球尺寸/拖拽阈值/草稿基准/R1 措辞等不一致。未改任何代码/资产。

# 01 · GraphicsDebugConsole：交接与状态入口

**状态（2026-12-19 rev10）：B0–B5 全部通过，W5（Volume 体积页）完成。** W5 新增“体积 / Volume”页签（第 4 页，索引 3；工具页顺延索引 4）：`VolumeBackend` 扫描已加载场景全部 `Volume`（含禁用组件/非激活 GameObject）并稳定排序，即时编辑 `Enabled/Global/Weight/Priority/BlendDistance`、Feature `Active` 与参数（Bool/Int/Float/Enum，自动置 `overrideState=true` 并以 `●/○` 指示；Color/Vector/Texture 只读），Profile 编辑走 `volume.profile` 运行时深拷贝不写回共享资产，`RestoreVolumeEdits`/`Shutdown` 恢复原始属性与内部 Profile 并销毁副本，仅 Volume 页签可见时扫描；新增 `VolumePageView`/`VolumeTreeView` 三层折叠树与摘要/恢复按钮；Prefab 经 builder 重建；最终门禁 EditMode 73/73、PlayMode 26/26（新增 EditMode 7 项、PlayMode 3 项），缺字警告 0、无异常；证据 `validation/B5/`。此前： W0 设计冻结；B1（EditMode/覆盖面板/S4/Prefab）与 W1 完成；W2 页面/字段树/PerfHUD/Tools 与 B2（EditMode 58/58、PlayMode 6/6）完成；W3 完成 V7（Editor PlayMode E2E）、V8（Windows Player 冒烟）、V9（空闲 30 帧 0 B/帧 GC、0 次布局重算）、V10（非 HDRP/空覆盖/无控制台降级）、V12（Player 5 轮分辨率切换 90/90 通过）与 V13 清理核对；W4 完成主题 9-slice 圆角精灵与间距/字段高/行高 token 消费、Display/Pipeline Dropdown/InputField + 校验与 Compact 两行布局、4Hz 无变化不重发布、V17 展开态开销（29 字段：111/120 帧 0 B，刷新帧约 15KB/次、平均 16.672ms；滚动最大 16.750ms）与 V18 Coverage 开发包（已覆盖 SSR 重建渲染正常，未覆盖 SSRTransparent 拒绝）；最终门禁 EditMode 66/66、PlayMode 23/23；中文字体与主题/多语言按 owner 决策落盘（Noto Sans SC 动态 SDF + `DebugUiTheme` token 化 + 中/EN 切换，TMP 缺字警告 0）。追加修复 `Backdrop` 兄弟顺序盖住面板导致真实点击失效（复现顶部命中 Backdrop）、TMP Dropdown 弹层 Canvas 与根 Canvas 同为 30000 被面板遮挡（新增 `DebugDropdown` 提升弹层排序至根 Canvas+10）与 Header/TabBar/StatusBar 固定高度未写 `flexibleHeight=0` 被拉伸挤占 Content/Inspector 空间（修复后 Content 约占面板 88%）；重建 Prefab 并新增射线点击、Dropdown 弹层与顶部区域高度回归。待 owner 决策 P2（字体/包体精简、Android/IL2CPP 真机/安全区验收，v1 沿用 Q4 不含 Android 真机）。

| 阅读顺序 | 决策归属 |
|---|---|
| [DESIGN.md](DESIGN.md) | 最终设计：产品范围、三层解耦架构、冻结接口契约、UI/调度/重建保护、白名单与覆盖、验证与风险 |
| [research.md](research.md) | 引用资源：uGUI/TMP、RuntimeInspector（MIT，参考架构）、IngameDebugConsole v1.9.1（已导入 MIT）、Unity/HDRP API 源码行号证据、资产特性覆盖表 |
| [todolist.md](todolist.md) | 任务拆分（WP-A…WP-H、C/S/U/T/I 编号）、依赖、并行波次与 Barrier 协议（B0–B3）、文件所有权、验证矩阵、停止条件、状态表与执行日志 |
| **本文** | 当前结论/状态、已冻结决策、如何继续、待验证风险、验收台账、变更日志 |

---

## 1. 当前结论（TL;DR）

- 系统**可行**，但必须按两条成本路径设计：
  - **A 层（轻量实时）**：Quality 预设切换（`QualitySettings.SetQualityLevel` + 每档绑定 RP asset）、`Application.targetFrameRate`、`QualitySettings.vSyncCount`、`Screen.SetResolution`/全屏模式——公开运行时 API，可直接做。
  - **B 层（重、需重建）**：运行时细改 HDRP RP asset，经公有属性 `HDRenderPipelineAsset.currentPlatformRenderPipelineSettings` 写回；注释明确赋值会从零重建管线，且写回仅在 `GraphicsSettings.currentRenderPipeline == this` 时才走 `base.OnValidate()`——**必须先在 S4 spike 实测确认重建行为与超时窗口**，并准备降级（只读 + 预设切换）。
- **架构已冻结**：三层程序集（`Core` 纯逻辑 / `UI` UGUI 视图 / `Runtime` 唯一 HDRP+Unity 适配层）+ `LateUpdate` 单点排空调度器 + 命令合并 + 重建状态机 + 会话快照/草稿/恢复。UI 程序集不引用 HDRP，靠 asmdef 依赖强制。
- **UI 已冻结**：拖入 prefab 即用；右侧半透明悬浮球（拖拽 + 自动吸附）；展开默认是 Quality 预设页（`GraphicsType` 枚举 ↔ 6 档），另有 Display / Pipeline / Tools 页；字段树借鉴 RuntimeInspector 的描述符 + drawer + 池化 + 4Hz 刷新，但用强类型白名单委托（不用反射访问 HDRP struct）。prefab 详细层级/线框示意/布局参数见 DESIGN §5.1、§5.1.1、§5.1.2；**响应式规范见 DESIGN §5.7**：横屏（aspect≥1.2）右侧抽屉、竖屏（<1.2）底部 Bottom Sheet（0.72H，55%~86% 夹紧）、Compact 断点（PanelW<480 或 safeH<520 或 safeW<640）、`MinTouch=clamp(48*dpiScale/scaleFactor,44,120)`、折叠/分屏/旋转统一按视口+安全区变化 1 帧合并重排（只写锚点尺寸，保留 Tab/草稿/展开态），验收标准 R1–R9（`UiViewportWatcher` 稳态 0 分配）。
- **构建约束已确认**：HDRP 打包时按质量档/默认资产/场景依赖/`HDRP:IncludeInBuild` 标签资产并集裁剪变体。本项目质量档绑定的 3 个资产 SSR/RT 均为 0，默认资产 `HDRenderPipelineAsset.asset` 开了 SSR/RT；Q2 已决定增加 Feature Coverage Editor 面板供用户显式管理额外纳入构建的资产标签。实际裁剪仍遵循 HDRP 资产并集与各资产现有 `allowShaderVariantStripping`，运行时继续按生成的 Coverage 默认拒绝未覆盖开关。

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
| D9（Q1） | v1 Pipeline 可编辑组 = LightLoop/Shadows/PostProcess/Decals/Features；DynamicRes/Rendering/Scalable 只读，后续再评估 |
| D10（Q2） | 增加 Feature Coverage Editor 面板，显式管理用户选择 HDRP Asset 的 `HDRP:IncludeInBuild` 标签；默认不额外选资产、不改各资产 `allowShaderVariantStripping`，以实际 HDRP 构建资产并集生成 Coverage |
| D11（Q3） | 控制台销毁/退出时恢复初始 Quality 档、RP 原始设置及被改写的帧率/VSync；不强制回滚分辨率 |
| D12（Q4） | Android/IL2CPP 真机验收不纳入 v1；保留平台无关实现与安全区适配，不报错作为兼容目标 |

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
- 已创建：`Assets/Plugins/Glx.GraphicsDebugConsole/` 根目录、Runtime/Core、Runtime/UI、Runtime/Runtime、Editor、Tests/EditMode、Tests/PlayMode、Tests/Shared/Fakes，以及 Core/UI/Runtime/Editor/EditModeTests/PlayModeTests 六个 asmdef 骨架（测试含 Editor/UNITY_INCLUDE_TESTS 约束）。
- W1 交付已落盘：各 WP 脚本与测试、Feature Coverage/Prefab 生成资产、S4 Editor/Player 实测报告。
- W2 交付已落盘：Quality/Display/Pipeline/Tools 页、字段树与行视图、PerfHUD/StatusBar、草稿模型与告警链路、Prefab 构建器四页骨架、B2 验证证据（`validation/B2/`）。
- W3 交付已落盘：空闲开销优化（命令排空零分配/脏才发布/周期刷新门控）、非 HDRP 可注入 provider 与降级交互用例、中文字体/主题/多语言（`Theme/Fonts/NotoSansSC-Regular.otf` + 动态 SDF 资产 + `Theme/DebugUiTheme.asset` + `Runtime/UI/Localization/*`）、响应式 Canvas 缩放修复、ConfirmDialog 卡片/Toast 安全宽度适配；V9/V10/V12/B3 证据见 `validation/`。
- W4 交付已落盘：`DebugUiTheme` 增加 `panelSprite/cardSprite/buttonSprite` 并由 `DebugUiThemeBuilder` 生成 `Theme/Sprites/Rounded{Panel,Card,Button}.png`（9-slice，border=radius+1）；`DebugConsolePrefabBuilder` 应用 Sliced 精灵并消费 `spacing/fieldHeight/rowHeight` token；Display 页枚举/分辨率/帧率/VSync 改 `TMP_Dropdown`、自定义宽高改校验 `TMP_InputField`，Pipeline 枚举改 `InspectorEnumFieldView`、数值改 `InspectorNumberFieldView`（校验/提交/脏点/不可用原因）；新增 `CompactRowLayout` 实现 Compact 两行布局并接入 `SetMinTouch/SetCompact`；`DebugConsoleScheduler.PublishState` 不在快照未变时重复发布、Perf 不可用 NaN 相等比较；新增 PlayMode `W4ControlsAndThemeTests` 6 项与 EditMode `SnapshotsWithUnavailablePerfAreEqual`；V17/V18/B4 证据见 `validation/`。
- W4 追加修复：`DebugConsolePrefabBuilder` 改为先创建 `Backdrop`（初始透明且不拦截射线）再创建 `SafeRoot`，修复面板展开后 `Backdrop` 位于上层导致真实点击命中遮罩、页签/按钮无法点击；重建 Prefab 并新增 PlayMode `RealPointerClicksReachBallTabsAndCloseButton`（GraphicRaycaster + ExecuteEvents 真实点击球/页签/关闭）。
- W4 追加修复（Dropdown）：新增 `Runtime/UI/Common/DebugDropdown.cs`（`TMP_Dropdown` 子类）覆写 `CreateDropdownList`，将 TMP 弹层 Canvas `sortingOrder` 设为 `rootCanvas.sortingOrder + 10`，避免默认 30000 与根 Canvas 30000 同序导致选项被面板遮挡；`DebugConsolePrefabBuilder` 的 Display/Pipeline Dropdown 全部改用 `DebugDropdown` 并重建 Prefab；新增 PlayMode `DropdownPopupRendersAbovePanelAndReceivesClicks`（射线打开弹层、断言排序、射线点选 90fps、命令与关闭）。
- W4 追加修复（顶部区域高度）：Header/TabBar/StatusBar 的 `LayoutElement` 未设 `flexibleHeight=0`（默认 -1 被忽略）时，会回退使用自身 `HorizontalLayoutGroup` 上报的弹性高度，导致三者各占近 300 UI、Content 仅剩约 254 UI；`DebugConsolePrefabBuilder.SetPreferredHeight` 与固定高度 LayoutElement 统一写 `flexibleHeight=0` 并重建 Prefab；新增 PlayMode `HeaderTabsAndStatusKeepCompactHeightForContent` 断言 Header=56/TabBar=max(44,Field)/Status=32/Content=剩余高度且 >75% 面板；最终门禁 EditMode 66/66、PlayMode 23/23。
- 未修改产品现有脚本、场景、资产、`Packages`、`ThirdParty`、`ProjectSettings`（仅保留 2 个既有换行噪声文件）；W3/W4 运行期间产生的临时探针、临时场景、Player 构建输出和原始日志已按清理规则处理。动态 SDF 字体资产在 PlayMode 字形补齐后随本轮更新入库。
- W5 交付已落盘：`Runtime/Core/Model/VolumeModels.cs`、`Runtime/Backends/VolumeBackend.cs`、`Runtime/UI/Views/VolumePageView.cs`、`VolumeTreeView.cs`；`Runtime/Core/Model/StateModels.cs`/`DebugCommand.cs`、`Runtime/UI/Inspector/*`（命令键/标签通用化）、`DebugPanelView`/`TabBarView`/`DebugUiInstaller` 与 `DebugConsolePrefabBuilder` 更新（5 页签/5 页面）；Prefab 已重建；新增 EditMode `WP-B/VolumeBackendTests.cs` 7 项、PlayMode `WP-C/VolumePageTests.cs` 3 项；`ResponsivePrefabTests` 工具页签改为 `TabButton4`；证据 `validation/B5/`。
- 提交状态：W1 已提交（`3e30bdb`）；W2 已提交（`c3eb33d`）；W3 已提交（`b9e55f4`）；W4 已提交（`54d638b`，追加修复 `b3131c1`、`6edc250`、`7778963`）；W5 本轮改动与证据随收尾本地提交入库（不 push）。既有 `DefaultSettingsVolumeProfile.asset` 与 `GraphicsSettings.asset` 换行噪声未纳入提交。

---

## 5. 如何继续（下一次会话直接执行）

### 5.1 先做的事（集成者）

1. **Q1–Q4 已确认并冻结**（§7）；W1 brief 与 W2 范围按 D9–D12 执行。
2. **已完成**：创建插件根目录、asmdef/测试 asmdef 骨架与 `Tests/Shared/Fakes/`（DESIGN §3.2 布局），避免并行子代理创建同名骨架。
3. 集成者先建好：目录骨架、全部 asmdef（Core/UI/Runtime/Editor/Tests，含 Editor-only 平台与 `UNITY_INCLUDE_TESTS` 约束）、`Tests/Shared/Fakes/`、`.gitignore` 如需；明确 **asmdef / prefab / Theme / Config / PLAN / validation 只归集成者**（DESIGN §3.3 模块改动清单）。再按 `todolist.md` §4.4 模板下发 4 个并行 brief：WP-A（Core）、WP-B（Runtime 后端 + S4 spike + Feature Coverage 面板）、WP-C（UI 外壳 + prefab builder + **U8 响应式求解器/指标**，prefab 必须按 DESIGN §5.1/§5.1.2/§5.7 搭建）、WP-D（工具服务）；强调“**子代理不得启动 Unity**，只写代码与测试”。
4. 特别要求 WP-B **最先**产出 S4 spike 结论（Editor PlayMode + Windows Player 各测一次写回；记录 `RenderPipelineManager.currentPipeline`/`GraphicsSettings.currentRenderPipeline` 前后实例、帧数、`OnValidate` 门控影响、失败时的受控刷新手段），并把结论回填 DESIGN §6.2 与本文 §6。

### 5.2 Barrier 操作流程

- **B1**：4 个 WP 全部 ready 后，集成者用**一次** Unity 2022.3.62f1 运行完成：编译（Editor + Player 目标）→ EditMode V1–V5、V11、V14（响应式矩阵与 Coverage 标签逻辑）→ 检查 `FeatureCoverageWindow` 并运行 `FeatureCoverageGenerator` → 运行 `DebugConsolePrefabBuilder` 生成骨架 prefab（核对层级/anchor/尺寸与 DESIGN §5.1/§5.1.2 一致）。把实际执行命令、结果、失败路由记录写入 `PLAN/01-GraphicsDebugConsole/validation/B1/` 并追加 `todolist.md` §9 执行日志。Unity Editor 本机绝对路径未在 W0 核实，以集成者实际环境为准并记录。
- **B2**：WP-E/F/G ready 后同一流程：编译 → EditMode 回归（含 V11）→ builder 装配最终页面 → PlayMode V6、V12 → 交互自查表（含 R1–R9：竖屏/折叠序列/安全区/触点/字号 0.9–1.2）。
- **B3**：集成者完成 I1–I7（真实资产切档 E2E、Windows Player 冒烟含窗口/分辨率切换抽检、空闲开销、负向降级、文档、**清理/留存 V13**），可并行起 1 个只读审查子代理按“声称→代码→证据”核对；证据放 `validation/V7..V13/`。
- 任何 Barrier 连续 2 次失败 → 停波并按 todolist §7 升级 owner，不得降门槛。

### 5.3 实现时容易踩的坑（交接提示）

- 手写 prefab YAML 不可靠：必须通过 `DebugConsolePrefabBuilder`（Editor 脚本）生成并入库；子代理不碰 `Prefabs/`。
- `UnityEngine.UI` / `Unity.TextMeshPro` / `Unity.RenderPipelines.HighDefinition.Runtime` / `Unity.RenderPipelines.Core.Runtime` / `IngameDebugConsole.Runtime` 是 asmdef 引用名；UI asmdef 只引 `Core`、`UnityEngine.UI`、`Unity.TextMeshPro`。
- `Resolution.refreshRate` 在 2022.3 已过时，用 `refreshRateRatio`；`QualitySettings.masterTextureLimit` 已过时，若需要纹理限制用 `globalTextureMipmapLimit`。
- Screen/Quality 写后必须回读真实值；`Screen.SetResolution` 是异步的，等 2 帧 settle。
- Runtime 不修改 HDRP 资产磁盘字段、不运行时创建资产；Q2 Feature Coverage 面板仅在用户显式 Apply 时管理所选资产的 `HDRP:IncludeInBuild` 标签，生成 Coverage 后仍需开发包验证；会话结束恢复 baseline。
- 无 `DebugLogManager.Instance` 时导出仍要工作（ring buffer 回退）；EventSystem 与 IngameDebugConsole 共存。
- 关闭 Domain Reload 的 PlayMode 下静态状态要可重复初始化；所有事件在 Shutdown 解绑。

---

## 6. 待验证风险 / 证据债（W1 要闭环）

| 项 | 现状 | 闭环任务 | 影响 |
|---|---|---|---|
| 写回 `currentPlatformRenderPipelineSettings` 是否可靠触发重建（Editor vs Player） | Editor PlayMode 与 Windows Player 均实测 `RESULT=confirmed` | **S4 已完成**，证据见 `validation/S4/Report.md` | Pipeline 页可保留 Apply 写回路径 |
| 重建确认判据与超时帧数 | `RenderPipelineManager.currentPipeline` 实例变化或资产切换+管线非空；timeout 15 帧 | S2/S4 已固化 | Busy 遮罩时长与未确认提示已按该口径实现 |
| 失败时受控刷新手段（是否需重赋 `QualitySettings.renderPipeline` 等） | Editor 运行在第 2 个观察帧执行 self-assignment 后第 3 个观察帧确认；Player 第 1 个观察帧已确认，未执行刷新 | S4 已完成 | 保留一次受控 self-assignment 作为超时前的兜底路径 |
| `DebugFeatureCoverage` 生成器/面板口径是否与真实打包一致 | 面板管理 `HDRP:IncludeInBuild` 标签，生成器已按 4 个 HDRP 资产收集并集并生成 Coverage；V14 已通过 | S3 + V14 已完成 | 决定特性开关可用性，后续 I5/V8 继续覆盖运行时路径 |
| `QualitySettings.GetRenderPipelineAssetAt` 在 Player 行为 | 未实测（HDRP 源码仅 Editor 侧使用） | S1 首轮 Editor+Player 实测；兜底见 DESIGN §4.1 | 档位→资产展示 |
| 测试/清理失控（误写资产、临时产物入库、TearDown 未恢复） | 未发生（尚无测试） | V13/I7 + B1–B3 清理检查；DESIGN §8.2/§8.3 | 基线漂移/仓库污染 |
| 当前三质量资产 SSR/RT 均为 0 时，SSR/RT 覆盖如何纳入构建 | Q2 已决定由用户在 Feature Coverage 面板显式选择现有 HDRP Asset；面板应用 HDRP build label，默认不自动选择额外资产 | S3/V14 记录实际 IncludedAssetPaths 并验证面板标签同步；I3 开发包验证 | 未选择包含 SSR/RT 的资产时，运行时仍默认拒绝从关→开；不改 stripping 开关 |
| 空闲 GC/耗时 | 已测：收起 30 帧托管分配 0 B、Profiler GC 0 B、布局重算 0；W4 展开 Pipeline 29 字段 120 帧：111 帧 0 B、4Hz 刷新帧 9 帧（约 15KB/次）、平均 16.672ms、滚动最大 16.750ms | I4/V9/V17 已完成 | 刷新帧仍有轻量分配，已隔离在刷新帧 |
| Coverage 开发包验证 | W4 V18：显式选择 4 个 HDRP 资产生成 Coverage（15 特性）构建 Development Player；已覆盖 SSR 关→开重建/渲染正常，未覆盖 SSRTransparent 拒绝；标签/EditorPrefs/Coverage 已恢复 | V18 已完成（`validation/V18/`） | 真机/Android 不在 v1 |
| 响应式（横竖屏/折叠/安全区/触控尺寸/字号缩放） | U8 + V11 已实现；V12 PlayMode 与 Player 抽检通过（修复 `Canvas.scaleFactor` 读取缺陷后 90/90）；W4 Compact 两行布局与主题精灵变更后 PlayMode R1–R9 回归通过 | U8 + V11/V12 + I3 + W4 回归完成 | 安全区挖孔由 EditMode/PlayMode 矩阵覆盖，真机未抽检 |
| UI 与 IngameDebugConsole 共存 | 设计已约定，V6 已验证无冲突 | V6 已完成 | — |
| 中文 UI 文案字体 | owner 决策：先引入中文字体，再做多语言切换；已引入 Noto Sans SC（OFL）动态 SDF 并实现中/EN 切换，缺字警告 0 | 已完成 | 字体/SDF 约 24MB，P2 字体/包体精简待 owner 决策 |
| W2 控件形态 | W4 已将 Display/Pipeline 枚举/数值改为 `TMP_Dropdown`/`TMP_InputField`（校验/键盘提交/禁用态/Compact 两行），草稿语义与既有 15 项回归通过 | W4 已完成 | 无 |
| Android/IL2CPP 行为 | 仅 API 约束记录 | Q4（不在 v1）；P2 待 owner 决策 | 平台范围 |

---

## 7. 已确认决策（Q1–Q4）

| 编号 | 冻结决策 | W1/W2 影响 |
|---|---|---|
| Q1 | v1 可编辑组为 LightLoop/Shadows/PostProcess/Decals/Features；DynamicRes/Rendering/Scalable 只读 | 按现有白名单推进，不扩展字段树范围 |
| Q2 | 新增 Feature Coverage Editor 面板，让用户显式选择参与构建覆盖的 HDRP Asset，并管理 `HDRP:IncludeInBuild` 标签；默认不选额外资产，沿用各资产现有 `allowShaderVariantStripping`，不自动关闭裁剪 | WP-B 的 S3 增加 `FeatureCoverageWindow` 与构建覆盖设置；V14 验证标签/生成器一致性；运行时 Gate 仍只信生成的实际 Coverage |
| Q3 | 销毁/退出时恢复初始 Quality 档、RP 原始设置及被控制台改写的帧率/VSync；不强制回滚分辨率 | 保持 `RestoreBaseline()` 默认行为并纳入 PlayMode/退出验证 |
| Q4 | Android/IL2CPP 真机验收不纳入 v1；保留平台无关实现与安全区适配，不报错作为兼容目标 | W1–W3 主门禁仍为 Editor PlayMode + Windows Player |

---

## 8. 验收台账（待填；集成者在各 Barrier 后更新）

| 项 | 状态 | 证据/指针 |
|---|---|---|
| B0 设计冻结 | ✅ 2026-12-19 | DESIGN/research/todolist/HANDOFF |
| B1 W1 门禁（编译 + V1–V5/V11/V14 + 覆盖面板/生成器 + prefab 骨架 + S4 报告） | ✅ 2026-12-19 | `validation/B1/Summary.md`、`validation/B1/EditMode-v14.xml`、`validation/S4/Report.md` |
| B2 W2 门禁（V6/V12 + R1–R9 交互自查） | ✅ 2026-12-19 | `validation/B2/Summary.md`、`validation/B2/EditMode.xml`（58/58）、`validation/B2/PlayMode.xml`（8/8） |
| V7 Editor PlayMode E2E（真实切档 + RP 草稿 Apply/Restore） | ✅ 2026-12-19 | `validation/V7/Summary.md`、`validation/V7/PlayMode.xml` |
| V8 Windows Player 构建冒烟 | ✅ 2026-12-19 | `validation/V8/Summary.md`、`validation/V8/ExportSample.log`（构建 errors=0，冒烟 `pass`，退出码 0；临时探针/场景/构建输出已清理） |
| V12 Player/PlayMode 响应式（R1–R9） | ✅ 2026-12-19 | `validation/V12/Summary.md`、`validation/V12/PlayerVerify.log`（5 轮真实分辨率切换 90/90 PASS，修复 Canvas.scaleFactor 缺陷并回归） |
| V13 清理/留存核对 | ✅ 2026-12-19 | `validation/V13/Cleanup.md`（临时探针/场景/构建输出/原始日志已清理；仅预期文件 + 2 既有噪声文件） |
| B3 W3 验收（V9–V13 + 负向 + 文档 + 清理/留存） | ✅ 2026-12-19 | `validation/B3/Summary.md`、`validation/B3/EditMode.xml`（65/65）、`validation/B3/PlayMode.xml`（15/15）、`validation/V9|V10|V12/Summary.md` |
| V17 展开态稳态开销（V9b） | ✅ 2026-12-19 | `validation/V17/Summary.md`、`validation/V17/PlayerVerify.log`（29 字段 120 帧 111 帧 0 B；刷新帧 9×约 15KB；滚动 56/60 帧 0 B、最大 16.750ms） |
| V18 Coverage 开发包 | ✅ 2026-12-19 | `validation/V18/Summary.md`、`validation/V18/PlayerVerify.log`（构建 errors=0；覆盖 SSR 可用并重建渲染正常；未覆盖 SSRTransparent 拒绝；标签/Coverage 恢复） |
| B4 W4 验收（主题 9-slice/token + Dropdown/InputField/Compact + V17/V18 + 清理） | ✅ 2026-12-19 | `validation/B4/Summary.md`、`validation/B4/EditMode.xml`（66/66）、`validation/B4/PlayMode.xml`（23/23）、`validation/V13/Cleanup.md` |
| B5 W5 Volume 体积页（扫描/编辑/克隆隔离/恢复 + 新页签与三层树 + 回归） | ✅ 2026-12-19 | `validation/B5/Summary.md`、`validation/B5/EditMode.xml`（73/73）、`validation/B5/PlayMode.xml`（26/26） |
| P2 owner 决策项（字体/包体精简、Android/IL2CPP 真机/安全区） | ⬜ 待 owner 决策（v1 不含） | 本轮未实现；保留 v1 范围与 Q4 口径 |
| 可选审查子代理结论 | ⬜ 未执行（可选） | 集成者已按“声称→代码→证据”自审；无阻断项 |

---

## 9. 变更日志

- **2026-12-19 · W0**：创建并冻结 `DESIGN.md`、`research.md`、`todolist.md`、`HANDOFF.md`。完成项目事实核实（Unity/HDRP 版本、Quality 映射、四资产特性、构建裁剪口径、IngameDebugConsole API、RuntimeInspector 架构与许可）。冻结三层解耦架构、Core 契约、调度/重建状态机、UI 与 prefab 结构、白名单/覆盖默认拒绝策略、并行子代理波次与 Barrier 协议。未改任何代码/资产。
- **2026-12-19 · W0 rev1**：按反馈补充 UI 线框示意与详细 prefab 层级/布局参数（DESIGN §5.1、§5.1.1、§5.1.2）；新增响应式/比例/折叠屏适配规范（§5.7：双布局模式、Compact 断点、MinTouch 公式、视口变化合并重排、状态保持）与 R1–R9 验收标准；同步新增 U8 任务、V11/V12 验证、B1–B3 门禁项与停止条件 7。未改任何代码/资产。
- **2026-12-19 · W0 rev2（自审修订）**：事实校验（修正源码行号/资产字段行号/程序集名/packages-lock 行号，确认工程无既有自动化测试、`IngameDebugConsole.Runtime.dll` 已编译）；消除 ID 冲突（WS2 任务 B1–B5→S1–S5、spike B4→S4，Barrier 保持 B0–B3）；新增 DESIGN §3.3 模块改动清单、§8.1 验证与收尾流程、§8.2 测试改动、§8.3 清理与留存、§8.4 善后；新增 I7/V13、清理检查项、v1 可编辑/只读组冻结、`GetRenderPipelineAssetAt` Player 兜底与测试误写资产风险；修正球尺寸/拖拽阈值/草稿基准/R1 措辞等不一致。未改任何代码/资产。
- **2026-12-19 · W0 rev3（owner 决策与路径更新）**：确认 Q1–Q4；插件根目录统一为 `Assets/Plugins/Glx.GraphicsDebugConsole/`；Q2 增加 Feature Coverage Editor 面板，按显式选择管理 `HDRP:IncludeInBuild` 标签并沿用各资产现有 stripping 设置；新增 S3/V14/B1 验收项。未改代码或资产。
- **2026-12-19 · W1/B1**：Runtime asmdef 作用域、Editor 直接程序集引用和测试 asmdef 重复引用已修正；Unity 编译返回码 0；限定 EditMode 31/31 通过；Feature Coverage 与 Prefab Builder 均生成成功；V14 已通过；S4 Editor PlayMode 与 Windows Player 均 `RESULT=confirmed`。临时 HDRP 测试资产、S4 probe、临时场景对象和 Player 构建输出已清理，原始 S4 日志仅本地保留，摘要已归档到 `validation/S4/Report.md`。
- **2026-12-19 · W2/B2**：修复 `SystemInfoSnapshot` 命名空间歧义、EditModeTests asmdef 的 UGUI/HDRP 引用、`RpFieldDescriptor.Editable` 缺失与 FloatingBall 零尺寸安全区 clamp。实现草稿模型（按资产存储、只读/未覆盖拒绝、状态快照 IsDirty/AnyDirty）、`SetPerfSampling` 命令、告警/Toast 统一链路；新增 Quality/Display/Pipeline/Tools 页、字段树（分组折叠/池化/只读行）、PerfHUD、StatusBar 与 Prefab 构建器四页骨架；`ToastItem` 拆分独立文件修复 Prefab 脚本引用；ConfirmDialog/TransitionOverlay 首次激活不再被 Awake 关闭。重建 Coverage（4 资产 15 特性）与 Prefab；EditMode 58/58、PlayMode 6/6 通过，证据见 `validation/B2/`。已知限制：项目无 CJK TMP 字体，中文文案显示占位符待决策。
- **2026-12-19 · V7**：新增 Editor PlayMode 端到端测试（真实资产切档 Low↔Medium 与 RP 草稿 Apply/Restore），PlayMode 总计 8/8 通过；无重建超时警告，TearDown 恢复质量档与资产内存设置；证据见 `validation/V7/`。
- **2026-12-19 · V8**：Windows Standalone Development Player 构建成功（errors=0，约 143.8MB）；临时探针实测 Player 内 bootstrap/EventSystem/四页视图、页签切换、HUD 开关、退出确认取消与日志导出（无 IngameDebugConsole 实例，走 ring buffer 回退，导出文件头部正确），进程退出码 0。临时探针/场景/构建输出与本地导出文件已清理，脱敏样本见 `validation/V8/`。
- **2026-12-19 · V13（阶段）**：清理核对记录写入 `validation/V13/Cleanup.md`；工作区仅含插件实现/生成物/测试/计划文档与证据（另有 2 个既有换行噪声文件）。剩余：V9 空闲开销、V10 非 HDRP 负向用例与最终 B3 签收。
- **2026-12-19 · W3/B3**：
  - 空闲开销（V9/I4）：修复 `CommandCoalescer` 空排空分配、`DebugConsoleScheduler.PublishState` 每帧构建快照、`DebugSchedulerCore` 周期刷新无门控；Player 30 帧托管/Profile GC 0 B、布局重算 0。
  - 负向降级（V10/I5）：`HdrpPipelineBackend` 可注入当前管线 provider；补齐非 HDRP Pipeline 只读/Quality 仍可切档、空覆盖拒绝、未覆盖提示与 `LanguageToggle` 交互断言；无控制台插件由 V8 ring buffer 导出覆盖。
  - 字体/主题/多语言（owner 决策）：引入 Noto Sans SC Regular OTF（OFL 1.1）与 2048 动态 SDF 字体资产；新增 `DebugUiTheme` token 化构建器、`DebugUiThemeBuilder`、`DebugLocalization`/`LocalizedText` 与 Header 语言切换按钮；确认框卡片/Toast 安全宽度适配；替换字体缺失符号为 `▶/▼/■/□/●`。
  - 响应式（V12）：Player 抽检发现 `CanvasScaler.scaleFactor` 在 ScaleWithScreenSize 下不更新导致非 1080p 布局比例错误，改为读取 `Canvas.scaleFactor` 并加 PlayMode 回归；5 轮真实分辨率切换 90/90 通过。
  - 最终门禁：EditMode 65/65、PlayMode 15/15；PlayMode/Player 缺字警告 0；临时探针/场景/构建输出/原始日志已清理；证据归档 `validation/V9|V10|V12|B3/` 与 `V13/Cleanup.md`。
  - 未决/限制：Display/Pipeline 的 Dropdown/InputField 形态打磨未做（可选）；主题圆角/字段高/部分间距 token 已定义但构建器未全部消费（纯色直角 Image）；CJK 字体与动态 SDF 使仓库/包体增加约 24MB；v1 不含 Android 真机（Q4）。
- **2026-12-19 · W4/B4**：
  - 主题 token 消费（P0）：`DebugUiTheme` 新增 `panelSprite/cardSprite/buttonSprite`；`DebugUiThemeBuilder` 生成三张 64×64 9-slice 圆角精灵；`DebugConsolePrefabBuilder` 应用 Sliced 精灵并消费 `spacing/fieldHeight/rowHeight` token；PlayMode `PrefabUsesThemeSpritesAndLayoutTokens` 断言引用/布局，R1–R9 回归通过。
  - 控件打磨（P0）：Display/Pipeline 枚举/帧率/VSync/全屏/分辨率改 `TMP_Dropdown`，自定义宽高与数值字段改 `TMP_InputField`（`onEndEdit`/`onSubmit` 双提交去重、范围校验、本地化校验文本、禁用态、草稿/脏点语义保持）；新增 `CompactRowLayout` 实现 Compact 两行布局并接入 `SetMinTouch/SetCompact`；新增 PlayMode `W4ControlsAndThemeTests` 5 项。
  - 稳态发布：`PublishState` 快照未变不重复发布，Perf 不可用 NaN 比较相等（新增 EditMode `SnapshotsWithUnavailablePerfAreEqual` 与 PlayMode `ExpandedPipelinePageSteadyStateDoesNotRepublishUnchangedState`）。
  - V17（V9b）：Windows Development Player 展开 Pipeline 29 字段 120 帧，111 帧 0 B、9 个非零帧（首帧 4602 B + 8×15023 B 4Hz 刷新），刷新帧平均 16.672ms/最大 16.683ms；滚动 60 帧 56 帧 0 B、最大 16.750ms；`stateChanges=0 applyDelta=0`。分配使用 `ProfilerRecorder("GC Allocated In Frame")` 并经 64KB 自测（frame1=80752）验证（`GC.GetAllocatedBytesForCurrentThread()` 在本 Player 恒为 0）。
  - V18：按 Q2 显式选择 4 个 HDRP 资产加 `HDRP:IncludeInBuild` 生成 Coverage（15 特性），Development Player 构建 Succeeded errors=0；Player 内已覆盖 SSR 关→开 Apply 成功、Busy/重建正常、1280×720 渲染 mean=0.1718/variance=0.0104，未覆盖 SSRTransparent 被拒绝（日志行确认）；构建后标签/EditorPrefs/Coverage 恢复且资产不变。
  - 最终门禁：`DebugConsolePrefabBuilder.BuildMenu` 返回码 0（主题资产/精灵 PNG 哈希一致，Prefab 重建后通过 PlayMode）；EditMode 66/66、PlayMode 20/20（追加真实点击修复后 21/21）；TMP 缺字警告 0；临时探针/临时场景/Player 构建输出/原始日志已清理；证据归档 `validation/V17|V18/B4/`，`validation/V13/Cleanup.md` 追加 W4 记录；动态 SDF 字体资产字形补齐随提交更新。
  - 追加修复：真实拖入场景 PlayMode 点击失效——根因为 Prefab 中 `Backdrop` 兄弟顺序在 `SafeRoot` 之后，展开时全屏遮罩优先接收射线（复现 `top hit=GraphicsDebugConsole(Clone)/Backdrop`）；调整 builder 为 Backdrop → SafeRoot → Overlay 顺序并初始透明不拦截，重建 Prefab；新增 PlayMode `RealPointerClicksReachBallTabsAndCloseButton`（射线点击球→页签→关闭）；最终门禁 EditMode 66/66、PlayMode 21/21。
  - 追加修复（Dropdown 弹层）：TMP_Dropdown 首次 Show 将弹层 Canvas `sortingOrder=30000`，与根 Canvas 相同导致列表绘制在面板下层；新增 `DebugDropdown` 将弹层排序改为根 Canvas+10（30010，Blocker 30009），builder 全部 Dropdown 改用并重建 Prefab；新增 PlayMode `DropdownPopupRendersAbovePanelAndReceivesClicks`（修复前 `Expected >30000 But was 30000`，修复后通过）；最终门禁 EditMode 66/66、PlayMode 22/22。
  - 待 owner 决策（未实现）：P2 字体/包体精简、Android/IL2CPP 真机/安全区验收；v1 沿用 Q4 不含 Android 真机。
  - 2026-12-19 · W5/B5：新增 Volume 体积页（第 4 页签索引 3，工具页顺延 4）；`VolumeBackend` 扫描场景全部 Volume（含禁用/非激活）并提供属性/Feature/参数即时编辑、运行时 Profile 深拷贝隔离（不写回 sharedProfile）、基线记录与 Restore/Shutdown 恢复、页签可见时按需扫描；新增 `VolumePageView`/`VolumeTreeView` 三层折叠树（复用 Inspector 行模板，●/○ override 指示）与摘要/恢复按钮；`RpFieldDescriptor` 增加 EditCommand/EditPhase/CommandKeyPrefix 默认兼容字段，行视图命令键通用化；`DebugConsolePrefabBuilder` 重建 5 页签 Prefab；新增 EditMode `VolumeBackendTests` 7 项与 PlayMode `VolumePageTests` 3 项，`ResponsivePrefabTests` 工具页签改 `TabButton4`；最终门禁 EditMode 73/73、PlayMode 26/26、缺字警告 0、无异常；证据 `validation/B5/` 与 V13 W5 记录。已知限制：非标量参数（Color/Vector/Texture/Object）只读、暂不能手动关闭 overrideState、仅扫描已加载场景 Volume。

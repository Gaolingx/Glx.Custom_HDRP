# 01 · GraphicsDebugConsole 最终设计文档（运行时图形管线调试台）

**状态：W0 设计冻结（2026-12-19）；W1/B1、W2/B2、W3/B3 与 W4/B4 均已实现并验收通过（最终 EditMode 66/66、PlayMode 23/23；Player V9/V12/V17/V18 通过），实现校正已回填 §5.2/§5.7/§8。** 本文是最终设计口径：与实现冲突时以本文为准并先修文档；与仓库源码/实测冲突时以证据为准并更新本文。**（W0 rev1：补充 §5.1 详细 prefab 层级与线框示意图、§5.1.2 布局参数、§5.7 响应式/比例/折叠屏规范与 R1–R9 验收标准，同步 V11/V12 任务与门禁；W3：补充中文字体/主题 token/多语言实现、Canvas 实际缩放读取校正、Player V9/V12 结果；W4：补充主题 9-slice 精灵与间距/字段高/行高 token 消费、Display/Pipeline Dropdown/InputField 与校验、Compact 两行布局、4Hz 无变化不重发布、V17 展开态开销与 V18 Coverage 开发包验证、Backdrop 层级遮挡点击、Dropdown 弹层排序与固定高度区域 flex 修复。）**

| 阅读顺序 | 内容归属 |
|---|---|
| **本文** | 产品范围、分层架构、接口契约、UI/调度细节、构建约束、验证与风险 |
| [research.md](research.md) | 引用资源：uGUI/TMP、RuntimeInspector 架构分析、IngameDebugConsole 现有插件、Unity/HDRP 运行时 API 的源码行号证据、许可 |
| [todolist.md](todolist.md) | 任务拆分（WP/C/B/U/T/I 编号）、依赖、子代理并行波次与 Barrier 协议、测试矩阵、停止条件 |
| [HANDOFF.md](HANDOFF.md) | 当前状态、已冻结决策、如何继续、开放问题、验收台账 |

---

## 0. 结论摘要

**可行，但必须把“运行时调试”拆成两条成本完全不同的路径，并在编译期强制解耦。**

- **A 层（轻量、实时）**：切 Quality 预设（`QualitySettings.SetQualityLevel` + 每档绑定的 `RenderPipelineAsset`）、`Application.targetFrameRate`、`QualitySettings.vSyncCount`、`Screen.SetResolution`/`fullScreenMode`。全部是公开运行时 API，风险只在切资产瞬间的管线重建（UI 用过渡遮罩 + settle 帧处理）。
- **B 层（重、需重建）**：运行时细改 HDRP RP asset。官方入口 `HDRenderPipelineAsset.currentPlatformRenderPipelineSettings` 是公有 get/set，赋值即触发整条 HDRP 管线从零重建；能在 Player 里工作，但受三个硬约束：① 打断/重建成本（RTHandle、历史缓冲清空）；② 构建期变体裁剪决定“能打开什么”（不可从零启用未被任何打包资产启用过的特性）；③ 没有 Editor 字段校验，只能白名单化编辑。
- **架构结论**：三层（`Core` 纯逻辑 / `Runtime` 唯一 HDRP+Unity 适配层 / `UI` UGUI 视图层）+ 单向命令流（UI → CommandBus → Scheduler → Backend → StateStore → UI）。UI 程序集**不引用** HDRP，Core **不引用** HDRP/UI；调度器在 `LateUpdate` 单点排空并合并命令，管线命令串行化 + 重建保护状态机；RP 改动走“会话快照 + 草稿编辑 + 显式 Apply + 自动恢复”。
- **UI 结论**：UGUI 自绘；悬浮球拖拽吸附右缘；展开面板默认是 Quality 预设页（`GraphicsType` 枚举 ↔ QualitySettings 档位），再是 Display / Pipeline / Tools 页；字段树借鉴 RuntimeInspector 的“描述符 + drawer + 池化 + 4Hz 节流刷新”，但不搬运其反射式全量 Inspector（HDRP struct 用强类型白名单委托访问，IL2CPP 安全、无装箱反射）。
- **必须先做的技术验证（S4 spike）**：在 Editor PlayMode 与 Windows Player 中实测写回 `currentPlatformRenderPipelineSettings` 是否可靠触发重建；`OnValidate` 有 `GraphicsSettings.currentRenderPipeline == this` 的前置条件（`HDRenderPipelineAsset.cs:58-67`），若确认不可靠则提供受控刷新路径或降级为“仅预设切换 + 只读展示”。

---

## 1. 已核实事实（项目锚点）

### 1.1 环境与依赖

| 项 | 值 | 证据 |
|---|---|---|
| Unity | 2022.3.62f1 | `ProjectSettings/ProjectVersion.txt` |
| HDRP / Core | 14.0.12（内嵌包源码可用） | `Packages/manifest.json`、`Packages/com.unity.render-pipelines.high-definition@14.0.12/` |
| UI | uGUI 1.0.0（asmdef `UnityEngine.UI`）+ TextMeshPro 3.0.7（asmdef `Unity.TextMeshPro`） | `Packages/manifest.json` |
| 输入 | 旧 Input Manager（`activeInputHandler: 0`）→ `StandaloneInputModule` 可用 | `ProjectSettings/ProjectSettings.asset:860` |
| 测试框架 | `com.unity.test-framework` 1.1.33（programmatic run 可用） | `Packages/packages-lock.json` |
| 颜色空间 | Linear（`m_ActiveColorSpace: 1`） | `ProjectSettings/ProjectSettings.asset:50` |
| 已导入插件 | UnityIngameDebugConsole v1.9.1（asmdef `IngameDebugConsole.Runtime`） | `Assets/ThirdParty/UnityIngameDebugConsole/Plugins/IngameDebugConsole/README.txt` |
| 现有调试脚本 | 仅 `Assets/Scripts/Fps.cs`（含 `Application.targetFrameRate = 1024`，第 73 行，**不复用**） | `Assets/Scripts/Fps.cs:73` |

### 1.2 QualitySettings 与 RP 资产绑定（当前项目）

`ProjectSettings/QualitySettings.asset`：6 档，当前档 `m_CurrentQuality: 1`（Low，第 7 行）。

| 档位 index | 名称 | 绑定的 `customRenderPipeline` | 资产简称 |
|---|---|---|---|
| 0 | Very Low | `fc7e74ce…` | HDRP Performant |
| 1 | Low（默认） | `fc7e74ce…` | HDRP Performant |
| 2 | Medium | `32929b93…` | HDRP Balanced |
| 3 | High | `32929b93…` | HDRP Balanced |
| 4 | Very High | `420ac178…` | HDRP High Fidelity |
| 5 | Ultra | `420ac178…` | HDRP High Fidelity |

`GraphicsSettings.asset:39` 的默认管线指向 `HDRenderPipelineAsset.asset`（`2c66963e…`）。

**设计含义**：VeryLow↔Low、Medium↔High、VeryHigh↔Ultra 之间切换绑定的是同一资产实例，不触发管线重建，只更新档位静态属性；跨资产（如 Low→Medium）才会重建。预设切换逻辑要按“目标生效资产实例是否变化”分流。

### 1.3 四个 HDRP 资产的特性开关与构建覆盖

| 特性字段 | Performant | Balanced | High Fidelity | HDRenderPipelineAsset（Graphics 默认） |
|---|---|---|---|---|
| `supportSSR` | 0 | 0 | 0 | **1** |
| `supportSSGI` | 0 | 0 | **1** | **1** |
| `supportVolumetrics` | 0 | 1 | 1 | 1 |
| `supportRayTracing` | 0 | 0 | 0 | **1** |
| `supportDecals` | 1 | 1 | 1 | 0 |
| `supportShadowMask` | 0 | 0 | 0 | 1 |
| `msaaSampleCount` | 1 | 1 | 1 | 4 |
| `colorBufferFormat` | 74 | 74 | 48 | 74 |
| `allowShaderVariantStripping` | 1 | 1 | 1 | 1 |

证据：`Assets/Art/ClassicSponza/Settings/HDRP/HDRP Performant.asset:17,20,26,36,48,52,62,289`（其余三份同位置）。注意质量档绑定的三个资产 **都没有开启 SSR 与 RT**；只有 Graphics 默认资产开了。运行时能否打开这些开关取决于打包时哪些资产参与了变体裁剪（见 §1.4），因此 **v1 采用“默认拒绝 + 构建覆盖清单”**，不凭判断放行。

### 1.4 运行时写 RP asset 与构建期裁剪

- `HDRenderPipelineAsset.currentPlatformRenderPipelineSettings`：公有 get/set，注释明确“赋值有显著成本，会从零重建整条管线”（`Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipelineAsset.cs:100-104`）。底层字段 `RenderPipelineSettings m_RenderPipelineSettings`（同文件 :98）为 public struct（`Runtime/RenderPipeline/Settings/RenderPipelineSettings.cs:24`），字段公开（:203-420）。
- setter 调 `OnValidate()`，其中仅当 `GraphicsSettings.currentRenderPipeline == this` 时才调用 `base.OnValidate()`（`HDRenderPipelineAsset.cs:58-67`）。→ 必须实测确认重建是否真正发生；不能默认“写回即生效”。
- 构建期 HDRP 按“实际参与构建的 HDRP 资产集合（启用的 quality 覆盖 + 默认资产（当有 quality 无覆盖时）+ 场景依赖 + 带 `HDRPAssetBuildLabel` 标签的资产）”取并集裁剪变体（`Editor/BuildProcessors/HDRPPreprocessShaders.cs:267-400` 的 `ShaderBuildPreprocessor` / `GetAllValidHDRPAssets`(:327) / `TryGetRenderPipelineAssets`(:345) / `HDRPAssetBuildLabel`(:375)；`Editor/BuildProcessors/ShaderStrippers/HDRPShaderVariantStripper.cs:10-60`（`active`:17、`CanRemoveVariant`:41））。只要并集中有任一资产开了特性且 `allowShaderVariantStripping` 存在，对应变体保留；全部为 0 则被剥掉。
- 运行时**无法**创建新资产或补回被剥掉的变体/资源。结论：**只能在构建覆盖清单允许的范围内开启特性**；只能“关闭/调参/缩小”已覆盖的特性是安全的。

### 1.5 现有插件能力（UnityIngameDebugConsole）

- `DebugLogManager.Instance` 单例（`Scripts/DebugLogManager.cs:46-49`），`Awake` 内 `DontDestroyOnLoad`（:426-435）。
- 日志读取：`GetAllLogs()`（:1478）、`GetAllLogs(int maxLogCount, float maxElapsedTime)`（:1485）、`GetAllLogs(out DynamicCircularBuffer<DebugLogEntry>, out DynamicCircularBuffer<DebugLogEntryTimestamp>)`（:1533）。
- 日志落盘：`SaveLogsToFile()`（:1542，写 `persistentDataPath/dd-MM-yyyy--HH-mm-ss.txt`）、`SaveLogsToFile(string filePath)`（:1547）。
- 系统信息：`DebugLogConsole.LogSystemInfo()`（`Scripts/DebugLogConsole.cs:296`）；命令注册：`DebugLogConsole.AddCommand(...)`（:407 起）；窗口显隐：`ShowLogWindow()/HideLogWindow()`（:878/:902）与 `OnLogWindowShown/OnLogWindowHidden`（:418）。
- **集成决策**：不 fork 插件；写适配器。导出日志由我们写入带头部元数据的文件（格式见 §6.6）；控制台实例不存在时回退到自有的 `LogRingBuffer`（订阅 `Application.logMessageReceivedThreaded`）。

### 1.6 RuntimeInspector 参考结论（详见 research.md §2）

- MIT；核心是“对象包装（`Inspectable`）+ 描述符/反射绑定 + 可扩展 drawer prefab（`InspectorField` / `ExpandableInspectorField` / `ObjectReferenceField`）+ Settings/Skin + 池化 + 默认 4Hz 刷新”。drawer 通过 `BindTo(getter, setter)` 可绑定任意逻辑值，而不必依赖真实字段反射。
- 我们**借用**：字段树结构、drawer 绑定模型（getter/setter）、池化与节流刷新、Skin 概念；**不借用**：通用反射 Inspector、Hierarchy、对象拖拽选择器、ColorWheel（v1 无需求）。

---

## 2. 需求与验收目标

### 2.1 功能需求（v1）

| ID | 需求 | 验收要点 |
|---|---|---|
| F1 | **悬浮球**：默认位于 Canvas 右侧，半透明；可拖拽；松手自动吸附右缘；点击展开/收起面板；横竖屏/折叠屏/安全区变化后仍夹紧在安全区内（§5.7） | 鼠标与触摸（`IPointer*`/`IDrag*`）均可拖；拖动阈值 8px 区分点击；吸附有 ≤0.2s 缓动；Y 被安全区/画面夹紧；展开时球隐藏；收起后不拦截点击；R1–R9 通过 |
| F2 | **Quality 预设页（默认首页）**：枚举 `GraphicsType` 展示全部质量预设；显示名称、绑定 RP asset 名、当前激活态；点击切换 | 枚举与 `QualitySettings.names` 双向映射（见 §4.1）；切换调用 `SetQualityLevel(index, true)` 并应用该档基础 profile；同资产档位不触发重建等待；切换后 UI 状态 1 帧内刷新、重建期遮罩生效 |
| F3 | **基本显示设置**：`targetFrameRate`、`vSyncCount`、全屏模式、快捷分辨率（原生/1080p/720p/自定义/`Screen.resolutions`）与 Apply；只读回显当前实际值 | 值显示来源于实际 `Application.targetFrameRate`/`QualitySettings.vSyncCount`/`Screen.fullScreenMode`/`Screen.width/height`/`Screen.currentResolution`，不假定写入即成功；VSync 与 targetFrameRate 关系给出提示 |
| F4 | **RP 细节调试（Pipeline 页）**：读取当前生效 HDRP asset 的设置，按分组展示可调白名单；支持草稿编辑、Apply、Reset、Restore；标注“需要重建”与“构建未覆盖不可用”；非 HDRP 管线时显示只读提示 | 仅白名单字段可编辑；不可用特性禁用并给出原因；Apply 合并为一次写回；重建期遮罩 + 输入禁用；Reset/Restore 恢复快照；控制台销毁/退出时尽力恢复 |
| F5 | **功能组件（Tools 页与 HUD）**：FPS/性能指标、系统信息、日志导出、退出游戏（带确认） | PerfHud 仅在可见时采集；系统信息覆盖 GPU/API/内存/管线/质量/分辨率；日志导出写出带头部文件并提示路径；退出前弹确认 |
| F6 | **拖拽 prefab 即生效**：把 `GraphicsDebugConsole.prefab` 拖入任意场景，Play/Player 即可用 | 单例防重；自动 `DontDestroyOnLoad`；场景无 EventSystem 时自建；不要求改 ProjectSettings；与 IngameDebugConsole 共存不冲突；Editor PlayMode 与 Windows Player 均验证 |

### 2.2 非功能需求

- **解耦**：`UI` 程序集不引用 HDRP/`UnityEngine.Rendering.HighDefinition`；`Core` 不引用 HDRP 与 UI；HDRP 依赖只存在于 `Runtime` 程序集。违反即编译失败（由 asmdef 引用强制）。
- **单向数据流**：UI 只发命令、只读 `ViewState` 快照；UI 不得直接调用 `QualitySettings`/`HDRenderPipelineAsset`/`Screen`。
- **主线程模型**：所有管线/显示/状态变更只在主线程；日志订阅线程的回调通过线程安全队列转到主线程。
- **空闲开销**：面板收起且 HUD 关闭时稳态 0 B/帧 GC、无每帧文本/布局刷新；调度器空队列 O(1)。
- **不落盘**：运行时修改只作用于内存中的资产实例，不改磁盘资产；不引入新第三方包。
- **无 Editor 泄漏**：runtime asmdef 不使用 `UnityEditor` 接口（`#if UNITY_EDITOR` 的停止播放最多封装在 Runtime 的 `QuitService` 内，并在 Player 构建中验证无编译错误）。
- **确定性/可诊断**：所有失败/降级有明确状态与日志前缀 `[GraphicsDebugConsole]`；重建未确认/超时有 toast 与日志。
- **响应式**：同一 prefab 在横屏（16:9/21:9/4:3）、竖屏（9:16/3:4）、折叠/分屏视口跳变、安全区/挖孔、不同 DPI 下满足 §5.7.5 的 R1–R9（无越界、无裁切、可点、状态保留、稳态 0 分配）。

### 2.3 非目标（v1 不做）

- 通用场景对象 Inspector/Hierarchy/属性反射编辑（那是 RuntimeInspector 本身）；任意 ScriptableObject 编辑；ColorWheel/拖拽引用选择器。
- 运行时创建新的 RP asset、写回磁盘资产、跨会话持久化 RP 覆盖。
- 从零启用任何一个“构建时所有资产都未启用”的 HDRP 特性（含 RT/SSR 在该项目当前质量资产上），除非构建覆盖清单证明可用；不自动改各资产的 `allowShaderVariantStripping`。用户可通过 Q2 批准的 Editor 面板显式管理 HDRP 构建包含标签，详见 §6.5。
- 完整 Android/IL2CPP 适配验收（设计保持平台无关；Android 仅做 API 约束记录，见 §7.2）。
- 替换 IngameDebugConsole 的功能、或改其源码。

---

## 3. 总体架构（解耦）

### 3.1 分层与依赖

```text
┌──────────────────────────── UI 程序集 (Glx.GraphicsDebug.UI) ────────────────────────────┐
│ FloatingBallView  DebugPanelView  QualityPage  DisplayPage  PipelinePage  ToolsPage       │
│ InspectorTreeView / FieldDrawers   Toast/Confirm/TransitionOverlay   SafeAreaFitter      │
│ （只引用 Core 的契约；只绑定 ViewState、发 DebugCommand；不引用 HDRP）                    │
└───────────────▲───────────────────────────────────────────┬──────────────────────────────┘
                │ ViewState / StateChanged                  │ DebugCommand（意图）
┌───────────────┴───────────── Core 程序集 (Glx.GraphicsDebug.Core，纯逻辑) ────────────────┐
│ IDebugConsole / IStateSource / ICommandBus  DebugSchedulerCore（状态机）  CommandCoalescer │
│ GraphicsType + PresetCatalog  Snapshot 模型  RpFieldDescriptor/Edit  FpsMath LogRingFormat │
│ IBackend 抽象接口（IQualityBackend / IDisplayBackend / IPipelineBackend / IToolsBackends） │
│ 不引用 UI/HDRP/UnityEditor；不依赖 MonoBehaviour 时钟（由外部 Tick 驱动，可单测）          │
└───────────────▲───────────────────────────────────────────┬──────────────────────────────┘
                │ 实现 IBackend / 事件                       │ 读取 Core 接口
┌───────────────┴──────── Runtime 程序集 (Glx.GraphicsDebug.Runtime) ──────────────────────┐
│ DebugConsoleBootstrap（prefab 根）  DebugConsoleScheduler（MonoBehaviour，LateUpdate Tick）│
│ QualitySettingsBackend  DisplayBackend  HdrpPipelineBackend  RpTunableCatalog（强类型委托） │
│ FeatureCoverageAsset  PerfSampler  SystemInfoProvider  LogExportService  QuitService       │
│ DebugUiInstaller（new UI 组件并注入 view 引用）                                            │
└──────────────────────────────────────────────────────────────────────────────────────────┘
        ▲ 仅 Editor 程序集 (Glx.GraphicsDebug.Editor) 生成 FeatureCoverageAsset / 校验工具
```

不变量：

1. **UI → Core ← Runtime**：UI 程序集引用 `Core`；`Runtime` 引用 `Core`、`UI`（负责实例化/注入）、HDRP、UGUI/TMP、`IngameDebugConsole.Runtime`；`UI` 不引用 `Runtime`、HDRP。
2. **命令与状态分离**：UI 只发 `DebugCommand`，只消费 `DebugStateSnapshot`；后端变化通过 `StateStore` 的 `StateChanged` 推送或调度器 4Hz 拉取。
3. **唯一重建入口**：只有 `DebugSchedulerCore` 的 `LateUpdate` 排空阶段能调用 `IPipelineBackend.ApplyBatch`；UI 不得直接触发管线写回。
4. **单一 HDRP 适配层**：所有 `HDRenderPipelineAsset`/`RenderPipelineSettings` 访问只在 `HdrpPipelineBackend` 与 `RpTunableCatalog` 内。

### 3.2 目录与程序集布局（建议，实施时冻结）

```text
Assets/Plugins/Glx.GraphicsDebugConsole/
├─ Prefabs/GraphicsDebugConsole.prefab            # 唯一入口（拖入场景）
├─ Theme/DebugUiTheme.asset                       # 颜色/字体/精灵/抽屉 prefab 引用
├─ Config/DebugFeatureCoverage.asset              # Editor 生成（或 Resources 下）
├─ Config/FeatureCoverageBuildSettings.asset      # Editor 面板管理的构建覆盖资产选择
├─ Runtime/
│  ├─ Core/Glx.GraphicsDebug.Core.asmdef
│  │  ├─ Contracts/     (IDebugConsole, IStateSource, ICommandBus, IBackend, IRpBackend...)
│  │  ├─ Commands/      (DebugCommand, Coalescer, CommandKey)
│  │  ├─ Scheduling/    (DebugSchedulerCore, SchedulerState, ApplyResult)
│  │  ├─ Model/         (GraphicsType, PresetCatalog, PresetProfile/Table, Snapshots, RpFieldDescriptor/Edit, PerfSample)
│  │  ├─ Tools/         (FpsMath, LogRingBuffer, LogExportFormatter)
│  │  └─ FeatureCoverage/ (IFeatureCoverage, CoverageFlags)
│  ├─ UI/Glx.GraphicsDebug.UI.asmdef              # refs: Core, UnityEngine.UI, Unity.TextMeshPro
│  │  ├─ Views/         (FloatingBallView, DebugPanelView, pages, overlays)
│  │  ├─ Inspector/     (InspectorTreeView, InspectorFieldView, drawers)
│  │  ├─ Layout/        (UiConstants, UiMetrics, ResponsiveLayoutSolver, LayoutPlan — 纯逻辑可 EditMode 测试)
│  │  └─ Common/        (SafeAreaFitter, ResponsiveLayoutController, UiViewportWatcher, UiTween, UiBinding helpers)
│  └─ Runtime/Glx.GraphicsDebug.Runtime.asmdef    # refs: Core, UI, HDRP Runtime, Core RP, UGUI, TMP, IngameDebugConsole.Runtime
│     ├─ Bootstrap/     (DebugConsoleBootstrap, DebugUiInstaller)
│     ├─ Backends/      (QualitySettingsBackend, DisplayBackend, HdrpPipelineBackend)
│     ├─ Catalog/       (RpTunableCatalog, FeatureCoverageAsset)
│     ├─ Services/      (PerfSampler, SystemInfoProvider, LogExportService, QuitService)
│     └─ Scheduling/    (DebugConsoleScheduler)
├─ Editor/Glx.GraphicsDebug.Editor.asmdef         # refs: Runtime, Core, Unity.RenderPipelines.HighDefinition.Editor, Unity.RenderPipelines.Core.Editor, UnityEditor
│  └─ FeatureCoverageGenerator.cs / FeatureCoverageWindow.cs / DebugConsolePrefabBuilder.cs / PrefabValidator.cs
└─ Tests/                                         # 全部新增；不修改现有测试（当前项目无既有测试目录）
   ├─ Shared/Fakes/                               # 集成者所有
   ├─ EditMode/Glx.GraphicsDebug.EditModeTests.asmdef  (+ WP-A|WP-B|WP-C|WP-D/ 子目录)
   └─ PlayMode/Glx.GraphicsDebug.PlayModeTests.asmdef  (+ WP-C|WP-E|WP-F|WP-G/ 子目录)
```

命名空间根：`Glx.GraphicsDebug`（Core = `Glx.GraphicsDebug.Core`，UI = `Glx.GraphicsDebug.UI`，Runtime = `Glx.GraphicsDebug.Runtime`）。第三方程序集引用名：`UnityEngine.UI`、`Unity.TextMeshPro`、`Unity.RenderPipelines.HighDefinition.Runtime`、`Unity.RenderPipelines.Core.Runtime`、`IngameDebugConsole.Runtime`；Editor 程序集引用 `Unity.RenderPipelines.HighDefinition.Editor`、`Unity.RenderPipelines.Core.Editor`、`UnityEditor`（现有 `IngameDebugConsole.Runtime.asmdef` 已在本工程编译产出 `Library/ScriptAssemblies/IngameDebugConsole.Runtime.dll`，可安全引用）。

### 3.3 模块改动清单（新增 / 修改 / 禁止修改）

**新增（全部位于 `Assets/Plugins/Glx.GraphicsDebugConsole/` 与 `PLAN/01-GraphicsDebugConsole/`）**

| 类别 | 路径 | 归属（详见 todolist §2.2） |
|---|---|---|
| 程序集 | `Runtime/Core|UI|Runtime/*.asmdef`、`Editor/*.asmdef`、`Tests/EditMode|PlayMode/*.asmdef` | 集成者在 W1 前创建骨架；之后仅集成者可改 |
| Core | `Runtime/Core/{Contracts,Commands,Scheduling,Model,Tools,FeatureCoverage}/**` | WP-A |
| UI 壳/通用/响应式 | `Runtime/UI/{Views/FloatingBall*,DebugPanel*,TabBar*,Common/**,Layout/**}` | WP-C（含 U8） |
| UI 页面（W2） | `Runtime/UI/Views/{QualityPage*,DisplayPage*,PipelinePage*,ToolsPage*,PerfHud*}`、`Runtime/UI/Inspector/**` | WP-E / WP-F / WP-G |
| Runtime 适配/服务 | `Runtime/{Backends,Catalog,Services,Scheduling,Bootstrap}/**` | WP-B / WP-D |
| Editor 工具 | `Editor/{FeatureCoverageGenerator,FeatureCoverageWindow,DebugConsolePrefabBuilder,PrefabValidator}.cs` | WP-B / WP-C；Barrier B1 后仅集成者 |
| 生成资产 | `Prefabs/GraphicsDebugConsole.prefab`、`Theme/DebugUiTheme.asset`、`Config/DebugFeatureCoverage.asset`、`Config/FeatureCoverageBuildSettings.asset` | **仅集成者**（Prefab/Coverage 由 builder/generator 生成；构建覆盖设置由 Editor 面板保存；禁止手写 prefab YAML） |
| 测试 | `Tests/EditMode/**`、`Tests/PlayMode/**`、`Tests/Shared/Fakes/**` | 各 WP 仅自己子目录；asmdef/公共 fake 归集成者 |
| 文档/证据 | `PLAN/01-GraphicsDebugConsole/**`（docs + validation） | 仅集成者 |

**修改现有源码/设置文件：无（预期）。** 禁止修改 `ProjectSettings/**`、`Packages/**`、`Assets/Scripts/Fps.cs`、`Assets/ThirdParty/UnityIngameDebugConsole/**`、`Assets/Scenes/**`、`Assets/HDRPDefaultResources/**`。Q2 唯一例外：用户在 Feature Coverage 面板显式应用时，可对所选 HDRP Asset 的 `.meta` 标签增删 `HDRP:IncludeInBuild`；必须保留其它标签、仅撤销本工具曾添加的标签，不改 Asset 字段或 `allowShaderVariantStripping`。不得自动选择资产或自动应用标签；其它 `Assets/Art/**` 修改仍禁止。

**运行时只写内存、不写磁盘资产**：`HdrpPipelineBackend` 修改的是已加载 `HDRenderPipelineAsset` 实例的 `currentPlatformRenderPipelineSettings`，不调用 `AssetDatabase`、不保存资产；Editor 测试同样不得 `AssetDatabase.SaveAssets()`。

---

## 4. 领域模型与接口契约（W0 冻结）

> 以下签名是并行开发的契约；子代理只能按冻结签名实现，改动需主代理在 Barrier 处批准并同步广播。

### 4.1 `GraphicsType` 与预设目录

```csharp
public enum GraphicsType { VeryLow, Low, Medium, High, VeryHigh, Ultra, Custom = 99 }

public sealed class QualityPresetInfo
{
    public GraphicsType Type;           // 映射到的枚举；无法映射时为 Custom
    public int QualityIndex;            // QualitySettings 档位 index（唯一真实来源）
    public string QualityName;          // QualitySettings.names[i]
    public string RpAssetName;          // GetRenderPipelineAssetAt(i)?.name 或 "Default (GraphicsSettings)"
    public int RpAssetInstanceId;       // 0 表示使用默认资产
    public bool IsActive;
    public bool UsesDefaultAsset;       // 该档位未单独绑定资产
}

public sealed class PresetProfile
{
    public GraphicsType Type;
    public int? TargetFrameRate;             // null = 不修改
    public int? VSyncCount;                  // null = 不修改
    public bool? PreferFullScreen;           // null = 不修改
    public int? DefaultWidth, DefaultHeight; // null = 跟随当前/不修改
}

public sealed class PresetProfileTable { public PresetProfile[] profiles; } // 序列化在 prefab 上

public interface IQualityBackend
{
    IReadOnlyList<QualityPresetInfo> ReadPresets();      // 从 QualitySettings.names 实时构建
    int GetCurrentIndex();
    QualityApplyResult SwitchTo(int qualityIndex);       // SetQualityLevel(index, true)，返回是否有资产变化/是否在重建
    void ApplyProfile(PresetProfile profile);            // 仅写非 null 字段
}
```

映射规则：名称去掉空格后按 `VeryLow/Low/Medium/High/VeryHigh/Ultra` 不区分大小写匹配；匹配不到或超过 6 档时映射为 `Custom` 并仍以 `QualityIndex` 展示（按 `QualitySettings.names` 的真实档位数生成列表）。`RpAssetName` 读取顺序：`QualitySettings.GetRenderPipelineAssetAt(i)`（HDRP 自己使用该 API，见 `HDRenderPipeline.cs:677`）；为空时标注 `Default (GraphicsSettings)`。**运行时兜底**：若在 Player 中该 API 不可用/返回异常（S1 需实测），当前生效档改读 `QualitySettings.renderPipeline`，全部档位→资产名映射改由 Editor 预生成表提供（存放于 `Config/` 新资产或覆盖资产扩展字段，需在 S3 前定稿）；UI 不因此崩溃。默认 profile（每档目标帧率/VSync/偏好全屏模式/快捷分辨率）存放在 prefab 序列化的 `PresetProfileTable` 中，未配置（null）的字段不覆盖任何值。

### 4.2 命令模型

```csharp
public enum CommandPhase { Immediate, Display, Pipeline }   // 决定调度器何时应用与是否合并

public readonly struct DebugCommand
{
    public CommandKind Kind;   // SetTargetFrameRate, SetVSync, TogglePerfHud, SetFullScreenMode, SetResolution,
                               // SwitchQualityPreset, EditRpField, ApplyRpEdits, ResetRpDrafts,
                               // RestoreRpOriginal, ExportLogs, QuitGame, ...
    public CommandPhase Phase;
    public string Key;         // 合并键：如 "fps"、"vsync"、"res"、"preset"、"rp:<fieldId>"
    public object Payload;     // 值或 DTO（强类型 struct/类，盒装仅发生在提交瞬间，非每帧）
}
```

- 合并策略：**同 `Key` 后者覆盖前者**（last-write-wins）；`ApplyRpEdits` 不合并、按提交顺序执行；`RestoreRpOriginal` 会清空队列中同 Phase 的待处理 RP 编辑；`SwitchQualityPreset` 会把队列中尚未应用的 `EditRpField` 丢弃（草稿保留但需重新 Apply，因为基准快照切换）。
- 合并与排序在 `CommandCoalescer` 内完成（纯逻辑，可单测）：保持 `Immediate → Display → Pipeline` 的阶段顺序；同阶段内按合并后插入顺序。

### 4.3 调度器状态机（`DebugSchedulerCore`）

```text
状态: Idle | PendingPipeline | Rebuilding | Verifying | Suspended

Tick(now, phase=LateUpdate):
  1. DrainImmediate()           // 立即命令：目标帧率、VSync、HUD 开关、退出请求
  2. DrainDisplay()             // 显示命令：全屏/分辨率合并后一次 Screen.SetResolution
       -> 成功则进入 Settle 计时（displaySettleFrames 默认 2），期间只读回显不重复应用
  3. DrainPipeline()            // 管线命令：合并后一次 ApplyBatch
       -> 若 Idle：取合并结果交给 IPipelineBackend.ApplyBatch(batch) -> 观察 ApplyResult
          { NoOp, NeedsRebuild, RebuildTriggered(expectAssetId) }
       -> NeedsRebuild 或 RebuildTriggered：进入 Rebuilding，记录 startFrame
  4. Rebuilding/Verifying 中收到的管线命令：
       不立即应用；按 Key 合并进 pendingPipeline，等回到 Idle 的同一 Tick 再应用一次
  5. Rebuilding 检查：每帧 VerifyRebuild(expected)
       - 满足（见 §6.4）→ Idle + 触发 StateInvalidated
       - 超过 timeoutFrames（默认 15 帧）→ 记录警告 + Toast("Pipeline apply not confirmed") → Idle
  6. UI 状态刷新：若 StateStore 版本变化或 4Hz 定时到 → 调用 IStateSource.RaiseChanged()
```

规则：

- **单点排空**：只有 `DebugConsoleScheduler.LateUpdate()` 调 `Tick`；`Update()` 不做事。
- **不可重入**：`ApplyBatch` 内不得调用 `ICommandBus.Send`；后端只返回结果对象。UI 收到 `StateInvalidated` 后只更新显示，不回发命令。
- **不阻塞**：所有应用尝试都在一帧内提交而非等待完成；等待结果用后续帧轮询。
- **重建期间 UI**：`DebugSchedulerCore.State == Rebuilding|Verifying` 时，`ViewState.Busy = true`，UI 显示 `TransitionOverlay` 并禁用 Pipeline/Quality 页中的写操作（滚动/查看仍允许）。
- **Session 快照生命周期**：
  - Console 启用时 `CaptureSessionBaseline()`：当前质量档、显示值、当前生效 HDRP asset 的 `currentPlatformRenderPipelineSettings` 拷贝（按资产 instanceID 记入 `originals` 字典）。
  - Pipeline 页草稿基于 `originals[assetId]`（而非当前已改值）计算，确保 Reset 可回到进入会话时的原始值。
  - `OnDisable/OnDestroy/OnApplicationQuit`：**默认**执行 `RestoreBaseline()`（恢复当前资产原始设置与初始质量档；显示参数仅恢复质量/帧率/VSync，分辨率不强制回滚除非与初始一致）。此默认行为对应 Q3，owner 若选择“保留状态”则改为可配置项（默认仍恢复）。

### 4.4 状态快照（UI 消费的 ViewState）

```csharp
public sealed class DebugStateSnapshot
{
    public bool Busy;                       // 重建/应用过渡中
    public string BusyReason;               // "Applying pipeline…"
    public SchedulerState State;
    public IReadOnlyList<QualityPresetInfo> Presets;
    public int ActiveQualityIndex;
    public DisplaySnapshot Display;         // targetFps, vsync, width, height, fullScreenMode, refreshRate, quickResolutions[]
    public PipelineSnapshot Pipeline;       // assetName, assetId, isHdrp, groups[RpFieldViewState], anyDirty, anyRebuildPending
    public PerfSnapshot Perf;               // fps, frameMs, mainThreadMs, drawCalls, ... (仅 HUD 可见时非空/更新)
    public SystemInfoSnapshot SysInfo;      // 静态字段只读快照
    public string ExportStatus;             // 最近一次导出结果（路径/错误）
}
```

`StateStore` 比较新旧快照（值相等）抑制无意义刷新；快照构建在 `Runtime`（`DebugStateBuilder`），UI 只读。

### 4.5 RP 字段描述符与白名单

```csharp
public enum RpValueKind { Bool, Int, Float, Enum, IntScalable, FloatScalable, BoolScalable }

public sealed class RpFieldDescriptor
{
    public string Id;                 // 稳定键，如 "lightLoop.maxPunctualLightsOnScreen"
    public string GroupId;            // "LightLoop" / "Shadows" / "PostProcess" / "Decals" / "Features" / "Scalable"
    public string Label;              // 中文/英文显示名
    public string Tooltip;
    public RpValueKind Kind;
    public bool RebuildRequired;      // v1 中 RP 写回均为 true；保留字段以便未来区分
    public bool Editable;             // W2 实现补充：false 表示 DynamicRes/Rendering/Scalable 只读展示行（默认 true）
    public string FeatureGate;        // null 或 "SSR"/"SSGI"/"RT"/"Decals"/"Volumetrics"：要求覆盖清单对应项为 true 才能从关→开
    public double Min, Max, Step;     // 数值范围（非数值忽略）
    public string[] EnumNames;        // Enum 类型
}
```

后端 `HdrpPipelineBackend` 为每个描述符注册强类型委托（定义在 `RpTunableCatalog`，唯一接触 `RenderPipelineSettings` 字段的地方）：

```csharp
delegate object RpGetter(ref RenderPipelineSettings s);
delegate void   RpSetter(ref RenderPipelineSettings s, object value);
sealed class RpBinding { RpFieldDescriptor Descriptor; RpGetter Get; RpSetter Set; }
```

- **不用反射**遍历 struct：避免 IL2CPP 裁剪与装箱热路径；字段缺失/改名的编译错误在构建期暴露。
- 可用性 `RpFieldAvailability { Available, DisabledByBuildCoverage, NotSupportedOnPipeline, ReadOnly }`，由 `IFeatureCoverage` 与描述符 `FeatureGate` 计算。
- 草稿模型（W2 实现）：`HdrpPipelineBackend` 按当前资产 instanceID 持有 `Dictionary<string, object> drafts`；`EditRpField` 仅写入草稿（校验只读与 Coverage，未覆盖的关→开被拒绝并产生告警），`ResetRpDrafts` 清空，`ApplyRpEdits` 以**当前资产设置**为基准拷贝、依次 `Set`、一次性写回并清空草稿；`originals` 仍保留会话起点供 `RestoreRpOriginal`。`DebugStateBuilder` 从后端读取草稿输出 `PendingValue/IsDirty/AnyDirty`。
- W2 实现补充命令：`SetPerfSampling(bool)`（Immediate），由 Tools 页可见性驱动采样，与 `TogglePerfHud` 的 HUD 可见性解耦。

### 4.6 外观契约（UI 侧只读）

```csharp
public interface IDebugConsole          // Runtime 提供给 Bootstrap/外部
{
    void Install();                      // 注入 UI 视图与后端，启动调度器（由 Bootstrap.Awake 调用）
    void Shutdown();                     // 恢复 baseline，停调度器
    IDebugCommandBus Commands { get; }
    IStateSource States { get; }
}

public interface IStateSource { DebugStateSnapshot Current { get; } event Action<DebugStateSnapshot> Changed; }
public interface ICommandBus  { void Send(in DebugCommand cmd); }
```

---

## 5. UI 设计（UGUI）

### 5.1 Prefab 层级（预烘焙在 prefab 中，运行时不做 UI 构建）

```text
GraphicsDebugConsole                         [DebugConsoleBootstrap, DebugConsoleScheduler；根对象]
├─ Canvas                                     [Canvas: ScreenSpaceOverlay, sortingOrder=30000, pixelPerfect=false]
│  │                                          [CanvasScaler: ScaleWithScreenSize, ref 1920×1080, match=0.5, dynamicPixelsPerUnit=1]
│  │                                          [GraphicRaycaster]
│  ├─ Backdrop                                [stretch；全屏半透明压暗 Image；仅面板展开时显示；不受安全区裁剪]
│  └─ SafeRoot                                [stretch；SafeAreaFitter；ResponsiveLayoutController；锚点=安全区归一化矩形]
│     ├─ FloatingBall                         [视觉 max(72,MinTouch) ref；HitArea≥MinTouch×MinTouch；CanvasGroup；FloatingBallView；锚点按吸附边]
│     │  ├─ HitArea (透明 Image)               [≥ MinTouch × MinTouch，扩大点击区]
│     │  ├─ Bg (圆角 9-slice Image, alpha 0.85)
│     │  └─ Icon (Image/TMP)
│     ├─ DebugPanel                           [CanvasGroup；DebugPanelView；VerticalLayoutGroup；锚点/尺寸由 LayoutPlan 写入]
│     │  ├─ PanelBg (9-slice, 圆角 12)         [stretch]
│     │  ├─ Header                            [H=56 ref; HorizontalLayoutGroup; padding 16/8]
│     │  │  ├─ Title (TMP)                     [flex]
│     │  │  ├─ PresetChip (TMP)                [自适应宽；超长省略]
│     │  │  └─ CloseButton                     [44×44 ref，≥MinTouch；PointerClick 收起]
│     │  ├─ TabBar                            [H=44 ref；HorizontalLayoutGroup；4 个 TabButton 等分，minWidth=88 ref]
│     │  │  └─ TabButton ×4                    [Quality | Display | Pipeline | Tools；互斥；选中下划线；minHeight=MinTouch]
│     │  ├─ Content                           [flex=1；RectMask2D；4 个 Page stretch，仅当前页 enabled]
│     │  │  ├─ QualityPage                    [ScrollRect(垂直)→Viewport(RectMask2D)→Content(VLG,spacing 8,padding 16)]
│     │  │  │  ├─ CurrentCard                 [摘要卡：当前预设/绑定资产/生效管线/Profile]
│     │  │  │  └─ PresetList (VLG)             [PresetRow 高 56 ref：名称 + 资产名 + 当前徽标]
│     │  │  ├─ DisplayPage                    [VLG,padding 16,spacing 12；行=Label(120 ref)+Control(flex)]
│     │  │  │  ├─ FrameRateRow + HintText
│     │  │  │  ├─ VSyncRow
│     │  │  │  ├─ FullScreenModeRow
│     │  │  │  ├─ ResolutionQuickRow            [原生 / 1920×1080 / 1600×900 / 1280×720 / 自定义]
│     │  │  │  ├─ ResolutionListRow             [下拉]
│     │  │  │  ├─ ActualStateReadout (TMP)
│     │  │  │  └─ ApplyDisplayButton            [主按钮；高≥MinTouch]
│     │  │  ├─ PipelinePage                   [VerticalLayoutGroup]
│     │  │  │  ├─ AssetCard                    [H=72 ref：资产名 / instanceID / 来源 / 是否 HDRP]
│     │  │  │  ├─ FieldScroll (ScrollRect)      [flex=1；Viewport(RectMask2D)→FieldTreeContainer(VLG)]
│     │  │  │  │  ├─ GroupView ×N（运行时池化）  [Foldout Header H=44 ref；展开时生成 Drawer 行]
│     │  │  │  │  └─ （prefab 不预置具体字段；由 InspectorTreeView 按 catalog 生成/回收）
│     │  │  │  └─ PipelineFooter               [H=72 ref；HorizontalLayoutGroup]
│     │  │  │     ├─ PendingLabel               [flex："待应用 N 项 · 需重建"]
│     │  │  │     └─ Apply / Reset / Restore 按钮 [minWidth 96 ref；高≥MinTouch]
│     │  │  └─ ToolsPage                       [ScrollRect(垂直)→Viewport→Content(VLG,spacing 12,padding 16)]
│     │  │     ├─ PerfSection                  [标题 + PerfHudToggle + 指标文本块]
│     │  │     ├─ SysInfoSection               [标题 + CopyButton + 只读文本块]
│     │  │     ├─ LogSection                   [ExportButton + ExportPathText]
│     │  │     └─ ExitSection                  [ExitButton（危险色，弹 ConfirmDialog）]
│     │  └─ StatusBar                         [H=32 ref；状态点 + TMP 状态文本；右侧 Busy 指示]
│     ├─ PerfHud                              [默认 inactive；锚点 top-left(safe)+12；H=48 ref；CanvasGroup；PerfHudView]
│     │  └─ Items (TMP 单行: FPS/DC/Batches/Tris/Mem)
│     ├─ ToastLayer                           [锚点 bottom-center(safe)+24；VLG；队列；ToastItem H=44 ref]
│     ├─ TransitionOverlay                    [stretch；Image black α0.35；BusyCard("Applying pipeline…")；Busy 时 blocksRaycasts=true]
│     └─ ConfirmDialog                        [默认 inactive；stretch 遮罩；Card 420×220 ref（窄屏=92%W）；标题/消息/取消/确认]
├─ EventSystemHolder                          [默认 inactive；仅当 EventSystem.current == null 时激活（EventSystem+StandaloneInputModule）]
└─ Services                                   [DebugConsoleScheduler；其余服务为 Bootstrap 持有的普通 C# 类]
```

- Bootstrap 在 `Awake`：单例防重（`if (Instance != null && Instance != this) { Destroy(gameObject); return; }`）；`DontDestroyOnLoad(gameObject)`；若 `EventSystem.current == null` 激活 `EventSystemHolder`；调用 `DebugUiInstaller.Install(this)` 构造 Core/Runtime 对象并给视图注入引用；`OnDestroy/OnApplicationQuit` 调 `Shutdown()`。
- 层级顺序约束：根节点子对象必须为 `Backdrop` → `SafeRoot` → `TransitionOverlay/EventSystemHolder/Services`。UGUI 后兄弟节点优先绘制/接收射线；`Backdrop` 若位于 `SafeRoot` 之后，展开时其全屏压暗 Image（`blocksRaycasts=true`）会遮挡面板/页签/关闭/确认框的真实点击。`Backdrop` 初始 `alpha=0, interactable=false, blocksRaycasts=false`，仅展开时由 `DebugPanelView` 开启。
- 固定高度约束：Header（`rowHeight`）/TabBar（`max(DefaultTabBarHeight, fieldHeight)`）/StatusBar（`DefaultStatusBarHeight`）及固定高度卡片/行/Footer 的 `LayoutElement` 必须同时设置 `flexibleHeight=0`。`LayoutElement.flexibleHeight=-1` 会被布局系统忽略并回退使用同对象 `HorizontalLayoutGroup` 的弹性高度，导致 Header/TabBar/StatusBar 争抢剩余面板高度、挤压 Content/Inspector。
- 面板 `CanvasGroup` 收起时：`alpha=0, interactable=false, blocksRaycasts=false`，并禁用页面内容的 `LayoutGroup`/`ScrollRect` 刷新；悬浮球始终可交互且只有单个驱动动画。
- 所有 `Text` 使用 `TextMeshProUGUI`；`ScrollRect` 均为 `Horizontal=false, MovementType=Clamped`；`Viewport` 使用 `RectMask2D`（不用 Mask 以减少 draw call/开销）；不启用 `ContentSizeFitter` 于 `DebugPanel` 本身（尺寸由 `ResponsiveLayoutController` 写入，避免布局循环）。

#### 5.1.1 界面示意（线框图；尺寸为 1920×1080 参考单位）

**1）收起态 — 横屏 / 竖屏**

```text
横屏（例如 1920×1080）                                  竖屏（例如 1080×1920，Canvas 单位≈966×2147）
┌──────────────────────────────────────────────────┐    ┌────────────────────────────┐
│                                                  │    │                            │
│                   场景 / 游戏画面                 │    │                            │
│                                                  │    │       场景 / 游戏画面       │
│                                        ╭─────╮   │    │                            │
│                                        │  ◉  │   │    │                            │
│                                        ╰─────╯   │    │                  ╭─────╮   │
│                                         ↑ 16     │    │                  │  ◉  │   │
│                                         y≈35%H   │    │                  ╰─────╯   │
└──────────────────────────────────────────────────┘    └────────────────────────────┘
（球：视觉尺寸 max(72,MinTouch) 圆角圆形、α0.85、描边；默认贴右缘、纵向下 1/3 处；可拖拽，松手吸附最近左右边缘）
```

**2）展开态 — 横屏右侧抽屉（默认 Quality 页）**

```text
┌───────────────────────────────────────────────────────────────┐
│                                            ┌──────────────────┤  ← 抽屉贴右缘，宽
│                                            │ Graphics Debug ▣ ×│    clamp(680,≤92%W)，
│                                            ├──────────────────┤    高 ≤92%H，圆角 12
│                                            │[Quality] Display│  ← TabBar（Quality 高亮）
│                                            │ Pipeline  Tools │
│                                            ├──────────────────┤
│                                            │ 当前预设  Low    │  ← CurrentCard
│                                            │ 绑定资产  HDRP Performant
│                                            │ 生效管线  HDRP Performant
│                                            ├──────────────────┤
│                                            │ ● Low      HDRP P…│  ← PresetList
│                                            │   Medium   HDRP B…│    每行 56，点击切换
│                                            │   High     HDRP B…│    当前档带 ●/高亮
│                                            │   VeryHigh HDRP H…│
│                                            │   Ultra    HDRP H…│
│                                            │   Very Low HDRP P…│
│                                            │                  │
│                                            ├──────────────────┤
│                                            │ ● Idle · 就绪    │  ← StatusBar 32
└────────────────────────────────────────────┴──────────────────┘
```

**3）展开态 — 横屏其余页（从左到右：Display / Pipeline / Tools）**

```text
┌─ Display ───────────────────────┐  ┌─ Pipeline ──────────────────────┐  ┌─ Tools ────────────────────────┐
│ 帧率        [ 60 ▾ ]            │  │ 资产: HDRP Balanced (id=…)      │  │ Performance     [PerfHud ☐]    │
│   ⓘ VSync 开启时可能覆盖目标帧率  │  │ 来源: 档位绑定 Medium           │  │ FPS 58.2(17.2ms) Main 6.1ms    │
│ VSync       [Every VBlank ▾]    │  ├─────────────────────────────────┤  │ DC 412 Batches 388 SetPass 72  │
│ 全屏模式     [FullScreenWindow▾] │  │ ▸ Light Loop (8)                │  │ Tris 1.2M  Memory 612/880 MB   │
│ 分辨率                           │  │ ▾ Shadows (6)                   │  ├────────────────────────────────┤
│  [原生][1920×1080][1600×900]    │  │    Max Shadow Requests [64] ●   │  │ System Info              [复制] │
│  [1280×720][自定义 W] [H]       │  │    Filtering Quality  [High▾]   │  │ GPU … API … VRAM … CPU … OS …  │
│  [1920×1080 @60Hz ▾]            │  │ ▾ Features                            │  ├────────────────────────────────┤
│ 当前: 1920×1080@60 · FullScreen │  │    Support SSR        [☐] ⛔未覆盖│  │ Logs                            │
│                                 │  │    Support SSGI       [☑]       │  │ [Export Logs]  path: …/gdc.log │
│ [ Apply Display ]               │  ├─────────────────────────────────┤  ├────────────────────────────────┤
│                                 │  │ 待应用 2 项·需重建              │  │                      [Exit Game]│
│                                 │  │ [Apply(2)] [Reset] [Restore]    │  │                                │
└─────────────────────────────────┘  └─────────────────────────────────┘  └────────────────────────────────┘
  ● 脏标记；⛔/灰=构建未覆盖不可用；Apply 仅 Idle 可点；重建时整页被 TransitionOverlay 遮罩
```

**4）展开态 — 竖屏底部抽屉（Bottom Sheet，同一套页面内容重排）**

```text
┌────────────────────────────┐
│                            │
│      场景 / 游戏画面        │   ← 上方仍可见场景（可观察调参效果）
│                            │
├────────────────────────────┤  ← 抽屉贴底，宽=安全宽-2×8，高 55%~86%H
│ Graphics Debug ▣        ×  │  ← Header
│[Q] [Display] [Pipeline] …  │  ← TabBar 等分；极窄时可横向滚动
├────────────────────────────┤
│                            │
│  当前页内容（纵向滚动）      │  ← 控件改为「标签在上、控件在下」两行式（Compact）
│  字段行高 = max(44, MinTouch)│
│                            │
├────────────────────────────┤
│ ● Idle · 就绪              │
└────────────────────────────┘
```

**5）状态层示意**

```text
拖拽球：球跟随手指/指针（半透明放大 1.05，显示左右吸附提示线）      过渡遮罩：       确认框：
┌──────────────────────┐                                        ┌──────────────┐  ┌──────────────────────┐
│            ┃ ╭───╮   │  ← 吸附提示线（右/左）                   │   ( spinner )│  │   退出游戏？          │
│            ┃ │ ● │   │                                          │Applying pipe…│  │   将结束当前进程      │
│            ┃ ╰───╯   │                                          │  (拦截射线)   │  │  [取消]      [退出]  │
└──────────────────────┘                                          └──────────────┘  └──────────────────────┘
Toast：底部居中（安全区+24），最多同时 2 条，逐条 2.5s 消失；确认框确认前禁止其它写操作
```

**6）折叠屏/分屏动态变化（2208×1768 ↔ 904×2208）**

```text
展开态（横屏抽屉）            ── 折叠/分屏事件（视口尺寸变化，非 orientation 事件）──▶   竖屏 Bottom Sheet
┌───────────────────────────────────────┐                                        ┌──────────────────┐
│               场景画面                 │  保持：当前 Tab / 草稿与脏标记 /          │      场景画面      │
│                        ┌──────────────┤  折叠的字段组 / 面板展开态                ├──────────────────┤
│                        │ Panel(抽屉)   │  重算：LayoutMode、面板锚点与尺寸、        │ [Q][Di][Pi][To]  │
│                        │              │  球吸附位置与夹紧、滚动位置 Clamp         │ 当前页内容(滚动)  │
└────────────────────────┴──────────────┘                                        └──────────────────┘
  1 帧内完成重排；不重建页面内容、不丢草稿；正在拖拽球/滑条时先取消手势再重排
```

#### 5.1.2 关键 RectTransform / 布局参数（实现时直接照此建 prefab）

| 元素 | Anchor / Pivot（Landscape） | Anchor / Pivot（Portrait） | 尺寸/约束（ref 单位） |
|---|---|---|---|
| SafeRoot | stretch + `SafeAreaFitter` 写入归一化锚点 | 同左 | 等于 `Screen.safeArea` 映射后的 Canvas 矩形 |
| FloatingBall | 锚点=吸附边中点（右/左），Pivot=(0.5,0.5) | 同左 | 视觉 `max(72,MinTouch)`；HitArea ≥ `MinTouch×MinTouch`；默认 Y≈`0.35×safeH`；边距 16（compact 12）；Y 夹在安全区 |
| DebugPanel | `anchorMin=(1,0) anchorMax=(1,1)`，Pivot=(1,0.5) | `anchorMin=(0,0) anchorMax=(1,0)`，Pivot=(0.5,0) | 横屏宽 `clamp(680, ≤0.92W)`，高 `min(0.92H, H-2×12)`；竖屏宽 `W-16`，高 `clamp(0.55H, 0.86H)`；离边 12（竖屏 8） |
| Header | stretch top | stretch top | H=56；左右 padding 16/8 |
| TabBar | stretch | stretch | H=44；4 等分、minWidth 88 |
| Content | stretch fill | stretch fill | 由 VerticalLayoutGroup flex=1 撑满；`RectMask2D` |
| PresetRow | stretch（VLG 子） | 同左 | H=56；左右 padding 16；名称 24/资产 16 两列或主副两行（compact） |
| Display 行 | stretch（VLG 子） | 同左 | 行 H = max(44, MinTouch)；Label 列 120，Control flex；compact 时纵向两行 |
| Pipeline Footer | stretch bottom | 同左 | H=72；按钮 minWidth 96、minHeight MinTouch；间距 8 |
| Group Header | stretch | 同左 | H=44；左侧展开箭头 24 + 标题 + 右侧计数/脏点 |
| Field Drawer 行 | stretch | 同左 | H = max(44, MinTouch)；Label flex + Control 宽 160（Enum/Number）或 flex（Bool/Slider） |
| PerfHud | 左上（安全区）+12 | 同左 | H=48；宽自适应内容，最大 `0.6W`，超长省略 |
| ToastLayer | 底部居中（安全区）+24 | 同左 | 宽 `min(520, 0.86W)`，单项 H=44 |
| ConfirmDialog Card | 居中 | 居中 | 420×220；宽 ≤0.92W；按钮 120×MinTouch |

约束：除 SafeRoot 外，**没有任何元素允许使用绝对像素**；所有尺寸均为本表/主题中的参考单位，由 CanvasScaler 统一缩放，并在 `UiMetrics` 中按 DPI 修正最小触点（§5.7）。

### 5.2 视觉与交互规范

- 主题资源 `DebugUiTheme`（ScriptableObject）：面板底色（深色半透明 `#101216E6`）、卡片色、行/按钮/输入/强调/文本/HUD 球/遮罩/Toast 色、TMP 字体资产引用、字号 token（标题 24、正文 18、辅助 14、按钮 16、HUD 16）、圆角（面板 12 / 卡片 8 / 按钮 6）、9-slice 圆角精灵引用（`panelSprite/cardSprite/buttonSprite`）、行高 56/字段高 44/间距 8 token。UI 构建器 `DebugConsolePrefabBuilder` 读取主题的颜色/字体/字号/圆角精灵/行高/字段高/间距 token，不硬编码字体名或色值（透明射线热区 `Color(1,1,1,0)` 除外）；面板/卡片/行/按钮/输入框/Dropdown/Toast/Busy/Confirm 应用对应 Sliced 精灵，间距/字段高/行高布局值取自主题 token。`DebugUiThemeBuilder`（`Tools/GraphicsDebugConsole/Rebuild Theme & Font`）负责生成/刷新主题、三张 64×64 9-slice 圆角精灵（`Theme/Sprites/Rounded{Panel,Card,Button}.png`，border=radius+1）与字体资产。
- **Display/Pipeline 控件**：Display 页帧率/VSync/全屏模式/分辨率使用 `TMP_Dropdown`，自定义宽/高使用 `TMP_InputField`（`onEndEdit`/`onSubmit` 双提交去重、范围 320–16384、非法显示本地化校验文本并回退、Busy 时禁用）；Pipeline 枚举字段使用 `TMP_Dropdown`（`InspectorEnumFieldView`），数值字段使用 `TMP_InputField`（`InspectorNumberFieldView`，整数/小数、Min/Max 校验、提交进入草稿、脏点/不可用原因），提交/失焦即更新草稿并保持既有 Apply/Reset/Restore 语义。Compact 断点下 Display/Pipeline 行通过 `CompactRowLayout`（`ILayoutGroup`）切换为“标签在上、控件在下”两行式并保留 `MinTouch`。所有 Dropdown 使用 `DebugDropdown`（`TMP_Dropdown` 子类）：TMP 默认将弹层 Canvas `sortingOrder` 固定为 30000，与本系统根 Canvas 30000 同序会被根面板遮挡；`DebugDropdown` 覆写 `CreateDropdownList` 将弹层排序提升为 `rootCanvas.sortingOrder + 10`（Blocker 自动为 +9），确保选项列表绘制并命中在面板之上。
- 基准分辨率 1920×1080，`CanvasScaler` 固定 `ScaleWithScreenSize / ref 1920×1080 / match=0.5`（不随横竖屏切换 match，具体适配由 §5.7 的布局求解器完成）。
- 字号 token（ref 单位）按上面取值；不启用 TMP auto-size；主题提供 `textScale` 0.9–1.2（默认 1.0），所有布局在 0.9 与 1.2 下不得裁切控件（宽度不足时按文本省略规则处理）。
- **中文字体（owner 决策：先引入中文字体，然后做多语言切换显示）**：`Theme/Fonts/NotoSansSC-Regular.otf`（Noto Sans CJK SC Regular，SIL OFL 1.1，`OFL.txt` 随附）由 `DebugUiThemeBuilder` 生成 2048×2048 动态 SDF TMP 字体资产（`AtlasPopulationMode.Dynamic`，多图集）；所有 Prefab TMP_Text 共用该字体，运行时按需补齐字形。符号使用字体实际包含的 `▶/▼/■/□/●/✓`（避免 `▸/▾/☐/☑` 缺字）。
- **多语言切换**：`DebugLocalization` 提供 `DebugUiLanguage { Chinese, English }`、`LanguageChanged` 事件与 `T(zh,en)`；静态文案由 `LocalizedText` 订阅刷新，动态视图（Quality/Display/Pipeline/Tools/StatusBar/Transition/字段原因/组标题/只读/ConfirmDialog/行徽标）随事件重渲染；Header `LanguageButton` 显示 `中/EN` 切换。默认中文，与既有测试/验收口径一致。
- **卡片与 Toast 安全宽度**：`ConfirmDialog` 为遮罩下居中的 420×220 Card（标题/消息/取消/确认，窄屏按 `min(420, 0.92*safeWidth)` 夹紧）；`ToastLayer` 底部居中，宽 `min(520, 0.86*safeWidth)`；两者由 `ResponsiveLayoutController.Apply` 按安全区宽度更新。
- **交互反馈**：按钮按下缩放 0.97；页面切换 0.1s 交叉淡化；横屏抽屉从右侧滑入、竖屏底部抽屉从下方滑入（0.18s EaseOutCubic）+ 球淡出；收起反向。所有动画只改 `anchoredPosition`/`CanvasGroup.alpha`，不触发布局重建。
- 中英文：标签保留 HDRP 字段英文原名的 tooltip 便于对照。
- 触摸与鼠标统一用 UGUI Pointer 事件；所有可点击元素最小可点击区域 ≥ `UiMetrics.MinTouch`（§5.7）；禁用态/不可用态必须同时有视觉差异与 tooltip 文案。

### 5.3 悬浮球状态机（`FloatingBallView`）

```text
状态: Idle -> Pressed -> Dragging -> Snapping -> Idle；Expanded 时球隐藏（或贴边缩进）

PointerDown: 记录起点、锚点，进入 Pressed
PointerDrag: 位移 > 8 UI 单位(ref) 进入 Dragging；球跟随指针（x 夹在 [safeLeft, safeRight]，y 夹在 [safeBottom, safeTop]），避免出屏
PointerUp:
  - 若从未进入 Dragging 且位移 <= 8 UI 单位(ref)：触发 Click -> 切换面板
  - 否则进入 Snapping：目标 = 最近边缘（默认右缘；若球被拖到左半区则吸左缘，可用配置关闭）
    xTarget = (right ? safeRight - margin - halfW : safeLeft + margin + halfW)
    yTarget = Clamp(currentY, safeBottom + halfH, safeTop - halfH)
    anchoredPosition 0.15s EaseOutCubic 缓动到位
```

- 坐标换算统一用 `RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, eventData.position, eventData.pressEventCamera, out local)`；Overlay Canvas 下 `pressEventCamera` 为 null。
- 输入事件实现 `IBeginDragHandler/IDragHandler/IEndDragHandler/IPointerClickHandler`；不依赖新 Input System。触点尺寸见 §5.7.1：视觉 `max(72, MinTouch)`、HitArea `MinTouch×MinTouch`；拖动阈值以 UI 单位计（`8 * canvasScaleFactor` 屏幕像素），高 DPI/小屏下一致。
- 位置仅在会话内保留（静态字段），不写 PlayerPrefs；安全区变化（`Screen.safeArea` 每帧仅比较一次或 `OnRectTransformDimensionsChange`）时重新夹紧。

### 5.4 页面内容

**Quality 页（默认打开）**
- 预设列表：每个 `GraphicsType`/档位一行按钮：名称、`RpAssetName`（如 `HDRP Balanced`）、`当前` 徽标；点击发送 `SwitchQualityPreset(index)`；当前档位高亮；不可用档位不存在（列表来自真实 `QualitySettings.names`）。
- 摘要卡：当前档位、当前生效管线资产名、当前生效 `GraphicsSettings.currentRenderPipeline` 名称、该档绑定的 Profile（目标帧率/VSync/分辨率）。
- 与 Display 页的边界：Quality 页只管“选档 + 展示/应用该档 profile”，逐项精细调显示参数在 Display 页。

**Display 页**
- Target FPS：选项 `Unlimited(-1)`、30/60/90/120/144/165/240、Custom（输入 + Apply）。提示：`vSyncCount > 0` 时目标帧率可能被垂直同步覆盖。
- VSync：Off(0) / Every VBlank(1) / Second VBlank(2)。
- 全屏模式：`FullScreenMode` 四枚举 + Apply（`Screen.SetResolution(width, height, mode)`）。
- 分辨率：快捷按钮（原生=`Display.main.systemWidth/Height` 或 `Screen.currentResolution`、1920×1080、1600×900、1280×720、自定义宽高）、完整列表来自 `Screen.resolutions`（按宽高去重，保留最高刷新率；使用 `Resolution.refreshRateRatio`，避免已过时的 `refreshRate`）。Apply 后进入 display settle（2 帧）再回读。
- 所有控件显示的值来自实际系统状态；Apply 失败（例如非法宽高）时保持旧值并 toast。

**Pipeline 页**
- 顶部：当前资产卡片（资产名、instanceID、来源：档位绑定/默认、是否 HDRP）；非 HDRP 时整页只读提示。
- 分组 foldout（v1 白名单见 §6.5）：展开时按描述符生成 drawer（池化）；每行显示标签、当前草稿值、脏标记（圆点）、不可用原因（禁用 + tooltip）。
- 底部工具条（固定底栏，始终可见）：`Apply (N)`、`Reset Drafts`、`Restore Original`；Apply 期间禁用并显示 Busy。
- 草稿/基准语义（§4.3、§6.2）：`originals[assetId]` 保留**进入会话时**的原始值；草稿以当前资产值为起点编辑；Apply 成功后草稿清空/脏标记归零（新基准=当前值），`Restore Original` 仍可回到会话起点并再次触发重建。
- 所有交互仅改本地草稿；不会因为拖动滑条触发重建。动态列表（PresetRow、GroupView、Drawer、ToastItem）由视图按 theme prefab 池化/实例化生成，prefab 只需预置容器与静态骨架（见 §5.1）。

**Tools 页**
- Perf 区块：FPS（0.5s 窗口均值 + 最差帧 ms）、Main Thread ms、Draw Calls、Batches、SetPass、Tris/Verts、System Memory/Reserved、Particles（可选）。数值 4Hz 更新，仅页面可见或 PerfHud 开启时采样。
- SystemInfo 区块：设备/OS/CPU/内存、GPU 名称/厂商/版本/API/显存/ShaderLevel、maxTextureSize、supportsComputeShaders/supportsRayTracing、应用版本/Unity 版本/平台、屏幕分辨率/刷新率/全屏模式、当前质量档与管线资产。提供“复制”按钮（`GUIUtility.systemCopyBuffer`）。
- Logs：`Export Logs` → 调 `LogExportService.Export()`；显示结果路径（toast + 状态文本）；有 `Open Folder` 按钮时仅独立平台尝试打开目录（失败静默）。
- Exit：`Exit Game` → `ConfirmDialog` → `QuitService.Quit()`（延迟到帧末；Editor 内停止 PlayMode）。

### 5.5 字段树（裁剪版 RuntimeInspector 思路）

- 模型 `InspectorNodeModel { Id, Label, Tooltip, Kind, Value, PendingValue, IsDirty, Availability, AvailabilityReason, Children }`，由 `PipelineSnapshot` 生成；UI 不做数据推导。
- `InspectorFieldView` 抽象基类：`Bind(InspectorNodeModel, ICommandBus, fieldId)`、`Refresh(node)`、`Unbind()`；实现：`BoolDrawer`、`IntFieldDrawer`、`FloatSliderDrawer`、`EnumDrawer`、`IntScalableDrawer`、`FloatScalableDrawer`、`BoolScalableDrawer`（v1 可先支持前三类 + Enum，Scalable 用三档值编辑）。
- Drawer 提交行为：滑条在 `onEndDrag`/输入 `EndEdit` 时提交草稿（命令 `EditRpField`，Phase=Pipeline，但仅改草稿不写资产）；滚动/折叠不修改任何值；`Refresh` 时跳过正在编辑的输入框。
- 池化：展开分组时从池取 drawer，折叠/目录变化回收；不每帧销毁创建。
- 刷新：仅 `PipelineSnapshot` 版本变化或 4Hz 定时到才刷新；不依赖 Unity `Update` 轮询属性反射。

### 5.6 状态与错误呈现

- `Busy`：TransitionOverlay 显示“Applying pipeline…”并拦截射线；Quality/Pipeline 写操作置灰；完成后隐藏。
- 重建超时/未确认：toast + 状态栏黄字，日志 `[GraphicsDebugConsole] Pipeline rebuild not confirmed within N frames`。
- 非 HDRP 管线 / 无资产：Pipeline 页只读提示；Quality 页仍可切档。
- 日志导出成功/失败：toast 显示完整路径或错误消息。

### 5.7 响应式、比例与折叠屏适配（必须实现，验收见 §8 V11/V12）

> 目标：同一套 prefab 在横屏桌面（16:9/21:9/4:3）、竖屏手机（9:16/3:4）、折叠屏展开/折叠、分屏/多窗口、带刘海/挖孔安全区、不同 DPI 下都可用、不裁切、可点按、状态不丢。布局决策集中在一个纯函数求解器中（可 EditMode 单测），视图只执行计算结果。

#### 5.7.1 参考坐标系与缩放度量（`UiMetrics`）

- CanvasScaler 固定：`ScaleWithScreenSize`、`referenceResolution = 1920×1080`、`matchWidthOrHeight = 0.5`、`dynamicPixelsPerUnit = 1`。**不随横竖屏改 match**（改 match 会让竖屏 UI 相对过放大）；由求解器按真实可用空间重排。
- 由 `UiViewportWatcher` 提供输入：`screenW/screenH`（px）、`safeArea`（px，`Screen.safeArea`）、`dpi`（`Screen.dpi`）、`scaleFactor`（**`Canvas.scaleFactor`**；实现校正：`ScaleWithScreenSize` 模式下 UGUI `CanvasScaler.scaleFactor` 字段保持序列化初值 1，只有 `Canvas.scaleFactor` 反映当前 UI 缩放，因此 `ResponsiveLayoutController.ReadMetrics` 读取缓存的 Canvas 实际缩放）、`textScale`（主题，0.9–1.2）。
- 派生变量（全部为 UI 参考单位）：
  - `safeW = safeArea.width / scaleFactor`，`safeH = safeArea.height / scaleFactor`；`aspect = screenW / screenH`。
  - 最小触点：`dpiScale = dpi > 0 ? dpi / 160f : 1f`；`MinTouch = clamp(48 * dpiScale / scaleFactor, 44, 120)`。
    - 桌面 1080p（dpi≈96，scale≈1）：`48*0.6=28.8 → clamp 44`；
    - 手机 1080×2400 @440dpi（scale≈1.118）：`48*2.75/1.118 ≈ 118` UI 单位 ≈ 132px ≈ 48dp（正确，触摸目标按物理 dp 保证）。
  - 所有可交互行/按钮高度 `max(tokenHeight, MinTouch)`；球视觉尺寸 `max(72, MinTouch)`；行高、间距、圆角、字号取自 `DebugUiTheme` token（§5.2）。
  - 字体缩放只通过主题 `textScale`（投影到 TMP fontSize token 计算，不改 CanvasScaler）；布局不得依赖固定文本宽度。
- 参考单位是唯一设计单位；**禁止绝对像素**（唯一例外：安全区锚点归一化计算与悬浮球指针换算）。

#### 5.7.2 布局模式与断点（`ResponsiveLayoutSolver`，纯函数）

输入：`ViewportMetrics`（§5.7.1 全部字段）；输出：`LayoutPlan`：

```csharp
public enum LayoutMode { LandscapeDrawer, PortraitSheet }
public struct LayoutPlan
{
    public LayoutMode Mode;
    public bool Compact;                 // 字段行两行式、隐藏次要装饰
    public Vector2 SafeAnchorMin, SafeAnchorMax;   // SafeRoot 归一化锚点
    public Vector2 PanelAnchorMin, PanelAnchorMax, PanelPivot; // DebugPanel
    public Vector2 PanelAnchoredPos, PanelSize;     // 相对锚点的位置与尺寸(UI 单位)
    public float PanelMargin;                       // 12 横屏 / 8 竖屏
    public float MinTouch;                          // 见 5.7.1
    public bool BottomSheet;                        // 展开从底部滑入（否则右侧滑入）
}
```

规则（阈值在 `UiConstants` 冻结，可按 owner 调整但需同步验收表）：

| 条件 | 结果 |
|---|---|
| `aspect >= 1.2`（16:9=1.78、4:3=1.33、21:9=2.33、分屏 1.25） | `LayoutMode.LandscapeDrawer`：抽屉贴右缘；`PanelW = min(680, 0.92*safeW)`；`PanelH = min(0.92*safeH, safeH-24)`；右边距 `PanelMargin=12`，垂直居中；球默认贴右缘、`y≈0.35*safeH` |
| `aspect < 1.2`（9:16=0.5625、3:4=0.75、折叠竖持 904×2208=0.41） | `LayoutMode.PortraitSheet`：底部抽屉；`PanelW = safeW - 16`；`PanelH = clamp(0.72*safeH, 0.55*safeH, 0.86*safeH)`；底部边距 `PanelMargin=8`；从底部滑入；球在面板展开时隐藏，收起时仍按上次吸附边（默认右）显示 |
| `PanelW < 480` 或 `safeH < 520` 或 `safeW < 640` | `Compact = true`：Display/Pipeline 行改为“标签在上、控件在下”两行式；隐藏 PresetChip、次级说明合并进 tooltip；header 标题缩短；TabBar 允许横向滚动（每 tab 仍保持 minWidth 88 且可点） |
| `safeW/safeH` 异常（≤0、NaN、安全区为空） | 回退整屏安全区；`MinTouch=44`；不抛异常 |

尺寸写入优先级：`ResponsiveLayoutController` 计算 `LayoutPlan` 后**只写** SafeRoot 锚点、DebugPanel 的 anchors/pivot/sizeDelta/anchoredPosition、球的活动范围与尺寸；不改页面内容节点、不重建页面（避免丢状态/GC）。

#### 5.7.3 视口变化事件与折叠屏（`UiViewportWatcher` + `ResponsiveLayoutController`）

- 检测（轻量、无每帧分配）：每帧比较缓存值 `Screen.width/height`、`Screen.safeArea`、`Canvas.scaleFactor`（经 `ReadMetrics`）、`Screen.dpi`（值类型比较）；同时监听 Canvas 的 `OnRectTransformDimensionsChange` 作为兜底。**不依赖 `Screen.orientation` 事件**（折叠屏/分屏/多窗口可能不改变 orientation）。
- 合并：变化发生后延迟 1 帧应用（避免折叠/拖拽窗口期间每帧重排抖动）；应用一次后缓存新值，稳态 0 分配。
- 应用顺序：
  1. 取消进行中的手势（球拖拽/吸附、滑条拖动、滚动惯性）——不向调度器提交半成品命令；
  2. `LayoutPlan = solver.Solve(metrics)`；
  3. 写 SafeRoot/面板/球布局；
  4. 球：按当前吸附边重新夹紧到新安全区并立即置于吸附位（无需动画或 0.1s 微调）；若面板展开则保持隐藏；
  5. 面板：按 `BottomSheet` 选择滑入方向；若已展开则**无动画直接重排**到新矩形；
  6. 页面：保持 `当前 Tab / 草稿与脏标记 / 分组展开状态 / 面板展开态`；`ScrollRect.verticalNormalizedPosition` 保持并在布局后 Clamp；编辑中的输入框提交或取消（取消为安全默认，避免跨布局输入错位）；
  7. Toast 重新锚定到新安全区底部；ConfirmDialog 居中自动生效；TransitionOverlay/遮罩 stretch 不受安全区影响。
- 折叠屏口径（v1）：**折叠/展开/分屏统一当作“视口尺寸 + 安全区变化事件”处理**，走上面的重排路径；不依赖厂商铰链/姿态 API（Unity 2022.3 内置无统一 API），不要求避开铰链物理区域（`Screen.safeArea` 已覆盖主要挖孔/刘海；`Screen.cutouts` 留作 P2）。验收要求是“任意宽高比跳变后 1 帧可用、状态不丢、不越界”。

#### 5.7.4 悬浮球在比例变化下的规则

- 吸附边取值 `Left | Right`（默认 `Right`，会话内记住）；竖屏/横屏/折叠切换后不重置边偏好。
- 坐标与夹紧：`centerX` ∈ `[safeLeft + margin + w/2, safeRight - margin - w/2]`，`centerY` ∈ `[safeBottom + margin + h/2, safeTop - margin - h/2]`；安全区或视口变化后立即 Clamp 并吸附到当前边。
- 面板展开时球隐藏（不可见、不可交互、`blocksRaycasts=false`）；面板收起时球出现在吸附位。拖拽中发生视口变化：取消拖拽 → 置吸附位。
- 竖屏底部抽屉展开时球隐藏，但收起后的默认 Y 仍为 `0.35*safeH`（位于底部抽屉上方区域之外）。

#### 5.7.5 响应式验收标准（R1–R9；与 §8 V11/V12 对应）

> 判定以自动化断言（EditMode 求解器矩阵 + PlayMode RectTransform 边界/文本溢出检查）为主，Player 分辨率切换人工/脚本抽检为辅。所有“±”为容差（UI 单位，除非注明 px）。

| ID | 场景 / 视口 | 通过条件 |
|---|---|---|
| **R1 横屏抽屉** | 1920×1080、1280×720、2560×1080、1024×768、800×600 | ① `LayoutMode=LandscapeDrawer`；② 面板右边距 `12±1`，`PanelW = min(680, 0.92*safeW) ±1`，`PanelH ≤ 0.92*safeH` 且完全位于 SafeRoot 内；③ Header/TabBar/StatusBar 始终可见不裁切；Pipeline 的 Footer（Apply/Reset/Restore）固定可见可点；Display 的 Apply 在非 Compact 下无需滚动可见、Compact 下允许滚动触达；Tools 的 Exit 允许滚动触达；字段/内容区可滚动；④ 球中心 X 距安全右缘 `16+ballW/2 ±1`，Y 在安全区内；⑤ 页面中不存在超出面板内容区且未提供滚动/省略的元素（文本溢出仅允许 PresetChip/资产名/路径/HUD 四处）。 |
| **R2 竖屏底部抽屉** | 1080×1920、750×1334、768×1024、720×1280 | ① `LayoutMode=PortraitSheet`；② 面板底部边距 `8±1`，宽 `safeW-16 ±1`，高在 `[0.55*safeH, 0.86*safeH]`；③ Header 关闭按钮始终可见可点；TabBar 4 个页签均可点达（等分且各 ≥88 UI 单位；若累计超宽则启用横向滚动且可滑到全部页签）；④ 内容纵向滚动可达所有控件；PanelW<480 或 safeH<520 时 `Compact=true`，Display/Pipeline 行两行式不重叠；⑤ 无文本与控件重叠/越界（例外同上）。 |
| **R3 折叠/分屏动态切换** | 2208×1768 ↔ 904×2208 ↔ 2208×1768，连续 5 次；面板展开、Pipeline 页、1 项脏草稿、2 个分组展开 | ① 每次 resize 后 **1 帧内**（+1 帧合并）完成模式切换与重排，无残留旧矩形；② Tab、草稿值/脏标记、分组展开态、面板展开态全部保留；③ 滚动位置 Clamp 有效（不越界、不归零除非原先为 0）；④ 球被夹紧/吸附到新安全区；正在拖拽/滑条拖动时手势被取消且不产生半成品命令；⑤ 无异常/Error 日志、无重复子节点增长、Busy 状态不卡死。 |
| **R4 安全区/挖孔** | 1080×2400（safeArea 顶部 60px、底部 34px、左右 0）及竖屏 768×1024 无安全区 | ① SafeRoot 锚点等于 `safeArea/screen`（±1px）；② 球、面板、PerfHud、Toast、ConfirmDialog 及全部可交互元素完全位于安全区内；③ Backdrop/TransitionOverlay 允许铺满整屏；④ 没有可交互元素落入安全区外（挖孔/刘海区）。 |
| **R5 触点与缩放** | (a) 1080×2400 @440dpi；(b) 1920×1080 dpi=96/0；(c) textScale=0.9/1.0/1.2 × {1920×1080, 1080×1920} | ① (a) 球、Tab、关闭、Apply/Reset/Restore/Export/Exit/字段行等所有可点元素物理尺寸 ≥47.5dp（目标 48dp；`uiSize*scaleFactor/(dpi/160)` 计算，测量可点击 RectTransform 高/宽）；② (b) 最小高度/宽度 ≥44 UI 单位；③ (c) 三档字号下无按钮/标签裁切、无重叠；允许省略处仅限 §R1 列出的四处且必须带 tooltip 或完整文本副本。 |
| **R6 极端比例** | 2560×1080（21:9）、800×600、1024×768 | ① 21:9：面板宽度保持 680 不拉伸，内容不超出 680 宽；② 800×600 与 1024×768：面板按 `0.92*safeW` 收窄，Header/TabBar 仍可用，Pipeline Footer 按钮不被裁掉，字段区可滚动；③ 球与面板互不遮挡。 |
| **R7 指针/状态** | 面板收起、Busy 遮罩、ConfirmDialog、字段滚动 | ① 收起态面板 `blocksRaycasts=false`，不拦截场景点击；② Busy 时遮罩拦截全部射线，后台按钮不可点；③ 字段区拖拽滚动不移动球；展开态球隐藏不可点；④ ConfirmDialog 打开时背景不可操作，取消/确认后恢复；⑤ 触摸/鼠标模拟拖拽球均能吸附。 |
| **R8 开销** | 稳态 30 帧（无 resize）、resize 单次 | ① 稳态 `UiViewportWatcher` 0 B/帧分配、无布局重建；② resize 才触发一次重排，之后不再重复计算布局；③ 不因重排创建/销毁页面节点（仅可能重建池化 drawer 视需要，数量有界）。 |
| **R9 降级** | `Screen.dpi<=0`、`safeArea` 为零矩形、CanvasScaler 缺失 | 求解器回退：`dpiScale=1`、安全区=整屏、MinTouch=44；不抛异常，UI 仍可用（日志记录一次警告）。 |

#### 5.7.6 自动化测试落点

- `Tests/EditMode/WP-C/ResponsiveLayoutSolverTests.cs`（V11）：把 R1/R2/R4/R5/R6/R9 的视口矩阵直接喂给纯求解器，断言 `LayoutPlan` 字段（Mode/PanelSize/PanelMargin/Compact/MinTouch/SafeAnchor）；不依赖 GameObject。
- `Tests/EditMode/WP-C/UiMetricsTests.cs`：MinTouch 公式在各 dpi/scale 组合下的边界（clamp 44/120、dpi=0）。
- `Tests/PlayMode/WP-C/ResponsivePrefabTests.cs`（V12）：实例化 prefab，对 SafeRoot/DebugPanel/各页关键节点做 Rect 边界与重叠断言（默认 Game 视口），并模拟 viewport 变化调用 `ResponsiveLayoutController.Apply(plan)` 验证状态保持；Editor 下 `Screen.SetResolution` 不可靠，Player 真分辨率切换放 V8/V12 人工/脚本抽检。
- 所有验收结果记录实际视口、Canvas scaleFactor、dpi、断言值；失败修复后重跑，不降低阈值。

---

## 6. 运行时服务与调度细节

### 6.1 命令排空与合并（伪代码）

```csharp
// Runtime/DebugConsoleScheduler.cs (MonoBehaviour)
void LateUpdate() => _core.Tick(Time.frameCount, Time.unscaledTime);

// Core/DebugSchedulerCore.cs
public void Tick(int frame, float now)
{
    if (_state == SchedulerState.Suspended) return;
    ProcessPendingAfterRebuildIfIdle(frame, now);

    var immediate = _queue.DrainPhase(CommandPhase.Immediate);
    foreach (var c in immediate) ApplyImmediate(c);          // 纯 O(1) 设置/触发服务

    var display = _queue.DrainDisplayCoalesced();
    if (display.HasValue) ApplyDisplay(display.Value);       // Screen.SetResolution 等，一次

    if (_state == SchedulerState.Idle)
    {
        var pipe = _queue.DrainPipelineCoalesced();
        if (pipe.HasValue) BeginPipelineApply(pipe.Value, frame);
    }
    else if (_state == SchedulerState.Rebuilding || _state == SchedulerState.Verifying)
    {
        if (CheckRebuild(frame)) { _state = SchedulerState.Idle; Invalidate(); }
        else if (frame - _rebuildStartFrame >= _config.TimeoutFrames)
        { Warn("Pipeline rebuild not confirmed"); _state = SchedulerState.Idle; Invalidate(); }
    }
    MaybeRefreshState(now);                                  // 版本变化立即；否则 4Hz
}
```

### 6.2 各后端语义

**QualitySettingsBackend**
- `SwitchTo(index)`：记录切换前生效资产实例（`GraphicsSettings.currentRenderPipeline`）；`QualitySettings.SetQualityLevel(index, true)`；读取切换后 `GraphicsSettings.currentRenderPipeline`。若实例未变（同资产档位）→ `NoRebuildNeeded`；若变为目标档资产 → `RebuildExpected`；若仍为空/串档 → 记录警告，状态等待下一帧复核。
- 应用 profile：`Application.targetFrameRate`、`QualitySettings.vSyncCount`（只写 profile 中显式配置的项）；不触碰分辨率除非 profile 指定。

**DisplayBackend**
- `SetResolution(w,h,mode)`：参数校验（w/h ≥ 320，≤ 显示器最大值）→ `Screen.SetResolution(w,h,mode)`；记录请求，进入 display settle；settle 后读取 `Screen.width/height/fullScreenMode`，若与请求不符则回显真实值并提示（不是错误）。
- `SetTargetFrameRate(int)`：允许 -1 与 1..1000；写 `Application.targetFrameRate`。
- `SetVSync(int)`：允许 0..2（超范围钳制，记录日志）。

**HdrpPipelineBackend**
- `ReadCurrent()`：`GraphicsSettings.currentRenderPipeline as HDRenderPipelineAsset`；为空或非 HDRP → 返回 `IsHdrp=false`，Pipeline 页只读。
- `ApplyBatch(batch)`：
  1. 若 batch 含预设切换：先执行 `IQualityBackend.SwitchTo`，基准资产随之改变；丢弃同一批中基于旧资产的 RP 编辑。
  2. 若有 RP 编辑：取 `originals[asset.instanceID]` 拷贝 → 逐项 `Set` → 一次性 `asset.currentPlatformRenderPipelineSettings = copy`（只在当前资产 == 生效资产时才会走 `base.OnValidate`，见 §1.4）。
  3. 记录 `expectedAssetId` 与写回前的 `RenderPipelineManager.currentPipeline` 引用；返回 `RebuildExpected`。
- `CheckRebuild()`：判定成功的任一充分条件（S4 Editor PlayMode 与 Windows Player 均确认）：`RenderPipelineManager.currentPipeline` 实例变化，或 `GraphicsSettings.currentRenderPipeline` 实例变化且 `RenderPipelineManager.currentPipeline != null`；若写回后第 2 个观察帧仍未确认 → 执行一次 `currentPlatformRenderPipelineSettings` self-assignment 受控刷新；累计超过 15 帧仍未确认则计为未确认。
- `RestoreOriginal(assetId)`：把 `originals[assetId]` 写回并等待重建；`CaptureBaseline` 在会话启动与首次切档后按需补充记录（每个资产只记录首次进入时的值）。
- 不写磁盘；不尝试创建资产；异常（资产缺失/HDRP 版本字段不匹配）捕获并转为只读状态 + 日志，不让异常冒泡到调度器。

**PerfSampler / SystemInfoProvider / LogExportService / QuitService**
- `PerfSampler`：持有 `ProfilerRecorder` 集合（参考 `Fps.cs:78-88` 的 Recorder 名称但独立实现），按需 `Start/Stop/Dispose`；FPS 用 unscaledDeltaTime 0.5s 窗口均值 + 窗口内最差帧；采样只在 Tools 页可见或 PerfHud 开启时运行；`SystemInfo` 静态信息缓存一次，动态项（Screen/Quality/Pipeline）4Hz 读取；全部字段空值/不支持时显示 `N/A`。
- `LogExportService`：目标路径 `Application.persistentDataPath/GraphicsDebugConsole/logs/gdc_yyyyMMdd-HHmmss.log`；内容 = 头部元数据 + 最近最多 2000 条日志（优先 `DebugLogManager.Instance.GetAllLogs(2000, ...)`；无该实例或无 `GetAllLogs` 时用自有 ring buffer）；UTF-8 无 BOM；目录不存在则创建；导出在主线程执行（文件通常很小）；返回 `ExportResult { Success, Path, Error }`。
- `QuitService`：延迟到当前帧末 `Application.Quit()`；`#if UNITY_EDITOR` 下停止 PlayMode（`UnityEditor.EditorApplication.isPlaying = false`，该 `#if` 置于 Runtime 程序集并在 Player 构建验证）。

### 6.3 功能组件数据格式（日志导出头部）

```text
=== GLX GraphicsDebugConsole log export ===
time=2026-12-19T01:30:00+08:00
app=Custom_HDRP product=Sponza_2 unity=2022.3.62f1 platform=WindowsPlayer
device=... os=... cpu=... memory=...MB
gpu=... vendor=... version=... api=Direct3D11 gfxMem=...MB shaderLevel=... maxTex=...
pipeline=HDRP Balanced (HDRenderPipelineAsset, id=...) quality=Medium(2) fallbackDefault=false
display=1920x1080@60 mode=FullScreenWindow targetFps=-1 vsync=1
perf=fps=58.2 frameMs=17.18 mainThreadMs=... drawCalls=... batches=... setPass=... tris=... verts=...
--- logs (max 2000) ---
[HH:mm:ss] [LogType] message
stackTrace (if any)
```

### 6.4 v1 Pipeline 白名单（初版，实施时在 `RpTunableCatalog` 冻结具体字段）

全部 `RebuildRequired = true`；`FeatureGate` 非空项从“关→开”要求覆盖清单为 true，从“开→关”总是允许。**v1 默认可编辑组 = LightLoop / Shadows / PostProcess / Decals / Features（按 §10 Q1 推荐值冻结；owner 若在 W1 前另有指示再调整）。DynamicRes / Rendering / Scalable 在 v1 只读展示（不做编辑），保留为 P1 候选。**

| 组 | 字段（示例来源） | Kind | Gate |
|---|---|---|---|
| LightLoop | `lightLoopSettings.maxDirectionalLightsOnScreen`、`maxPunctualLightsOnScreen`、`maxAreaLightsOnScreen`、`maxDecalsOnScreen`、`maxCubeReflectionOnScreen`、`maxPlanarReflectionOnScreen`、`maxLightsPerClusterCell`、`maxLocalVolumetricFogOnScreen`、`supportFabricConvolution`（`Lighting/LightLoop/GlobalLightLoopSettings.cs:217-291`） | Int/Bool | `supportFabricConvolution` 需 Gate，其余仅调数值 |
| Shadows | `hdShadowInitParams.maxShadowRequests`、`shadowFilteringQuality`、`areaShadowFilteringQuality`、`punctualLightShadowAtlas.shadowAtlasResolution`、`areaLightShadowAtlas.shadowAtlasResolution`、`punctualLightShadowAtlas.useDynamicViewportRescale`、`cachedPunctualLightShadowAtlas`、`allowDirectionalMixedCachedShadows`（`Lighting/Shadow/HDShadowManager.cs:184`） | Int/Enum/Bool | 无（不改能力开关） |
| PostProcess | `postProcessSettings.lutSize`、`lutFormat`、`bufferFormat`（`PostProcessing/GlobalPostProcessSettings.cs:52`） | Int/Enum | 无 |
| Decals | `decalSettings.drawDistance`、`atlasWidth`、`atlasHeight`、`perChannelMask`（`Material/Decal/GlobalDecalSettings.cs:9-25`） | Int/Bool | `perChannelMask` 需 Decals Gate |
| DynamicRes | `dynamicResolutionSettings.enabled`、`minPercentage`、`maxPercentage`、`upsampleFilter`、`forceResolution`、`forcedPercentage`（Core `Common/GlobalDynamicResolutionSettings.cs:55-140`） | Bool/Enum/Float | v1 只读展示；P1 才允许编辑（若开放：`enabled` 需覆盖标记） |
| Features | `supportSSR`、`supportSSAO`、`supportSSGI`、`supportVolumetrics`、`supportSubsurfaceScattering`、`supportDecals`、`supportDecalLayers`、`supportMotionVectors`、`supportDistortion`、`supportTransparentBackface`、`supportTransparentDepthPrepass`、`supportTransparentDepthPostpass`、`supportDitheringCrossFade`、`supportShadowMask`、`supportLightLayers`、`supportRayTracing`、`supportRuntimeAOVAPI`（`RenderPipelineSettings.cs:203-394`） | Bool | 各自 Gate（见覆盖清单） |
| Rendering | `supportedLitShaderMode`、`msaaSampleCount`、`colorBufferFormat`、`customBufferFormat` | Enum | v1 只读展示（高风险，P1 再评估，见 Q1） |
| Scalable | `lodBias`、`maximumLODLevel`、`sssSampleBudget`、`shadowResolutionPunctual/Directional/Area`（`RenderPipelineSettings.cs:399-420`、`Settings/ScalableSetting.cs:16-140`） | *Scalable | v1 只读展示；P1 候选 |

v1 实现范围：**LightLoop / Shadows / PostProcess / Decals 数值与枚举 + Features 布尔（受 Gate）**；DynamicRes / Rendering / Scalable 只读展示，P1 再评估（Q1）。

### 6.5 构建覆盖清单（`IFeatureCoverage`）

```csharp
public sealed class DebugFeatureCoverage : ScriptableObject
{
    public string[] IncludedAssetPaths;         // 生成时的资产列表
    public string[] AnySupportedFeatures;       // 并集：SSR, SSGI, RT, Volumetrics, Decals, ShadowMask, ...
    public string[] Notes;                      // 生成口径说明（target/stripping 状态）
}
```

- 生成器 `Editor/FeatureCoverageGenerator`（菜单 `Tools/GraphicsDebugConsole/Rebuild Feature Coverage`）：取 `EditorUserBuildSettings.activeBuildTarget`，复刻 HDRP 的资产集口径（启用的 quality 资产 + 默认资产（当某档无覆盖）+ 场景依赖 + 带 `HDRPAssetBuildLabel` 的资产，对应 `HDRPPreprocessShaders.cs:326-360`），读 `currentPlatformRenderPipelineSettings` 汇总各 `support*`、`msaaSampleCount`、`dynamicResolutionSettings.enabled`，写入 `Assets/Plugins/Glx.GraphicsDebugConsole/Config/DebugFeatureCoverage.asset`。
- Editor 面板 `Editor/FeatureCoverageWindow`（菜单 `Tools/GraphicsDebugConsole/Feature Coverage`）列出 HDRP Asset 及其 Feature 覆盖；用户可显式选择额外纳入构建覆盖的现有资产并预览变更。点击 Apply 才更新 `HDRP:IncludeInBuild` 标签；保留其它标签，只撤销本工具此前添加的标签，不改 HDRP 设置字段或 `allowShaderVariantStripping`。默认不选择额外资产、不应用标签、不覆盖项目现有裁剪设置。生成器随后按 HDRP 实际资产并集产出 Coverage；当前默认资产可在用户明确选择后为 SSR/RT 提供构建覆盖。
- 面板不能凭空声明某个 Asset 不支持的 Feature，也不直接编辑 shader variant；实际裁剪由 HDRP 构建流程根据纳入构建的资产并集及各资产现有 `allowShaderVariantStripping` 执行。运行时仍以生成的 `DebugFeatureCoverage` 为准。
- 运行时默认拒绝：无覆盖资产或清单为空 → 所有 `FeatureGate` 开关不可由关→开，仅数值/关闭可编辑；UI 显示原因“构建覆盖未声明（请重建 Feature Coverage）”。
- 覆盖清单是**保守上界**：真实构建若额外剥离仍可能失败，因此须在开发包验证；默认保留当前项目 `allowShaderVariantStripping` 行为，不自动关闭裁剪。

---

## 7. 构建与平台约束

### 7.1 构建

- HDRP 变体裁剪见 §1.4/§6.5；Feature Coverage 面板仅管理用户显式选择资产的 `HDRP:IncludeInBuild` 标签，默认沿用项目各 HDRP Asset 当前的 `allowShaderVariantStripping`，不自动改动它。
- Runtime 程序集不得出现 `UnityEditor` 未包裹引用；`QuitService` 的 Editor 分支用 `#if UNITY_EDITOR` 并在 Player 构建冒烟。
- Editor 生成器只在 Editor 程序集；覆盖资产需被 prefab 引用或放 Resources（v1 由 prefab 序列化引用，保证进包）。
- Domain Reload 关闭（Enter Play Mode Options）时：所有 static 状态（单例、事件、会话快照引用）必须可在 `Install` 初始化并在 `Shutdown` 清空，不依赖静态构造。

### 7.2 平台差异记录

- Windows Standalone：`Screen.SetResolution`/`FullScreenMode`/`Screen.resolutions` 正常；为 v1 主验证平台。
- Android：`QualitySettings.vSyncCount` 被忽略（平台强制），`Application.targetFrameRate` 在部分模式受显示器刷新与帧节奏限制；`Screen.SetResolution` 行为与桌面不同；`Screen.safeArea` 必须适配；U GUI 拖拽用 Pointer 事件天然兼容触摸。v1 只保证不报错与安全区适配，不做真机验收（Q4）。
- Editor PlayMode：`Screen.SetResolution` 不改变 Game 视图实际分辨率，只回显显示器相关值；验收以 Player 为准，Editor 只验交互与状态机。

---

## 8. 验证计划

| ID | 方式 | 验证内容 | 通过条件 |
|---|---|---|---|
| V1 | EditMode | `CommandCoalescer`：同 Key last-write-wins、阶段排序、Switch 丢弃旧编辑、Restore 清空 | 全用例通过；纯逻辑无 Unity 依赖（可用 fake 时间） |
| V2 | EditMode | `DebugSchedulerCore` 状态机：Idle→Pending→Rebuilding→Idle、重建期命令合并延迟、超时路径、display settle、不可重入 | 全分支用例通过；无每帧重复 Apply |
| V3 | EditMode | `QualityPresetCatalog`：6 档映射、名称空格/大小写、未知档位 Custom、无资产 fallback、同资产识别 | 全用例通过 |
| V4 | EditMode | `GraphicsType` 预设目录生成与 `RpTunableCatalog` 描述符/委托往返（对 `RenderPipelineSettings` **值拷贝**做 get/set/diff，不写磁盘资产）、FeatureCoverage gate 判定（开→关允许，关→开仅 covered 允许） | 往返一致；未覆盖特性不可开启；磁盘资产文件无改动 |
| V5 | EditMode | 纯工具：FpsMath 窗口/最差帧、LogRingBuffer 上限/线程入队、LogExportFormatter 头部格式、草稿 diff/Reset | 全用例通过 |
| V6 | PlayMode | prefab 拖入空场景：自动建 EventSystem、单例防重、悬浮球存在并可点击打开面板、四页切换不报错、无事件/异常日志 | 无 Error/Exception；UI 状态正确 |
| V7 | PlayMode（Editor） | 端到端：Quality 页切换 Low→Medium→Low（真实资产）；验证 `QualitySettings.GetQualityLevel` 变化、当前管线资产名变化、Busy 遮罩出现并消失；RP 草稿编辑→Apply（写回并观察重建确认/超时路径）；Reset/Restore 后值恢复 | 按 S4 spike 固化后的预期判定；无残留 Busy；恢复后值等于 baseline |
| V8 | Player（Windows Development/Standalone） | 构建冒烟：预fab 进场景，运行、拖拽球、切档、Pipeline 页只读/可编辑项、日志导出文件存在且含头部、退出确认后进程结束；构建日志无 `UnityEditor` 编译错误 | 手动/脚本检查全过；导出文件内容抽检 |
| V9 | Player/Profiler | 稳态开销：面板收起、HUD 关闭 30 帧记录 GC Alloc 为 0/帧（或 ≤ 噪声）；面板打开时 4Hz 刷新无明显卡顿 | 满足 §2.2 空闲预算 |
| V10 | 负向 | 无覆盖资产/非 HDRP 管线/无 IngameDebugConsole 实例三种降级路径 | 页面只读/降级提示正确，无异常 |
| V11 | EditMode | 响应式求解器矩阵：`ResponsiveLayoutSolver`/`UiMetrics` 覆盖 R1/R2/R4/R5/R6/R9 全部视口（1920×1080、1280×720、2560×1080、1024×768、800×600、1080×1920、750×1334、768×1024、720×1280；dpi 0/96/440；textScale 0.9/1.0/1.2；安全区刘海 insets；异常输入） | `LayoutPlan` 字段符合 §5.7.5 公式：Mode/PanelSize/PanelMargin/Compact/MinTouch/SafeAnchor 全部断言通过；无异常 |
| V12 | PlayMode + Player 抽检 | 响应式 prefab 断言（关键节点 Rect 在安全区/面板内、无控件重叠、文本不越界）；模拟视口序列 2208×1768→904×2208→2208×1768 调用 `Apply(plan)` 验证 R3 状态保持；Player 中实际切换窗口/分辨率做 R1/R2/R4 抽检 | R1–R9 全部通过或如实记录差异；resize 后 1 帧内重排；Tab/草稿/展开态保留；无 Error/Exception、无 Busy 卡死 |
| V13 | 收尾核对 | 清理与留存清单（§8.3）：`git status` 仅预期文件、无临时 harness/构建产物/原始大日志入库、验证证据齐全、TearDown 恢复验证、执行命令已记录 | 全项通过；B3 签收前完成 |
| V14 | EditMode/Editor | Feature Coverage 面板资产选择与标签同步：仅 Apply 后改显式选择资产的 `HDRP:IncludeInBuild` 标签、保留其它标签、只撤销本工具添加的标签、不改 `allowShaderVariantStripping`；生成器反映 HDRP 实际资产并集 | 预览/应用行为正确；预置标签不被误删；生成 Coverage 与选中资产一致；无非预期资产改动 |
| V17 | Player/Profiler（W4，V9b） | 展开态开销：面板展开、Pipeline 字段树 29 字段、4Hz 刷新开启，120 帧记录 GC 分配/帧耗时/状态发布/布局重算；另测滚动 60 帧与空闲对照；ProfilerRecorder `GC Allocated In Frame` + 自测有效性 | 刷新间隔帧 0 B/帧、无布局重算、无状态重复发布；刷新帧开销隔离且帧时间无明显卡顿；滚动平滑 |
| V18 | Player（W4，Coverage 开发包） | 按 Q2 显式选择 HDRP 资产（`HDRP:IncludeInBuild`）生成 Coverage 后构建 Development Player；Player 内开启已覆盖特性并观察重建/渲染，尝试未覆盖特性；构建后恢复标签/EditorPrefs/Coverage | 已覆盖特性 Apply 成功、Busy/重建正常、渲染无缺着色器/错误；未覆盖仍禁用/拒绝；恢复后资产无漂移 |

**W3 验收状态（2026-12-19）**：V1–V14 均已通过并留证；最终门禁 EditMode 65/65、PlayMode 15/15；Player V9（30 帧 0 B/帧 GC、0 次布局重算）与 V12（1280×720/1024×768/800×600/600×800/1280×720 五轮 90/90 检查）通过；V13 清理核对完成。详见 `HANDOFF.md` 验收台账与 `validation/B3/Summary.md`。

**W4 验收状态（2026-12-19）**：主题 9-slice 精灵/间距字段高行高 token 消费、Display/Pipeline Dropdown/InputField 与校验、Compact 两行布局完成；最终门禁 EditMode 66/66、PlayMode 23/23（含修复 `Backdrop` 兄弟顺序遮挡真实射线点击、TMP Dropdown 弹层 Canvas 与根 Canvas 同序被面板遮挡、Header/TabBar/StatusBar 固定高度被弹性拉伸的回归用例）；Player V17（展开 Pipeline 29 字段 120 帧：111 帧 0 B、4Hz 刷新帧 9 帧约 15KB/次、平均 16.672ms；滚动最大 16.750ms）与 V18（Coverage 开发包：已覆盖 SSR 关→开重建渲染正常，未覆盖 SSRTransparent 拒绝，标签/Coverage 恢复）通过；详见 `HANDOFF.md` 验收台账与 `validation/B4/Summary.md`、`validation/V17|V18/Summary.md`。已知未做项：P2 字体/包体精简与 Android/IL2CPP 真机/安全区验收待 owner 决策（v1 沿用 Q4 不含 Android 真机）。

### 8.1 验证与收尾流程

每个波次固定流程（集成者执行；子代理只写代码/测试并回报）：
1. **实现/自检**：子代理完成 WP 并输出 ready-for-gate 回报（交付文件、测试、已知问题、契约偏差）。
2. **单次门禁**：集成者启动 Unity 一次完成：编译（Editor + Player 目标）→ EditMode（V1–V5、V11、V14）→（W2 起）builder 装配 → PlayMode（V6、V12）→ Feature Coverage 面板检查/生成器；禁止并行启动 Unity（单实例锁）。
3. **证据归档**：测试结果 XML/摘要、实际执行命令、实际值 vs 门槛写入 `validation/<ID>/`；失败/降级同样保存；不覆盖旧快照。
4. **修复回归**：失败按文件所有权路由回对应 WP；修复后重跑同一门禁；同一 Barrier 连续 2 次失败停止推进，更新 HANDOFF 交 owner。
5. **清理检查**（每次门禁后必做，见 §8.3）：`git status` 仅预期文件；无临时脚本/构建产物/未恢复的资产或场景改动。
6. **文档与交接**：更新 HANDOFF 验收台账、todolist 状态表/执行日志、DESIGN（若实现修正设计）；必要时 owner 复核。
7. **提交**：每个通过门禁的里程碑由集成者创建自包含本地提交（conventional 前缀 + 改动摘要 + 验证结果；不 push，除非 owner 要求）。
8. **最终收尾（W3/Barrier B3）**：全部 V 项通过 → V13 清理/留存核对 → 关闭或携带开放问题 → 冻结交接。

### 8.2 测试改动与落点（test 怎么改）

- **不改动任何现有测试/代码**：当前项目 `Assets/` 下没有既有自动化测试目录（仅有 `Sponza.Runtime` 与 `IngameDebugConsole.*` 三个 asmdef 及既有脚本），本系统不修改任何现有脚本、asmdef 或场景。
- **新增测试程序集**（由集成者在 W1 前建骨架）：
  - `Tests/EditMode/Glx.GraphicsDebug.EditModeTests.asmdef`：`includePlatforms=["Editor"]`、`defineConstraints=["UNITY_INCLUDE_TESTS"]`，引用 Core/UI/Runtime + `UnityEngine.TestRunner`、`UnityEditor.TestRunner`。
  - `Tests/PlayMode/Glx.GraphicsDebug.PlayModeTests.asmdef`：`includePlatforms=[]`、`defineConstraints=["UNITY_INCLUDE_TESTS"]`，引用 Core/UI/Runtime + `UnityEngine.TestRunner`（不得引用 UnityEditor）。
  - 测试文件按 WP 分子目录（`Tests/EditMode/WP-A|WP-B|WP-C|WP-D/`、`Tests/PlayMode/WP-C|WP-E|WP-F|WP-G/`）；公共 Fake 在 `Tests/Shared/Fakes/`（集成者所有）。
- **测试不变量**：
  - V4 白名单往返只在 `RenderPipelineSettings` 值拷贝上进行，不写磁盘资产、不调用 `AssetDatabase.SaveAssets()`；临时 ScriptableObject 用 `ScriptableObject.CreateInstance` 并在 `TearDown` 销毁。
  - V7 PlayMode 真实资产切档测试必须在 `TearDown` 恢复初始 `QualitySettings` 档位与显示参数，并在测试内校验恢复结果（恢复失败即测试失败）。
  - PlayMode 测试不得保存/修改场景与资产：对象内存创建、`TearDown` 销毁；prefab 测试用 `Instantiate` + `Destroy`。
  - EditMode 纯逻辑测试（V1/V2/V3/V5/V11）不依赖帧循环/真实时间，使用注入的 fake 时钟与 fake backend。
- **运行方式**：由集成者在门禁统一执行（EditMode/PlayMode 各一次 invocation；`-runTests -testPlatform ... -testResults validation/.../Tests.xml -logFile ...`），把实际命令与 total/passed/failed 写入证据；不接受“只编译不跑测试”。

### 8.3 产物清理与留存（cleanup & retention）

| 产物 | 留存/清理规则 |
|---|---|
| `Assets/Plugins/Glx.GraphicsDebugConsole/**`（脚本/asmdef/prefab/theme/coverage/tests） | **提交入库**；prefab/theme/coverage 由 Editor builder/generator/window 生成或维护，不手写 YAML |
| `PLAN/01-GraphicsDebugConsole/docs/**` | **提交入库**；实现与文档冲突时先修文档再提交 |
| `PLAN/01-GraphicsDebugConsole/validation/<ID>/**` | **提交入库**：摘要 MD/JSON、测试 XML、执行命令、实际值 vs 门槛、失败/降级记录。**不入库** 原始 Unity 日志/大截图/Player 构建产物（本地保留或在摘要记录哈希/路径/GUID）；含机器敏感信息的只留摘要 |
| 临时 spike harness（S4） | 结论与脚本摘要入 `validation/S4/`；临时脚本/场景对象在结论落盘后移除，不留在 Assets |
| Unity 工程临时目录（`Library/`、`Temp/`、`Logs/`、`obj/`、`UserSettings/`、`Builds/`） | 不入库；构建输出放被忽略目录；若 `.gitignore` 未覆盖仅新增必要忽略项（不提交构建产物/测试生成物） |
| 测试中创建的对象/资产/场景 | 测试内 `TearDown` 销毁并恢复；门禁后 `git status` 核对无额外资产修改 |
| 残留调试代码 | 不提交临时 Debug.Log 噪音（保留 `[GraphicsDebugConsole]` 前缀的必要日志）；不保留注释掉的废弃实现 |

### 8.4 善后工作（aftercare）

- 每个 Barrier 后：更新 HANDOFF 验收台账/风险、todolist 状态表/执行日志、DESIGN（若需修正）；提交信息列出验证结果。
- 降级善后：若 S4 失败导致 Pipeline 页只读，更新 DESIGN §6.2/§10、HANDOFF 风险与 Q2，并确认 UI 不暴露不可用按钮；若响应式某项不达标，记录已知差异并阻断 B3（不得静默放行）。
- 会话退出恢复：`DebugConsoleBootstrap.Shutdown`/`OnApplicationQuit` 调用 `RestoreBaseline` 并恢复 `QualitySettings` 初始档；Bootstrap 销毁时解绑事件、释放 `ProfilerRecorder`、清理静态状态（兼容 Domain Reload 关闭）。
- 外部依赖：不修改 `IngameDebugConsole`、`Fps.cs`、HDRP 包或 ProjectSettings；Feature Coverage 面板仅在用户显式 Apply 时管理所选 HDRP Asset 的 `HDRP:IncludeInBuild` 标签，按 §3.3 保留其它标签并限制回滚范围。
- 证据落点：`validation/<ID>/`（摘要/XML/命令）；不入库内容按 §8.3。

---

## 9. 风险与缓解

| 风险 | 影响 | 缓解 |
|---|---|---|
| 写回 `currentPlatformRenderPipelineSettings` 后重建未发生（OnValidate 门控/Unity 内部行为变化） | Pipeline 页 Apply 无效果 | S4 已在 Editor PlayMode 与 Windows Player 验证；后端以管线实例/资产实例变化为确认，第 2 个观察帧未确认时执行一次 self-assignment，15 帧仍未确认则进入未确认降级 |
| 打开未打包特性 → 缺变体/黑屏/关键字缺失 | 画面错误 | FeatureCoverage 默认拒绝；只允许关→开已在构建覆盖内声明的特性；Player 冒烟覆盖 |
| 管线重建卡顿/闪烁/历史清空 | 体验与误解 | 显式 Apply、合并为一次写回、Busy 遮罩 + settle 帧、拖滑条不触发重建、重建期间命令延迟合并 |
| UI 与 IngameDebugConsole 冲突（EventSystem/Canvas 排序/球遮挡控制台按钮） | 交互异常 | 复用现有 EventSystem；sortingOrder=30000 且可配置；球默认右缘偏下并留边距；两者同时存在于 PlayMode 冒烟 |
| 多子代理并行冲突 | 返工/合并冲突 | 契约先冻结（W0）；文件所有权矩阵；子代理不越界改文件；Barrier 统一做 Unity 编译/测试（单 Editor 锁） |
| IL2CPP 裁剪/反射失效 | 运行时字段缺失 | 白名单用强类型委托，不用反射；无 `System.Reflection` 访问 HDRP 结构 |
| 运行时修改共享资产污染后续流程 | 切档后行为漂移 | originals 快照 + Restore + 退出自动恢复；切档切换基准；文档明确“调试会话”语义 |
| `Screen.SetResolution` 平台异步/不支持 | 回显不一致 | 写后 settle 再回读真实值；Android 仅记录限制不承诺 |
| 大量字段导致 UI 卡顿/GC | 面板卡 | 池化 drawer、仅展开分组生成、4Hz 节流、编辑中跳过刷新、命令提交不每帧 |
| 极端宽高比/竖屏/折叠屏导致面板越界、控件挤压、文字裁切 | 面板不可用/点不到 | §5.7 断点求解器（横屏抽屉/竖屏底部抽屉/Compact）+ 全部 token 化 + 允许位置白名单省略 + R1–R9 验收与 V11/V12 自动化断言 |
| 高 DPI 手机上触控目标物理过小或 UI 相对过小 | 误触/不可点 | `MinTouch = clamp(48*dpiScale/scaleFactor, 44, 120)`；球/按钮/行至少取 MinTouch；R5 用 dp 断言 |
| 折叠/分屏/旋转时布局重排丢失草稿、Tab 或触发重复节点 | 状态丢失/内存增长 | 重排只写锚点与尺寸、不重建页面；草稿/选中态在 Model/Controller；R3 连续 5 次切换断言状态保持与节点数不增长 |
| 视口轮询造成每帧分配/布局重建 | 空闲开销超标 | `UiViewportWatcher` 仅值类型比较；变化才 Apply 一次（1 帧合并）；R8/V9 断言稳态 0 分配 |
| `QualitySettings.GetRenderPipelineAssetAt` 在 Player 中行为未实测（HDRP 自身仅 Editor 侧调用） | 档位→资产展示缺失/异常 | S1 首轮在 Editor+Player 实测；兜底：当前档读 `QualitySettings.renderPipeline`，全档映射用 Editor 生成表（§4.1）；空值显示 `Default (GraphicsSettings)` 不崩溃 |
| 测试/调试误写磁盘资产或未恢复质量档 | 后续场景/构建基线漂移 | 测试只操作值拷贝；PlayMode 测试 TearDown 恢复并断言；S4 harness 不保存资产；V13 清理核对 |
| 临时构建/日志/截图被误提交 | 仓库膨胀/信息泄漏 | §8.3 留存表；验证目录只提交摘要/XML；B3/V13 检查 `git status` |

---

## 10. 冻结决策

**已冻结（W0）**

- D1：三层程序集（Core/UI/Runtime）+ Editor/Tests 独立；依赖方向如 §3.1。
- D2：单点排空调度在 `LateUpdate`；管线写回/切档必须经 `DebugSchedulerCore` 状态机；重建期间命令延迟合并。
- D3：RP 细节编辑用白名单描述符 + 强类型委托；草稿/Apply/Reset/Restore；默认 `RebuildRequired=true`。
- D4：特性开启受 `DebugFeatureCoverage` 默认拒绝保护；Editor 生成器口径对齐 HDRP 构建资产集。
- D5：日志导出优先复用 `DebugLogManager.GetAllLogs`，无实例时回退自有 ring buffer；不 fork 插件。
- D6：Prefab 预烘焙 UGUI，运行时不代码构建 UI；Bootstrap 负责单例、EventSystem、DontDestroyOnLoad、退出恢复。
- D7：v1 主验证平台 Windows Standalone + Editor PlayMode；Android 只保证安全区与不报错。
- D8：响应式契约冻结——CanvasScaler 固定 ref 1920×1080/match 0.5 不改 match；`aspect>=1.2 → LandscapeDrawer`、否则 `PortraitSheet`（底部抽屉、0.72H、55%~86% 夹紧）；`PanelW<480 || safeH<520 || safeW<640 → Compact`；最小触点 `clamp(48*dpiScale/scaleFactor,44,120)`；折叠/分屏统一按视口+安全区变化事件（1 帧合并）重排且只写锚点尺寸、保留 Tab/草稿/展开态；验收标准 R1–R9（§5.7.5）与 V11/V12 不得降低门槛。

**Q1–Q4 已由 owner 确认，按以下决策实施：**

- Q1（已确认）：v1 可编辑组为 LightLoop/Shadows/PostProcess/Decals/Features；DynamicRes/Rendering/Scalable 只读，后续再评估。
- Q2（已确认）：新增 Feature Coverage Editor 面板，供用户显式选择 HDRP Asset 并管理其 `HDRP:IncludeInBuild` 标签；默认不额外选择资产，沿用项目各资产当前 `allowShaderVariantStripping`，不自动关闭裁剪。生成的 `DebugFeatureCoverage` 仍以 HDRP 实际纳入构建的资产并集为准，不能声明资产本身未启用的 Feature。
- Q3（已确认）：销毁/退出时自动恢复初始 Quality 档与当前资产 RP 原始设置，以及被控制台改写的帧率/VSync；不强制回滚分辨率。
- Q4（已确认）：Android/IL2CPP 真机验收不纳入 v1；保留平台无关实现及安全区适配，不报错作为兼容目标。
- P2（待 owner 决策）：字体/包体精简（当前 CJK OTF + 动态 SDF 约 24MB）与 Android/IL2CPP 真机/安全区验收不在 v1 实现范围内；在 owner 明确纳入前保持现有 v1 范围与 Q4 决策。

---

## 11. 参考

- 第三方资源与 API 源码证据：[research.md](research.md)
- 任务拆分、并行波次与 Barrier：[todolist.md](todolist.md)
- 当前状态与继续方式：[HANDOFF.md](HANDOFF.md)

---

## 12. W5 增量：Volume 页（体积）

- **位置**：页签顺序 `画质 / 显示 / 管线 / 体积 / 工具`（Volume 索引 3，Tools 索引 4）；`DebugPanelView.pages` 与 `TabBarView` 扩为 5。
- **扫描**：`VolumeBackend.BuildSnapshot` 使用 `FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None)` 收集已加载场景全部 Volume（含禁用组件与非激活 GameObject），按层级路径 + InstanceID 稳定排序；仅当 Volume 页签可见时扫描（`CommandKind.SetVolumeScanning`，Immediate），面板收起/其它页签返回 `VolumeSnapshot.Empty`。
- **命令**：`EditVolumeField`（Immediate，Key = 字段 Id：`vol:{id}:prop:{name}` / `vol:{id}:comp:{type}:active` / `vol:{id}:comp:{type}:param:{path}`）、`RestoreVolumeEdits`（Immediate）；`SetVolumeScanning`（Immediate）。均不进入 `Pipeline` 重建状态机。
- **可编辑范围**：Volume 属性 `Enabled / Global / Weight[0,1] / Priority[-10000,10000] / BlendDistance[0,10000]`；Feature `Active`；参数支持 Bool / Int / Float / Enum / Color / Vector2 / Vector3 / Vector4（`Clamped*`/`Min*`/`Max*` 使用其 `min/max` 校验，HDRP 自定义枚举参数按 `Enum.GetValues` 索引映射）。Color 与 Vector 使用可序列化的 `RpVectorValue` 传输，UI 以逗号分隔的 RGBA 或 XYZW 分量编辑；Texture / Object 及 `[Obsolete]` 字段（`m_Obsolete*`）不参与编辑，仍只读展示。参数编辑自动置 `overrideState=true`，行首以 `●/○` 指示 override 状态（`RpFieldViewState.OverrideState/ShowOverrideState`）。
- **Profile 隔离与恢复**：读取不实例化克隆；首次编辑某 Volume 时记录属性基线及原内部 Profile 引用，并以 `Object.Instantiate(VolumeComponent)` 深拷贝当前生效 Profile 赋给 `volume.profile`，`sharedProfile` 资产保持不变；`RestoreVolumeEdits` 或控制台 `Shutdown` 恢复属性、还原原内部 Profile 引用并销毁运行时副本。快照 `IsDirty/Modified` 对比基线（属性）/共享或原内部 Profile（Feature 与参数含 overrideState）。
- **UI**：`VolumePageView`（摘要卡 + 提示 + `VolumeTreeView` + 底部“恢复原始”）与 `VolumeTreeView`（Volume → Feature → 参数三层折叠，复用 Inspector 行模板与 Compact/MinTouch 指标）；`RpFieldDescriptor` 增加 `EditCommand/EditPhase/CommandKeyPrefix`（默认 `EditRpField/Pipeline/rp:`）使既有行视图可直接用于 Volume 参数。

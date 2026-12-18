# 01 · 研究：需要引用的第三方资源与 API 证据

**状态：W0 完成（2026-12-19）。** 本文只记录“采用/参考/不引入”的资源结论与可复查的证据（本仓库路径+行号、上游链接）。与 [DESIGN.md](DESIGN.md) 配合阅读。

| 资源 | 类别 | 结论 |
|---|---|---|
| Unity uGUI 1.0.0（含 EventSystem / StandaloneInputModule） | 官方 UI 框架 | **采用**（全部 UI 使用 UGUI） |
| TextMeshPro 3.0.7 | 官方文本方案 | **采用**（文本渲染/字体资产） |
| yasirkula/UnityRuntimeInspector | 开源参考架构（MIT） | **参考架构，不引入包**（借鉴字段树/drawer/池化/节流设计） |
| 现有 UnityIngameDebugConsole v1.9.1 | 已导入插件（MIT） | **复用其日志数据与命令能力，不 fork** |
| HDRP 14.0.12 Runtime 源码（包内） | 管线运行时 API | **只通过公开 API/结构体访问，白名单强类型委托** |
| 其它 UI 资产包（DOTween/NiceGUI 等） | 第三方 | **不引入**（自写简单缓动与布局，零新增依赖） |

---

## 1. UI 框架与组件

### 1.1 Unity uGUI 1.0.0（com.unity.ugui）

- 位置/程序集：`Packages/manifest.json` 中 `"com.unity.ugui": "1.0.0"`；运行时程序集名 `UnityEngine.UI`（`Library/PackageCache/com.unity.ugui@1.0.0/Runtime/UnityEngine.UI.asmdef`）。项目已启用 `com.unity.modules.ui` / `uielements`（`Packages/manifest.json`）。
- 采用点：
  - 根：`Canvas`（`RenderMode.ScreenSpaceOverlay`，高 `sortingOrder`）、`CanvasScaler`（`ScaleWithScreenSize` 1920×1080，`matchWidthOrHeight=0.5`）、`GraphicRaycaster`、`RectTransform`。
  - 布局：`VerticalLayoutGroup`/`HorizontalLayoutGroup`/`ContentSizeFitter`/`ScrollRect`（仅展开内容时启用，避免无效重建）。
  - 输入：`EventSystem` + `StandaloneInputModule`。项目 `activeInputHandler: 0`（`ProjectSettings/ProjectSettings.asset:860`），使用旧 Input Manager，不需要 `InputSystemUIInputModule`；manifest 中也没有 `com.unity.inputsystem`。
  - 拖拽：`IBeginDragHandler`/`IDragHandler`/`IEndDragHandler`/`IPointerClickHandler`/`IPointerDownHandler`，鼠标与触摸通用（`PointerEventData.position`）；坐标换算 `RectTransformUtility.ScreenPointToLocalPointInRectangle`（Overlay 下相机参数为 null）。
  - 安全区：`Screen.safeArea`（Android 刘海/打孔；桌面全屏为整屏）。响应式适配（横竖屏、折叠/分屏、DPI 最小触点、字号缩放）的规则与验收见 DESIGN §5.7：CanvasScaler 固定 ref 1920×1080 / match=0.5，由纯求解器按视口与安全区重排；不依赖厂商铰链 API（Unity 2022.3 内置无统一折叠屏姿态/铰链接口），把折叠/分屏统一视为视口尺寸+安全区变化事件。
  - CanvasScaler 文档：https://docs.unity3d.com/2022.3/Documentation/ScriptReference/UI.CanvasScaler.html ；`Screen.cutouts`（多挖孔矩形，v1 只使用其在 safeArea 上的包围矩形，P2 可细分）：https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Screen-cutouts.html ；`Screen.dpi`：https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Screen-dpi.html
- 注意点：
  - 场景中可能已有 EventSystem（IngameDebugConsole 的 prefab 也会创建/需要 EventSystem），Bootstrap 必须检测 `EventSystem.current == null` 再自建，避免重复。
  - 关闭面板时用 `CanvasGroup` 一次性置 `alpha/interactable/blocksRaycasts`，不要持续修改 `SetActive`（会带来 GC/布局抖动）；但页面 `SetActive(false)` 是合适的（仅在切换页签时发生）。
  - UGUI 布局重建是主要 GC 来源：只读文本 4Hz 更新、输入框不逐帧刷新、drawer 池化。
- 官方文档：
  - https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Canvas.html
  - https://docs.unity3d.com/2022.3/Documentation/ScriptReference/EventSystems.IDragHandler.html
  - https://docs.unity3d.com/2022.3/Documentation/ScriptReference/RectTransformUtility.ScreenPointToLocalPointInRectangle.html
  - https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Screen-safeArea.html
  - https://docs.unity3d.com/Packages/com.unity.ugui@1.0/manual/index.html

### 1.2 TextMeshPro 3.0.7（com.unity.textmeshpro）

- 位置：`Packages/manifest.json` 中 `"com.unity.textmeshpro": "3.0.7"`；程序集 `Unity.TextMeshPro`；项目已有 `Assets/TextMesh Pro/`（字体/资源目录）。
- 采用点：所有面板文本用 `TextMeshProUGUI`（清晰缩放、富文本、自动换行、`TMP_FontAsset` 放入 `DebugUiTheme` 资源方便替换）；数值/路径等长文本使用等宽或开启 `enableWordWrapping=false` + 溢出省略。
- 注意点：首次使用 TMP 需要导入 `TMP Essential Resources`（项目已有 `Assets/TextMesh Pro/Resources`，无需再导入）；字体图集在构建时由 TMP 打包设置处理。
- 链接：https://docs.unity3d.com/Packages/com.unity.textmeshpro@3.0/manual/index.html

### 1.3 为什么不再引入新的 UI/补间库

- 悬浮球吸附/面板滑入只需 2~3 个缓动函数（EaseOutCubic 等），自写约 20 行即可；避免引入 DOTween 等第三方依赖与 license/体积负担。
- 需求里“更精细的调试 RP 设置”需要的是“描述符→控件”字段树，而不是通用 Inspector；RuntimeInspector 直接引入（MIT）会带来大量与本项目无关的反射/Hierarchy/拖拽选择代码，且其反射式编辑不适合 HDRP 的 `RenderPipelineSettings` 值类型+IL2CPP 约束。因此只借鉴其架构模式（见 §2）。

---

## 2. 参考架构：yasirkula/UnityRuntimeInspector（MIT）

- 上游：https://github.com/yasirkula/UnityRuntimeInspector （README 抓取日期 2026-12-18，master `2d461b97…`）。
- 许可：README 明确 **MIT License**（Asset Store 版为 Unity EULA；外部颜色轮组件 BSD 3-Clause）。我们**不拷贝代码**，只参考设计模式；若后续复制任何片段需保留 MIT 版权声明。

### 2.1 已核实的架构要点（来自 README）

| 概念 | 作用 | 对本案的意义 |
|---|---|---|
| `RuntimeInspector` / `RuntimeHierarchy` prefab | 非单例，可多实例放入 Canvas；`Inspect(object)`、`OnInspectedObjectChanging`、`ComponentFilter`、`RefreshInterval`、`PoolCapacity` | 我们的面板同样是“prefab + 可配置 + 池化 + 可配刷新间隔”，但只有一个根 prefab |
| `Inspectable` | 把 GameObject/Component/ScriptableObject 包装成可检查对象 | 我们用 `ViewState`/`TunerNode` 描述符替代通用包装 |
| `InspectorField` 基类 + 类型子类（`BoolField`、`NumberField`、`ObjectReferenceField` 等） | 每个变量一个 drawer prefab；`SupportsType`/`CanBindTo`/`OnBound`/`Refresh`/`BindTo(getter, setter)` | 直接借鉴：drawer 协议 + `BindTo(getter, setter)`，控制层与 UI 解耦 |
| `ExpandableInspectorField` | 可折叠容器（对象/数组）；`IsExpanded`、`Length`、`GenerateElements/ClearElements`、`elements` 列表 | 直接借鉴：分组 foldout + 子节点生成/回收；按 `Length` 判断是否重建子项 |
| `ObjectReferenceField` / `ObjectSelector` / `ColorPicker` | 引用选择、搜索、拾色 | 本案不需要（无对象引用编辑） |
| `RuntimeInspectorSettings` + `UISkin` | 预置 `Standard Drawers`/`Reference Drawers` 列表、隐藏/暴露变量、皮肤（Light/Dark，可创建） | 借鉴：`DebugUiTheme` 用 ScriptableObject 集中管理配色/drawer prefab |
| `RuntimeInspectorCustomEditor` / `IRuntimeInspectorCustomEditor` | 不建 prefab 摘要自定义编辑（`GenerateElements(ObjectField parent)` + `CreateDrawerForVariable/CreateDrawer`） | 借鉴：类型专用的自定义描述器/特殊 drawer 入口 |
| `BoundInputField` / `PointerEventListener` | 输入校验与提交事件、指针事件封装 | 借鉴：输入类 drawer 统一“编辑中不刷新、提交时回调”语义 |
| 性能说明 | 默认 4 次/秒刷新；值类型反射会装箱产生 GC；用池化避免 Instantiate/Destroy；可用 RefreshInterval 降低开销 | 直接作为我们“4Hz 刷新 + 池化 + 避免热路径反射/装箱”的依据 |
| 其它 | Pseudo-scenes、拖拽引用、多选 Hierarchy、`RuntimeInspectorButton` 扩展方法 | 不采用 |

### 2.2 借鉴与不借鉴（结论）

- **借鉴**：prefab 化 drawer + 基类协议（Bind/Refresh/Unbind）；`ExpandableInspectorField` 的展开/子项生成；Skin/Theme 资源化；池化；4Hz 刷新；输入提交语义。
- **不借鉴**：基于 `MemberInfo` 的通用反射遍历（HDRP `RenderPipelineSettings` 字段多、部分为嵌套 struct/class，反射编辑易受 IL2CPP 裁剪与版本改名影响，且没有合法性校验）；Hierarchy/拖拽/拾色；把 RuntimeInspector 作为依赖引入。
- **许可**：MIT；不引入包、不复制代码，无合规负担。

---

## 3. 现有第三方插件：UnityIngameDebugConsole v1.9.1（已导入）

- 位置：`Assets/ThirdParty/UnityIngameDebugConsole/`；包元数据 `package.json`：`com.yasirkula.ingamedebugconsole` 1.9.1；许可证 `LICENSE.txt`：**MIT**（Copyright (c) 2016 Süleyman Yasir KULA）。
- 程序集：`IngameDebugConsole.Runtime`（`Plugins/IngameDebugConsole/IngameDebugConsole.Runtime.asmdef`），`autoReferenced=true`。
- 已验证 API 与行为：

| 能力 | 签名/行为 | 位置 |
|---|---|---|
| 单例 | `DebugLogManager.Instance` | `Scripts/DebugLogManager.cs:46-49` |
| 生命周期 | `Awake` 内 `DontDestroyOnLoad(gameObject)` | `Scripts/DebugLogManager.cs:426-435` |
| 取全部日志 | `string GetAllLogs()` / `GetAllLogs(int maxLogCount, float maxElapsedTime)` / `GetAllLogs(out buffer, out timestamps)` | `Scripts/DebugLogManager.cs:1478,1485,1533` |
| 保存日志 | `SaveLogsToFile()` / `SaveLogsToFile(string filePath)`（写 `GetAllLogs()`） | `Scripts/DebugLogManager.cs:1542,1547` |
| 系统信息 | `DebugLogConsole.LogSystemInfo()` | `Scripts/DebugLogConsole.cs:296` |
| 控制台命令注册 | `DebugLogConsole.AddCommand(...)`、`[ConsoleMethod]`、`DebugLogConsole.OnCommandExecuted` | `Scripts/DebugLogConsole.cs:407+` |
| 窗口显隐/事件 | `ShowLogWindow()/HideLogWindow()`（:878/:902）、`OnLogWindowShown/OnLogWindowHidden`（:418） | `Scripts/DebugLogManager.cs` |
| 日志接收 | `ReceivedLog(string, string, LogType)`；线程安全队列由插件内部处理 | `Scripts/DebugLogManager.cs:925` |

- **集成决策（不 fork、不改插件源码）**：
  - `LogExportService`：若 `DebugLogManager.Instance != null`，用 `GetAllLogs(maxLogCount: 2000, ...)` 读取文本，由我们拼接头部元数据后写文件；否则订阅 `Application.logMessageReceivedThreaded` 写入自有 `LogRingBuffer`（上限 2000，线程安全队列主线程排空）并导出同格式。
  - 不调用 `SaveLogsToFile()` 直接落盘（无法加头部/固定目录/命名），但保持与插件格式相容（纯文本）。
  - 工具页 `Export Logs` 只导出不弹控制台窗口；`Exit Game` 独立于插件；如后续需要脚本化命令，再通过 `DebugLogConsole.AddCommand` 挂接（不在 v1 范围）。
  - 共存约定：本系统根 prefab 的 Canvas `sortingOrder=30000`，控制台的 Canvas 在其下；悬浮球默认贴右缘并避开控制台底部弹窗区域；EventSystem 共用。
- 上游：https://github.com/yasirkula/UnityIngameDebugConsole

---

## 4. Unity / HDRP 运行时 API 证据（本仓库源码行号）

### 4.1 质量档与管线资产

| API / 事实 | 说明 | 证据 |
|---|---|---|
| `QualitySettings.names` / `GetQualityLevel()` / `SetQualityLevel(int, bool applyExpensiveChanges)` | 运行时枚举档位、读当前档、切档；第二参数传 `true` 应用昂贵变更（含管线资产切换） | Unity 公开 API（2022.3）：https://docs.unity3d.com/2022.3/Documentation/ScriptReference/QualitySettings.html |
| `QualitySettings.GetRenderPipelineAssetAt(int index)` | 读取指定档位绑定的 `RenderPipelineAsset`（HDRP 自身用它遍历质量档资产） | `Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.cs:677` |
| `QualitySettings.renderPipeline` | 当前档位覆盖资产；赋值会触发运行时管线切换（不落盘） | Unity API 文档（QualitySettings.renderPipeline） |
| `GraphicsSettings.defaultRenderPipeline` / `GraphicsSettings.currentRenderPipeline` | 默认资产与当前生效资产（只读的生效值） | Unity API：https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Rendering.GraphicsSettings.html |
| 项目 Quality 映射 | 6 档：Very Low/Low→HDRP Performant（guid `fc7e74ce…`）、Medium/High→HDRP Balanced（`32929b93…`）、Very High/Ultra→HDRP High Fidelity（`420ac178…`）；`m_CurrentQuality: 1` | `ProjectSettings/QualitySettings.asset:7,10,47,59,96,108,145,157,194,206,243,255,292` |
| 项目默认管线 | `m_CustomRenderPipeline` → `HDRenderPipelineAsset.asset`（`2c66963e…`） | `ProjectSettings/GraphicsSettings.asset:39` |

### 4.2 运行时读写 HDRP RP asset

| API / 事实 | 说明 | 证据 |
|---|---|---|
| `HDRenderPipelineAsset.currentPlatformRenderPipelineSettings` | 公有属性 get/set，类型 `RenderPipelineSettings`（struct）；XML 注释：“setting this property has a significant cost as it will cause the whole pipeline to be rebuilt from scratch” | `Runtime/RenderPipeline/HDRenderPipelineAsset.cs:100-104` |
| 底层字段 | `RenderPipelineSettings m_RenderPipelineSettings`；注释说明只读 getter 强制拷贝以保证运行期不可变 | `Runtime/RenderPipeline/HDRenderPipelineAsset.cs:91-98` |
| `OnValidate` 门控 | `OnValidate()` 仅在 `GraphicsSettings.currentRenderPipeline == this` 时调 `base.OnValidate()` | `Runtime/RenderPipeline/HDRenderPipelineAsset.cs:58-67` |
| 结构体字段（公开） | `supportSSR/supportSSAO/supportSSGI/supportSubsurfaceScattering/supportVolumetrics/supportRayTracing/...` 及 `lightLoopSettings/hdShadowInitParams/decalSettings/postProcessSettings/dynamicResolutionSettings/lightSettings/maximumLODLevel/lodBias` | `Runtime/RenderPipeline/Settings/RenderPipelineSettings.cs:24,203-420` |
| 光照循环字段 | `GlobalLightLoopSettings`：`maxDirectionalLightsOnScreen` 等在 :271-291，`maxLocalVolumetricFogOnScreen` 等在其后 | `Runtime/Lighting/LightLoop/GlobalLightLoopSettings.cs:172,217-291` |
| 阴影初始化参数 | `HDShadowInitParameters`（`maxShadowRequests`:237、`shadowFilteringQuality`:243、`punctualLightShadowAtlas`:249 等） | `Runtime/Lighting/Shadow/HDShadowManager.cs:184-260` |
| 后处理设置 | `GlobalPostProcessSettings`（`lutSize`、`lutFormat`、`bufferFormat`） | `Runtime/PostProcessing/GlobalPostProcessSettings.cs:52` |
| 贴花设置 | `GlobalDecalSettings`（`drawDistance`、`atlasWidth/Height`、`perChannelMask`） | `Runtime/Material/Decal/GlobalDecalSettings.cs:9-25` |
| 动态分辨率设置 | `GlobalDynamicResolutionSettings`（`enabled`、`minPercentage/maxPercentage`、`upsampleFilter` 等） | `Packages/com.unity.render-pipelines.core@14.0.12/Runtime/Common/GlobalDynamicResolutionSettings.cs:55-140` |
| Scalable 设置 | `ScalableSetting<T>`（`values[]` 索引器、`TryGet`）与 `IntScalableSetting/FloatScalableSetting/BoolScalableSetting`、`ScalableSettingValue<T>`（`useOverride`） | `Runtime/RenderPipeline/Settings/ScalableSetting.cs:16-140`；`ScalableSettingValue.cs:13-75` |

### 4.3 构建期变体裁剪（决定运行时能开什么）

| 事实 | 证据 |
|---|---|
| 构建期收集“实际运行时会用到的 HDRP 资产”：启用的 quality 档资产 + 默认资产（当某档未覆盖）+ 场景依赖 + 带 `HDRPAssetBuildLabel` 标签的资产 | `Editor/BuildProcessors/HDRPPreprocessShaders.cs:267-400`（`ShaderBuildPreprocessor`:267、`GetAllValidHDRPAssets`:327、`TryGetRenderPipelineAssets`:345、`HDRPAssetBuildLabel`:375） |
| 变体裁剪器：只要资产列表中存在任一资产 `allowShaderVariantStripping=true` 则生效；`CanRemoveVariant` 遍历所有资产，任一资产需要该变体就保留（并集语义） | `Editor/BuildProcessors/ShaderStrippers/HDRPShaderVariantStripper.cs:10-60`（`active`:17、`CanRemoveVariant`:41） |
| 预处理器按 `hdrpAsset.currentPlatformRenderPipelineSettings` 逐项剥离（如 `supportSSR`/`supportSSGI`/`supportRayTracing`/`supportedLitShaderMode` 等） | `Editor/BuildProcessors/HDRPPreprocessShaders.cs:21-260` |
| 项目四个 HDRP 资产全部 `allowShaderVariantStripping: 1` | 各 `.asset` 第 289 行 |

**结论**：运行时能安全开启的特性集合 ≈ 参与构建的 HDRP 资产并集（且需要实际构建验证）。HDRP 14.0.12 通过 `HDRP:IncludeInBuild` 标签把额外 HDRP Asset 纳入该并集；Feature Coverage Editor 面板可以管理用户显式选择资产的该标签，而不能凭空声明资产未启用的 Feature。面板不更改 `allowShaderVariantStripping`，HDRP 仍按资产列表及其现有设置裁剪；设计上用 `DebugFeatureCoverage`（Editor 按实际构建口径生成）+ 默认拒绝策略实现，详见 DESIGN §6.5。

### 4.4 显示/性能/系统 API

| API | 用途与注意事项 | 证据/文档 |
|---|---|---|
| `Application.targetFrameRate` | 目标帧率；与 `QualitySettings.vSyncCount > 0` 存在覆盖关系（提示用户） | Unity API；现有 `Assets/Scripts/Fps.cs:73` 直接写死 1024（说明不可复用该脚本） |
| `QualitySettings.vSyncCount` | 0/1/2；Android 上常被忽略 | Unity API |
| `Screen.SetResolution(int,int,FullScreenMode)`、`Screen.fullScreenMode`、`Screen.width/height`、`Screen.currentResolution` | 分辨率/全屏切换；`SetResolution` 异步生效，需 settle 后回读 | https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Screen.html |
| `Screen.resolutions` + `Resolution.refreshRateRatio` | 枚举可用分辨率；2022.2+ 使用 `refreshRateRatio`（`refreshRate` 已标记过时） | https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Resolution-refreshRateRatio.html |
| `Display.main.systemWidth/Height` | 原生显示尺寸（“原生分辨率”快捷项） | Unity API |
| `Screen.safeArea` | 刘海/打孔安全区（归一化锚点换算与布局求解输入） | https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Screen-safeArea.html |
| `Screen.dpi` / `Screen.width/height` / `Screen.orientation` | 触控最小尺寸（dp→UI 单位）；视口变化检测用实际宽高/安全区比较，不依赖 `orientation` 事件（折叠屏/分屏可能不触发） | https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Screen.html |
| `Screen.cutouts` | 多挖孔矩形集合；v1 仅用 `safeArea` 包围矩形，不细分 | https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Screen-cutouts.html |
| `ProfilerRecorder` | 采集 Main Thread / Draw Calls / Batches / Tris / SetPass / Memory 等；`StartNew`/`LastValue`/`Dispose`，需检查 `Valid`；仅在计量期间开启 | 现有用法参考 `Assets/Scripts/Fps.cs:78-88`；https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Profiling.ProfilerRecorder.html |
| `SystemInfo` | `graphicsDeviceName/Vendor/Version/Type`、`graphicsMemorySize`、`processorType/Count`、`systemMemorySize`、`maxTextureSize`、`supportsComputeShaders`、`supportsRayTracing` 等 | 现有用法参考 `Assets/Scripts/Fps.cs:64-71`；https://docs.unity3d.com/2022.3/Documentation/ScriptReference/SystemInfo.html |
| `Application.persistentDataPath` / `Application.version` / `Application.unityVersion` / `Application.platform` / `Application.productName` | 日志导出目录与系统信息 | Unity API |
| `GUIUtility.systemCopyBuffer` | 复制系统信息（Runtime 可用） | Unity API |
| `Application.logMessageReceivedThreaded` | 无控制台插件时的日志回退采集（线程安全队列，主线程消费） | Unity API |

### 4.5 HDRP 相机/Volume 轻量调参（P2 备选，不属 v1 主体）

| API | 说明 | 证据 |
|---|---|---|
| `HDAdditionalCameraData.antialiasing/dithering/TAAQuality/allowDynamicResolution/customRenderingSettings/renderingPathCustomFrameSettingsOverrideMask/renderingPathCustomFrameSettings` | 运行时逐相机覆盖（实时生效，不重建整条管线） | `Runtime/RenderPipeline/Camera/HDAdditionalCameraData.cs:297,301,310,355,359,441-447` |
| `DynamicResolutionHandler.SetDynamicResScaler(PerformDynamicRes, ...)` | 运行时自定义分辨率缩放策略（配合相机 `allowDynamicResolution`） | `Packages/com.unity.render-pipelines.core@14.0.12/Runtime/Common/DynamicResolutionHandler.cs:333` |
| Volume 覆盖（`Volume`/`VolumeProfile` + HDRP 组件如 `HDShadowSettings`/`AmbientOcclusion`/`ScreenSpaceReflection`） | 实时参数，不写 RP asset；v1 不集成，作为 Q1 后续扩展 | HDRP Runtime `PostProcessing`/`Lighting` 组件（未在本轮逐行引用） |

---

## 5. 项目环境事实汇总（复核用）

| 项 | 值 | 证据 |
|---|---|---|
| Unity | 2022.3.62f1（revision `4af31df58517`） | `ProjectSettings/ProjectVersion.txt` |
| HDRP / Core 包 | 14.0.12 | `Packages/manifest.json` |
| uGUI / TMP / Test Framework | 1.0.0 / 3.0.7 / 1.1.33 | `Packages/manifest.json`、`Packages/packages-lock.json`（test-framework :44/:146、textmeshpro :167、ugui :188） |
| 输入处理 | 旧 Input Manager（`activeInputHandler: 0`） | `ProjectSettings/ProjectSettings.asset:860` |
| 色彩空间 | Linear（`m_ActiveColorSpace: 1`） | `ProjectSettings/ProjectSettings.asset:50` |
| 现有脚本 | `Assets/Scripts/Fps.cs`（命名空间 `DarkGod.Main`，OnGUI/Text 双路径 FPS 监控，`Awake` 设 `targetFrameRate=1024`） | `Assets/Scripts/Fps.cs:7,73` |
| 现有插件 | UnityIngameDebugConsole v1.9.1，程序集 `IngameDebugConsole.Runtime`（已在本工程编译产出 `Library/ScriptAssemblies/IngameDebugConsole.Runtime.dll`，可直接引用），MIT | `Assets/ThirdParty/UnityIngameDebugConsole/package.json`、`LICENSE.txt` |
| 场景/资产 | Sponza_2；HDRP 资产 `Assets/Art/ClassicSponza/Settings/HDRP/`（4 个） | 仓库目录 |

---

## 6. 资产特性覆盖分析（当前项目）

| 字段 | HDRP Performant | HDRP Balanced | HDRP High Fidelity | HDRenderPipelineAsset（默认） | 行号（各资产） |
|---|---|---|---|---|---|
| `supportSSR` | 0 | 0 | 0 | 1 | :17 |
| `supportSSGI` | 0 | 0 | 1 | 1 | :20 |
| `supportVolumetrics` | 0 | 1 | 1 | 1 | :26 |
| `supportDecals` | 1 | 1 | 1 | 0 | :48（默认 :45） |
| `supportRayTracing` | 0 | 0 | 0 | 1 | :62（默认 :60） |
| `msaaSampleCount` | 1 | 1 | 1 | 4 | :52（默认 :49） |
| `colorBufferFormat` | 74 | 74 | 48 | 74 | :36（默认 :33） |
| `supportShadowMask` | 0 | 0 | 0 | 1 | `:16`（四份资产均为该行） |
| `allowShaderVariantStripping` | 1 | 1 | 1 | 1 | :289 |

文件：`Assets/Art/ClassicSponza/Settings/HDRP/{HDRP Performant,HDRP Balanced,HDRP High Fidelity,HDRenderPipelineAsset}.asset`。

**对设计的约束**：Quality 档绑定的三个资产 SSR/RT 均为 0；若用当前项目直接构建，运行时不应该允许把 SSR/RT 从 0→1（除非默认资产被纳入构建资产并集且经 Player 验证）。`DebugFeatureCoverage` 生成器必须按 HDRP 构建资产集口径计算并集，而不是只看 Quality 绑定资产；运行时默认拒绝未声明项。

---

## 7. 许可与合规汇总

| 资源 | 许可 | 使用方式 | 义务 |
|---|---|---|---|
| Unity uGUI / TextMeshPro / HDRP / Core | Unity Companion License / 包内许可 | 作为项目依赖使用 | 遵循包许可 |
| yasirkula/UnityRuntimeInspector | MIT | 仅参考架构模式，不拷贝代码、不引入包 | 若拷贝代码需保留版权与许可声明 |
| yasirkula/UnityIngameDebugConsole | MIT（本地 `LICENSE.txt`） | 作为已导入插件直接引用其公开 API，不修改源码 | 保留 `LICENSE.txt` 与声明 |
| 自写 UI 图形/图标 | 项目自有 | 9-slice 纯色精灵/矢量绘制或内置资源 | 无第三方素材 |

---

## 8. 参考链接

- UnityRuntimeInspector: https://github.com/yasirkula/UnityRuntimeInspector
- UnityIngameDebugConsole: https://github.com/yasirkula/UnityIngameDebugConsole
- uGUI 文档: https://docs.unity3d.com/Packages/com.unity.ugui@1.0/manual/index.html
- TextMeshPro 文档: https://docs.unity3d.com/Packages/com.unity.textmeshpro@3.0/manual/index.html
- QualitySettings: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/QualitySettings.html
- QualitySettings.GetRenderPipelineAssetAt: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/QualitySettings.GetRenderPipelineAssetAt.html
- QualitySettings.renderPipeline: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/QualitySettings-renderPipeline.html
- GraphicsSettings: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Rendering.GraphicsSettings.html
- Screen: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Screen.html
- CanvasScaler: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/UI.CanvasScaler.html
- Screen.safeArea: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Screen-safeArea.html
- Screen.cutouts: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Screen-cutouts.html
- Resolution.refreshRateRatio: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Resolution-refreshRateRatio.html
- ProfilerRecorder: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Profiling.ProfilerRecorder.html
- SystemInfo: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/SystemInfo.html
- Application.targetFrameRate: https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Application-targetFrameRate.html
- HDRP 14 手册（HDRP Asset）: https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@14.0/manual/HDRP-Asset.html
- 包内源码路径：`Packages/com.unity.render-pipelines.high-definition@14.0.12/`、`Packages/com.unity.render-pipelines.core@14.0.12/`

# 06 · DLSS-RR Debug 调试面板移除 — 设计契约

- 文档状态：设计稿（只定义移除范围、保留边界与验证契约，不改代码；待 Owner 签收后实施）
- 总原则：**只移除 `GLX DLSS-RR Debug` 调试窗口面板及其专属胶水**；pipeline-asset 驱动的 Editor RR 宿主、自动启停、本地验收驱动与全部运行时行为保持不变。
- 代码基线：仓库 `E:\GitHub\Glx.Custom_HDRP`，分支 `main`，HEAD `01dd766`（`refactor(debug-console): drop stale camera DLSS quality override live handling`）。工作区当前有 4 个未提交资产改动（`Sponza_2.unity`、`Scene Settings Profile - Day.asset`、`HDRP High Fidelity.asset`、`QualitySettings.asset`），属 Owner 编辑器会话状态，本任务**不读取为基线、不擅自改写、不提交**。
- 上游冻结契约：`PLAN/02-DLSS_RR-Integration/docs/DESIGN.md`（**02 DESIGN**）、`PLAN/03-DLSS_SR-Integration/docs/DESIGN.md`（**03 DESIGN**）只读，本任务不改任何文件；`PLAN/04-DLSS_Plugin_Clean`、`PLAN/05-DLSS_Resolution_Panel` 不在本任务改写范围。
- 触发输入：Owner 截图中的 Editor 窗口 `GLX DLSS-RR Debug`（菜单 `Tools/DLSS-RR/Ray Reconstruction/Debug Window`，当前 Offscreen Preview 1920×1080），要求移除该 DLSS-RR debug 面板。

---

## 0. 治理、范围与契约索引

### 0.1 文档纪律（RW-GOV-01）

1. 本文所有 `RW-*` 契约只在此定义一次；后续 HANDOFF、任务书、提交说明只按 ID 引用。
2. 语义与结构分离：本任务只做 UI 移除与遗留偏好治理，**不改变** RR Editor 宿主的生命周期、自动启停条件、退役栅栏、Present 观察桥、资源租约、GameView resize 世代更替与回传报告语义。
3. 上游只读：`PLAN/02/**`、`PLAN/03/**` 与全部历史验证证据（含引用过该窗口的 `NewHostP1-Acceptance.md`）原样保留，不改写、不翻案。
4. 本项目非生产项目：不保留旧窗口入口兼容、快捷键或窗口布局恢复；但**必须处理遗留 EditorPrefs**，避免无 UI 状态下静默进入 OffscreenPreview（见 `RW-HOST-01`）。

### 0.2 上游覆盖登记（仅以下条目；其余上游契约原样生效）

| 覆盖项 | 上游出处 | 本文修订 | 保留 |
|---|---|---|---|
| 观察窗作为独立 Debug EditorWindow 的契约 | 02 DESIGN 2026-12-28 生产宿主简化增补（行 1267）：“观察窗降级为独立 Debug EditorWindow：菜单 `Tools/DLSS-RR/Ray Reconstruction/Debug Window`，提供 Run/Stop、Display、Output 尺寸、Apply Display 与预览” | `RW-UI-01`：删除该窗口、菜单项与专属胶水；Editor 不再提供手动 Run/Stop/Display/Apply/预览 UI | pipeline-asset 驱动自动宿主；`Follow Pipeline Asset` 开关；`Stop RR and Exit Play Mode` 菜单；LocalAcceptance 验收驱动；`OffscreenPreview` 运行时分支；GameView 真实输出与 resize 世代更替 |
| P1 现行语义明细中的 Debug 窗口条目 | `PLAN/04-DLSS_Plugin_Clean/DESIGN.md` §0.2（行 92） | 同上删除；04 文档本身不修改，实施后由 Owner 决定并入其签收前修订或以本文为覆盖依据 | 同上一行 |
| 02 验证记录中对窗口与外部 `P1DebugWindowDriver` 的描述 | `PLAN/02-DLSS_RR-Integration/validation/B2/NewHostP1-Acceptance.md` 等 | 历史证据，不改写；窗口删除不改变历史结论 | 历史 PASS/FAIL 与证据哈希 |

### 0.3 契约索引

| 契约 ID | 名称 | 章节 |
|---|---|---|
| `RW-GOV-01` | 范围、非目标与上游覆盖边界 | §0 |
| `RW-AUDIT-01` | 面板现状与专属/共享符号边界 | §1 |
| `RW-UI-01` | 删除清单（窗口类、菜单、专属胶水与死代码） | §2.1 |
| `RW-HOST-01` | 保留的宿主行为、遗留 EditorPrefs 清理与提示文案 | §2.2 |
| `RW-ACC-01` | LocalAcceptance 与 CLI 验收路径兼容性 | §2.3 |
| `RW-DOC-01` | 文档与外部验收驱动影响处理 | §2.4 |
| `RW-VER-01` | 验证矩阵 | §3 |
| `RW-TASK-01` | 实施步骤与文件范围 | §4 |
| `RW-DEC-01` | Owner 决策项 | §5 |

### 0.4 非目标

- 不删除或改造 `DlssRREditorHostRuntime`（Editor 宿主、Native 观察桥、生命周期、恢复、`Follow Pipeline Asset` / `Log D3D12 InfoQueue` / `Stop RR and Exit Play Mode` / Windows Player 构建菜单）。
- 不删除 `DlssRRLocalAcceptance`（本地验收驱动，`V-GFX` 入口）。
- 不删除 `DlssRRHostDisplayMode`、`OffscreenPreview` 运行时渲染分支与 `DlssRREditorHostSettings` 的显示设置存储（验收仍需），仅消除其用户侧 UI 与遗留偏好风险。
- 不改 `Runtime/`、HDRP 包、Native C++、ABI、导出、Present 钩子、资源租约或任何 RR 渲染行为。
- 不改 `Glx.GraphicsDebugConsole`（运行时游戏内调试器）中任何 DLSS/DRS 行与字段；本文只针对截图中的 Editor 窗口。
- 不清理 `Log D3D12 InfoQueue` 菜单（独立调试开关，非本面板内容；见 `D-03`）。
- 不改 `PLAN/02/**`、`PLAN/03/**` 与历史验证证据文件；不提交 Git（除 Owner 另行指示）。

---

## 1. 现状审计（代码事实，基线 HEAD `01dd766`）

### 1.1 面板构成与专属/共享符号边界

全部代码位于 `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Editor/DlssRREditorHost.cs`（`#if UNITY_EDITOR_WIN`，`Assembly-CSharp-Editor-firstpass`）。

| 归属 | 符号 | 位置 | 现状 | 处置 |
|---|---|---|---|---|
| 仅面板 | `DlssRRDebugWindow : EditorWindow`（含 `OnEnable/OnDisable/LoadFields/ValidateInputs/ApplyDisplay/Shorten/PipelineText/StatusText/RangeText/OnGUI`） | 2035–2175 | 标题 `GLX DLSS-RR Debug`；Pipeline 文本、Run/Stop、Display 下拉、Output 宽高、Apply Display、状态/SDK 允许范围/提示、Offscreen 预览绘制 | **删除整类** |
| 仅面板 | `DebugWindowPath`、`MenuDebugWindow()` `[MenuItem]` | 72、430–435 | 菜单 `Tools/DLSS-RR/Ray Reconstruction/Debug Window` | **删除** |
| 仅面板 | `s_DebugWindow`、`AttachDebugWindow`、`DetachDebugWindow`、`Tick()` 内 `Repaint` | 169、437–446、683 | 窗口附加与每帧重绘 | **删除** |
| 仅面板 | `RunFromDebugWindow()` | 448–458 | 唯一调用者是窗口 Run 按钮（2144）；Edit Mode 进 Play Mode，Play Mode 调 `StartIfAllowed()` | **删除**（自动宿主不依赖它，见 §1.2） |
| 仅面板 | `PreviewTexture => s_Target` | 192 | 唯一消费者是窗口 `OnGUI`（2170） | **删除属性**；`s_Target` 仍作为 Offscreen 渲染目标保留 |
| 仅面板 | `ApplySettings(...)`（public）、`ApplyDisplaySettings(...)`、`RestartForSettings()` | 479–504 | 仓库内唯一调用链：窗口 `ApplyDisplay`（2081）→ `ApplyDisplaySettings` → `RestartForSettings`；`ApplySettings` 无仓库内调用方，且忽略 `quality/preset/inputWidth/inputHeight` 4 个参数（P1 配置矩阵外部驱动遗留） | **删除**（按 `D-02`） |
| 仅面板 | `ActivePipelineAsset => ActivePipeline()` | 289 | 唯一消费者是窗口 `PipelineText`（2094） | **删除** |
| 共享（保留） | `DlssRRHostDisplayMode { GameView, OffscreenPreview }` | 22–26 | 宿主 `Run`（1334）与 LocalAcceptance（219、257、345）使用 | 保留 |
| 共享（保留） | `DlssRREditorHostSettings`（`Prefix`、`DefaultOutputWidth/Height`、`MinOutput`、`MaxOutput`、`Display`、`OutputWidth`、`OutputHeight`、`InfoQueueLogging`） | 28–66 | 宿主 `Run` 读取（1334、1385–1392、1489、1976）；LocalAcceptance 读写并保存/恢复（163、173–198、223–225、243、261–262、363–368）；InfoQueue 菜单使用（404、412、422） | 保留；`Display/OutputWidth/OutputHeight` 增加遗留键清理（`RW-HOST-01`） |
| 共享（保留） | 宿主状态面（`Active`、`SessionStopped`、`StartIfAllowed`、`RequestStop`、`Completed`、`Error`、`SuccessfulFrames`、`VisibleProofVerified`、`Release*`、`SdkStop*`、`PresentRestoreStatus`、`HostResetStatus`、`TargetWidth/Height`、`GameViewOutput`、`HostLogDirectory` 等） | 183–250 等 | LocalAcceptance 断言与报告使用 | 保留 |
| 共享（保留） | OffscreenPreview 运行时渲染路径（`s_Target` 创建、相机禁用/`targetTexture`/`hasPersistentHistory`、`RenderRaw`、回读与 `FirstFrameRgba`） | 1419–1495、1765–1830 等 | LocalAcceptance 默认模式与 P0/P1 证据路径 | 保留，仅移除预览绘制 |

### 1.2 自动宿主与手动 Run 的关系

- `WatchPipeline()`（315–329）在 Editor update 中判定 `isPlaying && PipelineAllowsRR() && FollowPipelineAsset`，满足即调用 `StartIfAllowed()`；不满足则 `RequestStop()`。
- `OnPlayModeChanged`（331–339）离开 Play Mode 时停宿主；`ResumeAfterReload`（356–361）跨域重载后自动恢复；`RebuildGameView`（1955–1990）处理 GameView resize。
- 因此窗口 Run 只提供“Edit Mode 一键进 Play”和“手动重启”便利，**不是** RR 启停的必要入口；删窗口不影响进入 Play Mode 后自动启用 RR。
- `Stop RR and Exit Play Mode` 菜单（460–475）与 `Follow Pipeline Asset` 开关（373–395）保留，作为剩余用户入口。

### 1.3 静默进入 OffscreenPreview 的遗留偏好风险

- 窗口 `Apply Display` 把 `Display/OutputWidth/OutputHeight` 持久化到 `EditorPrefs`（键前缀 `Glx.DLSSRR.EditorHost.`，28–59）。
- OffscreenPreview 会禁用主相机与其他相机、改 `camera.targetTexture = s_Target`，画面只画在窗口预览区（2169–2173）。窗口删除后若 `EditorPrefs` 仍残留 `Display=OffscreenPreview`（例如截图中的现场状态），普通 Play Mode 将静默进入无预览可见的离屏渲染，且用户无 UI 可切回。必须在 `RW-HOST-01` 处理。
- LocalAcceptance 依赖这些键值在会话内生效：`Start()`（321–383）先写 `SessionState` 键 `GLX.RRLocalAcceptance.Pending`（338），再写 `EditorPrefs`；`RestoreAndExit`（755–808）恢复 `EditorPrefs` 并清除 `Pending`。跨域重载时 `Initialize`（385–408）凭 `Pending` 续跑。

### 1.4 文案与引用

- 1492 行错误文案 `"...resize the Game View or use Offscreen Preview."` 在 UI 移除后提示了不可选入口，需改（`RW-HOST-01`）。
- 仓库内无测试、asmdef、资产或 HDRP 包代码引用 `DlssRRDebugWindow` 或窗口成员（已 grep 核实）。
- 外部工程存在历史上的 `Assets/Plugins/Glx.DLSSRR/Editor/P1DebugWindowDriver.cs`（见 `NewHostP1-Acceptance.md` 行 11），打开真实 `DlssRRDebugWindow` 驱动 Run/Stop/Apply Display；该文件不在本仓库内，属一次性 P1 验证驱动。

---

## 2. 移除契约

### 2.1 `RW-UI-01` 删除清单

删除以下符号（全部位于 `DlssRREditorHost.cs`）：

1. `DlssRRDebugWindow` 类整段（2035–2175）。
2. `DebugWindowPath` 常量与 `MenuDebugWindow()` 及 `[MenuItem]`（72、430–435）。
3. `s_DebugWindow` 字段、`AttachDebugWindow`、`DetachDebugWindow`（169、437–446）以及 `Tick()` 中 `if (s_DebugWindow) s_DebugWindow.Repaint();`（683）。
4. `RunFromDebugWindow()` 整个方法（448–458）。
5. `PreviewTexture` 属性（192）。
6. `ApplySettings`、`ApplyDisplaySettings`、`RestartForSettings`（479–504，按 `D-02` 默认 A）。
7. `ActivePipelineAsset`（289）。

约束：

- 删除后 `DlssRREditorHost.cs` 不再存在 `EditorWindow` 派生类；`using UnityEditor` 仍需保留（`EditorPrefs`、`MenuItem`、`EditorApplication` 等）。
- 菜单 `Tools/DLSS-RR/Ray Reconstruction/` 仅剩 `Follow Pipeline Asset`、`Log D3D12 InfoQueue`、`Stop RR and Exit Play Mode` 三项，行为不变。
- 不留占位空壳、`#if false`、废弃别名或“仅供外部驱动”的过渡成员。

### 2.2 `RW-HOST-01` 宿主保留、遗留偏好清理与文案

1. **宿主行为原样保留**：`WatchPipeline`、`OnPlayModeChanged`、`ResumeAfterReload`、`StartIfAllowed`、`RequestStop`、`Run`/`ExecuteSegment`/`RebuildGameView`、OffscreenPreview 与 GameView 两分支、recovery/quarantine 路径一律不改逻辑。
2. **遗留 EditorPrefs 清理**：在 `DlssRREditorHostRuntime.Initialize`（`[InitializeOnLoadMethod]`，252–284）入口处，当 `SessionState` 不存在验收挂起标记（复用 `DlssRRLocalAcceptance` 的 `GLX.RRLocalAcceptance.Pending` 常量，提升为同程序集 `internal` 单一来源，不做字符串重复定义）时，删除三个遗留键：
   - `Glx.DLSSRR.EditorHost.Display`
   - `Glx.DLSSRR.EditorHost.OutputWidth`
   - `Glx.DLSSRR.EditorHost.OutputHeight`

   清理后交互 Play Mode 回到默认 `GameView` / 1920×1080 语义；LocalAcceptance 挂起期间（含跨域重载恢复）不清理，仍可通过 `GLX_RR_HOST_DISPLAY` / `GLX_RR_HOST_OUTPUT` 写入并生效，退出时按既有 `RestoreHostPrefs` 恢复。`InfoQueueLogging` 键不受影响。
3. **提示文案**：1492 行改为只针对 GameView 的提示（如 `"...must use even dimensions; resize the Game View."`），不再提及 Offscreen Preview。
4. **默认值不变**：`DlssRREditorHostSettings` 各默认值、Min/Max 范围与校验逻辑不变。

### 2.3 `RW-ACC-01` LocalAcceptance 与 CLI 验收兼容性

- `DlssRRLocalAcceptance` 的公开入口（`DlssRRLocalAcceptance.Start`）、环境变量（`GLX_RR_ACCEPTANCE_DIR`、`GLX_RR_HOST_DISPLAY`、`GLX_RR_HOST_OUTPUT`、`GLX_RR_HOST_INPUT`、`GLX_RR_HOST_QUALITY`、`GLX_RR_HOST_PRESET`、重入/resize/lifecycle 开关）与断言集合**不变**。
- 它只引用保留符号（`DlssRREditorHostSettings.Prefix/Display/OutputWidth/OutputHeight/MinOutput/MaxOutput`、`DlssRRHostDisplayMode` 与宿主状态面）；对它唯一允许的改动是把 `Key` 常量提升为 `internal` 供 `RW-HOST-01` 复用（行为零变化）。
- `GLX_RR_HOST_INPUT` 要求 OffscreenPreview、`ResizeGameView`/`ReenterPlay` 要求 GameView、报告 `displayMode` 属性等口径不变。

### 2.4 `RW-DOC-01` 文档与外部驱动处理

- 不修改 `PLAN/02/**`、`PLAN/03/**`、`NewHostP1-Acceptance.md` 等历史文档与证据。
- `PLAN/04-DLSS_Plugin_Clean/DESIGN.md` 行 92 的 Debug 窗口条目按 §0.2 由本文覆盖；是否在 04 签收前同步修订由 Owner 决定。
- 外部 `P1DebugWindowDriver.cs` 视为历史一次性驱动：不再针对移除后的插件编译；如需复跑，固定在移除前提交/基线。仓库内不做任何兼容垫片。
- 本文实施完成后，如建立同目录 `HANDOFF.md`，只记录状态与证据链接，不复述契约。

---

## 3. `RW-VER-01` 验证矩阵

| ID | 方法 | 判据 |
|---|---|---|
| `V-STATIC` | 在 `Custom_HDRP/Assets` 搜索 `DlssRRDebugWindow`、`GLX DLSS-RR Debug`、`DebugWindowPath`、`RunFromDebugWindow`、`AttachDebugWindow`、`DetachDebugWindow`、`PreviewTexture`、`ApplyDisplaySettings`、`RestartForSettings`、`ActivePipelineAsset` | 0 命中；`Debug Window` 仅允许出现在 `PLAN/**` 历史文档 |
| `V-COMPILE` | Unity `2022.3.62f1` 图形 Editor（D3D12）加载工程并编译 | 0 编译错误；Editor 日志无缺失类型/菜单反射异常；`Ray Reconstruction` 子菜单仅 3 项 |
| `V-AUTO` | RR-enabled 管线资产 + `Follow Pipeline Asset` 开启，进入 Play Mode（不打开任何窗口） | Editor 日志出现 `Editor RR config: display=GameView ...` 且 `SuccessfulFrames > 0`；离开 Play Mode 正常停止并恢复 Present |
| `V-PREF` | 预先写入 `EditorPrefs` `Glx.DLSSRR.EditorHost.Display=1`（OffscreenPreview），无验收挂起标记启动 Editor，再进入 Play Mode | 启动后三个遗留键被清除；宿主按 `GameView` 运行（日志 `display=GameView`） |
| `V-GFX` | 运行 `DlssRRLocalAcceptance.Start`：GameView 场景（`GLX_RR_HOST_DISPLAY=GameView`）与默认 OffscreenPreview 场景各一轮 | 退出码 0 且 `Acceptance.xml` 根属性满足既有 `LocalPass` 判据（`visibleProofVerified`、release fence、stop/restore/reset=0）；OffscreenPreview 路径证明保留能力未被破坏 |
| `V-EM` | EditMode 非 Explicit 测试集（本任务不改测试） | 与改动前同会话基线一致，无新增失败 |

所有 `V-*` 证据按仓库外置证据目录约定存放（`E:/DLSSRR-Evidence/` 下新建 `06-DebugPanelRemoval/`）；`V-GFX` 为 `LocalPass` 口径，不替代也不翻案正式验收。

---

## 4. `RW-TASK-01` 实施步骤与文件范围

触及文件（仅此两处）：

1. `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Editor/DlssRREditorHost.cs`
   - 按 `RW-UI-01` 删除窗口类、菜单项与专属胶水/死代码；
   - 在 `Initialize` 加入 `RW-HOST-01` 的遗留键清理；
   - 更新 1492 行提示文案。
2. `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Editor/DlssRRLocalAcceptance.cs`
   - 仅将 `Key` 常量提升为 `internal` 单一来源供清理判断复用；行为不变。

不改 `.meta`、asmdef、资产、场景、Runtime/Native/HDRP 代码与测试。实施顺序：先落地两文件改动 → 按 `RW-VER-01` 逐项实跑取证 → 由 Owner 决定是否建立 HANDOFF 与提交（代码与文档分开 commit，禁止推送）。

---

## 5. `RW-DEC-01` 决策项

| 决策 ID | 问题 | 选项 | 推荐 |
|---|---|---|---|
| `D-01` | 移除边界 | **A**：仅删窗口/面板 UI 与专属胶水，保留 OffscreenPreview 运行时分支、显示设置与 LocalAcceptance（本文默认设计）；**B**：连 OffscreenPreview 模式/显示设置一并删除，Editor 宿主固定 GameView（需同步改造 LocalAcceptance 与重做验收口径）；**C**：连整个 Editor 调试宿主删除（Editor 不再支持 RR，破坏现有验收，不建议） | A |
| `D-02` | `ApplySettings`/`ApplyDisplaySettings`/`RestartForSettings` 去留 | **A**：删除（仓库内唯一调用方为窗口；`ApplySettings` 忽略 4 个参数且无调用方）；**B**：保留为程序化入口供外部驱动/未来 CLI 使用 | A |
| `D-03` | 是否顺带清理其他 RR 调试菜单 | **A**：不清理（`Log D3D12 InfoQueue`、`Follow Pipeline Asset`、`Stop RR and Exit Play Mode` 保留，非目标）；**B**：同时删除 `Log D3D12 InfoQueue` 菜单与偏好（需另行核对诊断依赖） | A |
| `D-04` | 遗留 EditorPrefs 处理 | **A**：`Initialize` 时在非 LocalAcceptance 挂起会话清除 `Display/OutputWidth/OutputHeight` 三键；**B**：不清键，宿主在非验收会话强制 GameView | A |

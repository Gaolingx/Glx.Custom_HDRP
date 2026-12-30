# 07 · DLSS-RR Editor 生产宿主瘦身与资源生命周期重构 — 设计契约

- 文档状态：实施完成终稿（契约与已验收代码基线一致，作为该模块后续维护与验收的唯一契约定义）
- 代码基线：仓库 `E:\GitHub\Glx.Custom_HDRP`，分支 `main`。重构前基线 `8877af2`（`fix(dlss): remove duplicate custom scale input in DLSS panel`）；本次重构代码实施提交 `83a1d57`（`refactor(dlss-rr): slim Editor host and rebuild RR resource generations on layout change`）。
- 总原则：**Editor RR 宿主只保留 GameView 生产路径**；分辨率档位/合法自定义缩放/GameView 输出尺寸变化以**原地退役并重建 RR 资源代际**处理，保留 SDK 会话；彻底移除本地验收探针与报告面；跨域恢复、退役栅栏与失败隔离语义不变。
- 上游冻结契约：`PLAN/02-DLSS_RR-Integration/docs/DESIGN.md`（**02 DESIGN**）、`PLAN/03-DLSS_SR-Integration/docs/DESIGN.md`（**03 DESIGN**）、`PLAN/04-DLSS_Plugin_Clean`、`PLAN/05-DLSS_Resolution_Panel/docs/DESIGN.md`（**05 DESIGN**）、`PLAN/06-DLSS_RR_Debug_Panel_Removal/docs/DESIGN.md`（**06 DESIGN**）及历史验证证据均**只读不改**，仅通过 §0.2 登记有限覆盖。
- 触发输入：Owner 提供的 `DlssRREditorHost.cs`（1981 行）职责审计，要求做好资源生命周期管理、移除探针代码并对模块瘦身；在方案确认中明确选择“一并删除 LocalAcceptance，只留 GameView 生产宿主”。

---

## 0. 治理、范围与契约索引

### 0.1 文档纪律（`HS-GOV-01`）

1. 本文所有 `HS-*` 契约只在此定义一次；提交说明、后续 HANDOFF 或测试注释只按 ID 引用，不复述定义。
2. 宿主改动不触及 `Runtime/`、`Glx.DLSSRR` 运行时服务接口语义、Native C++/ABI、HDRP 包、Present 钩子实现或资产序列化字段；改动集中于 `Editor/DlssRREditorHost*` 与一处 Editor 测试适配。
3. 代码与文档分开提交：代码与测试适配在 `83a1d57` 单独提交；本文档单独以 `docs` 类型提交，不推送。
4. 工程内存在 Owner 本地资产状态（`QualitySettings.asset` 的 `m_CurrentQuality`、行尾差异等），本任务不纳入提交，也不改写上游历史文档中的证据与哈希。

### 0.2 上游覆盖登记（仅以下条目；其余上游契约原样生效）

| 覆盖项 | 上游出处 | 本文修订 | 保留 |
|---|---|---|---|
| 保留 LocalAcceptance 与 CLI `V-GFX` 验收路径 | 06 DESIGN `RW-ACC-01`、`D-01`（选 A）、`§0.4` 非目标 | `HS-RES-01`：删除 `DlssRRLocalAcceptance` 类文件及其驱动入口；`LocalPass`/`Acceptance.xml` 口径退役 | 真实 D3D12 GameView 实跑验收原则不变，改由非批处理图形运行与日志/状态核验承担（`HS-VER-01`） |
| 保留 `OffscreenPreview` 运行时分支、显示设置属性与条件式遗留键清理 | 06 DESIGN `RW-HOST-01` 第 2/4 条、`D-01`、`D-04` | `HS-RES-01` / `HS-SURF-01`：宿主移除 `OffscreenPreview` 分支与显示尺寸 EditorPrefs 读写属性；`Initialize` 无条件清理遗留 `Display/OutputWidth/OutputHeight` 三键（无验收挂起例外） | `Prefix` 与 `InfoQueueLogging` 偏好、InfoQueue 菜单功能 |
| RR 输入尺寸校验失败降级 Classic、不停 SDK | 05 DESIGN `UR-HOST-01`（§4.5） | `HS-INP-01`：补齐宿主会话层落地——区分有效可钉扎布局变化与非法/不可钉扎尺寸；后者不置资源代际脏标记、不触发重建，在 `ClassicFallback` 等待修正 | 会话级 preflight（平台/D3D12、SDK start、设备世代、Frame Debugger、退役栅栏等）仍为 fatal |

### 0.3 契约索引

| 契约 ID | 名称 | 章节 |
|---|---|---|
| `HS-GOV-01` | 范围、非目标与上游覆盖边界 | §0 |
| `HS-AUDIT-01` | 重构前问题与切档报错根因审计 | §1 |
| `HS-SPLIT-01` | 四分片文件结构与职责边界 | §2.1 |
| `HS-RES-01` | GameView-only 渲染模型与探针删除清单 | §2.2 |
| `HS-LIFE-01` | 资源代际生命周期、退役顺序与整会话重启边界 | §2.3 |
| `HS-INP-01` | 输入布局变更准入与非法尺寸 Classic 回退 | §2.4 |
| `HS-SURF-01` | 公开状态面、菜单、遗留 EditorPrefs 与后端占位 | §2.5 |
| `HS-TEST-01` | 测试适配与外部反射驱动边界 | §2.6 |
| `HS-VER-01` | 验证矩阵与实测证据口径 | §3 |
| `HS-TASK-01` | 实施文件清单与提交边界 | §4 |
| `HS-DEC-01` | 已决事项记录 | §5 |

### 0.4 非目标

- 不改 `DLSSRRRuntimeService`、`DlssRREditorRegistrationBackend`（定义于 Runtime 的生产后端类）及 HDRP `DLSSPass`/`RRGuideCapture` 的路由、Guide 采集或 coverage 逻辑。
- 不改跨域退役恢复协议（SessionState 键名、native retirement snapshot 语义、`RrHostRetirementFence` 接口）。
- 不恢复独立 Debug 窗口、手动 `RenderRaw`、画面回读取证、预览纹理或任何 EditorWindow UI（延续 06 的窗口移除结论）。
- 不修改 02–06 历史文档，不为外部一次性 P1 驱动或旧 `LocalAcceptance` 保留反射兼容垫片。

---

## 1. `HS-AUDIT-01` 重构前问题审计（基线 `8877af2`）

### 1.1 规模与职责混杂

原 `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Editor/DlssRREditorHost.cs` 单文件 1981 行，含 68 个 `public static` 声明（约 60 个报告属性），职责混装为：

1. 原生插件与 Win32 互操作声明（22 个插件 DllImport，其中含宿主已不再调用的计数/窗口文本函数）。
2. 跨域退役恢复状态机与 quarantine 处理（约 300 行）。
3. 面向 `DlssRRLocalAcceptance` 的静态报告面与 `OffscreenPreview`/手动 `RenderRaw`/回读 `FirstFrameRgba` 可见证据逻辑。
4. 约 725 行的单体会话协程（`Run`/`ExecuteSegment`/`Drain`/`RebuildGameView` 及嵌套 `Execute`），把 SDK 会话生命周期与 GameView/资源租约生命周期耦合在同一层。
5. 同目录 `DlssRRLocalAcceptance.cs` 另有 811 行验收驱动，依赖大量仅用于断言/报告的属性（如 `VisibleProofVerified`、`Release*`、`FirstFrameRgba` 等）。

### 1.2 切换 Quality Preset 报错根因

- 原宿主把 `RebuildGameView` 主要绑定在 GameView 输出尺寸变化上，而 `StopReason` 只监听 HDRP RR 开关/颜色格式/模型预设 `dlssRRPreset` 等字段，**未把分辨率档位 `dlssResolutionPreset`、分辨率模式 `dlssResolutionMode` 或自定义缩放 `dlssResolutionCustomScale` 引起的目标输入尺寸变化纳入资源租约重建条件**。
- 在面板把 Quality 切到 Performance（如 2560×1440 输出下输入从 `1708x960` 变为 `1280x720`）后，HDRP 逐帧计划更新了输入目标，但 native 侧已注册的 RR 资源 lease 仍绑定旧布局描述符，导致后续执行回执/租约校验失败并终止会话。
- 单纯把档位变化加入整会话重启又会不必要地重启 SDK、重走 Present 观察臂与 SDK start fence；正确粒度是**退役当前资源代际并在保留的 SDK 会话内注册新代际**。

### 1.3 非法输入尺寸的会话级误杀风险

按 05 DESIGN `UR-HOST-01`，超出 SDK 允许区间或不可钉扎的输入（例如 2560×1440 输出、Quality 模型预设下 Custom Scale `0.4` 得 `1024x576`，低于允许下限 `1280x720`）应只让 HDRP 本帧回退 Classic。原宿主在 `ExecuteSegment` 注册等待 240 帧未完成时无条件 `Require(registered, ...)` 抛异常并停止 SDK，使逐帧路由拒绝升级为会话级故障；同时 `SetupRRCandidate` 在计划拒绝阶段提前返回、不会调用后端准入回调，因此若宿主在未经验证的阶段仅凭配置 key 变化自行标记段脏，也会对不可实现的尺寸反复重建并在新段注册超时。

---

## 2. 重构契约

### 2.1 `HS-SPLIT-01` 四分片文件结构

`DlssRREditorHostRuntime` 为 `internal static partial class`（命名空间 `Glx.DLSSRR.Editor`，无 asmdef，位于 `Assets/Plugins/.../Editor`，编译进 `Assembly-CSharp-Editor-firstpass`，整体 `#if UNITY_EDITOR_WIN` 包裹）。

| 文件 | 行数 | 职责 |
|---|---|---|
| `Editor/DlssRREditorHost.cs` | 469 | `DlssRREditorHostSettings`（仅 `Prefix`、`InfoQueueLogging`）、11 个公开静态状态属性、共享字段与常量、`Initialize`、EditorPrefs 清理、`ProvideBackend`、`WatchPipeline`、PlayMode/编译/程序集重载/退出钩子、3 个菜单、`StartIfAllowed`/`RequestStop`、会话收尾 `FinishRun` 与退役栅栏收口 |
| `Editor/DlssRREditorHost.Native.cs` | 190 | 实际使用的 14 个插件 DllImport 与 6 个 user32 导入、`InitDesc`、`DeferredBackend`、`FindUnityMainWindow`、`Issue`、`LastNativeErrorText`、`CheckNative`/`Require`、`ShutdownSdk` 协程、`RestoreHost` |
| `Editor/DlssRREditorHost.Recovery.cs` | 316 | 跨域恢复上下文 `EditorRecoveryContext`、`StartEditorRecovery`/`TickEditorRecovery`/`FailEditorRecovery`、恢复快照与提示读取、残留租约 RenderTexture 销毁、`StepEditorRecovery` |
| `Editor/DlssRREditorHost.Session.cs` | 643 | `InputLayoutKey` 值类型与 `GameViewSession`（`Run`、`Startup`、`ExecuteSegment`、`ClassicStandby`、`RebuildGeneration`、`DrainResources`、`DrainAll`） |

约束：

- 新增 `.cs` 的 `.meta` GUID 必须唯一，且与仓库既有 GUID 不冲突；删除文件连同 `.meta` 一起删除，不留空目录或占位文件。
- 跨分片共享的静态状态集中声明在 `DlssRREditorHost.cs`，`GameViewSession` 实例字段按单次会话封装在 `Session.cs` 内，不把会话内部状态提升为公开报告属性。

### 2.2 `HS-RES-01` GameView-only 渲染模型与探针删除清单

**删除清单**（仓库代码中 0 引用残留）：

1. `DlssRRLocalAcceptance.cs` 及其 `.meta` 整文件删除。
2. `DlssRRHostDisplayMode` 枚举、`OffscreenPreview` 运行分支、`PreviewTexture`/`s_Target` 离屏渲染目标。
3. 禁用主相机改 `RenderRaw` 手动驱动的路径、任何 `RenderTexture` 画面 readback 与 `FirstFrameRgba`/`VisibleProofVerified` 等可见证据属性。
4. `ExecutionReadback` 恒不安装（保持 `null`）：HDRP `RRGuideCapture` 对空回读有显式空判分支，GameView 路径 `UsesPipelineScheduling == true`，管线调度不依赖宿主回读。
5. `DlssRREditorHostSettings` 的 `DefaultOutputWidth`/`DefaultOutputHeight`/`MinOutput`/`MaxOutput`/`Display`/`OutputWidth`/`OutputHeight` 属性。

**GameView 会话约束**：

- 必须 Play Mode、D3D12、恰好一个启用的 `MainCamera`（带 `HDAdditionalCameraData`），通过 `RenderPipelineManager.beginCameraRendering` 实测 GameView 输出尺寸；最小边不小于 64 且宽高为偶数，不满足则报错停止而非切离屏。
- 若主相机原本绑定了非空 `targetTexture`，会话启动时暂置为 `null` 并在会话结束 `finally` 中恢复；会话只跟踪本机主相机渲染到 GameView，绝不改其他相机或离屏窗口。
- 仅保留 3 个菜单项：`Tools/DLSS-RR/Ray Reconstruction/` 下的 `Follow Pipeline Asset`、`Log D3D12 InfoQueue`、`Stop RR and Exit Play Mode`；不保留任何 `EditorWindow` 派生类或手动预览入口。

### 2.3 `HS-LIFE-01` 资源代际生命周期、退役顺序与整会话重启边界

宿主有两层独立生命周期：

1. **SDK 会话层**：`Startup()` 完成 HDRP 前置校验、GameView 尺寸测量、D3D12 设备世代观察 fence、Present 观察臂（最多 3 次候选尝试）与 `stage_sdk_start_v2` SDK start fence（取得 `m_Generation`、`m_SdkStartId`、`SdkStartTarget`）。整轮 `Run()` 正常结束进入 `DrainAll()` 时才执行 SDK stop fence、Present 恢复与 `HostReset`（`ShutdownSdk` + `RestoreHost`）。
2. **RR 资源代际（Segment）层**：每轮 `ExecuteSegment()` 调用 `DlssRREditorRegistrationBackend.BeginExecution(m_Generation, ExecutionStage.User)` 生成新后端并安装到 `m_Service`，在同一 `m_Generation` 内独立完成注册与逐帧准入执行。

**单代际退役顺序（`DrainResources`，对代际切换与最终停止通用，幂等）**：

1. `StopExecutionAdmission()` 停止新准入，调用 `TrySubmitCancelledAllocationBoundary()`，并等待所有 `ExecutionAwaitingReceipt` 的在途执行回执完成（更新 `m_LastTarget`/`m_LastBoundary`）。
2. 若 native 注册已发起但未完成（`HasActiveRegistration && !m_RegistrationCompleted`），先推进 `TryFinishRegistration` 到完成态。
3. 若存在活跃注册且已有执行目标或 lease handle：循环 `TrySubmitRelease` → `TryFinishRetirement`（内部完成 release fence → HDRP `RRGuideResources.Invalidate`/`RecordNativeRelease` 纹理失效释放 → ACK 纹理释放 → native `ack_allocation_retired` → `ClearLease`）。核验不变量：有执行记录时 `lastWork == m_LastTarget`，且 `releaseTarget > m_LastBoundary && releaseCompleted >= releaseTarget`；若仅有注册而从未执行 lease，则走 `TryDiscardExecutionRegistration`。
4. 退役后的后端仍可能短暂挂在 service 引用上，必须将其 `AdmitPipelineFrame` 置为恒拒绝 `_ => false`、清空 `DeferPipelineRender` 与 `ExecutionReadback` 并解除 `m_Backend`/`s_Backend` 引用，防止旧代际在 native `end_user_execution` 前重新注册或提交。

**代际切换（`RebuildGeneration`）**：

- 先执行上述 `DrainResources`；若 `StopReason() != null` 则直接进入停止流程，不再开启新代际。
- 输出像素尺寸发生变化时做防抖等待：连续稳定 0.15s 且尺寸 ≥ 64、宽高均为偶数后才继续；分辨率档位或缩放变化（输出尺寸未变）跳过防抖。
- 循环调用 `glx_rr_editor_host_end_user_execution(m_Generation)` 直至非 `PendingStatus`（8）成功（结束本代 user execution 预算并释放 native 端执行占用，SDK 会话保留），随后同步新的目标输出尺寸并直接进入下一段 `ExecuteSegment`。`DrainResources` 后 service 上引用的旧后端已被置为 `AdmitPipelineFrame = _ => false` 恒拒绝准入，`end_user_execution` 返回后到下一次 `ExecuteSegment` 调 `TryInstallBackend` 安装新后端之间不额外 yield 帧，杜绝旧 lease 在切换间隙被复用。
- `RebuildGeneration` 与 `DrainAll` 由外层泵循环驱动，带 `StopDeadlineSeconds = 20` 超时，且每次 `yield` 前调用 `EditorApplication.QueuePlayerLoopUpdate()`，保证 Editor 暂停（`isPaused = true`）时退役协程仍能推进。

**仍走整会话停止/重启的边界（不纳入原地代际重建）**：

- `WatchPipeline` 条件失效（离开 Play Mode、`Follow Pipeline Asset` 关闭、管线 `allowDLSSRayReconstruction`/`allowDLSSRRPresent` 关闭）：正常停止；若管线重新允许 RR 且仍处 Play Mode，按既有 `s_StartAfterStop` 逻辑在停止完成后重启新会话。
- 活跃管线资产实例、Quality 档位或 `QualitySettings.renderPipeline` 改变、`currentPlatformRenderPipelineSettings` 被整体重设（触发 `OnValidate`/HDRP 重建），或模型网络预设 `dlssRRPreset`、颜色缓冲/post buffer 格式、RT/SSR/SSGI 支持开关、`supportRayTracing` 等前置改变：返回 `StopReason` 停会话；属允许 RR 的配置变化时置 `s_StartAfterStop = true` 走完整 SDK 重启。运行中禁止以不重建管线资产的方式原地修改上述会话级字段。
- 相机 `targetTexture` 重新绑定、`MainCamera` 身份/激活/`camera.rect`/自定义 frame settings 被外部修改、Frame Debugger 打开、活动场景切换、native 执行回执失败或 `Faulted` 相机状态：会话 fatal 停止并走完整 `DrainAll`。
- 会话结束 `FinishRun` 保留原退役核验：仅当 `HostResetStatus == 0 && PresentRestoreStatus == 0 && s_CleanupError` 为空，且若发起过 SDK 启动还须 `SdkStopStatus == 0 && SdkStopFenceTarget != 0` 及 SDK 卸载/驻留 NGX 条件满足时，才完成 `RrHostRetirementFence`；否则置隔离或未验证 SessionState 标记，不盲重试。

### 2.4 `HS-INP-01` 输入布局变更准入与非法尺寸 Classic 回退

1. **布局键定义**：`InputLayoutKey` 由 `(m_Service.RequestedQuality, settings.dlssResolutionMode, settings.dlssResolutionPreset, settings.dlssResolutionCustomScale)` 四元组构成（`Equals`/`GetHashCode` 按值实现）。**不包含** `RequestedInputWidth/Height`——HDRP `SetupRRCandidate` 在 Preset 模式下会先把它归 0 再调用准入回调，纳入会造成误判。
2. **变更判定单点**：只有 `backend.AdmitPipelineFrame` 有权因布局变化置 `m_SegmentDirty = true` 并停止准入。判据为：`rendered != m_Camera || m_SegmentDirty || s_StopReason != null || !isPlaying` 返回 `false`；若 `rendered.pixelWidth/Height != m_TargetWidth/Height` 或 `!ReadInputKey().Equals(key)`，置 `m_SegmentDirty = true`、停止准入并返回 `false`。能走到该回调即代表 HDRP 计划器已产出可钉扎计划。
3. **等待执行臂期间不得自判脏**：`Running` 状态设置 `executionArmed = true` 后的等待循环只检查 `executionArmed`/`m_SegmentDirty`/`s_StopReason` 并 `yield return null`，不直接比较 `ReadInputKey()` 或改段脏标记（配置 key 变更后计划器若拒绝，永远不会进准入回调，不应误触发重建）。
4. **非 Fatal 未注册/未准入降级 Classic**：
   - 注册等待最多 240 帧；若超时未 `registered`，仅当相机快照为 `Faulted` 或后端仍持有未完成的 native 活跃注册（`backend.HasActiveRegistration`）时才 fatal；否则输出一条 `Debug.LogWarning`（附最后一条拒绝原因）并进入 `ClassicStandby`。
   - 运行中连续 30 轮重试仍未能提交执行（每轮最多 8 个未提交 tick 后重新武装准入）时，若快照非 `Faulted`，同样降级进入 `ClassicStandby` 而不是 `Require(false)` 杀会话；`Faulted` 仍 fatal。
   - `ClassicStandby(key)` 将 `State` 临时置为 `"ClassicFallback"`，每帧检查：`s_StopReason` 或 `m_SegmentDirty` 非空、`StopReason()` 非空，或 `ReadInputKey()` 与 `key` 不同，或相机像素尺寸偏离 `m_TargetWidth/Height` 时退出；退出时恢复原 `State` 并结束当前 `ExecuteSegment`（`yield break`）。外层 `Run` 在无 `stopReason`/`failure` 时进入 `RebuildGeneration` 退役旧后端并在新配置下重新注册，SDK 会话与 `generation` 保持不变。
5. **配置日志口径**：`Editor RR config` 日志只在资源注册成功后输出一次，格式为 `[Glx.DLSSRR] Editor RR config: display=GameView output={w}x{h} input={tw}x{th} quality={q} preset={p}`；其中输入尺寸取 HDRP 实际注册的 `HDCamera.RRTargetSize`（internal 属性，经缓存 `PropertyInfo` 反射读取），不读尚未刷新的 `TryGetOptimalSettings` 缓存，避免 CustomScale 首段日志打印旧输入尺寸。

### 2.5 `HS-SURF-01` 公开状态面、菜单、遗留 EditorPrefs 与后端占位

`DlssRREditorHostRuntime` 仅保留以下 **11 个 public static 属性**（其余原报告属性全部删除，无过渡别名）：

| 属性 | 类型 | 语义 |
|---|---|---|
| `Active` | `bool` | 会话协程存在（`s_Run != null`） |
| `State` | `string` | 当前阶段名（如 `Idle`/`PreparingScene`/`StartingSdk`/`Registering`/`Running`/`RebuildingResources`/`ClassicFallback`/`Stopping`/`Stopped`/`Failed`） |
| `Error` | `string` | 会话失败异常信息（正常运行为 `null`） |
| `HostLogDirectory` | `string` | 本会话 SDK/DXGI 日志目录（`Application.temporaryCachePath/GlxDLSSRR/EditorHost-...`） |
| `SuccessfulFrames` | `int` | 本会话已完成并通过回执校验的成功 RR 执行帧数 |
| `SdkStopStatus` | `int` | SDK stop 结果（未执行 `-1`，成功 `0`） |
| `SdkStartTarget` | `ulong` | SDK 启动 fence target |
| `SdkStopFenceTarget` | `ulong` | SDK 停止 fence target（退役核验须非 0） |
| `SdkStopFenceCompleted` | `ulong` | SDK 停止 fence completed（须 `>= target` 且非 `ulong.MaxValue`） |
| `PresentRestoreStatus` | `int` | Present 恢复结果 |
| `HostResetStatus` | `int` | Host reset 结果 |

其他边界：

- 公开静态方法保留 `StartIfAllowed()` 与 `RequestStop()`（另含 `[InitializeOnLoadMethod]` 初始化与菜单入口）。
- `ClearLegacyDisplayPreferences()` 在 `Initialize` 无条件调用 `EditorPrefs.DeleteKey` 删除 `Prefix + "Display"`、`"OutputWidth"`、`"OutputHeight"` 三个遗留键（取代 06 `RW-HOST-01` 的按验收挂起条件清理）；`InfoQueueLogging` 键不动。
- `ProvideBackend`：非 WindowsEditor 或非 D3D12 返回 `false`（原因 `"RR Editor host requires Windows D3D12."`）；满足平台时提供 `DeferredBackend`（准入/提交返回 `PendingStatus = 8` 并提示 `"RR Editor host is initializing."`），避免会话未启动或切换间隙被 HDRP 绑定到失效后端。会话 `finally` 若 `HostResetStatus == 0` 也重新安装 `DeferredBackend`。

### 2.6 `HS-TEST-01` 测试适配与外部反射驱动边界

- `Assets/Plugins/Glx.DLSSRR/Tests/EditMode/WP-R/RuntimeW1Tests.cs` 的 Explicit 测试 `UserStopWhilePausedRetiresRrAcrossTwoPlaySessions` 通过 `Type.GetType("Glx.DLSSRR.Editor.DlssRREditorHostRuntime, Assembly-CSharp-Editor-firstpass", true)` 反射访问宿主，其读取的属性名必须全部落在 `HS-SURF-01` 的 11 个属性内。
- 该测试的活帧等待条件定义为 `Active && SuccessfulFrames >= 2`，停止判据为 `State == "Stopped"`、`SdkStopStatus == 0`、`SdkStopFenceTarget > SdkStartTarget`、`SdkStopFenceCompleted >= target`（且非 `ulong.MaxValue`）、`PresentRestoreStatus == 0`、`HostResetStatus == 0`；不写回读/可见证明断言，不引用已删除的 Debug 窗口。
- 仓库外的临时验收驱动若依赖已删除属性或 `DlssRRLocalAcceptance.Start`，一律视为过期一次性脚本，不在仓库内留兼容层；仓库内不新增常驻验收窗口或探针测试类。

---

## 3. `HS-VER-01` 验证矩阵与实测证据口径

证据统一存放于仓库外 `E:\DLSSRR-Evidence\EditorHostSlim\`；所有非批处理 Unity `-executeMethod` 验收必须以落盘的 `summary.txt` 为准，**不以进程退出码 0 单独判 PASS**（Unity 非批处理编译失败时也可能返回 0）。

| ID | 方法 | 判据 | 本次实测结果 |
|---|---|---|---|
| `V-STATIC` | 在 `Custom_HDRP/Assets` 全量检索 `DlssRRLocalAcceptance`、`DlssRRHostDisplayMode`、`VisibleProofVerified`、`FirstFrameRgba`、`OffscreenPreview` 相关宿主符号 | 代码 0 命中；宿主公开 `public static` 属性恰为 11 个；`Ray Reconstruction` 子菜单 3 项 | 通过（`ALL_REMOVED`，属性表与 §2.5 一致） |
| `V-COMPILE` | Unity `2022.3.62f1` D3D12 工程加载与 EditMode 测试编译 | 0 编译错误，无缺失反射属性异常 | 通过 |
| `V-GFX-LIVE` | 非批处理 Windows Editor（`-force-d3d12`，最小化主窗口并拦截外部退出）加载 `Sponza_2.unity`，开启管线 RR 开关、相机 RayTracing frame settings 与 SSR RT 体积夹具，依次执行：Quality 基线（≥8 帧）→ Performance（`1280x720`，≥6 帧，重建 ≥1）→ Quality（`1708x960`，重建 ≥2）→ 非法 Custom Scale `0.4` 保持 ≥3s → 合法 Custom Scale `0.5`（`1280x720` 恢复）→ Preset Quality（`1708x960`）→ GameView 输出改为 `1920x1080` → 暂停 Editor 并 `RequestStop` | 每段配置日志与目标输入/输出一致；非法 `0.4` 期间 `Active == true`、`Error == null`、宿主失败日志 0、重建次数零增长；全程 SDK generation 不变（保留会话）；停止后 `State == Stopped`、`sdkStopStatus/presentRestoreStatus/hostResetStatus` 全 0、`rrRenderTexturesRemaining == 0`、`descriptorRejections == 0` | **PASS**：`graphical5/summary.txt` `result=PASS`，退出码 0；`totalSuccessfulFrames=38`、`rebuildCount=5`（恰好对应 5 次有效变更，非法 `0.4` 贡献 0 次重建）、`descriptorRejections=0`、`hostFailureLogs=0`、三项停止状态全 0、残留 RR RenderTexture 为 0；SDK 全程 `generation 1` |
| `V-EM` | 批处理 `-runTests -testPlatform EditMode` 全量非 Explicit 测试 | 与改动前基线对比无新增失败 | `editmode-final/results-precommit.xml`：`total=586, passed=576, failed=2, skipped=8`，与改动前基线数值一致；2 个失败为 `SrHostSubmissionTests.HdrpExecutionCoreFailsClosedOnPartialLeaseBindingFailure`（未改动的 SR 代码，单独运行亦失败）与 `HDCameraTests.TestCameraRelativeRendering`（单独运行通过，属包测试顺序敏感，运行后产生的临时资产已清理） |
| `V-REC` | `RrRetirementRecoveryTests` 批处理 EditMode 及 SR Explicit 跨域重载恢复用例 | 退役恢复与 quarantine 语义不变 | `RrRetirementRecoveryTests` 5/5 通过；`SrHostSubmissionTests.UnresolvedStreamlineOwnershipSurvivesActualEditorDomainReload` 实跑通过 |

补充口径：`V-GFX-LIVE` 属于 Editor GameView 生产宿主功能与生命周期实跑验证，不替代需要专门夹具的 02 正式 P0/P1 内容 profile 认证矩阵；原 `V-GFX`（`LocalAcceptance`）入口随 `HS-RES-01` 退役，后续如需批量验收应从 `V-GFX-LIVE` 同类独立外部脚本临时驱动（用完即删，不入库）。

---

## 4. `HS-TASK-01` 实施文件清单与提交边界

已实施提交 `83a1d57` 仅包含以下 9 个文件变更：

| 路径（相对 `Custom_HDRP/`） | 变更 |
|---|---|
| `Assets/Plugins/Glx.DLSSRR/Editor/DlssRREditorHost.cs` | 重写为入口与共享状态分片（469 行） |
| `Assets/Plugins/Glx.DLSSRR/Editor/DlssRREditorHost.Native.cs`（+`.meta`） | 新增原生互操作与 SDK 关闭分片（190 行） |
| `Assets/Plugins/Glx.DLSSRR/Editor/DlssRREditorHost.Recovery.cs`（+`.meta`） | 新增跨域恢复分片（316 行） |
| `Assets/Plugins/Glx.DLSSRR/Editor/DlssRREditorHost.Session.cs`（+`.meta`） | 新增 `GameViewSession` 会话与资源代际管理分片（643 行） |
| `Assets/Plugins/Glx.DLSSRR/Editor/DlssRRLocalAcceptance.cs`（+`.meta`） | 删除（811 行） |
| `Assets/Plugins/Glx.DLSSRR/Tests/EditMode/WP-R/RuntimeW1Tests.cs` | 适配反射断言（保留 11 属性内判定，清理过期窗口注释与冗余断言） |

未纳入代码提交的工作区文件：Owner 本地 `DefaultSettingsVolumeProfile.asset`（仅 CRLF 行尾差异）、`GraphicsSettings.asset`（仅 CRLF 行尾差异）、`ProjectSettings/QualitySettings.asset`（`m_CurrentQuality` 本地值），以及临时验证脚本/测试临时产物（已清理删除，不入库）。

---

## 5. `HS-DEC-01` 已决事项记录

| 决策 ID | 议题 | 最终结论 | 依据 |
|---|---|---|---|
| `D-HS-01` | `LocalAcceptance`、`OffscreenPreview` 与手动 `RenderRaw` 去留 | **一并删除，只留 GameView 生产宿主**（Owner 在重构方案确认中明确选择） | 面板移除后本地维护成本高，生产路径只需 GameView；消除 Offscreen 静默接管主相机风险 |
| `D-HS-02` | 分辨率档位/CustomScale/GameView 尺寸变化是重启 SDK 还是只重建资源代际 | **只原地退役并重建 RR 资源代际，保留 SDK 会话与 `generation`**；模型预设 `dlssRRPreset`、管线实例/开关/颜色格式、相机帧设置等仍走整会话停止/重启 | 切档报错根因是旧 lease 布局未随输入目标更新；SDK 会话不感知逐帧输入尺寸，保留会话可避免 Present 重新认证与启动开销 |
| `D-HS-03` | 非法输入尺寸处理：非法 CustomScale（如低于 SDK 最小输入）是否停会话或立即重建 | **不重建、不停 SDK**，保持当前代际在 `ClassicFallback` 下走 Classic；待 `InputLayoutKey` 或输出尺寸变为新值后统一退役旧段并注册新代际 | 满足 05 `UR-HOST-01` 且避免对不可注册尺寸做无效重建/注册超时循环 |
| `D-HS-04` | 报告属性收缩范围：是否保留验收报告用静态属性供外部脚本反射 | 只保留 `HS-SURF-01` 的 11 个状态/停止核验属性；测试只读这些属性 | 满足瘦身目标，同时保留暂停停止与退役结果的可观测判据 |

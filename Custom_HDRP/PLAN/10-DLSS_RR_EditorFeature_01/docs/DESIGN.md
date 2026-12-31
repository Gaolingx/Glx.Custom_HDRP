# 10 · DLSS SR/RR 日志统一、宿主日志目录开关与 Frame Debugger 自动重接 — 设计契约与实施记录

- 文档状态：终稿（对应代码已实施、实跑验收通过并已提交本地仓库；本文为本特性契约、修改记录与验收基线的唯一事实定义）
- 仓库与代码基线：`E:\GitHub\Glx.Custom_HDRP`，分支 `main`，代码基线 HEAD 提交 `693422f`（含前序日志统一提交 `4be1b8f`；本文档自身为纯文档增补，不改变代码基线）
- 上游契约：`PLAN/03-DLSS_SR-Integration`、`PLAN/07-DLSS_RR_Editor_Host_Slim/docs/DESIGN.md`、`PLAN/08-DLSS_RR_Multi_Flight/docs/Standalone/DESIGN.md`、`PLAN/09-DLSS_RR_BugFixed_01/docs/DESIGN.md` 等历史文档只读不改；本文仅定义日志出口/格式/去重、宿主日志目录开关与 Editor Frame Debugger 停让和自动重接契约
- 触发输入（Owner 原始诉求）：
  1. DLSS-SR 与 DLSS-RR 的日志输出不一致（如 RR 打印 input/output 分辨率而 SR 不打印）；SR 开启 Frame Debugger 时每 tick 刷屏 `[Glx.DLSSRR] Frame Debugger is enabled; SR host cannot run and falls back to Classic.`；同类日志问题一并梳理统一（本阶段只做日志统一，不改生命周期）。
  2. 每次启动都会输出 `[Glx.DLSSRR][Joint] Editor joint Streamline host log directory:`，要求在 `Tools/DLSS-RR/` 中新增开关控制是否显示。
  3. 关闭 Frame Debugger 后 SR/RR 不会重新接回去（原列为选做，Owner 明确要求本轮实施并验收）。

---

## 0. 治理、范围与契约索引

### 0.1 文档纪律与提交边界（`LG-GOV-01`）

1. 本文所有 `LG-*` 契约只在本文定义一次；后续提交说明、测试注释或其他交接文档只引用契约 ID，不另起第二套定义。本文只呈现当前生效的最终契约状态，不记录文档版本修订流水。
2. 代码基线由两笔本地提交构成：`4be1b8f`（日志统一，仅日志与测试，不改宿主生命周期）与 `693422f`（目录日志开关 + Frame Debugger 自动重接生命周期修订）。两笔提交均为 Conventional Commits、无合作者署名尾注、未推送远端。
3. Owner 工作区原有的 6 个已修改资产文件（`DefaultSettingsVolumeProfile.asset`、`Sponza_2.unity`、`Scene Settings Profile - Day.asset`、`HDRP High Fidelity.asset`、`GraphicsSettings.asset`、`QualitySettings.asset`）不属于本特性范围：任何 Unity 批处理或实跑前先备份、运行后按备份字节恢复并核对 SHA256，永不暂存或提交。
4. 日志文本是跨模块契约：`PLAN` 下历史离线取证脚本存在按完整日志原文断言的用例。修改或移动 `[SR]`/`[RR]`/`[Joint]` 标签位置、改动停止原因整句前，必须先检索 `PLAN` 中的字符串匹配并同步适配。
5. 临时实跑 harness 脚本（放在 `Assets/Plugins/Glx.DLSSRR/Editor/` 下以访问 `internal` 宿主状态）验收后必须连同 `.meta` 删除；测试写入的 `PlayerPrefs` 键若原始不存在，验收后必须删除并 `Save()`，恢复注册表原状。

### 0.2 契约索引

| 契约 ID | 名称 | 章节 |
|---|---|---|
| `LG-GOV-01` | 文档纪律、提交边界与资产/偏好保护 | §0.1 |
| `LG-AUDIT-01` | 现状问题描述与根因链 | §1 |
| `LG-OUT-01` | 统一日志出口、前缀分类与级别契约 | §2.1 |
| `LG-DEDUP-01` | 按作用域告警去重与配置/首帧日志契约 | §2.2 |
| `LG-DIR-01` | 宿主日志目录输出开关契约 | §2.3 |
| `LG-FD-01` | Frame Debugger 开启期间的停让与单条告警契约 | §2.4 |
| `LG-FD-02` | 关闭 Frame Debugger 后 SR/RR 自动重接契约 | §2.5 |
| `LG-TEST-01` | 测试与实跑验收矩阵契约 | §3.1 |
| `LG-VER-01` | 实测验收结果与证据归档基线 | §3.2 |
| `LG-FILE-01` | 修改文件清单与提交记录 | §4 |

### 0.3 非目标

- 不修改 NVIDIA Streamline SDK、`nvngx_dlss.dll`、`sl.interposer` 或原生 vtable hook / Present 观测桥机制；不改动原生 DLL 源码与二进制。
- 不放宽 GPU fence 未完成前不释放纹理并 ACK、退役未验证保持隔离、跨域共享会话互斥等安全红线（`LG-FD-02` 仅在 Editor 暂停时放开“同帧冷却帧号”这一非资源所有权判断）。
- 宿主不主动调用 `EditorApplication.isPaused = false` 强行解除 Frame Debugger 留下的编辑器暂停（暂停恢复属于用户操作，见 `LG-FD-02`）。
- 不新增 EditorWindow 面板，只新增一个 `Tools/DLSS-RR/` 菜单开关；不为 Player 增加 UI 开关入口。

---

## 1. `LG-AUDIT-01` 现状问题描述与根因链

### 1.1 日志不统一与 Frame Debugger 刷屏

1. 修改前 SR/RR 各自直接调用 `Debug.Log`/`Debug.LogWarning`/`Debug.LogError`，前缀只有 `[Glx.DLSSRR]`，部分消息没有 `[SR]`/`[RR]` 子标签，同类信息级别不一（如 `DLSSRRRuntimeService` 默认诊断回调以 `Debug.Log` 输出）。
2. SR 编辑器宿主 `DlssSREditorHost` 在 `StartIfAllowed` 的前置阻断检查中，遇到 `FrameDebugger.enabled` 每个 `EditorApplication.update` tick 直接 `Debug.LogWarning`，无任何去重，导致 Frame Debugger 打开期间警告刷屏。
3. SR 激活时只打印 session opened / host registered，不打印输出/输入分辨率与质量档；而 RR 在会话段日志中打印了 `output`/`input`。SR 首次真正出帧也没有对应确认日志。
4. 其他散点重复输出：SR 后端启动拒绝原因、运行期拒绝详情、Player RR 隔离错误、RR `BeforePost` 曝光引导证明告警、HDRP `[C5 Editor preflight]` 冗余行等缺乏统一的作用域去重口径。

### 1.2 启动日志目录固定输出

`EditorStreamlineJointSession`（Editor joint）、`DlssRREditorHost.Session`（Editor RR）与 `PlayerStreamlineJointSession`（Player joint）三处在创建宿主日志目录后直接无条件 `Debug.Log` 打印目录路径，无任何开关可关闭。

### 1.3 关闭 Frame Debugger 后 SR/RR 不接回（三条独立原因叠加）

- **R1（RR 无 FD 关闭重触发）**：RR 运行期 `StopReason()` 检测到 `FrameDebugger.enabled` 后返回停止原因并走退役收尾，但 `DlssRREditorHost.WatchPipeline` 原来只在 `allows`（管线允许 RR）由 false 变 true、或 `s_WaitingForSrRetirement` 交接完成时调用 `StartIfAllowed()`。Frame Debugger 开启与关闭都不改变 `allows`，所以关闭 FD 后没有任何路径重新调用 `StartIfAllowed()`；旧提示文案还明确写着 `Close Frame Debugger and re-enter Play Mode.`。
- **R2（SR 关闭冷却帧号在暂停态冻结）**：`SrUnitySessionOwnership.BlocksRrHost(unityFrame)` 原实现为 `m_Reserved || m_CloseObservedFrame == unityFrame`。开启 Frame Debugger 时 Unity 把编辑器置为 `EditorApplication.isPaused = true`，`Time.frameCount` 冻结；若 SR 关闭被观测帧恰好等于冻结帧号，跨 tick 互斥永不超时。
- **R3（RR 注册等待按 Editor tick 计数 + 关 FD 后仍处于暂停态）**：Unity 的 `EnableFrameDebugger` 自动置 `isPaused = true`，而 `DisableFrameDebugger` 及关闭 Frame Debugger 窗口**不会**恢复 `isPaused = false`。RR 会话在资源注册阶段使用 `for (int wait = 0; wait < 240; ++wait) yield return null;`（`DlssRREditorHost.Session.cs`），由 `EditorApplication.update` 驱动的 240 次 tick 在零点几秒内耗尽，但此时编辑器暂停、相机没有正常连续渲染帧供 `TryFinishRegistration` 完成。注册失败后进入 `ClassicFallback`（`ClassicStandby`），随后退出 `Run()` 且 `s_StartAfterStop == false`，宿主永久停在 Classic 兜底或 `Stopped`，不会自行重试。

---

## 2. 设计契约

### 2.1 `LG-OUT-01` 统一日志出口、前缀分类与级别契约

- 统一出口位于运行时程序集 `Glx.DLSSRR.Runtime` 的 `DlssLog` 静态类（`Assets/Plugins/Glx.DLSSRR/Runtime/DlssLog.cs`）：
  - `DlssLog.Tag(bool sr)`：`true` → `"[Glx.DLSSRR][SR] "`，`false` → `"[Glx.DLSSRR][RR] "`。
  - `DlssLog.HostLabel(bool sr)`：按 `Application.isEditor` 返回 `"Editor SR"` / `"Player SR"` / `"Editor RR"` / `"Player RR"`。
  - `DlssLog.Info(sr, message)` → `Debug.Log`，`DlssLog.Warn` → `Debug.LogWarning`，`DlssLog.Error` → `Debug.LogError`，消息文本统一拼在 `Tag(sr)` 之后。
- 分类标签：
  - `[Glx.DLSSRR][SR] `：SR 专属宿主、SR 会话、HDRP `DLSSPass.StreamlineSR` 与 SR 路由拒绝日志。
  - `[Glx.DLSSRR][RR] `：RR 编辑器/播放器宿主、RR 会话、RR 预检与引导信号日志。
  - `[Glx.DLSSRR][Joint] `：SR/RR 共用联合会话（`EditorStreamlineJointSession`、`PlayerStreamlineJointSession`）与跨特性开关菜单日志。
- 日志级别口径：
  - `Info`（`Debug.Log`）：配置摘要、会话打开/关闭、正常停止（含成功帧计数）、首帧激活、菜单开关状态变更、受开关控制的目录路径。
  - `Warn`（`Debug.LogWarning`）：Frame Debugger 阻断回退 Classic、预检/准入拒绝与降级、非致命精度/曝光引导提示、有限重试。
  - `Error`（`Debug.LogError`）：宿主协程异常终止、无法安全退役进入隔离（Quarantine）、原生状态不一致等需要用户介入的错误；同一错误原因不得每帧重复 `LogError`。
- 日志文本稳定性：本文列出的关键断言句（如 `Player RR host stopped`、`Editor SR host stopped after ...`）保留原有整句后缀，仅统一前缀，不破坏历史离线取证脚本按原文匹配的约定。

### 2.2 `LG-DEDUP-01` 按作用域告警去重与配置/首帧日志契约

- 去重器：`DlssLogGate`（与 `DlssLog` 同文件，线程安全 `lock`）内部维护 `Dictionary<string, string>`（`scope -> 上次输出的 signature`）：
  - `ShouldLog(scope, signature)`：当 `scope` 已存在且 `signature` 相同（`null` 归一为空串）返回 `false` 且不更新；否则记录新 `signature` 并返回 `true`。
  - `WarnScoped(sr, scope, signature, message)` / `InfoScoped(...)`：仅在 `ShouldLog` 为 `true` 时经 `DlssLog` 输出一次。
  - `Clear(scope)` 与 `ClearAll()`：事件周期结束或恢复正常时清除门控，允许下一次新事件周期再次告警。
  - **作用域隔离规则**：不同宿主/特性必须使用不同 `scope`（例如 SR 用 `"fd"`、RR 用 `"rr-fd"`），防止共享字符串键把两个独立事件误去重。
- 具体落点：
  - SR 编辑器宿主：启动阻断日志由 `s_StartBlockerLogs`（`DlssLogGate`）按阻断原因 signature 去重；协程失败 `LogError` 由 `s_FailureLogs` 去重；停止日志统一输出 `Editor SR host stopped after {SuccessfulFrames} successful SR frame(s): {reason}.`（`SuccessfulFrames` 计数条件：`outcome.Handoff == SrHandoff.Handed && outcome.BatchId != 0 && outcome.Failure == SrApiResult.Ok`）。
  - SR 配置与首帧日志（`DLSSPass.StreamlineSR.cs`）：
    - 配置行（经 `DlssLog.Info`）：`Editor/Player SR config: camera='{name}' output={W}x{H} input={w}x{h} quality={quality} injection={injection}`（与 RR 的 `output`/`input` 对齐），按相机签名 `streamlineSRLastConfigSignature` 仅在配置变化时输出。
    - 首帧行：`Editor/Player SR first frame active: camera='{name}' output={W}x{H} input={w}x{h}`（`streamlineSRFirstFrameLogged` 只打一次）。
    - SR 运行期路由拒绝（`HDRenderPipeline.cs` `ReportStreamlineSRRejection`）：带 `[SR]` 标签、包含详细原因，按完整拒绝详情签名去重，并在 SR 路由不活跃时复位签名与首帧标记，使下次进入新周期能重新报告。
  - SR Player 宿主：启动/重试拒绝经 `m_Logs` `LogWarningOnce` 去重；KeepAlive 停止原因规范化输出。
  - RR 编辑器/Player 宿主：配置行统一为 `Editor/Player RR config: display=GameView output={W}x{H} input={w}x{h} ...`；Player RR 隔离错误只输出一次 `LogError`；RR `BeforePost` 曝光证明异常告警去重；移除 `HDRenderPipeline.RRDispatch.cs` 中冗余的 `[C5 Editor preflight]` 日志。

### 2.3 `LG-DIR-01` 宿主日志目录输出开关契约

- 存储与默认值：`DlssLog.HostDirectoryLogging`（`bool`）读写 `PlayerPrefs` 键 `Glx.DLSSRR.LogHostDirectory`（整数 `0`/`1`），缺省值为 `0`（**默认关闭**）；setter 立即写入并 `PlayerPrefs.Save()`。
- 菜单入口：`Assets/Plugins/Glx.DLSSRR/Editor/DlssLogMenu.cs`（`Assembly-CSharp-Editor-firstpass`），菜单路径 `Tools/DLSS-RR/Log Host Directory`：
  - Validate 回调执行 `Menu.SetChecked(LogHostDirectoryPath, DlssLog.HostDirectoryLogging)` 并返回 `true`（菜单勾选状态与设置一致）。
  - 点击回调翻转 `HostDirectoryLogging`，并输出一条 `[Glx.DLSSRR][Joint] Host log directory output enabled.` 或 `disabled.`（该确认日志本身不受开关门控，保证用户操作总有反馈）。
- 受控日志点（仅以下 3 处受 `DlssLog.HostDirectoryLogging` 门控，其余宿主配置/状态日志不受影响）：
  - `Editor joint Streamline host log directory: {path}`（`EditorStreamlineJointSession.cs`）
  - `Editor RR host log directory: {path}`（`DlssRREditorHost.Session.cs`）
  - `Player joint Streamline host log directory: {path}`（`PlayerStreamlineJointSession.cs`）
- 目录本身（`LogDirectory` / `HostLogDirectory` 字段与临时目录创建）照常生成，开关只控制控制台是否打印该行。

### 2.4 `LG-FD-01` Frame Debugger 开启期间的停让与单条告警契约

- 为保证 Frame Debugger 抓帧时不混入 Streamline evaluate 与 presentCommon 干预，Editor 下 `UnityEngine.FrameDebugger.enabled == true` 时 SR 与 RR 宿主均停止当前逻辑会话并回退 Classic。
- Frame Debugger 阻断警告每个事件周期只输出一次：
  - SR：`[Glx.DLSSRR][SR] Frame Debugger is enabled; SR host cannot run and falls back to Classic until Frame Debugger is closed.`
  - RR：`[Glx.DLSSRR][RR] Frame Debugger is enabled; RR host cannot run and falls back to Classic until Frame Debugger is closed.`
- RR 运行中被 FD 打断时，`StopReason()` 设置 `s_StartAfterStop = true` 并返回 `"Frame Debugger was enabled"`（走正常退役收尾，记 `SuccessfulFrames`）；若 `StartIfAllowed` 在 FD 仍开启时被提前调用，会置位 `s_FrameDebuggerBlocked = true` 并发出上述单条 RR 阻断告警。

### 2.5 `LG-FD-02` 关闭 Frame Debugger 后 SR/RR 自动重接契约

目标：关闭 Frame Debugger 后 SR 和 RR 均**无需重进 Play Mode** 即可自动接回。

1. **SR 重接与暂停态冷却放行**：
   - `SrUnitySessionOwnership.BlocksRrHost(int unityFrame)`：
     - Editor（`#if UNITY_EDITOR`）：`m_Reserved || (m_CloseObservedFrame == unityFrame && !UnityEditor.EditorApplication.isPaused)`。
     - Player（`#else`）：保持 `m_Reserved || m_CloseObservedFrame == unityFrame` 不变。
     - 依据：编辑器暂停时 `Time.frameCount` 冻结，关闭观察帧与当前帧号相等的冷却检查失去“经过一帧渲染”的计时意义；真实资源预留 `m_Reserved` 与退役验证约束仍然生效。
   - FD 关闭（`FrameDebugger.enabled == false`）后，SR 宿主由既有 `Tick`/重试逻辑重新打开逻辑会话并注册后端；即使编辑器仍处于 `isPaused = true` 也能完成重接。
2. **RR 持续跟踪与节流重启（`DlssRREditorHost`）**：
   - 新增静态状态 `s_FrameDebuggerBlocked` 与 `s_NextFdRetryTime`（`double`，基于 `EditorApplication.timeSinceStartup`）。
   - `WatchPipeline()` 判定顺序（`allows = Application.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode && PipelineAllowsRR() && DlssRRUserSettings.FollowPipelineAsset`）：
     - `!allows`：`s_WaitingForSrRetirement = false`、`s_FrameDebuggerBlocked = false`；若之前允许 RR 则 `RequestStop("RR is no longer requested")`。
     - `!s_LastPipelineAllowsRR`（管线开关上升沿）：直接 `StartIfAllowed()`。
     - `s_FrameDebuggerBlocked && !FrameDebugger.enabled`（FD 已关闭、仍处于待恢复周期）：
       - 若 `State == "Running"`：清除 `s_FrameDebuggerBlocked`，本周期结束。
       - 若 `!Active` 且距上次重试已满 1.0s（`now >= s_NextFdRetryTime`）：将 `s_NextFdRetryTime` 设为 `now + 1.0`，调用 `StartIfAllowed()`。
       - 若 `Active && State == "ClassicFallback"` 且距上次已满 3.0s：将 `s_NextFdRetryTime` 设为 `now + 3.0`，置 `s_StartAfterStop = true` 并 `RequestStop("Frame Debugger closed; retrying RR")`，借用既有 `ClassicStandby` 退出 → 会话清理 → `FinishRun` → `delayCall` 重启链路重试（解决 §1.3 R3 中暂停期注册超时落入 Classic 待机的问题）。
     - `s_WaitingForSrRetirement` 交接完成分支：保持原有 `StartIfAllowed()` 触发。
     - 末尾：若 `allows && FrameDebugger.enabled` 置 `s_FrameDebuggerBlocked = true`；更新 `s_LastPipelineAllowsRR`。
   - `StartIfAllowed()` 的 FD 拒绝分支置 `s_FrameDebuggerBlocked = true`；真正调用 `StartRun(...)` 前**不清除** `s_FrameDebuggerBlocked`（由 `State == "Running"` 或 `!allows` / `ExitingPlayMode` 负责清除，避免启动后又落入 Classic 待机而失去跟踪）。
3. **与编辑器暂停的关系（明确边界）**：
   - SR 在 FD 关闭后立即重接（不依赖取消暂停）。
   - RR 在 FD 关闭后进入上述自动恢复循环；若用户保持编辑器暂停（不按 Resume），RR 会在 Classic 兜底中按 3s 节流保持待恢复状态，不会报错刷屏。一旦用户恢复播放（按 Resume，`isPaused = false`）使相机正常渲染，RR 自动完成注册并进入 `Running`，全程不重进 Play Mode、不切换管线 RR 开关。

---

## 3. 验证契约与实测结果

### 3.1 `LG-TEST-01` 测试与实跑验收矩阵契约

| 层级 | 验收项 | 通过判据 |
|---|---|---|
| EditMode 单元测试 | `DlssLogTests`（前缀格式、`DlssLogGate` 同签名去重/签名变化放行/`Clear` 重置、scope 隔离、`HostDirectoryLogging` 往返、`BlocksRrHost` 暂停态放行） | 全部 Passed，0 failed |
| EditMode 回归 | 全量 EditMode（注意 `SrHostSubmissionTests` 含 `[Explicit]` 用例，`-testFilter` 不得只写该类名；批处理命令不带 `-quit` 并核对 XML `start-time`） | 不新增失败；仅保留既有基线失败 |
| 图形实跑（Run 1 `full`） | 非批处理 `-force-d3d12`、Game View `maximized = true`：菜单项 `ExecuteMenuItem` 开关往返；开关 OFF 冷启动 SR；FD 开→SR 停让→关 FD→SR 自动重接；切 RR→FD 开→RR 停让→关 FD→恢复播放后 RR 自动重接 | 菜单布尔值翻转正确；开关 OFF 目录行 = 0；SR/RR 阻断告警各 1 条且 3s/6s 不增长；SR/RR 均重新输出 config 日志；`logErrors = 0` |
| 图形实跑（Run 2 `dircheck`） | Run 1 结束后置开关 ON，再冷启动 Editor joint | 输出恰好 1 条 `Editor joint Streamline host log directory:` |
| Player 构建实跑 | Release Windows Player（Round 1 范围） | 构建 Succeeded，运行日志打印带 `[SR]` 标签的 `Player SR config`（含 output/input）与 `Player SR first frame active` |
| 资产与偏好清理 | 实跑后核对 6 个 Owner 资产 SHA256 与备份一致；注册表 PlayerPrefs 测试键清零；临时脚本删除 | 无测试残留进入提交 |

### 3.2 `LG-VER-01` 实测验收结果与证据归档基线

外部证据根目录（未入库）：`E:\Glx-Joint-Evidence\log-unify-20261231-171714\`。

1. **EditMode 结果**（均已核对 XML 文件 `start-time` 新鲜性）：
   - 全量回归：`EditMode_final.xml`，`start-time = 2026-12-31 10:02:51Z`，`total=598, passed=591, skipped=6, failed=1`；唯一失败为既有基线失败 `UnityEngine.Rendering.HighDefinition.Tests.HDCameraTests.TestCameraRelativeRendering`（NRE，与本轮无关）。
   - Round 2 定向回归：`EditMode_round2.xml`，`start-time = 2026-12-31 10:21:59Z`，`total=49, passed=49, failed=0`。
   - 最终 `DlssLogTests` 全类复跑：`dlsslog-final.xml`，`start-time = 2026-12-31 10:33:46Z`，`total=6, passed=6, failed=0`（覆盖 `s_FrameDebuggerBlocked` 最终修订后的代码编译与单测）。
2. **图形实跑 Run 1（`round2-full/summary-full.txt`，`result=PASS`）关键记录**：
   - `menuToggle before=False afterOnce=True afterTwice=False`（菜单切换正确）。
   - `P1_SR_ACTIVE dirLinesWhileSwitchOff=0`，汇总 `dirLogLines=0`（开关 OFF 全程 0 条宿主目录日志）。
   - `P2_FD_OPEN srFdWarnings=1 srHostState=Stopped isPaused=True`；关 FD 后 `P3_SR_RECONNECT PASS elapsed=0.03s isPaused=True unpausedByHarness=False`（SR 未重进 Play、未解除暂停即 0.03s 自动重接）。
   - 恢复播放后 `P4_RR_ACTIVE PASS`；开 FD 后 `P5_FD_OPEN rrState=Stopped rrFdWarningsAt3s=1`、`P5_FD_6S rrFdWarningsAt6s=1`（RR 停让且告警不刷屏）。
   - 关 FD 后 `isPaused` 保持 `True`，harness 在 5s 时模拟用户按 Resume（`isPaused=False`）后：`P6_RR_RECONNECT PASS elapsed=5.51s isPaused=False unpausedByHarness=True`（即恢复播放后约 0.51s 自动接回 RR）。
   - 汇总 `srFdBlockerWarnings=1`、`rrFdBlockerWarnings=1`、`logErrors=0`。
3. **图形实跑 Run 2（`round2-dir/summary-dir.txt`，`result=PASS`）**：
   - 开关为 ON 冷启动，`DIR_CHECK_PRESENT count=1`，实抓日志含 `[Glx.DLSSRR][Joint] Editor joint Streamline host log directory: ...` 恰好 1 条。
4. **Round 1 验收记录**：
   - 全量 EditMode 同上（`EditMode_full.xml` / `EditMode_final.xml` 均 591 passed / 1 既有失败 / 6 skipped）。
   - Round 1 非批处理图形编辑器实跑（`graphical/` 目录）通过 `P1_SR_ACTIVE`、`P2_FRAME_DEBUGGER fdWarnings=1`、`P3_SR_RESUME`、`P4_RR_CONFIG`、`P5_BACK_TO_SR`、`logErrors=0`、C5 冗余日志计数为 0。
   - Release Windows Player 构建（`PlayerBuild_Rel`、`player-build.log`）Succeeded，实跑输出 `[Glx.DLSSRR][SR] Player SR config: camera='Camera_1' output=1280x720 input=428x240 quality=UltraPerformance injection=BeforePost` 与 `[Glx.DLSSRR][SR] Player SR first frame active`。
5. **清理核验**：临时 harness `TempDlssLogRound2.cs`（及 `.meta`）已删除；PlayerPrefs 键 `Glx.DLSSRR.LogHostDirectory` 测试后已从注册表删除（查询计数 0，与测试前不存在一致）；6 个 Owner 资产文件与 `backup/` 逐字节 SHA256 一致。

---

## 4. `LG-FILE-01` 修改文件清单与提交记录

### 4.1 提交记录

| 提交哈希 | 提交说明 | 范围 | 文件数 / 行变更 |
|---|---|---|---|
| `4be1b8f` | `fix(dlss): unify SR/RR log tags, levels, and warning deduplication` | `LG-OUT-01`、`LG-DEDUP-01`（仅日志与测试，未改宿主生命周期） | 24 文件，+438 / -141 |
| `693422f` | `feat(dlss): add host directory log toggle and Frame Debugger auto-reconnect` | `LG-DIR-01`、`LG-FD-01`、`LG-FD-02`（含 `LG-DEDUP-01` 开关测试扩展） | 9 文件，+156 / -11 |

两笔提交均未推送远端；当前分支 `main` 的代码基线 HEAD 为 `693422f`。

### 4.2 关键文件职责索引（相对 `Custom_HDRP/`）

**插件运行时与编辑器宿主（`Assets/Plugins/Glx.DLSSRR/`）**

- `Runtime/DlssLog.cs`（含 `.meta`）：`DlssLog` 统一出口、`HostDirectoryLogging` PlayerPrefs 属性与 `DlssLogGate` 去重门控（`LG-OUT-01`、`LG-DIR-01`、`LG-DEDUP-01`）。
- `Editor/DlssLogMenu.cs`（含 `.meta`）：`Tools/DLSS-RR/Log Host Directory` 菜单项、勾选校验与开关切换日志（`LG-DIR-01`）。
- `Editor/EditorStreamlineJointSession.cs`、`Runtime/PlayerStreamlineJointSession.cs`：`[Joint]` 前缀与目录行 `HostDirectoryLogging` 门控（`LG-OUT-01`、`LG-DIR-01`）。
- `Editor/DlssSREditorHost.cs`：SR 启动阻断去重（`s_StartBlockerLogs`）、失败 `LogError` 去重（`s_FailureLogs`）、停止原因 + `SuccessfulFrames` 日志、`[SR]` 标签（`LG-DEDUP-01`、`LG-FD-01`）。
- `Runtime/DlssSRPlayerHost.cs`：Player SR 告警 `m_Logs` 去重、`SuccessfulFrames` 计数口径、停止原因与 KeepAlive 文案（`LG-DEDUP-01`）。
- `Editor/DlssRREditorHost.cs`：RR FD 阻断单条告警、`s_FrameDebuggerBlocked` + `s_NextFdRetryTime` 节流恢复与 `ClassicFallback` 重启逻辑（`LG-FD-01`、`LG-FD-02`）。
- `Editor/DlssRREditorHost.Session.cs`：`StopReason()` FD 分支保留 `s_StartAfterStop = true`、FD 阻断提示文案更新、RR `host log directory` 开关门控、RR `config` 日志格式（`LG-DIR-01`、`LG-FD-01`）。
- `Editor/DlssRREditorHost.Native.cs`、`Editor/DlssRREditorHost.Recovery.cs`、`Runtime/DLSSRRRuntimeService.cs`、`Runtime/DlssRRConfiguration.cs`、`Runtime/DlssRRPlayerHost.cs`、`Runtime/DlssRRSubmissions.cs`、`Runtime/DlssRRUserSettings.cs`、`Runtime/DlssSRUserSettings.cs`：RR 各分片/运行时服务日志前缀、级别与去重统一，`[RR]` 配置/隔离日志（`LG-OUT-01`、`LG-DEDUP-01`）。
- `Runtime/NativeSR.cs`：`BlocksRrHost` 在 Editor 暂停时不做同帧号冷却阻塞（`LG-FD-02`）。

**内嵌 HDRP 包（`Packages/com.unity.render-pipelines.high-definition@14.0.12/`）**

- `Runtime/RenderPipeline/RenderPass/DLSSPass.StreamlineSR.cs`：SR `config`（含 output/input/quality/injection）与 `first frame active` 日志、执行回退去重告警（`LG-OUT-01`、`LG-DEDUP-01`）。
- `Runtime/RenderPipeline/HDRenderPipeline.cs`：SR 拒绝详情签名去重与 `[SR]` 标签、路由关闭时复位日志签名/首帧标记（`LG-DEDUP-01`）。
- `Runtime/Camera/HDAdditionalCameraData.cs`：新增 `streamlineSRLastConfigSignature`、`streamlineSRFirstFrameLogged` 跟踪字段（`LG-DEDUP-01`）。
- `Runtime/RenderPipeline/HDRenderPipeline.RRDispatch.cs`：移除冗余 `[C5 Editor preflight]` 日志（`LG-DEDUP-01`）。
- `Runtime/RenderPipeline/RR/RRGuideCapture.cs`：`BeforePost` 曝光引导证明告警去重（`LG-DEDUP-01`）。

**测试（`Assets/Plugins/Glx.DLSSRR/Tests/EditMode/SR/`）**

- `DlssLogTests.cs`（含 `.meta`）：覆盖 `LG-OUT-01`、`LG-DEDUP-01`、`LG-DIR-01` 与 `LG-FD-02`（暂停冷却放行）共 6 个测试。
- `SrUserSettingsTests.cs`：同步 SR 拒绝日志新格式断言。

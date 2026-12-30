# 09 · DLSS Editor 全屏切换导致 SR 失效与宿主锁死 — 根因与修复设计契约

- 文档状态：实施前设计终稿（本文为本问题描述、根因与修复契约的唯一事实定义；代码实施与验收证据在验收通过后单独提交）
- 仓库与代码基线：`E:\GitHub\Glx.Custom_HDRP`，分支 `main`，实施前基线提交 `d444229`（`test(dlss): update stale SR lease and RR fallback assertions to current contracts`）
- 上游契约：`PLAN/03-DLSS_SR-Integration`、`PLAN/05-DLSS_Resolution_Panel/docs/DESIGN.md`（05 DESIGN）、`PLAN/07-DLSS_RR_Editor_Host_Slim/docs/DESIGN.md`（07 DESIGN）、`PLAN/08-DLSS_RR_Multi_Flight/docs/Standalone/DESIGN.md` 等历史文档**只读不改**，本任务对上游行为口径的有限修订仅在 §0.2 登记。
- 触发输入：Owner 真机复现“Play 中只要双击 Game 窗口进入全屏再双击复原，DLSS-SR 即停止工作；再次进入 Play 会导致整个 DLSS host 挂掉，必须重启 Editor，且 quit 时会卡死”。

---

## 0. 治理、范围与契约索引

### 0.1 文档纪律（`BF-GOV-01`）

1. 本文所有 `BF-*` 契约只在本文定义一次；后续提交说明、测试注释或验证记录只引用契约 ID，不另起第二套定义。
2. 代码/原生/测试改动与 PLAN 文档分开提交：本轮先单独提交本文与原始证据文件（`docs(dlss-rr)`）；代码与测试按问题边界拆分为独立的 `fix(...)` 提交，在各自验收通过后落库，均不推送远端，不附加合作者署名尾注。
3. 工作区中 Owner 未提交的资产改动（场景、HDRP 资产、Default Volume Profile、GraphicsSettings、QualitySettings 等）不属于本任务范围，不暂存、不提交；批处理测试前先留存行尾归一基线，批处理后核对，污染项仅恢复测试副作用而不回退 Owner 原有改动。
4. 原生 DLL 重编后必须同时更新 Editor 与 Player 两套 DLL，源与目标 `sha256sum` 一致，并在无 `Unity.exe` 占用时拷贝。

### 0.2 上游覆盖登记（仅以下条目；其余上游契约原样生效）

| 覆盖项 | 上游出处 | 本任务修订契约 | 保留不变 |
|---|---|---|---|
| Editor Present 观测目标一经候选竞选即固定到会话结束 | Editor 联合 Present 观测桥既有实现（`EditorHostPresent.cpp`） | `BF-PRESENT-01`：允许在主窗口根下按活跃 Present 目标原子重绑，并提供 presentCommon 健康查询 | vtable hook bank 只增不复用、退出 `present_stop`/`reset` 清理语义、`editorPresent::state()` 在已绑定期保持 `1` |
| SR 输入 `sdkFrameIndex` 取 Unity `Time.frameCount` | 03 SR 接入与 `DLSSPass.StreamlineSR.cs` 既有实现 | `BF-TOKEN-01`：HDRP 传 `0`，由原生 `h.nextFrameIndex` 单调分配 SL frame index | `srFrameV1` ABI 字段布局与 `sdkFrameIndex` 非零显式传入路径的兼容性 |
| 单次 SR 运行期 `Faulted` 触发后端全局 `m_RuntimeFaulted`，且 `m_Stopped` 后拒绝执行退役 | 03 SR 提交状态机既有实现（`DlssSRHostSubmission.cs`、`DlssSRPlayerHost.cs`） | `BF-RETIRE-01`、`BF-FAULT-01`：故障分级 + 停止接单与退役解耦，非 Ok 不移除原生未 ACK entry | Handoff 真 `Unknown` 时绝不取消/重发批次、ACK 前绝不释放自有纹理并 ACK、真退役失败隔离会话的安全红线 |
| 原生 `prepare_close` 对 `!v.acked` 返回 `Pending` 并依赖上层完整退役收尾 | `GlxDLSSSR.cpp` close 契约 | 不覆盖（`BF-CLOSE-01` 明确保留红线，修复上层制造未 ACK 孤儿的根因） | `!v.acked -> GLX_SR_PENDING`、`SessionState` 隔离键与 `BlocksRrHost` 跨域互斥语义 |

### 0.3 契约索引

| 契约 ID | 名称 | 章节 |
|---|---|---|
| `BF-GOV-01` | 文档纪律、提交边界与资产保护 | §0.1 |
| `BF-AUDIT-01` | 问题描述、复现步骤与证据根因链 | §1 |
| `BF-PRESENT-01` | Editor Present 目标动态重绑与 presentCommon 健康面 | §2.1 |
| `BF-TOKEN-01` | SR 原生 frame index 唯一分配 | §2.2 |
| `BF-RETIRE-01` | 停止接单与退役正交化及后端移除条件 | §2.3 |
| `BF-FAULT-01` | SR 故障分级与单 viewport 故障恢复 | §2.4 |
| `BF-CLOSE-01` | 会话关闭、退出与跨域收口不变量 | §2.5 |
| `BF-TEST-01` | 测试适配与新增回归要求 | §2.6 |
| `BF-VER-01` | 验证矩阵、实跑验收标准与证据归档 | §3 |
| `BF-TASK-01` | 实施文件清单与提交拆分方案 | §4 |

### 0.4 非目标

- 不修改 NVIDIA Streamline SDK 源码、插件二进制或 `nvngx_dlss.dll`；不重写 `sl.interposer` 或改回非手动钩子模式。
- 不改变 Present/Resize vtable hook 的 bank 分配与防重入机制（`BankCount`、只增不复用、`ScopedDepth`/`outerBank` 语义均保留）。
- 不放宽“GPU fence 未完成前绝不释放纹理并 ACK”与“退役验证失败保持隔离”的安全契约；不把真设备丢失（TDR）包装成可自动恢复。
- 不修改 Player 单游戏窗口下的交换链业务语义，不修改 HDRP 的 RR/SSR/光追门控与资产字段，不新增 EditorWindow UI。

---

## 1. `BF-AUDIT-01` 问题描述、证据与根因链

### 1.1 故障现象与最小复现

环境：Windows Editor 2022.3.62f1、D3D12（RTX 5060 Ti）、`GlxDLSSRREditorHost` 单一联合 Streamline 会话（`DLSS + DLSS_RR`）、SR 由 HDRP `enableDLSS` 驱动。

最小复现步骤：

1. 进入 Play Mode，确认 `Editor SR host registered` 且 DLSS-SR 正常出帧。
2. 双击 Game 窗口进入最大化/全屏，再双击复原。
3. 观察结果：SR 立即停止工作并永久回退 Classic；随后退出 Play 再次进入 Play，SR 报 `NoAdmittedBackend` 且整个 DLSS host（含 RR 共用路径）无法恢复；执行 Editor Quit 时长时间卡住，只能强制结束进程。

### 1.2 证据基线文件

原始日志已归档在本目录仓库内的 `evidence/2026123101/`（相对 `PLAN/09-DLSS_RR_BugFixed_01/`）， DESIGN 中的行号均对应这三份归档副本：

| 文件 | 来源 | 关键证据位置 |
|---|---|---|
| `evidence/2026123101/Editor.log` | 复现会话 Unity Editor 日志（会话启动于 04:19:58） | 568 行联合 SDK 启动成功（`sdkFence=155`）；602 行 SR 逻辑会话打开；634 行 `SR runtime faulted (InvalidArgument)`；720 行 `SR viewport retirement failed: InvalidState`；732 行 `RetirementFaulted` 回退；778/905/959 行重进 Play 后 `NoAdmittedBackend`；1000 行 UPM IPC 断开（进程异常终结） |
| `evidence/2026123101/sl.log` | 同轮联合会话 Streamline 原生日志（`EditorJoint-20261231-042018-740-.../sl.log`） | 12665 行 `Streamline presentCommon() was not observed`（`04-20-23`，相对 SL 时钟 `4s:518ms`）；33354 行 `Setting different 'common' constants multiple times within the same frame is NOT allowed!`（`04-20-27`，`8s:659ms`） |
| `evidence/2026123101/Dxgi.csv` | 同轮联合 Present 观测桥 DXGI 钩子流水（末尾停在半行，证明进程未走正常退出收尾） | 观测桥绑定目标 `self=...817B90`、子窗口 `hwnd=0xC10074`、`1384x906`；最后一次 `common-before/common-after` 在 CSV 有效数据行索引 1788–1789（相对首行 QPC `dt=4535.9~4536.0ms`），此后 `7B90` 永不再 Present；`dt=4580.8ms` 新交换链 `2C80`（新子 `hwnd=0xEE1120`）ResizeBuffers 到 `2560x1368` 并接管 Present；`dt≈9005ms` 复原时又在 `4BA0`/`7A50`/`89E0`/`9970` 等新子 HWND 交换链上 ResizeBuffers |

### 1.3 Streamline 厂商源码核对结论（排除误判）

对照本机 `/e/GitHub/Streamline` 源码，以下四点决定了正确的修复方向：

1. `slHookPresent1`（`source/plugins/sl.common/commonInterface.cpp:771`）只把参数转发给 `presentCommon(Flags, swapChain)` 并返回 `S_OK`；`presentCommon`（同文件 572 行起）只根据 `Flags` 跳过 `DXGI_PRESENT_TEST`，随后清零 `evalSinceLastPresent`、`++ctx.currentFrame` 并执行 `collectGarbage`。**Streamline 内部不把 presentCommon 绑定到某一个固定 swapchain 指针**，因此宿主切换到主窗口根下另一条活跃 swapchain 调用 `slHookPresent1` 是合法的，不需要为换 swapchain 重启 SDK。
2. `Streamline presentCommon() was not observed`（`commonInterface.cpp:528-539`）只是 `evalSinceLastPresent > 60` 时触发的一次性 `SL_LOG_ERROR_ONCE` 告警，**本身不修改 evaluate 的 `res` 返回码**。这解释了为何 4.5s 已停 presentCommon，SR 仍继续跑到 8.6s 才正式返回错误。
3. `common` constants 是 `ViewportIdFrameData<3, true>`（`mustSetEachFrame = true`，`commonEntry.cpp:137`）。`slSetConstants`（`commonEntry.cpp:525`）按 `(frame token 数值, viewportId)` 写入；当同一 `frame` 数值、同一 `viewportId` 再次写入不同字节时，`commonInterface.h:563-578` 打印 `Setting different 'common' constants...` 并返回 `false`，`slSetConstants` 随即返回 `sl::Result::eErrorDuplicatedConstants`。
4. `slHookResizeSwapChainPre`（`commonInterface.cpp:789`）只调用 `ctx.compute->clearCache()` 并返回 `S_OK`，不维护交换链指针归属表；它只需要在真实 `ResizeBuffers` 前正常调用，不承担交换链绑定迁移职责。

### 1.4 根因分层（四条独立缺陷首尾相接）

#### R1：Editor Present 桥永久绑定一次性子窗口交换链/HWND，换链后 presentCommon 永久停跑

- `EditorHostPresent.cpp:243-258` 的候选规则是：在 `before.root == target`（主窗口根句柄一致）下，以 150ms 窗口内同一 `(identity, hwnd, thread)` 连续 `Present1` 满 32 次竞选，第一次选中的竟是 Game View 的子窗口交换链 `7B90`（`hwnd=0xC10074`），而不是稳定的主窗口交换链。
- 一旦写入 `bridge.identity` 与 `bridge.hwnd`，`witness` 第 258 行 `ours` 就要求 `identity` 和子 `hwnd` 同时精确相等才调用 `slHookPresent1`/`slHookAfterPresent`，且整个生命周期没有任何重选、超时切换或 `IsWindow(hwnd)` 失效处理。
- 双击全屏时 Unity 并未在 `7B90` 上 `ResizeBuffers`，而是弃用 `7B90` 并切到新交换链 `2C80`（全屏 `2560x1368`）；复原时旧子 HWND `0xC10074` 被销毁，渲染落到新子 HWND `0x0830E80`（`7A50`）等交换链上。于是 `slHookPresent1` 从此零调用，`presentCommon` 永久停跑，`ctx.currentFrame` 冻结、垃圾回收停摆，并在 60 次 evaluate 后打出 `presentCommon() was not observed`。

#### R2：`sdkFrameIndex` 用 `Time.frameCount`，同一 SL frame token 被写两次不同 common constants

- `DLSSPass.StreamlineSR.cs:448` 构造 `StreamlineSRDeclaration` 时把 `sdkFrameIndex` 写死为 `unchecked((uint)Time.frameCount)`（非零，因此 `GlxDLSSSR.cpp:979` 的原生单调分配 `if (!index)` 分支从未启用）。
- HDRP 的 `hdCamera.streamlineSRFrameId`（`HDCamera.cs:1338`）是每次 `HDCamera` 更新都递增的全局静态序号，而 `Time.frameCount` 在同一 Unity PlayerLoop 帧内保持不变。Editor 在最大化/复原布局重绘期间，`GameView.OnGUI` → `RenderPlayModeViewCamerasInternal` 可在**同一个 `Time.frameCount`** 内多次渲染同一相机。
- 多次渲染各自拿到不同的 `frameId`（因而通过 `DualFeatureCoordinator.TryReserveView` 与 `TryGetWritableViewport` 的帧去重），在尺寸/设置未变时复用同一个 `viewportId`（`TryGetWritableViewport` 直接复用既有 `host`），却带着**相同的 `sdkFrameIndex`** 和不同的 jitter/常量进入 `GlxDLSSSR.cpp` 帧事件：第 987 行 `slGetNewFrameToken(&token, &index)` 生成数值等于 `index` 的 token（第 989 行 `*token == index` 校验通过），第 993 行 `slSetConstants` 因同 `(frame, viewport)` 写入不同 `common` constants 返回 `eErrorDuplicatedConstants`。
- 该 SL 结果经 `GlxDLSSSR.cpp:458-462` `mapSlResult` 映射为 `GLX_SR_INVALID_ARGUMENT`，在 `handleFrameEventLocked`（第 1016-1020 行）落为 `GLX_SR_OUTCOME_FAULTED` + `failureCode = GLX_SR_INVALID_ARGUMENT`，最终在 `Editor.log:634` 表现为 `SR runtime faulted (InvalidArgument)`。R1 的 presentCommon 停跑使 SL 内部 `currentFrame` 与外部 token 节奏进一步脱节，但不是 `DuplicatedConstants` 成立的必要条件——单靠 R2 在 Editor 同帧多次重绘即可触发。

#### R3：托管把单次 viewport 求值拒绝放大成全局熔断，并在退役前把原生 view 丢弃

1. `DlssSRHostSubmission.PollRecordedFrame`（`DlssSRHostSubmission.cs:649-653`）收到 `InvalidArgument` 后调用 `Stop()` 置 `m_Stopped = true`（`m_RetirementResult` 仍为默认值 `SrApiResult.Ok`）并返回 `Fault(..., InvalidArgument)`。
2. `DlssSRHostBackend.SubmitGraphFrame`（`DlssSRPlayerHost.cs:344-348`）对**任何** `SrOutcome.Faulted` 都置 `m_RuntimeFaulted = true`，而 `Available`（第 141 行）包含 `!m_RuntimeFaulted`，导致整个逻辑 SR 会话永久不可用。
3. `DlssSRHostBackend.Pump()` 因 `!entry.Host.Accepting`（`m_Stopped=true`）把 entry 标为 `Retiring` 并调用 `PollRetirement()`；但 `PollRetirement`（`DlssSRHostSubmission.cs:415-416`）在 `m_Stopped` 为真时直接返回 `m_RetirementResult == Ok ? InvalidState : m_RetirementResult`（即 `InvalidState`），**完全跳过 `AdvanceRetirement`**（原生 begin retirement、`freeResources`、GPU fence release receipt、释放自有纹理、ACK 一步都没做）。对应 `Editor.log:720`。
4. `Pump()` 在收到非 `Pending`/`Busy` 的错误状态后仍然调用 `Remove(entry)`（`DlssSRPlayerHost.cs:387-399`），把 entry 从 `m_Entries`/`m_ByResourceGeneration` 删除并 `Dispose` 托管对象。原生 `ViewState` 却仍是 `acked=false`、`draining=false`、`needsFree=true`（或中途状态），从此在托管层彻底失去句柄、再无人推进退役。随后 HDRP 报 `RetirementFaulted`（`Editor.log:732`）。

#### R4：未 ACK 原生 view 卡死 `prepare_close` → 退出 veto 卡死 + 隔离锁死重进 Play 与 RR

- `GlxDLSSSR.cpp:1496-1497` 的 `glx_sr_prepare_close_v1` 对任意 `!v.acked` 返回 `GLX_SR_PENDING`（第 1500 行 `h.release.active` 未完成同样 Pending）。
- `DlssSRHostBackend.Shutdown`（`DlssSRPlayerHost.cs:424-431`）对 `prepare_close` 的 `Pending`/`Busy` 循环重试直到 `StopDeadlineSeconds = 20s` 超时才抛 `TimeoutException`。`DlssSREditorHost.OnWantsToQuit`（`DlssSREditorHost.cs:132-138`）在 `Active == true`（含 `s_CleaningUp`）期间始终返回 `false` 否决 Editor 退出，且 `Tick` 中 `s_CleaningUp` 时不执行正常清理（第 261 行），所以用户看到 Quit 长时间卡死；若再叠加跨域重载触发的 `CleanupOrphanedNativeSession` 重跑 `Shutdown`，还会再叠一轮 20s 级等待。
- 超时/异常进入 `CleanupCoroutine` 失败分支后设置 `SessionState` 隔离键 `Glx.DLSSRR.SrRetirementUnverified = true`（`DlssSREditorHost.cs:476`），而 `NativeSR.ObserveUnitySessionClose` 从未成功调用，`EditorSessionReservation`（`Glx.DLSSSR.UnitySessionReserved`）与 `s_SessionOwnership.m_Reserved` 未清除，`NativeSR.BlocksRrHost` 持续为 true。
- 后果：再次进入 Play 时 `DlssSREditorHost.StartIfAllowed`（第 176–177 行）因隔离键或 `BlocksRrHost` 直接返回，HDRP 侧报 `NoAdmittedBackend`；RR 侧同样受共享 SR 预留/退役互斥及已坏死的 joint `presentCommon` 影响无法正常工作。原生 `h.views` 中的未 ACK view 也永不清理（`h.views` 只在 `reserve_viewport` 超过 64 个时按 `acked` 清理，`GlxDLSSSR.cpp:1225-1227`），只能重启 Editor 进程。

### 1.5 非根因排除

- 与 SR 3x 预设下 `1920x1080` 输出对应 `640x360` 最优输入尺寸无关；sl.log 中大量 `DLSS_GetOptimalSettings` 输出是正常查询日志。
- `Editor-prev.log:428` 的 8 连 `Crash!!!`（栈在 `D3D12Core` 且输出半截被截断）发生在 `04:19:34` 冷启动初始加载阶段（Crash 目录 `Crash_2026-12-30_201934797`），属于上一轮异常退出后的独立启动事件，不是本次双击全屏故障链的起点；本轮故障起点为 04:20:23 的交换链切换。

---

## 2. 修复契约

### 2.1 `BF-PRESENT-01` Editor Present 目标动态重绑与 presentCommon 健康面

#### A. Editor Present 目标重绑规则（`Native/EditorHostPresent.cpp`）

1. **目标绑定不再是终身绑定**：保留现有“150ms 内同一 `(identity, hwnd, thread)` 满 32 次 `Present1`”的候选活跃判定（仅统计 `level.value == 1`、`before.root == target`、`before.identity != 0`、非 `DXGI_PRESENT_TEST` 的 `Present1`），但允许在已绑定状态下重选。
2. **切换触发条件**：当候选新活跃交换链 `(identity, hwnd)` 与当前 `bridge.identity`/`bridge.hwnd` 不同，且当前绑定目标距离最近一次成功 `common-before`（或尚未成功过时的绑定时刻）已超过 `SwitchIdleMs = 100ms`（按 QPC 频率换算），在持有 `gate` 锁内原子地把 `bridge.identity`、`bridge.hwnd`、`bridge.thread` 替换为新候选，并更新 `candidate` 记录。重绑后下一次新目标 Present1 自然进入既有 `common-before → invoke → common-after` 路径。
3. **切换时的不变量**：
   - 原子替换期间**不把** `bridge.identity` 清空为 `nullptr` 或 `0`，`bridge.thread` 同步切到新目标的 Present 线程，使 `stateLocked()` 在已 arm/已 open 状态下持续返回 `1`，不引起 `GlxDLSSRR.cpp` 中 `editorPresent::state() != 1` 门控或 `EditorStreamlineJointSession.IsReady()` 抖动。
   - 目标消失/切换本身**不置** `bridge.fault = true`；`bridge.fault` 仍只由既有真实异常触发（非 Present1/Resize 混入、跨线程、SL 钩子返回失败/`skip`/`presentCount` 未加 1）。重绑时**不清零** `bridge.frames`，保证健康面计数单调递增。
   - 旧绑定交换链后续若再发生零星 `Present1`（例如残余窗口重绘），只要不等于当前 `bridge.identity`/`bridge.hwnd` 就按 `ours == false` 只转发真实 Present、不重复调用 SL 钩子；同一时刻最多只有一组 `ours` 目标在执行 `presentCommon`。
4. **Present 线程要求**：`ours` 分支内既有的 `GetCurrentThreadId() != bridge.thread → bridge.fault` 检查保留；候选要求记录其真实 `Present1` 线程，避免切到非 Present 线程。
5. `resetWitness()` 重置全部新增跟踪状态（最近 `common-before` QPC、候选表等），不影响 `closeSdkCommon()` 已有的 `!bridge.frames` 校验语义（整会话正常跑过至少一帧后 `frames` 非零）。

#### B. presentCommon 健康导出接口（Editor 与 Player 双 DLL 同名导出）

为让 Runtime 层（`DlssSRHostBackend` 位于 Runtime 程序集，不能反向引用 Editor 类型）统一判断 presentCommon 是否在推进，新增 C ABI 导出：

```cpp
// GlxDLSSRR.h 声明，GlxDLSSRR.cpp 导出；EditorHostPresent.cpp 与 PlayerHostPresent.cpp 的 namespace editorPresent 均实现
extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_present_common_health_v1(
    uint32_t* outFrames, uint64_t* outLastCommonQpc, uint32_t* outHealthy);
```

- 参数校验：`outFrames`、`outLastCommonQpc`、`outHealthy` 任一为空返回 `GLX_RR_E_INVALID_ARG`；成功返回 `GLX_RR_OK`。
- `*outFrames`：桥累计成功执行的 `common-after` 次数（`bridge.frames`，`openSdkCommon` 时清零）。
- `*outLastCommonQpc`：最近一次成功执行 `common-before` 时的 QPC 原始计数；从未成功过为 `0`。
- `*outHealthy`：满足以下全部条件时为 `1`，否则为 `0`：
  1. `bridge.present1 != nullptr && !bridge.fault && !bridge.closing`；
  2. `bridge.identity != nullptr && bridge.thread != 0`（`stateLocked() == 1` 的目标有效条件）；
  3. 当前绑定目标在最近 `HealthWindowMs = 200ms`（QPC）内发生过外层 `Present1` 活动，或距离上次成功 `common-before` 未超过 `200ms`。
- Player 侧（`PlayerHostPresent.cpp`）：Player 只有一个主窗口交换链，正常 Present 时三个字段如实反映 `bridge` 状态（Player 无候选重绑逻辑，除非其自身也存在固定 HWND 失效路径则只实现健康字段，不改 Player 竞选语义）。
- 托管声明放在 `Runtime/NativeRR.cs` 的 `NativeRREditorHost`（该类已按 `UNITY_EDITOR_WIN` 自动映射 `GlxDLSSRREditorHost` / `GlxDLSSRR`），供 `DlssSRHostBackend` 直接调用。若现有导出签名枚举测试（如 `PlayerJointContractTests`、`RuntimeW1Tests`）覆盖导出表或签名校验，同步登记该新导出。

### 2.2 `BF-TOKEN-01` SR 原生 frame index 唯一分配

1. `Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/RenderPass/DLSSPass.StreamlineSR.cs:448` 构造 `StreamlineSRDeclaration` 时，`sdkFrameIndex` 参数改为传 `0u`，不再传 `Time.frameCount`。
2. 原生侧复用 `GlxDLSSSR.cpp:978-982` 已有分支：`f.frame.sdkFrameIndex == 0` 时取 `index = h.nextFrameIndex++`（每次 render thread 实际执行 frame event 时单调递增，溢出保护既有）。随后 `slGetNewFrameToken(&token, &index)` 每次获得唯一 `index`，第 989 行 `*token == index` 校验保持通过，`slSetConstants` 面对的 `frame` 数值每次递增，从机制上杜绝同一 `(frame, viewportId)` 写入不同 `common` constants。
3. `SrFrameSnapshot.SdkFrameIndex` 字段及 `SrFrameV1.sdkFrameIndex` ABI 保留不删不改布局（满足 `BF-GOV-01` 非目标与 ABI 兼容）；`sdkFrameIndex` 显式传非零的测试/合成路径仍按原值使用。`SrFrameRules.Validate` 与 `validateFrame` 均不禁止 `sdkFrameIndex == 0`，无需修改校验器。
4. 不用 `frameId` 低 32 位替代 `0`：原生 `h.nextFrameIndex` 保证严格 +1 连续，避免溢出/跳号，并且无需改 ABI 结构。

### 2.3 `BF-RETIRE-01` 停止接单与退役正交化及后端移除条件

#### A. `DlssSRHostSubmission`（`Runtime/DlssSRHostSubmission.cs`）

1. **`m_Stopped` 只表示“停止接单（intake stopped）”**，不再阻止正常退役：
   - `TryPrepare` 在 `m_Stopped` 时返回 `Reject(frame.FrameId, SrApiResult.Unavailable)`（停止新批次准备，不重复产生 `InvalidState` Fault）。
   - `SubmitGraphFrame` 在 `m_Stopped` 时返回 `Reject(frame.FrameId, SrApiResult.Unavailable)`；`TryRecord`/`TryExecuteHandoff`/`TryCancelUnhanded` 已通过 `Accepting`（含 `!m_Stopped`）拒绝新操作。
2. **`PollRetirement` 入口条件修订**：
   - 保留 `m_ReleaseAcked` 幂等返回 `Ok`、`m_AdvancingRetirement || m_FrameHandoff` 返回 `Busy`、`m_Retirement == null` 返回 `Unavailable`。
   - 仅当 `m_Disposed` 为真时才按既有逻辑返回 `m_RetirementResult == Ok ? InvalidState : m_RetirementResult`（保留显式外部 `Dispose` 中断未决退役的隔离语义，兼容既有测试 `DisposingDuringPendingReleaseQuarantinesWithoutAcceptingLateReceipt`）。
   - 若 `m_RetirementResult` 已经是非 `Ok` 且非 `Pending`/`Busy` 的终态失败（`FaultRetirement` 已记录），保持幂等返回该 `m_RetirementResult`，不重发 release（兼容 `FailedRetirementNeverResendsReleaseOrRepeatsHostDestruction` 与 `RetirementTimeoutQuarantines...` 测试契约）。
   - **删除 `m_Stopped` 导致的提前返回**：`m_Stopped == true` 但 `!m_Disposed` 时照常初始化 `m_RetirementClock` 并执行 `AdvanceRetirement()`。
3. **`AdvanceRetirement` 内部 `m_Stopped` 检查同步修正**：第 485、489、569 行等处的 `if (m_Stopped || m_Disposed) return FaultRetirement(InvalidState)` 改为只检查 `m_Disposed`，保证 `m_Stopped` 状态下 release receipt 返回后仍能完成 `m_PollHostResourcesReleased()`（释放自有 RT）与 `Acknowledge` 并置 `m_ReleaseAcked = true`。
4. 并发多 viewport 退役时，原生 `h.release` 单例限制已由 `glx_sr_prepare_release_v1` 返回 `Pending` 和 `AdvanceRetirement` 第 464 行对 `Pending`/`Busy` 返回 `SrApiResult.Pending` 正确处理，自然串行排队，无需在托管层新增跨 entry 锁。

#### B. `DlssSRHostBackend.Pump`（`Runtime/DlssSRPlayerHost.cs`）

1. 只有 `entry.Host.PollRetirement(...)` 返回 `SrApiResult.Ok`（即 release receipt、GPU fence 完成、自有纹理释放、ACK 全部完成）时才允许调用 `Remove(entry)`。
2. 返回 `Pending` 或 `Busy` 时保留 entry，后续帧继续泵。
3. 返回其它错误状态（真实退役失败，例如 fence 超时 `RetirementTimedOut`、回执校验失败、ACK 失败、`DeviceLost`）时：
   - **禁止调用 `Remove(entry)`**，不得销毁托管对象或从字典删除；entry 保留在 `m_Entries` 中，`entry.Host` 因 `FaultRetirement` 已置 `m_Stopped` 且 `m_RetirementResult` 已缓存，后续 `PollRetirement` 幂等返回同一错误而不会重发 release。为此在 `Pump` 对这类终态失败 entry 标记 `entry.RetireFaulted = true` 后跳过重复调用 `PollRetirement`（避免无意义每帧空转），但**绝不从字典移除、绝不释放/覆盖原生所有权**。
   - 同时将会话标记为退役不可验证故障（见 `BF-FAULT-01` 的 `RetirementFaulted` 会话级收口）：停止 backend 新准入（`m_Closing` 或专用终态标记，保留原生未 ACK 状态供后续诊断），使后续 close 按真实失败进入隔离契约，而不是像原实现那样假装 entry 已消失再卡在 close。
   - 该路径只服务于**真实 GPU fence/退役协议失败**；普通 SR `InvalidArgument` 求值拒绝在 `BF-RETIRE-01` 下会正常走完 release 与 ACK，永远不会进入 `RetireFaulted`。
4. `entry.Host.PollRetirement` 抛异常时同样不得静默 `Remove(entry)`：记录日志、标记 `RetireFaulted = true` 并停止新准入。

### 2.4 `BF-FAULT-01` SR 故障分级与单 viewport 故障恢复

1. **会话级致命错误（置 `m_RuntimeFaulted = true`）仅限以下两类**：
   - `outcome.Failure == SrApiResult.DeviceLost`；
   - handoff 不可证明的故障：`outcome.Outcome == SrOutcome.Faulted && outcome.Handoff == SrHandoff.Unknown`（含原生交接状态矛盾导致的 `InvalidState` Unknown 路径）。
   发生会话级致命错误时按既有契约停止新准入并触发宿主清理隔离。
2. **viewport 级可退役求值失败（不置 `m_RuntimeFaulted`）**：当 `outcome.Outcome == SrOutcome.Faulted` 但 handoff 为已证明的 `SrHandoff.Handed`（典型为 `InvalidArgument`、`InvalidState`、`SdkError` 等单帧 evaluate/常量/标签失败）时：
   - `SubmitGraphFrame`/`SubmitFrame` 原样返回该 `outcome`，HDRP 本帧按既有 `ClassifyStreamlineSROutcome` 回退 Classic。
   - 将该 entry 标记 `entry.Retiring = true`（其内部已停止接单），由 `Pump()` 按 `BF-RETIRE-01` 完成原生 `freeResources`、GPU fence 与 ACK 后 `Remove(entry)`。
   - 旧 entry `Retiring` 未移除期间，`TryGetWritableViewport` 维持既有返回 `false` 行为；移除后同一相机再次请求时自动在 `glx_sr_reserve_viewport_v1` 分配的新 `viewportId` 上创建全新 entry，**无需重启 SR 逻辑会话或 joint Streamline 会话即可恢复 SR 出帧**。
3. **presentCommon 心跳门控（只拒绝、不熔断）**：`DlssSRHostBackend` 在 `TryGetWritableViewport` 以及 `SubmitFrame`/`SubmitGraphFrame` 入口通过 `NativeRREditorHost.glx_rr_present_common_health_v1` 查询健康状态（接口调用异常时视为不健康，不抛出破坏 RenderGraph）：
   - 不健康时不新建 viewport、不提交新 SR native frame，`TryGetWritableViewport` 返回 `false` 或 `Submit*` 返回 `Reject(frame.FrameId, SrApiResult.Unavailable)`（`SrOutcome.Rejected` 非 `Faulted`），HDRP 自然回退 Classic。
   - 心跳不健康本身**不置** `m_RuntimeFaulted`；健康恢复（`BF-PRESENT-01` 重绑到新活跃交换链、presentCommon 继续推进）后，无需人工干预即可继续创建/复用 SR viewport 出帧。
   - 既有已提交在途 batch 的轮询（`m_PendingGraphBatch`）与退役泵不受心跳门控阻塞，必须继续推进到完成，避免“暂停提交顺带冻结退役”。
4. `Capability`/`Available` 保持现有会话级语义（`!m_Disposed && !m_Closing && !m_RuntimeFaulted && m_Availability == Available`），不把瞬时心跳不健康写进 `Capability.Availability = Unavailable` 而触发上层额外拒绝日志风暴；心跳门控集中放在 `TryGetWritableViewport` 与 `Submit*` 入口。

### 2.5 `BF-CLOSE-01` 会话关闭、退出与跨域收口不变量

1. 原生 `glx_sr_prepare_close_v1` 的 `!v.acked -> GLX_SR_PENDING`、`h.release.active -> GLX_SR_PENDING` 以及 `close` 回执的 GPU fence 校验全部**原样保留**，不新增跳过 ACK 或放宽 fence 的旁路。
2. 正常退 Play（`ExitingPlayMode` → `RequestStop`）和 Editor Quit（`wantsToQuit`）路径不改会话骨架：`RequestStop` 先 `MarkClosing()` 阻止新准入，再由 `Shutdown` 泵完所有正常退役 entry，随后走既有 `prepare_close → close render event → close receipt fence` 关闭 SR 逻辑会话，保留 joint Streamline 会话驻留。
3. `BF-RETIRE-01` + `BF-FAULT-01` 保证普通 SR 求值故障留下的 viewport 要么已被正常 ACK 移除、要么正在正常退役，不再产生“已从字典移除但原生永未 ACK”的孤儿 view，从根本上消除 `prepare_close` 20s 超时 → `QuarantinedKey` 永久隔离 → `BlocksRrHost` 锁死重进 Play 的链条。
4. `SessionState` 键名（`Glx.DLSSRR.SrRetirementUnverified`、`Glx.DLSSSR.UnitySessionReserved`）与跨域孤儿清理 `CleanupOrphanedNativeSession` 入口保持不变；跨域孤儿清理继续复用 `DlssSRHostBackend.Shutdown`，自动受益于修复后的完整退役路径。
5. 只有在真实 GPU fence/退役失败导致 `Shutdown` 超时时才允许置隔离键；隔离语义（重启 Editor）符合上游安全契约，不作为普通 SR 拒绝的默认归宿。

### 2.6 `BF-TEST-01` 测试适配与新增回归要求

1. **原生离线/CTest 回归**：
   - 将 `EditorHostPresent` 的目标重绑判定（给定当前绑定 `(identity, hwnd, thread, lastCommonQpc)`、候选 `(identity, hwnd, thread, firstSeen/lastSeen/presents)` 与当前 QPC 时间，决定是否允许重选）抽成不依赖 Win32 句柄的纯状态辅助函数/结构，放在 `EditorHostPresent.cpp` 匿名命名空间或内部头中并在原生测试中直接覆盖：未超时且目标仍在活动不重选；目标超时且候选达 32 次活跃门槛时重选；同一目标不重复重选；切换后 `frames` 不清零、目标非空。
   - 若该纯函数放入独立轻量测试 TU 或现有 `GlxSRB1Tests.cpp`/`GlxRRN2Tests.cpp` 可链接的位置，按现有 CMake 目标结构选择最小改动方式，不新增臃肿测试框架。
   - 既有原生 CTest（Release 下已验证的 14 项组合）必须全部通过。
2. **托管 EditMode 回归（`Tests/EditMode/SR/SrHostSubmissionTests.cs` 及新增 SR 测试）**：
   - 新增：`m_Stopped`（模拟已停止接单但 handoff 已证明 `Handed` 且 recorded）后 `PollRetirement` 能走完 `Begin → Release → Receipt → host-release → ACK` 并返回 `Ok`；返回 `Ok` 前 `PollRetirement` 不释放自有纹理。
   - 保留并通过既有安全用例：显式 `Dispose` 中断未决 release 不 ACK（`DisposingDuringPendingRelease...`）、ACK 失败幂等不重发（`FailedRetirementNeverResends...`）、超时 quarantine 不 ACK（`RetirementTimeoutQuarantines...`）、非法回执不释放不 ACK（`InvalidRetirementReceipt...`）。
   - 新增 `DlssSRHostBackend` 级用例（可用测试接缝/现有 internal 构造或 fake retirement 注入）：`SubmitGraphFrame`/`SubmitFrame` 返回 `InvalidArgument` Faulted（Handoff=Handed）时不置会话级 `m_RuntimeFaulted`、entry 标记 Retiring，`Pump` 完成退役后移除 entry，随后可创建新 `viewportId` 的 viewport；`DeviceLost` 或 `Handoff=Unknown` 才置 `m_RuntimeFaulted`。
   - 新增 presentCommon 心跳不健康时 `Submit*` 返回 `Rejected` 而非 `Faulted`、不触发 `m_RuntimeFaulted` 的用例（健康检查委托注入以便离线测试，默认走 `NativeRREditorHost` 原生查询）。
3. **HDRP 侧断言核对**：如 `DLSSPassRegressionTests` 或 `DlssResolutionPlayModeTests` 有断言 `declaration.sdkFrameIndex == Time.frameCount` 的硬编码预期，按 `BF-TOKEN-01` 更新为断言传入 `0`（或原生分配唯一 index 的非回归断言）。
4. 所有触碰 `internal` 的临时验收脚本若需编写，放在插件 `Editor` 目录下并在验收完成后删除，不留探针文件进提交。

---

## 3. `BF-VER-01` 验证矩阵、实跑验收标准与证据归档

### 3.1 验证矩阵

| 门 | 范围 | 通过判据 |
|---|---|---|
| G0 环境与资产基线门 | 确认无 `Unity.exe` 占用原生 DLL（实跑 Editor 验收前再关批处理实例）；记录 Owner 未提交 6 个资产的 CRLF 归一哈希基线 | 基线清单落盘到临时目录；测试后所有非本轮预期改动文件逐字节（行尾归一后）等于基线，或恢复原备份 |
| G1 原生构建与 CTest | VS 2022 内置 CMake；`GLX_RR_BUILD_N1`/`UNITY_HOST`/`PLAYER_DEV_HOST`/`EDITOR_DEV_HOST` 四个开关 ON，含 `N2`/`N3`/`WARP`/`SR_B1` 测试开关，Release 构建双 DLL 与测试目标 | 构建 0 error；`ctest -C Release` 全量通过（既有 14 项 + 新增项全绿）；新导出在 `GlxDLSSRREditorHost.dll` 与 `GlxDLSSRR.dll` 均存在；两份 Release DLL 安装至 `Assets/Plugins/Glx.DLSSRR/x86_64`（及 Player 对应目录，按现有打包/安装约定）且源/目标 `sha256sum` 一致 |
| G2 托管编译与 EditMode 定向回归 | `SR` 提交/退役/租约/故障分级相关 EditMode 测试、HDRP SR pass 相关测试、导出签名相关契约测试 | 新增用例全过；无新增失败（既有已知基线差异单独核对说明，不隐瞒）；测试 XML 归档至 `PLAN/09-DLSS_RR_BugFixed_01/evidence/` 对应子目录 |
| G3 非批处理图形 Editor 实跑（核心门） | 用真实 Unity Editor 图形会话（非 `-batchmode` 且不以 `camera.Render` 替代真实 GameView 渲染）走 Owner 原始复现步骤，并扩展到多轮与 RR/SR 组合 | 见 §3.2 逐项实跑判据 |

### 3.2 G3 真机实跑判据（全部满足才算 PASS）

1. **基线确认**：进 Play，SR 正常注册并实际出 SR 结果（`Editor SR session opened`、`Editor SR host registered`，无持续 Classic fallback 警告）。
2. **全屏切换不伤 presentCommon**：双击 Game 窗口最大化/进入全屏，再双击复原，连续往返 **3 次**：
   - 每次切换后 `presentCommon` 心跳持续推进：`glx_rr_present_common_health_v1` 的 `outFrames` 在切换前后持续增长，`outHealthy == 1`；`Dxgi.csv`（或诊断计数）显示 `common-before` 切换到了当前活跃交换链而非永久停在某一条旧交换链上。
   - `sl.log` 中**不出现** `Streamline presentCommon() was not observed`（本轮切换窗口内）与 `Setting different 'common' constants multiple times`；`Editor.log` 不出现 `SR runtime faulted`、`SR viewport retirement failed`、`RetirementFaulted`。
   - 切换完成后 SR 恢复实际求值出帧（而非停在 Classic）。
3. **故障注入级自恢复（EditMode 已单测，实跑可借健康门观察）**：在切换过程中出现的瞬时尺寸变化只引起 Classic 过渡帧或 viewport 重建，不引起整个 SR backend 永久不可用。
4. **退出 Play 再进 Play（至少 2 轮）**：正常退出 Play 时 SR 逻辑会话 close 完成，无 `SR session close preparation timed out`、无 `SR Editor host shutdown failed`、无新增 `SrRetirementUnverified` 隔离；再次进入 Play 后 SR 自动重新启动并正常出帧，`NoAdmittedBackend` 只在宿主尚未完成启动的过渡帧出现且随后消失。
5. **RR/SR 共存与热切换不回归**：如管线资产支持，验证切到 RR（或开 `allowDLSSRayReconstruction` 路径）不被残留 SR 退役栅栏阻塞（`BlocksRrHost` 在 SR 关闭后不残留）；再切回 SR 或 Classic 正常。
6. **Quit 不卡死**：在 Play 中 SR 正常工作及切换全屏复原后直接发起 Editor Quit，`OnWantsToQuit` 收尾路径在合理时间内完成并退出进程（进程消失、日志收尾完成、`Dxgi.csv` 最后一行完整不以半行截断），无强制结束进程需求。
7. **工作区清洁核对**：Owner 原有 6 个未提交资产保持原内容（行尾归一后与基线一致），测试产生的临时资产、临时探针脚本全部清理，最终提交只包含本轮代码、原生产物、测试与验收证据文件（与文档分开 commit）。

### 3.3 证据归档

- 验收证据统一放在 `PLAN/09-DLSS_RR_BugFixed_01/evidence/` 下按轮次/阶段命名的子目录（如 `g1-native`、`g2-editmode`、`g3-editor-run`）：测试 XML、CTest 输出、实跑摘要 `Summary.md`（引用各契约 ID 与三态判定）及必要的日志副本。
- `*.log` 受 `Custom_HDRP/.gitignore` 第 13 行忽略规则影响，需要入库的证据日志用 `git add -f` 显式暂存；不暂存无关 Temp 文件。

---

## 4. `BF-TASK-01` 实施文件清单与提交拆分方案

### 4.1 预期改动文件

| 类别 | 文件 | 对应契约与改动要点 |
|---|---|---|
| 原生 Present 桥 | `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native/EditorHostPresent.cpp` | `BF-PRESENT-01`：活跃候选跟踪、`SwitchIdleMs` 原子重绑、最近 `common-before` QPC 与 `health` 查询实现；`resetWitness` 重置新增字段 |
| 原生 Player 桥健康实现 | `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native/PlayerHostPresent.cpp` | `BF-PRESENT-01`：在 `namespace editorPresent` 内提供同名 `health` 查询，不改变 Player 现有绑定语义 |
| 原生导出声明与入口 | `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native/GlxDLSSRR.h`、`GlxDLSSRR.cpp` | `BF-PRESENT-01`：声明并导出 `glx_rr_present_common_health_v1`，双 DLL 可见（注意宏包裹范围须覆盖两种产物） |
| 原生离线测试 | `Native` 下既有测试 TU / CMake 目标（按最小改动接入） | `BF-TEST-01`、`BF-VER-01`：重绑纯函数判定回归 |
| 原生二进制产物 | `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/` 下 `GlxDLSSRREditorHost.dll`、`GlxDLSSRR.dll` 及构建流程要求同步更新的正式产物 | `BF-GOV-01`：构建源与目标 sha256 一致 |
| SR 托管提交与后端 | `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Runtime/DlssSRHostSubmission.cs`、`DlssSRPlayerHost.cs`、`NativeRR.cs` | `BF-RETIRE-01`、`BF-FAULT-01`、`BF-PRESENT-01`：退役正交化、`Ok` 才移除、故障分级、心跳门控与 `NativeRREditorHost` DllImport |
| HDRP SR token 来源 | `Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/RenderPass/DLSSPass.StreamlineSR.cs` | `BF-TOKEN-01`：声明的 `sdkFrameIndex` 改传 `0u` |
| 托管测试 | `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Tests/EditMode/SR/` 下相关测试、HDRP `DLSSPassRegressionTests.cs`（若含旧断言） | `BF-TEST-01`：新增故障恢复/退役用例，修正过期 `sdkFrameIndex` 断言 |

### 4.2 提交拆分（均本地提交、不推送）

1. **本次先行提交（设计文档 + 原始证据）**：仅 `PLAN/09-DLSS_RR_BugFixed_01/docs/DESIGN.md` 与 `PLAN/09-DLSS_RR_BugFixed_01/evidence/2026123101/`（`Editor.log` 用 `-f` 暂存），提交类型 `docs(dlss-rr)`。不触碰 Owner 的 6 个未提交资产。
2. **后续代码提交（验收通过后，按问题边界拆分）**：
   - `fix(dlss-rr): rebind editor present hook across active swapchains`：`BF-PRESENT-01`（原生 Present 桥、双 DLL 健康导出、原生测试、更新后的原生 DLL 与对应托管声明/接入）。
   - `fix(dlss): assign unique native SR frame tokens and retire faulted viewports`：`BF-TOKEN-01`、`BF-RETIRE-01`、`BF-FAULT-01`、`BF-CLOSE-01`（托管提交/后端状态机、HDRP `sdkFrameIndex=0`、EditMode 测试与必要断言适配）。
   - 若实际改动耦合导致某两个契约无法独立编译通过，可在保证每次提交都可编译的前提下合并为单次 `fix(dlss-rr)` 提交并在提交说明中列出覆盖的契约 ID；PLAN 文档不在代码 commit 中混装（验收证据需更新文档状态时也只以追加验证记录或独立 docs commit 处理，不回头篡改已冻结的问题与根因契约）。

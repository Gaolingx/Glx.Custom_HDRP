# 08 · DLSS-RR 宿主多 Flight 流水线与冗余防御清理 — 设计契约

- 文档状态：实施基线终稿（设计契约冻结，作为本轮代码实施与验收的唯一契约定义；实施完成后代码基线以实际代码提交号为准）
- 代码基线：仓库 `E:\GitHub\Glx.Custom_HDRP`，分支 `main`，实施前基线提交 `307005e`。
- 总原则：**Editor 与 Player 的 User 档 RR 生产宿主改为有限窗口多 flight 流水线**——帧 N 在 GPU 上执行 RR 求值的同时，CPU 正常渲染帧 N+1 的场景到同一组持久 lease 输入纹理，禁止以跳过主相机渲染的方式等待回执；同步清理因单帧串行假设而存在的多层重复拒绝、重复校验与状态中转字段。资源生命周期（初始化、持有、退役、销毁顺序）不变量作为唯一安全底线保留。
- 上游冻结契约：`PLAN/02-DLSS_RR-Integration/docs/DESIGN.md`、`PLAN/03-DLSS_SR-Integration/docs/DESIGN.md`、`PLAN/04-DLSS_Plugin_Clean/DESIGN.md`、`PLAN/05-DLSS_Resolution_Panel/docs/DESIGN.md`、`PLAN/06-DLSS_RR_Debug_Panel_Removal/docs/DESIGN.md`、`PLAN/07-DLSS_RR_Editor_Host_Slim/docs/DESIGN.md`（**07 DESIGN**）及历史验证脚本均**只读不改**，仅通过 §0.2 登记有限覆盖。
- 触发输入：Owner 确认“回执没到就不画场景”导致 GameView Stats 出现 1 batch / 0 shadow casters 配 482 FPS 的假指标，要求改为多 flight 双缓冲流水线，并顺带清理多余/重复的防御性代码（资源生命周期与初始化销毁流程合理后属于冗余的部分），先落本文档并单独提交，再开始改代码。

---

## 0. 治理、范围与契约索引

### 0.1 文档纪律（`MF-GOV-01`）

1. 本文所有 `MF-*` 契约（含窗口深度、槽位容量、超时数值等常量）只在此集中定义一次；其他章节、代码注释与提交说明只按契约 ID 引用，不复述定义。下游章节引用数值时必须写“按 `MF-WIN-01` 的窗口参数”，不再重复数值字面量。
2. 交付顺序固定：本文档先单独以 `docs(dlss-rr):` 提交（只含本文文件）；随后按本文实施代码、测试与重编原生 DLL 安装，自行完成全部验收；全部验收达成后才将代码、测试与重编 DLL 合并为**一个**代码提交，不推送。验收前禁止提交代码，也不设置中间代码检查点提交。
3. 验证结论不回填本文档（保持本文一次成稿、无版本迭代痕迹），实测统计与证据路径写入代码提交说明和交付说明。
4. `DlssRREditorHostRuntime` 的 11 个公开静态属性（07 DESIGN `HS-SURF-01`）与 3 个 `Ray Reconstruction` 菜单保持不变；跨域恢复的 SessionState 键名、`RrHostRetirementFence` 接口与 `GlxRREditorHostRetirementSnapshotV1` 结构体二进制布局保持不变。
5. 批处理与图形化实跑前记录工作区资产基线（SHA256 / 归一行尾比对），运行后核对并清理测试临时资产与非本轮资产改写；提交前 `git status` 只包含 §4 清单内文件，临时验收驱动脚本及其 `.meta` 用完即删、不入库。

### 0.2 上游覆盖登记（仅以下条目；其余上游契约原样生效）

| 覆盖项 | 上游出处 | 本文修订 | 保留 |
|---|---|---|---|
| 回执等待期跳过 Game 相机渲染（`DeferPipelineRender` 与 `HDRenderPipeline` 跳过相机分支） | 07 DESIGN 代码注释对应的现行实现（`HDRenderPipeline.cs` 相机循环分支）及 `DlssRRPlayerHost` 同型逻辑 | `MF-HOST-01` / `MF-HDRP-01`：彻底移除 `DeferPipelineRender` 回调与跳过逻辑，改为 `MF-WIN-01` 的在途窗口与准入背压 | 非 RR 路径相机循环行为不变；布局变更原地退役重建、保留 SDK 会话 |
| 单帧 `executionArmed` 串行准入、一次只追一张在途票据的 `ExecuteSegment` 节奏与 `unsubmittedRetries` 降级 | 07 DESIGN `HS-INP-01` 第 3/4 条的运行中 pacing 部分 | `MF-HOST-01`：改为窗口内连续准入与非阻塞批量收割；删除 admission-rejected 计数重试与对应 `ClassicStandby` 绕行 | `HS-INP-01` 的 `InputLayoutKey` 四元组、有效布局变化置 `m_SegmentDirty` 原地重建、非法尺寸在 `ClassicFallback` 等待、注册超时非 Faulted 降级 `ClassicStandby` 的边界 |
| 后端单槽 `allocationHandoff` 代表全部执行状态、`IsPipelineFrameAdmitted` 仅匹配单帧、`handoffEntries` 差值核验 | 04 DESIGN 执行租约段落与现行 `DlssRREditorRegistrationBackend` 实现 | `MF-BACKEND-01`：User 档生产执行路径改为票据窗口队列；非管线调度探针路径与非 User stage 保持原逻辑 | 非 User stage（`AllocationOnly`、`FrameControl`、`BeforeEvaluate` 等）与探针回放的行为契约不变 |
| 原生 `userStage` 单 `userAdmitted` 预算槽、`editorAllocation` 单槽在途字段与 `frameReceiptRead` 串行门控 | 现行 `GlxDLSSRR.cpp` 实现 | `MF-NATIVE-01`：仅对 `userStage`（生产宿主 `ExecutionStage.User`）启用多 slot 与 admission 窗口；其余 stage 原路径保留 | 非 `userStage` 原生行为、所有原生导出函数签名与 `GlxRREditorHostRetirementSnapshotV1` ABI 不变 |

### 0.3 契约索引

| 契约 ID | 名称 | 章节 |
|---|---|---|
| `MF-GOV-01` | 文档纪律、提交顺序与边界治理 | §0.1 |
| `MF-AUDIT-01` | 单在途假设根因审计与清理边界判定 | §1 |
| `MF-WIN-01` | 在途窗口参数、背压与顺序不变量 | §2.1 |
| `MF-NATIVE-01` | 原生 `userStage` 多票据 slot、预算窗口与事件定位 | §2.2 |
| `MF-BACKEND-01` | C# 后端票据窗口队列、回执配对与租约退役接口 | §2.3 |
| `MF-HDRP-01` | HDRP 包单点准入判定与阶段化产物收敛 | §2.4 |
| `MF-HOST-01` | Editor / Player 宿主多 flight 循环、背压与退役收割 | §2.5 |
| `MF-CLEAN-01` | 冗余防御清理清单与保留的生命周期底线 | §2.6 |
| `MF-VER-01` | 验证矩阵与实测证据判据 | §3 |
| `MF-TASK-01` | 实施文件清单与提交边界 | §4 |
| `MF-DEC-01` | 已决事项记录 | §5 |

### 0.4 非目标

- 不修改 Present 观测桥（`EditorHostPresent.cpp` / `PlayerHostPresent.cpp` 的槽位归属、`presentCount` witness、`fault` 判定与 Nsight/PIX 互斥语义），也不引入链式 hook 兼容。
- 不改 `DLSSRRRuntimeService` 对外接口、SR 执行路径与 DLSS-SR 宿主；不改 RR 引导层生成 shader/coverage 内容 profile 认证规则（Decal/Custom Pass/折射/StackLit 等覆盖拒绝属内容认证契约，不属本轮清理对象）。
- 不改 Streamline SDK 版本、`eUseManualHooking` 契约与每帧 Present 簿记（`presentCommon` 调用链不动）。
- 不修改 02–07 历史文档、`PLAN/02-DLSS_RR-Integration/validation/Run-EditorHostControl.cs` 等位于 `PLAN/` 下的历史离线脚本（它们不参与 Unity 编译，也不属于本轮运行入口）。

---

## 1. `MF-AUDIT-01` 单在途假设根因审计与清理边界判定（基线 `307005e`）

### 1.1 假指标的完整成因链

开启 RR 后 GameView Stats 出现 `Batches=1 / SetPass=1 / Tris≈672 / Shadow casters=0 / CPU main≈2.1ms / FPS≈482`，根因不是渲染管线异常，而是四层串行锁叠加后的跳帧表现：

1. **管线直接跳过相机**（`HDRenderPipeline.cs:2412-2416` + `DlssRREditorHost.Session.cs:402-404` / `DlssRRPlayerHost.cs:426-427`）：当 `backend.ExecutionAwaitingReceipt == true` 时，`DeferPipelineRender` 为 true，相机循环 `continue`，场景剔除、阴影、GBuffer、光追、后处理全部不执行，只 Present 上一张旧图。Stats 采到的是这种空帧，因此批次数与三角形数塌到叠加层量级，CPU 帧时间缩到 ~2ms，平滑 FPS 虚高到 ~480。剩余 672 个三角形为文本/叠加层绘制。
2. **宿主单发武装锁**（`Session.cs:418-425, 459-466`）：`executionArmed` 一次只允许 admit 一帧，必须等 `TryFinishExecution` 完成单张票据后才重新置 true。
3. **C# 后端单槽在途字段**（`DlssRRDevelopmentProbe.cs:219-225, 249-250, 281, 322-324, 537-547, 609-636`）：`admittedFrame`/`executionTicket`/`allocationHandoff` 全局只有一份；`IsPipelineFrameAdmitted` 与 `WantsExecutionFrame` 只认 `frame == admittedFrame`；回执用 `allocationHandoffEntries - executionHandoffEntriesBefore == 1` 这类全局累加手数差值核验交接——多票据并发时该差值必然大于 1 而误抛异常。
4. **原生外层硬串行门控**（`GlxDLSSRR.cpp`）：
   - `EditorRunBudget` 的 `userStage` 只有单个 `userAdmitted`（1661-1669 行覆盖写入），`permitsFrame` 要求 `ordinal == frames`（1686 行）——只允许最新 admit 的一帧求值。
   - 全局唯一 `editorAllocation` 结构体（3119-3132 行）存放所有在途字段；`glx_rr_editor_host_prepare_execution` 在 4022 行硬编码 `if (!a.frameReceiptRead) return GLX_RR_E_PENDING;`——上一帧回执未被 CPU 读走前，原生拒绝 `host.submit` 下一帧。
   - 底层 `n4::GenerationHost` / `SubmissionRing`（2383-2406、1819 行起，ring capacity 16）本身已经支持多 ticket 入队、按 ticket `claimInOrder` 和按 ticket `evaluationReceipt`，且 `FrameWork` 每次提交独立 capture 纹理指针；**瓶颈在 `GenerationHost` 之上的 `editorAllocation` / `EditorRunBudget(userStage)` 单槽封装层**。

### 1.2 为什么单 lease 纹理可以直接跑多 flight（不需要多份纹理环）

- Unity HDRP 把每一帧的场景渲染、输入快照、RR evaluate、以及 `RRBeforePostPass` 内从 `d.output` 到 `postSource` 的拷贝（`RRGuideCapture.cs:1004-1025`）按固定顺序录进同一 D3D12 图形队列。**同一队列上的 GPU 命令严格按提交顺序执行**：帧 N+1 覆盖输入快照与清空 `output` 的命令，在 GPU 时间线上必然排在帧 N 的 RR evaluate 与 `postSource` blit 完成之后。因此复用同一 lease 的输入/输出/guide 纹理不存在跨帧 GPU WAR/RAW 覆盖问题。
- `RRGuideCapture` 每帧由 `BeginRRProductionCapture` 通过 `new RRGuideCapture(...)`（`RRGuideCapture.cs:297`）独立构造，`capture.beforePostAllocation`、`capture.executionFrame` 本身就是每帧实例字段，闭包内捕获当帧局部 `frame` 与 `exposureProof`，不存在跨帧闭包覆盖。
- Streamline tag 生命周期：原生 `recordEditorEvaluation`（`GlxDLSSRR.cpp:1774-1809`）每次按 `identity.frame` 取递增 FrameToken，evaluate 后在同一命令列表内立即 `clearEditorFrameTags` 清空 tag 并恢复 Unity 资源状态，单次 tag 作用域自包含；DLSS 内部时域历史缓冲由 SDK 按 viewport/frame token 自行管理。Present 簿记仍在每次真实 Present 时正常执行，SL 内部缓冲回收路径不变。

### 1.3 防御性代码的清理判定标准

- **冗余/重复防御（删）**：在合理的初始化、准入窗口、单队列顺序和退役收割设计下，不可能到达或与前级完全重复的检查；跨层重复手数/计数差值；多套方法同时表达同一个准入事实；为掩盖串行延迟而引入的跳帧、重试计数与绕行状态机；每次渲染事件重复做的 COM 设备一致性 `QueryInterface` 比对。
- **生命周期与边界底线（保留）**：初始化/注册未完成前不误提交；slot 只在 GPU fence 已完成且回执已交付后复用；RenderTexture 在 release fence 完成后销毁；在途票据全部清空后才释放 lease；设备丢失 / SDK 返回非成功 / `state() != 1` 等真实底层故障的停止路径；跨域恢复的幂等推进能力；内容 profile coverage 认证。

---

## 2. 重构契约

### 2.1 `MF-WIN-01` 在途窗口参数、背压与顺序不变量

以下常量是本轮唯一数值定义，其他章节与代码注释只引用 `MF-WIN-01`：

| 参数 | 取值 | 定义位置与含义 |
|---|---|---|
| 最大在途窗口深度 `MaxInFlight` | **2** | C# 常量 `DlssRREditorRegistrationBackend.MaxInFlight`，窗口并发上限的唯一计数阈值 |
| 原生执行 slot / admission ring 容量 `EditorExecutionSlotCount` | **4** | 原生 `editorExecSlots` 固定数组与 `EditorRunBudget` `userStage` admission 环形槽长度（大于窗口深度，吸收已完成待收割与槽位环形复用的瞬时错位） |
| 窗口满背压上限 `BackpressureTimeoutMs` | **100 ms** | 宿主 `AdmitPipelineFrame` 在窗口满时收割最老回执释放窗口的最长等待上限 |

不变量：

1. **单调 ordinal 与帧号**：同一后端会话内 admission ordinal 从 1 起严格 +1 递增；进入 admission 的 Unity `Time.frameCount` 严格递增（同一 Unity 帧号不得 admit 两次）。原生 `GenerationHost.submit` 已有的 `submitted.frameIndex <= lastFrame` 单调约束保持开启。
2. **窗口准入上限职责划分**：C# 后端以 `InFlightWindowCount`（含已 admit 待提交与已提交未收割回执的全部在途项）是否小于窗口深度作为在途窗口上限的唯一计数判定；原生 `EditorRunBudget` 的 `userStage` 预算只负责 ordinal/unityFrame 严格单调、ring 槽位防覆盖保护与单次消费校验，不另设可能与 C# 计数口径不一致的窗口上限。
3. **在途集合即唯一准入事实**：`IsPipelineFrameAdmitted(viewport, frame)`、`WantsExecutionFrame`（管线调度分支）与 `MatchesAllocation` 的执行分支，统一由后端的同一个在途窗口集合回答，不再各自比对分散的单值字段。
4. **GPU 顺序即执行顺序**：同一相机所有 RR evaluate 按 ordinal 顺序提交到 Unity 同一图形队列，回执完成顺序与提交顺序一致；C# 收割按 FIFO 检查队首未完成提交票据即可，不跨乱序跳查。
5. **不跳场景**：窗口未满时每帧正常 admit 并完整渲染走 RR；窗口满时按 `MF-HOST-01` 在准入点做短暂回执收割背压，背压超时兜底也不允许通过跳过相机来隐藏（本帧可自然回 Classic 路径渲染完整场景，但稳态验收不允许出现该兜底触发）。

### 2.2 `MF-NATIVE-01` 原生 `userStage` 多票据 slot、预算窗口与事件定位

#### A. `EditorRunBudget` 的 `userStage` 窗口化（其余 stage 零行为变化）

- `userAdmitted` 单槽改为固定容量环形 admission 记录（槽数取 `MF-WIN-01` 的 `EditorExecutionSlotCount`，索引 `(ordinal - 1) % EditorExecutionSlotCount`，每项记录 `ordinal`、unityFrame、viewport、`consumed`），另记录 `lastUserAdmittedUnityFrame` 初始为 0。
- `admitFrame` 的 `userStage` 分支：要求 `accepting`、`ordinal == frames + 1`、`rrViewport != 0`、`unityFrame > lastUserAdmittedUnityFrame`（严格递增，同一 Unity 帧号不可 admit 两次），且目标环形槽不存在 `unityFrame == 当前 unityFrame` 的未消费项（槽内来自更早 `unityFrame` 的残留项已被后续单调帧号自然淘汰，允许直接覆盖，不视为未消费占用）。通过后写入环形槽、更新 `lastUserAdmittedUnityFrame = unityFrame` 并 `++frames`。窗口并发上限由 C# `InFlightWindowCount` 统一控制（见 `MF-WIN-01`）。
- `permitsFrame` 与 `permitsEvaluate`（纯查询，不消费）：`userStage` 下改为在环形槽内按 `ordinal` 精确匹配未消费项并核对 `unityFrame`、`rrViewport`、`!beforeEvaluate`、`ticket > lastEvaluateTicket`（沿用原条件），不再要求 `ordinal == frames`。
- `evaluate`（`userStage` 分支）：复用同一环形槽匹配逻辑，命中后仅将该匹配项 `consumed = true`（不影响窗口内其他 ordinal 项），更新 `lastEvaluateTicket = ticket` 并 `++calls`。
- **非 `userStage` 分支（`DryRun` / `R5b` / `B2` / `BeforeEvaluate`）的代码路径与限制完全不动**，保证 `GlxRRN3Tests.cpp` 的 `editorRunBudget()` 与 `SdkWitness` 系列测试原有用例零修改通过。

#### B. 原生 `userStage` 逐帧执行 slot 池（复用 `editorAllocation` 仅作 lease 级共享状态）

- 保留 `editorAllocation` 作为 **lease 级共享与 Release/Bootstrap 状态**（持有 `handle`、`sdkViewport`、`release`、`releaseStarted`、`retiring`、`sdk` 状态等 lease 生命周期字段）。对非 `editorExecutionBudget.userOptIn()` 的路径（`AllocationOnly`、`FrameControl`、`BeforeEvaluate` 等）继续走原 `editorAllocation` 单槽流程，不改逻辑。
- 新增固定数组 `editorExecSlots`（长度与复用规则按 `MF-WIN-01`），元素类型 `EditorExecutionSlot` 包含一次执行所需的全部独立字段：`inUse`、`ordinal`、`frameIndex`、`tickets`（首帧 create/allocate 票据，后续帧为 0）、`evaluate`、`target`、`boundary`、`started`、`frameReceiptRead`、`infoQueueReported`、`sdkReset`、`bootstrapNullTags`、`stateRoundTripSlots`、`frameOutcome`、`sdk`（`Status`）、`list`（`ComPtr<ID3D12GraphicsCommandList>`）、`cancelled`（本 slot 取消态）。
- **slot 分配与释放**：
  - `prepare_execution` 在 `userOptIn()` 下：先检查会话/设备/注册匹配等生命周期前置；然后寻找可复用 slot（`!slot.inUse`，或 `slot.frameReceiptRead == true` 的可复用 slot——回执被读走时原生已确认 `completed >= boundary`，GPU 必然完成）；全部占用时返回 `GLX_RR_E_PENDING`（正常在 C# 窗口上限下不会触发）。选中新 slot 后清理其逐帧瞬时状态并写入新 `ordinal`、`frameIndex`；首次仍调 `host.prepareFirst`（写入 lease 级 `handle`），后续调 `host.submit`（沿用同一 lease `handle`），把本 slot 的 `create`/`allocate`/`evaluate` 票据记入 slot 本身，`a.tickets` 全局字段仅用于 lease bootstrap 记录或按首帧需要维护，不再作为后续帧票据来源。
  - `prepare_execution` **删除** `!a.frameReceiptRead` 串行门控，也**删除** `a.frameOutcome != GLX_RR_OUTCOME_SUCCESS` 拒绝后续帧的条件；`frameOutcome` 改为读各 slot 自己的 `frameOutcome`。
  - 导出函数 `glx_rr_editor_host_execution_result`、`glx_rr_editor_host_cancel_unhanded_execution`、`glx_rr_editor_host_stop_execution_intake`：在 `userOptIn()` 下统一通过一个 slot 定位辅助函数（按 `handle` + `evaluate` 在 `inUse` slots 中查找）取得目标 slot，不再各自重复拼 `evaluate != a.evaluate || ordinal != a.ordinal || frame != a.frameIndex` 的多字段长链比对；返回票据号与 `ordinal`/`frame` 直接取 slot 内记录，确保身份与回执一致。`execution_result` 在 fence 完成后置该 slot 的 `frameReceiptRead = true`（重复查询幂等返回相同结果），失败/取消分支同步清理本 slot 占用的列表引用。
  - `editorAllocationRenderEvent`：对 `r.frameExecution() && editorExecutionBudget.userOptIn()` 分支，按 `data`（batch 与 boundary 事件均以 `evaluate` ticket 作为 payload）定位 `inUse` slot，只读写该 slot：
    - `editorAllocationEvent`（batch）：定位 slot，记录其 `target` 并要求单调大于已记录的最大 batch target（lease 级 `lastBatchTarget` 跟踪，初始不小于 `r.target`）；设置 `started`、`list`，完成首帧 create/allocate（若 slot 票据非 0）与该 slot 的 `recordEditorFrame` 录制，`slot.sdk` / `slot.frameOutcome` 写入本 slot；slot 级失败标记本 slot `unsafe` 并返回失败结果给底层 ring `finish`（沿用 `recordEditorFrame` 返回值语义）。
    - `editorPostBoundaryEvent`（boundary）：定位 slot，要求 `slot.started && !slot.boundary`；记录 `boundary` 并 `slot.list.Reset()`。**删除 `list == slot.list.Get()` 判 `unsafe` 的同命令列表限制**（boundary 与 evaluate 在同一队列按序提交即可保证 fence 覆盖关系，无需强求不同 native command list）；`target` 非零且满足 fence 单调性要求。
  - `editorRecording`（`GlxDLSSRR.cpp:3192` 附近）：删除每次事件都执行的 `device`/`listDevice`/`queueDevice` 三次 `QueryInterface` 及设备指针交叉比对、`queue != h.queue.Get()` 等重复身份防御；保留 `CommandRecordingState` 取得 `state.commandList` 非空、`GetType() == D3D12_COMMAND_LIST_TYPE_DIRECT`、`GetNextFrameFenceValue()` 有效（非 0、非 `UINT64_MAX`）的最小录制必需检查，以及渲染线程与设备世代有效检查。
- **预算重复判定收敛**：`recordEditorFrame` 中构造 `EditorEvaluationApi` 的前置条件由 `permitsFrame(...)` 预检改为 `r.liveExecution() && !editorExecutionBudget.beforeEvaluateOnly()`（不再提前重复调用一次 `permitsFrame`）。`recordEditorEvaluation` 函数签名与其内部“单次 `permitsEvaluate` 纯检查 + 单次 `budget->evaluate` 消费”流程保持原样（兼容 `GlxRRN3Tests.cpp` 的 `SdkWitness` 测试），不在生产 `userStage` 路径内产生重复副作用。

#### C. 释放、代际结束与跨域恢复兼容

- `prepare_allocation_release`：`userOptIn()` 下判断“执行已全部收尾”改为检查 `editorExecSlots` 中所有 `inUse` slot 均已 `frameReceiptRead`（或已取消完成）且 lease fence `completed >= 所有 slot 的最大 boundary`（非 `MAX`），不再只看单个 `editorAllocationFence` 的最后 `a.boundary`；其余 `beginRetirement` / `host.destroy` / release fence 流程复用原路径。`allocation_release_receipt` 与 `ack_allocation_retired` 在 `editorRegistration = {}` / `editorAllocation = {}` 时一并清空 `editorExecSlots` 与 `lastBatchTarget`（含 `discard_unpublished_registration` 清理处）。
- `end_user_execution` 与 `glx_rr_editor_host_reset` 的 `editorLeaseBusy()` / `editorAllocation` 忙碌判断补充检查 `editorExecSlots` 是否仍有未完成 slot，避免代际退役未净时重置预算。
- `glx_rr_editor_host_retirement_snapshot_v1`：结构体与导出布局完全不变。lease 字段仍从 `editorAllocation` 读取；`allocTarget`/`allocBoundary`/`allocEvaluate` 和 `issueKind` 提示生成：优先在 `editorExecSlots` 中找一个仍需补发或补边界的活跃 slot（规则与原 `issueKind=3`/`6` 相同，按其 `evaluate` 作为 payload），找不到活跃 slot 待办时再沿用原 release/SDK 提示分支。恢复端 `IssueRecoveryHint` 每轮重查 snapshot 循环推进的特性保证多张未完成票据会依次被补齐，不增加 snapshot 字段。

### 2.3 `MF-BACKEND-01` C# 后端票据窗口队列、回执配对与租约退役接口

文件：`Runtime/DlssRRDevelopmentProbe.cs`（类 `DlssRREditorRegistrationBackend`）。

#### A. 删除与保留的接口面

- **删除 `DeferPipelineRender` 属性**（所有宿主、清理与 HDRP 引用同步删除，代码 0 残留）。
- 保留：`AdmitPipelineFrame`、`UsesPipelineScheduling`、`AdmitExecutionRender`、`TrySubmitExecution`、`TryFinishExecution`、`ExecutionAwaitingReceipt`、`ExecutionAwaitingReadbacks`、`MatchesAllocation`、`HasActiveRegistration`、`HoldsExecutionLease`、`OwnsExecutionViewport`（供 `HDCamera.RRExposureFenceWitness.AppliesTo` 与 `StageExecutionReset` 使用）、`RequiresExecutionReset`、`TrySubmitRelease`、`TryFinishRetirement` 等既有名称。
- 删除仅为单槽/计数差值服务的成员：`AllocationHandoffEntries` 属性、`allocationHandoffEntries` 字段、`executionHandoffEntriesBefore` 字段；`receipt.handoffEntries` 保留在返回元组签名中（避免元组解构变动），但不再由全局差值计算——User 窗口路径直接填写本票据的交接状态（已确认交接给 Unity 即为 1）。

#### B. User 档管线调度路径（`LiveExecution && UsesPipelineScheduling`）的数据模型

- 用单个有序集合 `inFlight`（`List<ExecutionTicket>`，元素数上限由 `MF-WIN-01` 的窗口参数约束，另留少量已 admit 未提交项与窗口同上限）管理所有在途帧票据。每个元素独立记录：`state`（`Admitted` / `Submitted`）、`ordinal`、`unityFrame`、`viewport`、`create`/`allocate`/`evaluate` 票据号、`handoffAccepted`（提交交接是否完成）、`preExposure`/`exposureScale`/`reset`、`submittedReset`。原 `allocationHandoff` 枚举字段只继续服务非管线调度的 allocation/frameControl/legacy 路径，不再作为 User 管线调度的唯一状态载体。
- **准入窗口计数**：`InFlightWindowCount`（公开只读属性，供宿主与测试判断窗口占用）= `inFlight` 中的元素总数（同时包含已 admit 未提交和已提交未收割两类，天然满足 `MF-WIN-01` 的窗口计数定义）。提供 `InFlightWindowFull`（`InFlightWindowCount >= MaxInFlight`）。
- `AdmitExecutionRender(ordinal, unityFrame, rrViewport)`：调用原生 `admit_execution_render` 后向 `inFlight` 追加 `Admitted` 项，同时更新 `admittedOrdinal/admittedFrame/admittedViewport` 作为最近准入记录（供 `WantsRegistrationFor` 首帧注册前判定与诊断）。另提供便捷方法 `AdmitNextPipelineFrame(uint unityFrame, uint viewport)` 内部用后端自维护的下一个 ordinal 调上述方法，消除宿主手数同步。
- `IsPipelineFrameAdmitted(viewport, frame)`：改为 `!executionStopped && inFlight 中存在 viewport 与 frame 匹配且 state == Admitted 的元素`（提交前的 preflight 阶段为 `Admitted`；同一帧 preflight 后 `MatchesAllocation` 经 `WantsExecutionFrame` 仍需命中未提交项，两者统一在 `inFlight` 中查“未提交”项）。补充：`SetupRRCandidate` 的 `admit` 回调返回后，preflight 在同一次相机渲染内紧接着发生，此时该项处于 `Admitted` 状态，因此 `IsPipelineFrameAdmitted` 与 `WantsExecutionFrame` 都应匹配 `Admitted`（未提交）项。
- `WantsExecutionFrame(viewport, frame)`：管线调度分支改为 `LiveExecution && registered && !executionStopped && !allocationCancelled && releaseTicket == 0 && viewport != 0 && inFlight 中存在匹配 (viewport, frame) 的 Admitted 项`；非管线调度分支保留原单槽判断。
- `OwnsAllocationLeaseWithoutCapture`：保留给非管线调度探针路径；管线调度路径在 `MF-HDRP-01` 中不再调用它。
- `MatchesAllocation(viewport, generation, frame)`：`key.viewportId` 与 `key.resourceGeneration` 匹配保留（lease 布局一致性底线），后半部分沿用 `WantsAllocationFrame(frame) || WantsExecutionFrame(viewport, frame)`（后者按上述管线分支走窗口集合）。

#### C. 提交、收割与 reset 状态推进

- `TrySubmitExecution(context, producers, frame)`（User 管线调度分支）：
  - 在 `inFlight` 中定位匹配 `(frame.ViewportId, frame.FrameIndex)` 的 `Admitted` 项；找不到则返回 `false`（未准入帧由 preflight/候选阶段已提前挡在 RR 之外）。
  - **删除入口 `RequiresExecutionReset && !frame.Constants.Reset` 的重复拒绝**（`StageRREditorBeforePost` 已经用 `editor.RequiresExecutionReset` 生成 `frame.Constants.Reset`，见 `RRGuideCapture.cs:180`）。`RequiresExecutionReset` 在管线调度路径下的判定改为 `handle == 0 || requestedReset != submittedReset`（`submittedReset` 仅在请求 `reset` 的执行票据成功提交进 native 后更新为当前 `requestedReset`，不再依赖 GPU 回执完成才清 pending，避免多 flight 下连续多帧重复 `reset` 清掉时域历史）。非管线调度路径保留原 `recordedReset` 逻辑。
  - 调 `glx_rr_editor_host_prepare_execution`；返回 `Pending`/`Unavailable` 时先把该 `Admitted` 项从 `inFlight` 移除再返回 `false`，使窗口不被未提交项占用；此时原生未 `host.submit` 任何新帧票据，故不占用原生 slot。
  - 成功后把 `create/allocate/evaluate` 等票据字段写入该 `inFlight` 元素，录 `producers` 与 `batch`（`batchEvent` + `boundaryEvent` 均以 `evaluate` 为 payload，保持原有两个事件顺序），`context.ExecuteCommandBuffer` 无异常完成后标记该项 `state = Submitted`、`handoffAccepted = true`，若有 reset 更新 `submittedReset`；异常分支沿用现有 `CancelUnhandedExecution` 清理并将该项移出 `inFlight`。
  - **未提交 `Admitted` 项的统一回收规则**：`SetupRRCandidate` 准入与当帧 `TrySubmitExecution` 在同一次主线程相机渲染内先后发生；若 preflight 中途未走 `Stage` 闭包导致该项在当帧结束后仍为 `Admitted`，则该帧永远不会再补交。因此：`AdmitExecutionRender` 准入新帧时先清除 `inFlight` 中所有 `state == Admitted && unityFrame < 本次 unityFrame` 的过期未提交项（释放 C# 窗口槽；原生对应 budget 槽按上述单调帧号覆盖规则自然淘汰）；`StopExecutionAdmission()` 在停止准入时清空 `inFlight` 中所有剩余 `state == Admitted` 未提交项（保证退役排空时 `inFlight` 中只剩 `Submitted` 待收割票据）。
- `TryFinishExecution(out receipt)`（User 管线调度分支）：
  - 取 `inFlight` 中队首第一个 `state == Submitted` 的元素（FIFO）；若不存在则返回 `false`。
  - 用该元素自己的票据字段调 `glx_rr_editor_host_execution_result`；`Pending` 返回 `false`；成功后从 `inFlight` 移除该元素（C# 列表移除即弹出，无需 `Fenced` 中间标记），更新 lease 级最近完成回执记录（`lastCompletedTarget = max(lastCompletedTarget, receipt.target)`、`executionBoundary = receipt.boundary`，同队列按序完成下 `receipt.boundary` 单调递增）。
  - **删除手数差值断言与重复交叉比对**：不再计算 `allocationHandoffEntries - executionHandoffEntriesBefore`，不再重复做 native 已保证的 `receipt.target == a.target` 等价断言；C# 仅做 `target != 0`、`completed >= boundary && completed != ulong.MaxValue` 的 fence 覆盖底线检查（与生命周期销毁安全直接相关），`handoffAccepted` 取该票据提交时的交接结果。
  - 更新 `recordedReset`（非管线调度兼容）并保留：若 `outcome != Success` 则将 `executionStopped = true`（底层 `GenerationHost::finish` 对非 Success 已执行 `stopIntake()`，本代 lease 生命周期已终止，必须退役）。
- `ExecutionAwaitingReceipt`：改为 `LiveExecution && inFlight 中存在 state == Submitted 的元素`（语义为“仍有已提交未收割回执的在途执行”）；`ExecutionAwaitingReadbacks` 在非探针路径恒为 false 的语义保持不变（`editor.LiveExecution` 生产路径 `ExecutionReadback` 为 null）。

#### D. 释放接口守卫调整

- `TrySubmitRelease()`：`allocationHandoff != AllocationHandoff.Fenced` 的单槽守卫在非 User 路径保留；在 User 管线调度路径改为 `inFlight.Count == 0`（窗口内所有票据均已完成并收割回执，`ExecutionAwaitingReceipt == false` 且无残留 `Admitted` 项）才允许提交 release。
- `TryFinishRetirement(...)`：保留 `releaseReceipt.lastWorkTarget != 0`、`releaseTarget > lastWorkTarget`、`releaseTarget > executionBoundary`、`completed >= releaseTarget` 与销毁/ACK 回调顺序不变；其中 `executionBoundary` 由所有已完成票据的最大 `boundary` 更新，确保 release fence 严格覆盖最后一笔执行。

### 2.4 `MF-HDRP-01` HDRP 包单点准入判定与阶段化产物收敛

文件：`Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.cs`、`HDRenderPipeline.RRDispatch.cs`、`RR/RRGuideCapture.cs`。

1. **删除相机跳过逻辑**：删除 `HDRenderPipeline.cs` 相机循环中的 `DeferPipelineRender` 注释与 `if (... DeferPipelineRender?.Invoke(camera) == true) continue;` 整段 `#if` 块（保留其余帧循环逻辑原样）。`SetupRRCandidate` 中 `AdmitPipelineFrame` 回调保持不变（`HDRenderPipeline.cs:1315` 的 `!admit(camera)` 返回 false 即不钉扎 RR 尺寸，自然走经典路径，不跳过渲染）。
2. **`FinalizeRRPreflight` 门控收敛**（`HDRenderPipeline.RRDispatch.cs:40-47`）：
   - 当 `editor != null` 时：若 `editor.UsesPipelineScheduling`，只查单一条件 `!editor.IsPipelineFrameAdmitted(viewportId, frameIndex)` 即 `return DlssRRActiveMode.Off`（不再叠加 `OwnsAllocationLeaseWithoutCapture` 与 `OwnsExecutionViewport` 两个重复条件）。
   - 若 `!editor.UsesPipelineScheduling`（非管线调度的探针/回放路径），保留原有 `OwnsAllocationLeaseWithoutCapture` 判定分支以维持探针租约保护。
   - 下方 `editor.MatchesAllocation(inputs.viewport.ViewportId, m_RREditorAllocationGeneration, inputs.frameIndex)` 分支（第 140 行）保持原结构，内部已经按窗口命中。
3. **消除 pipeline 级中转字段**：移除 `HDRenderPipeline` 上的 5 个暂存字段 `m_RREditorBeforePostAllocation`、`m_RREditorAllocationReadback`、`m_RREditorExecutionReadback`、`m_RREditorRequiredProducers`、`m_RREditorExposureProof`（及 `FinalizeRRPreflight` 开头对它们的清零重置）。改用一个私有结构体（如 `RREditorStageRequest`，字段含 `beforePost`、`allocationReadback`、`executionReadback`、`requiredProducers`、`exposureProof`）由 `StageRREditorBeforePost` 以 `out` 参数或返回值产出，经 `RRPreflight.Evaluate` 链路透传到 `PrepareRRProductionCapture` / `BeginRRProductionCapture`（以 `Func` 参数传递，不存到 `HDRenderPipeline` 实例字段上），直接赋给每帧独立的 `RRGuideCapture` 实例字段。
   - 为控制改动范围，`RRPreflight.Evaluate` 与 `PrepareRRProductionCapture` 的既有签名若被测试/反射按签名调用，则优先保留原参数列表、在 `FinalizeRRPreflight` 本地变量持有 `RREditorStageRequest` 并以**方法参数**传入 `PrepareRRProductionCapture`（增加可选参数或内部重载，避免改动 `RRPreflight.Evaluate` 签名；`RRCallsiteTests` 要求 `FinalizeRRPreflight` 内依次出现 `CreateRRViewport(`、`PrepareRRProductionCapture(`、`RRPreflight.Evaluate(` 的源码顺序不变，必须满足 `RRCallsiteTests.cs:38-43` 的字符串顺序断言）。
4. **`StageRREditorBeforePost` 内部精简**：
   - 保留 `lease != 0` 租约存在检查（提交必需）；布局匹配已由 `PrepareRRProductionCapture` 调用前的 `Layout(lease).Matches(layout)`（`RRGuideCapture.cs:134`）保证，`StageRREditorBeforePost` 中 `lease != m_RREditorAllocationLease` 的重复身份核对在 `m_RREditorAllocationLease` 为持久 lease 标识时收敛为直接用已登记的持久 lease（`m_RREditorAllocationLease != 0` 时以其为准），不再因重复交叉引用提前 `return false`。
   - 非管线调度回放路径的 `executionReadback`/`ReplayFreshInputVerified` 要求保留；管线调度生产路径本来 `UsesPipelineScheduling == true` 就不进入该分支。
   - 闭包内 `exposureProof.AuthorizesSubmission` 的曝光数值/fence 证明**保留原语义不删**（这是防止用错曝光数值的正确性底线），仅去掉闭包内部对 `witness.beforePostBound == null` 等已隐含在 `exposureProof` 内部字段中的重复前置判空冗余（`exposureProof` 非 null 且 `AuthorizesSubmission` 内部 `Matches` 自洽即可）。闭包内日志与回退行为保持：若曝光证明校验未过返回 false 走该帧空间 fallback 拷贝，不抛异常。

### 2.5 `MF-HOST-01` Editor / Player 宿主多 flight 循环、背压与退役收割

#### A. Editor `GameViewSession`（`Editor/DlssRREditorHost.Session.cs`）

1. `ExecuteSegment()` 不再设置 `backend.DeferPipelineRender`；`finally` 与 `DrainResources` 中原先清空 `DeferPipelineRender` 的语句同步删除。后端卸载前仍将 `AdmitPipelineFrame` 置为恒 false 防止退役间隙重新准入（07 `HS-LIFE-01` 保留项）。
2. `AdmitPipelineFrame` 委托重写为单一职责：
   - 非主相机、`m_SegmentDirty`、`s_StopReason != null`、非 Playing → 返回 `false`。
   - 输出像素尺寸偏离 `m_TargetWidth/Height` 或 `ReadInputKey()` 与段初始 `key` 不等 → 置 `m_SegmentDirty = true`、`backend.StopExecutionAdmission()`、返回 `false`（沿用 `HS-INP-01` 有效变更原地重建）。
   - `EditorApplication.isPaused` → 返回 `false`（本帧走经典路径不渲染 RR 新帧，不触发窗口写入）。
   - 同一 Unity 帧重复进入（`Time.frameCount <= lastAdmittedFrame`）→ 返回 `backend.IsPipelineFrameAdmitted((uint)rendered.GetInstanceID(), (uint)Time.frameCount)`（已准入返回 true，未准入返回 false）。
   - 若 `backend.InFlightWindowFull`（窗口深度按 `MF-WIN-01`）：执行**收割背压**——在最长不超过背压超时上限（按 `MF-WIN-01` 参数，用 `Stopwatch` 计时）的窗口内循环：调用 `backend.TryFinishExecution(out var receipt)` 收割队首已完成票据（复用下方统一的回执核验逻辑），若释放了窗口即跳出循环；未收割到则 `System.Threading.Thread.Sleep(1)` 后继续。若超过背压超时仍窗口满，返回 `false`（本帧自然走完整 Classic 场景渲染，不跳帧，并由宿主记录一次内部背压超时事件日志，便于验收暴露异常；稳态正常验收要求该日志 0 次）。
   - 窗口有空位后：`lastAdmittedFrame = Time.frameCount`，调用 `backend.AdmitNextPipelineFrame((uint)lastAdmittedFrame, unchecked((uint)m_CameraId))`（内部按后端 ordinal 自增并调原生 admit），返回 `true`。
3. **主循环去单发锁**：删除 `executionArmed` 变量、`while (executionArmed ...)` 内层等待、240 tick 单张回执轮询及 `unsubmittedTicks`/`unsubmittedRetries` 重试与 admission-rejected `ClassicStandby` 绕行块。`Running` 状态外层循环改为每个 Editor tick：
   - 非阻塞循环收割：`while (backend.TryFinishExecution(out var receipt))` → 对每张回执执行核验：`receipt.ordinal/frame/viewport` 必须与本次提交票据一致（后端 `TryFinishExecution` 已按该票据查询，宿主校验回执非默认且 `viewport` 正确）、`succeeded = outcome == Success && sdkResult == 0 && handoffAccepted`；若 `!succeeded` 调用 `Require(false, ...)` 走会话失败停止（native intake 已在非 Success 时停止，会话级停止属正确生命周期）；成功后更新 `m_LastTarget = Math.Max(m_LastTarget, receipt.target)`、`m_LastBoundary = receipt.boundary`、`++SuccessfulFrames`。
   - 若 `m_SegmentDirty` 或 `s_StopReason != null` → `yield break` 进入退役；否则 `EditorApplication.QueuePlayerLoopUpdate()` 并 `yield return null`。
   - 注册未完成阶段的等待（`TryFinishRegistration` 循环与 `ClassicStandby` 非致命降级）保留 `HS-INP-01` 原契约；注册未完成（`!m_RegistrationCompleted`）期间，`AdmitPipelineFrame` 在准入前额外要求 `backend.InFlightWindowCount == 0`（每个 Unity 帧至多 1 个未收割项，避免资源 lease 尚未 pin 住时堆积未提交项）。注册成功日志 `LogSegmentConfig` 与 `State = "Running"` 顺序不变。
4. **退役收割修复（关键）**：`DrainResources` 中原先 `if (backend.TryFinishExecution(out var final)) { ...; break; }` 收到一张即 `break` 的写法，改为**循环直到 `!backend.ExecutionAwaitingReceipt` 且 `backend.InFlightWindowCount == 0`**（在 `StopDeadlineSeconds` 预算内；每次循环持续调 `TryFinishExecution` 收割所有已完成项并更新 `m_LastTarget`/`m_LastBoundary`，未完成则 `yield return null` 并 `EditorApplication.QueuePlayerLoopUpdate()`）。清空所有在途票据后再进入 `TrySubmitRelease` → `TryFinishRetirement`，`lastWork == m_LastTarget` 与 `releaseTarget > m_LastBoundary && releaseCompleted >= releaseTarget` 断言继续成立。

#### B. Player 宿主（`Runtime/DlssRRPlayerHost.cs`）

- 移除 `backend.DeferPipelineRender` 赋值与清理置空，删除单发 `executionArmed` 串行等待循环与 `Defer` 相关注释。
- `AdmitPipelineFrame` 改为与 Editor 同构的窗口准入 + 满窗口收割背压（同样按 `MF-WIN-01` 窗口参数与超时上限，收割走统一回执处理函数；`Time.frameCount` 单调递增不重复 admit）；布局输出尺寸变化沿用 `Stop("output resolution changed")`。
- 主 `while` 循环每帧非阻塞批量收割所有 `TryFinishExecution` 返回的回执，逐张核验 `receipt.viewport` 与成功条件（保留原对失败帧 `service.ReportCameraState` 上报与 `lastSdkResult` 更新、首张日志 `Player RR first frame delivered`、`++successfulFrames`），更新 `lastTarget`/`lastBoundary`；窗口不再被主循环阻塞，场景每帧正常渲染并走 RR。
- `Cleanup()`：停止准入后同样**循环收割所有在途票据直到 `!backend.ExecutionAwaitingReceipt` 且 `InFlightWindowCount == 0`**（受现有 `ShutdownWaitSeconds` 上限保护），不得首张完成后 `break` 就 release；退役终验 `leaseRetirementVerified` 条件保持原意。

### 2.6 `MF-CLEAN-01` 冗余防御清理清单与保留的生命周期底线

本节为清理工作的唯一核对表；§2.2–§2.5 中的对应描述均引用本清单的执行结果，不另行扩张清理范围。

#### A. 明确删除/收敛的冗余与重复防御

| 编号 | 位置 | 清理内容 | 被清理的理由 |
|---|---|---|---|
| `C-1` | `HDRenderPipeline.cs` 相机循环；`DlssRREditorRegistrationBackend.DeferPipelineRender`；Editor/Player 宿主赋值点 | 整段跳过相机 `continue` 与 `DeferPipelineRender` 回调属性 | 用多 flight 流水线消除等待窗口，不再需要“保留上一帧旧图不画场景”的补偿机制 |
| `C-2` | `FinalizeRRPreflight`（`HDRenderPipeline.RRDispatch.cs:43-46`） | 管线调度路径下的 `OwnsAllocationLeaseWithoutCapture` 与 `OwnsExecutionViewport` 叠加拒绝，收敛为单次 `IsPipelineFrameAdmitted` | 同一事实被三个不同封装的单值比较重复判定，彼此容易因字段更新时机不同互相矛盾 |
| `C-3` | `DlssRRDevelopmentProbe.cs` `TryFinishExecution` 与字段区 | 删除 `allocationHandoffEntries`、`executionHandoffEntriesBefore`、`AllocationHandoffEntries` 及 `entries != 1` 差值断言；删除 `receipt.ordinal/frame` 对宿主局部手数的重复比对（以窗口内 FIFO 票据自身记录为准） | 跨票据共享计数器在多票据并发下必然失真；队列本身的先入先出顺序已保证配对 |
| `C-4` | `TrySubmitExecution` 入口（`DlssRRDevelopmentProbe.cs:529`） | 删除 `RequiresExecutionReset && !frame.Constants.Reset` 的二次拒绝；`RequiresExecutionReset` 按 `submittedReset` 推进 | `StageRREditorBeforePost` 已把 `RequiresExecutionReset` 写进 `frame.Constants.Reset`，再拒一次属同条件双重检查；原 `recordedReset` 等 GPU 回执才推进会在多 flight 下造成连续重复 reset |
| `C-5` | 原生 `glx_rr_editor_host_prepare_execution`（`GlxDLSSRR.cpp:4022-4023`） | 删除 `userStage` 路径的 `!a.frameReceiptRead` 与 `a.frameOutcome != SUCCESS` 门控 | 由 slot 只有在 `frameReceiptRead`（意味着 fence 已完成且回执已交付）后才可复用的生命周期保证替代 |
| `C-6` | 原生 `execution_result` / `cancel_unhanded_execution` / `stop_execution_intake` 等导出 | 收敛重复的 `evaluate/ordinal/frame` 多字段比对长链为单一按 `evaluate` ticket 查找 slot 的辅助函数 | 票据 id 在固定注册会话内唯一，一次查表已确定唯一 slot，反复比对同一对象字段属重复校验 |
| `C-7` | 原生 `editorAllocationRenderEvent` 的 post boundary 分支（`:3508`） | 删除 `list == slot.list.Get()`（同 native command list）判 `unsafe` 分支；`recordEditorFrame` 删除外层 `permitsFrame` 预检（`:3427`） | 同一队列按序提交已保证 fence 先后，跨 command list 不是正确性必需；预算许可已由后续 `permitsEvaluate`/`evaluate` 单点检查，外层预检为第三次重复查询 |
| `C-8` | 原生 `editorRecording`（`GlxDLSSRR.cpp:3192-3205`） | 删除每次渲染事件的三次 COM `QueryInterface` 及 device/queueDevice/listDevice 指针三方比对、`queue != h.queue.Get()` 重复比对 | 设备与队列在会话观察世代（`m_Generation`）初始化时已锁定；每次事件重复做 COM 查询是高开销的过度防御 |
| `C-9` | `HDRenderPipeline` 上 5 个 Editor 阶段化暂存字段及 `FinalizeRRPreflight` 开头清零块 | 改为局部 `RREditorStageRequest` 结构以参数直接传递 | 同一帧内先写实例字段再拷贝到 `RRGuideCapture` 纯属多余状态中转，局部参数传递无跨字段同步风险 |
| `C-10` | Editor `ExecuteSegment` 的 `executionArmed`、240 tick 单票等待、`unsubmittedTicks`/`unsubmittedRetries` 计数与 admission-rejected `ClassicStandby` 绕行 | 整体删除，改为窗口准入与非阻塞批量收割 | 未提交的空 tick 计数与重试降级是串行等待超时的补偿逻辑；多 flight 窗口内准入要么成功入队、要么自然回退单帧 Classic，不需要会话内空转计数状态机 |

#### B. 明确保留、不作为“防御代码”删除的底线

1. 会话前置与生命周期状态：`session.bound` / SDK start 完成 fence、`editorPresent::state() != 1`、设备世代匹配、`UnityEngine.FrameDebugger.enabled` 拒绝、`RrHostRetirementFence` 栅栏与 11 个公开属性退役核验。
2. 租约与布局一致：`lease != 0` 且布局匹配才复用持久 lease；布局变更（`InputLayoutKey` 或输出尺寸变化）走 `m_SegmentDirty` 原地退役重建，不在旧 lease 上硬跑不匹配的输入尺寸。
3. fence 与资源销毁顺序：slot 在 GPU fence 未完成前不可复用；release fence 未完成前不可销毁 RenderTexture；退役必须清空全部在途票据（`InFlightWindowCount == 0` 且 `ExecutionAwaitingReceipt == false`）后才允许 release/ack；`TryFinishRetirement` 的 `lastWork`/`releaseTarget`/`releaseBoundary` 覆盖关系断言保留。
4. 数值与内容正确性契约：曝光 `AuthorizesSubmission` 数值与 fence 证明、coverage profile 内容认证（不支持材质/Decal/Custom/折射等拒绝走 Classic）、`HS-INP-01` 非法尺寸 Classic 回退、非 Success 回执的会话故障停止与退役流程、跨域恢复 snapshot 语义与恢复幂等。
5. 非 User stage 与探针路径：`AllocationOnly`、`FrameControl`、`BeforeEvaluate`、非管线调度的 `OwnsAllocationLeaseWithoutCapture` 与回放验证逻辑、`recordEditorEvaluation` 的回退/恢复顺序均保留，防止误伤历史离线探针契约与原生 `GlxRRN3Tests` 测试。

---

## 3. `MF-VER-01` 验证矩阵与实测证据判据

证据统一存放于仓库外 `E:\DLSSRR-Evidence\MultiFlight\`。批处理测试命令一律不加 `-quit`；以测试结果 XML 的 `start-time`/文件修改时间确认是本轮新生成结果，按完整失败用例集合比对而非只看退出码。图形化 `-executeMethod` 验收以落盘的 `summary.txt` 为唯一判 PASS 依据（不单独信进程退出码）。

| ID | 方法 | 通过判据 |
|---|---|---|
| `V-NATIVE-CTEST` | 用 VS 2022 Community 内置 CMake/CTest（路径从 CMakeCache `CMAKE_COMMAND:INTERNAL` 读取），配置 `GLX_RR_BUILD_N1=ON`、`GLX_RR_BUILD_UNITY_HOST=ON`、`GLX_RR_BUILD_PLAYER_DEV_HOST=ON`、`GLX_RR_BUILD_EDITOR_DEV_HOST=ON`、`GLX_RR_N3_TESTS=ON`、`GLX_RR_N3_WARP_TESTS=ON`、`GLX_SR_B1_TESTS=ON` 的新建独立构建目录，构建全部目标并运行 `ctest -C Release --output-on-failure` | 编译 0 错误，`ctest` 100% 通过（0 failed）。其中 `GlxRRN3Tests.cpp` 在 `editorRunBudget()` 新增 `userStage` 窗口单测断言，覆盖：`MF-WIN-01` 窗口内连续 admit 多帧（ordinal 递增、unityFrame 递增）均可分别 permit 与 evaluate 且各消费一次、超出窗口上限的 admit 被拒、未消费项不被新 admit 覆盖、消费后可继续 admit 后续 ordinal、重复 frame 或同 ordinal 重复 evaluate 被拒；其余既有 CTest 用例（含 WARP 与 `EditorRunBudget` 原断言）保持通过 |
| `V-NATIVE-INSTALL` | 确认无运行中的 `Unity.exe` 进程后，将构建产出的 Release `GlxDLSSRR.dll` 与 `GlxDLSSRREditorHost.dll` 拷入 `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/` 并计算 `sha256sum` | 两个已跟踪 DLL 均更新，`sha256sum` 源文件与目标文件完全一致；无 DLL 占用锁错误 |
| `V-EM` | Unity `2022.3.62f1` 批处理 `-batchmode -runTests -testPlatform EditMode -testResults <证据目录>\editmode.xml -logFile <证据目录>\editmode.log` 全量回归，输出到证据目录 | XML 总数与失败集合对比既有基线（`total=586, passed=576, failed=2, skipped=8`）无新增失败：失败完整类名方法集合恰好不超过既有 2 项（`SrHostSubmissionTests.HdrpExecutionCoreFailsClosedOnPartialLeaseBindingFailure` 与 `HDCameraTests.TestCameraRelativeRendering`）；若有因本轮接口清理新增或需适配的 EditMode 用例则同步适配并记录，不出现非基线失败。跑后清理测试残留的 `HDGlobalSetttingsTests_*`、`Temporary.meta` 及非本轮资产改写 |
| `V-CALLSITE-RECOVERY` | PlayMode 平台按完整类名 `-testFilter` 跑 `UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRCallsiteTests`（位于包 `Tests/Runtime`，属 PlayMode 程序集，禁止用 EditMode 平台空跑）；批处理 EditMode `-testFilter` 跑 `RrRetirementRecoveryTests` 与 `RuntimeW1Tests` 非 Explicit 用例 | `RRCallsiteTests` 全部通过（验证源码顺序断言未被破坏）；`RrRetirementRecoveryTests` 全部通过；`RuntimeW1Tests` 反射读取的 11 个公开属性全部存在且结果满足 `HS-TEST-01`（无反射缺失属性异常）；XML 中确认用例被真实调度执行 |
| `V-GFX-MF` | **图形化（非批处理）Windows Editor D3D12 实跑**：新建临时 `-executeMethod` 驱动脚本（跑完删除及 `.meta`），拦截外部退出并最小化窗口，打开 `Assets/Art/ClassicSponza/Scenes/Sponza_2.unity`，启用管线 RR 开关与相机 RT/SSR 夹具，进入 Play Mode：① 基线配置稳态运行 ≥10s；② Quality → Performance → Quality 切档原地重建；③ 非法 Custom Scale 保持数秒后恢复合法值；④ 暂停 Editor 后请求停止 | 详见本节下方 `V-GFX-MF` 量化判据；全部满足则 `summary.txt` 写 `result=PASS`，否则 `result=FAIL` 并记录失败字段 |

### `V-GFX-MF` 量化判据（消除假指标与回归生命周期的双重要求）

外部驱动脚本在稳态窗口 ① 中，通过反射读取 Unity 内部 `UnityEditor.UnityStats` 的当帧统计（如 `batchesCount`、`trianglesCount`、`shadowCastersCount` 或对应公开 getter）每 50ms 采样一次并同步记录宿主 `SuccessfulFrames` 与 `Time.frameCount`：

1. **无跳帧、无 1-batch 空帧**：在 ≥10s 稳态窗口内所有采样点的 `batchesCount >= 200`、`trianglesCount >= 500000`、`shadowCastersCount > 0`（基线参考：场景完整渲染时 TAA 为 ~964 batches / 1.2M tris / 634 shadow casters；判据留有画质差异余量但彻底排除 1 batch 空帧）；`minBatches` 与 `minTriangles` 写入 `summary.txt`。
2. **RR 产出与渲染帧 1:1**：稳态窗口内 `SuccessfulFrames` 增量与 `Time.frameCount` 增量之比 ≥ `0.90`（证明宿主绝大多数 Unity 帧都产出了一次真实 RR 执行，而不是隔几帧才出 1 次有效帧；去掉跳过空帧后二者应基本相等）；`successfulFrames > 0` 且单调增长。
3. **Stats FPS 口径回归真实**：记录窗口内 `Time.deltaTime` 平滑均值对应的 FPS（`fpsSmoothed`）与平均 `batchesCount`；由于每帧都完整渲染场景，FPS 数值应与真实渲染耗时一致（不再出现 >300 FPS 配低批次的情况）；判据仅要求 `fpsSmoothed < 300` 或若更高时 `minBatches` 仍满足第 1 条（不把机器绝对性能作为硬阈值，核心反假指标判据是第 1、2 条）。
4. **原地代际重建与非法尺寸分治（延续 `HS-INP-01` / `HS-LIFE-01`）**：Quality ↔ Performance 有效切档触发原地重建 ≥2 次且 SDK `generation` 不变（`Editor RR config` 日志 input 尺寸依次为对应档位尺寸）；非法 Custom Scale（如低于 SDK 下限的 `0.4`）保持 ≥3s 期间 `Active == true`、`Error == null`、无宿主失败日志且不新增重建，恢复合法 Custom Scale 后正常进入 `Running` 并继续产出成功帧。
5. **生命周期干净收口**：停止（含暂停态 `RequestStop`）后 `State == "Stopped"`、`SdkStopStatus == 0`、`SdkStopFenceTarget > SdkStartTarget`（且 `> 0`）、`SdkStopFenceCompleted >= SdkStopFenceTarget`（且非 `ulong.MaxValue`）、`PresentRestoreStatus == 0`、`HostResetStatus == 0`、`Error == null`；native lease RenderTexture 残留数为 0（检查 `Resources.FindObjectsOfTypeAll<RenderTexture>()` 中 `hideFlags == HideAndDontSave` 且名称 `RR ` 前缀的实例为 0）；稳态与切档全程背压超时日志 0 次（第 2.A 条定义的内部背压超时日志）、无 `Invalid Editor execution receipt` / `descriptor` 拒绝 / 宿主 `failed` 日志。

---

## 4. `MF-TASK-01` 实施文件清单与提交边界

代码提交（验收通过后一次性提交，与本文档分开）仅包含以下文件变更（行数为预计变更性质，不作硬约束）：

| 路径（相对仓库根 `E:\GitHub\Glx.Custom_HDRP\`） | 变更内容 |
|---|---|
| `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native/GlxDLSSRR.cpp` | `EditorRunBudget` 的 `userStage` admission 窗口；`EditorExecutionSlot` 多 slot 池、按 ticket 查找 slot、事件/receipt/release/snapshot 多 slot 适配、清理 §2.6 中原生冗余防御 |
| `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native/GlxRRN3Tests.cpp` | `editorRunBudget()` 增补 `userStage` 多 admission 窗口断言（原非 User 断言不改） |
| `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRR.dll` | 重编并安装（git 已跟踪二进制） |
| `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRREditorHost.dll` | 重编并安装（git 已跟踪二进制） |
| `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Runtime/DlssRRDevelopmentProbe.cs` | `DlssRREditorRegistrationBackend` 的 `MF-BACKEND-01` / `MF-CLEAN-01` 改造（User 管线调度窗口队列、删除 `DeferPipelineRender` 与计数差值、窗口准入与过期清理、FIFO 回执收割、reset 状态按提交推进） |
| `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Runtime/DlssRRPlayerHost.cs` | Player 宿主移除跳帧回调与单发锁，改窗口准入背压与循环排空收割 |
| `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Editor/DlssRREditorHost.Session.cs` | Editor 宿主 `ExecuteSegment` 多 flight 准入与批量收割、`DrainResources` 全在途排空、`DeferPipelineRender` 清理 |
| `Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.cs` | 删除相机循环 `DeferPipelineRender` 跳帧块；`SetupRRCandidate` 保持调用 `AdmitPipelineFrame` |
| `Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.RRDispatch.cs` | `FinalizeRRPreflight` 顶部叠加门控收敛、删除阶段化暂存字段清零、本地阶段化产物以参数传递 |
| `Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/RR/RRGuideCapture.cs` | 移除 5 个中转字段、`StageRREditorBeforePost` 改为产出阶段化请求并精简重复拒绝、`BeginRRProductionCapture` 从参数接收赋给每帧 `RRGuideCapture` 实例 |
| 条件性测试适配文件（仅当实测编译或运行证明有引用变化时） | 仅做最小适配，并在提交说明中列出文件名；不为历史 `PLAN/` 脚本改代码 |

边界约束：

- 不改 `Editor/DlssRREditorHost.cs` 的 11 个公开属性、`Editor/DlssRREditorHost.Recovery.cs` 的 ABI/SessionState 契约、`Native/EditorHostPresent.cpp`、`Native/PlayerHostPresent.cpp`、`Runtime/NativeRR.cs`（既有 P/Invoke 签名与 `DllImport` 名称均不变，若新增内部原生接口函数需同步加 P/Invoke，优先复用现有导出而不新增 ABI）。
- 本文档已先行独立提交，代码实施过程中不再修改本文档；若实施中发现本文与底层 ABI 存在不可调和冲突导致必须偏离本文契约，先停下并单独向 Owner 说明，不擅自改契约后混装提交。

---

## 5. `MF-DEC-01` 已决事项记录

| 决策 ID | 议题 | 最终结论 | 依据 |
|---|---|---|---|
| `D-MF-01` | 窗口满时的行为：退回 Classic、跳过场景还是短暂背压等待 | **在 `AdmitPipelineFrame` 准入点通过收割最老已完成回执做自然背压等待（上限 `MF-WIN-01` 的 `BackpressureTimeoutMs`），严禁默认跳过相机；超时极端兜底才让单帧走完整 Classic** | 若窗口满退回 Classic 会在 GPU 稍慢时造成 RR/Classic 逐帧交替闪烁（历史 GI 闪烁问题复发）；短暂背压让 CPU 速率贴合 GPU 吞吐且每一帧都是完整渲染帧，Stats 指标真实 |
| `D-MF-02` | 是否按在途深度建立多组输入/输出 lease 纹理环 | **不建多组 lease，复用同一持久 lease 的纹理**；原生 `FrameWork` 每帧 capture 的指针相同但提交票据不同 | D3D12 单图形队列严格按提交顺序执行，帧 N+1 的输入覆盖与输出清空在 GPU 时间线上排在帧 N 的 RR 与 `postSource` 拷贝之后；SL tag 在单次 evaluate 后立即 clear，作用域自包含（`MF-AUDIT-01` §1.2） |
| `D-MF-03` | 原生与后端改造是全局一刀切还是只针对 User 生产 stage | **仅对 `ExecutionStage.User`（`userOptIn`）管线调度路径做多 flight 改造；其余 stage 与非管线调度探针路径保留原单槽逻辑** | Editor/Player 生产宿主全部使用 `ExecutionStage.User`；限定爆炸半径可保证 `GlxRRN3Tests` 的预算/`SdkWitness` 测试与离线探针回放契约零回归 |
| `D-MF-04` | 防御性代码清理的范围与红线 | 按 `MF-CLEAN-01` A 表清理 10 类重复/冗余防御；B 表列出的生命周期、fence 销毁顺序、曝光数值证明、coverage 内容认证与跨域恢复底线全部保留 | Owner 指定“资源生命周期、初始化销毁流程合理后属于多余”的防御代码应清理，而非无差别删除安全边界或内容认证 |
| `D-MF-05` | 文档终稿与验收结果的载体分离 | 本文一次定稿先提交，验证矩阵只写判据不设结果回填列；实测数据写入代码提交说明与交付回复 | 符合文档无版本迭代痕迹、代码与文档分开提交、先提交文档再实施最后提交代码的治理习惯 |

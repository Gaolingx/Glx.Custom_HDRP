# 04 · DLSS Native 插件与 HDRP 桥接解耦清理 — 最终设计契约

- 文档状态：设计契约终稿（单一终稿状态，作为后续代码实施与验收的唯一契约定义）
- 代码基线：仓库 `E:\GitHub\Glx.Custom_HDRP`，分支 `main`。下文全部行号、行数、PE 导出表、`DllImport` 统计与测试基线均按当前工作区实测；与当前代码不一致时以实测代码为准并同步本文。
- 工程与工具链：Unity 工程 `Custom_HDRP`（Unity `2022.3.62f1`，revision `4af31df58517`）；Windows x64 / D3D12；MSVC VS2022（v143）/ CMake；Streamline 锁版 `2.14.16` / NGX `310.9.16`
- 姊妹文档：`HANDOFF.md`（同目录，只记录状态、证据索引、决策签收状态与执行入口；契约唯一定义只在本文件）
- 参考讨论附件：`chat/大模型生成Rust比CPP可读性更好的原因.md`（只读输入，不参与契约定义；本文件 §3.1–§3.2 把其中的思想落成可机器检查的 C++ 条款）
- 上游冻结契约：`PLAN/02-DLSS_RR-Integration/docs/DESIGN.md`（下称 **02 DESIGN**）、`PLAN/03-DLSS_SR-Integration/docs/DESIGN.md`（下称 **03 DESIGN**）。本任务**永不修改** `PLAN/02/**` 与 `PLAN/03/**` 的任何文件、验证证据或历史判定。

---

## 0. 治理、契约索引与优先级栈

### 0.1 文档与契约纪律（CL-GOV-01）

1. **唯一定义点**：凡以 `CL-` 开头的契约，只允许在本文定义一次。`HANDOFF.md`、子代理任务书、测试计划只能按 ID 引用 `CL-*`、`C-*`、`SR-*`，不得复述其中的数值阈值、文件白名单规则或状态机条件后当作第二定义。发生冲突时：上游渲染/生命周期语义按 §0.2 `CL-PRIO-01` 裁决；本任务清理/并行/验证流程规则以本文 `CL-*` 为准。
2. **上游只读**：`PLAN/02/**`、`PLAN/03/**` 及其历史 FAIL/签收记录原样冻结。上游文档与本文件设计存在张力时，本文件只能：
   - 显式登记在 `CL-PRIO-01` 覆盖表或 `D-CL-*` Owner 决策项中；
   - 在未获 Owner 明确授权前，**保持现行代码语义不变**，不得以“清理”为名私改上游契约。
   任何对 02/03 文档的同步修改都必须作为独立的上游变更任务，由 Owner 单独授权、单独提交，不属于 `CL-PAR-01` 子代理的权限。
3. **语义与结构分离**：本任务的默认目标是**不改变已验收的运行时行为**。纯搬移（pure motion）、导出收口、死接口清理、格式表集中、旁路判断集中、子代理并行治理都必须遵循“先证明等价、再移动、最后可选简化”的顺序。任何会改变渲染 pass 开关真值表、jitter 符号、MV 尺度、曝光域或释放 fence 顺序的改动，都不是清理，必须单独走 `D-CL-*` 决策与对应上游契约变更。
4. **ID 命名空间**：
   - `CL-*`：本文件契约；
   - `CL-T-NN`：本文件 §11 的任务分解单元；
   - `D-CL-NN`：本文件 §12 的 Owner 决策项；
   - `RSK-NN`：本文件 §12.3 的风险登记项（只用于风险追踪，不属于 `CL-*` 契约）；
   - `CL-B0`..`CL-B4`：`CL-BAR-01` 定义的验证屏障；
   - 02 的 `C-*` 与 03 的 `SR-*`：外部引用 ID，只引用、不重定义。

#### 0.1.1 本文件 `CL-*` 契约索引

| 契约 ID | 名称 | 章节 | 核心约束摘要（详见对应章节） |
|---|---|---|---|
| `CL-GOV-01` | 契约唯一性与上游只读 | §0.1 | 单一定义、02/03 禁改、语义与结构分离、ID 命名空间 |
| `CL-PRIO-01` | 现行有效契约优先级栈 | §0.2 | 现行有效契约优先级栈（02/03 增补与既有行为修复对旧条款的显式覆盖关系） |
| `CL-SCOPE-01` | 范围、非目标与预算保护 | §0.3 | 不改 ABI 二进制契约、不误删 Player 用导出、不消耗正式会话预算、不顺手关闭未结缺陷 |
| `CL-DEP-01` | 分层依赖与程序集边界 | §2.1 | `Contracts ← Runtime ← HDRP` 单向 DAG；HDRP 程序集零 `DllImport`；禁止跨模块 `#include .cpp` 解内部函数 |
| `CL-CPP-01` | C++17 方言与机器检查 | §3.1–3.2 | “C 接口 + RAII 内部实现”受限子集、参数四角色、单通道错误模型、`dialect.toml` + 检查器强制 |
| `CL-ABI-01` | C ABI 结构与导出函数规范 | §3.3 | `extern "C"`、`GLX_CALL`、pack=8、`structSize`、UTF-8 缓冲契约、结果码数值冻结、回调约定例外 |
| `CL-EXP-01` | 双 DLL 导出白名单与孤儿治理 | §3.4 | `.def` 显式导出白名单、Player `editor_host_*` 保护、四类孤儿与“文档引用孤儿”处置流程 |
| `CL-EVT-01` | Render Event 偏移与回调契约 | §3.5 | 偏移常量单源生成、每个事件 `eventId/data/list` 值域与幂等性、CommandBuffer 隔离边界 |
| `CL-LOCK-01` | Native 锁模型与上下文所有权 | §4.1 | 单 `Guard` 非递归锁语义、锁内禁则、模块上下文聚合、纯搬移期禁改锁范围 |
| `CL-PBRIDGE-01` | Present 观察桥解耦 | §4.2 | `PresentBridge.h` 唯一 C 声明头（`PresentBridgeApi` 纯 C 函数表，禁跨模块虚继承）、`editorPresent_*` 声明单源、能力/原因增量查询不改 `state()` 原值、外部 hook 冲突如实上报 |
| `CL-NMOD-01` | RR/SR Native 核心模块边界 | §4.3–4.4 | RR SDK/ring/generation/allocation/retirement 模块职责；SR 真宿主与 stub 去双份实现 |
| `CL-PINV-01` | P/Invoke 收口与 DTO 自检 | §5.1 | 原生声明只准出现在指定 Interop 文件、`Pack=8` 与 `Marshal.OffsetOf` 自动核验 |
| `CL-SESS-01` | 会话级特性授权与协调 | §5.2 | 会话级开关/租约与相机帧 `SrFrameRoute` 分层；`DualFeatureCoordinator` 唯一帧内路由去重、不另造重复路由枚举 |
| `CL-RET-01` | 退役栅栏与跨域恢复不变量 | §5.3 | 冻结的 `SessionState` 键属主、`issueKind` 恢复序列与 `DrainingSafe` 语义 |
| `CL-RES-01` | 资源租约与双回执生命周期 | §5.4 | 录制完成 ≠ GPU 完成、release receipt → 销毁租约 → ACK → close、失败保留所有权 |
| `CL-ROUTE-01` | 统一相机帧路由计划 | §6.1 | 每相机每帧不可变 `DlssCameraFramePlan` 两阶段快照、HDRP ActiveMode 权威、查询接口单一派生 |
| `CL-BYP-01` | Bypass 掩码与模式矩阵解耦 | §6.2 | `DlssBypassMask` 集中表达 `C-MODE-01`/`SR-BYPASS-01`、散点收口、`RRBranchProbe` 退出路由判定 |
| `CL-PASS-01` | `DLSSPass` Facade 与后端拆分 | §6.3 | 落实 `SR-PASS-01`：SR/RR 后端独立、`C-MOD-01` 改造点映射、`C-ORD-01` 顺序与三注入点边界 |
| `CL-FMT-01` | 纹理格式三维事实与状态表 | §6.5 | `LogicalTypedDxgi`/`StorageBackingDxgi`/`NativeTagDxgi` 三字段分离、同源生成 C++/C#、状态标志单表 |
| `CL-GUIDE-01` | Guide 捕获与生命周期解耦 | §6.6 | `RR/RRGuide*` 职责分层、默认值/清零/捕获点单点实现、引用 `C-RT-01..10` 与 `C-ORD-01` |
| `CL-PROBE-01` | 探针、见证与 Explicit 隔离 | §7 | 生产制品与测试探针物理分离、`.meta` 自动加载审计、`RuntimeW1Tests` 同步删除纪律 |
| `CL-PAR-01` | Subagent 并行与文件独占 | §8 | 角色权限、波次、文件级唯一 Owner、子代理 Prompt 模板、patch 交付与越界拒绝 |
| `CL-BAR-01` | `CL-B0`..`CL-B4` 验证屏障 | §9 | 各屏障入口/出口机器判据、停线与回滚规则、禁止跳步 |
| `CL-VAL-01` | 分层验证与证据规范 | §10 | L0–L5 命令模板、CTest/PE/XML 判读、保护资产字节快照恢复、外置证据封存 |
| `CL-GIT-01` | Git 提交与检查点纪律 | §10.4 | 验收前不提交、Owner 授权检查点按本轮范围提交、代码与文档分 commit、禁推送 |

#### 0.1.2 引用的上游契约索引（只引用，不重定义）

引用路径缩写：`[02]` = `Custom_HDRP/PLAN/02-DLSS_RR-Integration/docs/DESIGN.md`；`[03]` = `Custom_HDRP/PLAN/03-DLSS_SR-Integration/docs/DESIGN.md`；`[02-HO]` = 同目录 `HANDOFF.md`；`[03-HO]` = 同目录 `HANDOFF.md`。

| 上游 ID | 出处 | 本文件引用它的位置 | 引用内容（不在本文重述数值） |
|---|---|---|---|
| `C-DEP-01` / `C-ENV-01` | [02] §1 / §2 | §2.1、§10 | 依赖边界、D3D12/Streamline/SDK 环境约束 |
| `C-ABI-01` | [02] §4（含 2026-12-28 前 ABI 增补） | §3.3、§5.1、§6.5 | C ABI 指针快照、Render Event 投递、POD 对齐；格式映射表 |
| `C-LIFE-01` | [02] §4.5 | §4.1、§5.3、§5.4 | 三态 handoff、批次取消边界、真实 fence/RELEASE/ACK、世代不混用、隔离语义 |
| `C-STATE-01` | [02] §5.1 | §6.1、§6.2 | Requested/Active/Availability/Outcome 语义、两阶段 preflight、故障 latch |
| `C-MODE-01` | [02] §5.3 | §6.2、§6.4 | 各模式下 denoiser/upscaler/AA/DRS/injection/DOF/PT/XR 行为矩阵真值 |
| `C-MOD-01` | [02] §5.4 | §6.3 | HDRP/DLSSPass 精确改造点符号与文件归属 |
| `C-RT-01`..`C-RT-10` | [02] §7.2（行 842–851）与映射表（行 855–862） | §6.5、§6.6 | RR 十类输入/输出的格式、坐标、默认值、尺寸域 |
| `C-COV-01` | [02]（受 §0.2 覆盖） | §0.2、§6.1 | 内容覆盖/profile 契约；正式认证门控已被 2026-12-28 增补放宽，Preflight 仍消费其检查项 |
| `C-ORD-01` | [02] §8.1 | §6.3、§6.6 | 帧内 14 步执行顺序与 G3b/BeforePost 精确锚点 |
| `C-JIT-01` | [02] §8.3（行 967–977） | §6.4 | jitter 唯一生成者、unjittered 矩阵、RR `jitterOffset`/`mvecScale`、32 相位（SR 行受 §0.2 覆盖） |
| `C-FAIL-01` | [02] §9.1.1 | §6.1、§6.2 | RR 失败分类、本帧行为、fault latch、fallback copy 与隔离 |
| `C-VAL-01` | [02] §10.3 | §10.3 | 正式 RR 画质对比指标与阈值——**本清理默认不启用正式画质门**，只做行为等价回归 |
| `SR-ABI-01` / `SR-LIFE-01` / `SR-RETIRE-01` | [03] §12 / §7 / §10 | §3.3、§3.5、§5.3、§5.4 | SR v1 POD 布局与枚举值域、关闭回执与隔离栅栏 |
| `SR-RES-01` / `SR-CONST-01` / `SR-DRS-01` | [03] §7 / §8 / §9 | §5.4、§6.4、§6.5 | SR slot 资源、extent 与分配尺寸、逻辑/底层格式、options/constants、DRS |
| `SR-HDRP-01` / `SR-BYPASS-01` | [03] §10（行 448–545 区间） | §6.2、§6.3 | SR 三注入点、RenderGraph 资源策略、SR bypass 与“RR pin 后失败不跑 SR” |
| `SR-PASS-01` | [03] §10（行 546–568 区间） | §5.2、§6.3 | `DLSSPass` facade + ViewBackend 结构、`DualFeatureCoordinator` 会话互斥 |
| `SR-FAIL-01` | [03] §11（含 2026-12-28 偏离） | §0.2、§4.4、§10 | **未闭合**；外层 `eOk` 偏离仅按 03 增补执行，清理不得宣称关闭 |
| `SR-VAL-01` / `SR-BARRIER-01` | [03] 验证章 | §9、§10 | SR 验证门与屏障原则；本任务只用其非预算破坏性检查 |

### 0.2 现行有效契约优先级栈（CL-PRIO-01）

同一 ID 在 02/03 DESIGN 正文与后附的“Owner 批准生产宿主简化增补”中表述不一致时，**按下面顺序取最高优先级**，不得拿着旧段落要求把代码改回旧行为：

| 优先级（高→低） | 依据 | 覆盖/修订的旧条款 | 仍不变的部分 |
|---|---|---|---|
| P1 | 02 DESIGN **2026-12-28 生产宿主简化增补**（[02] 行 1252–1279） | 强制签名 profile / 强制 `CertifyContent` 门禁 / Native SHA256 + WinVerifyTrust + trusted DLL 校验 / AppId 必须非空非 0 / 显式 Tools Present 许可开关与 `allowDLSSRRPresent=false` 默认 / 强制 `C-COV-01` fail-closed 资产认证 | 见下：现行配置与授权语义 |
| P1 现行语义明细 | 同上 + Play 切质量不重建 HDRP 的现行约束 | — | RR 只随活动 HDRP Asset `renderPipelineSettings.allowDLSSRayReconstruction`（默认 false）与 `allowDLSSRRPresent`（默认 true）、`dlssRRRenderScale`（默认 0.5，0=optimal）、`dlssRRPreset`（默认 Default）生效；优先级 `CLI lock > PlayerPrefs 本机覆盖 > pipeline asset > Off`；`Tools/DLSS-RR/Ray Reconstruction` 只有 `Follow Pipeline Asset`；Debug 窗口 `Tools/DLSS-RR/Ray Reconstruction/Debug Window`；Editor 走主窗口 Present/Present1/ResizeBuffers/ResizeBuffers1 转 SL common，Player 走 `GetSwapChain()`，不要求 Development build；可选内容 profile 支持 `DefaultProfileId = ulong.MaxValue` 合成默认 profile，`CertifyContent` 仅作可选清单核对；`-glxRR*` 仅隔离测试/诊断；Play Mode 质量切换不得改资产序列化默认值或重建管线实例 |
| P1 | 03 DESIGN **2026-12-28 生产 SR 宿主简化增补**（[03] 行 991–1019）与 2026-12-29 `LogicalDxgi`/`BackingDxgi` + `mvecScale` 修复（[03-HO]） | SR 旧显式用户请求菜单、PlayerPrefs 请求键、`allowDLSSSRPresent`、`PresentPermissionOff`、`QueryStreamlineSRService`/`TryGetGraphCapability` 的 `Admitted` scope 相等门控；旧 NVUnityPlugin SR 后端（旧 NVUnityPlugin SR 已退役）；旧 C-JIT-01 “SR 保留 `mvScaleX=-width`/`invertYAxis=1`（NVIDIA 插件约定）”一行在新 SR 宿主上的适用 | SR 只随活动 HDRP Asset `dynamicResolutionSettings.enableDLSS`（默认 false）开启；保留 Camera DRS/DLSS 许可、三注入点、质量/preset、MV 帧设置与输出尺寸检查；Editor + Player 共用 `GLX_SR_HOST` 真 Native SR 宿主与 `DlssSRHostBackend`；`mvecScale=(1,1)`；底层 `GetDesc().Format` 填 tag；Release/ACK/Close 必须满足真实 fence 回执 |
| P2 | 现行退役与隔离行为 | 旧代码中“关会话即释放托管 RT / 回调不隔离 / 域重载后靠旧会话状态硬判 UnknownOrFaulted 卡死”的旧行为；`C-LIFE-01`/`SR-RETIRE-01` 在 Editor 跨域重载与驻留 NGX 场景的落地细化 | `C-LIFE-01` 的三态 handoff、绝不重发未知批次、真实 fence + 匹配世代 RELEASE/ACK、超时/`UINT64_MAX` 非成功；驻留 NGX 未证明退役前对 **SR** 仍保持安全阻断，但对 **RR** 允许重启（`DrainingSafe`）；GPU retirement 见证与回调隔离；跨域重载退役接续、孤儿预约恢复与 RR/SR quarantine 键拆分 |
| P3 | 02/03 DESIGN 未被上述增补覆盖的冻结合同：`C-ABI-01`、`C-LIFE-01`、`C-STATE-01`、`C-MODE-01`、`C-MOD-01`、`C-RT-01..10`、`C-ORD-01`、`C-JIT-01`（RR 部分）、`C-FAIL-01`、`SR-LIFE-01`、`SR-RES-01`、`SR-CONST-01`、`SR-DRS-01`、`SR-HDRP-01`、`SR-BYPASS-01`、`SR-PASS-01`、`SR-ABI-01` | 任何 04 重构不得以结构清理为由修改其行为 | 全部原样保持 |
| P4（开放偏离） | 03 2026-12-28 增补对 `SR-FAIL-01` 第 4 条的临时偏离：SR 帧成功判定仅基于外层 `slEvaluateFeature == eOk`（`CorrelatedSuccess` 仅代表外层结果） | `SR-FAIL-01` 原文中“必须有受支持的底层 NGX 布尔成功关联才能消费输出” | **`SR-FAIL-01` 仍 OPEN**。本任务保留偏离标注与“外层非 OK / 拒绝 → 抑制消费并回 Classic”的行为；不得在代码注释、HANDOFF 或验收结论中写成 `SR-FAIL-01` 已解决 |

补充说明（`C-JIT-01` 与 SR 的残余核对项）：03 新 SR 宿主已经把 `mvecScale` 对齐为 `(1,1)`（HDRP MV 为 `0.5*(NDC delta)` 的 `[-1,1]` 归一化量），但 03 HANDOFF 明确指出 typeless/`mvecScale` 修复后**尚未实跑真实 Play Mode / Player SR 帧**。因此 SR 的 `jitterOffset` 符号/轴在真实 SR 首帧复跑中仍属于观察项，本任务既不替它翻符号，也不把 SR 首帧验收作为清理等价性的已证前提（见 `D-CL-12`）。

### 0.3 范围、非目标与预算保护（CL-SCOPE-01）

**范围内**：
1. Native C++ 代码结构解耦：把约 4352 行的 `GlxDLSSRR.cpp` 与双份实现的 `GlxDLSSSR.cpp`（1682 行）按模块纯搬移/收敛，统一头文件与 `editorPresent` 声明，消除测试 `#include "GlxDLSSRR.cpp"` 触碰匿名 namespace 的硬耦合（分阶段解耦，见 §4.3）。
2. C++ 接口与内部实现可读性：落地 `CL-CPP-01` 方言与 `dialect.toml` 机器检查，先约束新增/重写代码，再按文件收敛纯搬移豁免名单。
3. 导出表面治理：用 `.def` 白名单取代散落的 `__declspec(dllexport)`，保证生产 DLL 导出集合精确可审计；按 `D-CL-*` 批准的清单清理孤儿导出与孤儿探针（同步清理 C# 调用与 `RuntimeW1Tests.cs`）。
4. 托管桥接与生命周期收口：P/Invoke 声明集中、`SessionState` 键属主明确、`SessionFeatureGrant` 与 `CameraRouteMode` 术语分层、跨域退役恢复与租约释放保持既有不变量（§5.3）。
5. HDRP 侧解耦：统一 `DlssCameraFramePlan` 路由快照、`DlssBypassMask` 旁路收口、`DLSSPass` facade 与 SR/RR 后端边界、格式三维表集中、Guide 模块职责分层；全部以行为等价为默认前提。
6. 验证与协作工程化：统一 CMake 构建目录（同时产出两部署 DLL 并注册完整 CTest）、导出 diff 工具、资产字节快照保护、文件级独占的 subagent 并行波次与 `CL-B0`..`CL-B4` 屏障。

**非目标（明确不做）**：
- 不改任何现存 C ABI 导出符号的**拼写**、参数顺序、结构体字节布局、枚举数值、Render Event 偏移数值。`glx_rr_editor_host_*` 虽然名字带 `editor_host`，但主 DLL `GlxDLSSRR.dll` 现仍导出 41 个 `glx_rr_editor_host_*`：Player 路径经 `NativeRREditorHost`（Player 下 Library = `GlxDLSSRR`）的 39 个 `glx_rr_editor_host_*` 声明加上 `HDCamera.cs` 的 2 个额外曝光栅栏声明（`stage_exposure_fence`/`exposure_fence_result`）全部可达，Editor 路径同一组声明改绑 `GlxDLSSRREditorHost.dll`（见 §1.2 与 `CL-EXP-01`），**不得改名或从 `GlxDLSSRR.dll` 剥离**。
- 不借机修 `SR-FAIL-01`、不消除开发版 SDK 水印（544×13，7,072 px，占 3.0694%）造成的正式 B2/B3 / D10 历史 FAIL、不宣称解决硬件级 TDR/真实设备移除、不宣称解决 Nsight/RenderDoc 外部 hook 冲突。历史 FAIL 与 `PARTIAL` 水印记录原样保留。
- 不在清理/冒烟测试中消耗正式预算会话（预算 `1 session / 128 frames / 16 evaluate` 与 B2 `1 / 2100 / 700` 属于正式验收会话，只走非预算的本地图形化验收与离线测试）。
- 不提交/推送 Git，除非 Owner 当场明确指令（按 `CL-GIT-01`）；不改动 `PLAN/02/**`、`PLAN/03/**` 与 `chat/**`。

## 1. 现状审计与“为什么必须重构”的根因分析

审计对象：当前工作区快照。以下均为实测代码/PE 事实，不是凭感觉描述“乱”。

### 1.1 代码规模与巨型文件耦合

| 位置 | 实测规模/结构 | 直接后果 |
|---|---|---|
| `Native/GlxDLSSRR.cpp` | **4352 行**（205,452 字节，约 201 KiB）：1–70 头、跨模块声明与 `static_assert`；72–202 全局结构（`Guard` 非递归锁 `:106`、`Session` `:120`、`Viewport`、`Status`）；203–341 `UnityDeviceHost`（`:203-299`，含 DRED）与 `EditorInfoQueueReport`；342–707 设备事件回调与 helper、`UnityPluginLoad/Unload`（`:636`/`:657`）；708–1037 `EditorSdkSession`（`:716`）、SDK 生命周期与联合会话导出（`editorSdkRenderEvent` `:798`、`glx_rr_present_common_health_v1` `:1026`）；1038–1216 helper/`options`/`prepare`；1217–1424 `n3` 离线模型；1425–2616 `n4`（`EditorRunBudget` `:1529`、`SubmissionRing` `:1721`、`GenerationHost` `:2192` 等）；2617–4271 `EditorRegistration`/`EditorAllocation`/票据/批处理与 retirement 导出；4272–4352 保留导出与 DRED。当前源码不含 legacy 基础导出、`glx_rr_editor_host_force_reset`、witness 块（约 489 行）与 dev host 探针开关 | 改一行 Editor 宿主代码仍要在 4300 余行里翻找；离线 N3/N4 模拟模型与生产 Streamline 提交流程仍混在同一文件同一批全局变量名旁边，极易误调错模型 |
| `Native/GlxDLSSSR.cpp` | **1682 行**（72,482 字节，约 71 KiB）：`GLX_SR_TEST_MAPPINGS_ONLY` 纯 CPU 映射区（229–310）与 `#ifdef GLX_SR_HOST` / `#else` 下两份完整 `extern "C"` 导出函数集（真实现 311–1567，fail-closed stub 1568–1681）；当前导出 18 个 `glx_sr_*_v1`（含 `glx_sr_joint_active_session_v1`，不含 `glx_sr_force_reset_v1`，无 `GLX_SR_UNITY_RETIREMENT_WITNESS` 分支） | 改签名或导出名仍要同时改两处，漏一处就是编译失败或 stub 行为漂移；`SR-FAIL-01` 外层 `eOk` 偏离仍没有单一显式标注点 |
| `Native/EditorHostPresent.cpp`（601 行）与 `Native/PlayerHostPresent.cpp`（567 行） | `editorPresent` 桥不再由 SR/RR cpp 各处手抄：6 个函数（`arm`/`state`/`openSdkCommon`/`closeSdkCommon`/`stop`/`health`）声明在 `GlxDLSSRR.cpp:40-46`，定义在 `EditorHostPresent.cpp:492`；Editor/Player 两侧共用 `PresentTargetSelector.h`（51 行，Present1 候选选举与空闲重绑，配 `PresentSelectorTests.cpp` 49 行）。仍无单一共享头文件 | `editorPresent` 声明虽已减到一处前置声明，但仍未形成 `PresentBridge.h` 单源；Editor 与 Player 各有一份 Present 钩子实现，任何行为调整必须双份同步 |
| `Runtime/DlssRRExecutionBackend.cs` | 719 行，仅含**生产执行后端** `Glx.DLSSRR.Runtime.DlssRREditorRegistrationBackend`（`public sealed`，`:8`；嵌套 `ExecutionStage : uint { User = 4 }` `:48`、`BeginExecution(ulong)` `:50`、`OwnsExecutionViewport` `:133`、`TrySubmitExecution` `:370`、`TryFinishExecution` `:436`）。`HDCamera.cs:548` 直接引用该类。该文件不含任何 N1 探针类/`IN1Api` | 该文件是 Editor/Player RR 生产执行后端，绝不能按“测试探针”删除 |
| `Runtime/DualFeatureCoordinator.cs`（215 行） | 同时放 3 个共享枚举、`RrHostRetirementFence`（跨域 SessionState 状态机）与 `DualFeatureCoordinator`（帧内路由去重） | 名字让人误以为它只是 SR/RR 路由协调器，漏看它里面还握着跨域 `RrHostRetirementFence`（且私有字段名被测试反射钉住） |

### 1.2 导出接口膨胀与孤儿 / 半孤儿生态（实测数字）

- 两部署 DLL 实测（Python PE 解析）各导出 **66** 与 **67** 个符号，均含 2 个 Unity 入口、18 个 `glx_sr_*_v1`、41（Player）/42（EditorHost）个 `glx_rr_editor_host_*` 与 5 个基础 `glx_rr_*`（`glx_rr_get_last_error`、`glx_rr_get_host_device_generation`、`glx_rr_get_optimal_settings`、`glx_rr_get_optimal_settings_range`、`glx_rr_present_common_health_v1`；精确构成见 §3.4.1），仍全部靠 `__declspec(dllexport)` 溢出（`.def` 白名单未落地）。按编译平台解析 `Library` 后，非测试 C# `DllImport` 完整覆盖两个 DLL 的全部 `glx_*` 导出：Player 构建 `GlxDLSSRR` 64/64（余 2 个 Unity 入口未导入），Editor 构建 `GlxDLSSRREditorHost` 65/65（余 2 个 Unity 入口）。源码与部署 DLL 中不存在 legacy 基础导出、`glx_rr_editor_host_force_reset`、`glx_sr_force_reset_v1`、`glx_sr_test_stage_retirement` 与 witness `glx_rr_test_*`。
- 两个部署 DLL 都包含 `glx_rr_editor_host_*`：`GlxDLSSRR.dll` 41 个、`GlxDLSSRREditorHost.dll` 42 个（唯一差集是 `glx_rr_editor_host_rr_restart_with_resident_ngx_v2`，现由 `GLX_RR_UNITY_HOST` 下的 `GLX_RR_EDITOR_HOST` 编译，见 `GlxDLSSRR.cpp:935`）。`Runtime/NativeRR.cs:96` 的 `NativeRREditorHost` 类声明 44 个导入（39 个 `glx_rr_editor_host_*` + 5 个基础 `glx_rr_*`），Library 按平台条件选择（`UNITY_EDITOR_WIN` → `GlxDLSSRREditorHost`，否则 `GlxDLSSRR`）；Player 构建再叠加 `HDCamera.cs:553-560` 的 2 个额外曝光栅栏声明（`stage_exposure_fence`/`exposure_fence_result`）即覆盖主 DLL 全部 41 个 `editor_host_*`，Editor 构建同一组声明改绑 `GlxDLSSRREditorHost`。因此**绝不能把 `editor_host_*` 前缀当 Editor 专属从主 DLL 剥离**。
- `x86_64/` 下共 **9 个 git 跟踪的 DLL**（及 9 个 `.meta`）：2 个自研 DLL（两个主 DLL）+ 7 个 Streamline/NGX 运行库（`sl.common.dll`、`sl.dlss.dll`、`sl.dlss_d.dll`、`sl.interposer.dll`、`nvngx_dlss.dll`、`nvngx_dlssd.dll`、`NvLowLatencyVk.dll`）。`x86_64/` 不含任何探针 DLL。当前 9 个 `.meta` 全部为 `isPreloaded: 0, Any: enabled 1, Editor: enabled 0`。当前部署 DLL SHA256：`GlxDLSSRR.dll` = `01a8569b49765b945ddc388e4e0bf49c3de236042a94c4fc6e9bbb136b6b89e4`，`GlxDLSSRREditorHost.dll` = `34e8c558807c0c2268a3befcc3ab305701fd1a0975e60a01c5ef8f23c08ecafd`。
- C# 侧非测试 `DllImport` 属性共 **113 个 = 95 个 Glx 原生库导入 + 18 个 Win32 导入**：`Runtime/NativeRR.cs` 44（全在 `NativeRREditorHost` 类：39 个 `editor_host_*` + 5 个基础 `glx_rr_*`）、`Runtime/NativeSR.cs` 18（17 个 `glx_sr_*` 声明 + 1 个 `EntryPoint = "glx_sr_session_open_v1"` 映射，覆盖 18 个 SR 导出）、`Editor/DlssRREditorHost.Native.cs` 20（14 Glx + 6 `user32.dll`）、`Editor/DlssSREditorHost.cs` 14（8 Glx + 6 `user32.dll`）、`Editor/EditorStreamlineJointSession.cs` 17（11 Glx + 6 `user32.dll`）；18 个 Win32 导入全部是 `user32.dll`。两运行时类的 Library 按平台选择（`NativeSR` 用 `UNITY_EDITOR` → `GlxDLSSRREditorHost`，否则 `GlxDLSSRR`；`NativeRREditorHost` 用 `UNITY_EDITOR_WIN`），Editor 文件夹本地导入全部固定 `GlxDLSSRREditorHost`。`Editor/DlssRREditorHost.cs`、`DlssRREditorHost.Recovery.cs`、`DlssRREditorHost.Session.cs` 已无 `DllImport`。另 HDRP `HDCamera.cs:553-560` 用全限定名 `[System.Runtime.InteropServices.DllImport]` 藏了 4 个曝光 fence 声明（`UNITY_EDITOR_WIN` → `GlxDLSSRREditorHost`，否则 `GlxDLSSRR`；普通 grep `\[DllImport` 搜不到）。测试侧 `DllImport` 现为 **0 个**。
- **Editor/Player 分库绑定**：Editor 构建下 `NativeRREditorHost`、`NativeSR`、`HDCamera` 的 4 个曝光声明与 `Editor/*.cs` 的本地 `DllImport` 全部绑定 `GlxDLSSRREditorHost.dll`；Player 构建下全部绑定 `GlxDLSSRR.dll`。两个 DLL 各自编译一份 `GlxDLSSRR.cpp` 静态全局（`unityHost`、`session`、`editorSdk` 各自独立），因此 P/Invoke 收口（`CL-PINV-01`）**只准搬声明位置，绝不改变任何声明的 Library 取值、平台条件编译分支或 EntryPoint**。

### 1.3 程序集与程序集名硬编码耦合（托管层根因）

1. **`Editor/*.cs` 没有 asmdef**：`Assets/Plugins/Glx.DLSSRR/Editor/` 下所有脚本被编进预定义程序集 **`Assembly-CSharp-Editor-firstpass`**（已用 `RrRetirementRecoveryTests.cs:32` 的 `Type.GetType("Glx.DLSSRR.Editor.DlssSREditorHost, Assembly-CSharp-Editor-firstpass", true)` 实测通过以及 `Runtime/DlssSRRuntimeService.cs:8` 的 `[assembly: InternalsVisibleTo("Assembly-CSharp-Editor-firstpass")]` 双向证实）。
2. **跨 asmdef 只能字符串反射**：`Glx.DLSSRR.EditModeTests` 是 asmdef 程序集，无法引用预定义程序集 `Assembly-CSharp-Editor-firstpass`，因此 `RuntimeW1Tests.cs:410`、`SrHostSubmissionTests.cs:75`、`SrExecutionTests.cs:425`、`RrRetirementRecoveryTests.cs:32` 共 **4 处**硬编码 `"Assembly-CSharp-Editor-firstpass"` 字符串做 `Type.GetType` + 反射调属性/方法。任何给 Editor 文件夹加 asmdef 或改命名空间的“顺手清理”，都会让这些测试在运行时抛异常（编译器完全不报错）。
3. **测试路径与程序集定位**：测试位于 `Tests/EditMode/**` 与 `Tests/PlayMode/**`；仓库中不存在 `Glx.DLSSRR.N3PreflightTests` 程序集、`Tests/PlayMode/SR/` 目录，`PLAN/03` 仓库内也没有 `validation/` 目录（原始证据在外置 `E:\DLSSSR-Evidence`）。本设计所有测试定位以真实 asmdef 与文件存在性为准。

### 1.4 离线 C++ 测试通过 `#include .cpp` 焊死内部实现

实测共 **3 处** C++ 源文件 `#include` 其它 `.cpp`：`GlxRRN2Tests.cpp:3`、`GlxRRN3Tests.cpp:2` 包含 `GlxDLSSRR.cpp`（访问匿名命名空间内的 `options`、`prepare`、`n3`、`n4` 符号）；第 3 处 `GlxSRB1Tests.cpp:4` 在 `#define GLX_SR_TEST_MAPPINGS_ONLY` 下 `#include "GlxDLSSSR.cpp"`（只取 `GlxDLSSSR.cpp:229-310` 的纯 CPU 映射 helper，同时该测试 target 已链接 `Glx.DLSSRR.Native` 调真 `glx_sr_*_v1` 导出）。全仓不存在其它 `#include .cpp`。这导致：①把两个 cpp 拆成多文件会让相关 CTest 可执行目标立刻无法编译；②测试把整份 cpp 重编一遍且自己内嵌一份全局状态，与链接真 DLL 的行为未必一致；③不敢把内部函数拆到独立头文件。§4.3.2 与 §4.4.2 给出对应解耦方案（SR 侧已有 `GLX_SR_TEST_MAPPINGS_ONLY` 天然裁剪线，拆出纯 CPU 映射模块最容易）。

### 1.5 构建目录分裂与测试基线混淆（已实证的流程痛点）

- `Native/CMakeLists.txt` 无任何 `option()`，两个部署 DLL 与全部离线测试目标**无条件构建**；当前 `add_test` 共 **15** 项（`SRB1Offline`、`PresentSelectorOffline`、`N2Offline`、`N3Offline` 及 11 个 N3/N4/W2b/WARP 用例），Release 外部目录实测 CTest 15/15。统一 `V-BUILD` 只需传入 `STREAMLINE_INCLUDE_DIR` 与 `UNITY_PLUGIN_API_DIR` 两个 `-D`。
- 全量 EditMode 实测（2026-12-31 10:02:51Z，PLAN/10 证据 `EditMode_final.xml`）：`total="598" passed="591" failed="1" skipped="6"`，唯一失败为既有环境性基线 `UnityEngine.Rendering.HighDefinition.Tests.HDCameraTests.TestCameraRelativeRendering`（批处理 EditMode 下 HDRP 管线未初始化 NRE）。插件当前 `[Explicit]` 用例共 5 个（`SrB1Tests.cs:144`、`SrHostSubmissionTests.cs:22,874`、`RuntimeW1Tests.cs:401`、`CameraRegressionTests.cs:94`）。
- 外部工具抓帧（Nsight Graphics / RenderDoc / OBS）与 Present 观察桥互斥：桥 arm 失败时返回 `GLX_RR_E_UNAVAILABLE`（外部 hook 占用 DXGI Present），本地开发/验收期间与宿主 Present 桥存在已知互斥，未闭合为缺陷，清理必须如实记录而不得掩盖。

### 1.6 根因归纳（对应后续章节设计手段）

| 根因 | 表现 | 对应解耦设计 |
|---|---|---|
| 缺少物理模块边界与单一内部头 | 4352 行 cpp 仍混杂 N3/N4 离线模型、生产宿主、Editor 生命周期；`editorPresent` 声明虽只在前置声明与 Present cpp 定义各一处，仍无单一共享头 | §4 `CL-LOCK-01`/`CL-PBRIDGE-01`/`CL-NMOD-01` 纯搬移拆分 + `src/` 内部头 |
| 导出无白名单、隔离规则待守护 | 66/67 导出仍无 `.def`；`x86_64/` 仅 9 DLL 且 `.meta` 全部 `Editor:0`，不存在探针 DLL、legacy 导出或 witness 导出 | §3.4 `CL-EXP-01` `.def` 白名单；§7 `CL-PROBE-01` 探针/witness 隔离防回归 |
| 语言间常量/状态多点手写 | Event ID 偏移 `+1..+7`、typeless backing DXGI 9/33/39/53 vs typed 10/34/41/54、D3D12 state `0x8/0x40/0xC0/0x800` 分散多处 | §3.5 `CL-EVT-01` 常量单源 + §6.5 `CL-FMT-01` JSON → C++/C# 同源生成 |
| 托管程序集与 P/Invoke 边界松散 | Editor 进 predefined assembly 引发反射；HDRP 内嵌 4 个曝光 fence `DllImport`；Editor 侧 Glx 导入分散在 3 个 Editor 文件 | §2 `CL-DEP-01` + §5.1 `CL-PINV-01` 收口 |
| 多时间尺度状态被一个布尔名掩盖 | RR candidate / active / submission 三态不同步导致 candidate 失败后 Mixed GI 闪烁风险 | §6.1 `CL-ROUTE-01` 三态显式快照 + §6.2 `CL-BYP-01` 掩码 1:1 映射（不改真值） |
| 并行开发与验证无唯一 owner / 屏障门 | 多 agent 同改 `DLSSPass.cs`/`HDCamera.cs`/`CMakeLists.txt`、污染 `.meta`/资产、旧 XML 误判通过 | §8 `CL-PAR-01`、§9 `CL-BAR-01`、§10 `CL-VAL-01` 机器判据 |

---

## 2. 目标总体架构与目录拆分（CL-DEP-01）

### 2.1 托管分层依赖 DAG 与 P/Invoke 边界（CL-DEP-01）

#### 2.1.1 真实程序集 DAG（已用 asmdef 文件核实，本设计严格沿用）

```
                    ┌──────────────────────────┐
                    │ Glx.DLSSRR.Contracts     │  noEngineReferences: true，零引用（纯 DTO/接口/枚举）
                    └────────────┬─────────────┘
                                 │ 引用
                ┌────────────────▼─────────────────┐
                │ Glx.DLSSRR.Runtime               │  只引用 Contracts + Unity.RenderPipelines.Core.Runtime
                │ (Native*.cs Interop、Lease、Backend│  allowUnsafeCode: true；【严禁】引用 HDRP Runtime！
                │  Host 基类、RR Runtime Service、   │
                │  DualFeatureCoordinator 等)       │
                └───────┬──────────────────┬───────┘
                        │ 引用             │ 引用
        ┌───────────────▼────────┐        │
        │ Unity.RenderPipelines. │        │ （Glx.DLSSRR.PlayModeTests 另引用 HDRP.Runtime）
        │ HighDefinition.Runtime │        │
        │ (HDCamera / Pass /     │        │
        │  RRGuide / RenderGraph)│        │
        └───────────┬────────────┘        │
                    │ 预定义程序集自动引用全部 asmdef
        ┌───────────▼─────────────────────────────────────┐
        │ Assembly-CSharp-Editor-firstpass                 │
        │ (Assets/Plugins/Glx.DLSSRR/Editor/*.cs：Editor    │
        │  RR/SR 宿主、LocalAcceptance、PlayerBuild 脚本)   │
        └──────────────────────────────────────────────────┘

测试与 Fakes（均受 UNITY_INCLUDE_TESTS / Editor 平台约束，不进 Player 发布）：
- Glx.DLSSRR.TestFakes：只引用 Contracts（noEngineReferences: true），含 FakeDlssRRBackend / FakeDlssRRRuntimeService。
- Glx.DLSSRR.EditModeTests：includePlatforms=["Editor"]，引用 Contracts / Runtime / TestFakes / Core.Runtime（autoReferenced:false）。
  因为 asmdef 不能引用预定义 Assembly-CSharp-Editor-firstpass，故继续用 Type.GetType 或经接口/Runtime 暴露点访问 Editor 宿主。
- Glx.DLSSRR.PlayModeTests：引用 Contracts / Runtime / TestFakes / HDRP Runtime（当前 asmdef 文件按其真实列表为准）。
- HDRP 包测试 Unity.RenderPipelines.HighDefinition.Runtime.Tests：已引用 Glx.DLSSRR.Contracts，并因 AssemblyInfo.cs 的
  InternalsVisibleTo("Glx.DLSSRR.PlayModeTests") 支持 PlayMode 测试访问 internal。
```

#### 2.1.2 五条单向依赖铁律（由源码/编译/测试机器检查）

1. **`Contracts` 永不依赖任何上层程序集或 UnityEngine**：保持 `noEngineReferences: true`、引用列表为空；只能放纯 C# 接口、DTO、枚举（`C-ABI-01` 契约类型）。
2. **`Glx.DLSSRR.Runtime` 永不引用 HDRP 类型**：它的 asmdef 只引用 `Contracts` 与 `Unity.RenderPipelines.Core.Runtime`——保持不动！Runtime 层需要 HDRP 信息时只能通过 Contracts 接口、回调委托或调用方（HDRP 层）传参传入，绝不在 `Runtime/*.cs` 里 `using Unity.RenderPipelines.HighDefinition` 或写 `HDRenderPipeline` 类型引用。若发现需要反向通知 HDRP，在 `Contracts` 定义回调接口，由 HDRP 注册实现（依赖倒置）。
3. **HDRP 程序集（`Unity.RenderPipelines.HighDefinition.Runtime`）内 `DllImport` 数量为 0**：HDRP 可以（且已经）直接调用 `Glx.DLSSRR.Runtime` 中的公共 API（例如 `HDCamera.cs:548` 用 `Glx.DLSSRR.Runtime.DlssRREditorRegistrationBackend`），但所有 native 函数入口声明必须放在插件 Runtime 的指定 Interop 文件里，由插件 Runtime 提供干净的托管静态方法供 HDRP 调用（具体迁移见 §5.1.1，把 `HDCamera.cs` 的 4 个曝光 fence 声明移入插件 `Runtime/NativeRRExposure.cs`）。
4. **P/Invoke 声明只允许出现在 `CL-PINV-01` 白名单文件**：生产 `Runtime/` 与 `Editor/` 非测试代码不再散落 `DllImport`；新增/删除 `DllImport` 必须同步 `RuntimeW1Tests.cs:1193` 或新 `NativeAbiLayoutTests`。
5. **C++ 模块禁止互相 `#include "*.cpp"`**（注释/说明文档除外）：所有跨 `.cpp` 调用通过对应的内部头 `.h`（`src/rr/*.h`、`src/sr/*.h`、`src/present/PresentBridge.h`、`src/common/*.h`）声明，链接时由 CMake target 组合。现有 4 个源文件的 `#include "*.cpp"`（3 个 RR 侧 + `GlxSRB1Tests.cpp`）分别按 §4.3.2 与 §4.4.2 迁移为链接 target + include 内部头；迁移完成后由 `CL-CPP-01` 方言检查器把 `#include "....cpp"` 列入全 `Native/` 禁用模式（无豁免）。

> **上游契约偏差与借用现状备案（清理只记录、不擅自拉平）**：
> - **02 `D3`（`02 DESIGN:1163` “HDRP 只依赖 `Glx.DLSSRR.Contracts`”）当前代码存在偏差**：HDRP Runtime asmdef 实际引用 `Glx.DLSSRR.Runtime`，并在 `HDCamera.cs` 等处直接使用 `DLSSRRRuntimeService` / `DlssRREditorRegistrationBackend`。本次结构清理**保留现有 asmdef 引用不动**，以满足 `CL-GOV-01` 行为不变与最小 diff；任何把 HDRP 收敛回“仅依赖 Contracts”的改造属于接口依赖倒置迁移，须另立架构任务，不得在纯搬移波次顺手做，也不得在验收材料中宣称已满足字面 `D3`。
> - **03 `SR-ABI-01`（`03 DESIGN:922` “禁止借用 RR 的导出、结构体和票据”）与现行生产 SR 共享 Present 观察桥存在张力**：生产 SR 宿主（`DlssSREditorHost.cs` / `DlssSRPlayerHost.cs`）调用 `glx_rr_editor_host_*` 观察桥导出，Native SR 内部也复用 `editorPresent::*` 桥函数。按 `CL-PRIO-01`（2026-12-28 生产宿主简化增补优先），清理**保留这一共享借用现状**，不为 SR 另造一套 Present 桥，也不宣称满足旧文 §12.1 的字面零借用表述。
> - **屏障命名冲突规避**：`PLAN/01`（GraphicsDebugConsole）已有自己的 `B1`–`B5` 屏障目录，`PLAN/02`/`PLAN/03` 使用 `W0–W4`/`N`/`C`/`B` 等任务前缀；本目录所有屏障统一使用 `CL-B0..CL-B4` 命名空间，跨文档沟通时严禁裸写 `B1`/`B2`。

#### 2.1.3 Editor 预定义程序集治理的取舍（`D-CL-14`）

为 `Assets/Plugins/Glx.DLSSRR/Editor/` 新建 `Glx.DLSSRR.Editor.asmdef`（引用 Contracts、Runtime、HDRP Runtime/Editor、Core.Runtime 等）在架构上能消灭 5 处字符串反射，但它会一次性改变该目录下所有脚本的程序集名，要求同步改：
- `RuntimeW1Tests.cs:435`、`SrHostSubmissionTests.cs:75`、`SrExecutionTests.cs:425`、`RrRetirementRecoveryTests.cs:32` 的 4 处 `Type.GetType`（改成直接 `typeof(DlssSREditorHost)` 需要 EditModeTests asmdef 增加对 `Glx.DLSSRR.Editor` 的引用，并核对 `includePlatforms` 与程序集循环引用——`Glx.DLSSRR.Editor` 绝不能反向引用 Test asmdef）；
- `DlssSRRuntimeService.cs:8` 的 `[assembly: InternalsVisibleTo("Assembly-CSharp-Editor-firstpass")]` 改为 `"Glx.DLSSRR.Editor"`（若同时存在其它留在 predefined 的代码读 internal 还需保留双项）；
- 全仓所有 `"Assembly-CSharp-Editor-firstpass"` 字符串与脚本里按程序集名查找 host 的逻辑（以及 Unity `ScriptingImplementation`/预编译宏差异）。

因此默认策略：**Wave 1–3 保持 `Assembly-CSharp-Editor-firstpass` 不变**（在 `CL-PINV-01` 下先把它的 36 个 `DllImport` 移到插件 Runtime Interop 文件，消除 native ABI 风险而零程序集名变动）；是否执行 `Glx.DLSSRR.Editor` asmdef 化作为独立原子任务列入 `D-CL-14`，推荐在 `CL-B3` 通过后或独立后续清理中做，做完单独跑 `V-EM` + `V-DR` + `V-GFX` 全套跨域验证。

### 2.2 目标目录树（Native 与托管桥）

#### 2.2.1 Native 目标目录布局（保留原文件名位置或搬迁策略说明）

Unity 插件目录里 `.cpp`/`.h` 若放在 `Assets/` 下，Unity 会为其生成 `.meta`（虽然 C++ 不被 Unity 编译，但目录/文件增删移动必须连 `.meta` 一起搬）。为减少 `.meta` 与 `Assets/` 下插件导入噪音：
- **既有路径保留**：`Native/CMakeLists.txt`、`Native/GlxDLSSRR.h`、`Native/GlxDLSSSR.h`、`Native/GlxDLSSRR.cpp`、`Native/GlxDLSSSR.cpp`、`Native/EditorHostPresent.cpp`、`Native/PlayerHostPresent.cpp`、`Native/GlxRRN3Tests.cpp`、`Native/GlxSRB1Tests.cpp` 等既有文件名**先原地保留**（外部脚本/文档/测试可能引用路径）：
  - `GlxDLSSRR.cpp` 在纯搬移完成后只剩少量薄壳或直接从 CMake 移除源文件列表（若保留空壳文件放注释指向 `src/` 模块，避免外部脚本 `-Target GlxDLSSRR.cpp` 报错；由 Wave 2 任务统一处理）。
  - `GlxDLSSSR.cpp` 同样原地保留为包含唯一导出壳的薄文件，内部调用 `src/sr/SrBackendReal.cpp` / `SrBackendFailClosed.cpp` 的内部函数（这样原 `#include "GlxDLSSSR.cpp"` 或按路径引用 `GlxDLSSSR.cpp` 的测试脚本不炸）。
- **新增内部源码子目录**（`Assets/Plugins/Glx.DLSSRR/Native/` 下；Unity 默认忽略 `.cpp` 但会生成 `.meta`，由 Integrator 统一在 Unity 外创建/移动 `.meta` 或在独占 Unity 刷新窗口提交，遵守 `CL-PAR-01` 的 `.meta` 归属规则）：
```
Native/
  CMakeLists.txt                  # 加导出 .def、模块源列表、宏互斥 FATAL_ERROR、CMakePresets 兼容
  CMakePresets.json               # 新增：锁定 deploy-unity（两部署 DLL + 15 CTest）与 ctest-only 两套预设，杜绝 flag 漏传
  dialect.toml                    # CL-CPP-01 方言配置
  .clang-format                   # strict 文件格式化配置
  format_facts.json               # CL-FMT-01 格式/状态单一事实源
  exports/
    GlxDLSSRR.def                 # 主 DLL 导出白名单
    GlxDLSSRREditorHost.def       # EditorHost DLL 导出白名单
  tools/
    check_dialect.py              # CL-CPP-01 方言检查器
    pe_exports.py                 # V-PE 导出表解析与集合差工具
    gen_format_facts.py           # CL-FMT-01 同源生成器
    check_parallel_ownership.py   # CL-PAR-01 ownership / diff 越界检查脚本（也可放仓库外工作脚本，默认随 tools 版本管理便于复跑）
  src/
    common/
      LockGuard.h                 # 唯一 SRWLOCK RAII 包装（对应原 Guard 语义，非递归）
      GenerationHandle.h          # CL-CPP-01 GenerationHandle { index, generation }
      FormatFactsTable.h          # gen_format_facts.py 生成（DO NOT EDIT）
      DxgiStorageFamily.h         # sameUnityStorageFamily 等纯函数声明
    present/
      PresentBridge.h             # 唯一 editorPresent_* 声明与每帧公共 Present 簿记声明（替代 3 处手抄）
    rr/
      RrCoreGlobals.h / .cpp
      RrSubmissionTypes.h / .cpp  # n3 槽位/帧类型与纯校验快照函数（生产 n4 与离线测试共用，两个部署 DLL 均编译）
      RrGenerationRing.h / .cpp   # n4 SubmissionRing / GenerationHost / EditorRunBudget / 评估与 tag 记录（生产核心 + CTest 共用）
      RrD3D12Helpers.h / .cpp
      RrPluginLifecycle.cpp
      RrEditorSdkLifecycle.cpp
      RrCoreInitOptions.cpp
      RrAllocationTickets.cpp
      RrBatchAndRetirement.cpp
      RrEditorRegistration.cpp
      RrDredAndMiscExports.cpp
      RrInternal.h                # 需要跨 rr 模块共享的 internal 函数声明（命名空间 glx::rr::internal）
    sr/
      SrExportShell.cpp           # 唯一一份 extern "C" SR 导出薄壳（见 §4.4.2）
      SrInternal.h                # SR 导出壳与后端共享的内部后端函数签名（真后端与 fail-closed 后端同一签名）
      SrFormatTable.h             # SR 格式/状态映射头（与 CL-FMT-01 同源，见 §4.4.2）
      SrBackendReal.cpp           # 原 #ifdef GLX_SR_HOST 分支的函数体（外层 eOk 偏离单点标注 SR-FAIL-01）
      SrBackendFailClosed.cpp     # 原 #else 分支函数体（fail-closed，不定义 GLX_SR_HOST 时参与编译）
```
- `GLX_RR_UNITY_HOST_WITNESS` 宏、`glx_rr_test_*` 导出与独立 witness target 在当前代码中不存在；若后续重新引入 witness 构建，必须使用独立 CMake target 且输出名放仓库外构建目录，**绝不放进 `Assets/Plugins/Glx.DLSSRR/x86_64/` 触发 Editor 自动加载**。

#### 2.2.2 托管插件与 HDRP 文件目标布局

插件 `Assets/Plugins/Glx.DLSSRR/`：
```
Runtime/
  Contracts/...                    # 不动（Glx.DLSSRR.Contracts）
  Glx.DLSSRR.Runtime.asmdef        # 不动（引用仍只有 Contracts + Core.Runtime）
  NativeRR.cs                      # 主 RR DllImport（44 个导入全在 NativeRREditorHost 类：39 editor_host_* + 5 基础 glx_rr_*）
  NativeRRExposure.cs              # 【新增，待落地】接收 HDCamera.cs 移来的 4 个曝光 fence DllImport + public 包装方法（D-CL-07）；当前 HDCamera.cs:553-560 仍直接声明
  NativeSR.cs                      # 主 SR DllImport（18 个 glx_sr_*，Library 按 UNITY_EDITOR 条件选择；会话预约键保持原样）
  NativeSRHostInterop.cs           # 【新增，可选】若决定把 DlssSREditorHost.cs 的 SR 宿主导出集中到这里（CL-PINV-01）
  NativeRREditorHostInterop.cs     # 【新增，待落地】收口 Editor 本地 GlxDLSSRREditorHost 导入（当前 14+8+11 个属性、去重 17 个唯一符号），public static 供 Editor 调
  Generated/FormatFactsTable.cs    # 【新增，待落地】gen_format_facts.py 生成（CL-FMT-01）
  DlssRRExecutionBackend.cs        # 生产类 DlssRREditorRegistrationBackend（namespace Glx.DLSSRR.Runtime 与类名不变；仅生产后端）
  DualFeatureCoordinator.cs        # 只留 DualFeatureCoordinator 类（类型与签名不变）
  DualFeatureTypes.cs              # 【新增】SrFrameRoute / SrRrCandidate / SrTransitionState 三个枚举（同 namespace）
  RrHostRetirementFence.cs         # 【新增】RrHostRetirementFence 类（同 namespace internal static，四个反射字段名不改）
  DlssRRPlayerHost.cs / DlssSRPlayerHost.cs / DlssSRHostSubmission.cs / DlssSRRuntimeService.cs / DLSSRRRuntimeService.cs ...  # 保持路径，按 CL-SESS/CL-RES 收口内部 helper
Editor/                            # 仍属 Assembly-CSharp-Editor-firstpass（除非 D-CL-14 批准加 asmdef）
  DlssRREditorHost.cs              # partial 主文件；.Native.cs 含 14 Glx + 6 Win32 本地 DllImport；.Recovery.cs/.Session.cs 无 DllImport；Glx DllImport 收口待做
  DlssRREditorHost.Native.cs / .Recovery.cs / .Session.cs # partial 分片；IssueRecoveryHint（.Recovery.cs:104）双 CommandBuffer 铁律保持
  DlssSREditorHost.cs              # 当前 14 个属性 = 8 Glx（GlxDLSSRREditorHost）+ 6 user32；Glx 导入收口待做
  EditorStreamlineJointSession.cs  # Editor 联合会话；当前 17 个属性 = 11 Glx + 6 user32
  DlssLogMenu.cs                   # 宿主目录日志开关菜单
  GlxDLSSRRWindowsPlayerBuild.cs   # Player 构建入口（BuildBatch 保留）
Tests/                             # 既有 asmdef 不动；当前 5 个 [Explicit] 隔离用例，非 Explicit 全量回归不得拉入
x86_64/                            # 只放部署需要的 DLL（两个主 DLL + 7 个 SL/NGX 运行时，共 9 DLL + 9 .meta）
```
HDRP 包 `Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/`（本地内嵌包，文件移动连 `.meta` 一起，GUID 不变）：
- `RenderPipeline/Camera/HDCamera.cs`：4 个 `DllImport` 清零改调 `Glx.DLSSRR.Runtime` 的曝光包装；`DlssCameraFramePlan` 快照字段/属性；既有 `m_RRActive`/`RRTargetSize`/`streamlineSRRouteActive` 判定不改。
- `RenderPipeline/Camera/DlssCameraFramePlan.cs`（新增，含 `DlssFrameRouteKind` 与 `DlssBypassMask` 定义或分文件）。
- `RenderPipeline/RenderPass/DLSSPass.RR.cs`（RR 薄桥 + `DLSSPass` 的 `RenderRRBeforePost` facade 入口）与 `DLSSPass.StreamlineSR.cs`（SR 后端主体，格式 switch 改薄转发，原方法名保留）。**原厂 `DLSSPass.cs` 已删除，当前仓库不存在该文件，本次清理也不新建 `DLSSPass.cs` 以免与已删上游文件混淆**（如需纯组织文件可新增 `DLSSPass.StreamlineSR.*.cs` partial 分片）。
- `RenderPipeline/RR/`：`RRInputCapture.cs`（内为 `internal readonly struct RRInputCapture`，`:9`）、`RRGuideResources.cs`、`RRGuideCoverageBuilder.cs`、`RRBranchProbe.cs`（诊断专用）路径保留；`RRGuideCapture.cs` 按 §6.6.1 拆 3 个 partial 文件（现有声明 `:325` 为 `internal sealed class RRGuideCapture`，拆分时改为 **`internal sealed partial class RRGuideCapture`**，且**每个分片都写 `internal sealed partial class RRGuideCapture`**，保持 `sealed`/`internal` 修饰一致）。
- 注意：部分类拆文件时，**所有分片必须写 `partial`**。若原类声明是 `public class RRGuideCapture` 而非 `partial`，拆分时需要给原声明和每个新分片都加 `partial` 关键字（这不改变类型签名，编译器合并为同一类型）。

---

### 2.3 模块间接口与数据流总览（跨层调用契约）

把整条链路按数据流向画成单向管道，便于子代理理解“哪一层能调用哪一层”：

1. **设置输入**：Pipeline Asset（`allowDLSSRayReconstruction`、`allowDLSSRRPresent`、`dlssRRRenderScale`、`dlssRRPreset`）+ `drs.enableDLSS`（SR）+ 用户选项 `DlssRRUserSettings`（CLI > PlayerPrefs > 资产，及 `lockMode`）→ `DLSSRRRuntimeService.ApplyPipelineRRSettings` / `SetPipelineAllowsRayReconstruction` / `SetPlayModeStreamlineSRQuality`（`Runtime` 层，无 D3D12 分配）。
2. **会话与 Present 通道建立**：Editor `EditorApplication.update`（`Assembly-CSharp-Editor-firstpass` 的 `DlssRREditorHost`/`DlssSREditorHost`）或 Player `AfterSceneLoad`/`Update`（`Runtime` 的 `DlssRRPlayerHost`/`DlssSRPlayerHost`）→ 检查 `RrHostRetirementFence.State == Ready`、`!NativeSR.BlocksRrHost`、资产开关、D3D12 非 batch、FrameDebugger 关 → 调 `NativeRREditorHostInterop` / `NativeSR` 的 native 接口建立 SL feature session、Present 观察桥（`CL-PBRIDGE-01`）与 EditorRegistration viewport。`presentCommon` 每帧一次由 Native Present 层保证（§4.2）。
3. **HDRP 相机帧循环（HDRP 层调用 Runtime 服务）**：
   - Phase 1（`HDRenderPipeline.cs:2344-2429` + `:2884`）：读 `effectiveDynamicResolutionSettings`、`ApplyPipelineRRSettings`、`PollGraphTransitionBeforeRrPin`（查 `RrHostRetirementFence` 状态）、`SetupRRCandidate` → `TryPinRRSize` → `BeginRRFrame` 写 `RRRequestedCandidate`；同时准备 SR DRS（`PrepareStreamlineSRResolution`）。
   - `HDCamera` 帧参数计算：依据 §6.1 三态确定 jitter/AA/SyncPoint（公式见 §6.4），生成 Phase 1 `DlssCameraFramePlan`。
4. **RenderGraph 录制与 Guide 捕获（HDRP 层）**：按 `C-ORD-01`（§6.3.3）捕获 deferred/forward/SSS/beforeTransparency/depthMotion guide（§6.6，`RRGuideResources` 持久租约 RT），同时 RR 旁路只由 `m_RRActive`（`DlssBypassMask`）控制（§6.2）。
5. **Phase 2 终检与 BeforePost 提交**：`Resize` → `FinalizeRRPreflight`（含曝光栅栏 `FreezeFor` + `TryResolve`、coverage/格式/尺寸门）→ `ApplyRRPreflight` 写 `m_RRActive` 并刷新 Phase 2 `DlssCameraFramePlan` → `RenderPostProcess` 中 `RenderRRBeforePost` 快照 `InputColor`、生成 `fallback` 与 `output` 兜底拷贝、通过 staged `beforePostAllocation` 调 `DlssRREditorRegistrationBackend.TrySubmitExecution`/`TrySubmitAllocation`（即 `CL-PASS-01` 的即时批次提交）→ SR 三注入点按 `StreamlineSRActiveRoute` 与 `RrHostRetirementFence` 状态走 `DLSSPass.StreamlineSR.cs` 提交。
6. **Native 执行（Native 模块层）**：Unity 渲染线程收到 Render Event（`CL-EVT-01`）→ 对应模块（`RrBatchAndRetirement` / `SrBackendReal` / Present）在非递归 `Guard` 保护下（`CL-LOCK-01`）校验票据/代际/资源描述 → 调 Streamline `slSetConstants`/`slDLSSDSetOptions`/`slSetTagForFrame`/`slEvaluateFeature`（或 SR 对应 API）→ 做 D3D12 状态请求与恢复（`RequestResourceState`/`NotifyResourceState`）→ 写 GPU fence 与回执状态。托管侧异步 `Pump` 轮询回执，驱动 `CL-RES-01` 的 release → destroy → ACK → close 闭环。
7. **退役与跨域恢复**：任一端请求停止 → 先完成 session/lease 退役验证 → 更新 `RrHostRetirementFence.Complete` / SR SessionState 与 quarantine 键 → Editor domain reload 后 `RrHostRetirementFence` 依据残留 reservation 决定 `HasOrphanedEditorReservation` / `BeginEditorRecovery` / `DrainingSafe`（`CL-RET-01`）。
---

## 3. Native C++ 方言、ABI 与导出契约（上）

> 本节把附件《大模型生成 Rust 比 C++ 可读性更好的原因》的结论转成 VS2022 / C++17 / MSVC 可执行、可静态检查的规则。附件核心判断是：模型生成 Rust 更清晰，不是因为 Rust 更“高级”，而是借用与所有权在类型里、错误只有一个通道、match 穷举、接口签名即契约。C++ 没有借用检查器与 `std::expected`（C++23），所以我们**只用 C++17 可落地、零模板元编程的子集**逼近这三点，并用 `dialect.toml` + 脚本 + CMake 开关做机器强制，绝不靠“提示词里求模型写干净点”。

### 3.1 C++ 受限方言（CL-CPP-01）

#### 3.1.1 工具链基线

- 语言标准：`/std:c++17`（`CMAKE_CXX_STANDARD 17`、`CMAKE_CXX_STANDARD_REQUIRED ON`、`CMAKE_CXX_EXTENSIONS OFF`）。C 公开头保持 C 兼容（`GlxDLSSRR.h` / `GlxDLSSSR.h` 只用 C 类型与 `extern "C"` 守卫，不 include STL）。
- 编译器宏集中定义在唯一平台头 `Native/src/platform/Platform.h`：最先 `#define NOMINMAX`、`#define WIN32_LEAN_AND_MEAN`、`#define VC_EXTRALEAN`，再 `#include <windows.h>`、`<d3d12.h>`、`<dxgi1_6.h>` 与 Streamline 头。**禁止业务文件自行 define `NOMINMAX` 或在业务宏里拼语句**。
- 严格开关分两档，防止第一天就被遗留代码几千条 warning 卡死：
  - **目标/全局基线**：`/W4`、`/permissive-`、`/Zc:__cplusplus`、`/utf-8`；`NOMINMAX` 由 `Platform.h` 或 CMake `target_compile_definitions` 统一给。
  - **严格集（strict sources）**：方言检查器管理的 `strict` 文件列表（所有新拆出的模块 `.cpp` 默认进入 strict）额外开启 `/WX`（仅对该 source file property 设置 `COMPILE_OPTIONS /WX`，或在检查器通过后再合入 strict 列表），禁用 RTTI（`/GR-`，纯搬移过渡期先在 strict 列表内验证 SL 头兼容，若 SL 头在 `/GR-` 下报错则把该宏检查保留在方言检查器、编译器保留 `/GR` 并在 `CL-B0` 记录证据——见下方诚实边界）。
  - **异常编译开关的诚实边界**：本方言**禁止在自有代码中写 `throw` / `try` / `catch` / `new (std::nothrow)` 以外的分配异常依赖**。但不要未经 `CL-B0` 验证就全局加 `/EHs-c-` 或 `_HAS_EXCEPTIONS=0`：Streamline 与 MSVC STL 部分头在 `_HAS_EXCEPTIONS=0` 下行为不同。`CL-B0` 必须在干净目录用最小 TU 验证“`/std:c++17 /permissive-` + 方言源码 0 `throw`”是否满足；若 STL/SL 头需要 `/EHsc`，就保留 `/EHsc` 由机器检查器保证自有源码零 `try/throw/catch`，并在公开 C 边界全部标 `noexcept`。这是比“文档写禁异常、编译器照单全收”更可靠的组合。
- 格式化：根目录（或 `Native/` 下，作用域覆盖 Native C++）提交 `.clang-format`：基于 `Microsoft` 风格微调（4 空格缩进、`ColumnLimit: 120`、指针左对齐 `int* p`、大括号 K&R 同现存代码、允许短函数单行、禁止继承怪异对齐）。纯搬移文件在**搬移完成后一次性** clang-format，搬移 diff 与格式化 diff 不混在同一逻辑提交/验收批次，保证审查者能核对“代码确实没改逻辑”。

#### 3.1.2 明确禁止清单（方言红线）

| 类别 | 禁止项 | 替代方案 | 检查方式 |
|---|---|---|---|
| 异常 | `throw`、`try`、`catch`（含 `catch(...)`）、`__try/__except`（平台 SEH 仅允许在专门隔离文件并登记） | 返回状态枚举 + 输出参数 `out`；C 边界 `noexcept` | checker 词法扫描（剥离注释/字符串） |
| 模板元编程 | SFINAE（`std::enable_if_t` 复杂约束）、`decltype` 推导接口、`if constexpr` 类型分支链、可变参数模板转发、CRTP | 普通函数、重载（最多 2 个直观重载）、显式接口结构 | checker 正则 + 人工审查 |
| 隐式转换与运算符重载 | `operator T()`、隐式构造多参数 `operator=`、`explicit` 以外的隐式转换构造 | 具名工厂 `FromRaw(...)` / `ToRaw(...)` | 头文件人工审查 + checker |
| 类型内省与多态滥用 | `dynamic_cast`、`typeid`、深继承树（继承深度 > 1，接口抽象除外且最多一层） | `enum class Kind` + `switch`（分支必须带 `default` 或显式全覆盖） | checker |
| C 风格强转与裸位操作 | `(Foo*)p`、`(int)x` C-style cast | `static_cast` / `reinterpret_cast` / `const_cast` 显式写出；`reinterpret_cast` 仅允许出现在 `NativeInterop` 句柄转换与 P/Invoke 边界适配文件（白名单文件列表） | checker 正则 `\(\s*[A-Za-z_][A-Za-z0-9_:<>]*\s*\*\s*\)` 报警人工核对 + `reinterpret_cast` 文件白名单 |
| 宏逻辑 | 宏内 `do { ... } while(0)` 多语句业务宏、条件编译散落 `#ifdef` 包业务分支、参数未括号宏 | `inline` 函数、`constexpr` 常量；编译期 feature 宏仅允许出现在 `CMakeLists.txt` / 顶层 build config 与明确列出的 `GLX_SR_HOST` 适配壳（见 §4.4 收敛方案） | checker 宏扫描（白名单：头文件 include guard、`NOMINMAX` 等平台宏、`UNITY_INTERFACE_API`） |
| 热路径堆分配与重容器 | Render Event 回调内 `new`/`delete`/`malloc`/`free`、`std::vector` push 触发扩容、`std::map`/`std::unordered_map`/`std::string` 拼接、`std::function` | 预分配固定容量数组/环（`std::array<T, N>`）、预分配 descriptor/tag 池、`SlotMap`（见 3.1.6） | 模块热路径函数 `noexcept` + 文件级 checker 禁 `new/delete/malloc/free/std::function`（白名单豁免冷启动 init 函数，按函数区间标注 `// dialect: cold-init` 并受 checker 区间识别） |
| 所有权暧昧 | 跨 ABI `std::shared_ptr`、裸 `new` 返回给调用方、同一指针两处 `delete` | 内部 `std::unique_ptr<T>`（仅冷路径创建/销毁）或固定池槽位索引；COM 用 `Microsoft::WRL::ComPtr<T>` 或自有薄 RAII `ComPtr` | checker 禁跨公开头 `shared_ptr`/`weak_ptr`/`unique_ptr` |
| 命名空间污染 | `using namespace std;`、`using namespace sl;` 写在头文件或函数外全局作用域 | 局部 `using` 或显式限定 `sl::` | checker |
| 指针算术与多余判空 | `p++` 遍历字节、`const T&` 引用参数再做 `if (&x == nullptr)` 装饰性判空 | 下标 `arr[i]`；引用参数契约即非空 | checker 与代码评审 |

#### 3.1.3 参数四角色（把 Rust `let` / `inout` / `sink` / 引用借用在 C++ 里固定下来）

C++ 最大的可读性噪音是“一个 `T*` 既可能只读、又可能被改、又可能拿走所有权、还可能是 nullptr”。本方言规定所有内部 C++ 函数参数只允许以下四种角色，并在**调用点语法上就能看出角色**：

| 角色 | C++ 类型写法 | 空值规则 | 调用点写法 | 语义与约束 |
|---|---|---|---|---|
| `in`（只读借用，对应 `let`） | 标量/枚举/POD 小值（≤16B）：`T value`；结构体：`const T& in` | 永不为空（引用本身保证） | `Foo(x, opts)` | 函数不得修改；不得保存引用地址到全局或跨帧对象（同步调用借用） |
| `inout`（可变借用，对应 `inout`） | `T* inoutXxx`（**必须用指针而非引用**） | 内部调用者保证非空；公开边界检查一次并返回 `InvalidArg` | `Foo(&x)` | **看见 `&x` 就知道 x 会被改**。名字以 `inout` 开头（如 `inoutState`），函数内只允许原地更新允许字段 |
| `out`（写入结果，对应 `let mut` 由函数写满） | `T* outXxx` | 公开边界检查非空；内部保证非空 | `Foo(&result)` | **只在返回成功时写入有效值**（统一约定 `Ok` 才写 `*outXxx`；若某 ABI 家族历史约定“失败也清零”，仅限该 ABI 边界 wrapper 遵守，不得混进内部函数）。未返回成功时调用方不得读取 `out` |
| `sink`（所有权消费，仅内部） | 冷路径 RAII 对象按值传：`ComPtr<T> sinkTex`、`std::unique_ptr<T> sinkObj`；或明确注释的池句柄移动 | 视接口契约 | `Foo(std::move(p))` | 调用后原对象失效；**绝不跨 `extern "C"`**，外部句柄一律用整数 ticket / 世代句柄（§3.1.6） |

补充第 5 类 —— `borrow`（跨帧非拥有引用，如 Native 持有 Unity 纹理指针快照或 Streamline viewport）：这种跨生命周期的关系**禁止用裸 `T*` 成员直接表达“我拥有”**，必须在成员声明旁写统一格式注释 `// borrow: owner=<OwnerType>, lifetime=<condition>`，并在结构体命名上以 `Borrowed...` 或字段后缀 `View`/`Ref` 标明。跨帧校验资源是否仍有效时，必须连同 `generation` 一起比较，不得只比指针地址（防 Unity 重建 RT 后地址复用）。

正例（内部核心函数，非 C ABI）：

```cpp
// Native/src/core/FrameConstants.h
struct FrameInputSnapshot; // 前向声明

[[nodiscard]] RrCoreStatus BuildFrameConstants(
    const FrameInputSnapshot& in,     // in：引用，永不判空，函数不改
    float preExposureMultiplier,      // in：小标量按值
    FrameConstantsPod* outConstants)  // out：仅 Ok 时写入，调用点 &result 可见
    noexcept;                         // 不抛异常；返回状态，不返回裸指针

// 调用点：
FrameConstantsPod constants{};
const RrCoreStatus st = BuildFrameConstants(input, exposureMul, &constants);
if (st != RrCoreStatus::Ok)
    return Fail(stage, st); // 唯一错误通道
```

反例（方言禁止）：

```cpp
// 坏味道 1：一个 bool 同时表达“参数非法/设备丢失/SDK eError...”，调用方只能猜
bool DoThing(Thing* a, Thing* b, Thing* c); // b 只读还是 inout？c 可空吗？
// 坏味道 2：装饰性判空 + 吞错 + 自动重试
if (!a || &b == nullptr) { try { RetryOnce(a); } catch (...) { return false; } }
```

#### 3.1.4 单通道错误模型（`Result` 思想在 C++17 的落地）

- 内部核心统一使用**一个**状态枚举返回（`[[nodiscard]]`，类型 `enum class RrCoreStatus : uint32_t`；SR 侧 `enum class SrCoreStatus : uint32_t`），输出统一走 `out` 参数。**不引入第二套 `bool`/`HRESULT`/异常混用**：模块内部凡可能失败的函数都返回 `...CoreStatus`，不写 `bool TryXxx(...)` 然后靠 `out` 或全局 `lastError` 传原因。
- 与 C ABI 的关系：C ABI 边界的公开枚举（`GlxRRResult`、`GlxSRResult`/`SrApiResult` 等，数值见公开头）**一个数值都不改**。内部 `RrCoreStatus`/`SrCoreStatus` 通过唯一映射函数 `ToAbiResult(RrCoreStatus) noexcept` 转成公开 C 枚举；映射表用 `switch` 写全每个枚举值，配 `static_assert` 或单元测试保证无遗漏。禁止在内部深层函数直接返回 `S_OK`/`E_FAIL` 或 `sl::Result` 而不映射。
- 诊断信息（reason 字符串、底层 `sl::Result`、上次 `GetLastError()`）：集中存于模块上下文结构体的固定字段 `DiagInfo lastDiag`（固定 `char reason[192]` 缓冲 + `int32_t slResult` + `uint32_t win32Error` + `uint32_t stageCode`），由公开导出函数一次性拷贝给调用方提供的 UTF-8 缓冲（见 `CL-ABI-01`）。错误路径**只写一次 `lastDiag`**，不准每层 `sprintf` 拼一遍把根因覆盖成笼统的 `"failed"`。
- 不存在 `std::expected`：不要为了模仿 Rust 手写一个带 variant/exception 的 `Expected<T,E>` 模板库；`status` + `out` 就是 C++17 下最直白、模型最难写歪的形式。

#### 3.1.5 字符串、缓冲区与容器规则

- **C ABI 字符串边界**：输入字符串一律 `const char* utf8, uint32_t byteLength`（或纯 NUL 结尾只读指针的既有 ABI——既有 ABI 保持原签名不动）+ 最大长度上限（如 1024 字节），内部用只读 `StrView { const char* data; uint32_t size; }` 包装（`StrView` 非拥有，禁止存储超过调用期）。输出字符串一律由调用方分配缓冲并传 `char* outBuf, uint32_t capacity`；native 写 UTF-8 与 NUL 结尾，返回所需字节数或 `Ok`/缓冲不足状态码。**禁止把 `std::string.c_str()` 的指针跨调用返回**。
- **内部字符串**：热路径（每帧 constants/tag/dispatch/render event）一律固定缓冲 `char[N]` 或整数枚举 code，禁止 `std::string` 格式化、`snprintf` 拼每帧日志；日志只在首次失败/状态变化/显式诊断开关开启时生成。冷路径（Editor 初始化、一次性配置解析）可用 `std::string`，但必须留在冷路径函数。
- **容器**：固定容量集合优先 `std::array<T, N>` + `uint32_t count`（显式容量上限，溢出返回 `CapacityExceeded` 状态而不是扩容）；FIFO/提交环使用固定容量环形结构（如现有 `SubmissionRing` 抽成独立非模板或单一实例类型）；主线程冷路径可用 `std::vector<T>`（`reserve` 一次），禁止跨 ABI 暴露任何 STL 容器。

#### 3.1.6 句柄与代际索引（防 ABA / 悬垂 ticket）

- 对外 C ABI 继续使用现有 `int32_t ticket`、`uint64_t generation` 等（不改 ABI）。
- 内部跨模块引用 session、viewport generation、lease、submission slot 时，统一用 64 位值类型句柄：

```cpp
struct GenerationHandle {
    uint32_t index;      // 槽位下标
    uint32_t generation; // 槽位分配代次，回收后递增；0 为无效句柄
};
constexpr GenerationHandle kInvalidHandle{0, 0};
```

- 存储用**固定容量 `SlotMap` 模式**（非模板元编程，按具体元素类型写一个直白 struct 或用简单值类型模板 `template<typename T, uint32_t Capacity> struct FixedSlotMap`，只允许这两种无约束模板）：`slots[Capacity]` 每项含 `uint32_t generation; bool occupied; T value;`；`Insert` 找空槽并递增 generation，`Resolve(handle)` 必须同时核对 `index < Capacity`、`occupied` 与 `slots[index].generation == handle.generation`。这直接消灭 GPT 代码里常见的“旧 ticket 撞上复用下标 / 旧指针地址复用”一类隐患。注意：`generation` 回绕到 0 时跳过一个值，永不产出 0 代次。
- 锁内只放纯内存表操作；`Resolve` 返回的 `T*` 只在**持锁期间**使用，绝不把槽内指针带出锁外异步用（跨帧持有的资源用 `ComPtr` 拷贝或 Unity RT lease 引用）。

#### 3.1.7 命名、注释与可见性

- 命名空间：内部模块用短命名空间 `glx::rr`、`glx::sr`、`glx::host`、`glx::present`、`glx::abi`。跨模块内部共享声明放 `Native/src/internal/*.h`；单文件私有 helper 放 `.cpp` 顶部匿名命名空间或 `static`。**禁止测试代码再依赖主 `.cpp` 匿名命名空间内部符号**（解耦方案见 §4.3 与 §7）。
- 函数命名：动词 + 名词（`BuildFrameConstants`、`ResolveLease`、`ReleaseSlot`）；查询布尔用 `IsXxx`/`HasXxx`/`CanXxx`；禁止 `DoIt`、`ProcessData`、`Helper2`、`TempFunc` 类无语义命名。
- 常量与枚举：枚举统一 `enum class Xxx : uint32_t`（与 C ABI 交互处显式 `static_cast`）；禁用 `#define MAX_FRAMES 4` 常量宏，用 `constexpr uint32_t kMaxFrames = 4;`（`constexpr` 函数允许，仅限纯计算单行/纯表达式，禁宏逻辑）。
- 注释原则：**默认少写注释**，只写三类非显然信息：(1) 上游契约 ID 引用（如 `// C-LIFE-01: handed batch never re-sent`）；(2) 生命周期/所有权约束（`// borrow: ...`、锁前置条件 `// Requires: g_SessionLock held`）；(3) 反直觉的规避（如 `issueKind==6` boundary 必须在独立 CommandBuffer 的原因）。禁止逐行解释 `if (x) // x 不为空` 或复制函数名当注释。

### 3.2 机器强制：`dialect.toml` 与检查器

放在仓库中的工具资产（路径归 `CL-PAR-01` 指定 Owner 独占）：

| 文件 | 职责 |
|---|---|
| `Assets/Plugins/Glx.DLSSRR/Native/dialect.toml` | 方言配置：严格目录/文件清单、纯搬移豁免清单、禁词与正则规则、允许的宏白名单、`reinterpret_cast` 白名单文件、热路径函数区间标记规则 |
| `Tools/dialect/check_dialect.py`（仓库级 `Tools/` 或插件 `Native/tools/check_dialect.py`，本设计选定后者：`Assets/Plugins/Glx.DLSSRR/Native/tools/check_dialect.py`，随插件目录一起走） | Python 3 标准库零依赖脚本：剥离 `//` 与 `/* */` 注释及字符串字面量后扫描禁词；检查 `strict` 文件是否满足 `/WX` source property；输出结构化 JSON 报告（`file, line, rule_id, snippet`）并以退出码 `0`（通过）/ `1`（违规）/ `2`（配置错误）退出 |
| `Assets/Plugins/Glx.DLSSRR/Native/.clang-format` | 统一格式化配置（`git diff` 可校验） |

`dialect.toml` 目标内容结构（schema 定义如下；初始文件列表与 strict/grandfather 名单在 Wave 1 定稿、在 `CL-B1` 冻结；`CL-B0` 只采集基线测量）：

```toml
version = 1
standard = "c++17"

# 纯搬移豁免：仅允许把既有代码原样搬进来时挂名；每次逻辑改写该文件后必须移入 strict。
# 规则：豁免清单只能单调缩小，新增文件默认 strict；Integrator 在 CL-B2 核对豁免清单 diff。
[[grandfather]]
file = "src/core/RrSubmissionRing.cpp"   # 示例占位格式，正式路径在 Wave 1 登记、Wave 2 拆分后按纯搬移映射表核对更新
reason = "pure-motion extraction from GlxDLSSRR.cpp (no logic edit)"
expires_before_barrier = "CL-B4"        # 到 CL-B4 仍未收敛需 Owner 显式豁免，不得静默延期

[rules]
forbid_tokens = ["throw", "try", "catch", "dynamic_cast", "typeid"]
forbid_patterns = [
  "using\\s+namespace\\s+",
  "std::(function|shared_ptr|weak_ptr)\\b",
  "if\\s+constexpr\\b",
  "std::enable_if",
]
# 热路径/strict 附加禁止（允许 // dialect: cold-init 开始到 // dialect: end 区间豁免 new/malloc 类）
strict_only_patterns = [
  "\\b(new|delete)\\b",
  "\\b(malloc|calloc|realloc|free)\\s*\\(",
]
reinterpret_cast_allowlist = [
  "src/abi/",            # extern "C" 与 Unity 指针转换适配层
]

[macros]
allow_define_prefixes = ["GLX_", "NOMINMAX", "WIN32_LEAN_AND_MEAN", "VC_EXTRALEAN", "_CRT_SECURE_NO_WARNINGS"]
allow_undef = true
```

配套检查器纪律（`CL-CPP-01` 的一部分）：
1. **正则只是辅助，不是谎言发生器**：脚本在报告头部必须声明覆盖范围（词法级禁词/模式/宏扫描 + CMake strict source 属性核对）；对每个 strict 文件尝试用 VS2022 自带 `/analyze` 或可用的 `clang-tidy`（若 `CL-B0` 探测到环境存在）做增强检查（`cppcoreguidelines-no-malloc`、`cppcoreguidelines-owning-memory` 仅按警告白名单参考，避免误报 RAII），缺工具时明确记录 `clang-tidy: unavailable`，不伪造结果。
2. **编译期兜底**：strict 文件在 CMake 中按 source file property 设置 `COMPILE_OPTIONS`（`D-CL-09` 选 A 时为 `"/WX;/permissive-"` 并按 `D-CL-09` 决定 `/GR-`，选 B 时不含 `/WX`；本属性统一由当波 `CMakeLists.txt` 的唯一 Owner 写入，`dialect.toml` 的 strict 列表与 CMake 属性的双向一致性由 `check_dialect.py` 与 `CL-B2` 核对，禁止两个子代理同改 `CMakeLists.txt`）；`static_assert` 用于结构体尺寸与 `offsetof`（见 `CL-ABI-01`）。
3. **防悄悄扩大豁免**：`CL-B2` 屏障核对 `git diff` 中 `dialect.toml` 的 `[[grandfather]]` 条目数变化：只能减少或保持，增加必须带 Owner 批准说明。
4. **诚实记录 C++ 做不到的 Rust 保证**：C++ 没有编译器借用检查器，所以本设计用“`in` 用 `const T&`（禁止存地址）+ 跨帧只用 `borrow` 注释与 `GenerationHandle` + `out` 用 `&` 调用点显形”三条规则补偿；文档不宣称达到了 Rust 编译器的内存安全保证。

### 3.3 C ABI 结构与导出函数规范（CL-ABI-01）

1. **链接与调用约定**：
   - 所有公开导出函数必须写 `extern "C"`，并通过统一宏导出：
     `#define GLX_API extern "C" __declspec(dllexport)`（过渡到 `.def` 后改为 `GLX_API` 不带 `dllexport` 或仅声明宏，见 `CL-EXP-01`）。
   - 普通函数调用约定统一宏 `GLX_CALL`（Windows x64 下为单一调用约定，但显式写 `__cdecl` 保持与现存导出一致——审计已确认现存普通导出如 `glx_rr_host_diagnostics_v1` 为 `__cdecl`，而 03 DESIGN 文字写 `__stdcall`；在 x64 上两者二进制等价，统一用宏写明 `__cdecl` 消除文字歧义，不改变 x64 ABI）。`#pragma pack(push, 8)` 与 C# `[StructLayout(LayoutKind.Sequential, Pack = 8)]` 配对，收尾必须 `#pragma pack(pop)`。
   - **Unity 渲染事件回调是显式例外**：传给 `GL_IssuePluginEvent` 的回调类型与调用约定必须使用 Unity 头定义的 `UNITY_INTERFACE_API` / `UnityRenderingEvent`（`void (UNITY_INTERFACE_API*)(int eventId)` 与 `UnityRenderingEventWithData`），`data` 宽度与 Unity `void*` 转换显式 `reinterpret_cast`（放在 `src/abi/` 允许清单内）。Render Event 入口必须 `noexcept`（C++ 实现侧声明，兼容函数指针签名转换在同一处完成），内部任何失败只写诊断并录 fallback，绝不让异常穿出回调。
2. **POD 结构规则**：
   - 每个公开 DTO 首字段为尺寸字段（沿用各族现有字段名与类型，如 SR `SrHeaderV1{uint32_t structSize, uint32_t abiVersion}` 或 RR 的 `uint64_t structSize` 字段——**新结构统一 `uint32_t structSize` 放 offset 0，既有结构绝不改字段类型**）。
   - 公开头中使用固定宽度整型（`uint32_t`/`int32_t`/`uint64_t`/`uint8_t`），禁止 `long`、`unsigned long`、`bool` 跨 ABI（C# `bool` 默认 4 字节且易错，跨 ABI 一律 `uint32_t`）。
   - 布局校验双端机器化：C++ 公开头下方集中放 `static_assert(sizeof(...) == N)` 与 `static_assert(offsetof(T, field) == M)`；C# 侧放对应的 EditMode 布局自检测试（集中一个测试类 `NativeAbiLayoutTests`，用 `Marshal.SizeOf` 与 `Marshal.OffsetOf` 对关键结构体逐一核对，覆盖现有所有 P/Invoke struct，而不只抽查）。
   - 输入结构在 native 读取前必须验证 `structSize >= 期望最小尺寸`；版本不认识的 `abiVersion` 返回公开 `InvalidArg` 枚举值。所有导出函数入口对指针参数做非空检查并返回参数错误码，禁止裸解引用（“公开边界校验一次，内部引用不再装饰性判空”）。
3. **字符串与句柄**：
   - 句柄/指针跨 ABI 用 `uint64_t`（或 `uintptr_t` 固定为 `uint64_t`）显式 `reinterpret_cast` 转换；外部传入的 `ID3D12Resource*`/`ID3D12CommandList*` 在使用前必须按各上游契约核对是否为当前 retained/registered 实例，**不信任调用方自报指针就直接解引用**（沿用现有 `matchesSyntheticTexture` / view proof 思想）。
   - 结果码返回公开 C 枚举值，成功统一 `0`（若某族成功码非 0 属历史特例则保持并在公开头注明；现有 RR `RRResult.Ok` 与 SR `SrApiResult` 0=Ok 均为 0）。
4. **DLL 装载与生命周期**：`UnityPluginLoad` / `UnityPluginUnload` 各自独立导出（`GlxDLSSRR.dll` 与 `GlxDLSSRREditorHost.dll` 若都导出 `UnityPluginLoad`/`UnityPluginUnload`，其内部状态必须各自独立或显式标记共享，禁止假设只有一个插件实例加载；当前部署现状以 §3.4 实测为准）。`UnityPluginUnload` 只做标记停止与登记清理，**不在 Unity 卸载锁内同步等待 GPU fence 或调 `slShutdown`**（避免死锁）；真实退役走显式 host close/retirement 流程（`C-LIFE-01` / `CL-RET-01`）。
5. **结果码枚举数值域隔离（`RRResult` ≠ `SrApiResult`）**：RR 的 `RRResult` 与 SR 的 `SrApiResult` 数值含义不同——例如 `RRResult.Pending = 8`、`RRResult.Device = 5`，而 `SrApiResult.Pending = 7`、`SrApiResult.DeviceLost = 8`；`Editor/DlssSREditorHost.cs:23` 的 `PendingStatus = 8` 是 RR 桥调用的 Pending 码而非 SR 枚举。**禁止合并两组枚举、禁止把 SR 返回值直接 cast 成 `RRResult` 比较**（`SR-ABI-01` 各自布局各自解释）。SR 的 4 个固定输入/输出 RT 格式与事件 ID 偏移（`srHostEventBase + 1/+2/+3`）同理冻结，不在清理中调整。
### 3.4 双 DLL 导出白名单与孤儿治理（CL-EXP-01）

#### 3.4.1 现状盘点（已在源码与已安装 PE 双向核实）

- 已安装 PE 导出表实测（Python PE 解析，当前部署 DLL）：`__declspec(dllexport)` 全量溢出且 `.def` 白名单尚未接入。
  - `x86_64/GlxDLSSRR.dll`：**66** 个导出 = **2** 个 Unity 入口（`UnityPluginLoad`、`UnityPluginUnload`）+ **18** 个 `glx_sr_*_v1` + **41** 个 `glx_rr_editor_host_*` + **5** 个基础 `glx_rr_*`（`glx_rr_get_last_error`、`glx_rr_get_host_device_generation`、`glx_rr_get_optimal_settings`、`glx_rr_get_optimal_settings_range`、`glx_rr_present_common_health_v1`）。
  - `x86_64/GlxDLSSRREditorHost.dll`：**67** 个导出 = 与上完全相同的 66 个 + **唯一新增 1 个** `glx_rr_editor_host_rr_restart_with_resident_ngx_v2`（`GlxDLSSRR.cpp:935`，`GLX_RR_EDITOR_HOST` 下编译；两个部署 DLL 均定义 `GLX_RR_UNITY_HOST`，EditorHost 另定义 `GLX_RR_EDITOR_HOST`，已无 `GLX_RR_DEV_HOST` 等 flavor 宏）。源码与部署 DLL 中不存在 legacy 基础导出、`glx_rr_editor_host_force_reset`、`glx_sr_force_reset_v1`、`glx_sr_test_stage_retirement` 与 witness `glx_rr_test_*`。
- **精确导出名单与 C# 声明对账**（以下计数均已脚本逐符号核验）：
  - **5 个基础 `glx_rr_*` 导出**（两 DLL 全有）：`glx_rr_get_last_error`、`glx_rr_get_host_device_generation`、`glx_rr_get_optimal_settings`、`glx_rr_get_optimal_settings_range`、`glx_rr_present_common_health_v1`。以下 legacy 项不在当前导出集与白名单内：`glx_rr_init`、`glx_rr_shutdown`、`glx_rr_set_d3d12_device`、`glx_rr_query_support`、`glx_rr_create_viewport`、`glx_rr_allocate_viewport`、`glx_rr_update_viewport`、`glx_rr_destroy_viewport`、`glx_rr_get_state`、`glx_rr_submit_frame`、`glx_rr_get_submission_result`、`glx_rr_prepare_allocation_only`、`glx_rr_prepare_shutdown`、`glx_rr_prepare_release`、`glx_rr_get_release_receipt`、`glx_rr_cancel_unhanded_batch`、`glx_rr_begin_retirement`、`glx_rr_ack_host_retired`、`glx_rr_register_resource_generation`、`glx_rr_get_render_event_func`、`glx_rr_host_diagnostics_v1`。`RuntimeW1Tests.X64LayoutAndImportMetadataWithoutLoadingLibrary()`（`RuntimeW1Tests.cs:1126`）校验 7 项保留签名（`glx_rr_get_optimal_settings`、`glx_rr_get_optimal_settings_range`、`glx_rr_get_last_error`、`glx_rr_get_host_device_generation`、`glx_rr_editor_host_joint_status`、`glx_rr_editor_host_joint_stop_feature`、`glx_rr_editor_host_end_user_execution`）且断言 Editor 构建下 Library 为 `GlxDLSSRREditorHost`、`StdCall`、`ExactSpelling`，并以黑名单确认 `glx_rr_init`/`glx_rr_shutdown`/`glx_rr_create_viewport`/`glx_rr_submit_frame`/`glx_rr_get_render_event_func`/`glx_rr_editor_host_force_reset`/`glx_rr_host_diagnostics_v1` 不再被导入。
  - **18 个 `glx_sr_*_v1` 导出**（两 DLL 全有，精确 18 个）：`glx_sr_ack_host_retired_v1`、`glx_sr_begin_handoff_v1`、`glx_sr_begin_retirement_v1`、`glx_sr_cancel_unhanded_batch_v1`、`glx_sr_complete_handoff_v1`、`glx_sr_get_close_result_v1`、`glx_sr_get_frame_result_v1`、`glx_sr_get_optimal_settings_v1`、`glx_sr_get_recorded_frame_v1`、`glx_sr_get_release_receipt_v1`、`glx_sr_get_render_event_v1`、`glx_sr_joint_active_session_v1`、`glx_sr_prepare_close_v1`、`glx_sr_prepare_frame_v1`、`glx_sr_prepare_release_v1`、`glx_sr_query_support_v1`、`glx_sr_reserve_viewport_v1`、`glx_sr_session_open_v1`（不含 `glx_sr_force_reset_v1`）。18 个均在 `NativeSR.cs`（Library 按 `UNITY_EDITOR` 条件选择）声明，`session_open` 以 `OpenSessionNative` + `EntryPoint = "glx_sr_session_open_v1"` 映射。
  - **`glx_rr_editor_host_*` 导出**：主 DLL 41 个、EditorHost DLL 42 个（多 `glx_rr_editor_host_rr_restart_with_resident_ngx_v2`）；`NativeRREditorHost` 类（`NativeRR.cs:96`，Library 按平台条件选择：Editor → `GlxDLSSRREditorHost`，Player → `GlxDLSSRR`）声明 44 个导入（39 个 `glx_rr_editor_host_*` + 5 个基础 `glx_rr_*`），外加 `Editor/DlssRREditorHost.Native.cs` 14 个本地 Glx 声明（含 `rr_restart_with_resident_ngx_v2`、`stage_exposure_fence`/`exposure_fence_result` 之外的 present/reset/log 等公共入口）、`Editor/DlssSREditorHost.cs` 8 个、`Editor/EditorStreamlineJointSession.cs` 11 个（三者与 `NativeRREditorHost`/`NativeSR` 在 Editor 下同绑 `GlxDLSSRREditorHost`）；`HDCamera.cs` 的 `stage_exposure_fence`/`exposure_fence_result` 按 `UNITY_EDITOR_WIN` 选择 `GlxDLSSRREditorHost` 或 `GlxDLSSRR`。
- **各库被 C# `DllImport` 精确需求集合（决定默认 `.def` 基线 = 现网 PE 全集的理由）**：
  - 非测试 C# 按编译平台解析 Library 后，对 `GlxDLSSRR` 的需求共 **64 个唯一符号**（`NativeRREditorHost` 的 44 个 `glx_rr_*` + `NativeSR` 的 18 个 `glx_sr_*_v1` + `HDCamera` 的 `stage_exposure_fence`/`exposure_fence_result` 2 个；`observation_event`/`get_host_device_generation` 已在 44 个内），恰好等于主 DLL 的 64 个 `glx_*` 导出，只余 2 个 Unity 入口；Editor 侧对 `GlxDLSSRREditorHost` 的需求为 48 个（44 + `rr_restart_with_resident_ngx_v2` + `stage_exposure_fence`/`exposure_fence_result` + `glx_sr_joint_active_session_v1`）再叠加 `NativeSR` 的全部 18 个 SR 导出，覆盖 EditorHost DLL 的全部 65 个 `glx_*` 导出，只余 2 个 Unity 入口。即当前不存在“部署导出无人声明”的孤儿。
  - **测试 `DllImport` 现状**：测试侧 `DllImport` 为 **0 个**；两个部署 DLL 中也不含任何 `glx_rr_test_*` 导出。
- **孤儿/低引用候选分类**：当前无零引用导出（不存在 `glx_rr_editor_host_force_reset`、`glx_sr_force_reset_v1`、断开的离线视口接口、legacy 基础导出或探针导出）；5 个基础 `glx_rr_*`、18 个 `glx_sr_*` 与 41/42 个 `editor_host_*` 均被非测试 C# 按平台绑定覆盖。
  - 探针/见证专用目标均不存在（无 `GlxDLSSRRN0Probe.dll`、`GlxDLSSRRN0SLDiagnostic.dll`、`GlxDLSSRRN3Preflight.dll`、`GlxDLSSRRN3Live.dll`、`GLX_RR_UNITY_HOST_WITNESS`、`glx_rr_test_*`）；`x86_64/` 只有 9 个部署/运行库 DLL。

#### 3.4.2 三条不可违反的导出保护红线

1. **按真实调用与库名分组，绝不按 `editor_host_*` 或 `glx_rr_` 前缀一刀切删除**：主 DLL 与 EditorHost DLL 仍都包含 `editor_host_*`（41/42 个）；Player 构建下 `NativeRREditorHost` 在 `GlxDLSSRR` 上声明 39 个 `editor_host_*` 导入并配合 `HDCamera` 的 2 个曝光栅栏声明覆盖主 DLL 全部 41 个 `editor_host_*`，Editor 构建下同一组声明改绑 `GlxDLSSRREditorHost`（§1.2）。因此任何按前缀从主 DLL 剥离 `editor_host_*` 或 `glx_rr_` 的方案一律禁止。
2. **不改既有导出函数的 C ABI 签名与数值**：导出收口阶段只增删“是否导出”（`.def` 白名单），不改函数名拼写、不改参数类型/顺序、不改 `enum` 数值、不改 `structSize`。
3. **`__declspec(dllexport)` 与 `.def` 二选一**：Wave 1 建立 `Native/exports/GlxDLSSRR.def` 与 `Native/exports/GlxDLSSRREditorHost.def` 两份显式 `EXPORTS` 清单并挂到对应 target。若头文件仍保留 `__declspec(dllexport)`，MSVC 链接器会合并二者导致 `.def` 白名单形同虚设。因此规则是：**在 `GlxDLSSRR.h` / `GlxDLSSSR.h` 中把 `GLX_RR_API` / `GLX_SR_API` 宏统一定义为空（不在本仓内部编译定义 `__declspec(dllimport)`），导出面 100% 由 `.def` 文件决定**。迁移时两步走：先开 `.def` 同时核对合并导出集合 == 基线，再在单独纯机械任务中移除源码头部的 `__declspec(dllexport)` 并复验 `V-PE` 集合仍与基线完全一致。

#### 3.4.3 `.def` 分块与目标白名单

两份 `.def` 文件内部必须用注释分段标明归属域（便于评审 diff 与后续拆分），每段列出精确符号名（不加前导下划线）：

- `.def` 分组注释段（初稿由 Wave 1 `tools/pe_exports.py` 从 `CL-B0` 基线 PE 导出集合自动生成并人工复核）：
  - `; --- unity_entry ---`：`UnityPluginLoad`、`UnityPluginUnload`；
  - `; --- rr_base ---`：5 个基础 `glx_rr_*`（`get_last_error`、`get_host_device_generation`、`get_optimal_settings`、`get_optimal_settings_range`、`present_common_health_v1`；legacy 基础导出不列入）；
  - `; --- rr_editor_host ---`：`GlxDLSSRR.def` 41 个、`GlxDLSSRREditorHost.def` 42 个 `glx_rr_editor_host_*`（差项为 `glx_rr_editor_host_rr_restart_with_resident_ngx_v2`）；
  - `; --- sr_v1 ---`：上述精确 18 个 `glx_sr_*_v1` 导出（含 `glx_sr_joint_active_session_v1`，不含 `glx_sr_force_reset_v1`；`.def` 与当前 66/67 PE 导出集用 `V-PE` 双向集合差机器核对，不靠人工数行数）。
- **孤儿处置闭环**：
  - 任何删除一个 C 导出 `foo` 的改动，必须在同一个原子任务/同一 Wave 内完成闭环：`.def` 移除 `foo` → 删除 `GlxDLSSRR.h`/`GlxDLSSSR.h` 声明 → 删除 `.cpp` 定义 → 全仓 grep 确认 0 代码引用（若文档引用，必须走 `D-CL` 决策流程，绝不私改 02/03 文档） → 同步更新 `RuntimeW1Tests.X64LayoutAndImportMetadataWithoutLoadingLibrary()` 的 `expected` 数组与 `NativeAbiLayoutTests`（若有）→ `V-PE` 验证“仅减少了批准删除的符号，其它符号一个不少” → EditMode `V-EM` 差集验证。
  - **只删 C# 的 `DllImport` 声明不会少任何 PE 导出，只删 PE 导出而留 C# `DllImport` 也不会在编译期报错**——后者会在测试或用户运行到对应调用点时才抛 `EntryPointNotFoundException`。所以“导出减少”和“C# 调用点/测试 pin 同步”必须由同一 Owner 在同一提交内完成，不可跨并行子代理分工。

---

### 3.5 Render Event 偏移与回调契约（CL-EVT-01）

Render Event 是 Unity 渲染线程调进 Native 的唯一通道。偏移错位、同事件重复挂载或 `ConfigureEvent` flag 覆盖会直接导致 D3D12 状态损坏或静默丢命令。本节冻结基线数值与约束。

#### 3.5.1 RR 事件偏移表（基线真实值，`base = unityHost.eventId`）

`unityHost.eventId` 通过 `graphics->ReserveEventIDRange(...)` 预留。当前两个部署 DLL 均只定义 `GLX_RR_UNITY_HOST`（EditorHost 另定义 `GLX_RR_EDITOR_HOST`），无 `GLX_RR_DEV_HOST`/`GLX_RR_PLAYER_DEV_HOST`/`GLX_RR_EDITOR_DEV_HOST`/`GLX_RR_UNITY_HOST_WITNESS` 分支：
- 当前 `UnityPluginLoad`（`GlxDLSSRR.cpp:648`）对 RR 宿主只调用 `ReserveEventIDRange(1)` 取回 `base`，而 `unityHostEvent`（`:366-382`）在 `GLX_RR_UNITY_HOST` 下仍对 `base+1..base+7` 调 `ConfigureEvent`，`stage_sdk_start_v2`/`stage_sdk_stop_v2` 仍返回 `base+1`/`base+2` 等偏移；SR 侧另调用 `srHostEventBase = ReserveEventIDRange(4)`（`:650`），`GetRenderEvent` 返回 `srHostEventBase + eventKind`（`+1..+3` 配置事件，见 §3.5.4）。
- **预留计数与偏移面现状**：RR 只显式预留 1 个却沿用 `+1..+7` 的事件注册；后续修改预留或偏移前必须先按 Unity `ReserveEventIDRange` 语义复核，不得再减少预留或改变既有偏移数值。

| 偏移 | 宏/内部常量名 | 回调函数（C++） | D3D12 `ConfigureEvent` flag（`GlxDLSSRR.cpp:366-382`） | `eventId/data/list` 契约要点 | 备注 / 产生位置 |
|---|---|---|---|---|---|
| `+0` | `h.eventId`（base） | `UnityRenderEvent` / 宿主生命周期回调（`h.eventId` 分发器） | 默认（不加 `modifies`/`boundary`） | 由 `UnityPluginLoad` 注册的 `GLX_RR_EVENT_*` 生命周期入口调用；`data` 依具体子消息 | `GlxDLSSRR.cpp` `unityHost` 初始化与 `GlxDLSSRR.h:18-20` |
| `+1` | `editorSdk.begin.id`（`GLX_RR_UNITY_HOST` 统一宿主） | `sdkStartCallback` | 默认 | 启动 SL/NGX SDK 会话；`issueKind=4` 补发该事件，`issuePayload = editorSdk.begin.ticket` | `GlxDLSSRR.cpp:935` |
| `+2` | `editorSdk.end.id`（`GLX_RR_UNITY_HOST` 统一宿主） | `sdkEndCallback` | 默认 | 结束 SDK 会话；`issueKind=5` 补发该事件，`issuePayload = end.ticket` | `GlxDLSSRR.cpp:956` |
| `+3` | 注册事件（`glx_rr_register_resource_generation` 写出参 `*eventId = unityHost.eventId + 3`） | 注册回调（`registerCallback`） | 默认 | `issueKind=1` 补发：`issueEventId = h.eventId + 3`，`issuePayload = r.ticket`（原 register ticket） | `GlxDLSSRR.cpp:3728` |
| `+4` | `editorAllocationEvent` | `allocCallback` | `kUnityD3D12EventConfigFlag_ModifiesCommandBuffersState` | 分配/提交批次；`event != editorReleaseEvent && !batchTicket` 直接忽略；`issueKind=6` 主事件 `issuePayload = batchTicket` | `GlxDLSSRR.cpp`（统一宿主分支） |
| `+5` | `editorPostBoundaryEvent` | `allocCallback` | `kUnityD3D12EventConfigFlag_FlushCommandBuffers` | **批次后置 boundary，带 FlushCommandBuffers 副作用**。`issueKind=3`（已取消批次补 boundary）与 `issueKind=6`（次事件 `issueSecondaryEventId = base+5`）使用；`id == -batchTicket` 时代表 cancelled boundary | `GlxDLSSRR.cpp:3649-3660` 等 |
| `+6` | `editorReleaseEvent` | `allocCallback` | 默认 | 资源释放（`issueKind=2`：`issueEventId = base + 6`，`issuePayload = a.release`）。此事件**不受** `!batchTicket` 忽略规则约束 | `GlxDLSSRR.cpp`（统一宿主分支） |
| `+7` | `editorExposureFenceEvent`（旧 dev host 预留计数 `8` 的来源） | 曝光栅栏回调（`HDCamera.cs` 通过 `glx_rr_editor_host_observation_event` 等接口间接使用） | 默认 | 完成 `RRExposureWrite` 曝光 fence 记录/回读见证（`D-CL-07`） | `HDCamera.cs:553-560` |

**边界回调通用规则**：
1. 任何 `eventId` 到达回调时必须先做范围/宿主状态检查，再按偏移分派；所有写操作与锁内会话状态一致性遵循 `CL-LOCK-01`。
2. C# 生产代码**只允许**使用 Native stage/prepare 导出返回的 `eventId`（或导出常量），禁止在 C# 里手写 `eventBase + 4` 之类偏移运算。
3. Native 导出给 C# 的事件 ID 在纯搬移拆分后**数值绝对不变**；§3.5.1 的偏移常量集中到一个头文件 `src/core/RrRenderEventIds.h`（`constexpr int kRrEventSdkBegin = 1; ...` 等），C++ 内所有 `+ 4` / `+ 5` / `+ 6` 字面量替换为命名常量，但替换前后 `eventId` 数值必须逐项断言相等（可加 C++ `static_assert` 或离线单测校验）。

#### 3.5.2 为什么 `issueKind=6` 的 boundary 必须在另一个 CommandBuffer 里录制

D3D12 配置中 `+4` 带 `ModifiesCommandBuffersState`、`+5` 带 `FlushCommandBuffers`。Unity 的 Render Event `FlushCommandBuffers` 语义要求它作用于**已经提交的先前命令列表**，且 Native 内部 `a.list` 记录的是设置过批次状态的命令列表指针。因此：

- `Editor/DlssRREditorHost.Recovery.cs:104-125` 的 `IssueRecoveryHint` 现状契约**必须逐字保留**：先用新 `CommandBuffer` 录主事件（`issueEventId`）并 `Graphics.ExecuteCommandBuffer`；当 `issueKind == 6 && issueSecondaryEventId > 0 && (allocFlags & 1) != 0`（`allocFlags` bit0 = `started`）时，**另建第二个新 `CommandBuffer`** 录制 `issueSecondaryEventId`（boundary）并单独 `ExecuteCommandBuffer`，保留注释 `// The boundary must be recorded on a different command list than the batch that set a.list.`。
- 任何清理/重构若把 `IssueRecoveryHint` 的两个事件合进同一个 `CommandBuffer`，会改变提交顺序和 `FlushCommandBuffers` 目标，视为违反 `CL-EVT-01` 与 `CL-RET-01`。新增静态检查测试（EditMode 读源码或封装 `BuildRecoveryCommandBuffers(issue)` 纯函数并单测返回的 `CommandBuffer` 数量为 2）锁定这一点。

#### 3.5.3 宏组合地雷与 CMake 硬隔离

当前仓库不存在 `GLX_RR_UNITY_HOST_WITNESS`、`GLX_SR_UNITY_RETIREMENT_WITNESS`、dev-host flavor 宏、witness 代码块与 `glx_rr_test_*` 导出，因此不存在宏组合重叠面。

规则：
- 当前 `Native/CMakeLists.txt` 已无任何 `option()`；若今后重新引入 witness 或 dev-host 构建 flavor，必须同时在 `Native/CMakeLists.txt` 加入与部署 target 的硬互斥 `FATAL_ERROR` 检查，并在独立外部构建目录输出，绝不装入 `x86_64/`。
- 事件偏移常量当前定义在 `GlxDLSSRR.cpp:301`（`editorAllocationEvent=4`、`editorPostBoundaryEvent=5`、`editorReleaseEvent=6`、`editorExposureFenceEvent=7`）；`CL-EVT-01` 要求的单头集中化仍未落地，任何改动不得暗改 `+1..+7` 数值。

#### 3.5.4 SR Render Event 模式（保持现状良好结构）

SR 走干净的导出查询模式：`glx_sr_get_render_event_v1(eventKind, out callback, out eventId)`（`GlxDLSSSR.cpp:1271` 起；dispatcher `srHostEvent` 在 `GlxDLSSSR.cpp` 内，内部 `kind = eventId - h.eventBase`，`eventId = h.eventBase + eventKind`）。C# 侧 `NativeSR.cs` / `DlssSREditorHost.cs` 通过该查询函数拿 `callback` 与 `eventId` 再 `IssuePluginEventAndData`。清理规则：

- RR 侧保留现有“stage 导出返回 eventId”的机制（不改 C# 接口形状，避免无谓 ABI 变更），只做常量命名化；
- SR 侧保持 `glx_sr_get_render_event_v1` 单一查询入口，禁止在 C# 另写 `eventBase + kind` 计算；
- 两份 DLL 各自导出的 `srHostEvent` / Unity 回调必须绑定到本 DLL 自己的 `eventBase` 与 `session` 状态，不允许跨 DLL 混用 `eventId`（这也是 `V-INSTALL` 要求两 DLL 同轮同步安装的原因）。

---

## 4. Native 模块解耦设计（锁、Present 桥、RR/SR 内核）

### 4.1 Native 锁模型与上下文所有权（CL-LOCK-01）

#### 4.1.1 基线锁事实（纯搬移期绝对冻结）

`GlxDLSSRR.cpp:106` 定义了全局唯一的非递归 `SRWLOCK` 保护包装 `Guard`（配合全局 `session` 于 `:120`、全局 `unityHost` 于 `:203-299` 以及 `editorSdk` 等静态状态）。渲染事件回调在 Unity **渲染线程**触发，`extern "C"` 导出函数多数在 Unity **主线程**调用。非递归锁意味着：

- **同一线程持锁期间绝不能再次进入任何会取同一 `Guard` 的函数**（无论导出函数还是内部 helper）。否则 `SRWLOCK` 非递归获取直接死锁。拆模块时最容易引入的 bug 就是把原来内联在锁外的一段代码搬进了持锁区间内调用，而那段代码内部又拿了锁。
- 因此 **`CL-LOCK-01` 的第一铁律是：纯搬移阶段（Wave 2 的机械拆分）禁止改变任何锁的获取位置、持锁范围、`lock` 与 `unlock` 之间的语句集合**。所有模块文件共享同一个锁入口（由 `NativeRrContext.h` / `LockGuard.h` 暴露统一的 `RrLockGuard` RAII 或保留 `Guard` 原名包装），不得为每个新模块各自新建一把 `SRWLOCK`（多把锁会带来锁序反转死锁）。

#### 4.1.2 锁内禁则（拆完后用检查器与代码评审双重核对）

在 `Guard` 持锁区间内，禁止新增以下操作（既有代码若已存在，登记到 `lock_allowlist` 并标注 `// lock-audit: legacy, task=D-CL/CL-T-xx` 留待单独非纯搬移波次处理，不在纯搬移中移动）：

1. 调用会重入 `Guard` 的任何 `glx_*` / `editor_host_*` 导出或内部公开 helper（检查器静态规则：维护锁内禁调函数名清单，或者要求内部 helper 显式区分 `Unlocked` 后缀的底层函数与带锁公开的包装函数）；
2. D3D12 阻塞等待（`WaitForSingleObject` 等 fence 无限/长超时、`ID3D12Fence::SetEventOnCompletion` 后的同步忙等）或 `Graphics.ExecuteCommandBuffer`（Native 内不直接调 Unity API）；
3. 文件系统 I/O（日志落盘大缓冲、`fopen`/`WriteFile`、读盘）与 Streamline `slShutdown`/`slInit` 等可能回调或长阻塞的 SDK 入口（若基线已在锁内调用 SDK 初始化，原样保留并登记，不在拆分中悄悄挪动）；
4. 触发新的堆分配 STL 扩容（`std::vector::push_back` 触发 reallocate、`std::map`/`std::string` 构造）——strict 模块热路径一律用预分配 `std::array` / 定长 arena。

#### 4.1.3 `HostContext` 聚合的正确做法（不改静态存储期与地址）

当前 `session`、`unityHost`、`editorSdk`、`EditorAllocation` 等是跨 4352 行访问的文件级全局对象，且大量函数通过引用它们形成隐式耦合。清理分两步：

- **Wave 2（纯结构收敛）**：把分散在 `GlxDLSSRR.cpp:79-491` 的全局结构定义搬到对应模块头/源文件，并在 `src/core/RrHostContext.h` 中通过**引用/指针聚合**定义 `struct RrHostContext { RrSessionState& session; UnityHostState& unityHost; EditorSdkState& editorSdk; ... };`，并提供 `inline RrHostContext& Host()` 返回指向**原全局静态对象**的引用聚合。这样原全局对象的地址、静态初始化时机、线程可见性 100% 不变，调用点只把 `session.xxx` 改为 `ctx.session.xxx`（或保留原全局名 alias，二者取 diff 最小者，由 `D-CL-13` 决定）。
- **禁止**在纯搬移波次把静态全局对象改成函数内 `static` 懒构造单例（改变构造时机与线程首次竞争行为）或按实例 `new` 出来（改变生命周期）。

---

### 4.2 Present 观察桥解耦（CL-PBRIDGE-01）

#### 4.2.1 现状问题

- `EditorHostPresent.cpp`（601 行）与 `PlayerHostPresent.cpp`（567 行）各自实现 Present 观察/钩子。`editorPresent` 6 个函数不再各处手抄：现仅有 `GlxDLSSRR.cpp:40-46` 的一处前置声明与 `EditorHostPresent.cpp:492` 的定义（`GlxDLSSSR.cpp` 已不再声明 `editorPresent`）；仍缺单一共享头，声明依赖人工同步。另有 `PresentTargetSelector.h`（51 行）以纯头函数承载 Present1 候选选举与空闲重绑逻辑，由 `PresentSelectorTests.cpp`（`PresentSelectorOffline` CTest）覆盖。
- RR、SR 与宿主状态里直接查询桥状态裸数值（如 `state() == 1` 代表 armed/attached 之类），外部调试工具（Nsight Graphics、RenderDoc、OBS）注入 DXGI 时 Present 桥 arm 失败返回 `GLX_RR_E_UNAVAILABLE`，上层只看到模糊失败而分不清是“外部 hook 冲突”还是“内部状态机错”。

#### 4.2.2 接口设计（C 兼容 vtable struct，禁止 C++ 虚继承跨模块扩散）

新增唯一声明头 `Native/src/present/PresentBridge.h`（两份 Present `.cpp` 和 RR/SR 调用方**全部只 `#include "PresentBridge.h"`**，删除所有手写 extern 声明）：

```cpp
#pragma once
#include <stdint.h>

// 纯 C 函数指针表：无 RTTI、无虚析构跨模块释放、无 std::function。
struct PresentBridgeApi {
    int32_t ( *get_state )( void );              // 保留原 state() 整数值语义不变
    uint32_t ( *get_capabilities )( void );      // 新增能力/原因位查询（纯读取，不改原状态值）
    int32_t ( *get_last_block_reason )( void );  // 0=none, 1=external_hook_conflict, 2=unsupported_swapchain, 3=already_owned...
};

// 导出链接名保持既有 extern "C" 函数名不变（通过 PresentBridge.h 声明具体函数，或保留 extern "C" 包装）
// 既有 editorPresent_* 函数签名与命名一个不改，只收敛声明位置。
```

规则：
1. **既有 extern "C" 函数名全部保留原名原签名**（如 `editorPresent_...`），声明集中在 `PresentBridge.h` 内 `extern "C"` 块，替代 `GlxDLSSRR.cpp:40-46` 的前置声明与 `EditorHostPresent.cpp:492` 的定义。不引入类继承体系（遵循 `CL-CPP-01`）。
2. **能力/原因查询只做增量信息**：`get_last_block_reason()` 把 arm 失败的具体原因（外部 hook 冲突 / swapchain 不支持 / 已在退役 / 内部参数错）暴露给 Native 日志与宿主诊断导出。裸 `state() == 1` 的既有判断在纯搬移轮**保持原判断值不变**（`CL-GOV-01` 语义不变原则）；新增 `kPresentCapPresentCommon = 1u << 0` 等位常量只在诊断文案与日志中使用，或在替换 `state()==1` 时保证常量等于 `1` 对应的 bit 语义并加单测验证等价。
3. **“Present common 每帧恰好一次”的代码真身（禁止虚构符号名）**：上游 `02` 契约文档与部分旧资料把“每渲染帧公共 Present 簿记/SL 帧号推进”统称为 `presentCommon`。实测 Native 源码中**不存在名为 `presentCommon` 的 C++ 函数或 DLL 导出**，也**禁止**在 C# 写 `DllImport("sl.common.dll", EntryPoint = "presentCommon")` 或在 Native 用 `GetProcAddress` 查找 `"presentCommon"`。真实实现是：
   - 从 `sl.common.dll` 动态解析的手动钩子入口：`slHookPresent1`、`slHookAfterPresent`、`slHookResizeSwapChainPre`（`EditorHostPresent.cpp:187-189` 通过 `inside(...)` 动态解析，调用点 `:266,287`；`PlayerHostPresent.cpp` 内同样通过 `inside(...)` 取得）；
   - `editorPresent` 包装层中的每帧公共簿记逻辑（`EditorHostPresent.cpp` 的 `callCommon` 模板，`:214` 起）以及 Present 帧号去重逻辑。
   清理时把帧号去重与每帧公共簿记集中到 Present 模块内部单一入口，RR/SR 上层不各自重复调；每帧实际进入 SL Present 簿记的调用次数严格保持基线语义（与手动钩子契约一致），不新增第二次调用。
4. **Present 锁与 RR `Guard` 锁序边界（纯搬移期不可改变）**：`EditorHostPresent.cpp:214-221` 的 `callCommon` 在调用 `slHookPresent1` 等 SL hook 前**故意先释放 `editorPresent` 自己的 `gate` 互斥锁（`std::mutex gate`）**，调用完再按原逻辑恢复锁状态，以防与 `sl.common.dll` 内部锁顺序死锁。同时反向路径 `unityHostEvent` 在持有 RR `Guard` 时会调用 `unityHost.stop()` → `editorPresent::stop()`。清理时必须：
   - 原样保留 `callCommon` 内释放/重取 present mutex 的语句位置与相对顺序，绝不把 SL hook 调用包进持久持有 present mutex 的新作用域；
   - 不把原本在 RR `Guard` 外的 `editorPresent` 调用搬进 `Guard` 内，也不把原本在 `Guard` 内的 `editorPresent::stop()` 悄悄挪到锁外；
   - 纯 C `PresentBridgeApi`（如引入）只是对既有 `editorPresent_*` 函数的薄函数指针表转发，**不引入新的同步原语、不改变加锁线程与时机**。
5. **外部 hook 冲突不伪装成功**：若 Nsight/RenderDoc/OBS 导致桥 arm 失败或 `GetSwapChain()` 不可用，Native 返回原有失败码（如 `GLX_RR_E_UNAVAILABLE`）并在日志打印明确原因字符串；上层回退 Classic 的路径保持现状，绝不绕过失败强开 RR/SR（与 02/03 已知外部工具互斥边界一致，写入 `HANDOFF.md` 未证明边界）。
6. **RR/SR 共用桥声明单源但行为分域**：`GlxDLSSRR.cpp:40-46` 与两个 Present cpp 中的 `editorPresent` 声明/定义全部收敛到 `PresentBridge.h`（内部命名空间或 `extern "C"` 保持原链接名，禁止改导出名）。`GlxDLSSRR.cpp` 与 `GlxDLSSSR.cpp` 拆分后不得各自复制一份 Present 状态机；SR 侧继续按 §2.1.2 备案共享该桥（遵循 `CL-PRIO-01`），不另建并行桥实例。

---

### 4.3 RR Native 核心模块边界（CL-NMOD-01 · 上半）

#### 4.3.1 `GlxDLSSRR.cpp`（当前 4352 行）纯搬移拆分映射表

目标：把单个 4352 行 cpp 按职责拆到 `Native/src/` 下的独立 `.cpp` + 内部 `.h`，`Native/GlxDLSSRR.cpp` 最终只保留 `extern "C"` 薄壳导出与参数转发（或直接由各模块定义导出，二选一由 Wave 1 目录方案固定：**推荐方案 B——各模块 `.cpp` 内定义自己域的 `extern "C"` 导出，原 `GlxDLSSRR.cpp` 缩为空壳或被移空并从 CMake 移除但保留文件位以免破坏其它 `#include` 者的过渡期**，见 §4.3.2 对 `#include GlxDLSSRR.cpp` 的特殊处理）。

下表列出新模块与现有 `GlxDLSSRR.cpp`（4352 行）内容块的对应关系；行区间仅作大致导航，Wave 2 拆分核对以**函数名集合**为准（当前主要锚点见 §1.1）：

| 新模块文件（位于 `Native/src/rr/` 除注明外） | 承接现有行区间 / 内容块 | 模块职责（允许做什么） | 明确禁止承担的职责 |
|---|---|---|---|
| `RrCoreGlobals.h` / `RrCoreGlobals.cpp` | 79–491（`Guard`、全局结构定义、常量、宏 `GLX_RR_EVENT_*` 内部偏移） | 定义共享 POD 状态结构、全局实例（或 `RrHostContext` 引用聚合）、统一锁包装 | 不实现任何业务导出函数 |
| `RrD3D12Helpers.h` / `RrD3D12Helpers.cpp` | 493–678（D3D12 resource desc/state/格式辅助等纯 helper） | 纯函数/无状态 helper（`sameUnityStorageFamily` 若被多处用也放这里或 `src/common/DxgiFormatFacts.h`） | 不碰全局会话 ticket 状态机 |
| `RrPluginLifecycle.cpp` | 680–763（snapshot、`UnityPluginLoad` / `UnityPluginUnload`） | Unity 插件入口、注册/反注册图形回调、`eventId` 预留、DRED 环境变量读取（`:233`） | 不做 viewport 评估 |
| `RrEditorSdkLifecycle.cpp` | 765–1055（`editorSdk` 结构、SDK begin/end、`+1`/`+2` 事件回调） | Streamline `slInit`/`slShutdown`/feature load/unload、`editorSdk.begin/end` ticket 管理 | 不管 render target 分配票据 |
| `RrCoreInitOptions.cpp` | 1083–1321（`glx_rr_init`、`options`、`prepare` 等） | 主 `glx_rr_init`/`shutdown`/`query_support`/`get_optimal_settings` 等 A 类入口 | 不含 `n3`/`n4` 模拟提交队列逻辑 |
| `RrSubmissionTypes.h` / `RrSubmissionTypes.cpp`（生产共享模块，保留 `namespace n3`） | 1322–1528（`n3` 槽位枚举、`Frame`/`Result`、`validResourceSlots`、`matchesSyntheticTexture`、`snapshot` 等） | **生产与 CTest 共用的槽位/类型/校验层**：被 `n4` 内部与分配/票据链直接引用，两个部署 DLL 与离线测试库都必须编译 | 不得只链进测试 exe 而漏进部署 DLL（已实测生产引用点如 `:1535-1606`、`:1851`、`:2201`） |
| `RrGenerationRing.h` / `RrGenerationRing.cpp`（生产共享模块，保留 `namespace n4`） | 1530–2681（`n4`：`SubmissionRing`、`GenerationHost`、`EditorRunBudget`、`FrameWork`/`BootstrapWork`、`recordEditorEvaluation`、`RegistrationStorage`） | **现役生产宿主核心**：`editorGenerations`（`:3135`）、`editorExecutionBudget`（`:3137`）、render event 票据/评估链直接持有并调用它；同时供 `GlxRRN3Tests` 复用同一份实现 | **严禁当作测试残渣移出部署 target 或只放测试目录**；也禁止在纯搬移期改其锁/票据逻辑 |
| `RrAllocationTickets.cpp` | 2875–3471（`EditorRegistration` / `EditorInfoQueue` / `EditorAllocation` 数据结构、票据申请、format family 映射 1421–1431） | 分配票据、`prepare_allocation_only`、`cancel_unhanded_batch`、注册代际校验 | 不决定 C# 帧路由 |
| `RrBatchAndRetirement.cpp` | 3472–3692（batch 回调语义 3472–3513、retirement snapshot `issueKind`/`allocFlags` 3628–3681） | batch execute 回调（幂等 start、cancelled boundary 匹配）、`prepare_shutdown`/`begin_retirement`/`prepare_release`/`get_release_receipt`/`ack_host_retired`、退休快照导出 | 不在回调内直接碰 C# 对象 |
| `RrEditorRegistration.cpp` | 2875–4354 中剩余 registration/viewport/lease 导出部分 | `glx_rr_editor_host_*` 分配/释放/resize/discard/recovery snapshot 等导出薄壳 | 纯参数转换 + 调内部模块函数 |
| `RrDredAndMiscExports.cpp` | 对应 `GlxDLSSRR.cpp:4272-4352` 的保留导出与 DRED 诊断（`glx_rr_get_host_device_generation` 等） | DRED 状态导出与保留的 5 个基础 `glx_rr_*`（`get_last_error`/`get_host_device_generation`/`get_optimal_settings`/`get_optimal_settings_range`/`present_common_health_v1`） | — |

#### 4.3.2 处理 `#include "GlxDLSSRR.cpp"` 与匿名命名空间测试耦合

`GlxRRN2Tests.cpp`、`GlxRRN3Tests.cpp` 当前仍直接 `#include "GlxDLSSRR.cpp"`，并直接访问匿名命名空间里的 `options`、`prepare`、`n3`、`n4` 内部符号。直接拆 `.cpp` 会导致这两个测试**编译立刻失败**。采用两步法（严格遵守“先保编译等价，再谈解耦”）：

1. **第一步（Wave 2 纯搬移时保持兼容 TU）**：拆分时把 `GlxDLSSRR.cpp` 改造成“聚合翻译单元（umbrella TU）”，内容仅为按依赖顺序 `#include "src/rr/RrCoreGlobals.cpp"` ...（或 `#include` 各模块的实现 `.inc`）？**注意**：`#include .cpp` 在本设计里被 `CL-DEP-01` 判为反模式，因此采用更干净的等价替代：
   - 把各模块拆成正常的独立编译 `.cpp`（每个 `.cpp` 配内部头 `.h` 声明需要跨文件共享的 `internal` 函数/结构，去掉原来的匿名命名空间或用命名空间 `glx::rr::internal` 代替匿名命名空间——同一命名空间 `glx::rr::internal` 跨 TU 链接是标准 C++ 内部接口方式，不需要 `extern` 导出到 DLL，因为这些符号不在 `.def` 里）；
   - `GlxRRN3Tests.cpp` 与 `GlxRRN2Tests.cpp` 改为链接 `Glx.DLSSRR.Native`（或链接一个静态库 `GlxRrCoreStatic`）并 `#include "src/rr/RrSubmissionTypes.h"` / `RrGenerationRing.h`（内部头，非导出 ABI）替代 `#include "GlxDLSSRR.cpp"`。测试 exe 链接的静态核心库必须与两个部署 DLL 链接的是同一组 `src/rr` 编译单元（不导出 `.def` 符号到 DLL 外部 ABI），保证 CTest 测的是与 DLL 内完全同源的代码。这样 `GlxRRN3Tests` 不再重复编译 4352 行 cpp（**构建速度直接受益**，也消除 ODR 重复定义风险）。
     - **宏一致性补充（已实测源码约束）**：当前 `n3`/`n4` 代码段（`GlxDLSSRR.cpp:1217-2584`）不访问 `Guard`/`session`/`unityHost` 全局对象，也不含 `GLX_RR_DEV_HOST` 差异成员。当前 `GlxRRN3Tests` 与两个部署 DLL 都经 `configure_bridge` 编译；拆分后 `n3`/`n4` 模块（`RrSubmissionTypes.cpp`、`RrGenerationRing.cpp`）通过 CMake 共享源列表函数（如 `rr_internal_model_sources()`）编入测试与 DLL target，**内部符号不通过 `.def` 导出到 DLL ABI**；测试对导出函数的直接断言链接 `Glx.DLSSRR.Native`（现有 `target_link_libraries` 模式保持不变）。
   - 为降低单步改动量，此替换允许放在 Wave 2 的**纯搬移紧随任务**（同一 Wave 的不同独立小任务，分开 diff 审核）：先让模块 `.cpp` 独立编译链接通过，再改 2 个测试文件的 include/链接方式，跑 `V-CTEST` 15/15 证明等价。
2. **无 `spike/` 复用编译矩阵**：当前 `Native/` 下没有 `spike/` 目录，`Native/CMakeLists.txt` 不引用 `add_subdirectory(spike)` 或 `GLX_RR_N3_UNITY_LIVE`，也不存在任何 probe target。拆分 `GlxDLSSRR.cpp` 时只需保证现有 15 项 CTest 不变。

#### 4.3.3 静态核心库 + 两个薄 DLL target（推荐目标形态）

为避免 `GlxDLSSRR.dll` 与 `GlxDLSSRREditorHost.dll` 各自把同一批 `.cpp` 编译两遍导致编译宏漂移，Wave 2 末或 Wave 3 把公共实现收敛为 **OBJECT 库或 STATIC 库 `GlxRrCore`**（不导出符号，纯内部链接）：

- `GlxRrCore` 编译单元**不定义** `GLX_RR_EDITOR_HOST` 差异宏时无法共享的问题，用“按宏差异隔离编译目标”解决：
  - 纯公共模块（`RrD3D12Helpers`、`DxgiFormatFacts`、通用锁与句柄工具）编成无宏差异的 `GlxRrCommon` 静态库，两 DLL 共享；
  - 带 `GLX_RR_EDITOR_HOST` 差异的宿主核心仍按当前 CMake 的两个 target 各自编译对应模块 `.cpp`（当前 Player target 定义 `GLX_RR_UNITY_HOST GLX_SR_HOST`，EditorHost target 另加 `GLX_RR_EDITOR_HOST GLX_SR_EXPORTS`；不存在 `GLX_RR_DEV_HOST`，Editor 与 Player 的 `UnityHost`/`editorSdk`/Present 行为仍不同），但每个 `.cpp` 文件物理独立、行数 < 800、职责单一，CMake 用 source list 明确列出而非编译 4352 行巨兽。**不强求为了共享静态库而抹平 Editor 与 Player 的真实差异**。

---

### 4.4 SR Native 去双份实现（CL-NMOD-01 · 下半）

#### 4.4.1 现状双份问题

`Native/GlxDLSSSR.cpp`（当前 1682 行 / 72,482 字节，约 71 KiB）内部用 `#ifdef GLX_SR_HOST` / `#else` 把整套 `extern "C" __declspec(dllexport)` 导出函数写了**两遍**（真实现 312–1567 行；无 `GLX_SR_HOST` 的 fail-closed stub 1568–1681 行；不存在 `GLX_SR_UNITY_RETIREMENT_WITNESS` 子分支，`#else` 只在 `GLX_SR_TEST_MAPPINGS_ONLY` 离线测试编译路径被编译）。后果：
- 两份导出参数列表/返回值靠人工保持同步，改一处忘另一处就编译或行为不一致；
- `SR-FAIL-01` 相关的“外层 `eOk` 偏离”逻辑散落在真实现各处，stub 与真实分支的返回码含义不直观；
- 审计无法一眼看出“哪些函数在 stub 下是纯拒绝、哪些是合法查询”。

#### 4.4.2 目标结构：单层导出壳 + 后端实现分离（不改任何 ABI 数值）

目录与文件：
```
Native/src/sr/
  SrExportShell.cpp        # 唯一一份 extern "C" 导出函数定义（调用 SrBackendDispatch 表或直接调内部函数）
  SrInternal.h             # 内部后端函数签名声明（真后端与 fail-closed 后端同一签名；文件名与 §2.2 统一，不另设 SrBackend.h）
  SrBackendReal.cpp        # 真宿主实现（由 GLX_SR_HOST 编译宏控制编入内容或内部函数实现；保留 GLX_SR_HOST 门控）
  SrBackendFailClosed.cpp  # 无 GLX_SR_HOST 时的 fail-closed 实现（替代原 #else 整份导出复制）
  SrFormatTable.h          # SR 格式/状态映射唯一来源（与 CL-FMT-01 同源）
```
- **规则 1（ABI 数值与导出名零变化）**：**18 个 `glx_sr_*_v1` 导出**（精确名单见 §3.4.1：含 `glx_sr_joint_active_session_v1`，不含 `glx_sr_force_reset_v1`；全部 18 个在 `NativeSR.cs` 声明）以及宿主侧共用的 `glx_rr_editor_host_*` Present/观察桥导出，函数名、签名、`structSize`、枚举数值逐项不变。C# 反查依据：`NativeSR.cs` 18 个 Glx `DllImport`（Library 按 `UNITY_EDITOR` 条件选择：Editor → `GlxDLSSRREditorHost`，否则 `GlxDLSSRR`）、`Editor/DlssSREditorHost.cs` 14 个 `DllImport`（8 个 Glx 固定 `GlxDLSSRREditorHost` + 6 个 `user32.dll`）、`Editor/EditorStreamlineJointSession.cs` 17 个（11 Glx + 6 `user32.dll`）、`Editor/DlssRREditorHost.Native.cs` 20 个（14 Glx + 6 `user32.dll`）。`GlxDLSSSR.h` 与 `NativeSR.cs` 的 POD 布局 pin（`Win64AbiUsesFixedLayoutsWithoutLoadingDll` 等测试与 `GlxSRB1Tests.cpp` 顶部 `static_assert`）必须原样通过。
- **规则 2（fail-closed 行为零弱化）**：无 `GLX_SR_HOST` 时，`SrBackendFailClosed.cpp` 对每个函数返回什么码（如 `SR_E_UNAVAILABLE` / 不支持码）必须与当前 `#else` 分支**逐函数对齐成表**写入测试注释或单测（离线单测可新增一个只编 `SrBackendFailClosed.cpp` 的小 CTest 目标验证纯 stub 拒绝，见 §10.2 `V-BUILD` 注记——新增测试只增不减）。
- **规则 3（`SR-FAIL-01` 偏离标注显式化）**：03 批准的“外层 `eOk` 偏离”（`CorrelatedSuccess` 仅看外层 `slEvaluateFeature` 返回值、未做 feature 内 correlation 深度校验）保留原行为，但在 `SrBackendReal.cpp` 唯一判定点上方写**一处**醒目注释：
  `// SR-FAIL-01 OPEN: owner-approved 2026-12-28 outer-eOk deviation (03 DESIGN addendum); do not treat outer eOk as proof of correlated feature output.`
  清理任务**不得**顺手把这里改成“严格 correlation 校验”来假装关闭 `SR-FAIL-01`（那会改变运行时行为与失败回退语义）。
- **规则 4（`glx_sr_force_reset_v1` 处置）**：该符号不在当前导出集与实现中（`GlxDLSSSR.cpp`/`GlxDLSSSR.h` 中不存在），后续不得重新加回；`03 DESIGN` 的文字引用按 `CL-GOV-01` 保持只读不改。

#### 4.4.2a `GlxSRB1Tests.cpp` 去 `#include "GlxDLSSSR.cpp"`（利用现成 `GLX_SR_TEST_MAPPINGS_ONLY` 裁剪线）

`GlxDLSSSR.cpp` 已有现成的测试专用条件编译分界：`GlxDLSSSR.cpp:229` `#ifdef GLX_SR_TEST_MAPPINGS_ONLY` 到 `:310` `#endif` 之间全是**纯 CPU 投影/映射函数**（`mapSupportReply`、`mapOptimalReply`、`mapOptimalOptions`、`mapOptimalResult`、`validBatch`、`validOptimalQuery`、`frameValidation`、`optimalValidation`、`sameKey`、`composeReservation`、`composeFirstFrameBatch` 等，以及 `hasHeader` 等头部校验纯函数），`:311` `#ifndef GLX_SR_TEST_MAPPINGS_ONLY` 到 `:1682` 才是真/stub `extern "C"` 导出（`editorPresent` 声明已不在该文件）。`GlxSRB1Tests.cpp` 在第 4 行 `#include "GlxDLSSSR.cpp"` 只是为了内嵌这段纯函数，同时在 `CMakeLists.txt:65` 已经 `target_link_libraries(GlxSRB1Tests PRIVATE Glx.DLSSRR.Native)` 调用真 DLL 的 `glx_sr_*_v1` 导出。

因此拆 SR 时最顺手的零行为变更做法：
1. 把 `GlxDLSSSR.cpp:229-310`（加上它们依赖的少量前置纯类型/常量声明）原样搬进 `Native/src/sr/SrCpuMappings.h`（`inline` 纯函数或配 `SrCpuMappings.cpp` 声明/定义对，命名空间 `glx::sr::mappings` 或保持原全局内部链接名——若 `GlxSRB1Tests.cpp` 按原名非限定调用，则保持原函数名/签名不变，`inline` 或放 `glx::sr::mappings` 后测试文件加 `using namespace glx::sr::mappings;` 最小一行适配）；
2. 生产 `GlxDLSSSR.cpp`（拆后薄壳）也 `#include "src/sr/SrCpuMappings.h"`（或编译 `SrCpuMappings.cpp`）使用同一份映射逻辑，保证测试测到的纯函数与生产 DLL 内的纯函数**是同一个源文件**（不再靠 `#include .cpp` 复制）；
3. `GlxSRB1Tests.cpp` 删除 `#define GLX_SR_TEST_MAPPINGS_ONLY` / `#include "GlxDLSSSR.cpp"` / `#undef GLX_SR_TEST_MAPPINGS_ONLY` 三行，改为 `#include "src/sr/SrCpuMappings.h"`；顶部全部 `LAYOUT`/`OFFSET` `static_assert` 一字不改（类型仍来自 `GlxDLSSSR.h`）；链接 `Glx.DLSSRR.Native` 保持不变。
4. 若 Wave 2 把 `GlxSRB1Tests.cpp` 改 include 与 `GlxDLSSSR.cpp` 拆分分给不同人做，必须串行（都改 `GlxDLSSSR.cpp`/`GlxSRB1Tests.cpp`/`CMakeLists.txt` 相邻区域）——按 `CL-PAR-01` 本组划给同一个 N-Split 内部切片。

#### 4.4.3 格式映射逻辑归口

`GlxDLSSRR.cpp:1316-1344` 的 `sameUnityStorageFamily`（typeless family 比较：`R16G16B16A16_FLOAT` ↔ `R16G16B16A16_TYPELESS`(9)、`D32_FLOAT`(40)/`R32_FLOAT`(41) ↔ `R32_TYPELESS`(39)、`R16G16_FLOAT` ↔ `R16G16_TYPELESS`(33)、`R16_FLOAT` ↔ `R16_TYPELESS`(53) 等）与 SR 侧 backing format 映射（C# `DLSSPass.StreamlineSR.cs:119-132` 的 `R16G16B16A16_SFloat→9`、`R32_SFloat→39`、`R16G16_SFloat→33`、`R16_SFloat→53`）统一到 `CL-FMT-01` 的单一事实表，消除 C++ 一份 switch、C# 一份 switch 两边各自维护导致的漂移风险。

---

## 5. 托管桥接层解耦（P/Invoke、会话协调、退役栅栏、资源租约）

### 5.1 P/Invoke 收口与 DTO 自检（CL-PINV-01）

#### 5.1.1 基线 `DllImport` 分布（已逐文件核实属性数量）

| 文件 | 所属程序集 | 当前 `[DllImport` 属性数 | 处置方式（遵守 `CL-DEP-01` 方向） |
|---|---|---|---|
| `Runtime/NativeRR.cs` | `Glx.DLSSRR.Runtime` | **44 = `NativeRREditorHost` 类 44（39 个 `glx_rr_editor_host_*` + 5 个基础 `glx_rr_*`）** | 文件只含 `NativeRREditorHost` 类（`:96`；Library 条件：`UNITY_EDITOR_WIN` → `GlxDLSSRREditorHost`，否则 `GlxDLSSRR`），不存在 legacy `NativeRR` 类。被 `RuntimeW1Tests.cs:1126` 的 7 项保留签名 pin + 7 项 legacy 黑名单钉住（§5.1.3）；供 Editor 与 Player 宿主共同调用，`DlssRRExecutionBackend`/Player 宿主直接依赖 |
| `Runtime/NativeSR.cs` | `Glx.DLSSRR.Runtime` | 18（18 个 `glx_sr_*_v1`，含 `OpenSessionNative` + `EntryPoint = "glx_sr_session_open_v1"` 映射） | **保留为唯一 SR C ABI P/Invoke 声明点**；Library 条件：`UNITY_EDITOR` → `GlxDLSSRREditorHost`，否则 `GlxDLSSRR` |
| 新增 `Runtime/NativeRRExposure.cs`（或并入 `NativeRRInterop.cs`） | `Glx.DLSSRR.Runtime` | 0 → 4（**待落地**，当前 0） | 接收从 HDRP `HDCamera.cs:553-560` 移来的 4 个曝光 fence 原生声明（`glx_rr_editor_host_observation_event`、`glx_rr_get_host_device_generation`、`glx_rr_editor_host_stage_exposure_fence`、`glx_rr_editor_host_exposure_fence_result`），保留 `UNITY_EDITOR_WIN` Library 条件 |
| 新增 `Runtime/NativeRREditorHostInterop.cs` | `Glx.DLSSRR.Runtime` | 0 → 17 个唯一符号（**待落地**，当前 0；源自 Editor 本地 Glx 声明：`DlssRREditorHost.Native.cs` 14 个属性 + `DlssSREditorHost.cs` 8 个 Glx + `EditorStreamlineJointSession.cs` 11 个 Glx，去重 17 个唯一符号，全部 Library = `GlxDLSSRREditorHost`） | **只接收原本 Library 就是 `GlxDLSSRREditorHost` 的声明**；注意 Editor 构建下 `NativeRREditorHost`/`NativeSR` 也已绑定 `GlxDLSSRREditorHost`，收口实现时须按平台条件与五元组核对，**Player 构建的对应调用仍须绑定 `GlxDLSSRR`**（§1.2） |
| `Editor/DlssRREditorHost.cs`（及 `.Recovery.cs`/`.Session.cs`） | **`Assembly-CSharp-Editor-firstpass`**（`Assets/Plugins/.../Editor/` 无 asmdef，已用 `RrRetirementRecoveryTests.cs:32` 的 `Type.GetType(..., "Assembly-CSharp-Editor-firstpass", true)` 实测通过及 `Runtime/DlssSRRuntimeService.cs:8` 的 `[assembly: InternalsVisibleTo("Assembly-CSharp-Editor-firstpass")]` 双向证实） | 0（partial 拆分后 `.Native.cs` 承载 20 个属性：14 Glx（`GlxDLSSRREditorHost`）+ 6 `user32.dll`；`.Recovery.cs` 调用 `NativeRREditorHost.*` 12 处） | 14 个 Glx `DllImport` 仍待清零移到 `NativeRREditorHostInterop.cs`（Library = **`GlxDLSSRREditorHost`**）；6 个 Win32 导入原样留在 `.Native.cs` |
| `Editor/DlssSREditorHost.cs` | 同上 `Assembly-CSharp-Editor-firstpass` | 14 = 8 Glx（`GlxDLSSRREditorHost`）+ 6 Win32（`user32.dll`） | 8 个 Glx `DllImport` 清零移到 `NativeRREditorHostInterop.cs`；6 个 Win32 `user32.dll` 原样保留；本文件同时调用 `NativeSR.*` 11 处（Editor 下 `NativeSR` 亦绑 `GlxDLSSRREditorHost`） |
| `Editor/EditorStreamlineJointSession.cs` | 同上 `Assembly-CSharp-Editor-firstpass` | 17 = 11 Glx（`GlxDLSSRREditorHost`）+ 6 Win32（`user32.dll`） | Editor 联合会话宿主；11 个 Glx 导入清零移 Interop，6 个 Win32 原样保留 |
| HDRP `Camera/HDCamera.cs`（`RRExposureFenceWitness` 内 4 个全限定名 `[System.Runtime.InteropServices.DllImport]`，`:553-560`） | `Unity.RenderPipelines.HighDefinition.Runtime` | 4（全限定属性，简单 grep `\[DllImport` 会漏检） | 4 个声明移入插件 `Runtime/NativeRRExposure.cs` 并提供干净的 `public static` C# 包装方法；`HDCamera.cs` 改为直接调用该方法（HDRP asmdef 已引用 `Glx.DLSSRR.Runtime`，**零新增 asmdef 引用**），HDRP 程序集实现 **`DllImport` 数为 0** |
| 测试 asmdef | **0** | 测试侧无任何 `DllImport`，无需白名单豁免；若后续测试新增 `DllImport`，按 `CL-PINV-01` 精确路径登记 |

**非测试插件代码 `DllImport` 属性基线合计 = 113 个属性**（`NativeRR.cs` 44 + `NativeSR.cs` 18 + `Editor/DlssRREditorHost.Native.cs` 20 + `Editor/DlssSREditorHost.cs` 14 + `Editor/EditorStreamlineJointSession.cs` 17 = 113；其中 **95 个 Glx 原生库导入属性 + 18 个 Win32 `user32.dll` 导入属性**；HDRP `HDCamera.cs` 的 4 个另计）。注意“属性个数 113”与“唯一 extern 方法数/唯一导出符号数”是不同口径：`NativeRR.cs` 44 个属性全在 `NativeRREditorHost` 一个类；Editor 三文件 14+8+11 个 Glx 属性按 Library=`GlxDLSSRREditorHost` 去重后只有 17 个唯一符号（且 Editor 下 `NativeRREditorHost`/`NativeSR` 也绑到同一 EditorHost 库，Player 下二者绑 `GlxDLSSRR`）；迁移时以“每个原调用点的 `(Library, EntryPoint, 签名, CallingConvention, ExactSpelling)` 五元组完全不变”为判据，不要求最终 extern 方法属性总数等于 113（收口去重后 Glx extern 声明数会小于原属性数，这是正常的去重，必须在 `PInvokeCentralizationTests` 与任务报告中按 `(Library, EntryPoint)` 集合核对而不错误比对属性总数）。“P/Invoke 收口”后的终态目标（若 `D-CL-07` 采纳推荐方案）：非测试代码中所有 Library 为 **`GlxDLSSRR*` 系原生库**（`GlxDLSSRR`、`GlxDLSSRREditorHost`）的 `[DllImport` / `[System.Runtime.InteropServices.DllImport` 只出现在 §5.1.1 指定的 `Runtime/Native*.cs` 互操作文件中；`Runtime/` 其余文件与 HDRP 包任何文件一律为 0（Win32 `user32.dll`/`kernel32.dll` 也不允许出现在 HDRP 或插件 `Runtime/` 业务文件中，只按上表留在 `Editor/` 宿主或 `Editor/Win32HostInterop.cs` 白名单内）。由新增 EditMode 测试 `PInvokeCentralizationTests` 遍历插件 `.cs` 与 HDRP `Runtime/**/*.cs` 源码文本做源码扫描机器强制。扫描器必须正确处理以下已实测存在的写法，不得写死单行正则后漏报/误报：① 全限定属性 `[System.Runtime.InteropServices.DllImport(...)]`（`HDCamera.cs:553-560` 现状）；② 库名用本文件或类内 `const string` 标识符（如 `DllImport(Dll, ...)`、`DllImport(Library, ...)`），需在扫描文件内解析 `const string <ident> = "..."` 常量表；③ 属性参数跨行书写（用括号配平解析而非 `[^\n]` 单行匹配）；④ Win32 `user32.dll`/`kernel32.dll` 白名单仅允许出现在 `Editor/` 宿主白名单文件，绝不因扫描 `user32` 字样误报 `GlxDLSSRR*`；⑤ 白名单按 `GlxDLSSRR` 与 `GlxDLSSRREditorHost` **两个独立 Library 集合分别核对**，严禁把同一 EntryPoint 在两个 Library 下混为一谈。

#### 5.1.2 互操作文件写法规范

1. 所有 POD 结构体加 `[StructLayout(LayoutKind.Sequential, Pack = 8)]`（与 `C-ABI-01` / `SR-ABI-01` 对齐；现有 15 个 SR POD 的 compile-time `sizeof`/offset 断言见 `GlxSRB1Tests.cpp`），枚举底层类型显式 `int`（或上游已冻结的精确宽度，禁止擅自改 `byte`/`short`）。
2. 数组/指针参数优先使用非 unsafe 的 `IntPtr` 或既有固定签名（`NativeRR` 已用 `NativeRRResourceDesc*` 且 `RuntimeW1Tests` 对参数类型字符串做精确比较，**不要为了好看把 `NativeRRResourceDesc*` 改成 `ref` 数组而破坏 pin 或 `C-ABI-01`**）。
3. **移动已有 `DllImport` 时属性逐字保留，库名归属绝不重定向**：每个被移动的 `DllImport` 必须原样保留其原有的全部命名参数与常量表达式——包括 `ExactSpelling`（`HDCamera.cs:553-560` 原样是 `ExactSpelling = true`）、原显式 `CallingConvention`、原 `SetLastError`、原 `EntryPoint`（若原本未写 `EntryPoint` 则 extern 方法名也保持原名或显式补上原名 `EntryPoint` 字符串），**禁止在纯搬移中新增、删除或翻转任何属性参数**。具体已核实的特例：① `HDCamera.cs` 的 4 个声明原本只写 `[DllImport(Library, ExactSpelling = true)]`（未显式写 `CallingConvention`，C# 默认 `Winapi`，在 Windows x64 等价 StdCall），移动后在 `NativeRRExposure.cs` 的 private extern 声明保持这两个参数原样（公共 `public static` 包装方法调用它们）；② `RuntimeW1Tests.X64LayoutAndImportMetadataWithoutLoadingLibrary()`（`RuntimeW1Tests.cs:1126`）检查的 7 项保留签名要求 `StdCall`、`ExactSpelling`、`EntryPoint == 方法名`，且 EditMode 下断言 Library 为 `GlxDLSSRREditorHost`，拆分或移动声明时必须保持这些属性与平台条件不变。`Library` 平台条件必须逐字保留：`NativeRREditorHost`（`UNITY_EDITOR_WIN` → `GlxDLSSRREditorHost` / 否则 `GlxDLSSRR`）、`NativeSR`（`UNITY_EDITOR` → `GlxDLSSRREditorHost` / 否则 `GlxDLSSRR`）、`HDCamera`（同 `UNITY_EDITOR_WIN` 分支）、Editor 文件夹本地声明固定 `GlxDLSSRREditorHost`；留在 `Editor/` 的 18 个 `user32.dll` 导入同样保持原有属性与常量拼写原样不动。
4. 跨 `Assembly-CSharp-Editor-firstpass` 调用的包装类必须为 `public static class` 且方法 `public static`；不依赖 `InternalsVisibleTo`（避免程序集改名时授权失效）。

#### 5.1.3 `RuntimeW1Tests` 签名 pin 同步纪律（最易踩坑点）

`Tests/EditMode/WP-R/RuntimeW1Tests.cs` 的 `X64LayoutAndImportMetadataWithoutLoadingLibrary()`（`RuntimeW1Tests.cs:1126`）**不加载 DLL**：校验关键 DTO 的 `Marshal.SizeOf/OffsetOf`，并反射 `typeof(NativeRREditorHost)` 上带 `[DllImport]` 的方法，与 7 项保留签名（`glx_rr_get_optimal_settings`、`glx_rr_get_optimal_settings_range`、`glx_rr_get_last_error`、`glx_rr_get_host_device_generation`、`glx_rr_editor_host_joint_status`、`glx_rr_editor_host_joint_stop_feature`、`glx_rr_editor_host_end_user_execution`）做 `CollectionAssert.AreEquivalent`，逐个断言 Library = `GlxDLSSRREditorHost`（EditMode）、`EntryPoint == 方法名`、`ExactSpelling`、`StdCall`；再用黑名单断言 `glx_rr_init`、`glx_rr_shutdown`、`glx_rr_create_viewport`、`glx_rr_submit_frame`、`glx_rr_get_render_event_func`、`glx_rr_editor_host_force_reset`、`glx_rr_host_diagnostics_v1` 不再被导入。

因此：
- 改动 `NativeRREditorHost` 类上这 7 项保留声明的签名或属性，或把黑名单符号加回来，都会让这个非 Explicit EditMode 测试立刻失败；
- 若把曝光 fence 4 个 `DllImport` 放进新文件 `NativeRRExposure.cs` 的新静态类，则 `NativeRREditorHost` 的现有反射断言完全不动（**推荐放新文件 `NativeRRExposure.cs`**，减少共享文件冲突，也为 `CL-PAR-01` 并行 ownership 减少争用）；
- 任何 `NativeRREditorHost` 声明增删（如收口 `Editor` 本地导入到 `NativeRREditorHostInterop`）必须同 commit 同步 §5.1.1 计数、`NativeRREditorHostInterop` 平台条件分支与本测试，禁止跨天留红。

#### 5.1.4 DTO 布局机器自检

新增/保留 EditMode `NativeAbiLayoutTests`（若合并进现有 `RuntimeW1Tests` 或独立新文件，由 Wave 1 任务指定唯一 Owner）：
- 对插件全部 Native 输入/输出 POD（RR init/frame/resource/generation/receipt/constants/viewport、SR 15 个 POD、Editor `RetirementSnapshot` 等）断言 `Marshal.SizeOf<T>()`、`Marshal.OffsetOf<T>(field)` 与 `Native/exports/abi_layout_manifest.json` 中由 C++ `static_assert(sizeof/offsetof)` 生成的清单一致（**单一来源**：C++ 用 `static_assert` 编译期保证，`abi_layout_manifest.json` 由 C++ 小工具或脚本生成并与 C# 交叉比对，不手写两份魔数后各自漂移）。SR 15 个 POD 的 `sizeof` 已由 `GlxSRB1Tests.cpp` 顶部 `static_assert` 锁死，作为基线核对参照值记录在此：`SrHeaderV1`=8、`SrSessionOpenV1`=96、`SrSessionStateV1`=32、`SrSupportV1`=40、`SrOptionsV1`=48、`SrOptimalV1`=32、`SrKeyV1`=48、`SrConstantsV1`=352、`SrResourceV1`=72、`SrFrameV1`=920、`SrBatchV1`=80、`SrDispatchV1`=32、`SrResultV1`=72、`SrReceiptV1`=88、`SrCloseV1`=48（若拆分搬动导致 `static_assert` 编译失败，说明结构定义被动过，必须停下而不是改断言数值）。
- `RrRetirementRecoveryTests.NativeRetirementSnapshotExportMatchesManagedAbi`（`RetirementSnapshot` size 与 `structSize` 校验返回 `Ok`/`InvalidArg`）纳入每次 `V-EM` 必跑定向集。

---

### 5.2 会话级授权与帧协调分层（CL-SESS-01）

#### 5.2.1 三层词汇分离（禁止混用“模式/会话/路由”）

| 层 | 时间尺度与属主 | 现有类型/状态（保留名称与位置或按 §5.2.3 拆分） | 职责边界 |
|---|---|---|---|
| L-A 用户/管线/命令行请求 | 跨帧持久，用户或资产设置 | `DlssRRUserSettings`（CLI > PlayerPrefs > 资产 > Off 优先级，见 `CL-PRIO-01`）、`RenderPipelineSettings.allowDLSSRayReconstruction` / `enableDLSS`（DRS 下 SR 开关） | 表达“想要什么”，不代表当前帧能跑 RR/SR |
| L-B 会话与宿主生命周期授权 | 一个 Streamline 会话 / 一次 Play 会话 / 跨域重载存活期 | `RrHostRetirementFence`、`NativeSR` 静态 `m_Reserved` / `BlocksRrHost` / `HasStaleReservation`、Editor 宿主的 `s_StartAfterStop` / SessionState resume 键 | 表达“Streamline/NGX 会话能否安全独占或交接”，与单帧路由正交 |
| L-C 单相机单帧路由与图形视图去重 | `frameId` 单调递增的帧内决策，视图 `(cameraId, frameId, viewId)` 去重 | `DualFeatureCoordinator`（`Runtime/DualFeatureCoordinator.cs:115-214`）、返回枚举 `SrFrameRoute { Classic, SuperResolution, RayReconstruction, RayReconstructionFallback, SuppressConsumption }` | 帧内一次性算好路线并对重复声明/多 view 重入返回缓存结果 |

**重要事实（防止误以为 `DualFeatureCoordinator` 包打天下）**：
- `DualFeatureCoordinator.Decide` 虽然实现了 `Pinned`/`PinnedFinalFailure`/`transition` 优先级，但当前 SR 图形路径 `DlssSRRuntimeService.TryReserveGraphView`（`DlssSRRuntimeService.cs:116-123`）调用 `TryDecide` 时传入的是 `srQualified=true, rrCandidate=SrRrCandidate.None, transition=SrTransitionState.Ready`——SR 图内预留本身并不做 RR/SR 二选一，**SR 与 RR 的真实互斥由以下三处共同保证**：
  1. HDRP 路由计划层：`StreamlineSRActiveRoute => !RRRequestedCandidate && ... streamlineSRRouteActive`（`HDCamera.cs:1020-1021`），RR candidate 永远优先于 SR；
  2. 帧循环 pin 前栅栏：`HDRenderPipeline.cs:2368` 调 `PollGraphTransitionBeforeRrPin(camera, rrRequested)` 等待 SR 释放；
  3. 会话互斥与启动门：`RrHostRetirementFence.State` 与 `NativeSR.BlocksRrHost`（SR 编辑器宿主启动条件 `DlssSREditorHost.cs:157-196` 要求 `State == Ready` 且无 quarantine 且 `!NativeSR.BlocksRrHost`；Player SR 宿主 `DlssSRPlayerHost.cs:493-593` 同样要求）。
- 清理**不引入**第二个同义路由枚举（不用 `CameraRouteMode` 取代或并列 `SrFrameRoute`，保持 `SrFrameRoute` 唯一枚举名，避免 `SrB1Tests`/`RuntimeW1Tests` 反射或 using 破坏）。新增 `DlssCameraFramePlan` 时直接内含 `SrFrameRoute Route` 字段（见 `CL-ROUTE-01`）。

#### 5.2.2 `DualFeatureCoordinator` 现行精确语义（冻结，不因拆文件而改）

`Runtime/DualFeatureCoordinator.cs`（215 行）同时放了三块内容：
1. `SrFrameRoute`、`SrRrCandidate`、`SrTransitionState` 三个 public/internal 枚举（`:5-9` 附近）；
2. `internal static class RrHostRetirementFence`（`:11-113`）；
3. `internal sealed class DualFeatureCoordinator`（`:115-214`），含：
   - `TrackSrHost` / `CanBorrowSrHost`（`!m_DrainingSr && !m_SrFaulted && m_ReleaseObservedFrame != unityFrame`）；
   - `PollBeforeRrPin(rrRequested, unityFrame)`：退休超时 `s_RetirementTimeout = 10s`；非 `Ok` 非 `Pending` → `m_SrFaulted = true` + `UnknownOrFaulted`；`m_SrHosts` 清空时置 `m_DrainingSr=false` 并记录 `m_ReleaseObservedFrame = unityFrame`，返回 `DrainingSafe`（保证 **至少隔一帧 Classic 才允许 RR pin**）；
   - `TryDecide(cameraId, frameId, request, srQualified, rrCandidate, transition, out route)`：拒绝 `frameId == 0` 或 `frameId < frame.FrameId`；同一 `frameId` 首次计算后缓存复用；`TryReserveView` 用 `(cameraId, frameId, viewId)` 的 `HashSet<uint>` 去重（落实 `SR-PASS-01`）；
   - `RetireCamera(cameraId)`。

#### 5.2.3 文件拆分规则（零命名空间/类型/签名变更）

- 允许把 `DualFeatureCoordinator.cs` 拆成同目录三个文件：`DualFeatureTypes.cs`（3 个枚举）、`RrHostRetirementFence.cs`（静态栅栏类）、`DualFeatureCoordinator.cs`（协调器类）。
- 拆分时命名空间保持 `Glx.DLSSRR.Runtime`，类名、访问修饰符（`internal` 保持 `internal`）、所有方法签名与参数名（如有 `nameof` 反射依赖，参数名也不改）逐字保留；涉及 `Time.frameCount` 与 `SessionState` 的调用逻辑一字不动。
- `RrHostRetirementFence` 的外部引用点（已核实：`DlssRRPlayerHost.cs:271,307,765`、`Editor/DlssSREditorHost.cs:168`、`Tests/.../CameraRegressionTests.cs`、`Tests/.../RrRetirementRecoveryTests.cs` 反射 `s_Owner`/`s_Faulted`/`s_EditorRecoveryActive`/`s_ReleaseFrame` 四个私有静态字段名）要求 **`s_Owner`、`s_Faulted`、`s_EditorRecoveryActive`、`s_ReleaseFrame` 四个字段名也绝不改名**，否则 `RrHostRetirementFenceTests` / `RrRetirementRecoveryTests` 的反射 SetUp/TearDown 会 NullReference。

---

### 5.3 退役栅栏与跨域恢复不变量（CL-RET-01）

本节冻结已经验证通过的退役恢复行为，是解决“第二次进 Play 报 `SR retirement could not be verified` / `the previous Streamline session has not retired`”问题后的核心约束，清理**只许搬位置，不许改判定**。

#### 5.3.1 SessionState 键精确清单（跨域重载持久化，拼写逐字符冻结）

| SessionState 键字符串 | 读写属主（类） | 含义与归属文件 |
|---|---|---|
| `Glx.DLSSRR.UnitySessionReserved` | `RrHostRetirementFence`（`DualFeatureCoordinator.cs` 内常量） | **RR 侧**会话预约键：为 true 且 `s_Owner == null` 表示“有未收尾的 RR/Editor 原生会话预约（孤儿预约）” |
| `Glx.DLSSRR.RetiredWithResidentNgx` | `RrHostRetirementFence` | 上一轮退役时 native `nvngx_dlssd.dll` 是否仍驻留（resident NGX） |
| `Glx.DLSSRR.RrRetirementUnverified` | `DlssRREditorHost.cs:84`（RR quarantine） | **RR 专属**退役未验证隔离键——**绝不与 SR 隔离键共用** |
| `Glx.DLSSRR.NativeSessionQuarantined` | `DlssRREditorHost.cs:83` | RR native 会话隔离标记 |
| `Glx.DLSSSR.UnitySessionReserved` | `NativeSR.cs:390` `EditorSessionReservation`（**注意是 `DLSSSR` 多一个 S**） | **SR 侧**会话预约键；`NativeSR.BlocksRrHost` / `HasStaleReservation` 读取它——与 RR 的 `Glx.DLSSRR.UnitySessionReserved` 拼写不同，写测试与重构时最易抄错 |
| `Glx.DLSSRR.SrRetirementUnverified` | `Editor/DlssSREditorHost.cs:22` `QuarantinedKey` | **SR 侧**退役未验证隔离键；只有它置位才把 `DlssSREditorHost.RrHandoffState` 推到 `UnknownOrFaulted`，RR 的 `RrRetirementUnverified` 不得污染它（`RrAndSrUnverifiedKeysDoNotCrossContaminate` 测试锁定） |
| `Glx.DLSSRR.ResumeEditorHost` / `Glx.DLSSRR.WarmEditorHost` | `DlssRREditorHost` | 域重载后是否恢复/预热 Editor RR 宿主的请求标志 |
| `Glx.DLSSRR.NativeLeaseRenderTextures` | `DlssRREditorHost`（`DestroyLeaseRenderTextures` `:1101-1116`） | 逗号分隔的 `RenderTexture` instanceId 字符串（`HideAndDontSave` 且名字以 `"RR "` 开头），域重载后通过 `EditorUtility.InstanceIDToObject` 找回并 `DestroyImmediate` 清理遗留租约 RT |

`PInvokeCentralizationTests` 或专门的 `SessionStateKeyContractTests`（EditMode）应用字面量断言上述字符串常量值（防止重构有人“顺手统一拼写”把 `Glx.DLSSSR.UnitySessionReserved` 改成 `Glx.DLSSRR...` 导致 SR 旧键变孤儿）。

#### 5.3.2 `RrHostRetirementFence` 状态机不变量（`DualFeatureCoordinator.cs:11-113`）

- 内存态字段：`s_Owner`（`object`，所有权令牌，用 `ReferenceEquals(owner, s_Owner)` 校验票据归属）、`s_Faulted`（bool）、`s_EditorRecoveryActive`（bool）、`int? s_ReleaseFrame`（最近一次释放完成的帧号）。
- 导出状态 `State`（`SrTransitionState { Ready, DrainingSafe, UnknownOrFaulted }`）判定优先级（**顺序冻结**）：
  1. `s_Faulted` → `UnknownOrFaulted`；
  2. `s_EditorRecoveryActive` → `DrainingSafe`（恢复进行中对外表现为 DrainingSafe 而非 Faulted，见 `OrphanReservationIsFailClosedUntilRecoveryAndSurvivesFailedCompletion`）；
  3. `s_Owner == null && EditorSessionMayBeLive`（`UNITY_EDITOR` 下即 `SessionState` 的 reservation 为 true）→ `UnknownOrFaulted`（**孤儿预约 fail-closed**，阻止新 `Begin()`）；
  4. `EditorResidentNgx` 为 true → **`DrainingSafe`**（驻留 NGX 时仍允许 RR 重启 `Begin()`，但 `RrHostRetirementFence.State` 不是 `Ready` 期间 SR 端 `RrHandoffState` 不得是 `Ready`，实测为 `DrainingSafe` 而非 `UnknownOrFaulted`，从而**只挡 SR 不误杀 RR**）；
  5. `s_Owner != null` 或 `s_ReleaseFrame == Time.frameCount` → `DrainingSafe`（完成释放后的**当帧一帧冷却**）；
  6. 其余 → `Ready`。
- 关键转换语义：
  - `Begin()`：若 `EditorSessionMayBeLive` 则拒绝（返回 null）；`Claim()` 中若 `s_Owner != null || s_Faulted || NativeSR.BlocksRrHost` 返回 null；否则写 reservation=true、`s_Owner = new object()` 并返回 owner 令牌。
  - `Complete(owner, verified, editorResidentNgx)`：`owner` 与 `s_Owner` 不 `ReferenceEquals` 时忽略/拒绝；`!verified` → `s_Faulted = true` 且**保留 reservation=true**（未证实退役绝不释放 fail-closed 预约）；`verified` → 清 `s_Owner`、置 `s_ReleaseFrame = Time.frameCount`、按需更新 `EditorResidentNgx`、erase reservation。
  - `HasOrphanedEditorReservation` => `s_Owner == null && EditorSessionMayBeLive`。
  - `BeginEditorRecovery()`：当 `s_Owner != null || s_Faulted || s_EditorRecoveryActive` 时返回 false，否则置 `s_EditorRecoveryActive = true` 返回 true（重入第二次调用必须返回 false，已被测试断言）。
  - `CompleteEditorRecovery(verified, bool? editorResidentNgx = null)`：失败 `verified=false` → `s_EditorRecoveryActive=false`、`s_Faulted=true`、**保留预约**；成功 → 清 `s_Owner`、`s_ReleaseFrame = Time.frameCount`、若 `editorResidentNgx` 非 null 则写入（传 null 保持旧值），erase reservation、`s_EditorRecoveryActive=false`。
  - `QuarantineEditorSession()`：reservation=true 且 `s_Faulted=true`。
- **驻留 NGX（`EditorResidentNgx`）导致 Editor SR 自动启动保持暂停的边界（有意设计，非缺陷）**：第 4 优先级 `EditorResidentNgx == true` 使 `RrHostRetirementFence.State` 停在 `DrainingSafe`（直到下一次非驻留 NGX 的 RR `Complete(owner, true, false)` 才把 `Glx.DLSSRR.RetiredWithResidentNgx` 清为 false；`RrRetirementRecoveryTests.ResidentNgxRetirementStaysDrainingSafeForSrButAllowsRrRestart` 专门锁定“RR 可重启但 State 仍 DrainingSafe”）。而 Editor SR 自动启动条件要求 `RrHostRetirementFence.State == Ready`（`DlssSREditorHost.cs:168`，`NativeSR.cs:407` 亦检查 `Ready`）。因此一次驻留 NGX 的 RR 会话退役后，Editor SR 自动启动会被有意暂缓（防止在 `nvngx_dlssd.dll` 仍驻留时启动 SR），直到完成一次干净非驻留 RR 周期或 Owner 显式会话复位。清理**严禁**加定时器、域重载回调或初始化钩子自动清掉 `RetiredWithResidentNgx`（那会让驻留 NGX 未释放时强开 SR）；此 UX 边界写入 HANDOFF 未证明/已知行为边界。另：`DlssSREditorHost.QuarantinedKey` 值是 `"Glx.DLSSRR.SrRetirementUnverified"`（前缀是 `Glx.DLSSRR` 而键名中段是 `Sr...`），与 `Glx.DLSSSR.UnitySessionReserved`（中段 `DLSSSR`）拼写不对称是历史事实，**禁止“修正拼写”**。

#### 5.3.3 Native `RetirementSnapshot` 字段与 `issueKind` 0–6 完整映射表

Native `glx_rr_editor_host_retirement_snapshot_v1`（`GlxDLSSRR.cpp:3628-3681`）填充结构（C# `NativeRREditorHost.RetirementSnapshot`，`structSize = Marshal.SizeOf`，错 size 返回 `RRResult.InvalidArg`，见 `RrRetirementRecoveryTests.cs:141-153`）：
- `allocFlags` 位定义：`started=1, cancelled=2, retiring=4, releaseStarted=8, unsafe=16`。
- `frameExec = r.frameExecution()`；`batchTicket = frameExec ? a.evaluate : a.tickets.allocate`。
- `issueSecondaryEventId` 初始化为 `-1`（防残留上一次值被 C# `> 0` 误判）。

| `issueKind` | Native 触发条件（精确表达式） | `issueEventId` | `issueSecondaryEventId` | 回调（`callback` 字段） | `issuePayload` | C# 侧含义 |
|---|---|---|---|---|---|---|
| `1` | `r.ticket != 0 && r.result == GLX_RR_E_PENDING` | `h.eventId + 3` | `-1` | `registerCallback` | `r.ticket` | 补投渲染缓冲注册 Render Event（`+3`） |
| `2` | `a.handle != 0 && a.release != 0 && !a.releaseStarted` | `h.eventId + editorReleaseEvent`（`+6`） | `-1` | `allocCallback` | `a.release` | 补投释放批次事件（release ticket） |
| `3` | `a.handle != 0 && a.cancelled && !a.boundary && batchTicket != 0` | `h.eventId + editorPostBoundaryEvent`（`+5`） | `-1` | `allocCallback` | `-batchTicket`（负 ticket 标识 cancelled boundary） | 已取消批次补 post boundary 以闭合取消边界 |
| `4` | 兜底（`issueKind == 0` 时检查）：`editorSdk.begin.id >= 0 && editorSdk.begin.result == GLX_RR_E_PENDING` | `editorSdk.begin.id`（`base + 1`） | `-1` | `sdkStartCallback` | `editorSdk.begin.ticket` | 补投 SDK start（begin 仍 Pending） |
| `5` | 兜底（`issueKind == 0` 时检查）：`editorSdk.end.id >= 0 && editorSdk.end.result == PENDING` | `editorSdk.end.id`（`base + 2`） | `-1` | `sdkEndCallback` | `end.ticket` | 补投 SDK end（end 仍 Pending） |
| `6` | `a.handle != 0 && !a.cancelled && a.started && !a.boundary && batchTicket != 0` | `h.eventId + editorAllocationEvent`（`+4`） | `h.eventId + editorPostBoundaryEvent`（`+5`） | `allocCallback` | `batchTicket` | 已 started 未完成批次：补批次事件 + 独立 CommandBuffer 的 boundary |
| `0` | 以上均不满足 | 无效/无需补发 | `-1` | 无 | 无 | 无待补发项，继续常规轮询 |

Native batch 回调接收语义（`GlxDLSSRR.cpp:3472-3513`，重构时不得改）：
- `event != editorReleaseEvent && !batchTicket` → 直接忽略（无效票据）；
- `a.cancelled && event != editorReleaseEvent` → 仅当 `event == editorPostBoundaryEvent && id == -batchTicket && !a.boundary` 接受（已取消批次只认对应的 cancelled boundary）；
- `event == editorAllocationEvent` 且 `a.started` → 忽略（**开始幂等**，重复补发 `+4` 不会重复 start）。

C# `StepEditorRecovery` 循环不变量（`DlssRREditorHost.cs:1071-1159` 及后续段）：
1. `allocFlags & 16`（`unsafe`）→ 抛错拒绝自动退役（绝不强杀仍在 GPU 引用的资源）；
2. 活跃分配但 `regTicket == 0` → 抛错（缺注册票据无法安全释放）；
3. `allocHandle == 0` 且未发布注册 → `glx_rr_editor_host_discard_unpublished_registration(key, regTicket)`：`Pending` 等下一 tick 再试，`Ok` 后调 `DestroyLeaseRenderTextures()` 清托管租约 RT；
4. `IssueRecoveryHint` 限频节流 `now + 0.1s`，主/次事件分两个 `CommandBuffer` 提交（见 `CL-EVT-01` §3.5.2，拆分文件时优先把 `IssueRecoveryHint` 提取成纯函数 `BuildRecoveryCommandBuffers(in RetirementSnapshot)` 便于单测，但保留原行为）；
5. 完整释放/丢弃 → 收 release receipt → 销毁租约 → host ACK → SDK stop/unload（或验证驻留 NGX 路径：`unloadStatus == UnavailableStatus` 等驻留判据）→ `present_stop` → `CompleteEditorRecovery(true, residentNgx)`；任何失败 → `CompleteEditorRecovery(false)`；
6. 非迭代器 `EditorApplication.update` 驱动器有 **30s** 恢复截止期限，超时走未验证分支（保留预约并 fail-closed），禁止把超时改成“超时当作成功清预约”。

---

### 5.4 资源租约与双回执生命周期（CL-RES-01）

#### 5.4.1 “CPU 录制完成” ≠ “GPU 执行完成” ≠ “宿主已确认退役”

跨模块资源生命周期最大的错误来源就是把三个时刻混为一谈。`C-LIFE-01`、`SR-RETIRE-01` 与退役栅栏契约共同确立了下面的严格链条，拆分到任何新文件/新类都必须保持顺序不变：

1. **命令记录（CPU record）**：渲染线程/主线程把 Render Event 或 native evaluate 命令录进 `CommandBuffer`。此时 GPU 可能根本还没执行，**绝不能**因“已录制/已提交”就销毁 `RenderTexture` 或释放 D3D12 资源。
2. **Native 回执（release receipt）**：`glx_rr_get_release_receipt(...)` / `glx_rr_prepare_release` / `get_release_receipt` 等返回带 `completed` fence 值的 `NativeRRReleaseReceipt`（24 字节，`completed` offset 16，`RuntimeW1Tests:1195-1214` pin）。Native 侧只有确认 GPU fence 越过该 release 点后才给出“已退役”回执。
3. **托管租约销毁（destroy lease RT）**：收到已验证回执后，才销毁 `RRGuideResources` 持有的显式 `new RenderTexture(...)`（注意：它们不是 `RenderGraph` 临时纹理，而是 `RTHandles.Alloc(rt)` 包装的持久租约，`RRGuideResources.cs:152-180`；深度槽是 `GraphicsFormat.None` + `depthStencilFormat = D32_SFloat` 的 depth-only RT，`enableRandomWrite = !depth`、`msaaSamples=1`、`useMipMap=false`、`useDynamicScale=false`）。销毁顺序要求“先解除 RenderGraph import/回调引用，再销毁底层 RT”，跨域恢复时还需检查并清理 `NativeLeaseRenderTextures` 里登记的 `HideAndDontSave` 遗留 RT（在 native 确认不再使用后，`DestroyLeaseRenderTextures` 里用 `EditorUtility.InstanceIDToObject` + `DestroyImmediate`）。
4. **宿主 ACK（ack_host_retired）**：`glx_rr_ack_host_retired(key, ..., releaseSerial)` 通知 native 宿主托管侧已完成销毁与退役收口，native 此后才可清理对应的 slot/generation 记录或推进下一 session 的准入。
5. **close session / SDK stop / Present 恢复**：全部租约 ACK 完成后才走会话 close / `presentCommon` 停止或 Present 观察桥解绑。`DlssRRPlayerHost.cs` 与 `DlssRREditorHost.cs` 退役路径不得跳过 ACK 直接 close。

#### 5.4.2 失败保留所有权原则（任何一阶段失败都不“假释放”）

- release 返回 `Pending` → 下一 tick 轮询，不重复发冲突命令，不销毁 RT；
- release 失败或超时无法验证 GPU fence → **不销毁**仍可能被 GPU 读取的 lease 资源，进入 quarantine / `s_Faulted` 并保留 reservation（`CL-RET-01`）；
- SR 侧：`NativeSR.BlocksRrHost` 在 `m_Reserved || m_CloseObservedFrame == unityFrame`（或 SR SessionState 预约键）期间持续为 true，保证 SR 刚释放的当帧 RR 不会立刻抢占会话；
- 退役生命周期加固点（不得回退）：
  - GPU 退役验证必须先通过 fence 证据，host 回调隔离（native 回调中抛出的托管异常不得逃逸进 native/Unity 崩溃进程，必须捕获并转为失败状态）；
  - Play Mode 改画质不重建 HDRP pipeline（由 `HDRenderPipelineAsset.ApplyRuntimeDynamicResolutionSettings` + `SetPlayModeStreamlineSRQuality` 实现，见 `CL-PASS-01` / §6.4）；
  - 一帧 `DrainingSafe` 冷却帧内禁止把“刚 release 完”当成“立即可重启”。

#### 5.4.3 SR 资源绑定与失败回退衔接

SR 的 `Lease` 生命周期与 RR 对称但接口独立：
- `DlssSRHostSubmission.SubmitGraphFrame`（`Runtime/DlssSRHostSubmission.cs:661-741`）每帧开头轮询 `m_PendingGraphBatch` 的 fence：上一批次仍 pending → 返回 Busy 拒绝（属干净 pre-handoff 拒绝 → Classic，**不报错**）；成功录制进 graph pass 的 `commandBuffer` 后才置 `Handed`、移入 `m_HandedLeases`。
- 即时 handoff 故障在 `DlssSRHostBackend.SubmitGraphFrame`（`DlssSRPlayerHost.cs:342-349`）置 `m_RuntimeFaulted = true` 且 `handed = false`，后续帧 `Available` 变 false → 路由与 optimal query 拒绝 → Classic。注意：**真正把 SR 永久停下来的不是 `DualFeatureCoordinator`，而是 `DlssSRHostBackend.m_RuntimeFaulted` 与宿主退役状态机**（§5.2.1 的纠正说明），重构时不得把故障 latch 只放在 coordinator 里而漏掉 backend latch。
- SR 结果分类唯一权威为 `DLSSPass.StreamlineSR.cs:134-149` 的 `ClassifyStreamlineSROutcome`（`SuppressConsumption` / `RejectClassic` / `ConsumeSrOutput` / `ConsumeSpatialFallback`）及 `TryDeclareStreamlineSRPass` / `ExecuteStreamlineSRPass` 中的组合判定（`:676-684` 的快速成功条件 `handed && Handoff==Handed && Outcome==Pending && Disposition==None && Observation==NoCall && Failure==Ok && BatchId != 0` 是“已投递待异步回执、先消费输出”的契约条件，清理时**不得擅自把 Pending 改成必须 Evaluated 才消费**，否则会改变帧投递模型——真实后果详见 §6.3 与 §12 `D-CL-*` 边界说明）。
## 6. HDRP 集成层解耦（路由、Bypass、DLSS Pass、RT/格式/Guide 契约）

本章所有文件路径相对于本地内嵌 HDRP 包 `Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/`，插件路径相对于 `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/`。基线行号为当前源码实测位置。

### 6.1 统一相机帧路由计划（CL-ROUTE-01）

#### 6.1.1 现状三种 RR 状态与一条 SR 路由（绝不可再混成一个布尔值）

审计确认当前代码里存在**三个不同时间尺度、不同真值的 RR 状态**，外加 SR 路由：

1. **候选（Candidate / Request）**：`HDCamera.RRTargetSize` 非零即 `RRRequestedCandidate == true`（`RenderPipeline/Camera/HDCamera.cs:1001-1002`）。由 `HDRenderPipeline.TryCalculateFrameParameters`（`HDRenderPipeline.cs:2884`）调用 `SetupRRCandidate`（`HDRenderPipeline.cs:1238-1307`）在**每帧最终 preflight 完成之前**通过 `BeginRRFrame(target)`（`HDCamera.cs:1005-1009`，同时把 `m_RRActive` 重置为 false）写入。
   只要处于 candidate（哪怕最后 preflight 拒绝、`m_RRActive == false`），相机就已经表现为：`UpsampleSyncPoint() == BeforePost`（`HDCamera.cs:1038-1041`）、`IsTAAUEnabled()` 为 false（`:1029`）、`RequiresCameraJitter()` 为 true（`:1075`）且 Halton 长度 32（`:1331-1333`）、全像素 jitter 跳过 `taaJitterScale`（`:2166-2174`）、`UpdateAntialiasing` 强制 `antialiasing = None`（`:1821-1822`，在 Volume/AA 数据读取前生效）、DRS 被 `TryPinRRSize` 锁定（`HDRenderPipeline.cs:1199-1219`）。
2. **激活（Active RR）**：`m_RRActive` 由 `ApplyRRPreflight(mode)`（`HDCamera.cs:1011-1015`）设为 `mode == RayReconstruction && RRRequestedCandidate && actualWidth == RRTargetSize.x && actualHeight == RRTargetSize.y`，对外通过 `IsDLSSRREnabled()`（`HDCamera.cs:1017`）暴露。所有 RT 降噪器/阴影降噪旁路与非 RT SSR 跳过都只看 `IsDLSSRREnabled()`（见 `CL-BYP-01`）。`IsAnyDLSSEnabled()`（`HDCamera.cs:1018`）在 Runtime 无其它调用方，清理可标记 obsolete 内部注释但保留兼容。
3. **Guide 捕获与原生提交（Graph capture / Native submission）**：每 graph 的 `m_RRGuideCapture` 在 `HDRenderPipeline.RenderGraph.cs:199-201` 只要 `Request != null && !aovRequest.isValid` 就创建（`:419` 置 null）；**`RRGuideCapture.BeginRecording`（`:814-828`）本身不检查 `IsDLSSRREnabled()`**。真正的 native 提交还要求已 staged 的 `beforePostAllocation` 回调（仅由 `StageRREditorBeforePost`，`RRGuideCapture.cs:165-207` 赋值）以及完整的 `allocationRequiredProducers`（`RRBeforePostPass` `:954-955`）。
4. **SR 路由**：`HDCamera.StreamlineSRActiveRoute => !RRRequestedCandidate && m_AdditionalCameraData != null && m_AdditionalCameraData.streamlineSRRouteActive`（`HDCamera.cs:1020-1021`）。`HDCamera.IsDLSSEnabled()`（`:1025`）现在语义是 **Streamline SR 路由开启**（不是 RR），`UpsampleSyncPoint()` 对 SR 读资产 `DLSSInjectionPoint`（`:1043-1045`）。

#### 6.1.2 统一帧计划 `DlssCameraFramePlan` 设计（纯托管只读快照，不改权威判定）

为避免 HDRP 各文件反复各自拼接 `IsDLSSRREnabled() || rrRequested` 等布尔组合（这也是过去抖动/旁路不同步的温床），引入不可变快照结构，放在 `RenderPipeline/Camera/DlssCameraFramePlan.cs`（独立 `internal readonly struct`，不持有任何 native 资源，也不依赖 `HDCamera` 改 partial——**实测 `HDCamera` 当前是 `public class HDCamera` 非 partial（`HDCamera.cs:24`）**，不要把 `HDCamera` 改成 partial）：

```csharp
// 所在程序集：Unity.RenderPipelines.HighDefinition.Runtime（HDRP 内部，不暴露给外部插件程序集）
internal enum DlssFrameRouteKind { Classic, RayReconstructionCandidate, RayReconstructionActive, StreamlineSuperResolution }

internal readonly struct DlssCameraFramePlan
{
    public readonly DlssFrameRouteKind Kind;          // 展示/分类标签
    public readonly SrFrameRoute CoordinatorRoute;    // 若走 DualFeatureCoordinator 时的 SrFrameRoute 结果（无则为默认 Classic）
    public readonly bool RrCandidate;                 // == RRRequestedCandidate（原样快照）
    public readonly bool RrActive;                    // == m_RRActive（IsDLSSRREnabled()）
    public readonly bool SrActive;                    // == StreamlineSRActiveRoute（!RrCandidate && streamlineSRRouteActive）
    public readonly DynamicResolutionHandler.UpsamplerScheduleType SyncPoint; // 与 UpsampleSyncPoint() 完全同值
    public readonly bool RequiresJitter;              // 与 RequiresCameraJitter() 完全同值
    public readonly bool TaaUEnabled;                 // 与 IsTAAUEnabled() 完全同值
    public readonly DlssBypassMask BypassMask;        // 见 CL-BYP-01：仅当 RrActive 为 true 时非零
}
```

规则：
1. **权威源不变**：`C-STATE-01` 的 `ActiveMode`/`RequestedMode`/`Availability` 权威仍由 `DLSSRRRuntimeService` / `HDCamera.m_RRActive` 持有；`DlssCameraFramePlan` 是每帧相机循环在固定两个锚点（Phase 1 `TryCalculateFrameParameters` candidate 确定后、Phase 2 `HDRenderPipeline.cs:2687-2701` `ApplyRRPreflight` 之后）刷新缓存的**派生快照**，`RrCandidate`/`RrActive`/`SrActive` 直接从 `HDCamera` 字段读取，不在 Plan 里重新发明一套 preflight 判定。
2. **单点派生查询**：`HDCamera.UpsampleSyncPoint()`、`RequiresCameraJitter()`、`IsTAAUEnabled()`、`IsDLSSEnabled()`、`IsDLSSRREnabled()` 的计算表达式本身保持原代码不动（避免改变求值时机——例如 `StreamlineSRActiveRoute` 依赖 `m_AdditionalCameraData` 当前字段），外部改造点若原本调它们就继续调，或用纯属性转发到 Plan 的同字段但**必须在同一锚点赋值后读取**。清理期优先“先加 Plan 结构并在锚点生成 + 用 EditMode 等价断言验证 Plan 各字段与对应原 getter 一致，再逐步替换散点重复布尔组合”，绝不在纯搬移 commit 里改 `m_RRActive` 赋值条件。
3. **SR/RR 互斥顺序保持不变**：`StreamlineSRActiveRoute` 的 `!RRRequestedCandidate` 必须保留（`TryCalculateFrameParameters` `HDRenderPipeline.cs:2886-2892` 在 SR 激活时同时禁用 `FrameSettingsField.Antialiasing` 并启用 jitter，RR candidate 优先级高于 SR route）。禁止把 SR 路由放到 RR pin 之后独立生效。
4. **`DualFeatureCoordinator` 与 Plan 的关系**：`SrFrameRoute` 由 `DualFeatureCoordinator.TryDecide` 产出，服务于 graph view 去重与会话路由缓存；`DlssCameraFramePlan` 是 HDRP 帧参数派生快照。两者通过 `CoordinatorRoute` 字段关联展示，**不**互相替代，也不修改 `DualFeatureCoordinator` 现有签名（`CL-SESS-01`）。
5. **纯函数构造入口与整文件哈希冻结（支撑 Wave 0/1 冻结与 Wave 2/3 并行）**：
   - `DlssCameraFramePlan.cs` 内只放 `internal enum DlssFrameRouteKind` 与 `internal readonly struct DlssCameraFramePlan`（含上述 9 个只读字段、`FromFields`、`ComputeBypassMask`），**自包含纯 C# 类型，完全不引用 `HDCamera`**：
     `internal static DlssCameraFramePlan FromFields(bool rrCandidate, bool rrActive, bool srActive, DynamicResolutionHandler.UpsamplerScheduleType syncPoint, bool requiresJitter, bool taaUEnabled, SrFrameRoute coordinatorRoute)` 纯值组装，`Kind` 派生顺序为 `rrActive` → `RayReconstructionActive`、`rrCandidate && !rrActive` → `RayReconstructionCandidate`、`srActive && !rrCandidate` → `StreamlineSuperResolution`、否则 `Classic`（**注意 `Kind` 只是展示标签，不参与任何门控判定**；正常路由下 `RrCandidate` 与 `SrActive` 因 `StreamlineSRActiveRoute` 含 `!RRRequestedCandidate` 不会同真），`BypassMask = ComputeBypassMask(rrActive)`；
     `internal static DlssBypassMask ComputeBypassMask(bool rrActive)` 为 §6.2.3 唯一位映射函数。
   - `HDCamera` 侧只需 Wave 0 由 Integrator（当时无任何并行 Lane）在 `HDCamera.cs` 类内一次性加两行代码（同程序集内可直接读私有字段 `m_RRActive`）：
     `internal DlssCameraFramePlan FramePlan;` 与 `internal void RefreshFramePlan(SrFrameRoute route = SrFrameRoute.Classic) => FramePlan = DlssCameraFramePlan.FromFields(RRRequestedCandidate, m_RRActive, StreamlineSRActiveRoute, UpsampleSyncPoint(), RequiresCameraJitter(), IsTAAUEnabled(), route);`（`SrFrameRoute` 默认参数保证 Wave 0 骨架阶段及未接 coordinator 调用点时无需改签名；Wave 3 `H-Core` 若有现成 `SrFrameRoute` 局部值可传入，没有则保持默认 `Classic`，仅影响 `CoordinatorRoute` 展示字段）。可访问性说明：`SrFrameRoute` 是 `Glx.DLSSRR.Runtime` 的 `internal` 枚举，但插件 `Runtime/DlssSRRuntimeService.cs` 已有 `[assembly: InternalsVisibleTo("Unity.RenderPipelines.HighDefinition.Runtime")]`（程序集级属性对整个 `Glx.DLSSRR.Runtime` 生效），HDRP Runtime 程序集可直接使用该类型与 `HDCamera` 内 `internal` 成员，**无需改任何 asmdef 或新增 `InternalsVisibleTo`**。
   - **整文件冻结规则**：`DlssCameraFramePlan.cs` 与 `DlssBypassMask.cs`（`DlssBypassMask` 枚举单独放 `RenderPipeline/Camera/DlssBypassMask.cs`，`internal` 可见性）在 Wave 0 由 Integrator 一次写全（含 `FromFields`、`ComputeBypassMask` 完整实现，不留 `NotImplementedException` 占位；`HDCamera.cs` 那两行也在 Wave 0 一并写入），自 `CL-B1` 起以 `DlssCameraFramePlan.cs` 与 `DlssBypassMask.cs` **整文件 SHA256** 写入 `interface_freeze_sha256` 冻结。Wave 2 及以后的子代理**一律不得修改这两个文件**，只能新增调用它们的代码与测试；若发现字段/方法不够用，按 `interface_change_request` 上报 Integrator 串行处理。

#### 6.1.3 RR 候选、终检与宿主重启边界（已知行为基线）

- `SetupRRCandidate` 前置条件（`HDRenderPipeline.cs:1238-1307`，全部保留）：`allowDLSSRayReconstruction && allowDLSSRRPresent`、`runtimeRR.RequestedMode == RayReconstruction`、`!NativeSR.BlocksRrHost`、相机合格 `IsRRCameraEligible`（`Game` 相机、tag `MainCamera`/`main` 判定以 `:1221-1222` 原码为准、`!xr.enabled`、`!IsPathTracingEnabled()`）、平台 `IsRRPlatformSupported`（Windows Editor/Player + D3D12，`:1224-1226`）、post-processing 开、FrameDebugger 关、`QuerySupport`、`TryGetOptimalSettings`、相机 snapshot `Availability == Ready`、`TryPinRRSize` 成功，Editor 还需 `EditorRegistration.AdmitPipelineFrame(camera)`。
- Editor 宿主资产额外硬要求：`supportRayTracing && supportSSR && supportSSGI`（`Editor/DlssRREditorHost.cs:1402-1403`），而 HDRP `SetupRRCandidate` 与 Player RR 宿主不在 C# 硬查 `supportSSGI`——这一不对称是基线事实，清理**不拉平**它（拉平会改变拒绝条件），只在 Plan/文档注释标明。
- Editor 宿主停止与自动重启（`DlssRREditorHost.StopReason` `:1335-1377`）：当资产关键设置（`allowDLSSRayReconstruction`、`allowDLSSRRPresent`、`supportRayTracing/SSR/SSGI`、`colorBufferFormat`、post buffer format、`dlssRRRenderScale`、`dlssRRPreset`）、质量档/pipeline asset、场景、相机/target/frameSettings override、FrameDebugger 或相机 `Faulted` 变化时 stop，若资产 RR flag 仍允许则置 `s_StartAfterStop = true` 自动重启；启动要求恰好 1 个启用的 `MainCamera`，post buffer 允许 R16G16B16A16 或 R32G32B32A32（R11G11B10 警告后允许，`:1379-1424`）。

---

### 6.2 Bypass 掩码与模式矩阵解耦（CL-BYP-01）

#### 6.2.1 审计真实结论（先纠正假设，再设计）

逐项核实源码后确认：**现行所有“活的”降噪器旁路已经统一以 `hdCamera.IsDLSSRREnabled()`（最终 `m_RRActive`）为门**，并不存在散落的 `rrRequested` 直接旁路降噪器的情况。真正的问题是：

- 每个文件各自写 `rrActive ? ... : Denoise...` 或 `if (!rrActive && settings.denoise && !transparent)`，缺少一张集中的 `C-MODE-01` 模式 → Bypass 映射表可供测试审计；
- Editor-only `RRBranchProbe`（`RenderPipeline/RR/RRBranchProbe.cs:1-70`，整个文件包在 `#if UNITY_EDITOR` 内）在多个降噪文件里注入 `.noisy` 标志/readback/计数器以及 Editor 下的 `rrActive` 辅助判定，与生产门混在一起难以一眼区分；
- 有若干“代码里有旁路分支但实际到不了”或“其它阴影类型刻意不旁路”的特殊项，清理者若不读 preflight 很容易误删误改（例如把 Area Light 降噪也旁路掉，或删掉看似不可达的 SSGI 分支但破坏 `RRBranchProbe`）。

#### 6.2.2 全部旁路/门控调用点精确清单（`file:line` 唯一真值表）

以下“旁路条件”列出的 `rrActive` 均指局部变量 `bool rrActive = hdCamera.IsDLSSRREnabled()`：

| 效果 | 精确文件与行号 | 当前 RR 激活（`m_RRActive == true`）行为 | 当前未激活 / Candidate 被拒（`m_RRActive == false`）行为 | 清理规则 |
|---|---|---|---|---|
| RTAO | `RenderPipeline/HDRenderPipeline.RaytracingAmbientOcclusion.cs:47-62` | 全 `actualWidth/Height` trace；`ao = rrActive ? traceResult.signalBuffer : DenoiseAO(...)`；采样帧 `GetCameraFrameCount() & 0x7fffffff`（`:55`）；仍调 `ComposeAO` | 跑 `DenoiseAO` 与经典 AO 合成 | 仅把 `rrActive` 因子替换为 `BypassMask` 对应位，其余逐字保留 |
| RTGI Performance | `RenderPipeline/HDRenderPipeline.RaytracingIndirectDiffuse.cs:305-344` | `fullResolution = rrActive \|\| settings.fullResolution \|\| !RayTracingHalfResAllowed()`；`DirGenRTGI(..., rrActive)`；`if (rrActive) return lightingBuffer;`（`:335-336`）跳过 Upscale + `DenoiseRTGI` | 跑 Upscale + `DenoiseRTGI` | 保留早返回结构，不改 sampling tag |
| RTGI Quality | `RenderPipeline/HDRenderPipeline.RaytracingIndirectDiffuse.cs:510-525` | 传 sample frame `cameraFrameCount & 0x03ffffff`（或 `-1`）；跳过 `DenoiseRTGI` | 跑 `DenoiseRTGI` | 同上 |
| RTGI vs SSGI 模式 | `HDRenderPipeline.GetIndirectDiffuseMode`（`RenderPipeline/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs:39-66`）；preflight `RenderPipeline/HDRenderPipeline.RRDispatch.cs:102-104` | `ScreenSpace` GI 模式在 preflight 即被拒（理由 `"RR does not support screen-space GI that uses previous-frame color."`），故 RR 激活时不会走纯 SSGI | SSGI 正常跑 | `RRDispatch.cs` 的拒绝判定不动 |
| SSGI 内部旁路 | `RenderPipeline/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs:488-505`（`:494-495`） | 代码里有 `rrActive` 时全分辨率 trace 并跳过 `DenoiseSSGI`/`UpscaleSSGI` 的分支，但在当前 preflight 下**对纯 ScreenSpace 模式不可达** | 正常 SSGI denoise/upscale | 保留分支与测试兼容（`RRBranchTests`/`RRCallsiteTests` 可能静态断言该文本存在，删除前先核对这些测试断言字符串！） |
| RTR Performance | `RenderPipeline/HDRenderPipeline.RaytracingReflection.cs:450-499` | 强制全分辨率（`rrActive`）；仅当 `m_RRGuideCapture != null && fullResolution && !transparent` 时创建瞬态 `"RR Raw RTR Distance"` `R32_SFloat`（`:473-479`），传 `DeferredLightingRT`（参数 `rrDistance` 在 `RaytracingDeferredLightLoop.cs:235`，`builder.WriteTexture` 于 `:281-282`）；调 `m_RRGuideCapture.Distance(...)`（`:481`）；始终 `AdjustWeightRTR`；`if (!rrActive && settings.denoise && !transparent)` 跳过 `DenoiseReflection`（`:487`）；`_RRReflectionSampleFrame` 在 `DirGenRTR` `:131,149` 设置 | 跑 `DenoiseReflection` | 保留 `transparent`、`settings.denoise`、`m_RRGuideCapture != null` 局部条件，只把 `rrActive` 因子收敛到 mask |
| RTR Quality | `RenderPipeline/HDRenderPipeline.RaytracingReflection.cs:650-667`；preflight `RRDispatch.cs:68-70,114-117,264-265` | **Hard preflight rejection**：`"Quality RTR has no RR hit-distance producer."`，故 Quality RTR 永远跑 `QualityRTR` + `DenoiseReflection`；非 RT 的 SSR 谓词（`rayTracedReflection` at `RRDispatch.cs:114-117`）同样不设置 `HitDistance` producer | 跑 Quality RTR + denoiser | 禁止删除 Quality RTR preflight 拒绝（删了会让缺 hit-distance 的 RR 强行跑） |
| 非 RT 光栅 SSR | `RenderPipeline/HDRenderPipeline.LightLoop.cs:1203-1216` | `!usesRaytracedReflections && hdCamera.IsDLSSRREnabled()` 时返回 `blackTextureXR`（跳过光栅 SSR）。注意 `RRGuideCoverageBuilder.Required`（`RRGuideCoverageBuilder.cs:52-55`）恒含 `RRProducer.HitDistance`，而 `RRProductionProducerMask`（`RRGuideCapture.cs:95`）只在 `rayTracedReflection` 为 true 时给 `HitDistance`——所以没有 perf RT SSR 时 RR 本来就过不了 producer 完整性门 | 跑经典光栅 SSR（candidate 仍按 BeforePost 上采样） | 保留 `blackTextureXR` 返回与条件，不改 producer 矩阵 |
| RTSSS | `RenderPipeline/HDRenderPipeline.RaytracingSubsurfaceScattering.cs:346-369` | `rrSampleFrame = GetCameraFrameCount() & 0x7fffffff`（`:355`）；`!rrActive` 时跑 `DenoiseRTSSS`（`:357-358`），激活时跳过；始终 `CombineRTSSS` | 跑 `DenoiseRTSSS` | 收敛 `rrActive` 因子，保留 sampleFrame 位掩码 |
| RT 阴影（方向光） | `RenderPipeline/HDRenderPipeline.ScreenSpaceShadowsDirectional.cs:132-136,149,218,284-295` | `rrSampleFrame = cameraFrameCount & 0x7fffffff`，写 `_RRShadowSampleFrame`；跳过 `if (filterTracedShadow && softShadows && !rrActive)`；仍调 `WriteScreenSpaceShadow` | 正常阴影 filter/denoise | 只收敛 `!rrActive` 因子，`filterTracedShadow && softShadows` 原样保留 |
| RT 阴影（点/聚光） | `RenderPipeline/HDRenderPipeline.ScreenSpaceShadowsPunctual.cs:167-171,179,253,318-327` | 同上（`filterTracedShadow && props.softShadow && !rrActive`） | 正常 filter | 同上 |
| Area Light 阴影 | `RenderPipeline/HDRenderPipeline.ScreenSpaceShadowsArea.cs:294-409`（`:298,320,360,407`） | **刻意不旁路**：`filterTracedShadow` 不查 `rrActive`/`IsDLSSRREnabled()`，不设 `rrSampleFrame` 覆盖，area denoise/TAA kernel 照跑；preflight coverage 也不以 area shadow 为门 | 不变 | **严禁**为了“统一”给它加 RR bypass |
| Recursive / Path Tracing | `RenderPipeline/HDRenderPipeline.RaytracingRecursiveRenderer.cs`（无 RR hook）；`HDCamera.RequiresCameraJitter`（`HDCamera.cs:1070-1076`）；资格 `HDRenderPipeline.cs:1221-1222`；preflight `RRDispatch.cs:262-263` | 无 RR 降噪旁路；PathTracing 拒绝 RR candidate 并禁用 jitter | N/A | 不动 |
| 采样 shader 随机流 | `RenderPipeline/Raytracing/RaytracingSampling.hlsl:9-24,97-112`（`RR_SAMPLE_STREAM_AO = 0x4000u`、`RR_SAMPLE_STREAM_SSS = 0x8000u`，PCG3D `RRDirectionSample`，`PackRRQualityGISample` bit31 + `(frame & 0x03ffffff) << 5` + ordinal；接入 `RaytracingAmbientOcclusion.raytrace:28,87-88`、`RaytracingIndirectDiffuse.compute:34,113-116`（effect `0x47495252u`）、`RayTracingIndirectDiffuse.hlsl:51,143-144` + `ShaderPassRaytracingIndirect.hlsl:50`、`RaytracingReflections.compute:48-53,64,80`（effect `0xd2545252u`）+ `RaytracingReflections.raytrace:188`（`sampleIndex & 255u`）、`RayTracingSubSurface.raytrace:35,88` + `SubSurface.hlsl:47,74-78`、`RaytracingShadow.compute:67-75,524,584-588,621`） | 使用 RR 专属 PCG3D 无噪声时间序列采样替代 stock 蓝噪声 `GetBNDSequenceSample` | 非 RR 激活分支走 stock 蓝噪声（shader 内按 keyword/`rrActive` uniform 分支） | **本清理不改 HLSL 采样器公式、stream tag、effect hash 或 frame 位掩码**（改了属于画质/噪声特征变更，违反 `CL-GOV-01`） |

#### 6.2.3 `DlssBypassMask` 设计（1:1 等价映射，不吞并局部条件）

```csharp
[System.Flags]
internal enum DlssBypassMask : uint
{
    None                    = 0,
    RtAoDenoise             = 1u << 0,
    RtGiDenoise             = 1u << 1,
    RtReflectionDenoise     = 1u << 2,
    RtSssDenoise            = 1u << 3,
    RtShadowDenoiseDir      = 1u << 4,
    RtShadowDenoisePunctual = 1u << 5,
    NonRtRasterSsr          = 1u << 6,
    // 注意：刻意不设 AreaShadowDenoise、不设 SSGI（避免暗示 SSGI 已支持 RR）。
}
```

- 映射函数唯一实现于 `RenderPipeline/Camera/DlssCameraFramePlan.cs` 中 `DlssCameraFramePlan.ComputeBypassMask(bool rrActive)`（`DlssBypassMask` 枚举本体放 `RenderPipeline/Camera/DlssBypassMask.cs`）：`ComputeBypassMask(bool rrActive) => rrActive ? DlssBypassMask.RtAoDenoise | ... | DlssBypassMask.NonRtRasterSsr : DlssBypassMask.None;`。
- **只替换 `rrActive` 单个布尔因子**：例如 `if (!rrActive && settings.denoise && !transparent)` 等价改写为 `if (!mask.HasFlag(DlssBypassMask.RtReflectionDenoise) && settings.denoise && !transparent)`（性能敏感处用 `(mask & DlssBypassMask.RtReflectionDenoise) == 0`，避免 `HasFlag` 装箱——统一用 `!= 0` 位运算）。禁止把 `settings.denoise`、`transparent`、`filterTracedShadow` 等并入 mask，因为它们是 per-pass/per-light 局部值。
- 若保留 `bool rrActive = ...` 局部变量减少 diff，则 `bool rrActive = plan.RrActive;` 与 `IsDLSSRREnabled()` 等价；无论哪种方式都必须通过等价测试：
  1. 新增 EditMode 测试遍历 `m_RRActive` true/false × 各 `DlssBypassMask` 断言每一位与 `IsDLSSRREnabled()` 真值一致；
  2. 跑 HDRP 包内现有 RR 路由/旁路测试集 `Tests/Runtime/RayTracingRR/`（`WP-B/RRBranchTests.cs`、`RRCallsiteTests.cs`、`RRCameraGateTests.cs`，`WP-C/DLSSPassRegressionTests.cs`、`RRPreflightTests.cs`，`WP-G/RRGuideTests.cs`，asmdef 为 `Unity.RenderPipelines.HighDefinition.Runtime.Tests`）——注意这些测试里若有源码字符串匹配（如查找 `DenoiseRTGI` 或 `!rrActive` 字面量），重构时必须同步检查并按真实等价语义调整测试，但不能为了过测试删掉测试意图（在任务报告中单独列出测试字符串适配 diff）。
- **静态扫描防回归测试**：`BypassCentralizationTests`（放 HDRP `Tests/Editor/` 或插件 EditMode 测试）扫描 HDRP Runtime `.cs`：
  - 禁止在非 `#if UNITY_EDITOR` 诊断区的渲染判定中出现 `RRBranchProbe`（见下）；
  - 禁止新增对 `IsDLSSRREnabled()` 的散点复合取反拼接新 bypass（新 bypass 必须经 `DlssBypassMask` 与 `D-CL` 评审）。

#### 6.2.4 `RRBranchProbe` 与 Witness 的隔离定位

`RRBranchProbe` 是纯诊断见证（`#if UNITY_EDITOR`）：它收集 `.noisy` buffer、异步 readback 与计数器用于验证“旁路是否真的走了未降噪分支”，**本身不属于生产路由依据**。规则：
- 生产门 `IsDLSSRREnabled()` / `m_RRActive` 的计算**绝不 OR 进 `RRBranchProbe` 的任何布尔量**；若现有代码有 `rrActive || probe.xxx` 之类写法（仅限 `#if UNITY_EDITOR`），必须核查 `Tests/Runtime/RayTracingRR` 与 `RRPreflightTests` 是否依赖该观察语义——依赖则保留在 `#if UNITY_EDITOR` 的 witness 块内并加注释 `// witness-only, never affects production route`，Player 与非 Editor 编译结果经编译宏验证零差异。
- `CaptureExposure`、`RRPreflight.ExposureObserved` / `IndirectDiffuseObserved` / `CoverageObserved` 回调（`RRDispatch.cs:240-245`）、`ObserveRRReplayGeometry`（`HDRenderPipeline.RenderGraph.cs:28-54`）、`HDCamera.RRReplayJitterPhase`（`HDCamera.cs:1066-1067,1073`）、`RRGuideCapture.CaptureExposure`（`:553-568` 的 `ProductionReference` 异步 readback）均属诊断观察通道，清理时可集中到一个 `#if UNITY_EDITOR` 的 `RRDiagnosticsHooks.cs` partial 文件（**纯搬移、不改回调触发点与字段名**，避免破坏引用这些钩子的测试）。详见 `CL-PROBE-01`。

---

### 6.3 `DLSSPass` Facade 与后端拆分、RenderGraph 顺序（CL-PASS-01）

#### 6.3.1 程序集与文件分工现状（落实 `SR-PASS-01`）

- 原厂 NVUnityPlugin `DLSSPass.cs`/`NVIDIADebugView.cs`/`DLSSBiasColorMask.shader`/`m_NvidiaDLSSResources` 已删除（`DebugDisplay.cs` 也已清理，HDRP asmdef 移除了 `com.unity.modules.nvidia` 与 `ENABLE_NVIDIA_MODULE`）。**禁止把旧 NVUnityPlugin DLSS 路径重新引回**。
- 当前 DLSS 代码按 partial class 分在 `RenderPipeline/RenderPass/`：
  - 基础 `DLSSPass.cs` **已随原厂 NVUnityPlugin 一起删除，当前不存在**；`DLSSPass` 现有两个 partial 文件都是 `internal static partial class DLSSPass`；
  - `DLSSPass.RR.cs`：RR 入口（`RenderRRBeforePost` 在 `:11-22`，Editor 曝光参考观察回调 `:17`）；
  - `DLSSPass.StreamlineSR.cs`：Streamline SR 全部声明/录制/格式/常量逻辑（含 `DoDLSSPasses` 入口，单文件偏大但职责已独立为 SR 后端）。

目标结构（纯结构整理，不改任何 pass 名、顺序或条件）：
- **不新建 `DLSSPass.cs`**（保持与已删上游文件边界清晰）；两个现有 partial 分片即可构成完整 `DLSSPass`。
- `DLSSPass.RR.cs`：RR facade 桥接（`RenderRRBeforePost` 入口、调用 `RRGuideCapture` 的桥），保持很小。
- `DLSSPass.StreamlineSR.cs`：继续作为 SR ViewBackend 实现主体；若需要降文件长度，只允许按 `Declarations` / `Execution` / `ConstantsAndFormats` 拆 partial 文件（`DLSSPass.StreamlineSR.Declarations.cs`、`DLSSPass.StreamlineSR.Execution.cs`、格式映射函数迁往公共格式表只保留转发 wrapper，且保留原函数名 `TryMapStreamlineSRDxgi`/`TryMapStreamlineSRBackingDxgi`/`GetStreamlineSRInjectionState`/`ClassifyStreamlineSROutcome` 以便测试找到），**不新建并行的第二套 SR Pass 类**。

#### 6.3.2 `C-MOD-01` 改造点与当前代码精确映射表

上游 02 `C-MOD-01` 描述的是逻辑改造点，现行代码（经 UI/DRS/SR 简化后）实际符号与位置如下（本表用于定位，不把上游改造点改写成新设计）：

| 改造域 | 上游契约 | 当前实现文件与精确位置 | 关键不变量 |
|---|---|---|---|
| Pipeline Asset RR/SR 许可与缩放字段 | `C-STATE-01` + 02 简化增补 / `SR-DRS-01` + 03 增补 | `RenderPipeline/Settings/RenderPipelineSettings.cs:141-144`（默认值）与 `:413-421`：`allowDLSSRayReconstruction`(false)、`allowDLSSRRPresent`(true)、`dlssRRRenderScale`(0.5f)、`dlssRRPreset`(Default)；SR 由 `drs.enableDLSS` 表示 | `drs.enabled` 对 RR 模式为 **false**（RR 自己用 software DRS pin），对 SR/DynRes/TAAU 为 true |
| 运行时无重建改资产 API | `C-STATE-01` / `SR-DRS-01` | `RenderPipeline/HDRenderPipelineAsset.cs:107-123` `ApplyRuntimeDynamicResolutionSettings(in GlobalDynamicResolutionSettings, bool allowDLSSRayReconstruction, bool allowDLSSRRPresent, float dlssRRRenderScale, DlssRRPreset)` 直接写 `m_RenderPipelineSettings` 不调 `OnValidate()`；`:119-122` 在 Editor PlayMode 调 `SetPlayModeStreamlineSRQuality`；`:125-150` `effectiveDynamicResolutionSettings` 与 `s_PlayModeStreamlineSRQualities` | 永不因 Play Mode 画质/上采样档切换触发 `PrepareRebuild`；消费点 `HDRenderPipeline.cs:1408,2347` 与 `DLSSPass.StreamlineSR.cs:447` 必须读 `effectiveDynamicResolutionSettings` |
| Inspector Upscaler 入口 | `C-MOD-01` UI + 03 增补 | `Editor/RenderPipeline/HDRenderPipelineUI.cs`（约 496–650）：`UpscalerMode { Off, DynamicResolution, TAAU, DLSSSuperResolution, DLSSRayReconstruction }`，`GetUpscalerMode`/`SetUpscalerMode` | `SetUpscalerMode` 设置 `drs.enabled` 仅 DynRes/TAAU/SR 为 true，RR 为 false；`enableDLSS` 仅 SR 为 true；RR 同时把 `allowDLSSRRPresent = true`；离开 TAAU 重置 filter 为 CatmullRom |
| Debug Console 实时上采样切换 | `C-MOD-01` UI / `SR-DRS-01` | `Assets/Plugins/Glx.GraphicsDebugConsole/Runtime/Catalog/RpTunableCatalog.cs:37-67,243-348`（`UpscalerModeFieldId = "dynamicRes.upscalerMode"` 与 5 个模式名 `"Off","Dynamic Resolution","TAAU","DLSS Super Resolution","DLSS Ray Reconstruction"`；live 字段 `EditPhase = CommandPhase.Immediate, RebuildRequired = false`）；`HdrpPipelineBackend.cs:350-414` `TryApplyLiveField`、`:420-469` baseline 捕获与相机 DR 权限授予、`:472-510` `RestoreDrLive` | live 路径走 `ApplyRuntimeDynamicResolutionSettings` 与 `SetPipelineAllowsRayReconstruction`/`TryClearUserOverride`（PlayerPrefs `Glx.DLSSRR.FollowPipelineAsset`）；MSAA/LitShaderMode/buffer format（`RpTunableCatalog.cs:193-196`）仍是 `RebuildRequired=true` 的 Pipeline 阶段 draft → Apply → `OnValidate` 重建，不要混为一谈；`lockMode` 下 `TryClearUserOverride` 返回 false 而 console 忽略返回值是已知边界（记风险表，不在清理中擅改语义） |
| HDRP 相机帧循环 pin/preflight 锚点 | `C-STATE-01`、`C-ORD-01` | `RenderPipeline/HDRenderPipeline.cs`：`TryPinRRSize` `:1199-1219`，`IsRRCameraEligible` `:1221-1222`，`IsRRPlatformSupported` `:1224-1226`，`ApplyPipelineRRSettings` `:1228-1236`（`:2372` 每相机帧调用），`SetupRRCandidate` `:1238-1307`（`:2390-2391` 调用），DRS 循环 `:2344-2429`（`:2368` `PollGraphTransitionBeforeRrPin`），最终 preflight `:2687-2701`（`Resize(hdCamera)` → `FinalizeRRPreflight` → 复查 quality RTR/pathTracing/XR/`!Postprocess` → `ApplyRRPreflight` → `BeginPostProcessFrame`），`:2761-2767` Editor 非 AOV 相机 flush `cmd` 并 `RegisterRREditorResources` | `PollGraphTransitionBeforeRrPin` 返回 `UnknownOrFaulted` 时拒绝原因 `RetirementFaulted` 并 `continue`（跳过该相机整帧渲染）；`DrainingSafe` 走一帧 Classic（`RetirementPending`）；unpin 时 `ClearSelectedCamera` + `UpdateAndUseCamera(camera, drsSettings)`（`:2405-2410`）；`runUpscalerFilterOnFullResolution = rrPinned \|\| filter == TAAU`（`:2429`） |
| AA / jitter / MV / 矩阵 | `C-MODE-01`、`C-JIT-01` | `RenderPipeline/Camera/HDCamera.cs:1001-1076`、`:1331-1333`、`:1821-1822`、`:1973,1984`、`:2166-2176`；`RenderPipeline/HDRenderPipeline.cs:2876-2881`（非 Game 相机关 ObjectMotionVectors 和 TransparentsWriteMotionVector） | 见 §6.4；非 Game 相机的 `ObjectMotionVectors` 关闭不影响 `MainCamera` 门但 preflight 仍要求 `MotionVectors` FS |
| Post 链执行顺序与 BeforePost 锚点 | `C-ORD-01`、`SR-HDRP-01` | `RenderPipeline/HDRenderPipeline.PostProcess.cs:580-692`；`RenderPipeline/HDRenderPipeline.RenderGraph.cs:199-201,398-413` | 见 §6.3.3 的执行顺序与三注入点表 |

#### 6.3.3 `C-ORD-01` 帧内顺序与 RR/SR 三锚点精确保留

`RenderPostProcess`（`HDRenderPipeline.PostProcess.cs:580-692`）当前精确执行序列（清理时**一个锚点都不许换位置**）：
`StopNaNs`（`:581`）→ `DynamicExposure/FixedExposure`（`:583`）→ `ObserveRRExposureInput`（`:585`，仅 witness/proof 条件启用）→ **RR BeforePost `DLSSPass.RenderRRBeforePost`**（`:588-601`）→ **SR BeforePost `DoDLSSPasses`**（`:602`）→ pre-TAA custom post（`:604`）→ `TAA/SMAA`（`:607-622`）→ `RestoreNonjitteredMatrices`（`:616`）→ pre-PP custom（`:624`）→ `DoF`（`:626`）→ **SR AfterDepthOfField `DoDLSSPasses`**（`:628`）→ `accumulation`（`:630-633`）→ `MotionBlur`（`:637`）→ after-blur custom（`:639`）→ `Panini`（`:645`）→ lens flare occlusion → `Bloom`（`:654`）→ `ColorGrading`（`:655`）→ `LensFlareDataDriven`（`:657`）→ `UberPass`（`:659`）→ after-PP custom（`:662`）→ `FXAA`（`:664`）→ **AfterPost SR `DoDLSSPasses`（仅 `upsamplerSchedule == AfterPost`）**（`:677-678`）→ classic AfterPost CAS/EdgeAdaptive 上采样（仅 `UseClassicAfterPostUpsampling`，`:680-684`；谓词 `:766-768` `!m_StreamlineSROutputGuaranteed && (upsamplerSchedule == AfterPost || StreamlineSRActiveRoute)`）→ `FinalPass` 写 `dest`（`:686`）→ TAAU 切换 history reset 检查（`:688-692`）。

同时 `HDRenderPipeline.RenderGraph.cs` 的 Guide 捕获锚点（对应 `C-ORD-01` G3b 等锚点）必须原样保留（以下 `:行号` 均指 `HDRenderPipeline.RenderGraph.cs`）：
- `m_RRGuideCapture` 创建于 `:199-201`（仅非 AOV）→ deferred GBuffer guide unpack（`RRGuideUnpack.compute` 的 `RRDeferredInit`/`RRDeferredUnpack`）→ `Deferred`（`:202-204`）→ `RenderForwardOpaque` 后 `ResolveDeferred`（`:242`，用 stencil `STENCILUSAGE_REQUIRES_DEFERRED_LIGHTING` 合并）与 Forward/StackLit guide 绘制（`:248-255`，`ShaderTagId("RRForwardGuide")` / `"RRStackLitGuide"`，MRT RGBA16F albedo/specular/normal-roughness + R32_UInt coverage mask，`RRMergeForward`/`RRCopyForward` 按 mask 合并）→ `RenderSubsurfaceScattering`（`:267`）前后夹 `BeforeSss`（Snapshot 到瞬态 `"RR Before SSS"`）与 `AfterSss`（`RRGuideCapture.cs:850-861`，pass `SssGuide` 输出 `Luminance(after.rgb - before.rgb)` 到 R16_SFloat `m_Targets.sss`，stencil `STENCILUSAGE_SUBSURFACE_SCATTERING` 命中 mask=3 否则 2，置 `RtSss` 或 `Sss` producer 位；SSS 调用点 `HDRenderPipeline.SubsurfaceScattering.cs:294-307`）→ `ClearStencilBuffer`（`:289`）→ `BeforeTransparency`（`:290` 在 `RenderTransparency` `:300` 前 Snapshot color 到 `m_Targets.beforeTransparency`）→ custom passes `BeforePostProcess`（`:398`）后执行 **`DepthMotion`**（`:399`，读 `prepassOutput.resolvedDepthBuffer` 与 `prepassOutput.resolvedMotionVectorsBuffer`，**resolved、pre-DoF / pre-velocity-dilation** 句柄；紧随其后的 Editor `ReadCompositedColor` 在 `:401-402`）→ `RenderPostProcess`（`:413`）。

**RR BeforePost 内层命令顺序（`RRGuideCapture.cs:952-1054` `RRBeforePostPass`）**：
1. `allocate = beforePostAllocation != null && ((scheduled | RRProducer.Input) & allocationRequiredProducers) == allocationRequiredProducers`（`:954-955`）；当 `!fallbackWitness && !allocate` 或 target/layout 不匹配时返回 `default`（`:956-958`），交由外层 `BeforePostSpatialFallbackPass` 处理；
2. 建瞬态 `postSource`：`new TextureDesc(Vector2.one, false, true) { colorFormat = Layout.color, name = "RR HDRP Post Source" }`（`:961-964`，第三个参数 `textureArray: true` 必须保留，否则 HDRP `TEXTURE2D_X` post 绑定失败）；
3. render func 内严格顺序（`:1004-1025`）：
   - ① `CoreUtils.SetRenderTarget(cmd, input)` + input 尺寸 viewport + `Pass.Snapshot`（`_RRSource = d.source`）把低分辨率 source 快照进 RR `InputColor`；
   - ② `Blitter.BlitTexture2D(input -> fallback)` 在 output viewport 做双线性空间 fallback 到全分辨率 `FallbackColor`；
   - ③ 若 `allocate` 则 clear `output`；
   - ④ `nativeSubmitted = d.allocate != null && (replayFreshInputVerified?.Invoke() ?? true) && d.allocate(ctx.renderContext, cmd)`（`:1020-1021`）；
   - ⑤ 若 `!nativeSubmitted` 执行 `cmd.CopyTexture(d.fallback, d.output)`（managed fallback 拷贝）；
   - ⑥ 渲染进 `postSource`（`depthSlice: 0`）并 `Blitter.BlitTexture2D(d.output -> d.postSource)`。
4. `RenderPostProcess` 外层（`HDRenderPipeline.PostProcess.cs:591-601`）：拿到有效 `rrOutput` 时 `source = rrOutput` 并 `SetCurrentResolutionGroup(AfterDynamicResUpscale)`；否则跑 `BeforePostSpatialFallbackPass`（`HDRenderPipeline.PostProcess.cs:703-735`）：对任何 `RRRequestedCandidate` 做 `"RR BeforePost Spatial Fallback"` 空间点采样/放大 blit 到全输出尺寸并切 resolution group 到 `AfterDynamicResUpscale`（非 postprocess 分支 `:672` 也调它，但在 `!RRRequestedCandidate` 时是 no-op）。注意：RR 之后 DoF/MotionBlur/Bloom/Uber 都在**全分辨率** `postSource` 上跑，而传给它们的 `depthBuffer`/`motionVectors` 仍是**低分辨率 prepass 句柄**（配合切到 `AfterDynamicResUpscale` 后的 screen params 采样）——保留原状，不在清理中改分辨率绑定。

#### 6.3.4 RR 即时 `ExecuteCommandBuffer` 绕批与三层 fallback 真相（严禁误改）

1. **即时执行中断了 RenderGraph 批次**：`DlssRREditorRegistrationBackend`（位于 `Runtime/DlssRRExecutionBackend.cs:8`，**类名不含 probe 但它是生产执行后端**）的 `TrySubmitExecution`（`:370`）先把 graph producer pass 的 `cmd` 命令通过 `context.ExecuteCommandBuffer(cmd)` 立即提交并 `cmd.Clear()`，再同步 CPU 立即 `context.ExecuteCommandBuffer(batch)` 执行 native evaluate 批次并同步返回 handoff 布尔值。之后 pass 回调剩余部分（`output -> postSource` blit 和 readback）继续录进已清空的 `ctx.cmd`，由 RenderGraph 在该 pass 回调返回后再执行——因此 GPU 上顺序仍是 **guide/input snapshot → native batch → postSource blit**。清理时**严禁**把 `context.ExecuteCommandBuffer(cmd)` 或 `ExecuteCommandBuffer(batch)` 删掉改成“全靠 RenderGraph 自然批处理”（会改变 RR 与后续 postSource 拷贝之间的先后保证），也不改 `clearEditorFrameTags` 在 evaluate 后立即执行（当前 `GlxDLSSRR.cpp:1647,3163` 等调用点；注释：RR 是该帧唯一 feature，无后续 tag 消费者）。
2. **三层 fallback 及“native SpatialFallback 不会无限持续”**：
   - **L1 Native C++ 内部 fallback**：分配/evaluate 失败或预算关闭时，native `recordEditorFallback` 做 `list.CopyResource(output, fallback)`（`GlxDLSSRR.cpp:3012` 起，带正确 `COPY_SOURCE`/`COPY_DEST` state request）并返回 `GLX_RR_OUTCOME_SPATIAL_FALLBACK`。但托管回执校验 `TryFinishExecution`（`DlssRRExecutionBackend.cs:436`）在 `:464` 执行 `executionStopped |= outcome != Success || allocationHandoff == Unknown`；同时 Editor 宿主 `DlssRREditorHost.Session.cs:332`（`succeeded = outcome == Success && sdkResult == 0 && handoffAccepted && handoffEntries == 1`，非成功则把相机报 `Off/Faulted` 并抛错进入清理/drain）和 Player 宿主 `DlssRRPlayerHost.cs:478-493` 都会把任何非 `Success` outcome 当作**宿主停止条件**（Player 宿主对 `SpatialFallback && sdkResult==0` 有 `nonFatalFallback` 例外）。因此 RR 的 native spatial fallback 是一次过渡保护帧，随后宿主会停止执行，**不是长期运行的降级 RR 模式**。
   - **L2 `RRBeforePostPass` 内托管 fallback**：`nativeSubmitted == false` 时 `cmd.CopyTexture(d.fallback, d.output)`，仍返回 `postSource` 让后续 post 链继续跑；当帧 `m_RRActive` 仍是 preflight 设定的值（若 `m_RRActive == true` 当帧降噪器已旁路，靠 `fallback` 或 GPU 拷贝兜底），后续帧由 camera snapshot / host stop 反应。
   - **L3 HDRP `BeforePostSpatialFallbackPass`**：`RenderRRBeforePost` 返回 default 时把低分辨率 `source` 空间放大到全分辨率并切 `AfterDynamicResUpscale`，post 链在全分辨率跑。

#### 6.3.5 Streamline SR 三注入点、staging 与结果分类（`SR-HDRP-01`/`SR-PASS-01`/`SR-BYPASS-01`）

`DoDLSSPasses`（`HDRenderPipeline.PostProcess.cs:770-808`）只处理 Streamline SR（原 stock 非 SR 的 DLSS upscaler 分支已移除）：仅当 `hdCamera.StreamlineSRActiveRoute && resGroup == BeforeDynamicResUpscale` 且 `ShouldDeclareStreamlineSRPass` 匹配资产 `DLSSInjectionPoint` 时走对应注入点（`BeforePost` `:602`、`AfterDepthOfField` `:628`、`AfterPost` `:677-678`）。

- **`AfterPost` 特殊限制**（`PostProcess.cs:781-790`）：要求 Neutral 或 ACES tonemapper、ColorGrading & Tonemapping FS 开、无 HDR 输出、无 alpha 输出、filter != EdgeAdaptiveScalingUpres、无 ColorLog debug view、after-post custom pass 数为 0；此时 `colorHdr = false`、`preExposure = 1.0`（因为 UberPass 已施加曝光）。非 AfterPost 时：`streamPreExposure = Mathf.Clamp(hdCamera.GpuExposureValue(), 0.35f, 2.0f)`（经 `RequestGpuExposureValue(GetExposureTexture(hdCamera))` 于 `:794-795`），`colorHdr` 取自 post buffer 是否 `B10G11R11` 或 `RGBA16F`（`:796-798`）。
- **声明阶段 `TryDeclareStreamlineSRPass`**（`DLSSPass.StreamlineSR.cs:429-512`）：
  - 前置要求：`renderGraph.CanStopExecution`、非 XR、非 MSAA、`CopyTextureSupport.DifferentTypes`、`DlssSRRuntimeService` 可用；
  - RR 退役栅栏门（`:439-446`）：`RrHostRetirementFence.State == UnknownOrFaulted` → 添加 non-cullable `Suppress Streamline SR with unresolved RR retirement` 的 `ctx.StopExecution()` pass 并返回 false；非 `Ready`（如 `DrainingSafe`）→ 直接返回 false（外层走 Classic）；
  - options revision（`:456-465`）：`TryCreateStreamlineSRSettings(quality, SdkAuto, colorHdr, false /*alphaUpscaling*/, outW, outH, revision)`；`AdvanceStreamlineSROptionsRevision`（`:456,781-797`）只在输出尺寸、quality、`colorHdr` 或 injection point 改变时递增 `revision`；若 `revision != streamlineSRPlannedRevision || inputSize != streamlineSRPlannedInput` 拒绝本帧 SR（防分辨率规划与 pass 声明中途不一致）；`reset = resetPostProcessingHistory || streamlineSRSubmittedOptionsRevision != revision || (afterPost && didResetPostProcessingHistoryInLastFrame)`（`:460-461`）；
  - view 去重与句柄（`:466-477`）：`TryReserveGraphView` 走 `DlssSRRuntimeService` → `DualFeatureCoordinator`（重复 view 添加 non-cullable suppression pass 并返回 false，`SuppressStreamlineSRGraph` `:468`）；`TryGetGraphWritableViewport`（`:471`）；native output 必须是 host 持有的 2D `RGBA16F` 精确输出尺寸（`:475-477`）；
  - **输入 staging**（`:478-481`，`TryStageStreamlineSRInputsForGraph`）：把 color/depth/MV 用 compute `"KStageStreamlineSRInputs"`（`GPUCopy.compute` `:15,29-50`）拷进 host 持有的 2D `RGBA16F` / `R32_SFloat` / `R16G16_SFloat`（色彩从 `Texture2DArray` 取 slice 0 `int4(id.xy, 0, 0)`，AfterPost 时 `saturate(color.rgb)`（`_SrStageNormalizeSdr != 0`），深度为原始 reversed-Z device depth 不线性化，MV 哨兵 `motion.x > 1.0 ? float2(0,0) : motion`）；pass `"Stage Streamline SR inputs"` 在 SR pass 前运行，`!CanStage` 或 source 非法时 `ctx.StopExecution()`；
  - **曝光参数**：declaration 传 `preExposure` 与 `exposureScale = 1f`，`hasExposure = false, hasBiasHint = false`（`:484-486`）——SDK 自动曝光 `useAutoExposure = eTrue`（`GlxDLSSSR.cpp:84`），不打 Exposure tag；
  - 输出：瞬态 `postOutput` `"Streamline SR post input"` 全输出尺寸 `RGBA16F`（`textureArray: true`，`:487-491`）；SR pass `"Streamline SR"` 写 `nativeOutput` 与 `postOutput`。
- **执行与分类 `ExecuteStreamlineSRPass`**（`:521-551`）：
  1. `!CanStageGraphView` → `ctx.StopExecution()`；
  2. `TryResolveStreamlineSRPassResources` 失败 → 经典 `HDUtils.BlitCameraTexture(classicSource -> postOutput)`；
  3. **先用 `classicSource` blit 预填 native `output`**（`:536`），保证 native evaluate 失败时 native output 里留的是经典像素；
  4. `TryRecordStreamlineSRPassCore`（`:640-688`）：校验描述符/尺寸/指针互不相同（`:690-711`），`TryBindStreamlineSRPassFrame` 绑租约（`:713-755`），调 `graphService.SubmitGraphFrame(in frame, commandBuffer, out handed)` 把 `IssuePluginEventAndData` 录进 graph pass 的 `commandBuffer`（`:669`）；
  5. 即时结果分类（`:676-684`）：`handed && Handoff==Handed && Outcome==Pending && Disposition==None && Observation==NoCall && Failure==Ok && BatchId != 0` → `ConsumeSrOutput`（已投递待异步 fence，先消费输出）；否则调 `ClassifyStreamlineSROutcome`（`:134-149`）：
     - `!Requested || Disposition == SuppressConsumption || Handoff == Unknown` → `SuppressConsumption` → `ctx.StopExecution()`（`:541-542`）；下一帧因 `RenderGraph.WasExecutionStopped`（`HDRenderPipeline.RenderGraph.cs:509-512`；Core `RenderGraph.WasExecutionStopped` 属性定义在 `com.unity.render-pipelines.core@14.0.12/Runtime/RenderGraph/RenderGraph.cs:346`）把 `resetPostProcessingHistory` 置 true；
     - `Handoff == NotHanded && Outcome == Rejected && Disposition == None && Observation == NoCall && Failure != Ok` → `RejectClassic`（同时 retire 已绑租约 `:685-686`）→ 经典 blit 到 `postOutput`（`:540`）；
     - `outcome.Active && BatchId != 0` → `ConsumeSrOutput`；`Handed && BatchId != 0 && Outcome == SpatialFallback && Disposition == SpatialOutput && Observation == CorrelatedFailure && Failure != Ok` → `ConsumeSpatialFallback`；两者共用 `else` 分支（`:543-550`）用 `ctx.cmd.CopyTexture` 把 native output 拷到 `postOutput` 并在 `ConsumeSrOutput || handed` 时更新 `streamlineSRSubmittedOptionsRevision`；
     - 其余 → `SuppressConsumption`。
  - **诚实标注（清理不得假装改掉）**：当前 Native SR 的 evaluate（`GlxDLSSSR.cpp:1121-1175`）**从不发出 `SpatialFallback`**——任何 `slEvaluateFeature` 或前置步骤失败都直接设 `outcome = Faulted, disposition = SuppressConsumption, observation = OuterResultOnly`（`:1167-1173`）。C# 的 `SpatialFallback` 分支是契约完备的预留路径，但实跑中触发的是 `SuppressConsumption` → `StopExecution` → Classic/恢复链。清理**不得**擅自给 Native SR 加 native fallback 实现来让该分支变活（属于行为新增，须另开上游任务）。
- **Native SR tag 细节（保留）**：语义 slot 数组里 `OutputColor`（index 1）要求 UAV flag（`GlxDLSSSR.cpp:966-992` 的 `validateNativeResources` 同时校验 2D、MSAA 1、分配 extent 足够、device 一致），`EntryState = 0x8`（UAV）给 OutputColor、`0x40`（NPSR）给其它槽；`Lifecycle = UntilPresent` 用于 InputColor/OutputColor，其余 `UntilEvaluate`（`mapLifecycle` `GlxDLSSSR.cpp:1027-1034`）；`sl::Resource.nativeFormat = desc.Format`（`GetDesc()`，`:1110`）+ 显式 `sl::Extent{r.y, r.x, r.width, r.height}`（`:1113`）；evaluate 前后分别 `RequestResourceState` 与 `NotifyResourceState`（`:1104,1157`）。

---

### 6.4 Jitter、Motion Vector、曝光、矩阵与 DRS 契约

本节各公式均已在上游 `C-JIT-01`（其 SR 旧 `mvScaleX=-width` 条目被 03 增补覆盖，见 `CL-PRIO-01`）和现行代码中核实。清理**只做位置收敛，不改任何数值与符号**。

#### 6.4.1 Jitter 与抗锯齿（RR 和 SR 共用生成源）

- **唯一 jitter 生成者**：HDRP `HDCamera`（`HDCamera.cs:1331-1333` Halton base 2/3、相位 `(phase & 1023) + 1`；RR candidate 时 `maxSampleCount = 32`，其它默认 8）。
- **像素缩放**：RR candidate 与 SR 都跳过 `taaJitterScale` 乘子（`:2166-2174`，全像素 jitter）；`taaJitter = (jitterX, jitterY, jitterX / actualWidth, jitterY / actualHeight)`（`:2176`）。Editor 见证专用重放字段 `HDCamera.RRReplayJitterPhase`（`:1066-1067,1073`）仅 `#if UNITY_EDITOR`。
- **AA 互斥**：RR candidate 在 `UpdateAntialiasing` 直接强制 `antialiasing = None`（`:1821-1822`）；`IsTAAUEnabled()` 对 RR candidate 恒 false（`:1029`）。SR 路由在 `TryCalculateFrameParameters`（`HDRenderPipeline.cs:2886-2892`）禁用 `FrameSettingsField.Antialiasing`（故 HDRP TAA/SMAA 关、`IsTAAUEnabled()` false）。`m_AntialiasingFS`（`PostProcess.cs:413` `FS.Antialiasing || IsTAAUEnabled()`）可能因 FS 仍为 true，但内层 `hdCamera.antialiasing == TAA`（`:609`）为 false——保留此逻辑不要简化成把 `m_AntialiasingFS` 强写 false（其它分支如 SMAA/custom 可能读它）。
- **传给 SDK 的 jitter 符号（最易抄错）**：
  - **RR**：传给 native 的 `jitterOffset` 是 `(-jitter.x, -jitter.y)`（`HDRenderPipeline.RRDispatch.cs:223,227`，注释明确“与 HDRP 投影 jitter 符号相反”）；
  - **SR**：`BuildStreamlineSRConstants`（`DLSSPass.StreamlineSR.cs:85`）内部做一次 `(-taaJitter.X, -taaJitter.Y)` 取反——调用点 `TryCreateStreamlineSRConstants`（`:817`）传的是**正号** `taaJitter`，取反只在 `:85` 发生**一次**。重构 SR 常量构造时严禁在调用点和函数内双重取反（会导致双重取反回到正号，画面抖动/模糊）。

#### 6.4.2 Motion Vector 编码、unjittered 矩阵与 `mvecScale`

- **HDRP 存储 MV 的真实编码**（`ShaderLibrary/BuiltinUtilities.hlsl:13-28`、`RenderPass/ShaderPassMotionVectors.hlsl:100-118`、`BuiltinData.hlsl:51-55`）：`currNDC - prevNDC`（在 ±2 附近 clamp），`UNITY_UV_STARTS_AT_TOP` 下翻转 Y，再乘 `0.5`，`EncodeMotionVector` 原样写入 RG16F（`R16G16_SFloat`）。所以存储值是 **0.5 缩放、已翻成 UV 方向的 NDC 位移（当前 − 上一帧）**。力不运动哨兵为 `x = 2.0`（`ShaderPassMotionVectors.hlsl:115-118`）。
- **解码哨兵位置（三处一致保留）**：`RRInputCapture.DecodeMotion`（`RR/RRInputCapture.cs:18`，`stored.x > 1f ? Vector2.zero : stored`）、`RRGuideCapture.shader` `DepthMotion` pass（`mv.x > 1.0 ? float2(0,0) : mv`）、SR `GPUCopy.compute`（`motion.x > 1.0 ? float2(0,0) : motion`）。
- **MV 使用的矩阵**：`MotionVectorVertexShaderCommon.hlsl:121` 用 unjittered VP（`UNITY_MATRIX_UNJITTERED_VP` = `_NonJitteredViewProjMatrix`，`ShaderVariablesMatrixDefsHDCamera.hlsl:28-29`）与 `UNITY_MATRIX_PREV_VP` = `_PrevViewProjMatrix`（`HDCamera.cs:1973` 令 `prevViewProjMatrix = nonJitteredViewProjMatrix`，`:1984` 设 `nonJitteredViewProjMatrix`）。对象 MV 走 stock `unity_MatrixPreviousM` / `unity_PrevObjectToWorldArray`（`ShaderVariables.hlsl:95`、`Core/ShaderLibrary/UnityInstancing.hlsl:399,445-450`、`ShaderVariablesFunctions.hlsl:155`、`MotionVectorVertexShaderCommon.hlsl:234,252`），不改动。
- **两侧 SDK 参数统一为**：
  - `mvecScale = (1, 1)`（RR 在 native `constants()` 强校验 `mvecScaleX/Y == 1` 并写 `{1,1}`，`GlxDLSSRR.cpp:1340-1362`；SR C# `BuildStreamlineSRConstants` 同样 `mvecScale=(1,1)`，与 `C-JIT-01` 一致）；
  - `motionVectorsJittered = false`（C# `RRInputCapture.cs:15`、native 校验 `!motionVectorsJittered`；SR `orthographicProjection=false`、`motionVectors3D=false`、`motionVectorsDilated = eFalse` 在 SR native `fillConstants` 显式设 `:1024`）；
  - `cameraMotionIncluded = true`、`depthInverted = true`（RR `RRInputCapture.DepthInverted = true` 与 `DepthJittered = true`（`:14-15`），native `constants()` 要求 `depthInverted == 1`；SR `depthInverted` 由 C# 传）；
  - SR 额外常量（保留原值）：`motionVectorsInvalidValue = 65000f`（`DLSSPass.StreamlineSR.cs:86`）、`cameraPinholeOffset = (0,0)`。注意 native SR `fillConstants`（`GlxDLSSSR.cpp:994-1025`）包含 `cameraPinholeOffset`，RR native `constants()` 未显式给 `motionVectorsDilated` 赋值（依赖 `sl::Constants{}` 默认构造值）——**保持现状不改**，记入未证明边界（`sl.dlss_d` 默认值行为）。
  - RR native `constants()` 还强制要求 `cameraViewToClipPrev` 16 个元素全为 0（`GlxDLSSRR.cpp:1340-1362`），C# `RRDispatch` 传 `new float[16]`（`DLSSRRContracts.cs:213-218` 构造签名 `(viewToClip, viewToClip.inverse, clipToPrevClip.inverse [PrevClipToClip], clipToPrevClip [ClipToPrevClip], zeros, ...)`）——不要给 `CameraViewToClipPrev` 填非零矩阵“补全”它，否则 native 直接拒绝。

#### 6.4.3 矩阵坐标系与行主序转置（RR 与 SR 各自公式保留）

- RR（`HDRenderPipeline.RRDispatch.cs:193-231`）：
  - `s_RRViewAxis = Scale(1, 1, -1)`（左手相机空间转到 SDK 右手 +Z forward）；
  - `projection = view.nonJitteredViewProjMatrix * view.invViewMatrix`（先算相机相对投影），`viewToClip = projection * s_RRViewAxis`；
  - `clipToPrevClip = view.prevViewProjMatrix * view.nonJitteredViewProjMatrix.inverse`；
  - `RRRowMajorMatrix`（`:195-203`）把 Unity `matrix[column, row]` 转置成 row-vector 行，native `matrix()`（`GlxDLSSRR.cpp:1206-1214`）用 `dst.setRow(i, ...)` 原样写行；
  - `cameraToWorld = camera.cameraToWorldMatrix * s_RRViewAxis`：提取 pos（col 3）、up（col 1）、right（col 0）、forward（col 2）（`:222,227-228`），near/far，`FOV = 2*atan(1/abs(projection.m11))`，`aspect = abs(m11/m00)`；`reset` 由 `StageRREditorBeforePost` 计算（见下）。
- SR（`DLSSPass.StreamlineSR.cs:77-94,799-823`）：
  - 同样的非 jitter 投影与 Z 取反轴 `s_StreamlineSRViewAxis`；局部变量 `clipToPrevClip`（`:808` `prevVP * nonJitteredVP^-1`）作为第 3 参 `clipToPrevClip` 传 `clipToPrevClip`，`.inverse` 作第 4 参 `prevClipToClip`（`:817`），与 `NativeSR.MarshalConstants` 字段赋值（`NativeSR.cs:542-543`）一一对应（变量命名看着像写反，但与字段映射成对一致，**不要按变量名直觉去“修正”参数顺序**，先跑 `NativeSR` 常量测试验证）；
  - `ToNumericsMatrix`（`:90-94`）转置为 `M11 = matrix[0,0], M12 = matrix[1,0]` 等，`WriteMatrix` 按 `M11..M14` 写（`NativeSR.cs:554-560`），native `setRow`（`GlxDLSSSR.cpp:997-1004`）恢复行——与 RR 完全一致的行主序约定。
- RR `reset` 来源：`StageRREditorBeforePost` 中 `reset = !sdkExecution || editor.RequiresExecutionReset || input.exposureReset`（`RRGuideCapture.cs:180`）——allocation-only（非 live 执行）帧**恒置 `reset = true`**，不要改成仅首帧 reset。

#### 6.4.4 曝光契约（区分生产 User 路径与诊断 Witness）

- **曝光纹理本身**：`k_ExposureFormat = R32G32_SFloat`（`r` = 曝光乘子，`g` = EV100），1×1，`enableRandomWrite = true`，双缓冲 history（`HDCamera.cs:852-885` `SetupExposureTextures`；`PostProcess.cs:21,934-958`）。`currentExposureTextures.current` 指上一帧曝光，reset history 且非固定自动曝光时 `GetExposureTexture` 返回中性 `m_EmptyExposureTexture`（`PostProcess.cs:941-942`）。
- **RR 固定曝光分支**：`TryResolveRRExposure`（`RRDispatch.cs:164-191`）在 `!exposureControlFS` 时直接给中性 `preExposure = 1, exposureScale = 1`；否则尝试 `TryGetRRFixedExposure`（`PostProcess.cs:1038-1060`：`Game` 相机、`exposureControlFS`、`useCurrentCamera`、模式为 Fixed 或 UsePhysicalCamera → `preExposure = ConvertEV100ToExposure(EV100 - compensation)`，`DoFixedExposure` 用 `exposureCS` 写 `currentExposureTextures.current` 于 `:1062-1073`）。普通自动曝光在此函数返回 false。
- **RR 自动曝光（生产 User 路径——不是纯测试 witness！）**：
  - 判定 `HDCamera.RRExposureFenceWitness.AppliesTo`（`HDCamera.cs:548-551`）在 `(live && editor.OwnsExecutionViewport(viewport)) || (editor.BoundExecutionStage == ExecutionStage.User && editor.OwnsExecutionViewport(viewport))` 时为 true。**生产 User stage（正常 Editor Game View 与用户 Player 路径）无需任何 CLI flag 即命中第二项**，这就是 §5.1 必须保留其 4 个 native fence 函数并把它们移入插件 Runtime Interop 的原因。
  - 链路：`PostProcess.cs:1218-1226`（`editorExposureControl` true → `rrExposureNativeFence = true`、`observe = true`、`rrExposureWrite = TrackRRExposureWrite(nextExposure)`）→ 直方图/平均亮度曝光 compute 之后 `PostProcess.cs:1431,1448` 调 `rrExposureWrite.RecordReadback(ctx.cmd, rrExposureNativeFence)` 录曝光拷贝/readback 并调 `glx_rr_editor_host_stage_exposure_fence`（`HDCamera.cs:636-638`）→ `FinalizeRRPreflight`（`RRDispatch.cs:74-89`）`writer.FreezeFor(hdCamera, bound, waitForReadback: userExecution)`（内部 `AsyncGPUReadback.Request(...).WaitForCompletion()` 见 `HDCamera.cs:598`，返回 `completed >= target && completed != ulong.MaxValue` 判据见 `:585-591`）产出 `RRExposureInputProof` → 用 `DlssRRExposure.TryResolve` 解析 `preExposure`（`exposureScale = 1`，preflight 校验有限且 `preExposure > 0` 于 `RRDispatch.cs:296-298`；native `snapshot` `GlxDLSSRR.cpp:1300` 强校验 `exposureScale == 1` 并在 `options()` `:1135-1136` 写入 `o.preExposure`/`o.exposureScale`）→ `inputs.exposureReset` 时调 `service.StageFrameReset(cameraId)`（`RRDispatch.cs:99-100` → `EditorRegistration.StageExecutionReset`，`DLSSRRRuntimeService.cs:234-249`，更新 reset revision）→ `BeginPostProcessFrame` 建 `m_RRExposureInputWitness`（`PostProcess.cs:444-451`）→ `ObserveRRExposureInput` pass（`PostProcess.cs:345-362`）核对曝光稳定（`!resetPostProcessingHistory`）、RTHandle 身份与冻结内容版本后设 `beforePostBound` → `StageRREditorBeforePost` 回调（`RRGuideCapture.cs:191-202`）校验 `exposureProof.AuthorizesSubmission(...)` 与 `witness.beforePostBound` 后才提交 native。
- **纯诊断曝光项（可与生产隔离）**：`-glxRRExposureFenceDryRun`、`-glxRRLiveEvaluation` 或 `-glxRRBeforeEvaluateProof` 配合 `-glxRRLiveExposureFence`（`HDCamera.cs:543-546`）只影响非 User stage 准入与纯 readback 参考观察；`RRGuideCapture.CaptureExposure`（`:553-568`）只往 `ProductionReference` 回调喂异步 readback 参考值，**从不直接喂给 native SDK options**（RR 不为曝光打 Exposure texture tag，只传 `preExposure`/`exposureScale`）。
- **SR 曝光**：`SrExposurePolicy.SdkAuto`（native `useAutoExposure = eTrue`），C# 传 `preExposure`（见 §6.3.5）和 `exposureScale = 1f`、`hasExposure = false`；native SR evaluate 即使 `useAutoExposure = eTrue` 仍会写 `options.preExposure = f.frame.preExposure` 和 `exposureScale`（`GlxDLSSSR.cpp:1126-1127`），保留原样。
- **`indicatorInvertAxisY = eTrue` 红线**：RR native `options()` 与 SR `mapOptimalOptions`（`GlxDLSSSR.cpp:81-82`）都设置了 `indicatorInvertAxisY = eTrue`（用于补偿 HDRP 呈现下 SDK 指示水印 Y 向反转）。**严禁在“可读性清理”时把它当多余配置删掉**（删了开发版水印会上下颠倒）。

#### 6.4.5 DRS 锁定与缩放计算（RR 自定义软件 DRS vs SR `SR-DRS-01`）

- **RR `TryPinRRSize`**（`HDRenderPipeline.cs:1199-1219`）：给定输入目标 `(tx, ty)` 与输出 `(ox, oy)`：`lower = Max((tx - 2)/ox, (ty - 2)/oy)`，`upper = Min(tx/ox, ty/oy)`，`percentage = target == output ? 100 : Max(10, (lower + upper) * 50)`；并验证 Core DRS 的取整公式 `(CeilToInt(size * scale) + 1) & ~1` 精确等于目标尺寸，不满足则失败；设置 software DRS `enabled = true, dynResType = Software, forceResolution = true, forcedPercentage = percentage`（`ActiveDynamicScalerSlot` 为 `User`）。`dlssRRRenderScale > 0` 时通过 `QualityForScale(scale)` 或自定义 `SetRequestedInputSize`（SDK min/max 与偶数尺寸校验在 `DLSSRRRuntimeService.cs:487-497`）。
- **SR `PrepareStreamlineSRResolution`**（`HDRenderPipeline.cs:1394-1457`，`SR-DRS-01`）：拒绝正交、`hasCustomRender`、MSAA、AOV；检查 `RrHostRetirementFence.State`（`DrainingSafe` → `RetirementPending`，非 `Ready` → `RetirementFaulted`）；`AfterPost` 时 `colorHdr = false`，否则仅 post 格式 `R11G11B10`/`RGBA16F` 时 true；构造 `SrSettings(SdkAuto, alphaUpscaling=false)`；`!drs.forceResolution` 且 optimal 可用时按 SDK optimal scale，否则按 min/max/forced percentage 校验；`resolved.forceResolution = true` 后 `handler.Update(resolved)`、验证 `ApplyScalesOnSize`、置 `runUpscalerFilterOnFullResolution = true`、`streamlineSRRouteActive = true`。拒绝原因经 `GetStreamlineSRRejection`（`:1337-1365`）、`RefineStreamlineSRRejection`（`:1367-1372` MV 格式检查）、`QueryStreamlineSRService`（`:1374-1392` 要求 `HasGraphBackend` 否则报 `ExecutionPathUnavailable`）写入相机以便 `HDAdditionalCameraData.streamlineSRRejectionName`（`:410-411`）与 Debug Console `DescribeRuntimeStatus` 读取。
- **SR 画质切换与 viewport 退休重建**：`DlssSRPlayerHost` 的 `SameSettings`（`DlssSRPlayerHost.cs:263-266` 比较 Quality、Preset、ExposurePolicy、UseOptimalSettings、ColorHdr、AlphaUpscaling、Width、Height、Revision）发现不同 → `TryGetWritableViewport`（`:186-198`）把现有 viewport 标 `Retiring = true` 且当帧返回 false（该帧 `DoDLSSPasses` 返回 classic `source`），旧 entry 由 `Pump()`（`:359-391`）异步退役后再新建。Editor SR host 在改 DLSS quality 时**不停止宿主**（`DlssSREditorHost.Tick` 只在 Play 结束、`!ActivePipelineAllowsSR()`、service registry 实例变更、FrameDebugger、脚本编译时停止于 `:63,244-247`），画质变化走 `SetPlayModeStreamlineSRQuality` 热更新。

#### 6.4.6 Candidate 提前 pin 引发的 Mixed GI 交替闪烁张力（登记 `D-CL-10`，本清理不改）

由于 §6.1.1 的三态分离是基线真实行为：只要 `SetupRRCandidate` 通过就把 DRS pin 住、关 AA、开全像素 jitter、切 BeforePost；一旦随后 `FinalizeRRPreflight` 因曝光栅栏未就绪、producer/coverage 不足、native handoff Pending/未准入或 lease 布局不匹配而令 `m_RRActive = false`，当帧就走**经典降噪器 + 低分辨率渲染 + 空间 fallback 放大**，而相邻帧若 `m_RRActive = true` 则走 **RR 降噪旁路 + 全分辨率 guide 输出**。相邻两帧的采样流（RR PCG3D vs stock 蓝噪声，见 §6.2.2）、AA/jitter 与降噪旁路状态不同，就可能表现为 Mixed GI 交替闪烁。清理任务**不擅自改这个 pin 时机或失败语义**（改它属于上游 `C-STATE-01`/`C-FAIL-01` 行为变更），只在 `DlssCameraFramePlan` 中把 `RrCandidate` 与 `RrActive` 显式分开便于后续诊断，是否根治列入 `D-CL-10`。

---

### 6.5 纹理格式三维事实与状态表（CL-FMT-01）

#### 6.5.1 为什么必须拆成三维（typeless 修复的根因）

Unity D3D12 的 float `RenderTexture` 底层分配的是 **TYPELESS storage**（如 `R16G16B16A16_TYPELESS` = 9），而逻辑视图/采样格式是 typed（`R16G16B16A16_FLOAT` = 10）。SR 宿主必须把逻辑 typed 格式与底层 backing 格式分开上报，否则把 `GetDesc().Format`（backing）与托管上报的 typed 逻辑格式做相等比较会导致每帧拒绝；native 端 tag 用 `resource.nativeFormat = texture->GetDesc().Format`（RR `GlxDLSSRR.cpp:1789`；SR `GlxDLSSSR.cpp:1110`）并做同族校验。清理必须把这件事从两处散落的 switch 收敛成**一张同源表**，并区分以下 3 个概念 + 状态位：

```csharp
readonly struct StreamlineTextureFormatFacts
{
    public readonly uint LogicalTypedDxgi;    // 逻辑 typed view / 声明格式（如 RGBA16F=10, R32=41, RG16F=34, R16=54）
    public readonly uint StorageBackingDxgi;  // Unity D3D12 GetDesc().Format 期望 backing（如 9, 39, 33, 53）
    public readonly uint NativeTagDxgi;       // 传给 sl::Resource.nativeFormat 的格式（基线 = GetDesc().Format = backing；此处记录基线约定值供离线校验，不改 native 运行时 GetDesc 取值）
}
```

#### 6.5.2 已核实的 DXGI 数值与状态映射表（唯一允许使用的数值表）

DXGI 数值经 `dxgiformat.h` 与 C++ switch 编译实证；D3D12 状态位经 Windows SDK `10.0.26100.0/um/d3d12.h` 实证：
- `D3D12_RESOURCE_STATE_COMMON = 0`
- `D3D12_RESOURCE_STATE_UNORDERED_ACCESS = 0x8`（UAV）
- `D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE = 0x40`（NPSR）
- `D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE = 0x80`（PSR），`NPSR | PSR = 0xC0`
- `D3D12_RESOURCE_STATE_COPY_DEST = 0x400`
- `D3D12_RESOURCE_STATE_COPY_SOURCE = 0x800`

| 格式族（Unity `GraphicsFormat`） | `LogicalTypedDxgi` | `StorageBackingDxgi` | `sameUnityStorageFamily(actual, declared)` 映射（`GlxDLSSRR.cpp:1421-1431`） | 用途与状态位（RR `RREditorAllocationState` `RRGuideCapture.cs:162-163` / SR `GetStreamlineSRInjectionState` `DLSSPass.StreamlineSR.cs:131-132`） |
|---|---|---|---|---|
| `B10G11R11_UFloatPack32` | `26`（`R11G11B10_FLOAT`） | `26`（默认直通，非 typeless 族） | default `false`（若 actual == declared 在调用方前置 `==` 通过，保持原调用方写法） | RR `color` 若为此格式可作 Input/Output/Fallback/BeforeTransparency；SR `colorHdr` 允许 `B10G11R11` |
| `R16G16B16A16_SFloat` | `10`（`R16G16B16A16_FLOAT`） | `9`（`R16G16B16A16_TYPELESS`） | `declared == 10` 要求 `actual == 9` | Albedo / SpecAlbedo / NormalRoughness guide；SR `postOutput` 与 host staging color 为 `RGBA16F`。**严禁**用 `actual == 10` 去拒绝 backing 为 9 的 RT |
| `D32_SFloat`（深度） | `40`（`D32_FLOAT`） | 若作为 typeless depth 存储则 backing 可为 `39`（`R32_TYPELESS`） | `declared == 40` 接受 `actual == 39` | RR Depth 槽逻辑格式 `D32_SFloat`（DXGI 40）、depth-only RT 无 stencil（`RRInputCapture.cs:39-56` + `RRGuideResources.cs:152-180`）；**注意 `40` 与 `41` 是两个不同枚举值，切勿混写，也不得把 D32 硬件深度当成 R32 线性深度** |
| `R32_SFloat`（标量 guide） | `41`（`R32_FLOAT`） | `39`（`R32_TYPELESS`） | `declared == 41` 也接受 `actual == 39`（与 `D32_FLOAT` 同列） | SpecularHitDistance（R32_SFloat，DXGI 41）；SR host staging 深度槽用 `R32_SFloat`（拷入原始 reversed-Z device depth）并同时通过 `LogicalDxgi` 与 `BackingDxgi` 校验（`DLSSPass.StreamlineSR.cs:770-773`） |
| `R16G16_SFloat` | `34`（`R16G16_FLOAT`） | `33`（`R16G16_TYPELESS`） | `declared == 34` 要求 `actual == 33` | MotionVectors（R16G16_SFloat，DXGI 34）；SR host staging MV 为 `R16G16_SFloat` |
| `R16_SFloat` | `54`（`R16_FLOAT`） | `53`（`R16_TYPELESS`） | `declared == 54` 要求 `actual == 53` | SubsurfaceScattering guide（R16_SFloat，DXGI 54，注意 backing 是 **53** 不是 54！） |
| `R8G8B8A8_UNorm` | `28`（`RGBA8_UNORM`） | `28` | default | SR `TryMapStreamlineSRDxgi` 支持映射之一（`:112`），保留 |

D3D12 初始/Entry state 映射（全部保留原数值）：
- **RR `StageRREditorBeforePost`**（`RRGuideCapture.cs:162-163`）：`OutputColor` = `0x8`（`UNORDERED_ACCESS`）；`FallbackColor` = `0x800`（`COPY_SOURCE`）；`InputColor` 当 `sdkExecution` 为 true 时 `0xC0`（`NPSR|PSR`），否则 `0x40`（`NPSR`）；其余所有 guide 槽 = `0x40`。
- **SR**：`EntryState`（`GetStreamlineSRInjectionState` `DLSSPass.StreamlineSR.cs:131-132`）为 `OutputColor → 0x8u`，其余槽 `→ 0x40u`；SR evaluate 前后 native 用 `RequestResourceState`/`NotifyResourceState` 管理（`GlxDLSSSR.cpp:1104,1157`）。RR native 侧同样在提交前后做 `RequestResourceState`/`NotifyResourceState` 与 debug `AssertResourceState`（`GlxDLSSRR.cpp:3272-3285`、`:1780-1807`）。
- **RR `validResourceSlots` 期望格式表**（`GlxDLSSRR.cpp:1367-1394`）：按 semantic index `0..11` 的顺序为 `{0, hdr, hdr, D32_FLOAT(40), R16G16_FLOAT(34), RGBA16F(10), RGBA16F(10), RGBA16F(10), R32_FLOAT(41), hdr, R16_FLOAT(54), hdr}`（其中 `hdr` 允许 `B10G11R11` 26 或 `RGBA16F` 10 等同族，以原代码为准），并要求 `OutputColor`(2) 与 `FallbackColor`(11) 为**全输出尺寸**、其它槽为**输入尺寸**（与 `RRInputCapture.cs:37` 一致），以及 `normalRoughnessMode == 1`、`exposureScale == 1`、`lifecycle == ValidUntilPresent`、各槽 `nativeResource` 指针两两不同（`:1391`）。
- **RR tag 规则（`GlxDLSSRR.cpp:1784-1792` 与 `snapshot` `:1396-1419`）**：`tagCount = sss ? 10 : 9`；`f.resourceCount == tagCount - 1`（即 bindings 数为 8 或 9，不含 OutputColor 与 FallbackColor，与 `RRGuideCapture.cs:177-184` 遍历 `InputColor..<FallbackColor` 后单独传 `FallbackColor`/`OutputColor` 对应）；循环 tag semantic `1..tagCount`（**包含 `OutputColor` index 2**，用 `sl::kBufferTypeScalingOutputColor`，**`FallbackColor` 11 从不 tag**）；`types[]`（`:1327-1330`）、tag lifecycle `eValidUntilPresent`（`:1792`）、`sl::ResourceTag` 用 4 参 ctor **未显式传 `sl::Extent`**（`:1792`，依赖 Streamline 默认 extent 约定，而 `resource.width/height` 已按槽描述符填好）——SR 在 `GlxDLSSSR.cpp:1113` 则显式传了 `sl::Extent`。清理**不统一这个差异**（属 native SDK 行为差异），保持原调用形式并在风险表登记“RR 默认 extent 未做运行时独立取证”。

#### 6.5.3 同源生成机制（消除 C++/C# 两份手抄 switch）

- 新增单一数据文件 `Native/format_facts.json`（只记录 §6.5.2 的静态事实：名称、logical typed 值、storage backing 值、RR/SR EntryState、extent domain 标签 `input`/`output`/`full`），放在 Native 目录随插件一起版本管理。
- 新增生成脚本 `Native/tools/gen_format_facts.py`（纯标准库 Python），从 JSON 生成两个产物：
  1. C++ `Native/src/common/FormatFactsTable.h`（`constexpr` 表 + `constexpr uint32_t ...` 常量，替换 `sameUnityStorageFamily` 的手写 case 值）；
  2. C# `Assets/Plugins/Glx.DLSSRR/Runtime/Generated/FormatFactsTable.cs`（namespace `Glx.DLSSRR.Runtime`，`public static class StreamlineFormatFacts`，提供 `TryGetDxgi` / `TryGetBackingDxgi` / `SameStorageFamily` 公共静态方法）。
- 消费方式：
  - HDRP `DLSSPass.StreamlineSR.cs` 保留 `TryMapStreamlineSRDxgi` / `TryMapStreamlineSRBackingDxgi` 原方法名与签名作为薄 wrapper 转发到 `StreamlineFormatFacts`（HDRP 已引用 `Glx.DLSSRR.Runtime`，零新增 asmdef 引用，原测试反射 `internal` 方法仍可通过 `InternalsVisibleTo` 找到）；`RRInputCapture.cs:58-70` 的 `Dxgi` 映射同样转发；
  - C++ `sameUnityStorageFamily` 逻辑改为查生成的表（必须保持 `declared=40` 与 `declared=41` 都映射 backing 39 的原有行为）。
- 一致性机器门：EditMode 测试读取 `Native/format_facts.json` 与生成的 `.cs` 常量逐项比对，并检查 C++ 生成文件头含 `// AUTO-GENERATED by tools/gen_format_facts.py — DO NOT EDIT`（若被手改，SHA/再生成 diff 检查在 `V-BUILD` 或 CI 脚本中失败）。

---

### 6.6 Guide 捕获与生命周期解耦（CL-GUIDE-01）

#### 6.6.1 文件职责分层表（`HDRP/Runtime/RenderPipeline/RR/` 与相关文件）

| 文件 / 类 | 当前真实职责（已核实） | 解耦后的归属边界 | 明确禁止事项 |
|---|---|---|---|
| `RRInputCapture.cs`（`internal readonly struct RRInputCapture`，只读值类型非静态类） | 纯函数布局/常量定义：`DepthInverted=true, DepthJittered=true, MotionVectorsJittered=false, MotionVectorScale=Vector2.one`（`:14-15`）、`DecodeMotion`（`:18`）、合法 layout（`color` 必须 `B10G11R11_UFloatPack32` 或 `R16G16B16A16_SFloat`，`:28-29`）、extents（`OutputColor`/`FallbackColor` 全输出尺寸，其余输入尺寸，`:37`）、slot `GraphicsFormat` 与 `Dxgi`（`:39-70`）、`DlssRRResourceLifetime.ValidUntilPresent`（`:89`） | 作为 **Guide 布局纯函数模块**（无 RenderTexture 分配、无 RenderGraph 依赖），格式映射转发到 `CL-FMT-01` 表 | 不新增运行时状态或 hidden RenderTexture |
| `RRGuideResources.cs` | 持久租约 `RenderTexture` 的显式分配（`Allocate` `:152-180`：`RenderTextureDescriptor` depth-only D32 无 stencil、`enableRandomWrite = !depth`、`msaaSamples=1`、`useMipMap=false`、`useDynamicScale=false`、`FilterMode.Point`、`TextureWrapMode.Clamp`、`HideAndDontSave`、立即 `rt.Create()`、存 `GetNativeTexturePtr()` 于 `m_Pointers`、包 `RTHandles.Alloc`）；`graph.ImportTexture`（`:15-29`）导入 RenderGraph | **唯一 Guide RT 资源属主**；负责 Acquire/Release/指针获取/Import | 不在 RenderGraph pass 内 new/Destroy RT；租约销毁严格遵守 `CL-RES-01` 的 receipt → destroy → ACK 顺序 |
| `RRGuideCapture.cs` | 核心编排器（体量最大）：加载 `Resources.Load<RRGuideAssets>("RRGuideAssets")`（位于 `RR/Resources/RRGuideAssets.asset`，material `"Hidden/HDRP/RRGuideCapture"` 必须 `passCount == 8`，compute `RRGuideUnpack.compute`，`:20-42`）；lease serial `m_Lease = ++m_Serial`（`:140`）；`PrepareRRProductionCapture`（`:118-152`，退役旧 serial lease、`m_RREditorAllocationLease.MatchesAllocation` 对当前 `Time.frameCount` 与 layout 匹配则复用，否则 `TryAcquire`）；`StageRREditorBeforePost`（`:162-207`）；`TryReleaseNativeLease` 与 release ticket/receipt/ack（`:256-264`，ACK 验证要求保留的 `RenderTexture` 引用已清空）；`BeginRecording`（`:814-828`）与各捕获 pass（`BeforeSss`/`AfterSss`/`BeforeTransparency`/`DepthMotion` 等）；`RRBeforePostPass`（`:952-1054`）；`Pass` 枚举（`:837`：`Snapshot=0, DepthMotion=1, Difference=2, DistanceGuide=3, ReadDepth=4, SssGuide=5, ForwardDefaults=6` 加第 7 个 forward merge/unpack 用途，`passCount == 8` 是硬检查） | 拆成 partial class 分文件：原 `:325` 声明为 `internal sealed class RRGuideCapture`，**拆分后 3 个分片的类声明必须统一写为 `internal sealed partial class RRGuideCapture`**（漏掉 `sealed` 会触发编译错误 CS0262 partial 修饰符不一致）；同 namespace、同类名，**不拆成多个类**，避免跨文件调用大量私有字段重构风险：<br>• `RRGuideCapture.cs`（资源 lease 生命周期与公共入口）<br>• `RRGuideCapture.Capture.cs`（各 scene capture pass 声明）<br>• `RRGuideCapture.BeforePost.cs`（`StageRREditorBeforePost` + `RRBeforePostPass`） | 纯 partial 拆文件时禁止改任何 `Pass` 枚举数值、`passCount == 8` 检查、shader property ID、pass 名字符串（RenderGraph 抓帧/Profiler 证据按名字核对） |
| `RRGuideCoverageBuilder.cs` | 覆盖率与 producer 需求门：`Required`（`:52-55` = `DepthMotion \| (Forward or Deferred) \| HitDistance \| BeforeTransparency \| Input \| (RtSss or Sss)`）；`Evaluate`（`:57-87`）对 `customPass` 加 `Custom` 类、对 `decalProjector` 加 `Decal` 类，并在 `customPass \|\| decalProjector \|\| unsupported != 0 \|\| unknown` 时把 `UnknownRendererCount`/`UnsupportedMaterialCount` 置 `uint.MaxValue`（`:85`）——preflight 在 `RRDispatch.cs:280` 拒绝非零 `UnknownRendererCount`/`UnsupportedMaterialCount`；cull 到 decal projector（`numResults > 0`，`:18-19`）即拒；默认合成 profile（`DefaultProfileId = ulong.MaxValue`，`Plugin/Runtime/DlssRRContentProfile.cs:159-189`）在 `Build:35-45` 把类收窄到 Deferred 模式 `DeferredLit\|StackLit\|AlphaTest\|Transparent\|Particle`（+SSS）或 Forward 模式 `ForwardLit\|AlphaTest` | **唯一 preflight 覆盖判定器**；消费 `C-COV-01`（受 `CL-PRIO-01` 放宽增补）与 profile 类表 | 不得因 2026-12-28 放宽了签名认证就删掉 CustomPass/Decal 或 producer 完整性检查（`RRGuideCoverageReport` 仍 fail-closed） |
| `RRGuideUnpack.compute` / `RRGuideBRDF.hlsl` / `RRGuideCapture.shader` / `RRForwardGuide.hlsl` / `RRStackLitGuide.hlsl` | GPU guide 解包/合成/差分/距离/mask 计算：`RRDeferredInit` 把跳过像素 poison 成 `-65504` 防复用纹理旧内容冒充有效覆盖；默认无效 albedo `(.5,.5,.5,1)`、specular `(0,0,0,1)`、normalRoughness `0`；有效 deferred 用 `GetPreLightData`、线性 roughness `PerceptualRoughnessToRoughness`、`EnvBRDFApprox2(fresnel0, roughness^2, NoV)` 算 specular albedo、`normalWS`，coverage flag 背景 `0→2`、deferred `1→3`；`DistanceGuide`（`RRGuideCapture.shader:42-50`）按 `w = _RRAux.w >= 0 && t > 0 && t < FLT_MAX` 输出 `hit ? t : FLT_MAX` 与 mask `hit ? 3 : 2`（混合 tracing 保留 `w=0` 正屏幕命中）；`DepthMotion`（`:25-31,63-68`）`ZWrite On` 写 `SV_Depth` 与 `SV_Target0` motion 和 `SV_Target1` mask（`mv.x > 1.0 ? 7u : 3u`），`Draw` 时（`RRGuideCapture.cs:1105`）把 `m_Targets.depth` 作 write depth attachment（`DepthAccess.Write`）、motion 作 color 0、`R32_UInt` coverage mask 作 color 1；`ReadDepth` pass 仅 `m_Readback != null`（`:1060-1062`） | Shader/Compute 资源与 kernel 名保持不变；如需整理注释只改注释不改公式 | 不改 poison 值 `-65504`、mask 数值 `2/3/7`、阈值 `> 1.0`、FLT_MAX 哨兵（覆盖率 mask 语义与 `C-RT-01..10` 绑定） |
| 材质/ShaderGraph pass 注入点 | `Lit.shader`（约 932–950）与 `LayeredLit.shader`（约 926–945）的 `"RRForwardGuide"` pass（`LightMode="RRForwardGuide"`、`ZTest Equal`、`ZWrite Off`、d3d11 only、instancing/DOTS/LOD crossfade，`RRForwardGuide.hlsl` 的 `RRFrag`，LayeredLit 定义 `RR_LAYERED_LIT`）；`Editor/Material/ShaderGraph/StackLit/StackLitSubTarget.cs:119-145` 的 `"RRStackLitGuide"` pass（仅 certified 简单 opaque 非 alphaTest 单面非 tessellation 非 VFX 图，无 depth offset/coat/dual lobe/anisotropy/iridescence/SSS/transmission，stencil `RequiresDeferredLighting` `Ref 0 Comp Equal`，include `RR/RRStackLitGuide.hlsl`） | 材质 pass 标签与 stencil 引用原样保留；非 ShaderGraph StackLit 没有独立 `.shader`（仅模板 hlsl/cs），StackLit 在 HDRP 14 经 ShaderGraph subtarget 提供；`Lit.shader` 只有 `RRForwardGuide` 没有 `RRStackLitGuide` | 缺 `RRForwardGuide` pass 的自定义 shader 不画进 forward guide 列表是**设计使然**（靠 coverage report 判是否支持），不要给未知 shader 硬加默认 pass 掩盖 `Unknown` 类 |
| `HDRenderPipeline.RRDispatch.cs` | RR preflight 与 SDK 输入组装核心：`FinalizeRRPreflight`（含 `RRPreflight.Evaluate`：曝光 `:74-89`、reset `:99-100`、Quality RTR 拒绝 `:68-70,264-265`、非 RT SSR/HitDistance 条件 `:114-117`、ScreenSpace GI 拒绝 `:102-104`、pathTracing `:262-263`、尺寸 `:266-268`、coverage/unknown 拒绝 `:280`、`preExposure` 有限且 >0 `:296-298`）、`TryResolveRRExposure`（`:164-191`）、view/projection/cameraToWorld/jitterOffset/fov/aspect 构造（`:193-231`）、`ExposureObserved`/`IndirectDiffuseObserved`/`CoverageObserved` 回调（`:240-245`） | 拆 partial（`HDRenderPipeline.RRDispatch.cs` 保留 preflight 编排，`HDRenderPipeline.RRInputs.cs` 放矩阵/相机常量转换纯函数）以减少单文件认知负担；**`C-RT-01..10` 默认值与公式一字不改** | 不在 preflight 里改阈值或绕过回调验证；诊断回调若保留按 §6.2.4 隔离标注 |

#### 6.6.2 `C-RT-01..10` 引用边界

十类 RR 输入/输出缓冲（InputColor=1, OutputColor=2, Depth=3, MotionVectors=4, Albedo=5, SpecularAlbedo=6, NormalRoughness=7, SpecularHitDistance=8, ColorBeforeTransparency=9, SSS=10, FallbackColor=11——见 `GlxDLSSRR.h:102-107` 与 `DlssRRContracts.cs:56-69` 的 `DlssRRResourceSemantic`）的**默认值、格式、尺寸域、坐标系与 `ValidUntilPresent` 生命周期**唯一定义在上游 02 `C-RT-01..10`（02 DESIGN 行 842–851 及行 855–862 的 DXGI 映射表），本文件只引用不重定义其验收阈值。

native 提交快照校验（`GlxDLSSRR.cpp:1396-1419`）：
- `tagCount = sss ? 10 : 9`，`f.resourceCount == tagCount - 1`；
- 遍历 bindings 要求 semantic 落在 `1..tagCount` 内且**无重复**（`:1411-1415`）；
- `bindings` 排除 `OutputColor` 与 `FallbackColor`（`RRGuideCapture.cs:177-184`），所以无 SSS 是 8 个 binding（对应 semantic 1,3,4,5,6,7,8,9），有 SSS 是 9 个（再加 10）；native `for i = 1..tagCount`（`:1784-1792`）把 1..9（含 10 若有 SSS）连同 `OutputColor`(2) 一起 `slSetTagForFrame` 并给 `eValidUntilPresent` 与 `types[]`（`:1327-1330`），`FallbackColor`(11) 从不 tag（它是拷贝兜底源，不是 SL 输入）。

清理验收判据（Guide 域）：HDRP 包 `Tests/Runtime/RayTracingRR/WP-G/RRGuideTests.cs` 与插件 PlayMode `Tests/PlayMode/WP-G/ProductionGuideCaptureTests.cs`（25 个非 Explicit `[UnityTest]`，`C5*` categories）与 `SignedProfileCoverageTests.cs`（17 个非 Explicit）在对应验证步骤运行后结果集与基线一致（PlayMode 批处理参数遵循 `V-PM`：`-batchmode -force-d3d12`、**不加 `-nographics`**；02 的 `Run-WPV.ps1` 可作外部参考，但本清理不修改 `PLAN/02` 内脚本）。
## 7. 探针、见证、Explicit 测试与离线夹具治理（CL-PROBE-01）

用户清理的核心诉求之一是“GPT 搞完测试没删，留下一堆不知道干嘛的接口和 probe”。但审计证明：**测试探针、验证夹具和“文件名像探针但实为生产核心”的代码混在一起**，一刀切忌讳很大。本章给出闭包依赖规则，具体去留由 §12 的 `D-CL-*` 项交 Owner 裁决。

### 7.1 闭包单位（Bundle）：删除或迁移必须整包原子完成

任何“probe/witness 清理”都以 **Bundle** 为单位。一个 Bundle 的完整闭包含 6 部分，少清一部分就会留下编译错误、运行期 `EntryPointNotFoundException` 或 Editor 启动副作用：

1. C# 调用方文件（含它的 `DllImport` 声明、构造/调用方法）；
2. 调用这些方法的测试方法或测试文件（注意 `[TestCase]` 展开与非 Explicit 调用方——有些导出表面上是 probe，却被非 Explicit 单元测试 pin 住）；
3. C++ 导出函数定义（`GlxDLSSRR.cpp` / `GlxDLSSSR.cpp` / `EditorHostPresent.cpp` / `PlayerHostPresent.cpp` / `PresentBridge` 相关实现）与头文件声明（`GlxDLSSRR.h` / `GlxDLSSSR.h` / `PresentBridge.h` / `PresentTargetSelector.h`）；
4. `.def` 导出白名单条目（若该 Bundle 曾进部署 DLL）；
5. CMake option / target / `add_test` 注册（若该 Bundle 有专属构建目标或 CTest）；
6. 部署目录 `Assets/Plugins/Glx.DLSSRR/x86_64/` 中的 DLL 二进制及其 `.meta`（**删除 `.meta` 必须与删除 DLL 成对进行**，且不得删到 Streamline/NGX 运行时或主 DLL 的 `.meta`）以及测试反射字符串（`Type.GetType`）。

**铁律：删 C# 调用方与删 C++ 导出必须在同一个 Wave 内由同一 Owner（或 Integrator 串行）原子提交**。若只删 C# `DllImport`，PE 导出一点没少（白名单清理无效果）；若只删 PE 导出，编译全绿但跑测试或用户触发路径时才炸 `EntryPointNotFoundException`。

### 7.2 待处置 Bundle 精确画像与推荐处置（供 `D-CL` 选择）

| Bundle ID | 组成与精确引用点 | 部署面影响 | 推荐默认处置（最终由对应 `D-CL` 定） |
|---|---|---|---|
| `BUNDLE-EXPOSURE-FENCE`（关联 `D-CL-07`） | 4 个导出：`glx_rr_editor_host_observation_event`、`glx_rr_get_host_device_generation`、`glx_rr_editor_host_stage_exposure_fence`、`glx_rr_editor_host_exposure_fence_result`。声明位于 `HDCamera.cs:553-560`（Library 在 `UNITY_EDITOR_WIN` 下为 `GlxDLSSRREditorHost`，否则 `GlxDLSSRR`），被 `RRExposureFenceWitness` 调用；`AppliesTo`（`:548-551`）在 `BoundExecutionStage == ExecutionStage.User` 时为 true——**这是生产自动曝光栅栏链路** | 两 DLL 的导出集合内（4 个符号均保留） | **保留 4 个功能与全部 4 个导出**，只做 P/Invoke 位置收口：把声明移到插件 `Runtime/NativeRRExposure.cs`（保留 `#if UNITY_EDITOR_WIN` Library 分支），`HDCamera.cs` 改调托管包装方法使 HDRP 零 `DllImport`；不触碰 `NativeRREditorHost` 现有 7 项保留签名 pin。**禁止**把整个 `RRExposureFenceWitness` 当测试代码删除 |

当前源码中不存在其它待清理的探针、witness 或孤儿导出 Bundle；若未来重新引入 witness/探针构建，必须按 §3.5.3 与 `CL-PROBE-01` 独立隔离，绝不写入 `x86_64/`。

### 7.3 `x86_64/` 目录与 `.meta` 自动加载卫生

1. **Editor 原生插件加载审计与 `.meta` 现状**：Unity 对 `Assets/` 下原生插件 `.dll` 的加载分两层：`isPreloaded: 1` 会在加载器初始化时立即预加载；而 `platformData` 中 `Editor: enabled: 1` 会把 DLL 纳入 Editor 平台插件集合（编辑器会话可加载），`Any: enabled: 1` 同时让它进入 AnyPlatform 导入配置。`x86_64/` 为 **9 个 git 跟踪 DLL**（两个主 DLL + 7 个 Streamline/NGX DLL），9 个 `.meta` 全部为 `isPreloaded: 0`、`Any: enabled: 1`、`Editor: enabled: 0`。
   - 未来若新增任何 `x86_64/` 原生插件 DLL，**只允许**沿用 `isPreloaded: 0, Any: enabled: 1, Editor: enabled: 0`；**严禁把 `Any` 改成 `0`**（会把 DLL 从通用平台配置排除，改变 Player 打包拷贝与按名解析行为）；删除 DLL 必须成对删除 `.meta`。
   - 主 DLL `.meta` GUID 不得变更：部署覆盖只替换二进制字节（`V-INSTALL`），禁止删旧建新或重命名主 DLL 导致 Unity 重新生成 GUID 或重置 `PluginImporter` 平台配置。
3. **`.meta` 生成统一归 Integrator 独占窗口（与 `CL-PAR-01` 联动）**：Wave 0 由 Integrator 预建所有新增目录及其目录 `.meta`；Wave 1–4 各 Lane 新建 `.cs`/`.cpp`/`.h` 等文件时**不手写 `.meta`、不启动 Unity 刷 `.meta`**，只在 lane report `new_files` 中如实列出，由 Integrator 在该批收活后的**独占 Unity 资产刷新窗口**让 Unity 统一生成 `.meta`，随后把新生成的 `.meta` 路径并入该 Lane 的 `changed_files` 快照核对（细则见 §8.3）。

### 7.4 `RuntimeW1Tests` 与测试基线同步表

`V-EM` 的差集判据不仅要求“失败集合不扩大”，还要求 `total` 与跳过数可解释。因此每个涉及测试删除/移动的 `D-CL` 任务必须产出一份 `test_delta_manifest.json` 放进证据目录，字段包括：
- `removed_non_explicit_fullnames`（精确到 NUnit `fullname`）；
- `added_non_explicit_fullnames`（如新增的 `PInvokeCentralizationTests`、格式表一致性测试、`DlssBypassMask` 等价测试）；
- `expected_total_before` 与 `expected_total_after`（必须满足 `after == before - removed_count + added_count`）；
- `expected_skipped_after`（只有 `[Explicit]` 或 `[Ignore]` 测试变化才允许非 Explicit skip 数变动；Explicit skip 数变动必须与 `Explicit` 属性增删逐一对应）。

Integrator 在 `CL-B3` 合并各并行 Wave 任务时，把各任务的 `test_delta_manifest.json` 合并成全项目期望测试清单，再跑 `V-EM` 全量非 Explicit（不带 `-testFilter`），严格核对 `total`、`skipped`、`failed` 三重数字。
---

## 8. Subagent 并行执行设计（CL-PAR-01）

本章解决“系统复杂、模块交叉、多个 agent 一起改会互相踩文件/踩构建目录/把工程跑脏”的问题。核心原则：**并行发生在彼此不相交的文件集与独立的构建目录上；共享资源（Unity Editor、`x86_64` 部署 DLL、`PLAN/` 文档、保护资产、Git 历史）永远由 Integrator 串行持有。**

### 8.1 角色与权限矩阵

| 角色 | 数量上限 | 文件写权限 | 允许执行的命令 | 严禁事项 |
|---|---|---|---|---|
| **Integrator（总控/集成者，主会话）** | 1（全局唯一） | 全部本任务文件（合并时仍按 owned_files 范围核对） | 一切构建、`V-INSTALL` 部署 DLL 到 `x86_64`、启动 Unity（批处理与图形化）、`git apply` / `git add` / `git commit`（commit 仅在 Owner 授权后按 `CL-GIT-01`） | 越权修改 `PLAN/02`/`03`；未备份就恢复用户文件；未经 `D-CL` 批准删导出 |
| **WP Implementer（实现子代理）** | 每波 1–4（由文件交集决定，不为凑并发而拆） | **仅限**任务书 `owned_files` 精确列表中的文件（含同名 `.meta` 若该文件本就归它） | 只读检索；在自己专属仓库外构建目录 `-B <Temp>/glx-cl-<lane>` 中 `cmake --build` / `ctest`；运行 Python checker 自测（输出重定向到仓库外） | 启动 Unity / Editor；拷 DLL 进 `Assets/Plugins/**` 或 `x86_64`；`git commit`/`checkout`/`reset`/`stash`/`clean`；改 `PLAN/**`、`dialect.toml`（非 Owner 时）、公开 ABI 头（非 Owner 时）；改 `CMakeLists.txt`（非 Owner 时）；新建未登记的目录 |
| **ReadOnly Auditor（只读审计子代理）** | 不限（建议 ≤4 防上下文浪费） | 0 个文件 | 只读检索、读文件、解析源码输出文本结论 | 写任何仓库文件或外部证据文件（报告直接作为最终消息返回） |
| **Verifier（证据核验子代理，可选）** | 0–1 | 仅允许把核验报告写到仓库外指定路径 | 读 XML/JSON/SHA256/manifest/dumpbin 输出做独立复算 | 启动 Unity、重跑测试、改代码或 `HANDOFF.md` |

**Unity 工程目录约定**：
1. **目录 `.meta` 防冲突**：子代理**不得新建任何带 `.meta` 语义的目录**（`Assets/`、`Packages/` 下）。所有需要新增的目录及其 `.meta` 必须在 Wave 0 由 Integrator 预创建。子代理只允许在已存在且属于它 owned 范围（或 Integrator 预建公共目录中明确分配给它的新文件前缀）内新增文件。不同子代理**禁止同时在同一目录创建同名前缀文件**；Integrator 分配文件名前缀（如 Lane A 只用 `RrNative*.cpp`，Lane B 只用 `SrNative*.cpp`）。
2. **partial class 视同同一文件族**：HDRP 的 `HDRenderPipeline` 是 partial class，但每个物理 `.cs` 文件仍是独立文件。所有权按**物理文件路径**判定，不按类名。若同一任务需要改 `HDRenderPipeline.cs` 和 `HDCamera.cs` 的强耦合逻辑，这两个文件必须分给**同一个**子代理，不能各派一个。
3. **接口冻结先于扇出**：任何两个并行子代理之间若通过 C++/C# 头文件或 C# 类型签名协作（例如一个生产 `DlssCameraFramePlan`、另一个消费它），该类型定义必须在上一屏障（`CL-B1` 或当前 Wave 入口）已落盘并冻结。下游子代理只准 include/use，不准修改该接口文件；发现接口不够用，**停止并在报告里提出 `interface_change_request`，绝不在自己分支里偷改接口文件导致另一路编译爆炸**。

### 8.2 波次（Wave）与可并行拓扑

所有波次严格按箭头推进；同一波内只有满足“owned_files 两两不相交 + 接口已冻结”的 Lane 才允许并发：

```text
Wave 0（准备与基线，Integrator 串行；只读审计子代理可并行）
  ├─ 跑 CL-B0（基线与契约签收屏障：统一 CMake 构建 + 15 CTest + PE 66/67 基线 + EditMode 基线 + 保护资产快照）
  ├─ Integrator 预建所有新增目录及目录 .meta、落盘接口骨架（DlssCameraFramePlan / DlssBypassMask 字段签名、格式表 schema 草案、dialect.toml 初版）
  └─ Integrator 记录骨架 SHA256 到 ownership_wave0.json（此步属于 CL-B0 后准备动作，不另设屏障）
       │
Wave 1（工具与基座基础设施，3 Lane 并行，owned_files 两两不相交）
  ├─ Lane W1-NativeBuild（CL-T-02）：CMakePresets.json、Native/CMakeLists.txt 的 .def 接线与互斥检查、exports/*.def（初稿=当前 66/67 全集）、tools/pe_exports.py、tools/check_parallel_ownership.py
  ├─ Lane W1-Dialect（CL-T-03）：dialect.toml 定稿、tools/check_dialect.py、.clang-format（不碰 CMakeLists.txt 与 .def）
  └─ Lane W1-AbiCheck（CL-T-04）：NativeAbiLayoutTests（新文件）+ abi_layout_manifest.json + PInvokeCentralizationTests（新测试文件，不碰 RuntimeW1Tests.cs）
  ├─ 每个 Lane 合并单元合入时由 Integrator 过 CL-B2（离线质量门）
  └─ Wave 1 全部合入后跑屏障 CL-B1（接口、骨架与工具冻结屏障：核对 Wave 0 骨架公开字段未变、冻结 dialect/.def/工具脚本与接口 SHA256）
       │
Wave 2（Native 纯搬移解耦 ∥ 托管互操作收口与类型实现，3 Lane 文件零交集）
  ├─ Lane N-Split（CL-T-05，单 Lane 内部按 RR→SR 顺序切片）：独占 GlxDLSSRR.cpp、GlxDLSSSR.cpp、EditorHostPresent.cpp、PlayerHostPresent.cpp、PresentTargetSelector.h、Native/CMakeLists.txt（源列表）、GlxRRN2Tests.cpp、GlxRRN3Tests.cpp、GlxSRB1Tests.cpp、PresentSelectorTests.cpp 及全部新增 src/**/*.cpp/.h 与其 CMake 源列表；按 §4.3.3 分宏差异处理两个 DLL
  ├─ Lane M-Bridge（CL-T-06）：独占 Runtime/NativeRR.cs（仅当需要同步布局注释/DTO 时，7 项保留签名 pin 默认不动）、Runtime/NativeSR.cs、新建 Runtime/NativeRRExposure.cs、Runtime/NativeRREditorHostInterop.cs（`glx_rr_editor_host_*` 导出收口，当前分散在 DlssRREditorHost.Native.cs / DlssSREditorHost.cs / EditorStreamlineJointSession.cs 三个 Editor 文件的 `DllImport`）、Editor/DlssRREditorHost.cs 的 Glx DllImport 区域与恢复 partial 保持、Editor/DlssSREditorHost.cs 的 Glx DllImport 区域、Editor/EditorStreamlineJointSession.cs 的联合会话导入区域、Runtime/DualFeatureCoordinator.cs 三文件拆分（DualFeatureTypes.cs / RrHostRetirementFence.cs）、HDCamera.cs 的 RRExposureFenceWitness 4 个 DllImport 移除与包装调用（`Runtime/DlssRRExecutionBackend.cs` 已是生产后端落点，不在本 Lane 再抽）
  │    ※ 关键保护：M-Bridge 对 HDCamera.cs 仅限 RRExposureFenceWitness 区域（Wave 2 其它 Lane 严禁碰 HDCamera.cs）；Editor/DlssRREditorHost.cs 在 Wave 2 只归 M-Bridge 一家，Wave 3/4 其它任务如需改它必须另排串行切片
  └─ Lane H-Types（CL-T-07）：只改 Wave 0 已建骨架的 DlssCameraFramePlan.cs（填实现，不改已冻结公开字段签名）、DlssBypassMask.cs，以及 format_facts.json 的 C#/C++ 生成产物接入（生成器脚本若已在 Wave 1 工具链冻结则只运行不改工具；若生成器本身需新建，归 Wave 1 或 Integrator，不在 H-Types 边跑边改 schema）
  ├─ 每个合并单元过 CL-B2（纯搬移审计 + V-DIALECT + V-BUILD + V-CTEST + V-PE；N3 双复用配置编译链接验证）
  └─ Wave 2 全部合入后跑 CL-B3（Unity 行为等价与生命周期门，Integrator 串行独占）
       │
Wave 3（HDRP 路由/Bypass/DLSSPass 接线与格式表切换，按精确文件集切 3 Lane）
  ├─ Lane H-Core（CL-T-08，串行独占核心 partial 文件集）：HDCamera.cs、HDRenderPipeline.cs、HDRenderPipeline.RenderGraph.cs、HDRenderPipeline.PostProcess.cs、HDRenderPipeline.RRDispatch.cs、新增 HDRenderPipeline.RRInputs.cs、RR/RRGuideCapture.cs 拆分为 3 个 partial（含新 RRGuideCapture.Capture.cs / RRGuideCapture.BeforePost.cs，全部分片写 internal sealed partial class RRGuideCapture）、RR/RRInputCapture.cs、RR/RRGuideResources.cs（若仅格式表转发/注释，纯格式/Guide 域）、HDRenderPipeline.RR*.cs 其余需要接 plan 的文件（以发车 ownership_wave3.json 精确列表为准）；严禁修改 H-Effects 与 H-DLSSPass 的文件
  ├─ Lane H-DLSSPass（CL-T-09）：RenderPass/DLSSPass.RR.cs、RenderPass/DLSSPass.StreamlineSR.cs，以及本 Lane 独占新建的 DLSSPass.StreamlineSR.Declarations.cs / .Execution.cs / .ConstantsAndFormats.cs 与 DLSSPass.RR.*.cs partial（严禁新建 DLSSPass.cs；若需改 HDCamera/HDRenderPipeline 签名，发 interface_change_request 或并入 H-Core 串行）
  └─ Lane H-Effects（CL-T-10）：仅以下 8 个旁路消费文件（与 H-Core/H-DLSSPass 交集脚本必须证明为 0）：HDRenderPipeline.RaytracingAmbientOcclusion.cs、HDRenderPipeline.RaytracingIndirectDiffuse.cs、HDRenderPipeline.RaytracingReflection.cs、HDRenderPipeline.ScreenSpaceGlobalIllumination.cs、HDRenderPipeline.RaytracingSubsurfaceScattering.cs、HDRenderPipeline.ScreenSpaceShadowsDirectional.cs、HDRenderPipeline.ScreenSpaceShadowsPunctual.cs、HDRenderPipeline.LightLoop.cs；另独占 Tests/Editor/ 下新增的 BypassCentralizationTests / BypassMaskEquivalenceTests 测试文件（及若必须引 Runtime 内部符号时的 Tests/Editor asmdef——开工前先确认现有 InternalsVisibleTo 已覆盖，优先不改 asmdef）
  ├─ 每个合并单元过 CL-B2（含 HDRP Tests/Runtime/RayTracingRR 源码字符串断言预检）
  └─ Wave 3 全部合入后跑 CL-B3（含非 Explicit EditMode/PlayMode、跨域域重载、图形化 Game View 本地验收）
       │
Wave 4（残余导出收口与可选 asmdef 化；当前仅余 `D-CL-07` 的 `BUNDLE-EXPOSURE-FENCE` 与可选的 `D-CL-14`）
  └─ 单 Lane 串行（或 Integrator 亲自做）：每个删除/收口原子包 = 对应 native 导出实现 + 两份 .def 同步项 + C# P/Invoke 声明与调用脚本 + RuntimeW1Tests.cs（若涉 7 项保留签名 pin）+ test_delta_manifest.json。
     因为多个包都会改 RuntimeW1Tests.cs、.def 和 Native/CMakeLists.txt，禁止把多个孤儿包拆给并发子代理；D-CL-14（Editor asmdef 化）若批准，放在 Wave 4 末尾或独立后续单独串行执行。
  └─ 每个原子包/批次过 CL-B2 → CL-B3（若 D-CL-14 执行，必须在其之后单独再跑一次完整 CL-B3）
       │
Wave 5（终验与封存，Integrator 串行）
  └─ 屏障 CL-B4（全新干净构建目录全量离线 + 最终安装 DLL 完整重跑 CL-B3 全套 + 按 D-CL-11 执行 V-PLAYER + V-SEAL + 文档与 HANDOFF 一致性核对）
```

**为什么 Wave 4 宁可串行**：删 C++ 导出后 C# 代码**照样能编译通过**，错误要等到运行对应 `[DllImport]` 测试时才以 `EntryPointNotFoundException` 爆出；而 `RuntimeW1Tests.cs` 的导出/结构 pin 测试又会立刻在普通 EditMode 报错。如果并发删除多个包还共享一个 `RuntimeW1Tests.cs`，很容易出现“一半导出删了、pin 清单忘了同步、Explicit 测试还在调用已删符号”的三方不一致。串行删一批、同步一批、跑一次 `RuntimeW1Tests` + PE diff，总耗时更短且不会留下半删状态。

### 8.3 文件所有权与发车前机器检查

1. **所有权清单文件（仓库外或临时工作目录，不进 Git）**：Integrator 在每波发车前生成 `ownership_wave<N>.json`（存仓库外 `GLX_CL_WORKDIR/ownership_wave<N>.json`）。JSON 中所有文件路径统一相对于**仓库根 `E:\GitHub\Glx.Custom_HDRP`**（即以 `Custom_HDRP/...` 开头，不要混用 `Assets/...` 与 `Custom_HDRP/Assets/...` 两种前缀，脚本先统一规范化再比对交集）：

```json
{
  "wave": 3,
  "interface_freeze_sha256": { "Custom_HDRP/Packages/.../DlssCameraFramePlan.cs": "<sha256>" },
  "protected_preexisting_dirty": ["Custom_HDRP/ProjectSettings/GraphicsSettings.asset"],
  "lanes": [
    { "id": "H-Core", "owned_files": ["Custom_HDRP/Packages/.../HDCamera.cs", "..."] },
    { "id": "H-DLSSPass", "owned_files": ["Custom_HDRP/Packages/.../DLSSPass.RR.cs", "..."] }
  ]
}
```

2. **发车前四项检查（Integrator 必须全部跑过，脚本实现归 Wave 1）**：
   - `owned_files` 两两交集为空（含 `.meta` 映射：若修改已存在文件，允许不把 `.meta` 列入 `owned_files` 且绝不动它；新增文件的归属按以下统一 `.meta` 规则执行）：Wave 0 所有新目录及目录 `.meta` 已由 Integrator 预建；子代理新建任何文件时**禁止自己生成或编辑 `.meta`**，只在 `lane-report.json` 的 `new_files` 中列出源文件路径；Integrator 收活后核对 `changed_files ∪ new_files ⊆ owned_files`（忽略新建源文件的未生成 `.meta`），随后在**独占 Unity 资产刷新窗口**统一让 Unity 生成全部 `.meta`，把生成的 `.meta` 归入对应 Lane 的交付集合并补记 SHA256 快照（在 Unity 刷新窗口内其它 Lane 不得同时写 `Assets/`）。这样彻底消除“两个子代理手写随机 GUID `.meta` 撞车”和“子代理偷开 Unity”两类事故。
   - 每个 Lane 的 `owned_files` 与 `protected_preexisting_dirty` **交集必须为空**（保护用户脏文件不被任何子代理碰；若某任务确需改用户当前脏文件，必须先由 Owner 确认并单独串行处理）。当前基线 `Custom_HDRP/ProjectSettings/GraphicsSettings.asset` 就在此列。
   - `interface_freeze_sha256` 中的所有文件在发车时哈希与冻结值一致。
   - 为所有 `owned_files` 以及即将被执行的全仓库范围做**发车字节快照清单**（存仓库外目录 `GLX_CL_WORKDIR/snapshots/wave<N>/`）：记录每个文件的 SHA256；对将被子代理编辑的现存文件额外复制完整字节备份。脚本（`check_lane_scope.py`）在子代理交活后扫描全仓库文件哈希变化，减去所有在途 Lane 的 `owned_files` 并集与允许的忽略路径（`Library/`、`Temp/`、`Logs/`、`obj/`、仓库外构建目录），若差集非空，判定为**越界写入**，按 8.5 节处理。

### 8.4 子代理标准 Prompt 模板

Integrator 每次派发 WP Implementer 必须使用以下骨架填实，不允许只丢一句“把 GlxDLSSRR.cpp 重构一下”：

```text
你是 04 插件解耦任务的 WP Implementer，Lane ID = <LANE_ID>，任务 ID = <CL-T-NN>。
工作根目录：E:\GitHub\Glx.Custom_HDRP。权威设计文档：
E:\GitHub\Glx.Custom_HDRP\Custom_HDRP\PLAN\04-DLSS_Plugin_Clean\DESIGN.md（先读你任务引用的 CL-* 章节，不得修改它）。

【任务目标】（精确到要搬哪些函数/类或改哪些调用点，写清纯搬移还是允许改内部实现）
<...>

【你独占的文件 owned_files】（只允许修改/新建这些路径；同名 .meta 规则：<仅修改现存文件时不碰 .meta；新增文件不手写也不自行生成 .meta，只列进 lane-report 的 new_files，由 Integrator 合并窗口统一生成>）
- <绝对或仓库相对路径 1>
- ...

【接口冻结】以下文件只读，禁止修改（其 SHA256 会被 Integrator 核对）：
- <路径>（SHA256 <...>）

【绝对禁止】
1. 不得启动 Unity Editor（包括 -batchmode）、不得构建 Player、不得拷任何文件到 Assets/Plugins/Glx.DLSSRR/x86_64 或 Packages 部署目录。
2. 不得执行 git commit / git add / git checkout / git restore / git reset / git stash / git clean / git rebase。
3. 不得修改 PLAN/**（含 PLAN/02、PLAN/03、PLAN/04）、dialect.toml、CMakeLists.txt（除非明确列在你的 owned_files）、以及任何未列在 owned_files 中的源码/资产/ProjectSettings 文件。
4. 不得删除或改名任何未在任务书明确列出的 C ABI 导出函数；不得改变公开结构体布局或枚举数值。
5. 遇到接口签名不够用或需要改别的文件：立即停止该部分改动，在报告的 interface_change_requests 中说明，不要自己动手改。

【允许的本地自测】
- 独立构建目录（仓库外）：cmake --build "<你专属的 -B 目录>" --config Release --target <具体 target 名>，以及 ctest --test-dir "<同一目录>" -C Release --output-on-failure。
- 方言检查器（若已实现）：python <checker 路径> --config <dialect.toml 路径> --files <你的 strict 文件> --json-out <仓库外临时 json>。
- 完成后不要清理或还原工作区中不是你 owned_files 的文件（本来也不该碰）。

【交付方式与报告】
直接在 owned_files 中完成修改（不要 git add/commit）。把交付报告写到仓库外：
<GLX_CL_WORKDIR>/lane-reports/<CL-T-NN>.json，字段：
{
  "task_id": "...", "lane_id": "...", "status": "completed" | "blocked_interface" | "failed",
  "changed_files": ["..."], "new_files": ["..."],
  "exports_added": [], "exports_removed": [],
  "pure_motion": true/false,
  "self_test": { "commands": ["..."], "exit_codes": [0], "summary": "..." },
  "interface_change_requests": [],
  "risks_and_notes": ["..."]
}
最后在你的最终消息中用不超过 300 字总结改了什么、自测结果和需要 Integrator 注意的点。
```

### 8.5 集成、越界处理与冲突解决 SOP

1. **收活核对顺序**（Integrator 对每个完成的子代理执行）：
   - 读 `<lane-report>.json`；先跑全仓库文件哈希差集比对，检查 `changed_files ∪ new_files` 是否**完全等于** `owned_files`（少交或多交都要解释）。
   - 检查 `git diff -- PLAN/02 PLAN/03` 为空，保护资产 sha256 未变，`interface_freeze_sha256` 文件哈希未变。
   - 审查 diff 内容：纯搬移切片做规范化 diff / 函数体比对；逻辑改动检查方言规则与上游契约 ID 符合性。
2. **越界写入处理**：
   - 若子代理改了非 `owned_files` 的文件：
     - 若该文件原本在工作区干净（不属于用户 pre-existing dirty 列表）：用发车时的**字节备份**恢复它（只恢复这一个被越界改写的文件路径，绝不用 `git checkout -- .` 或 `git restore .` 这种全目录命令）。
     - 若该文件原本就是用户脏文件：禁止覆盖回去之前先比对备份字节与发车快照 SHA256；使用发车字节备份精确还原，确保用户的原始未提交字节一字不差。恢复后重新核对备份 SHA256 相等。
     - 若子代理新建了未授权文件：把该新文件移动到仓库外隔离目录 `GLX_CL_WORKDIR/quarantine/<lane>/`（保留证据而非直接 `rm`），同步清理其自动生成的 `.meta`（同样先移动到隔离目录）。
     - 在 HANDOFF 执行日志记录一次越界事件；同一子代理连续两次越界，后续该 Lane 改为串行或收回 Integrator 自己实现。
3. **多 Lane 合并冲突**：
   - 默认模式（共享工作区 + 文件级独占）理论上不会产生文本冲突；若因越界或 partial 文件判断失误产生同文件改动，Integrator 以人工 review 后的版本为准，**不让两个子代理自己互相 merge**。
   - 可选高风险隔离模式（仅用于大范围 CMake 或跨多文件实验）：子代理在仓库外 git worktree（如 `E:\worktrees\glx-cl-<lane>`）的临时分支 `cl-lane/<CL-T-NN>` 工作并 commit 到自己的临时分支（这不是向 `main` 提交，主工作区仍保持验收前未提交）；交付 `git format-patch` 或分支名，Integrator 审阅后用 `git apply --check` / `git apply` 应用到主工作区（**只 apply 到工作区，不 commit**），应用前确认主工作区目标文件无未备份改动。Wave 结束清理临时 worktree 需用 `git worktree remove`（确认无未保存改动后），不用 `rm -rf`。
4. **并行离线自测与串行 Unity 验证的边界**：
   - 子代理的独立 `-B` 构建目录互不共享 `CMakeCache.txt` 与 `.stamp` 文件（根治 `MSB8064` 大小写路径 stamp 异常扩散与并行锁冲突）；构建目录放在 `%TEMP%/glx-cl-build/<lane>`，路径不含中文与空格。
   - 即使子代理离线自测全过，也**不能替代** Integrator 在 `CL-B2`/`CL-B3` 用干净合并目录跑的验证。子代理自测的作用是提前发现编译错误与方言违规，降低 Integrator 返工率。

---

## 9. 验证屏障契约（CL-BAR-01）

本章定义 `CL-B0`..`CL-B4` 五个屏障。所有验证步骤的命令模板、参数、判读规则和资产保护流程统一定义在 §10 `CL-VAL-01`（本章只按 §10 的步骤编号引用，不复述命令参数细节）。

### 9.1 屏障总览与串行/并行属性

| 屏障 | 名称 | 何时必须到达 | 是否启动 Unity | 谁执行 | 是否可并行子 Lane 各自跑 |
|---|---|---|---|---|---|
| `CL-B0` | 基线与契约签收屏障 | 任何代码/CMake 改动之前 | 是（采集 EditMode 基线，若基线证据在有效期内可引用并核对哈希） | Integrator | 否（只读审计可并行） |
| `CL-B1` | 接口、骨架与工具冻结屏障 | Wave 1 完成时 | 否（必要时只做不安装的离线构建） | Integrator | 否 |
| `CL-B2` | 波次离线质量门 | Wave 1/2/3/4 每个合并单元合入主工作区后 | **否** | Integrator（子代理可在自有 `-B` 目录预跑同样项目） | **可以**（不同子代理用各自独立 `-B` 目录并行预跑；正式 `CL-B2` 由 Integrator 在干净合并目录跑一次） |
| `CL-B3` | Unity 行为等价与生命周期门 | Wave 2 首次 Native 拆分合入后、Wave 3 接线后、Wave 4 删孤儿后 | **是** | Integrator 独占 | **不可以**（Unity 单实例工程锁 + `x86_64` 部署互斥） |
| `CL-B4` | 终验与证据封存屏障 | 全部批准范围工作完成、申请 Owner 验收前 | **是**（含可选 Player） | Integrator | 否 |

### 9.2 `CL-B0`（基线与契约签收屏障）

- **进入条件**：
  - Owner 已阅读本文与 `HANDOFF.md`，对本文件设计契约给出开工许可；
  - §12 中标记为“阻塞 Wave 1/2”的 `D-CL-*` 已裁决并记录到 HANDOFF（未裁决的非阻塞项可以留着，但对应 Wave 4 任务不得提前动工）；
  - 已确认当前工作区源码与本文实测事实一致；若发车前代码已变化，由 Integrator 更新本文对应实测字段并重新核对审计事实。
- **执行步骤**：`V-ASSET`（pre-run 快照与保护文件清单）→ 环境探测（Unity 版本与路径、MSVC/CMake 版本、Python 版本、`clang-format`/`clang-tidy` 可用性、Streamline 头在 `/permissive-` 与严格开关下的最小 TU 编译验证）→ `V-BUILD`（统一 CMake 目录）→ `V-CTEST` → `V-PE`（基线导出集合与 SHA256）→ `V-EM`（非 Explicit EditMode 全量基线口径，收集既有失败测试全名集合；若需要 PlayMode 基线，再同口径执行 `V-PM`）→ `V-ASSET`（post-run 恢复与 sha256 复核）。
- **出口判据**：
  1. 统一 CMake 构建目录**同时**成功生成两个部署 DLL（`GlxDLSSRR.dll`、`GlxDLSSRREditorHost.dll`）和全部离线 C++ 测试可执行文件，CTest 100% 通过（当前基线 15/15；若后续调整测试注册，以基线记录的测试集合 100% 通过为准）。
  2. PE 导出基线快照落盘（当前基线 `GlxDLSSRR.dll` = 66 导出，`GlxDLSSRREditorHost.dll` = 67 导出，以实测复核数为准）。
  3. 静态基线测量落盘（此时尚未进入 Wave 1，**不要求 `check_dialect.py` 已存在**）：统计并记录 3 个 `#include "*.cpp"` 源文件及其行号、`GlxDLSSRR.cpp`（4352 行）/`GlxDLSSSR.cpp`（1682 行）行数与导出函数行号清单、以及各源文件初版 `grandfather` 候选规模测量（方言 checker 本身及其正反例自测、初始 strict/grandfather 清单落盘统一在 `CL-B1` 验收，见 §9.3）。
  4. EditMode 基线 XML 判读满足 `CL-VAL-01` 的 XML 新鲜度与收尾校验，已知失败测试集合已导出为机器可读列表（`baseline_editmode_failures.json`），供后续 `CL-B3`/`CL-B4` 做集合差比较。
  5. 保护资产跑前/跑后 sha256 一致；基线证据已写入**非 Temp 外置根**（见 `CL-VAL-01`）并在 `HANDOFF.md` 建立索引链接。
- **未通过处理**：基线构建或 CTest 不过，说明起点不干净——先停下清理/对齐环境（例如关掉占用 DLL 的残留 Unity 进程前必须先确认它是不是用户正在用的会话并征求 Owner 同意），禁止在基线未过的状态下开始改代码。

### 9.3 `CL-B1`（接口、骨架与工具冻结屏障）

- **进入条件**：Wave 0 骨架、目录 `.meta`、`dialect.toml`、Wave 1 三个并行 Lane 的交付均通过文件所有权核对（`owned_files` 无越界、`CMakeLists.txt` 只有 Lane W1-NativeBuild 改过）。
- **执行步骤**：`V-DIALECT` → `V-BUILD` → `V-CTEST` → `V-PE`（`.def` 机制接入后首测）→ 工具自测（PE diff 工具、方言 checker 正反例、所有权检查脚本、资产快照恢复脚本在临时沙箱里的自测）→ 接口冻结哈希计算。
- **出口判据**：
  1. `.def` 生效后两个 DLL 的 PE 导出集合与 `CL-B0` 基线**完全一致**（Wave 1 预期差集为空；若 Owner 批准在 Wave 1 调整某导出，差集必须精确等于批准的差集文件）。
  2. `V-BUILD` / `V-CTEST` 全过；方言 checker 正反例自测全过（注入 `throw` 样本必报 `1`，干净样本必报 `0`）。
  3. `DlssCameraFramePlan`（`CL-ROUTE-01`）、`DlssBypassMask`（`CL-BYP-01`）、格式表 schema（`CL-FMT-01`）的公开字段与枚举已冻结；把冻结接口文件的 SHA256 写入 `ownership` 清单并记录到 HANDOFF 当前执行状态区。
  4. `RuntimeW1Tests.cs` 若在本波被改造为读取数据驱动清单，已通过其现有非 Explicit 测试验证；否则保持原样留待 Wave 4。

### 9.4 `CL-B2`（波次离线质量门）

- **进入条件**：某一合并单元（一个 Lane 或一个纯搬移切片）已应用到主工作区（或待审 patch 已应用），文件所有权核对通过，`interface_freeze_sha256` 未变。
- **执行步骤**：`V-DIALECT` → 纯搬移审计（仅纯搬移切片）→ `V-BUILD`（主工作区干净合并构建目录）→ `V-CTEST` → `V-PE`。
- **出口判据**（机器判读，不接受口头“应该没影响”）：
  1. 编译 0 error；strict 文件 `/WX` 开启（若启用）且无新增 warning 违规。
  2. `V-DIALECT` 退出码 `0`；`dialect.toml` 的 `[[grandfather]]` 条目集合与上一通过屏障相比**无新增项**（纯搬移新建文件若来自 grandfather 源块且尚未清理，只能继承原 grandfather 配额——即拆分后旧文件 grandfather 条目移除、新文件条目加入时，按**对应关系映射表**核对总祖父代码行数不增加，防止借拆分洗白新写代码）。
  3. `V-CTEST` 全过（当前 15/15，或后续批准增加的测试全部通过）。
  4. `V-PE` 导出集合与当前批准导出白名单文件**完全相等**（集合差 `only_in_dll == 0` 且 `only_in_allowlist == 0`）。纯搬移切片额外要求 `exports_added = []`、`exports_removed = []`。
  5. 纯搬移切片审计通过：被移动函数/类的可执行语句序列与原文一致（允许 namespace 前缀、include、`static` 改普通内部链接声明、统一格式化空白差异；禁止夹带判断条件/顺序/日志级别/锁范围变化）。
- **说明**：`CL-B2` 通过后**不等于**可以宣称 Unity 行为等价，只说明离线 C++ 与 ABI 边界完好。

### 9.5 `CL-B3`（Unity 行为等价与生命周期门）

- **进入条件**：对应合并单元 `CL-B2` 已通过；已检查当前没有其它 Unity Editor 进程打开同一 `Custom_HDRP` 工程（若有，**不得直接 kill 用户正在用的 Editor**：先通过 Owner 协调关闭，或按 Owner 批准把工程 rsync/复制到独立临时副本跑验证并在证据里注明副本路径与源哈希）。
- **执行步骤**（严格顺序）：`V-ASSET`（pre-run）→ `V-INSTALL`（部署新 DLL 到 `x86_64`，先备份当前已安装 DLL 到证据目录 `prev-installed/`）→ `V-EM`（定向回归类 + 非 Explicit EditMode 集）→ `V-PM`（非 Explicit 且非正式预算受限的 PlayMode 集，或按 `D-CL` 批准范围）→ `V-DR`（跨域重载退役接续与孤儿预约恢复验证，含 `SrHostSubmissionTests.UnresolvedStreamlineOwnershipSurvivesActualEditorDomainReload` 与 `RrRetirementRecoveryTests`）→ `V-GFX`（图形化 Game View 本地验收：进出 Play 周期、active resize、退役 fence 收口）→ `V-ASSET`（post-run 快照恢复与 `git status` 审计）。
- **出口判据**：
  1. 定向测试类 100% 通过（`total > 0` 且 `failed == 0` 且 `skipped == 0` 或 skip 项均为契约明示跳过）；非 Explicit 全量集的新增失败集合为空（`actual_failures - baseline_failures == ∅`）。若某个原本在基线里失败的测试现在通过了，不判错，但必须在报告中注明并更新后续基线说明（不得反向把基线 FAIL 洗白成 PASS 用于 RR 正式验收）。
  2. 所有参与验证的 XML 均满足新鲜度（mtime ≥ 命令启动时刻）与 `</test-run>` 收尾标记检查；进程退出码与 XML 同时记录（注意 Unity 某些失败场景退出码非 0 但 XML 齐全，按 XML 统计判读并解释退出码）。
  3. 图形化验收结果文件存在、完整且判定字段为成功（`LocalPass` 口径；驱动为临时 `-executeMethod` 脚本，其成功字段定义与驱动 SHA256 须写入本轮 `manifest.json`）且 `exitCode == 0`，验收覆盖进出 Play ≥2 周期、目标功能 RR 有真实帧产出（帧回执/计数非 0）、资源租约/retirement fence 收口无残留异常日志，临时驱动 `.cs`/`.meta` 已清理。
  4. 跨域域重载用例通过，且验证后 `SessionState` 隔离键未残留在污染其它测试的状态（`RrRetirementRecoveryTests` 自带 SetUp/TearDown 保护）。
  5. `V-ASSET` 复核保护资产 sha256 全部恢复为 pre-run 值；`git status --porcelain` 与 pre-run 快照相比**只新增本波预期源码/测试文件变化**，没有场景、画质资产、GraphicsSettings/QualitySettings 或字体图集残留脏改动。
  6. 证据目录位于非 Temp 外置根（§10.1），`HANDOFF.md` 已追加本轮证据链接与结果（只写状态与链接，不新造契约阈值）。

### 9.6 `CL-B4`（终验与证据封存屏障）

- **进入条件**：Owner 批准的本次清理范围全部完成并过了各自 `CL-B2`/`CL-B3`；`D-CL` 中批准在 Wave 4 删除的项目已全部落实且 `CL-B3` 通过；未做的项已在 HANDOFF 明确标为 Owner 暂缓。
- **执行步骤**：
  1. 从零配置**全新**干净 CMake 目录跑 `V-BUILD` + `V-CTEST` + `V-DIALECT` + `V-PE`（证明不依赖增量缓存或过期 obj）。
  2. 在最终安装到 `x86_64` 的新 DLL 上完整重跑一遍 `CL-B3` 全套（不允许用 Wave 2 的旧 Unity 证据冒充最终代码的验收证据）。
  3. 若 `D-CL` 批准范围包含 Windows Player：执行 `V-PLAYER`（非 Development 构建，核对 Player 下 RR 宿主 `GetSwapChain()` 路径与 SR AfterSceneLoad 自动启动路径；SR 结果单独标注 `SR-FAIL-01` 偏离与本轮实跑观察到的真实状态）。
  4. 审计：`git diff -- PLAN/02 PLAN/03 chat` 为空（`chat/` 指本目录 `chat/`）；`PLAN/02` 与 `PLAN/03` 目录 0 改动；方言 strict/grandfather 统计表生成；导出变化总账与 `D-CL` 批准清单逐项对账（批准删的已删、未批准删的一个没少）。
  5. `V-SEAL`：生成 `manifest.json` 与 `SHA256SUMS.txt`，并在 `HANDOFF.md` 写入终验证据链接、剩余已知限制与阻塞项三态分层（已证通过 / 证据不足待核对 / 正式 FAIL）。
- **出口判据**：上述全部通过，且 `HANDOFF.md` 内容与本节判据一致、未把 `SR-FAIL-01` 或历史水印 FAIL 写成通过；随后按 `CL-GIT-01` **停下等 Owner 决定是否验收与提交**。

### 9.7 停线、熔断与回滚规则（跨所有屏障通用）

1. **两次失败停线**：同一合并单元在同一屏障连续失败 **2 次**（无论是否同一原因），立即停止“再让 agent 改改看”的循环。将该合并单元标记为 `halted`，输出失败步骤编号、日志尾部关键错误、可能根因分类，回滚该合并单元的改动（用发车字节备份恢复本次被修改的已跟踪文件、把本次新建文件移入隔离目录），保证主工作区回到本合并单元发车前的可编译状态。后续重启必须由 Integrator 写出修订后的根因分析与更小切片方案。
2. **关键不变量熔断**：任何测试或实跑出现以下现象之一，立即熔断当前整个 Wave（即使其它 Lane 已离线自测通过也不合并）：
   - RR/SR 会话退役卡死、跨域重载后 `Begin` 永久返回 null、未知交接被取消或重发（违反 `C-LIFE-01`/`CL-RET-01`）；
   - Player 或 Editor 进入 Play 后 RR 无法启动、持续黑屏/闪屏，或 render thread 崩溃/死锁；
   - 子代理越界修改了 `ProjectSettings`、场景、上游 `PLAN/02`/`03` 且无法确认字节级无损还原。
   熔断后恢复顺序：先恢复保护资产与已安装 DLL（必要时回滚到 `prev-installed/` 或重新构建基线 DLL 安装），再恢复代码。
3. **禁止跳步**：没有 `CL-B0` 基线不得进 `CL-B1`；没有 `CL-B2` 离线门通过不得进 `CL-B3` 装 DLL 跑 Unity；不得在 `CL-B3` 失败后继续把下一波代码叠加上去“一起碰碰运气”。

---

## 10. 验证与证据契约（CL-VAL-01）

本章是验证命令与判读规则的唯一定义点。`HANDOFF.md` 只引用 `V-*` 步骤编号和本章契约 ID，不在另一处维护第二份参数表。

### 10.1 固定路径、环境变量与工具解析

| 名称 | 值 / 解析规则 |
|---|---|
| 仓库根 `REPO_ROOT` | `E:/GitHub/Glx.Custom_HDRP` |
| Unity 工程根 `PROJ_ROOT` | `E:/GitHub/Glx.Custom_HDRP/Custom_HDRP` |
| Native CMake 源目录 `NATIVE_SRC` | `E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native` |
| Unity 可执行文件 `UNITY_EXE` | `D:/Program Files/Unity/Hub/Editor/2022.3.62f1/Editor/Unity.exe`（已实测存在，版本 `2022.3.62f1`） |
| CMake / CTest | Git Bash 默认 PATH **没有** `cmake`（实测 `cmake: command not found`）。统一使用 VS2022 自带绝对路径：`CMAKE_EXE="C:/Program Files/Microsoft Visual Studio/2022/Community/Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe"`，`CTEST_EXE="C:/Program Files/Microsoft Visual Studio/2022/Community/Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/ctest.exe"`（脚本中写绝对路径，避免依赖用户 PATH） |
| Streamline include `STREAMLINE_INCLUDE_DIR` | `E:/GitHub/Streamline/include`（CMakeLists 内有逐文件 SHA256 硬校验，不符直接 FATAL_ERROR，符合 `C-ENV-01`） |
| Unity PluginAPI `UNITY_PLUGIN_API_DIR` | `D:/Program Files/Unity/Hub/Editor/2022.3.62f1/Editor/Data/PluginAPI`（须含 `IUnityGraphicsD3D12.h`） |
| Native 构建目录约定 | **一律在仓库外**（CMakeLists 行 45–51 已硬编码拒绝 in-tree `-B`，报 `Use an external -B directory outside the worktree`）：路径不含中文与空格，如 `C:/Users/Gaolingxiang/AppData/Local/Temp/glx-cl-build-<lane-or-main>`。注意 Temp 仅适合放构建缓存，**不适合放终验证据** |
| 证据根目录 `EVID_ROOT` | 外置非 Temp：`E:/DLSSRR-Evidence/04-Plugin-Clean/<Barrier>-<TaskOrLabel>/Run-<NN>`（与现有 `E:/DLSSRR-Evidence`、`E:/DLSSSR-Evidence` 同级惯例一致；原始大文件全部写外置目录，**不提交进 Git**；`HANDOFF.md` 用 `file:///` 绝对路径链接引用并登记 `SHA256SUMS.txt`） |
| 工作控制目录 `GLX_CL_WORKDIR` | 仓库外临时控制目录（放发车快照、ownership JSON、lane 报告 JSON）：如 `C:/Users/Gaolingxiang/AppData/Local/Temp/glx-cl-work`。每轮终验需要长期保留的快照哈希表复制一份到对应 `EVID_ROOT` |

### 10.2 步骤定义与机器判读规则

#### `V-ASSET`（保护资产字节快照与恢复）

- **保护清单（所有 Unity 运行与 Player 构建前后必须核对）**：
  - 当前已知用户脏/易回写配置：`Custom_HDRP/ProjectSettings/GraphicsSettings.asset`（当前 HEAD 与工作副本去 CR 后内容一致，仅 CRLF 行尾差异）、`Custom_HDRP/ProjectSettings/QualitySettings.asset`、`Custom_HDRP/ProjectSettings/ProjectSettings.asset`、`Custom_HDRP/ProjectSettings/EditorBuildSettings.asset`。
  - 验收驱动会加载/改动的场景与管线资产：`Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2.unity` 与其引用的管线资产 `Custom_HDRP/Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset`、`Custom_HDRP/Assets/Art/ClassicSponza/Settings/HDRP/HDRP High Fidelity.asset` 等 Quality 管线资产（原 `Assets/Plugins/Glx.DLSSRR/Config/SponzaRREnabledPipeline.asset`、`SponzaCamera1SignedProfile.asset` 已不存在，`Config/` 目录已无）。
  - 已核实的 6 文件封存基线集（当前磁盘字节与封存 manifest 哈希一致；**但恢复源永远用跑前新鲜字节备份，绝不把旧哈希写死成恢复目标**——哈希只用于发车前判断“是否偏离封存基线”）：`Custom_HDRP/ProjectSettings/ProjectSettings.asset`、`Custom_HDRP/ProjectSettings/QualitySettings.asset`、`Custom_HDRP/Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset`、`Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2.unity`、`Custom_HDRP/Assets/HDRPDefaultResources/HDRenderPipelineGlobalSettings.asset`、`Custom_HDRP/Assets/Art/ClassicSponza/Settings/HDRP/HDRP High Fidelity.asset`（以上 6 条路径已于 2026-12-29 `find` 实测存在）。
  - 同名易混 Volume Profile（仓库内有两个 `Scene Settings Profile - Day.asset`，都纳入保护清单）：`Custom_HDRP/Assets/Art/ClassicSponza/Profiles/Scene Settings Profile - Day.asset` 与 `Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2/Scene Settings Profile - Day.asset`。发车脚本启动时把上述全部文件写入 `protected-assets.txt` 并逐个检查文件存在（缺任一文件立即报错），运行前后做全量字节备份 + sha256 对照。
  - 批处理测试已知副作用资产：`QualitySettings.asset`，以及运行 GraphicsDebug 测试时会动态补字形而改写的 `NotoSansSC-Regular SDF` 字体图集资产（若本轮测试过滤器包含 GraphicsDebug 测试则几乎必现）。
- **快照规则（字节级，禁止裸 `git checkout`）**：
  1. 跑前对保护清单每个文件执行：记录 `git status --porcelain -- <path>`（区分“跑前就已脏”与“跑前干净”）、记录文件字节 `SHA256`、复制完整文件字节到 `GLX_CL_WORKDIR/snapshots/<run-id>/<原相对路径>`，并在 `GraphicsSettings.asset` 这类 CRLF 文件旁同时记录去 CR 后的文本 SHA256 便于诊断。
  2. 跑后逐一比对当前文件 sha256 与跑前 sha256：相等 → 不动；不相等 → **一律用跑前字节备份覆盖恢复**（无论它跑前是干净还是用户本来就脏，都精确还原到跑前状态），恢复后复核 sha256 与跑前完全一致。
  3. **禁止**对 `GraphicsSettings.asset`、`QualitySettings.asset` 或任何用户跑前脏文件执行 `git checkout --` / `git restore`（那会把 CRLF 或用户的未提交修改冲掉）。也禁止因为“恢复保护资产”而清理整目录 untracked 文件。
  4. 检查整个 `git status --porcelain`：对比跑前记录的脏文件清单，若出现跑前没有的 `.unity` / `.asset` / `ProjectSettings/*` 修改，先从备份恢复并在 manifest 中记录 `unity_side_effect_files_restored` 列表。

#### `V-BUILD`（统一 CMake 构建）

统一构建目录**必须**在同一个 `-B` 下同时构建出两个部署 DLL 与全部离线 C++ 测试目标，杜绝过去“目录 A 有 CTest 但没 Editor DLL（`MSB1009`）”与“目录 B 有两 DLL 但没注册 CTest（`No tests were found`）”的分裂。

统一配置参数集（基于当前 `Native/CMakeLists.txt` 实测选项）：

```bash
CMAKE_EXE="C:/Program Files/Microsoft Visual Studio/2022/Community/Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe"
CTEST_EXE="C:/Program Files/Microsoft Visual Studio/2022/Community/Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/ctest.exe"
BUILD_DIR="C:/Users/Gaolingxiang/AppData/Local/Temp/glx-cl-build-main"   # Integrator 正式门用；子代理换成各自 lane 目录
"$CMAKE_EXE" -S "E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native" \
  -B "$BUILD_DIR" -G "Visual Studio 17 2022" -A x64 \
  -DSTREAMLINE_INCLUDE_DIR="E:/GitHub/Streamline/include" \
  -DUNITY_PLUGIN_API_DIR="D:/Program Files/Unity/Hub/Editor/2022.3.62f1/Editor/Data/PluginAPI"
"$CMAKE_EXE" --build "$BUILD_DIR" --config Release
```

判读与已知输出说明：
- 期望产物（`Release/` 下）：`GlxDLSSRR.dll`（target `Glx.DLSSRR.Native`，源 `GlxDLSSRR.cpp`/`GlxDLSSSR.cpp`/`PlayerHostPresent.cpp`，宏 `GLX_RR_UNITY_HOST` + `GLX_SR_HOST`）、`GlxDLSSRREditorHost.dll`（带 `EditorHostPresent.cpp`，宏 `GLX_RR_UNITY_HOST` + `GLX_RR_EDITOR_HOST` + `GLX_SR_HOST` + `GLX_SR_EXPORTS`）、`GlxSRB1Tests.exe`、`GlxPresentSelectorTests.exe`、`GlxRRN2Tests.exe`、`GlxRRN3Tests.exe`。`Native/CMakeLists.txt` 已无任何 `option()`，上列全部 target 无条件构建并注册 15 项 CTest。
- 已知无害警告：`MSB8064`（`generate.stamp.rule` 大小写路径差导致的增量 stamp 提示）在 Windows 大小写不敏感文件系统上可出现，只要后续编译与链接步骤完成、退出码 `0`，判通过；但**严禁**把 `error MSB...` 当警告放过。
- **当前基线构建事实**：Release 外部目录 CTest **15/15**（含 `PresentSelectorOffline`）且双 DLL 安装 SHA256 与重建匹配；当前部署 DLL 实测导出为 Player **66** / Editor **67**（构成见 §3.4.1）。`Native/CMakeLists.txt` 不含 `-DGLX_RR_BUILD_*` 或探针类构建开关，命令中不传这些参数。注意 `GlxSRB1Tests` 链接的是带 `GLX_SR_HOST` 的 `Glx.DLSSRR.Native`（测试“无 Unity Device/Present 环境下真宿主的 fail-closed 拒绝”路径）；若希望额外覆盖纯 `#else` stub 编译路径，应新增独立测试可执行目标（单独编译一份不定义 `GLX_SR_HOST` 的 `GlxDLSSSR.cpp`）而不是减少现有 CTest。
- `GlxRRN2Tests` 现与其它离线测试一样无条件构建并注册为 `N2Offline`（`GlxRRN2Tests.cpp` 同样 `#include GlxDLSSRR.cpp`，拆分时必须同步保证它能继续编译，见 §4.3 解耦方案）。

#### `V-CTEST`（离线 CTest）

```bash
"$CTEST_EXE" --test-dir "$BUILD_DIR" -C Release --output-on-failure
```

- 判读：退出码 `0`，输出 `100% tests passed, 0 tests failed out of N`，其中 `N` 等于当前批准测试注册数（当前基线 `N = 15`，即 `Native/CMakeLists.txt` 的 15 条 `add_test`；若 Wave 2 按 §4.4.2 规则 2 新增“无 `GLX_SR_HOST` 纯 fail-closed stub”独立 CTest 目标或其它获批测试，则 `N` 单调增加，`N` 的新值写入当波 `HANDOFF.md` 执行记录）。**禁止**减少 `N` 来凑全过（不得通过删 `add_test` 或重新引入构建选项把 CTest 减回更少条目再宣称全过）。**禁止**出现 `No tests were found` 却算通过（空测试是构建配置错误的信号）。

#### `V-DIALECT`（方言与格式机器检查）

```bash
python "E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native/tools/check_dialect.py" \
  --config "E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native/dialect.toml" \
  --json-out "<EVID_DIR>/dialect-report.json"
```

- 判读：退出码 `0`；JSON 中 `violations` 为空数组；`grandfather_count` 不超过上一批准基线（或按 `CL-B2` 的纯搬移映射配额核对）。若环境有 `clang-format`：对 strict 文件运行 `clang-format --dry-run --Werror`（结果记入 manifest；格式差异不作为首次纯搬移门失败项，单独批次格式化）。

#### `V-PE`（PE 导出白名单、SHA256 与 DLL 信息核验）

- 工具：通过 VS2022 `vcvars64.bat`（`C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat`）环境执行 `dumpbin /exports <dll>`，或 Python `pefile` 解析导出表；封装在 `Native/tools/pe_exports.py`，输出规范化 JSON：`{"dll": "...", "exports": ["UnityPluginLoad", ...], "count": N, "sha256": "...", "machine": "x64"}`。
- 说明：PE 文件含链接时间戳，两次独立构建的 `SHA256` 不同是正常现象（实测统一构建产物 sha256 与当前部署 `01a8569b...`/`34e8c558...` 不同但导出集合逐项一致）。因此 `V-PE` 判断 ABI/导出等价用**导出符号集合比较**，SHA256 只用于追踪“哪一份二进制被部署/封存”。
- 比对规则：用 Python 集合比较当前导出与目标白名单（或 `CL-B0` 基线导出列表）：`only_in_dll`（未批准的意外导出）与 `only_in_allowlist`（被误删/拼错的应有导出）**两个集合必须都为空**。同时核对 DLL 机器类型为 x64、无 `0` 字节导出数。纯搬移切片额外断言导出集合哈希与基线相等。
- 可选 ABI smoke（不启动 Unity）：用 Python `ctypes.CDLL` 在**独立子进程**中加载构建目录 DLL，调用只读无副作用导出（如版本/状态查询或 `glx_rr_editor_host_retirement_snapshot_v1` 传错误 size 验证返回 `InvalidArg`）确认导出可解析且基本 ABI 未破坏；带 D3D12/SL 副作用的函数不在此 smoke 里乱调。

#### `V-INSTALL`（部署 DLL 到 Unity 插件目录）

1. 前置：确认无进程锁定 `Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRR.dll` 与 `GlxDLSSRREditorHost.dll`（检查占用 Editor；若被运行中的 Unity 锁住导致拷贝失败 `ERROR_SHARING_VIOLATION`，停止并协调关闭，**不得强行 taskkill 用户 Editor 进程**，除非是 Integrator 自己刚启动且卡死超时的批处理进程）。
2. 先把当前 `x86_64/GlxDLSSRR.dll` 与 `GlxDLSSRREditorHost.dll` 复制备份到 `<EVID_DIR>/prev-installed/` 并记录 SHA256。
3. 复制 `$BUILD_DIR/Release/GlxDLSSRR.dll` → `Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRR.dll`，复制 `$BUILD_DIR/Release/GlxDLSSRREditorHost.dll` → `.../GlxDLSSRREditorHost.dll`（两 DLL 同步安装，防止一边新 ABI 行为一边旧结构而另一 DLL 与其交叉调用；当前两 DLL 均导出大量同名 `glx_*` 符号，C# 按 `DllImport` 库名显式加载，必须保证两份都是同一轮构建产物）。
4. **不动 `.meta`**：只覆盖 DLL 二进制字节，保留 `.meta` 的 GUID 与导入设置（禁止重命名/重建 DLL 文件导致 `.meta` 被 Unity 重新生成新 GUID）。
5. 安装后立刻重新计算 `x86_64/` 下两 DLL 的 SHA256 并与 `$BUILD_DIR/Release/` 源文件比对一致，把哈希写入证据 manifest。

#### `V-EM` / `V-PM`（Unity 批处理 EditMode / PlayMode 测试）

标准命令模板（每个测试轮次使用**全新文件名**，绝不复用上一轮结果路径）：

```bash
RUN_ID="<YYYYMMDD-HHMMSS>-<label>"
OUT_DIR="$EVID_ROOT/<suite>"; mkdir -p "$OUT_DIR"
# 记录本轮启动 epoch（用于 XML mtime 新鲜度比对）
START_EPOCH=$(date +%s)
"$UNITY_EXE" -batchmode -force-d3d12 \
  -projectPath "E:/GitHub/Glx.Custom_HDRP/Custom_HDRP" \
  -runTests -testPlatform EditMode \
  -testFilter "<过滤器：见下方规则>" \
  -testResults "$OUT_DIR/Results-$RUN_ID.xml" \
  -logFile "$OUT_DIR/Editor-$RUN_ID.log"
EXIT_CODE=$?
END_EPOCH=$(date +%s)
```

注意（踩坑验证规则，必须全部写进判读脚本）：
1. **图形 API 参数**：RR/SR D3D12 相关测试需要 D3D12 设备时，**去掉 `-nographics`** 并显式加 `-force-d3d12`（批处理 `-batchmode` 保留以退出与跑 Test Runner，但不能 `-nographics` 否则 D3D12 设备为空导致环境性失败）。纯托管布局/单元测试可用 `-batchmode`（不加 `-nographics` 更接近 Editor 实态，统一默认**不加 `-nographics`，显式加 `-force-d3d12`**）。基线与后续轮使用同一参数，保证可比。
2. **XML 新鲜度与完整性双条件**（缺一不可）：
   - XML 文件存在，且修改时间 `mtime_epoch >= START_EPOCH`（避免编译/AssetDatabase Refresh 期间读到上一轮同名旧 XML 显示“全通过”的已知坑）；同时检查 XML 根 `start-time` / 内容合理。
   - XML 文本末尾包含闭合标签 `</test-run>`。
   两者任一不满足 → 本轮判 `infra-invalid`（看 `-logFile` 尾部判断卡在编译、域重载还是崩溃，不当作测试通过也不直接算代码逻辑 FAIL）。
3. **统计口径**：解析 `<test-run>` 的 `total`、`passed`、`failed`、`skipped` 属性；要求 `total == passed + failed + skipped` 且 `total > 0`（过滤器拼错导致 `total == 0` 判失败/过滤错误，绝不当作通过）。提取所有 `<test-case result="Failed">` 的 `fullname` 排序成集合。
4. **基线差集比较**（`CL-B3`/`CL-B4` 非 Explicit 全量回归用）：
   - 定向回归类（如 `Glx.DLSSRR.Tests.EditMode.RrRetirementRecoveryTests`）：要求 `failed == 0` 且 `total` 等于该类当前测试数（基线 `RrRetirementRecoveryTests` 为 5 个）。
   - 非 Explicit 全量 EditMode 集：要求 `actual_failed_fullnames ⊆ baseline_failed_fullnames`（新增失败集合为空）。若发现新增失败，逐个列出 `fullname`、失败消息首行和对应 diff 文件，按 `CL-BAR-01` 停线规则处理。
   - **当前基线已实测全量 EditMode 口径**（2026-12-31 10:02:51Z，命令 `-batchmode -force-d3d12 -runTests -testPlatform EditMode` 不带 `-nographics`/`-quit`/`-testFilter`，证据见 `PLAN/10-DLSS_RR_EditorFeature_01` 的 `EditMode_final.xml`）：`total="598" passed="591" failed="1" skipped="6"`。基线 `baseline_failed_fullnames` 恰为以下一项：
     1. `UnityEngine.Rendering.HighDefinition.Tests.HDCameraTests.TestCameraRelativeRendering`（HDRP 包 `Tests/Editor/HDCameraTests.cs:16`，批处理 EditMode 下 `HDCameraTests` 夹具的管线未初始化导致 `HDCamera.cs:1136` 空引用，属既有环境性基线失败——**清理任务不擅自修它**，只要求不新增失败、不退化其它 590 项）。
     任何 `passed` 下降或新增 `failed` 即不通过差集门。若后续清理经 Owner `D-CL` 裁决顺带修复该基线失败，必须单独 commit 并同步把基线失败集合缩容，不允许混入纯搬移 commit。
5. **过滤器防 Explicit 污染**：Unity 的 `testFilter` 若按 namespace 通配匹配或 `-testFilter` 指定类名，**被显式点名的 `[Explicit]` 测试会执行**；不带 `-testFilter` 的全量 `-runTests` 通常跳过 `[Explicit]`，但使用 `-testFilter "Glx.DLSSRR"` 这类宽泛子串过滤时可能把 `[Explicit]` 用例拉进来。当前仓库插件 `[Explicit]` 用例共 5 个，登记如下：`SrB1Tests.ColdNativeAbiRejectsWithoutIssuingSessionViewportOrTicket`、`SrHostSubmissionTests.UnresolvedStreamlineOwnershipSurvivesActualEditorDomainReload`、`SrHostSubmissionTests.MarshalledFrameReachesColdNativeWithoutIssuingATicket`、`RuntimeW1Tests.UserStopWhilePausedRetiresRrAcrossTwoPlaySessions`、`CameraRegressionTests.PresentSwitchPreservesClassicPixelsWithoutAdmittedHost`。因此：
   - 全量非 Explicit 回归：**不传 `-testFilter`**（或传 Unity 测试程序集限定 `-testFilter` 组合前先在 `CL-B0` 用一个小集实测确认 Explicit 被跳过，记录实际运行的 `test-case fullname` 列表中不含已登记的 Explicit 类名清单）。判读脚本显式检查 `actual_run_fullnames` 与仓库登记的所有 `[Explicit]` 测试类全名交集为空——若交集非空，判过滤器配置错误，不将其计入代码回归结论也不消耗其对应设备/会话预算。
   - 定向测试类：`-testFilter` 用**完整命名空间 + 类名**精确指定单个类（如 `Glx.DLSSRR.Tests.EditMode.RrRetirementRecoveryTests`），要跑多个类时优先用 NUnit 精确过滤语法（若 Unity 2022 支持分号分隔则先在 `CL-B0` 实测一次，否则每个定向类单独跑一轮或接受同类精确命名前缀），禁止靠记忆猜分号语法直接跑。
6. **显式测试（Explicit）政策**：上述 5 个 `[Explicit]` 用例分两类——`SrHostSubmissionTests` 两项 SDK-free 隔离用例（需在未加载 Streamline 的独立 Editor/无 Unity 设备的隔离环境运行）与 `SrB1Tests` 一项 SDK-free 用例属于隔离环境夹具；`RuntimeW1Tests.UserStopWhilePausedRetiresRrAcrossTwoPlaySessions`、`CameraRegressionTests.PresentSwitchPreservesClassicPixelsWithoutAdmittedHost` 属于图形化 Play/Optional 夹具（需图形 D3D12 Editor 或独立 Play 会话）。**非 Explicit 全量回归中不主动跑它们**；仅按专题验证（`V-DR` 等）以精确方法全名单独一轮、单独证据目录运行。当前仓库不存在任何探针/见证测试夹具；未来若引入探针测试，走 `CL-PROBE-01` 的完整依赖闭包增删，不留半截。

#### `V-DR`（跨域重载与退役栅栏专项）

- 指定测试类（完整命名空间）：
  - `Glx.DLSSRR.Tests.EditMode.RrRetirementRecoveryTests`（5 项：Resident NGX `DrainingSafe` 允许 RR 重启、RR/SR quarantine 键隔离、孤儿预约 fail-closed 与失败恢复保留预约、已验证恢复清预约并追踪驻留 NGX、native `RetirementSnapshot` ABI 导出校验）；
  - `Glx.DLSSRR.Tests.EditMode.SrHostSubmissionTests.UnresolvedStreamlineOwnershipSurvivesActualEditorDomainReload`（`SrHostSubmissionTests.cs:23`，标注 `[UnityTest, Explicit("Run in a fresh isolated Editor without loading Streamline")]`）：**必须**用精确到方法全名的 `-testFilter` 在全新独立 Editor 进程中单跑（不带 `-nographics`）。已实测它在同一进程刚加载过 Streamline/跑过其它 Native 测试后有顺序敏感性（曾连续 2 次 `Expected: False But was: True` / `DrainingSafe vs Ready`，换全新独立进程后 1/1 通过）。因此若首次失败，必须在**全新未跑过其它插件测试的 Editor 进程**复跑一次并记录两次 XML，不得删断言或放宽判据。
- 判读：100% 通过，且前后日志无未解释的 Streamline 会话泄漏或死锁超时；测试中 `s_ReleaseFrame` 产生的一帧 `DrainingSafe` 冷却属正常契约（轮询等待 `State == Ready` 属测试内部策略，重构时不要把它改成“立即 Ready”破坏冷却语义，见 `CL-RET-01`）。

#### `V-GFX`（图形化 Game View 本地验收，非正式预算会话）

目的：按用户验证习惯，由代理自己重编部署 DLL 后启动**新的图形化 Editor 会话**（不加 `-batchmode`，让真实 Game View / DXGI swapchain 跑起来），用 `-executeMethod` 驱动真实场景验收并自动退出、落盘证据；不要求用户手动重启 Editor 复现。

入口：将本轮验收驱动作为**临时 `.cs` 脚本**暂存到插件 `Editor/` 目录（运行后必须删除 `.cs` 与 `.meta`），驱动从环境变量读取外置证据目录（当前代码认可的 `GLX_RR_TEST_DUMP_DIR`，或驱动自定义变量），在结束时写结果文件并调用 `EditorApplication.Exit`；驱动 `.cs` 与落盘结果的 SHA256 一并封存。仓库中不存在常驻 `DlssRRLocalAcceptance` 驱动或 `GLX_RR_ACCEPTANCE_*` / `GLX_RR_HOST_*` 环境变量。

标准调用模板：

```bash
ACC_DIR="$EVID_ROOT/gfx-$RUN_ID"; mkdir -p "$ACC_DIR"
# 环境变量在启动 Unity 的同一 shell 内 export（或 PowerShell $env: 设置后启动进程）
export GLX_RR_DRED=1                            # 生命周期基线要求 flags & 0x41 == 0x41；须在 UnityPluginLoad 之前设置
export GLX_RR_TEST_DUMP_DIR="$ACC_DIR"          # 驱动输出目录（写外置非 Temp 路径）
# 可选渲染尺寸/模式参数由临时驱动脚本的常量或环境变量控制；命令与 env 必须一并落盘
printf '%s\n' "GLX_RR_DRED=$GLX_RR_DRED" "GLX_RR_TEST_DUMP_DIR=$GLX_RR_TEST_DUMP_DIR" > "$ACC_DIR/Env.txt"
"$UNITY_EXE" \
  -projectPath "E:/GitHub/Glx.Custom_HDRP/Custom_HDRP" \
  -force-d3d12 \
  -executeMethod <临时驱动类>.Start \
  -logFile "$ACC_DIR/Editor.log"
```

判读规则：
- 进程退出码 `0`，且驱动写出的结果文件存在、末尾完整、判定字段为成功（判定字段名由临时驱动定义，写入本轮 `manifest.json`）。
- 日志与结果中确认：进入 Play 后 Editor RR 宿主启动成功、没有 `SR retirement could not be verified` / `the previous Streamline session has not retired` 残留阻断、resize 后输出尺寸正确切换、退役有真实 fence/ACK 收口、无未解释 native crash 或 `d3d12` device removed 错误。反例留痕：未设 `GLX_RR_DRED=1` 时 DRED flags 读回 `0x40` 而失败，属预期诊断信号。
- 驱动默认要求当前加载的 pipeline asset 已带 RR 许可 flag（场景 `Sponza_2.unity` 引用的管线资产）并使用共享用户选项；若驱动临时切换场景/管线资产引用或写 EditorPrefs，必须在结束恢复。`V-ASSET` 必须在它跑完后核对场景与管线资产 sha256 已回到跑前值，并确认临时 `.cs`/`.meta` 已删除、仓库无残留。
- **SR 图形化验收的诚实边界**：目前 SR 真宿主修复后尚未完成 PlayMode/Player 实跑签收（见 [03-HO]）。`V-GFX` 默认验收 **RR 宿主与跨域退役等价性**；是否顺带做 SR 新宿主实跑观察（只记录 SR 首帧日志、`slEvaluateFeature` 外层 `eOk`、是否有抖动/马赛克、经典回退是否干净，判为 `SR-observation-only`）由 `D-CL-12` 决定，**绝不把清理轮的 SR 观察结果写成 03 SR 正式签收**。SR 观察严禁用外层 `eOk` 宣称 `SR-FAIL-01` 关闭。

#### `V-PLAYER`（可选 Windows 非 Development Player 验证）

- 范围：仅在 Owner 批准时执行。Player 构建会回写 `QualitySettings.asset` 与 `ProjectSettings` 行尾（CRLF 变化），因此必须完整执行 `V-ASSET` 字节快照恢复。
- 构建入口（已核实，批处理可用）：`-batchmode -quit -force-d3d12 -buildTarget StandaloneWindows64 -executeMethod Glx.DLSSRR.Editor.GlxDLSSRRWindowsPlayerBuild.BuildBatch`，环境变量 `DLSSRR_BUILD_CONFIG=Release`（输出位置由该脚本读取的配置/环境变量决定，Wave 0 核对脚本源码确认输出目录参数后一律重定向到仓库外目录，如 `E:/Builds/CL-Player-Verify/<run>`，不污染仓库根目录；当前宿主不要求 Development build）。
- 实跑判读：启动 Player 并传入图形环境正常退出参数（若 Player 支持 `-executeMethod` 不适用，用游戏内自动验收组件或命令行参数 `-glxRR*` 隔离测试参数驱动退出），检查 `Player.log`：SR `AfterSceneLoad` 自动启动（若 SR 在测试资产开启）、RR 宿主 `GetSwapChain()` 路径建立与 `presentCommon` 成功、无 D3D12 崩溃、退出恢复干净。结果单独封存，不与 Editor 结果混写。

#### `V-SEAL`（证据封存）

- 在证据目录根生成：
  - `manifest.json`：包含 `run_id`、代码 git `HEAD`、未提交 `git diff` 的 SHA256（把 `git diff` 输出也存成 `worktree.patch` 放入证据目录！这样即使代码未提交也能完整复现当时源码状态）、CMake 完整 `-D` 参数与 `CMakeCache.txt` 副本、`$BUILD_DIR/Release` 两 DLL 的 SHA256 与导出 JSON、测试 XML 列表与各自统计、图形化报告 verdict、保护资产 pre/post sha256 对照与恢复结果、`start_time_utc`/`end_time_utc`。
  - `SHA256SUMS.txt`：对目录内所有证据文件（除 `SHA256SUMS.txt` 自身）计算 SHA256 清单。
- `HANDOFF.md` 证据表只填外置绝对路径链接、一句话说明（区分“证明了什么 / 没证明什么”），符合单一定义与证据索引规范。

### 10.3 正式预算与历史 FAIL 保护（重申 `CL-SCOPE-01`）

- 本地 `V-GFX` 属于 **LocalAcceptance / LocalPass** 口径：它用开发 SDK 与开发授权跑本地生命周期等价性，**不是** 02 `C-VAL-01` 正式画质验收，**不替代** 也不关闭历史 `R5b/D10`、`B2/B3` 因开发版水印导致的 `FAIL`。`HANDOFF.md` 提及历史 FAIL 时必须保留原判定与原因。
- 严禁在 `V-EM`/`V-PM` 中通过宽泛过滤器意外触发正式 B2/B3 取证会话（按 10.2 的 Explicit/正式套件排除清单执行）。任何测试若要求消耗真实 SDK 会话预算，运行前先检查其所属任务契约的预算登记，未登记预算的一律跳过。

### 10.4 Git 提交与检查点纪律（CL-GIT-01）

1. **默认不提交**：本次解耦清理在目标验收（`CL-B4` 通过或 Owner 明确接受当前局部验收范围）完成前，**保持工作区未提交状态**，由代理直接向用户报告代码状态与证据路径，不自作主张 `git commit`，更不 `git push`。
2. **Owner 要求检查点/提交时**：
   - 只暂存本轮明确修改/新建的文件（用精确路径 `git add <file1> <file2> ...`，**禁止 `git add .` 或 `git add -A`**），不碰用户原有的 `GraphicsSettings.asset` 等脏文件，也不碰其它无关改动。
   - **代码与文档分开 commit**：代码/测试/CMake/工具脚本为 `refactor(dlss)` / `chore(dlss)` / `test(dlss)` 等代码提交；`PLAN/04-DLSS_Plugin_Clean/DESIGN.md`、`HANDOFF.md` 为独立 `docs(dlss): ...` 提交。
   - 多个独立问题/独立切片修复时，按问题边界拆成多个独立 commit（例如“导出白名单收口”和“原生纯搬移拆分”分不同 commit；纯搬移与逻辑重构绝不混在同一 commit），commit message 遵循 Conventional Commits（`type(scope): subject`），正文如实写明已过的屏障与尚未通过的验收边界（例如写明 `LocalPass` 而非正式验收 PASS）。
   - 提交前最后跑一遍 `git status` 与 `git diff --cached --stat`，确认 staged 列表不含保护资产与 `.meta` 误改；提交后**不推送**，除非用户明确说“推送/push”。


## 11. 任务分解（WBS：`CL-T-01`..`CL-T-20`）

本节是 `CL-T-NN` 任务单元的唯一定义点（`CL-GOV-01`）。其它章节、子代理任务书与 `HANDOFF.md` 只按任务 ID 引用，不复制任务卡里的文件集；验证判据一律按 ID 引用 `CL-BAR-01`（`CL-B0`..`CL-B4`）、`CL-VAL-01`（`V-*` 步骤）与第 3–6 章契约，不在任务卡里另写一套阈值。Git 提交规则统一服从 `CL-GIT-01`：下文“合并单元”指逻辑独立的交付/审查单元，默认只体现在工作区与 patch 快照中，只有 Owner 明确授权检查点时才按 `CL-GIT-01` 拆 commit。

路径前缀约定（仅为本节书写简短，展开后与第 2 章路径完全一致）：
- `P/` = `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/`
- `H/` = `Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/`
- `HT/` = `Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/Tests/Editor/`
- 新建源文件的 `.meta` 与跨波次 `owned_files` 交接一律按 `CL-PAR-01`（§8.3–8.4）由 Integrator 处理；交接完成后在对应 `ownership_wave<N>.json` 中显式改写 Owner，禁止并发双写。


### 11.1 任务总览与依赖拓扑

| 任务 ID | 名称 | Wave | 执行者 | 前置依赖（任务 / 屏障） | 合并单元粒度 | 必过屏障 | 需 `test_delta_manifest.json` |
|---|---|---|---|---|---|---|---|
| `CL-T-01` | 基线采集与目录骨架预建 | Wave 0 | Integrator（只读审计子代理可并行） | Owner 签收 DESIGN + 批准开工；阻塞 Wave 1 的 `D-CL-*` 裁决 | 纯准备单元（无运行时逻辑改动） | `CL-B0` | 否（只产基线 `baseline_editmode_failures.json`） |
| `CL-T-02` | CMake 统一预设、`.def` 导出接线与 PE/所有权工具 | Wave 1 | Lane `W1-NativeBuild` | `CL-T-01`（`CL-B0` 通过） | 工具/构建合并单元 | `CL-B2`、`CL-B1` | 否 |
| `CL-T-03` | `dialect.toml` 定稿、方言检查器与 `.clang-format` | Wave 1 | Lane `W1-Dialect` | `CL-T-01`（`CL-B0` 通过，`D-CL-09` 已裁决） | 工具合并单元 | `CL-B2`、`CL-B1` | 否 |
| `CL-T-04` | ABI 布局自检、P/Invoke 集中化守护测试与格式表生成器 | Wave 1 | Lane `W1-AbiCheck` | `CL-T-01`（`CL-B0` 通过） | 测试/生成器合并单元 | `CL-B2`、`CL-B1` | 是（记录新增非 Explicit 测试） |
| `CL-T-05` | Native 纯搬移解耦（RR → SR → Present 桥） | Wave 2 | Lane `N-Split`（内部严格顺序切片） | `CL-T-02`、`CL-T-03`、`CL-T-04`（`CL-B1` 通过） | 每刀纯搬移一个合并单元（见 §4.3.3） | 每片 `CL-B2`；全合入后 `CL-B3` | 否（不改测试增删） |
| `CL-T-06` | 托管 P/Invoke 收口与协调器/曝光接线 | Wave 2 | Lane `M-Bridge` | `CL-T-01`（骨架）；合入前与 `CL-T-05` 过 `CL-B1` 接口核对 | 按文件域分 2–3 个逻辑合并单元（见卡） | 每单元 `CL-B2`；全合入后 `CL-B3` | 是（若改动非 Explicit 测试可见性/新增测试） |
| `CL-T-07` | 帧路由计划与 Bypass 掩码实现、格式表代码生成接入 | Wave 2 | Lane `H-Types` | `CL-T-01`（骨架）；生成器依赖 `CL-T-04` 冻结（`CL-B1`） | 类型实现 + 生成产物合并单元 | `CL-B2`、Wave 2 合入后 `CL-B3` | 是 |
| `CL-T-08` | HDRP 相机/管线帧计划接线与 `RRGuideCapture` partial 拆分 | Wave 3 | Lane `H-Core` | Wave 2 全部任务（`CL-B3` 通过） | 帧计划接线与 Guide 拆分分 2 个合并单元 | 每单元 `CL-B2`；全合入后 `CL-B3` | 是（新增测试时） |
| `CL-T-09` | `DLSSPass` RR/SR 后端 partial 拆分与 Facade 化 | Wave 3 | Lane `H-DLSSPass` | Wave 2 全部任务（`CL-B3` 通过） | SR partial 拆分与 RR facade 分 2 个合并单元 | 每单元 `CL-B2`；全合入后 `CL-B3` | 是（新增测试时） |
| `CL-T-10` | HDRP 8 处旁路散点切换到 `DlssBypassMask` 与等价测试 | Wave 3 | Lane `H-Effects` | `CL-T-07`（掩码实现就绪）；合入与 `CL-T-08` 顺序协调 | 旁路掩码替换 + 等价测试合并单元 | `CL-B2`（含源码字符串断言预检）、`CL-B3` | 是 |
| `CL-T-17` | `BUNDLE-EXPOSURE-FENCE` P/Invoke 收口与终核（`D-CL-07`） | Wave 4 | Integrator 或单串行子代理 | Wave 3 `CL-B3` 通过；`D-CL-07` 裁决 | 1 个收口/核对原子合并单元 | `CL-B2` → `CL-B3` | 否（默认不改测试集合） |
| `CL-T-19` | （可选）`Glx.DLSSRR.Editor` asmdef 化与程序集名引用清理 | Wave 4 末或独立后续 | Integrator 串行（不并发） | `CL-T-17` 完成；`D-CL-14` 明确批准 | 1 个独立程序集切换合并单元 | `CL-B2` → 完整 `CL-B3`（含 `V-DR` 与 `V-GFX`） | 是（若测试文件引用方式变更导致用例集合变化） |
| `CL-T-20` | 终验、证据封存与 `HANDOFF.md` 终稿 | Wave 5 | Integrator 串行 | `CL-T-01`..`CL-T-10`、`CL-T-17` 及批准的 `CL-T-19` 完成；`D-CL-11`/`D-CL-12` 范围确定 | 验证/文档单元（不改产品代码；发现问题退回对应 Wave） | `CL-B4` | 汇总全部 `test_delta_manifest.json` 核对终值 |

### 11.2 Wave 0 任务卡

#### `CL-T-01`（Wave 0 · 基线与骨架预建）
- **执行者与并发属性**：Integrator 独占串行；只读代码审计子代理可并行，但不得写 `Assets/`、`Packages/`、`Native/`。
- **前置条件**：`CL-GOV-01`、`CL-SCOPE-01`；Owner 对 DESIGN 终稿的开工许可；§12 标记为“阻塞 Wave 1”的 `D-CL-*` 已在 `HANDOFF.md` 记录裁决。
- **`owned_files`**：无既有产品源码所有权（本任务对代码文件零修改）；仅允许写入：
  - 新增目录骨架与空骨架文件（按 §2.2 与 §6 冻结签名）：`H/RenderPipeline/Camera/DlssCameraFramePlan.cs`（含 `DlssFrameRouteKind`、`DlssCameraFramePlan` 字段/构造骨架，不含 `HDCamera` 引用）、`H/RenderPipeline/Camera/DlssBypassMask.cs`、`P/Runtime/Generated/`（目录）、`P/Native/exports/`（目录）、`P/Native/src/{common,present,rr,sr}/`（目录）。骨架文件精确清单以 Wave 0 落盘并写入 `ownership_wave0.json` 的列表为准，不私增第 6 章外的新类型或文件。
  - 骨架文件的公开字段签名 SHA256 清单 `ownership_wave0.json`（写入仓库外 `GLX_CL_WORKDIR` 并在外置证据目录归档副本）。
- **执行步骤**：按 `CL-B0` 步骤链执行 `V-ASSET`（pre）→ 环境探测与严格开关最小 TU 编译验证 → `V-BUILD` → `V-CTEST` → `V-PE` → `V-EM`（必要时 `V-PM`）→ `V-ASSET`（post）。在用户原工程 `GraphicsSettings.asset` 上**只做 sha256 快照与记录**，绝不恢复成他人值或顺手提交。
- **出口与交付**：满足 `CL-BAR-01` 的 `CL-B0` 出口判据；`baseline_editmode_failures.json`、PE 导出基线 JSON、保护资产 pre/post SHA256 表、骨架冻结 SHA256 表全部写入非 Temp 外置证据目录，并在 `HANDOFF.md` 追加 `file:///` 链接（只写状态与链接）。

### 11.3 Wave 1 任务卡（3 Lane 并发，文件集两两不相交）

#### `CL-T-02`（Wave 1 · Lane `W1-NativeBuild`）
- **前置条件**：`CL-B0` 通过；`D-CL-09` 已裁决（strict 编译开关属性写入方式明确）。
- **`owned_files`**（独占）：
  - `P/Native/CMakeLists.txt`、`P/Native/CMakePresets.json`（新增）
  - `P/Native/exports/GlxDLSSRR.def`、`P/Native/exports/GlxDLSSRREditorHost.def`（本波初稿 = 两库当前完整导出集，实现 `CL-EXP-01` 首波零差集切换）
  - `P/Native/tools/pe_exports.py`（新增）、`P/Native/tools/check_parallel_ownership.py`（新增）。
- **禁改**：`dialect.toml`、`tools/check_dialect.py`、任何 `.cpp`/`.cs` 源文件、`x86_64/` 已安装 DLL（Wave 1 `CL-B2`/`CL-B1` 不部署 DLL）。
- **交付要点**：`CMakePresets.json` 提供 §2.2.1 所述部署桥接预设与仅离线测试预设（含 WARP 开关映射到 §10 `V-BUILD`/`V-CTEST` 口径）；`.def` 经 `LINK_FLAGS` 或源文件 `.def` 依赖接入两个部署 target，移除源码隐式 `dllexport` 与 `.def` 双源冲突的方式按 `CL-EXP-01` 执行（若需改头文件宏 `GLX_RR_EXPORTS`/`GLX_SR_EXPORTS` 定义而不改任何声明签名，须发 `interface_change_request` 由 Integrator 串行代改或并入本 Lane 独占补充清单——若波及 `GlxDLSSRR.h`/`GlxDLSSSR.h`，必须在发车前把两头文件显式列入本任务 `owned_files`，否则保持头文件不动、靠 `.def` 收敛链接导出并验证 `V-PE`）。`check_parallel_ownership.py` 覆盖 §8.3 全部发车前检查（`owned_files` 两两交集、保护脏文件隔离、`interface_freeze_sha256` 核对、交活全仓哈希差集扫描）。
- **出口**：本合并单元过 `CL-B2`（重点 `V-PE` 差集为空）；全部 Wave 1 Lane 合入后随 `CL-B1` 验收工具自测与冻结。

#### `CL-T-03`（Wave 1 · Lane `W1-Dialect`）
- **前置条件**：`CL-B0` 通过（含 Streamline 头严格开关最小 TU 编译验证结果）；`D-CL-09` 已裁决。
- **`owned_files`**（独占）：
  - `P/Native/dialect.toml`（定稿；`CL-B1` 后冻结）
  - `P/Native/tools/check_dialect.py`（新增）
  - `P/Native/.clang-format`（新增）
- **禁改**：`Native/CMakeLists.txt`、`exports/*.def`、所有 C++ 业务源码（本波不借机格式化/改写任何既有 cpp；grandfather 列表初稿只登记纯搬移继承关系，总祖父代码行数相对 `CL-B0` 静态测量基线不增加）。
- **交付要点**：检查器实现 §3.2 声明覆盖范围声明头、`// dialect: cold-init` .. `// dialect: end` 区间豁免、`strict` 与 CMake `COMPILE_OPTIONS` source 属性双向一致性核对（若发现 strict 文件在 CMake 未挂对应属性，报错退出码非 0，由 Integrator 转交 CMake 唯一 Owner 修正）、`[[grandfather]]` 单调不增检查、`#include "*.cpp"` 跨模块禁令与 `spike/` 豁免路径白名单（精确文件路径）；自带正反例自测入口（`--self-test` 或在 `tools/` 同文件内建测试夹具，不依赖新增第三方 Python 包，仅用标准库）。
- **出口**：`--self-test` 正反例全过；真实仓库扫描在 grandfather 规则下退出码 `0`；通过 `CL-B2` 与 `CL-B1` 工具冻结（`dialect.toml`、checker 脚本 SHA256 记入冻结清单）。

#### `CL-T-04`（Wave 1 · Lane `W1-AbiCheck`）
- **前置条件**：`CL-B0` 通过（既有 POD 布局 pin 基线可用）。
- **`owned_files`**（独占）：
  - `P/Tests/EditMode/NativeAbiLayoutTests.cs`（新增；归属既有 `Glx.DLSSRR.EditModeTests.asmdef`，不改 asmdef）
  - `P/Tests/EditMode/PInvokeCentralizationTests.cs`（新增）
  - `P/Tests/EditMode/pinvoke_allowlist.json`（新增测试数据文件；**跨波次所有权交接**：Wave 1 归本 Lane，Wave 2 起转交 `CL-T-06` 更新收紧，测试源码无需改）
  - `P/Native/exports/abi_layout_manifest.json`（新增清单及其生成脚本；若脚本独立成文件放 `P/Native/tools/gen_abi_layout.py` 并列入本任务 `owned_files`）
  - `P/Native/tools/gen_format_facts.py`（新增，`CL-FMT-01` 生成器，Wave 1 冻结后 Wave 2 只运行不修改）
  - `P/Native/format_facts.json`（初版 schema 与基线事实数据，按 `CL-FMT-01` 三维格式事实填写，与 `CL-T-07` 类型实现解耦）
- **禁改**：`RuntimeW1Tests.cs`、`Runtime/NativeRR.cs`、`Runtime/NativeSR.cs`、任何被测生产代码、`CMakeLists.txt`。
- **交付要点**：
  - `NativeAbiLayoutTests` 覆盖 `CL-ABI-01` 与 `CL-PINV-01` 要求的 POD 集合（含 SR POD、`RetirementSnapshot` 等），对照 `abi_layout_manifest.json` 断言 `Marshal.SizeOf` / `Marshal.OffsetOf`；`abi_layout_manifest.json` 从 C++ `static_assert` 同源生成（不允许手写两份魔数漂移）。本任务不删 C++ `static_assert`（那属于 Wave 2 `CL-T-05` 的纯搬移范围，且必须原样保留）。
  - `PInvokeCentralizationTests` 扫描非测试插件源码中的 `[DllImport]` 与 HDRP 插件相关代码，按 `pinvoke_allowlist.json` 的“精确文件路径 + Library/EntryPoint 白名单”做差集断言（防止 Wave 1–2 新增散落 `DllImport`）；同时按 §5.3 用字面量断言 `SessionState` 键常量值（键字符串只在测试断言里核对 `CL-RET-01` 常量，不在本节重复抄写）。
  - `gen_format_facts.py` 从单一 `format_facts.json` 同源生成 C++ 头与 C# 类到指定 `--out` 参数目录（Wave 1 自测输出到仓库外临时目录验证可重复生成且字节稳定，Wave 2 才生成进 `src/common/FormatFactsTable.h` 与 `Runtime/Generated/FormatFactsTable.cs`）。
- **`test_delta_manifest.json`**：列出 `NativeAbiLayoutTests` 与 `PInvokeCentralizationTests` 新增的每个非 Explicit `fullname`（`removed_non_explicit_fullnames` 为空）。
- **出口**：新增测试在本地 Editor 定向 `V-EM`（合并前可先离线验证 manifest 与生成器确定性）通过；通过 `CL-B2` 与 `CL-B1` 工具/schema 冻结。
### 11.4 Wave 2 任务卡（Native 纯搬移 ∥ 托管互操作收口 ∥ 类型实现）

并发前提：`CL-T-05`、`CL-T-06`、`CL-T-07` 的 `owned_files` 在 `ownership_wave2.json` 中两两交集为空（发车前 `check_parallel_ownership.py` 证明）。唯一交叉热点 `H/RenderPipeline/Camera/HDCamera.cs` 在 Wave 2 **只归 `CL-T-06`** 做曝光见证 `DllImport` 区域收口，`CL-T-05`/`CL-T-07` 严禁触碰；`HDCamera.cs` 的 `FramePlan` 字段接线留到 Wave 3 `CL-T-08`。

#### `CL-T-05`（Wave 2 · Lane `N-Split`：Native 纯搬移解耦）
- **前置条件**：`CL-B1` 通过（`.def`、CMakePresets、`dialect.toml`、工具脚本冻结哈希已记录）；`D-CL-13` 已裁决（默认按推荐项）。
- **`owned_files`**（Lane 内独占；Lane 内部严格按下列切片顺序串行推进，不允许同时开两个内部切片改同一文件）：
  - 既有 Native 源与头：`P/Native/GlxDLSSRR.cpp`、`P/Native/GlxDLSSRR.h`（仅内部声明/注释与宏门控，不改公开 ABI 数值）、`P/Native/GlxDLSSSR.cpp`、`P/Native/GlxDLSSSR.h`、`P/Native/EditorHostPresent.cpp`、`P/Native/PlayerHostPresent.cpp`（仅 `PresentBridge.h` 声明替换与桥接口收口范围，见 `CL-PBRIDGE-01`）。
  - `P/Native/CMakeLists.txt`（**在 Wave 2 期间所有权由 Wave 1 的 `W1-NativeBuild` 显式移交本 Lane 并在 `ownership_wave2.json` 登记**；本波其它 Lane 一律不得改它）。
  - 既有测试/夹具 cpp（仅去 `#include "*.cpp"`、改内部头 include、`using` 适配与 CMake 链接调整；不改测试断言与 case 数量）：`P/Native/GlxRRN2Tests.cpp`、`P/Native/GlxRRN3Tests.cpp`、`P/Native/GlxSRB1Tests.cpp`、`P/Native/PresentSelectorTests.cpp`。
  - 新增文件（路径严格按 §2.2.1 与 §4.3.1 已修正清单）：
    - `P/Native/src/common/` 下：`LockGuard.h`、`GenerationHandle.h`、`DxgiStorageFamily.h`（及按需 `.cpp`）、`PresentBridge.h`（放 `src/present/PresentBridge.h`）。
    - `P/Native/src/rr/` 下：`RrCoreGlobals.h/.cpp`、`RrSubmissionTypes.h/.cpp`（原 `n3` 段 `:1322-1528`，**两个部署 target 均编译**）、`RrGenerationRing.h/.cpp`（原 `n4` 段 `:1530-2681`，按 §4.3.2 共享源列表函数 + 消费方原宏编译，**两个部署 target 均编译**）、`RrD3D12Helpers.h/.cpp`、`RrPluginLifecycle.cpp`、`RrEditorSdkLifecycle.cpp`、`RrCoreInitOptions.cpp`、`RrAllocationTickets.cpp`、`RrBatchAndRetirement.cpp`、`RrEditorRegistration.cpp`、`RrDredAndMiscExports.cpp`、`RrInternal.h`（跨 rr 模块 `glx::rr::internal` 声明）。
    - `P/Native/src/sr/` 下：`SrExportShell.cpp`、`SrInternal.h`、`SrBackendReal.cpp`、`SrBackendFailClosed.cpp`、`SrCpuMappings.h`（或配 `.cpp`，按 §4.4.2a 原函数名/签名保留）、`SrFormatTable.h`（若与 `FormatFactsTable.h` 合并则只留薄转发并说明）。
    - 可选新增纯 stub CTest 目标源文件 `P/Native/GlxSRStubTests.cpp`（按 §4.4.2 规则 2 验证 `SrBackendFailClosed` 逐函数拒绝码对齐表；**只增不减**，新增后按 `V-CTEST` 规则把新 `N` 写入 `HANDOFF.md` 执行记录）。
- **禁改**：任何 C# 文件；`x86_64/` 已安装 DLL（部署只由 Integrator 在 `CL-B3` 的 `V-INSTALL` 中做）；`P/Native/dialect.toml`（如需把已纯搬移清理完的块从 grandfather 对应表映射到新文件名，由 Integrator 按 `CL-B2` grandfather 对应关系映射表在合并窗口统一更新，子代理只提交映射建议表）；`format_facts.json` 与生成器脚本（需要 `FormatFactsTable.h` 时按 §4.3.1 先搬 `sameUnityStorageFamily` 纯函数到 `src/common/DxgiStorageFamily.h`，格式表替换放后续独立逻辑切片）。
- **内部切片顺序（每刀一个纯搬移合并单元，先 RR 后 SR 再测试 include 替换）**：
  1. `Rr-Slice-1`：`Guard`/`LockGuard` 与 `RrCoreGlobals`（含 `D-CL-13` 裁决的 `RrHostContext` 聚合方式）+ `RrD3D12Helpers`（含 `sameUnityStorageFamily`）+ `PresentBridge.h` 单源声明（替换 3 处手写 `namespace editorPresent` 声明，函数签名逐字核对）。**切片 1 先把 `GLX_RR_DEV_HOST` 派生宏与必要前置宏放进 `RrInternal.h`/`RrCoreGlobals.h` 并在每个新 `.cpp` 首行包含**，杜绝拆出 TU 后宏静默丢失。
  2. `Rr-Slice-2`：`n3`（`RrSubmissionTypes`）与 `n4`（`RrGenerationRing`）**整块**纯搬移（它们不碰 `Guard`，依赖 POD 头与 Streamline 头）。原匿名命名空间符号改 `glx::rr::internal` 或具名内部命名空间（保持外部调用名最小适配）。
  3. `Rr-Slice-3`：SDK 生命周期（`RrEditorSdkLifecycle`）、init/options/prepare（`RrCoreInitOptions`）与 `RrPluginLifecycle`。
  4. `Rr-Slice-4`：分配/注册/批与退役状态机（`RrAllocationTickets`、`RrBatchAndRetirement`、`RrEditorRegistration`）+ DRED/misc（`RrDredAndMiscExports`）。原样保持非递归 `Guard` 获取/释放边界与顺序，严禁把锁范围“顺手优化”。
  5. `Test-Switch`：`GlxRRN2Tests.cpp`/`GlxRRN3Tests.cpp` 去 `#include "../GlxDLSSRR.cpp"`（或 `"GlxDLSSRR.cpp"`）改内部头 include + 共享源列表/链接调整（当前实测共 3 处 `#include .cpp`，见 §2.2 头部；原 `spike/N3UnityPreflight.cpp` 已删除）；主 `GlxDLSSRR.cpp` 收缩为按 §2.2.1 保留文件位的薄壳（或按 `CMakeLists.txt` 源列表移除编译、保留文件注释指向）。完成后 `GlxDLSSRR.cpp` 本身不再被任何 `.cpp` `#include`（验收前用 `Grep` 全仓验证 `#include.*GlxDLSSRR\.cpp` 0 命中）。
  6. `SR-Slice-1`：按 §4.4.2a 把 `GlxDLSSSR.cpp:238-496` 纯映射段搬入 `SrCpuMappings.h`（或 `.cpp`），先改 `GlxSRB1Tests.cpp` 删 3 行 `GLX_SR_TEST_MAPPINGS_ONLY`/`#include`/`#undef` 改 include 该头（`static_assert` 全不动），跑通 `SRB1Offline`。
  7. `SR-Slice-2`：按 §4.4.2 把 `GlxDLSSSR.cpp` 拆成单层 `SrExportShell.cpp`（18 个 `glx_sr_*_v1` 导出唯一一份 `extern "C"` 定义）+ `SrBackendReal.cpp` + `SrBackendFailClosed.cpp`；`GlxDLSSSR.cpp` 原地保留薄壳或纯转发（按 §2.2.1）。`SR-FAIL-01` 注释（§4.4.2 规则 3 原文）放在真后端唯一判定点上方；本切片不动任何导出集合。新增 `SrBackendFailClosed` 纯拒绝 CTest（如批准加入）只增不减。
- **纯搬移硬边界**：除本节明确允许的“匿名命名空间 → `glx::rr::internal` 命名空间限定 / 头文件声明与 `using` 适配 / `D-CL-13` 全局引用别名写法”外，函数体语句序列、判断顺序、锁区间、日志文本与级别、Render Event 数值一律逐字保持（判据引用 `CL-BAR-01` `CL-B2` 纯搬移审计条款）。
- **离线构建验证**：每个切片过 `CL-B2` 时按 §4.3.2 验证全部现有 CTest（15 项）编译通过且 `V-CTEST` 全过；若未来重新引入多宏复用 target，再按其外部 `-B` 目录编译链接验证要求执行。
- **交付物**：各切片 patch 与纯搬移前后函数名集合对照表（搬入集合 == 搬出集合，无函数丢失或重复定义）、grandfather 新旧文件映射建议表、构建与测试日志、`CL-B2` 报告。Wave 2 合入后由 Integrator 跑 `CL-B3`。

#### `CL-T-06`（Wave 2 · Lane `M-Bridge`：托管 P/Invoke 收口与类型拆分）
- **前置条件**：`CL-T-01` 骨架与 `CL-B1` 接口冻结就绪；与 `CL-T-05` 的 native 函数签名核对清单已确认（`EntryPoint` 字符串一个不改）。
- **`owned_files`**（独占；对 `HDCamera.cs` 仅限曝光见证区域，精确行区间在 `ownership_wave2.json` 用锚点字符串+上下文哈希标注）：
  - `P/Runtime/NativeRR.cs`（**代码零改动**：当前仅含 `internal static class NativeRREditorHost` 的 44 个导入〔39 个 `glx_rr_editor_host_*` + 5 个基础 `glx_rr_*`，`:96` 起〕及嵌套/同文件 DTO——`RrRetirementRecoveryTests` 靠 `NativeRR.cs:6` 的 `InternalsVisibleTo("Glx.DLSSRR.EditModeTests")` 直接调用 `NativeRREditorHost.glx_rr_editor_host_retirement_snapshot_v1` 与 `NativeRREditorHost.RetirementSnapshot`，移动或改名都会破坏现有测试与 Runtime 调用方；`RuntimeW1Tests` 为 7 项保留签名 pin + legacy 黑名单）、`P/Runtime/NativeSR.cs`（代码零改动或仅注释；Library 常量与 DTO 布局原样）。
  - 新增 `P/Runtime/NativeRRExposure.cs`（接收 `HDCamera.cs:553-560` 区域 4 个曝光 fence `DllImport`，保留 `#if UNITY_EDITOR_WIN` Library 分支原逻辑，提供 `public static` 托管包装方法）。
  - 新增 `P/Runtime/NativeRREditorHostInterop.cs`（在 `Glx.DLSSRR.Runtime` 程序集内声明 **`public static class NativeRREditorHostInterop`**，供无 IVT 的 `Assembly-CSharp-Editor-firstpass` 调用；本文件内的 `[DllImport]` 逐条照搬原 `Editor/DlssRREditorHost.Native.cs` / `Editor/DlssSREditorHost.cs` / `Editor/EditorStreamlineJointSession.cs` 中的 Glx 导入声明（`Library` 常量值保持原样——`UNITY_EDITOR_WIN` → `GlxDLSSRREditorHost`，否则 `GlxDLSSRR`；注意完整 `glx_rr_editor_host_*` 导入声明已存在于 `NativeRR.cs` 的 `NativeRREditorHost`（44 个导入），新建 Interop 文件应复用/包装既有声明，避免重复 `EntryPoint` 漂移；原 `Editor/DlssRRLocalAcceptance.cs` 已删除不再有诊断导入）与 `EntryPoint`/`ExactSpelling`/`CallingConvention`/`ref`/`out`/指针签名），并加 `public static` 包装方法转发；所有签名参数/返回类型只用 `Runtime` 可见 DTO 与基元，需要暴露给 Editor 调用的方法/参数 struct 若为 `internal` 则在运行时程序集内改为 `public` 或在包装层用 Runtime `public` DTO 转换——`internal` struct 改 `public` 属程序集可见性放宽、不改二进制布局，且需同步确认不撞名）。
  - 新增 `P/Runtime/NativeSRHostInterop.cs`（§2.2.2 可选文件的落实：接收 `DlssSREditorHost.cs` 的 SR 宿主 Glx 导入，签名同样只使用 Runtime 可见类型；若某签名含 Editor-only 类型，保留包装转换在 Editor 侧而不破坏本 asmdef 边界）。
  - `P/Runtime/DlssRRExecutionBackend.cs`（生产后端 `public sealed class DlssRREditorRegistrationBackend` 当前所在文件，含 `ExecutionStage.User = 4`、`BeginExecution(ulong)` 等；仅生产后端，无探针类型）。
  - `P/Runtime/DualFeatureCoordinator.cs`、`P/Runtime/DualFeatureTypes.cs`（新增）、`P/Runtime/RrHostRetirementFence.cs`（新增）：按 §2.2.2 三文件拆分，**原 namespace、类/枚举 `internal`/`public` 修饰符、所有成员与签名逐字不变**（特别核对 `RrHostRetirementFence` 的反射字段名 `s_Owner`/`s_Faulted`/`s_EditorRecoveryActive`/`s_ReleaseFrame` 不变——`RrRetirementRecoveryTests` 靠反射按名字段读写）。
  - `P/Runtime/InternalsVisibleTo` 所在文件（若 `NativeRR.cs` 持有 `[assembly: InternalsVisibleTo("Glx.DLSSRR.EditModeTests")]` 保持不动；若新增 interop 内部类需暴露给测试程序集，复用已有特性文件追加而不改字符串拼写——优先把 Interop 类/包装方法声明为 `public` 以避免改 IVT）。
  - `P/Editor/DlssRREditorHost.cs` 及其 partial（`DlssRREditorHost.Native.cs`、`DlssRREditorHost.Recovery.cs`、`DlssRREditorHost.Session.cs`：Glx `DllImport` 清零改调 Interop；Win32 `user32`/`kernel32` 导入处理与恢复/重试 partial 见合并单元划分；14 个 Win32 导入若移 `P/Editor/Win32HostInterop.cs` 须列入 `owned_files`；保持 `DlssRREditorHost.Recovery.cs` 的 `IssueRecoveryHint` 双 CommandBuffer 铁律，见 `CL-RET-01`）、`P/Editor/DlssSREditorHost.cs`（Glx `DllImport` 清零改调 Interop/`NativeSR`；`user32` Win32 导入不在 `CL-PINV-01` Glx 库范围内，保持原样或移 `Win32HostInterop.cs`）、`P/Editor/EditorStreamlineJointSession.cs`（联合会话 `glx_rr_editor_host_observation_event`/`glx_rr_get_host_device_generation` 导入收口）。
  - `H/RenderPipeline/Camera/HDCamera.cs`（**仅限** `RRExposureFenceWitness` 的 4 个 `DllImport` 删除与改调 `NativeRRExposure` 包装；其余任何路由、jitter、曝光写入逻辑零改动）。
  - `P/Tests/EditMode/pinvoke_allowlist.json`（**跨波次交接文件**：Wave 1 `CL-T-04` 交来，本任务在 Wave 2 收紧为上述固定白名单文件集合与各自的 `(EntryPoint, Library)` 清单并核对 `PInvokeCentralizationTests` 转绿；不得放宽到允许其它非测试文件新增 Glx `DllImport`）。
- **`owned_files` 明确不含**：`RuntimeW1Tests.cs`、`P/Runtime/NativeRR.cs` 的方法体与声明（`NativeRR.cs` 代码零改动）。**pin 机制（当前基线）**：`RuntimeW1Tests` 反射 `typeof(NativeRREditorHost)` 上的 `[DllImport]` 方法，与 7 项保留签名 pin 及 legacy 黑名单比对（含 `Library`、方法名即 `EntryPoint`、`StdCall` 断言，详见 §5.1.3）。`NativeRR.cs` 代码不动则该 pin 天然 100% 通过；`NativeRRExposure.cs` 对 `glx_rr_get_host_device_generation` 的同名 `DllImport` 位于不同类中，不影响 `typeof(NativeRREditorHost)` 反射结果，由 `pinvoke_allowlist.json` 显式登记允许文件集合即可。`NativeRREditorHost`（`internal`）的现有 Runtime 调用方（若有）继续原样调用它，不要求它们改走新 Interop；`PInvokeCentralizationTests` 的白名单文件集合固定为 `NativeRR.cs`、`NativeSR.cs`、`NativeRRExposure.cs`、`NativeRREditorHostInterop.cs`、`NativeSRHostInterop.cs`（以及 `Editor/` 若保留 Win32 `user32`/`kernel32` 导入——`PInvokeCentralizationTests` 的 Glx 原生库收口范围只对 `Library` 以 `GlxDLSSRR` 开头的 `DllImport` 做非白名单文件零容忍，`user32`/`kernel32` 不判违规但单列报告）。
- **合并单元划分（Lane 内部串行，共 3 个逻辑合并单元）**：
  1. `M-Unit-1`：新建 `NativeRRExposure.cs` + `HDCamera.cs` 曝光见证区域收口 + `pinvoke_allowlist.json` 同步。
  2. `M-Unit-2`：`DlssRREditorRegistrationBackend` 已在 `Runtime/DlssRRExecutionBackend.cs`（无需再抽出）+ `DualFeatureCoordinator.cs` 三文件拆分（纯类型搬运，验证 `RuntimeW1Tests` / 退役恢复测试全绿）。
  3. `M-Unit-3`：`NativeRREditorHostInterop.cs` / `NativeSRHostInterop.cs` 新建与 `Editor/` 三文件 Glx `DllImport` 改调 Interop（`NativeSR.cs` 已有的 Library=`GlxDLSSRR` 导入若原 Editor 声明与 `NativeSR` 内声明同签名且 `NativeSR` 对应方法为 `public`，优先直接调 `NativeSR` 而不在 `NativeSRHostInterop` 重复声明）；完成后 Editor 三文件与 `HDCamera.cs` 的 Glx `DllImport` 属性数降为 0，全项目 Glx `DllImport` 属性总数从当前基线（非测试 113 = 95 Glx + 18 `user32`，其中 `HDCamera` 4 个）收缩到白名单文件内的保留数并在合并报告中列出精确前后对照表（允许因 Editor/Runtime 去重而减少，禁止任何新 `EntryPoint` 或既有 `EntryPoint` 漏声明导致运行期 `EntryPointNotFoundException`——每个原 `EntryPoint` 必须在剩余白名单文件中至少存在 1 个有效声明）。
- **禁改**：程序集名（不新建 asmdef，不改 `InternalsVisibleTo` 程序集字符串目标）；任何 C++ 文件与 `.def`。
- **出口**：每合并单元过 `CL-B2`（含离线预编译核对，不部署 DLL）；合并进主工作区后由 Integrator 统一跑 `CL-B3`（其中 `V-EM` 必须包含 `RrRetirementRecoveryTests`、`RuntimeW1Tests`、全部 `NativeRR`/`NativeSR` 布局 pin 测试；`V-DR` 与 `V-GFX` 全过）。Wave 2 全部 Lane 合入后整波再过一次完整 `CL-B3`。

#### `CL-T-07`（Wave 2 · Lane `H-Types`：帧计划与 Bypass 掩码实现、格式表产物接入）
- **前置条件**：`CL-B1` 冻结了 `DlssCameraFramePlan.cs` / `DlssBypassMask.cs` 骨架公开字段签名、`format_facts.json` schema 与 `gen_format_facts.py`；`D-CL-09` 不影响本 Lane（纯 C#）。
- **`owned_files`**（独占）：
  - `H/RenderPipeline/Camera/DlssCameraFramePlan.cs`（**只填 `FromFields`/`ComputeBypassMask` 等方法实现体与内部私有辅助，不改 `CL-B1` 冻结的任何公开字段/枚举/构造签名**）
  - `H/RenderPipeline/Camera/DlssBypassMask.cs`（同理只填实现，不改冻结签名）
  - 生成产物：`P/Native/src/common/FormatFactsTable.h` 与 `P/Runtime/Generated/FormatFactsTable.cs`（**由 Integrator 在合并窗口运行 `CL-B1` 冻结的 `gen_format_facts.py` 生成并计入本 Lane 交付清单**，本 Lane 不修改生成器脚本与 `format_facts.json`；若生成器有 bug 只提交 `interface_change_request` 由 `CL-T-04` 原 Owner/Integrator 修复后重新生成）。
  - 新增等价测试文件：`HT/FramePlanModelTests.cs`（本 Lane 必做，归本 Lane 独占）。**已核实可见性前提**：HDRP `Runtime/AssemblyInfo.cs` 已对 `"Unity.RenderPipelines.HighDefinition.Editor.Tests"` 开放 `InternalsVisibleTo`，`HT/` 下测试 asmdef 引用 HDRP Runtime——本任务**不修改任何 asmdef**；发车前用一次编译确认该 asmdef 名称字符串一致即可。
- **禁改**：`HDCamera.cs`（Wave 2 归 `CL-T-06` 局部所有，且字段接线属 Wave 3）；`DLSSPass*.cs`；`RRGuideCapture*.cs`；`format_facts.json` 与 `gen_format_facts.py`（如确需改事实表数值，走 `D-CL` / Integrator 串行，不得与生成代码混改）。
- **交付要点**：
  - `DlssCameraFramePlan` 为不可变 `readonly struct`，字段与类型（含 `SyncPoint` 的 `DynamicResolutionHandler.UpsamplerScheduleType` 精确类型）按 §6.1 骨架原样；`FromFields` 只是既有字段快照组装，`ComputeBypassMask` 只按 §6.2 真值表集中表达现有 bypass 条件，**不改变任何 pass 开关真值**（本波尚无生产调用方消费它，等价性由单测矩阵证明）。
  - 格式生成产物带 `// <auto-generated />` / `// DO NOT EDIT: generated by gen_format_facts.py` 头注释；C# 与 C++ 表项一一对应，含 `LogicalTypedDxgi` / `StorageBackingDxgi` / `NativeTagDxgi` 三维字段与状态标志单表。
- **`test_delta_manifest.json`**：列出 `HT/FramePlanModelTests.cs` 新增等价测试的全部 `fullname`（无删除非 Explicit 测试）。
- **出口**：新增测试定向通过 + 过 `CL-B2`；随 Wave 2 整波过 `CL-B3`。

### 11.5 Wave 3 任务卡（HDRP 接线与 Pass/Guide/旁路解耦，3 Lane 并发）

并发前提：Wave 2 `CL-B3` 通过；`H-Core`、`H-DLSSPass`、`H-Effects` 三者 `owned_files` 交集为空。源码字符串断言测试（`Tests/Runtime/RayTracingRR` 等既有的反射/源码文本断言）在每个 Lane 发车前先运行一次拿到基线，合并单元过 `CL-B2` 前预检。

#### `CL-T-08`（Wave 3 · Lane `H-Core`：相机/管线帧计划接线与 Guide 拆分）
- **前置条件**：Wave 2 `CL-B3` 通过；`DlssCameraFramePlan`/`DlssBypassMask` 接口哈希与冻结值一致。
- **`owned_files`**（独占，以 §8.2 为基础并在 `ownership_wave3.json` 展开精确清单）：
  - `H/RenderPipeline/Camera/HDCamera.cs`（在 `CL-T-06` 已改曝光调用基础上，加 `FramePlan` 快照字段与 `RefreshFramePlan` 方法/更新点，按 §6.1 两阶段快照时机接线；**保留 `m_RRActive`/`RRTargetSize`/`streamlineSRRouteActive` 既有赋值语义不变**）。
  - `H/RenderPipeline/HDRenderPipeline.cs`、`HDRenderPipeline.RenderGraph.cs`、`HDRenderPipeline.PostProcess.cs`、`HDRenderPipeline.RRDispatch.cs`、新增 `H/RenderPipeline/HDRenderPipeline.RRInputs.cs`（与其它 `HDRenderPipeline.RR*.cs` 同目录，放 RR 输入薄转发与 `plan` 组装辅助入口，遵守 `CL-ROUTE-01`）。
  - `H/RenderPipeline/RR/RRGuideCapture.cs`、新增 `H/RenderPipeline/RR/RRGuideCapture.Capture.cs` 与 `RRGuideCapture.BeforePost.cs`（三个文件全部写 **`internal sealed partial class RRGuideCapture`**，namespace 不变，拆完后原 `RRGuideCapture.cs` 保留共享字段与核心公共入口；按 §6.6.1 文件职责分层表拆分，所有方法体纯搬移或只做 `plan` 快照读取替换重复条件查询，不改捕获点 RenderGraph 顺序与目标纹理生命周期，遵守 `CL-GUIDE-01`）。
  - `H/RenderPipeline/RR/RRInputCapture.cs`、`RRGuideResources.cs`、`RRGuideCoverageBuilder.cs`（仅当接线 `plan` 或格式表薄转发确有必要时修改）、`H/RenderPipeline/RR/RRBranchProbe.cs`（归本 Lane 唯一所有，**默认零修改**；仅当 §6.2.4 要求补 `#if UNITY_EDITOR` 诊断隔离注释时在本文件加注释）。
  - 其它 `HDRenderPipeline.RR*.cs` 中确需读取 `plan` 的文件（发车前列全精确文件名，禁止用通配符把 `RR` 目录全包进来与 H-Effects 的旁路文件重叠——H-Effects 的 8 个文件明确不在本清单内）。
- **禁改**：`DLSSPass*.cs`（归 `CL-T-09`）；H-Effects 的 8 个旁路消费文件（§8.2 明确列出）；任何 C# `DllImport`（本 Lane 应零新增，需要 native 数据一律经 `Glx.DLSSRR.Runtime` 已有 public 接口）；任何测试 asmdef 与原厂 `DLSSPass.cs`（不得创建该文件）。
- **合并单元划分**：
  1. `H-Core-1`：`RRGuideCapture` 3 partial 拆分（纯搬移 + `partial` 关键字补齐，不改方法体逻辑）+ `RRInputCapture`/`RRGuideResources` 纯组织调整。
  2. `H-Core-2`：`HDCamera` 两阶段 `FramePlan` 快照与 `HDRenderPipeline*.cs` 路由查询替换（`ActiveMode` 权威与 `RrCandidate`/`RrActive` 分离显示按 `CL-ROUTE-01`；**把原先散落的 `m_RRActive` 只读判断改为读 `plan` 时必须证明该判断点读到的字段与 `plan` 同帧快照等价**——凡帧中途会变的 `m_RRActive` 字段不得简单换成帧首快照导致行为改变！遇 `m_RRActive` 帧中写入点，保持原读取字段或发 `interface_change_request` 给 Integrator 评估，严禁盲换）。**这条铁律优先于“看起来统一”**（对应 `CL-SCOPE-01` 不改运行时行为）。
- **出口**：`H-Core-1` 纯搬移审计 + `CL-B2`；`H-Core-2` `CL-B2`（含源码字符串断言预检）；两单元合入后随 Wave 3 整波过 `CL-B3`（含 `V-EM`/`V-PM` 非 Explicit、`V-DR`、`V-GFX`）。

#### `CL-T-09`（Wave 3 · Lane `H-DLSSPass`：`DLSSPass` partial 后端拆分与 Facade 化）
- **前置条件**：Wave 2 `CL-B3` 通过；`CL-ROUTE-01`/`CL-PASS-01` 接口已冻结。
- **`owned_files`**（独占）：
  - `H/RenderPipeline/RenderPass/DLSSPass.RR.cs`、`H/RenderPipeline/RenderPass/DLSSPass.StreamlineSR.cs`（原文件保留；**严禁新建 `H/RenderPipeline/RenderPass/DLSSPass.cs`**）。
  - 新增本 Lane 独占 partial 文件（同 namespace `UnityEngine.Rendering.HighDefinition`，所有分片 `partial` 关键字与可访问性修饰一致，与现有 `DLSSPass` 声明修饰符核对后再写）：
    - `DLSSPass.StreamlineSR.Declarations.cs`、`DLSSPass.StreamlineSR.Execution.cs`、`DLSSPass.StreamlineSR.ConstantsAndFormats.cs`
    - `DLSSPass.RR.Declarations.cs` / `DLSSPass.RR.Execution.cs`（若按 §6.3 需要拆 RR 内部实现，具体文件名在 `ownership_wave3.json` 固定；如保留 `DLSSPass.RR.cs` 作薄桥 facade 则只建上述 SR 三个分片，不建多余空文件）。
- **禁改**：`HDCamera.cs`、`HDRenderPipeline*.cs`（若拆分需要改外部调用签名，发 `interface_change_request` 给 Integrator 由 `H-Core` 串行代改，本 Lane 不碰 `H-Core` 文件）；其它 HDRP pass 文件；测试 asmdef。
- **交付要点**：
  - 按 `CL-PASS-01` 把 `DLSSPass.StreamlineSR.cs` 中的常量/格式 switch（`:119-132` 等区域）、声明/DTO/字段、`TryDeclareStreamlineSRPass` / `ExecuteStreamlineSRPass` 与 `ClassifyStreamlineSROutcome`（`:134-149`）拆到对应 partial 文件；**格式 switch 薄转发**：若 `FormatFactsTable` 已提供同源映射，提供同名原函数签名薄转发到格式表或保留原 switch 并集中（选择“零行为风险最大者”——默认保留原 switch 计算逻辑原样搬入 `ConstantsAndFormats.cs`，仅把与 `CL-FMT-01` 状态表重叠的 switch 改为查表且用单测证明逐分支输出值相等）。
  - `ClassifyStreamlineSROutcome` 四种 outcome（`SuppressConsumption`/`RejectClassic`/`ConsumeSrOutput`/`ConsumeSpatialFallback`）的判定条件与 `:676-684` 快速成功条件逐字保持（`CL-PASS-01`）；`RenderRRBeforePost` facade 入口签名不变。
  - 每个 partial 文件头加注释标明所属 partial 层（Declarations / Execution / ConstantsAndFormats）与后端归属（SR 或 RR），保持文件行数受控、职责单一（落实 Rust 可读性讨论中的“模块边界清晰但不过度抽象”，不新增接口继承层或 DI 容器）。
- **`test_delta_manifest.json`**：若新增 `ClassifyStreamlineSROutcome` 分类等价测试（放 `HT/` 或插件 EditMode 测试目录，归属 `CL-T-09` 并列入 `owned_files`），如实填 `added_non_explicit_fullnames`。
- **出口**：`CL-B2`（含源码字符串断言预检）+ 随 Wave 3 整波 `CL-B3`。

#### `CL-T-10`（Wave 3 · Lane `H-Effects`：旁路掩码集中替换与等价矩阵测试）
- **前置条件**：`CL-T-07` 完成且 `DlssBypassMask` 实现经合并可用（Wave 2 整波 `CL-B3` 通过后本条件自然满足）。
- **`owned_files`**（独占，精确 8 个旁路消费文件 + 本 Lane 新增测试）：
  - `H/RenderPipeline/HDRenderPipeline.RaytracingAmbientOcclusion.cs`
  - `H/RenderPipeline/HDRenderPipeline.RaytracingIndirectDiffuse.cs`
  - `H/RenderPipeline/HDRenderPipeline.RaytracingReflection.cs`
  - `H/RenderPipeline/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs`
  - `H/RenderPipeline/HDRenderPipeline.RaytracingSubsurfaceScattering.cs`
  - `H/RenderPipeline/HDRenderPipeline.ScreenSpaceShadowsDirectional.cs`
  - `H/RenderPipeline/HDRenderPipeline.ScreenSpaceShadowsPunctual.cs`
  - `H/RenderPipeline/LightLoop.cs`
  - 新增测试 `HT/BypassCentralizationTests.cs` 与 `HT/BypassMaskEquivalenceTests.cs`（`CL-T-07` 的测试文件固定命名为 `HT/FramePlanModelTests.cs`，二者不撞名）。
- **禁改**：`HDCamera.cs`、`HDRenderPipeline.cs`/`HDRenderPipeline.RenderGraph.cs`/`HDRenderPipeline.RR*.cs`、`DLSSPass*.cs`、`RR/` 目录下任何文件（这些归 `H-Core`/`H-DLSSPass`）；若替换旁路判断需要 `plan` 但目标文件当前作用域拿不到 `plan`/`HDCamera` 快照，**不得**自行在 `HDRenderPipeline` 加字段或改 `H-Core` 方法签名——发 `interface_change_request` 由 Integrator 协调 `H-Core` 串行补传参或把该点延后到 `H-Core-2` 之后由 `CL-T-10` 补刀（同一 Wave 内追加一个串行小合并单元，记在原任务名下）。严禁改任何测试 asmdef（优先利用已存在的 `InternalsVisibleTo` 与公开 API，实测不覆盖则通过公开入口测试或申请 Integrator 串行改 asmdef，禁止子代理直接改）。
- **交付要点**：
  - 按 `CL-BYP-01` 把 8 个文件中散落的 RR/SR 旁路判定改为查询 `DlssBypassMask` 对应标志位/辅助判定；**改前把每一处原布尔表达式完整抄入 `BypassMaskEquivalenceTests` 对照表**，测试遍历 `DlssBypassMask` 输入维度（RR 状态、SR 状态/路由、DRS、AA/jitter 相关标志、pass 特性开关等 `CL-BYP-01` 定义的全部维度组合或成对覆盖矩阵），断言“原布尔表达式结果 == 新掩码查询结果” 100% 等价。
  - 保留既有源码字符串断言依赖的关键字面量或同步由 Integrator 更新对应源码断言测试（若 `RayTracingRR` 测试 pin 住了原表达式字符串，发 `interface_change_request` 由 Integrator 统一同步测试断言并归入本合并单元 `test_delta` 说明，不得悄悄绕过断言）。
- **`test_delta_manifest.json`**：必填 `added_non_explicit_fullnames`。
- **出口**：`CL-B2`（源码字符串断言预检通过）+ 随 Wave 3 整波 `CL-B3`。
### 11.6 Wave 4 任务卡（残余导出收口与可选 asmdef 化，严格单 Lane 串行）

串行纪律（`CL-PROBE-01` 与 §8.2 Wave 4 拓扑的具体落实）：
1. `CL-T-17` 先执行；`CL-T-19` 只有 `D-CL-14` 明确批准时才执行，放在其后。
2. 每个收口/删除型合并单元的 `owned_files` 模板（按实际改动裁剪并写进 `ownership_wave4_<task>.json`）：该导出/类的 C++ 定义与声明（`GlxDLSSRR.cpp/.h` 或 `src/rr/*`、`GlxDLSSSR.cpp/.h` 或 `src/sr/*`）、两份 `.def`（`P/Native/exports/GlxDLSSRR.def`、`GlxDLSSRREditorHost.def`）、C# `DllImport` 所在白名单 Interop 文件、对应测试文件、`P/Native/CMakeLists.txt`（仅当涉及构建 target）、`P/Tests/EditMode/pinvoke_allowlist.json`（若白名单文件内 `EntryPoint` 清单变化）。以上文件在该单元执行期间**全部由同一个串行 Lane（或 Integrator）独占**，禁止拆给并发子代理。
3. **无 Git commit 下的回滚保障（`CL-GIT-01` 默认不提交的前提）**：删除或移动任何已存在的源码、测试、DLL 或 `.meta` 前，先原样复制到本轮外置证据目录下的 `retired-backup/<TaskId>/`（保留相对仓库路径目录结构并附 SHA256 清单）。回滚按 `CL-BAR-01` §9.7 字节备份恢复，绝不依赖 `git checkout`/`git reset`（那会冲掉未提交的前序 Wave 成果，**全程严禁 `git checkout --` / `git restore` / `git reset` 作用于工作区**）。
4. 每个任务按 `CL-PROBE-01` §7.4 产出 `test_delta_manifest.json`（只增删对应的测试项；Explicit 属性变化与 `skipped` 数变化一一对应）。所有文档引用（含 `PLAN/02`、`PLAN/03`）只作为只读输入核对，**永不修改**（`CL-GOV-01`）。

#### `CL-T-17`（Wave 4 · `BUNDLE-EXPOSURE-FENCE` P/Invoke 收口与终核）
- **前置条件**：Wave 3 `CL-B3` 通过；`D-CL-07` 已裁决（推荐默认保留 4 个生产曝光栅栏导出）。若 `CL-T-06` 的 `M-Unit-1` 已先行完成 `NativeRRExposure` 收口，则本任务只做终核；否则本任务一并完成收口。
- **执行内容（推荐默认方案）**：
  1. 新建 `P/Runtime/NativeRRExposure.cs`，接收 `HDCamera.cs:553-560` 的 4 个曝光 fence `[System.Runtime.InteropServices.DllImport]` 声明（保留 `UNITY_EDITOR_WIN` Library 分支与 `ExactSpelling = true` 原属性），提供 `public static` 包装方法。
  2. `HDCamera.cs` 的 `RRExposureFenceWitness` 区域改调包装方法，使 HDRP 程序集 `[DllImport` 属性总数为 `0`；`RRExposureFenceWitness.AppliesTo` 的 `ExecutionStage.User` 生产触发逻辑与其余曝光代码一行不改。
  3. 核对 4 个导出（`glx_rr_editor_host_observation_event`、`glx_rr_get_host_device_generation`、`glx_rr_editor_host_stage_exposure_fence`、`glx_rr_editor_host_exposure_fence_result`）在两份 `.def`（`CL-T-02` 落地后）与实际部署 PE 导出表中均存在。
  4. 同步 `pinvoke_allowlist.json`（若已建）与 `PInvokeCentralizationTests` 白名单。
- **仅当 `D-CL-07` 裁决为其它方案（不推荐，属行为变更）时**：必须升级为独立 `D-CL` 变更单元，附上游 `C-` 契约影响评估与 Owner 书面批准，不能在本任务顺手删导出。
- **出口**：`CL-B2`（含 `V-PE` 导出存在性核对）→ `CL-B3`（`V-EM`/`V-DR`/`V-GFX`）。若与 `CL-T-06` `M-Unit-1` 合并执行，则共用后者的 `CL-B3`。

#### `CL-T-19`（可选 · `D-CL-14`：`Glx.DLSSRR.Editor` asmdef 化）
- **前置条件**：`CL-T-17` 完成；`D-CL-14` 明确裁决“执行”。未批准时本任务在 `HANDOFF.md` 标记 `deferred-by-owner`（Owner 暂缓）并直接跳到 `CL-T-20`。
- **`owned_files`**（Integrator 串行独占，不开并发子代理）：
  - 新增 `P/Editor/Glx.DLSSRR.Editor.asmdef` 及其 `.meta`（由 Integrator 在独占 Unity 刷新窗口生成 GUID；引用 `Glx.DLSSRR.Contracts`、`Glx.DLSSRR.Runtime`、HDRP Runtime、HDRP Editor、Core.Runtime 等实际编译所需 asmdef——**先核对原 predefined `Assembly-CSharp-Editor-firstpass` 能看到的 HDRP Editor 类型来自哪个 asmdef，避免漏引用或引用了不存在的 asmdef 名**；`includePlatforms` 设为 `Editor`；**禁止引用任何 Test asmdef**）
  - `P/Runtime/DlssSRRuntimeService.cs`（`:8` 的 `[assembly: InternalsVisibleTo("Assembly-CSharp-Editor-firstpass")]` 改为 `"Glx.DLSSRR.Editor"`；若 `Runtime/` 内仍有 predefined 以外的程序集访问该 internal——`Assembly-CSharp-Editor-firstpass` 本就会消失，故只需核对插件内是否还有其它 predefined 脚本访问 `DlssSRRuntimeService` 的 internal，若有则保留或迁移并记录）
  - 4 处 `Type.GetType` 字符串所在测试文件：`P/Tests/EditMode/WP-R/RuntimeW1Tests.cs`（`:435` 区域）、`SrHostSubmissionTests.cs`（`:75` 区域）、`SrExecutionTests.cs`（`:425` 区域）、`RrRetirementRecoveryTests.cs`（`:32` 区域）——改为 `typeof(DlssSREditorHost)`（需同步把 4 个文件所属 EditMode/PlayMode 测试 asmdef 加入本任务 `owned_files` 增加对 `Glx.DLSSRR.Editor` 的引用，并核对无循环依赖；`P/Tests/PlayMode/` 若引用 Editor 类需检查 `includePlatforms` 是否含 Editor 或保持字符串反射改新程序集名 `"Glx.DLSSRR.Editor"`——**对 PlayMode asmdef 若无法引用 Editor-only asmdef，则保持原 `Type.GetType` 字符串的命名空间类型全名部分不动，只把逗号后的程序集段替换为 `Glx.DLSSRR.Editor`（形如 `"Glx.DLSSRR.Editor.DlssSREditorHost, Glx.DLSSRR.Editor"`），保持原 `Type.GetType` 语义**）
  - 全仓 grep `"Assembly-CSharp-Editor-firstpass"` 命中的其它生产/测试代码点（发车前先 grep 生成完整清单并全部列入 `ownership_wave4_cl-t-19.json`，不在清单内的文件不擅自改；用户配置/ProjectSettings 命中项只报告不动）。
- **禁改**：`Runtime/` 程序集名与 asmdef 名；任何 native 代码与导出。
- **出口**：`test_delta_manifest.json`（若用例集合未变则全零差异）→ `CL-B2` → 完整 `CL-B3`（`V-EM` + `V-PM` 非 Explicit + `V-DR` 跨域域重载 + `V-GFX` 全部通过，`V-GFX` 通过即证明临时 `-executeMethod` 验收驱动在 `Glx.DLSSRR.Editor` 程序集下仍可被 Unity 找到）。

### 11.7 Wave 5 任务卡（终验与封存）

#### `CL-T-20`（Wave 5 · `CL-B4` 终验、证据封存与文档收尾）
- **前置条件**：`CL-T-01`..`CL-T-10`、`CL-T-17` 及所有 Owner 批准执行的 `CL-T-19`/后续原子任务均已通过各自要求的屏障；未执行的 `D-CL` 项均在 `HANDOFF.md` 标为 `deferred-by-owner` 或 `not-approved`；`D-CL-11`（`V-PLAYER`）与 `D-CL-12`（`SR-observation-only`）范围明确。
- **执行者与并发属性**：Integrator 全程串行独占，不派子代理跑终验。
- **`owned_files`**：只允许修改 `Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/HANDOFF.md`（追加终验状态与证据链接）以及仓库外证据目录 `EVID_ROOT` 下的封存产物。若终验发现产品代码 bug：**禁止在本任务里顺手修代码**——把对应 Wave 任务状态退回 `in_progress`/`halted`，按 §9.7 熔断/回滚规则回到该任务所有者修复并重跑其 `CL-B2`/`CL-B3`，修完后重跑完整 `CL-B4`。
- **执行步骤**（严格按 `CL-BAR-01` §9.6 与 `CL-VAL-01`）：
  1. 全新干净外部 CMake `-B` 目录执行 `V-DIALECT` → `V-BUILD` → `V-CTEST`（用当前 `HANDOFF.md` 执行记录登记的 `N`）→ `V-PE`（对照最终 `.def` 与 `D-CL` 批准差集总账：批准删的已删、未批准删的一个没少）。
  2. `V-ASSET`（pre）→ `V-INSTALL`（备份 prev DLL）→ 在最终部署到 `x86_64/` 的 DLL 上完整重跑 `CL-B3` 全套（`V-EM` 全量非 Explicit 无 `testFilter`、核对 `test_delta_manifest.json` 汇总公式、`V-PM` 非 Explicit 非正式预算集、`V-DR`、`V-GFX`）→ `V-ASSET`（post 恢复与 `git status` 审计）。
  3. 若 `D-CL-11` 批准：按 `V-PLAYER` 做非 Development Windows Player 构建与实跑（构建产物输出到仓库外目录，回写资产跑后恢复）。
  4. 若 `D-CL-12` 批准：独立做 `SR-observation-only` 观察并单独存目录（**不混入 RR `LocalPass` 判据，不宣称关闭 `SR-FAIL-01`**）。
  5. 上游只读审计：核对 `PLAN/02`、`PLAN/03` 与本目录 `chat/` 相对基线 0 改动（`git status`/`git diff` 与 sha256 对照）；生成 strict/grandfather 统计表、导出变化总账与 `D-CL` 逐项对账表。
  6. 执行 `V-SEAL`（`manifest.json` 含 `worktree.patch` 与未提交 diff SHA256、`CMakeCache.txt` 副本、DLL SHA256 与导出 JSON、测试 XML 清单与统计、保护资产 pre/post SHA256、`SHA256SUMS.txt`）。
- **出口与收尾**：满足 `CL-B4` 全部出口判据；更新 `HANDOFF.md`：所有 `CL-T-*` 状态、`CL-B0`..`CL-B4` 状态、三态分层（已证通过 / 证据不足待核对 / 正式 FAIL）、证据 `file:///` 链接表（含 `SHA256SUMS.txt`）、剩余已知限制（含 `SR-FAIL-01` 未闭合与历史水印 FAIL 原判定）与 Git 未提交工作区状态说明。随后按 `CL-GIT-01` **停下向 Owner 报告，等待验收/提交指示，不自行 `git commit` 或 `git push`**。
## 12. Owner 决策项（`D-CL-*`）与风险登记册

### 12.1 `D-CL` 决策项唯一定义表

本节是 `D-CL-*` 选项语义、推荐默认与阻塞级别的**唯一定义点**（`CL-GOV-01`）。前文按 `D-CL-NN` 引用具体选项字母时，以本表为准；`HANDOFF.md` 只记录 Owner 对每个 ID 选择了哪个字母及签收状态，不复制选项描述。

“阻塞级别”与 `CL-B0` 进入条件（§9.2）和 Wave 发车条件的对应关系：
- **阻塞 Wave 1（`CL-B0` 前必须签收）**：未裁决则 `CL-B0` 不得进入、Wave 1 不得发车。
- **阻塞 Wave 2（`CL-B0` 前一并签收）**：按 §9.2 同样列入 `CL-B0` 进入时须已裁决的“阻塞 Wave 1/2”集合（最迟也不得晚于 `CL-B1` 冻结，否则会卡住 Wave 2 纯搬移 diff 形态或改动待退役 spike）。
- **阻塞 Wave 4 对应任务**：不阻塞 Wave 1–3；未裁决或 Owner 未批前，对应 Wave 4 任务保持 `pending` 不得动工。
- **仅终验/专项选项**：不阻塞代码合并，只决定 `CL-B4` 或独立专项是否包含某可选步骤。

| 决策 ID | 议题与关联对象 | 选项定义（★ = 推荐默认） | 推荐默认理由摘要 | 阻塞级别 | 影响任务 |
|---|---|---|---|---|---|
| `D-CL-07` | `BUNDLE-EXPOSURE-FENCE`（4 个导出：`observation_event`、`get_host_device_generation`、`stage_exposure_fence`、`exposure_fence_result` 与 `RRExposureFenceWitness`）处置 | **A ★**：保留全部 4 个导出与曝光栅栏功能；只把 `HDCamera.cs` 内 4 个 `DllImport` 收口到 `P/Runtime/NativeRRExposure.cs` 并提供 `public` 包装方法让 `HDCamera.cs` 零 `DllImport`（由 `CL-T-06` `M-Unit-1` 或 `CL-T-17` 执行）。**B**：废弃/修改曝光栅栏功能或删导出（**不推荐且属行为变更**，须另附上游曝光/`C-` 契约影响评估与 Owner 专项授权，不随清理执行） | 已实读 `AppliesTo` 确认它在 `BoundExecutionStage == ExecutionStage.User` 时启用，是**生产自动曝光栅栏链路**而非纯 CLI 测试探针，旧审计把它当测试代码删是错误的；当前 `HDCamera.cs:553-560` 仍保留 4 个 `DllImport`，收口尚未执行，须由 `CL-T-06` `M-Unit-1` 或 `CL-T-17` 完成 | 阻塞 Wave 4 核对项确认（P/Invoke 收口本身在 Wave 2 `CL-T-06` 按 A 必做执行） | `CL-T-06`（收口）、`CL-T-17`（终核） |
| `D-CL-09` | strict C++ 编译期方言兜底强度（CMake source `COMPILE_OPTIONS` 与 `dialect.toml` 一致性） | **A ★**：strict 源文件启用 `/WX` + `/permissive-`；`/GR-`（关 RTTI）作为附加子项——当 `CL-B0` 最小 TU 验证证明 Streamline 2.14.16 头与 Unity 插件头在 `/GR-` 下无 `dynamic_cast`/`typeid` 编译问题则一并开启，否则记录原因仅保留 `/WX;/permissive-`（`/GR-` 子项默认随验证通过而启用，无需 Owner 二次回复）。**B**：strict 源文件只开 `/permissive-` 不强制 `/WX`（warning 报告但不阻断合并，需靠 `V-DIALECT` 脚本与 `CL-B2` 人工核对 warning 增量） | 源码已实测 0 `dynamic_cast`/`0 typeid`/`0 throw`/`0 new`，主要风险在外部 Streamline 头兼容性，`CL-B0` 最小 TU 验证可无成本探明；`/WX` 能从编译器层面封死新增 warning 劣化 | **阻塞 Wave 1（`CL-B0` 前签收）** | `CL-T-02`（CMake 属性接线）、`CL-T-03`（`dialect.toml` 对齐） |
| `D-CL-10` | `RrCandidate` 提前 pin 与 `FinalizeRRPreflight` 失败回退并存导致 Mixed GI 相邻帧采样流不一致（交替闪烁张力，§6.4.6）是否在本清理中根治 | **A ★**：**不在本清理中根治**。本清理只按 `CL-ROUTE-01` 在 `DlssCameraFramePlan` 中显式区分 `RrCandidate` 与 `RrActive`（保持基线 `m_RRActive` 赋值真值不变）以便后续诊断；根治另立独立上游变更任务。**B**：Owner 要求本任务顺带调整 pin 时机（**不推荐**，会改变 `C-STATE-01`/`C-FAIL-01` 渲染状态机与画质行为，必须走独立上游契约修订流程，不属于清理范围） | 该问题属上游渲染状态机行为变更而非解耦清理，`CL-SCOPE-01` 与 `CL-GOV-01` 明确禁止借清理顺手改运行时行为 | 非本任务实施范围（仅登记；A 不阻塞任何阶段，选 B 须另立任务不在本 WBS 20 项内） | `CL-T-07`/`CL-T-08` 仅落实字段分离，不做行为修改 |
| `D-CL-11` | `CL-B4` 是否包含 `V-PLAYER`（非 Development Windows Player 构建与实跑） | **A ★**：本轮默认**不执行** `V-PLAYER`（标 `deferred-by-owner`），以 `V-GFX` + `V-DR` + 离线 CTest 作为清理等价性证据边界（`V-PLAYER` 会触发 Player 构建、回写 `QualitySettings.asset`/行尾并增加构建环境变量）。**B**：Owner 要求执行 `V-PLAYER`（在 `CL-B4` 按 `CL-VAL-01` 完整执行含 `V-ASSET` 快照恢复与输出目录外置） | Player 生产链路在 Wave 2/3 未改 P/Invoke 布局与事件 ABI，且历史 Player 链路非本次 RR 抖动主战场；把耗时与资产回写风险隔离在可选项中 | 仅终验选项（不阻塞 Wave 1–4；最迟在 `CL-T-20` 开始前裁决） | `CL-T-20` |
| `D-CL-12` | 是否在验收中附带做 SR 新宿主实跑观察（`SR-observation-only`） | **A**：在 `V-GFX` 之外另开独立目录做一次隔离的 SR 实跑观察，只记录首帧日志、外层 `slEvaluateFeature` 返回 `eOk`、画面抖动/马赛克/回退现象描述，结论字段标 `SR-observation-only`（不作 PASS/FAIL 签收判定）。**B ★**：不额外跑 SR 观察，本轮 `V-GFX` 只验 RR 宿主与跨域退役等价性 | SR 真宿主尚未完成 PlayMode/Player 实跑签收且 `SR-FAIL-01` 未闭合；不额外跑可避免触碰 SR 会话预算并把外层 `eOk` 误读成通过的风险降到零。若 Owner 选 A，结果也只作观察记录 | 仅终验选项（不阻塞 Wave 1–4；最迟在 `CL-T-20` 开始前裁决） | `CL-T-20`（仅选 A 时含子步骤） |
| `D-CL-13` | Wave 2 Native 全局状态收敛时，`RrHostContext` 引用聚合的调用点写法（§4.1 `CL-LOCK-01` 段） | **A ★**：`RrHostContext` 聚合原全局静态对象的引用，并提供 `Host()` 返回聚合引用，同时**保留原全局变量名的引用别名**（或保持原全局名直接指向原对象、仅在模块接口用 `Host()`），使约 4400 行内绝大多数 `session.xxx`/`unityHost.xxx` 调用点**零改写**，纯搬移 diff 最小、锁与线程可见性 100% 不变。**B**：把全部跨模块调用点批量改写为 `ctx.session.xxx` 形式（引用 `RrHostContext` 显式传递），改动上千行调用点，纯搬移审计噪声与漏改风险显著增大 | 原全局对象地址、静态初始化时机、非递归 `Guard` 语义完全不变是 `CL-LOCK-01` 底线；方案 A 用最小 diff 达成物理拆文件，避免为“好看”引入大规模机械替换风险 | **阻塞 Wave 2（`CL-B0` 前按 §9.2 一并签收）** | `CL-T-05`（`Rr-Slice-1` 起） |
| `D-CL-14` | 是否为 `Assets/Plugins/Glx.DLSSRR/Editor/` 新建 `Glx.DLSSRR.Editor.asmdef`（消灭 predefined `Assembly-CSharp-Editor-firstpass` 程序集名硬编码） | **A ★**：本轮**不新建** Editor asmdef（维持 `Assembly-CSharp-Editor-firstpass` 不变，`CL-T-06` 已把其 Glx `DllImport` 全部收口到 Runtime Interop 消除 native 风险）；asmdef 化留作后续独立任务。**B**：批准在本轮 Wave 4 末尾（`CL-T-19`）单独串行执行 asmdef 化，同步改 `InternalsVisibleTo`、4 处 `Type.GetType` 与测试 asmdef 引用，并单独跑完整 `CL-B3` | 程序集名变更会一次性波及 `Type.GetType`、IVT 与预编译程序集解析，和 Native 拆分/路由接线混在同一轮会放大排障面；拆到独立原子步骤（或下一轮）风险最可控 | 阻塞可选任务 `CL-T-19`（不阻塞 Wave 1–3 及其它 Wave 4 任务） | `CL-T-19` |

### 12.2 决策签收、默认生效与变更规则

1. **推荐默认一键签收口径**：Owner 回复“`D-CL-07`、`D-CL-09`..`D-CL-14` 按 §12.1 推荐默认执行”（或对个别编号另行指定字母，如“`D-CL-09=B`，其余按推荐默认”），即构成完整裁决。`D-CL-09` 选 A 时 `/GR-` 子项由 `CL-B0` 编译探针结果自动决定并在 `HANDOFF.md` 记录。
2. **记录位置**：每次裁决与后续变更都追加/更新 `HANDOFF.md` 的决策签收表：记录 `D-CL` ID、所选字母（或 `deferred-by-owner`）、裁决时间（UTC+8 或 UTC 注明）、Owner 原话摘要、执行状态；`HANDOFF.md` 不复述选项全文与阈值。
3. **阻塞约束落地**：`D-CL-09`、`D-CL-13` 标记为 `CL-B0` 前须签收；§9.2 中列出的阻塞 Wave 1/2 的 `D-CL` 若有留空，`CL-B0` 不得进入。Wave 4 的 `D-CL-07` 若未在 `CL-B0` 一并裁决，`CL-T-17` 保持 `pending` 不得动工；`D-CL-14` 仅阻塞可选任务 `CL-T-19`。
4. **中途改裁决**：任何 `D-CL` 签收后若要改选，在 Owner 明确确认新选项后，先把 `HANDOFF.md` 受影响任务状态改为 `replan-required` 并暂停相关 Lane；已由该决策驱动的已完成代码改动需通过该任务的合并 patch/外置字节备份评估回退或补刀，重跑对应 `CL-B2`/`CL-B3` 后才恢复推进。严禁在子代理执行途中口头改裁决让它“顺手改方向”。
### 12.3 风险登记册（`RSK-01`..`RSK-22`）

风险项只用于识别失效模式、指定兜底契约 ID 与残余注意点，**不构成新的行为规则或数值阈值**；所有强制判据以被引用的 `CL-*`/`C-*`/`SR-*`/`V-*` 唯一定义为准。

| 风险 ID | 失效模式与根因 | 高危阶段 / 任务 | 潜在后果 | 缓解与机器兜底（引用契约） | 残余注意点 |
|---|---|---|---|---|---|
| `RSK-01` | 源码仍保留隐式 `__declspec(dllexport)` 或与 `.def` 叠加链接，`.def` 写了白名单但 PE 导出没收敛 | Wave 1 `CL-T-02` | `.def` 形同虚设，当前 66/67 导出（历史基线 85/86）原样漏出，后续删符号差集失真 | `CL-EXP-01` 规定导出单源方式；`CL-B1` 与每次 `CL-B2` 的 `V-PE` 做 `only_in_dll == ∅ && only_in_allowlist == ∅` 双向差集（不是只查白名单存在） | 第三方 `.obj`/静态库若带 `dllexport` 也会进 PE，`V-PE` 是唯一真相来源 |
| `RSK-02` | 被 `glx_rr_editor_host_*` 命名误导，把 Player 生产链也在用的 21+ 个接口当 Editor 测试代码删掉或移出 Player DLL | Wave 1 `.def` 起草、Wave 2 `CL-T-05`、Wave 4 孤儿删除 | Player RR/SR 宿主启动或 Present 观察桥 `EntryPointNotFoundException` | `CL-EXP-01` 明确保护 Player 用 `editor_host_*` 集合；`.def` 两库起步全集零差集，任何删项必须走对应 `D-CL` 并在合并说明列出 `DlssRRPlayerHost.cs`/`DlssSRPlayerHost.cs` 引用核对结果 | `D-CL-11` 默认不跑 Player 实跑，因此 Player 导出保护主要靠 `.def` 静态清单与 PE 核对兜底，不能偷懒删 `editor_host_*` |
| `RSK-03` | 把 `n3`/`n4`（`RrSubmissionTypes`/`RrGenerationRing`）误当纯离线模型只编进测试 target；或测试与 DLL 使用不同 `GLX_RR_DEV_HOST` 宏编出不同类布局 | Wave 2 `CL-T-05` | 部署 DLL 漏编生产 `GenerationHost`/`SubmissionRing` 实现（链接失败或运行期行为缺失）；或类成员布局 ODR 不一致引发内存踩踏 | 本文已按源码实测修正 §2.2/§4.3.1/§4.3.2（生产引用点 `:3135`/`:3137` 等）；采用共享源列表函数 + 各 target 自身宏编译，测试链接导出走 `Glx.DLSSRR.Native`，内部代码同源不同宏副本不跨边界传 C++ 类对象 | 测试与 DLL 跨边界交互若传 `n4` 类指针会踩不同宏类布局——测试只通过 DLL 导出 C ABI 交互，内部 `n3/n4` 测试在测试 exe 内自包含运行（`CL-ABI-01` 纯 C 边界） |
| `RSK-04` | 拆 TU 时改动非递归 SRWLOCK `Guard` 的获取范围、顺序或跨函数持锁调用路径 | Wave 2 `CL-T-05` | 同线程二次加锁死锁（现有非递归锁直接挂起）或锁外读写全局状态产生竞态 | `CL-LOCK-01` 明令纯搬移期禁改锁范围；`CL-B2` 纯搬移审计逐函数核对锁区间语句序列；`CL-B3` `V-GFX` 与 `V-DR` 带超时与熔断（`CL-BAR-01` §9.7） | 拆文件时若把锁内 helper 改成“先解锁再回调再重锁”属于逻辑改写，绝不允许混进纯搬移切片 |
| `RSK-05` | 若 `GLX_RR_DEV_HOST` 派生宏留在 `GlxDLSSRR.cpp` 前部，拆成独立 `.cpp` 后漏包含派生宏头导致宿主段被预处理器静默裁掉 | Wave 2 `CL-T-05` 所有 RR 切片 | Editor/Player 宿主核心函数或导出静默消失（编译 0 error 但 PE 导出少几十个） | `Rr-Slice-1` 首先把宏派生收口进 `RrInternal.h` 并要求每个新 `.cpp` 首行包含；`CL-B2` 的 `V-PE` 在纯搬移切片强制 `exports_added = []`、`exports_removed = []`，少一个符号立即拦截 | 除 `GLX_RR_DEV_HOST` 外也要核对 `GLX_RR_UNITY_HOST` / `GLX_SR_HOST` 是否由 CMake target 传入（已核实 `CMakeLists.txt` 传后两者），新模块不得私自改 CMake 宏定义 |
| `RSK-06` | 去 `#include "*.cpp"` 与匿名命名空间替换时漏声明内部函数或产生跨 TU 重复定义 / ODR 违规 | Wave 2 `CL-T-05` `Test-Switch` / `SR-Slice` | 离线 CTest 链接失败，或测试测到的函数副本与 DLL 内不是同一份实现 | `CL-DEP-01` 禁跨模块 `#include .cpp`；§4.3.2 统一 `glx::rr::internal` 内部头 + 同源编译单元 + `static_assert` 原样保留；`V-CTEST` 全量与双复用构建验证 | 改动测试 include 方式时不得顺手改测试断言去“适配编译错误” |
| `RSK-07` | 若未来重新引入被两个 target 以不同宏复用的源文件（类似历史 `spike/N3UnityPreflight.cpp` 矩阵），默认 `V-BUILD` 不编译它们，配置问题在常规构建中不可见 | Wave 2 `CL-T-05`（仅当新增复用 target） | 主构建全绿，后续打开该 target 才出现编译/链接失败 | §4.3.2 要求复用 target 在两个独立外部 `-B` 配置下各做一次编译链接验证（产物不进 `x86_64/`）；新 target 的删除必须走 `D-CL` 批准 | 当前仓库不存在 `spike/` 目录与任何 probe target；若重新引入，回归本风险的构建验证要求 |
| `RSK-08` | SR 真后端与 fail-closed stub 去双份实现时合并错了条件分支或改动了 `SR-FAIL-01` 外层 `eOk` 判定 | Wave 2 `CL-T-05` `SR-Slice-2` | 非 `GLX_SR_HOST` 配置不再 fail-closed（假启动成功）；或误把上游未闭合偏离改成未验证的严格 correlation 引发 SR 链路大面积回退 | §4.4.2 规则 1–4：`SrExportShell.cpp` 单壳 + 两后端同签名内部函数、18 个 `glx_sr_*_v1` 名字/布局不变、保留 `SR-FAIL-01 OPEN` 原文注释、`GlxSRB1Tests.cpp` 全部 `static_assert` 不动；可选新增纯 stub 拒绝 CTest（只增不减） | `SR-FAIL-01` 在终验 `HANDOFF.md` 中必须保持“未闭合”原始状态，绝不可写 PASS |
| `RSK-09` | 移动 `NativeRR.cs` 上被 `RuntimeW1Tests` 7 项保留签名 pin 的 `[DllImport]` 到其它类，或改结构体字段顺序 | Wave 2 `CL-T-06`、Wave 4 删导出任务 | 非 Explicit `X64LayoutAndImportMetadataWithoutLoadingLibrary` 立即失败；结构体偏移错位导致 native 读写越界 | `CL-T-06` 已锁定 `NativeRR.cs` 代码零改动；`CL-PINV-01` 与 `NativeAbiLayoutTests`（`CL-T-04`）对全量 POD 做 `SizeOf`/`OffsetOf` 同源断言；Wave 4 删项同步改 `expected` 数组并重跑 `V-EM` | `Marshal.SizeOf` 对含 `bool`/枚举/`fixed` 缓冲的 struct 必须与 C++ `static_assert` 对齐（`pack=8`），生成 manifest 时不手写魔数 |
| `RSK-10` | 先删 C++ 导出、后补 C# 调用点清理，C# 编译照样通过，运行期调用旧符号才炸 | Wave 4 全部任务 | EditMode 非 Explicit 测试或运行期 Editor/Player 流程突发 `EntryPointNotFoundException` | Wave 4 强制单 Lane 串行闭包（`CL-PROBE-01` §7.1 闭包单位）；每批 `.def` 改动立即跑 `V-PE` 集合差，随后 `CL-B3` 实跑 `V-EM`/`V-PM`/`V-GFX` 拦截 | 若某 Explicit 测试仍引用已删导出，非 Explicit `V-EM` 不会运行它——所以闭包内必须 grep 测试目录所有 `EntryPoint` 字符串引用（含 `EntryPoint = "..."` 重命名形式） |
| `RSK-11` | `Assembly-CSharp-Editor-firstpass` 无法访问 `Glx.DLSSRR.Runtime` 的 `internal` 类/方法，P/Invoke 收口后 Editor 编译报错 | Wave 2 `CL-T-06` | Editor 编译失败拖垮整个 `CL-B3` | `CL-T-06` 新建 `public static` Interop 包装类（`NativeRREditorHostInterop`/`NativeSRHostInterop`/`NativeRRExposure`）给 Editor 调用；保持 `NativeRR.cs` 内 `internal` 类不动以免破坏测试 IVT；需要公开 DTO 时在 Runtime 内新建/提升 `public` 类型并核对布局 | 新增 `public` 类型属 API 面扩大但零 ABI 变化；优先让 Interop 方法直接收/返已 `public` 的 DTO |
| `RSK-12` | partial 拆类漏写 `partial`、漏写 `sealed`/`internal` 修饰或写错 namespace；误新建上游已删除的 `DLSSPass.cs` | Wave 2 `CL-T-06`、Wave 3 `CL-T-08`/`CL-T-09` | CS0260/CS0101 类型冲突或拆出两个不同命名空间类导致编译失败/类型身份改变 | §2.2 明确 `RRGuideCapture` 三文件全部写 `internal sealed partial class`；`CL-PASS-01` 禁止创建 `DLSSPass.cs`；`CL-BAR-01` 要求子代理不碰 Unity、由 Integrator 在合并窗口做 Unity 编译验证 | `.meta` 与源文件移动必须成对，保证 Unity `fileID`/`GUID` 引用不断链 |
| `RSK-13` | 拆 `DualFeatureCoordinator` 或收敛键常量时改了反射字段名或 `SessionState` 键字符串拼写 | Wave 2 `CL-T-06` | `RrRetirementRecoveryTests` 反射 `GetField` 返回 null 崩测试；跨域退役/预约隔离键失配，SR/RR 切换误判脏状态 | `CL-RET-01` 冻结 `SessionState` 键与属主；`RrHostRetirementFence` 保留 `s_Owner`/`s_Faulted`/`s_EditorRecoveryActive`/`s_ReleaseFrame` 原名；`PInvokeCentralizationTests` 用字面量断言键值；`CL-B3` 必跑 `RrRetirementRecoveryTests` 与 `V-DR` 跨域用例 | 两套相似键（RR 与 SR 前缀差异）不能“顺手统一命名空间前缀” |
| `RSK-14` | Wave 3 把帧中会被多次改写/提前 pin 的 `m_RRActive` 等字段盲目替换成帧首 `plan` 不可变快照 | Wave 3 `CL-T-08`/`CL-T-10` | 帧中状态切换读取时机漂移，导致 DLSS Pass 与降噪旁路不同步、画面闪烁或分辨率错配 | `CL-T-08` `H-Core-2` 铁律：`plan` 只在 §6.1 规定的两阶段快照点生成，对帧中可变字段的原读取点保持原语义或经 Integrator 等价评审；`CL-ROUTE-01` 与 `CL-SCOPE-01` 禁止改变路由真值；`CL-B3` `V-GFX` 验证进出 Play 与 active resize 帧产出 | `RrCandidate` 与 `RrActive` 分开命名（`D-CL-10=A`）正是为了防止把候选态误当激活态替换所有判断 |
| `RSK-15` | 借清理顺手“修复”历史已知的 Mixed GI 闪烁或调整曝光/jitter/MV 尺度/矩阵符号 | Wave 3 各 Lane | 渲染画质与降噪引导信号发生未授权偏移，上游 `C-` 契约失配且难以用“清理等价”自证 | `D-CL-10` 默认 A 只登记不根治；§6.4 把 jitter 符号、MV 尺度、曝光域等列为不改语义区；`CL-GOV-01` 语义与结构分离 + `D-CL` 行为变更隔离流程 | 任何子代理发现疑似渲染 bug 只能记入 `lane-report.json` 的观察项，不得直接在清理 patch 里修 |
| `RSK-16` | Bypass 掩码集中化时漏掉特殊降噪分支（如 Area Light 刻意不旁路、不可达 SSGI 保留分支）或把 `RRBranchProbe` 诊断态混进生产旁路 | Wave 3 `CL-T-10` | 特定灯光/降噪器误走经典路径或误走 RR 旁路，产生噪点/黑块且常规截图不易发现 | `CL-BYP-01` 与 §6.2 特殊项清单；`BypassMaskEquivalenceTests` 对每个被替换原布尔表达式做输入维度等价矩阵断言；`CL-T-10` 禁碰 `RRBranchProbe.cs` 且 `CL-B3` 前跑 `Tests/Runtime/RayTracingRR` 源码断言预检 | 矩阵覆盖维度若遗漏某字段组合，测试会给出虚假等价——所以要求先抄录原表达式再列全输入维度 |
| `RSK-17` | 三维格式事实表（`LogicalTypedDxgi`/`StorageBackingDxgi`/`NativeTagDxgi`）混用 typeless backing 与 typed view 格式 | Wave 2 `CL-T-07`、Wave 3 `CL-T-09`、§4.4.3 归口 | 资源注册格式族校验失败、SR/RR 输入 tag 不匹配或 Streamline evaluate 拒绝 | `CL-FMT-01` 强制三字段分离与单源 `format_facts.json` 生成 C++/C#；生成器确定性字节测试；`sameUnityStorageFamily` 等纯函数先做纯搬移、逻辑切到查表时另起独立切片并做逐分支等价测试 | 本清理优先“先收口位置、后切换查表数据源”，两个动作不在同一合并单元内混改 |
| `RSK-18` | 子代理越界写非 `owned_files`、两个 Lane 改同一 `CMakeLists.txt`、偷开 Unity 抢工程锁或手写随机 `.meta` GUID 撞车 | Wave 1–3 所有并发 Lane | 静默覆盖另一 Lane 成果、Unity Library 锁冲突崩溃、资产 GUID 冲突断引用 | `CL-PAR-01`：发车前 `check_parallel_ownership.py` 验证两两交集为空 + `interface_freeze_sha256`；交活后全仓文件哈希差集减去在途 `owned_files` 并集非空即拒收（§8.5）；子代理禁开 Unity、禁生成 `.meta`，Integrator 在独占刷新窗口统一生成并回填 SHA256 | `Library/`、`Temp/`、`Logs/`、`obj/` 属允许变化目录（排除在越界判定外）；用户保护脏文件单独列 `protected_preexisting_dirty` 永不放行 |
| `RSK-19` | 拆文件时把违规新代码塞进 grandfather 清单或借 `.cpp` 拆分扩大祖父豁免总规模 | Wave 2–3 `CL-B2` | 受限 C++ 方言形同虚设，新代码继续引入异常/`new`/隐式转换等史山模式 | `CL-CPP-01` §3.2 grandfather 单调缩小规则与 `CL-B2` 祖父代码行数映射配额不增检查（旧 grandfather 条目移除、新文件只能继承对应原块配额）；纯搬移新建文件如清理完毕应直接进 `strict` 并移出 grandfather | `check_dialect.py` 声明词法扫描覆盖边界，不宣称替代完整 AST 分析；strict 文件用编译器 `/WX` 做第二道兜底 |
| `RSK-20` | Wave 1–4 增删测试或改 `[Explicit]` 后，只盯 `failed == 0` 忽略 `total`/`skipped` 变化，把测试消失当成通过 | 每次 `CL-B3`/`CL-B4` | 测试覆盖悄悄缩水（例如删 10 个非 Explicit 用例后剩余全绿）且无人察觉 | `CL-PROBE-01` §7.4 `test_delta_manifest.json` 强制 `after == before - removed + added` 与 `skipped` 对 Explicit 增删逐项对应；`CL-B3`/`CL-B4` 合并全部 manifest 后用无 `testFilter` 的全量非 Explicit `V-EM` 核对 `total`/`skipped`/`failed` 三重数字与基线失败集合差 | `expected_total_before` 必须取同一轮合并前真实 `V-EM` 结果而非手填，防止基线本身漂移 |
| `RSK-21` | 验证脚本或过滤器误匹配正式 B2/B3 取证、Explicit SDK 探针测试，或批处理 `camera.Render()` 触发不完整管线初始化被误判为宿主失败 | `CL-B0`、`CL-B3`、`CL-B4` | 消耗正式授权会话预算、产生误导性 FAIL 污染基线、或误报假缺陷导致错误返工 | `CL-SCOPE-01` 正式预算保护；`CL-VAL-01` `V-EM`/`V-PM` 明确非 Explicit 与排除清单、XML 新鲜度与 `</test-run>` 收尾检查；图形化等价性统一走 `V-GFX`（临时 `-executeMethod` 驱动 + 结果文件成功字段与退出码双判据；原 `DlssRRLocalAcceptance` 已删除） | `V-GFX` 的 `LocalPass` 只是本地生命周期/宿主等价证据，不代表正式画质验收 PASS（`CL-SCOPE-01`） |
| `RSK-22` | 无 Git commit 工作流下做 `git reset --hard`/`git checkout --` 回滚冲掉前序未提交成果；或 Unity/Player 构建改写 `GraphicsSettings.asset`/`QualitySettings.asset` 后未恢复用户跑前字节 | 所有 Wave（尤其 Wave 4 删除与 `V-PLAYER`） | 用户原有未提交修改或前几波已验收成果永久丢失；保护资产 diff 污染后续 commit | `V-ASSET` 以 **pre-run 用户现场字节** 做 sha256 快照与恢复（不是恢复成 git HEAD 字节，保留用户原有 `GraphicsSettings.asset` 未提交改动）；Wave 4 删文件前先复制完整字节到 `retired-backup/<TaskId>/`；§9.7 回滚只用本轮备份字节，全程禁用 `git reset`/`git checkout --`；`CL-GIT-01` 只按精确路径 `git add` 且默认不提交不推送 | 用户若在验证中途手动打开 Unity 改了资产，先暂停验证与 Owner 协调（`CL-B3` 进入条件已禁止他进程并发打开同一工程） |

**风险复审触发点**：每次 `CL-B1`、`CL-B3` 与 `CL-B4` 收尾时，Integrator 在 `HANDOFF.md` 执行记录中把本轮实际触发过或接近触发的 `RSK-NN` 列出来并附对应证据链接；若出现新失效模式且现有 `RSK-*` 未覆盖，追加新 `RSK-` 编号（单调递增、不复用已删除编号）并在对应 `CL-*` 契约中检查是否已有机器判据兜底（没有则先补 `D-CL` 或设计修订，不在风险表里写口头要求代替契约）。

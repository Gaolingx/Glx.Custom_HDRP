# 03 · DLSS-SR Streamline 迁移最终设计文档

**迁移基线：`f3e1531a45be39b58d48aee0eae16d368190e2f8`（2026-12-24）**  
**复核时 HEAD：`cf19a6dcd001dae6b62a72c6abe2cae725e15d60`。二者之间仅 `PLAN/02-DLSS_RR-Integration/validation/B2/RunSummary.md` 增加 12 行隔离展示记录；RR 仍为 B2 NOT PASSED。`PLAN/02` 相对 HEAD 无本地改动。**  
**状态：设计冻结候选（SR-B0 未签收；本文修订需经 owner review 后才可签收）。仅新增本目录文档，不修改 `PLAN/02-DLSS_RR-Integration` 的冻结契约、代码证据或验证证据。**  
**范围：在保留 NVUnityPlugin 作为对照 baseline 的前提下，将 HDRP 的 DLSS-SR 逐步迁移到 Streamline SDK，复用 RR 已有的 native/runtime/资源生命周期基础设施；最终退役 NVUnityPlugin，并完成 SR/RR 联合调试与回归。**

本文是本任务唯一的 SR 迁移契约定义处。`research.md` 只记录外部出处和源码事实；`todolist.md` 只拆分任务、owner、依赖和 barrier；`HANDOFF.md` 只记录状态和后续操作。四份文档冲突时以本文为准。

---

## 0. 契约索引与治理边界

### 0.1 本任务契约索引

| 契约 ID | 内容 | 唯一定义处 |
|---|---|---|
| `SR-SCOPE-01` | 迁移范围、baseline、平台和退役策略 | §1 |
| `SR-DEP-01` | SR/RR 双路径依赖方向和禁止的跨 feature 依赖 | §2 |
| `SR-NATIVE-01` | Streamline native bridge 的双 feature 结构 | §3.1 |
| `SR-ABI-01` | SR 专用 C ABI 与 RR ABI 隔离 | §3.2 |
| `SR-INIT-01` | 一次 Streamline session、feature load 和二进制集合 | §3.3 |
| `SR-LIFE-01` | SR viewport、frame ticket、资源世代和退役顺序 | §3.4 |
| `SR-RES-01` | SR 输入/输出资源和资源状态契约 | §4.1 |
| `SR-CONST-01` | SR options、曝光、jitter、MV 和 reset 契约 | §4.2 |
| `SR-DRS-01` | SR 动态分辨率和 optimal settings 契约 | §4.3 |
| `SR-HDRP-01` | HDRP SR 接入点和调用顺序 | §5.1 |
| `SR-BYPASS-01` | SR 与 RR bypass 的隔离矩阵 | §5.2 |
| `SR-PASS-01` | 双模式 `DLSSPass` 的职责和模式裁决 | §5.3 |
| `SR-UI-01` | 配置、Editor UI、Debug UI 和 baseline 标识 | §6 |
| `SR-FAIL-01` | SR 失败、fallback、fault latch 和模式切换行为 | §7 |
| `SR-VAL-01` | SR 单路径、RR 回归和联合调试的验证口径 | §8 |
| `SR-BARRIER-01` | SR-B0 至 SR-B4、宿主准入门和停止条件 | §9 |
| `SR-RETIRE-01` | NVUnityPlugin 退役候选与验收顺序 | §10 |

### 0.2 RR 冻结契约引用规则

DLSS-RR 已有契约仍由 `PLAN/02-DLSS_RR-Integration/docs/DESIGN.md` 的 `C-*` 唯一定义。本任务不得重新定义或修改以下内容：

- RR native C ABI、RR ticket、RR frame token、RR 资源生命周期和 Present 门禁；
- RR 的 guide coverage、hit-distance、exposure、jitter/MV、fallback 和三模式 pass 矩阵；
- RR 的 HDRP bypass、producer readiness、`BeforePost` 唯一交接点；
- 已有 RR 验证 XML、raw evidence、B0/B1/B2 证据和其判定口径。

SR 只新增自己的 feature、options、frame descriptor、SR resource tags 和 SR 状态；共享代码必须通过回归证明不会改变 RR 的已冻结行为。

### 0.3 不修改范围

本任务执行期间不得修改：

- `PLAN/02-DLSS_RR-Integration/docs/**`；
- `PLAN/02-DLSS_RR-Integration/validation/**`；
- 已有 RR 验证 evidence 和 raw evidence；
- 用户当前未提交的 `ProjectSettings/ProjectSettings.asset`、`ProjectSettings/QualitySettings.asset`，除非后续明确授权且另有独立变更说明。

`PLAN/03-DLSS_SR-Integration/docs/**` 是本任务新增的规划文档目录，不得把运行期 XML、截图、DLL 或 SDK 二进制放入该目录。

---

## 1. 范围、目标和硬边界（`SR-SCOPE-01`）

### 1.1 目标

1. 保留现有 NVUnityPlugin SR 作为**可复跑的 baseline**（以 B0 封存验证为前提），用于图像、分辨率、jitter/MV、曝光、reset、注入点和性能对照。
2. 新增 Streamline SR 后端，使用 `kFeatureDLSS`，而不是复制 RR 的 `kFeatureDLSS_RR` 逻辑。
3. 复用 RR 已有的：
   - Streamline session/device 绑定和安全加载框架；
   - native render-event/ticket/queue/lifecycle 框架；
   - D3D12 resource descriptor、状态恢复和 fence/世代管理；
   - Runtime 的支持查询、请求/激活状态、失败 latch、retry、日志和测试 fake 习惯。
4. HDRP `DLSSPass` 继续保留 SR/RR 两套 feature-specific backend；不把 SR 和 RR 合并成一个共享 options/context/frame path。
5. SR 迁移过程中 RR 代码、RR guide producer、RR bypass 和 RR 合同保持行为不变；共享基础设施的每次改动必须先通过 RR 回归。
6. 最终在 Windows x64 + D3D12 + RTX + Unity 2022.3.62f1 + HDRP 14.0.12 下完成：
   - Streamline SR 独立运行；
   - NVUnityPlugin baseline 与 Streamline SR 对照；
   - RR 既有路径回归；
   - SR/RR/Classic 模式切换与失败回退联合调试；
   - Editor 与 Standalone Player 分开验证；
   - NVUnityPlugin 从最终生产路径退役。

### 1.2 平台范围

| 范围 | 状态 |
|---|---|
| Windows x64 + D3D12 + RTX | MVP 必须支持 |
| Unity Editor PlayMode | 在宿主准入门关闭前只作为 diagnostic/isolated scope（真实 SDK 运行仍服从 §3.5）；生产 active 须先按宿主准入门单独签收 Editor 路径，Editor 证据不能替代 Player 证据 |
| StandaloneWindows64 Player | MVP 必须独立验证；生产 active 须先关闭 Player 宿主准入门 |
| D3D11/Vulkan/Linux/Android | 本任务不承诺；退役前必须形成 owner 签收的“已支持/保留替代/批准停止支持”处置表，验证回退不等同批准停止支持 |
| XR | SR baseline 有 XR view copy 逻辑；Streamline SR 先完成非 XR，再单独完成 per-view/XR barrier；退役前同样进入上述平台处置表；RR 既有 XR 非目标不改变 |
| Path Tracing | 服从 RR 既有限制；SR 不为 Path Tracing 添加新的隐式支持 |

当前 native bridge 是 Windows x64/D3D12 设计。不要把“Streamline SDK 宣称跨 API”当作本项目已经实现了 D3D11/Vulkan/Linux。

### 1.3 非目标

- 不重写 RR 已有 native ABI，不把 RR 的 `glx_rr_*` 直接改名成 SR/RR 泛化 ABI。
- 不把 SR 的资源 guides 扩展成 RR guides；SR 不需要 `specularHitDistance`、`colorBeforeTransparency`、SSS guide 或 RR coverage profile。
- 不改 RR 的 ray tracing bypass、RTGI/RTR/RTAO/RTSSS producer 或 guide 公式。
- 不在同一相机同一帧同时执行 SR 和 RR；RR active 后不得再执行 SR。
- 不以 Streamline SR 的成功来证明 RR 生产 evaluate 已经通过；SR/RR 的证据必须分别记录。
- 不把开发版 DLL、临时 App ID、未签名二进制或外部 raw evidence 放入发布产物或 Git 文档目录。
- 不把隔离合成、经授权的隔离 HDRP 对照、或宿主未关闭路径宣称为生产 Streamline SR active。

### 1.4 baseline 原则

NVUnityPlugin baseline 需要固定以下对照输入：

- 相同场景、相同相机轨迹、相同输出分辨率、相同曝光序列；
- 相同 quality/mode、sharpness、injection point、DRS 设置；
- 相同 TAA jitter 生成源、MV 纹理、depth、color、bias mask；
- 相同 reset/camera cut/resize/mode switch 事件；
- 同一运行内记录 `Requested/Active/backend/outcome/input/output/jitter/MV/preExposure/reset`。

baseline 只能作为对照路径，不能和 Streamline 在同一进程同时初始化或同时持有同一 GPU feature context。

当前仓库 `Packages/manifest.json` 未声明 NVIDIA 模块，NVUnityPlugin 是条件编译下的源码依赖；现有 `B1SR`/`W2SRFallback` 证据来自旧配置。**SR-B0 必须在修改任何 SR 接线前，先封存一个可复跑的隔离 baseline（独立副本或独立配置）并验证启动**；若暂时无法复跑，必须在 B0 记录缺口，不得把未复跑的旧证据或旧 `SRFallback` 结果当作 Streamline SR 对照通过。

---

## 2. 解耦架构和依赖方向（`SR-DEP-01`）

### 2.1 目标分层

```text
HDRP Runtime
  ├─ DLSSPass facade
  │   ├─ DLSSSRViewBackend      # SR 专用 options / viewport / frame / history
  │   └─ DLSSRRViewBackend      # 现有 RR 路径，契约和行为保持不变
  ├─ SR HDRP integration         # DRS、SR injection point、SR resource bundle
  └─ RR HDRP integration         # preflight、bypass、guide、RRBeforePost
          │
          ▼ 只引用 Contracts / feature-neutral DTO
Glx.DLSSRR.Contracts
  ├─ 现有 RR DTO、接口、状态和 ticket（不破坏）
  ├─ SR DTO、SR resource semantic、SR options、SR snapshot
  └─ shared feature route / backend capability DTO
          │
          ▼
Glx.DLSSRR.Runtime
  ├─ RRRuntimeService              # 现有 RR 状态机，保持语义
  ├─ SRRuntimeService              # 新增 SR 状态机，不读取 RR guide 数据
  ├─ DualFeatureCoordinator        # 只负责模式互斥和 backend 选择
  └─ shared native session/ticket adapter
          │
          ▼ C ABI
Glx.DLSSRR.Native
  ├─ shared Streamline session/device/host/lifecycle
  ├─ SR feature adapter: kFeatureDLSS
  └─ RR feature adapter: kFeatureDLSS_RR
```

### 2.2 依赖不变量

1. HDRP 不直接引用 Streamline 头文件、Native DLL 或 `Glx.DLSSRR.Runtime`；只能引用 Contracts 和注册的 feature service。
2. Contracts 不引用 HDRP 内部类型、`RenderGraph`、`TextureHandle`、`CommandBuffer` 或 Streamline 类型。
3. SR backend 不读取 RR guide coverage、RR producer mask、RR content profile 或 RR hit distance。
4. RR backend 不读取 SR optimal settings、SR sharpness 或 SR baseline context。
5. Native shared session 只共享加载/设备/host/lifecycle；feature options、resource tags、viewport table、frame table 和 evaluate feature ID 分开。
6. `glx_rr_*` 的现有布局和错误语义不变。SR 使用新 ABI 命名空间/前缀，不把 SR 字段追加到已冻结 RR 结构尾部。
7. HDRP 只存在一个 mode coordinator；唯一裁决者为 Runtime 的 `DualFeatureCoordinator`，HDRP `DLSSPass` 只是 facade，不自行决定 feature 优先级。任何 feature backend 不能自行把 `RequestedMode` 改成另一个 feature。
8. 旧 NVUnityPlugin baseline 只能作为显式测试 backend；不能在 production Streamline session 中通过 fallback 再调用 `NVIDIA.GraphicsDevice`。

**现状边界（勘误）：** 当前 HDRP RR 仍是 preflight-only：`DLSSPass.Create` 固定 RR=false，`DLSSPass.RR.cs` 的适配器上报 `NotSubmitted`，RR 候选限制在 Windows D3D12 Editor 的主 Game 相机，公开业务 callback/submit 尚未接通，RR B2 NOT PASSED。下图 RR active 分支是目标契约，不是当前可依赖的实现；SR 迁移不得把 RR active 当作已有能力。

### 2.3 双模式流程

```text
RequestedMode
    │
    ├─ Off ───────────────► Classic HDRP / no DLSS
    │
    ├─ SuperResolution ──► SR support/preflight
    │                          ├─ pass ─► SR active ─► kFeatureDLSS
    │                          └─ fail ─► Classic fallback
    │
    └─ RayReconstruction ─► 现有 RR candidate/final preflight
                               ├─ pass ─► RR active ─► kFeatureDLSS_RR
                               └─ fail ─► RR contract 指定的 Classic/spatial fallback
```

SR failure 不自动在同一帧转 RR；RR failure 不自动在同一帧转 SR。下一个模式切换必须经过新的 request revision、viewport/history reset 和对应 preflight。

---

## 3. Native Plugin 设计

### 3.1 双 feature native bridge（`SR-NATIVE-01`）

现有 `GlxDLSSRR.Native` 继续作为 DLL 名称和构建入口，原因是 RR 已经有 ABI、验证和目录约定。新增 SR 不是新建第二个 Streamline session，而是在同一 native module 内增加 feature adapter：

```text
GlxDLSSRR.Native
  SharedSession
    ├─ trusted binary loader
    ├─ slInit / slShutdown
    ├─ slSetD3DDevice
    ├─ adapter LUID / device generation
    ├─ host callback / Present integration
    └─ shared command state restore

  SrFeatureRuntime
    ├─ kFeatureDLSS
    ├─ SR support / requirements / version
    ├─ SR viewport table
    ├─ DLSSOptions
    ├─ SR resources/tags
    └─ SR evaluate/fallback

  RrFeatureRuntime
    ├─ kFeatureDLSS_RR
    ├─ existing RR viewport/table
    ├─ DLSSDOptions
    ├─ RR guides/tags
    └─ existing RR evaluate/fallback
```

共享 session 只能被一个 owner 初始化和关闭；feature runtime 只能向 session 注册/注销自己的 feature。不得出现 SR service 和 RR service 各自调用一次 `slInit` 或各自 `slShutdown`。

### 3.2 SR ABI（`SR-ABI-01`）

保留现有 `glx_rr_*` 导出和结构布局。新增 SR 前缀导出，建议使用以下语义（最终符号名以实现阶段 C ABI review 为准）：

| SR API 族 | 作用 | 说明 |
|---|---|---|
| `glx_sr_session_support` | 查询 `kFeatureDLSS` | 不使用 RR 的 guide/profile 结果 |
| `glx_sr_create_viewport` | 创建逻辑 viewport | camera/view 独立；不直接执行 SDK evaluate |
| `glx_sr_allocate_viewport` | 绑定 DLSS SR resources | 必须在首帧 tags/固定的同批交接中完成 |
| `glx_sr_release_viewport` | 停收并释放 viewport | 服从 fence、receipt、host ack 顺序 |
| `glx_sr_get_optimal_settings` | 查询 SR optimal/min/max 输入尺寸 | 用于 HDRP DRS scaler |
| `glx_sr_submit_frame` | 提交 SR frame ticket | 只含 SR resources/constants/options |
| `glx_sr_get_submission_result` | 查询 SR outcome | 与 RR ticket namespace 分开或显式 feature-tagged |
| `glx_sr_get_render_event_func` | 返回 SR/共享 render event | 不得复用导致 RR frame 混淆的 mutable pointer |

如果最终使用统一的 `glx_dlss_session_*` 初始化 API，必须通过版本化 structSize/ABI version 保护，并保持现有 `glx_rr_*` 兼容测试通过。不得直接在 `GlxRRFrameDesc` 中追加 SR 字段。

SR frame descriptor 至少包含：

```text
feature = kFeatureDLSS
viewportId
frameIndex / generation
quality mode / preset / output size
preExposure / exposureScale
camera constants / jitter / MV scale / reset
input color resource
output color resource
depth resource
motion vectors resource
optional bias/hint (`kBufferTypeBiasCurrentColorHint`) / exposure (`kBufferTypeExposure`)
fallback source/output information（全输出尺寸 fallback）
```

SR 不传 RR 的 albedo、specular albedo、normal roughness、specular hit distance、color-before-transparency、SSS guide 或 RR coverage mask。

### 3.3 Streamline 初始化（`SR-INIT-01`）

#### 3.3.1 feature load

Streamline 初始化必须在一次 session 内加载 SR/RR feature 集合。迁移期间采用两阶段策略：

1. **兼容阶段**：保留现有 `glx_rr_*` API 的 RR-only 诊断入口，确保原有 RR tests 和 N0/N3/N4 证据不受影响。
2. **联合生产阶段**：新增版本化 shared-session 初始化入口，由双模式 coordinator 一次声明 `{kFeatureDLSS, kFeatureDLSS_RR}`，再分别查询和创建 feature runtime。

联合 session 启动失败时，不能偷偷只启用 SR 或只启用 RR；必须返回明确的 feature/session failure。若需要单 feature diagnostic，必须在独立进程或独立 session 中执行。

#### 3.3.2 二进制集合

在现有签名/SHA 校验框架中新增并单独记录：

- `sl.dlss.dll`；
- `nvngx_dlss.dll`；
- 与已冻结 RR 集合对应的 `sl.dlss_d.dll`、`nvngx_dlssd.dll`、`sl.common.dll`、`sl.interposer.dll` 等；
- SDK release/development/production 组件集的版本、签名、哈希、App ID 和许可范围。

开发 DLL 只能进入本机 development staging；发行路径只允许经审核的 signed production set。Native bridge 不得通过关闭签名、跳过哈希或默认加载任意目录 DLL 来“解决”SR 初始化失败。

#### 3.3.3 support query

SR capability 查询至少区分：

- native DLL/Streamline plugin 缺失；
- D3D12 device 未绑定或 adapter LUID 不匹配；
- `kFeatureDLSS` requirements 不满足；
- driver/OS/GPU 不支持；
- DLSS SR plugin 加载失败；
- session 已由 RR/其他 backend 占用；
- Present/host integration 未关闭。

SR support 结果不能使用 RR 的 driver floor、RR guide readiness 或 RR content profile 作为判断条件。

### 3.4 SR 执行阶段、资源和生命周期（`SR-LIFE-01`）

#### 声明阶段

- 读取请求和 camera state（或宿主提供的不可变相机输入）；
- 计算并保存不可变帧参数（quality/mode/output、reset、preExposure、jitter/MV、fallback policy 等）；
- 只登记 RenderGraph 资源读写并保存句柄；不解析 RTHandle/native 资源、不冻结完整快照、不生成或交接 ticket、不执行 P/Invoke。

#### RenderGraph 执行回调（资源就绪、冻结与录制）

- RTHandle 可用后解析实际资源，核对 source/output/depth/MV、可选 exposure/bias hint、viewport 和 per-tag extent；
- 经 facade 冻结完整帧快照（含 resource descriptors、generation、frame index、reset 和 fallback policy），生成 viewport/frame ticket；
- facade 录制 `IssuePluginEventAndData` 或经审核的等效命令；HDRP 回调不直接 P/Invoke，也不读取可变 Runtime service；
- 由独立宿主在唯一 Unity 交接点提交完整批次；声明调用、录制或 facade 返回本身均不等于已交接。

#### Native render event 回调（消费冻结 ticket）

- 只消费已冻结 ticket，不读取可变 Runtime service；
- 获取 current frame token；
- 设置 SR constants/options；
- tag SR resources；
- 调用 `slEvaluateFeature(kFeatureDLSS)`；
- 恢复 Unity command list state/global bindings；
- 记录 SDK result、native event、Unity fence 和 output/fallback 状态；同帧下游消费按 §5.1 的 GPU 队列顺序与输出保证，不以 CPU 等待 fence 为条件。

#### 资源退役

SR viewport/resource 退役必须遵循（直接对齐 `PLAN/02` 已签收 `C-ABI-01` 的 `glx_rr_get_release_receipt`/`glx_rr_ack_host_retired` 顺序；SR 复用该退役机制时不得另定一套相反顺序）：

```text
stop accepting new SR tickets
→ drain issued tickets (prepare_release polls original tickets + real Unity fence)
→ commit one SR RELEASE / slFreeResources in the owned session
   (未尝试分配 → 不调用；尝试过但无法确认无清理义务 → 先清理或隔离)
→ matching release receipt (RELEASE succeeded + actual Unity fence reached)
→ Native drops its Unity underlying reference
→ Unity actually retires RTHandle
→ host ack (only after actual retirement)
→ only then reuse generation or shutdown shared session
```

独立宿主持有 lease 和票据，通过私有 `CommandBuffer` 在唯一交接点交给 Unity；只有明确从未交接的完整批次可取消，交接结果未知时停收、不取消、不重发。回执/ack 必须与同一世代键、handle 和预期 RELEASE 票据匹配；错配、迟到重放、设备丢失、`UINT64_MAX` 和超时均不是成功。逐票录制结果不能充当回执。

相机销毁、HDRP pipeline dispose、domain reload、device removal、Player exit 和 session mode switch 都必须走同一退役协议。不能因为 camera object 已经消失、CommandBuffer 已 clear 或 `Submit` 尚未观察到就推断 ticket 未交接。

### 3.5 Render event/Present gate 与宿主准入

当前 RR 的隔离证据已经证明许多 native queue/lifecycle 细节，但生产 Present/host gate 仍需独立签收。SR 不能绕过该门，且必须区分以下三种范围：

| 范围 | 用途 | 是否须先通过生产宿主准入门 | 可宣称的状态 |
|---|---|---|---|
| B2 synthetic isolated | 合成资源、真实 SDK/queue/fence 证据 | 否，实际运行仍须遵守锁版 SDK 要求 | isolated synthetic only |
| B3 HDRP diagnostic/isolated parity | 经 owner 授权的隔离 HDRP 路径与 baseline 对照 | 否，实际运行仍须遵守锁版 SDK 要求 | diagnostic/isolated scope only |
| 生产 active（宿主准入门） | HDRP 生产路径使用 Streamline SR | 是，按 Editor/Player 分别签收 | 仅对应宿主范围可宣称 production SR |

隔离不豁免 SDK 运行要求。锁版 SDK 的 manual hooking 要求每渲染帧恰好一次 `presentCommon()`，适用于隔离实跑。若没有受支持路径，真实运行标记 `Blocked`；确需诊断偏离时，须另行取得明确的 SR 专项授权，记录偏离内容、宿主、运行范围和限制。隔离授权不等于 SDK 支持、生产准入或沿用已有 RR 偏离授权。

**宿主准入门（Host Admission Gate，Editor/Player 分开）：**

- 位于对应宿主的生产 evaluate 之前，独立于 B2/B3/B4；Editor 与 Player 分别签收。
- Editor 与 Player 分开验证；Editor `GetSwapChain()` 返回空、Player getter 不等于 `presentCommon`，不得用其一替代另一。
- 必须有受支持的 Present/common 帧簿记证据：每渲染帧恰好一次 `presentCommon`（含 resize 前后）、resize、资源退役/关闭和有序 shutdown；或锁版 SDK 明确支持的无 swap-chain 会话契约及相应证明。
- SR 的 `slEvaluateFeature(kFeatureDLSS)` 通过不等于 host/Present 生命周期已通过；`Submit`、fence 完成、插件事件和隔离合成结果均不等同于 Present。
- 宿主准入门未关闭的宿主只能保留 diagnostic/isolated scope；不得作为 production SR/RR active path。B4 联合矩阵必须记录每个宿主的门状态；门未关闭时对应平台的生产 active 保持关闭，而不是由 B4 整体推断通过。

---

## 4. SR 输入资源与常量契约

### 4.1 SR 资源（`SR-RES-01`）

| 资源 | Streamline semantic | 尺寸 | 产生位置 | 必需性 |
|---|---|---|---|---|
| noisy/source color | `ScalingInputColor` | 当前 SR input/render resolution | HDRP `DoDLSSPass` source | 必需 |
| DLSS output | `ScalingOutputColor` | camera/output resolution | `GetPostprocessUpsampledOutputHandle` | 必需 |
| depth | `Depth` | input resolution | HDRP resolved depth | 必需 |
| motion vectors | `MotionVectors` | input resolution | HDRP resolved MV | 必需 |
| exposure（如接入） | `kBufferTypeExposure` | input/source 语义 | HDRP 曝光纹理 | 可选；是否绑定必须显式验证，缺失时 SDK 自动曝光语义见 §4.2 |
| bias/color hint | `kBufferTypeBiasCurrentColorHint`（SDK 语义，非旧插件 `BiasColorMask` 契约） | 与 SR input 语义一致 | `DoDLSSColorMaskPass` 的旧 mask 若保留需重新映射 | 可选；极性/范围/是否等价需实测确认，不得默认沿用旧 mask 含义 |

要求：

1. source/output/depth/MV 的 `nativeResource`、generation、width、height、逻辑格式、底层格式、resource state、lifetime 和当前 DRS 有效 extent 必须在当前 frame descriptor 中显式记录。锁定 SDK 指南要求 Dynamic Resolution 为每个 tagged resource 提供实际 extent；底层纹理分配大小、逻辑 subrect 和 extent 分开记录，不能把物理纹理大小直接当作有效 extent。
2. 输出资源不能与 input/depth/MV alias，除非 Streamline SDK 和本任务契约明确允许且有验证证据；默认拒绝 alias。
3. input resources 为 input resolution；output 为 output resolution；不能使用 RR 的“所有 guide 同输入尺寸”假设替代 SR 的输出尺寸规则。
4. 逻辑 typed view、底层 typeless storage 和命令录制状态要分开记录；不得把纹理对象的逻辑格式直接当作底层 DXGI resource format。
5. 具体颜色格式以 HDRP 运行期 `GetColorBufferFormat()` 和已签收的 camera-format evidence 为准；不能靠 NVUnityPlugin 能接受来推断 Streamline tag 一定可接受。
6. resource lifetime 至少覆盖从 tag 到 evaluate/fallback/fence 所需的区间；不能在 RenderGraph pass 返回后立即释放仍被 native ticket 引用的 RTHandle。
7. SR fallback 必须拥有可读 source 和可写 output；evaluate 失败且设备/命令状态安全时，由 native/host 记录一次全输出尺寸 fallback（空间上采样/独立 pass），不允许输出哨兵或未写缓冲；仅把低分辨率 source 直接 copy 到 output 不能作为全尺寸 fallback。
8. 资源 state 归属：锁定 SDK `ProgrammingGuideDLSS` 声明 Streamline 管理资源状态；该声明不能替代本项目对录制状态和恢复的验证。默认保留显式 state 记录，并在同一 command list 上建立/恢复；是否可省略显式转换必须由受控实测证据决定，不能只凭指南措辞。

### 4.2 SR options/constants（`SR-CONST-01`）

#### options

SR options 的字段映射由 `sl_dlss.h` 的锁定 SDK 版本决定，至少包含：

- quality mode：Quality/Balanced/Performance/Ultra Performance/DLAA；
- output width/height；
- HDR/color buffers mode；
- sharpness 或 SDK 对应 sharpen option。锁定 SDK 2.14.16 的 `sl_dlss.h` 将 `sharpness` 标为 deprecated（`SR_DEPRECATED_SHARPENING`）；旧 UI 的 sharpness 参数不能承诺与 Streamline 等效，需在 SR-CONST-01 实测中记录映射或限制；
- `useAutoExposure`、preExposure/exposureScale：锁定 SDK 中若未绑定 `kBufferTypeExposure`，即使 `useAutoExposure=false` 也会进入自动曝光模式；因此 exposure buffer 的绑定/省略必须显式验证并留证；
- alpha upscaling policy；
- preset：锁定 SDK 的默认 preset 为 J/K/L/M，E/F 为 deprecated；项目 UI 暴露的 preset 必须显式映射，不得把旧插件默认值直接当作 Streamline 默认值；
- reset/history policy只能由 frame constants/feature contract 单一来源写入，不能 options 和 constants 各自重置。

SR 不复用 RR 的 `DLSSDOptions`；RR 仍由现有 RR path 设置自己的 options。

#### constants

SR 需要显式验证以下字段：

- current/previous camera matrices；
- projection matrix 是否含 jitter；
- `jitterOffset` 单位为 render-resolution pixel，符号与轴向由 SR 真机 overlay/对照测试冻结；
- motion-vector texture 的存储单位、Y 方向、是否含 jitter，以及 `mvecScale`；
- depth inverted；
- motionVectorsJittered；
- camera position/orientation、near/far、FOV、aspect；
- reset on first frame/context recreate/out-of-range resize/camera cut/exposure domain change；范围内复用是否 reset 由实测证据决定；

现有 NVUnityPlugin 代码中的 `-taaJitter`、`-(inputWidth,inputHeight)`、`invertYAxis=1` 和 `MVLowRes` 只作为 baseline 事实，不得未经验证直接搬到 `sl::Constants`。SR 可以复用 RR 已通过的 matrix conversion/helper，但必须有 SR-specific contract test，因为 SR 的 DRS、注入点和历史路径不同。

#### exposure

HDRP 当前 `DoDLSSPass` 使用 `GpuExposureValue()` 的 clamp 作为参数来源。SR 迁移必须同时记录：

- source color 的曝光域；
- `preExposure` 的同帧来源；
- `exposureScale` 的含义和默认值；
- exposure reset/cut 与 SR history reset 的关系；
- 自动曝光、固定曝光、首帧和相机切换。

不能只把旧插件的 float 值转交 Streamline 就宣称曝光契约一致。设计必须显式覆盖 `kBufferTypeExposure` 是否绑定、`useAutoExposure` 组合、缺省自动曝光行为和固定/自动/继承曝光的同帧来源，并按 SR-VAL-01 留证。

### 4.3 SR 动态分辨率（`SR-DRS-01`）

SR 与 RR 的分辨率政策故意不同：

| 项 | SR | RR |
|---|---|---|
| 动态 DRS | 保留 HDRP baseline 行为 | 服从 `PLAN/02`，当前不支持运行中 DRS |
| optimal settings | `slDLSSGetOptimalSettings` | 现有 RR `slDLSSDGetOptimalSettings` 语义 |
| input size change | 范围内尺寸变化优先验证 extent 更新/复用；越界或不兼容时 viewport release/create/allocate + reset（默认保守重建，是否允许范围内安全 update 由实测决定） | 现有 RR 重建规则 |
| injection point | 继续支持 HDRP 既有配置 | RR 固定 `BeforePost` |
| quality/sharpness change | SR viewport/options revision | RR feature-specific revision |
| SR/RR switch | 停收旧 feature、排空、reset、新 feature | 同左，但不得跨 feature 复用 history |

`SetupDRSScaling` 必须通过 SR service 查询 optimal/min/max 设置，再驱动 `DynamicResolutionHandler`。每个 tagged resource 必须传递当前 DRS 有效 extent；范围外尺寸变化按 release/create/allocate + reset 处理，范围内是否可复用仅按实测证据决定。不能复用 RR 的固定输入 pin，也不能让 SR 候选状态误触发 RR 的 `BeforePostSpatialFallbackPass`。

---

## 5. HDRP 接入与 bypass

### 5.1 HDRP SR 接入（`SR-HDRP-01`）

#### 保留的接入点

以下 HDRP 结构保留，除 capability/backend 调用外不改语义：

- `DLSSPass.ViewResourceHandles` 和 XR copy helper；
- `HDRenderPipeline.PostProcess.cs` 的 `DoDLSSPasses` / `DoDLSSPass`；
- `DoDLSSColorMaskPass`；
- `DLSSInjectionPoint` 的 BeforePost/AfterDepthOfField/AfterPost；
- `SetCurrentResolutionGroup(...AfterDynamicResUpscale)`；
- `FinalPass` 跳过额外 spatial upsample 的入口；现状检查的是路由布尔值，Streamline SR 改按本节的 GPU 输出保证判定，失败按 §7 处理；
- `RequestGpuExposureValue`、postprocess reset 和 DoF stabilization；
- `HDCamera.RequiresCameraJitter` 的 SR candidate 逻辑；
- camera DRS setup 和 `HDDynamicResolutionPlatformCapabilities.DLSSDetected` 的外部接口。

#### 需要替换的接入点

| 当前位置 | 当前行为 | Streamline SR 改造 |
|---|---|---|
| `DLSSPass.SetupFeature` | 查询 `NVUnityPlugin`/`GraphicsDeviceFeature.DLSS` | 查询 SR service/native `kFeatureDLSS` support |
| `DLSSPass` constructor | 只取已有 NVIDIA device 并创建 `CommandBuffer`；`NVIDIA.GraphicsDevice` 的实际创建/获取在 `DLSSPass.SR.cs` 的 `SetupSuperResolution` | 构造器绑定 SR service facade；不创建/获取 `NVIDIA.GraphicsDevice`（`SetupSuperResolution` 由 SR capability 路径替换） |
| `BeginFrame` | 维护 `SRCameraState` | 维护 SR viewport/frame state，服从 shared lifecycle |
| `SetupDRSScaling` | 调用 `GraphicsDevice.GetOptimalSettings` | 调用 SR native optimal settings |
| `Render` | `NVIDIA.DLSSContext.ExecuteDLSS` | 生成 SR frame ticket 并在唯一交接点执行 `kFeatureDLSS` |
| SR Editor UI | 读取 `UnityEngine.NVIDIA.DLSSQuality` | 读取项目 Contracts enum，显示 backend/status |
| Debug view | `UnityEngine.NVIDIA.DebugView` | 新 SR/RR status view，不能引用 NVUnityPlugin |

#### SR RenderGraph resource policy

声明阶段只登记 RenderGraph 资源读写并保存句柄和不可变帧参数，不解析原生资源或交接命令。执行回调在 RTHandle 可用时解析句柄并通过 facade 录制；HDRP 回调不直接 P/Invoke，也不读取可变 service state。

#### SR frame resource handoff 与输出消费归属

- 执行回调把资源及录制上下文交给 facade。独立宿主持有 lease/ticket，Native adapter 核对实际 device/format/extent/generation；宿主在 §3.4 的唯一 Unity 交接点交出完整批次，不能把 `DoDLSSPass` 的声明调用或 facade 返回本身当成已经交接。
- 对同帧下游，已交接的 GPU 工作必须按已建立的队列顺序和资源依赖，在读取前保证完整写入真实 SR 输出或状态安全的全尺寸 fallback，并恢复消费所需状态。仅选择路由、录制事件或持有票据都不是该保证；无法保证时按 §7 处理，未知交接或状态不可恢复时不得消费该输出，也不能擅自追加 fallback。
- GPU fence 完成用于 CPU 读回、验收和退役，不作为同帧下游录制的 CPU 等待条件。分辨率组切换与 FinalPass 跳过额外上采样依据上述输出保证，而不是只看 SR 路由布尔值；fallback 不得覆盖后续 UI/HUD。

| 注入点 | 资源可用点 | 唯一交接调用 | 输出有效与消费 | 分辨率组 / FinalPass |
|---|---|---|---|---|
| BeforePost | StopNaNs/DynamicExposure 之后，source color、resolved depth/MV、bias/hint 与曝光输入同帧就绪 | BeforePost DLSS 执行回调经 facade 录制，由宿主唯一交接 | 按上述 GPU 依赖与输出保证交给后续 post | 有全尺寸输出保证才切到 `AfterDynamicResUpscale`；避免重复上采样 |
| AfterDepthOfField | DoF 之后，post-DoF source color 与同帧 depth/MV 就绪 | AfterDoF DLSS 执行回调经 facade 录制，由宿主唯一交接 | 按同一保证交给后续 post | 保留既有注入点的分辨率组语义，以输出保证为切换条件 |
| AfterPost | 后处理末段的 source color 就绪，尚未进入 FinalPass/UI 合成 | AfterPost DLSS 执行回调经 facade 录制，由宿主唯一交接 | 按同一保证交给 FinalPass；不覆盖 UI/HUD | 有全尺寸输出保证才跳过 FinalPass 的额外上采样 |

具体 callsite 顺序在 B3 首个切片以源码复核冻结；任何注入点的顺序变化都属于 `SR-HDRP-01` 契约变更。

### 5.2 bypass 隔离（`SR-BYPASS-01`）

| 模式 | HDRP ray tracing/SSGI bypass | DLSS feature | DRS | 失败路径 |
|---|---|---|---|---|
| Classic/Off | 原 HDRP 行为 | 无 | 原配置 | 原 HDRP fallback |
| Streamline SR active | 不新增 RR bypass；经典光照/降噪保持 baseline | `kFeatureDLSS` | 保留 SR DRS | SR fallback 到 Classic spatial/原 HDRP 路径 |
| RR candidate/final active | 完全服从 `PLAN/02 C-MODE-01`；不执行 SR | `kFeatureDLSS_RR` | RR 固定策略 | 服从 RR C-FAIL-01 |
| RR 未成为候选 | 保持原路由的旁路行为 | 原 SR 路径仍可保留（若已请求且满足 SR 条件） | 服从原路由 | 按原路由处理 |
| RR 已 pin 后终检失败 | 服从 RR 既有契约 | 同帧不执行 SR | 服从 RR fallback | 走 RR 既有回退 |
| SR requested但SR support失败 | 不改变 RR 旁路 | 无 | 恢复 Classic DRS | Classic fallback，并记录 SR failure |

**既有行为保留：** HDRP 代码区分“RR 从未成为候选”和“RR 已 pin 后终检失败”（`HDRenderPipeline.cs` 早期分支与 `BeforePostSpatialFallbackPass`）。前者不阻止原 SR 路径；后者走 RR 既有 fallback，不同帧切 SR。不得为了 SR 迁移改写 RR preflight 或这两条分支；`RR > SR` 只用于同一请求/同一帧两者都声称候选时的仲裁，不替代 RR candidate preflight。

绝对禁止：

- SR active 时跳过 RR 经典 denoiser；
- RR active 时继续执行 `DoDLSSPasses` SR；
- RR 已 pin 后终检失败，却因 `cameraCanRenderDLSS` 仍为 true 而在同帧执行 SR；
- 为了让 SR 通过而修改 RR guide producer、RR hit-distance 或 RR preflight；
- 共享 helper 修改了 RR 的默认值、状态或资源退役行为却没有 RR regression。

### 5.3 双模式 `DLSSPass`（`SR-PASS-01`）

`DLSSPass` 作为 facade，内部保持两套 backend：

```text
DLSSPass
  ├─ CommonCameraResourceHelper
  ├─ CommonCameraExpiry/LifecycleShell
  ├─ DLSSSRViewBackend
  │    ├─ SR viewport
  │    ├─ SR options/constants
  │    ├─ SR resources
  │    ├─ SR DRS/optimal settings
  │    └─ SR submit/fallback
  └─ DLSSRRViewBackend
       ├─ 现有 RR preflight/camera binding（当前 HDRP 仅 preflight，`DLSSPass.Create` 固定 RR=false，适配器上报 `NotSubmitted`）
       ├─ RR guides/coverage
       ├─ RR viewport/options/constants（后续实现）
       └─ 现有 RR submit/fallback（当前公开 callback/submit 尚未接通；SR 任务不改其行为）
```

**唯一模式裁决与提交粒度（勘误）：**

- 唯一裁决者为 Runtime 的 `DualFeatureCoordinator`；HDRP `DLSSPass` 只是 facade。HDRP 现有 RR candidate/final preflight 仍是 RR 资格的唯一事实来源，裁决者只根据请求和候选事实选择路由，不复制或绕过 RR preflight。
- 路由互斥键为 `(cameraId, frameId)`，`frameId` 由宿主统一标识相机帧，不使用 feature 自己的帧号。裁决者在首个批次交接前只确定一次 Classic、SR 或 RR 路由；同一相机帧的全部视图服从该路由，不因视图、资源世代变化或失败而另选 feature。
- 以 `(cameraId, frameId, viewId)` 防止同一视图的帧批次重复承诺；首帧 CREATE/ALLOCATE/EVALUATE 是同一批次的成员，不是多个批次。feature 与设备/资源世代用于票据身份校验，不参与路由分键或绕过防重。不同相机可各自裁决，且不改变 RR 既有适用范围。
- 切换顺序：停收旧 feature → 排空并完成旧 feature 资源退役（含匹配 receipt/ack）→ 新 feature preflight/setup → 新 feature reset；不复用旧 history/viewport/fallback descriptor。
- 裁决器不允许 SR service 自行激活 RR，或 RR service 自行激活 SR。

共享的只是：

- camera key/view count/expiry shell；
- RenderGraph resource helper；
- native session/device host；
- ticket/lifecycle primitives；
- status/logging shape。

不共享：

- `ViewState` 的 feature context；
- options struct；
- history/reset revision；
- resource semantic list；
- preflight inputs；
- fallback source semantics；
- mode-specific executor；
- feature ID 和 Streamline plugin handle。

原 `DLSSPass.SR.cs` 中的 `NVIDIA.DLSSContext`、`NVIDIA.GraphicsDevice`、`NVIDIA.DLSSTextureTable` 只允许在 baseline backend 中存在；Streamline backend 不得保留隐式引用。

---

## 6. 配置、Editor UI 和 baseline 管理（`SR-UI-01`）

### 6.1 配置

现有 HDRP asset/camera DLSS 字段可保留其序列化形状，以减少资产迁移；但这些字段不再直接表达 `NVIDIA.DLSSQuality` 类型。引入项目 Contracts enum 或稳定整数映射：

- quality mode；
- use optimal settings；
- sharpness override；
- injection point；
- allow DLSS/SR；
- backend selection 仅允许 development/test 显式设置，不作为发布资产的自由混用开关。

NGX `DLSSProjectId` 字段不能直接假设等于 Streamline App ID。迁移阶段要么新增明确的 Streamline App ID 配置，要么标记旧字段 deprecated 并由统一 runtime configuration 读取；生产 App ID/许可/有效期不写入普通代码默认值。

### 6.2 Editor UI

需要从 `ENABLE_NVIDIA_MODULE` 条件中解耦的 UI：

- HDRP Asset Dynamic Resolution / DLSS section；
- Camera `allowDeepLearningSuperSampling` 和 quality/sharpness/optimal settings；
- antialiasing fallback 提示；
- platform capability message；
- debug/status view。

UI 只能读取 capability snapshot 和 requested/active/outcome；不能直接调用 native、不能引用 `NVIDIA.GraphicsDevice`、不能通过 UI 操作 RR guide 或绕过 SR preflight。

### 6.3 baseline backend

baseline 只在独立测试配置中启用：

```text
Backend = UnityNVPluginBaseline
Backend = StreamlineSR
Backend = StreamlineRR
Backend = Auto (production: Streamline only)
```

- `UnityNVPluginBaseline` 不得和 Streamline session 同时初始化；
- baseline 结果必须标记 `backend=NVUnityPlugin`；
- Streamline 结果必须标记 `backend=Streamline` 和 feature ID；
- 发布构建移除 baseline backend 或由编译配置排除；
- baseline 的好坏不能改变 Streamline 的 active/fallback 状态。

---

## 7. 失败、fallback 和模式切换（`SR-FAIL-01`）

### 7.1 失败分类

| 阶段 | 失败示例 | 当前帧 | 下一帧 |
|---|---|---|---|
| capability | DLL、签名、support、driver、host 未通过 | SR inactive，Classic | 保持失败 reason，等待 retry/revision |
| preflight | 尺寸、格式、曝光、资源、MV/jitter、viewport 不一致 | 不发 SR evaluate；走 Classic | 不重复提交，除非 revision/retry |
| viewport create/allocate | SDK 创建/资源分配失败 | 不标记 SR active；设备/命令状态安全时交付全输出尺寸 fallback，否则停消费 | fault latch 或按 policy retry |
| queue/ticket | render event 未交接、过期、世代错误、结果未知 | 未交接完整批次可取消；结果未知则停收、保留 lease、不取消不重发；不假报 success | 停收并记录 queue failure，等待原回调/fence |
| evaluate | SDK evaluate 返回失败且状态安全 | 同帧交付全输出尺寸 fallback（空间上采样/独立 pass，非低分辨率直拷） | 记录 SpatialFallback/QueueFailed，下一帧按 latch policy |
| state restore | command list/global binding 恢复失败 | 视为 device/host failure；停止消费输出，不承诺写出；隔离资源 | 阻塞新提交，保留未退役资源 |
| device loss | fence `UINT64_MAX`/removed reason | 不执行成功 release；隔离 active generation；无 receipt/ack | 进程/host 边界收口，不自动假恢复 |
| release/receipt | 回执错配、迟到重放、超时、永久无回执、退出时未收口 | 不算成功；保持禁止复用；不取消已交接批次、不重发 | 超时/进程退出通知不视为完成；记录未收口并保留证据 |
| shutdown | 仍有 active ticket/resource lease | 延迟 shutdown | 只有匹配 receipt+host ack 后关闭 |

### 7.2 fallback 不变量

1. 输出可消费性按三态定义，不能互相替代：
   - **录制前拒绝**：设备/命令状态干净，走 Classic 原路径，不提交 SR ticket；
   - **状态仍安全时失败**：evaluate/viewport 等失败且 command state 可恢复，交付预先生成的**全输出尺寸**空间上采样 fallback；不能仅把低分辨率 source copy 到 output 当作 fallback；
   - **交接未知或状态不可恢复**：command state 恢复失败、queue 结果未知、设备丢失、`UINT64_MAX`、超时或永久无回执，停止消费输出、隔离 lease/世代，等待 host 收口；**不承诺该帧写出**，也不得假报成功或释放。超时、退出通知和 `UINT64_MAX` 均不算完成。
2. SR evaluate failure 与 RR evaluate failure 的 output/fallback 资源分别记录；不能共用同一个 mutable fallback descriptor。
3. fallback copy 的成功只说明 output 可用，不说明 Streamline evaluate 成功。
4. SR success 判定必须至少同时具备：SDK result success、实际 fence 达标、output 不是 fallback/哨兵/非有限值；具体 SR 证据矩阵见 `SR-VAL-01`。
5. RequestedMode 与 ActiveMode 分开记录；请求 SR 不代表 SR active，请求 RR 不代表 RR active。
6. mode switch 先停止旧 feature，完成旧 feature 的资源退役，再创建新 feature viewport；不复用旧 history。
7. 仅明确未交接的完整批次可取消；已交接但结果未知时停收、不取消、不重发。

---

## 8. 验证设计（`SR-VAL-01`）

### 8.1 SR baseline 对照矩阵

| 维度 | Classic | NVUnityPlugin baseline | Streamline SR | 目的 |
|---|---|---|---|---|
| 静态 | 必须 | 必须 | 必须 | 基础输出/格式 |
| 移动相机 | 必须 | 必须 | 必须 | jitter/MV/history |
| 移动刚体/蒙皮 | 必须 | 必须 | 必须 | object MV |
| camera cut/reset | 必须 | 必须 | 必须 | reset 语义 |
| resize/output change | 必须 | 必须 | 必须 | viewport rebuild |
| DRS scale change | 必须 | 必须 | 必须 | optimal settings/动态输入 |
| quality/mode switch | 必须 | 必须 | 必须 | context/viewport 重建 |
| BeforePost | 必须 | 必须 | 必须 | 输入域 |
| AfterDepthOfField | 必须 | 必须 | 必须 | post 顺序 |
| AfterPost | 必须 | 必须 | 必须 | final buffer/UI |
| transparency/particle | 必须 | 必须 | 必须 | color/depth/MV 资源 |
| UI/HUD | 必须 | 必须 | 必须 | UI 不被 SR 错误覆盖 |
| 多相机/SceneView | 必须 | 必须 | 必须 | camera key/expiry |
| XR | 作为独立 gate | baseline evidence | 后置 gate | per-view policy |

### 8.2 联合 SR/RR 矩阵

- SR requested + RR off：SR active 或 Classic fallback；RR ticket 数为零。
- RR requested + SR capability ready：RR 未成为候选时保留原 SR 路由条件；RR 一旦被 pin，该相机帧的 SR ticket 数必须为零。
- RR 已 pin 后终检失败：按 RR 既有契约 fallback，该相机帧不得出现 SR evaluate。
- SR evaluate fail：Classic fallback；不得自动发 RR evaluate。
- SR→RR：旧 SR drain/release/reset 后再 RR candidate。
- RR→SR：RR guide/viewport retire 后恢复 SR DRS/viewport/reset。
- `RequestedMode=Off`：两种 Streamline feature 都无 active ticket，HDRP Classic 恢复。
- native session failure：两 feature 都报告不可用；不得分别启动两套 session 绕过故障。

### 8.3 证据最低要求

每一条真实 SR evaluate 证据必须保留**同帧**：

- requested/active/backend/feature/outcome；
- input/output dimensions and formats；当前 DRS 有效 extent；
- options、useAutoExposure、preExposure、exposureScale、jitter、MV scale、reset；
- resource tag semantic、generation、state/lifetime；
- SDK result code；
- native/render event ticket；
- Unity/native fence；
- output readback 的有限值、哨兵计数、fallback 像素计数；
- 后续 Unity draw/dispatch 或 post/UI 状态恢复证据；
- Editor 和 Player 的运行环境、DLL 集合和日志哈希。

资源退役/关闭证据按**世代/票据关联**保留，允许发生在后续帧，不要求与 evaluate 同帧：匹配 RELEASE 回执、实际 fence 目标/完成值、host ack、RTHandle 实际退役、有序 shutdown。错配、迟到重放、超时、永久无回执和退出未收口保留为独立负例；不得把它们合并进“同帧成功”计数。

图像“看起来更清晰”、菜单出现 SR、support query 成功或 fallback 输出正常，都不能单独作为 Streamline SR evaluate 成功证据。

### 8.4 失败阈值与签收责任（勘误补充）

- **硬失败项（任一即失败）**：SDK result 与声明不符；同帧读回出现哨兵/NaN/Inf/未写缓冲；fallback 与预期不一致或仅低分辨率直拷；命令状态恢复失败；错误/迟到/不匹配的 fence 或回执；未交接/未知交接分类错误；RR regression 失败；使用未授权 SDK/App ID/DLL 或宿主门未关闭却宣称 production active。
- **差异签收**：画质、性能、VRAM、日志差异不能只以“画面相似”通过；每项差异必须有 owner、归因、证据路径和批准/保留记录。阈值与 ROI 方法在 B3/B4 开始前由 validation owner 与 HDRP owner 签收，不在运行后临时放宽。
- **既有测试影响（勘误）**：现有 `B1SR`/`W2SRFallback` 是 NVUnityPlugin baseline 测试，不等于 Streamline SR failure fallback；`Tests/PlayMode/WP-V/CameraRegressionTests.cs` 的 `RequireSRContext` 通过反射读取旧 `DLSSContext`，backend 切换后会失效。迁移时必须保留/封存旧测试，并在现有测试程序集新增 Streamline SR 分类与断言，不能改名复用旧结果。

---

## 9. Barrier、并行工作包和停止条件（`SR-BARRIER-01`）

### SR-B0：设计/环境门

输入：迁移基线 `f3e1531`、复核时 HEAD `cf19a6d`（RR 仍 B2 NOT PASSED）、RR `PLAN/02` 契约、Unity/HDRP/Streamline 版本、签名/许可/App ID 状态。  
输出：本文四份文档及本轮勘误、SR 资源/常量契约、文件 owner 与唯一写入权矩阵、baseline 对照矩阵、baseline 隔离副本可复跑封存记录（或缺口说明）、平台/XR 处置表、宿主准入门计划（Editor/Player 分开）、验证阈值/证据留存/清理规则。  
停止条件：发现要修改 RR 冻结契约、现有 evidence 或 Present policy；必须先停在 B0，不可由实现者自行解释。B0 签收前所有文档状态必须保持“设计冻结候选”。

### SR-B1：Native SR API/Runtime contract（no-evaluate）

并行：

- `SR-N`: `kFeatureDLSS` binary/session/support/optimal settings 的 no-evaluate ABI 与离线负例；
- `SR-C`: SR Contracts/Runtime fake/backend/state machine；
- `SR-V`: C ABI layout、resource descriptor、failure/fallback contract tests；
- `SR-U`: UI/config mapping 研究，不接 native。

准入：已有 RR native tests/ABI tests 不回归；任何共享 native/session 改动先跑 RR 快速回归。  
通过：SR API 可在 no-evaluate/mock 下完成 capability、viewport、optimal settings、ticket 和错误映射；**B1 不包含真实 render event/evaluate、真实 SDK 资源分配/退役执行**，这些属于 B2 授权范围。

### SR-B2：Native synthetic SR evaluate

范围：经 owner 授权的隔离环境；合成 input/output/depth/MV/exposure/bias hint，不接生产 HDRP guide；隔离实跑按 §3.5，不作为生产宿主准入证据。
通过：同一帧 SDK result + 实际 fence + 读回三项证据；失败三态（录制前拒绝/状态安全 fallback/未知或不可恢复停消费）分类正确；全输出尺寸 fallback 完整一致；command state restore 通过；资源按匹配 receipt → Native 放引用 → Unity 退役 → host ack 顺序关联留证（允许跨帧），独立负例覆盖错配/超时/永久无回执/设备丢失。  
禁止：把 RR synthetic evaluate 证据复用为 SR evidence；把 WARP 证据作为 RTX production 证据；把 B2 隔离结果写成生产 HDRP SR 或宿主门通过。

### SR-B3：HDRP SR integration / baseline parity

范围（经 owner 授权的隔离 HDRP 对照）：

- `DLSSPass.SR.cs` Streamline backend；
- SR DRS/optimal settings；
- SR injection points 与各注入点资源/输出归属；
- non-XR camera、SceneView（验证不误激活/不串历史）、多相机；
- 已封存的 NVUnityPlugin baseline 对照；
- Classic/SR/SRFallback 回归。

前置：B2 通过；每个宣布 production active 的宿主须先通过 §3.5 宿主准入门（Editor/Player 分别）。  
通过：SR Streamline 与 baseline 的输入/输出/历史/DRS/失败行为有可复核差异说明并按 §8.4 签收；无 RR 代码或证据回归。未通过宿主门的宿主只能报告 diagnostic/isolated scope。

### SR-B4：SR/RR joint debug and acceptance

范围：

- SR/RR/Classic mode arbitration 与互斥键；
- RR 未成为候选与已 pin 后终检失败的既有行为不被改变；
- RR 已 pin 后终检失败不执行 SR；SR failure 不执行 RR；
- SR↔RR reset/release/generation/切换顺序；
- Editor/Player 按宿主门范围分别记录；
- XR 后置 gate 与平台处置表；
- performance/VRAM/稳定性；
- RR 完整 regression 矩阵。

通过：联合矩阵、通过宿主准入后的 Player 生产 smoke、长期 resize/mode switch、故障/设备移除/退出路径均有证据。fake 可验路由、互斥和状态转换，不替代真实联合项；缺上游 RR 真实路径或授权、或缺必验宿主的准入时，对应必验项与 SR-B4 均记 `Blocked`，不得以跳过或诊断结果放行退役。**SR-B4 不包含 NVUnityPlugin 退役实施**；B4 通过只是进入 §10 退役候选的前提之一。

### 9.1 并行 subagent 规则

- 每个工作包只修改 owner matrix 指定文件。
- subagent 不修改 `PLAN/02`、`validation/**` 冻结证据或用户现有 ProjectSettings。
- 不同工作包不得同时改 `DLSSPass.cs` facade、Contracts 主接口或 native shared session；这些文件由 integration owner 串行合并。
- barrier 证据由集成者执行和归档，subagent 只提交代码/测试/研究结果。
- 两次连续 barrier failure 时暂停该波次，记录根因和重新分界；禁止降级判据或伪造 fallback。

---

## 10. NVUnityPlugin 退役（`SR-RETIRE-01`）

退役分“进入候选”和“候选验收”两段，避免把“引用清零、编译通过”写成开始退役的前提，形成循环依赖。

### 10.1 进入退役候选的前提

1. SR-B3 Streamline SR non-XR 对照通过；
2. SR-B4 SR/RR/Classic 联合矩阵通过；
3. 所有声明 production active 的宿主已分别通过宿主准入门（Editor/Player 分开）；
4. 现有 RR 回归未因共享 native/HDRP 改造受影响（RR 仍保持其已签收契约；RR 自身未通过的生产门不得被写成通过）；
5. Streamline production binary、App ID、许可、签名和打包路径已独立批准；
6. baseline 已封存在外置/隔离对照 fixture，且记录了回到 baseline 的 rollback 方法；
7. 平台/XR 处置表已由 owner 签收（已支持/保留替代/批准停止支持）；
8. 集成 owner 批准创建退役候选变更。

### 10.2 退役候选验收项（在独立候选变更上执行）

1. 生产路径引用清零或隔离到 baseline fixture：`NVIDIA.GraphicsDevice`、`NVIDIA.DLSSContext`、`NVIDIA.DLSSTextureTable`、`NVUnityPlugin`、`UnityEngine.NVIDIA.DLSSQuality`、`ENABLE_NVIDIA_MODULE`、`NVIDIADebugView`、旧 DLSS Project ID 语义；
2. 退役审计包含 Editor `RenderPipelineSettingsUtilities.cs` 的 DLSS keyword 过滤等隐式依赖，不能只查 Runtime；
3. `ENABLE_NVIDIA_MODULE` 移除后的 Runtime/Core/Editor/Tests 编译矩阵通过；无意外 `com.unity.modules.nvidia` 依赖；
4. `NVIDIADebugView` 有等价 Streamline 状态替代或明确删除；
5. clean checkout、clean Library/Player build 和空插件目录检查通过；运行时不再加载旧 NVIDIA DLL；
6. baseline 只保留在隔离对照 fixture/开发专用程序集/验证元数据中，不进入 Streamline production backend，也不使 production build 依赖 NVUnityPlugin；
7. 退役候选提交与 SR/RR 联合验证证据一一映射；
8. 集成 owner 批准合入与发布。

退役顺序：

```text
Streamline SR parity (B3，可在授权隔离范围完成)
→ 对应宿主准入（Editor/Player 分别，先于各自生产运行）
→ SR/RR joint acceptance (B4，含准入后的 Player 生产 smoke)
→ owner approves retirement candidate
→ retirement candidate: remove production refs, keep baseline in isolated comparison fixture
→ candidate audit: source/compile/package/runtime/rollback
→ owner approves merge/release
```

不得先删 NVUnityPlugin 再用“Streamline 尚未接通所以暂时关闭 SR”作为迁移完成状态。

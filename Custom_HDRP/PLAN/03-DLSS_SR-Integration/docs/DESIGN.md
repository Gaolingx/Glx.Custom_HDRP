# 03 · DLSS-SR Streamline 迁移最终设计文档

**迁移基线：`f3e1531a45be39b58d48aee0eae16d368190e2f8`（2026-12-24）**  
**本轮复核 HEAD：`73209a2557d4c45729f4bc74e1cb23f9a4508249`。迁移基线与复核 HEAD 用途不同；RR 当前状态、出处及宿主作用域见 `research.md`、`HANDOFF.md`，不以过时源码推断。**

**状态：SR-B0 契约已签收（2026-12-27，见 `HANDOFF.md`）。修改冻结契约须重审；本次签收不授权 evaluate 或生产宿主。`PLAN/02-DLSS_RR-Integration` 的冻结内容和验证证据不变。**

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
- 用户当前工作树的所有既有修改（不限 ProjectSettings；具体状态见 HANDOFF），除非后续明确授权且另有独立变更说明。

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

当前仓库 `Packages/manifest.json` 未声明 NVIDIA 模块，NVUnityPlugin 是条件编译下的源码依赖；现有 `B1SR`/`W2SRFallback` 证据来自旧配置。SR-B0 封存和缺口处置见 §11.5。旧证据或旧 `SRFallback` 不能当作 Streamline SR 对照通过。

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

**现状边界：** RR 本机 Editor/Development Player 证据及正式缺口见 `research.md`/`HANDOFF.md`。下图描述目标路由，不构成 RR 生产放行或 SR 的依赖承诺。请求来源与可能同时存在的两个意图以 §11.2 为准。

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

每次 Streamline session 初始化只接受一个显式、不可变的 feature profile，由唯一 SharedSession owner 在受信配置与授权核对后一次加载；用户开关不选择 profile，也不隐式重启 session。

| Profile | feature set | 用途与边界 |
|---|---|---|
| Existing RR-only | `{kFeatureDLSS_RR}` | 保留现有 `glx_rr_*` 入口、所有权和测试覆盖，SR 不修改其 ABI 或行为。 |
| SR-only | `{kFeatureDLSS}` | B2 合成和 B3 隔离对照使用独立进程，不加载 RR 或 NVUnityPlugin；不同对照 lane 分进程。按各自宿主、二进制、App ID 与许可单独准入后，才可用于主工程的显式 SR 路径；不依赖 RR 授权，不作为联合路径的替代。 |
| Joint | `{kFeatureDLSS, kFeatureDLSS_RR}` | B4 必验；由版本化 shared-session 入口一次声明两 feature 并分别建 backend；不合并 options、history 或 fallback。 |

联合初始化失败必须保留联合失败状态，不自动降为单 feature；现有 session 占用时不得另起第二个 session 或抢占已运行 RR。若要切换 profile，须先按 §3.4 退役并关闭旧 session，再在对应已授权的独立运行中初始化。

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
- 宿主准入门未关闭的宿主只能保留 diagnostic/isolated scope；不得作为 production SR active path，RR 独立遵循 PLAN/02。B4 联合矩阵必须记录每个宿主的门状态；门未关闭时对应平台的生产 active 保持关闭，而不是由 B4 整体推断通过。

---

## 4. SR 输入资源与常量契约

### 4.1 SR 资源（`SR-RES-01`）

| 资源 | Streamline semantic | 尺寸 | 产生位置 | 必需性 |
|---|---|---|---|---|
| noisy/source color | `ScalingInputColor` | 当前 SR input/render resolution | HDRP `DoDLSSPass` source | 必需 |
| DLSS output | `ScalingOutputColor` | camera/output resolution | `GetPostprocessUpsampledOutputHandle` | 必需 |
| depth | `Depth` | input resolution | HDRP resolved depth | 必需 |
| motion vectors | `kBufferTypeMotionVectors` | input resolution | HDRP resolved MV | 必需 |
| exposure（如接入） | `kBufferTypeExposure` | 独立 1×1 extent | HDRP 曝光纹理 | 可选；是否绑定必须显式验证，缺失时 SDK 自动曝光语义见 §4.2 |
| bias/color hint | `kBufferTypeBiasCurrentColorHint`（SDK 语义，非旧插件 `BiasColorMask` 契约） | 与 SR input 语义一致 | `DoDLSSColorMaskPass` 的旧 mask 若保留需重新映射 | 可选；极性/范围/是否等价需实测确认，不得默认沿用旧 mask 含义 |

要求：

1. source/output/depth/MV 的 `nativeResource`、generation、width、height、逻辑格式、底层格式、resource state、lifetime 和当前 DRS 有效 extent 必须在当前 frame descriptor 中显式记录。锁定 SDK 指南要求 Dynamic Resolution 为每个 tagged resource 提供实际 extent；底层纹理分配大小、逻辑 subrect 和 extent 分开记录，不能把物理纹理大小直接当作有效 extent。
2. 输出资源不能与 input/depth/MV alias，除非 Streamline SDK 和本任务契约明确允许且有验证证据；默认拒绝 alias。
3. input resources 为 input resolution；output 为 output resolution；不能使用 RR 的“所有 guide 同输入尺寸”假设替代 SR 的输出尺寸规则。
4. 逻辑 typed view、底层 typeless storage 和命令录制状态要分开记录；不得把纹理对象的逻辑格式直接当作底层 DXGI resource format。
5. 具体颜色格式以每个注入点实际的 source 与按 `GetPostprocessTextureFormat(camera)` 创建的 output（包含底层 resource）及已签收证据为准；不能靠 NVUnityPlugin 能接受来推断 Streamline tag 一定可接受。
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
- preset：项目可暴露范围、默认与映射见 §11.2；SDK 静态事实见 `research.md`；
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

基线源码顺序见 §11.3 与 `research.md`，B3 验证 Streamline 接线仍符合该顺序；顺序变动须重审 `SR-HDRP-01`。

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
       ├─ 现有 RR preflight/camera binding
       ├─ RR guides/coverage
       ├─ RR viewport/options/constants
       └─ 现有 RR submit/fallback（SR 不改变其行为）
```

**唯一模式裁决与提交粒度（勘误）：**

- 唯一裁决者为 Runtime 的 `DualFeatureCoordinator`；HDRP `DLSSPass` 只是 facade。HDRP 现有 RR candidate/final preflight 仍是 RR 资格的唯一事实来源，裁决者只根据请求和候选事实选择路由，不复制或绕过 RR preflight。
- 路由互斥键为 `(cameraId, frameId)`，`frameId` 由宿主统一标识相机帧，不使用 feature 自己的帧号。裁决者在首个批次交接前只确定一次 Classic、SR 或 RR 路由；同一相机帧的全部视图服从该路由，不因视图、资源世代变化或失败而另选 feature。
- 以 `(cameraId, frameId, viewId)` 防止同一视图的帧批次重复承诺；首帧 CREATE/ALLOCATE/EVALUATE 是同一批次的成员，不是多个批次。feature 与设备/资源世代用于票据身份校验，不参与路由分键或绕过防重。不同相机可各自裁决，且不改变 RR 既有适用范围。
- 切换顺序：新用户意图可先记录为 pending；`DualFeatureCoordinator` 在旧 feature 停收、排空及匹配退役 receipt/ack 完成前，不向新 feature 递交有效请求（尤其不得让新 RR 进入 early candidate/pin）。退役完成后的下一可用相机帧，才准入新 preflight/setup/reset；期间设备干净且无输出承诺走 Classic，未知或不安全按 §7。此门位于共享请求交接，不改 RR 自身的候选条件、pin 判据或已 pin 的回退。若不能保证在 pin 前门控，联合路径不得准入；不以同帧 SR 改写已经成立的 RR 决策。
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
   - **明确未交接且状态干净**：录制前拒绝或录制后明确未交接并取消整批；由 HDRP Classic 产出，若图已承诺全尺寸则按 §11.3 写同一目标；
   - **状态仍安全时失败**：evaluate/viewport 等失败且 command state 可恢复，由该批次受控分支交付**全输出尺寸**空间上采样 fallback；不能仅把低分辨率 source copy 到 output 当作 fallback；
   - **交接未知或状态不可恢复**：command state 恢复失败、queue 结果未知、设备丢失、`UINT64_MAX`、超时或永久无回执，停止消费输出、隔离 lease/世代，等待 host 收口；**不承诺该帧写出**，也不得假报成功或释放。超时、退出通知和 `UINT64_MAX` 均不算完成。
2. SR evaluate failure 与 RR evaluate failure 的 output/fallback 资源分别记录；不能共用同一个 mutable fallback descriptor。
3. fallback copy 的成功只说明 output 可用，不说明 Streamline evaluate 成功。
4. SR success 判定必须至少同时具备：SDK result success、实际 fence 达标、output 不是 fallback/哨兵/非有限值；具体 SR 证据矩阵见 `SR-VAL-01`。`slEvaluateFeature(eOk)` 只记录外层返回，不单独生成 `SR active` 或输出可消费保证。B2 用经授权的签名 SDK 证明底层失败可与当前批次关联，且在下游读取前完成安全全尺寸 fallback 或隔离停消费；要覆盖外层报错以及可能被外层掩盖的 NGX 失败。注入 adapter 返回错误只能验证已知错误分支，不能替代后一项。若无法通过受支持接口证明该保证，则 B2 对应项 `Blocked`，禁止将该路径接为生产 SR；不得靠解析异步日志、逐帧 CPU 等待读回或修改第三方 DLL 假定同帧可用。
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

- SR requested + RR off：SR active 或 §7 规定的失败处置；RR ticket 数为零。
- RR requested + SR capability ready：RR 未成为候选时保留原 SR 路由条件；RR 一旦被 pin，该相机帧的 SR ticket 数必须为零。
- RR 已 pin 后终检失败：按 RR 既有契约 fallback，该相机帧不得出现 SR evaluate。
- SR evaluate fail：按 §7 分类，只有仍安全且可恢复时才承诺全尺寸 fallback；不得自动发 RR evaluate。
- SR→RR：旧 SR drain/release/reset 后再 RR candidate。
- RR→SR：RR guide/viewport retire 后恢复 SR DRS/viewport/reset。
- `RequestedMode=Off`：两种 Streamline feature 都无 active ticket，HDRP Classic 恢复。
- Joint profile 初始化失败：两 feature 都报告不可用；不得分别启动两套 session 绕过故障。SR-only 与既有 RR-only 的范围见 §3.3.1。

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

输入：迁移基线 `f3e1531`、本轮复核 HEAD（文首）、RR `PLAN/02` 契约、Unity/HDRP/Streamline 版本、签名/许可/App ID 状态。

输出：本文四份文档及本轮勘误、SR 资源/常量契约、文件 owner 与唯一写入权矩阵、baseline 对照矩阵、baseline 隔离副本可复跑封存记录（缺口须记录且保持待签）、平台/XR 处置表、宿主准入门计划（Editor/Player 分开）、验证阈值/证据留存/清理规则。

停止条件：发现要修改 RR 冻结契约、现有 evidence 或 Present policy；必须先停在 B0，不可由实现者自行解释。B0 签收前所有文档状态必须保持“设计冻结候选”。

### SR-B1：Native SR API/Runtime contract（no-evaluate）

并行：

- `SR-N`: `kFeatureDLSS` binary/session/support/optimal settings 的 no-evaluate ABI 与离线负例；
- `SR-C`: SR Contracts/Runtime fake/backend/state machine；
- `SR-V`: C ABI layout、resource descriptor、failure/fallback contract tests；
- `SR-U`: UI/config mapping 研究，不接 native。

准入：B0 签收且 ABI/DTO 审查定稿；已有 RR native tests/ABI tests 不回归；任何共享 native/session 改动先跑 RR 快速回归。

通过：SR API 可在 no-evaluate/mock 下完成 capability、viewport、optimal settings、ticket 和错误映射；**B1 不包含真实 render event/evaluate、真实 SDK 资源分配/退役执行**，这些属于 B2 授权范围。

### SR-B2：Native synthetic SR evaluate

范围：经 owner 授权的隔离环境；合成 input/output/depth/MV/exposure/bias hint，不接生产 HDRP guide；隔离实跑按 §3.5，不作为生产宿主准入证据。
通过：同一帧 SDK result + 实际 fence + 读回三项证据；失败三态（明确未交接且状态干净/已交接且安全 fallback/未知或不可恢复停消费）分类正确；全输出尺寸 fallback 完整一致；command state restore 通过；资源按匹配 receipt → Native 放引用 → Unity 退役 → host ack 顺序关联留证（允许跨帧），独立负例覆盖错配/超时/永久无回执/设备丢失。

禁止：把 RR synthetic evaluate 证据复用为 SR evidence；把 WARP 证据作为 RTX production 证据；把 B2 隔离结果写成生产 HDRP SR 或宿主门通过。

### SR-B3：HDRP SR integration / baseline parity

范围（经 owner 授权的隔离 HDRP 对照）：

- SR 独立 Streamline backend 与 HDRP facade 的接线（文件归属见 §11.4）；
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

通过：联合矩阵、分别通过宿主准入后的 Editor 与 Player 生产 smoke、长期 resize/mode switch、故障/设备移除/退出路径均有证据。fake 可验路由、互斥和状态转换，不替代真实联合项；缺上游 RR 真实路径或授权、或缺必验宿主的准入时，对应必验项与 SR-B4 均记 `Blocked`，不得以跳过或诊断结果放行退役。**SR-B4 不包含 NVUnityPlugin 退役实施**；B4 通过只是进入 §10 退役候选的前提之一。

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
→ SR/RR joint acceptance (B4，含分别准入后的 Editor 与 Player 生产 smoke)
→ owner approves retirement candidate
→ retirement candidate: remove production refs, keep baseline in isolated comparison fixture
→ candidate audit: source/compile/package/runtime/rollback
→ owner approves merge/release
```

不得先删 NVUnityPlugin 再用“Streamline 尚未接通所以暂时关闭 SR”作为迁移完成状态。

## 11. SR-B0 契约附表

### 11.1 ABI 字段、版本与调用边界（`SR-ABI-01`）

以下冻结字段组、所有权和版本策略；符号拼写、字节偏移、最终 DTO 和 C/C# 对照在 B0 签收后、B1 前单独定稿。项目 ABI `v1` 与 SDK `DLSSOptions` v3 不同：新结构以 `uint32 structSize, abiVersion` 开头，Windows x64 C ABI，`Pack=8`、固定宽度数值、32 位枚举/布尔，资源指针只在 Native 边界，保留位写零。v1 未知版本、错误尺寸、非法枚举、错误 feature/世代一律拒绝并且不得改变状态；布局变化须新版本与明示兼容，不透传 SDK struct，不动任何 `glx_rr_*` 导出、布局或语义。

| v1 描述／调用族 | 字段组 | 唯一语义写入者 → 调用者/读取者 |
|---|---|---|
| Shared session init/support/status | host scope、feature set、device/LUID、device/session generation、binary-set/authorization ref；result、per-feature availability/version | Unity host 提供 host/device 事实，SharedSession 唯一写 session 状态；Runtime 只通过新版共享入口查询，RR 旧入口按既有契约 |
| SR options/optimal settings | project quality、preset、output W/H、HDR、alpha、exposure policy；返回 optimal/min/max W/H（SDK sharpness 仅诊断） | SR Runtime 写 options revision，Native 适配 SDK 并写返回值；HDRP 经 Contracts query 读取/应用 DRS，不直调 Native |
| SR viewport/config / create、allocate、prepare release | SR feature、camera/view 身份、viewport handle、session/device/resource generations、output dimensions、options revision | SR Runtime 写逻辑 camera/view 绑定；Native 写原生 viewport/世代、release 状态；由 Runtime marshaler 与 host 生命周期入口调用 |
| SR frame/constants / submit | route keys、request/options revision、viewport/世代、frame token 关联、当前/历史矩阵及 camera basis/clip/FOV/aspect、jitter/MV scale/flags、depth flags、reset、preExposure/exposureScale、资源集合与 fallback source/output refs | HDRP 提供同帧相机和资源事实；SR Runtime 唯一冻结 SR payload/reset；host 唯一交接整批；Native 回调只消费已冻结数据 |
| 每个 resource/extent | semantic、present flag、native ref、generation、allocation W/H、有效 x/y/w/h、logical view format、backing format、subresource/state/lifetime | HDRP 注册/交出逻辑句柄和 subrect；Native 唯一写底层观测和 tag/state；必需四项与可选两项按 §4.1 |
| result / receipt / ack | feature + session/device/viewport/resource generations + ticket/batch identity、handoff state、SDK result、outcome/output disposition、fence target/observed、release receipt identity、retired handle | host 写交接与实际退役 ack；Native 写执行结果、fence 与匹配 receipt；Runtime/诊断只读，不把录制当执行 |

### 11.2 显式开启、模式真值表与唯一写入者（`SR-UI-01` / `SR-PASS-01`）

HDRP Pipeline Asset 现有 `enableDLSS` 字段仅作为 SR 许可门；Camera 的 `allowDeepLearningSuperSampling`、Game camera、有效 DRS 与平台约束继续作为资格门。新增独立、默认 Off 的用户 SR 开关（Editor 用户菜单/PlayMode 与 Player 产品设置 API 使用同一持久化 schema）；Asset 配置、capability、后端注册、诊断 CLI 都不能代替生产用户选项。Editor/Player 入口在各自启动阶段加载用户选项，由对应宿主注册 SR provider；注册只表示可查询，不代表 active，卸载/丢失时停止接受新批次。`Requested` 与 `Active` 独立；拒绝报告准确原因且恢复 Classic 的 DRS/AA/上采样。不要改 RR 用户选项或其裁决入口。

| SR 意图（用户显式） | RR 意图／事实（只读 RR 合同） | SR 资格／旧代退役 | 相机帧裁决 |
|---|---|---|---|
| Off | 无请求或未成为候选 | 任意 | Classic；无 SR ticket |
| On | 无请求或未成为候选 | 未满足 | Classic，保留 SR 请求及拒绝原因；不新增 RR fallback |
| On | 无请求或未成为候选 | 满足 | SR；SR 后续失败按 §7，禁止转 RR |
| 任意 | 已 pin 且通过 RR 终检 | 任意 | RR 既有路径；不发 SR ticket |
| 任意 | 已 pin 但 RR 终检失败 | 任意 | RR 既有回退；不发 SR ticket，不重新裁决 |
| 任意 | 新意图为 pending，旧 feature 仍待退役 | 不得递交新请求 | 按 §5.3，在新 feature preflight（含 RR early pin）前门控；未交接且状态干净才走 Classic，未知/故障按 §7 隔离 |

当两偏好同时启用，只有 RR 实际取得候选资格才优先；RR 独占请求失败不能凭 SR capability 自动生成 SR 意图。`DualFeatureCoordinator` 唯一写 `(cameraId, frameId)` 路由，宿主提供统一 `frameId` 并唯一承诺 `(cameraId, frameId, viewId)` 的完整批次；generation/feature 只用于票据校验；RR candidate/final preflight 仍由既有 RR 实现唯一写入，本文只消费事实。用户设置唯一写用户意图；编辑 Inspector 只写序列化许可、质量等字段；SR provider 注册表唯一记录后端提供者；HDRP graph 唯一确定 SR 资源边/下游消费；Native 唯一上报执行与输出事实。

旧质量保留 Asset `DLSSPerfQualitySetting`、Camera `deepLearningSuperSamplingQuality` 的 `uint` 名称和已有值；Camera 仅在对应 override 打开时优先。项目枚举值独立于 SDK 数值，只有 adapter 做显式转译；默认 `0` 仍是 Performance，绝不是 Off。

| Serialized `uint` | 旧 Unity enum | 项目质量 → SDK mode |
|---|---|---|
| 0 | MaximumPerformance | Performance → `eMaxPerformance` |
| 1 | Balanced | Balanced → `eBalanced` |
| 2 | MaximumQuality | Quality → `eMaxQuality` |
| 3 | UltraPerformance | UltraPerformance → `eUltraPerformance` |
| 4（新增，无旧对应） | — | DLAA → `eDLAA`；须 native 1:1，不套旧倍率 |
| 其他 | 无定义 | 不重写资产，SR preflight 拒绝，Classic；不默认为任一 mode |

`eOff` 不是质量值；`eUltraQuality` 不对用户开放。首版 preset 使用 `eDefault`（非固定模型的承诺）；J/K/L/M 只在显式批准的诊断枚举中精确映射，A–I、N/O 不开放。保留旧 sharpness 序列化用于 baseline，不把已废弃字段映射为产品锐化承诺。Exposure tag 若使用，是独立有效 1×1 输入；缺 tag 或 `useAutoExposure=true` 均走 SDK 自动曝光，不等同 HDRP 固定曝光。未经 B3 取证不声明曝光或 bias 等效；旧 mask 默认不绑定，依赖该语义的数据未证明时拒绝 SR 或由 owner 签收明确不适用范围。

### 11.3 三注入点及输出责任（`SR-HDRP-01` / `SR-FAIL-01`）

```text
BeforePost:   scene → StopNaNs / DynamicExposure → [SR] → BeforeTAA custom → 后续 post → Final/UI
AfterDoF:     scene → BeforePost/TAA/custom → DoF（可能含 post-DoF TAA）→ [SR] → MotionBlur → Uber → Final/UI
AfterPost:    scene → DoF / MotionBlur / Uber / after-post custom / FXAA → [SR] → Final/UI
共用 [SR]:   该点 color + resolved depth + 同帧有效 MV [+ 独立 exposure/hint]
             → graph 声明 read/write → 执行解析/冻结 → host 唯一提交
             → Native SR 成功或安全全尺寸 fallback → graph 按 GPU 依赖消费
```

关闭 post/AA 时前两处是透传源上的调度点，不宣称存在曝光或 DoF pass；MV frame setting 关闭时基线的 black placeholder 不是已验证的 SR MV，拒绝投入生产 SR。AfterPost 的颜色域单独验证，不以 BeforePost 的 HDR 结论替代。FinalPass 只在已有全输出尺寸的可消费图上跳过额外上采样，UI 由 FinalPass 另行合成。

构图时若不能建立完整输出保证，直接保留 Classic 图，不切换分辨率组。已构建全尺寸消费者后，录制前拒绝或录制后明确未交接且整批取消，均必须由**构图时登记的条件 Classic 生产者**完整写同一全尺寸目标后才能继续；不得在执行回调临时返回低分辨率句柄。已交接且可恢复的执行失败，由 Native SR 执行器的 fallback 分支**一次**完整写同一目标；HDRP 不再补写。三分支互斥：已知未交接 → 选 Classic writer，已交接 → 仅 Native writer，未知/不可恢复 → 无 writer 承诺并禁止下游读取。后者要求可执行的下游提交门控或等效隔离证明，只有 GPU 依赖顺序、标志或日志不够；若宿主/注入点不能保证，不准入。CPU fence 是读取/销毁证据，不是同帧等待条件。

| 交接状态 | host 动作 |
|---|---|
| 明确未交接 | 只允许取消整批；已计划全尺寸下游时选预先登记的 Classic writer，保证同一目标写入 |
| 明确已交接 | 只消费原批次；不得取消/重发，按 §3.4 等待结果及退役 |
| 未知 | 停收、不中途取消、不重发、隔离 lease；等待原回执或故障收口，不承诺输出 |

### 11.4 保留／新增／退役路径（唯一写入权）

| 处置 | 路径或范围 | 唯一写入者 |
|---|---|---|
| 保留、只读 | `PLAN/02/**`、RR ABI/producer/preflight/宿主既有 feature 分支及原始证据；用户工作树原改动 | SR 无写入权；只引用 |
| 保留、SR 接线 | HDRP `DLSSPass.cs`、`HDRenderPipeline*.cs`、`HDCamera.cs`、Core `GlobalDynamicResolutionSettings.cs`、HDRP `HDAdditionalCameraData.cs`、共享 Asset/Camera Inspector、共享 Contracts/session/host、`DualFeatureCoordinator` | `SR-I` 串行写；对应 owner 评审 |
| 保留至独立候选；届时隔离 | `DLSSPass.SR.cs` 的旧 Unity 调用、`NVIDIADebugView.cs`、`DebugDisplay.cs` NVIDIA 注册、GlobalSettings 旧 Project ID UI、`RenderPipelineSettingsUtilities.cs` 旧 keyword 分支、Core/HDRP Runtime/Editor asmdef 的 NVIDIA module defines | `SR-I` 独立退役候选写；baseline 夹具及旧测试由 `SR-V` 保存，不删现有对照 |
| 新增 | `Native/GlxDLSSSR.*`（SR ABI/adapter），SR-only build/test/staging 清单 | `SR-N`；共享 build/session 文件仍 `SR-I` |
| 新增 | `Runtime/Contracts` 中 SR 独立 DTO/接口，`Runtime/DlssSR*.cs` 中 SR service/PInvoke/registry/bootstrap，独立 Player 宿主入口 | `SR-C`；共享主接口/宿主底座仍 `SR-I` |
| 新增 | HDRP `DLSSPass.StreamlineSR.cs` 和 SR-only 资源/DRS helper | `SR-H` |
| 新增 | `Editor/DlssSREditorHost.cs` 独立 SR 宿主胶水（`SR-C`）；`Editor/DlssSR*UI.cs` 与 SR 用户偏好/Inspector（`SR-U`） | 各列名文件各自唯一写入，不碰对应 RR 文件 |
| 新增 | `Tests/EditMode/SR/`、`Tests/PlayMode/SR/`、独立 runner 与外置原件 | `SR-V`；`SR-I` 只写仓库交接摘要，不改运行原件 |

### 11.5 准入、开放项、必跑与留存（`SR-BARRIER-01` / `SR-VAL-01`）

`B0 各 owner 评审/项目 owner 签收 → Native+Runtime 审 ABI/DTO，SR-I 合并定稿 → B1 no-evaluate → B2 授权合成 → B3 隔离对照与对应宿主独立准入 → B4 联合 → 独立退役候选与发布审计`。主工程“可显式开启”交付需 Editor 与 Player 分别可用；仅在任一宿主启动、显示开关或走 Classic 不能代替该宿主的 active 链路。B1 由 Native/Runtime/Validation 签收，B2 由 Native/Validation 加项目 owner 的运行授权，B3 由 HDRP/UI/Validation 签收对照，B4 由 HDRP/RR/Validation 和项目 owner 签收；各门由 `SR-I` 核对并记录提交、证据、范围、日期和审批人，不能自代项目 owner 授权。退役候选准入批准和发布批准分别记录。

| 环境/授权 | 待签收项 | 签收人 |
|---|---|---|
| 本机 Editor | Win x64 D3D12/RTX、真实 Game view 的 device/LUID 与 presentation 所有权、每帧恰一次 common、resize/domain reload/退出/复原、无重复、签名/哈希与 SR 专项 App ID/许可和使用范围；无正式支持只能 diagnostic | Native host、Validation、项目 owner |
| StandaloneWindows64 Player | 独立 Win x64 D3D12/RTX 启动和证据；Unity 真 swapchain 的 Present/common、resize/退出/复原、无重复；Development 与 Release 分开；实际包、签名/哈希、SR App ID/许可及再分发授权 | Native host、Validation、项目 owner；发布还需许可/发布 owner |
| B2/B3 隔离 | 逐次授权宿主/命令/帧数/二进制/App ID；适用手动 hook 规则；若走诊断偏离须另记范围、原因和后果 | 项目 owner；不得继承 RR 授权 |

| 未验证项 | Owner | 最晚关闭门及最小证据 |
|---|---|---|
| MV/jitter 符号/单位 | HDRP + Validation | B3：静态、相机与刚体运动的同帧原值/SDK 值、overlay/读回 |
| 曝光、旧 mask 等效性 | HDRP + Native + Validation | B3：三注入点的同帧颜色域、固定/继承/自动、tag 有无、mask 极性/范围 A/B；或签收不接入的明确限制 |
| 实际 typed/typeless、状态 | Native + HDRP | B2 合成先证；B3 每个上架组合的实际资源/逻辑 view、底层 DXGI、state/restore 和读回清单；未测组合拒绝 |
| DRS 范围内复用 | HDRP + Native | B3：合法范围内 extent 序列及 viewport/历史对照；若未通过，保守重建路径也须签收 |
| 生产 Editor / Player | 各自 Native host + Validation | 对应宿主门、各自首次生产运行前；上表完整证据和授权，两者不能替代 |
| XR / 其他平台 | HDRP + Validation + 项目 owner | 非 XR B3 后；B4 批准矩阵范围，进入退役候选前签收 per-view 支持或保留替代/批准停止支持 |

B0 封存来源必须是 `f3e1531`，使用外置源快照、Unity 版本/模块/签名哈希、隔离的 overlay、场景与画质/相机/曝光/DRS/质量设置、启动命令、log 与复跑步骤。首轮不启动任何可能触发旧 SR 的 PlayMode/Player。隔离目录可执行无图形导入/编译，或在 SR 资产关闭的 D3D12 EditMode 只调用既有插件初始化和支持查询；不得创建 feature context、主动渲染或 evaluate。B0 的复跑环境证据为来源快照、通过离线校验的隔离配置及明确运行清单，外加隔离导入/编译与 D3D12 初始化支持查询；是否满足验收由 Validation 和项目 owner 签收。真实画面对照属于 B3 的必验项，B0 不执行，也不把这些环境证据视为画面对照通过。B0 环境有缺口或未签收时，不得进入 ABI/DTO 定稿。

测试落点：B1 `Tests/EditMode/SR`（ABI/DTO、fake/路由、版型及保护快回归）与 Native offline CTest；B2 授权 Native synthetic；B3 `Tests/PlayMode/SR` 三档注入点与 Classic/旧 SR/新 SR/fallback，旧 `B1SR` 和 `W2SRFallback` 只在 baseline 隔离运行；B4 Editor/Player 分开、当前已批准的 RR 回归入口和联合产品 smoke/soak。必验不满足依赖标 `Blocked`，不可写 `Skip`；仅已由 owner 批准的范围外项可以 `Skip`，保留理由与替代/排除证据。差异签收和硬失败以 §8.4 为准。

证据原件 `E:/DLSSSR-Evidence/<Gate>/<RunId>/`，仓库 `PLAN/03-DLSS_SR-Integration/validation/<Gate>/<RunId>/` 仅脱敏摘要/索引/小型 XML；`docs/` 无运行产物。manifest 包含 commit、版本与 DLL/签名、宿主/授权、命令、退出码、样本计数、故障及每件 SHA-256；通过、失败、中断或被拒绝各用独立 RunId。清理前校验 manifest、XML 和日志可读、确认停机/退役；只清本次登记的 staging、临时 DLL、构建、临时场景和恢复目录，不删封存基线、签收引用、失败原件、RR 原件、用户修改或未知文件；清理后复核 Git/加载集/索引并记录差异。

## 12. `SR-ABI-01` v1 字节布局与调用裁决

本节落实已签收的 §3.2/§11.1，不更改 B0 契约。ABI/DTO 的审查状态见 HANDOFF；未审查前不能开始 B1 接线。

### 12.1 通用布局和枚举

Windows x64 little-endian，`extern "C"`、`__stdcall`，C/C++ `#pragma pack(push,8)`，C# `[StructLayout(LayoutKind.Sequential, Pack = 8)]`，P/Invoke `StdCall` + `ExactSpelling=true`。`u8/u32/i32/u64/f32/p64` 分别为 `byte/uint/int/ulong/float/IntPtr`；`p64` 是本进程借用指针，不序列化。原生只暴露固定宽度标量、内联数组及结构体入参/出参指针。所有 API 顶层结构首字段为 `SrHeaderV1` (`structSize=本结构精确大小, abiVersion=1`)，嵌入的独立 DTO 仍验证其 header；`SrConstantsV1`、`SrResourceV1` 只能内联。调用方先将完整输出清零并设置首部，再按 `ref` 传递；不是 `out`。若首部/枚举/世代不符，不继续读取或排队，不写输出。函数名 `_v1` 固定布局，不支持尾部猜测；不兼容变更加新符号/version。禁止借用 RR 的导出、结构体和票据。

C# 固定标量数组用 `unsafe fixed`；`SrFrameV1` 六个资源槽展开为六个连续 `SrResourceV1` 字段，而不是 managed array。颜色格式为 DXGI 枚举整数，状态为 D3D12 bitmask（`0` 可是 COMMON；`UINT32_MAX` 非法）；现有 HDRP format 只是输入事实，实际兼容矩阵仍由 B2/B3 验证。内联矩阵按逻辑行展开，适配器逐字段转换至 SDK，不能 `memcpy` 整个 SDK struct；通道/符号不能从布局测试推断。

| 字段类型 | v1 值 |
|---|---|
| `SrApiResult`（API 返回 `u32`） | `0 Ok, 1 Unavailable, 2 NotInitialized, 3 Unsupported, 4 InvalidArgument, 5 StaleIdentity, 6 Busy, 7 Pending, 8 DeviceLost, 9 SdkError, 10 InvalidState, 11 Internal`；`Ok` 只表示此次 API 操作完成。 |
| `profileMask` / `featureKind` | `profileMask=1 SR-only, 3 Joint`；featureKind `1 SR, 2 RR`，SR 专用调用仅 `1`；现有 RR-only 不经过该 ABI。均不等于 SDK ID。 |
| `hostScope` / `availability` | scope `1 Synthetic, 2 IsolatedHDRP, 3 AdmittedEditor, 4 AdmittedPlayer`；availability `0 Unknown, 1 Available, 2 Unsupported, 3 Unavailable`；外部值不能作为授权凭据。 |
| `quality` / `preset` / `exposurePolicy` | quality `0 Performance, 1 Balanced, 2 Quality, 3 UltraPerformance, 4 DLAA`（Off 独立）；preset `0 Default, 1 J, 2 K, 3 L, 4 M`（非 Default 仅批准诊断）；exposure `0 SdkAuto, 1 ExternalTexture`。External 需 1×1 tag，Auto 不绑定旧曝光纹理；非 baseline 值须 B2/B3 实测。 |
| `semantic` / `lifecycle` | slot `1 InputColor, 2 OutputColor, 3 Depth, 4 MotionVectors, 5 Exposure, 6 BiasHint`；lifetime `0 OnlyNow, 1 UntilEvaluate, 2 UntilPresent`，显式映射，不直 cast SDK enum。 |
| `eventKind` / `opMask` | kind `1 Frame, 2 Release, 3 Close`；frame mask bit0 Create、bit1 Allocate、bit2 Evaluate，v1 只允许 `7` 首帧或 `4` 已建帧。释放与关闭各独立一个事件。 |
| `handoff` / `outcome` / `disposition` | handoff `0 NotHanded, 1 Handed, 2 Unknown`；outcome `0 Pending, 1 Evaluated, 2 SpatialFallback, 3 Rejected, 4 Faulted`；disposition `0 None, 1 SrOutput, 2 SpatialOutput, 3 SuppressConsumption`。 |
| `sdkObservation` / `fallbackPolicy` | observation `0 NoCall, 1 OuterResultOnly, 2 CorrelatedSuccess, 3 CorrelatedFailure`；fallback 只允许 `1 FullOutputSpatialIfSafe`，source 为 slot 1 的 retained lease，目标为 slot 2，不另暴露裸指针。 |

### 12.2 POD 字段顺序与偏移

表内 `类型:字段@偏移`，偏移/大小为字节。帧资源列为 C 数组的六个连续槽（C# 展开名 `inputColor/outputColor/depth/motionVectors/exposure/biasHint`）；矩阵/float 数组为固定内联。保留字段写零；`bool` 用 `u32` 0 或 1。

| 结构 | Size | 字段（顺序与偏移） |
|---|---:|---|
| SrHeaderV1 | 8 | `u32:structSize@0 u32:abiVersion@4` |
| SrSessionOpenV1 | 96 | `SrHeaderV1:header@0 u32:profileMask@8 u32:hostScope@12 u64:adapterLuid@16 u64:deviceGeneration@24 p64:runtimeRoot@32 u32:runtimeRootBytes@40 u32:authorizationRefBytes@44 p64:authorizationRef@48 u8[32]:runtimeSetDigest@56 u32:appId@88 u32:reserved@92` |
| SrSessionStateV1 | 32 | `SrHeaderV1:header@0 u64:sessionGeneration@8 u64:deviceGeneration@16 u32:enabledMask@24 u32:hostScope@28` |
| SrSupportV1 | 40 | `SrHeaderV1:header@0 u64:sessionGeneration@8 u32:featureKind@16 u32:availability@20 u32:reasonCode@24 u32:sdkMajor@28 u32:sdkMinor@32 u32:sdkPatch@36` |
| SrOptionsV1 | 48 | `SrHeaderV1:header@0 u64:optionsRevision@8 u32:quality@16 u32:preset@20 u32:outputWidth@24 u32:outputHeight@28 u32:colorHdr@32 u32:alphaUpscaling@36 u32:exposurePolicy@40 u32:reserved@44` |
| SrOptimalV1 | 32 | `SrHeaderV1:header@0 u32:optimalWidth@8 u32:optimalHeight@12 u32:minWidth@16 u32:minHeight@20 u32:maxWidth@24 u32:maxHeight@28` |
| SrKeyV1 | 48 | `SrHeaderV1:header@0 u64:sessionGeneration@8 u64:deviceGeneration@16 u64:resourceGeneration@24 i32:cameraId@32 u32:viewId@36 u32:viewportId@40 u32:featureKind@44` |
| SrConstantsV1 | 352 | `f32[16]:cameraViewToClip@0 f32[16]:clipToCameraView@64 f32[16]:clipToPrevClip@128 f32[16]:prevClipToClip@192 f32[2]:jitterOffset@256 f32[2]:mvecScale@264 f32[3]:cameraPos@272 f32[3]:cameraUp@284 f32[3]:cameraRight@296 f32[3]:cameraForward@308 f32:cameraNear@320 f32:cameraFar@324 f32:cameraFov@328 f32:cameraAspect@332 f32[2]:cameraPinholeOffset@336 u32:flags@344 f32:motionVectorsInvalidValue@348` |
| SrResourceV1 | 72 | `u64:nativeResource@0 u64:resourceGeneration@8 u32:semantic@16 u32:present@20 u32:allocationWidth@24 u32:allocationHeight@28 u32:x@32 u32:y@36 u32:width@40 u32:height@44 u32:logicalDxgi@48 u32:backingDxgi@52 u32:subresource@56 u32:entryState@60 u32:lifecycle@64 u32:viewProofId@68` |
| SrFrameV1 | 920 | `SrHeaderV1:header@0 SrKeyV1:key@8 u64:hostFrameId@56 u64:requestRevision@64 u32:sdkFrameIndex@72 u32:fallbackPolicy@76 SrOptionsV1:options@80 SrConstantsV1:constants@128 f32:preExposure@480 f32:exposureScale@484 SrResourceV1[6]:resources@488` |
| SrBatchV1 | 80 | `SrHeaderV1:header@0 SrKeyV1:key@8 u64:hostFrameId@56 u64:batchId@64 i32:dispatchTicket@72 u32:opMask@76` |
| SrDispatchV1 | 32 | `SrHeaderV1:header@0 u64:sessionGeneration@8 u64:deviceGeneration@16 i32:dispatchTicket@24 u32:eventKind@28` |
| SrResultV1 | 72 | `SrHeaderV1:header@0 u64:batchId@8 u64:hostFrameId@16 i32:dispatchTicket@24 u32:outcome@28 u32:handoff@32 u32:disposition@36 i32:sdkResult@40 u32:sdkObservation@44 u32:failureCode@48 u32:reserved@52 u64:fenceTarget@56 u64:fenceObserved@64` |
| SrReceiptV1 | 88 | `SrHeaderV1:header@0 SrKeyV1:key@8 i32:releaseTicket@56 u32:reserved@60 u64:lastWorkTarget@64 u64:releaseTarget@72 u64:completed@80` |
| SrCloseV1 | 48 | `SrHeaderV1:header@0 u64:sessionGeneration@8 u64:deviceGeneration@16 i32:closeTicket@24 u32:stopStatus@28 u64:fenceTarget@32 u64:fenceObserved@40` |

`SrSessionOpenV1` 的 UTF‑8 含长度、不含 NUL，禁止内嵌 NUL；只借用到调用返回。Native 从 Unity host binding 验证 device/LUID/generation，从受信加载配置解析授权与 runtime-set digest，路径和 `appId` 不具有授权权。`deviceGeneration`、`sessionGeneration` 和 `resourceGeneration` 不为 0；Native 分配 viewport ID，0 只用于预留请求，成功时给回独立具名 key，绝不能代替已登记世代。`hostFrameId` 为宿主相机帧路由键；`sdkFrameIndex` 是宿主提供的 presentation frame 关联号，由 Native 获取 token，同一呈现帧的多个相机可同号，不能在同代回绕或当成视图防重键。`requestRevision`/`optionsRevision` 均为不可变快照编号，后续用户选项不改已排入数据。

constants flags：bit0 depthInverted，bit1 motionVectorsJittered，bit2 reset，bit3 cameraMotionIncluded，bit4 orthographicProjection，bit5 motionVectors3D；bit6–31 保留。资源 1–4 必需，5–6 缺席时 `present=0`、semantic 保持、其余清零；已绑定时 native ref 非零，匹配 key 世代，`width/height` 大于零且 extent 在 allocation 内（用不溢出比较）；SDK `left=x,top=y`。`logicalDxgi` 由 host 在实际绑定处采集，`viewProofId` 非零且引用对应宿主已登记的格式/视图验证组合（合成与 HDRP 证据范围不可混用）；Native 使用实际 `GetDesc()` 校验资源维度、采样数、subresource 及目标 UAV flags，并以实际底层格式填 tag；不能从 `ID3D12Resource*` 推断 SRV/DSV/UAV 类型。`entryState` 是要求在执行前建立的状态，不是从指针读取的状态。Native 回调校验 Unity `CommandRecordingState`，通过现有 Unity Native Rendering Plugin API `RequestResourceState` 建立 entry state，再以实际状态填 tag；恢复并按实际写入 `NotifyResourceState`。能否用这些接口可靠建立/恢复状态须 B2/B3 证明；未验组合、缺少所需权限/接口或录制态未知均不得 evaluate。v1 初始只准入已验证的 non-XR 单视图组合。

### 12.3 导出、调用方和交接

以下所有函数名加 `glx_sr_` 前缀与 `_v1` 后缀，返回 `SrApiResult`。`in T` 是 `const T*` / 托管 `in`；`io T` 是 `T*` / 带 header 的 `ref`。标量 `out` 只在 `Ok` 写入，cookie 为正 `i32`，绝不是结构地址。Render callback 为 `void __stdcall(int32_t eventId, void* data)`，由 host 录制 `IssuePluginEventAndData`；`data` 是 `uintptr_t(dispatchTicket)`，验证范围与事件种类，禁止解引用。

| 精确符号主体与签名 | 调用方 → 责任 |
|---|---|
| `session_open(in SrSessionOpenV1, io SrSessionStateV1)`；`query_support(u64 sessionGeneration,u32 featureKind,io SrSupportV1)` | 对应 Unity host 开会话，Runtime 查询读状态；单 session 与 profile 门见 §3.3.1。查询既不产生 viewport，也不激活 feature。 |
| `get_optimal_settings(u64 sessionGeneration,in SrOptionsV1,io SrOptimalV1)` | `NativeSR` 串行调用 SDK，HDRP 仅经 DTO 消费；拒绝无效/不自洽范围，不改变 DRS。 |
| `reserve_viewport(in SrKeyV1,io SrKeyV1)`；`prepare_frame(in SrFrameV1,io SrBatchV1)` | Runtime marshaler 预留逻辑 ID，不动 SDK；宿主执行期冻结并登记实际资源，Native 在返回前验证深拷贝并持有 lease。首帧用**一个** dispatch event 走 CREATE→ALLOCATE→EVALUATE，不会中途交接；其他帧只 Evaluate。 |
| `get_render_event(u32 eventKind,out p64 callback,out i32 eventId)`；`begin_handoff(in SrDispatchV1)`；`complete_handoff(in SrDispatchV1,u32 handoff)`；`cancel_unhanded_batch(in SrBatchV1)` | Host 对 Frame/Release/Close 统一交接：由 prepared 才能转进入交接中的 `Unknown`，再调用唯一 Unity 交接点；回调可在交接返回前消费已登记票据。正 ticket 在该 native 模块生命期不复用，绑定 session/device/事件种类；耗尽时拒绝，不回绕。Host 只用权威结论及回调事实结案，不能以异常等于未交接。明确未交接、未见任何原执行时，Frame 可取消整批；Release/Close 可重新准备交接**同一** ticket，不再发第二张票。Handed/Unknown 不取消、不重发，状态相矛盾则隔离。输出责任见 §11.3。 |
| `get_frame_result(in SrBatchV1,io SrResultV1)` | Runtime 轮询 Native 只读结果，须匹配整个 batch/key。未完成可返回 `Pending`；只有 B2 确立的同票据证据才能将 `sdkObservation` 升级，外层 `eOk` 不生成 `SrOutput`。 |
| `begin_retirement(in SrKeyV1)`；`prepare_release(in SrKeyV1,out i32 releaseTicket)`；`get_release_receipt(in SrKeyV1,i32 releaseTicket,io SrReceiptV1)`；`ack_host_retired(in SrReceiptV1)` | Host 主动停收并轮询 drain；Native 仅在真实 fence 达标后准备一次 RELEASE。有效 receipt 证明该 key/ticket 的 release，随后 Native 放引用，Unity 实际退役再回传相同 receipt 作 ACK；无回执、未知、错票、`UINT64_MAX` 不作为成功。 |
| `prepare_close(u64 sessionGeneration,u64 deviceGeneration,out i32 closeTicket)`；`get_close_result(u64 sessionGeneration,u64 deviceGeneration,i32 closeTicket,io SrCloseV1)` | 仅 SharedSession owner；各 feature lease 按各自契约退役完毕才允许关闭；Close 事件同样由 host 唯一提交，记录实际 fence 与 `stopStatus`（值域 `SrApiResult`）。`get_close_result=Pending` 时无结案；轮询 `Ok` 只表示取得记录。仅在匹配 Close 已交接、`stopStatus=Ok`（SDK 关闭和宿主状态恢复成功）、fence 目标非零且观察值达到目标并非 `UINT64_MAX` 时，才确认可结束旧会话并允许开启新代；失败/未知保全，禁止再开启。 |

托管边界：Contracts 仅值对象，不追随 POD 打包：

| DTO | 冻结字段及读写者 |
|---|---|
| `SrRequestSnapshot` | 用户显式开关、请求版本、质量/preset、每相机有效设置；SR Runtime 唯一发布，HDRP 只读。 |
| `SrCapabilitySnapshot` | backend 注册/可用性、host scope、session/device 世代、feature version、拒绝原因；Runtime 从 Native 快照更新，只读 UI 不触发查询副作用。 |
| `SrOptimalSize` | 六个 optimal/min/max 尺寸、options revision 与拒绝原因；Runtime 返回，HDRP 的 DRS 唯一消费，不写回 options。 |
| `SrFrameSnapshot` | 相机/帧/视图 ID、世代、请求/选项版本、输出尺寸、设置、相机常量、每槽绑定租约 ID 及 extent/format 事实；RenderGraph 执行期由 Runtime 冻结，Host 接收一次，禁止持有可变 UI/相机对象。 |
| `SrOutcomeSnapshot` | 请求/生效分离、frame/batch 标识、交接、状态与输出处置、错误/SDK 观察；Runtime 只按匹配 Native 票据发布，HDRP diagnostic/UI 只读。 |

HDRP 通过注册服务读取用户意图、能力及 optimal；执行回调只把已解析的资源租约标识与冻结帧参数交给 host。`NativeSR` 一处负责托管到上表 POD、pin/copy 和 P/Invoke；Contracts、HDRP、用户设置不持有 Native 函数指针或 SDK struct。Native adapter 是设备/格式/命令态和票据结果权威，host 是交接与 Unity 退役权威。布局核验只覆盖 size/offset；B1 应覆盖参数/拒绝/模拟互斥及原 RR ABI 回归，不调用真实 viewport 分配、render event、release 或 evaluate；真实执行仍必须等待 B2 授权。

---

## 2026-12-28 Owner-approved production SR host simplification（当前生效）

Owner 于 2026-12-28 批准：先移除生产 DLSS-SR 门控，按 DLSS-RR 现行口径改为 pipeline-asset 驱动，并建立 Editor + Player 共用的 Streamline SR 执行后端。本节是当前生效的 SR 宿主与门控契约；与前文 §3、§5、§7、§9、§11.2–§11.5、§12 中“显式用户请求开关 / `allowDLSSSRPresent` / Admitted scope 准入 / Native placeholder 永远 Unavailable / 内层 NGX 失败相关性必须先于宿主启用证明”的描述冲突时，以本节为准。此前已签收的 SR-B0、SR-B1 离线范围及 PLAN/02 RR 契约不变。

### 门控与配置

- SR 自动跟随活动 HDRP pipeline asset 的 `dynamicResolutionSettings.enableDLSS`（默认仍为 false）。Camera `allowDeepLearningSuperSampling`、DRS enabled / 相机请求动态分辨率、注入点、质量/preset、MV 帧设置与 3D 输出尺寸检查保留，作为 Classic 回退或 SR 拒绝原因。
- 移除 `Tools > DLSS-SR/Request Streamline Super Resolution` 菜单、`DlssSRUserSettings.Requested` / `SetRequested` / `PreferenceKey` 与 `dlss-sr-request` 控制台命令；`dlss-sr-status` 仅打印当前资产驱动状态。诊断 preset key 继续作为隔离诊断枚举，不决定是否启用。
- 移除 Core/HDRP 的 `GlobalDynamicResolutionSettings.allowDLSSSRPresent` 字段、序列化属性、Inspector 控件、Skin 文案与 `StreamlineSRRejection.PresentPermissionOff`；旧资产中的未知键被 Unity 忽略。
- 移除 `QueryStreamlineSRService` 的 `AdmittedEditor` / `AdmittedPlayer` scope 相等门控与 `DlssSRRuntimeService.TryGetGraphCapability` 的 scope 门控；任何已注册、BackendRegistered 且 Availability=Available 的 SR 后端都可提供 optimal 与图执行能力（仍要求 Windows Editor/Player 与 D3D12）。`DlssSRUserSettings.LogStatus` 不再改变意图或注册 provider。

### Native SR 宿主（Editor + Player）

- `GlxDLSSSR.cpp` 在 `GLX_SR_HOST` 宏下提供真实 `glx_sr_*_v1` 实现，随 `GlxDLSSRREditorHost.dll`（Editor，`GLX_RR_EDITOR_DEV_HOST`）与 `GlxDLSSRR.dll`（Player dev host，`GLX_RR_PLAYER_DEV_HOST`）编译；未定义该宏的 N1/B1 构建继续保留原 fail-closed stubs。
- 宿主复用 RR 的设备观察与 Present/common 桥（`glx_rr_editor_host_observation_event`、`glx_rr_get_host_device_generation`、`glx_rr_editor_host_present_observe/candidate/stop/reset`）；在 `UnityPluginLoad` 追加 4 个渲染事件 ID（Frame/Release/Close 使用 base+1/+2/+3），在设备初始化时 ConfigureEvent 并经桥接原子发布设备/世代/事件基址。
- `glx_sr_session_open_v1` 校验 ABI/UTF-8/设备世代/`editorPresent::state()==1`，以 `runtimeRoot` 目录（UTF-8 绝对路径）deny-write 打开 `[sl.interposer.dll, sl.common.dll, sl.dlss.dll, nvngx_dlss.dll, NvLowLatencyVk.dll]`，加载 interposer 并调用 `slInit`（`eDisableCLStateTracking | eUseManualHooking | eUseFrameBasedResourceTagging`，`engine=eUnity`、`engineVersion=Unity 版本`、`appId=0` 仅本机开发）与 `slSetD3DDevice`，再查询 `slGetFeatureRequirements` / `slIsFeatureSupported` / `slGetFeatureVersion` 与 DLSS feature 函数。可用时调用 `editorPresent::openSdkCommon()` 接入 `sl.common` 手动 Present 回调；不可用时仍返回 Ok 并上报 `availability=Unsupported/Unavailable`，由 HDRP 回退 Classic。
- 为保障托管 `SrUnitySessionOwnership.ObserveOpen` 可释放保留，`glx_sr_session_open_v1` 失败时只返回 `GLX_SR_INVALID_ARGUMENT`（输入校验）或 `GLX_SR_UNAVAILABLE`（其余运行时失败）且不写任何状态字段；成功才写入 `sessionGeneration` / `deviceGeneration` / `enabledMask` / `hostScope`。
- 托管侧 `DlssSRHostBackend` 为每个 `(cameraId, viewId)` 预留一个 native viewport，持有 4 张固定容量 `RenderTexture`（InputColor RGBA16F input extent、OutputColor RGBA16F output extent、Depth R32F、MotionVectors RG16F），经 `DlssSRHostSubmission` + `SrNativeFrameDispatch` 提交。Editor 宿主在 Play Mode 且活动资产 `enableDLSS=true` 时自动启动（跳过 batchmode，锁定程序集重载），Player 宿主在 AfterSceneLoad 且活动资产允许时自动创建；两者监视资产关闭、服务变化、Play 退出 / Player 退出，停止时先排空 viewport 退役再 Close 会话，最后恢复 Present 并 reset 原生状态。Editor 还监视 Frame Debugger。
- 可用性与运行期失败：`glx_sr_get_optimal_settings_v1` 经 `slDLSSGetOptimalSettings` 返回 6 项尺寸；`prepare_frame` 校验实际 `ID3D12Resource` 为 TEXTURE2D、单采样、分配容量足够、输出带 `ALLOW_UNORDERED_ACCESS` 且属于当前设备。托管侧 `TryMapStreamlineSRBackingDxgi` 把 Unity FLOAT 族 RenderTexture 的 D3D12 typeless 存储上报为 `BackingDxgi`（RGBA16F→9、R32F→39、RG16F→33、R16F→53），`LogicalDxgi` 保持 typed 逻辑格式（见 §4.1.4）；native 不再要求宿主声明的 backing DXGI 与 `GetDesc()` 相等，而是读取实际 `GetDesc()` 构造 `sl::Resource` 并以其 `Format` 填 tag。帧回调内校验 Unity `CommandRecordingState`/command list/queue/fence/设备世代，按 tag 的 `entryState` 调用 `RequestResourceState`，构造 `sl::Resource`（实际宽高/格式/state）与 `sl::ResourceTag`（input/output/depth/mv，可选 exposure/bias；extent `{left=x,top=y,width,height}`；lifecycle 显式映射），调用 `slDLSSSetOptions`（映射 mode/preset/output/HDR/preExposure/exposureScale/useAutoExposure）、`slSetConstants`（行主序矩阵、jitter/mvecScale/camera 向量与布尔 flags；HDRP 归一化运动矢量配 `mvecScale=(1,1)`，按 C-JIT-01）、`slSetTagForFrame`、`slEvaluateFeature(kFeatureDLSS, token, {&viewport}, 1, commandList)`，随后按实际状态 `NotifyResourceState`。首帧 opMask=7（CREATE|ALLOCATE|EVALUATE），之后为 4。HDRP 图执行经 `SubmitGraphFrame` 将帧渲染事件直接记录进 RenderGraph 主命令缓冲，顺序为 staging → Classic 预填 native output → native evaluate → copy postOutput；准备下一帧前轮询上一帧结果，pending 时当前帧回退 Classic，避免 `Graphics.ExecuteCommandBuffer` 越过 staging 造成输入错帧。
- 退役与关闭仍使用真实 Unity fence：帧回调记录该帧 `GetNextFrameFenceValue()` 为该 view 的 `lastWorkTarget`；`begin_retirement` 后 `prepare_release` 要求 fence completed ≥ `lastWorkTarget`；RELEASE 回调调用 `slFreeResources(kFeatureDLSS, viewport)` 并记录当帧 fence 目标；`get_release_receipt` 要求真实 completed ≥ releaseTarget；托管销毁 RTHandle 后 `ack_host_retired`；`prepare_close` 要求所有 view 已 ACK 且当前帧目标严格大于最后 releaseTarget；CLOSE 回调调用 `editorPresent::closeSdkCommon()` 与 `slShutdown()` 并卸载模块/文件句柄；`get_close_result` 仅在真实 fence 达到目标且 `stopStatus=Ok` 时结案，随后进入 `NotInitialized` 直至下次开会话。成功关闭同一会话 generation/closeTicket 的重复查询返回缓存结果。关闭事件必须经 `glx_sr_begin_handoff_v1` / `glx_sr_complete_handoff_v1(Handed)` 交接；关闭失败或超时通过 `glx_sr_force_reset_v1` 强制卸载并清理托管 reservation/quarantine，避免第二次进入 Play Mode 被锁死。Editor 清理协程结束后不再重入 `BeginCleanup()`，退出请求在清理完成后自动走保存确认并退出。
- 运行期评估失败：帧回调返回 `Faulted + SuppressConsumption` 与映射后的 failureCode（仍完成 handoff/recorded），托管 `DlssSRHostBackend` 将后端标为 runtime faulted，`Capability` 变为不可用，HDRP 下一帧回退 Classic；不把失败帧当作 SR 输出。

### Owner 批准的偏离与未闭合项

- **同帧成功判定使用外层 `slEvaluateFeature` 结果。** 锁版 Streamline 2.14.16 / NGX 310.9.16 的 SR 实现丢弃底层 NGX 布尔结果，外层在部分失败场景仍可能返回 `eOk`；`SR-FAIL-01` 的“同 frame token / viewport / batch 且可在下游首次读取前取得、区分外层拒绝与底层失败的受支持相关性结果”仍未解决。当前真实宿主在 `slEvaluateFeature` 返回 `eOk` 时将 ABI 结果标记为 `Evaluated / SrOutput / CorrelatedSuccess`（沿用既有结果字段），这代表**外层结果成功**，不代表内层 NGX 失败已被证明可观测或已排除；必须如实记录于后续验收证据，不得据此宣称 `SR-FAIL-01` 关闭。
- **同帧决策的 fence 不是 GPU 完成等待。** 为生成 ABI 所需的非零 `fenceTarget/fenceObserved`，帧结果的决策快照使用回调时已完成 fence 值（0 时钳制为 1，观察值取 `max(currentCompleted, target)`）；它只用于同帧 bookkeeping，不构成 SR 输出有效性的 GPU 证据。真实 end-of-frame fence（回调时 `GetNextFrameFenceValue()`，必要时退化 `completed+1`）仍完整用于 `lastWorkTarget`、RELEASE/ACK/CLOSE 的 GPU 退役证据；输出有效性仍依赖 GPU 队列顺序与后续消费者，失败时由宿主抑制消费并在下一帧回退 Classic。
- **尚未真机验收。** 2026-12-29 的 typeless backing 上报与 `mvecScale=(1,1)` 修复后，仍只完成原生与托管构建、离线/编译核验与测试代码同步；修复前的 Play Mode 画面仅用于定位抖动/马赛克问题。真实 Editor Play Mode 与独立 Player 的 Streamline SR 出帧、Present/common 观察、resize/退出/设备世代、三注入点画质/曝光、SR↔RR 真实往返、性能/VRAM 及正式 App ID/许可/再分发审批均未执行。开发版 `sl.dlss.dll` / `nvngx_dlss.dll` 仅复制到本机插件目录供开发宿主使用，不替代生产授权。

本增补不改变 Classic 回退、AOV 先保留 Classic、未知交接不重发、真实 fence 退役、Close 后解锁 SR↔RR 及本机开发限定；现有 Explicit/离线验证契约可继续使用，但结论不得覆盖未实跑部分。

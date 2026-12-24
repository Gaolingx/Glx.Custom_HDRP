# 03 · DLSS-SR Streamline 迁移任务拆分与执行清单

**迁移基线：`f3e1531a45be39b58d48aee0eae16d368190e2f8`（复核时 HEAD `cf19a6d`，相对基线仅 RR B2 `RunSummary.md` 增加 12 行隔离展示记录；RR 仍 B2 NOT PASSED）**  
**任务来源：** `DESIGN.md` 的 `SR-*` 契约。  
**不可协商边界：** 不修改 `PLAN/02-DLSS_RR-Integration` 冻结文档、RR 验证 evidence、用户现有 ProjectSettings；不把开发 DLL/raw evidence 放进 Git；不在同一进程混用 NVUnityPlugin 和 Streamline。

---

## 0. 执行规则

1. `DESIGN.md` 是唯一契约定义处；本清单只引用 `SR-*`，不重新定义字段、数值和顺序。
2. RR 既有实现默认是 protected surface。共享改动必须先有 RR regression，再允许 SR 继续推进。
3. Native、Runtime、HDRP、UI、验证由不同 work package owner 负责；facade、Contracts、shared session 由 integration owner 串行合并。
4. subagent 不修改 `PLAN/02`、`validation/**`、ProjectSettings 或第三方 DLL staging。
5. 每个 task 必须输出：修改文件列表、测试命令、结果 XML/log 路径、已知失败、与 `SR-*` 的映射。
6. 失败不降级判定；同一 barrier 连续两次失败时停止该波次，先做 root-cause review。
7. baseline 只用于对照，不得作为 Streamline feature 的运行时 fallback。
8. 唯一写入权：模块 owner 只写自己工作包文件；`Contracts` 主接口、shared native session、`DLSSPass` facade、`HDRenderPipeline*.cs`/`HDCamera.cs` 共享 callsite、`DualFeatureCoordinator` 最终落盘和合并由 `SR-I` 串行执行；评审 owner 只读审计，评审权不等于写入权。
9. 真实 SDK 执行、真实资源分配/退役、真实 Present/host 证据只在对应 barrier 获 owner 授权后运行；B1 只做 no-evaluate；B2 synthetic 不宣称生产 active。

---

## 1. Work package 和文件所有权

| WP | Owner | 主要文件（实现/测试） | 禁止修改 / 合并规则 |
|---|---|---|---|
| `SR-N` Native bridge | Native owner | `Assets/Plugins/Glx.DLSSRR/Native/**`、Native staging/build scripts、原生测试 | 不改 HDRP runtime、RR frozen docs/evidence、RR 已签收 ABI/gate；共享 loader/session/host 接线由 `SR-I` 串行落盘 |
| `SR-C` Contracts/Runtime | Runtime owner | `Assets/Plugins/Glx.DLSSRR/Runtime/Contracts/**`、SR service/backend/ticket/fake 测试 | 不改 `DLSSPass.SR.cs`、RR guide producer、RR service 语义；`DualFeatureCoordinator`/共享主接口由 `SR-I` 串行落盘 |
| `SR-H` HDRP SR backend | HDRP owner | `DLSSPass.SR.cs` 及 SR-specific backend、`DLSSPass.cs`/`HDRenderPipeline.PostProcess.cs`/`HDRenderPipeline.cs`/`HDCamera.cs` 的 SR-specific 调用点 | 不改 RR bypass/guide 生产文件（除非 `SR-I` 明确批准 shared helper）；共享 facade/callsite 由 `SR-I` 串行合并 |
| `SR-B` bypass audit | RR/HDRP audit owner | 只读审计 `HDRenderPipeline.Raytracing/**`、`HDRenderPipeline.ScreenSpaceLighting/**`；输出审计记录 | 不得修改 PLAN/02 契约、生产 RR 行为或 HDRP 生产文件 |
| `SR-U` UI/config | UI owner | HDRP Editor UI、config/status UI、debug view replacement | 不改 Native、RR service state；共享 UI 文件由 `SR-I` 串行合并 |
| `SR-V` validation | Validation owner | 新增 SR tests/runner、筛选器、证据校验脚本；证据放外置 root | 不得把 raw evidence/DLL 放入 Git；不改 RR 冻结证据/筛选口径；归档由 `SR-V`/`SR-I` 执行 |
| `SR-I` integration owner | 集成者 | 唯一写入：shared facade、mode coordinator、shared native session/host、合并冲突、barrier summary、退役候选落盘与证据归档 | 不绕过 owner/approval；不得改写他人测试使其变绿 |

**评审与写入分离：** Native/HDRP/Runtime/UI owner 可提交自己工作包的补丁或分支供合并；`SR-I` 负责共享文件串行落盘和最终树一致性。跨工作包修改必须由对应 owner 评审并记录批准。

---

## 2. 迁移阶段总表

| 阶段 | 目标 | 依赖 | Barrier |
|---|---|---|---|
| `P0` | 事实盘点、设计冻结、baseline 可复跑封存、宿主/平台计划 | 迁移基线 `f3e1531`、复核 HEAD `cf19a6d` | `SR-B0` |
| `P1` | Native SR API/Session/ABI 与 Runtime fake（仅 no-evaluate） | `SR-B0`、现有 RR tests/快速回归 | `SR-B1` |
| `P2` | 经授权的 SR synthetic evaluate、resource/fence/fallback/生命周期 | `SR-B1`、真实 native queue、owner 授权 | `SR-B2` |
| `P3` | HDRP SR Streamline backend、DRS、非 XR 诊断/隔离 parity；宿主门另签 | `SR-B2`、HDRP integration | `SR-B3` + 宿主准入门 |
| `P4` | SR/RR 联合调试、按宿主门范围的 Player/XR/性能；不含退役实施 | `SR-B3`、RR regression | `SR-B4` |
| `P5` | 退役候选实施与验收（独立候选变更） | `SR-B4`、宿主门、owner approval | `SR-RETIRE-01` |

---

## 3. P0 / SR-B0：事实、设计和环境门

### `SR-P0-01` 基线与工作树保护

- 记录迁移基线 `f3e1531` 和复核 HEAD `cf19a6d`；确认二者之间仅 RR B2 `RunSummary.md` 增加 12 行隔离展示记录，RR 仍 B2 NOT PASSED。
- 检查并记录当前未提交的 ProjectSettings 变化，不恢复、不暂存、不纳入 SR 任务。
- 确认 `PLAN/03-DLSS_SR-Integration/docs` 只包含本任务新增/修订文档。
- 执行 `git diff -- PLAN/02-DLSS_RR-Integration`，确保冻结内容不变。

**DoD：** 迁移基线/HEAD 边界、工作树边界、baseline 封存与禁止修改清单写入 HANDOFF。

### `SR-P0-02` SR 源码事实地图

- 核对 `DLSSPass.cs`、`DLSSPass.SR.cs`、`HDRenderPipeline.PostProcess.cs`、`HDRenderPipeline.cs`、`HDCamera.cs`；记录 `DLSSPass` constructor 只取已有 device、`DLSSPass.SR.cs SetupSuperResolution` 创建/获取 `NVIDIA.GraphicsDevice`、`Create` 固定 RR=false、RR 仅 preflight/`NotSubmitted`。
- 核对 Editor UI、DebugView、asmdef、quality/camera fields；补充 `Editor/RenderPipeline/Settings/RenderPipelineSettingsUtilities.cs` 的 DLSS keyword 过滤。
- 核对现有 SR PlayMode/EditMode tests 和 SR baseline 证据；记录 `RequireSRContext` 反射旧 `DLSSContext`、现有 `B1SR`/`W2SRFallback` 是 baseline 测试，不是 Streamline SR 失败回退。
- 封存可复跑 baseline：当前 `Packages/manifest.json` 未声明 NVIDIA 模块；在修改任何 SR 接线前建立隔离副本/配置并验证启动，记录可复跑命令与结果或 B0 缺口。

### `SR-P0-03` third-party/SDK 研究

- 锁定 Streamline SDK 版本和 headers hash（当前研究使用 2.14.16 / `625db07d`）。
- 记录 `sl_dlss.h`、`sl_dlss_d.h`、`sl.h` 的 API 差异；记录 `sharpness` deprecated、`useAutoExposure`、`kBufferTypeExposure`、`kBufferTypeBiasCurrentColorHint`、preset 默认 J/K/L/M（E/F deprecated）和 DRS per-tag extent 要求。
- 记录 binary/license/App ID/signature staging。
- 记录 Unity Editor/Player Present 约束（Editor `GetSwapChain()` 返回空；Player getter 不等于 `presentCommon`），Editor 与 Player 分开；记录 B2 隔离、B3 诊断对照、生产宿主准入三种范围。

### `SR-P0-04` 设计 owner review

- 审核 `SR-*` contract index、本次勘误和唯一写入权矩阵。
- 明确所有开放项 owner 和最晚关闭 barrier；冻结资源退役顺序（对齐 RR 已签收 `C-ABI-01`）、失败三态、模式裁决唯一者与互斥键。
- 冻结宿主准入门计划（Editor/Player 分开）、平台/XR 处置表、测试落点/筛选器、证据目录/留存/清理规则、退役候选顺序。
- 禁止实现阶段新增未编号的 SR contract；B0 签收前状态只能写“冻结候选”。

**SR-B0 通过条件：** 设计、研究、任务、交接四文件及勘误齐全；迁移基线/HEAD/baseline 封存有证据；环境/许可/签名/Present 适用范围有证据；RR frozen surface 无改动；所有开放问题和文件写入权有 owner；宿主门、失败三态、证据清理、退役顺序已签收。

---

## 4. P1 / SR-N：Native SR bridge

> **阶段边界（勘误）：** P1/SR-B1 只完成接口、no-evaluate 状态机、fake/离线负例、ABI 布局和离线编译；`SR-N-05` 真实资源标签注册/分配、`SR-N-06` 真实 render event/evaluate、`SR-N-07` 真实 release/生命周期执行必须在 B2 获 owner 授权后接入。不得把真实 SDK 执行或真实资源分配当作 B1 通过条件。

### `SR-N-01` shared session extension

**目标：** 在不改变 `glx_rr_*` 外部语义的前提下支持 `kFeatureDLSS`。  
**工作：**

- 新增版本化 shared-session init 或等价 feature-set 入口；
- 保持旧 RR-only diagnostic API 兼容；
- `slInit` 只能由 shared session 调用一次；
- SR/RR support query 分 feature；
- device/LUID/host/revision 与 RR 共享但 feature state 分离；
- 任何 shared session 改动先跑 RR 快速回归；当前 RR 公开 callback/submit 未接通，不得借 SR 迁移改变其行为或 gate。

### `SR-N-02` SR binary/secure loading

- 增加 SR DLL 文件集合和签名/SHA 校验；
- 区分 development/production staging；
- 不修改 RR 已有 binary evidence；
- 缺少 SR plugin 时返回 SR-specific reason，不影响 RR-only diagnostic。

### `SR-N-03` SR C ABI

- 新增 SR viewport/support/optimal/frame/result API；
- SR descriptor 不追加到 `GlxRRFrameDesc`；
- C ABI 只暴露固定 POD、错误码、ticket，不暴露 STL/Streamline 类型；
- 建立 size/offset/enum static assertions；
- 添加 malformed descriptor、wrong feature、wrong generation、duplicate release、stale ticket、未知交接/取消拒绝、超时/永久无回执的离线负例；
- B1 不由真实 SDK 执行验证 release；真实执行在 B2 授权后接入。

### `SR-N-04` SR options/optimal settings adapter

- 映射 quality/mode/DLAA/preset；
- 封装 `slDLSSGetOptimalSettings`；
- 输出 min/max/optimal dimensions、sharpness（如 SDK 提供）；
- 不读取 RR optimal settings。

### `SR-N-05` SR resource tag adapter

- 实现 input/output/depth/MV/exposure（`kBufferTypeExposure`）/bias hint（`kBufferTypeBiasCurrentColorHint`）tags 的映射与校验；
- 校验 extents/format/state/lifetime/generation；当前 DRS 有效 extent 必须按 tagged resource 传递；
- 记录 output state 和 fallback state；回退必须是全输出尺寸，不接受低分辨率直拷；
- 处理逻辑 typed view vs underlying typeless resource；旧 `BiasColorMask` 与 SDK hint 的极性/范围需实测；
- B1 只做描述符/校验/离线负例；真实注册/分配在 B2 授权后。

### `SR-N-06` SR render event/evaluate（B2 授权后）

- 使用 shared render event/queue；
- 获取 SR frame token；
- 设置 SR constants/options（含 `useAutoExposure`/preset/曝光 tag 组合）；
- tag SR resources；
- 调用 `kFeatureDLSS`；
- 完整恢复 command list/Unity state；
- 失败时按三态处理：录制前拒绝走 Classic；状态安全时交付全输出尺寸 fallback；状态不可恢复/交接未知则停收、不承诺写出；
- 记录 SDK result/fence/outcome。

### `SR-N-07` SR lifecycle

- resize/quality/mode/preset change 的 release/create/reallocate；范围内 extent 复用 vs 越界重建需分别实测；
- multi-frame ticket 和 resource generation；互斥键 `(feature, cameraId, viewId, frameIndex/generation)`，不把“全帧一张票”套给多视图；
- camera/pipeline/device loss/exit；
- 退役顺序对齐 RR 已签收 `C-ABI-01`：排空/真实 fence → 单次 RELEASE → 匹配回执 → Native 放下 Unity 底层引用 → Unity 实际退役 RTHandle → host ack → 才允许复用/关闭；
- 仅明确未交接的完整批次可取消；结果未知停收、不取消、不重发；未尝试分配不调用 `slFreeResources`；尝试过但无法确认无清理义务则清理或隔离；
- 未交接/交接未知/永久无回执/超时/设备丢失/退出未收口负例；
- B1 仅完成状态机/离线负例；真实 release/关闭在 B2 授权后。

**SR-B1 通过条件：** Native/Runtime no-evaluate contract、fake、offline CTest 和 shared RR regression 全通过；没有 SR/RR ABI 混淆；Present gate 状态清楚。

---

## 5. P1 / SR-C：Contracts 和 Runtime

### `SR-C-01` SR Contracts

新增 feature-specific DTO/interface，建议包含：

- `DlssSRViewportDesc`（含 per-tag 有效 extent、逻辑/底层格式、generation）；
- `DlssSRConstants`（含 jitter/MV/曝光域/reset）；
- `DlssSRResourceDesc` / SR semantic（含 exposure/bias hint，可选性显式表达）；
- `DlssSRFrameSubmission`；
- `IDlssSRRuntimeService`；
- `DlssSRBackend` / fake backend；
- SR camera snapshot/outcome（区分选择/已录制/同帧输出有效/GPU 完成）。

保持 RR `IDlssRRRuntimeService`、RR content profile、RR resource semantic 和 RR tests 可编译/行为不变；不向已冻结 RR 结构追加 SR 字段。

### `SR-C-02` SRRuntimeService

- support query/revision/requested/active/availability/outcome；
- per-camera/per-view SR viewport binding；
- DRS optimal settings；
- queue ticket ownership；
- fault latch/retry/reset；
- SR-specific logs；
- no RR guide coverage dependency。

### `SR-C-03` DualFeatureCoordinator

- 唯一裁决者为 `DualFeatureCoordinator`（Runtime 共享接口/实现由 Runtime owner 开发、`SR-I` 串行落盘）；HDRP `DLSSPass` 只是 facade，不自行裁决优先级。
- 现有 HDRP RR candidate/final preflight 仍是 RR 资格的唯一事实来源；coordinator 只消费候选事实，不复制/绕过 RR preflight。
- 互斥键 `(feature, cameraId, viewId, frameIndex/generation)`：同一键同帧最多一个 feature 的 ticket 批次；首帧 CREATE/ALLOCATE/EVALUATE 批次共享同一键；不同相机/视图可并行，不要求全帧只有一张票。
- 保留既有行为：RR 从未成为候选时原 SR 路径可保留（若请求且满足 SR）；RR 已 pin 后终检失败走 RR 既有 fallback，不同帧切 SR；`RR > SR` 只用于同一请求/同帧两者都声称候选时的仲裁。
- session shared ownership；mode switch 停收/drain/release/匹配 receipt+ack/reset/new preflight；不复用旧 history/viewport/fallback descriptor。
- 不允许 SR service 自己激活 RR 或 RR service 自己激活 SR；不允许为 SR 通过而修改 RR preflight/gate。

### `SR-C-04` fake/malformed tests

至少覆盖：

- SR support false / plugin missing / driver unsupported；
- optimal settings invalid / 范围内 extent 复用 vs 越界重建；
- viewport create/allocate/release failure；
- size/format/state/generation/extent mismatch；
- 曝光 tag 缺失/`useAutoExposure` 组合的语义映射与拒绝；
- queue failure / pending / 未交接 / 结果未知 / 超时 / 永久无回执；
- evaluate failure + 三态 fallback（录制前拒绝、安全状态全尺寸 fallback、不可恢复停消费）；低分辨率直拷负例；
- 延迟的匹配 receipt/host ack 关联与错配/迟到重放/release 顺序负例；
- camera destroy / pipeline dispose / retry；
- SR→RR、RR→SR、Off transitions；同键互斥与多视图/配对票据正例；
- RR service 语义与行为保持不变；
- 现有测试影响：`RequireSRContext` 反射旧 `DLSSContext`、`B1SR`/`W2SRFallback` 为 baseline 测试；新增 Streamline SR 分类，不改名复用旧测试结果。

---

## 6. P2 / SR-B2：Native synthetic SR evaluate

> B2 只能在 owner 授权的隔离环境执行；不接生产 HDRP guide，不要求生产 Present，不宣称 production active；合成证据不能写成生产 HDRP SR 或宿主门通过。

### `SR-V-02-01` synthetic resource matrix

构造真实 D3D12 resource 描述，覆盖：

- HDR input/output；
- depth；
- motion vectors；
- exposure tag present/omitted 与 `useAutoExposure` 组合；
- bias hint（`kBufferTypeBiasCurrentColorHint`）present/omitted；旧 mask 极性/范围不默认等同；
- 当前 DRS 有效 extent 与物理纹理 subrect/分配范围的组合；
- input/output size mismatch；
- typeless backing + typed view；
- SR input/output alias negative case；
- state transition and restore；
- 低分辨率 source 直拷 output 负例（不得作为全输出尺寸 fallback）。

### `SR-V-02-02` success evidence

**同帧**保留：

- SDK evaluate result；
- native/render ticket；
- actual Unity/native fence；
- output readback；全输出尺寸；
- no sentinel/NaN/Inf；
- post-evaluate command state restore；
- 同帧输出有效状态（区别于仅选择/仅录制）。

**按世代/票据关联（允许后续帧）**保留：

- 匹配 release receipt；
- 实际 fence 目标/完成值；
- host ack；
- RTHandle 实际退役；
- 有序 shutdown；
- 错配/迟到重放/超时/永久无回执独立负例。

### `SR-V-02-03` failure evidence

至少保留：

- missing input/exposure tag；
- invalid viewport；
- evaluate returned error（状态安全 → 全输出尺寸 fallback）；
- fallback copy disabled negative / 仅低分辨率直拷 negative；
- state restore failure（停消费，不承诺写出）；
- 未交接/结果未知/取消拒绝/暂停重发负例；
- stale ticket/generation；
- device loss / `UINT64_MAX` / 无 receipt/ack；
- 超时 / 永久无回执 / 退出未收口；
- shutdown blocked by active work。

**SR-B2 通过条件：** 经授权隔离环境下，SR synthetic success/failure/三态 fallback/lifecycle 全通过；同帧证据与延迟退役关联分开记录；不能把 isolated synthetic 证据写成 production HDRP SR 通过。

---

## 7. P3 / SR-H：HDRP SR backend

### `SR-H-01` facade/capability

- 将 `DLSSPass.SetupFeature` 改为 Streamline SR capability；
- 保持 `Features.superResolution` 和 `Features.rayReconstruction` 分离；
- `DLSSPass` 不直接引用 NVIDIA Unity types；记录现状：constructor 只取已有 device + 创建 CommandBuffer，`NVIDIA.GraphicsDevice` 创建/获取位于 `DLSSPass.SR.cs SetupSuperResolution`；
- `BeginFrame/SetupDRSScaling/Render` 走 SR service/backend；
- RR backend 入口不改行为；当前 RR 仅 preflight/`NotSubmitted`，不得把 SR 迁移写成接通 RR。

### `SR-H-02` SR view state

- 替换 `NVIDIA.DLSSContext` 为 SR viewport state；
- 处理 input/output/quality/optimal settings/revision/extent；
- 处理 context recreate/reset；范围内尺寸复用与越界重建分别验证；
- 处理 camera expiry 和 multi-view；SceneView 验证不误激活/不串历史（当前 DRS 入口限 Game 相机）；
- 记录选择/已录制/同帧输出有效/GPU 完成状态与 outcome。

### `SR-H-03` SR frame resource handoff

- 从 `Texture`/RenderGraph handle 在唯一交接点生成 SR native descriptors；
- 绑定 source/output/depth/MV、exposure（如接入）/bias hint；
- 固定 output viewport 与 per-tag extent；
- 明确 lease/ticket 持有者（Runtime service/host）、唯一交接调用（`DoDLSSPass` facade）和下游消费；不在 RenderGraph lambda 内解析资源或 P/Invoke；
- 通过 shared ticket 交给 render event；
- 将同帧有效的 output/全输出尺寸 fallback 交回 HDRP consumer；
- `FinalPass` 仅在同帧输出有效时跳过额外 spatial upsample，不按路由布尔值直接跳过。

### `SR-H-04` SR DRS

- `SetupDRSScaling` 调用 Streamline optimal settings；
- 保留 HDRP `ScaleFn`/min/max policy；
- 当前 DRS 有效 extent 按每个 tagged resource 传递；
- 范围内尺寸按 extent 复用 vs 越界 viewport rebuild/reset 分开验证；
- 动态 DRS 恢复与 Off/Classic 回归；
- 不让 RR fixed-resolution path 被 SR 逻辑污染。

### `SR-H-05` SR injection points

验证 BeforePost、AfterDepthOfField、AfterPost（每点明确资源可用点、唯一交接、输出有效与消费、分辨率组/FinalPass）：

- source 颜色域和 depth/MV、曝光同帧；
- `SetCurrentResolutionGroup` 正确；
- DoF/MotionBlur/Uber/FinalPass 顺序正确；
- 不发生双重 spatial upsample；
- UI/HUD output 不被 fallback 覆盖；
- 未写缓冲/仅提交未完成状态不得被下游消费。

### `SR-H-06` baseline parity

- 先确认 `SR-B0` 封存的 NVUnityPlugin baseline 可复跑；
- 同一场景/轨迹运行 Classic、NVUnityPlugin baseline、Streamline SR、SR failure fallback；
- 记录图像差异、MV/jitter/exposure/reset 差异、CPU/GPU/VRAM 变化和明确归因；
- 按 `SR-VAL-01`/todolist §11.1 的硬失败项与 owner 签收差异判定，不以“画面相似”代替契约验证；
- 现有 `B1SR`/`W2SRFallback` 不能替代新增的 Streamline SR 测试分类。

**SR-B3 通过条件：** 经 owner 授权的隔离 HDRP 对照下，non-XR Streamline SR 路径可运行；封存 baseline 对照完成；Classic/SRFallback/RR regression 通过；差异按 owner 签收。未通过宿主准入门时只能报告 diagnostic/isolated scope，不得宣称 production active。

---

## 8. P3 / SR-U：UI/config/debug

### `SR-U-01` Editor UI

- 移除对 `UnityEngine.NVIDIA.DLSSQuality` 的 production 依赖，建立旧序列化值到项目 Contracts enum/稳定整数的映射；
- 保留 quality/mode/injection/optimal/sharpness 字段；标注 sharpness 在锁定 SDK 已 deprecated 及映射限制；
- 补充 `Editor/RenderPipeline/Settings/RenderPipelineSettingsUtilities.cs` 的 DLSS keyword 过滤迁移；
- capability message 显示 backend/feature/reason；
- 不隐藏 SR UI 只是因为 `ENABLE_NVIDIA_MODULE` 被删除；
- RR UI/guide UI 不被 SR UI 重构破坏。

### `SR-U-02` debug/status

替代 `NVIDIADebugView` 的最小信息：

- Streamline session 状态；
- SR support/active/backend；
- RR support/active/backend 与当前宿主门/范围（diagnostic vs production）；
- current camera/input/output/quality/preset/有效 extent；
- last result/outcome/failure reason（含三态）；
- viewport/generation/ticket/fence/receipt/ack；
- fallback count；
- 仅 development/debug 可见；不直接调用 native、不改 RR 状态。

### `SR-U-03` packaging

- Streamline DLL 只走 approved staging；区隔 development/production；
- Player plugin inclusion/exclusion；
- no dev DLL in release；
- App ID/notices/license path；
- clean project/clean Player build 检查；
- 退役候选验收包含空插件目录与无旧 NVIDIA DLL 加载检查。

---

## 9. P4 / SR-B4：联合调试和回归

> B4 只做联合验收与回归，不包含 NVUnityPlugin 退役实施；退役候选在 §10 单独批准和执行。每个宣布 production active 的宿主必须已有通过记录的宿主准入门（Editor/Player 分开）。

### `SR-I-01` mode arbitration

验证所有请求组合：

- Off→SR；
- SR→Off；
- SR→RR；
- RR→SR；
- RR 未成为候选 → 原 SR 路径可保留（若请求且满足 SR）；
- RR 已 pin 为候选后终检失败 → RR 既有 fallback，不同帧切 SR；
- SR support fail→Classic；
- evaluate fail→按三态处理；
- camera destroy/pipeline rebuild/device loss。

断言：唯一裁决者为 `DualFeatureCoordinator`；互斥键 `(feature, cameraId, viewId, frameIndex/generation)` 每键同帧最多一个 feature ticket 批次，多相机/视图/首帧配对票据不被误杀；SR/RR 不共享 history、viewport handle、fallback descriptor 或 output ownership；切换按停收/drain/退役/新 setup/reset 顺序。

### `SR-I-02` RR regression

- **共享改动快速门：** 任何共享 native session/ticket/resource generation/facade helper 变更，在 SR 继续前先跑 RR 现有快速回归与 RR B1/ABI tests；失败即停 SR 迁移。
- **B4 完整矩阵：** 执行现有 RR regression matrix，至少包括：
  - guide/coverage/preflight；
  - ray tracing denoiser bypass；
  - hit distance；
  - exposure/jitter/MV；
  - C5 spatial fallback；
  - resource lease/release；
  - existing B2 failure controls。

任何失败先停止 SR 迁移，不得修改 RR gate 让测试变绿；当前 RR B2 NOT PASSED，不得写成通过。

### `SR-I-03` Player/Editor split 与宿主准入门

- 宿主准入门位于对应宿主的生产 evaluate 之前，Editor 与 Player 分别签收；
- Editor PlayMode：无受支持 Present 路径时只报告 diagnostic/isolated scope（不要求 Present）；只有通过 Editor 宿主门才可宣称 Editor production active；
- StandaloneWindows64 Player：独立 startup/resize/Present/common 每帧簿记/exit；通过 Player 宿主门后才可宣称 Player production active；
- 两者分别记录 DLL set、driver、App ID、SDK logs、证据路径；
- Editor 结果不能闭合 Player 宿主门，Player 结果也不能闭合 Editor 宿主门或 Editor UI/debug barrier；
- 宿主门未关闭的宿主在 B4 矩阵中记录为 closed/blocked，不以整体结论覆盖。

### `SR-I-04` XR and multi-view

在 non-XR B3 通过后再做：

- single-pass multi-view；
- multipass；
- view count change；
- per-view resource tags/互斥键；
- output copy；
- XR fallback。

若 Streamline SR 不支持当前 XR host path，必须记录 explicit unsupported/fallback，不得静默使用第一 view 结果。退役前将 XR/其他平台写入 owner 签收的处置表（已支持/保留替代/批准停止支持），验证回退不等同批准停止支持。

### `SR-I-05` performance/stability

- SR vs 封存 NVUnityPlugin baseline 的 CPU/GPU/VRAM；
- SR vs RR session memory isolation；
- resize/mode switch soak；
- multiple cameras/SceneView（确认不误激活、不串历史）；
- device removal/queue failure/no receipt/timeout；
- Player exit and shutdown；
- no per-frame managed allocation regression in hot path；
- 性能/画质差异按 §8.4 口径由 owner 签收，硬失败项不以指标平均掩盖。

---

## 10. P5 / SR-RETIRE：退役 NVUnityPlugin

> **顺序（勘误）：** 必须先通过 B3、B4、各宿主门和 owner 批准，才创建独立退役候选变更；`SR-R-*` 的审计项是**退役候选验收项**，不是开始退役的前置条件。候选验收通过后再由 owner 批准合入/发布；不得先删 NVUnityPlugin 再补功能，也不得把 baseline fixture 变成 production 依赖。

### `SR-R-01` source cleanup audit（退役候选验收）

确认以下生产路径引用清零或被明确隔离到 baseline fixture：

- `NVUnityPlugin`；
- `NVIDIA.GraphicsDevice`；
- `NVIDIA.DLSSContext`；
- `NVIDIA.DLSSTextureTable`；
- `UnityEngine.NVIDIA.DLSSQuality`；
- `ENABLE_NVIDIA_MODULE`；
- `NVIDIADebugView`；
- old DLSS Project ID semantics；
- Editor `Editor/RenderPipeline/Settings/RenderPipelineSettingsUtilities.cs` 的 DLSS keyword 过滤及其他隐式依赖。

审计在退役候选提交上执行，逐项记录文件/符号/隔离位置。

### `SR-R-02` compile/package matrix（退役候选验收）

- Streamline-only Runtime compile；
- Streamline-only Editor compile；
- test assemblies compile；
- Windows D3D12 Editor；
- Windows D3D12 Development Player；
- clean release build；
- no unexpected `com.unity.modules.nvidia` dependency；
- no old NVIDIA DLL loaded at runtime（干净库/空插件目录验证）。

### `SR-R-03` baseline preservation

baseline 可保留在：

- 外置 comparison fixture；
- development-only assembly；
- validation metadata/raw evidence；

但不得进入 Streamline production backend，不得使 production build 依赖 NVUnityPlugin。baseline 必须在 B0 就封存可复跑版本；退役候选只改变其在仓库中的隔离方式，不改变对照能力。

### `SR-R-04` final handoff

交接必须包含：

- source audit（候选提交）；
- barrier summary；
- SR/RR joint matrix；
- 宿主准入门 Editor/Player matrix；
- package/permit/signature/App ID record；
- known limitations / 平台与 XR 处置表；
- rollback plan（回到隔离 baseline fixture，不恢复生产混用）；
- 证据归档索引与清理记录。

---

## 11. 建议执行命令类别与产物治理

具体路径/Unity executable 以 `PLAN/02` 的环境记录为准；任务执行时只允许追加 evidence 到 SR 专用外置 root，不复用 RR 证据树作为写入目录。

```text
# 静态/源码
git diff -- PLAN/02-DLSS_RR-Integration
搜索 NVUnityPlugin / UnityEngine.NVIDIA / ENABLE_NVIDIA_MODULE
搜索 kFeatureDLSS / kFeatureDLSS_RR / slDLSSGetOptimalSettings
搜索 sharpness / useAutoExposure / kBufferTypeExposure / kBufferTypeBiasCurrentColorHint

# Native
CMake configure/build/test（外置 build directory）
N2/N3/N4 风格 offline/native tests

# Unity
EditMode contracts/runtime（新增 SR 分类）
PlayMode SR fake / SR fallback / camera lifecycle（新增 SR 分类）
HDRP Classic/SR baseline/Streamline SR（隔离/诊断/宿主门分开标记）
StandaloneWindows64 Player smoke

# 证据
每次 run 使用独立外置目录
保留 XML/log/hash/环境摘要
不得把 raw DLL/PNG/FP16/readback 复制进 PLAN/03
```

### 11.1 证据留存、清理与恢复规则

1. **仓库留存**：`PLAN/03-DLSS_SR-Integration/validation/<Gate>/<RunId>/` 只放脱敏摘要、索引、manifest 和按既定规则归档的小型 XML；`docs/` 不存放任何运行产物。Git 不保存 raw DLL、PNG、FP16、readback、SDK 或截图原件。
2. **外置原件**：`E:/DLSSSR-Evidence/<Gate>/<RunId>/` 保存原始 XML、Unity/SDK 日志、读回、截图/捕获及 manifest；不得写入或覆盖 `E:/DLSSRR-Evidence` 下 RR 原件。
3. **manifest 最低字段**：源码 commit、迁移基线/HEAD、运行环境（Unity/GPU/driver/OS/SDK/DLL 集合哈希）、授权范围、命令与筛选器、退出码、总数/通过/失败/跳过、每个产物 SHA-256、故障原因、宿主门/诊断范围标记。
4. **运行分离**：通过、失败、反例、中断、被拒绝的运行使用独立 RunId，不覆盖；无 XML 时记录原因并保留日志，不算通过；已归档并引用为签收证据的 XML 和失败证据不进入临时清理名单。
5. **清理前先归档核验**：对照 manifest 校验 SHA-256 与 XML 可解析性；未核验不得清理。清理范围仅限本次任务创建的 staging、临时 DLL、外置构建目录、临时场景/测试导入和隔离副本。
6. **清理后核对**：核对 Git 状态、插件加载列表、剩余证据清单和 manifest 索引；确认不误删用户 ProjectSettings、RR 原件、未知归属文件和仍被签收引用的原件。
7. **恢复**：只恢复本次有登记的设置/资产变更；用户已有的 `ProjectSettings/ProjectSettings.asset`、`QualitySettings.asset` 修改始终不触碰。清理/恢复动作记录到对应 RunId 的 summary。
8. **退役善后**：退役候选验收后才清理旧 DLL staging/旧插件目录；清理前确认无 active ticket/resource lease 且有序 shutdown 已完成；不得删除 baseline 隔离对照 fixture 的证据。

---

## 12. 当前执行顺序

1. 先完成 SR-B0 文档/环境/owner review：包含本轮勘误复核、baseline 可复跑封存、唯一写入权、宿主门计划、失败三态、证据清理和退役顺序。
2. 再做 SR-N/SR-C 的 no-evaluate contract（SR-B1）；不直接改 HDRP SR pass，不执行真实 evaluate。
3. SR-B1 通过并经 owner 授权后，在隔离环境实现 B2 synthetic SR evaluate 和 shared lifecycle。
4. SR-B2 通过后接 HDRP non-XR SR 诊断/隔离 backend（SR-B3）；每个宣布 production active 的宿主先通过宿主准入门。
5. SR-B3 通过后做 SR/RR 联合调试（SR-B4）；此阶段不删除 NVUnityPlugin baseline。
6. SR-B4、各宿主门和 owner 批准后，才创建并审计 SR-RETIRE 退役候选；候选验收通过后再批准合入/发布。
7. 每个任务按 §11.1 归档证据、先核验后清理；共享改动先跑 RR 快速回归；任何硬失败停下修根因。

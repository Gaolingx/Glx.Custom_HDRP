# 03 · DLSS-SR Streamline 迁移交接文档

**迁移基线：`f3e1531a45be39b58d48aee0eae16d368190e2f8`**  
**复核时 HEAD：`cf19a6dcd001dae6b62a72c6abe2cae725e15d60`（相对迁移基线仅 `PLAN/02` 的 B2 `RunSummary.md` 增加 12 行隔离展示记录；RR 仍 B2 NOT PASSED）**  
**日期：2026-12-24（含一轮复核勘误）**  
**状态：设计冻结候选（SR-B0 未签收）；尚未开始 SR 代码迁移。**

本文只记录当前状态、边界、阻塞和下一步，不重新定义 `SR-*` 契约。契约以同目录 [DESIGN.md](DESIGN.md) 为准；第三方出处以 [research.md](research.md) 为准；任务依赖以 [todolist.md](todolist.md) 为准。

---

## 本轮交付记录（2026-12-26，本地 DLSS-RR 显式用户开关链）

- 提交：`babd650`（`feat(dlss-rr): deliver explicit user opt-in chain for local Editor RR`）。
- 已交付主工程本地 Editor 链：HDRP Pipeline Asset `allowDLSSRayReconstruction` 权限开关与 UI 说明；默认关闭的 `DlssRRUserSettings` 用户选项和 `DlssRRConfiguration` 默认资源（Off/Quality/Default）；`DlssRRBackendRegistry` 注册/延迟安装与失败回退 Classic；Editor 专用宿主 `DlssRREditorHost` 及本地验收驱动 `DlssRRLocalAcceptance`；原生 `User` 执行阶段与 Editor/Player 共用平台门。开关只由显式用户选项驱动，capability 不代替用户选项。
- 已验证：EditMode `RuntimeUserSwitchTests` 7/7；PlayMode `W2UserOption` 2/2；PlayMode `W2AssetGate` 1/1。本地 Windows Editor 图形会话验收（隔离工程副本，避免触碰用户 ProjectSettings）输出 `LocalPass`：4 帧真实 RR 成功、`lastSdkResult=0`、`visibleProofVerified=true`、释放/退役票据覆盖最终帧、`sdkStopStatus=0`、`presentRestoreStatus=0`；证据在 `E:/DLSSRR-Evidence/RR-LocalUserSwitch-20261226-140146/`（`Acceptance.xml`、`FirstRR.png`、`Editor.log`）。该次验收使用 `-force-d3d12-debug`，因为原生的 Editor 资源状态断言依赖 D3D12 debug layer；`nvngx_dlssd.dll` 停机后仍驻留（`sdkUnloadStatus=1`），未视为干净卸载。
- 作用域限制：以上只证明主工程**本地 Windows Editor** 的显式开启链、可见原生 RR 帧与 release/retire/Present 恢复；不证明 Player 运行时 RR、生产默认放行、发布或再分发范围。主工程 Player 侧目前只有共享用户开关、平台门和 Classic 回退语义，尚无 Player RR 后端/present 宿主实现；Player 请求 RR 会因缺少后端或 preflight 拒绝而回退 Classic。任何 Player Mode 拼图只能作为外部隔离 fixture 的验证证据另行标注，不得反向写成主工程 Player 支持或 B2/生产通过。

---

## 1. 当前结论

- 目标是逐步将 HDRP DLSS-SR 从 NVUnityPlugin 迁移到 Streamline SDK。
- HDRP `DLSSPass` 必须继续分 SR/RR 两套 backend；不能把两个 feature 合成一个 context/options/resource path。
- RR 已有隔离基础设施尽量不动，但不把 RR 当作已接通的生产后端：当前 `DLSSPass.Create` 固定 RR=false、RR 适配器仅 preflight/`NotSubmitted`、公开 callback/submit 未接通，RR B2 NOT PASSED；SR 只复用 RR 的 shared native session、资源 descriptor、ticket、lifecycle、state/logging 习惯，不复用 RR 的 guide/coverage/bypass/options 语义。
- NVUnityPlugin 是条件源码依赖（当前 `Packages/manifest.json` 未声明 NVIDIA 模块），保留为 baseline 对照；必须在修改 SR 接线前封存可复跑隔离 baseline。最终 production path 退役，但 baseline 证据保留。
- 当前已新增 `PLAN/03-DLSS_SR-Integration/docs` 四份文档并完成一轮复核勘误；没有修改 `PLAN/02-DLSS_RR-Integration` 文档/证据，没有修改代码、ProjectSettings 或第三方 DLL。四份文档由本任务统一提交，提交内容仅限本目录。

---

## 2. 当前仓库状态

### 2.1 Git

- 当前分支：`main`。
- 用户现有未提交变化：
  - `ProjectSettings/ProjectSettings.asset`；
  - `ProjectSettings/QualitySettings.asset`。
- 这两份修改不属于 SR 迁移，不能恢复、暂存、提交或覆盖。
- 迁移基线：`f3e1531a45be39b58d48aee0eae16d368190e2f8`。
- 复核时 HEAD：`cf19a6dcd001dae6b62a72c6abe2cae725e15d60`；`git diff --stat f3e1531..HEAD -- PLAN/02-DLSS_RR-Integration` 仅显示 `validation/B2/RunSummary.md`（+12 行隔离展示记录），`PLAN/02` 相对 HEAD 无本地改动。
- 本任务目标目录原先不存在，现包含：
  - `PLAN/03-DLSS_SR-Integration/docs/DESIGN.md`；
  - `PLAN/03-DLSS_SR-Integration/docs/research.md`；
  - `PLAN/03-DLSS_SR-Integration/docs/todolist.md`；
  - `PLAN/03-DLSS_SR-Integration/docs/HANDOFF.md`。
- 上述四份文档统一提交，不包含 ProjectSettings。

### 2.2 现有 SR

当前 HDRP SR 仍由 `DLSSPass.SR.cs` 通过：

- `NVIDIA.NVUnityPlugin`；
- `NVIDIA.GraphicsDevice`；
- `NVIDIA.DLSSContext`；
- `NVIDIA.DLSSTextureTable`；
- `NVIDIA.DLSSQuality`；
- `ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE`。

现有 SR 已经具备 baseline 价值，但当前是**条件依赖/可复跑前需封存**的对照：

- `Packages/manifest.json` 当前未声明 NVIDIA 模块；NVUnityPlugin 为条件源码依赖；
- 设备创建/获取在 `DLSSPass.SR.cs SetupSuperResolution`，`DLSSPass` constructor 只取已有 device + 创建 CommandBuffer；
- 现有 `B1SR`/`W2SRFallback` 属于 NVUnityPlugin baseline 测试，不是 Streamline SR 失败回退；
- `Tests/PlayMode/WP-V/CameraRegressionTests.cs` 的 `RequireSRContext` 反射读取旧 `DLSSContext`，backend 切换后会失效；
- SR-B0 必须在修改 SR 接线前，在隔离副本/配置中封存并验证可复跑 baseline（或记录缺口）。

现有 SR baseline 行为清单：

- quality/mode/output size；
- optimal settings 驱动 DRS；
- sharpness/preExposure；
- jitter/MV/reset；
- BeforePost/AfterDepthOfField/AfterPost；
- XR single-pass 临时 view copy；
- camera state expiry/cleanup；
- bias color mask（旧插件语义，与 Streamline hint 不等价需实测）。

这些行为不能在 Streamline 迁移中凭感觉重写，必须逐项对照和记录差异。

### 2.3 现有 RR

RR 已有可复用的隔离基础设施：

- `Glx.DLSSRR.Contracts`；
- Runtime service、fake backend、camera binding、submission ticket；
- `GlxDLSSRR` native bridge；
- Streamline RR feature 相关的 native queue/lifecycle 隔离证据；W2b 非 evaluate 退役 ABI 已在隔离范围验证；
- HDRP RR preflight、guide capture、coverage/bypass 相关代码和验证；
- 既有 `PLAN/02` 契约与验证 evidence。

**现状边界：** RR 当前不是已接通的生产后端：HDRP `DLSSPass.Create` 固定 RR=false，`DLSSPass.RR.cs` 仅上报 `NotSubmitted`，公开业务 callback/submit 未接通，RR 候选仅限 `WindowsEditor && D3D12` 主 Game 相机；RR B2 仍 NOT PASSED（11 项硬门开放）。本任务中 RR 是 protected surface；任何 shared native/session/facade/helper 变更必须先在 SR 继续前跑 RR 快速回归；不得修改 RR gate 让测试变绿。

### 2.4 仍未完成的 SR 部分

- `kFeatureDLSS` SR feature adapter；
- SR 专用 C ABI；
- SR 专用 `sl::DLSSOptions`/optimal settings/frame tags；
- SR service/backend/fake；
- `DLSSPass.SR.cs` Streamline backend；
- SR-specific jitter/MV/exposure contract；
- SR DRS 动态 viewport 生命周期；
- SR Streamline synthetic/real evaluate；
- SR/RR 联合 mode coordinator；
- NVUnityPlugin production references 清理；
- Streamline SR UI/debug/package path；
- SR Editor/Player/Present barrier。

---

## 3. 保护边界

### 3.1 明确不可修改

- `PLAN/02-DLSS_RR-Integration/docs/**`；
- `PLAN/02-DLSS_RR-Integration/validation/**`；
- 已有 RR raw evidence/XML/log；
- 用户 ProjectSettings 未提交修改；
- RR guide producer、hit-distance producer、RR preflight/fallback 规则，除非在独立审查中发现必须变更并获得明确批准。

### 3.2 允许新增/修改

只有在对应 barrier 和 owner 批准后，才允许修改：

- `Assets/Plugins/Glx.DLSSRR/Native/**` 的 SR feature adapter/shared session extension；
- `Assets/Plugins/Glx.DLSSRR/Runtime/**` 的 SR contracts/service/backend/tests；
- HDRP `DLSSPass` facade 和 SR-specific backend；
- SR-specific DRS/capability/UI/debug 接线；
- 新的 SR tests/runner（新增分类，不改名复用旧 baseline 测试）；
- SR 专用外置 evidence root `E:/DLSSSR-Evidence` 中的运行原件（不复用/覆盖 RR 证据树）。

---

## 4. 当前冻结方向（冻结候选，B0 签收后生效）

以下方向已经写入 `DESIGN.md`，B0 签收后按冻结契约执行，实现阶段不应重新争论：

1. **一个 shared Streamline session，两个 feature adapter。** SR 使用 `kFeatureDLSS`，RR 使用 `kFeatureDLSS_RR`。
2. **RR C ABI 不改名、不追加 SR 字段。** SR 使用独立 `glx_sr_*`/版本化 shared-session API。
3. **HDRP `DLSSPass` 双 backend。** 共享 facade/lifecycle shell，不共享 feature context/options/resources/history。
4. **SR 保留 HDRP DRS/injection point baseline。** RR 的 fixed resolution/BeforePost/bypass 不套给 SR。
5. **SR resource set 最小化。** SR 只需要 input color/output/depth/MV/optional bias mask；RR guides 不进入 SR frame。
6. **SR failure 三态 fail-closed。** 录制前拒绝走 Classic；状态安全时交付全输出尺寸空间 fallback；交接未知/状态不可恢复/设备丢失则停消费、隔离租约、不承诺写出；不假报 active，不把 SR failure 同帧转成 RR。
7. **NVUnityPlugin 只作为 baseline。** 迁移完成前不删除；迁移完成后从 production path 退役但保留隔离对照证据；进入退役候选前必须先完成 B3/B4/宿主门/owner 批准，候选验收后再批准合入。
8. **宿主门与验证范围分层。** B2 synthetic 隔离、B3 诊断/隔离对照、生产 active 分开标记；隔离运行仍按 DESIGN §3.5，不能继承 RR 偏离授权。Editor 与 Player 分别在各自生产运行前完成宿主准入。
9. **资源退役顺序对齐 RR 已签收 ABI。** 排空/真实 fence → 单次 RELEASE → 匹配回执 → Native 放下 Unity 底层引用 → Unity 实际退役 RTHandle → host ack → 才允许复用/关闭；仅明确未交接完整批次可取消，结果未知停收、不取消、不重发。

---

## 5. Barrier 当前状态

| Barrier | 当前状态 | 说明 | 下一动作 |
|---|---|---|---|
| `SR-B0` | 未签收 | 四份文档及一轮勘误已写入；baseline 封存/owner review 未完成 | review 契约、SDK、Present/宿主门、baseline 封存、平台处置、证据清理 |
| `SR-B1` | 未启动 | 无 SR native ABI/runtime contract | 仅做 no-evaluate SR feature adapter、fake、离线负例和 ABI 布局 |
| `SR-B2` | 未启动 | 无 SR synthetic evaluate 证据；当前 RR B2 NOT PASSED | 依赖 SR-B1 和授权后的 shared queue；隔离合成证据 |
| `SR-B3` | 未启动 | HDRP SR 仍走条件 NVUnityPlugin | 依赖 SR-B2，先 non-XR 诊断/隔离对照；宿主门 separate |
| `SR-B4` | 未启动 | 未做 SR/RR 联合调试 | 依赖 SR-B3 + RR regression；联合验收不含退役实施 |
| 宿主准入门 | 未启动 | Editor/Player 分别签收，位于对应生产 evaluate 前 | Editor 无 Present 时仅 diagnostic；Player 独立证明 Present/common/resize/shutdown |
| `SR-RETIRE` | 未开放 | NVUnityPlugin 仍是 baseline/当前 SR 路径 | B4、宿主门、owner 批准后才创建退役候选；候选审计后再批准发布 |

任何“Streamline DLL 能加载”“SR menu 可见”“support query 成功”“synthetic output 有图”的结果，都不能直接关闭 SR-B3、SR-B4 或宿主准入门。

---

## 6. 建议下一轮操作顺序

### 第一轮：主工程只查不改 / SR-B0 review

1. 再次检查 `git status`，确认 ProjectSettings 修改仍保持未触碰；记录迁移基线 `f3e1531` 与复核 HEAD `cf19a6d` 的差异仍为 RR B2 RunSummary。
2. 检查 `git diff -- PLAN/02-DLSS_RR-Integration`，确认 RR 文档/证据未改变；确认 RR 仍为 B2 NOT PASSED，不把隔离证据写成生产通过。
3. 锁定 Streamline SDK 2.14.16 headers/runtime 文件集、签名、SHA、license 和 App ID 范围；记录 sharpness deprecated、`useAutoExposure`、Exposure/Bias hint、per-tag extent 等事实。
4. 逐项审查 `SR-*` contract、本次勘误、唯一写入权矩阵、失败三态、模式裁决互斥键、宿主准入门和平台/XR 处置；确认无重复定义、两个 owner 或过期基线引用。
5. 封存可复跑 NVUnityPlugin baseline：在隔离副本/配置中验证启动与对照输入（当前主工程 manifest 无 NVIDIA 模块）；记录结果或明确缺口。
6. 形成 SR-B0 review note；核对本轮文档修订与证据清理/留存规则；没有 B0 签收批准前不要改 `DLSSPass.SR.cs` 或开始真实 evaluate。

### 第二轮：SR-N/SR-C 并行（no-evaluate）

- SR-N：native feature/session/ABI/optimal settings no-evaluate；
- SR-C：SR DTO/service/fake/ticket/failure tests；
- SR-V：资源格式/状态/常量 contract probes；
- SR-U：UI/config mapping research；
- SR-I：只做共享文件冲突审查与串行合并，不与 subagent 并发修改 facade。

通过 SR-B1 后且获 owner 授权，才允许接 SR real command event/evaluate/真实资源分配与生命周期；共享改动先跑 RR 快速回归。

### 第三轮：SR-B2 synthetic

- 先合成 input/output/depth/MV/exposure/bias hint resources；
- 验证 success/三态 fallback/state restore/fence/release 关联/未知交接/超时；
- 记录 SDK return、fence、readback、fallback pixels 与延迟退役关联；
- 不接 production HDRP source 和 RR guides，不宣称生产 active/Present。

### 第四轮：HDRP SR non-XR（诊断/隔离）

- 使用 B0 封存的 NVUnityPlugin baseline；
- 接 `DLSSPass.SR.cs` Streamline backend；
- 先固定输出/固定 quality/单相机/BeforePost；
- 再接 DRS、AfterDoF、AfterPost、多相机/SceneView（验证不误激活）；
- 每个切片都跑 Classic/SR baseline/Streamline SR/SRFallback；宿主门未关闭时仅报告 diagnostic/isolated scope。

### 第五轮：SR/RR 联合与退役候选

- 先跑 RR 快速回归/完整 regression；
- 可先用 fake 验证相机帧互斥及视图批次防重；再验证真实切换、resize/camera destroy/pipeline dispose/device loss；
- Player/Editor 分别先通过对应宿主准入再跑生产项；必验宿主未准入或真实联合项缺 RR 路径/授权时，B4 标 `Blocked`，不进入退役候选；XR 与性能仍按各自范围留证；
- B4 通过后由 owner 批准创建退役候选，执行候选审计后再批准发布，最后清理 staging/旧插件目录并归档证据。

---

## 7. 关键开放风险

### R1：Streamline SR 的真实 command/Present host 与宿主门

当前 RR 隔离证据不能自动证明生产 SR host。必须区分 B2 隔离、B3 诊断/隔离对照、生产宿主准入；Editor 与 Player 分别证明 frame bookkeeping、Present/common、resize 和 orderly shutdown。Editor `GetSwapChain()` 返回空、Player getter 不等于 `presentCommon`；若没有受支持的 Editor Present path，Editor 只能保留 diagnostic scope，不得作为 production active；Player 需独立通过宿主门。

### R2：SR jitter/MV 语义

旧插件的负 jitter、负输入尺寸 MV scale、Y 反转是 baseline 事实，不是 Streamline contract。必须用 SR overlay/读回/对照矩阵确认，否则最容易出现 ghosting、拖影和错误 reset。

### R3：SR 动态分辨率、per-tag extent 与 viewport 重建

SR 与 RR 的尺寸策略不同。SR 需要保留动态 DRS，但锁定 SDK 要求为每个 tagged resource 传当前有效 extent；范围内尺寸复用 vs 越界重建/reset 需另行实测，不能直接把 RR 的 fixed-size 假设或旧插件的每次重建假设照搬。

### R4：底层格式/typed view/state

Unity HDRP 的 logical view、typeless backing 和实际录制 state 可能不同。只通过 C# `Texture` 类型或旧插件能运行不能证明 Streamline tag 合法；SDK 指南虽声明管理资源状态，项目仍需实测录制状态和恢复。

### R5：共享代码误伤 RR

shared session、ticket、state restore、resource generation 和 shutdown 是最危险的交叉面。任何修改都必须先跑 RR existing tests/快速回归，再看 SR；不得修改 RR gate 让测试变绿。

### R6：发布合规

development DLL、temporary App ID 和 local signed candidate 只能用于批准范围内验证；生产 SR/RR 需要独立的 signed production set、App ID 和许可记录。

### R7：XR 与其他平台处置

当前 SR baseline 有 XR copy 逻辑，但 Streamline SR per-view 约定尚未验证。不能把 baseline XR 支持当成 Streamline XR 支持；退役前必须有 owner 签收的“已支持/保留替代/批准停止支持”处置表，不能仅以验证回退代替批准停支持。

### R8：baseline 封存与范围误判

主工程当前未安装 NVIDIA 模块，旧 SR 证据来自旧配置；若不先封存可复跑 baseline，SR-B3/SR-B4 对照会失去可信基准。同时不得把 B1 离线/fake、B2 隔离合成、B3 诊断对照或宿主门未关闭路径写成生产通过。

---

## 8. 交接给下一执行者的注意事项

- 不要先删 `NVIDIA.GraphicsDevice` 或 `ENABLE_NVIDIA_MODULE`；那是退役候选验收阶段工作，且需 B4/宿主门/owner 批准。
- 不要把 `GlxDLSSRR.cpp` 的 RR `feature` 全局变量直接改成 SR/RR 可变变量；需要 feature-specific adapter 和 shared session。
- 不要把 SR frame 伪装成 RR frame 以快速调用已有 `glx_rr_submit_frame`。
- 不要让 `DLSSPass.SR.cs` 直接 P/Invoke `NativeRR`；HDRP 只能通过 Contracts/service facade。
- 不要在 B1 执行真实 render event/evaluate/真实资源分配；这些在 B2 获 owner 授权后接入。
- 不要修改 RR `PLAN/02` 文档来“解释”SR 迁移；在本目录添加 SR contract 或 cross-reference。
- 不要修改 RR preflight/gate 或改写 RR 既有“未成为候选/已 pin 后终检失败”分支来配合 SR。
- 不要用隔离 synthetic evaluate、B3 诊断对照、SR baseline、Classic output、menu screenshot 或宿主门未关闭路径关闭 production barrier。
- 不要将 Unity Editor 结果和 Player 结果合并为一个“平台通过”；宿主准入门分别签收。
- 所有新增 raw evidence 放 SR 专用外置 root `E:/DLSSSR-Evidence`（或后续批准的外部 root），不复用/覆盖 RR 证据树；Git 只保留小型 summary/index。
- 证据清理必须先核验归档/manifest，再清理本次创建的 staging/temp DLL/build/scene；只恢复有登记的设置变更，不触碰用户 ProjectSettings、RR 原件和未知归属文件。

---

## 9. 预期最终交付

完成 SR-RETIRE 后，交接包必须包含：

1. Streamline SR native/runtime/HDRP/UI 变更列表；
2. SR-B0 到 SR-B4 barrier summary，以及 Editor/Player 各自宿主准入门记录；
3. SR baseline vs Streamline SR 对照矩阵（含封存 baseline 信息）；
4. SR/RR/Classic 联合调试矩阵与互斥键验证；
5. Editor/Player 分开证据与作用域标记；
6. DRS/per-tag extent/jitter/MV/exposure/bias hint/reset contract evidence；
7. resource state/fence/release receipt/ack/shutdown evidence（同帧与延迟关联分开）；
8. production DLL/signature/App ID/license/package record；
9. NVUnityPlugin source audit（候选提交）和退役说明，含平台/XR 处置表；
10. 已知限制、rollback 到隔离 baseline fixture 的方法、未关闭问题；
11. 证据归档索引、manifest 校验和清理/恢复记录。

在上述交付齐全前，状态只能写成“Streamline SR 迁移进行中”或“SR baseline/Streamline SR 局部验证”，不能写成“NVUnityPlugin 已完全退役”。

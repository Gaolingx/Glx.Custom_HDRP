# 05 · DLSS-SR/RR 统一设置、校验流与资产面板 — 设计契约

- 文档状态：终稿（只定义设计与契约，不包含代码实现；实现按 `UR-CHANGE-01` 与 `UR-PANEL-01` 分两阶段推进：先字段/服务/校验流，再面板字段）
- 总原则：**不做旧 pipeline asset/settings 的迁移、回退或兼容设计**；直接修改/删除现有序列化字段与相关类。
- 代码基线：仓库 `E:\GitHub\Glx.Custom_HDRP`，分支 `main`，HEAD `2b03b16`；工作区当前有 4 个未提交资产改动（`Sponza_2.unity`、`Scene Settings Profile - Day.asset`、`HDRP High Fidelity.asset`、`QualitySettings.asset`），属于 Owner 当前编辑器会话状态，本任务**不读取为基线、不擅自改写、不提交**（实现阶段若需清理场景组件/重配资产，先与 Owner 确认）。
- 上游冻结契约：`PLAN/02-DLSS_RR-Integration/docs/DESIGN.md`（下称 **02 DESIGN**）、`PLAN/03-DLSS_SR-Integration/docs/DESIGN.md`（下称 **03 DESIGN**）。本任务**不修改** `PLAN/02/**`、`PLAN/03/**` 任何文件；冲突处按 §0.2 覆盖登记裁决。
- 触发案例：2560×1440、RR Render Scale 0.49 → 输入 1254×706 < SDK 下限 1280×720 → `settings 4`（`RRResult.InvalidArg`）→ Editor RR host 抛错并停 SDK；同时面板改 “DLSS-SR Quality = Ultra Performance(3x)” 不生效，因为资产 Upscaler 仍是 RR。另：开 RR 自定义 profile 必须逐相机挂 `DlssRRCameraBinding` + `DlssRRContentProfile` 资产。

---

## 0. 治理、范围与契约索引

### 0.1 文档纪律

1. 本文所有 `UR-*` 契约只在此定义一次；后续 HANDOFF、任务书、测试计划只按 ID 引用，不复述数值/规则。
2. 语义与结构分离：本次改的是**分辨率选择模型、设置驻留、校验归属和错误呈现**；不改 RR/SR 会话生命周期、退役栅栏、Present 钩子、资源租约、SR/RR 互斥仲裁、DLSSPass 资源策略与注入点语义、coverage fail-closed。
3. 本项目非生产项目：**不需要**旧资产/旧场景/旧 serialized 字段的兼容读取、回退或自动迁移；字段与类可以直接改/删，项目内资产、场景与测试同步手工/工具一次性更新即可。

### 0.2 上游覆盖登记（仅以下条目；其余上游契约原样生效）

| 覆盖项 | 上游出处 | 本文修订 | 保留 |
|---|---|---|---|
| RR 分辨率选择 | 02 DESIGN §2026-12-28 增补第 3 条（行 1260）：`dlssRRRenderScale`（[0,1] 默认 0.5，0=SDK optimal）、scale 映射 quality | `UR-MODEL-01`/`UR-RESOLVE-01`：删除 `dlssRRRenderScale`；分辨率选择统一为 `dlssResolutionMode`（Preset / CustomScale）+ `dlssResolutionPreset` + `dlssResolutionCustomScale`，SR/RR 共用同一字段 | RR 只随 `allowDLSSRayReconstruction && allowDLSSRRPresent` 进入候选、CLI 锁定 priority、Present 钩子与软件 DRS 固定输入 |
| RR 宿主对输入尺寸的致命校验 | 现行代码 `DlssRREditorHost.ExecuteSegment` 把输入尺寸校验失败作为启动异常并停止 SDK | `UR-HOST-01`：分辨率校验失败降级为**逐帧路由回退 Classic**，不终止已启动的 RR SDK 会话；修正后下一帧自动恢复 | 平台/SDK 支持、DLL、退役栅栏、设备世代、Frame Debugger 等会话级前置仍 fatal |
| SR 分辨率字段与自定义 scale | 03 DESIGN `SR-DRS-01`（§4.3，行 431–444）保留动态 DRS baseline、不复用 RR pin；SR 质量来自 `DynamicResolutionSettings` | `UR-MODEL-01`/`UR-PIN-01`：SR 质量/最优设置不再读 `DLSSPerfQualitySetting`/`DLSSUseOptimalSettings`，改读统一 `dlssResolution*`；Preset 走现行 SR 自动 optimal 路径（保留 `SR-DRS-01`），新增 CustomScale 对 SR 使用软件 DRS 精确百分比（登记为 03 契约的有限覆盖） | SR 只随 `enableDLSS` 开启；三注入点、相机许可、MV/输出尺寸检查 |
| RR Content Profile 绑定归属 | 02 DESIGN `C-COV-01`（§6.5，行 820）：每相机 `DlssRRCameraBinding` + `DlssRRContentProfile` 资产；2026-12-28 增补（行 1277）已把 profile 变可选、缺省合成默认 | `UR-GLOBAL-01`/`UR-PROFILE-01`：profile 直接内联进 `RenderPipelineSettings` 全局字段；删除 `DlssRRCameraBinding` 组件与 `DlssRRContentProfile` ScriptableObject；无过渡回退 | coverage fail-closed、类/guide 声明校验、动态 renderer 登记校验、`TryGetCoverageProfile(cameraId, …)` API 形状 |
| SR 是否消费 content profile | 03 DESIGN 行 99/158：SR 不读取 RR guide coverage/profile | 不变：内联 profile 仅 RR 消费 | SR 不依赖任何 RR profile 字段 |

### 0.3 契约索引

| 契约 ID | 名称 | 章节 |
|---|---|---|
| `UR-GOV-01` | 范围、非目标与上游覆盖边界 | §0 |
| `UR-MODEL-01` | 统一序列化字段与纯规则库（canonical 预设、新模式枚举、字段直接改造） | §2.1–§2.3 |
| `UR-GLOBAL-01` | 全局 DLSS 设置驻留、`DlssRRCameraBinding` 删除与推送路径 | §2.4 |
| `UR-PROFILE-01` | Content Profile 内联到管线设置与服务 API 收口 | §2.5 |
| `UR-RESOLVE-01` | 分辨率选择解析与优先级 | §3 |
| `UR-PLAN-01` | 统一校验流水线（阶段 A–E、拒绝分类、单一定义点） | §4.1–§4.3 |
| `UR-PIN-01` | 尺寸落实（RR 软件 DRS 精确 pin；SR 双路径） | §4.4 |
| `UR-HOST-01` | 会话级 preflight 与分辨率校验职责分离 | §4.5 |
| `UR-REPORT-01` | 拒绝原因呈现、去重告警与热恢复 | §4.6 |
| `UR-CHANGE-01` | 直接改造清单（字段/类/API/场景与测试同步改动） | §5 |
| `UR-PANEL-01` | 统一资产面板字段契约（下一任务实现） | §6 |
| `UR-VAL-01` | 验证矩阵与资产基线保护 | §7 |

### 0.4 非目标

- 不改任何 C ABI 导出、Native 事件偏移、RR/SR 宿主 ABI；不新增 Native 查询函数（沿用 `slDLSSGetOptimalSettings`/`slDLSSDGetOptimalSettings`）。
- 不改上采样路由准入链（资产开关、相机许可、DRS 请求、退役 `DrainingSafe` 仲裁）；不改 SR/RR 互斥与 Present 钩子。
- 不新增 4x 倍率；SDK 无 4x（锁版 2.14.16 证据见 02 文档与 `E:/DLSSRR-Evidence/B2-SponzaMontage01/FinalOn/Sdk/QueryOptimal.tsv`）。
- 不做旧字段兼容/回退/自动迁移；不保留 `DlssRRCameraBinding` 兼容回退；不自动改写受保护资产。
- 不改 `GlobalDynamicResolutionSettings`（core 包结构体）；旧 `DLSSPerfQualitySetting`/`DLSSUseOptimalSettings` 字段原地保留但不再被 DLSS 路由读取。
- 本次不写代码、不改面板、不改资产文件。

---

## 1. 现状审计（与重设计直接相关的代码事实）

### 1.1 两套并行且不对称的分辨率模型

| 维度 | DLSS-SR（现行） | DLSS-RR（现行） |
|---|---|---|
| 资产开关 | `dynamicResolutionSettings.enableDLSS`（+ `enabled`） | `allowDLSSRayReconstruction && allowDLSSRRPresent` |
| 质量档来源 | 显式 `DLSSPerfQualitySetting`（0=Performance,1=Balanced,2=Quality,3=UltraPerformance；运行时 4=DLAA 也接受，UI 只列 0..3） | **无显式字段**；`DlssRRScale.QualityForScale(scale)` 按阈值反推（≥0.99 DLAA，≥0.62 Quality，≥0.54 Balanced，≥0.42 Performance，其余 UltraPerformance） |
| 尺寸来源 | `DLSSUseOptimalSettings`（或相机覆盖）+ DRS `forceResolution/forcedPercentage/min/maxPercentage`；`PrepareStreamlineSRResolution` 自动模式用 SDK optimal + `min/maxPercentage` + `forcedPercentage=optimal 比例`；手动模式校验 DRS 实际输入是否在 SDK 区间 | `dlssRRRenderScale > 0`：`DlssRRScale.TryGetInputSize` 以 `round(x*scale*0.5)*2` 取偶数目标 → `SetRequestedInputSize`；`== 0`：SDK optimal（沿用 `RequestedQuality`） |
| SDK 查询 | `slDLSSGetOptimalSettings`（`glx_sr_get_optimal_settings_v1` → `SrOptimalSize{optimal,min,max}`） | `slDLSSDGetOptimalSettings`（`glx_rr_get_optimal_settings_range` → optimal/min/max） |
| 输入校验位置 | `DlssSRRuntimeService.GetOptimalSettings`（形状/修订/DLAA 约束）→ HDRP `PrepareStreamlineSRResolution`（`StreamlineSRInputInRange`，失败 `InputExtentOutOfRange`，按相机一次性告警） | `DLSSRRRuntimeService.TryQueryInputSizeRange` + `TryGetOptimalSettings`（缓存于输出+模式；自定义输入必须偶数且在 `[min,max]`，否则 `InvalidArg`）；`DlssRREditorHost.ExecuteSegment` 再次查询/校验并 `Require` 抛错；`IsSoftwareDrsPinnable` 再复制一份 pin 数学 |
| DRS 舍入 | `DynamicResolutionHandler.ApplyScalesOnSize = ceil(size×fraction)` 后软件路径按偶数向上取整（`DynamicResolutionHandler.cs:559-572`）；硬件 DRS 取 `ScalableBufferManager` 因子 | `TryPinRRSize` 选区间内点 `forcedPercentage`，强制 `Software` + `forceResolution`，校验 `ceil+even` 恰好等于目标 |
| 失败后果 | 逐帧路由回退 Classic，SDK/宿主不退出；相机内嵌拒绝码 + 一次性警告 | 逐帧回退 Classic 之外，Editor 宿主在**启动阶段**把同一错误升级为异常 → 停止 SDK（本次事故），需重进 Play Mode 或重启宿主；Player 宿主无启动尺寸校验，仅逐帧拒绝 |
| 资产面板 | 仅质量 Mode 下拉（运行时 Play Mode 写 `SetPlayModeStreamlineSRQuality` 覆盖表），没有自定义 scale 控件；RR 模式提前 `return`，连通用 DRS 百分比字段也被隐藏 | 0..1 的 `Render Scale` 滑条 + `dlssRRPreset`（D/E/F）下拉，没有质量预设可选 |
| 调试器 live 字段 | `dynamicRes.DLSSPerfQualitySetting` 只写 SR 质量；`dynamicRes.upscalerMode` 决定模式（`allowDLSSRayReconstruction` 优先） | `dynamicRes.dlssRRRenderScale` (0..1)、`dynamicRes.dlssRRPreset`；`ApplyRuntimeDynamicResolutionSettings` 是唯一原地写回入口 |
| Content profile | 不消费（03 边界） | 每相机 `DlssRRCameraBinding` + `DlssRRContentProfile` 资产，`OnEnable` 调 `BindProfile(cameraId, profile, this)`；无绑定走合成默认 profile |

关键位置：
- RR 候选与 pin：`HDRenderPipeline.cs:1199-1307`；SR 候选与校验：`HDRenderPipeline.cs:1337-1513`。
- RR 服务校验：`DLSSRRRuntimeService.cs:348-360`、`362-444`、`459-517`；SR 服务校验：`DlssSRRuntimeService.cs:54-79`。
- Native RR 查询：`GlxDLSSRR.cpp:4837-4880`；SR 结果映射：`GlxDLSSSR.cpp:89-104`、`1342-1360`。
- 宿主机：`DlssRREditorHost.cs:1629-1653`（启动尺寸 `Require`）、`DlssSREditorHost.cs:157-195`（无尺寸校验）。
- 资产写回入口：`HDRenderPipelineAsset.cs:107-151`；面板：`HDRenderPipelineUI.cs:538-727`；调试器：`RpTunableCatalog.cs:41-67`、`243-327`，`HdrpPipelineBackend.cs:350-418`。
- 内容 profile：`DlssRRContentProfile.cs`（资产类 + 服务部分类）、`DlssRRCameraBinding.cs`、`RRGuideCoverageBuilder.cs`、`DLSSPass.RR.cs:53-58`、`HDRenderPipeline.RRDispatch.cs:119-157,269-284`。
- 当前 Sponza 场景 Camera 1 挂 `DlssRRCameraBinding`（脚本 GUID `2fc720…`），引用 `Config/SponzaCamera1SignedProfile.asset`（GUID `4a2e…`，profileId=1/version=1/producerVersion=1/mask=177/ColorBeforeTransparency/SSS 期望开/RtSSS 关/SpecularHitDistance 开）。

### 1.2 本次事故路径（0.49 复现链）

1. 资产 `allowDLSSRayReconstruction = true`、`dlssRRRenderScale = 0.49`、`dlssRRPreset = F` → RR 路由。
2. `ApplyPipelineRRSettings`：`QualityForScale(0.49) = Performance`。
3. `TryGetInputSize(2560, 1440, 0.49)`：`round(2560*0.49*0.5)*2 = 1254`，`round(1440*0.49*0.5)*2 = 706`。
4. SDK 对 `Performance @ 2560x1440` 返回允许区间 `1280x720..2560x1440`（下限 = 输出 50%）。
5. `1254x706 < 1280x720` → `RRResult.InvalidArg`，日志 `settings 4: Custom input 1254x706 outside allowed ...`（`4` 是错误码，不是质量档 4）。
6. `DlssRREditorHost.ExecuteSegment` 的 `Require(service.TryGetOptimalSettings(...))` 抛 `RR input size rejected ...` → 宿主失败并 `SDK stopped`。
7. 根因不是单点：**scale→quality 桶阈值（0.42..0.5 落 Performance）与 SDK 允许区间（≥0.5）不一致；面板允许输入任意 0..1；校验分散三层且把可修正的配置错误升级为宿主致命错误；SR/RR 两套选择模型无法共用一份合法性判断**。

### 1.3 结构性缺口清单（设计逐条闭合）

1. 质量枚举双轨：SR 序列化值 `0=Performance..4=DLAA` 与 RR `DlssRRQualityMode{1=Quality..5=DLAA}` 顺序不同，缺少唯一 canonical 映射。→ §2.1 canonical 直接采用 SR 排序，RR 按语义映射。
2. RR 无显式质量预设；SR 无自定义 scale；两侧都无法在编辑器里预知运行时会不会被 SDK 区间拒绝。→ §2、§4。
3. 自定义 scale→输入取整与 DRS 实际舍入不统一；pin 数学在 `TryPinRRSize` 与 `IsSoftwareDrsPinnable` 两处复制。→ §2.3。
4. 校验重复：RR 服务、RR Editor 宿主、HDRP `SetupRRCandidate` 各查一遍；SR 在服务与 HDRP 各查一部分。→ §4.1。
5. 失败语义不一致：SR 逐帧回退可热恢复，RR 启动即杀会话，且面板改值不恢复。→ §4.5/§4.6。
6. 调试器只改 `DLSSPerfQualitySetting` 不切换 Upscaler，用户以为在试 3x DLSS-SR，实际仍在 RR。→ §3、§6。
7. 开 RR 自定义 profile 必须逐相机挂 binding 与独立 profile 资产；profile 与其它 DLSS 设置分散在相机组件、ScriptableObject、RenderPipelineSettings、DRS settings 四处。→ §2.2/§2.4/§2.5。
8. Edit Mode 下没有 SDK 会话，面板若要做合法性提示，必须区分“无 SDK 的结构/名义校验”与“运行期 SDK 权威校验”。→ §4、§6。

---

## 2. 统一数据模型（`UR-MODEL-01` / `UR-GLOBAL-01` / `UR-PROFILE-01`）

### 2.1 canonical 预设与映射

在 `Glx.DLSSRR.Contracts` 新增纯托管、无 Unity 依赖的契约（供 Runtime、HDRP、Editor 面板、调试器共用）：

```csharp
public enum DlssResolutionPreset : byte
{
    Performance = 0,      // 0.5 / 2.0x（数值与 SR SrQuality 序列化值一致，SR 可直接强转）
    Balanced = 1,         // ≈0.58 / ≈1.72x
    Quality = 2,          // 0.6667 / 1.5x
    UltraPerformance = 3, // 0.3333 / 3.0x
    DLAA = 4              // 1.0 / 1.0x（不放大）
}
```

映射（唯一实现处，禁止第二份）：

| canonical | SR `SrQuality`（数值相同） | RR `DlssRRQualityMode` | 名义 scale / 倍率（仅显示与静态提示） |
|---|---|---|---|
| Performance | Performance (0) | Performance (3) | 0.5 / 2.0x |
| Balanced | Balanced (1) | Balanced (2) | ≈0.58 / ≈1.72x |
| Quality | Quality (2) | Quality (1) | 0.6667 / 1.5x |
| UltraPerformance | UltraPerformance (3) | UltraPerformance (4) | 0.3333 / 3.0x |
| DLAA | DLAA (4) | DLAA (5) | 1.0 / 1.0x |

- 名义 scale 只用于面板标签与 Edit Mode 提示；**权威 optimal 与允许区间只能来自运行时 SDK 查询**（锁版 SDK 下 1080p 证据：Quality/Balanced/Performance 区间下限均为 0.5×输出，UltraPerformance 区间收缩为固定 optimal，DLAA 不放大；不能硬编码为其他输出尺寸的结论）。

### 2.2 现有序列化字段的直接改造

不新增平行“新字段”，直接改 `RenderPipelineSettings` 现有字段与 DRS 字段的消费关系：

```csharp
public enum DlssResolutionMode : byte
{
    Preset = 0,       // 使用 dlssResolutionPreset 的 SDK optimal 尺寸
    CustomScale = 1   // 使用 dlssResolutionCustomScale 换算输入，仍以 dlssResolutionPreset 查询 SDK 区间/模型
}
```

`RenderPipelineSettings` 改动（直接原地改，不做兼容）：

| 字段 | 动作 | 说明 |
|---|---|---|
| `allowDLSSRayReconstruction` | 保留 | RR 资产开关，语义不变 |
| `allowDLSSRRPresent` | 保留 | RR Present 开关，语义不变 |
| `dlssRRRenderScale` | **删除** | 被 `dlssResolution*` 取代 |
| `dlssRRPreset` | 保留 | RR 模型 preset（D/E/F），语义不变 |
| `dlssResolutionMode` | **新增** | `Preset` / `CustomScale`；SR/RR 共用 |
| `dlssResolutionPreset` | **新增** | canonical 5 档；SR/RR 共用 |
| `dlssResolutionCustomScale` | **新增** | `(0,1]`；`CustomScale` 时生效 |
| `dlssRRUseCustomContentProfile` | **新增** | false = 现行合成默认 profile；仅 RR 消费 |
| `dlssRRContentProfileId` / `dlssRRContentProfileVersion` / `dlssRRContentProfileProducerVersion` | **新增** | 原 `DlssRRContentProfile` 字段内联 |
| `dlssRRContentSupportedClassMask`（`ulong` + 属性）/ `dlssRRContentTransparencyPolicy` / `dlssRRContentSssGuideExpected` / `dlssRRContentRtSssGuideExpected` / `dlssRRContentSpecularHitDistanceExpected` | **新增** | 原 `DlssRRContentProfile` 字段内联（Unity 枚举序列化限 32 位，沿用 `ulong` 掩码字段 + 属性） |

- `RenderPipelineSettings.NewDefault()` 设置新字段默认值：`dlssResolutionMode = Preset`、`dlssResolutionPreset = Performance`（2x，与原默认 `dlssRRRenderScale = 0.5` 语义一致）、`dlssResolutionCustomScale = 0.5f`、`dlssRRUseCustomContentProfile = false`、其余 0；`dlssRRPreset = Default` 不变。
- `GlobalDynamicResolutionSettings`（core 包）不改结构：`DLSSPerfQualitySetting`、`DLSSUseOptimalSettings` **不再被 DLSS-SR 路由读取**，从 HDRP 资产面板 DLSS 区块移除；`DLSSInjectionPoint`、`enableDLSS`、`enabled` 与通用 DRS 字段（Classic/TAAU 仍使用）保持不变。
- `HDRenderPipelineAsset.effectiveDynamicResolutionSettings` 与 `SetPlayModeStreamlineSRQuality` 不再参与 DLSS 质量选择（仅保留给通用 DRS 字段的既有读取路径，或随实现清理）。
- 写入走集中入口：`HDRenderPipelineAsset.ApplyRuntimeDynamicResolutionSettings` 扩展参数以一次写入上述新字段（遵守“运行时资产只读、集中写回、下一帧生效、不重建管线”不变量）；编辑器 Inspector 走 SerializedObject 正常序列化并标脏。
- 项目内现有管线资产（`HDRP High Fidelity.asset`、`SponzaRREnabledPipeline.asset` 等）不自动迁移：实现完成后按面板重新设置即可（默认值上电即 Preset/Performance/合成 profile）。

### 2.3 纯规则库 `DlssResolutionRules`（Contracts，单一数学真源）

新增静态类，禁止其他位置再写第二份规则：

| 函数 | 职责 |
|---|---|
| `TryMapRrMode` / `ToRrMode` | canonical ↔ RR `DlssRRQualityMode` 双向映射；SR 直接数值强转（`SrQuality` 同序） |
| `IsValidScale(float)` | 有限且 `(0, 1]` |
| `EvenRoundInput(uint output, float scale)` | 确定性偶数目标：`round(output*scale*0.5)*2`（沿用现行 RR 公式；SR/RR 共用） |
| `TryNormalizeEven(uint value, uint min, uint max, out uint even)` | 从 RR 服务迁移出来的 optimal 偶数化规则 |
| `TryValidateRange(uint outW, outH, uint inW, inH, in range, preset, out rejection)` | 偶数、>0、≤输出、`min..max`、DLAA 必须等于输出；返回统一拒绝码与含全部数字的 detail |
| `TrySoftwareDrsPin(uint outW, outH, uint inW, inH, out float percentage)` | 现行 `TryPinRRSize`/`IsSoftwareDrsPinnable` 的区间内点算法，校验 `ceil+even` 恰好得到目标；两处旧实现改为委托本函数 |
| `TryStaticPreview(preset, uint outW, outH, float scale, out preview, out warning)` | Edit Mode 无 SDK 时的结构/名义提示（不是运行时权威） |

`DlssResolutionRejection { Code, Detail }`，拒绝码集合（SR/RR 共用）：

| Code | 含义 | detail 必含 |
|---|---|---|
| `None` | 合法 | 期望/实际输入、optimal、min..max |
| `UnsupportedPreset` | 预设无法映射或不在后端支持掩码 | preset、kind、可支持集合 |
| `InvalidScale` | scale 非有限 / ≤0 / >1 | scale |
| `InputOutOfRange` | 输入越出 SDK `[min,max]`、DLAA≠输出、奇数无法偶数化 | output、scale（Custom 时）、候选输入、optimal、min..max |
| `NotPinnable` | 目标尺寸无法被软件 DRS 精确固定 | output、目标输入 |
| `OptimalRejected` | SDK optimal 查询失败或返回形状非法/后端不可用 | SDK code/reason |
| `SizeNotRepresentable` | 输出≤0/超过 16384 等 | output |

### 2.4 全局设置驻留与 `DlssRRCameraBinding` 删除（`UR-GLOBAL-01`）

1. **唯一全局设置源**：`RenderPipelineSettings` 的上述字段对活动管线资产全局生效，所有 Game 相机共用（RR 仍按既有准入要求只允许 main Game 相机；这里指设置不再按相机挂在组件上）。设置同时覆盖分辨率选择、RR 模型 preset（`dlssRRPreset`）与 RR 内容 profile。
2. **推送链路**：`HDRenderPipeline` 在既有 `ApplyPipelineRRSettings` 调用点（`HDRenderPipeline.cs:1242-1243`、`2371-2372`）把 RR 模型 preset、内容 profile 快照（由内联字段构造）推送给 `DLSSRRRuntimeService`（新增 `SetPipelineContentProfile`；值相等时 no-op，避免逐帧失效相机状态）。Editor/Player 共用 HDRP 推送路径；`DlssRRPlayerHost` 不再单独反射 profile。
3. **直接删除按相机组件**：删除 `DlssRRCameraBinding.cs` 与 `.meta`；`DLSSRRRuntimeService` 删除 `BindProfile/UnbindProfile(cameraId, asset, source)` 与组件存活/引用校验；`profiles` 的 per-camera `Asset/Profile/Source/Certified` 概念移除，只保留“全局 profile 快照 + 每相机动态槽登记”。
4. **场景/预制体清理**：删除类后同步清理项目内引用它的序列化组件（当前 `Assets/Art/ClassicSponza/Scenes/Sponza_2.unity` Camera 1 上的组件条目），不保留脚本占位或兼容回退；`SponzaCamera1SignedProfile` 的内容按需写入活动管线资产的内联 profile 字段（见 §5）。
5. **SR 侧**：SR 只共享 `dlssResolution*` 字段，不引入 content profile 读取；面板 SR 模式不显示 profile 区块。

### 2.5 Content Profile 收束与服务 API（`UR-PROFILE-01`）

- 原 `DlssRRContentProfile` ScriptableObject 资产类**删除**（`CreateAssetMenu` 与 `SponzaCamera1SignedProfile.asset` 等不再保留为有效资产类型）；`Contracts` 中的 `DlssRRContentProfileSnapshot` 结构保留（coverage/preflight 唯一 schema）。
- 服务侧保持单一全局 profile：
  - `SetPipelineContentProfile(DlssRRContentProfileSnapshot profile, bool custom)`：HDRP 每帧推送；`custom == false` 或未设置时使用现行合成默认 profile（`DefaultProfileId = ulong.MaxValue`，类集合按 litMode/sss/rtSss 推导，`StackLitGuideCertified` 等行为与原无绑定分支一致）。
  - `TryGetCoverageProfile(int cameraId, out snapshot, out failureCode, out reason)` 形状保留（`IDlssRRRuntimeService` 不变）：校验全局自定义 profile 身份/字段/guide 期望一致性（沿用现行 `ValidateBinding` 中的 profile 校验错误文案）与该相机已登记动态槽；失败 fail-closed 原因不变。
  - 动态内容 API（`RegisterDynamic/DeclareDynamic/RemoveDynamic/CertifyContent/InvalidateContent`）保留服务级签名；原先依赖相机组件字段的入口删除，测试/工具直接调用服务 API。
- 行为：Play Mode 中修改内联 profile 字段经集中写回入口下一帧生效；非法 profile → `TryGetCoverageProfile` 失败 → RR 逐帧回退 Classic，不终止宿主。

---

## 3. 分辨率选择解析（`UR-RESOLVE-01`）

每帧、每相机解析一次，纯托管，不查 SDK：

```
ResolveSelection(pipelineSettings, kind ∈ {SR, RR})
  preset = pipelineSettings.dlssResolutionPreset
  // CLI 锁定（RR 测试钩子 -glxRRQuality/-glxRRPreset）仍可覆盖 preset，沿用服务现有锁逻辑
  return {
      Source = pipelineSettings.dlssResolutionMode == Preset ? Preset : CustomScale,
      Preset = preset,
      Scale  = pipelineSettings.dlssResolutionCustomScale
  }
```

优先级与例外：
1. **CLI 锁定**：RR 的 `lockQuality`/`lockPreset` 继续覆盖 preset（测试/诊断入口）；`lockMode` 仍决定是否请求 RR。
2. **PlayerPrefs 本机覆盖**：`Follow Pipeline Asset=false` 仍全局关闭 RR。
3. **相机级 SR 覆盖**：`HDAdditionalCameraData.deepLearningSuperSamplingUseCustomQualitySettings/Quality/UseCustomAttributes/UseOptimalSettings` 不再参与 SR 路由判定（设置唯一来源为管线资产；`D-UR-04`）。相机侧 DLSS 自定义区块在实现阶段移除或标注不再生效。
4. **Upscaler 模式**：仍由资产开关决定（SR=`enableDLSS`，RR=`allowDLSSRayReconstruction && allowDLSSRRPresent`）；`GetUpscalerMode` 仍 RR 优先；面板与调试器明确显示当前生效上采样器。

---

## 4. 统一校验流水线（`UR-PLAN-01` / `UR-PIN-01` / `UR-HOST-01` / `UR-REPORT-01`）

### 4.1 分层与单一定义点

| 层 | 位置 | 内容 | 是否需要 SDK |
|---|---|---|---|
| L0 纯规则 | `Glx.DLSSRR.Contracts.DlssResolutionRules` | 映射、scale 合法性、偶数目标、区间校验、pin 百分比、静态预览 | 否 |
| L1 尺寸查询 | `DlssSRRuntimeService.GetOptimalSettings`（SR） / `DLSSRRRuntimeService.TryGetInputSizeRange`（RR） | 返回统一形状 `DlssRange{optimal,min,max}`，仅做后端形状/支持掩码校验 | 是（活动会话） |
| L2 计划器 | HDRP 新静态 `DLSSResolutionPlanner`（SR/RR 共用） | 阶段 A–D：解析选择 → 查区间 → 候选输入 → 校验 → 计算落实参数 | 是（调用 L1） |
| L3 落实 | RR：`SetupRRCandidate`；SR：`PrepareStreamlineSRResolution` | 按计划设置 DRS/服务请求，不做第二套合法性判断 | 否 |

RR 服务内部 `TryGetOptimalSettings` 的自定义输入校验改为调用 L0 同一函数（保留现有 API、缓存与失败码语义），L2 计划器与宿主不再各写一份比较表达式。

### 4.2 阶段 A–E

**阶段 A 解析**：`ResolveSelection`（§3）。

**阶段 B 查询**：按 `(kind, output, preset)` 调 L1 得到 `DlssRange`。
- SR：沿用 `TryCreateStreamlineSRSettings`（canonical 直接强转 `SrQuality`）+ `QueryStreamlineSRService`；权限/相机/注入点/退役等既有拒绝码仍由既有链在 L1 前产生。
- RR：沿用 `TryGetInputSizeRange`（内部 `Support.Requirements` 的 mode/preset 掩码、Min/Max 限制继续生效）。
- 查询失败 → `OptimalRejected`（区分后端不可用与 SDK 形状失败），仅拒绝本相机路由（`UR-HOST-01`）。

**阶段 C 候选与校验**：
- `Source == Preset`：`candidate = TryNormalizeEven(range.optimal, range.min, range.max)`；失败 `InputOutOfRange`（或 `OptimalRejected`）。
- `Source == CustomScale`：`candidate = EvenRoundInput(output, scale)`（`InvalidScale` 先行检查）；再 `TryValidateRange` 要求 `min ≤ candidate ≤ max`、偶数、≤输出、DLAA 必须等于输出，失败 `InputOutOfRange`，detail 含 `output / scale / candidate / optimal / min..max`（与本次事故日志同字段，便于面板、日志、调试器共用同一串文案）。
- 两个方向都不自动 clamp、不自动改选预设：错误如实拒绝并提示合法区间（`D-UR-01`）。

**阶段 D 落实**：见 §4.4。**阶段 E 输出报告**：见 §4.6。

### 4.3 统一行为表

| 选择 | 目标输入 | 校验依据 | 期望失败码 |
|---|---|---|---|
| Preset | SDK optimal（偶数化后） | `[min,max]` 且 DLAA=输出 | `OptimalRejected` / `NotPinnable` |
| CustomScale | `EvenRoundInput(output, scale)` | `[min,max]` 且偶数且 DLAA=输出 | `InvalidScale` / `InputOutOfRange` / `NotPinnable` |

典型结论（锁版 SDK 运行时查询为准）：Performance/Custom 0.49 @2560×1440 → `InputOutOfRange(1254x706, allowed 1280x720..2560x1440)`；Performance/Custom 0.5 → 合法；UltraPerformance/Preset → 使用 SDK optimal（约 1/3，3x）；UltraPerformance/Custom 任意非 optimal 尺度 → 大概率 `InputOutOfRange`（SDK 该档区间收缩）。

### 4.4 尺寸落实（`UR-PIN-01`）

- **RR（软件 DRS 精确 pin）**：Preset 时服务请求输入尺寸置 `(0,0)`（由服务取 optimal）；CustomScale 时 `SetRequestedInputSize(candidate)`。计划器用 `TrySoftwareDrsPin` 得到 `forcedPercentage`，`drsSettings = { enabled=true, dynResType=Software, forceResolution=true, forcedPercentage }`，实际输入必须等于候选。`NotPinnable` → 路由拒绝。
- **SR**：
  - `Preset`：走现行 `PrepareStreamlineSRResolution` 自动路径（`SR-DRS-01` baseline：`min/maxPercentage` 取 SDK 区间、`forcedPercentage=optimal 比例`、`forceResolution=true`，校验 `handler.ApplyScalesOnSize(output)` 落在区间内）。不复用 RR pin。
  - `CustomScale`（对 `SR-DRS-01` 的显式有限覆盖，`D-UR-02`）：计划器先算候选，再用 `TrySoftwareDrsPin` 求百分比；`resolved.dynResType = Software`、`forceResolution = true`、`forcedPercentage = 百分比`，`handler.Update(resolved)` 后以 `ApplyScalesOnSize` 实际输入再校验一次（`StreamlineSRInputInRange`），失败 `InputExtentOutOfRange` + detail。若 DRS 行为在未来改变导致实际值≠候选，以实际值为准并拒绝/告警。
- 两处旧 pin 数学（`TryPinRRSize` 与 `IsSoftwareDrsPinnable`）合并到 `DlssResolutionRules.TrySoftwareDrsPin`，旧符号改为薄包装或删除（实现阶段一并清理调用点与测试）。

### 4.5 宿主职责分离（`UR-HOST-01`）

- **会话级 preflight（保留 fatal 语义）**：平台/D3D12 检查、插件文件、`QuerySupport`、SDK start、退役栅栏/隔离、设备世代、Frame Debugger、版本/预设掩码支持；失败 → 不启动/停止会话。
- **分辨率计划校验（改为逐帧路由拒绝）**：输入尺寸、预设/scale 合法性、SDK 区间、可 pin 性。失败只影响当前相机本帧路由（回退 Classic / 不进入 RR 候选），**不抛异常、不停止 SDK、不清退役状态**。
- 改动点：`DlssRREditorHost.ExecuteSegment` 删除/降级 `TryGetInputSizeRange`/`TryGetOptimalSettings`/`IsSoftwareDrsPinnable` 的 `Require`（诊断日志在计划通过后打印）；Player 宿主与 SR 宿主本就无启动尺寸校验，保持一致。
- 结果：Play Mode 中修正面板值后下一帧即可恢复，无需重进 Play Mode；连续错误只产生一次告警（`UR-REPORT-01`）。

### 4.6 拒绝呈现与热恢复（`UR-REPORT-01`）

- 统一 detail 字符串（`DlssResolutionRejection.Detail`）作为唯一用户可读原因，格式固定包含 `output=WxH`、`scale=`（Custom 时）、`input=`、`optimal=`、`allowed=minWxminH..maxWxmaxH`。
- **SR**：`StreamlineSRRejection` 枚举保留；新增内部 detail 字段 `hdCam.streamlineSRRejectionDetail`（不序列化、不参与拷贝），映射：`OptimalRejected→OptimalSettingsRejected`，`InputOutOfRange/InvalidScale/NotPinnable/UnsupportedPreset→InputExtentOutOfRange`；`ReportStreamlineSRRejection` 去重键由“仅枚举”扩展为“枚举+detail 摘要”，同因不重复刷屏，原因变化重新告警一次。
- **RR**：`service.ReportCameraState(cameraId, Off, Unsupported, NotSubmitted, code, detail)`，`GetCameraSnapshot` 直接带出 detail；服务内部 `TryGetOptimalSettings` 失败日志只在组合变化时打印一次；`DlssRREditorHost` 不再 `LogError` “Editor RR host failed” 该类分辨率错误（会话错误才保留）。
- **调试器/面板**：`dynamicRes.runtimeStatus` 与面板状态行直接读相机快照/detail（不推断）；下一帧计划通过时 detail 清空、路由恢复、状态回到 Active。

---

## 5. 直接改造清单（`UR-CHANGE-01`，无迁移/无回退）

| 类别 | 项 | 动作 |
|---|---|---|
| 序列化字段 | `RenderPipelineSettings.dlssRRRenderScale` | 删除；`NewDefault()` 移除对应默认值 |
| 序列化字段 | `RenderPipelineSettings.dlssResolutionMode/Preset/CustomScale` | 新增，默认 Preset/Performance/0.5 |
| 序列化字段 | `RenderPipelineSettings.dlssRRContent*`（`useCustom` + id/version/producer/mask/policy/3×guide） | 新增，默认 `useCustom=false`（合成 profile） |
| 序列化字段 | `dlssRRPreset` / `allowDLSSRayReconstruction` / `allowDLSSRRPresent` | 保留不动 |
| 序列化字段 | `GlobalDynamicResolutionSettings.DLSSPerfQualitySetting/DLSSUseOptimalSettings` | 不再被 DLSS 路由读取；core 结构体不改；HDRP UI DLSS 区块移除对应控件 |
| 类删除 | `DlssRRCameraBinding.cs(+.meta)` | 删除 |
| 类删除 | `DlssRRContentProfile.cs(+.meta)`（ScriptableObject 资产类） | 删除；保留 Contracts `DlssRRContentProfileSnapshot` |
| 资产/场景清理 | `Config/SponzaCamera1SignedProfile.asset(+.meta)`；`Sponza_2.unity` Camera 1 上的 binding 组件条目 | 实现阶段与 Owner 确认后移除场景组件条目；profile 内容写入活动管线资产的内联字段（`useCustom=true`），原资产文件删除或留作历史文件（不再被任何代码加载） |
| 管线资产 | 项目现有 HDRP 资产的新字段值 | 不自动迁移；实现完成后用面板重配，默认即 Preset/Performance/合成 profile |
| 服务 API | `DLSSRRRuntimeService.BindProfile/UnbindProfile`（含组件来源重载） | 删除；新增 `SetPipelineContentProfile(snapshot, custom)`；`profiles` 改为全局 profile + 每相机动态槽 |
| 服务 API | `RegisterDynamic/DeclareDynamic/RemoveDynamic/CertifyContent/InvalidateContent`、`TryGetCoverageProfile(cameraId, …)` | 签名保留，内部改读全局 profile |
| HDRP 集成 | `ApplyPipelineRRSettings` / `SetupRRCandidate` / `PrepareStreamlineSRResolution` | 按 §3/§4 接入；推送 global profile；删除 `QualityForScale`/`TryGetInputSize` 旧调用（`DlssRRScale` 文件删除或只剩薄兼容，优先删除并改所有调用点） |
| HDRP 资产 | `ApplyRuntimeDynamicResolutionSettings` | 扩展参数一次写 `dlssResolution*` 与 `dlssRRContent*`；保留不重建管线语义 |
| 宿主机 | `DlssRREditorHost` / `DlssRRPlayerHost` / `DlssSREditorHost` | 按 `UR-HOST-01` 去掉分辨率 fatal 校验；读取统一字段；`DlssRRPlayerHost` 去掉 RR 分辨率/渲染倍率反射（HDRP 推送为准） |
| 调试器 | `RpTunableCatalog` / `HdrpPipelineBackend` | 移除 `DLSSPerfQualitySetting`、`dlssRRRenderScale` 行；新增 `dlssResolutionMode/Preset/CustomScale` 与 RR profile 行；`Restore` 快照含新字段；`EnsureCameraDrPermissions` 规则不变 |
| 测试 | 引用 `DlssRRCameraBinding`/`DlssRRContentProfile`/`BindProfile`/旧字段的测试 | 直接改写为全局 profile + 新字段/新服务 API 或 `DlssRRContentProfileSnapshot`；不保留兼容包装，不靠删测试通过（如 `SignedProfileCoverageTests`、`ProductionGuideCaptureTests`、`RuntimeW1Tests`、`ContractsTests`、`DynamicResolutionLiveTests`、`RuntimeUserSwitchTests` 等，交付前列出改动清单） |

---

## 6. 统一资产面板字段契约（`UR-PANEL-01`，下一任务实现）

仅定义字段与语义，实现排在 §5 改造完成之后：

1. 位置：`HDRenderPipelineUI.Drawer_SectionDynamicResolutionSettings` 内，`UpscalerMode ∈ {DLSS Super Resolution, DLSS Ray Reconstruction}` 时绘制统一 “DLSS Settings” 区块（替代现在 SR 只画 Mode、RR 画 Render Scale 的两段分叉）。DLSS 模式下隐藏仅对 Classic/TAAU 有意义的 DRS 百分比/强制百分比字段与其旧 DLSS 质量控件。
2. 字段（全部写入 `RenderPipelineSettings` 的统一字段）：
   - `Resolution`：`Preset` / `Custom Scale` 二选一（`dlssResolutionMode`）。
   - `Quality Preset`：canonical 5 档 `Performance / Balanced / Quality / Ultra Performance / DLAA`，标签附名义倍率（2x / ≈1.7x / 1.5x / 3x / 1x）；`dlssResolutionPreset`。Custom Scale 下仍显示并生效（决定 SDK 模型与允许区间）。
   - `Render Scale`（仅 Custom Scale 显示）：滑块 + 数值框，域 `(0,1]`，建议步进 0.01；`dlssResolutionCustomScale`。
   - `RR Model Preset`（仅 RR 显示，沿用现有 D/E/F 下拉）：`dlssRRPreset`。
   - `RR Content Profile`（仅 RR 显示，折叠区）：`Default (synthetic)` / `Custom` 开关（`dlssRRUseCustomContentProfile`）；Custom 时显示原 `DlssRRContentProfile` Inspector 全部字段（id/version/producerVersion、Supported Classes、Transparency Policy、三条 guide 期望）。SR 不显示该区块。
   - `Reference Output`：面板内仅供预览的输出尺寸（编辑态无相机），显示 `output → candidate input (x.xx×)`、`SDK allowed min..max`（Play Mode 且会话存在时显示真值，Edit Mode 标注“estimated”）。
   - 状态行：合法/非法 + `DlssResolutionRejection.Detail`；Edit Mode 只给结构错误与名义区间提示；Play Mode 接入活动服务权威结果；RR profile 非法时显示 coverage 拒绝原因。
3. 写入语义：任何设置修改原子写入整个统一字段组并标脏；不改 Upscaler 开关与通用 DRS 字段。Play Mode 下经 `ApplyRuntimeDynamicResolutionSettings` 生效、不重建管线；Edit Mode 走 SerializedObject。
4. 调试器对齐：`RpTunableCatalog` 字段与新面板一致（`dlssResolution*`、RR profile 字段）；`dynamicRes.runtimeStatus` 直接显示统一 detail。

---

## 7. 验证矩阵与资产基线保护（`UR-VAL-01`）

| 层 | 用例 | 判据 |
|---|---|---|
| L0 EditMode 纯规则 | canonical↔SR/RR 映射全表、`EvenRoundInput`、`TryNormalizeEven`、区间/DLAA/奇偶/scale 域、`TrySoftwareDrsPin` 与旧算法等价 | 全部通过；新增用例失败即停 |
| L1/L2 EditMode（Fake backend） | RR `TryGetOptimalSettings` 各拒绝码；计划器 A–E 拒绝码与 detail 字段；profile 全局设置/合成默认/非法 profile fail-closed 原因 | 通过 |
| HDRP 路由 EditMode | `SetupRRCandidate` / `PrepareStreamlineSRResolution` Preset/CustomScale；SR CustomScale 软件 DRS 百分比；拒绝→回退 Classic；profile 从管线设置读取与变更生效 | 通过 |
| 调试器 EditMode | `DynamicResolutionLiveTests` 既有回退/快照；新字段 live 写回与 Restore（面板任务完成后） | 通过 |
| 真实 PlayMode（D3D12 Game View） | ① 2560×1440 RR：Preset Performance 正常进入；② Custom 0.49 被拒且**RR SDK 会话存活**、日志/相机状态含 `1254x706 / 1280x720..2560x1440`；③ 同会话改 0.5 下一帧恢复；④ SR Preset Ultra Performance(3x) 实际输入为 SDK optimal 且启动 SR 帧；⑤ SR Custom 0.49 被拒并给 detail；⑥ 切 SR↔RR 与模式切换时序符合既有退役栅栏；⑦ 无 `DlssRRCameraBinding` 组件的场景相机靠管线资产内联 profile 进入 RR 且无 missing-script 警告；⑧ Play Mode 中修改 profile/settings 下一帧生效 | 实跑留证（截图+日志） |
| Player | 上述 ②④ 的 Player 对等检查（可选最小集） | 实跑留证 |

资产基线保护：工作区现有 4 个已修改资产不得作为本轮基线、不得被本任务的自动化改写；实现阶段如需改场景/资产（清理 binding 组件、重配字段）先与 Owner 确认并在提交前核对 diff。

---

## 8. 设计决策

| ID | 问题 | 结论 | 备选与影响 |
|---|---|---|---|
| `D-UR-01` | CustomScale 是否仍显式附带 Quality Preset（决定 SDK 模型与允许区间）？ | **是**（预设始终显式；Custom 只改尺寸来源；非法由区间校验拒绝并提示） | 备选：Custom 自动按名义阈值选档——会重现“桶阈值与 SDK 区间脱节”类问题，不推荐 |
| `D-UR-02` | SR `CustomScale` 是否强制软件 DRS 精确 pin？ | **是**（仅 CustomScale；Preset 保持 `SR-DRS-01` 原路径，按 §0.2 登记覆盖） | 备选：沿用硬件/百分比舍入——实际输入与面板预览可能差 1–2px |
| `D-UR-03` | 分辨率校验失败是否不再终止 RR 编辑宿主会话？ | **是**（改为逐帧回退 Classic + 热恢复；本次事故核心改进） | 备选：保留 fatal——修资产值后必须重启宿主/重进 Play Mode |
| `D-UR-04` | 相机级 SR 覆盖（`HDAdditionalCameraData` 的 DLSS 自定义质量/最优设置）？ | **忽略**：设置唯一来源为管线资产全局字段，相机覆盖字段不再参与判定（面板/相机 UI 相应移除或标注废弃） | 备选：保留相机质量覆盖——与“全局设置”语义冲突 |
| `D-UR-05` | 统一面板是否暴露 DLAA 预设？ | **是**（canonical 5 档；SR `SrQuality.DLAA=4` 与 RR DLAA=5 运行时均已支持） | 备选：维持 UI 只列 4 档 |
| `D-UR-06` | Content Profile 收束形态？ | **内联到 `RenderPipelineSettings` 统一字段 + `useCustom` 开关**，删除 `DlssRRCameraBinding` 与 `DlssRRContentProfile` 资产类 | 备选：设置内引用单个 profile 资产——仍需独立资产文件，不推荐 |

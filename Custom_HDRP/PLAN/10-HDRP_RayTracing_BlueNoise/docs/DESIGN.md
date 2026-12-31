# 10 · HDRP 光线追踪蓝噪声采样统一（消费者无感知采样器）— 设计契约

- 文档状态：本文件为 `10-HDRP_RayTracing_BlueNoise` 任务的**唯一生效设计契约与单一终稿状态**；实施代码尚未开始，正式验收结论以本目录 `validation/` 下后续证据为准。
- 代码基线：仓库 `E:\GitHub\Glx.Custom_HDRP`，分支 `main`，HEAD `2ac56953858a33b9a415146acd39b3b58294e0ba`（`2ac5695`，`fix(dlss-rr): use single-exit RR sample wrappers to avoid FXC warnings`，本地提交、未推送）。
- 工程与工具链：Unity 工程 `Custom_HDRP`（Unity `2022.3.62f1`）；内嵌 HDRP `14.0.12`（路径 `Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/`，下文简称 `<HDRP>`）；Windows x64；RR 正式 evaluate 走 D3D12 DXR + Streamline。
- 只读参考输入：`docs/chat/路径追踪的特殊蓝噪声.md`（Owner 预置的外部问答记录，工作区 SHA256 `4cd0ba0e62a9bdf28151d607febbe62c7fdb9c526e8df83dfa82c58cfc181a05`；只读不改、随本设计一同入库）。该文件只提供采样理论与候选方案背景，**不参与契约定义**；本文件已对其观点做取舍并在 §2、§3 集中定义结论。
- 上游只读声明：`PLAN/02-DLSS_RR-Integration/**`（下称 **02 PLAN**）与 `PLAN/03-DLSS_SR-Integration/**`（下称 **03 PLAN**）的所有设计文档、B7 历史证据与历史判定原样冻结，**本任务永不修改**；`Assets/` 下经典管线资产、场景与 `ProjectSettings` 不属于本任务代码/契约改动范围，提交时一律按白名单精确 `git add`。

---

## 0. 治理、优先级与契约索引

### `BN-GOV-01`（契约唯一性与上游只读）

1. 凡以 `BN-` 开头的契约，只允许在本文定义一次。后续任务清单、交接摘要、验证 Summary、子代理任务书只能按 ID 引用 `BN-*`，不得复述其中的数值、lane 分配表或公式后当作第二定义；发生不一致时以本文为准。
2. `PLAN/02/**`、`PLAN/03/**`、`docs/chat/**` 只读不改。历史证据（如 02 的 `validation/B2/WP-B/B7-Sampling.md`）中的 PASS/FAIL 与观测值属于产生当时的历史事实，本任务不回改；本任务的新证据写入 `Custom_HDRP/PLAN/10-HDRP_RayTracing_BlueNoise/validation/`。
3. 本任务的 Shader 源码字符串断言更新、C# 采样索引下发逻辑、测试断言与新增测试属于**代码与测试改动**，与本文分开提交（先落本文 docs 提交，再按本文实施代码）。

### `BN-PRIO-01`（与上游契约的关系）

1. **继续遵守的外部契约（只引用、不重定义）**：
   - 02 DESIGN 的 `C-MODE-01`（Classic 列采样与滤波行为保持原样、RR active 旁路规则）、`C-JIT-01`（像素抖动唯一生成者与 32 相位 Halton jitter）、`C-ENV-01` / `C-DEP-01`（D3D12/Streamline 运行环境约束）、`C-FAIL-01`（RR 失败回退语义）。
   - 02 DESIGN §5.4《采样/噪声审查（必须做）》的**原则条款**：RR 输入噪声审查、不得引入全屏共享采样模板/checkerboard、不给 RR 输入叠加全屏 dither、不把 HDRP 采样 jitter 与 RR 像素 jitter 重复计数。
   - 04 任务的采样/降噪门控事实：RR active 时 RTGI/RTR/AO 强制全分辨率并跳过对应 HDRP 降噪器；本任务只改方向采样的随机数来源与索引来源，不改变 `IsDLSSRREnabled()` 门控、分辨率路由或降噪开关真值表。
2. **被本文取代的上游实现选型**：
   - 02 DESIGN §5.4 落地时采用的具体实现选型——“RR 分支使用独立 `RRDirectionSample`（PCG3D）序列，并用 `_RR*SampleFrame >= 0` 哨兵在 Shader 内分流”，由本文 `BN-SAMPLER-01` + `BN-IDX-01` 取代。
   - 02 PLAN B7 中“Classic 与 RR 在 Shader 内分别调用不同采样函数”的实现组织方式，由“统一调用纯 BND 采样器 + C# 下发不同索引参数”取代。取代的是**代码组织方式与 PCG3D 选型**，不否定 B7 对“8 帧重复 / 跨效果撞样本不可接受”的实测结论（该结论已被本文继承为动机与验收判据来源）。

### 本文件契约索引

| 契约 ID | 名称 | 定义章节 | 核心约束 |
|---|---|---|---|
| `BN-GOV-01` | 契约唯一性与上游只读 | §0 | `BN-*` 单定义点；02/03 PLAN 与 chat 文件只读；docs 与代码分 commit |
| `BN-PRIO-01` | 上游契约关系与覆盖范围 | §0 | 遵守 `C-MODE-01`/`C-JIT-01`/§5.4 原则；取代 PCG3D 分流实现选型 |
| `BN-SCOPE-01` | 改造范围、文件白名单与非目标 | §3.1 | 仅 8 个 Shader/HLSL 文件 + 指定 C# 绑定文件与测试；不改面光阴影路径、不改全局 BND |
| `BN-SAMPLER-01` | 消费者无感知的纯蓝噪声采样器 | §3.2 | `SampleRayDirectionBND` 纯函数、零模式分支、删除 PCG 与 payload 打包族 |
| `BN-IDX-01` | 索引/维度参数下移 C# 与绑定时机 | §3.3 | `_RayDirectionSampleIndexBase` / `_RayDirectionSampleDimBase`；绑定时机与 `_RaytracingSampleIndex` 同循环同位置 |
| `BN-CLASSIC-01` | Classic 采样逐字节不变不变量 | §3.4 | 各通道 Classic `IndexBase`/`DimBase` 取值使 shader 实参与原 Classic 分支恒等 |
| `BN-LANE-01` | RR 维度 lane 与样本索引分配表 | §3.5 | 固定维度分配、Owen 列与 `&7` 空间模板残差分离规则、光源偏移走索引不走维度 |
| `BN-EXT-01` | 后续采样核可替换边界（STBN 等） | §3.6 | 未来替换 `SampleRayDirectionBND` 内部实现不得改签名、不得引入有偏映射 |
| `BN-BAR-01` | 验证屏障 `BN-B0`..`BN-B4` 与证据规范 | §5 | B0 静态/编译 → B1 定向回归 → B2 Classic 字节等价 → B3 采样频谱/相关性 → B4 真实 RR 实跑 |

---

## 1. 现状

### 1.1 HDRP 原生蓝噪声与帧号机制

- `GetBNDSequenceSample(pixelCoord, sampleIndex, sampleDimension)` 位于 `<HDRP>/Runtime/RenderPipeline/Raytracing/Shaders/RaytracingSampling.hlsl:74-95`，实现 Heitz et al. 2016 的屏幕空间蓝噪声低差异采样：
  - 参数截断：`pixelCoord & 127`、`sampleIndex & 255`、`sampleDimension & 255`。
  - 索引重排：`rankedSampleIndex = sampleIndex ^ rankingTile`，XOR 在 `{0..255}` 上是双射置换（测度保持）。
  - 序列取值：`_OwenScrambledTexture[uint2(sampleDimension, rankedSampleIndex.x)]`（预烘焙 Owen-scrambled 序列的 8-bit 值）与 8-bit scrambling 值做 XOR（同为 `{0..255}` 上的双射置换），再加回 `scramblingValue` 并除以 `256.0` 映射到 `[0,1)`。
  - **空间模板索引只取低 3 位**：第 82、89 行的 rankingIndex 与 scramblingIndex 均使用 `sampleDimension & 7`；而第 86 行的 `_OwenScrambledTexture` 列号使用 `sampleDimension`（`0..255`）。即：维度相差 8 时**空间平铺掩码相同、Owen 序列列不同**。
- 采样同时依赖三张纹理（`_RankingTileXSPP`、`_OwenScrambledTexture`、`_ScramblingTileXSPP`）：每取一个 `float2` 需 6 次纹理读取（比纯 ALU 的 PCG3D 多纹理带宽）。
- 全局 `_RaytracingFrameIndex` 由 `HDRaytracingManager.RayTracingFrameIndex(hdCamera)`（`HDRaytracingManager.cs:711-729`）固定返回 `GetCameraFrameCount() % 8`，在 `HDRenderPipeline.cs:1096` 写入全局 `ShaderVariablesGlobal`（`ShaderVariablesGlobal.cs:255` 注释明确值域 `[0, 7]`）。
- **`_RaytracingFrameIndex` 不可全局改值**：除采样外，它还被 `ComputeSourceCoordinates` 半分辨率源坐标轮换消费，引用方包括 `RaytracingGBuffer.raytrace`、`RaytracingGBufferGI.raytrace`、`RaytracingDeferred.compute`、`RayBinning.compute`、`ReflectionDenoiser.compute`、`RaytracingReflectionFilter.compute` 等。若把它改为全帧计数会直接破坏半分辨率坐标配对与滤波几何坐标一致性。

### 1.2 当前 HEAD（`2ac5695`）的 RR/Classic 双路采样结构

B2 阶段 `e345af9`（2026-12-23，`fix(dlss-rr): separate noisy GI and reflection samples and measure bypass dispatches`）首次引入 PCG3D 哈希函数 `RRDirectionSample` 与 `ReflectionSample`；随后 `f81fd3b`（同日 12:49）扩到阴影与 AO/SSS stream，`ac10a4f`（12-25）加入 Quality RTGI `IndirectRayDirectionSample` 与 bit-31 payload 打包。`2ac5695`（本轮前置小修）仅把 3 个采样包装函数改为单出口 `if/else` 消除 D3D11 FXC “potentially uninitialized variable (ReflectionSample)” 误报，未改采样行为。

当前 7 个采样通道的结构如下（C# 侧 `rrSampleFrame` 均为 `rrActive ? (int)(F & 0x7fffffff) : -1`，其中 `F = hdCamera.GetCameraFrameCount()`）：

| 通道 | Shader 位置 | C# 绑定位置 | Classic 当前 `sampleIndex` / `dim` | RR 当前采样（`RRDirectionSample` 参数） |
|---|---|---|---|---|
| Performance RTR（含半分辨率 Classic 路径共用方向生成） | `RaytracingReflections.compute` `ReflectionSample`（50 行）→ `GenerateGGXSampleDirection`（64–89 行） | `HDRenderPipeline.RaytracingReflection.cs` `DirGenRTR`（`s_RRReflectionSampleFrame`） | `sampleIndex = initialFrameIndex`（首次 `= _RaytracingFrameIndex`，重试先 `initialFrameIndex += 8` 再 `+ i`）；`dim = 0, 1` | `RRDirectionSample(pixel, _RRReflectionSampleFrame, 0xd2545252u, attempt)`；pixel 为半分辨率 `halfResCoord` 或全分辨率 `currentCoord` |
| Performance RTGI 方向生成 | `RaytracingIndirectDiffuse.compute:112-119`（已是 `if/else`） | `HDRenderPipeline.RaytracingIndirectDiffuse.cs` `DirGenRTGI` | `sampleIndex = _RaytracingFrameIndex`；`dim = 0, 1` | `RRDirectionSample(currentCoord, _RRIndirectSampleFrame, 0x47495252u, 0u)` |
| 方向光/点光/聚光阴影方向生成 | `RaytracingShadow.compute` `GetShadowDirectionSample`（69–80 行），调用点 515、596 行 | `HDRenderPipeline.ScreenSpaceShadowsDirectional.cs`（149、218 行）与 `Punctual.cs`（179、253 行） | `index = _RaytracingFrameIndex * _RaytracingNumSamples + _RaytracingSampleIndex`；`dim = 0, 1`（`stream` 参数仅 RR 分支使用） | `RRDirectionSample(pixel, _RRShadowSampleFrame, 0u, _RaytracingSampleIndex, stream)`，`stream` 按方向光 1、点光 2+2*lightIndex、聚光 3+2*lightIndex |
| 面光阴影两个 kernel | `RaytracingShadow.compute` `RaytracingAreaShadowPrepass`（117、121–122 行）与 `RaytracingAreaShadowNewSample`（332、336–337 行） | 面光屏幕空间阴影路径（未接 `_RRShadowSampleFrame`） | `globalSampleIndex = _RaytracingFrameIndex * _RaytracingNumSamples`（或 `+ _RaytracingSampleIndex`），`dim = 0, 1` | **未接 PCG 分支**，仍走原 BND 与面光历史路径（B7 实测面光单独审计） |
| RTAO | `RaytracingAmbientOcclusion.raytrace:86-94`（已是 `if/else`） | `HDRenderPipeline.RaytracingAmbientOcclusion.cs` `TraceAO`（55–56、170 行） | `globalSampleIndex = _RaytracingFrameIndex * _RaytracingNumSamples + i`（`i` 为 raytrace 内样本循环变量）；`dim = 0, 1` | `RRDirectionSample(currentPixelCoord, _RRAmbientOcclusionSampleFrame, 0u, i, RR_SAMPLE_STREAM_AO=0x4000)` |
| RTSSS 随机游走 | `SubSurface.hlsl` `ScatteringWalk`（47、73–90 行） | `HDRenderPipeline.RaytracingSubsurfaceScattering.cs` `TraceRTSSS`（64、92、107、161 行），调用处 355–356 行；`RayTracingSubSurface.raytrace:83-88` 传 `globalSampleIndex` 作 `rayCount` | `sampleIndex = rayCount`（所有 `walkIdx` 步同一 `sampleIndex`）；4 个维度 `4*walkIdx + 0..3` | 方向 `RRDirectionSample(pixel, rrSampleFrame, 0, sampleOrdinal, RR_SAMPLE_STREAM_SSS=0x8000 + 2*walkIdx)`，距离/通道用 `stream + 1u` |
| Quality RTGI 首发与递归 | 首发 `RayTracingIndirectDiffuse.hlsl:51,143-146,167`；递归 `ShaderPass/ShaderPassRaytracingIndirect.hlsl:50,75`；共享 `RaytracingSampling.hlsl:97-114` | `HDRenderPipeline.RaytracingIndirectDiffuse.cs` `TraceQualityRTGI`（346、489 行 `s_RRQualityGISampleFrame`） | 首发 `globalSampleIndex = (_RaytracingFrameIndex * _RaytracingNumSamples + sampleIndex) & 255u`，经 `IndirectRayDirectionSample(..., depth=0u)` 取 dims `0, 1`；递归取 `rayIntersection.sampleIndex` 与 dims `remainingDepth*2, remainingDepth*2+1`；递归把 `sampleIndex` 原样写入下一级 payload（75 行） | 首发 `PackRRQualityGISample(frame, ordinal)`（bit31=1，26 位帧、5 位 ordinal）写入 `rayIntersection.sampleIndex`；首发与递归经 `IndirectRayDirectionSample` 判 bit31 后调 `RRDirectionSample`（首发 `dim=0`、递归 `dim=depth` 作 stream） |

### 1.3 既有验证资产与历史结论边界

- **已实测证实的 Classic 缺陷**（02 PLAN `validation/B2/WP-B/B7-Sampling.md`，本任务继承其事实结论但不复写文件）：
  - Performance RTGI 与 RTR 在 Classic 蓝噪索引下 33 帧只有 8 张不同方向图，lag 8/16/32 重复对 25/17/1，横/纵平移 128 像素相同。
  - RTR 与 RTGI 同帧/跨帧标量 Pearson 在基线达 1 / 0.90 量级；旧路径 RTAO 与 RTSSS 首步方向随机输入出现 `2,162,688 / 2,162,688` 完全相同（Pearson = 1）。
  - PCG3D 切换后上述周期与 Pearson 显著下降（观测到最大 |Pearson| 约 `0.0065–0.0218`），但文档明确记录：**PCG 序列不保留蓝噪声频谱，且这些受控平面观测不等于最终 RR 视觉质量签收（B7b 未关闭）**。
- **现成可复用的验证夹具**：
  - `Tests/Runtime/RayTracingRR/WP-B/RRCallsiteTests.cs`（纯源码顺序断言，PlayMode 程序集，非 Explicit，可在批处理运行，当前 7/7 通过）。
  - `Tests/Runtime/RayTracingRR/WP-B/RRBranchTests.cs`：33 帧 GPU readback 与 `GLX_RR_TEST_DUMP_DIR` raw 导出机制已内建（`probe` 字段含 `rrShadowSampleFrame`、`rtgiQualitySampleFrame` 等）。注意除 `SSGIReadsPreviousFrameColor`、`DirectionalFreshNoisyShadow`、`PointFreshNoisyShadow` 外，多数采样用例带 `[Explicit("Requires Sponza D3D12 PlayMode")]`，部分还要求 `GLX_RR_TEST_DUMP_DIR` 非空。
  - 离线测量脚本（位于 `PLAN/02-DLSS_RR-Integration/validation/`，只读调用）：`Measure-B7Pair.py`、`Measure-B7Shadow.py`、`Measure-B7Raygen.py`、`Measure-CVal01.py`。

### 1.4 参考 chat（`chat/路径追踪的特殊蓝噪声.md`）要点与本设计的吸收关系

参考 chat 区分了两种“蓝噪声”，并指出常见误区：

1. **A. 样本空间内的低差异/分层**（单像素在 `[0,1)^d` 内取点分层）与 **B. 屏幕空间误差场的蓝噪声功率谱**（相邻像素误差负相关、单帧不呈斑块）。**逐像素使用独立随机种子的 Owen-scrambled Sobol 只满足 A、不满足 B**（屏幕误差仍是白噪声）——这是本轮否决“裸 Sobol + 独立像素 Owen seed”作为主采样核的关键依据。
2. **无偏来自测度保持映射**：模 1 旋转 `frac`、按位 XOR、索引置换是无偏的；`clamp` 或值域重映射会有偏（仅防浮点溢出到 256 的边界保护且落在整数索引上不构成偏置）。BND 的 XOR 索引重排与 bin 内加性抖动满足无偏要求，边际分布均匀。
3. **固定维度分配**：同一事件的维度号在所有像素、所有帧上固定，不随路径分支动态交换维度顺序；随机相位必须每帧变化；AA 投影 jitter 与采样随机数分离。
4. **PMJ02bn** 的核心收益（渐进 N 点前缀分层）适合单像素每帧多 spp 或高 spp 场景，且需要额外点集表与逐像素相位配合才有屏幕空间蓝谱，对实时 1 spp + RR 时域累积收益有限；**STBN**（典型 128×128×64 3D 掩码）原生提供空间+时间蓝谱，但需引入新 3D 纹理资产、纹理采样带宽、64 时间层周期打散处理与有限通道数到高维度的映射。
5. 参考 chat 给出的量化自检手段（径向平均功率谱、块方差比、相邻像素协方差 < 0）被本设计吸收为 `BN-B3` 离线频谱验证方法。

---

## 2. 动机与本轮 Idea 演进

### 2.1 目标架构理想

Owner 提出的理想设计原则是：**采样器不关心消费者是谁（HDRP 经典降噪器、DLSS-RR 神经网络降噪器或未来其它接收端），它只负责生产无偏的蓝噪声样本**；消费者差异（如果需要）只体现在输入给采样器的参数（样本索引、维度号）上，而不是在采样器内部按降噪器类型写分支。

### 2.2 本轮讨论演进与否决路线记录（决策依据）

| 阶段构想 | 分析结论 | 处置 |
|---|---|---|
| 保留 Classic BND、RR 走 PCG3D（现状） | 能满足非重复与跨效果去相关，但 RR 输入退化为时空白噪声（丢屏幕蓝谱）；Shader 内 4 处包装 + 1 处内联分支 + Quality bit31 打包，HDRP 侵入面分散，采样器耦合了消费者身份 | 作为现状基线，不保留为终态 |
| RR 直接复用 Classic 当前 `GetBNDSequenceSample` 原样参数 | 原样参数含 `%8` 帧号与共享 dim 0/1，把 8 帧周期和撞样本问题原封不动带给 RR | 否决 |
| 仅改时间维度为全帧计数，驱动 R2 或 Sobol+Owen，删掉 PCG3D | 数学上单像素时间前缀分层改善；但：① 只要 Classic 参数不变，C# uniform 与 Shader 分流仍省不掉；② R2 二维常数应为塑性常数 ρ 而非黄金比例 φ，且高维/重试扩展不如 Sobol；③ **逐像素独立 seed 的 Sobol+Owen 只有样本空间分层（A），屏幕空间误差谱仍是白噪声（缺 B）**，不符合“蓝噪声采样器”理想 | 不作为主采样核；吸收其“完整帧计数替代 `%8` 作为 RR 时间索引”的部分 |
| 统一全局 `_RaytracingFrameIndex` 为全帧计数以消 Shader 分支 | 破坏半分辨率 `ComputeSourceCoordinates`、RayBinning、Denoiser 等所有依赖 `[0,7]` 相位的消费者 | 明确禁止（见 `BN-SCOPE-01`） |
| 一次性引入 STBN 或 PMJ02bn 替换全部采样 | 需新资产/新带宽/新绑定链路与周期处理，而工程内已有同时满足 A（Owen-Sobol 序列轴）与 B（空间蓝谱）的 BND 表；未验证增量收益前不应先付资产与带宽成本 | 留作 `BN-EXT-01` 后续可插拔扩展，本轮不做 |

### 2.3 选定 Idea（核心架构）

**把“模式/索引策略”从 Shader 采样层彻底上移到 C# 策略层，让 Shader 采样器退化为唯一一个无模式分支的纯 BND 蓝噪声函数，Classic 与 RR 在所有目标通道里共用同一采样代码。**

- **纯采样器**：复用并薄封装 `GetBNDSequenceSample`，输出无偏、兼具样本空间分层（A）与屏幕空间蓝谱（B）的 `float2`。
- **策略层（C#）**：利用 C# 早已计算的 `rrActive`（含编辑器 noisy 探针覆盖）与 `cameraFrameCount`，直接把**已算好的基础样本索引 `sampleIndexBase`** 与**维度基址 `sampleDimBase`** 作为普通整数参数下发给 GPU。
- **Classic 零行为变化**：C# 在 Classic 分支下发与 HEAD 原 Classic 公式**数值完全相同**的 `sampleIndexBase` 和 `sampleDimBase`（`dimBase` 在 Classic 下为原维度基值或 0），Shader 用统一的纯算术 `sampleIndex = sampleIndexBase + localOffset` 调用纯采样器。这样 Shader 里不再需要 `if (rrSampleFrame >= 0)`，而 Classic 像素输出仍满足 `BN-CLASSIC-01` 逐字节不变。
- **RR 收益**：摆脱 PCG3D 时空白噪声输入，改用完整帧计数（BND 内自然 `& 255`，单周期 256 帧且周期内为完整 Owen-Sobol 分层序列）驱动的 BND 蓝噪声；跨效果撞样本通过固定维度 lane 分配解决；`Quality RTGI` 的 bit-31 打包整族删除，payload 结构不变。

---

## 3. 契约定义

### 3.1 `BN-SCOPE-01`（改造范围、文件白名单与非目标）

**允许修改的 Shader / HLSL 文件（9 个，路径均相对 `<HDRP>/Runtime/`）**：

1. `RenderPipeline/Raytracing/Shaders/RaytracingSampling.hlsl`
2. `RenderPipeline/Raytracing/Shaders/Reflections/RaytracingReflections.compute`
3. `RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RaytracingIndirectDiffuse.compute`
4. `RenderPipeline/Raytracing/Shaders/Shadows/RaytracingShadow.compute`
5. `RenderPipeline/Raytracing/Shaders/RaytracingAmbientOcclusion.raytrace`
6. `RenderPipeline/Raytracing/Shaders/SubSurface.hlsl`
7. `RenderPipeline/Raytracing/Shaders/RayTracingSubSurface.raytrace`
8. `RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RayTracingIndirectDiffuse.hlsl`
9. `RenderPipeline/ShaderPass/ShaderPassRaytracingIndirect.hlsl`

**允许修改的 C# 运行时文件（7 个，路径均相对 `<HDRP>/Runtime/`）**：

1. `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingReflection.cs`（仅 `DirGenRTR` 相关参数与绑定）
2. `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingIndirectDiffuse.cs`（仅 `DirGenRTGI` 与 `TraceQualityRTGI` 相关参数与绑定）
3. `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingAmbientOcclusion.cs`（仅 `TraceAO` 参数与绑定）
4. `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingSubsurfaceScattering.cs`（仅 `TraceRTSSS` 及调用处 `rrSampleFrame` 局部变量）
5. `Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsDirectional.cs`
6. `Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsPunctual.cs`
7. `RenderPipeline/RR/RRBranchProbe.cs`（仅探针观测字段更名/语义同步）

**允许修改的测试文件**：

- `<HDRP>/Tests/Runtime/RayTracingRR/WP-B/RRCallsiteTests.cs`
- `<HDRP>/Tests/Runtime/RayTracingRR/WP-B/RRBranchTests.cs`
- 以及实施前全仓 grep 确认的、引用了被删除采样符号或被更名探针字段的其它测试文件（须先记录清单并在提交说明中列出）。

**非目标（严禁触碰）**：

- `GetBNDSequenceSample` 函数体、`_OwenScrambledTexture` 等蓝噪声表资产、`HDRaytracingManager.RayTracingFrameIndex`、全局 `_RaytracingFrameIndex` 值、`ShaderVariablesGlobal` / `ShaderVariablesRaytracing` 常量缓冲布局。
- `RaytracingShadow.compute` 中 `RaytracingAreaShadowPrepass`（117、121–122 行）与 `RaytracingAreaShadowNewSample`（332、336–337 行）两个面光 kernel 及其 C# 路径；Quality RTR `.raytrace`（`RaytracingReflections.raytrace`）路径（Quality RTR 本就不进入 RR active，无 hit-distance producer）。
- `ScreenSpaceGlobalIllumination.compute`（SSGI）、GTAO、Contact Shadows、SSR 非 RT accumulation 的采样代码。
- RR 的 preflight、分辨率强制全分辨率、`Denoise*` 旁路开关、`IsDLSSRREnabled()` 门控、`RRBranchProbe` 的 pass 计数/读回回调与 RR 路由判定。
- 02/03 PLAN 文档与历史证据、chat 参考文件、工作区既有的 6 个未提交 `.unity`/`.asset` 改动。

### 3.2 `BN-SAMPLER-01`（消费者无感知的纯蓝噪声采样器）

1. 在 `RaytracingSampling.hlsl` 中新增唯一方向二维采样入口（命名固定）：

   ```hlsl
   float2 SampleRayDirectionBND(uint2 pixel, uint sampleIndex, uint dimension)
   {
       return float2(GetBNDSequenceSample(pixel, sampleIndex, dimension),
                     GetBNDSequenceSample(pixel, sampleIndex, dimension + 1u));
   }
   ```

   - 返回值 `.x` 对应 `dimension`，`.y` 对应 `dimension + 1u`，所有通道必须使用该顺序，不得交换。
   - 采样器函数体内**只允许**上述纯计算：禁止出现任何条件分支、模式 uniform、`RR`/`DLSS`/`Denoise` 字样、对输入值做非测度保持的 clamp 或重映射。

2. **彻底删除清单**（代码与注释引用一并清理）：
   - `RaytracingSampling.hlsl` 中的 `RRDirectionSample`、`RR_SAMPLE_STREAM_AO`、`RR_SAMPLE_STREAM_SSS`、`RR_QUALITY_GI_SAMPLE_BIT`、`RR_QUALITY_GI_FRAME_MASK`、`PackRRQualityGISample`、`IndirectRayDirectionSample`。
   - `RaytracingReflections.compute` 中的 `ReflectionSample` 与 `int _RRReflectionSampleFrame`。
   - `RaytracingIndirectDiffuse.compute` 中的 `int _RRIndirectSampleFrame` 及其方向生成 `if/else` 块。
   - `RaytracingShadow.compute` 中的 `GetShadowDirectionSample` 与 `int _RRShadowSampleFrame`（原两处调用点改为直接调用 `SampleRayDirectionBND`，见 `BN-IDX-01`）。
   - `RaytracingAmbientOcclusion.raytrace` 中的 `int _RRAmbientOcclusionSampleFrame` 及 `if/else` 块。
   - `RayTracingSubSurface.raytrace:35` 的 `int _RRSubSurfaceSampleFrame` 声明、第 87–88 行向 `ScatteringWalk` 传递 `_RRSubSurfaceSampleFrame` 与 `(uint)_RaytracingSampleIndex` 的实参、`SubSurface.hlsl` `ScatteringWalk` 的 `rrSampleFrame` 与 `sampleOrdinal` 形参（若移除 `rayCount` 后编译器/静态检查确认无其它引用，一并移除该形参，保持签名干净）以及 `if (rrSampleFrame >= 0)` 分支块。
   - `RayTracingIndirectDiffuse.hlsl` 中的 `int _RRQualityGISampleFrame` 声明。

3. `RayIntersection` payload 结构体定义与字段偏移**不变**（继续使用既有 `sampleIndex` 字段承载纯 BND 样本索引，不新增字段）。

### 3.3 `BN-IDX-01`（索引/维度参数下移 C# 与绑定时机）

1. 使用两个数据语义 uniform（名称不含 RR 或降噪器类型）：

   ```hlsl
   int _RayDirectionSampleIndexBase;
   int _RayDirectionSampleDimBase;
   ```

   - 集中声明在 `RaytracingSampling.hlsl`（所有目标消费翻译单元均经包含链包含该头；实施时若发现某 `.raytrace` 翻译单元未包含或重复声明导致编译冲突，调整包含或移除重复声明，确保每个编译单元只声明一次）。
   - 不使用静态全局 uniform 缓存跨 pass 残留：C# 每次 dispatch 前必须显式绑定本次 pass 的值（半分辨率 Classic kernel 与全分辨率 kernel 若共用 shader 资源，均在下发处绑定对应值）。

2. C# 绑定通道沿用现有机制，**不新增 RenderGraph pass、不增加 Dispatch 次数**：
   - Compute 通道：`ctx.cmd.SetComputeIntParam(cs, s_DirectionSampleIndexBase / s_DirectionSampleDimBase, ...)`。
   - RayTracing 通道：`ctx.cmd.SetRayTracingIntParam(rt, s_DirectionSampleIndexBase / s_DirectionSampleDimBase, ...)`（RayTracingShader 的全局 int 参数对所有 stage 可见；实施编译后在 Quality RTGI 与 SSS 测试里确认递归/closesthit 读取到预期 `dimBase`——Quality RTGI 递归只用 `dimBase` 不需 `IndexBase`，SSS 在 raygen 读取两者）。

3. **绑定时机硬约束（Classic 逐字节等价的关键）**：
   - 在方向光/点光/聚光阴影与 RTSSS 中，`_RaytracingSampleIndex` 是在**样本循环内**按当前 `sampleIdx` / `sampleIndex` 写入并 dispatch 的（`ScreenSpaceShadowsDirectional.cs:224`、`ScreenSpaceShadowsPunctual.cs:262`、`HDRenderPipeline.RaytracingSubsurfaceScattering.cs:168`）。
   - 因此这些通道的 `_RayDirectionSampleIndexBase`（及 Classic 需变化的参数）必须在**与设置 `_RaytracingSampleIndex` 相同的循环迭代、同一命令缓冲位置**计算并下发；严禁只在 pass 外绑一次固定 `IndexBase` 而让循环内多个 sample 共用首帧索引。
   - RTAO 的 `i` 循环位于 raytrace 内部（不在 C# 循环内），C# 在 pass 级下发一次 `sampleIndexBase`（不含 `+ i`）即可，shader 循环内算 `sampleIndexBase + i`。
   - Performance RTR 的重试 `initialFrameIndex += 8` 在 shader 内部完成，C# 只需下发不含 `+8/+i` 的 `sampleIndexBase`。

4. **C# Classic 索引计算的“同源取值”规则**：C# 计算 Classic `sampleIndexBase` 时，必须直接读取即将下发给该 pass 的同一份 `shaderVariablesRayTracingCB`（或传入的 `in ShaderVariablesRaytracing shaderVariablesRaytracing`）里的 `_RaytracingFrameIndex` 与 `_RaytracingNumSamples` 字段，加上当前循环变量 `sampleIdx`/`sampleIndex`，不得另写独立的 `frameCount % 8` 公式重新推导，杜绝 C# 与 GPU 常量缓冲取值不一致的风险。

5. **编辑器 noisy 探针兼容**：现有 `rrActive |= RRBranchProbe.For(...)?.noisy == true`（或等价探针覆盖）逻辑在 C# 保留，使 `RRBranchTests` 在相机 RR 未激活时仍能驱动 noisy 采样臂采集方向证据；C# 用该合并后的布尔量决定下发 Classic 索引参数还是 RR 索引参数。Shader 与采样器函数本身不感知探针。

### 3.4 `BN-CLASSIC-01`（Classic 采样逐字节不变不变量）

在 Classic（非 RR、非 noisy 探针）分支下，各通道按本表绑定 uniform 后，Shader 纯算术表达式代入得到的 `GetBNDSequenceSample` 实参必须与 HEAD `2ac5695` 的 Classic 分支**完全相等**。RR 列的 `sampleDimBase` 数值唯一定义在 `BN-LANE-01`，本表只按通道引用、不复写数值：

记 `CB` 为该 pass 同帧下发的 `shaderVariablesRayTracingCB`（或等价 `ShaderVariablesRaytracing` 值），`F` 为 `hdCamera.GetCameraFrameCount() & 0x7fffffff`（`F` 与 Classic 基址公式的唯一定义在本表，各实施步骤只引用不另写）：

| 通道 | Classic `sampleIndexBase`（C# 下发） | Classic `sampleDimBase`（C# 下发） | RR `sampleIndexBase`（C# 下发） | RR `sampleDimBase`（C# 下发） |
|---|---|---|---|---|
| RTR（全分辨率与半分辨率 Classic compute） | `(uint)CB._RaytracingFrameIndex` | `0` | `(uint)F`（如需偏移只在 RR 侧按下方规则加） | `BN-LANE-01` RTR 行 |
| Performance RTGI compute | `(uint)CB._RaytracingFrameIndex` | `0` | `(uint)F` | `BN-LANE-01` RTGI 行 |
| Directional Shadow compute | `(uint)(CB._RaytracingFrameIndex * CB._RaytracingNumSamples) + (uint)sampleIdx`（在循环内下发） | `0` | `(uint)F`（RR 侧可加偏移） | `BN-LANE-01` 阴影行 |
| Punctual / Spot Shadow compute | 同方向光公式（在各自循环内下发） | `0` | `(uint)F`（RR 侧可加偏移） | `BN-LANE-01` 阴影行 |
| RTAO raytrace | `(uint)(CB._RaytracingFrameIndex * CB._RaytracingNumSamples)`（`TraceAO` 用传入的 `shaderVariablesRaytracing`） | `0` | `(uint)F` | `BN-LANE-01` RTAO 行 |
| RTSSS raytrace（循环 `sampleIndex` 内下发） | `(uint)(CB._RaytracingFrameIndex * CB._RaytracingNumSamples + sampleIndex)` | `0` | `(uint)F`（RR 侧可加偏移） | `BN-LANE-01` RTSSS 行 |
| Quality RTGI raytrace（首发与递归共用同一 `dimBase`） | `(uint)(CB._RaytracingFrameIndex * CB._RaytracingNumSamples)` | `0` | `(uint)F` | `BN-LANE-01` Quality RTGI 行 |

注：RTSSS 的 Classic `sampleIndexBase` 与 `RayTracingSubSurface.raytrace` 中原 `globalSampleIndex` 相等，是因为 C# 在同一循环迭代里已把同一个 `sampleIndex` 赋给 `CB._RaytracingSampleIndex` 下发；Classic `dimBase` 统一取本表的 `0`，代入下方第 5 条的 `d` 表达式后即原 `4*walkIdx`。

各通道 Shader 侧替换后的精确表达式（代入后 Classic 实参恒等性推导）：

1. **RTR**：`GenerateGGXSampleDirection` 移除 `int frameIndex` 形参（两个调用点同步去掉 `_RaytracingFrameIndex` 实参），内部改用 uniform：
   - 首次：`float2 theSample = SampleRayDirectionBND(currentCoord, (uint)_RayDirectionSampleIndexBase, (uint)_RayDirectionSampleDimBase);`
   - 重试保持原顺序：`sampleIndex += 8;`（局部 `uint sampleIndex` 初值 `_RayDirectionSampleIndexBase`）后循环 `i = 1..7` 调 `SampleRayDirectionBND(currentCoord, sampleIndex + (uint)i, (uint)_RayDirectionSampleDimBase)`。
   - Classic 代入：`sampleIndex` 初值 `_RaytracingFrameIndex`，首次实参 `(_RaytracingFrameIndex, 0, 1)`；重试 `(uint)(_RaytracingFrameIndex + 8 + i)` 与原 `int initialFrameIndex`（`+8` 后 `+i`）经 BND `&255` 后结果完全一致；`dim` 为 `0,1`。
2. **Performance RTGI compute**：`SampleRayDirectionBND(currentCoord, (uint)_RayDirectionSampleIndexBase, (uint)_RayDirectionSampleDimBase)`。Classic 得 `(_RaytracingFrameIndex, 0, 1)`。
3. **方向光/点光/聚光阴影**：原两处调用 `GetShadowDirectionSample(currentCoord, 1u)` 与 `GetShadowDirectionSample(currentCoord, streamBase + ...)` 统一替换为 `SampleRayDirectionBND(currentCoord, (uint)_RayDirectionSampleIndexBase, (uint)_RayDirectionSampleDimBase)`（`streamBase` 局部常量若不再被其它代码使用则删除）。Classic 代入得 `globalSampleIndex` 原值与 dims `0,1`。面光两个 kernel 保持原代码不动。
4. **RTAO**：循环内 `SampleRayDirectionBND(currentPixelCoord, (uint)_RayDirectionSampleIndexBase + (uint)i, (uint)_RayDirectionSampleDimBase)`。Classic 代入得 `_RaytracingFrameIndex * _RaytracingNumSamples + i` 与 `0,1`。
5. **RTSSS**：`ScatteringWalk` 内每 `walkIdx` 步计算 `uint d = (uint)_RayDirectionSampleDimBase + (uint)(4 * walkIdx); uint s = (uint)_RayDirectionSampleIndexBase;`；方向调 `SampleRayDirectionBND(pixelCoord, s, d)`（`dir0Rnd = .x, dir1Rnd = .y`），距离与通道调 `SampleRayDirectionBND(pixelCoord, s, d + 2u)`（`dstRndSample = .x, channelSelection = .y`）。
   - Classic 代入：`s = rayCount`（C# Classic `sampleIndexBase` 原公式与 `RayTracingSubSurface.raytrace:83` 的 `globalSampleIndex` 公式一致），`d = 4*walkIdx`，四次 `GetBNDSequenceSample` 的 `(sampleIndex, dim)` 依次为 `(rayCount, 4w+0/1)` 与 `(rayCount, 4w+2/3)`，与原第 86–89 行逐行相等。
6. **Quality RTGI**：
   - 首发（`RayTracingIndirectDiffuse.hlsl`）：`uint sampleIdx = (uint)_RayDirectionSampleIndexBase + (uint)sampleIndex;`；`float2 theSample = SampleRayDirectionBND(currentCoord, sampleIdx, (uint)_RayDirectionSampleDimBase);`；`rayIntersection.sampleIndex = sampleIdx;`（无 `& 255u` 手动截断也可——BND 内部统一 `&255`，且 `rayIntersection.sampleIndex` 透传给递归时 BND 同样 `&255`，与 HEAD 首发 `& 255u` 后透传在 BND 读取处完全等价；为完全消除任何中间使用差异，允许保留 `& 255u` 写 payload：Classic 写 payload 值与 HEAD `globalSampleIndex` 完全相同——**规定保留 `& 255u` 写 `rayIntersection.sampleIndex`**，使 Classic payload 字段也逐字节相同）。
   - 递归（`ShaderPassRaytracingIndirect.hlsl:50`）：`SampleRayDirectionBND(rayIntersection.pixelCoord, rayIntersection.sampleIndex, (uint)_RayDirectionSampleDimBase + (uint)(rayIntersection.remainingDepth * 2));`，第 75 行继续原样透传 `reflectedIntersection.sampleIndex = rayIntersection.sampleIndex;`。
   - Classic 代入：首发 dims `0,1`、payload `sampleIndex` 与 HEAD 相同；递归 dims `remainingDepth*2, +1` 且索引相同，完全等价。

**RR 侧 `sampleIndexBase` 的光源/多 sample 偏移规则**：RR 列中标注“可加偏移”的通道，C# 可以在 `(uint)F` 基础上加该 pass 确定的非负整数偏移（例如 `sampleIdx` 或 `lightIndex * 16`），用于区分同一相机帧内的不同光源或多个 ray sample；偏移公式属于 C# 局部策略，Classic 列严禁添加任何偏移。固定维度号不随光源索引改变（`BN-LANE-01`）。

### 3.5 `BN-LANE-01`（RR 维度 lane 分配表）

1. 维度分配原则（吸收参考 chat §8.1 与 §8.8）：
   - 每个通道的 `dimBase` 为**编译期常量**（Quality RTGI 递归只叠加固定公式 `remainingDepth * 2`，不随分支动态交换维度顺序）。
   - 同一通道在所有像素、所有帧上使用相同 `dimBase`；不同通道的 `dimBase` 按下表隔离，避免维度号在 `[0, 64)` 与 Classic 常用小区间（`0..31`）发生意外重叠。
2. 利用 `GetBNDSequenceSample` 的双重索引结构（`Owen` 列取 `sampleDimension & 255`，空间 ranking/scrambling 掩码取 `sampleDimension & 7`）：
   - 本表前四路 RR 并发 2D lane 的 `dimBase` 依次为 `64, 66, 68, 70`，两两步长为 `2 (≡ 2 mod 8)`，使它们的相邻二维对 `(d, d+1)` 分别占据 `{0,1}`、`{2,3}`、`{4,5}`、`{6,7}` 四组**互不重叠的空间模板残差对**。
   - 第 5、6 路（Quality RTGI 与 RTSSS）与上述四路存在部分 `&7` 残差重合，但它们的 `_OwenScrambledTexture` 列号区间（`72..95` 与 `128..191`）与 `64..71` 完全不重叠，序列值由不同列给出；跨效果实际相关性由 `BN-BAR-01` 的 `BN-B3` 实测判定。

| RR 通道 | `dimBase` | 使用维度范围 | `dimBase & 7` / 相邻残差组 | 说明 |
|---|---|---|---|---|
| RTR（Performance 反射方向） | `64` | `64, 65` | `{0, 1}` | 与 RTGI/阴影/AO 四路残差对互不相交 |
| RTGI（Performance 漫反射方向） | `66` | `66, 67` | `{2, 3}` | 同上 |
| 方向光/点光/聚光阴影 | `68` | `68, 69` | `{4, 5}` | 固定维度；多光源差异由 C# RR `sampleIndex` 偏移承担 |
| RTAO | `70` | `70, 71` | `{6, 7}` | 样本序号 `i` 走 `sampleIndex` 递增，不占额外维度 |
| Quality RTGI（首发 + 递归） | `72` | 首发 `72,73`；第 `remainingDepth` 层 `72 + 2*remainingDepth` 起一对 | `{0,1}` 起循环 | Owen 列使用 `72..95`（对应 `_RaytracingMaxRecursion` 常规 2–4 远小于溢出边界），与其它 lane 的 Owen 列不重叠 |
| RTSSS | `128` | 第 `walkIdx` 步 `d = 128 + 4*walkIdx`：`d, d+1` 方向、`d+2, d+3` 距离/通道 | 残差 `{0,1}`/`{2,3}` 交替 | Owen 列使用 `128..191`，与所有其它 lane 的 Owen 列完全不重叠；与原 Classic 每步 4 维布局结构一致 |

3. AA 像素投影 jitter 不经过 `SampleRayDirectionBND`，继续使用 `C-JIT-01` 的 Halton jitter，不与本表维度混用。

### 3.6 `BN-EXT-01`（后续采样核可替换边界）

本轮采样核固定为 BND 薄封装（`BN-SAMPLER-01`），不引入新纹理资产。未来若需突破 BND 的 256 帧索引周期、128×128 空间平铺或 8-bit（256 级）量化精度，可在**不修改 `SampleRayDirectionBND` 签名、不修改 `BN-IDX-01` 调用点、不修改 C# 策略接口**的前提下，另立任务把函数内部替换为：

- **STBN 3D 掩码 LUT**（如 `128×128×64`）：`z` 时间层由 `sampleIndex` 经与 64 互质的大步长跳层或 `coord.z ^= Hash(sampleIndex >> 6)` 方式打散精确 64 帧重复，通道/维度经哈希或相位扩维映射，禁止跨维度共用同一标量值；
- **Blue-Noise Dithered Sobol / CP 旋转**：低差异基序列（Sobol'）提供 A，**跨像素相关**的蓝噪声模板相位提供 B，组合采用模 1 `frac` 或 XOR 等测度保持运算。

任何后续替换必须重新满足无偏性、固定维度、每帧相位变化，并重跑 `BN-BAR-01` 中 Classic 与 RR 相关屏障（若替换导致 Classic 输出改变，须 Owner 另行授权 Classic 契约变更，不属于本任务范围）。

---

## 4. 实施计划

### 4.1 执行顺序与提交边界（`BN-GOV-01`）

1. **本轮已完成（文档先行）**：提交本文与只读参考 `docs/chat/路径追踪的特殊蓝噪声.md`（`docs` 类型一笔提交，不含任何代码、不含工作区其它 6 个未提交资产，不 push）。代码基线为 `2ac5695`。
2. **下一轮实施阶段**：在本文基线之上一次性完成 Shader 与 C# 改造（`BN-T-01`..`BN-T-03`）及测试断言同步（`BN-T-04`）。
3. **验收与提交**：按 `BN-BAR-01` 跑到 `BN-B4`（或 Owner 指定的验收停靠点）。全部目标门达成后，代码与测试改动作为一笔 `fix(hdrp): ...` 或 `refactor(hdrp): ...` 提交（不含 PLAN 下新验证 XML/Summary 之外的无关文件）；验证证据/Barrier Summary 按 Owner 指示单独 docs 或验证提交。未 push 前保持本地。
4. **工作区保护纪律**：当前工作区预存 6 个未提交资产改动：
   - `Assets/Art/ClassicSponza/HDRPDefaultResources/DefaultSettingsVolumeProfile.asset`
   - `Assets/Art/ClassicSponza/Scenes/Sponza_2.unity`
   - `Assets/Art/ClassicSponza/Scenes/Sponza_2/Scene Settings Profile - Day.asset`
   - `Assets/Art/ClassicSponza/Settings/HDRP/HDRP High Fidelity.asset`
   - `ProjectSettings/GraphicsSettings.asset`、`ProjectSettings/QualitySettings.asset`

   上述 6 个文件为本任务的**批处理保护清单**（无论运行前是否有未提交改动）：每次启动 Unity 批处理前，先把它们按**原始字节**备份到系统临时目录并记录 SHA256；批处理结束后立即核对，若被编辑器/测试改写则从备份恢复原始字节，确认字节相等后再提交。提交前用 `git status` 核对工作区：只暂存本轮白名单文件，且核对无测试残留未跟踪文件（如 `Assets/HDGlobalSetttingsTests_*`、`Assets/Temporary`）混入暂存。

### 4.2 任务分解（`BN-T-*`）

| 任务 ID | 内容 | 交付/完成判据 |
|---|---|---|
| `BN-T-01` | `RaytracingSampling.hlsl`：加入 `_RayDirectionSampleIndexBase`、`_RayDirectionSampleDimBase` 声明与纯函数 `SampleRayDirectionBND`；删除 `BN-SAMPLER-01` 列出的 PCG/payload 打包族全部函数、常量与 uniform | `RaytracingSampling.hlsl` 中无 `RR` 命名符号；`GetBNDSequenceSample` 原函数体未动 |
| `BN-T-02` | 6 个方向采样 Shader 文件（RTR compute、RTGI compute、Shadow compute 两处方向光/点聚光调用、AO raytrace、SSS `.hlsl`+`.raytrace`、Quality RTGI `.hlsl` + `ShaderPassRaytracingIndirect.hlsl`）按 `BN-CLASSIC-01` 表达式改为纯 `SampleRayDirectionBND` 调用，删除全部 `if (rr... >= 0)` 分支与多余形参 | Shader 文件内不再出现 `_RR...SampleFrame`、`RRDirectionSample`、`PackRRQualityGISample`；Classic 表达式与 §3.4 逐条一致 |
| `BN-T-03` | 7 个 C# 文件按 `BN-IDX-01` 与 `BN-CLASSIC-01` 表下发 `sampleIndexBase`/`sampleDimBase`，保留 `rrActive` 与 noisy 探针覆盖判定；同步更名 `RRBranchProbe` 的采样索引观测字段（如 `rrShadowSampleFrame` → `directionSampleIndexBase`、`rtgiQualitySampleFrame` → `qualityDirectionSampleIndexBase`）及所有引用处 | C# 无 `s_RR...SampleFrame` 残留绑定；Shadow/SSS 在 `_RaytracingSampleIndex` 同循环同命令缓冲位置绑定 `IndexBase` |
| `BN-T-04` | 更新 `RRCallsiteTests.cs`、`RRBranchTests.cs` 断言，并新增静态契约测试（检查 `RaytracingSampling.hlsl` 的 `SampleRayDirectionBND` 无分支无 `RR` 字样、各目标 `.compute`/`.hlsl` 中不再调用裸 `RRDirectionSample`、Quality 首发/递归共用 `SampleRayDirectionBND` 且不调用 `PackRRQualityGISample`） | 更新后的 `RRCallsiteTests` 在批处理 PlayMode 下真实调度且全绿；全仓 grep 无悬空旧符号引用 |
| `BN-T-05` | 执行 `BN-B0`..`BN-B3` 并产出密封证据；编写 `BN-B4` 实跑方案并执行（或如实标记 B4 未完成） | `validation/` 下 XML、测量输出与 Summary 齐全；外置证据目录完成 `Evidence.sha256` 自密封 |
| `BN-T-06` | 代码/测试按提交纪律入库，向 Owner 汇报各门三态结论与遗留项 | `git show --stat` 仅含白名单代码/测试文件；工作区其余未提交资产原样保留 |

### 4.3 测试断言与探针同步要点

- `RRCallsiteTests.cs:79-89`：
  - 删除对 `"if (_RRIndirectSampleFrame >= 0)"`、`"RRDirectionSample(...)"`、`"if (_RRReflectionSampleFrame >= 0)"` 的顺序断言，改为断言新 uniform 表达式与 `SampleRayDirectionBND` 调用顺序；
  - 保留 `RaytracingIndirectDiffuse.compute` 的 `GetBNDSequenceSample`？注意原断言第 81 行检查 `"GetBNDSequenceSample(currentCoord, _RaytracingFrameIndex, 0)"` 在 compute 中出现——改后 compute 中改为 `SampleRayDirectionBND` 调用（BND 表调用收进共享采样器），因此该行同步改为断言 `SampleRayDirectionBND` 相关字符串；第 88–89 行 `ScreenSpaceGlobalIllumination.compute` 的 BND 断言保持原样（SSGI 不在范围内）。
- `RRCallsiteTests.cs:154-176`：把对 `s_RRQualityGISampleFrame` / `SetRayTracingIntParam(... s_RRAmbientOcclusionSampleFrame ...)` / `PackRRQualityGISample(` / `IndirectRayDirectionSample(...)` 的断言替换为新 C# 绑定符号（`s_DirectionSampleIndexBase`、`s_DirectionSampleDimBase`）与 `SampleRayDirectionBND` 首发/递归共用调用断言，并可用 `StringAssert.DoesNotContain` 显式断言 Quality `.hlsl` 与共享采样头不含 `"PackRRQualityGISample"`。
- `RRBranchTests.cs:708-711`（及 Quality/SSS 读回断言处）：原来断言 `probe.rrShadowSampleFrame == (noisy ? cameraFrame : -1)`，改为断言新的绑定索引值满足策略（noisy/RR 臂 `sampleIndexBase` 等于预期的 `F` 加既定偏移；Classic 臂 `sampleIndexBase` 等于 Classic 公式计算值且 `sampleDimBase == 0`）。

---

## 5. 验收（`BN-BAR-01`）

### 5.1 判定纪律与证据组织

1. **三态结论口径**：每个屏障只能给出以下三种状态之一：
   - **通过**（附密封证据路径与文件哈希）；
   - **证据不足、记待核对**（未跑、环境未满足、或仅完成部分观测但未到判据门）；
   - **达到冻结判据且可复算的 FAIL**（命令与证据齐全、判据明确未达标）。
   禁止把“阈值内的小偏差”“编辑器静态截图看起来正常”“测试没跑到（XML 0 命中）”当作 PASS。
2. **平台与调度约束**：
   - `<HDRP>/Tests/Runtime/` 下用例属于 **PlayMode** 测试程序集，批处理必须用 `-runTests -testPlatform PlayMode`，不能用 EditMode 跑出“0 命中即通过”的假结果。
   - 命令末尾**不加 `-quit`**（加 `-quit` 会导致不产出 XML 仅编译退出 0）；判读以 `testResults` XML 的 `start-time` 晚于本轮命令发起时刻、`total/passed/failed` 统计与实际执行用例名为准。
   - 跑带 `[Explicit]` 的 `RRBranchTests` 用例时，**`-testFilter` 只写精确方法 FullName（或明确列出的 FullName 列表）**，禁止只写类名或命名空间前缀——防止把未满足 Sponza/D3D12/外部目录前提的其它 Explicit 用例一并调度失败。
   - D3D12 DXR 采样测试使用 `-force-d3d12`，并按用例要求预设环境变量 `GLX_RR_TEST_DUMP_DIR` 指向该对照臂**外置独立目录**。
3. **证据目录与自密封**：
   - 原始证据（`.raw` 读回、完整 Unity log、截图/视频、RenderDoc/Nsight 抓帧等不入库的大文件）放在 Git 工作树外：`E:/DLSSRR-Evidence/BN-<阶段>-<轮次>/`，默认不删除。
   - 每个对照臂写入：`Protected.before.sha256` 与 `Protected.after.sha256`（§4.1 列出的受保护资产及本轮声明保护的文件跑前跑后逐项哈希相等）、`ControlInputs.sha256`（对照两臂共享输入逐字节相同）、`Command.txt`（完整命令行）；离线脚本输出测量 JSON/文本；收尾生成全目录 `Evidence.sha256` 并回验。
   - 入库文件放在 `Custom_HDRP/PLAN/10-HDRP_RayTracing_BlueNoise/validation/<阶段>/`：测试结果 `.xml`、Barrier Summary（只写门禁结论与证据链接）与单次 Run Summary（环境、命令、结果详情分开写，不混写职责）。Environment 记录脱敏，只保留受控引用。
   - 文档哈希/基线校验注意 Windows `core.autocrlf=true`：文本比对或 SHA256 基线先统一把 CRLF 归一为 LF 再计算，避免纯行尾差异造成误判。

### 5.2 屏障定义

| 屏障 | 名称 | 入口前提 | 出口判据（冻结硬判据） |
|---|---|---|---|
| `BN-B0` | 静态契约与编译门 | `BN-T-01`..`BN-T-04` 完成 | 见 §5.2.1 |
| `BN-B1` | 定向批处理回归门 | `BN-B0` 通过 | 见 §5.2.2 |
| `BN-B2` | Classic 逐字节等价门（`BN-CLASSIC-01`） | `BN-B1` 通过，基线 raw 已封存 | 见 §5.2.3 |
| `BN-B3` | RR/noisy 采样质量与蓝谱门 | `BN-B2` 通过 | 见 §5.2.4 |
| `BN-B4` | 真实 GPU RR evaluate 与画质/性能实跑门 | `BN-B3` 通过，正式 SDK 环境与场景夹具就绪 | 见 §5.2.5 |

#### 5.2.1 `BN-B0`（静态契约与编译门）

1. Unity 批处理刷新并编译后退出码为 0，日志无 C# 编译错误；重新导入所有改动的 `.compute`/`.hlsl`/`.raytrace` 文件，整份 `editor.log` 中 `Shader warning` 与 `potentially uninitialized` 均为 0 条（同时确认 D3D11 compute 变体随导入编译且无 `2ac5695` 同类警告回归）。
2. 静态 grep 守卫全过（记入 B0 检查输出文件）：
   - 目标白名单 Shader/C# 文件中不存在 `RRDirectionSample`、`PackRRQualityGISample`、`IndirectRayDirectionSample`、`GetShadowDirectionSample`、`ReflectionSample`、`_RRReflectionSampleFrame`、`_RRIndirectSampleFrame`、`_RRShadowSampleFrame`、`_RRAmbientOcclusionSampleFrame`、`_RRSubSurfaceSampleFrame`、`_RRQualityGISampleFrame`。
   - `RaytracingSampling.hlsl` 的 `SampleRayDirectionBND` 函数体不含 `if`/`branch`，`GetBNDSequenceSample` 函数体 diff 为空，`HDRaytracingManager.cs` 无 diff。
   - `git diff --name-only` 仅含 `BN-SCOPE-01` 白名单文件（外加后续 `validation/` 证据）；`PLAN/02/**`、`PLAN/03/**` 与 `docs/chat/**` diff 为空。

#### 5.2.2 `BN-B1`（定向批处理回归门）

1. 运行 `RRCallsiteTests`（精确类名过滤允许，因为它非 Explicit 且全部 7 例都应跑）以及 `RRCameraGateTests`（RR 路由/preflight 门回归）。判据：XML 中新调度执行用例数等于预期总数（`RRCallsiteTests` 若新增契约测试则等于更新后用例总数），`failed="0"`、`skipped="0"`，`start-time` 属于本轮。
2. 批处理运行后工作区检查通过：6 个保护资产与跑前字节一致（若被改写则从跑前备份恢复并确认恢复后字节一致）、无新增未跟踪测试残留资产。

#### 5.2.3 `BN-B2`（Classic 逐字节等价门，`BN-CLASSIC-01`）

目的：证明“去掉 Shader 模式分支、改由 C# 下发索引”没有改变 Classic 的任何采样输出。

1. **基线采集（代码改动前或 checkout 基线 `2ac5695` 到独立临时 worktree 采集）**：在 Sponza 固定场景、固定相机机位、固定设备与分辨率下，运行 Classic 臂 GPU readback，导出 33 个连续相机帧的原始方向/光照缓冲：
   - 覆盖通道：RTR 全分辨率与半分辨率 Classic、RTGI compute Classic、RTAO Classic、RTSSS Classic（覆盖 `_RaytracingNumSamples > 1` 的多档 `sampleIdx`）、Directional/Punctual/Spot Shadow Classic、Quality RTGI Classic（首发 raw + 开启多弹射的 resolved 光照）。
   - 每个 raw 文件记录文件名与字节长度，生成 `ClassicBaseline.sha256`（采用整文件原始字节哈希——对比目标就是逐字节相同，因此不做行尾归一）。基线与改造后测试的 `ControlInputs.sha256`（场景、相机参数、测试脚本哈希）必须一致。
2. **改造后采集**：同方法导出 Classic 各通道 raw。
3. **判据**：
   - 对应通道所有 `.raw` 文件**逐字节相等**（比对工具退出码 0、差异字节数 0；`BN-B2` 唯一的 Classic 画质判据就是字节差为 0）。
   - 若某通道因现有 `RRBranchTests` 不支持直接读回 Classic 中间缓冲而无法自动导出，则在测试侧通过命令缓冲对既有方向缓冲 RenderGraph 输出句柄做只读 readback 补齐（不改生产采样值、不改白名单外的生产 Shader）；确实无法补齐的通道标为“证据不足、记待核对”，不得用“公式看起来一样”替代放行。

#### 5.2.4 `BN-B3`（RR/noisy 采样质量与蓝谱门）

在受控 Lit 平面（沿用 B7 夹具口径）采集 noisy/RR 采样臂 33 帧方向 raw，测量脚本复用/适配 `Measure-B7Pair.py`、`Measure-B7Shadow.py`、`Measure-B7Raygen.py` 的统计口径：

1. **时间与空间非重复（硬判据）**：
   - 33 个连续相机帧的方向图独立二进制图数 = **33/33**，lag 8 / 16 / 32 整图相同对数 = **0 / 0 / 0**（RTR、RTGI、方向光/点光/聚光阴影、AO、RTSSS 首步均测）。
   - 同帧横向/纵向平移 128 像素的逐像素重复对占比 `< 0.01%`（即 `< 108` 对 / `1,081,344` 对；用于区分旧 BND 的 100% 模板平铺重复，实测值如实写入 Run Summary）。注意：BND 内部 `pixelCoord & 127` 本身意味着严格同一 `sampleIndex`/`dim` 下 x 与 x+128 单帧同值；若未来 `BN-EXT-01` 或实测发现 128 网格可见性，才在采样器内部引入打散，不在本轮硬塞白噪声哈希破坏 BND 空间蓝谱。
2. **时间/跨效果相关性（硬判据上限 + 实测记录）**：
   - 首帧与后续帧 `1/w`（或方向标量）最大绝对 Pearson `< 0.05`；同帧跨效果配对（RTR 方向 vs RTGI 方向标量、RTAO vs RTSSS 首步随机标量）最大绝对 Pearson `< 0.05`。
   - 阈值依据：样本量 `65,536` 像素下独立白噪声 Pearson 标准误约 `0.0039`，`0.05` 约为 12σ 上限，且为 PCG 历史观测（`0.008–0.022`）留出约一倍裕度。实测值全部写入 Run Summary（不以阈值内通过抹掉原始数值）。
3. **屏幕空间蓝谱验证（`BN-SAMPLER-01` 目标专属验证，硬判据）**：用 Python 对同一帧的采样标量（如 `dim0` 输出）或均匀辐射面的误差场计算：
   - **相邻像素协方差** `Cov(e_p, e_{p+x̂}) < 0`（检验屏幕空间误差负相关，区分白噪声 0 与蓝噪声负值）；
   - **2×2 与 4×4 块方差比** `ρ(k) = Var(块均值_k) / (Var(单像素)/k²)` 显著小于 1（判据：`k=2` 时 `ρ(2) < 0.95`）；
   - 2D FFT 径向平均功率谱曲线存档（PNG + 数据 JSON），低频段功率低于同均值同方差的白噪声理论平坦基线。若上述任一项显示误差场退化为白噪声（如 `Cov ≈ 0`），判为 `BN-B3` FAIL，重新审查维度 lane 与索引相位，不得改为只看 Pearson 放行。
4. Classic 对照复核：同批测得的 Classic 采样重复周期仍维持原有 8 相位特征（侧面印证 Classic 未被误改为新索引）。

#### 5.2.5 `BN-B4`（真实 GPU RR evaluate 与画质/性能实跑门）

目的：验证换成 BND 蓝噪声输入后，真实 Streamline DLSS-RR 求值能持续激活、不引入新的画面伪影或性能回退。**本门未实跑前，任务整体不得标记为“已验收”**。

1. **环境与场景夹具（缺一不可，防 Classic 假激活）**：
   - RTX GPU + D3D12 + 正式授权 Streamline SDK 环境（满足 `C-ENV-01`/`C-DEP-01`；日志与记录脱敏）。
   - **HitDistance 生产者**：场景中必须有生效的反射 Volume 将 Tracing 切到 `RayTracing`（运行期注入全局 Volume，避免编辑期预置 Volume 在 Play 后未生效），使 `HitDistance` 位进入生产者掩码，不出现 `RR coverage rejected: Missing RR producers`。
   - **资产与相机开关**：使用克隆的 HDRP 管线资产开启 `supportRayTracing`、`supportMotionVectors`、`supportSSR`、`supportSSRTransparent`（避免资产能力净化相机 FrameSettings 的 SSR 位），相机开启 RayTracing / SSR / Opaque Objects；SSGI 不得处于会把相机整路回退 Classic 的 ScreenSpace 历史颜色路径。
2. **真实 RR 激活判据（不能只看 UI 开关或单帧截图）**：
   - 运行期路由与原生会话状态联合确认：相机实际路由为 `RayReconstruction`、原生 lease/fence/end_user_execution 状态表明 RR feature 在本帧真实求值，且 `RequestedMode` 与会话状态一致（排除“面板显示 RR 但实际回退 Classic”的情况）。
   - 连续运行至少 1,000 帧：无崩溃/访问违例（无 `0xc0000005`）、无持续 admission 拒绝、无 native 会话意外隔离。
3. **Classic ↔ RR 热切换与 Classic 恢复**：运行中切换 Classic → RR → Classic → RR 各至少 2 轮；每次切回 Classic 后采样索引恢复 Classic 值，切回 RR 后恢复全帧计数索引；切换过程无 `rrSampleFrame` 旧 uniform 残留状态导致的错帧（因新 uniform 每次 dispatch 显式绑定，此项由实跑日志与画面确认）。
4. **画质 A/B 观测（与 PCG3D 基线 `2ac5695` 对比）**：
   - 在固定机位（静态）与固定路径相机运动（动态）两组条件下，对比 `2ac5695`（PCG3D 输入）与改造后（BND 输入）的 RR 输出：固定曝光（避免自动曝光栅栏主线程同步等待污染观测）、关闭抓帧工具与 RR Present 观测桥互斥冲突（抓帧窗口分开采集）。
   - 留档内容：成对截图、短视频/序列帧（存入外置证据目录）、逐帧或滑动窗口画质/闪烁指标（如 PSNR/SSIM 与相邻帧 Luma 差分闪烁能量）。本项指标**记录观测并做主观伪影对比报告**（重点观察是否出现蓝噪声网格/条纹、残影拖尾或噪点斑块；判 FAIL 的硬条件为出现可复算的持续结构性条纹/网格伪影或闪烁指标相对基线退化超过 Owner 在 B4 执行前确认的冻结阈值——**阈值未在执行前冻结前，画质对比结果一律记为“观测/待核对”，不预先宣称画质签收**）。
5. **性能观测**：固定曝光、确认 MaxInFlight 窗口未撞满主线程等待（或以 Nsight Graphics 抓帧中的光追 pass 与 NGX evaluate GPU 耗时为准），对比 `2ac5695` 与 BND 版本方向生成 pass GPU 耗时与端到端 RR 帧时间。BND 每 `float2` 多 6 次纹理读取，若方向生成 pass GPU 耗时增幅导致整帧时间回退超出基线波动范围，如实记录为性能观测结论供 Owner 决策是否触发 `BN-EXT-01`（例如纯 ALU 蓝噪或 STBN），不隐瞒。

### 5.3 当前阻塞项与下一轮 Goal（交接摘要，非契约重定义）

- **当前阻塞项（P0/P1）**：
  - **P0（实施前置）**：本任务设计文档提交后代码尚未改动；`BN-T-01`..`BN-T-04` 未实施。
  - **P0（验收环境前提）**：`BN-B2` 需要 `2ac5695` 基线的 Classic raw 读回，必须在改代码前先从基线采集并封存（或在独立 worktree 补基线）；`BN-B3` 的 Explicit GPU 采样测试要求 D3D12 Sponza PlayMode 与 `GLX_RR_TEST_DUMP_DIR`；`BN-B4` 需要满足 HitDistance Volume 与资产四开关夹具的真实 D3D12 RR 环境。
  - **P1（待核对观测）**：BND 8-bit 量化与 `sampleDimension & 7` 残差在 Quality RTGI / RTSSS lane 上是否与 PCG 一样保持低跨效果 Pearson（须由 `BN-B3` 实测，当前标记为“待核对”而非失败）；BND 纹理读取在强制全分辨率下的方向生成 pass 增量成本（须由 `BN-B4` 帧时间/Nsight 观测，当前标记为“待核对”）。
- **下一轮 Goal**：以本文与代码基线 `2ac5695` 为起点，按 `BN-T-01`..`BN-T-06` 实施消费者无感知的 BND 采样器统一（删除 PCG3D 与 Quality bit-31 打包、Shader 零模式分支、索引策略上移 C#），先按 `BN-B2` 采集 `2ac5695` Classic 基线 raw 再改代码，依次跑通 `BN-B0`..`BN-B3` 全部硬判据并执行 `BN-B4` 真实 RR 实跑；全部门达成且工作区无污染后按代码/测试一笔提交（未验收部分按三态口径如实保留）。

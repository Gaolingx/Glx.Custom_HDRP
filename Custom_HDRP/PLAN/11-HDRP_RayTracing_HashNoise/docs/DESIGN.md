# 11 · HDRP 光线追踪 HashNoise 采样（RTXPT 路线）— 设计契约

- 文档状态：本文件为 `11-HDRP_RayTracing_HashNoise` 任务的**唯一生效设计契约**。本文提交入库后即冻结，后续实施与验收阶段只读引用，不再修改本文（见 `HN-GOV-01`）。
- 仓库与起点：仓库 `E:\GitHub\Glx.Custom_HDRP`，分支 `main`。文档前置起点为 `main` 已入库提交 `0bbc727`（`docs(blue-noise): record B0-B4 validation evidence and gate summaries`）；`0bbc727` 的生产代码内容与 `9b593b2`（纯 BND 方向采样实现）完全一致，Classic 采样输出等价于 `2ac5695`。下一轮实施起点为本文件入库后的新 docs commit（提交后以 `git rev-parse HEAD` 为准）。
- 工程与工具链：Unity `2022.3.62f1`（`D:/Program Files/Unity/Hub/Editor/2022.3.62f1/Editor/Unity.exe`）；Unity 工程 `Custom_HDRP`；内嵌 HDRP `14.0.12`（物理路径 `Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/`，下文简称 `<HDRP>`；`AssetDatabase.LoadAssetAtPath` 必须使用逻辑包路径 `Packages/com.unity.render-pipelines.high-definition/...`，不得带 `@14.0.12`）；Windows x64；DLSS-RR 正式 evaluate 走 D3D12 DXR + Streamline。
- 上游与参考只读声明：
  - `PLAN/02-DLSS_RR-Integration/**`、`PLAN/03-DLSS_SR-Integration/**`、`PLAN/10-HDRP_RayTracing_BlueNoise/**`（含 `10` 的 `docs/chat` 与 `validation/` 全部文件）均**只读冻结**，本任务永不修改。
  - 外部参考仓库 `E:\GitHub\RTXPT`（NVIDIA RTXPT v1.9.0，本地 HEAD `303b408`）只读参考，永不修改、不在本仓库内复制其带 NVIDIA 许可证头的源文件块；本契约给出按公开算法（Wellons hash、Burley 2020 nested uniform Owen scramble、标准 Sobol `(0,2)` 方向数、Laine–Karras 型置换）独立编写的 HLSL 与精确常量。RTXPT 许可证（`LICENSE.txt`）的修改/再分发条款不适用于独立算法重写；若后续确需直接拷贝 RTXPT 源码片段，须另行取得 Owner 授权并附带许可证要求声明。
  - 历史证据（`E:/DLSSRR-Evidence/BN-*` 与 `PLAN/10/.../validation/`）为当时事实快照，只读不回改；本任务所有新证据写入 `E:/DLSSRR-Evidence/HN-*`（外置大文件与原始读回）与 `Custom_HDRP/PLAN/11-HDRP_RayTracing_HashNoise/validation/`（入库摘要、XML、JSON/PNG）。

---

## 0. 治理、优先级与契约索引

### `HN-GOV-01`（契约唯一性、冻结纪律与上游只读）

1. 凡以 `HN-` 开头的契约，只允许在本文定义一次。后续任务书、代码注释摘要、验证 Summary、Barrier Summary、子代理提示只能按 ID 引用 `HN-*`，不得把公式或阈值另写一份当作第二定义；发生不一致时以本文为准。
2. 本文入库后视为只读契约。实施阶段不得为了让代码“看起来对齐”而改本文阈值或公式；若实施中发现契约本身有错误或不可执行处，必须停下并向 Owner 说明，取得明确授权后才可修订本文并单独提交 docs。
3. `PLAN/02/**`、`PLAN/03/**`、`PLAN/10/**` 全部只读。代码与测试改动与文档/验证证据分开提交；任何提交都精确 `git add` 白名单文件，禁止 `git add -A` / `git add .`，禁止 push。

### `HN-PRIO-01`（与上游及 PLAN/10 的关系）

1. **继续遵守的上游原则（只引用、不重定义）**：
   - 02 DESIGN `C-MODE-01`（Classic 列行为保持原样、RR active 旁路规则）、`C-JIT-01`（AA 像素投影抖动唯一生成者与 Halton jitter 规则）、`C-ENV-01` / `C-DEP-01`（D3D12/Streamline 运行约束）、`C-FAIL-01`（RR 失败回退语义）。
   - 02 DESIGN §5.4《采样/噪声审查》原则：不给 RR 输入叠加全屏 dither、不把方向采样随机数与相机投影 jitter 混算。
   - RR active 时 RTR/RTGI/AO 强制全分辨率并跳过对应 HDRP 降噪器的门控真值表本任务不改。
2. **被本文取代的 `10` 方案选型**：
   - `10` 的 `BN-SAMPLER-01`（Classic 与 RR 统一调用纯 `GetBNDSequenceSample` 的 `SampleRayDirectionBND`）与 `BN-LANE-01`（BND Owen 列 `64/66/68/70/72/128` lane 分配）在 **RR/noisy 方向采样路径**被本文 `HN-SAMPLER-01` + `HN-IDX-01` + `HN-STREAM-01` 取代。
   - `10` 在 Classic 路径上的实现（`SampleRayDirectionBND` 纯 BND 调用 + 原 Classic `IndexBase` 公式）被本文作为 **Classic 不变基线** 保留；`SampleRayDirectionBND` 与 `GetBNDSequenceSample` 函数体一字不改。
3. **历史事实继承**：`10` 的结论（`BN-B0` 通过、`BN-B1` 25/25 通过、`BN-B2` 字面全量 raw 字节判据 FAIL、`BN-B3` FAIL、`BN-B4` 证据不足记待核对且实跑子项达标）原样保留在 `10/validation/`，本任务不重跑 `BN-*` 命名、不回写 `10` 结论。

### 本文件契约索引

| 契约 ID | 名称 | 定义章节 | 核心约束 |
|---|---|---|---|
| `HN-GOV-01` | 契约唯一性与冻结纪律 | §0 | `HN-*` 单定义点；本文提交后只读；02/03/10 PLAN 只读 |
| `HN-PRIO-01` | 上游契约与 PLAN/10 关系 | §0 | 保留 Classic BND 不变量；RR 方向采样改 HashNoise |
| `HN-SCOPE-01` | 改造范围、文件白名单与非目标 | §3.1 | 9 Shader 白名单、7 运行时 C#、3 测试 C#；不改全局帧号/面光/稀疏子采样 |
| `HN-SAMPLER-01` | HashNoise 采样核与纯算术公式 | §3.2 | LD（Owen-Sobol dim0/1，逐像素 scramble 种子）+ White 哈希链；纯 ALU 零纹理采样 |
| `HN-MODE-01` | 统一入口与 Classic 透传不变量 | §3.3 | 统一 `SampleRayDirection`；`Mode=0` 原样调用 `SampleRayDirectionBND`；分支只在共享函数内 |
| `HN-IDX-01` | C# 索引/模式/种子下发与绑定时机 | §3.4 | `IndexBase` 沿用现有公式（RR 为 `F & 0x7fffffff`）；`DimBase` 恒 `0`；新增 `Mode`/`EffectSeed` |
| `HN-STREAM-01` | RR 模式（LD/White）与流种子分配表 | §3.5 | 固定 lane `EffectSeed`；Point/Spot 按光源序号分块偏移；固定维度不随光源改变语义 |
| `HN-CLASSIC-01` | Classic 采样不变与 8 相位保持 | §3.6 | Classic `Mode=0`、`DimBase=0`、payload 掩码不变；采样/信号缓冲逐字节相等 |
| `HN-SUBSAMPLE-01` | 稀疏子采样图案边界（本轮不启用） | §3.7 | 明确本轮不引入 RTXPT zero-radiance 稀疏像素子采样；保留为后续独立任务候选 |
| `HN-BAR-01` | 验证屏障 `HN-B0`..`HN-B4` 与证据规范 | §5 | B0 编译静态 → B1 定向回归 → B2 Classic 等价 → B3 采样质量 → B4 真实 RR 实跑 |

---

## 1. 现状与前置验证事实

### 1.1 当前 `main`（`0bbc727`，代码同 `9b593b2`）的采样结构

`10` 已完成并入库存储的实现：
- `<HDRP>/Runtime/RenderPipeline/Raytracing/Shaders/RaytracingSampling.hlsl`：
  - 保留 HDRP 原生 `GetBNDSequenceSample`（`pixelCoord & 127`、`sampleIndex & 255`、`sampleDimension & 255`，3 张 BND 纹理读取）；
  - 保留纯封装 `SampleRayDirectionBND(uint2 pixel, uint sampleIndex, uint dimension)`，单行 `return float2(GetBNDSequenceSample(pixel, sampleIndex, dimension), GetBNDSequenceSample(pixel, sampleIndex, dimension + 1u));`；
  - 声明 `int _RayDirectionSampleIndexBase; int _RayDirectionSampleDimBase;`；
  - PCG3D `RRDirectionSample`、`PackRRQualityGISample`、`_RR*SampleFrame` 等旧 RR 专用符号已在 `10` 全部删除，不得恢复或同名复活。
- 9 个目标 Shader 文件当前方向采样全部调用 `SampleRayDirectionBND`，调用点不含 `if (_RR...)` 模式分支；Quality RTGI 首发写 payload 为 `rayIntersection.sampleIndex = sampleIdx & 255u;`（`RayTracingIndirectDiffuse.hlsl:164`），递归透传 `reflectedIntersection.sampleIndex = rayIntersection.sampleIndex;`（`ShaderPassRaytracingIndirect.hlsl:75`）。
- 7 个运行时 C# 已集中使用 `IndexBase`/`DimBase`（`s_DirectionSampleIndexBase` / `s_DirectionSampleDimBase` 仅在 `HDRenderPipeline.RaytracingReflection.cs:102-103` 声明一次，所有 `HDRenderPipeline` partial 共享），RR 时 `IndexBase` 已为 `(int)(hdCamera.GetCameraFrameCount() & 0x7fffffff)`，RR `DimBase` 分别为 `64/66/68/70/72/128`（阴影/SSS 在循环内以局部 `dimBase` 或三元式绑定）；Classic `DimBase` 全部为 `0`。

### 1.2 `10` 验收暴露的事实与本任务的直接教训

来源：`PLAN/10-HDRP_RayTracing_BlueNoise/validation/BarrierSummary.md`、`RunSummary.md` 及 `E:/DLSSRR-Evidence/BN-*` 密封证据（均为只读事实）：

1. **Classic 采样本身没变**：`BN-B2` 的 22 个缓冲组 × 33 帧 = **726 个 `.raw`**（不是早期 Summary 误写的 736 个 `.raw`；726 `.raw` + 10 manifest = 736 个文件）中，528 个采样/方向信号缓冲 **528/528 逐字节相等**；差异只在 198 个光照 `raw0/resolved0`。
2. **GPU 光照浮点非确定性**：全量 binary16 ULP 直方图（162 个差异文件对比）显示 `baseline vs BND`、`baseline vs baselineRepeat`、`BND vs BNDRepeat` 三组分布几乎一致：99.62%–99.65% 差异字为 **1 ULP**，最大 4 ULP，加权平均绝对差约 `3.54–3.55e-5`。`2ac5695` 基线自比也只有 67/198 光照文件逐字节相等。因此新契约 `HN-B2` **不再采用“光照也逐字节相等”的不可达判据**，改为“采样信号缓冲 100% 字节相等 + 光照缓冲与基线自比包络同量级”。
3. **BND 用于 RR 的相关性失败**：B3 实测方向光阴影/RTGI/RTR 时间最大绝对 Pearson 达 `0.919/0.949/0.970`（PCG 基线 ~`0.008–0.013`），RTGI 与方向光阴影 x128/y128 平铺精确重复 `100%`。仿真证明根因是 `sampleIndex ^ ranking(pixel)` 后所有 255 个 XOR delta 的 1D 列 `|rho|` 均 ≥0.498，任何标量 `IndexBase` 步长都无法修复；且 `pixelCoord & 127` 天然 128 平铺。此外原始 `dim0` 蓝谱对列号敏感（dim64/66/72 低频或 rho2 未全过），奇数列 1D 边际偏红。
4. **RTSSS 测试夹具全零缺陷**：B3 `RTSSS cb0` unique=1、Pearson/蓝谱不可测，PCG 基线同样全零，原因是 256×256 裁剪区内无 SSS stencil 像素。`11` 在测试侧补齐 SSS 材质几何夹具。
5. **`_RaytracingFrameIndex` 禁止改全局值**：它由 `HDRaytracingManager.RayTracingFrameIndex` 固定为 `GetCameraFrameCount() % 8` 并写入 `ShaderVariablesGlobal`，被半分辨率 `ComputeSourceCoordinates`、RayBinning、Reflection Filter/Denoiser 等消费。HashNoise 需要的**长周期帧号由 C# `hdCamera.GetCameraFrameCount() & 0x7fffffff` 下发**，绝不改全局 `_RaytracingFrameIndex`。

### 1.3 RTXPT 采样方案核查（只读源码事实）

对 `E:\GitHub\RTXPT`（v1.9.0）核查结论：
- **明确放弃蓝噪声**：`Rtxpt/Shaders/PathTracer/Utils/SampleGenerators.hlsli:114` 用 `#if 0 // leaving in for now, but scheduled to be deleted - blue noise does not play well with DLSS-RR` 包住全部 STBN/STF 蓝噪声函数；`PathTracerSurfaceBridgeDonut.hlsli:316` 的蓝噪声分支亦 `#if 0`。该注释自 1.7.0（2025-10-22，commit `5a3f98b`）引入。
- **无状态哈希 + 逐像素 scramble 种子 + 效果盐**：`StatelessSampleGenerators.hlsli` 中 `SampleGeneratorVertexBase` 以 `(pixelCoord, vertexIndex)` 哈希生成 `m_baseHash`，与 `SampleGeneratorEffectSeed`（`ScatterBSDF=1`、`NextEventEstimation=2` 等）哈希合并；`SampleSequenceGenerator::Generate` 用逐像素种子做 `bhos_owen_scramble(activeIndex, shuffle_seed)`，dim0 取 `reversebits`、dim1 取 Sobol、再以 `dim_seed` 做外层 Owen scramble，输出 `(bits >> 8) / float(1 << 24)`（24-bit 精度、32-bit 索引）；`UniformSampleSequenceGenerator` 则以像素/效果/样本索引哈希为种子做哈希链（白噪声）。
- **LD 与 White 的实际分工**：`PathTracerHandleHit.hlsli:188-193` 只在 `diffuseBounces < DisableLowDiscrepancySamplingAfterDiffuseBounceCount(=1)` 时 BSDF 采样用 LD（`EnableLDSamplerForBSDF = true`），其余 BSDF 弹射、NEE 选光（`PathTracerNEE.hlsli:350-356` 注释称准随机选光候选不值得成本）与 Russian roulette 均走哈希白噪声。长周期样本索引 `m_sampleIndex = m_frameIndex % 8192`（`Sample.cpp:2185`）。
- **稀疏子采样图案（sub-1spp）**：默认 `RealtimeSubSamplingMode = 1`（3/4 像素/帧）、`SobolBlock` 8×8 块 Owen-scrambled Sobol `(0,2)` 4 帧循环（`SubSampling.h:143-161`），未追踪像素输出 **zero noisy radiance**，已追踪像素 throughput 乘 `1/rate`（`PathTracerSample.hlsl:80`、`SubSampling.h:14-17`）。
- **相机 jitter**：默认 Halton，相位数 `max(32, ceil(8 * output/render area))`（按 DLSS-RR guide 3.6），另有极小 `DLSSRRMicroJitter`；DLSS-RR 下默认禁用 ReSTIR DI/GI。

### 1.4 本契约算法离线预验证（冻结阈值依据，非运行验收结论）

编写 `11` 契约前，用 Python 严格按 uint32 环绕语义实现了 §3.2 拟定的精确公式（`HNHash32`、`HNHashCombine`、`HNOwenHash`、`HNOwenScramble`、`HNSobolDim1`、`SampleRayDirectionHashLD/White` 及 `stream = HNHashCombine(EffectSeed, dimension)`），在 256×256（65,536 像素）上按 §3.5 的 lane 分配（LD：RTR/RTGI/AO/QGI；White：阴影/RTSSS）预跑 33 帧（`F=16..48`），以余弦半球方向 `.x` 代理 `dir.x` 测量：

| 预验证 lane | 33 帧 unique | x128 / y128 精确重复对（各 32,768 对） | 时间有符号 Pearson 最大 / 最小（lag 1..32） | 32 帧时间均值方差比 | 空间相邻像素 `rho_x` |
|---|---:|---:|---:|---:|---:|
| RTR（LD） | 33 | 0 / 0（0%） | +0.0046 / -0.3313 | 0.0378 | +0.0028 |
| RTGI（LD） | 33 | 0 / 0 | +0.0060 / -0.3299 | 0.0376 | +0.0004 |
| AO（LD） | 33 | 0 / 0 | +0.0056 / -0.3342 | 0.0376 | -0.0022 |
| Quality GI（LD） | 33 | 0 / 0 | +0.0060 / -0.3330 | 0.0379 | -0.0045 |
| DirShadow（White） | 33 | 0 / 0 | +0.0045 / -0.0098 | 1.0048 | -0.0002 |
| RTSSS dir（White） | 33 | 0 / 0 | +0.0068 / -0.0067 | 1.0054 | +0.0088 |
| RTSSS 距离/通道（White） | — | — | — | 0.9980 | -0.0014 |

跨效果预验证：RTR vs RTGI `-0.0008`、AO vs RTSSS `+0.0057`、RTGI vs QGI `-0.0103`、DirShadow vs RTGI `+0.0008`。

**两条关键数学结论（写入设计依据）**：
1. **裸相邻 Sobol 索引的强反相关不能用 `|Pearson|` 绝对值判死刑**：若直接把 `sampleIndex = F`（步长 1）送入逐像素 Owen-Sobol 1D dim0，相邻索引因嵌套均匀置乱落在同一二分位对，会产生 lag1 约 **-0.75** 的标量反相关；但映射到 2D 方向 `.x` 后时间有符号 `rho` 最大仅 `+0.006`（正相关近零，min 约 `-0.33`），且 32 帧时间均值方差比只有 **0.038**（白噪声理论为 `1.0`）——反相关残差在时域累积中相互抵消，收敛远快于白噪声。相反，若对 `sampleIndex` 先做 `hash32` 或奇数大步长预混来消除负相关，仿真显示单像素积分 RMSE 会退化到与白噪声完全一致（N=16：0.1006 vs 白噪声 0.102，而原始 LD 为 0.00855）。因此本契约：
   - **LD 内禁止对 `sampleIndex` 做 hash/奇数乘预混、禁止 `&255` 截断**（直接传完整 `sampleIndex`）；
   - 时间相关性原则采用 **正相关上限 + 保留有益负相关（不惩罚 `min rho`）**；离线纯采样仿真用时间均值方差比检验积分收敛，运行时场景缓冲的冻结硬判据统一按 §5.2.4 的逐像素时间去均值自相关 `R(k)` 执行。
   - 注：§1.4 表中的“时间均值方差比”是纯随机数/方向代理序列在均匀映射下的离线仿真指标；真实场景光照缓冲存在固定空间底图方差，因此 `HN-B3` 运行时场景缓冲的时间判据统一采用 §5.2.4 定义的逐像素时间去均值自相关 `R(k)`（该指标在历史 PCG/BND 封存数据上已完成分离度标定）。
2. **空间白噪声是主动选择而非缺陷**：RTXPT 路线放弃了屏幕空间蓝谱，故本任务 **取消 BND 的 `Cov<0`、`rho(2)<0.95`、低频低于白噪三条蓝谱硬判据**，改为空间白噪声平坦性检查（方差非零、相邻像素相关近零、2D 径向功率谱存档观测）。

---

## 2. 目标与非目标概述

**目标**：为 RR/noisy 方向采样提供与 RTXPT 同原理、纯 ALU、零 BND 纹理读取的采样核——逐像素独立哈希 scramble 种子 + 长周期 `sampleIndex`（2^31 帧周期）驱动低差异 Owen-Sobol 对或白哈希链 + 按效果/光源分离的独立 stream 盐；消除 8 帧周期、256 帧截断、128×128 空间平铺和跨效果撞样本。Classic 采样路径保持 `10` 的纯 BND 行为不变，作为随时可切换的回退基线。shader 内模式判断集中到一个共享入口函数，消费端 shader 不写本地模式分支。

**非目标**：
- 不要求 HashNoise 保持屏幕空间蓝谱；不为 HashNoise 设置蓝谱硬阈值。
- 不引入新纹理资产、不改 BND 三张纹理内容或导入设置。
- 不引入稀疏像素子采样（`HN-SUBSAMPLE-01`），不改变 radiance 输出权重或把部分像素写零。
- 不改 AA 相机投影 jitter（沿用 `C-JIT-01` 的 Halton），不改 `HitDistance`、运动矢量、guides、DLSS-RR 宿主或 Streamline 接入代码。

---

## 3. 契约定义

### 3.1 `HN-SCOPE-01`（改造范围、文件白名单与非目标）

**允许修改的 Shader / HLSL 文件（9 个路径均相对 `<HDRP>/Runtime/`，其中第 9 个预期零 diff，仅作允许项）**：

1. `RenderPipeline/Raytracing/Shaders/RaytracingSampling.hlsl`
2. `RenderPipeline/Raytracing/Shaders/Reflections/RaytracingReflections.compute`
3. `RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RaytracingIndirectDiffuse.compute`
4. `RenderPipeline/Raytracing/Shaders/Shadows/RaytracingShadow.compute`
5. `RenderPipeline/Raytracing/Shaders/RaytracingAmbientOcclusion.raytrace`
6. `RenderPipeline/Raytracing/Shaders/SubSurface.hlsl`
7. `RenderPipeline/Raytracing/Shaders/RayTracingSubSurface.raytrace`（仅当编译/绑定确实需要时改；`ScatteringWalk` 在 `SubSurface.hlsl` 内，通常零 diff）
8. `RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RayTracingIndirectDiffuse.hlsl`
9. `RenderPipeline/ShaderPass/ShaderPassRaytracingIndirect.hlsl`

**允许修改的运行时 C# 文件（7 个，路径均相对 `<HDRP>/Runtime/`）**：

1. `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingReflection.cs`（声明共享的 4 个 PropertyToID；`DirGenRTR` 的 passData 字段、赋值与绑定）
2. `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingIndirectDiffuse.cs`（`DirGenRTGI` 与 `TraceQualityRTGI` 的 passData 字段、赋值、绑定与探针记录）
3. `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingAmbientOcclusion.cs`（`TraceAO` 的 passData 字段、赋值与绑定）
4. `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingSubsurfaceScattering.cs`（`TraceRTSSS` 循环内局部 `dimBase`/`mode`/`effectSeed` 与绑定）
5. `Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsDirectional.cs`（循环内局部值与绑定、探针记录）
6. `Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsPunctual.cs`（循环内局部值与绑定、探针记录）
7. `RenderPipeline/RR/RRBranchProbe.cs`（仅新增两个 `internal int` 探针字段 `directionSampleMode`、`qualityDirectionSampleMode`）

**允许修改/新增的测试文件**：

- `<HDRP>/Tests/Runtime/RayTracingRR/WP-B/RRCallsiteTests.cs`（预授权白名单）
- `<HDRP>/Tests/Runtime/RayTracingRR/WP-B/RRBranchTests.cs`（预授权白名单：更新 `MeasureFreshNoisyShadow` 中的探针断言与 `CaptureBN` 的 SSS 夹具；其余 `CaptureBN` 采集步数、裁剪与文件命名逻辑不改）
- `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Tests/PlayMode/WP-G/ProductionGuideCaptureTests.cs`（预授权白名单：仅更新第 2410–2411 行附近及第 2480 行日志的 Quality `dimBase`/`mode` 断言，改为 `dimBase == 0`、`sampleIndexBase` 仍等于原公式、mode 为 `noisy ? 1 : 0`；跨程序集不可直接访问的内部新探针字段若因可见性受限可用现有反射辅助读取）
- `Custom_HDRP/PLAN/11-HDRP_RayTracing_HashNoise/validation/**`（新增证据与工具脚本）
- 实施脚本在插件 Editor 目录临时暂存的驱动探针 `.cs` 与其 `.meta`：仅允许在 `Run-*` 包装脚本控制下**运行期间临时存在，退出前必须删除**（与 `10` 的 `BNB4LiveDriver`/`BNB0ComputeCompileProbe` 相同纪律），不得留在最终 `git status` 中。

**非目标（严禁触碰）**：
- `GetBNDSequenceSample` 函数体与 `SampleRayDirectionBND` 函数体（逐字节保持 `0bbc727` 原样）；BND 三张纹理资产与 `.meta`。
- `HDRaytracingManager.RayTracingFrameIndex`、全局 `_RaytracingFrameIndex` 的值与注释、`ShaderVariablesGlobal` / `ShaderVariablesRaytracing` 常量缓冲布局、`RayIntersection` payload 结构体字段与偏移。
- `RaytracingShadow.compute` 的 `RaytracingAreaShadowPrepass` 与 `RaytracingAreaShadowNewSample` 两个面光 kernel 及其 C# 路径；Quality RTR `RaytracingReflections.raytrace`；SSGI、GTAO、Contact Shadows、非 RT SSR accumulation 采样。
- RR preflight、全分辨率强制路由、`Denoise*` 旁路开关、`IsDLSSRREnabled()` 判定、`RRBranchProbe` 既有 readback 回调与计数逻辑。
- `PLAN/02/**`、`PLAN/03/**`、`PLAN/10/**`、`E:/GitHub/RTXPT/**`。
- 受保护资产（无论跑前是否干净均按原始字节备份核对）：
  1. `Custom_HDRP/Assets/Art/ClassicSponza/HDRPDefaultResources/DefaultSettingsVolumeProfile.asset`
  2. `Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2.unity`
  3. `Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2/Scene Settings Profile - Day.asset`
  4. `Custom_HDRP/Assets/Art/ClassicSponza/Settings/HDRP/HDRP High Fidelity.asset`
  5. `Custom_HDRP/ProjectSettings/GraphicsSettings.asset`
  6. `Custom_HDRP/ProjectSettings/QualitySettings.asset`
  以及额外哈希监控 `Custom_HDRP/ProjectSettings/ProjectSettings.asset`。已知编辑器自动改写项 `Custom_HDRP/ProjectSettings/EditorSettings.asset` 每次 Unity 退出后核对，若仅被编辑器自动改写则恢复 `HEAD` 字节。

### 3.2 `HN-SAMPLER-01`（HashNoise 采样核与纯算术公式）

在 `RaytracingSampling.hlsl` 中新增以下纯 ALU 函数与 uniform。**HashNoise 路径禁止读取任何纹理（包括 `_OwenScrambledTexture`、`_RankingTileXSPP`、`_ScramblingTileXSPP`）**；`SampleRayDirectionBND` 与 `GetBNDSequenceSample` 原函数体保持不变。

uniform 声明（与既有两行放在一起）：
```hlsl
int _RayDirectionSampleIndexBase;
int _RayDirectionSampleDimBase;
int _RayDirectionSampleMode;
int _RayDirectionSampleEffectSeed;
```

1. **基础哈希与置换（纯 ALU，无分支）**：
   - `uint HNHash32(uint x)`（Chris Wellons triple32，32-bit uint 自然回绕）：
     ```hlsl
     uint HNHash32(uint x)
     {
         x ^= x >> 16;
         x *= 0x21f0aaadu;
         x ^= x >> 15;
         x *= 0xf35a2d97u;
         x ^= x >> 15;
         return x;
     }
     ```
   - `uint HNHashCombine(uint seed, uint value)`：
     `return seed ^ (HNHash32(value) + 0x9e3779b9u + (seed << 6) + (seed >> 2));`（函数体单行 `return`）。
   - `uint HNOwenHash(uint x, uint seed)`（改进 Laine–Karras 型嵌套置乱哈希）：
     ```hlsl
     uint HNOwenHash(uint x, uint seed)
     {
         x ^= x * 0x3d20adeau;
         x += seed;
         x *= (seed >> 16) | 1u;
         x ^= x * 0x05526c56u;
         x ^= x * 0x53a22864u;
         return x;
     }
     ```
   - `uint HNOwenScramble(uint x, uint seed)`：
     `return reversebits(HNOwenHash(reversebits(x), seed));`（函数体单行 `return`，`reversebits` 为 HLSL 内建）。

2. **Sobol 第二维（维序号 1，标准 base-2 Sobol `(0,2)` 方向数）**：
   ```hlsl
   static const uint HN_SOBOL_D1[32] =
   {
       0x80000000u, 0xc0000000u, 0xa0000000u, 0xf0000000u,
       0x88000000u, 0xcc000000u, 0xaa000000u, 0xff000000u,
       0x80800000u, 0xc0c00000u, 0xa0a00000u, 0xf0f00000u,
       0x88880000u, 0xcccc0000u, 0xaaaa0000u, 0xffff0000u,
       0x80008000u, 0xc000c000u, 0xa000a000u, 0xf000f000u,
       0x88008800u, 0xcc00cc00u, 0xaa00aa00u, 0xff00ff00u,
       0x80808080u, 0xc0c0c0c0u, 0xa0a0a0a0u, 0xf0f0f0f0u,
       0x88888888u, 0xccccccccu, 0xaaaaaaaau, 0xffffffffu,
   };

   uint HNSobolDim1(uint index)
   {
       uint result = 0u;
       [unroll] for (uint bit = 0u; bit < 32u; ++bit)
           result ^= ((index >> bit) & 1u) * HN_SOBOL_D1[bit];
       return result;
   }
   ```
   要求 D3D11（FXC）与 D3D12（DXC）导入编译均无警告；若本地数组索引在 FXC 触发任何警告，允许改为文件作用域 `static const` 加显式移位展开的等价常量写法，但 32 个方向数与 XOR 计算结果不得改变。

3. **24-bit 浮点映射**：`float HNBitsToFloat(uint bits)`，单行 `return float(bits >> 8) * (1.0 / 16777216.0);`。严格落在 `[0, 1)`，不会输出 `1.0`。

4. **逐像素独立种子的低差异二维对** `float2 SampleRayDirectionHashLD(uint2 pixel, uint sampleIndex, uint streamSeed)`：
   - 纯函数、无 uniform 读取、无纹理读取、无 `if`/`branch` 语句、无 `%`、`& 255`、`& 255u` 截断或索引预哈希；
   - 精确计算步骤：
     1. `uint packedPixel = ((pixel.x & 0xFFFFu) << 16) | (pixel.y & 0xFFFFu);`（使用完整屏幕坐标低位 16+16 位，不做 `& 127`）；
     2. `uint baseHash = HNHashCombine(HNHash32(streamSeed + 0x035F9F29u), packedPixel);`
     3. `uint shuffleSeed = HNHashCombine(baseHash, 0u);`
     4. `uint dimSeed0 = HNHashCombine(baseHash, 1u);`
     5. `uint dimSeed1 = HNHashCombine(baseHash, 2u);`
     6. `uint shuffledIndex = HNOwenScramble(sampleIndex, shuffleSeed);`（**完整 32-bit `sampleIndex`**）
     7. `uint v0 = HNOwenScramble(reversebits(shuffledIndex), dimSeed0);`
     8. `uint v1 = HNOwenScramble(HNSobolDim1(shuffledIndex), dimSeed1);`
     9. `return float2(HNBitsToFloat(v0), HNBitsToFloat(v1));`

5. **逐像素/逐流独立的白哈希二维对** `float2 SampleRayDirectionHashWhite(uint2 pixel, uint sampleIndex, uint streamSeed)`：
   - 纯函数、无 uniform 读取、无纹理读取、无 `if`/`branch` 语句、无 `& 255` 截断；
   - 精确计算步骤：
     1. `uint packedPixel = ((pixel.x & 0xFFFFu) << 16) | (pixel.y & 0xFFFFu);`
     2. `uint baseHash = HNHashCombine(HNHash32(streamSeed + 0x035F9F29u), packedPixel);`
     3. `uint state = HNHashCombine(HNHashCombine(baseHash, streamSeed), sampleIndex);`
     4. `uint s1 = HNHash32(state);`
     5. `uint s2 = HNHash32(s1);`
     6. `return float2(HNBitsToFloat(s1), HNBitsToFloat(s2));`

### 3.3 `HN-MODE-01`（统一入口、模式选择集中与 Classic 透传）

1. 在 `RaytracingSampling.hlsl` 定义唯一消费者方向采样入口（签名固定）：
   ```hlsl
   float2 SampleRayDirection(uint2 pixel, uint sampleIndex, uint dimension)
   {
       [branch]
       if (_RayDirectionSampleMode == 0)
           return SampleRayDirectionBND(pixel, sampleIndex, dimension);

       uint streamSeed = HNHashCombine((uint)_RayDirectionSampleEffectSeed, dimension);
       [branch]
       if (_RayDirectionSampleMode == 1)
           return SampleRayDirectionHashLD(pixel, sampleIndex, streamSeed);
       return SampleRayDirectionHashWhite(pixel, sampleIndex, streamSeed);
   }
   ```
   - `_RayDirectionSampleMode` 取值只允许 `0 / 1 / 2`：`0` = Classic BND 透传，`1` = HashNoise LD，`2` = HashNoise White；非 `0/1` 值落入 White 分支仅作兜底，C# 保证只下发 `0/1/2`。
   - `dimension` 在 HashNoise 模式下仅作为**流内子通道编号**经 `HNHashCombine` 混入 `streamSeed`，不作为 Sobol 维度号越界使用；因此 `SampleRayDirectionHashLD` 始终只需 Sobol dim0/dim1 两个正交方向分量。
   - 模式分支**只允许出现在 `SampleRayDirection` 这一处共享函数内**（以及 Quality payload 写索引的一处三元式，见下）。所有 8 个消费端 Shader 调用文件内**禁止出现** `if (_RayDirectionSample` 或 `SampleRayDirectionBND(` 直接调用。

2. 消费端 Shader 精确改法（除下列替换外不改其它采样结构、循环或随机数映射公式）：

   | 文件（相对 `<HDRP>/Runtime/`） | 当前 `SampleRayDirectionBND` 调用改为 | 附加改动 |
   |---|---|---|
   | `RenderPipeline/Raytracing/Shaders/Reflections/RaytracingReflections.compute` | 第 55 行 `float2 theSample = SampleRayDirection(currentCoord, sampleIndex, (uint)_RayDirectionSampleDimBase);`；第 71 行 `theSample = SampleRayDirection(currentCoord, sampleIndex + (uint)i, (uint)_RayDirectionSampleDimBase);`（保留上方 `uint sampleIndex = (uint)_RayDirectionSampleIndexBase;` 与原重试 `sampleIndex += 8;` 步进） | 无 |
   | `RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RaytracingIndirectDiffuse.compute` | 第 69 行 `SampleRayDirection(halfResCoord, (uint)_RayDirectionSampleIndexBase, (uint)_RayDirectionSampleDimBase)`；第 109 行 `SampleRayDirection(currentCoord, (uint)_RayDirectionSampleIndexBase, (uint)_RayDirectionSampleDimBase)` | 无 |
   | `RenderPipeline/Raytracing/Shaders/Shadows/RaytracingShadow.compute` | 第 500、576 行两处方向调用统一为 `SampleRayDirection(currentCoord, (uint)_RayDirectionSampleIndexBase, (uint)_RayDirectionSampleDimBase)` | 仅改这两个方向生成调用，面光 kernel 不动 |
   | `RenderPipeline/Raytracing/Shaders/RaytracingAmbientOcclusion.raytrace` | 第 85 行 `float2 noiseValue = SampleRayDirection(currentPixelCoord, (uint)_RayDirectionSampleIndexBase + (uint)i, (uint)_RayDirectionSampleDimBase);` | 无 |
   | `RenderPipeline/Raytracing/Shaders/SubSurface.hlsl` | 第 75–76 行 `float2 directionSample = SampleRayDirection(pixelCoord, s, d);` 与 `float2 distanceChannelSample = SampleRayDirection(pixelCoord, s, d + 2u);` | `d`、`s` 公式不变 |
   | `RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RayTracingIndirectDiffuse.hlsl` | 第 143 行 `float2 theSample = SampleRayDirection(currentCoord, sampleIdx, (uint)_RayDirectionSampleDimBase);` | 第 164 行改为 `rayIntersection.sampleIndex = (_RayDirectionSampleMode == 0) ? (sampleIdx & 255u) : sampleIdx;`（Classic payload 与 `0bbc727` 逐位相等，RR 保留完整 32-bit 索引；payload 结构不变） |
   | `RenderPipeline/ShaderPass/ShaderPassRaytracingIndirect.hlsl` | 第 50 行 `float2 theSample = SampleRayDirection(rayIntersection.pixelCoord, rayIntersection.sampleIndex, (uint)_RayDirectionSampleDimBase + (uint)(rayIntersection.remainingDepth * 2));` | 第 75 行 `reflectedIntersection.sampleIndex = rayIntersection.sampleIndex;` 保持不变 |

   `RayTracingSubSurface.raytrace` 继续只调用 `ScatteringWalk(...)`，不新增本地采样分支。

### 3.4 `HN-IDX-01`（C# 索引/模式/种子下发与绑定时机）

1. **共享 PropertyToID（仅在 `HDRenderPipeline.RaytracingReflection.cs` 第 102–103 行旁声明一次，其它 partial 不重复声明）**：
   ```csharp
   static readonly int s_DirectionSampleMode = Shader.PropertyToID("_RayDirectionSampleMode");
   static readonly int s_DirectionSampleEffectSeed = Shader.PropertyToID("_RayDirectionSampleEffectSeed");
   ```
   与既有 `s_DirectionSampleIndexBase`、`s_DirectionSampleDimBase` 并列。

2. **`IndexBase` 完全沿用 `0bbc727` 现有 C# 赋值公式（Classic 与 RR 两列都不改）**：

   | 通道 | Classic `IndexBase`（保持 `0bbc727`） | RR/noisy `IndexBase`（保持 `0bbc727`，长周期 31-bit 相机帧号） |
   |---|---|---|
   | RTR | `(int)(uint)m_ShaderVariablesGlobalCB._RaytracingFrameIndex` | `(int)(hdCamera.GetCameraFrameCount() & 0x7fffffff)` |
   | Perf RTGI | `(int)(uint)m_ShaderVariablesGlobalCB._RaytracingFrameIndex` | `(int)(hdCamera.GetCameraFrameCount() & 0x7fffffff)` |
   | AO | `(int)(uint)(m_ShaderVariablesGlobalCB._RaytracingFrameIndex * aoSettings.sampleCount)` | `(int)(hdCamera.GetCameraFrameCount() & 0x7fffffff)` |
   | Quality RTGI | `(int)(uint)(m_ShaderVariablesGlobalCB._RaytracingFrameIndex * passData.sampleCount)` | `(int)(hdCamera.GetCameraFrameCount() & 0x7fffffff)` |
   | Dir / Point / Spot 阴影（循环内局部 `indexBase`） | `(int)((uint)((uint)data.directionFrameIndex * data.shaderVariablesRayTracingCB._RaytracingNumSamples) + (uint)sampleIdx)` | `data.directionRRIndexBase`（即 `(int)(hdCamera.GetCameraFrameCount() & 0x7fffffff)`） |
   | RTSSS（循环内局部 `indexBase`） | `(int)(uint)((uint)data.directionFrameIndex * data.shaderVariablesRayTracingCB._RaytracingNumSamples + sampleIndex)` | `data.directionRRIndexBase` |

   注意：C# `IndexBase` 已是 31-bit 长周期帧号，**不得**再对它做 `& 255`、`% 256`、`% 8` 或加减效果常数；效果/光源区分全部走 `EffectSeed`。

3. **`DimBase` 与新增 `Mode`/`EffectSeed` 精确赋值**：

   | 通道（条件变量名按所在文件） | 精确语句（Classic 与 RR 分支） | 绑定 API（紧跟各自现有 `DimBase` 绑定之后） |
   |---|---|---|
   | RTR（`directionRR`） | `passData.directionSampleDimBase = 0;`<br>`passData.directionSampleMode = directionRR ? 1 : 0;`<br>`passData.directionSampleEffectSeed = 0x484E0001;` | `ctx.cmd.SetComputeIntParam(data.directionGenCS, s_DirectionSampleMode, data.directionSampleMode);` 及对应 `s_DirectionSampleEffectSeed` |
   | Perf RTGI（`rrActive`） | `passData.directionSampleDimBase = 0;`<br>`passData.directionSampleMode = rrActive ? 1 : 0;`<br>`passData.directionSampleEffectSeed = 0x484E0002;` | `ctx.cmd.SetComputeIntParam(data.directionGenCS, s_DirectionSampleMode, data.directionSampleMode);` 及对应 `s_DirectionSampleEffectSeed`（保持位于 `if (data.fullResolution)` 之外的绑定位置） |
   | AO（`directionRR`） | `passData.directionSampleDimBase = 0;`<br>`passData.directionSampleMode = directionRR ? 1 : 0;`<br>`passData.directionSampleEffectSeed = 0x484E0006;` | `ctx.cmd.SetRayTracingIntParam(data.aoShaderRT, s_DirectionSampleMode, data.directionSampleMode);` 及对应 `s_DirectionSampleEffectSeed` |
   | Quality RTGI（`directionRR`） | `passData.directionSampleDimBase = 0;`<br>`passData.directionSampleMode = directionRR ? 1 : 0;`<br>`passData.directionSampleEffectSeed = 0x484E0007;` | `ctx.cmd.SetRayTracingIntParam(data.indirectDiffuseRT, s_DirectionSampleMode, data.directionSampleMode);` 及对应 `s_DirectionSampleEffectSeed` |
   | Dir Shadow 循环（`data.directionRR`） | 局部变量：`int dimBase = 0; int mode = data.directionRR ? 2 : 0; int effectSeed = data.directionRR ? 0x484E0003 : 0;` | `ctx.cmd.SetComputeIntParam(data.screenSpaceShadowCS, s_DirectionSampleDimBase, dimBase);` 紧跟 `SetComputeIntParam(... s_DirectionSampleMode, mode)` 与 `s_DirectionSampleEffectSeed` |
   | Point/Spot Punctual 循环（`data.directionRR`） | 局部变量：`int dimBase = 0; int mode = data.directionRR ? 2 : 0; int effectSeed = data.directionRR ? (0x484E1000 + data.properties.lightIndex * 2 + (data.lightType == GPULightType.Point ? 0 : 1)) : 0;`（若 `passData` 光源类型字段名以该文件实际字段为准且已为 `lightType`，直接使用 `data.lightType`） | 与 Dir Shadow 相同的三个 `SetComputeIntParam`（参数 `data.screenSpaceShadowCS`），均在原 `ConstantBuffer.PushGlobal` 之后、`sampleIdx` 循环内同位置 |
   | RTSSS 循环（`data.directionRR`） | 局部变量：`int dimBase = 0; int mode = data.directionRR ? 2 : 0; int effectSeed = data.directionRR ? 0x484E0008 : 0;`（将现有 `data.directionRR ? 128 : 0` 替换为 `dimBase`） | `ctx.cmd.SetRayTracingIntParam(data.rayTracingSubSurfaceRT, s_DirectionSampleDimBase, dimBase);` 紧跟 `SetRayTracingIntParam(... s_DirectionSampleMode, mode)` 与 `s_DirectionSampleEffectSeed`，同在 `PushGlobal` 后 `sampleIndex` 循环内 |

   - 对 RTR / Perf RTGI / AO / Quality 四个 passData 类，把原有 `public int directionSampleIndexBase, directionSampleDimBase;`（RTR/Quality 同行声明、RTGI 同名字段）扩展为含 `directionSampleMode, directionSampleEffectSeed` 的同组字段（保持相邻声明）。
   - 绑定纪律：Shadow 与 SSS 的多 `sampleIdx` 循环中，每个循环迭代先 `ConstantBuffer.PushGlobal` 下发 `_RaytracingSampleIndex`/`_RaytracingNumSamples`，紧接着在同一次循环体内、原 `IndexBase`/`DimBase` 位置绑定这四个参数，保证参数与 `_RaytracingNumSamples` 快照一致，无跨循环残留。
   - `effectSeed` 常量值 `0x484E0001`..`0x484E1000+...` 均为正 int32（`< 0x7FFFFFFF`），可直接用 `SetComputeIntParam`/`SetRayTracingIntParam(int)` 传值，在 HLSL 以 `(uint)` 读取。

4. **探针字段同步（`RRBranchProbe.cs`）**：
   - 新增声明一行：`internal int directionSampleMode, qualityDirectionSampleMode;`（字段名固定，供测试与 B4 驱动反射读取）。
   - Quality RTGI 在现有 `data.probe.qualityDirectionSampleIndexBase = data.directionSampleIndexBase;` / `qualityDirectionSampleDimBase` 赋值旁补 `data.probe.qualityDirectionSampleMode = data.directionSampleMode;`。
   - Dir/Punctual 在现有 `probe.directionSampleIndexBase = indexBase;` / `probe.directionSampleDimBase = dimBase;` 旁补 `probe.directionSampleMode = mode;`。
   - 保留既有 `directionSampleIndexBase`、`directionSampleDimBase`、`qualityDirectionSampleIndexBase`、`qualityDirectionSampleDimBase` 字段名不删（减少跨程序集破坏面）。

### 3.5 `HN-STREAM-01`（RR 模式与流种子分配表）

1. 分配原则：
   - 采用 RTXPT 的“效果/流盐分离而非 BND 列号分离”原则：不同通道用不同 `EffectSeed`（哈希后决定逐像素 `shuffleSeed`/`dimSeed`），`DimBase` 不再承担 Owen 列偏移职能，因此所有 Classic/RR `DimBase` 恒为 `0`。
   - **LD（mode 1）**：RTR 反射方向、Perf RTGI 漫反射方向、AO 方向、Quality RTGI 方向（含递归，`dimension = 2*remainingDepth` 自动区分深度流）。理由：对应 RTXPT 的 BSDF 散射方向 LD 用法，单像素随 `sampleIndex` 累积获得低差异分层与时间均值方差收敛优势。
   - **White（mode 2）**：方向光/点光/聚光阴影方向（对应 RTXPT NEE 可见性/光源采样白噪声）、RTSSS 随机游走全部 4 个随机数（方向对与距离/通道对均以 `d`、`d+2` 作流内子通道盐，获得相互独立的白哈希对）。理由：阴影可见性与随机游走各步需要独立随机样本，避免路径/序列相邻层相关。
   - 同一通道在所有像素上使用相同的 `EffectSeed` 基值（Punctual 阴影按光源加偏移除外）；同一像素不同帧由 `sampleIndex = F & 0x7fffffff` 驱动序列前进；同一帧不同 `sampleIdx` 子样本或 AO `i` 由 C# `IndexBase` 既有公式（`F` 或 `frameIndex*sampleCount + sampleIdx`）加局部偏移驱动。

2. 固定分配表（不得随意改常量；如后续调参须由 Owner 授权契约变更）：

   | RR/noisy 通道 | mode | `EffectSeed`（int 十进制或十六进制原值） | `dimension`（由既有调用表达式代入 `DimBase=0`） | 流生成器 |
   |---|---|---|---|---|
   | RTR 反射方向（含重试 `sampleIndex` 偏移） | `1`（LD） | `0x484E0001` | `0` | `SampleRayDirectionHashLD` |
   | Perf RTGI 方向 | `1`（LD） | `0x484E0002` | `0` | `SampleRayDirectionHashLD` |
   | 方向光阴影方向 | `2`（White） | `0x484E0003` | `0` | `SampleRayDirectionHashWhite` |
   | AO 方向（`i` 样本偏移走 `sampleIndex`） | `1`（LD） | `0x484E0006` | `0` | `SampleRayDirectionHashLD` |
   | Quality RTGI 首发与递归 | `1`（LD） | `0x484E0007` | 首发 `0`；递归 `remainingDepth * 2` | `SampleRayDirectionHashLD` |
   | 点光/聚光阴影 | `2`（White） | `0x484E1000 + lightIndex*2 + (Point ? 0 : 1)` | `0` | `SampleRayDirectionHashWhite` |
   | RTSSS | `2`（White） | `0x484E0008` | 每步 `d = 4*walkIdx`（方向）、`d + 2`（距离/通道） | `SampleRayDirectionHashWhite` |

   Punctual `EffectSeed` 块 `0x484E1000 + 2*lightIndex + {0,1}` 与其余通道 `0x484E0001..0x484E0008` 块互不重叠（在常规光源数 `< 65536` 下点光/聚光各自内部也无碰撞；在 `lightIndex < 32768` 内绝对不与 `0x484E0001..8` 相交，对 HDRP 屏幕空间阴影单光源执行拓扑永远成立）。

3. AA 相机像素 jitter 仍由 `C-JIT-01` 的 Halton 路径生成，与本表 `EffectSeed`/`sampleIndex` 完全分离，不得混用。

### 3.6 `HN-CLASSIC-01`（Classic 采样不变与 8 相位保持）

1. 恒等性推导（作为静态审查与 `HN-B2` 验收依据）：
   - Classic 时 C# 下发 `Mode = 0`、`DimBase = 0`，`IndexBase` 公式与 `0bbc727` Classic 分支完全相同。
   - 消费端 Shader 传入 `SampleRayDirection` 的 `(pixel, sampleIndex, dimension)` 三个实参表达式与 `0bbc727` 调用 `SampleRayDirectionBND` 时的实参表达式逐个相同；因 `DimBase` 在 `0bbc727` Classic 也全为 `0`，代入 `DimBase = 0` 后 Classic 实参值逐一相等。
   - `SampleRayDirection` 在 `Mode == 0` 分支立即 `return SampleRayDirectionBND(pixel, sampleIndex, dimension);`；Quality 第 164 行三元式在 `Mode == 0` 时取值 `sampleIdx & 255u`，与 `0bbc727` 第 164 行完全相同。
   - 故 Classic 的每次 `GetBNDSequenceSample` 实参、写 payload 值与最终采样输出均与 `0bbc727` Classic 恒等。

2. Classic 8 相位特征保持：在 `HN-B3` 同批 Classic 对照中，对 `RTRFull`、`RTGIHalf`、`DirectionalShadow`、`RTAO` 四个 Classic `cb0` 序列按“两帧逐像素完全相等”统计整图相同对数：lag 1 = `0/32`，lag 8 = `25/25`，lag 16 = `17/17`，lag 32 = `1/1`（33 帧窗口下的理论满额）。`RTSSS` 增加 SSS 夹具后也记录其 Classic lag 周期实测值写入 Run Summary。

### 3.7 `HN-SUBSAMPLE-01`（稀疏子采样图案边界：本轮明确不启用）

Owner 选定方向中的“`±` 子采样图案”解释为可选项。本契约明确**本轮固定不启用** RTXPT 的稀疏像素子采样图案（`SubSamplingPattern::SobolBlock` / `BlockJitter` 等），理由：
1. RTXPT 的稀疏子采样不是单纯的随机数生成器，而是**像素级追踪掩码 + 未追踪像素零辐射（zero noisy radiance）+ 已追踪像素 throughput 乘 `1/rate`** 的无偏稀疏估计，依赖其自带的 denoising layers 与 DLSS-RR 稀疏输入适配。
2. HDRP 的 RTR/RTGI/Shadow/AO 方向与光照缓冲后续直接进入 HDRP Compose/合成；未追踪像素若直接写零而不改整条合成权重与 guide 链路，会产生规则孔洞/黑点伪影；若复制邻域或历史又会改变估计器无偏性。
3. 该项改动跨越方向采样白名单，触及 RT/Shadow/SSS 合成与 RR guides，不适合与“替换采样核”混在一轮验收。

未来如需评估稀疏子采样，另立独立任务（预留名 `HN-EXT-SUBSAMPLE`），必须先做像素掩码+合成语义的专项设计和离线/实跑伪影门。本契约 `HN-SAMPLER-01` 的采样核本身不依赖稀疏掩码，后续即便启用稀疏掩码也可正交叠加而不改采样核签名。

---

## 4. 实施计划

### 4.1 执行顺序与“测试先行基线”纪律

为避免再次出现“测试文件改动导致 `ControlInputs.sha256` 变化、不得不用逆向哈希证明 `CaptureBN` 未变”的问题，本任务严格采用 **Phase A（仅测试脚本变更下采 Classic 基线）→ Phase B（改生产代码后同测试字节采 After）**：

1. **第 0 步（本轮已完成）**：本文 `DESIGN.md` 单独 docs 提交入库（不含任何代码/测试改动，不 push）。记录提交哈希 `C_DOC` 与本文 LF 归一后的 SHA256。
2. **Phase A —— 仅测试侧改动 + 采 `HN-B2` Classic 基线（生产 Runtime 保持 `0bbc727` 原字节不动）**：
   - 先复制 `PLAN/10/.../validation/tools/` 中所需的 `BNEvidence.py`、`Run-BNBatch.py` 等到 `PLAN/11/.../validation/tools/`，仅改目录前缀/计划路径为 `11-HDRP_RayTracing_HashNoise` 与外置 `HN-` 前缀（`PLAN/10` 原文件不动）；编写 `Measure-HNHashNoise.py`、`Compare-HNB2.py`、`HNStaticCheck.py`（B0 静态守卫）。
   - 按 `HN-T-01` 修改 3 个测试 C# 文件（`RRBranchTests.cs` 的 SSS 夹具与探针断言、`RRCallsiteTests.cs` 新断言、`ProductionGuideCaptureTests.cs` 的 `dimBase` 断言）。其中 `RRBranchTests` 对新探针 `directionSampleMode` 的读取使用现有反射辅助 `ReadProbeInt(probe, "directionSampleMode")`（这样在生产 C# 尚未添加该字段时测试程序集仍能编译通过，且 B2 基线只调度 `BNB2*Classic` 采集方法，不会执行到 `MeasureFreshNoisyShadow` 的该断言）。
   - 确认生产 Runtime 9 个 Shader、7 个 C# 文件与 `0bbc727` 无 diff（`git diff` 核对）；记录测试采集脚本最终字节 SHA256（写入 `ControlInputs.sha256`）。
   - 用复制适配后的批处理脚本在 D3D12 下跑精确 10 个 Classic 方法（列表见 §5.2.3）采集 **2 轮独立外置证据目录**：`HN-B2-Baseline-Classic`、`HN-B2-Baseline-Classic-Repeat`（这两轮构成基线自比包络），基线采集完成后立即封存 `Evidence.sha256`。此阶段**不做**代码提交（如需测试先行本地检查点，须仅含测试文件且与最终代码分开，基线证据已先密封）。
3. **Phase B —— 生产采样核与 C# 改造（不改已固定的测试采集字节）**：
   - 实施 `HN-T-02`、`HN-T-03`、`HN-T-04`（`RaytracingSampling.hlsl`、8 个消费端 Shader 与 7 个运行时 C#）。
   - 硬规则：Phase B 开始后若改动了 `RRBranchTests.CaptureBN` 或其调用的采集辅助函数文本，导致 `RRBranchTests.cs` 字节哈希偏离 Phase A 基线记录，则 `HN-B2` 基线**必须在新的测试字节下重采并重新密封**，不得用局部差异证明替代。
4. **验收顺序**：Phase A 基线封存后，按 `HN-B0`（含 D3D12/D3D11 编译与静态守卫）→ `HN-B1` → `HN-B2`（补采 After 两轮并对比）→ `HN-B3`（Noisy HashNoise 7 个 Explicit + Classic 复核）→ `HN-B4`（非批处理图形化实跑）顺序执行。若某前置门为 `FAIL`，停止后续门并如实按三态汇报（除非 Owner 明确指示越门采集观测证据并单独标记“越门观测，非通过”）。
5. **提交与 push 纪律**：
   - 代码/测试改动一笔独立 commit；`validation/` 下证据文档与 Summary 另起独立 docs commit；均不 push。
   - **未达全部门前不自动提交代码/测试**（全部硬判据门通过且仅 B4 因缺正式 SDK App ID 而生产签收记“待核对”的情形如何处理见下）。若 `HN-B0`–`HN-B3` 及 `HN-B4` 运行硬判据全部通过，代码/测试可提交入库，B4 正式 SDK 生产签收部分如实标“证据不足、记待核对”；若 `HN-B2` 或 `HN-B3` 仍 FAIL，保留改动在工作区并向 Owner 汇报，仅 Owner 明确授权检查点时才提交。
   - 每次 Unity 批处理/图形化实跑包装脚本必须自动完成：6 保护资产 + `ProjectSettings.asset` 跑前原始字节备份与 SHA256、跑后哈希比对（不一致即从备份恢复并记录）、`ProjectSettings.asset` SHA256 监控、`EditorSettings.asset` 跑后恢复 HEAD、无 `Assets/HDGlobalSetttingsTests_*`/`Assets/Temporary` 残留检查、生成 `Command.txt`/`RunMeta.json`/`Protected.before.sha256`/`Protected.after.sha256`/`ControlInputs.sha256` 并生成自密封 `Evidence.sha256`（LF 行尾、不含自身）并回验通过。

### 4.2 任务分解（`HN-T-*`）

| 任务 ID | 内容 | 交付/完成判据 |
|---|---|---|
| `HN-T-01` | Phase A 测试侧先行：① `RRBranchTests.cs` 在 `CaptureBN` 的 `isSSS` 分支（测试运行时、不落盘改场景）放置覆盖 256×256 中心裁剪的临时 SSS 平面/立方体并设置 Lit SSS 材质（方法见 §4.3），清理时销毁材质与临时对象；更新 `MeasureFreshNoisyShadow` 的 `dimBase`/`mode` 断言（`mode` 用 `ReadProbeInt` 反射）；② `RRCallsiteTests.cs` 更新调用点与 C# 字面量断言并把 `ConsumerAgnosticBNDSamplerContract` 更新为 HashNoise 契约测试；③ `ProductionGuideCaptureTests.cs` 更新 `dimBase` 断言与日志 | 在生产 Runtime 未改时整包编译通过；随后按 §4.1 Phase A 完成 4 轮 Classic 基线中的前 2 轮（Baseline 与 Baseline-Repeat）密封采集，`RRBranchTests.cs` SHA256 固化 |
| `HN-T-02` | `RaytracingSampling.hlsl`：按 `HN-SAMPLER-01`/`HN-MODE-01` 加入 2 个新 uniform、哈希/Owen/Sobol 纯函数、`SampleRayDirectionHashLD`、`SampleRayDirectionHashWhite`、`SampleRayDirection`；保持 `GetBNDSequenceSample` 与 `SampleRayDirectionBND` 函数体逐字节不变 | `HNStaticCheck.py` 函数体提取比对确认两旧函数体 diff 为空；新 HashNoise 纯函数不含纹理符号或 `RR`/`DLSS`/`Denoise` 字样 |
| `HN-T-03` | 消费端 Shader 按 `HN-MODE-01` 表把方向调用改为 `SampleRayDirection`（8 个文件），Quality 第 164 行写 payload 改指定三元式；清理不再使用的局部变量但不动面光两 kernel | 8 个消费端文件无 `if (_RayDirectionSample` 本地模式分支、无直接 `SampleRayDirectionBND(` 调用；`RayTracingSubSurface.raytrace` 含 `ScatteringWalk(` |
| `HN-T-04` | 7 个运行时 C# 按 `HN-IDX-01` 加 2 个共享 PropertyToID（只声明一次）、passData 字段、`DimBase=0`/`Mode`/`EffectSeed` 赋值与绑定；`RRBranchProbe` 加 2 个字段并同步写值 | grep 确认 `s_DirectionSampleMode` 与 `s_DirectionSampleEffectSeed` 的 `Shader.PropertyToID` 声明各仅 1 处；Classic `IndexBase` 赋值行零 diff |
| `HN-T-05` | 执行 `HN-B0`..`HN-B4`（含 Phase B 后的 `HN-B2-After-*` 两轮、B3 7 个 Noisy Explicit + Classic 8 相位复核、B4 图形化实跑），离线测量与全量 ULP 比对、证据密封、写 `BarrierSummary.md`/`RunSummary.md`/`ExternalEvidenceIndex.json` | 各门结论严格三态（通过 / 证据不足记待核对 / FAIL），附 `Evidence.sha256` 哈希与仓库内文件路径 |
| `HN-T-06` | 按 §4.1 提交纪律做代码/测试与 docs/validation 分笔提交（不 push），核对 `git status` 与保护资产无残留污染 | `git show --stat` 精确匹配白名单；无临时探针 `.cs`/`.meta` 遗留 |

### 4.3 测试断言与夹具同步要点

1. **RTSSS 临时 SSS 几何夹具（仅测试代码，运行时创建不保存场景）**（下列类型、常量与 API 均已在 HDRP 14.0.12 源码和同测试程序集用法中核实存在）：
   - 在 `CaptureBN` 的 `if (isSSS)` 块内（第 925–930 行 `profile.Add<SubSurfaceScattering>` 之后、warm-up 循环之前）创建临时 SSS 物体：
     - 局部变量 `GameObject sssGo = null; Material sssMat = null;` 声明在 `try` 外与 `VolumeProfile profile = null;`（第 887 行）并列；在 `finally` 中与 `CoreUtils.Destroy(profile)` 同一位置调用 `CoreUtils.Destroy(sssMat); CoreUtils.Destroy(sssGo);`。
     - 创建与朝向位置（参照同函数第 988–990 行 `isPair` 写法）：`sssGo = GameObject.CreatePrimitive(PrimitiveType.Cube); sssGo.transform.SetPositionAndRotation(camera.transform.position + camera.transform.forward * 1.0f, camera.transform.rotation); sssGo.transform.localScale = new Vector3(3f, 3f, 0.02f);`（完全覆盖 256×256 中心裁剪）。
     - 创建 HDRP Lit 材质：`sssMat = new Material(asset.defaultMaterial.shader);`（`asset` 即第 883 行已加载的 `HDRenderPipelineAsset`）。
     - 材质属性（内部枚举 `MaterialId.LitSSS = 0` 已在 `MaterialExtension.cs:50` 核实）：`sssMat.SetFloat("_MaterialID", 0f);`；若 `HasProperty` 为真则设 `_SubsurfaceMask` 为 `1f` 与 `_Thickness` 为 `0.05f`，并把 `_BaseColor` 设为 `new Color(1f, 0.7f, 0.6f, 1f)`（存在该属性时）。
     - 设置默认 Diffusion Profile：`var dp = UnityEditor.AssetDatabase.LoadAssetAtPath<DiffusionProfileSettings>("Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipelineResources/defaultDiffusionProfile.asset");`（逻辑包路径，不带 `@14.0.12`；包内文件 `defaultDiffusionProfile.asset` 已核实存在，只读加载不改字段）。若 `dp != null`，调用 `HDMaterial.SetDiffusionProfile(sssMat, dp)`（该方法为 `HDMaterial` 的 `public static` 方法，已核实于 `MaterialExtension.cs:482`）。
     - 调用 `LitAPI.ValidateMaterial(sssMat);`（`LitAPI` 为 `internal static`，其 `internal static void ValidateMaterial(Material)` 已由同测试程序集 `RRGuideTests.cs:365` 直接调用，程序集可见性已验证可用；内部自动调用 `SetupStencil` 写入 SSS 模板位并启用 `_MATERIAL_FEATURE_SUBSURFACE_SCATTERING` keyword）。
     - 赋给 `sssGo.GetComponent<MeshRenderer>().sharedMaterial = sssMat;`。
   - **夹具健康门（B3 硬判据的一部分，不得以全零过关）**：同一 `isSSS` 夹具对 Classic 与 Noisy 同步生效；在 Phase A 采集 Classic 基线之前该夹具即已写入 `RRBranchTests.cs` 并固化测试字节哈希，故 `HN-B2` Classic 基线与 After 两臂输入一致。B3 中要求 `RTSSS cb0` 的固定有效像素数 `nfix >= 4096` 且第 0 帧标量方差满足下限（见 §5.2.4）。若 SSS 仍全零或不可判，整门 `HN-B3` 按三态记 `证据不足、记待核对`，并在 `RunSummary.md` 写明 GBuffer SSS stencil、材质 keyword 与 Volume 排查结果，严禁把全零序列的“无相关”当通过。
   - 同一夹具不得改变 `CaptureBN` 的 33 帧步数、`cameraFrame % 64 == 16` 对齐逻辑、`camera.Render()` / `AsyncGPUReadback.WaitAllRequests()` 序列、裁剪函数与文件命名模板。

2. **`RRCallsiteTests.cs` 断言更新原则**：
   - 将消费端 Shader 中的 `SampleRayDirectionBND(` 调用断言改为对应 `SampleRayDirection(` 精确字符串（见 `HN-MODE-01` 表），Quality 额外断言 `rayIntersection.sampleIndex = (_RayDirectionSampleMode == 0) ? (sampleIdx & 255u) : sampleIdx;`。
   - C# 断言同步到 `HN-IDX-01` 表的精确新语句（`passData.directionSampleDimBase = 0;`、`int dimBase = 0;`、各自 `s_DirectionSampleMode`/`s_DirectionSampleEffectSeed` 绑定、`probe.directionSampleMode = mode;`、`data.probe.qualityDirectionSampleMode = data.directionSampleMode;`）。保留原有的 `Denoise*`/`CombineRTSSS` 路由与热切换门控断言不动。
   - 第 8 个测试改名/改写为 `HashNoiseSamplerContract`（类内总数仍为 8 例）：
     - 断言 `RaytracingSampling.hlsl` 含 `int _RayDirectionSampleMode;`、`int _RayDirectionSampleEffectSeed;` 与三个新函数签名；
     - 提取 `SampleRayDirectionBND` 函数体并断言仍为原单行 `return float2(GetBNDSequenceSample(...))`、不含 `if`/`branch`/`RR`/`DLSS`/`PCG`；提取 `GetBNDSequenceSample` 断言含 `pixelCoord = pixelCoord & 127;` 与 `sampleIndex = sampleIndex & 255;`；
     - 提取 `SampleRayDirectionHashLD` 与 `SampleRayDirectionHashWhite` 函数体，断言不含 `_OwenScrambledTexture`、`_RankingTileXSPP`、`_ScramblingTileXSPP`、`_ScramblingTexture`、`if (`、`& 127`、`& 255`；
     - 对 9 个 Shader 文件断言无旧禁用符号（沿用原 `bannedSymbols` 13 项列表）；除 `RaytracingSampling.hlsl` 自身外，8 个消费端文件不含 `"if (_RayDirectionSample"` 且不含 `"SampleRayDirectionBND("`（`RayTracingSubSurface.raytrace` 断言含 `ScatteringWalk(`，其余含 `SampleRayDirection(`）。

3. **`RRBranchTests.cs` 断言更新**：
   - `MeasureFreshNoisyShadow` 第 715 行附近：`Assert.AreEqual(noisy ? 68 : 0, ReadProbeInt(probe, "directionSampleDimBase"));` 改为 `Assert.AreEqual(0, ReadProbeInt(probe, "directionSampleDimBase"));` 并追加 `Assert.AreEqual(noisy ? 2 : 0, ReadProbeInt(probe, "directionSampleMode"));`；`dirIndexBase` 现有期望（noisy 为 `cameraFrame & 0x7fffffff`，Classic 为原循环公式）保持不变。用 `ReadProbeInt` 反射读取 `directionSampleMode`（Phase A 编译不需要字段先存在）。
   - `CaptureBN` 除 `isSSS` 夹具块与 `finally` 清理外不改其它行（包括 33 帧、`cameraFrame % 64 == 16` 对齐、`camera.Render()`、`AsyncGPUReadback.WaitAllRequests()`、裁剪函数与文件名模板）。

4. **`ProductionGuideCaptureTests.cs`**：
   - 第 2411 行 `Assert.AreEqual(noisy ? 72 : 0, probe.qualityDirectionSampleDimBase);` 改为 `Assert.AreEqual(0, probe.qualityDirectionSampleDimBase);`；
   - 第 2410 行 `sampleIndexBase` 期望不变（Quality `IndexBase` 公式未变）；
   - 第 2480 行附近日志字符串里的 `dimBase` 打印保留并追加 `mode` 打印（可用反射辅助读取 `qualityDirectionSampleMode`，避免跨程序集 internal 可见性问题）。

---

## 5. 验收（`HN-BAR-01`）

### 5.1 判定纪律与证据组织

1. **三态结论口径**：每个屏障只能给出以下三种状态之一：
   - **通过**（附密封证据路径与 `Evidence.sha256` 文件 SHA256）；
   - **证据不足、记待核对**（未跑、环境未满足、夹具未产生可测信号、或仅完成部分观测但未到判据门）；
   - **FAIL**（达到冻结判据且证据齐全可复算但未达标）。
   禁止把“数值接近阈值”“编辑器看起来正常”“`-testFilter` 写错导致 XML `total=0`”当作通过。作废轮次（如拼错过滤器、`total=0`、编译错误未执行）单独写明作废原因，不与有效轮次混淆。
2. **平台与调度约束**：
   - PlayMode 测试批处理必须 `-runTests -testPlatform PlayMode -assemblyNames Unity.RenderPipelines.HighDefinition.Runtime.Tests`，命令末尾**不加 `-quit`**；判读以 `Results.xml` 的 `start-time` 属于本轮、`total/passed/failed/skipped` 与实际执行用例名为准。
   - 跑 `[Explicit]` 的 `RRBranchTests` 用例时，`-testFilter` **只允许精确方法 FullName 以 `;` 分隔的完整列表**，禁止类名/命名空间模糊匹配。D3D12 采样测试统一 `-force-d3d12`，每臂预设独立外置 `GLX_RR_TEST_DUMP_DIR` 指向该臂 `raw/`（不存在于仓库工作树内）。
   - 图形化 `HN-B4` 为非批处理运行（不加 `-batchmode`），由 `Run-HNB4Live.py` 暂存/清理驱动 `.cs` 并监控进程与日志。
3. **证据目录与自密封**：
   - 外置证据根：`E:/DLSSRR-Evidence/HN-<阶段>-<轮次>/`，原始 `.raw`、完整 `Unity.log`、截图均放此处，不删旧轮次（失败轮次封存供审计但不作通过证据）。
   - 每个有效轮次包含：`Protected.before.sha256`、`Protected.after.sha256`、`ControlInputs.sha256`、`Command.txt`、`RunMeta.json`、离线测量 JSON/PNG、`Evidence.sha256`（全目录文件哈希清单，LF 行尾、不含自身，生成后回验通过）。
   - 仓库内归档：`Custom_HDRP/PLAN/11-HDRP_RayTracing_HashNoise/validation/HN-B0..HN-B4/` 存 XML、静态检查 JSON、测量 JSON/PNG、摘要文本；根目录写 `BarrierSummary.md`（只放各门三态结论与证据哈希表）与 `RunSummary.md`（环境脱敏、命令与复现方法、结果详情与根因分析分节），`ExternalEvidenceIndex.json` 索引全部外置目录的 `Evidence.sha256` SHA256。
   - Windows `core.autocrlf=true` 下，文档文本哈希基线统一先 CRLF→LF 归一再算 SHA256；`.raw` 等二进制原始字节直接 SHA256 不归一。

### 5.2 屏障定义

| 屏障 | 名称 | 入口前提 | 出口判据（冻结硬判据） |
|---|---|---|---|
| `HN-B0` | 静态契约与编译门 | `HN-T-01`..`HN-T-04` 完成 | 见 §5.2.1 |
| `HN-B1` | 定向批处理回归门 | `HN-B0` 通过 | 见 §5.2.2 |
| `HN-B2` | Classic 采样等价门（`HN-CLASSIC-01`） | Phase A 基线 2 轮已密封；`HN-B1` 通过 | 见 §5.2.3 |
| `HN-B3` | RR/noisy HashNoise 采样质量门 | `HN-B2` 通过 | 见 §5.2.4 |
| `HN-B4` | 真实 GPU RR evaluate 与画质/性能实跑门 | `HN-B3` 通过；场景夹具就绪（正式生产 App ID 为正式签收子项前提） | 见 §5.2.5 |

#### 5.2.1 `HN-B0`（静态契约与编译门）

1. 编译与 Shader 警告：
   - D3D12 批处理导入编译退出码 0；D3D11 批处理导入编译退出码 0；两份日志 `error CS`、`Shader warning`、`potentially uninitialized` 均为 0。
   - 强制同步重导入目标 `.compute`/`.hlsl`/`.raytrace`（`LoadAssetAtPath<ComputeShader>` 用逻辑包路径 `Packages/com.unity.render-pipelines.high-definition/...`），以 D3D11 与 D3D12 各跑一次临时 Editor 探针 `FindKernel` 解析全部方向生成 compute kernel（沿用 `10` 的 17 个目标 kernel 清单，kernel 数 `17/17` 解析成功，探针 `.cs` 与 `.meta` 退出删除）。compute 变体懒编译若无独立 `compiled N variants` 日志块，如实写入 Summary 备注，以 `FindKernel` 成功 + 日志 0 警告 + B1/B3 实渲染派发无警告记录，不伪报变体字节码编译日志块。
2. 静态守卫（`HNStaticCheck.py` 输出 JSON 并退出码 0）：
   - 与 `0bbc727`（`git show 0bbc727:<path>` 读取基线文本）对比：`GetBNDSequenceSample` 函数体与 `SampleRayDirectionBND` 函数体逐字符（换行归一后）完全相同；`HDRaytracingManager.cs` diff 为空。
   - `SampleRayDirectionHashLD`、`SampleRayDirectionHashWhite`、`HNHash32`、`HNHashCombine`、`HNOwenHash`、`HNOwenScramble` 函数体不含 `_OwenScrambledTexture`、`_RankingTileXSPP`、`_ScramblingTileXSPP`、`_ScramblingTexture`、`.Load(`、`_RayDirection`（不读全局 uniform）、`RR`、`DLSS`、`Denoise`；`SampleRayDirectionHashLD` 不含 `& 255`、`& 127`、`% `。
   - 模式分支位置：`if (_RayDirectionSample` 只出现在 `RaytracingSampling.hlsl`；除 `RaytracingSampling.hlsl` 外 8 个消费端 Shader 不含 `if (_RayDirectionSample` 和 `SampleRayDirectionBND(`；面光两个 kernel 函数体与 `0bbc727` 相比无 diff。
   - 白名单 diff：`git diff --name-only` 仅含 `HN-SCOPE-01` 允许的代码/测试文件与 `PLAN/11-HDRP_RayTracing_HashNoise/validation/**`（加上已提交的本 `DESIGN.md`）；`PLAN/02/**`、`PLAN/03/**`、`PLAN/10/**` diff 为空；无测试残留资产或遗留临时 `.cs`/`.cs.meta`。

#### 5.2.2 `HN-B1`（定向批处理回归门）

1. 非批处理外命令参数：`-batchmode -force-d3d12 -runTests -testPlatform PlayMode -assemblyNames Unity.RenderPipelines.HighDefinition.Runtime.Tests -testFilter UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRCallsiteTests;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRCameraGateTests`（不加 `-quit`）。
2. 判据：`Results.xml` `total=25 passed=25 failed=0 skipped=0`（`RRCallsiteTests` 8 例 + `RRCameraGateTests` 17 例；若实现按契约新增了测试方法导致总数变化，必须在跑前于实现说明中写明新精确总数并保证非 0、`skipped=0`），`start-time` 属本轮，6 保护资产跑后字节不变（或恢复后字节相等并记录），无测试残留资产。
3. 另核对 `ProductionGuideCaptureTests.cs` 所属测试程序集在编译日志中无编译错误（由 B0 编译覆盖）；若该程序集默认不编译，则单独补一次对应测试程序集编译/单测编译探针确保 `ProductionGuideCaptureTests.cs` 语法与字段引用有效。

#### 5.2.3 `HN-B2`（Classic 采样等价门，`HN-CLASSIC-01`）

1. **精确 10 个 Classic 方法 FullName（`;` 分隔）**：
   ```text
   UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB2RTRFullClassic;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB2RTRHalfClassic;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB2RTGIHalfClassic;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB2RTGIFullClassic;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB2RTAOClassic;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB2RTSSSClassic;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB2DirectionalShadowClassic;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB2PointShadowClassic;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB2SpotShadowClassic;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB2QualityRTGIClassic
   ```
   - 共 **4 轮**：`HN-B2-Baseline-Classic`（Phase A 生产未改）、`HN-B2-Baseline-Classic-Repeat`（Phase A 同码复跑，定义基线自比噪声包络）、`HN-B2-After-Classic`（Phase B 后）、`HN-B2-After-Classic-Repeat`（Phase B 后同码复跑）。每轮 `Results.xml` 10/10 通过，且每轮 `raw/` 目录 `.raw` 文件总数恰为 **726**（22 个缓冲组 × 33 帧），各轮文件名集合与文件长度逐名相等。
2. **文件分类（按文件名后缀机械分类，不用人工挑文件）**：
   - 光照缓冲组：后缀为 `raw0` 或 `resolved0` 的文件，共 **198** 个（`QualityGI raw0/resolved0`、`RTGIFull raw0/resolved0`、`RTGIHalf raw0/resolved0` 各 33）。
   - 采样/方向信号缓冲组：其余全部 `cb0/cb1/cb2`、`composed0`、`subsurface0` 文件，共 **528** 个。
3. **硬判据 A（采样与方向信号逐字节等价）**：
   - `Baseline vs After` 的 528 个采样/信号缓冲**全部逐字节相等（528/528，差异字节总数 = 0）**；
   - 同时 `Baseline vs Baseline-Repeat` 这 528 个文件也必须 528/528 逐字节相等（作为采集夹具确定性的自检）；`After vs After-Repeat` 528/528 作为记录。
4. **硬判据 B（光照缓冲 ULP 统计包络等价）**：
   - 用 `Compare-HNB2.py` 对 RGBA16F（`<4e` / 2-byte 半字）按单调 half 位序（`-0`/`+0` 视为同值）计算每 lane ULP 差直方图与加权平均绝对差，对三对对比分别汇总：
     `Baseline vs After`、`Baseline vs Baseline-Repeat`、`After vs After-Repeat`。
   - 冻结阈值（以 `Baseline vs Baseline-Repeat` 自比包络 `E0` 为基准，`E0` 必须为非空有差异或零差异但统计有效）：
     - `maxUlp(Baseline vs After) <= max(4, E0.maxUlp)` 且绝对上限 `<= 8`；
     - `ulp1Share(Baseline vs After) >= max(0.0, E0.ulp1Share - 0.005)`（绝对值差 0.5 个百分点以内）；
     - `meanAbsF16Diff(Baseline vs After) <= max(E0.meanAbsF16Diff * 1.2, 1e-4)`；
     - `After vs After-Repeat` 同样满足以上三条（相对于同一 `E0`），证明 After 自身重复跑也在同一非确定性量级。
   - 输出 `HN-B2Compare.json` 写入每类文件相同数、逐 ULP 直方图与上述阈值计算布尔结果。若 Phase A 夹具改动使某光照缓冲退化零方差，记录并检查其字节相等性。

#### 5.2.4 `HN-B3`（RR/noisy HashNoise 采样质量门）

1. **采集与唯一 `-testFilter` 字符串**：
   - `HN-B3` 的 `-testFilter` 参数**唯一合法取值**为下面整块单行文本（7 个 FullName 以 `;` 连接，不得增删方法或使用类名模糊匹配）：
     ```text
     UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB3PairRTRRTGINoisy;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB3DirectionalShadowNoisy;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB3PointShadowNoisy;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB3SpotShadowNoisy;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB3RTAONoisy;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB3RTSSSNoisy;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.BNB3QualityRTGINoisy
     ```
   - 采集环境：D3D12 Sponza PlayMode，批处理参数 `-batchmode -runTests -testPlatform PlayMode -assemblyNames Unity.RenderPipelines.HighDefinition.Runtime.Tests -force-d3d12`（末尾不加 `-quit`），`GLX_RR_TEST_DUMP_DIR` 指向该轮外置证据目录的 `raw/`（例如 `E:/DLSSRR-Evidence/HN-B3-HashNoise-01/raw`）。`Results.xml` `total=7 passed=7 failed=0 skipped=0` 且 `start-time` 属本轮运行。
   - Classic 对照直接复用已封存的 `HN-B2-After-Classic` 原始缓冲（同为 33 帧、相同相位对齐规则、同一场景相机），核对 manifest 连续后读取，不重跑 Classic。
   - 离线脚本：仓库根相对路径 `Custom_HDRP/PLAN/11-HDRP_RayTracing_HashNoise/validation/tools/Measure-HNHashNoise.py`（纯 Python 标准库；FFT 与 PNG 编码函数从 `10` 的 `Measure-BNBlueNoise.py` 复制到 `11` 的 `validation/tools/` 后修改，绝不改动 `PLAN/10` 下任何文件）。输出 `HNB3Measurements.json`、径向功率谱 JSON 与 PNG，并给出总布尔值 `hardCriteriaAllPass`。

2. **8 个待测通道、精确文件名模板、字节格式与标量定义**（文件名模板均对照 `CaptureBN` 实际导出代码与历史 `BN-B3-*` 目录核实）：

   | 通道 key | 文件名模板（`s` 取 `0..32`） | 预期字节数与像素格式 | 主标量 `s` 与单帧有效掩码 `M` | 分组 |
   |---|---|---|---|---|
   | `RTR` | `Pair_Noisy_%02d_RTR0.raw` | 524,288 B（256×256 RGBA16F，8 B/像素） | `dir`：主标量 `x`（`dir.x`）；附带记录 `1/w`；`M` 要求 `w>0`、`abs(x*x+y*y+z*z-1)<0.01` 且 `w` 有限 | 纯方向（LD） |
   | `RTGI` | `Pair_Noisy_%02d_RTGI0.raw` | 524,288 B（RGBA16F） | 同上 `dir` | 纯方向（LD） |
   | `DirectionalShadow` | `DirectionalShadow_Noisy_%02d_cb0.raw` | 524,288 B（RGBA16F，`data.directionBuffer`） | 同上 `dir` | 纯方向（White） |
   | `PointShadow` | `PointShadow_Noisy_%02d_cb0.raw` | 524,288 B（RGBA16F，`data.directionBuffer`） | 同上 `dir` | 纯方向（White） |
   | `SpotShadow` | `SpotShadow_Noisy_%02d_cb0.raw` | 524,288 B（RGBA16F，`data.directionBuffer`） | 同上 `dir` | 纯方向（White） |
   | `RTAO` | `RTAO_Noisy_%02d_cb0.raw` | 65,536 B（R8，`1 B/像素`） | `u8`：主标量为该字节值（0..255），`M` 全部像素为 `True` | 派生 AO（LD） |
   | `RTSSS` | `RTSSS_Noisy_%02d_cb0.raw` | 524,288 B（RGBA16F） | `f16lum`：主标量为亮度 `0.2126r+0.7152g+0.0722b`；`M` 要求 `r,g,b` 三个分量均有限 | 派生 RTSSS 光照（White） |
   | `QualityGI` | `QualityGI_Noisy_%02d_raw0.raw` | 预期 524,288 B（RGBA16F 未降噪原始 RTGI 光照） | `f16lum`：亮度标量与有限掩码同上 | 派生 Quality 光照（LD） |

   说明：`QualityGI` 在 `CaptureBN` 中只导出 `raw0` 与 `resolved0`（`probe.sample` 在 Quality 分支不产生 `cb0`，已在 `BN-B2/BN-B3` 目录中核实 `QualityGI_*` 只有 `raw0.raw/resolved0.raw`），因此本任务在 `10` 的 7 通道基础上**显式新增第 8 通道 `QualityGI` 取未降噪 `raw0` 亮度**以覆盖 Quality LD lane（`raw0` 未经时域/空域降噪，比 `resolved0` 更直接反映采样噪声）。测量脚本在 JSON 中记录每个通道实际匹配到的文件名模板与字节数。

3. **固定有效像素集 `F` 与非退化健康硬判据（硬判据 0）**：
   - 每通道定义 33 帧掩码交集 `F[p] = M[0][p] and M[1][p] and ... and M[32][p]`，记 `nfix = count(F)`。
   - **硬判据 0（可测性/非退化前提）**：全部 8 个通道均须满足 `nfix >= 4096` 且第 0 帧主标量在 `F` 上的总体方差 `var0` 满足：`dir` 与 `f16lum` 通道 `var0 > 1e-5`，`u8` 通道 `var0 > 1.0`。
     - 参考实测：历史 PCG 与 BND 数据中 5 个 `dir` 通道除 Point/Spot 因天空/视锥外未写方向像素使 `nfix` 约 `48,727`（仍远大于 4096）外其余 `nfix = 65,536`，`var0` 最小值约为 `DirShadow` 的 `0.00106`（高于 `1e-5` 下限 100 倍）；`QualityGI raw0` 亮度 `var0` 约 `0.0056`。`RTSSS` 历史数据因无 SSS 夹具 `var0 = 0`，本轮由新增 SSS 夹具保证非退化，未达即说明夹具前提未满足。

4. **时间序列自相关的精确定义与依据（取代 `10` 的跨像素空间图 Pearson）**：
   - 在固定像素集 `F` 上计算逐像素时间去均值残差：`e[p,t] = s[p,t] - (1/33) * sum_{u=0..32} s[p,u]`（`p ∈ F`，`t = 0..32`）。
   - 总残差能量 `V_e = (sum_{p∈F} sum_{t=0..32} e[p,t]^2) / (nfix * 33)`（要求 `V_e > 1e-20`）。对滞后阶 `k = 1..32`，定义池化逐像素时间自相关：
     `R(k) = (sum_{p∈F} sum_{t=0}^{32-k} e[p,t] * e[p,t+k]) / (nfix * (33 - k) * V_e)`。
   - 同时按 `10` 的旧口径（对每帧 2D 标量图跨像素求 frame0 与 frames 的 Pearson 最大值绝对值）输出存档字段，但**不用于硬判**。已核实旧口径在静态相机透视几何下失真：对封存的 PCG 白哈希原始数据实测，`PointShadow`/`SpotShadow` 旧口径绝对 Pearson 达 `0.988`/`0.990`、`RTR` 达 `0.299`（因主光线方向 `dir.x` 随屏幕横向变化的固定空间梯度被误计入时间相关性）；同一批数据的逐像素时间自相关 `R(k)` 则干净地反映真实时间相关。
   - 冻结前离线标定实测对照（同一公式、同一封存数据计算）：
     * PCG 基线 7 个非退化通道的 `max_{k=1..32} R(k)` 为 **`-0.0286` 到 `-0.0233`**（33 帧去均值的独立白噪声理论均值约 `-1/32 = -0.03125`），32 阶均值约 `-0.031`；
     * BND 同批数据的 `max_{k=1..32} R(k)` 为 **`+0.302` 到 `+0.755`**（lag 8/16/24 出现显著正周期峰，如 `R(8)` 在阴影通道达 `0.68–0.71`）；
     * HashNoise 纯采样离线仿真（`u0` 标量，`N=16384` 像素）同口径 `max R(k) = +0.0036`、`mean R(k) = -0.0189`（lag 1 负相关约 `-0.40` 属有益抗相关）。

5. **冻结硬判据清单**：

   **(a) 非重复与整图周期（8 通道全查）**
   - 33 帧 `.raw` 全文件字节 SHA256 去重数 `uniqueFrames == 33`；
   - 按整文件字节完全相等统计 lag 8 / 16 / 32 的整图相同对数：`lag8 == 0`（分母 25）、`lag16 == 0`（分母 17）、`lag32 == 0`（分母 1）。

   **(b) 空间 128 像素平移重复（仅 5 个 `dir` 纯方向通道作硬判）**
   - 在第 0 帧只统计两像素均在 `F` 内的有效像素对，比较 8 字节原始像素是否完全相同：横向偏移 `(dx=128, dy=0)` 与纵向偏移 `(dx=0, dy=128)` 的相等占比均须 `< 0.0001`（即 `<0.01%`），且每个方向比较分母须 `>= 5000` 对（JSON 记录分子分母；`PCG` 历史实测分子均为 0）。
   - `RTAO`（u8 量化固有重复，PCG 上实测约 0.92）、`RTSSS`、`QualityGI` 的同项比值仅作普通观测写入 JSON，不参与 `hardCriteriaAllPass`。

   **(c) 逐像素时间自相关（8 通道全查，核心时间判据）**
   - 对全部 8 通道同时满足：
     - `max_{k=1..32} R(k) < 0.05`（正相关上限，阻断周期滞留）；
     - `mean_k R(k) < 0.0`（32 阶平均自相关必须非正净相关趋势，同时保留负相关收益）。
   - JSON 中记录每通道完整的 `R(1)..R(32)` 数组与 `min R(k)`（`min R(k)` 只观测不设下限，不因 LD 负相关判失败）。

   **(d) 跨效果同帧相关性（基于时间中心残差 `e`，消除静态光照/几何底图）**
   - 三组配对：① `RTR` vs `RTGI`（同一 `Pair` 捕获内相同 `s`）；② `DirectionalShadow` vs `PointShadow`；③ `RTAO` vs `RTSSS`。配对 ②③按各自 `*_manifest.txt` 的 `step` 与 `cameraFrame` 记录对齐（已核实 7 份 manifest 的 `cameraFrame` 均为 `17..49` 连续序列，重叠 33 帧），要求重叠帧数 `>= 32`。
   - 在每个重叠帧 `t` 上取两通道固定有效像素交集 `F_A ∩ F_B`（交集像素数须 `>= 4096`），计算残差 `e_A[p,t]` 与 `e_B[p,t]` 的跨像素 Pearson 相关系数，再取所有重叠帧上的最大绝对值 `maxAbsCross`；三组配对全部要求 `maxAbsCross < 0.05`。
   - 参考：PCG 实测 RTR-RTGI `0.0205`、DirShadow-PointShadow `0.0170`；BND 实测 DirShadow-PointShadow `0.6756`。

   **(e) 空间残差相邻相关健康检查与功率谱存档**
   - 5 个 `dir` 通道硬判：在第 0 帧时间中心残差 `e[p,0]` 上统计满足 `p∈F` 且右邻 `p+1∈F` 的相邻对 Pearson 相关 `rhoX_res`，要求 `abs(rhoX_res) < 0.05`（PCG 实测 `-0.0011` 至 `-0.0085`）。派生 `u8/f16lum` 通道只作观测记录。
   - 每通道输出第 0 帧去均值标量场（无效像素残差置 0）的 2D FFT 径向平均功率谱 JSON（`RadialSpectrum_HashNoise.json`）与曲线 PNG（`RadialSpectrum_HashNoise.png`，带白噪声平坦参考线）归档进仓库 `validation/HN-B3/` 与外置证据目录。**取消** `Cov<0`、`rho(2)<0.95`、低频低于白噪三条蓝谱判据，明确 HashNoise 不承诺屏幕蓝谱。

   **(f) Classic 8 相位对照保留（`HN-CLASSIC-01`）**
   - 在 `HN-B2-After-Classic/raw/` 中读取下列 4 个精确模板（`s=0..32`，按整文件字节相等统计）：
     * `RTRFull_Classic_%02d_cb0.raw`
     * `RTGIHalf_Classic_%02d_cb0.raw`
     * `DirectionalShadow_Classic_%02d_cb0.raw`
     * `RTAO_Classic_%02d_cb0.raw`
   - 四个序列均须满足：lag 1 相同对数 `0`（分母 32）、lag 8 `25`（分母 25）、lag 16 `17`（分母 17）；lag 32 相同对数 `1`（分母 1）作附加记录。

`Measure-HNHashNoise.py` 的 `hardCriteriaAllPass` = 硬判据 0 全满足 且 (a)(b)(c)(d)(e)(f) 的全部硬判子项均为 `True`。`HN-B3` 三态判定：若 `hardCriteriaAllPass == True` 且采集 XML/保护资产/`Evidence.sha256` 密封核验全部通过 → **通过**；若 XML/证据不完整或触发硬判据 0（含 RTSSS 夹具仍全零）导致不可测 → **证据不足、记待核对**；证据完整且可判但任一硬判算术项为 `False` → **FAIL**。

#### 5.2.5 `HN-B4`（真实 GPU RR evaluate 与画质/性能实跑门）

1. **夹具与工具**：
   - 复用 `10` 的图形化实跑结构，但驱动改名为 `HNB4LiveDriver`（从 `PLAN/10/.../validation/tools/BNB4LiveDriver.cs` 复制到 `PLAN/11/.../validation/tools/HNB4LiveDriver.cs` 并修改类名与探针断言字段），运行脚本 `Run-HNB4Live.py` 自动暂存到插件 Editor 目录、设环境变量 `GLX_HN_B4_OUT`（驱动与运行脚本统一固定使用该环境变量名指向本轮外置证据目录）、非批处理 `-force-d3d12 -executeMethod HNB4LiveDriver.Start` 运行并在退出后删除临时 `.cs` 与 `.meta`、核对保护资产。驱动 `.cs` 与暂存运行时 `.cs` 字节 SHA256 记入证据。
   - 场景与开关夹具沿用 `10` 已验证夹具：克隆管线资产开 `supportRayTracing`/`supportMotionVectors`/`supportSSR`/`supportSSRTransparent`、相机开 RayTracing/SSR、运行期注入全局 Volume 使 SSR `tracing=RayTracing`（产生 HitDistance）、Exposure Fixed、相机分辨率/窗口固定；驱动路径在 Run Summary 写明。
   - **本机 SDK 事实（脱敏记录）**：项目内置官方签名 Streamline v2.14.16 DEVELOPMENT 二进制，`nvngx_dlssd.dll` 310.9.16.0，App ID `0` 带开发版水印；当前磁盘无正式 production App ID。因此本机可完整判定“运行稳定性与采样索引策略硬判据”，但“正式授权生产环境签收”子项如实记 `证据不足、记待核对`（除非 Owner 在跑前提供正式 SDK 与 App ID 并满足条件）。

2. **运行硬判据（本机即可判定通过/FAIL）**：
   - 连续 RR 实跑 **≥ 1,000 帧**（目标与 `10` 一致跑 1,100 帧窗口）：`nativeEvalDelta`（DLSS-RR native evaluate 计数增量）等于采样帧窗口帧数（≥1,000）、`activeModeRRFrames` 占比 `100%`、`rrEnabledFrames` 占比 `100%`、`quarantinedFrames = 0`；`missingProducers = 0`、`coverageRejected = 0`、`admissionReject = 0`、`backpressureTimeout = 0`、`invalidReceipt = 0`、`deviceRemoved = 0`；日志无 `0xc0000005` 与未处理异常崩溃。
   - Classic ↔ RR 热切换 C1 → R1 → C2 → R2 各至少 2 轮，每轮到达目标状态；切换探针断言：
     - 每次切到 Classic：所有采样 pass 探针 `directionSampleMode`/`qualityDirectionSampleMode` 为 `0`，`IndexBase` 符合 Classic 原公式（Shadow 检查 `directionSampleIndexBase == frameIndex*numSamples + sampleIdx` 原式，Quality 为 `frameIndex%8 * sampleCount` 原式，与 `10` 原断言口径一致）；
     - 每次切到 RR：RTR/RTGI/AO/Quality 探针 `mode == 1`，Shadow/SSS 探针 `mode == 2`（驱动按实际读取的通道记录期望表），RR `IndexBase` 为当前相机帧计数低 31 位 `F & 0x7fffffff`（允许同帧内不同 pass 一致取值，不与 68 等旧 `dimBase` 常量绑定）。

3. **画质与性能 A/B 观测项（阈值未在跑前冻结的指标只作观测，不冒充硬通过；对比基线固定为 `2ac5695` PCG3D 基线）**：
   - 对比臂选择：HashNoise BND 替代后的主对比参照为 PCG3D 基线（因为 HashNoise 同属逐像素去相关随机流，最有意义的直接参照是现有 PCG3D RR 输入）。可直接复用已密封 `E:/DLSSRR-Evidence/BN-B4-PCG-Baseline-03` 的 PCG 基线统计（其证据哈希与 `Analyze-BNB4.py` 输出一并引用），并在 Run Summary 注明两臂驱动版本差异（驱动仅改了探针断言字段名、采样循环与抓帧窗口不变——须用代码核对确认采样/抓帧逻辑字节或语义一致，否则补采 `2ac5695` PCG 臂到 `HN-B4-PCG-Baseline`）。若补采，临时 `git checkout 2ac5695` 限定白名单生产文件并在 `try/finally` 中恢复原字节（验证 `RESTORED_OK True`）。
   - 固定记录指标：静态相邻帧亮度差 MAD 比、动态相邻帧亮度差 MAD 比、静态配对 PSNR 均值与块 SSIM、32 帧时域均值图 PSNR/块 SSIM、单帧相对自身 32 帧均值残差 PSNR、最终均值图高通信号在 lag 127/128/129 的相关系数（观察 128 网格周期是否消除——HashNoise 预期 lag128 与邻域 lag 相近、无异常尖峰）、`telemetry.csv` `ContinuousRR` 段 `wallMs` mean/median/p95/p99 与基线比。
   - 目视检查输出 32 帧均值图、4 倍差值图以及若干单帧/相邻帧差值图（Raw readback 上下颠倒如与基线一致则双臂一致处理并注明），检查是否出现噪点斑块、网格、闪烁条纹或拖尾。
   - 性能若需精确到方向生成 pass 的 GPU 耗时，用 Nsight Graphics 抓帧；未抓 Nsight 时如实写“无单 pass GPU 精确耗时，wallMs 受 GPU 频率/后台负载波动影响”，不把 wallMs 差异写成采样核 GPU 成本结论。

### 5.3 验收汇总文件格式（`BarrierSummary.md` 与 `RunSummary.md` 职责）

- `BarrierSummary.md`：一张表列出 `HN-B0`..`HN-B4` 三态结论、核心事实数字、外置 `Evidence.sha256` 的 SHA256（每个目录逐一列出）、仓库内证据相对路径；`HN-B4` 须把“运行硬判据结论”与“正式 SDK 生产签收状态”写清楚，合并三态按 `DESIGN.md §5.1` 规则取最保守未达项（若运行硬判据通过但正式 SDK 未满足，则 `HN-B4` 整门三态记 `证据不足、记待核对`，并在核心事实中写明运行子项通过——与 `10` 口径一致，不发明第四态）。
- `RunSummary.md`：§1 环境（脱敏，SDK/驱动/显存版本如实记录）、§2 命令（完整可复现命令与 filter 列表、离线脚本命令）、§3 结果详情与根因分析（含 B2 528/198 分类全量结果、B3 每通道指标表及与 PCG/BND 历史证据的只读对照表、B4 观测表与限制）、§4 资产与提交纪律核对（保护资产前后哈希一致、`git diff --name-only` 白名单核对、临时文件清理、`git log` 提交记录及是否 push）。

---

## 6. 风险、已知限制与下一轮 Goal

### 6.1 风险与缓解

1. **LD 模式的负时间相关在真实 BRDF/复杂几何上的行为与代理仿真不同**：
   - 代理仿真中 LD `dir.x` 正相关 `<0.006`、时间均值方差比 ~`0.038`，但真实高光 GGX、遮挡二值可见性与递归 BRDF 是非线性映射。若 B3 实测某 LD 通道的逐像素时间自相关判据 `R(k)`（`max_{k=1..32} R(k)` 或 `mean_k R(k)`）超标，按三态如实判 FAIL，不在跑后改公式凑阈值；届时可供 Owner 选择的预案是把该 lane 的 C# mode 从 `1` 改为 `2`（White，`HN-SAMPLER-01` 两模式均已实现且绑定接口不变，仅需 Owner 授权微调 `HN-STREAM-01` 表并重跑相关门）。
2. **32-bit 纯 ALU 成本**：LD 对含 1 次 32 次迭代的 `[unroll]` Sobol dim1 展开（约百条整数指令）与若干次 32-bit 乘法哈希，无纹理采样；相比 BND 每次 `float2` 6 次纹理读取消除了纹理带宽，但 ALU 指令增加。B4 记录 wallMs 观测与（若抓 Nsight）方向生成 pass GPU 耗时，供性能决策。
3. **RTSSS 材质 stencil/扩散 profile 匹配**：若 `HDMaterial.SetDiffusionProfile` 与运行期 SSS profile 哈希表不兼容导致 SSS stencil 已设但 RTSSS 输出仍为零，先核对 SSS Volume 的 diffusion profile 列表与 GBuffer SSS mask 读回，再按夹具健康判据（有效像素 ≥4096、方差 >1e-4）判定；不达标如实记证据不足/FAIL，绝不把全零缓冲的“无相关”当通过。
4. **测试先行编译顺序**：Phase A 改测试时 `RRBranchTests` 不可直接以强类型字段访问尚未加入生产 `RRBranchProbe` 的新字段（统一用既有 `ReadProbeInt` 反射辅助），否则 Phase A 基线采集会因 C# 编译失败无法运行。

### 6.2 契约外后续扩展边界（不在本轮实施）

- `HN-EXT-SUBSAMPLE`：稀疏像素子采样掩码与合成权重链路（见 `HN-SUBSAMPLE-01`）。
- LD lane 的逐像素 `activeIndex` 多子样本步进优化（`subSampleCount` 打包）：若未来需要像 RTXPT 那样在 `subSampleCount > 1` 时合并 `activeIndex = sampleIndex * subSampleCount + subSampleIndex`，须另立契约并验证多 spp 下 lane 不重叠。
- 若未来改回混合蓝噪声方案，须由 Owner 重新立项，不得直接修改本文或 `10` 的已冻结历史结论。

---

## 附：下一轮 Goal（可直接粘贴的 Goal 指令文本，非第二契约定义）

以下 Goal 文本只引用本文 `HN-*` 契约 ID 与基线标识，不复述阈值/公式；所有数值与判据以本文 `DESIGN.md` 为唯一来源。正式发出下一轮 Goal 时把 `<本文 docs commit>` 与 `<DESIGN.md LF-SHA256>` 替换为实际提交后的值。

> 以 `E:\GitHub\Glx.Custom_HDRP` 仓库 `main` 上提交 `<本文 docs commit>` 中的 `Custom_HDRP/PLAN/11-HDRP_RayTracing_HashNoise/docs/DESIGN.md`（下文简称 `HN DESIGN`，LF 归一 SHA256 `<DESIGN.md LF-SHA256>`）为唯一生效契约。严格只查不改该文件与 `PLAN/02`、`PLAN/03`、`PLAN/10`（若发现契约错误须停下向我汇报，未经授权不得修改）。
>
> 按 `HN-SCOPE-01` 白名单完成 `HN-T-01`..`HN-T-06`：采用方案 2（RTXPT 路线）的 HashNoise 采样——`RaytracingSampling.hlsl` 实现 `HN-SAMPLER-01` 的纯 ALU `SampleRayDirectionHashLD`（逐像素独立哈希 scramble 种子 + 完整 32-bit `sampleIndex` 低差异 Owen-Sobol dim0/dim1，不做索引预哈希或 `&255` 截断）与 `SampleRayDirectionHashWhite`（白哈希链），并由共享入口 `SampleRayDirection` 按 `_RayDirectionSampleMode` 集中分流：`0` 透传现有 `SampleRayDirectionBND` 给 Classic（`GetBNDSequenceSample` 与 `SampleRayDirectionBND` 函数体一字不改），`1` 走 LD、`2` 走 White（对应 `HN-STREAM-01` lane 表：RTR/RTGI/AO/Quality 为 LD 1，阴影与 RTSSS 为 White 2，独立 `EffectSeed` 分流、Punctual 按光源偏移）；RR 长周期帧号 `sampleIndexBase` 沿用 `hdCamera.GetCameraFrameCount() & 0x7fffffff` 现有 C# 公式，不改全局 `_RaytracingFrameIndex`；`DimBase` 恒 0；消费端 8 个 Shader 只调 `SampleRayDirection`，模式分支只留在共享入口函数内；不启用稀疏子采样图案（`HN-SUBSAMPLE-01`）。同步 `RRBranchProbe`、`RRCallsiteTests`、`RRBranchTests`、`ProductionGuideCaptureTests.cs` 并给 `CaptureBN` 的 SSS 分支补齐运行时 SSS 材质几何夹具。
>
> 严格执行两阶段证据顺序：Phase A 先只改测试文件（`RRBranchTests` 对新增探针字段用反射 `ReadProbeInt` 保证编译）、生产代码保持原字节不变，跑 `HN-B2` Classic 基线 2 轮并密封（固化 `RRBranchTests.cs` SHA256 到 `ControlInputs`）；Phase B 再改生产 Shader 与 C#，若 Phase B 动了 `CaptureBN` 采集代码则必须重采基线。
>
> 按 `HN-BAR-01` 依次执行 `HN-B0`（D3D12/D3D11 编译零警告、FindKernel、静态守卫）→ `HN-B1`（PlayMode 25 例或跑前声明的精确总数全过、不加 `-quit`）→ `HN-B2`（补采 After 2 轮，528 个采样/信号缓冲逐字节相等 + 198 个光照缓冲 ULP 包络达标）→ `HN-B3`（7 个 Noisy 精确 FullName Explicit，用 `Measure-HNHashNoise.py` 按契约 8 通道表测量非重复、5 个纯方向通道固定掩码 128 平移重复率、逐像素时间去均值自相关 `R(k)<0.05`（`k=1..32` 全部阶且 32 阶均值 `<0`）、时间中心残差跨效果 Pearson `<0.05`、纯方向残差空间相邻相关 `<0.05` 与非退化健康门，以及 Classic 8 相位 `0/25/17` 复核）→ `HN-B4`（非批处理 D3D12 实跑 ≥1000 帧 RR native evaluate 与 Classic↔RR 热切换 mode/索引断言、画质与 wallMs 观测）。本机为 Streamline DEVELOPMENT App ID `0` 时，`HN-B4` 整门按契约记“证据不足、记待核对”并写明运行子项结论，不伪称正式生产签收。
>
> 每次 Unity 运行前后备份核对 6 个保护资产与 `ProjectSettings.asset` 字节哈希，恢复 `EditorSettings.asset`，清理临时探针脚本与 `.meta`、杜绝测试残留资产；外置证据放 `E:/DLSSRR-Evidence/HN-*` 并自密封 `Evidence.sha256` 回验，入库归档到 `PLAN/11-HDRP_RayTracing_HashNoise/validation/`，产出 `BarrierSummary.md`、`RunSummary.md`、`ExternalEvidenceIndex.json`，按三态口径（通过 / 证据不足记待核对 / FAIL）汇报。提交纪律：docs 与代码分开 commit、精确 `git add` 白名单、绝不 push；未达全部门（除 B4 仅因正式 SDK App ID 缺失而待核对、且 `HN-B0`–`B3` 与 B4 运行硬判据全过）前不提交代码/测试，除非我明确授权检查点。任务完成后自行实跑验收并汇报各门证据哈希与提交哈希。

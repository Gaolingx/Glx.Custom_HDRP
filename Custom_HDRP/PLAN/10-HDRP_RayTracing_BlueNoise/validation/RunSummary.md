# BN Run Summary（单次完整执行记录）

## 1. 环境（脱敏）

- 操作系统：Windows（x64，版本 10.0.20348 内核标识）。
- Unity：`2022.3.62f1`，路径 `D:/Program Files/Unity/Hub/Editor/2022.3.62f1/Editor/Unity.exe`。
- 图形 API：批处理回归与采集 `-force-d3d12`（日志 `Direct3D 12 [level 12.1]`）；D3D11 编译检查 `-force-d3d11`。
- GPU：`NVIDIA GeForce RTX 5060 Ti`，驱动版本 `32.0.15.9597`。
- HDRP 内嵌包：`Packages/com.unity.render-pipelines.high-definition@14.0.12`（Unity 逻辑导入路径 `Packages/com.unity.render-pipelines.high-definition/...`）。
- Streamline / RR 环境：项目内置官方签名 Streamline v2.14.16 DEVELOPMENT 二进制，`nvngx_dlssd.dll` 310.9.16.0，App ID `0`，带开发版水印；磁盘上无正式 production App ID。因此 `BN-B4` 的环境前提不满足“正式授权生产 SDK App ID”要求，如实记录为待核对而非正式签收。
- 场景与夹具：Sponza `Sponza_2.unity`（哈希 `60f2ffb9...`，所有轮次一致）；Classic/Noisy 采集相机 256×256 中心裁剪、预热后 `cameraFrame % 64 == 16` 对齐、连续 33 帧、每帧 `camera.Render()` + `AsyncGPUReadback.WaitAllRequests()`；B4 使用克隆管线资产开启 RayTracing/MotionVectors/SSR 等开关，运行期注入全局 Volume（SSR `tracing=RayTracing` 产生 HitDistance、Exposure Fixed）。

## 2. 命令（可复现）

批处理统一经 `validation/tools/Run-BNBatch.py` 执行，自动完成：
- 6 个保护资产跑前哈希与跑后比对（不一致则从主备份恢复原始字节）；
- `Protected.before.sha256`、`Protected.after.sha256`、`ControlInputs.sha256`、`Command.txt`、`RunMeta.json` 与 `Evidence.sha256`（自密封并回验）。

典型命令模板（完整命令与参数原文见各外置证据目录 `Command.txt`）：

1. 编译导入门：
   `Unity.exe -batchmode -projectPath <PROJECT> -force-d3d12 -quit -logFile <LOG>`（`Run-BNBatch.py --compile-only`；D3D11 为 `-force-d3d11`）。
   强制重导入与 kernel 解析：`Run-BNB0ComputeCompile.py --api d3d11|d3d12`（临时暂存驱动至插件 Editor 目录，退出后删除 `.cs` 与 `.cs.meta`）。
2. `BN-B1` 定向回归（无 `-quit`）：
   `Unity.exe -batchmode -projectPath <PROJECT> -force-d3d12 -logFile <LOG> -runTests -testPlatform PlayMode -assemblyNames Unity.RenderPipelines.HighDefinition.Runtime.Tests -testFilter UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRCallsiteTests;UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRCameraGateTests -testResults <XML>`
3. `BN-B2` / `BN-B3` Explicit 精确方法列表：
   `-testFilter` 使用基线 `RunMeta.json` 中的精确 FullName `;` 列表（Classic 10 个 `BNB2*Classic`、Noisy 7 个 `BNB3*Noisy`），环境变量 `GLX_RR_TEST_DUMP_DIR` 指向各臂独立外置 `raw/` 目录。
   `BN-B2-Baseline-Classic-Repeat` 通过在临时脚本中备份改动文件、`git checkout HEAD` 临时还原 17 个生产/外部测试文件、`try/finally` 恢复原字节的方式采集；恢复后逐字节哈希验证 `RESTORED_OK True`，静态守卫复查 `staticGuardPass=true`。
4. `BN-B4` 图形化实跑（非批处理）：
   `Unity.exe -force-d3d12 -projectPath <PROJECT> -executeMethod BNB4LiveDriver.Start -accept-apiupdate -logFile <LOG>`（`Run-BNB4Live.py` 自动暂存与清理 `BNB4LiveDriver.cs`，环境变量 `GLX_BN_B4_OUT` 指定输出目录）。
5. 离线脚本（全部纯 Python 标准库）：
   - `BNStaticCheck.py`：静态契约与符号守卫。
   - `Measure-BNBlueNoise.py`：B3 非重复、Pearson、协方差、`rho(2)/(4)`、纯 Python radix-2 2D FFT 径向功率谱及 PNG。
   - `Analyze-BNB4.py`：B4 wallMs、PSNR、块 SSIM、闪烁能量与 128 lag 相关分析。

## 3. 结果详情与根因分析

### 3.1 `BN-T-01`..`BN-T-04` 实施核对

- 9 个 Shader 文件：统一 `SampleRayDirectionBND(uint2 pixel, uint sampleIndex, uint dimension)` 纯 `GetBNDSequenceSample` 调用（`.x=d, .y=d+1`），删除全部 `RRDirectionSample`、`PackRRQualityGISample`、`IndirectRayDirectionSample`、`GetShadowDirectionSample`、`ReflectionSample` 与 `_RR*SampleFrame` uniform 及模式分支；面光两 kernel、SSGI、Quality RTR `.raytrace` 未触碰。
- 7 个运行时 C#：集中声明一次 `s_DirectionSampleIndexBase` / `s_DirectionSampleDimBase`；Classic `IndexBase` 取 `m_ShaderVariablesGlobalCB._RaytracingFrameIndex`（Shadow/SSS 在循环内以 `directionFrameIndex` 快照与 `_RaytracingNumSamples` 计算，紧跟 `ConstantBuffer.PushGlobal` 后下发 `IndexBase`/`DimBase`）；Perf RTGI 在半/全分辨率分支外均绑定；`RRBranchProbe` 字段更名并加 `*DimBase`。
- 测试更新：`RRCallsiteTests` 更新两处断言并新增 `ConsumerAgnosticBNDSamplerContract`（总计 8 例）；`RRBranchTests.cs` 仅更新非采集方法 `MeasureFreshNoisyShadow` 中 2 处旧探针字段断言引用（逆向还原后文件 SHA256 精确等于基线冻结值 `766a5f24...`，证明 `CaptureBN` 逐字节未动）；额外测试 `ProductionGuideCaptureTests.cs` 同步更名字段断言并记录于 `ExtraTestFiles.md`。

### 3.2 `BN-B0` 过程记录

- 首轮编译（`BN-B0-Compile-D3D12`）因误把 `m_ShaderVariablesRayTracingCB._RaytracingFrameIndex`（位于 `ShaderVariablesGlobal`）写成 `ShaderVariablesRaytracing` 字段报 CS1061（该目录已密封保留作失败审计，不作为通过证据）。修正为 `m_ShaderVariablesGlobalCB._RaytracingFrameIndex`（循环内用 `directionFrameIndex` 快照）后，`BN-B0-Compile-D3D12-02` 退出码 0、Shader 0 警告。
- 第二轮 B1（`BN-B1-PlayMode-02`）契约测试因 `SampleRayDirectionBND` 换行返回与单行断言不匹配失败 → 改为单行返回；第三轮（`BN-B1-PlayMode-03`）因人工笔误拼错过滤类名产生 `total=0`（明确作废，不作通过证据）；第四轮 `BN-B1-PlayMode-04` 25/25 通过。
- D3D11 与 D3D12 强制重导入 + `FindKernel` 探针（最终有效轮次 `-04`）均 `pass=true`、`kernelsCompiled=17`、0 `Shader warning`、0 `potentially uninitialized`。其中 `-03` 因使用带 `@14.0.12` 物理目录路径传给 `LoadAssetAtPath` 导致加载失败（已密封保留审计），改用 Unity 逻辑包路径后通过。B0 的 compute 懒编译观测说明见 `BarrierSummary.md` 备注 1。

### 3.3 `BN-B2` FAIL 根因证据

- 采集脚本等价性证明：当前 `RRBranchTests.cs` 仅 2 行非采集断言含 `dirIndexBase.Value` 替代 `probe.rrShadowSampleFrame`，逆向替换后 SHA256 = 基线冻结 `766a5f248b981d0f321ea04ef5b58da545150beac977668857325ab113cdd99d`；场景 `Sponza_2.unity` 与 `HDRenderPipelineAsset.asset` 哈希两臂相同。
- 原始全量对比：736 个 `.raw` 中 528 个采样信号缓冲（全部 `cb0/cb1/cb2`、`subsurface0`、`composed0`）**528/528 逐字节相同（差异字节总数 0）**。
- 198 个光照 `raw0/resolved0`：基线 vs BND 36/198 相同；同码 BND 复跑同样只在部分帧出现差异；关键对照 **基线 `2ac5695` 自比两跑** 这 198 个文件只有 **67/198** 相同，`RTGIFull raw0` 0/33、`QualityGI resolved0` 0/33，f16 平均绝对差约 `1e-7`（ULP 级）。结论：光照评估阶段存在与采样器无关的 GPU 浮点累加非确定性，全量 `.raw` 零字节差判据在基线自比下亦不可达；采样器 Classic 等价性本身被 528 个方向/采样缓冲 100% 零字节差所证实。按冻结判据字面口径如实判 `BN-B2` 为 **FAIL**，是否将判据修订为“采样方向/随机信号缓冲逐字节相等”交由 Owner 决定。

### 3.4 `BN-B3` FAIL 根因分析（与 PCG 基线同标量对照）

| 通道 / 指标 | BND 实测 | PCG 基线同口径实测 | 冻结判据 | 判定 |
|---|---|---|---|---|
| RTR 33 帧 unique / lag 8,16,32 | 33 / [0,0,0] | 33 / [0,0,0] | 33 且 0/0/0 | 达标 |
| RTGI、Dir/Point/Spot 阴影、AO unique / lag | 全部 33，lag 0/0/0 | 全部 33，lag 0/0/0 | 33 且 0/0/0 | 达标 |
| RTSSS `cb0` unique / lag | 1 / [25,17,1] | 1 / [25,17,1] | 33 且 0/0/0 | 未达标（裁剪区无 SSS stencil 像素、信号全零，夹具证据不足） |
| x128 / y128 重复率 RTR | 0% / 0% | 0% / 0% | <0.01% | 达标 |
| x128 / y128 重复率 RTGI | 100% / 100% | 0% / 0% | <0.01% | **FAIL** |
| x128 / y128 重复率 方向光阴影 | 100% / 100% | 0.001% / 0.001% | <0.01% | **FAIL** |
| x128 / y128 重复率 点/聚光阴影 | 4.66% / 21.89% | 4.66% / 21.89% | <0.01% | **FAIL** |
| x128 / y128 重复率 AO `cb0` | 92.50% / 92.96% | 91.78% / 91.71% | <0.01% | **FAIL** |
| 方向光阴影 `dir.x` 帧 0 最大绝对 Pearson | 0.9189 | 0.0088 | <0.05 | **FAIL** |
| RTGI `1/w` 帧 0 最大绝对 Pearson | 0.9490 | 0.0134 | <0.05 | **FAIL** |
| RTR `1/w` 帧 0 最大绝对 Pearson | 0.9699 | 0.0081 | <0.05 | **FAIL** |
| 跨效果 RTR vs RTGI `dir.x` 最大绝对 Pearson | 0.01257 | 0.00970 | <0.05 | 达标 |
| 跨效果 RTAO vs RTSSS Pearson | 不可测（RTSSS 零方差） | 不可测（RTSSS 零方差） | <0.05 | 证据不足 |
| 蓝谱 `Cov(x,x+1)<0` 与 `rho(2)<0.95`（方向标量 `dir.x` 或 AO 标量） | 多数 `Cov>=0` 或 `rho2>=0.95`（例 RTGI cov=0.00098/rho2=1.0005；DirSh rho2=1.0043） | 同标量口径亦多在 `rho2≈0.99–1.00` | 两者均需满足 | **FAIL**（低频功率比在 RTGI 0.73、DirSh 0.88 低于白噪基线 1.0，但未满足全部三项） |

机制解释（基于源码与实测，不修改采样器、不改阈值）：
1. `GetBNDSequenceSample` 内 `rankedSampleIndex = sampleIndex ^ ranking(pixel)`。契约固定 RR `sampleIndexBase = F`（每帧 +1）。XOR 固定 `ranking` 后，连续 `F` 的低位差结构被保留（如偶数 `F` 与 `F+1` 仅差最低位），Owen-scrambled Sobol 表在这些索引下的空间模板呈高度相关/反相关的周期结构（实测 `frame0 vs 1..5` 相关约 `+0.48, -0.53, -0.78, +0.73, +0.54`），与 PCG 对帧号全比特非线性哈希混合后逐帧近独立（相关 ~0.01）形成鲜明对比。
2. `pixelCoord & 127` 使 128×128 掩码在 256 像素裁剪内天然平铺重复；当维度映射对标量场直接线性（如 RTGI 方向/Dir 阴影 `dir` 分量）时整像素精确重复达 100%。这正是契约 §5.2.4 注中预见的 `pixelCoord & 127` 特性，但冻结的 `<0.01%` 硬阈值未对其豁免，故判 FAIL 而不粉饰。
3. Classic 8 相位复核：Classic `cb0`（RTRFull、RTGIHalf、Directional、RTAO）lag 1 相同对 = 0、lag 8 = 25/25（满额 25）、lag 16 = 17/17，证明 Classic 未被误改为新时间索引。

### 3.5 `BN-B4` 实跑与 A/B 观测

- BND 驱动与 PCG 基线 `BNB4LiveDriver.cs` SHA256 完全一致（`2a66757ccde96124b53d5d24ab7c457375f096f1dd1a5d20913607ef04dc49d6`），Scene 哈希一致；探针自动读取新字段（`newProbeFields=True`）。
- 运行：1100 帧 `nativeEvalDelta=1100`、`activeModeRRFrames=1100/1100`、`rrEnabledFrames=1100/1100`、`quarantinedFrames=0`；`missingProducers=0 coverageRejected=0 admissionReject=0 backpressureTimeout=0 invalidReceipt=0 deviceRemoved=0`；未出现崩溃或 `0xc0000005`。热切换 C1/R1/C2/R2 全部到达目标状态，Classic 索引策略 30/30+30/30，RR 索引策略 30/30+30/30（`dimBase=68`）。
- 画质 A/B（观测/待核对，阈值未在跑前冻结）：
  - 静态相邻帧亮度差 MAD：BND 0.5143 vs PCG 0.5174（比 0.9939）；动态相邻帧亮度差 MAD 比 0.9969。
  - 静态配对亮度 PSNR 均值 44.93 dB（范围 44.25–45.24 dB），块 SSIM 均值 0.9986；32 帧时域均值图对比 PSNR 48.27 dB、块 SSIM 0.9994。
  - 单帧相对自身 32 帧均值残差 PSNR：BND 49.81 dB vs PCG 50.19 dB（BND 残差高约 0.37 dB，与 B3 方向序列帧间相关性偏高方向一致）。
  - 最终均值图高通信号在 127/128/129 lag 的相关系数为 0.1564 / 0.1578 / 0.1579（PCG 0.1531 / 0.1546 / 0.1550），**128 周期未形成异常尖峰**。
  - 目视检查 `StaticMean_full.png` 与 4 倍差值图 `StaticMeanDiff_BNDminusPCG_x4.png`（外置目录 `BN-B4-*/out/...`；图像上下颠倒为原始 readback 行序，双臂一致）：两臂构图与亮度一致，放大差值主要为几何边缘微差，未见蓝噪网格、方向性条纹、拖尾残影或噪点斑块。
- 性能观测：
  - 端到端 `wallMs`（`telemetry.csv` `ContinuousRR` 1100 样本）：BND mean 11.208ms / median 11.067ms / p95 12.339ms / p99 12.918ms；PCG mean 10.637ms / median 10.618ms / p95 12.111ms / p99 12.868ms。均值比 **+5.36%**、中位比 **+4.23%**。
  - 限制：未抓 Nsight Graphics，无方向生成 pass 与 NGX evaluate 的单 pass GPU 精确耗时；主机 wallMs 亦受 GPU 频率/后台负载波动影响（PCG 最低 5.06ms vs BND 最低 8.38ms 提示运行间频率状态不完全一致），因此性能结论记为观测/待核对，供 Owner 决策是否需要 `BN-EXT-01`。

## 4. 资产与提交纪律核对

- 6 个保护资产在所有批次前后哈希与原始基线完全一致；`ProjectSettings/EditorSettings.asset` 被编辑器自动改写后已恢复至 HEAD，最终 `git status` 无 `ProjectSettings` 改动。
- 临时暂存脚本（`BNB4LiveDriver.cs`、`BNB0ComputeCompileProbe.cs`）及其 `.meta` 均已删除；无 `HDGlobalSetttingsTests_*`、`Assets/Temporary` 测试残留资产；临时测试隔离用的 17 个生产文件在基线复跑后 100% 恢复原始字节。
- `git diff --name-only` 仅含 9 个 Shader、7 个运行时 C#、3 个白名单/额外测试文件（共 19 个）；`PLAN/02`、`PLAN/03`、`docs/chat`、`HDRaytracingManager.cs` 均无 diff；`GetBNDSequenceSample` 原函数体未变。
- **未执行 `git add` / `git commit` / `git push`**：因 `BN-B2` 与 `BN-B3` 冻结硬判据未全过，严格遵照“未达全部门前不提交代码”。所有代码改动与 `validation/` 文件保留在工作区，等待 Owner 决定是否修订判据或授权检查点提交。

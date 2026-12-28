# G8 Guide 资源与探针报告 — 2026-12-23

**OPEN，非生产验收。** 契约以 [DESIGN §7.2、C-VAL-01、C-LIFE-01](../../../docs/DESIGN.md) 为准。以下为 [Preview02 XML](../Preview02/Run-20261223-013745-771/HDRPRuntime-PlayMode.xml) 的 Classic 诊断观测，不是生产 readiness、Native tag 或 RR 输出证明。失败与修复见 [RunSummary](../RunSummary.md)。

## 专用 Editor 的 Gate 11 零 evaluate 证据（2026-12-26）

[同链排演](../RunSummary.md#r5b-metering-and-joined-guide-rehearsal--2026-12-26)已在签收 `Sponza_2 / Camera_1` 的固定及自动曝光各一帧验证九个 Guide 的源、默认值和适用范围，匹配实际曝光 writer、带噪 HDR、实际 GPU fence、FP16 回退及实际 Uber。自动切镜保持 `Off/NotSubmitted`，独立继承对照仅接受真实父到子纹理复制。[真实 SDK 分配 A/B](../RunSummary.md#dedicated-editor-bootstrap-tag-lifetime-ab--2026-12-26)清理原 frame token 的标签后资源引用警告为零，但 DLL 卸载仍未闭合。[正式共用执行链的独立零调用对照](../RunSummary.md#dedicated-editor-execution-admission-before-evaluate--2026-12-26)另补自动 cut 不提交、reset 保留及下一合格帧整批／实际 Uber 的前置证据。[正式共用执行链的故障对照](../RunSummary.md#dedicated-editor-execution-handoff-faults--2026-12-26)另覆盖未交接及抑制交接确认两条零 evaluate 分支。[同尺寸格式切换](../RunSummary.md#dedicated-editor-color-format-recreation--2026-12-26)补充实际 DXGI `10→26` 重建、过期描述符拒绝，以及未发布租约在 GPU 完成前拒绝复用；专用 SDK 执行仍限 FP16。上述证据没有证明 SDK 消费、实际 evaluate 后退役、正式 R5b/D10、V4a/V4b/G8 整门或 B2。

### V4a / V4b / G8：专用 FP16 Editor 路径 evaluate 前审定（2026-12-26）

限定原签收 `Sponza_2 / Camera_1`、`0xB1`、640×360、Performance RTR、屏幕空间 SSS 开／RTSSS 关。以下只审定 §10.2 Gate 11 的首次 evaluate 前要求；不把 SDK 消费或真实 RR 输出列为首次调用的前置，也不签收普通宿主、Player、其它材质范围或 B2。

| C-RT | 通过的前置证据 |
|---|---|
| 01 | [固定/自动两个同帧合成 HDR、输入与九路 Guide](file:///E:/DLSSRR-Evidence/RR-R5bStableMetering-w0nxui47/VerifiedDiagnostics.json#L91)，admission 52/108：实际 fresh-noisy 分支无经典降噪/history，BeforePost 源与完整有限 FP16 输入逐位相同。实际绑定曝光 texel、Native 标量和 `scale=1` 同帧核对。 |
| 02 | [固定曝光首个执行入口](file:///E:/DLSSRR-Evidence/RR-FixedExecutionProof-867753_u/VerifiedFixedProof.json#L2)和[自动入口](file:///E:/DLSSRR-Evidence/RR-BeforeEvaluateProof-ndkp97qr/VerifiedDiagnostics.json#L2)验证真实输出描述符、清零哨兵、实际 Native 空间回退、实际 Uber 与匹配栅栏；[未交接/确认未知](../RunSummary.md#dedicated-editor-execution-handoff-faults--2026-12-26)验证两条回退与租约处理；[同尺寸格式切换](../RunSummary.md#dedicated-editor-color-format-recreation--2026-12-26)验证重新分配和过期拒绝。SDK 写入不是这些结果的一部分。 |
| 03 | 同帧原始 resolved source 与独立 R32F 导出逐位相同、硬件反向深度在 `[0,1]`；[真实 tag 预约的逻辑/底层资源对照](../RunSummary.md#sponza-sdk-bootstrap-tag-boundary-and-sss-omission)明确 D32 视图与 typeless backing，不将导出格式当作 SDK tag。 |
| 04 | 同帧 RG16F resolved MV 与 guide 逐位比对，分量有限且在 `[-1,1]`；[ForceNoMotion 实机](C5MotionSentinel01.xml#L2)保证哨兵为正零；[完整三路刚体轨迹](../RunSummary.md#dedicated-editor-full-rigid-replay-rehearsal--2026-12-26)对齐实际抖动和独立投影／遮挡解除。 |
| 05 | GBuffer sRGB 解码的独立参考、线性 FP16 与 stencil 适用像素；天空 `(0.5,0.5,0.5,1)` 逐位相同。 |
| 06 | 同帧 GBuffer2、SSS F0 槽及实际视向参数独立重算 `EnvBRDFApprox2`，正确 α；天空 `(0,0,0,1)` 逐位相同。 |
| 07 | 源 GBuffer 法线/粗糙度独立重算、world normal 与 `perceptual²`，天空全正零。05–07 另有[受限混合 ForwardOnly 正负例](../RunSummary.md#dedicated-editor-mixed-stacklit-forwardonly-guides--2026-12-25)，不扩大签收范围。 |
| 08 | Performance RTR 原始距离与 direction 的有效集合逐像素交叉核对，未命中精确 `0x7F7FFFFF`，固定／自动各 216,409／216,233 命中；Quality RTR 不进入该相机执行配置。 |
| 09 | 实际透明前源与同格式 FP16 Guide 全帧逐位一致，与最终合成 HDR 有差异；mask 全帧已写，未启用折射的签收范围不变，[折射负例仍拒绝在旁路前](../RunSummary.md#dynamic-hdrp-refraction-rejected-before-rr-bypass--2026-12-25)。 |
| 10 | 实际 SSS 前后颜色与 stencil 的差分亮度、非适用像素精确正零；[独立精度控制](../RunSummary.md#sponza-screen-space-sss-formula-and-omission)和[关闭时省略资源/tag](../RunSummary.md#sponza-sdk-bootstrap-tag-boundary-and-sss-omission)。 |

V4a：03–10 加[撤销认证即无录制](../RunSummary.md#dedicated-editor-signed-camera-guide-evidence--2026-12-25)；V4b：01–10 加固定／自动 C5、当前绑定曝光/继承拒绝与安全接受条件及零调用执行回执；G8：以上原始 buffers、确定性逐位默认值、支持态与拒绝态、两种尺寸和格式重建。按冻结 C-VAL-01 item 4 复核通过，允许进入条件授权的唯一专用 R5b/D10；该签收不涵盖使用后退役。`nvngx_dlssd.dll` 驻留独立未闭，正式必须保留并复核实际停机与卸载结果，不能用成功画面代替通过。

## P1 生产 producer / Guide 捕获接线（2026-12-25）

**仅 Editor / Development 构建接线；生产 HDRP 资产 `allowDLSSRayReconstruction` 仍为 `false`，未执行 evaluate、Native ticket 或 Present。** 详见 [RunSummary P1 生产 producer/Guide 捕获接线](../RunSummary.md#p1-production-producer--guide-capture-wiring--2026-12-25)。本节及后续历史记录中出现的 `ready=0` 是 P1 接线前的基线；接线后真实预检在 RT 关闭的 P0 测试资产上给出 `ready=5B` 并只缺 `HitDistance`，在 RT 打开的 Sponza 夹具上达 `ready=5F`。

- `RRGuideCoverageBuilder.Build` 不再剥离 `Deferred|Input`；由 `FinalizeRRPreflight` 的 `RRProductionProducerMask` 按当前帧设置/管线能力提供 ready 位；预检通过 coverage 后填充 viewport 并准备/校验持久 `RRGuideResources` 描述符。
- `RRGuideCapture` 新增生产实例路径：Deferred/Forward 表面 Guide、BeforeTransparency、SSS/RTSSS、DepthMotion/深度、RTR HitDistance，以及 `StopNaNsPass`/`DynamicExposurePass` 之后、`BeforePostSpatialFallbackPass` 之前的 InputColor 捕获。lease 在下一候选预检或 pipeline dispose 退役；capture-only。
- [ProductionGuideCapture01.xml](ProductionGuideCapture01.xml)（1/1）：真实 D3D12 `Sponza_2 / Camera_1`、签收 Profile 认证，帧 1295 `scheduled=5F`，源深度 `D32_SFloat_S8_UInt`、MV `R16G16_SFloat`，输入 `320×240` / 输出 `640×480`。coverage/descriptors 通过后预检仍因 `RR current-frame exposure unavailable or invalid.` fail-closed（`Off/NotSubmitted`、零 viewport/frame），但同帧 9 路 raw + 6 路 mask 已由生产路径捕获。离线校验（`E:/DLSSRR-Evidence/B2-P1-ProductionGuide01/Run06/verify_production_guides.txt`）无错误：Albedo 75,427 适用 / 1,373 天空默认逐位一致，NormalRoughness 长度/范围通过，HitDistance 70,964 命中 / 5,836 精确 `FP32_MAX`，SSS 78 适用 / 76 非零且 mask 外精确零，MV 全 mask 3 且全零，Input/BT 全帧 mask 3 且 76,800 像素全部不同，Albedo/深度 mask 零分歧。这只是生产路径的初始同帧编码/默认值/覆盖核对，不是独立逐字段真值或 C-RT-01..10 完整签收。
- [RRPreflightTests02.xml](RRPreflightTests02.xml)（11/11）与 [SignedProfileSuiteAfterWire01.xml](SignedProfileSuiteAfterWire01.xml)（17/17）覆盖调用方生产者掩码与 P0 套件适配；历史 [SignedProfileSuite17.xml](SignedProfileSuite17.xml) 保留为 `d6f598d` 基线。
- 仍开放：C5 当前帧曝光标量及自动/继承曝光消费、`queueFallbackValidated`/`nativeFallbackValidated`、完整 C-RT-01..10 独立参考、V4a/V4b/G8 签收、Gate 3/4/10/11、真实 B2 PASS；V4b/G8 未因本接线关闭。

## C5 当前帧曝光消费与 C-RT-01..10 生产同帧独立参考（2026-12-25）

**仅 Editor/Development 生产捕获与独立离线复核；生产 HDRP 资产 `allowDLSSRayReconstruction=false`，未执行 evaluate/Native 票据/Present，V4a/V4b/G8 仍未签收。**

### C5 固定/物理曝光消费

- [`HDRenderPipeline.RRDispatch.cs`](../../../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.RRDispatch.cs#L81) 新增 `TryResolveRRExposure`：曝光控制开启且 `TryGetRRFixedExposure` 可确定性解析 Fixed/UsePhysicalCamera 时调用唯一 `DlssRRExposure.TryResolve` 映射得到 `preExposure=E_source*E_apply`、`exposureScale=1`；自动/曲线/不可同帧证明的曝光 fail-closed。`FinalizeRRPreflight` 在 coverage 与 descriptors 通过后消费该标量，`RRPreflight.Evaluate` 继续在 fallback 门之前检查 `preExposure>0 && exposureScale==1`。Editor/Development 测试钩子 `RRPreflight.ExposureObserved` 只观察消费结果，不改变路由。
- [ProductionGuideCaptureC5Exposure01.xml](ProductionGuideCaptureC5Exposure01.xml)（1/1，Run02；Run01 编译失败保留）：真实 D3D12 `Sponza_2 / Camera_1`、签收 Profile 认证，Fixed EV100=2 时生产预检消费 `preExposure=0.2083333`（`1/(1.2*4)`）、`scale=1`，coverage/descriptors 通过后 fail-closed 于 `RR fallback copy/state restore not validated.`；Fixed EV100=-2 消费 `3.3333`；`ExposureMode.AutomaticHistogram` 未解析并以 `RR current-frame exposure unavailable or invalid.` 拒绝，保持 `Off/NotSubmitted`、零 viewport/frame；恢复 Fixed 后重新解析。三阶段均未提交 Native/evaluate。自动常规帧、继承曝光（`useCurrentCamera=false`）与 reset 的 GPU→Native 参数/内容版本证明仍未闭合，继续 fail-closed。
- 同帧 GPU 曝光纹理 witness（Run07，见下）：从实际 `GetExposureTexture` 读回 `R32G32_SFloat` 1×1，红通道 `0.2083333283662796` 与预检消费标量 `0.2083333` 在测试内直接比较通过，绿通道 EV100=`2.0`；这是实际 GPU 写入值，不是同帧自动曝光可用性证明。
- [ProductionGuideCaptureC5PhysInherited01.xml](ProductionGuideCaptureC5PhysInherited01.xml)（1/1，Run03；Run01 编译失败 `CS0266` 与 Run02 仅含基础日志的运行均保留）：真实 Sponza 上 `UsePhysicalCamera`（f/8、1/32 s、ISO 200、补偿 0）解析 `EV=10`、`observed=0.0008138021` 与独立 `1/(1.2*2^EV)` 一致，`scale=1`，仍 fail-closed 于 `RR fallback copy/state restore not validated.`；将当前 HDCamera 设为继承曝光（`SetParentCamera(self,false,0)` 使 `useCurrentCamera=false`）后，`resolved=False`、拒绝 `RR current-frame exposure unavailable or invalid.`，保持 `Off/NotSubmitted`，零 viewport/frame；同帧独立参考 verifier 再次 `PASS`（`errors []`）。
- [ProductionGuideCaptureC5Reset01.xml](ProductionGuideCaptureC5Reset01.xml)（1/1）：`TryResolveRRExposure` 把唯一 `DlssRRExposure.TryResolve` 的 reset 输出保留到 `RRPreflightInputs.exposureReset` 与 Editor/Development 观察钩子；在真实 Sponza 显式设置 `HDCamera.resetPostProcessingHistory=true` 后，Fixed 帧观察 `resolved=True reset=True scale=1 exposure=0.2083333`，仍 fail-closed；同帧参考 verifier `PASS`，回归 [RRPreflightTests05.xml](RRPreflightTests05.xml) 11/11。自动常规帧/reset/camera cut 的实际 RR/Classic 亮度比与 evaluate 消费仍待 R5b/D10。

### C-RT-01..10 完整独立参考（除 C-RT-02 输出）

- [ProductionGuideCaptureSameFrameRefs01.xml](ProductionGuideCaptureSameFrameRefs01.xml)（1/1，Run07；Run01–Run06 中间失败/迭代保留）与离线 [verify_sameframe_references.py](file:///E:/DLSSRR-Evidence/B2-P1-SameFrameRefs01/verify_sameframe_references.py)（Run07 `PASS`）：生产路径在真实 Sponza 帧 1464 捕获输入 `320×240`、输出 `640×480`、颜色 `B10G11R11_UFloatPack32`、`scheduled=5F`、`sourceDepth=D32_SFloat_S8_UInt`、`sourceMotion=R16G16_SFloat`。Editor-only 参考钩子额外读回同帧 GBuffer0/1/2、opaque stencil、独立 compute 转换的 [原始深度](file:///E:/DLSSRR-Evidence/B2-P1-SameFrameRefs01/Run07/WPG_Production_31274_1464_2a9fb327636243dbaa629db39f6c26f6/ref_meta.txt)（`RRDepthReference` kernel；原先 PS `_RRFixed` 读取 depth-stencil 只得到左上 16×16 常量，已保留在 Run03/Run04 失败记录）、resolved MV、SSS 前后 HDR 颜色、透明前后 HDR 颜色、BeforePost input source、RTR 原始距离/方向及运行时 `_TransmissionTintsAndFresnel0` 表（profile count=2，槽 0/1 F0 均 0）与 `pixelCoordToViewDirWS` 行主序矩阵。动态分辨率下 RTHandle 源纹理按输出 `640×480` 分配，实际输入视图区位于左上 `320×240`；参考与 Guide 的索引按该布局逐像素对齐。
- 离线独立复核结果（`errors []`）：C-RT-01/09 InputColor/ColorBeforeTransparency 全帧 mask 3、Guide 与对应源在左上视图区逐位相同；Input 全非零且与 BeforeTransparency 有 4 像素贡献差，两路同格式 `B10G11R11`。C-RT-04 resolved MV 逐位映射，76,800 像素全非哨兵（本帧无 `forceNoMotion` 哨兵；哨兵公式分支保留）；C-RT-03 独立 compute 深度与 Guide Depth 逐位一致（54,146 个不同深度，范围 `[0, 0.10128737]`）。stencil/覆盖：天空 1,373、Albedo 适用 75,427、SSS 适用 78、Hit 71,964 命中/5,836 未命中，Albedo/SSS/Hit mask 与参考集合零分歧；天空三路 Guide 默认值逐位精确（Albedo `(0.5,0.5,0.5,1)`、Specular `(0,0,0,1)`、NormalRoughness 全 0），适用像素 alpha 精确 1。C-RT-05 Albedo 按 GBuffer0 sRGB 解码比较，理想 IEC CPU 公式最大差 `0.00187985`（本帧阈值 `0.0025`；先前 LayeredOriginal02 已记录实际 D3D SRV 解码与理想公式差 `0.000966541013`，本轮未另采 float32 SRV 反算，故不作更强逐位 IEC 声明）。C-RT-07 normal oct 解码与 linear roughness 最大差 `0.000488359` / `0.000483588`，全部在 FP16 ULP 界内。C-RT-06 标准 F0（GBuffer2 `FastSRGBToLinear`）与 Transmission/SSS 槽（运行时 F0 表）经 `EnvBRDFApprox2` 全像素重算最大差 `0.000488123`，在 FP16 ULP 界内；非标准 307 像素的槽位 0/1 F0=0 由同帧运行时表读回证明。C-RT-10 从同帧 SSS 前后 HDR 颜色按 Core 14.0.12 线性亮度权重重算 `after-before`，78 适用/75 非零，最大差 `0.649094`（非零幅值约 1031 处 R16F 向零转换，在 1.5×FP16 ULP 内；非适用精确正零）。C-RT-08 用原始 RTR 距离与方向 `w` 独立判定命中，71,964 命中与源逐位一致、5,836 未命中精确 `FP32_MAX`，最大命中距离 25.18424。
- 回归：[RRPreflightTests03.xml](RRPreflightTests03.xml)/[RRPreflightTests04.xml](RRPreflightTests04.xml) 11/11、[SignedProfileSuiteSameFrame01.xml](SignedProfileSuiteSameFrame01.xml) 17/17、[RRCallsiteTests02.xml](RRCallsiteTests02.xml) 7/7、[RRGuideContractTests02.xml](RRGuideContractTests02.xml) 2/2；C5 运行后的 [Preflight02](file:///E:/DLSSRR-Evidence/B2-P1-C5Exposure01/Preflight02/RRPreflightTests.xml) 与 P0Suite01 亦为 11/11、17/17。
- **未闭合**：C-RT-02 RR 输出/fallback 内容（无生产 evaluate/host）、fresh-noisy 证明（`ActiveMode=Off` 时 RTR Classic 降噪仍运行，InputColor 源仍缺 clean noisy 语义签收）、AlphaTest/Forward/特殊材质的生产同帧覆盖、C5 自动/继承曝光与同帧可证明性、生产 queue/native 两条回退、V4b/G8 与 Gate 3/4/10/11。本结果证明生产捕获与独立参考一致，不替代上述门或真实 B2。

### C-RT-02 托管回退到实际 Uber 输入

[D3D12 PlayMode 4/4](C5UberInput01.xml#L2) 中的 Sponza 帧 1516：同相机、同世代的候选 Input/Fallback/Output 描述符分别匹配实际操作数，三个资源不别名。Uber `_InputTexture` 绑定的是由持久 Output 写入的 HDRP 适配纹理，消费视口 `640×480`。独立读回验证 Input 的 2× point 放大与 Fallback、持久 Output 和 Uber 输入的 307,200 个 `B10G11R11` 像素逐位一致，非有限像素为 0。GPU 曝光纹理和该帧候选的 `preExposure` 均为 `0.208333328`（EV100 2，`scale=1`，0 FP32 ULP）。[原始读回与哈希](file:///E:/DLSSRR-Evidence/B2-C5UberInput01/Evidence.sha256)。

仅验证 Editor 托管预填、实际 Post 绑定和固定曝光；无 Native 交接、SDK 写入或实际 Native fence，不签收 C-RT-02 的生产回退或 V4a/V4b/G8 整门。

[D3D12 父子曝光对照 1/1](C5InheritedGpu02.xml#L43)：帧 1461 使用父相机 EV100 −2，父纹理和不同子纹理的两个 FP32 字段逐位相同，乘数 `3.33333325`，不是子相机固定 EV100 2 的 `0.208333328`。子相机仍在曝光门 `Off/NotSubmitted`，零批次／viewport／frame 尝试；RR reset 待消费，HDRP 未被再次强制 reset。这证明 GPU 继承及拒绝，不证明票据承诺前的标量或 SDK 消费。[首轮](C5InheritedGpu01.xml#L52) 因跨帧测试相机历史被回收、未进入继承分支而失败；复测仅保留夹具历史，未改 HDRP 曝光策略。[复测证据](file:///E:/DLSSRR-Evidence/B2-C5InheritedGpu02/Evidence.sha256) 包含帧 1451 的 Guide 原始数据和独立复核（C-RT-01/03–10，`errors []`）；不把该静态帧与继承帧拼成一份正向证据。

### C-RT-04 生产同帧 ForceNoMotion 哨兵

[D3D12 PlayMode 1/1](C5MotionSentinel01.xml#L2) 在真实 `Sponza_2 / Camera_1` 帧 1446（输入 `320×240`、签收 Profile、固定 EV100 2）把 213 个可见不透明 Renderer 临时设为 `ForceNoMotion` 并随后还原。生产捕获的 `DepthMotion` 参考读回 75,427 个 `x > 1` 哨兵像素和 1,373 个普通天空像素；对应持久 Guide 中全部哨兵为 mask 7、精确 `(0,0)`，全部普通像素为 mask 3、逐位等于 resolved 源，0 处不匹配。结果为 `Off/NotSubmitted`、`RR fallback copy/state restore not validated.`，零后端 attempt、零真实 evaluate；独立 verifier `PASS`，`GuideMotion.raw` SHA-256 `0023b99298d84da654aa1e6c22be3c00b002ee47cc0cc8630b0cee4b32b2a0d1`，两份 ProjectSettings 与旧临时场景前后哈希不变。[原始读回与清单](file:///E:/DLSSRR-Evidence/B2-C5MotionSentinel01/Evidence.sha256)。

该证据补 V4a/G8 静态/生产同帧的 `forceNoMotion` 哨兵归零项，不替代其它 Guide 参考，也不关闭 V4a/V4b/G8：C-RT-02 Native 输出/回退、整帧 fresh-noisy、自动/继承曝光、生产 Native 交接/fence/状态恢复/退役、resize/清理和 active RR 仍待核对。

## StackLit 导入探针（Checkpoint01 之后）

外置 `E:/DLSSRR-Evidence/B2-W2a-02/SR03` 副本，Unity D3D12 batchmode。`StackProbe.CreateStackLitGraph` 按 HDRP 菜单默认 blocks 和 StackLitSubTarget 生成 `Project/Assets/RRStack.shadergraph`。Stack01 仅查激活 Pass，列表为空，exit 1。Stack02 同步导入后逐 SubShader 枚举 LightMode，exit 0，`Stack02.log:394` 有 `DepthForwardOnly`、`ForwardOnly`、`GBufferDXR`，无光栅 `GBuffer` 和 `RRForwardGuide`。此副本现含外置探针，不再是 SR04 原始文件集。

Deferred 相机不等于 StackLit 写入光栅 GBuffer。随后 [V5/Run-01](../../evidence/V5/Run-01/Summary.md) 复用该图在隔离副本验证：4,320 个独立几何标记的 StackLit 像素在原生产者缺失时均为默认值，独立 `RRStackLitGuide` pass 接入后全部写入三路表面 Guide，38,880 个背景 Deferred 像素与 33,600 个天空像素逐字节不变。最终 opaque stencil 和深度分别读回；三张表面值共用 mask，分别作数值核查。此片段符合 DESIGN §7.4 的同阶段 Forward 覆盖策略，仅验证不透明、无 coat、单 lobe 的默认 StackLit 图；不是 LayeredLit 替代、项目内容认证、生产 readiness 或 G8/V4a 放行，预检仍拒绝 StackLit。

## Sponza 候选内容盘点（W2a）

外置 `E:/DLSSRR-Evidence/B2-W2a-03/ContentInventory03`。隔离 Unity 2022.3.62f1 D3D12 batch Editor 执行 `Glx.DLSSRR.Editor.DlssRRContentInventory.Export`。成功 JSON SHA-256 `a2af176a31a38c03eeb4a8a8f251b96fdc2d7c33a17791da83f7739f58ddb951`。`Compare.py` 将层级 sibling-index 路径、组件序号、槽序号及 material GUID/local file ID 全量对照 `Sponza_Modular.prefab`，217/217 槽一致；24 个实际引用资产（18 Lit / 6 LayeredLit），152 个普通 Lit 候选槽、65 个特殊复核槽。另发现 `ScreenshotCameras` 缺失脚本（场景 MonoBehaviour GUID `20f198885badb1f4fa1e65869995ff82`）；没有将它归为已知内容。

代表性复核项：`Vase_Round` 为 SSS/transmission，`Ivy` 和 `Vase_Round_Plants` 为不透明、alpha test、双面 transmission，`Vase_Hanging_Chain` 为透明 alpha test。批处理未选定渲染子着色器的 `Material.FindPass` 可为空，故额外记录已导入各子着色器的 LightMode 索引，而不是把空结果当作 Pass 缺失。静态候选不判断实帧可见性、当前材质覆盖、shader 变体或运行时创建/替换；动态键仍为 unknown。未写 Content Profile 或更改场景，owner 认证、生产 Guide readiness、V4a/V4b 均未放行。

### Sponza 生产清单待签收项

原始 `ContentInventory03/Sponza.json` 的 SHA-256 与报告一致。65 个特殊槽分为：LayeredLit 18、像素位移标准 Lit 16（Bricks、Floor、Lion_Head、Lion_Shield）、双面镂空透射 19、SSS/透射 8、透明双面镂空 4。分组是静态材质的实际配置，不等于已通过对应 Guide。场景 `Sponza_2.unity:2595–2655` 的几何实例没有材质覆盖；`Camera_1` 的控制脚本只改相机，备用动画相机根默认关闭。现有动态 UI 主要是 Screen Space Overlay 控制台及 FPS 字样，不能替代相机 3D 渲染器清单。活动 `ScreenshotCameras` 根有未解析脚本（`Sponza_2.unity:397–446`）；其职责不能按名称猜测。Owner 仍需确认目标配置、该引用的处理方式、允许的控制台命令，以及是否存在运行时加载、材质覆写、面光发光网格或 Custom Pass 注入。没有据此生成已认证 Profile，也没有把动态键填为空。

[特殊槽证据索引](file:///E:/DLSSRR-Evidence/B2-P0-SpecialSlotCoverage01/SpecialSlots.tsv#L1) 逐槽关联已有实测：18 个 LayeredLit 有原场景身份匹配的隔离读回；4 个挂链只有整组贡献；9 个 Bricks 只有同材质夹具；其余 34 个待可归因读回。正式 owner 清单、生产可见性及完整 Guide 仍全部待核对；见[原始索引与反例](../RunSummary.md#p0-sponza-special-slot-evidence-crosswalk--2026-12-24)。新增 [19 个双面镂空透射隔离槽](../RunSummary.md#p0-sponza-original-double-sided-cutouttransmission-slots--2026-12-24)后，当时为 37 槽逐槽隔离、4 槽整组、9 槽材质级、15 槽无可归因读回。19 槽只验证该夹具的 Deferred 三路和零 F0 透射，不能升级为生产 Guide 就绪。新增 [16 个原场景像素位移槽](../RunSummary.md#p0-sponza-original-pixel-displacement-slots--2026-12-24)后，当时为 53 槽逐槽隔离、4 槽整组、8 槽无可归因读回。8/9 个绑定高度图的 Bricks 槽观察到显著 Albedo 变化，BrickTrim_B 两视角未观察到显著变化；Floor_Lower 重放一致，原始首帧异常仍保留。[8 个原场景 SSS/透射槽](../RunSummary.md#p0-sponza-original-ssstransmission-slots--2026-12-24)进一步核对了屏幕空间 SSS 开关、正亮度贡献与实际绑定零 F0；当时为 61 槽逐槽隔离、4 个透明挂链整组。[四个挂链](../RunSummary.md#p0-sponza-original-transparent-cutout-chain-slots--2026-12-24)的原材质、隐藏与关闭镂空对照进一步核对了独立颜色贡献和无深度/MV 写入，[当前索引](file:///E:/DLSSRR-Evidence/B2-P0-TransparentSlots01/CurrentSpecialSlots.tsv#L1)覆盖全部 65 个隔离逐槽身份。归因不等于生产 Guide 签收，未改变正式 owner 清单或生产覆盖门禁。

### Sponza 纹理引用复核（ContentInventory04）

外置 `E:/DLSSRR-Evidence/B2-W2a-03/ContentInventory04` 的 schema 3 清单来自 Unity 2022.3.62f1 `-batchmode -nographics`，exit 0，日志确认 `Null Device`。24 个 `.mat` 与仓库、隔离副本逐字节一致，217 个槽身份及候选分类不变。用 `python Measure-ContentTextures.py <Unity工程根目录> <外置Sponza.json>` 从 `validation` 目录复核；按材质 local ID 对照原始 `m_TexEnvs` 与 Unity 导入结果，产物 `TextureReview.json` 不属于认证 Profile。清单 SHA-256 为 `a510f60e9efdfba654af2ab3fd452e2f70c002e011b2cd594f566dd5a5214992`。

| 源材质记录 | 数量 | Unity 导入结果 |
|---|---:|---|
| 显式空引用 | 737 | `null-reference` |
| 可解析引用 | 117 | 纹理 GUID / local ID 与源一致 |
| 非空但未解析 | 17 | 全部 `missing-reference`；14 材质 / 164 槽，与早期独立 GUID 审计逐项一致 |

未解析项有 11 个 `_DetailMap`、5 个 `_HeightMap`、1 个 `_SubsurfaceMaskMap`。17 项均由当前 shader 声明，但 `Material.GetTexture` 为空，对应 HDRP 材质关键字均关闭。这证明当前隔离导入未绑定这些纹理，不证明 owner 有意留空、目标 Player 变体行为或运行时替换后的覆盖。复核拒绝了篡改纹理 local ID、删减属性记录、把空槽伪报为已绑定、同材质跨槽记录不一致和伪报内容认证五类反例。待签收事项仍包括上述引用的预期处置、缺失脚本与完整动态清单；G8/V4a 不放行。

### Sponza 内容签收候选清单（2026-12-24）

[签收候选清单](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentOwnerReview01/OwnerLedger.Checked.json#L41)将 17 条纹理引用展开为 200 条“引用 × 槽”关系、164 个去重槽；逐条记录 scene GUID、层级路径、组件/槽序号、材质 GUID/local ID、源行、着色器关键字和数值属性。外置当前场景及 24 份材质与工作区源文件逐字节相同；静态、D3D12 启动两个时点和控制台 `help` 样本的 217 槽按身份和材质配置逐项一致。它不证明预检第 14 帧的实际绘制、动态来源完整或内容已签收。

[来源搜索](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentOwnerReview01/OwnerLedger.Checked.json#L3322)在外置 `Assets`/`Packages` 的 3,176 个 `.meta` 以及本地可达的 96 个提交中均未找到六个纹理 GUID 与 `ScreenshotCameras` 脚本 GUID 的定义；已知材质 GUID 在两套搜索里均命中。范围不含上游、未导入资产包或缓存，不能据此恢复替代资产，也不能推断有意留空。

- `_DetailMap` 同一 GUID 跨 11 个材质、144 槽，先按单一源资产确认保留当前无绑定状态还是恢复真实原件。
- `_HeightMap` 涉及四个 GUID；Lion Head/Shield 的 5 槽仍有 `_PIXEL_DISPLACEMENT`，但没有 `_HEIGHTMAP`。[Lit 位移路径](file:///E:/DLSSRR-Evidence/B2-SponzaPreview01/Project/Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/Material/Lit/LitDataDisplacement.hlsl#L89)同时要求两者。恢复贴图会改变可走的着色路径，不能用当前样本签收恢复后的几何/Guide。
- `Vase_Round_Plants` 的 8 槽缺 `_SubsurfaceMaskMap`，仍是双面镂空透射。[Lit 表面数据](file:///E:/DLSSRR-Evidence/B2-SponzaPreview01/Project/Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/Material/Lit/LitDataIndividualLayer.hlsl#L267)显示 subsurface 与 transmission 分开取值；不能把一张未绑定的图等同于关闭透射。
- [场景孤立脚本](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentOwnerReview01/OwnerLedger.Checked.json#L3315)保留为 unknown。owner 需给出原件或认可排除并锁定复现场景；动态键保持 unknown，不能填 `[]`。未创建或绑定认证 Profile，也不改材质或场景。

动态来源的源码复核只收窄范围：[Build Settings](../../../../../ProjectSettings/EditorBuildSettings.asset#L8)仅启用 `Sponza_2`；[场景灯的发光网格开关](../../../../../Assets/Art/ClassicSponza/Scenes/Sponza_2.unity#L514)为关，[HDRP 生成分支](../../../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/Lighting/Light/HDAdditionalLightData.cs#L2988)只在面光并显式开启时生成子 Renderer。[控制台场景回调](../../../../../Assets/ThirdParty/UnityIngameDebugConsole/Plugins/IngameDebugConsole/Scripts/EventSystemHandler.cs#L29)只切换内置 EventSystem；[Compositor](../../../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/Compositor/CompositionManager.cs#L485)确有运行时注入 Custom Pass 的入口，但未找到当前场景启用它的链接。以上均不是完整的运行时白名单。同帧实测见下；缺失脚本单列，不把观察不到的生产者记为 ready。

[封存校验](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentOwnerReview01/Evidence.sha256#L1) SHA-256 `f7269cbca9e08c1c97a887d6ad1fb4aabc703ea331ae4a675d09899bddcf2d98`；`BuildOwnerLedger.py` 使用证据根目录、外置 Unity 项目、当前仓库根目录三个实参，重建结果逐字节一致。未启动 Unity 或 SDK，无新增 evaluate。

### Sponza 上游原件溯源（不代替 owner 签收）

[ContentUpstreamProvenance01](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentUpstreamProvenance01/Provenance.json#L1) 扩展到独立的 Unity Classic Sponza 本地 checkout `660b3d7`、16 个可达提交（非浅克隆，含 HDRP/URP/BiRP）。当前项目的 17 个未解析引用，全部能在上游 HEAD 按同材质、属性、GUID 和 local ID 找到，说明这些悬空引用并非迁入本仓时才产生。以下只按精确 GUID 匹配原件；不复制同名文件、重写 `.meta` 或修改材质。

| 引用 | 本地上游证据 | 待处置 |
|---|---|---|
| 共用 `_DetailMap`（11 条、144 槽） | 旧 BiRP 历史的 `Plaster_A_Detail.tif.meta` 精确匹配；原 LFS 对象当前不在两仓本地缓存或上游工作树。 | 决定保留未绑定，或取得该 SHA-256 的原件及 importer meta 后闭环复测。 |
| Arches、Lion Head/Shield 的 `_HeightMap`（3 条、36 槽） | 旧 HDRP 历史三个 `.tif.meta` 精确匹配；新版 `.tiff` 的 GUID 和 payload 均不同，三个原 LFS 对象当前缺失。 | 不按名称替换；恢复或显式改用新版后，重新核对绑定、位移与 Guide。 |
| Vase Hanging/Round 共用 `_HeightMap`（2 条、12 槽） | 上游旧、现 HDRP 材质都有同一悬空引用，16 个本地可达提交无确切 `.meta`，`Vase_Round_Height.tif.meta` 实际为另一 GUID。 | 继续标未知；需原件或 owner 明确接受未绑定。 |
| Vase Plants `_SubsurfaceMaskMap`（1 条、8 槽） | 旧 HDRP 的 `Vase_Round_Plants_AO.tiff.meta` 精确匹配，但原 LFS 对象当前缺失；新版同路径的 GUID 和内容哈希均变。 | 不以现 AO 充当原 mask；若恢复，重测 alpha-test/transmission 与 SSS applicability。 |
| `ScreenshotCameras` 缺失 MonoBehaviour | 本地上游 7 个提交的场景都有相同悬空引用，无定义。当前场景与上游 HEAD 一致：根激活、MonoBehaviour 序列化启用；六个子对象中仅 `Camera_1` 激活，六个 Camera 组件自身均启用。 | 不能由当前激活状态推断未知脚本职责；需原件或明确排除该组件及备用相机激活，并锁定动态范围。 |

[核验摘要](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentUpstreamProvenance01/Verified.txt#L1) 与 [SHA-256 清单](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentUpstreamProvenance01/Evidence.sha256#L1)（`808dace5c0ad09a97df750c96d189881bc710e099b3f3f32632f0ee323a8480c`）保留每条上游行号、历史 `.meta` 与 LFS 对象身份。未联网、未启动 Editor、未新增 evaluate。此项缩小了原件确认范围，但仍待 owner 锁定场景/相机、材质处置、动态来源及允许的运行时变更；`DynamicKeys=unknown`、profile 未认证，正向 C-COV-01/G8 不关闭。

### Sponza 外置验收范围确认（2026-12-24）

Owner 确认的范围仅限本机外置 D3D12 Editor 的 Sponza 验收，不扩展 [C-COV-01](../../../docs/DESIGN.md#65-c-接口与-content-profile--coverage-契约c-cov-01)，不签收 Profile、Guide 或 evaluate。以[现有清单](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentOwnerReview01/OwnerLedger.Checked.json#L1) `sourceAssets` 锁定场景与 24 份材质：主工作树和外置基准分别 25/25 SHA-256 匹配，5/5 封存盘点输入哈希匹配；17 条记录均由导入证据标为缺失引用、有效纹理未绑定、对应关键字关闭。

| 范围 | 已确认 | 仍待验证 |
|---|---|---|
| 纹理 | 17 条全部保留当前未绑定；不要求恢复原件，不替换、不清空序列化引用。Lion Head/Shield 不声称已验证高度贴图像素位移，Vase Plants 不声称已验证原 mask 调制，保留其双面镂空透射。 | 锁定运行中逐槽身份、配置与实际绑定；任一引用绑定或材质配置漂移都不能沿用此验收结果。 |
| 相机 | 只纳入 `Sponza_2 / Camera_1`；`Camera_2–6` 不激活，外置夹具明确排除缺失的 `ScreenshotCameras` MonoBehaviour。同一相机允许已记录的轨迹与历史重置。 | 在外置夹具实际建立排除与锁定，并对意外激活备用相机取拒绝证据；不在主仓场景删脚本或禁用对象。 |
| 动态内容 | 只允许固定验收脚本登记的运动/遮挡、玻璃、粒子和 SSS 探针及锁定的相机/曝光变化；控制台仅允许 `help`，Overlay UI 独立合成、不进入 Guide。未列入的运行时加载、材质替换/MPB、额外 Renderer/Decal、发光网格、Custom Pass/Compositor 注入拒绝。 | 为各场景的动态 Renderer/材质槽生成明确键和能力清单，验证未登记对象、状态漂移或来源越界时在旁路前拒绝。运行时尚未核验，不把 `DynamicKeys` 写成空，不调用 `CertifyContent` 代替实测。 |

既有 `ContentPreflight02` 仍是缺 Profile 负例，不替代以下外置范围验证。

[ContentWhitelist01/Run04](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentWhitelist01/Run04/Verified.txt#L1) 在 D3D12 Editor 实际 HDRP `Resize` 后、`FinalizeRRPreflight` 前执行外置范围检查，并在 `ApplyRRPreflight` 后、RenderGraph/旁路前记录同相机同次手动渲染的路由。12 个用例独立复核通过：范围内 6 次（静态 217 槽、登记遮挡物及移动、玻璃/SSS、恢复、四类探针齐备）；拒绝 6 次（额外 Renderer、MPB、探针材质替换、备用相机激活、粒子观察到的内部属性块、注入粒子 MPB）。夹具仅在内存剔除一个已知缺失脚本，保留 `Camera_1`；外置粒子清除 renderer 和 slot 属性块并保有一个实际粒子后才获准，没有为粒子设置例外。真实渲染全部为 `Off`，接受只表示范围检查通过，不声明 RR ready。无 SDK、票据或 evaluate。

[前三次迭代与最终运行封存](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentWhitelist01/Evidence.sha256#L1) SHA-256 `13f959038f9ba8d0f1175aafb9360a875e2eb145e5caab90697f8055bfba5f3c`。此轮只证明指定夹具、这些有界输入及拒绝点，不证明正式 `RegisterDynamic`/`CertifyContent`、生产 CoverageReport、粒子清除属性块后的逐像素不变、运行中间变更监视、控制台 ACL 或 Overlay 合成。其余越界来源和正式内容/Guide 签收仍待实测；R5b/D10 和真实 B2 分别需独立授权。

### Sponza 外置白名单到正式 CoverageReport 的衔接（零 evaluate）

[ContentRegistryBridge01/Run03](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentRegistryBridge01/Run03/Verified.txt#L1) 在外置 Unity 2022.3.62f1 D3D12 Editor Play Mode、`Sponza_2 / Camera_1`（30874）实际渲染的帧 2–18 验证 13 个对照。经 [camera binding、真实 RegisterDynamic/CertifyContent](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentRegistryBridge01/Run03/RRWhitelistBridge.cs#L217) 和正式 CoverageBuilder，逐帧关联 `Resize` 后的外置范围检查、实际报告与 `ApplyRRPreflight` 后旁路前的状态。能力和尺寸由不可提交的测试 backend 提供，旧外置 HDRP 副本不是生产 Asset 开关验证。六份托管 API/Builder 源码与主工作树按行尾归一化比对一致，主仓及副本原场景／材质各 25/25 SHA-256 一致；[源核对](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentRegistryBridge01/Run03/SourceCheck.txt#L1)。

| 边界 | 实测结论 |
|---|---|
| [登记与认证](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentRegistryBridge01/Run03/Registration.tsv#L1) | 217 个静态槽；动态槽 `1101/1201/1202/1301` 分别绑定运动遮挡、玻璃、粒子、SSS，记录实际 Renderer、材质 ID、CRC 和 class。粒子带内部 MPB 时正式登记拒绝；显式清除后登记通过，未验证画面不变。缺清单、槽未 ready、错 producer 版本、缺键、重复键均拒绝；未激活动态探针时明确空清单可做静态夹具对照。 |
| [正式报告](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentRegistryBridge01/Run03/Coverage.tsv#L1) | 夹具清单认证后，报告保留 profile/version/帧及 class superset `0xf9`，仍因 `Unlit/AlphaTest`（`0x18`）拒绝，`required=0xdf, ready=0`。无有效认证时，两项数量均为 `uint.MaxValue`，不是零，`required=0x5f, ready=0`。测试登记的 `guidesReady` 不代表 CPU 生产能力或 GPU 写入。 |
| [控制台入口](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentRegistryBridge01/Run03/Console.tsv#L1) | 无过滤时，场景控制台提交能执行无副作用的测试命令。仅外置副本在 `ExecuteCommand` 命令分派前加入过滤，真实输入事件的 `help` 前后均成功，额外命令（输入事件／直接入口）及 `help` 带参数均在执行前被过滤。主仓没有安装这条 ACL；第三方控制台源码已还原，未保留 Sponza 分派失效桥接。没有验证 Overlay UI 的像素或合成顺序。 |
| [加载及注入](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentRegistryBridge01/Run03/Coverage.tsv#L7) | 注册槽换材质、运行中新增 Renderer、实际异步加载附加场景、Custom Pass 已注册但功能关闭及实际重叠，均在 RR 旁路前失效。移除额外 Renderer 或卸载场景不会自动恢复认证。重叠 Pass 在 Classic 路径实际执行一次：该门拒绝 RR，不拦截 Unity 的场景加载或 Classic Pass。 |

实际 13 帧均 `Off/NotSubmitted` 且 RR/SR 未启用；0 SDK 模块、0 Native 提交或 evaluate。[独立复核与封存](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentRegistryBridge01/Evidence.sha256#L1) SHA-256 `76472506f79146aadb3bfaca4feb6e360a0287cbdd365d7d533d1a374abcb51e`，含前两轮夹具编译和启动失败。此证据不替代独立的 owner 动态清单、生产越界失效接线、整个场景的 class/producer 支持、其他加载途径及 Decal／发光网格／Compositor 等对照，也不关闭 P0、C-COV-01、G8 或 B2 Gate 10。

### Sponza 未签生产范围核对表

[离线核对](../RunSummary.md#p0-sponza-unsigned-production-scope-crosswalk)将未签 owner 清单、原相机同帧快照和 65 槽隔离索引合为 [217 槽候选表](file:///E:/DLSSRR-Evidence/B2-P0-OwnerScope01/OwnerCandidateSlots.tsv#L1)。原场景 23 槽开启 AlphaTest（19 透射镂空、4 透明镂空），原槽着色器仅 Lit/LayeredLit；外置登记的玻璃、粒子为 Unlit，与夹具静态对照中预先声明的 `0x18` 分开。生产动态键保持未知，类别和 Profile 字段不从夹具复制。`ScreenshotCameras` 的处置、17 条未绑定引用的生产范围、完整动态来源及变更前失效、同相机报告与回退均仍待核对；没有新 Unity 或 SDK 运行，也没有 G8/Gate 10 签收。

[P0 DecalProjector 越界拒绝](../RunSummary.md#p0-decalprojector-coverage-rejection)另有隔离 EditMode 2/2 与移除判据 0/1。当前请求启用 Decals 且 HDRP 剔除有候选时，正式预检加入不支持的 `Decal`，不把候选数写成精确覆盖数。[真实 Sponza 投影器帧](../RunSummary.md#p0-real-sponza-decal-projector-rejection-frame--2026-12-25)在真实 `Sponza_2 / Camera_1` 的 D3D12 预检中同帧加入/移除 HDRP `DecalProjector`：有投影器时报告 `Unsupported RR renderable classes: Decal visible=2B1 unsupported=200 unknown=4294967295 materials=4294967295 required=5F ready=0`，移除后回到 `Missing RR producers`，三帧均 `Off/NotSubmitted`、零 viewport/frame。同节 [Decals 开关对照](../RunSummary.md#p0-real-sponza-decal-projector-rejection-frame--2026-12-25)保持投影器激活，仅关闭/开启 `FrameSettingsField.Decals`：关闭时保持 `Missing RR producers`，开启时才出现 `Decal` 拒绝，再次关闭后恢复。未覆盖 Mesh/VFX Decal、其它注入来源、生产同相机报告通过及回退。

[真实 Sponza Custom Pass 帧](../RunSummary.md#p0-real-sponza-custom-pass-overlap-rejection-frame--2026-12-25)在同一真实相机、同一签收 Profile 下加入/移除 `BeforePostProcess` 全局可执行 pass：有重叠时报告 `Unsupported RR renderable classes: Custom visible=4B1 unsupported=400 unknown=4294967295 materials=4294967295 required=DF ready=0`，移除后回到 `Missing RR producers`，三帧均 `Off/NotSubmitted`、零 viewport/frame；不验证其它注入路径、Classic pass 执行计数或生产回退。

[真实 Sponza 失效/重新认证帧](../RunSummary.md#p0-real-sponza-owner-invalidation-and-recertification-frame--2026-12-25)在同一真实相机、同一签收 Profile 上调用 `InvalidateContent`：下一次预检拒绝为 `Off/NotSubmitted`、`FailureCode=3`、`RR camera content inventory missing or stale; owner certification required`；重新以空动态键 `CertifyContent` 后回到 `Missing RR producers`。三帧均 `Off/NotSubmitted`、零 viewport/frame；只验证显式失效/重新认证一轮，不推断未登记内容变动的自动失效。

[真实 Sponza 预检拒绝锁存帧](../RunSummary.md#p0-real-sponza-preflight-rejection-latch-frame--2026-12-25)在同一真实相机、同一签收 Profile 上连续渲染三帧：带 `RequestRetry` 的首帧 pin 候选并因缺生产者拒绝（`candidate=True active=False availability=Unsupported outcome=NotSubmitted code=-1`）；不带 retry 的下一帧不重新 pin（`candidate=False`），快照保持同一 `Unsupported`/code/reason；再次显式 `RequestRetry` 后重新 pin 并重复同一拒绝。三帧均 `Off/NotSubmitted`、零 viewport/frame；只覆盖生产 CPU 预检拒绝的锁存，不覆盖 queue/evaluate 或空间回退失败锁存、全帧像素对照或生产 Profile/绑定、GPU 捕获、SDK、evaluate。

[真实 Sponza Profile 漂移帧](../RunSummary.md#p0-real-sponza-profile-drift-revocation-frame--2026-12-25)在同一真实相机、同一签收 Profile 上仅修改 `supportedClasses` 而不重新绑定：下一次预检在 profile 读取处以 `FailureCode=3` 拒绝，原因为 `Uncertified or changed RR profile; rebind after certification`；`TryGetCoverageProfile` 返回 false，继续渲染仍为同一拒绝。恢复 `0xB1` 并 `BindProfile` 后、认证前仍以 `FailureCode=3` 拒绝（`RR camera content inventory missing or stale; owner certification required`），重新 `CertifyContent` 后回到 `Missing RR producers`。五帧均 `Off/NotSubmitted`、零 viewport/frame；只覆盖单字段 Profile 变更、重绑与重新认证，不覆盖绑定/来源引用、动态登记或其它未登记内容变更。

[真实 Sponza 动态登记认证帧](../RunSummary.md#p0-real-sponza-dynamic-registration-certification-frame--2026-12-25)在同一真实相机、同一签收 Profile 上登记一个 HDRP/Lit 探针 Renderer：`RegisterDynamic` 返回 true 后静态空键 `CertifyContent` 返回 false，预检以 `FailureCode=3` 拒绝（`RR camera content inventory missing or stale; owner certification required`）；以匹配键 `CertifyContent` 后回到 `Missing RR producers`；`RemoveDynamic` 再次撤销认证，重新静态认证后恢复。以 `Custom` 类别登记时带键认证返回 false，预检以 `FailureCode=3` 拒绝（`Dynamic renderer/material unregistered, unsupported or missing guides`）。六帧均 `Off/NotSubmitted`、零 viewport/frame；owner 决定仍仅静态 `expectedDynamicKeys=[]`，此帧不签收动态生产内容。

[真实 Sponza MotionVectors/SSS 帧设置帧](../RunSummary.md#p0-real-sponza-motionvectorssss-frame-setting-rejection-frame--2026-12-25)在同一真实相机、同一签收 Profile 上仅切换自定义帧设置：`MotionVectors` 关闭时候选仍 pin 并报告 `RR coverage rejected: Motion vectors disabled visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=0`；`SubsurfaceScattering` 关闭时报告 `RR coverage rejected: Unsupported RR renderable classes: Sss visible=B1 unsupported=80 unknown=0 materials=4294967295 required=4F ready=0`；两者恢复后回到 `Missing RR producers`。四帧均 `candidate=True active=False`、`Off/NotSubmitted`、`FailureCode=-1`、零 viewport/frame；只覆盖该相机帧设置门，不覆盖生产 Profile/绑定、GPU 捕获、SDK、evaluate。

[真实 Sponza 相机绑定组件生命周期帧](../RunSummary.md#p0-real-sponza-camera-binding-component-lifecycle-frame--2026-12-25)在同一真实相机上通过 `DlssRRCameraBinding` 绑定内存 Profile：绑定并认证后回到 `Missing RR producers`；解除 `binding.profile` 后以 `FailureCode=3` 拒绝（`Missing or changed RR camera binding`），仅恢复字段不重绑时为 `Uncertified or changed RR profile; rebind after certification`，`Rebind` 后在重新 `CertifyContent` 前为 `RR camera content inventory missing or stale; owner certification required`；禁用组件解除绑定后为 `Missing RR content profile`，重新启用后仍需认证。八帧均 `Off/NotSubmitted`、零 viewport/frame；不创建生产 Profile 资产或场景绑定，不覆盖生产者就绪、GPU 捕获、SDK、evaluate。

[真实 Sponza 后处理/尺寸 pin 失败资格帧](../RunSummary.md#p0-real-sponza-post-process-and-pin-failure-eligibility-frame--2026-12-25)在同一真实相机、同一签收 Profile 上仅关闭 `FrameSettingsField.Postprocess` 时候选仍 pin，但预检以 `FailureCode=-1` 拒绝（`RR requires post-processing.`）；将模拟后端 optimal 尺寸设为不兼容比例时 pin 失败，`candidate=False` 并以 `FailureCode=-1` 报告 `RR optimal dimensions cannot be pinned with software DRS.`；恢复后回到 `Missing RR producers`。五帧均 `Off/NotSubmitted`、零 viewport/frame；不覆盖生产 Profile/绑定、生产者就绪、GPU 捕获、SDK、evaluate。

[真实 Sponza 场景生命周期失效帧](../RunSummary.md#p0-real-sponza-scene-lifecycle-invalidation-frame--2026-12-25)在同一真实相机、同一签收 Profile 上创建空探针场景并设为活动场景：`TryGetCoverageProfile` 返回 false，预检以 `FailureCode=3` 拒绝（`RR camera content inventory missing or stale; owner certification required`）；恢复 Sponza 为活动场景并重新认证后回到 `Missing RR producers`；卸载探针场景再次撤销认证，重新认证后恢复。五帧均 `Off/NotSubmitted`、零 viewport/frame；只覆盖活动场景切换与探针场景卸载通知，不替代未登记变更的变更前失效责任。

[真实 Sponza Custom Pass 注入点/禁用帧](../RunSummary.md#p0-real-sponza-custom-pass-injection-point-and-disabled-pass-frame--2026-12-25)在同一真实相机、同一签收 Profile 上分别于 `BeforeRendering`、`AfterOpaqueAndSky`、`AfterPostProcess` 加入一个全局可执行 pass：均报告 `Unsupported RR renderable classes: Custom visible=4B1 unsupported=400 unknown=4294967295 materials=4294967295 required=DF ready=0`；仅禁用该 pass 时回到 `Missing RR producers`，重新启用恢复，移除 volume 后回到 `Missing RR producers`。十三帧均 `Off/NotSubmitted`、零 viewport/frame；不覆盖相机过滤 volume 或全部注入点枚举。

### Sponza 正式生产内容范围与失效责任（2026-12-24 owner 决定）

owner 逐项回答 [OwnerCandidate.json](file:///E:/DLSSRR-Evidence/B2-P0-OwnerScope01/OwnerCandidate.json#L10) 的 `ownerDecisionRequired`。本表是生产范围的签收输入，不签收 Profile、Guide、就绪检查或 evaluate。

| 决策项 | owner 决定 | 工程含义与仍未关闭项 |
|---|---|---|
| 场景、相机、配置与轨迹 | 沿用外置已确认范围：`Sponza_2 / Camera_1`、同一渲染配置与已记录轨迹/reset | 正式 Profile 绑定与同相机 CoverageReport 只以该相机为目标，不扩展到其它相机或轨迹 |
| 17 条未解析纹理引用（6 个源 GUID，164 槽） | 沿用外置处置：全部保留当前未绑定，不恢复、不替换、不清空序列化引用；Lion Head/Shield 不声称高度贴图像素位移，Vase Plants 不声称原 mask 调制 | 任一引用绑定或材质配置漂移即不沿用；不据此认证高度位移或掩码路径 |
| `ScreenshotCameras` 缺失脚本（GUID `20f198885badb1f4fa1e65869995ff82`） | 显式排除该组件与 `Camera_2–6`；主仓场景不改（不删脚本、不禁用对象） | 正式路径需建立该排除，并保留意外激活备用相机的拒绝证据 |
| 动态内容键 | 仅静态 217 槽；运行期新增、替换、加载一律拒绝。owner 确认该场景没有动态来源，`expectedDynamicKeys` 为已确认空集，不是 unknown | 外置 4 类探针登记键不是生产键；先前“动态键未声明时不得填空数组”的约束由本决定解除 |
| 内容类别 | 保留原场景 23 个 AlphaTest 槽（19 透射镂空 + 4 透明镂空），并要求生产支持该类 | [builder](../../../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/RR/RRGuideCoverageBuilder.cs#L53) 已在报告层接受 `DlssRRRenderableClass.AlphaTest`（[P0 AlphaTest coverage class acceptance](../RunSummary.md#p0-alphatest-coverage-class-acceptance--2026-12-25)）；C-COV-01 正例仍依赖生产者就绪、同相机 CoverageReport/回退与正式 Profile，AlphaTest 的生产同帧 Guide 覆盖仍缺 GPU 证据 |
| 变更前失效责任 | owner/内容负责人流程责任：受控变更前调用现有撤销接口再重新登记 | Runtime 现有场景生命周期通知保留为事后兜底；不安装第三方控制台分派前钩子 |
| Present（对照，2026-12-27 及以前历史口径） | 无锁定版本书面依据；2026-12-25 owner 声明无厂商支持/源码授权，项目不做逆向工程，该取证项按无法取得关闭；当时普通宿主保持关闭待核对 | 见 [Present 门禁](../../docs/DESIGN.md#streamline-手动挂钩-present未接通)；**2026-12-28 owner 已批准 pipeline-asset 驱动的本地 Editor/Player Present 宿主（见 [DESIGN 增补](../../docs/DESIGN.md#2026-12-28-owner-approved-production-host-simplification当前生效)）**，本条旧“普通宿主关闭”口径停止适用；厂商支持/Release 发布许可仍未获准，新宿主尚需真实运行验收 |

#### 正式 Profile 字段签收（2026-12-25 owner 1/1）

owner 依据封存 217 槽静态清单与[真实预检快照](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentPreflight02/Coverage.txt#L3)（`required=95`、`ready=0`、`Missing RR content profile`；`lit=Deferred`、`SubsurfaceScattering=True`、`CustomPass=False`、性能 RTR）签收以下字段组。派生的 `required=95` 为 `DepthMotion|Deferred|HitDistance|BeforeTransparency|Sss|Input`，不含 `RtSss`/`Forward`；`0xB1` 为 `DeferredLit|AlphaTest|Transparent|Sss`。

| 字段 | 签收值 | 依据 |
|---|---|---|
| `profileId` / `version` / `producerVersion` | `1` / `1` / `1` | 首份正式声明，`RRGuideCoverageBuilder.ProducerVersion` |
| `supportedClasses` | `DeferredLit\|AlphaTest\|Transparent\|Sss`（`0xB1`） | 217 槽清单：152 Lit 不透明、19 Lit 不透明透射镂空、18 LayeredLit、16 Lit 位移、8 Lit SSS、4 Lit 透明镂空（23 AlphaTest 已由 owner 要求生产支持） |
| `transparencyPolicy` | `ColorBeforeTransparency` | 4 个透明镂空槽在透明阶段贡献颜色；该组不写不透明 Deferred stencil，透明前颜色由合成前快照提供 |
| `sssGuideExpected` | `true` | 8 个 SSS 槽与预检 `SubsurfaceScattering=True` |
| `rtSssGuideExpected` | `false` | 预检 `pathTracing=False`，`Forward` 不在必需生产者内 |
| `specularHitDistanceExpected` | `true` | 必需生产者含 `HitDistance` |
| `expectedDynamicKeys` | `[]`（已确认空集） | 仅静态 217 槽；`ScreenshotCameras` 显式排除 |

[EditMode 2/2](../RunSummary.md#p0-signed-sponza-content-profile-declaration--2026-12-25)：真实 `DlssRRContentProfile` 资产按上述值绑定后以空动态键成功认证，读回快照 `0xB1`；绑定后仅改动 `rtSssGuideExpected` 即撤销认证。[PlayMode 3/3](../RunSummary.md#p0-signed-sponza-content-profile-declaration--2026-12-25)：正式快照在全部生产者就绪下 `FailureCode=0`、`VisibleClasses=0xB1`、`RequiredProducerMask=95`，逐一移除六个必需生产者、关闭 SSS 期望或打开 RTSSS 期望均失败。[真实 Sponza 同相机预检](../RunSummary.md#p0-signed-profile-same-camera-sponza-preflight--2026-12-25)在真实 `Sponza_2 / Camera_1` 的 `FinalizeRRPreflight` 消费这份签收 Profile（静态认证、空动态键）：`RR coverage rejected: Missing RR producers: DepthMotion, Deferred, HitDistance, BeforeTransparency, Sss, Input visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=0`，`Off/NotSubmitted`，零 viewport/frame。[独立 Profile 资产](../RunSummary.md#p0-signed-sponza-profile-asset--2026-12-25)已按签收字段组创建并由 EditMode 1/1 逐字段核对；`Sponza_2.unity` 未改且未绑定，仍无运行时认证流程，生产者就绪仍为 `ready=0`，无 GPU 捕获/SDK/evaluate，Gate 10 不变。[Profile 资产绑定帧](../RunSummary.md#p0-signed-sponza-profile-asset-binding-frame--2026-12-25)在真实 `Camera_1` 上以临时 `DlssRRCameraBinding` 绑定磁盘资产并空键认证：预检报告 `visible=B1` 并仅缺生产者；`InvalidateContent` 后 `FailureCode=3` 拒绝，重新认证恢复，三帧 `Off/NotSubmitted`、零 viewport/frame；该绑定只存在于测试夹具，未保存到场景。[生产默认资产闭合帧](../RunSummary.md#p0-real-sponza-production-default-with-certified-profile-frame--2026-12-25)在**不修改** HDRP 资产（`allowDLSSRayReconstruction=false`）的情况下绑定并认证同一磁盘 Profile：真实相机仍 `candidate=False`、`active=False`、`Off`/`NotSubmitted`、零 viewport/frame，证明签收 Profile 与临时绑定不能绕过生产默认关闭门。

[真实 Sponza 变更前失效/Decal 登记帧](../RunSummary.md#p0-real-sponza-pre-change-invalidation-before-decal-mutation-frame--2026-12-25)在同一真实相机上先调用 `InvalidateContent`，再加入活动 `DecalProjector`：预检以 `FailureCode=3` 拒绝（`RR camera content inventory missing or stale; owner certification required`）；即使随后以投影器在场的状态重新 `CertifyContent`，预检仍以 `Unsupported RR renderable classes: Decal visible=2B1 unsupported=200 unknown=4294967295 materials=4294967295 required=5F ready=0` 拒绝；移除投影器后回到 `Missing RR producers`。四帧均 `Off`/`NotSubmitted`、零 viewport/frame；不推断未登记内容变动的自动失效。

结论：生产范围与正式 Profile 字段组均可签收为上述静态清单、责任划分与字段。AlphaTest 类别接受已在报告层落地（仍受生产者就绪门禁约束），真实 Sponza 同相机预检报告已接受签收的 `0xB1` 类别集合并仅在生产者就绪处拒绝。C-COV-01 正例仍未关闭：生产者就绪（当前 `ready=0`、producer mask `0`）及其通过后的同相机报告与失败安全回退、AlphaTest 的生产同帧 GPU Guide 覆盖；2026-12-25 owner 已另行决定并落地生产场景持久绑定与显式认证入口（见下节），但 `ready=0` 与 Gate 10 不因此改变。

### 生产场景持久绑定与显式认证入口（2026-12-25 owner 决定，2026-12-27 历史口径；2026-12-28 起认证/签名不再作为启动前置）

owner 于 2026-12-25 决定：在真实 `Sponza_2 / Camera_1` 上持久绑定磁盘签名 [`SponzaCamera1SignedProfile.asset`](../../../../../Assets/Plugins/Glx.DLSSRR/Config/SponzaCamera1SignedProfile.asset)，并新增/明确 owner 显式调用认证与失效的运行时入口；生产 HDRP 资产 `allowDLSSRayReconstruction` 保持 false，不启用 Player、发布或再分发。

实现与证据：[`DlssRRCameraBinding`](../../../../../Assets/Plugins/Glx.DLSSRR/Runtime/DlssRRCameraBinding.cs) 新增显式 `CertifyContent(ulong[] expectedDynamicKeys)` 与 `InvalidateContent()`，绑定/启用不自动认证；[`Sponza_2.unity`](../../../../../Assets/Art/ClassicSponza/Scenes/Sponza_2.unity) Camera_1 仅新增一个指向该资产的绑定组件，未改其它对象。[EditMode 1/1](../RunSummary.md#p0-persistent-sponza-binding-and-explicit-owner-certification-entry--2026-12-25)验证场景仅 Camera_1 持久绑定且字段逐项匹配，`ScreenshotCameras` 自身与 `Camera_2–6` 无绑定；[PlayMode 17/17](../RunSummary.md#p0-persistent-sponza-binding-and-explicit-owner-certification-entry--2026-12-25)在真实 D3D12 `Sponza_2 / Camera_1` 验证未显式认证前 `FailureCode=3` 拒绝，显式 `CertifyContent(Array.Empty<ulong>())` 后预检报告 `visible=B1 unsupported=0 required=5F ready=0` 并仅缺生产者，`InvalidateContent()` 后恢复 code 3 拒绝并可由显式认证恢复；生产默认关闭门不被绕过。该结果只关闭持久绑定与显式认证/失效入口，不签收生产者就绪、同帧 GPU Guide 覆盖、C-COV-01 正例、Guide 或 evaluate；`ready=0` 与 Gate 10/11 不变。

### Sponza 真实预检同帧内容对照

[ContentPreflight02](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentPreflight02/Verified.txt#L1) 在外置 D3D12 主 Game 相机 `33976` 的第 14 帧，在 `Resize` 后的 C-COV-01 拒绝点与同一相机 `endCameraRendering` 分别快照。读取的有效配置一致：Deferred、实际 `1280×720`/输出 `1920×1080`、culling/volume mask 均 `FFFFFFFF`、性能 RTR 与 Classic 降噪开启；夹具禁用 Custom Pass，因此未计算 overlap，另直接核查注册集合为零。运行时仅见 `Sponza_2` 与 `DontDestroyOnLoad` 两个非预览场景，分别有 7 和 66 个活动 MonoBehaviour；后者包含控制台/UI 与 Rendering Debugger，无 Renderer/DecalProjector。活动 `ScreenshotCameras` 仍有缺失脚本，动态内容不得据此认证为空。

相对旧 D3D12 编辑器样本，[材质身份、队列、数值属性、关键字和绑定逐项匹配](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentPreflight02/VerifyContent.py#L82)，217 个 Renderer/材质槽无换槽、额外 Renderer、Decal 或 MPB；164 个槽上的 200 项未解析绑定仍未绑定。194 个 `RenderType` 从空变为 `HDLitShader`，指定 `FindPass` 查询由 false 变 true；导入 Pass 索引和启用提示不变。初始校验拒绝该差异，修订校验只接受计数与方向明确的查询差异，不把它当作真实 draw/变体或 GPU Guide 证据。篡改材质 GUID、加入 MPB、伪造纹理已绑定、抹去缺失脚本和错帧五类反例均被拒绝。

[首轮](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentPreflight01/Failure.txt#L1)因导出器定位到错误的 Editor 程序集而无清单，但 Native 已按 fence 正常关闭；第二轮仅修正观察器程序集，用原能力查询 Native DLL。实际 SDK init `72/73`、shutdown `78/80`，未提交 RR 票据、分配或 evaluate；同帧继续 Off/NotSubmitted。原始资料及复核器在[封存清单](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ContentPreflight02/Evidence.sha256#L1)，SHA-256 `eb68a8f87a3688eb722946ce008ef6c4809ae0583cd272a053d56b45e748b639`。两次快照不能证明中间无变更、剔除/绘制可见性、其他相机配置、完整动态白名单或 owner 认证。Gate 10/G8 仍开放。

### Sponza 原始 LayeredLit 三路 Guide 参考

[LayeredOriginal02](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredOriginal02/Verified.txt#L1)以原场景里的 18 个 LayeredLit 槽逐个启用实际 Renderer，在 18 帧、`640×360` Deferred D3D12 Editor 夹具上逐像素记录 GBuffer0/1/2、stencil、物理深度、Coverage 以及三路 production RR Guide。场景中其他 Renderer 强制关闭，只用于隔离原材质/网格，不代表整场可见性。

外部 Python 从相同 GBuffer 重建标准 GBuffer2 清漆/feature 编码、GBuffer1 八位 2×12-bit oct normal 与 perceptual roughness，并按实际 HDRP `pixelCoordToViewDirWS` 矩阵恢复半像素世界视线，CPU 重算 HDRP `EnvBRDFApprox2` specular。三路适用像素：614,268；非适用天空像素：3,532,932，深度、Deferred stencil 与 Coverage 三者逐像素一致；三路天空默认值逐位精确。Albedo 在 614,268 个适用像素与独立 GPU float32 原始 SRV 采样读回后半精度转码逐位一致；182 个可见 sRGB byte 的读回均单调。理想 IEC sRGB CPU 公式与实际 D3D SRV 解码最大差 `0.000966541013`，所以报告不再对这一路伪造更强的理想公式判据。Specular/normal-roughness 最大绝对差约 `0.000489`，全部落在明确的 FP16 ULP 界内。纹理格式、尺寸、文件哈希和[首轮拒绝原因](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredOriginal01/Rejected.txt#L1)均保留。

[18 槽清单](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredOriginal02/LayeredAudit.tsv#L1)逐条绑定场景 sibling 路径、组件序号、槽、材质 GUID/local ID、原 Mesh 顶点数、GBuffer 格式和实际 producer mask。第二轮与第一轮 162 个原始读回逐字节相同；[封存清单](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredOriginal02/Evidence.sha256#L1) SHA-256 `00636a1a8ed3a1d3a9301df1a7c0d14956a2592fb4ad53d534e18987501c11d1`。独立复核使用锁定前的 [GPU 侧 SRV 采样实现](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredOriginal02/RRGuideUnpack.compute#L32)仅作只读精度诊断，不修改 production shader 默认路径。此项提高了 G8 的真实原材质输入覆盖，但没有签收 LayeredLit 混合权重/主层开关的生产语义、真实相机合并场景或 active RR；V4a/V4b/G8 仍未闭合。

### Sponza 同帧全 Renderer Guide 值与覆盖对照

[LayeredCombined03](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredCombined03/Verified.txt#L1)恢复 Sponza 原相机位姿，在一个 `640×360` Deferred 帧启用全部 217 Renderer（含 18 个原 LayeredLit 槽），不逐 Renderer 移动相机或拼接隔离截图。同帧读取 GBuffer0/1/2、stencil、深度、最终 capture coverage、三路 Guide 和 producer mask `0x0b`（BeforeTransparency + DepthMotion + Deferred）；Forward capture callback 为 `0`。全屏 230,400 像素均有 opaque stencil/depth/Guide mask。单独检查 Guide alpha=1 后，230,400 个 Albedo RGB 均与 GBuffer 的 GPU sRGB SRV 解码值逐位相等。GBuffer2 alpha 原始 byte 分布为 `0:230017, 64:274, 96:109`，非零值只按 raw code 保留，不推断为 owner 材质类别；230,017 个 Standard/zero coat 像素的独立 CPU specular 与 normal/roughness 公式在 FP16 ULP 界内通过。

[校验器与 raw manifest](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredCombined03/Evidence.sha256#L1) SHA-256 `d064c39a46759f91f9db62af1f3147ae3b075f81b80ae473db320bc0556abb95`。此观测没有外部 SDK、ticket/evaluate 或 profile；证明这一固定相机帧上实际 Deferred Guide 与同帧 GBuffer 的数值关系，不证明全项目 draw completeness、每个被遮挡的 under-layer guide 语义、所有材质的逐类像素、其它相机/帧或 owner 内容认证；不得据此把 DynamicKeys unknown 改成空。

[LayeredFeatureAudit01](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredFeatureAudit01/Verified.txt#L5) 在不改动 Combined03 原件的前提下，按锁定 HDRP 14.0.12 的 `UnpackFloatInt8bit` 与 Lit feature 常量离线解码：`64 → 2 (Transmission)`，274 像素、Diffusion Profile 槽位 0；`96 → 3 (Transmission+SSS)`，109 像素、槽位 1。两者均为零清漆，383 像素的 NormalRoughness 通过独立 CPU FP16 ULP 检查，最大绝对误差分别为 `0.000488146068` 和 `0.000483406594`，将同帧 NormalRoughness 参考覆盖补足至 230,400 像素。两路非 Standard SpecularAlbedo 仅验证 RGB 逐位同值、alpha 精确为 1；独立 F0 数值参考需要实际绑定的同帧 `_TransmissionTintsAndFresnel0`，原始读回未捕获，不以 Guide 反算 F0 作为真值。这里的 feature 和槽位是像素编码，不是 renderer/材质资产归属或 owner 签收。[补充 manifest](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredFeatureAudit01/Evidence.sha256#L1) SHA-256 `560c0d93d98fb40386087a8213a5f42c7d3dccebac9b7340c9e50388f798c759`。

[LayeredFresnel01](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredFresnel01/Verified.txt#L5) 在 D3D12 Editor 原相机帧 4 的同一 Deferred Guide 命令序列，从 GPU 直接读取当前 `_TransmissionTintsAndFresnel0[*].a`。相机/producer 元数据一致，10 份原始纹理与视线矩阵共 11 份文件与 Combined03 逐字节相同。槽位 0、1 实测 F0 均为 0；以同帧 GBuffer1/2、矩阵及 GPU 常量独立重算，274 个 Transmission 与 109 个 Transmission+SSS 的 SpecularAlbedo 最大绝对误差为 0，故意代入 F0=1 的负例拒绝全部 383 像素。三路 Guide 的同帧数值参考现覆盖该固定取景的 230,400 像素，但非 Standard SpecularAlbedo 本帧只有零 F0 数据；未验证非零 profile F0 的传递与区分，也未核对同帧 CPU 上传值或 owner 期望值。无 SDK/ticket/evaluate，无场景、项目设置或生产默认变动。[原件清单](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredFresnel01/Evidence.sha256#L1) SHA-256 `22ac30db52387a611682e70287d9650dc6db43341f8505da66d77b42c19d9a28`；G8 与 Gate 3/10 状态不变。

[LayeredProfileBinding01](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredProfileBinding01/Verified.txt#L5) 进一步在同一相机、同一 raw/view 基线中记录了 CPU 上传前和 Deferred Guide pass GPU 读回的完整 profile 表：profile count=2、extent `640×360`、SSS=0，槽位 0/1 的 F0 均为 0，CPU/GPU 逐项相等。此结果说明当前 Sponza 的 `defaultDiffusionProfile` 与 `SSSSettings 3` 均为 IOR=1 的零 F0 输入，而非 Guide pass 丢失常量；Transmission 与 Transmission+SSS 的 383 个像素分别通过 CPU/GPU 同值重算。随后单变量打开 Transmission 后仍观察到两个 profile IOR=1、enabled/disabled/upload F0 均为 0，[该对照](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredProfileTransmission01/Verified.txt#L5)未形成非零 F0 控制。两轮均无 SDK/ticket/evaluate，不能替代 owner 期望 profile 内容签收或非零 profile 验证；G8/Gate 3/10 不变。

[LayeredProfileNonzero01](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredProfileNonzero01/Verified.txt#L5) 只在外置 Editor 目标帧上传前将槽 0/1 的 F0 分别置为 `0.04/0.16`，不改 profile 资产；同一相机、producer 与 10 份非 SpecularAlbedo raw/view 输出不变。CPU/GPU 常量逐位相等；274 个 Transmission 像素与 109 个 Transmission+SSS 像素独立重算通过，最大绝对误差分别为 `0.000242134113` 和 `0.000235983439`。用交换槽位或零 F0 的参考皆拒绝全部 383 像素，其他 230,017 个 SpecularAlbedo 像素保持逐字节一致。此对照验证已编码槽位的选择及由上传到 Guide 的非零数值传递，不验证 profile 资产创作、owner 内容、完整生产绑定或 active RR。[原件清单](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/LayeredProfileNonzero01/Evidence.sha256#L1) SHA-256 `6074ea4dc53cd9b989310bdb8b94a63eea584494d9c0808785d96410168b9771`；无 SDK、ticket 或 evaluate，G8 与 Gate 3/10 仍未关闭。

### Sponza 运行时启动样本（D3D12 Editor）

[PlayMode 1/1](SponzaRuntimeInventory.xml#L2)：Unity 2022.3.62f1、RTX 5060 Ti，以受控 HDRP Asset 副本关闭 RT/SR/RR。一次 additive 启动，`sceneLoaded` 帧 1430 与启动后第 30 帧（1460）各采集一次。按场景 GUID、层级 sibling 路径、组件序号/类型和材质槽序号与 ContentInventory04 逐项对照：217 个 MeshRenderer 与 217 个材质槽全部匹配，24 个材质 GUID/local ID 不变，均 active/enabled/未强制隐藏，无 MaterialPropertyBlock；没有新增、删除或换槽。测试场景和 DontDestroyOnLoad 均无记录到的 Renderer 或 DecalProjector。`/1:ScreenshotCameras` 的组件 1 仍是缺失脚本。

两个运行时 JSON 逐字节一致，SHA-256 `60ff4198aa94d3ea7212ca1a538d8849c2bd81b7ae055ae885aac946ec955808`；原始 JSON、XML、日志在 `E:/DLSSRR-Evidence/B2-SponzaRuntime01`。静态 Null Device 基准与 D3D12 运行时数据的唯一槽字段差异为 `SubSurfaceDXR.importedLightModeSubshaders` 从 `[]` 变为 `[1]`，这是导入的 LightMode 枚举，不是实帧命中或 DXR 启用。场景文件、ProjectSettings、QualitySettings 哈希不变。

这里只观察启动后的两个时点，不覆盖真实相机剔除/绘制、样本之间或更晚的对象变动、控制台交互、按需加载及 Player 变体。缺失脚本、17 个未解析引用的预期处置，以及允许的动态内容和命令仍待 owner 确认；不写 Content Profile 或静态动态白名单，不放行 G8/V4a。

### Sponza 交互入口核查

[Sponza_2 场景序列化](../../../../../Assets/Art/ClassicSponza/Scenes/Sponza_2.unity#L696)挂载的是第三方 IngameDebugConsole 文本控制台。当前启动链未找到项目自有 GraphicsDebugConsole 图形面板的场景引用或安装入口；不能把该面板源码存在当作当前 Sponza 可达交互。已解析的相机脚本只改变相机位姿；动画相机根默认关闭。HDRP Rendering Debugger 可以覆盖相机 Custom Pass 的执行开关，但这不是创建 Custom Pass；当前场景和已解析的内容 Prefab 未找到序列化 CustomPassVolume。上述源审查不包含缺失脚本的行为，也不证明其它配置、用户扩展或外部加载路径不存在。

[D3D12 Editor PlayMode 1/1](SponzaConsoleInventory.xml#L28)：用场景实际挂载的控制台管理器打开窗口，经已绑定的 `onSubmit` 事件提交 `help`（未模拟物理按键）。日志仅列出 `help` 两种签名；窗口开启后采样，随后确认窗口可关闭。同一次运行的 `AfterStartup.json` 与 `AfterHelp.json` 逐字节一致（SHA-256 `6fedd4db3e10a11a0aded8e979fb4ed4e9199e6193ae64253c75f9eb42631023`）；原始文件在 `E:/DLSSRR-Evidence/B2-SponzaConsole01`，场景和两份项目设置哈希不变。只覆盖该运行的命令表与 `help`，不是 Owner 命令白名单或动态内容认证。缺失 GUID 在本地历史提交 `53cbcd6` 的两份 Sponza 场景中已存在；本地可达历史未找到对应 `.cs.meta`，不能据此恢复或删除组件。

## 透明玻璃和粒子混合诊断（W2a）

[D3D12 PlayMode XML](../../evidence/V9/Run-01/Transparency05.xml) 与 [独立读回复核](../../Measure-TransparencyGuides.py) 通过：320×240 HDR RGBA16F，同帧比较透明前快照和合成后诊断读回。无透明对照 RGB 不变；静态、移动帧均只有玻璃 3,600 和真实 `ParticleSystemRenderer` 3,600 个像素改变，50% 混合最大 RGB 误差为 0。三个阶段的深度、stencil、覆盖 mask 和三张表面 Guide 逐字节不变。失败基线与原始证据见 [运行摘要](../RunSummary.md#transparent-composition-diagnostic--2026-12-23)。仅验证全分辨率、无深度写入的 Classic alpha blend；不覆盖折射、透明深度/MV 写入、低分辨率透明、真实 RR、C5 输入或 V9 正式验收。

### G3b 透明深度后写与物体 MV（Classic）

[D3D12 Editor PlayMode 1/1](TransparentDepthMotion.xml#L2)：受控资产副本关闭 RR，启用测试相机上的透明深度 postpass 和物体 MV；透明 Lit 片的前向 ZWrite 关闭。320×240 帧 14，透明片移动 0.5 世界单位后，3,600 个像素的 reversed-Z 深度为 `0.9137055`（最大误差 0），X 方向 MV 相对 `0.09375` 的最大误差 `6.10351563e-5`，Y 为零。独立逐像素复核确认剩余 39,600 个背景和 33,600 个天空像素的解析深度及零运动；同帧 resolved MV 与持久 Guide 全屏逐字节一致。

[首轮负例](TransparentDepthMotionInitial.xml#L50)拒绝了背景的 IEEE `-0`；只修正数值零断言，未修改源到 Guide 的逐字节要求。外置原件在 `E:/DLSSRR-Evidence/B2-TransparentDepthMotion01`、`B2-TransparentDepthMotion02`，归档 XML 逐字节一致，项目设置哈希不变。此次只覆盖非 MSAA、全分辨率透明 Lit 的 Classic 诊断；未验证折射、低分辨率透明、MSAA resolve、生产 Native 资源状态或真实 RR，不能关闭 G3b/V4a/G8。

## Opaque Alpha Cutout 诊断（W2a）

[2/2 实测 XML](../../evidence/V5/Run-02/Fixed01.xml) 和 [失败基线](../../evidence/V5/Run-02/Baseline-Forward.xml) 保留。Forward 的 Guide MRT 现在匹配物理深度附件，再复制逻辑视口；纯 Forward 保留清屏默认，混合 StackLit 只合并其写入像素。独立几何与四 texel 点采样参考分别核对两条路径：2,592 个近景有效像素、2,592 个镂空像素、33,600 个天空像素；每路 74,208 个非前景像素三张 Guide 逐字节不变。覆盖为三张表面 Guide 共享 mask，仅证明该不透明 Lit 材质夹具；未验证实景透射／双面、LayeredLit Alpha Cutout、透明混合／粒子、内容认证或生产 readiness。见 [运行摘要](../RunSummary.md#opaque-alpha-cutout-guide-baseline--2026-12-23)。

## 双层 LayeredLit 镂空诊断（W2a）

[4/4 实测 XML](../../evidence/V5/Run-03/Measured.xml) 含原 Lit 对照及新增 Deferred/Forward LayeredLit。用真实 HDRP LayeredLit shader、无高度混合的两层和四个点采样 mask texel：每条路径主层绿色和顶层红色各 1,296 像素，2,592 个镂空像素保留蓝色背景；33,600 个天空像素保持默认，74,208 个非前景像素与对照逐字节一致。[独立复核](../../Measure-CutoutGuides.py)核对深度、stencil（Deferred）、覆盖与三张表面 Guide；两路深度、覆盖与 Albedo 读回逐字节匹配。[失败基线](../../evidence/V5/Run-03/Baseline.xml) 中深度和镂空正确，两层左右预期错误；修正 Cube 可见面 U 方向后通过，未修改生产 shader 或状态。夹具不是 Sponza 原材质，未证明原材质的主层影响、混合权重、贴图或完整 18 槽，Profile 仍未认证。

## Sponza Bricks 像素位移实材质对照（W2a）

[独立 D3D12 XML](../../evidence/V5/Run-04/Measured.xml) 和 [Regression15 HDRP XML](../StackRegression/Run-20261223-062307-554/HDRPRuntime-PlayMode.xml) 均包含实际 `Bricks.mat` 与仅关闭位移的克隆，在相同透视几何和 Deferred/Forward 两路各作一帧对照。四帧 21,600 个适用像素的深度与覆盖全屏逐字节一致；55,200 个天空像素保留默认。这与原材质关闭深度偏移一致。启用位移后 Albedo 分别改变 14,689 / 19,945 像素。位移开启时两路 Albedo / SpecularAlbedo / NormalRoughness 全分量最大差分别为 .00390625 / .0009307861 / .00390625；没有把两条路径不同的量化输出当作独立的反射率新参考。此证据仅验证一个实材质的固定几何、视点和变体，不证明 Sponza 9 个 Bricks 槽的所有实际绘制，更不证明其余 7 个像素位移槽或启用 depth offset 的路径。

原始 `BricksGuide01/TextureAudit.json` 跨仓库 `Assets`/本地 `Packages` 核对 24 个引用材质的 134 条非零序列化纹理引用。17 条引用找不到对应本地 GUID（6 个不同 GUID），涉及 14 个材质、164 槽；包含 Bricks DetailMap、若干 HeightMap 和植物 SubsurfaceMaskMap。这里是序列化审计，不一律判作运行时缺失输入。Bricks 的四张有效纹理及导入 meta 与隔离副本逐字节一致；Unity 读回用例确认 DetailMap 资产路径为空且 `_DETAIL_MAP` 关闭。待 owner 逐项确认其余引用是有意禁用、依赖未归档，还是内容缺口。不写资产、不扩大认证。

## 同帧资源清单

Editor D3D12，Sponza_2，640×480，Performance RTR 全分辨率。下表计数来自 G8ClassicGuideCapture 帧 1390；各测试独立绘制，不跨帧拼接。

| DESIGN ID | 资源与观测格式 | 探针结果 | 未证实部分 |
|---|---|---|---|
| C-RT-01 | InputColor，只有描述符测试 | 无 BeforePost 原始数据 | C5、当前帧噪声与曝光 |
| C-RT-02 | OutputColor，只有描述符与独立分配测试 | 无真实输出 | fallback 预填、Native 写入、失败覆盖与后处理交接 |
| C-RT-03 | Depth，源 D32_SFloat_S8_UInt，持久 D32，采样导出 R32F | 307200，未线性化 | Native 状态与绑定 |
| C-RT-04 | MotionVectors，RG16F | 307200，2255 个 ForceNoMotion 精确为零 | RR 抖动方向、旋转、reset 与 overlay |
| C-RT-05 | Albedo，RGBA16F | 301578 表面，5622 默认 | 混合 ForwardOnly、特殊材质、Decal |
| C-RT-06 | SpecularAlbedo，RGBA16F | 同表面集合，共用掩码 | 实景逐材质独立 BRDF 参考 |
| C-RT-07 | NormalRoughness，RGBA16F | 同表面集合，检查单位法线及粗糙度 | 实景逐材质方向与粗糙度参考 |
| C-RT-08 | SpecularHitDistance，R32F | 283817 命中，23383 个 FP32_MAX | 命中判定来自同一生产路径，非独立几何真值 |
| C-RT-09 | ColorBeforeTransparency，B10G11R11_UFloatPack32 | 307200 | 与 C-RT-01 的透明差异和曝光一致性 |
| C-RT-10 | SubsurfaceScattering，R16F | stencil 312，非零 299，其余区域精确零 | 生产旁路、负差及曝光对照 |

## Sponza 双尺寸同帧 raw 复核（零 evaluate）

复核 [Run03 帧 13](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/Run03/FrameInputs.csv#L1) 和 [Rebuild03 第二世代帧 20](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/Rebuild03/Size2/FrameInputs.csv#L1) 中已封存的真实 HDRP 分配链读回。脚本先核对参与计算的 raw、mask 和 FrameInputs 的 SHA-256，再按目标编码比较默认值；两个帧分别判定，不将不同世代的缺项互相补齐。

| 检查 | 1280×720 → 1920×1080 | 1024×576 → 1536×864 |
|---|---:|---:|
| C-RT-03 设备深度范围；正深度与共用表面 mask 在本场景零分歧 | [0, 0.161074162] | [0, 0.16101855] |
| C-RT-04 RG16F 全帧写入；分量在 [-1,1]，哨兵实测计数 | 0（未覆盖） | 0（未覆盖） |
| C-RT-05/06/07 表面 / 默认像素；非表面按三图各自默认位型零不符 | 908,901 / 12,699 | 581,724 / 8,100 |
| C-RT-07 有效表面 FP16 法线最大长度误差（诊断阈值 0.001）；粗糙度在 [0,1] | 0.000813723 | 0.000834107 |
| C-RT-08 正有限距离 / 精确 FP32_MAX | 869,739 / 51,861 | 556,688 / 33,136 |
| C-RT-10 SSS stencil / Guide 非零；stencil 外逐位为零 | 678 / 678 | 433 / 347 |
| C-RT-01/09 FP16 mask 全帧有效；两张图 RGB 不同位型的像素数 | 918,473 | 589,761 |
| C-RT-02 分配输出逐位等于空间回退（不是 RR 输出） | 2,073,600 | 1,327,104 |

深度是采样导出值，三张表面图共用 producer mask；法线长度/粗糙度范围不能替代独立世界空间方向或 BRDF 参考，距离 mask 也不是独立几何真值。SSS 非零样本均为正，两帧未同时读回 SSS 合成前后的 HDR 源，不能验算 signed luminance 公式或证明关闭时省略。颜色差异不是独立透明/粒子覆盖证明，也不验证当前帧噪声和曝光域。没有实际 SRV/UAV/COPY barrier 轨迹、生产 CoverageReport 或 RR 写入。此复核补充第 3/11 项的外置分配证据，不关闭 C-RT、V4a/V4b/G8 或 B2。复现命令和哈希见[运行记录](../RunSummary.md#sponza-two-size-encoded-guide-audit)。

## C-RT-01/09：Sponza 颜色快照的实际绑定与同事件像素核对（SDK-free）

[ColorLineageReplay01](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorLineageReplay01/Verified.txt#L1) 复用 `GpuState03` 的原始帧 9，未运行 Unity 或 SDK。录制的 DIRECT list `947` 上，`ColorBeforeTransparency` draw `14434` 从 CameraColor `4155` 的 RGBA16F SRV 读入 Guide `3738`；随后 `ForwardTransparent` 有两次真实 indexed draw `14831/14840`，再经 `StopNaNs` dispatch `14953`，最后 `InputColor` draw `14972` 读取 `4145` 的 R11G11B10 SRV，写入 Guide `3730`。两个 Guide 的实际 RTV 均为 RGBA16F。在各自同一回放事件上，从独立绑定源按 `1280×720` viewport 裁取，后一处按 R11G11B10 位型解码；两个 Guide 各有 `921,600` 个有限 RGB 像素逐位匹配，单比特反例均被检出。

独立读取 `StopNaNs` 同事件输入和输出：`921,483` 个 RGB 像素的位型改变，全部分量为确值或相邻 R11G11B10 可表示值。两个 Guide 虽然存储格式相同，但中间的 post 格式量化不可视为透明贡献。跨事件分别回放时，早期 Guide 再读取有 `2,371` 个 RGB 像素不同；回放也并非原实时读回的逐位复现。只采信同事件逐位结果和原始命令绑定/顺序，不从这些跨事件差异生成贡献 mask，也不推断 Guide 被覆盖。这次回放本身不提供无透明同色对照、实采贡献 mask、RR 当前帧噪声/曝光域或 active RR；C-RT-01/09、V4b/G8 与对应 Hard Gates 不关闭。[封存清单](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorLineageReplay01/Evidence.sha256#L1) SHA-256 `118184a4078484fac6a5c3b8a0664bab9becd632c8f5a19946cb8ee6b2496245`。

[ColorNoTransparency01](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorNoTransparency01/Run01/Verified.txt#L1) 补齐无透明实机对照：外置 D3D12 Editor 在同一 Sponza 相机以 `640×360` 做三次独立渲染，禁用透明、低分辨率透明、畸变、曝光及 AA；每次在同一命令序列读回透明前颜色、`StopNaNs` 前后源和两张 Guide。每次透明前源与 `StopNaNs` 前源逐位相同，两张 Guide 各自与实际绑定源逐位匹配，且全部 `230,400` 个 RGB 像素有限。关闭 `StopNaNs`、或启用但保持 RGBA16F 时，两张 Guide 分别同值；启用且输出 R11G11B10 时，`230,364` 个像素变动，`651,739` 个分量落在相邻可表示值、`39,461` 个保持原值。比较均在各自渲染内完成，不假定三次场景读回完全相同。SDK/票据/evaluate 均未使用。[封存](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorNoTransparency01/Run01/Evidence.sha256#L1) SHA-256 `9ed69cd88448a976b5c1bf7b145a95bcb9a0325ad37cf4812baccb31267c2851`。该对照验证无透明且同格式可逐位相等，证实 packed 转换可单独造成像素差；尚不证明透明/粒子覆盖、生产曝光域或 active RR。

### Sponza 透明贡献：原材质与独立投影对照（SDK-free）

[Contribution02](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorNoTransparency01/Contribution02/Verified.txt#L1) 在同一 `640×360` Sponza 相机逐次采集原始透明材质、无透明对象、单玻璃片、单真实 `ParticleSystemRenderer` 和两者同时五个用例。mask 定义为同一次渲染的 `RenderTransparency` 前后 RGBA16F 资源中实际改变的 RGB 像素，不用两张 Guide 或跨帧相减。实际 `AfterTransparency → StopNaNs` 前后 → `InputColor` 全部有限且逐位相同；`ColorBeforeTransparency` 与实际透明前源逐位相同。禁用曝光、AA、低分辨率透明、畸变和透明深度 pre/postpass；未启用 RR/SR、SDK、票据或 evaluate。

原材质组中[四个 Vase_Hanging_Chain Renderer](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorNoTransparency01/Contribution02/OriginalRenderers.tsv#L2) 在该镜位合计有 `42` 个 RGB 变化像素，不按 Renderer 分摊；临时排除它们后无对象对照为 `0`。不相交的玻璃和粒子分别为 `3,600`（`1.5625%`），合并为 `7,200`（`3.125%`），实测 mask 逐像素匹配独立投影的两个 `60×60` 矩形；探针的 50% 混色与 FP16 参考差 `0 ULP`。五份 mask 按 1 byte/pixel 保存，原场景与材质不落盘修改。首轮[编译失败](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorNoTransparency01/Contribution01/Editor.log#L997)未采样。[封存清单](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorNoTransparency01/Contribution02/Evidence.sha256#L1) SHA-256 `e509d6ab8de757a1f25d3162f2d52f294af96fe06e876b6f801001e931c4bfda`。此结果建立固定镜位的 pre-post RGB 贡献观察与分析口径，不签收内容清单，不证明所有 alpha coverage、折射、其它帧或三路最终面积保留率；C-VAL-01 第 5 项仍待正式对照。

[签收 Profile 同帧对照 1/1](C5SponzaTransparencyGeometry01.xml#L23)：原 `Sponza_2 / Camera_1`、原 4 个 AlphaTest 挂链槽，固定曝光，`320×240`。在 `RenderTransparency` 前及透明 MV resolve 后独立读回 HDR、深度、运动；两个 HDR 源分别与生产 `ColorBeforeTransparency` / `InputColor` 全帧逐位相同。4 个有限 RGB 变化像素均保留非零的不透明深度；全帧 76,800 个深度和 MV 在边界前后逐位不变，且匹配稍后的 resolved 源和持久 Guide（无 MV 哨兵）。原材质的透明 depth pre/postpass、ZWrite 和 motion 写入均关闭。组级对照，不将 4 个像素分配给各槽；不覆盖折射、移动相机、透明写深度/MV 或真实 RR，V4a/V4b/G8 未关闭。`Off/NotSubmitted`，零真实 evaluate；[12 份 raw、mask、独立复核与日志](file:///E:/DLSSRR-Evidence/B2-C5SponzaTransparencyGeometry01/Evidence.sha256)已封存。

## C-RT-08：真实 DXR 的独立几何距离参考（SDK-free）

[DistanceOracle02](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/DistanceOracle02/Verified.txt#L1) 在外置 D3D12 Editor 用已知世界坐标的非对称镜面和远、近两个靶箱，实测 HDRP Performance RTR。与 Guide 掩码无关地用镜面投影定位像素，再对实际 FP16 射线方向和独立 AABB 求最近交点。帧 7 的非边界样本含近靶 `5,362`、远靶 `5,067`、已发射但未命中 `20,089`、天空 `45,560`；另有 2 个不稳定交界像素不计入几何判定。全帧导出对照为 `10,430` 个命中与源逐位一致、`66,370` 个默认值精确 `0x7f7fffff`。一 ULP 的命中或默认值篡改都被拒绝。命中 `t` 相对独立几何最大绝对差 `3.0814×10⁻⁶`，与归一化世界距离最大差 `0.005034` 世界单位，经逐分量相邻 FP16 编码区间验证可由方向量化解释，未放宽默认值位型。帧 8 切换 Quality，主深度逐位相同但不输出 Performance 距离 Guide。

[首轮原验算器](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/DistanceOracle01/InitialVerifier.txt#L1) 使用错误的读回 Y 方向；原件不改，修正后离线可复核。非对称镜面用独立深度遮罩排除了翻转假设。两轮均无 SDK 和 evaluate；此结果只补不透明、纯 DXR Performance 夹具的距离语义和 Quality 省略，不覆盖 Sponza 原始材质、Mixed 屏幕命中、真实候选拒绝或 SDK 消费。原始清单见 [DistanceOracle02 封存](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/DistanceOracle02/Evidence.sha256#L1)。

## Sponza 屏幕空间 SSS 公式与关闭对照（SDK-free）

[Sss02 复核](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/Sss02/Verified.txt#L1)：1280×720 帧 10，从实际 SSS 合成同帧读回 FP16 HDR 前后颜色和独立 stencil 值，另以 R32F 读回同一次 Guide draw 写入 R16F 之前的着色器结果。921,600 像素以 Core 14.0.12 的线性亮度权重验算 `after − before`，FP32 最大绝对误差 `0.000407565331`、无超出浮点运算误差界；678 个 stencil 适用像素与 producer mask 完全一致，实际贡献均为正。R16F 与本配置观察到的向零编码逐位一致；stencil 外的 Guide 精确为正零，不使用 ULP 放宽。帧 11 关闭 SSS 后，布局、RenderGraph import、producer、Guide/mask 和颜色读回均不存在；两个帧均读回实际 MV，排除捕获本身未执行。

[Sss01](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/Sss01/Evidence.sha256#L1) 保留 CPU 最近偶数舍入假设下的 340 个一 ULP 不一致。Sss02 用同一次 draw 的 FP32/R16F 读回定位到目标格式转换，不修改 C-RT-10 或 C-VAL-01 默认位型判据。该控制未覆盖实际负贡献、RTSSS、生产旁路、RR 曝光及后续 SDK 消费；[复现与归档](../RunSummary.md#sponza-screen-space-sss-formula-and-omission)不作为 V4a/V4b/G8 或 B2 通过。

## Sponza 实际 D3D12 资源和回退状态对照（SDK-free）

[GpuState03](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/GpuState03/Verified.txt#L3) 用捕获的实际分配和 Typed Descriptor 验证 11 个资源：9 个输入 1280×720，输出及 fallback 1920×1080。DXGI backing / view 为 RGBA16 `9/10`，MV `33/34`，深度 `39/DSV 40 + SRV 41`，RTR 距离 `39/41`，SSS `53/54`。这些是 Unity 资源和 view，不将 typeless backing 伪报成 typed，也不据此推断 SDK 使用的 view。

[实际 Copy 与 barrier](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/GpuState03/Structured.xml#L2166724)：提交先执行 preamble list 3211，随后执行 list 947。后者记录 Depth `DEPTH_WRITE→SRV`、三张表面图 `RTV→UAV→COPY_SOURCE`、InputColor `COPY_SOURCE→COPY_SOURCE|SRV`。Unity fallback 和输出分别转入 `COPY_SOURCE/COPY_DEST`，全资源复制后输出转 `COPY_SOURCE` 并在 DoF 前读回；1920×1080 RGB 逐位等于 fallback，DoF 与 Uber 确认执行。Captured descriptor 的存在不等于每个视图均已绑定。本次使用 Unity CopyTexture 对照，不是 Native 交接路径；未验证 SDK tag/evaluate 使用和恢复、两条生产回退的顺序或 D3D12 验证零告警。见[正负例和归档](../RunSummary.md#sponza-d3d12-gpu-capture-controls)。

[真实零 evaluate SDK 分配链的 Debug Layer 对照](../RunSummary.md#sponza-native-d3d12-state-assertions-and-heap-restore)补测了同一票据的 Native Copy 操作数与 `tag` 前/`allocate` 后的 SRV/UAV 状态，共 22/22 个断言通过；之后的 Unity 命令仍报 descriptor heap 错误。资源状态断言不等于堆/根绑定恢复，也不放行第 3 或第 8 项。

## Sponza SDK frame-0 tag 边界（零 evaluate）

[SSS 开启／关闭对照](../RunSummary.md#sponza-sdk-bootstrap-tag-boundary-and-sss-omission)在两次独立外置 D3D12 Editor 运行中，用 Unity 帧 `13`、SDK token `0`、viewport `42`、ALLOCATE 票据 `2`，逐项核对 `slSetTagForFrame` 实参、同世代 Unity RTHandle 和真实 D3D12 录制状态。SSS 开启 `10` 个 tag、`22/22` 状态断言，关闭 `9` 个 tag、`20/20`；关闭时 SSS producer/资源/tag/dump 均没有，fallback 只作 COPY_SOURCE、从不传入 SDK。两路固定曝光、实际回退/post/退役和零 evaluate 均实测。

只签收本机隔离的分配调用边界。已知分配路径读取颜色、深度和 MV；对其余 Guide，只确认按正确语义提交和状态断言，不确认 SDK 在 evaluate 中用到的 view、时序、jitter、reset 或曝光。C-COV-01、完整逐字段独立参考和生产 C5/V4a/V4b/G8 仍开放。

## 混合负例与当前复核入口

[Mixed04](../Mixed04/Run-20261223-020753-524/HDRPRuntime-PlayMode.xml) 七组正例加一组负例，共 63 张 raw。帧 1479：ForwardOnly Unlit 方块的 2255 个 ForceNoMotion 像素均有近景深度、表面 mask 2、三张表面图为默认值；其余像素与深度一致。G2 拒绝显式 Unlit 声明，不代表已支持 Unlit。当前 reviewer 要求此负例，不能再用 Preview02 单独通过。复核命令见 [Mixed04 记录](../RunSummary.md#device-isolation-and-mixed04)。

## 相机与物体同帧移动：Classic MV 负例

Unity 2022.3.62f1 D3D12 Editor，受控 HDRP Asset 副本关闭 RR。精确选择 `UnityEngine.Rendering.HighDefinition.Tests.RRGuideTests.G8JitterCameraAndObject`；这是单独运行的诊断，未计入 HDRPRuntime 常规回归，不改变 B2 gate。相机与前景刚体同帧位移、TAA jitter 变化。以硬件深度和相机平移检查固定背景区域，以两帧无抖动 VP 和刚体变换独立检查前景中心 8×8。

[首轮手动渲染](CombinedMVManual.xml#L44)的 292,856 个背景样本最大分量误差 `9.375e-6`；前景中心最大误差 `0.820328355`，超过 `0.0002`。原始 MV 中心约 `(0.172119, 0.781738)`，深度约 `0.500101`，参考 MV 约 `(0.062532, -0.031266)`。[额外预热一帧](CombinedMVWarmup.xml#L44)仍失败（前景 `0.8193518`）；改用自动调度的另一次 batch 尝试未建立有效的 HDRP/TAA 测量帧，不能与手动捕获对照。原始 XML、raw 与日志分别留在 `E:/DLSSRR-Evidence/B2-CombinedMV01`、`B2-CombinedMV02`、`B2-CombinedMV03`；归档的两份 XML 逐字节一致于各自原件。项目设置哈希不变。

[同帧源/Guide 对照](CombinedMVSource.xml#L62)（`B2-CombinedMV04` 原始 XML、raw、日志）：在同一 capture pass 的 draw 之前直接读回 HDRP 的 `R16G16_SFloat` resolved MV，之后读回持久 Guide。640×480 帧 1490 中，304,921 个非哨兵像素逐位相同、2,279 个 `x > 1` 哨兵全部归零，mask 一致，0 处不匹配；独立脚本对两份原始数据复核。中心像素源和 Guide 均为 `(0.17211914, 0.78173828)`，因此此负例的异常已存在于 HDRP resolved MV 源，Guide copy 未引入异常。归档 XML 与原件逐字节一致；两份项目设置哈希不变。

[保持相机启用的单变量对照 1/1](CombinedMVEnabled.xml#L2)（`B2-CombinedMV05`）：保留 `Camera.Render()` 手动预热/捕获、TAA、同帧相机与物体运动、同一参考及 `0.0002` 阈值；仅让该测试相机保持启用。292,856 个背景样本最大误差 `9.375e-6`，64 个前景样本最大误差 `3.155321e-5`，中心为 `(0.0625, -0.03125)`。从 raw 独立复核：仅相机运动的反事实参考在前景的最小误差 `0.0312343`，不能解释实测；源到 Guide 仍是 304,921 个非哨兵逐位一致、2,279 个哨兵归零、零不匹配。两个项目设置哈希不变，归档 XML 与外置原件逐字节一致。

关闭相机的手动测试仍是有效负例；保持相机启用是本夹具通过的条件，不证明引擎内部上一帧状态的具体机制，也不外推到所有相机。该结果仅覆盖 Classic 源与诊断 Guide 的联合运动，不验证 RR 模式下的矩阵/tag、锁定 SDK overlay 或生产无抖动约定；C-RT-04 生产验收、V4a/G8、B2 第 4 项仍未关闭。

## Preview02 历史复核与限制

从 `validation` 运行：

```powershell
python Test-WPVEvidence.py E:/DLSSRR-Evidence/B2-W2a-02/Preview02/Run-20261223-013745-771 --gate ClassicGuides
```

- HDRPRuntime 65/65，ClassicGuides 七组共 55 张 raw 通过。按 XML 输出定位每个 WPG_Classic 目录。mask 2 为默认写入，3 为适用写入，7 仅用于 MV 哨兵。三张表面图共用 Albedo.mask；逐图检查默认值、漏写和有限性，不能据此推断三张独立写入掩码。深度大于零仅作本场景的交叉检查。
- 帧 1399 独立 Forward Lit/LayeredLit，表面数与帧 1390 相同，不代表混合路径。帧 1408/1417 为 TAA 平移/静止，全屏 MV 最大分量误差分别为 3.137495e-5、0。帧 1487 相机平移，1496 物体移动且无 SSS 资源或掩码，1505 RTSSS 有 312 个适用像素。G7 PNG 是独立绘制，不能替代这些 raw。
- `PersistentGenerationAndDelayedRelease` 检查占用中拒绝重入及 resize、过期 lease 拒绝、同尺寸复用、退休后变更尺寸释放旧深度并递增 generation。未连接 Native RELEASE，未证明异步在途资源安全。`CoverageRejectsUnknownUnsupportedAndIncomplete`、`C3FakeRejectsDiagnosticOnlyCoverage`、`MissingLiveEvidenceCannotActivate` 通过，不代表真实清单已获认证。
- Preview02 只运行 HDRPRuntime；同目录 `--gate V3` 因缺 FakeBackend XML 被拒绝，不混用其它批次。此前完整的 Editor 分支复核见 [Camera02](../Camera02/Run-20261223-012601-757/)。场景缺失脚本警告仍在。
- V4a 仍需完整生产适用集合与逐字段参考、owner 清单和真实 producer；V4b 仍需同相机同帧 C5 输入输出、尺寸切换、状态和生命周期证据。不得据此启动真实 evaluate。

# G8 Guide 资源与探针报告 — 2026-12-23

**OPEN，非生产验收。** 契约以 [DESIGN §7.2、C-VAL-01、C-LIFE-01](../../../docs/DESIGN.md) 为准。以下为 [Preview02 XML](../Preview02/Run-20261223-013745-771/HDRPRuntime-PlayMode.xml) 的 Classic 诊断观测，不是生产 readiness、Native tag 或 RR 输出证明。失败与修复见 [RunSummary](../RunSummary.md)。

## StackLit 导入探针（Checkpoint01 之后）

外置 `E:/DLSSRR-Evidence/B2-W2a-02/SR03` 副本，Unity D3D12 batchmode。`StackProbe.CreateStackLitGraph` 按 HDRP 菜单默认 blocks 和 StackLitSubTarget 生成 `Project/Assets/RRStack.shadergraph`。Stack01 仅查激活 Pass，列表为空，exit 1。Stack02 同步导入后逐 SubShader 枚举 LightMode，exit 0，`Stack02.log:394` 有 `DepthForwardOnly`、`ForwardOnly`、`GBufferDXR`，无光栅 `GBuffer` 和 `RRForwardGuide`。此副本现含外置探针，不再是 SR04 原始文件集。

Deferred 相机不等于 StackLit 写入光栅 GBuffer。随后 [V5/Run-01](../../evidence/V5/Run-01/Summary.md) 复用该图在隔离副本验证：4,320 个独立几何标记的 StackLit 像素在原生产者缺失时均为默认值，独立 `RRStackLitGuide` pass 接入后全部写入三路表面 Guide，38,880 个背景 Deferred 像素与 33,600 个天空像素逐字节不变。最终 opaque stencil 和深度分别读回；三张表面值共用 mask，分别作数值核查。此片段符合 DESIGN §7.4 的同阶段 Forward 覆盖策略，仅验证不透明、无 coat、单 lobe 的默认 StackLit 图；不是 LayeredLit 替代、项目内容认证、生产 readiness 或 G8/V4a 放行，预检仍拒绝 StackLit。

## Sponza 候选内容盘点（W2a）

外置 `E:/DLSSRR-Evidence/B2-W2a-03/ContentInventory03`。隔离 Unity 2022.3.62f1 D3D12 batch Editor 执行 `Glx.DLSSRR.Editor.DlssRRContentInventory.Export`。成功 JSON SHA-256 `a2af176a31a38c03eeb4a8a8f251b96fdc2d7c33a17791da83f7739f58ddb951`。`Compare.py` 将层级 sibling-index 路径、组件序号、槽序号及 material GUID/local file ID 全量对照 `Sponza_Modular.prefab`，217/217 槽一致；24 个实际引用资产（18 Lit / 6 LayeredLit），152 个普通 Lit 候选槽、65 个特殊复核槽。另发现 `ScreenshotCameras` 缺失脚本（场景 MonoBehaviour GUID `20f198885badb1f4fa1e65869995ff82`）；没有将它归为已知内容。

代表性复核项：`Vase_Round` 为 SSS/transmission，`Ivy` 和 `Vase_Round_Plants` 为不透明、alpha test、双面 transmission，`Vase_Hanging_Chain` 为透明 alpha test。批处理未选定渲染子着色器的 `Material.FindPass` 可为空，故额外记录已导入各子着色器的 LightMode 索引，而不是把空结果当作 Pass 缺失。静态候选不判断实帧可见性、当前材质覆盖、shader 变体或运行时创建/替换；动态键仍为 unknown。未写 Content Profile 或更改场景，owner 认证、生产 Guide readiness、V4a/V4b 均未放行。

### Sponza 生产清单待签收项

原始 `ContentInventory03/Sponza.json` 的 SHA-256 与报告一致。65 个特殊槽分为：LayeredLit 18、像素位移标准 Lit 16（Bricks、Floor、Lion_Head、Lion_Shield）、双面镂空透射 19、SSS/透射 8、透明双面镂空 4。分组是静态材质的实际配置，不等于已通过对应 Guide。场景 `Sponza_2.unity:2595–2655` 的几何实例没有材质覆盖；`Camera_1` 的控制脚本只改相机，备用动画相机根默认关闭。现有动态 UI 主要是 Screen Space Overlay 控制台及 FPS 字样，不能替代相机 3D 渲染器清单。活动 `ScreenshotCameras` 根有未解析脚本（`Sponza_2.unity:397–446`）；其职责不能按名称猜测。Owner 仍需确认目标配置、该引用的处理方式、允许的控制台命令，以及是否存在运行时加载、材质覆写、面光发光网格或 Custom Pass 注入。没有据此生成已认证 Profile，也没有把动态键填为空。

### Sponza 纹理引用复核（ContentInventory04）

外置 `E:/DLSSRR-Evidence/B2-W2a-03/ContentInventory04` 的 schema 3 清单来自 Unity 2022.3.62f1 `-batchmode -nographics`，exit 0，日志确认 `Null Device`。24 个 `.mat` 与仓库、隔离副本逐字节一致，217 个槽身份及候选分类不变。用 `python Measure-ContentTextures.py <Unity工程根目录> <外置Sponza.json>` 从 `validation` 目录复核；按材质 local ID 对照原始 `m_TexEnvs` 与 Unity 导入结果，产物 `TextureReview.json` 不属于认证 Profile。清单 SHA-256 为 `a510f60e9efdfba654af2ab3fd452e2f70c002e011b2cd594f566dd5a5214992`。

| 源材质记录 | 数量 | Unity 导入结果 |
|---|---:|---|
| 显式空引用 | 737 | `null-reference` |
| 可解析引用 | 117 | 纹理 GUID / local ID 与源一致 |
| 非空但未解析 | 17 | 全部 `missing-reference`；14 材质 / 164 槽，与早期独立 GUID 审计逐项一致 |

未解析项有 11 个 `_DetailMap`、5 个 `_HeightMap`、1 个 `_SubsurfaceMaskMap`。17 项均由当前 shader 声明，但 `Material.GetTexture` 为空，对应 HDRP 材质关键字均关闭。这证明当前隔离导入未绑定这些纹理，不证明 owner 有意留空、目标 Player 变体行为或运行时替换后的覆盖。复核拒绝了篡改纹理 local ID、删减属性记录、把空槽伪报为已绑定、同材质跨槽记录不一致和伪报内容认证五类反例。待签收事项仍包括上述引用的预期处置、缺失脚本与完整动态清单；G8/V4a 不放行。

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

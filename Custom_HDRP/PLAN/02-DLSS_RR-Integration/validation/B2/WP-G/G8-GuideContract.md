# G8 Guide 资源与探针报告 — 2026-12-23

**OPEN，非生产验收。** 契约以 [DESIGN §7.2、C-VAL-01、C-LIFE-01](../../../docs/DESIGN.md) 为准。以下为 [Preview02 XML](../Preview02/Run-20261223-013745-771/HDRPRuntime-PlayMode.xml) 的 Classic 诊断观测，不是生产 readiness、Native tag 或 RR 输出证明。失败与修复见 [RunSummary](../RunSummary.md)。

## StackLit 导入探针（Checkpoint01 之后）

外置 `E:/DLSSRR-Evidence/B2-W2a-02/SR03` 副本，Unity D3D12 batchmode。`StackProbe.CreateStackLitGraph` 按 HDRP 菜单默认 blocks 和 StackLitSubTarget 生成 `Project/Assets/RRStack.shadergraph`。Stack01 仅查激活 Pass，列表为空，exit 1。Stack02 同步导入后逐 SubShader 枚举 LightMode，exit 0，`Stack02.log:394` 有 `DepthForwardOnly`、`ForwardOnly`、`GBufferDXR`，无光栅 `GBuffer` 和 `RRForwardGuide`。此副本现含外置探针，不再是 SR04 原始文件集。

Deferred 相机不等于 StackLit 写入光栅 GBuffer。下一步在该副本以独立近景区域检查最终 stencil、深度和三张表面 mask；不能用 LayeredLit 或背景 Lit 解包代替。尚无 StackLit GPU 覆盖证明，保持拒绝，生产修改前复核 DESIGN 的混合路径要求。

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

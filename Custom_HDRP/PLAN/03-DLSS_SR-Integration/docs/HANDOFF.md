# 03 · DLSS-SR 交接

**2026-12-28 · 实现基线 `153e367`。SR-B0、SR-B1 离线范围已签收；B2–B4 未签收。旧 NVUnityPlugin SR 后端已退役，HDRP 改用运行时能力选择 SR。隔离诊断已采到真实 `kFeatureDLSS` 输出，但主工程 Editor / Player 尚无真实 SR 执行后端，当前包不会因勾选 Pipeline Asset 就产出真实 SR 帧。**

本页记录现状、证据和下一跳，不新增验收契约。契约见 [DESIGN](DESIGN.md)，源码调查与厂商待确认项见 [research](research.md)，分工见 [todolist](todolist.md)。旧门控、早期候选与失败轮原始交接保留在 `153e367` 的本文件历史中。

## 主工程状态

| 项 | 现状与边界 |
|---|---|
| 路由与开关 | `9d68497` 移除旧 SR 后端；`153e367` 移除 `StreamlineSRGraphAdmitted` / `HostAdmissionSigned` 常量。仍需显式 SR 请求、Asset `enableDLSS` 和 `allowDLSSSRPresent`、Camera 的 DRS/DLSS 许可、有效帧设置与输入尺寸，以及匹配 Windows D3D12 Editor/Player scope、具备 viewport、租约和帧执行能力的注册服务。仅能查询 optimal settings 的服务不能提交。Editor/Player `TryProvide` 仍报告未安装执行 provider，生产 Native SR 打开会话仍返回 `GLX_SR_UNAVAILABLE`；满足 Classic 条件时走 Classic。Asset Inspector 区分缺少 Present 许可、后端或用户请求，尚无人工 UI 交互验收。 |
| GPUCopy 与 DRS | HDRP 在相机更新前规划输入尺寸，构图和执行时核对实际尺寸、帧与设置版本。`KStageStreamlineSRInputs` 把纹理数组 slice 0 的有效 DRS 区域转为宿主持有的固定容量 2D 输入（颜色 `RGBA16F`、深度 `R32F`、运动矢量 `RG16F`）；深度绑定 depth aspect。普通整纹理复制不能同时匹配这些格式、切片和有效区域。原始颜色保留给 Classic。 |
| AOV | AOV 会在主图之前重渲染同一相机帧，并与主图共享 SR 提交键。有 AOV 请求的相机帧先保留 Classic，防止重复提交或串用历史和输出；仅在插件端拒绝第二次调用无法撤销管线已选定的尺寸和消费者。 |
| RenderGraph 与输出 | 三个注入点已接线。明确未交接且状态干净时，由 HDRP 从原色写同一全尺寸目标；只消费相关成功的 SR 或已证明安全、完整写入的空间输出；pending、未知或不安全时停止该图后续执行，跳过下游后处理、FinalPass 与 AOV 发布，并保留宿主资源等待收口。插件拥有 SDK、票据与退役，HDRP 拥有分辨率组、执行顺序和输出消费。三注入点均未完成真实生产验证。 |
| SR↔RR | 双向共享会话保留：旧 feature 的匹配 CLOSE 未完成时，不放行另一 feature（包括 RR early pin）；退役完成后最早下一可用帧接管。Editor 实际 domain reload 持有未决保留；Player 停机未确认不会解锁。此处是托管所有权接线，不是跨 DLL 原生 SDK 互斥或真实 RR/SR 切换的证明；RR 正式验收状态不变。 |

## 验证索引

下列外置链接为本机封存原件，不随仓库提交。区分 `68999ea` 隔离诊断、`153e367` 对应的 SDK-free 接线验证与尚未完成的生产实跑。路由回归的运行清单以 `9d68497` 为隔离副本基线，并记录待提交源码哈希。

| 证据 | 已观察 / 不代表 |
|---|---|
| B0 / B1 签收 | [B0 签收归档](file:///E:/DLSSSR-Evidence/SR-B0/Accepted-73209a2/SHA256SUMS.txt)、[B1 签收清单](file:///E:/DLSSSR-Evidence/SR-B1/Accepted-73209a2/manifest.json)、[ABI/DTO v1 布局](file:///E:/DLSSSR-Evidence/SR-ABI/Layout-v1-01/SHA256SUMS.txt)。仅覆盖原签收的离线范围，不含真实 SR 宿主准入。 |
| `68999ea` 资源退役 | [Unity D3D12 退役见证](file:///E:/DLSSSR-Evidence/SR-B2/UnityRetirement-68999ea/Run-03/manifest.json)：末次工作 fence 34 → RELEASE fence 38 → Unity 实际销毁纹理 → ACK → CLOSE fence 40。Graph 关闭、无 SDK；不是 `slFreeResources` / `slShutdown` 实跑。独立错 session/device/resource generation 负例未在该基线上实跑；复跑从干净基线和清单重建，不复用带 overlay 的旧目录。 |
| 1080p 实际查询 | [K/L/M × 六档清单](file:///E:/DLSSSR-Evidence/SR-B2/PresetQuery-1080p-68999ea/Run-01/manifest.json)：共 18 行；`Performance` 支持 960×540（2×），`UltraPerformance` 支持 640×360（3×）。480×270（4×）不在本机已成功查询的档位范围内；`UltraQuality` 三行返回 25，整轮退出码 1，不把失败行当成有效范围或对未查询组合的结论。 |
| 1080p 真实输出 | [采集清单](file:///E:/DLSSSR-Evidence/SR-B2/Sponza1080p-68999ea/capture_manifest.json)、[5760×3240 Sponza 拼图](file:///E:/DLSSSR-Evidence/SR-B2/Sponza1080p-68999ea/Montage-01/Sponza-DLSS-SR-1080p.png)、[拼图清单](file:///E:/DLSSSR-Evidence/SR-B2/Sponza1080p-68999ea/Montage-01/montage_manifest.json)。六个真实 2×/3× K/L/M 面板，另有原生 1080p BeforePost 参照和同坐标 ROI；4× 是范围说明，无伪造画面。Presets 仅证明请求，实际应用 `Unverified`；水印 `PARTIAL`，比较限制见清单，不是正式画质验收。 |
| 诊断 Present / 切换 / DRS | [2×M 直接 `presentCommon` 证据](file:///E:/DLSSSR-Evidence/SR-B2/Sponza1080p-68999ea/DirectPresent2xM-05/PresentTraceMatches.json) 31/31 命中对应窗口、0 未归属；仅此诊断臂，不推广到其它臂或生产宿主。[K→M](file:///E:/DLSSSR-Evidence/SR-B2/Sponza1080p-68999ea/HotSwitch/Real-03/manifest.json) 是诊断会话退役后切换，[DRS 50→75→50%](file:///E:/DLSSSR-Evidence/SR-B2/Sponza1080p-68999ea/DrsTrace/Evaluate-02/manifest.json) 保持相同宿主资源与 1080p 输出；两项分开验证，均不证明生产 HDRP 切换。 |
| `153e367` 路由回归 | [D3D12 PlayMode](file:///E:/DLSSSR-Evidence/SR-B2/ProductionGuard-01/SrRuntimeAdmission-01/Results.xml#L2) 1/1：不修改待测管线路由来打开 Graph；夹具注册模拟执行后端，验证 Asset 开→关→开、超范围 Classic 与 DLAA，五阶段各对比 307,200 像素。[D3D12 EditMode](file:///E:/DLSSSR-Evidence/SR-B2/ProductionGuard-01/SrRuntimeAdmission-03/Results.xml#L2) 111/111；需单独冷态原生 DLL 的显式测试未纳入。两者均未加载 SDK，不能算真实 SR 出帧。 |
| 会话互斥 | [实际 Editor domain reload](file:///E:/DLSSSR-Evidence/SR-B2/ProductionGuard-01/StreamlineSessionGate-02/manifest.json)、[Editor RR→SR](file:///E:/DLSSSR-Evidence/SR-B2/ProductionGuard-01/RrToSrGate-03/manifest.json)、[Windows Development Player 双向互斥和销毁](file:///E:/DLSSSR-Evidence/SR-B2/ProductionGuard-01/RrToSrPlayer-05/manifest.json)。注入回执/会话状态，不计真实 SDK 退役。 |

## 生产阻断与下一跳

1. **先解 `SR-FAIL-01`。** 锁版 Streamline `2.14.16` / NGX `310.9.16` 的公开 SR 实现丢弃底层 NGX 布尔结果，外层可能返回 `eOk`；签名 DLL 可用的受支持结果机制尚未证实。优先取得同 frame token / viewport / batch ticket、且在下游第一次读取前可用的结果契约，并在隔离夹具用受支持方式分别证明外层拒绝和底层失败。fence、日志、哨兵检查和外层 `eOk` 均不能单独当成成功。验证状态恢复后的一次全尺寸 fallback，或在不可恢复/未知时阻断消费、不重发、保留租约。判据见 DESIGN §7 / §11.3。
2. **接真实 `BeforePost` 路径。** 在已授权的 SDK 与身份范围内，先在 Windows D3D12 Editor 接真实 Native provider，再做独立 Windows Player 验证。把相机帧、原生票据、输入/输出与命令状态关联；每个目标宿主单独证明 `presentCommon`，不能用 DXGI Present 计数代替。验证 resize、设备/退出、末次工作围栏 → RELEASE → 实际销毁 → ACK → CLOSE 及 Present 恢复。不能为此恢复旧常量或把诊断 provider 挂成生产 provider。
3. **再扩生产覆盖。** `BeforePost` 正负例闭合后，再取证 `AfterDepthOfField` / `AfterPost` 的曝光和输入域、MV/jitter、DRS 资源复用与历史重置、相机 cut、多相机、SR↔RR 切换及 RR 回归；AOV 先保留 Classic。补独立错世代负例及旧插件对照等未完成证据，不把隔离拼图当成 B3 正式对照。

App ID 0 只用于已批准的隔离开发诊断，不替代 SR 专项身份、宿主生产批准或发布授权。水印继续记 `PARTIAL`，不作为下一步技术工作的前提。[身份与逐提交结果两项厂商问题](research.md#nvidia-待确认项目身份与逐提交结果)已备好，尚未外发；没有厂商答复或生产签收。

# 03 · DLSS-SR 交接

**2026-12-29 · 实现基线 `153e367` 加 2026-12-28 生产宿主简化改造与 2026-12-29 Unity typeless backing / `mvecScale` 修复（未真机复跑）。SR-B0、SR-B1 离线范围已签收；B2–B4 未签收。旧 NVUnityPlugin SR 后端已退役。已按 Owner 批准移除 SR 生产门控，改为 pipeline-asset 驱动，并建立 Editor + Player 共用的真实 Native SR 宿主（`GLX_SR_HOST`）；托管侧已区分逻辑 typed 与底层 typeless 格式上报，原生移除多余的 backing 相等拒绝并改用实际 `GetDesc()` 格式填 tag，`mvecScale=(1,1)`；仅完成原生/托管编译核验与测试同步，修复后的真实 Play Mode / Player SR 出帧尚未执行。**

**本轮基线：** `78f321c` 修复 SR Play Mode 切质量触发 HDRP 重建；`f7793c0` 拆分录制与 GPU 完成回执，关闭失败时保留会话所有权并隔离。定向回归已通过，仍不能把 RR 本机真机证据或 SDK-free 回归计作修复后 SR 真实出帧或双向热切换签收。

本页记录现状、证据和下一跳，不新增验收契约。契约见 [DESIGN](DESIGN.md)，源码调查与厂商待确认项见 [research](research.md)，分工见 [todolist](todolist.md)。旧门控、早期候选与失败轮原始交接保留在 `153e367` 的本文件历史中。

## 主工程状态

| 项 | 现状与边界 |
|---|---|
| 路由与开关 | 2026-12-28 起 SR 只跟随活动 HDRP Asset `dynamicResolutionSettings.enableDLSS`（默认 false），保留 Camera DRS/DLSS 许可、注入点、质量/preset、MV 帧设置与输出尺寸检查。已移除 Tools 用户请求菜单、PlayerPrefs 请求键、`allowDLSSSRPresent` 字段/序列化属性/Inspector 控件与 `PresentPermissionOff`，以及 `QueryStreamlineSRService` / `TryGetGraphCapability` 的 Admitted scope 相等门控；`dlss-sr-status` 仅打印状态，诊断 preset 保留。Editor Play Mode 与 Player AfterSceneLoad 在资产打开时自动启动真实 Native SR 宿主并注册 `DlssSRHostBackend`；评估失败或后端不可用时 Classic 回退。三注入点真实生产验证与 UI 人工验收仍未完成。 |
| GPUCopy 与 DRS | HDRP 在相机更新前规划输入尺寸，构图和执行时核对实际尺寸、帧与设置版本。`KStageStreamlineSRInputs` 把纹理数组 slice 0 的有效 DRS 区域转为宿主持有的固定容量 2D 输入（颜色 `RGBA16F`、深度 `R32F`、运动矢量 `RG16F`）；深度绑定 depth aspect。普通整纹理复制不能同时匹配这些格式、切片和有效区域。原始颜色保留给 Classic。 |
| AOV | AOV 会在主图之前重渲染同一相机帧，并与主图共享 SR 提交键。有 AOV 请求的相机帧先保留 Classic，防止重复提交或串用历史和输出；仅在插件端拒绝第二次调用无法撤销管线已选定的尺寸和消费者。 |
| RenderGraph 与输出 | 三个注入点已接线。明确未交接且状态干净时，由 HDRP 从原色写同一全尺寸目标；真实 Native 宿主在图执行中把帧事件记录进 RenderGraph 主命令缓冲（staging → Classic 预填 native output → native evaluate → copy postOutput），下一帧准备前轮询上一帧的录制回执，不同步等待 GPU；真实完成另查，不把命令已录制当作 GPU 完成。已知失败或未知交接保留既定 Classic 回退与隔离策略。受管侧把 Unity FLOAT 族 RenderTexture 的底层 typeless 存储作为 `BackingDxgi` 上报、`LogicalDxgi` 保留 typed 逻辑格式；native 按实际 `GetDesc()` 格式填 tag，不再以宿主声明 backing 相等拒绝帧。帧结果的成功判定仅基于外层 `slEvaluateFeature=eOk`（`SR-FAIL-01` 未闭合，详见 DESIGN 2026-12-28 增补）；SR 的 `mvecScale=(1,1)` 按 C-JIT-01 对齐 HDRP 归一化运动矢量。Release/ACK/Close 须满足 [DESIGN §12.3](DESIGN.md#123-导出调用方和交接) 的匹配真实 fence 回执；失败或未知时保留所有权，不强制卸载或解锁另一宿主。三注入点均未完成真实生产验证。 |
| SR↔RR | 旧 feature 的匹配关闭未确认（SR CLOSE 或 RR 退役及 SDK stop）时，不放行另一 feature（包括 RR early pin）；确认后最早下一可用帧接管。已验证的 RR 专用 NGX 驻留不等于共享会话仍占用；未知状态则保持隔离。Editor 实际 domain reload 持有未决保留；Player 停机未确认不会解锁。托管所有权接线及注入回归不是双向真机切换的证据；RR 正式验收状态不变。 |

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
| 质量与生命周期定向回归 | [PlayMode 2/2](file:///E:/DLSSRR-Evidence/RR-Lifecycle-Live-VGRGOW/PlayMode.xml#L2)：切质量后仍是同一 HDRP、未改序列化默认值；模拟已验证的 RR 退役后下一帧放行 SR。[EditMode 3/3](file:///E:/DLSSRR-Evidence/RR-Lifecycle-Live-VGRGOW/EditMode.xml#L2)：验证关闭回执（含无 GPU 工作会话）与安全拒绝/未知交接区分。不是双方真实 SDK 切换。 |

## 生产阻断与下一跳

1. **真机跑通新宿主（Editor → Player）。** 在关闭占用中的 Unity Editor 后，以 D3D12 打开/进入 Play Mode 复跑修复后的首次真实 SR 验证：确认宿主日志与 `[Glx.DLSSRR] Editor SR host registered`，`sl.dlss.dll` / `nvngx_dlss.dll` 加载、`availability=Available`、`slEvaluateFeature` 外层返回 `eOk`、输出帧无抖动/马赛克且 `release/close` fence 收口；再构建 Windows Player 验证 AfterSceneLoad 自动启动与 `presentCommon`/退出恢复。当前仅完成 DLL 编译、导出符号检查与托管/测试编译核验，修复后尚未运行任何真实 SR 帧。
2. **继续解 `SR-FAIL-01`。** 锁版 Streamline `2.14.16` / NGX `310.9.16` 的公开 SR 实现丢弃底层 NGX 布尔结果，外层可能返回 `eOk`；签名 DLL 可用的受支持结果机制尚未证实。当前宿主按 Owner 2026-12-28 批准使用外层 `eOk` 作同帧成功判定（`CorrelatedSuccess` 仅表示外层结果），并在评估失败时抑制消费、下一帧回退 Classic；该偏离必须写入后续验收证据，不得据此宣称 `SR-FAIL-01` 关闭。仍需在隔离夹具用受支持方式分别证明外层拒绝与底层失败及状态恢复语义。
3. **再扩生产覆盖。** `BeforePost` 正负例闭合后，再取证 `AfterDepthOfField` / `AfterPost` 的曝光和输入域、MV/jitter、DRS 资源复用与历史重置、相机 cut、多相机、SR↔RR 切换及 RR 回归；AOV 先保留 Classic。补独立错世代负例及旧插件对照等未完成证据，不把隔离拼图当成 B3 正式对照。

App ID 0 只用于已批准的隔离开发诊断，不替代 SR 专项身份、宿主生产批准或发布授权。水印继续记 `PARTIAL`，不作为下一步技术工作的前提。[身份与逐提交结果两项厂商问题](research.md#nvidia-待确认项目身份与逐提交结果)已备好，尚未外发；没有厂商答复或生产签收。

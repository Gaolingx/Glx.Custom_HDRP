# 02 · DLSS-RR Integration：交接与状态入口

**当前：2026-12-23 W1 已完成，B1 PASS（本机开发范围；HDRP EditMode 使用临时 Editor-only 测试导入，SR 使用隔离副本）。W2a 已从 `d8291e5` 启动，[B2 未通过](../validation/B2/Summary.md)。** 595.97 本机 development N0 已通过，判断以 [N0 报告](../validation/B1/N0/Report.md) 和 [B1 汇总](../validation/B1/Summary.md) 为准。本机隔离 N3 首次真实 evaluate 已通过；未批准或执行生产/HDRP RR evaluate。

**W2b 当前停靠点（基线 `a1bc939`，B2 未通过）：** [生产 HDRP 默认关闭回归](../validation/B2/RunSummary.md#production-hdrp-asset-gate-without-rr--2026-12-23)已验证 Classic 与真实 DLSS-SR，未打开生产宿主、Guide 或 callback。owner 已签收 [C-ABI-01 的 W2b 非 evaluate 宿主 ABI 草案](DESIGN.md#c-abi-01-宿主扩展审查稿)，未实现或导出，不包含 evaluate 授权。原 B2 生产验收仍需 [锁定版本受支持的 Present 集成或无交换链契约](DESIGN.md#streamline-手动挂钩-present未接通) 及对应实测。生产 Present 门未解保持关闭，不接隔离 `glx_n4_*`，不以 `Submit` 替代 Present。C3 real/C4 仍需 [G3b、R1b](todolist.md#L196)，[B2 全部 Hard Gates](../validation/B2/Summary.md)仍开放；W2.5 evaluate 仍须独立授权、V4a/V4b 和 G8。

**Present 裁决（本地开发偏离，已通过非 evaluate 审阅）：** 不发工单。锁定 SDK 的 [范围核对与偏离登记](DESIGN.md#streamline-手动挂钩-present未接通)确认该要求属于通用 Manual Hooking，不是 FG/Reflex 专用。owner 已批准按登记做受控 Editor 副本重复 resize／回收观测。[非 evaluate 实测](../validation/B2/RunSummary.md#present-dev-only-repeated-no-evaluate-allocation-and-resize-negative-common-reclamation-evidence)确认 8 次 free 成功，但 common 延迟资源只在关闭时以帧 0 强制回收；该配置不能进入生产。[独立 Win32/D3D12 正对照](../validation/B2/RunSummary.md#present-dev-only-standalone-d3d12-proxy-positive-control)已按单独授权验证真实 Present、resize 和会话内回收；不证明 Unity Editor 挂钩能力。继续推进生产接线仍需锁定 Editor 的受支持入口或正式无交换链契约；不自动转 Player 或加 detour。原 B2 Present 门仍未通过。

**停靠时的源码核对：** [HDRP 相机入口](../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.cs#L1241)在查询支持前检查资产许可、请求及平台；[Unity host init](../../../Assets/Plugins/Glx.DLSSRR/Native/GlxDLSSRR.cpp#L469)仍返回 [activationGate](../../../Assets/Plugins/Glx.DLSSRR/Native/GlxDLSSRR.cpp#L121) 的拒绝结果，且[业务 callback](../../../Assets/Plugins/Glx.DLSSRR/Native/GlxDLSSRR.cpp#L1892)仍为空。`a1bc939` 之上的工作留在未暂存工作区，无生产 HDRP 资产或场景变更；勿覆盖已有用户设置。最新证据和 11 项缺口见 [B2 汇总](../validation/B2/Summary.md#L19)，不使用下方历史快照判断当前门禁。

**W2b fence 身份故障与退役阻塞：** [隔离 Unity D3D12：故障 1/1、移除身份检查的反例 0/1](../validation/B2/RunSummary.md#w2b-unity-fence-identity-fault-and-teardown-blocker)。实际 Unity fence 已达标仍不能替错误 fence 补成功；旧 RTHandle 保留，不重发、不确认、不复用，退出标记为隔离。原正常对照有底层资源仍被引用的警告；[同一测试只更换 Native DLL 的对照](../validation/B2/RunSummary.md#w2b-unity-backing-references-at-matching-release-receipt)确认，匹配回执后、Unity 销毁前放下诊断用 COM 引用可使正常路径的 20 条警告降到 0，ack 前仍不可复用。错误 fence 仍隔离并保留退出警告；未覆盖真实设备移除、生产 Guide 或 SDK 退役。[合成资源实际 GPU 回退已补](../validation/B2/RunSummary.md#w2b-actual-gpu-fallback-with-a-frame-fence-identity-fault)：同一私有缓冲提交后，错误 frame fence 不妨碍已录制的回退复制通过 2,073,600 像素比对，但旧世代不能退役；省略复制的对照全帧失败。下一步仍需批准 ABI/Present 接入和生产资源所有权，并验证实际 HDRP 输出、设备故障与回退。

**W2b 托管票据持有：** [隔离 EditMode 14/14，基线 0/4](../validation/B2/RunSummary.md#w2b-managed-ticket-ownership-on-stop)。模式/质量或内容配置失效后，旧 viewport 停收；设备变化和 Dispose 后仍可观察原票据，不能重开旧会话；逐票 RELEASE 录制成功不能解锁旧所有权。此处使用模拟后端，只证明服务内守卫，不替代跨 SRP/服务的生产宿主、实际 fence 或匹配退役回执。

**W2b typed view/状态与 Present：** [SDK-free Unity RTX D3D12 读回](../validation/B2/RunSummary.md#w2b-typed-views-and-unity-d3d12-state-handoff)覆盖 typeless depth/MV/FP16 shader 读与 D3D12v8 状态交接，Copy/NoCopy 各 1/1。已在 [未签收 ABI 审查稿](DESIGN.md#底层格式视图与录制状态拟议非生产白名单)分开定义逻辑视图、实际存储与录制状态；现授权限合成输入，未将整套 Unity Guide RTHandle 送入锁定 SDK 做 typeless tags/ALLOCATE。另核对 [Present 阻塞](DESIGN.md#streamline-手动挂钩-present未接通)：Unity 2022.3 Editor 不暴露 swap chain，公开 v8 接口没有接管 Unity 实际 Present 的入口，短时 SDK 成功不证明每帧 bookkeeping/resize 回收。两项均不能用 SDK-free 读回、RenderGraph 回调或 fence 代替；生产宿主和 Guide 仍不启用。

**W2b 生产名 Native 宿主入口：** [本机隔离实测](../validation/B2/RunSummary.md#w2b-production-name-native-unity-lifecycle-entry)已建立独立的 UnityPluginLoad/Unload、D3D12v8 通知与设备世代，观察事件验证实际 DIRECT list/queue/fence 同设备和跨线程，排除错误世代与重放；D3D11 无世代、无 SDK。`GLX_RR_BUILD_UNITY_HOST=ON` 的普通构建不导出 witness，现有 init 明确返回未批准 ABI/Present 门，业务 callback 仍为空。生产 HDRP 调用点、会话绑定、active-work 生命周期及真实 RELEASE/重建仍需实现并实测。

**W2b 内部世代控制层：** [Native/WARP 10/10](../validation/B2/RunSummary.md#w2b-internal-generation-host-orchestration)已贯通内部注册、原子首帧承诺、复用帧、精确取消、同设备 fence 与 RELEASE 回执/宿主确认；实际 WARP queue fence 与模拟执行结果分开记录。同一控制层已接 [SDK-free 生产名 Unity witness](../validation/B2/RunSummary.md#w2b-internal-generation-host-on-the-actual-unity-queue)，三种整批交接使用真实 Unity fence，匹配 RELEASE/ack 后才重建，实际退出回调观察到控制层关闭。仅 Native 合成 typed 资源及逻辑执行结果，不是生产 RTHandle 或 SDK release；已补 [授权隔离真实 allocate/free/shutdown](../validation/B2/RunSummary.md#w2b-isolated-real-allocation-disposition-and-ordered-shutdown)：共享控制层在分配尝试前登记释放义务，真实成功及缺 tags 失败均只 free/shutdown 一次，完整 fallback 逐像素一致，零 SDK evaluate；WARP 另测未确认 free、失败 shutdown 不得继续。[实际 Unity Native-owned RTHandle 退役保护](../validation/B2/RunSummary.md#w2b-actual-unity-native-owned-guide-lease-retirement)已覆盖两代 lifetime-only 注册、匹配回执才销毁、确认才允许复用及 ack 返回丢失隔离，不能生成帧票据。下一步须处理托管服务票据/会话生命周期、公共 ABI/HDRP 接线、资源视图与受支持 Present 路径的签收边界。生产 Guide 及 evaluate 门仍关闭。

**W2b 固定尺寸：** [HDRP RTX D3D12 PlayMode](../validation/B2/RunSummary.md#w2b-hdrp-fixed-size-switch-and-classic-drs-restoration)使用真实托管服务加模拟后端，通过 Quality 实测尺寸回放、DLAA、不可固定尺寸拒绝和退出 RR 后当帧恢复 75% Classic DRS；移除恢复分支的隔离负对照卡在上一帧的全分辨率。零 viewport/帧提交；没有真实 Native 会话、SR 实跑、输出 resize 或重建回执，不关闭 C3 real/C4 或 R1b。

**W2b 资源世代：** [实测](../validation/B2/RunSummary.md#w2b-resource-generation-registration)验证 Native 注册的设备身份、原子持有和匹配确认后退役。隔离 Unity RTHandle 的底层 typeless 存储与声明的 typed 格式不同，严格注册失败已留档；仅生命周期的诊断路径能注册、退役，不能捕获帧或用于 SDK。下一步先验证实际 typed view/资源状态与 Streamline 标记契约，再审查生产 ABI；该证据不放行生产 Guide。

**W2b 唯一交接：** [三态 Unity 对照](../validation/B2/RunSummary.md#w2b-private-unity-handoff-controls)已用 HDRP 侧私有缓冲组件验证；尚未接生产调用点。[C-ABI-01 宿主扩展审查稿](DESIGN.md#c-abi-01-宿主扩展审查稿)的 W2b 非 evaluate 范围已签收、未导出。锁定版本的 Present 门禁解除后才接真实 Native 会话与生产 HDRP 生命周期，不能直接使用隔离测试导出。

**W2b RELEASE 子项：** [共享 Native 队列](../validation/B2/RunSummary.md#w2b-ordered-release-on-the-shared-native-queue)已验证停收、排空、专用 RELEASE、匹配回执和宿主确认的内部顺序；隔离 Unity 测试 SRP 验证真实 fence 与 RTHandle 退役，WARP 保留失败/设备故障对照。下一步在 C-ABI-01 审查中明确定义停收、发出 RELEASE、匹配回执与退役确认的公开接口，然后接入独立 HDRP 宿主；当前测试导出不得接入生产，生产 `slFreeResources`、有序 SDK shutdown 与完整重建仍未实测。

**R1b 子项：** [真实 Native 固定尺寸查询](../validation/B2/RunSummary.md#w2b-r1b-fixed-size-query-through-the-real-c-abi) 已从托管探针经 `GlxDLSSRR.dll` 在隔离 RTX D3D12 Editor 验证，Quality/Preset F `1280×720 → 1920×1080`；未分配 viewport、未执行 evaluate。后续仍需把同一参数映射接入宿主存活会话及 HDRP 每相机固定尺寸，验证切换、resize 与旧世代按回执退役；不在每帧启动诊断会话，也不以本项代替完整 R1b。

**停靠点（基线 `640710b`）：**[明确未交接](../validation/B2/N4Queue/WholeBatchNeverHanded02.xml#L27)、[确认交接](../validation/B2/N4Queue/WholeBatchAccepted02.xml#L27)、[交接未知](../validation/B2/N4Queue/WholeBatchUnknown02.xml#L27) 各 1/1，均在隔离 Unity D3D12 Editor 的同一交接点验证。[Native 回归](../validation/B2/N4Queue/WholeBatchNative02.xml#L16) 6/6。两组执行对照用真实 RR，确认首帧逻辑 CREATE、合成 capture/fallback、frame-0 tags/ALLOCATE 和 EVALUATE 共用一个 DIRECT list；未知组为 Unity 调用返回后故意丢失确认，不是 Unity/HDRP 自发异常。[运行与原件索引](../validation/B2/RunSummary.md#n4-isolated-whole-frame-handoff)保留实际 fence 与回执。已通过的[首帧分配失败对照](../validation/B2/RunSummary.md#n4-isolated-first-frame-allocation-controls)未重跑，完整 N4 和生产门禁仍开放。

**契约审查已关闭；N4 隔离验收 PASS（生产门禁仍关闭）。** 2026-12-23，owner 签收 `b8906fa` 交接建议的四项变更，权威定义见 rev7 [C-LIFE-01](DESIGN.md#L526) / [C-ORD-01](DESIGN.md#L920)。首帧分配与三组交接证据复用，不重跑。夹具先上传合成资源，CREATE 是 Native 逻辑事件，capture/fallback 在 frame-0 tags 前录制，不替代 HDRP 生产顺序验证。完整 B2、生产 callback/Guide/HDRP/Player RR evaluate 仍未通过或启用。

**N4 审查与新证据（隔离范围 PASS）：** Owner 已签收 rev7 C-LIFE-01/C-ORD-01；隔离 DoD 证据完成。复用 `FirstFrameAllocatePresent/Missing` 与 `WholeBatch NeverHanded/Accepted/Unknown` 旧证据，未重跑。实机新证据索引：[N4Overlap03](../validation/B2/N4Queue/N4Overlap03.xml)（隔离 RTX D3D12 Editor 正例）、[N4ActiveDomain01/02](../validation/B2/N4Queue/N4ActiveDomain01.xml)（02 为修正 harness 的通过轨迹）、[N4Unsupported03](../validation/B2/N4Queue/N4Unsupported03.xml)（修正 D3D12 callback gate 后的 D3D11 拒绝正例）、[N4PermanentNoReceipt01](../validation/B2/N4Queue/N4PermanentNoReceipt01.xml)（永久无回执进程边界负例）、[N4DeviceLoss01](../validation/B2/N4Queue/N4DeviceLoss01.xml)（真实 Unity RTX D3D12 `RemoveDevice()` 负例）、[N4UnforcedDomain01](../validation/B2/N4Queue/N4UnforcedDomain01.trace.txt)（无宿主守卫的强制域卸载负例）、[N4HostedDomain02](../validation/B2/N4Queue/N4HostedDomain02.xml)（自动 host guard 域重载正例）、[NativeOwner01](../validation/B2/N4Queue/N4NativeOwner01.xml)（WARP/Native 7/7）。Overlap03 两代在相机销毁与测试 SRP Dispose 时，分别有两帧不同 ticket 与不同实际 Unity fence target，第二帧记录时第一帧未完成：gen1 `40 < 41 < 42`，gen2 `60 < 61 < 62`；两代各按 drain/fence → 匹配 RELEASE → RTHandle retire 收口，全部退役后才正常 `slShutdown`。实际域重载探针请求时仍有活跃 gen2 ticket，ActiveDomain02 手动锁和 HostedDomain02 自动 host guard 均延迟 reload，后者在无锁调用 `RequestScriptReload` 下于退役/shutdown 后自动解锁并观测真实 reload，重载与退出均保持 `generation=0 drained=1 released=2 receipt=8589934595 hostRetired=8589934595 sdkLoaded=0 shutdown=0`。D3D11 隔离 Editor callback 为 null、无 tickets/release/SDK load。PermanentNoReceipt01 在真实进程边界无 RELEASE 匹配时仍保持 `released=0`、`sdkLoaded=1`、shutdown 阻塞和 lease 存活，进程退出通知不记为成功，[trace](../validation/B2/N4Queue/N4PermanentNoReceipt01.trace.txt) 记录退出时 `released=0 sdkLoaded=1 shutdown=-1`；DeviceLoss01 在活跃票据调用 Unity `ID3D12Device5::RemoveDevice()` 后 fence 为 `UINT64_MAX`，后续 submit/read 返回 `GLX_RR_E_DEVICE`，无 release 回执或 host retired ack，SDK 未卸载，[trace](../validation/B2/N4Queue/N4DeviceLoss01.trace.txt) 记录设备移除与退出均为 `released=0 sdkLoaded=1 shutdown=-1`；无守卫 [N4UnforcedDomain01.trace.txt](../validation/B2/N4Queue/N4UnforcedDomain01.trace.txt) 保留为失败对照：不加锁的域重载在 gen2 `drained=0`、`released=1`、`sdkLoaded=1`、`shutdown=-1` 时直接发生，重载前后票据未退役，测试未产出最终 XML 且隔离 Editor 需强制终止，说明该路径不能作为成功证据。[N4HostedDomain02.trace.txt](../validation/B2/N4Queue/N4HostedDomain02.trace.txt) 记录自动 host guard 的 `host-lock-during-active` → `unforced-reload-requested-while-active` → `sdk-shutdown-event` → `host-unlock-after-retire` → `before/after-assembly-reload` 顺序，主机上下文仍由隔离 fixture 提供。

**N4 结论与剩余边界：** N4 隔离 DoD 通过；未发现需要跨域接管的不可延迟路径仍在未验证状态下被当作成功——无守卫的域重载作为负面证据保留并隔离至进程终止，不记成功；设备丢失后不实现独立弃置协议，按冻结契约隔离至进程边界。生产 HDRP/Guide/C ABI 唯一交接点、生产宿主接线、W2.5、B2–B4、内容认证、设备稳定性和发布仍独立开放。因此不接生产 callback、不放行生产 Guide、不运行生产 HDRP/Player RR evaluate。

**此前 W2a 提交检查点（非验收）**：本轮 W2a 增量以 `e5f0edb` 为起点，分切片提交；Checkpoint02 是提交前的外置备份，不是发布包。先核对 `git status`；不要恢复或提交原有两份 ProjectSettings，也不要纳入 Inventory01、Period04 中断遗留的两组 `Assets/InitTestScene*.unity` 及其 meta。新增 50 份 B2 XML 与 `E:/DLSSRR-Evidence/B2-W2a-02` 原件逐字节一致（SR03、SR04 在对应 Results 目录），含 37 份 Unity 通过、12 份 Unity 失败、1 份 CTest 离线报告，不能按文件数合计为通过用例。无 XML 的设备移除另见运行摘要。

**恢复顺序**：[V5/Run-01](../validation/evidence/V5/Run-01/Summary.md) 已复用 Stack02 图，在独立 D3D12 工程完成单 lobe、无 coat 的 ForwardOnly StackLit 混合诊断，保留负例、修复前失败及正向写入 XML。生产 G2 仍拒绝 StackLit。[Sponza 候选清单](../validation/B2/WP-G/G8-GuideContract.md#sponza-候选内容盘点w2a) 逐项核对 217 个槽位，但缺失脚本、动态内容和 owner 认证未关闭；[方向光、点光、聚光采样复测](../validation/B2/WP-B/B7-Sampling.md#方向光点光聚光-soft-shadow-方向采样) noisy 各 33 张不同图，Classic 99 张逐字节不变。[RTAO/RTSSS 发射点实测](../validation/B2/WP-B/B7-Sampling.md#rtao-与-rtsss-发射点随机输入) 证实旧随机输入重复，修复后两者不再共享首步方向输入，Classic 的 198 张输入图逐字节不变。[Opaque Alpha Cutout](../validation/B2/WP-G/G8-GuideContract.md#opaque-alpha-cutout-诊断w2a) 的 Deferred/Forward 几何、镂空和背景对照通过，修复了物理 MRT 尺寸。[双层 LayeredLit 镂空](../validation/evidence/V5/Run-03/Measured.xml) 的受控双路 GPU 对照通过，尚未认证 Sponza 原材质。[G7 Build04/05](../validation/B2/RunSummary.md#g7-development-player--standalone-classic-diagnostic) 分别通过 Classic Deferred 与 Forward-only D3D12 Development 10/10 预览，Build04 另通过非开发 Mono 产物裁剪检查；尚未验证交互控制或生产 RR。[透明玻璃及移动粒子](../validation/B2/WP-G/G8-GuideContract.md#透明玻璃和粒子混合诊断w2a) 已有同帧 D3D12 混合和不透明 Guide 对照，仅为 Classic 诊断。[动态材质槽认证](../validation/B2/RunSummary.md#dynamic-renderer-material-slot-attestation--2026-12-23) 已用真实 Renderer 验证换材质、失效及重新登记；P1 仍需接入项目动态对象的完整 owner 清单及生产覆盖。透明折射、深度/MV 及正式 V9 仍开放。P2 已实测 SSGI 确实消费上一帧颜色，以及手动关闭面光滤波时必须保留归一化和 analytic 通道；下一步是审查 SSGI 生产回退规则、决定是否扩展面光生产旁路，而不是复跑已有探针。[B6](../validation/B2/WP-B/B6-Audit.md) 标明 SSGI 历史反馈和面光历史/归一化的 DESIGN 审查点；[设备移除调查](../validation/B2/RunSummary.md#device-removal-follow-up--windows-event-correlation) 已定位三次 WER 141 的时间与记录，未定位故障命令。N2 的实机 OptimalSettings 查询需确认超出原 N0 的授权；VRAM 还需可分配 viewport。真实 N3 必须另获首次评估授权；之后按任务表依赖推进 W2b、W2.5、B2，未通过不得进入 B3/B4。

**历史：rev6（2026-12-22，驱动升级前）；B0 owner 已签收；W0.5/N0 event-only preparation 已提交于 `b87578a`；D3D12 read-only inspection/copy/state-restore probe preparation 已提交于 `c021c05`；HDRP Editor camera-format fixture 与测量记录已提交于 `128e2b0`；本地 N0 probe DLL staging/忽略记录已提交于 `d8a17aa`；Streamline SDK/头文件/许可证证据已记录于 `dcafa01`，NGX App ID 0 的开发限定范围已记录于 `9a291af`。** Streamline Production x64 构建现已成功：`sl.common.dll`、`sl.dlss_d.dll`、`sl.interposer.dll` 留在 SDK `_artifacts` 目录，构建日志与 SHA-256 见 `validation/B0/Environment.md`；未复制到 Unity 项目。已取得 TechPowerUp `nvngx_dlssd.dll` 310.9.16.0 x64、NVIDIA 签名有效的本地候选（ZIP/DLL 哈希见环境表）；owner 已确认 Streamline/NGX/Reflex 许可仅限本地开发，并授权该签名候选仅用于本机 Editor/Development Player N0 兼容性验证，不打包、不分发。canonical notices 路径已确认是 `Assets/Plugins/Glx.DLSSRR/THIRD-PARTY-NOTICES.txt`。SDK-independent probe 已在 Editor 与 StandaloneWindows64 Development Player 分别通过 2/2；其 XML/log 路径见 `validation/B0/Environment.md`，仅为 N0-prep 子证据。SL-diagnostic 的 unsigned/production/development 组件集与独立 harness 均已按候选分开记录运行证据；development API diagnostic 在 Editor/Player 通过，但 RR2 被低于 `580.00` 的驱动禁用，故完整 N0/C-ENV-01 仍开放。已创建 Contracts/Runtime/Native/测试骨架与环境记录，添加恒 Off preflight stub；尚未改变渲染行为。契约定义/状态/顺序/三模式矩阵/ABI/失败与验证判据以 [DESIGN.md](DESIGN.md) §0.1 的 `C-*` 索引为唯一权威；本文只报状态/阻塞/下一步，不复述设计。**SL-diagnostic N0 前置门未关闭时，不得执行 `slInit`/support query 或任何 Streamline API。** D9/D10 保持开放验证项（B2/R5a-R5b）。完整 N0 由集成者执行并通过后才允许 N1；N3 Native synthetic-resource smoke evaluate 只验证 Native API/command stream，首次 production/HDRP RR evaluate 在 W2.5 R5b（任务 V4a/V4b 与 G8 guide gate 通过后）用于曝光验证；B2 做完整 MVP RR 首验与 Hard Gates。

**W2a 无 evaluate 交接**：[实测与失败记录](../validation/B2/RunSummary.md)。Inventory01 EditMode 32/32；Native03 N2/N3 离线 2/2；Camera02 V3 八分支通过，面积光仅手动 filter 对照；Jitter02 七组 Classic Guide 与非零 TAA 抖动实测；Preview02 Editor 65/65，十通道 PNG。Mixed03 HDRP 66/66，修正 ForwardOnly 遮挡后 2255 个误标像素，Unlit 仍拒绝。随后独立 FakeBackend 进程再次发生设备移除（2/3，0x887A0006），Classic 未执行；[隔离复测与 Mixed04](../validation/B2/RunSummary.md#device-isolation-and-mixed04) 分进程 2/2、1/1，等待场景卸载后四套 102/102，V3 与八组 ClassicGuides 通过；未复现不等于修复，不能认定与 Inventory01 同因。G2 内容变化须由 owner 主动失效并重新核对清单。G7 外置开发构建 Build01 缺光追资源，Build02 显式引用后十通道通过，仅 Classic。[Period02](../validation/B2/WP-B/B7-Sampling.md) 修正 Performance RTGI noisy 方向的 8 帧和 128 像素重复，33 帧探针验证，非跨效果签收。Period05 修正不透明 Performance RTR noisy 方向重复，配对探针只验证单平面。Period04 面光 Classic 提交后第三次设备移除；[Fence02](../validation/B2/Fence02/Run-20261223-023915-266/) 面光预热读回后四套 103/103、V3 和 ClassicGuides 通过，非根因关闭或 Native fence 证明。[SR04](../validation/B2/SR04/Run-20261223-025024-673/) 外置 SR 与五帧切换各 1/1，Classic 显式关闭相机 DRS/DLSS，RR 能力拒绝为 fake；双条件编译、V2 和 SRFallback 通过。下一步检查其余采样、特殊材质和混合覆盖、SSGI 历史及 N2/R1b/R2b 实测前置条件；N3 离线不授予首次 evaluate 权限，未开放 C3 real 或 W2b。

### 当前交接点：`16aad76` 之上的 W2a 提交

本轮增量在本地 `main` 上按工作包提交，以 `16aad76` 为基线，不推送。两份既有本地设置的 SHA-256 未变，两组旧临时场景保留、不纳入。原始日志、材质清单、GPU 数据和本地二进制保存在 `E:/DLSSRR-Evidence`，失败 XML 与通过 XML 分别保留。以 [B2 Summary](../validation/B2/Summary.md) 判断门禁，不以本表的局部证据代替验收。

| 目标 | 当前证据 | 下一动作及未关闭项 |
|---|---|---|
| P0/P1 混合材质、完整内容与生产 Guide | [限制版 StackLit D3D12](../validation/evidence/V5/Run-01/Summary.md)、[G8 清单与实材质](../validation/B2/WP-G/G8-GuideContract.md)：217 槽、24 材质、17 条未解析且当前未绑定的贴图引用。另有动态槽变更失效、Bricks、LayeredLit cutout、经典透明和 G7 Development Player 证据。 | Owner 确认缺失脚本、未解析引用处置、全部动态来源/允许的运行期变更。继续验证特殊材质、逐字段适用集合和写入、生产资源同帧交接，保留未知内容拒绝；G8/V4a/V4b、G7 交互与 release 运行未验收。 |
| P2 噪声、SSGI 和面光历史 | [B6](../validation/B2/WP-B/B6-Audit.md)：实测 SSGI 读上帧颜色；面光经典路径按槽位判定连续性，[最小场景 DXR 1/1](../validation/B2/AreaPolicy/MinimalDXR.xml) 验证关闭滤波无历史导入、历史字节不变、恢复时旧历史无效。[B7](../validation/B2/WP-B/B7-Sampling.md) 有各效果的限定样例。 | 先审查 SSGI 整相机 fail-closed 路由与面光是否纳入生产旁路；有实质冲突先变更 DESIGN。继续跨效果验证；B7b 不早于 C4/R4b。最小场景不覆盖 Sponza、多灯、生产 RR 和视觉质量。 |
| P3 Native/Runtime 与首次 evaluate | 仅限本机隔离 Editor 的 [N3 真实 evaluate](../validation/B2/N3Unity/Evaluate04.xml) 和 [SDK 错误完整回退](../validation/B2/N3Unity/EvaluateFallback01.xml) 通过；已验证 live OptimalSettings、分配后 VRAM 和 Unity fence 后 RELEASE。生产 callback 仍为空。 | N4 隔离多帧、租约、正常退出及 WARP 设备故障已有证据；按页首停靠点审查生产首帧时序、交接未知及退出终止路径。N4、N5、C3 real 未验收。 |
| P4 稳定性及回归 | [设备记录](../validation/B2/RunSummary.md#device-removal-follow-up--windows-event-correlation) 保留四次确认移除与两次零 removal reason 的 DXR PSO/SIGSEGV。单项通过不关闭稳定性；没有 DRED 触发命令。 | 优先从已保留资料获取 DRED 或准备有界、与 Unity 同设备的采集；不要为求绿色复跑完整 Sponza，也不改 TDR。新变更的全套回归、SR/SRFallback 和 Release Player 尚未重验。 |
| W2b、W2.5、B2–B4 与最终交付 | **隔离 N3 通过，B2 未通过，B3/B4 未启动；生产/HDRP RR evaluate 未授权、未执行。** | 按 [任务依赖](todolist.md) 推进 N3→W2b→C5/V4a/V4b/G8→R5b→B2；再验证 B3/B4 视觉、Player、性能/显存、异常恢复及长期稳定性。发布和再分发须另审。最终仍需逐条映射源码、实测、XML 与 Git 切片，再出 Current State + Goal 和完整审计。 |

**授权边界（当前）：**N0 诊断授权与后来已分别批准的 N3 real evaluate、live OptimalSettings、成功分配后的 VRAM 查询是不同范围。后者仅限当前本机 RTX、隔离 D3D12 Editor、经核验的五份 development DLL、App ID 0 与合成资源，授权项均已在下列实测中验证。没有生产 App ID、HDRP／Player RR evaluate 或 SDK 再分发授权。

**N3 技术核对：**[N0 Editor/Player 证据](../validation/B1/N0/Report.md) 通过的 copy 在 Unity 当前命令列表上等待 Unity frame fence，并将探针自己的源 buffer 从 COPY_SOURCE 恢复为 COPY_DEST；它没有证明 SDK 改写后的 PSO、root signature、描述符堆和 Unity 全局绑定能恢复。生产 `glx_rr_get_render_event_func` 仍返回 null，`glx_rr_submit_frame` 没有提交队列及权威资源 registry；HDRP `FinalizeRRPreflight` 仍向 coverage builder 传入生产者 mask 0。恢复时以隔离 N3 synthetic harness 为首个实现入口，不应先接通生产 callback 或放行 producer 标记。真实恢复需以同一命令列表上的后续 Unity draw/dispatch、读回和受控失败回退为证，不能只检查返回码或复用 WARP 结果。

**N3 Unity 预检（2026-12-23，非 N3 验收）：**RTX 5060 Ti / `595.97`、Unity `2022.3.62f1`，五份 NVIDIA development DLL 的 Authenticode 均为 `Valid`，SHA-256 与 [N0 signed development 基线](../validation/B1/N0/Report.md#official-signed-development-candidate-diagnostics) 一致。外置 `E:/DLSSRR-Evidence/Build/N3UnityPreflight01` 的隔离 Editor 工程未装入任何 Streamline DLL。使用 `GLX_RR_N3_UNITY_PREFLIGHT=ON` 构建测试 DLL；`-testCategory N3UnityPreflight -assemblyNames Glx.DLSSRR.N3PreflightTests` 筛选用例，`-glxN3ReadbackPrefix` 保留原始读回。`NativeReplay04`（1/1）在原生回调恢复已知 viewport/scissor 并由 Unity 重绑目标后，原命令列表两端及 frame fence 一致，draw 1024/1024、dispatch marker 正确；`NoReplay04`（0/1，参数 `-glxN3NoReplay`）仅关闭原生恢复，draw 出现 65/1024 错误，命令列表/fence/dispatch 仍正常。两次及前序失败的 XML、日志和可用读回留在该目录。仅证明该夹具的 raster 对照，不证明 SDK 改写的完整状态恢复、RR fallback、viewport RELEASE 或 Player；App ID `0` 的许可仍止于 N0，真实 evaluate、OptimalSettings 与 VRAM 均未调用，生产 callback/Guide 不变。

**N3 合成纹理与回退预检（同一外置工程，非 SDK 验收）：**`SyntheticFallback01`（1/1）在 Unity 的实际 D3D12 命令列表创建/上传 10 个 FP16、D32、MV 等合成纹理（无可选 SSS），执行回退 copy、后续 Unity draw/dispatch 和 native readback；960×540 的输出 518,400 像素全部匹配，fence 完成后才映射并释放 native 资源引用。`SyntheticNoCopy01`（0/1，额外传 `-glxN3SkipFallbackCopy`）仅跳过 copy，输出 518,400 像素全部保留哨兵，draw/dispatch、fence 仍匹配。两个 run 各自保留 `.xml`、`.log`、`.rgba8`、`.uint32` 及 4,147,200 字节 `.rgba16f`；这是 Unity 实机的受控回退准备，不证明 SDK 绑定、SDK 失败恢复、真实 evaluate 或 `slFreeResources`。

**本机隔离 N3 授权及实时尺寸（2026-12-23）：**owner 分别批准当前 RTX 本机、隔离 Unity D3D12 Editor、已核验的五份开发 DLL、传入 App ID `0` 的合成资源首次 evaluate、实时 `OptimalSettings`、成功分配 viewport 后查询 RR VRAM；不包含 Player、生产 callback/Guide、生产 App ID 或分发。`GLX_RR_N3_UNITY_LIVE=ON` 独立目标复用现有签名/哈希与设备绑定检查。`Optimal01` 使用完整官方包目录，日志显示检索到额外组件，不作为授权范围内的基线；`Optimal02/03` 改用外置 `SignedFive`，init/device/support/optimal/shutdown 均为 0，Quality/Preset F 推荐输入 1280×720、输出 1920×1080，始终未调用 allocate/evaluate/VRAM。SDK 日志中的 `100721531` 与 Streamline 临时 ID 常量一致，不是传入或批准的生产 ID。新目录白名单在查询前拒绝额外 DLL，`OptimalReject01` 保留失败 XML、无 SDK 日志。下一步在同一隔离工程验证实际 options/allocate、tag/常量、evaluate、Unity 状态完整恢复、读回和 fence 后 RELEASE；VRAM 仅在 allocate 成功后读。

**N3 实际分配／显存／释放（仍无 evaluate）：**外置 `N3UnityPreflight01/Allocation01.xml` PlayMode 1/1，附同名 Unity 日志及 `Allocation01-SDK/sl.log`。锁定 SDK 的 RR 分配入口读取同 viewport 的 frame 0 common constants/资源 tags；隔离目标启用 frame-based tagging，在 Unity DIRECT list 上传 10 份原生合成纹理，初始 options → bootstrap token 0/反 Z 常量/9 个 tags → `slAllocateResources` 均为 OK。NGX 明确创建 viewport 42，记录 1280×720 输入、1920×1080 输出。RELEASE 事件观察到 Unity fence `36 >= 31`，分配成功后 `slDLSSDGetState` 返回 **182,557,420 bytes** 估算值，`slFreeResources`/`slShutdown` 均为 OK，此后才释放夹具纹理；未调用 `slEvaluateFeature`。frame 0 bootstrap 先保留在隔离实现，生产契约的分配／Guide 时序差异留到 N3 实测后单独审查，不接通生产 callback，也不把本次分配证据算作 N3/B2 通过。

**N3 合成资源实机通过（仅本机隔离 Editor）：**[Evaluate04](../validation/B2/N3Unity/Evaluate04.xml) 为真实 evaluate 正例，1280×720→1920×1080、frame 1、viewport 42、9 个 SDK tags；同一 Unity DIRECT list 上后续 draw 0/1024 mismatch、dispatch `0x4d13aa79`，2,073,600 个 FP16 像素无哨兵、NaN/Inf。整表 `ClearState` 后 draw 不正确，保留 `Evaluate01–03`；正例只解绑 SDK 的 compute root signature、恢复 fixture viewport/scissor，后续 Unity 显式重绑渲染目标和全局纹理并发出 draw/dispatch。[EvaluateFallback01](../validation/B2/N3Unity/EvaluateFallback01.xml) 有意不传 viewport，SDK 返回 20，整帧 fallback 位级一致；[EvaluateNoCopy01](../validation/B2/N3Unity/EvaluateNoCopy01.xml) 同错误但禁用 copy，2,073,600 像素全留哨兵，按预期失败。成功与受控失败均确认 fence 后 `slFreeResources`/shutdown 成功。九份 XML 与 `E:/DLSSRR-Evidence/Build/N3UnityPreflight01` 原件逐字节一致；同目录还保留 Unity/SDK 日志、RGBA16F/RGBA8 与 dispatch 原始读回。此结论不覆盖一般 Unity binding 恢复、N4 多帧、生产/HDRP、Player、质量或设备稳定性。

**W2b / N4 合成队列切片（非完整验收）：**[Native CTest 6/6](../validation/B2/N4Queue/Measured.xml) 验证有界票据、不可变快照、pending 不写 failure、拒绝错 event/重复/过期 ID，以及两个 WARP 资源世代分别受各自 CPU-signal fence 约束。隔离 Unity [队列 1/1](../validation/B2/N4Queue/UnityQueue02.xml#L27) 使用 `-batchmode -force-d3d12 -force-gfx-mt -testPlatform PlayMode -testCategory N4UnityQueue -assemblyNames Glx.DLSSRR.N3PreflightTests`，确认主线程和 render thread 不同，两代各有两个停收前排队、停收后消费的票据。四个实际 Unity fence target 分别为 30/31/38/39；每代分别拒绝仍有未消费票据时、最后一票据已录制但 fence 未完成时的 RELEASE；两代只在真正 drain 后释放。第二代拒绝旧票据重放，四幅 FP16 原始图独立复核合计 28,800 像素位级匹配。[首轮 0/1](../validation/B2/N4Queue/UnityQueue01.xml#L48) 未开启线程化，按预期不满足跨线程断言，失败和当时的第一帧读回均保留。日志、两份 XML 的原件及读回位于 `E:/DLSSRR-Evidence/Build/W2b-N4-Queue01`。此切片未加载 Streamline，不证明 GPU 帧重叠、SDK 多帧 token/释放、相机销毁或管线重建；生产 C ABI 队列入口、callback 和 Guide 保持关闭。

**C-LIFE-01 时序证据与下一门：**[BootstrapPresent](../validation/B2/N4Queue/BootstrapPresent.xml) 与 [BootstrapMissing](../validation/B2/N4Queue/BootstrapMissing.xml) 的实际 Unity 分配只差 frame 0 tags。缺 tags 时 `slAllocateResources=25`，SDK 明确报告无法找到 `kBufferTypeScalingInputColor`，跳过 VRAM，未调用 evaluate；带 tags 时 `allocate=0`，VRAM 和 fence 后释放通过。建议生产顺序在同一 Unity 命令列表改为 `CREATE → capture/fallback → bootstrap tags/ALLOCATE → EVALUATE`，重建仍先完成 drain/fence/旧 `RELEASE`；已分配复用帧不重复 bootstrap。这个顺序尚未写入冻结 DESIGN 或生产路径，不得借用夹具私有 bootstrap 放行生产 Guide。契约审查须同时处理 [§4.6](DESIGN.md#L526) 与 [C-ORD-01 step 12](DESIGN.md#L915) 的 emit 顺序：现有 `glx_rr_allocate_viewport(handle, outId)` 本身没有资源或常量，若维持 C ABI，须在同批提交内将 ALLOCATE 和首个 EVALUATE 的不可变快照按 viewport/generation 绑定，不能读取上一帧或任意待消费票据。另需将 [§4.5](DESIGN.md#L516) 的“event 结束后释放 slot”区分为录制完成可查询结果、GPU fence 达到后才回收资源。完成 N4 和首帧契约审查后，才能按依赖开放 C3 real/C4；B2 未通过，B3/B4 未启动。

**C-LIFE-01 首帧票据配对（隔离验证）：**[NativePair01 6/6](../validation/B2/N4Queue/NativePair01.xml#L21) 验证 ALLOCATE 与首个 EVALUATE 原子申请两个 slot，同批持有相同的不可变 `FrameWork` 与资源引用；容量只剩一位时不占 slot、不消耗 ID；错句柄/尺寸/世代、非 reset 首帧、乱序 claim 和已确认过期批次均被拒绝。ALLOCATE 录制成功或失败后才放行首个 EVALUATE，失败时由下一事件走原有失败检查和 fallback，不等 GPU fence 才开放结果；资源仍按 fence 退休。[UnityPair01 1/1](../validation/B2/N4Queue/UnityPair01.xml#L27) 在两代的 RTX D3D12 独立渲染线程上验证配对票据消费：首帧每代各拒绝一次提前 EVALUATE，合成输入准备与首帧代理事件同一 DIRECT list/同一 fence（34、43），复用帧无新 ALLOCATE。四帧原始 FP16 独立复核 0/28,800 mismatch；二代均在 drain 后释放，两份 XML 与外置原件逐字节相同。此运行的 ALLOCATE/EVALUATE 事件仅记录合成资源 copy，未加载 SDK，不是 `slAllocateResources`/多帧 RR 证明。下一步在授权范围内用同一配对帧快照接 SDK bootstrap/逐帧 token，验证 SDK 失败回退、fence 后 free 和重建；冻结 DESIGN/C ABI 和生产路由未改。

**N4 真实 SDK 多帧切片（仅授权的隔离 Editor）：**[LiveQueue01 1/1](../validation/B2/N4Queue/LiveQueue01.xml#L27) 与 [LiveQueueFallback01 1/1](../validation/B2/N4Queue/LiveQueueFallback01.xml#L44) 在 RTX D3D12 独立渲染线程使用五文件白名单、App ID 0、实测 Quality/Preset F 1280×720→1920×1080。两代分别使用 viewport 42、43；各以配对快照绑定 frame 0，再在同一 DIRECT list 执行首帧 evaluate。四帧观察到 SDK token index 1–4，复用帧不重分配，每帧先重填输出哨兵。正例四帧 SDK 均返回 0，整帧无哨兵/非有限值；失败用例第 4 帧有意不传 viewport，SDK 返回 20，记录 `SpatialFallback`，2,073,600 像素位级一致。两次都拒绝提前 RELEASE，free 成功，第二代 free 后 shutdown 成功。Unity/SDK 日志、XML 和逐帧 FP16 原件位于 `E:/DLSSRR-Evidence/Build/W2b-N4-Queue01`。这不是任意绑定恢复、同一 viewport ID 重建、相机/管线销毁、Player 或生产路径的验收；未扩展 SDK 授权，未查询新的 VRAM 数据。冻结契约及 C3/C4 的宿主交接仍未完成，生产 callback 与 Guide 未放行。

**N4 同一 viewport ID 重建（仅隔离 Editor）：**[LiveReuse01](../validation/B2/N4Queue/LiveReuse01.xml#L32) 与 [LiveReuseFallback01](../validation/B2/N4Queue/LiveReuseFallback01.xml#L44) 各 1/1，使用 `-glxN4ReuseViewport`。两代均用 SDK viewport 42；第一代 fence 完成并 free 后，第二代使用新合成资源、frame 0 bootstrap 和 reset，拒绝旧票据重放。第二代更换 input color / color-before-transparency 后，首帧较第一代首帧有 2,065,696/2,073,600 像素变化，独立复核一致；失败用例的第 4 帧 SDK 返回 20，整帧 fallback 位级一致，之后 fence → free → shutdown 成功。尺寸和 preset 不变；不证明动态尺寸重建、生产宿主 lease 或任意相机/管线销毁。原始 XML、日志、FP16 在 `E:/DLSSRR-Evidence/Build/W2b-N4-Queue01`。

**N4/C4 宿主销毁审查（只读，非验收）：**[相机解绑](../../../Assets/Plugins/Glx.DLSSRR/Runtime/DlssRRCameraBinding.cs#L24) 只去掉内容绑定；[管线 Dispose](../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.cs#L984) 直接走 PostProcess / HDCamera 清理；[服务 Dispose](../../../Assets/Plugins/Glx.DLSSRR/Runtime/DLSSRRRuntimeService.cs#L276) 清空托管记录而不 drain。现有 [viewport 表](../../../Assets/Plugins/Glx.DLSSRR/Runtime/DlssRRSubmissions.cs#L37) 在 RELEASE 排队成功时移除记录，[Guide lease](../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/RR/RRGuideResources.cs#L143) 的 `Retire` 不验证 GPU fence 或 Native 回执。销毁验收必须证明宿主在相机/管线失效后停收，保留已提交票据和 RTHandle lease，通过独立于原相机的有效 Unity 提交路径排空并等待各实际 fence，收到 Native RELEASE 成功回执后才 retire/reuse；失败或超时不得沿成功路径提前清理。当前生产 backend 仍断开，Classic 读回、fake 票据和隔离夹具原生纹理释放均不能替代该证据。

**N4 宿主销毁／Unity 持有输出（隔离版，非 C4 验收）：**[HostLifecycle04 1/1](../validation/B2/N4Queue/HostLifecycle04.xml#L27) 使用 `N4UnityHostLifecycle`、`-force-gfx-mt -glxN4ExecuteEvaluate -glxN4ReuseViewport -glxN4ControlledFailure`。同一 viewport 42，两代分别由 Camera `OnDestroy` 和实际测试 SRP `Dispose` 停收；测试协程在原 owner 退出后发出停收前排队的票据，拒绝新提交、待录制和 fence 未达的 RELEASE，直到 Native free 回执后才释放 Unity 输出。Unity FP16 RenderTexture 是真实 SDK output tag；底层 DXGI 9 typeless、逻辑 FP16 DXGI 10，夹具通过 v8 Request/NotifyResourceState 交接。两代最后一帧 Unity 和 Native 各 4,147,200 words 完全一致；第 4 帧 SDK 错误 20，独立原始 FP16 复核 2,073,600 像素位级回退。Native 回执后由主线程释放输出，两代最后 target/free completed 分别 42/51 和 67/72，第二代 shutdown 成功。[01](../validation/B2/N4Queue/HostLifecycle01.xml#L49) color-buffer 未注册，[02](../validation/B2/N4Queue/HostLifecycle02.xml#L58) 暴露 typeless 拒绝，[03](../validation/B2/N4Queue/HostLifecycle03.xml#L49) 相机阶段成功但 batch 没启动测试 SRP；[NativeHost01](../validation/B2/N4Queue/NativeHost01.xml) 回归 6/6。保留原始 XML、Unity/SDK 日志和 FP16。此证据不覆盖已在 GPU 执行时销毁、生产 `HDRenderPipeline.Dispose`、生产 Guide RTHandle 或域/设备退出；需在 C-LIFE-01 契约审查后验证生产宿主边界。

**N4 宿主销毁／已录制但 fence 未达（隔离版）：**[HostPendingFence01](../validation/B2/N4Queue/HostPendingFence01.xml#L27) 在 `N4UnityHostPendingFence` 中先发出真实首帧的配对事件，销毁回调直接在 Native 读取已录制结果和 Unity fence。Camera `OnDestroy` 为 `39 < 40`，测试 SRP `Dispose` 为 `59 < 60`，输出仍存活。夹具随后完成第二票据、拒绝两类提前 RELEASE；两代 Unity / Native 读回逐字一致，SDK 错误 20 整帧 fallback，实际 release 完成值 48/69 后才由宿主释放纹理。[HostPendingFence02 1/1](../validation/B2/N4Queue/HostPendingFence02.xml#L27) 增加第二票据仍未录制的断言：销毁时相机为 `31 < 32`、SRP 为 `49 < 50`，最后两帧 Unity/Native 读回一致，独立复核第四帧 0/2,073,600 回退像素不匹配。此结果证明录制完成不等于 fence 完成，不测 GPU 物理执行区间、生产 HDRP 或域/设备退出。生产交接另须区分已 emit 但未 claim 的 ticket 和明确未 emit 的预留 ticket：前者必须随原命令流排空，后者仅凭宿主确认的截止边界取消，不得因为 owner 消失而丢弃已 emit 的任务或重新发出未通过 preflight 的任务。

**N4 预留票据退役边界（隔离版）：**[NativeEmission01 6/6](../validation/B2/N4Queue/NativeEmission01.xml#L21) 验证 ring 区分 `Reserved` / `Emitted` / `Recording` / `Retired`；首帧 ALLOCATE/EVALUATE 成对承诺，不能各自承诺，回调不能 claim 未承诺的票据。宿主确认 cutoff 只取消 `Reserved`，停收后仍消费此前承诺的工作；录制后按实际 fence 退役。[HostEmission01 1/1](../validation/B2/N4Queue/HostEmission01.xml#L27) 在相机销毁与测试 SRP Dispose 时分别取消票据 4/8，拒绝迟到的回调，保留同截止帧的已承诺票据 3/7；夹具随后交给 Unity 实际录制并完成读回。两代按 fence 顺序 Native free 后才释放 Unity 输出，第 4 帧的 2,073,600 像素回退独立复核完全匹配。这里的承诺是提交前的不可撤回准备，不证明该时刻 Unity 已接收第二个事件。生产尚需定义 command buffer 丢弃或提交失败的确认、整帧批次承诺及 Guide lease 与 RELEASE 回执关联；未接通生产 callback 或放行 Guide。

**HDRP 整帧交接边界（源码复核，生产仍断开）：**[Core RenderGraph 异步切换](../../../Packages/com.unity.render-pipelines.core@14.0.12/Runtime/RenderGraph/RenderGraph.cs#L1578) 可在图内先 `ExecuteCommandBuffer` 后 `Clear`；[HDRP 请求尾部](../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.cs#L2483) 即使捕获 RenderGraph 异常，也可能继续交接原缓冲，[最外层](../../../Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.cs#L2259) 另执行 `Submit`。因此不能用异常、相机销毁、`Clear` 或 `Submit` 尚未调用来判定票据未交接。生产时应在可证明的单一图形缓冲交接点原子承诺整帧，只有能够证明未交给 Unity 的批次才能取消；交接结果不明时停止新提交且保留 lease，不可当作 RELEASE 成功。上述是 C-LIFE-01/C-ORD-01 的变更审查输入，未改变冻结 DESIGN 或生产行为。

**N4 整帧承诺与 Unity 交接对照（隔离版）：**[NativeBatch01 6/6](../validation/B2/N4Queue/NativeBatch01.xml#L21) 验证 CREATE/ALLOCATE/EVALUATE 同帧批次原子承诺，缺配对、逆序及跨帧批次均被拒绝且不改变票据状态。[HostHandoff01 1/1](../validation/B2/N4Queue/HostHandoff01.xml#L27) 在相机销毁、测试 SRP Dispose 两条路径中分别确认：从未交给 Unity 的缓冲先 `Clear` 再截止，可取消票据 4/8；票据 3/7 仍保留，随后 `ExecuteCommandBuffer` 再 `Clear` 仍收到回调并完成读回。第 4 帧 SDK 错误 20，独立 FP16 复核 0/2,073,600 像素不匹配；两代 free 时完成值/目标分别 43/36 和 65/59，收到 Native 回执后才释放 Unity 输出，第二代 shutdown 成功。两份 XML 与外置原件逐字节一致。此轮未在 Unity 播放完整 CREATE/ALLOCATE/EVALUATE 原子批次，也未验证生产交接异常或 Guide lease；生产 callback 与 Guide 仍断开。

**N4 实际 Guide RTHandle 租约与 RELEASE 回执（隔离版，非 C4 验收）：**[GuideLease01](../validation/B2/N4Queue/GuideLease01.xml#L21)、[GuideLease02](../validation/B2/N4Queue/GuideLease02.xml#L21) 各 1/1，[NativeGuideLease01](../validation/B2/N4Queue/NativeGuideLease01.xml#L2) 6/6；三份 XML 与外置原件逐字节一致。隔离项目引用嵌入 Core 14.0.12，将原版 `RRGuideResources.cs`、`RRInputCapture.cs`、`DlssRRContracts.cs` 与夹具源码放入同一测试程序集，由程序集版本定义启用 `GLX_RR_ISOLATED_GUIDE`，用 `N4UnityGuideLease` 启动；未加载 HDRP 管线，只有 Guide pool 的输出 RTHandle 被送入 SDK，其余输入仍是合成纹理。相机销毁/测试 SRP Dispose 立即禁止访问租约，但保留已录制且 fence 未达的输出；夹具宿主在未观察到交接结果、仅有 fence 完成、收到旧世代或错误票据回执时均不 retire。迟到的旧世代 RELEASE 即使在第二代 fence 完成后也被 Native 拒绝。正确回执 `4294967299` / `8589934595` 后才分别 retire 并确认输出被销毁；`GuideLease02` 两代 free 完成值/目标为 48/40、72/65，Unity 与 Native 读回均 0/4,147,200 words 不一致，SDK 错误 20 的整帧回退独立复核 0/2,073,600 像素不一致。交接未知是夹具故意不向 owner 提供结果，不是 Unity/HDRP 真异常；回执为夹具协议，未修改生产 C ABI。第二代夹具仍在租约 retire 前调用 `slShutdown`，未验证 C-LIFE-01 规定的进程退出顺序、域/设备退出或交接永久未知时的收敛。生产 callback 与 Guide 仍断开，C3/C4 未验收。日志和逐帧 FP16 原件位于 `E:/DLSSRR-Evidence/Build/W2b-N4-Queue01`。

**N4 `RELEASE → RTHandle → slShutdown` 顺序（隔离版，非退出钩子验收）：**[GuideShutdown01 1/1](../validation/B2/N4Queue/GuideShutdown01.xml#L48) 把 Native free/回执和 SDK shutdown 拆为不同渲染事件。第二代最后一个已承诺票据延后交给 Unity，连续三个观测帧仍 pending；无对应 `RELEASE` 回执时，拒绝宿主退役确认与 `SHUTDOWN`，输出和 SDK 均保持存活。夹具随后将该票据原样交给 Unity 一次；SDK 错误 20，原始 FP16 回退独立复核 0/2,073,600 像素不一致。两代 free 完成值/目标分别 47/43、77/68。第二代已 free 并发回正确回执但 Unity 输出仍存活时，再次拒绝关闭；确认 RTHandle/Unity 对象销毁后，主线程提交同一票据的宿主退役确认，拒绝旧/重复确认，随后在独立渲染线程 `slShutdown=0`，SDK 不再加载。此证据只验证可恢复的有限等待和正常设备上的显式协议；不覆盖 Unity 交接异常、永久无回执、Editor 域卸载、进程退出或设备丢失。[ShutdownOffline01 1/1](../validation/B2/N4Queue/ShutdownOffline01.xml#L21) 用同一二进制通过无 SDK 回归，四帧 28,800 像素一致；两份 XML 与外置原件逐字节相同，原始日志和读回仍在 `E:/DLSSRR-Evidence/Build/W2b-N4-Queue01`。生产 callback、Guide 和冻结设计未改。

**N4 真实 Editor 退出回调观测（正常退出，隔离版）：**[EditorExit01 1/1](../validation/B2/N4Queue/EditorExit01.xml#L21) 在 `N4UnityGuideLease` 增加 `-glxN4ObserveExit` 与 `GLX_RR_EXIT_TRACE` 文件路径；[独立退出轨迹](../validation/B2/N4Queue/EditorExit01.trace.txt) 顺序为渲染线程 `slShutdown=0` → `ExitingPlayMode` → `EditorApplication.quitting` → 两次 `kUnityGfxDeviceEventShutdown` 通知。每一行均验证 active generation 0、ring drained、两代已释放、Native 回执与 Unity 退役确认一致、SDK 未加载；两次设备通知不解释为两次设备销毁。该批处理未观察到退役之后的程序集重载、`Application.quitting` 或插件卸载通知；不证明这些钩子能挽救退出时尚未退役的工作，也不证明设备丢失。两份证据与外置原件逐字节一致，日志和原始图像保持外置；生产路径不变。

**N4 真实 Editor 域重载观测（退役完成后，隔离版）：**[EditorDomain01 0/1](../validation/B2/N4Queue/EditorDomain01.xml#L42) 完成 SDK 退役并返回 EditMode，但只有 `RecompileScripts` 未观察到程序集重载，保留[失败轨迹](../validation/B2/N4Queue/EditorDomain01.trace.txt)。[EditorDomain02 1/1](../validation/B2/N4Queue/EditorDomain02.xml#L68) 用隔离 asmdef 的 Editor-only 设置运行 EditMode `N4UnityDomainReload`：真实 PlayMode 合成 RR → 明确退役并 `slShutdown=0` → `ExitPlayMode` → `EditorUtility.RequestScriptReload()`／`WaitForDomainReload`。独立复核[原始轨迹](../validation/B2/N4Queue/EditorDomain02.trace.txt)：`Application.quitting` 发生于离开 PlayMode，之后进入 EditMode，真实 before/after reload、Editor quitting 和设备关闭通知都保持相同的最终回执，active generation 0、drained=1、released=2、SDK 未加载。`EditorExit01` 和 `EditorDomain02` 第四帧各独立核对 2,073,600 个回退像素零差异。两轮域重载 XML／轨迹逐字节归档，Unity/SDK 日志和原始图像仍外置；隔离 asmdef 已恢复 PlayMode 的常规配置。不证明活跃票据跨域继续执行、无回执时强制退出、设备丢失或生产 C4。

**N4 设备移除时冻结未决票据（Native + 隔离正常退出回归）：**[NativeDeviceRemoval02 7/7](../validation/B2/N4Queue/NativeDeviceRemoval02.xml#L63) 在独立进程的 WARP 软件设备上挂起真实 D3D12 queue fence，再调用 `ID3D12Device5::RemoveDevice()`。运行时返回 `DXGI_ERROR_DEVICE_REMOVED`（`0x887a0005`），目标 2 的未完成 fence 变为 `UINT64_MAX`。记录结果在移除前可查；观察到设备故障后已录制与已承诺票据保留并返回 `GLX_RR_E_DEVICE`，拒绝新入队、承诺、消费和重启，只允许宿主确认从未交接的预留票据按截止取消。夹具接入故障检查，设备关闭通知若遇活跃世代或未关闭 SDK 也冻结队列，不沿成功 RELEASE/SHUTDOWN 路径执行；这一主动故障分支仅在 Native/WARP 验证，未在 RTX 上强制移除设备。[DeviceGuardUnity01 1/1](../validation/B2/N4Queue/DeviceGuardUnity01.xml#L58) 与[退出轨迹](../validation/B2/N4Queue/DeviceGuardUnity01.trace.txt#L1) 验证相同队列代码没有破坏隔离 RTX 正常退役/退出，受控失败整帧回退独立检验 0/2,073,600 像素差异。三份档案与外置原件逐字节一致。故障时保留并非回收成功，尚无生产宿主跨域持有、确定弃置或设备恢复证据；生产 callback 与 Guide 仍断开。

**收口核对：**AreaPolicy、AreaTemporal、Native06–08 的 11 份代表性通过/失败 XML 与外置原件逐字节一致，未将反例计为通过。两个原有设置的哈希仍与任务基线一致，未暂存或提交。提交轮未重跑 Unity 验证。

| 阅读顺序 | 内容归属 |
|---|---|
| [DESIGN.md](DESIGN.md) | 最终设计：五条解耦子系统（Native Plugin / HDRP Bypass / 双模式 DLSSPass / Guide 契约 / Runtime+UI）、渲染顺序、状态机、Hard Gates |
| [research.md](research.md) | 第三方引用与可复查证据：Streamline 文档/头文件、RTX UI 指南、HDRP 源码行号、Unity API、UI/许可结论与待复核项 |
| [todolist.md](todolist.md) | 任务拆分（N/C/B/G/R/V）、并行波次、Barrier B0-B4、文件所有权、验证矩阵、停止条件 |
| **本文** | 当前状态、已冻结/待确认决策、如何继续、开放风险、验收台账、变更记录 |

---

## 1. 当前结论（状态摘要，设计细节以 DESIGN 为准）

- **目标**：在 Windows x64/D3D12、Unity 2022.3.62f1、HDRP 14.0.12 中按 DESIGN 的 C-* 契约完成并验证 DLSS-RR；只有 B2 Hard Gates 全部有可复核证据才算完成，任何阶段不得以编译或部分探针结果代替。
- **唯一规范**：状态机=C-STATE-01；三模式逐 pass 矩阵=C-MODE-01；顺序=C-ORD-01；Guide=C-RT-01..10；jitter/MV=C-JIT-01；ABI/ticket=C-ABI-01；生命周期=C-LIFE-01；改造符号=C-MOD-01；coverage=C-COV-01；失败=C-FAIL-01；环境冻结=C-ENV-01；验证=C-VAL-01。实现与并行分工必须服从 DESIGN。
- **阶段门**：先冻结并核验 W0.5 输入；分别完成 N0-prep/probe 与 N0 SL-diagnostic；完整 N0 通过后才开 N1/W1；B1 通过后才开 W2；N3 synthetic evaluate、R5b 首次 production/HDRP evaluate、B2 full MVP evaluate 保持三个不同门，详见 DESIGN/todolist。
- **当前状态**：SDK-independent N0-prep/probe 在 Editor 与 StandaloneWindows64 Development Player 均通过 2/2。原始 unsigned SL set 的 Editor 失败和官方 signed production candidate 的 App ID 0 拒绝保留为独立历史证据；在 owner 更新的 driver `595.97` 上，official signed development no-evaluate SL-diagnostic 在 Editor/Player 各通过 1/1，所有 API 结果码为 0，D3D12 supported，且 Editor NGX log 无 RR2 driver-floor disablement。完整 N0 对已授权的本地 development scope PASS；未执行 RR evaluate，production App ID 仍未授权。N1/W1 可按既定 gate 启动；N2/W2 仍受 B1 gate 约束。

---

## 2. 决策状态（单一来源：DESIGN §11）

所有 D1–D12 的定义与冻结状态以 [DESIGN.md](DESIGN.md) §11 为唯一来源：D1–D8/D11/D12 的技术决策源自 rev4 基线，已由 rev5 B0 owner 于 2026-12-22 签收；D9（preset）与 D10（曝光域）仍为开放验证项（D9: B2；D10: R5a→C5→V4b/G8→R5b 最小真实 evaluate，B2 完整首验）。阻塞项见 §7，不在此重复。

---

## 3. 仓库当前状态（交接必须知道的锚点）

- **本轮已修改/创建**：
  - 四份计划文档：`DESIGN.md`、`research.md`、`todolist.md`、`HANDOFF.md`（状态同步到 B0 签收与 W0.5）。
  - `validation/B0/Environment.md`：记录已测环境与阻塞项；Unity executable、MSVC/Windows SDK、CMake、RTX GPU/driver、Streamline v2.14.16 checkout/header/license hashes、官方 release package SHA-256/Authenticode 与构建日志已记录；本地开发许可与 canonical notices 路径已由 owner 确认。原始未签名、官方 production 与官方 development 三种 runtime 的 Editor/Player 诊断结果已分别记录；更新至 driver `595.97` 后 development no-evaluate API 诊断在 Editor/Player 通过，Editor NGX log 无 RR2 driver-floor disablement；完整 N0 对本机 owner-approved development scope PASS，RR evaluate 未执行且 production App ID 仍未授权。
  - `Assets/Plugins/Glx.DLSSRR/`：Contracts DTO/接口/registry、Runtime/Contracts asmdef、Runtime asmdef、Native CMake skeleton、EditMode/PlayMode/TestFakes asmdef 与 fake backend/runtime service、Windows Development Player 菜单入口。
  - HDRP Runtime asmdef 与现有 Runtime.Tests asmdef 增加 Contracts reference；新增 `HDRenderPipeline.RRDispatch.cs` 恒 Off preflight stub，未接入调用点、不改变渲染行为。
  - `docs/chat/HDRP各信号降噪器为何独立运行.md` 为既有附件，本轮未修改。
- **未修改**：`Packages/manifest.json`、`ProjectSettings`、场景/资产及现有第三方插件；未加入 Streamline SDK/DLL。SL-diagnostic DLL 与 runtime set 仅为本地 ignored staging，不进入提交。
- **环境**：Unity `2022.3.62f1`（`ProjectSettings/ProjectVersion.txt` 提交 `4af31df58517`）；HDRP/Core `14.0.12` 内嵌包；Linear；uGUI 1.0.0 + TMP 3.0.7；Test Framework 通过开发包可用。
- **现有 DLSS**：HDRP `DLSSPass.cs` 是 SR-only，依赖 `ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE`、`NVIDIA.NVUnityPlugin`、`NVIDIA.GraphicsDevice`、`NVIDIA.DLSSContext`；项目当前**没有** Streamline SDK/插件源码或 DLL（仅 `Library/ShaderCache` 有 DLSS 缓存文件），需要后续引入/锁定版本并在 Runtime/Player 配置插件目录。
- **现有参考实现（不要破坏）**：`PLAN/01-GraphicsDebugConsole/docs/*` 与 `Assets/Plugins/Glx.GraphicsDebugConsole/**`（UGUI/TMP 调试台，仅作为可选 RR 调试 UI 参考/宿主）；`Assets/ThirdParty/UnityIngameDebugConsole/**` 与本任务无关，不修改。
- **Git**：当前分支 `main`；W0.5/N0 event-only preparation 为 `b87578a`；D3D12 inspection/copy/state-restore probe preparation 为 `c021c05`；HDRP Editor camera-format fixture/measurement 为 `128e2b0`；本地 N0 probe staging 状态为 `d8a17aa`；Streamline checkout/header/license 事实为 `dcafa01`；NGX App ID 0 的开发限定范围为 `9a291af`。本次环境状态同步记录于本文件与 `validation/B0/Environment.md`。Streamline SDK 构建 DLL 位于 `E:\GitHub\Streamline\_artifacts`，未复制进项目；已取得 NVIDIA 签名的 `nvngx_dlssd.dll` `310.9.16.0` 本地候选（外部 ZIP/DLL hash 见 `validation/B0/Environment.md`），仅用于本机 Editor/Development Player N0 兼容性验证，不打包、不分发；本地开发许可与 notices path 已确认，runtime 路径/组件集与独立诊断 harness 已冻结。SDK-independent N0-prep/probe 已在 Editor/Player 各通过 2/2；原始 unsigned Editor SL-diagnostic、official signed production App-ID rejection、official signed development Editor/Player API diagnostics 均已分别记录；driver `595.97` 下 development diagnostics 在 Editor/Player 通过，Editor NGX log 无 RR2 driver-floor disablement，完整 N0 对本机 owner-approved development scope PASS；RR evaluate 未执行，production App ID 仍未授权。N0-prep 和 SL-diagnostic XML/log、HDRP Editor 格式测量结果与原始证据路径见 `validation/B0/Environment.md` 与 `validation/B1/N0/Report.md`。

---

## 4. 关键设计/实现锚点（给下一次会话）

### 4.1 HDRP 源码地图

所有路径相对于 `Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/`：

- 现有双模式改造入口：`RenderPipeline/RenderPass/DLSSPass.cs`（LS 136 `SetupFeature`；LS 289 `ViewState`；LS 337 `UpdateViewState`；LS 380 `SubmitDlssCommands`；LS 435 `CameraState`；LS 612 `InternalNVIDIASetupDRSScaling`；LS 657 `InternalNVIDIABeginFrame`；LS 687 `InternalNVIDIARender`）。
- PostProcess 注入：`RenderPipeline/HDRenderPipeline.PostProcess.cs`（LS 522 StopNaNs、524 DynamicExposure、526 BeforePost DLSS、550 DoF、552 AfterDoF DLSS、561 MotionBlur、600-605 AfterPost、708 DoDLSSPasses、720 DoDLSSPass）。
- 相机/门控：`RenderPipeline/HDRenderPipeline.cs`（LS 1215-1237 DLSS setup/DRS、2050-2093 DRS 每相机、2517 强制关 AA）；`RenderPipeline/Camera/HDCamera.cs`（LS 766 `IsDLSSEnabled`、807 `RequiresCameraJitter`、1872-1899 jitter 生成/写入）；`RenderPipeline/Camera/HDAdditionalCameraData.cs`（376-403 DLSS 字段）。
- 光追/旁路：
  - `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingAmbientOcclusion.cs`（47 RenderRTAO、169 DenoiseAO）。
  - `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingIndirectDiffuse.cs`（277 Performance、460 Quality Denoise、479 DenoiseRTGI）。
  - `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingReflection.cs`（408 Performance、593 Quality、614 DenoiseReflection；219 AdjustWeightRTR、298 UpscaleRTR）。
  - `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingSubsurfaceScattering.cs`（203-219 `DenoiseRTSSS`；301-316 `Trace -> Denoise -> Combine`，RR active 时跳 temporal denoise）。
  - `RenderPipeline/Raytracing/HDRenderPipeline.RaytracingDeferredLightLoop.cs`（271 distanceBuffer R32F、342/390 绑定 `_RaytracingDistanceBuffer`）；`RaytracingDeferred.compute:53,82`；`RayMarching.compute:58,77,133`。
  - `Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsDirectional.cs`（33/246-253）；`HDRenderPipeline.ScreenSpaceShadowsPunctual.cs`（41/283-291）。
  - `RenderPipeline/Raytracing/HDRaytracingManager.cs:787` `RayTracingHalfResAllowed`。
  - `Lighting/ScreenSpaceLighting/HDRenderPipeline.ScreenSpaceGlobalIllumination.cs:392-465`（DenoiseSSGI/Upscale）；`HDRenderPipeline.LightLoop.cs:1181-1385`（SSR accumulation）。
- 引导来源：`Material/NormalBuffer.hlsl:20-44`（octahedral+perceptualRoughness）；`Material/Lit/Lit.hlsl:488-555,640-690,780-905`（GBuffer Layout/Encode/Decode）；`HDRenderPipeline.LightLoop.cs:10-53`（LightingBuffers 分离绑定）；`HDRenderPipeline.RenderGraph.cs:150-235,273-277,310,318,320`（渲染顺序；depth/MV capture pass 固定在 `RenderCustomPass(BeforePostProcess,310)` 后、`RenderAfterPostProcessObjects(318)` 前）；`HDRenderPipeline.SubsurfaceScattering.cs:125,288`。
- 现有 `DLSSPass` 资源 helper：`DLSSPass.cs:13-104`（ViewResourceHandles/CreateCameraResources 等，仅 5 个 SR 输入）。

### 4.2 外部/第三方锚点

- Streamline 文档/头文件快照在研究环境 `/tmp/streamline_docs/`（非仓库持久文件）：`rr.md`（版本 2.14.16）、`main.md`、`hook.md`、`sl_core_types.h`、`sl_consts.h`、`sl_dlss_d.h`、`dlss_dEntry.cpp`、`dlss_d.json`、`rr_checklist.md`、`rr_validation.md`、`rr_skill.md`、`dlss_rr_integration.pdf/txt`；详细引用见 `research.md §1`。
- `research.md §7` 列出了所有实施前必须复核项及所属 Barrier；开工前先看该表，不要假设已解决。

---

## 5. 如何继续（下一次会话直接执行）

### 5.1 B0 文档基线（rev5，已签收）

1. C-* 契约索引、preflight/fallback 时序、测试落点与证据目录规则已由 B0 owner 于 2026-12-22 签收；D9/D10 仍按原计划作为开放验证项。
2. D9 preset 与 D10 exposure 仍为明确开放验证项（owner/task/acceptance 见 DESIGN §11 与 todolist R5a/R5b）；实现不能自行猜。
**W0.5 / N0 状态**：Streamline SDK 路径/实际版本/header/DLL hash 已记录；owner 已接受 Streamline/NGX/Reflex 许可仅限本地开发，确认 canonical notices 路径 `Assets/Plugins/Glx.DLSSRR/THIRD-PARTY-NOTICES.txt`，并对 App ID 0 作了本机范围确认。官方 release package 的 SHA-256/Authenticode 与各 runtime 的 Editor/Player evidence 已记录：更新后 driver `595.97` 的 signed development API diagnostics 均通过，Editor NGX log 无 RR2 driver-floor disablement。完整 N0 对本机 owner-approved development scope PASS；C-ENV-01 的生产 App ID 授权仍未关闭；RR evaluate 未执行。N1/W1 依阶段门开放，N2/W2 仍等待 B1。不得绕过签名校验或伪造环境/标识；不要把 SDK 全量/Dev DLL 直接提交。
4. `validation/B0/Environment.md` 已记录项目/Unity executable、OS build、MSVC/Windows SDK/CMake、GPU/driver、Test Framework resolved version、batch command templates 与外置 raw evidence root `E:\DLSSRR-Evidence`。HDRP Editor 目标相机颜色格式已通过独立 D3D12 PlayMode 实测记录为 `B10G11R11_UFloatPack32`；已完成 SDK source/version/hash、官方 release package SHA-256/Authenticode、本地开发许可与 App ID 0 范围记录；SL-diagnostic runtime set/路径和独立 harness 已冻结。原始 unsigned 集合 FAIL，官方 signed production candidate 的 Editor rerun 因 production NGX 拒绝临时 App ID 0 而 FAIL；official signed development candidate 的 Editor/Player API diagnostics 均通过，但 driver floor 仍使 RR2 不可用。兼容性仍通过 N0 加载、requirements/support/version 与日志证据判定；Quality/Asset 静态格式不能替代运行期采样。

### 5.2 第二步：W0.5 骨架（集成者，不能交给并行子代理抢）

按 `todolist.md §3.1` 创建：

- C0 Contracts：`RequestedMode / ActiveMode / Availability` 三字段、failure code/reason、`IDlssRRRuntimeService`/`IDlssRRBackend`、viewport/frame/resource DTO；HDRP 只引用 Contracts。
- `Runtime/Glx.DLSSRR.Runtime.asmdef`（WP-R owns managed P/Invoke/service）、Native 目录（WP-N owns C++ ABI/queue）、项目侧 EditMode/PlayMode test asmdef、Shared Fakes；HDRP Runtime.Tests asmdef 已存在，在其 `Tests/Runtime/RayTracingRR/<WP>/` 增测试，不建重复 asmdef。
- HDRP new partial/guide 文件骨架；集成者建立 W1 恒返回 Off 的 `FinalizeRRPreflight(HDCamera, CullingResults)` 签名 stub，供 WP-B 接线并保证 B1 可编译；C3 fake 功能实现放 W2a；HDRP Runtime asmdef 的 Contracts reference 由集成者独占；创建/复用 Windows Player build entrypoint。
- 记录 C-ENV-01 全部字段（Unity executable/project path、OS build、MSVC/SDK 版本、EditMode/PlayMode filter/XML/log commands、Windows build target、RTX GPU/driver、Streamline SDK version/path/license、NGX App ID 审批状态）到 B0 Environment。
- 下发 W1 brief：WP-N 先准备不含 Streamline header/link/API 的 N0 harness；C-ENV-01 门关闭后由集成者跑 Unity N0 runtime；N0 pass 后 WP-N 才做 N1；WP-C（C1/C2）、WP-B（B1-B5/B8）、WP-G（G0/G1/G3a）、WP-R（R0/R1a/R2a/R5a）、WP-V（V0）可并行 mock 准备。G3b、R1b/R2b 与 Native 实接放 W2；所有子代理不启动 Unity，不直接写 `PLAN/**`；Unity/Barrier/证据归档由集成者执行。

### 5.3 第一轮需要做的事情（按顺序）

1. **B0 收口**：owner 签收 C0 DTO/接口/状态、service/backend 边界、owner/文件矩阵、early candidate/final preflight、两类 fallback、coverage fail-closed、测试与清理规则；D9/D10 保持带 owner 的开放验证项；本轮 rev5 修订不等于 B0 签收。
2. **W0.5 骨架**：建立 Contracts/Runtime/Native/测试目录与 asmdef；给 HDRP Runtime 与现有 Runtime.Tests asmdef 增加 Contracts reference；固定 `validation/B0/Environment.md` 的 Unity batch commands、Contracts/Runtime EditMode、项目 PlayMode、HDRP Runtime.Tests 三类 filters、XML/log 统计规则、Player build entrypoint；不改渲染行为。
3. **N0 preparation + runtime**：WP-N 先准备 SDK-independent 的最小 C++ native event/no-op/copy harness 和步骤；C-ENV-01 的 SDK/许可/NGX App ID 门关闭后，集成者在 Unity 2022.3.62f1 D3D12 Editor/Player 执行 N0 runtime，验证 `slInit` 候选时机、`slSetD3DDevice`/support query、device/queue/command list、render event 与 no-op/copy+restore；记录 Editor/Player 差异并输出 pass/fail Report。N0 runtime 不执行 `slEvaluateFeature(kFeatureDLSS_RR)`；N3 synthetic-resource smoke evaluate 与 W2.5 R5b 首次 production/HDRP evaluate 分开记录；N0 fail 时停止 N1/N2/RR Native 主线。
4. **W1 受门控准备**：WP-C（C1/C2）、WP-B（B1-B5/B8）、WP-G（G0/G1/G3a）、WP-R（R0/R1a/R2a/R5a）、WP-V（V0）；N0 pass 后 WP-N 才做 N1。G3a/R1a/R2a 只做 contract/mock，不等待真实 Native。
5. **B1 Barrier**：集成者按 B0 命令跑编译、EditMode、PlayMode mock/SR regression；审阅已通过的 N0 runtime 与 N1 编译结果；仅 B1 通过后启动 W2 Native/real integration。
6. **W2a/W2b**：W2a 并行 Native N2/N3、fake C3、G2/G3b/G4-G8、B6 与 B7a sampling audit、R2b/R3/R4a/R6a/任务 V1–V4a，N2 ABI 就绪后接 R1b；N4 完成后 W2b 才接 C3 real/C4/R4b/R6b，再接依赖 C4/R4b 的 B7b reset/history integration（C4→R4b/B7b，C3 real→R6b）。
7. **W2.5 顺序**：R5a 已冻结后由 C 接 C5（BeforePost capture/fallback prefill/evaluate callsite），C5 完成后依次跑 V4b/G8 guide gate 与 R5b 最小真实 RR evaluate 曝光验证；不能让 R5/C5 互相等待。B7b reset/history integration 依赖 C4+R4b，在 W2b 接线，不阻塞 W2a 的 B7a sampling audit。
8. **B2/B3**：在 RTX 真机执行真实 RR/guide/motion/coverage/fallback/Player/perf 证据；B3 对 unsupported content 使用 coverage preflight + classic fallback 证据，不把错误 guide capture 算作支持。

### 5.3.1 B0 签收检查项（引用，不复述契约）

唯一契约定义见 DESIGN §0.1，签收只核对以下 ID 是否闭合；如本文件与 DESIGN 不一致，以 DESIGN 为准：

- 依赖方向/不变量 → C-DEP-01；环境冻结与阻塞回填 → C-ENV-01。
- 状态机、preflight、fault latch → C-STATE-01；三模式逐 pass 矩阵 → C-MODE-01；改造符号 → C-MOD-01。
- ABI/C# interop、事件 ID、submissionId、资源语义 → C-ABI-01；生命周期/同步点 → C-LIFE-01。
- 引导逐字段 → C-RT-01..10；顺序/捕获点 → C-ORD-01；content profile/coverage → C-COV-01。
- jitter/MV 归属与冻结值 → C-JIT-01；失败分类/日志 → C-FAIL-01；验证输入/dump/阈值/gate → C-VAL-01。

跨文件改动走 todolist 文件所有权矩阵（单阶段唯一 owner，见矩阵注释）。

### 5.4 Barrier 操作与产物规则（摘要）

- **B0**：事实/接口/owner/测试/cleanup baseline 完成；D9/D10 保持有明确 owner 的开放验证项。
- **B1**：WP ready → 集成者按 `validation/B0/Environment.md` 固定命令跑编译/EditMode/PlayMode/SR regression；N0 已由集成者实测并签收；输出 XML/log/summary。
- **B2**：C5 + V4b/G8 guide gate + R5b 最小真实 RR evaluate 曝光验证完成后，RTX 真机 Editor PlayMode + dev overlay 完整最小 RR 首验/多帧验证；满足 Hard Gates 初验；否则修复，不得带病进 B3。
- **B3**：任务 V5–V9 通过；Player 冒烟/coverage preflight/fallback/perf 证据齐全；确认 SR/Classic 回归；只做提交卫生预检查，不删除后续仍需的 raw evidence。
- **B4**：最终代码审查、许可/发布清单、canonical notices、DLL 版本/hash 清单、文档回填与最终清理/留存、owner handoff；Phase2 另批。
- WPs 不直接写 `PLAN/**`；向集成者返回报告内容/测试 XML/log/capture metadata。Barrier 结论归档到 `validation/B0`–`B4/`；追溯证据另按 `validation/evidence/V1`–`V9/Run-nn/` 归档，Barrier Summary 必须引用对应 evidence path/Run，二者编号不可混用。
- 每个 evidence Run 保留 Summary、Issues（无问题也写明观察范围）、可判读 overlay/status screenshot；该 Run 执行了自动化测试时必须附 XML，确实没有自动化测试时在 Summary 写明 `XML: N/A` 及原因。任务 V5/任务 V6 另存 guide 值/coverage，任务 V7–任务 V9 保存按模式命名的代表捕获。完整 raw logs/videos/RenderDoc dumps/dev overlay 连拍留在项目外或 gitignore staging，并记录文件名、大小、SHA-256；B4 后不自动删除外部文件。只清理本任务创建的临时 build/spike output/重复日志，不删除用户已有数据。

---

## 6. 高风险主题索引（实现前只读 DESIGN 对应契约）

| 主题 | 唯一来源 |
|---|---|
| `DLSSPass` 双后端拆分、不要混用 SR context/table | C-MOD-01、C-MODE-01 |
| RR/SR/TAA/DRS/DOF/Post 的互斥与门控 | C-MODE-01 |
| RTAO/RTGI/RTR/Shadow/SSGI/RTSSS 的保留/跳过与 raw 数据源 | C-MODE-01 |
| Guide 字段/格式/默认值/线性/world normal/roughness/hit distance/SSS | C-RT-01..10 |
| Jitter/MV 归属、单位、符号、缩放与相位 | C-JIT-01 |
| 曝光域与 `ApplyExposure`/reset | DESIGN §8.1、§5.5、D10 |
| 原生资源生命周期、submission ring、命令列表恢复、flush/shutdown | C-LIFE-01、C-ABI-01 |
| 失败、fallback copy、fault latch、状态字段 | C-STATE-01、C-FAIL-01 |
| 验证输入/dump/阈值/gate | C-VAL-01 |

---

## 7. 待确认风险/开放问题（交接首要清单）

| 项 | 状态/影响 | 负责/解决 Barrier |
|---|---|---|
| N0：`slInit` 与 Unity DXGI/D3D12 时序 + 原生 command list 获取 | **通过（本机开发范围）：SDK-independent probes 与 official signed development no-evaluate API diagnostic 在 Editor/Player 通过；driver `595.97`，Editor NGX log 无 RR2 driver-floor disablement；production/App-ID 与原始签名失败均保留为单独历史证据；未执行 RR evaluate** | 集成者 / B1（N0）；在满足 NGX RR2 driver floor 的获授权环境中重新确认 support |
| NGX App ID 与审批状态 | App ID `0` 的开发限定批准已记录（`STATE/DATE/OWNER` 见 `validation/B0/Environment.md`）；本机 Editor/Development Player N0 范围内该子门已关闭，无生产/发布效力 | 已关闭（本地开发范围） |
| Streamline SDK/runtime/Dev DLL 策略 | SDK v2.14.16 source/version/build hashes、官方 release package SHA-256/Authenticode 与本地开发许可范围已记录；runtime set/路径和独立 harness 已冻结。原始 unsigned、官方 production 与官方 signed development 候选结果均保留；driver `595.97` 下 development API diagnostic 在 Editor/Player 通过，Editor NGX log 无 RR2 driver-floor disablement；不绕过签名校验、不提交 SDK/Dev DLL | 集成者在达到 RR2 driver floor 的获授权环境中重验 / W0.5-N0 |
| `eDefault` vs `Preset F` 与 ColorBeforeTransparency 兼容 | 决定 D9 未冻结 | B2 实测（C/G/R） |
| `preExposure` clamp / ApplyExposure / 自动曝光历史域 | D10；先 R5a 契约，后 R5b 验证 | R5a/C5/V4b/G8/R5b / B2-B3 |
| RTSSS temporal denoiser + SSS guide 公式/顺序 | 公式与顺序已在 C-RT-10/C-ORD-01 冻结；B8/G6 验证 | B8/G6 / B2-B3 |
| HDRP jitter 符号/轴映射、mvecScale、MV 哨兵（C-JIT-01/C-RT-04） | `jitterOffset` 符号/轴为待 B2 首帧 overlay 验证的冻结假设；`mvecScale=1.0`/`motionVectorsJittered=eFalse` 由 HDRP NDC 0..1 MV 存储与 unjittered 矩阵推导；不匹配先改契约表 | B1/G3b / B2 |
| `EnvBRDFApprox2` 与 `PerceptualRoughnessToRoughness` 对齐 | 已在 C-RT-06 冻结公式与测试向量；G1 验证 | G1 / B2 |
| RTR Performance `_RaytracingDistanceBuffer` 语义与 miss 值；Quality RTR 无输出 | 影响 G4/MVP 范围；契约见 C-RT-08/§7 | G4 / B2 |
| Forward/特殊材质 guide 覆盖（Hair/Fabric/Eye/AxF/Decal） | 完整性认证规则见 C-COV-01 | G2 / B3 |
| SSS 公式（final color vs diffuse）与 HDRP SSS 顺序 | 已在 C-RT-10/C-ORD-01 冻结；影响皮肤效果 | G6 / B2-B3 |
| 透明/折射与 SSR accumulation | C-MODE-01 默认禁用非 RT SSR accumulation；透明/折射仍需 coverage/depth/MV 测试 | G5/B6 / B3-B4 |
| D3D12/Player runtime 与 HDRP camera color-buffer format | Editor 与 StandaloneWindows64 SDK-independent N0 probe 已在 D3D12 运行并分别通过 2/2；HDRP Editor 相机 RT 已独立采样为 `B10G11R11_UFloatPack32`；官方 signed development N0 SL-diagnostic 在 Editor/Player 通过 API 检查；driver `595.97` 下 Editor NGX log 无 RR2 driver-floor disablement，完整 N0 对本机 owner-approved development scope PASS | 集成者 / W0.5、N0（格式测量独立于 Streamline 门） |
| Native 资源生命周期/D3D12 state/命令列表恢复 | 高风险，需反复测试 | N0/N3/C4 / B2 |
| PostProcess SR-only gates / RR-only facade creation / PostProcess disabled | 可能静默跳过 RR 或在错误颜色域执行 | C5 + B1；RR-only/mock 验证 / B1-B2 |
| Early eligibility 与 Resize 后 final preflight 的状态交接 | 若提前写 ActiveMode，会在尺寸/coverage 未确认时 bypass；GPU producer mask 尚未执行不可用于 preflight | W0.5 stub + B1 callsite 传入 `CullingResults`；C3 fake 后由 WP-C 汇总 WP-G 的 CPU coverage/resources/exposure，在 RenderGraph 构建前选择 route；producer written mask 留给 G8/B3 验证 |
| HDRP Service 与 Backend 双状态机 | ActiveMode 可能由 HDRP/Runtime 重复计算 | C0：HDRP 只调用 RuntimeService，HDRP 决定 per-camera ActiveMode，Runtime 保存 backend 状态并接收 report / B0-B1 |

---

## 8. 验收台账与证据索引

- 当前：`validation/` 已创建；B0 已由 owner 签收；W0.5 SDK-independent event/D3D12 probe preparation 已提交（`b87578a`、`c021c05`）；HDRP Editor camera-format measurement 已通过并随 `128e2b0` 记录；N0-prep Editor 与 StandaloneWindows64 probe 均通过 2/2，报告在 `validation/B1/N0/Report.md`。完整 N0 的 SL-diagnostic Editor/Player 已在官方 signed development runtime 与 driver `595.97` 下通过 no-evaluate 诊断；XML/log 与哈希见 `validation/B1/N0/Report.md`。本机 owner-approved development scope N0 PASS；production App ID 与 `slEvaluateFeature` 仍未授权/执行。HDRP Runtime PlayMode 的 2 个通用样例不构成 DLSS-RR/N0 证据。
- Barrier 目录 `validation/B0`–`B4` 保存 Summary 和必要的门禁附属报告；例如 `validation/B1/N0/Report.md`、`validation/B2/WP-B/B6-Audit.md`、`validation/B2/WP-G/G8-GuideContract.md`。这些路径不构成第二套 canonical evidence bundle。
- 可追溯证据包统一存入 `validation/evidence/V1`–`V9/Run-nn/`，raw logs/视频/RenderDoc dump 默认放 git worktree 外的本机 `E:\DLSSRR-Evidence`（绝对根路径已写入 B0 Environment）；若不得不放 worktree 内，先设精确本地 ignore 并用 `git check-ignore -v` 验证。每个 Barrier Summary 引用具体 Vn/Run。包内保留环境/命令/结果 Summary、Issues、自动化测试 XML（适用时）、可判读 overlay/status 截图，以及该版本要求的代表捕获/metrics。
- 证据要求：命令可复跑、测试结果明确、日志包含 requested/active/渲染尺寸/jitter/MV scale/reset/guide 缺失/fallback reason；不得只附主观截图。

---

## 9. 变更记录

- **2026-12-21 rev0**：基于聊天附件、HDRP 14.0.12 源码核对、Streamline 文档/头文件快照（2.14.16）与调研结论，完成 `DESIGN.md`、`research.md`、`todolist.md`、`HANDOFF.md`；确定五条解耦子系统、双模式 `DLSSPass` 复用边界、MVP 范围/回退/Barrier 与 N0 前置风险；无产品代码改动。
- **2026-12-21 rev1**：完成初轮事实与执行复核；修正 N0/N1 顺序、R5a→C5→R5b 依赖、Contracts 状态命名、Native/managed ownership、RenderGraph guide producer/callsite owner、RTSSS bypass、fixed per-camera resolution gate、preflight/当前帧 fallback、test 落点/批处理命令模板、canonical evidence 与临时产物清理规则；无产品代码改动。
- **2026-12-21 rev2**：按复核附件拆分 R1/R2/R4/R6、G3 的 mock 与 Native/管线接入阶段；补齐 PostProcess RR-only/asset injection/SR mask/AfterPost/FinalPass/disabled 门控、`HDCamera.UpsampleSyncPoint()` 和无参 half-res helper 边界；明确 early eligibility 与 Resize 后 final preflight、HDRP-only RuntimeService facade、coverage report owner、fallback/output descriptors、Runtime.Tests asmdef reference 和 Git 状态；仍无产品代码改动，待 B0 签收。
- **2026-12-21 rev3**：复核 N0 不做 RR evaluate、统一 content profile snapshot 类型、补齐 HDRP Runtime.Tests 单独 filter、明确 preflight failure 与 enqueue/evaluate failure 的不同帧内行为，并统一 Barrier 与 V1–V9 evidence Run 目录及留存规则；补齐 `BeforePostSpatialFallbackPass`、`CullingResults`/CPU coverage 边界、W0.5 preflight stub、`QueueFailed`/`SpatialFallback` 与 Runtime 单写者语义、Barrier 附属记录规则；已提交于 `63d77ab6641ce3003cb0c990ecd9e30473facb0e`，无产品代码改动。
- **2026-12-21 rev3 review corrections**：统一 `ActiveMode` route 与 `LastExecutionOutcome` 成功语义；修正当前 Git/commit 状态；把 B7 sampling audit 与依赖 R4b 的 history reset 分到 W2a/W2b；明确 content profile 是内容完整性认证、`CullingResults` 仅可作经验证的额外审计；将 raw evidence 默认移出 git worktree 并补 `git check-ignore` fallback 规则；已提交于 `41f8d48e8afc4130b11f428c36709bb9338800c8`，无产品代码改动。
- **2026-12-21 rev4 基线** — `8f80e49f10fc1a03dfdc0836c4362effa47a2b54`（`docs(dlss-rr): finalize rev4 integration plan`）：新增 DESIGN §0.1 `C-*` 契约索引与单一定义规则；补齐 C-ENV-01 环境/版本冻结（含 Streamline 实际版本与 NGX App ID 阻塞）、C-RT-01..10 引导逐字段契约、C-JIT-01 jitter/MV 归属与 `taaJitterScale` 门控、三模式门控初稿（后合并/拆分为最终 C-MODE-01 与 C-COV-01）、C-MOD-01 改造符号（明确 HDRP 14.0.12 无 `IUpscaler`）、C-ABI-01/C-LIFE-01 生命周期、C-FAIL-01 失败分类表、C-VAL-01 固定输入/guide dump/artifact 判定清单；拆分 B7a/B7b 消除自依赖；对齐 D9/D10 单一描述；无产品代码改动。
- **2026-12-21 rev4 基线同步** — `7a7c2d23ffb80f9912865ed7f44c2fca6f7bab1f`（`docs(dlss-rr): sync rev4 baseline decisions`）：解决契约多处定义/冲突并收敛单一定义：C-ABI-01（§4.3 全顶层 structSize、枚举值域、所有排队 API 输出 submissionId、C# interop structs）、C-LIFE-01（§4.6 early/final gate、flush/shutdown、submission ring）、合并三模式矩阵为 C-MODE-01（§5.3，移除旧独立禁用清单 ID）、新增 C-COV-01（§6.5 content profile/coverage fail-closed）、C-ORD-01 按实测 HDRP RenderGraph 顺序重写、C-JIT-01 冻结 jitterOffset/mvecScale/motionVectorsJittered、C-RT-03/04/06/10 冻结捕获点与公式、C-VAL-01 明确阈值/gate；HANDOFF/todolist/research 去除重复定义并改为 ID 引用；SDK/NGX 统一为 W0.5（N0 前）阻塞；无产品代码改动。
- **2026-12-21 rev4 B0 复核修订** — `c822c234652adea0800949dd3be80729b8e454e9`（`docs(dlss-rr): close B0 freeze review findings`）：修正 C-RT-04/C-JIT-01 MV 存储公式与 `forceNoMotion` 哨兵归零、MotionVectors 关闭 fail-closed；C-LIFE-01 冻结主线程预备 ticket + `RRBeforePostPass` 同一 CommandBuffer 的 CREATE→ALLOCATE→capture/fallback→EVALUATE 顺序、Evaluate event 入口先查 allocate 状态且未成功跳过全部 Streamline API、rebuild flush→RELEASE→CREATE→ALLOCATE→EVALUATE 协议（MVP 不用 Update，旧资源在新 EVALUATE 前不复用）；C-ORD-01 step 11/12 精确锚定 G3b capture 到 `RenderCustomPass(BeforePostProcess,310)` 后、`RenderAfterPostProcessObjects(318)` 前，并区分既有 StopNaNs/DynamicExposure 独立 pass 与 C5 单一 `RRBeforePostPass`；C-FAIL-01 补齐 viewport release/create/allocate/evaluate 失败分类与 fallback；C-VAL-01 统一 V4a/V4b+G8 gate → W2.5 R5b 最小曝光验证 → B2 完整最小 RR 首验；补充 VRAM 接口、N0/N3/N4 准入门槛与 C-MODE-01 Quality RTR 永不进入 RR active；`DlssRRRenderEventTicket` 归位 §4.3、导出函数统一 `GLX_RR_CALL`/FunctionPtr；无产品代码改动。
- **2026-12-21 rev4 B0 冻结前置修订** — `e10e2001f1bc75bf5cb72af4d78fbbb710ed23c8`（`docs(dlss-rr): finalize B0 contract preconditions`）：冻结 ALLOCATE event 中初始 `slDLSSDSetOptions` 必须先于 `slAllocateResources`，Evaluate event 继续逐帧更新 exposure 等 options；C-FAIL-01 将初始 options 非 OK 归入 viewport release/create/allocate failure、逐帧 options 非 OK 保留在 evaluate failure；N3 准入 DoD 更新为 `slDLSSDSetOptions`（初始静态 options）→ `slAllocateResources` → `slEvaluateFeature` → restore；C-VAL-01 baseline 校准明确在 V4b/G8 gate 与 R5b 最小真实 evaluate 之后、B2 gate 前完成；research 补充 options-before-allocate 证据；精简状态与变更记录；无产品代码改动。
- **2026-12-22 rev5 B0 前审查修订**：基于当时基线 `8db2c1c` 更新四份文档状态；明确 C-MODE-01 默认禁用非 RT SSR accumulation 以满足 fresh-noisy 语义；统一 C-LIFE-01 资源销毁顺序为停止提交→drain→GPU fence flush→Native RELEASE/slFreeResources→确认完成→释放 RTHandle；区分 N0 preparation/runtime、N3 Native synthetic-resource smoke 与 W2.5 R5b 首次 production/HDRP evaluate；补充 SDK/App ID 前置门和 raw evidence/许可/清理要求；本次审查后 B0 owner 已于 2026-12-22 签收。
- **2026-12-22 W0.5/N0 preparation**（commit `b87578a`）：新增 Contracts/Runtime/Native/测试骨架、C0 DTO/接口、fake backend/runtime service、Windows Development Player 菜单入口与 `validation/B0/Environment.md`；HDRP Runtime 与 Runtime.Tests 增加 Contracts reference，并新增恒 Off preflight stub，未改变渲染行为。该提交的 N0 基线是 SDK-independent event-only probe；其后工作树扩展为匹配 Unity 2022.3.62f1 PluginAPI 的 D3D12 inspection/copy probe（ReserveEventIDRange + ConfigureEvent/DontCare、renderer/device/queue/recording command-list availability，以及显式 fence-gated buffer copy/readback/source-state restore）。最新 DLL 在 `E:\DLSSRR-Evidence` 外以 Release x64 构建，SHA-256 `46a80ff7eac8aa3982f0c7aeac78d178d435131db0c3e004a67806fed93bb730` 与 `dumpbin` exports/dependencies 记录在 Environment；Unity compile-only batch 检查已退出 0，Bee `Tundra build success` 且 `Glx.DLSSRR.PlayModeTests.dll` 编译完成；没有运行测试或提交 D3D12 command list，因此 copy/state restore 与 Streamline API 仍未验证。原始日志保存在 `E:\DLSSRR-Evidence\Build\N0ProbeD3D12\UnityCompileOnly.log`。HDRP 通用 Runtime PlayMode 示例测试为 2/2，但不覆盖 DLSS-RR/N0。新增的 Explicit HDRP camera color format probe 已编译，但两次 D3D12 PlayMode 尝试均失败：Custom Pass 读取到的 `cameraColorBuffer.rt` 为空，未取得格式值；XML/log 位于 `E:\DLSSRR-Evidence\Build\N0ProbeD3D12\HDRPColorFormat-PlayMode.{xml,log}`，不能作为环境冻结或 N0 证据。Environment、DESIGN、research、todolist、HANDOFF 与 N0Preparation 当时有未提交状态同步；Streamline SDK/许可与 NGX 审批未提供，N0 runtime 未执行。随后在 commit `128e2b0` 中修正 fixture 为加载并显式渲染 `Sponza_2/Camera_1`；D3D12 PlayMode 测量通过，记录 `B10G11R11_UFloatPack32`，N0 runtime 仍未执行。

# 03 · DLSS-SR 交接

**状态：SR-B0 已签收；ABI/DTO v1 已定稿；SR-B1 离线范围已签收；SR-B2 实跑未授权。** 本页只记录状态与下一跳；契约见 [DESIGN](DESIGN.md)，出处见 [research](research.md)，分工见 [todolist](todolist.md)。

## 当前状态

| 项 | 核对结果 |
|---|---|
| 源码基线 | `f3e1531a45be39b58d48aee0eae16d368190e2f8`；本轮复核 HEAD `73209a2557d4c45729f4bc74e1cb23f9a4508249`。不沿用旧 `cf19a6d` 的 RR 快照。 |
| RR 保护 | [RR B2](../../02-DLSS_RR-Integration/validation/B2/Summary.md) 与 [RR B3](../../02-DLSS_RR-Integration/validation/B3/Summary.md) 仍未通过正式验收；已有本机 Editor 与 opt-in Development Player 证据，不是生产准入或 SR 授权。本轮未修改 RR。 |
| 用户工作树 | B0 首次检查见 Day Profile、HDRP Performant 与 `QualitySettings.asset` 有未提交变化；复查时已不再出现。B0/B1 均未写入、恢复、暂存或提交这些资产，未替换主工程原生 DLL。 |
| 锁版 SDK | SR 头文件/指南及两套候选 SR DLL 已静态核对；未加载 Streamline SR DLL、未执行 evaluate，SR 专项授权仍待签。 |
| 基线封存 | [源码哈希](file:///E:/DLSSSR-Evidence/SR-B0/Baseline-f3e1531/SHA256SUMS.txt) 和 [复跑配方及补丁哈希](file:///E:/DLSSSR-Evidence/SR-B0/Baseline-f3e1531/OverlayAndReplay.sha256) 已核验；[复跑清单](file:///E:/DLSSSR-Evidence/SR-B0/Baseline-f3e1531/Replay.txt) 可按隔离副本执行。无图形导入/编译通过；[D3D12 初始化探测](file:///E:/DLSSSR-Evidence/SR-B0/Init-f3e1531-02/Editor.log#L383) 在 SR 资产关闭、未进入 PlayMode 下确认旧插件支持，退出码 0。首次[采集脚本失败](file:///E:/DLSSSR-Evidence/SR-B0/Init-f3e1531-01/Editor.log#L23282) 已保留。仍没有旧插件的真实画面对照，不是 Streamline SR 或宿主准入证据。 |
| 交叉审查 | 已做独立只读审查，并复核会话 profile、晚取消、pin 前切换及阶段准入的修订。锁版 SR 外层返回值与底层失败之间的差异仍为 B2 待证。 |
| SR-B0 签收 | 2026-12-27，项目 owner 通过「确认签收 SR-B0」确认技术 owner 已评审同意，并接受源码/配置封存与 D3D12 初始化证据。[B0 原件归档](file:///E:/DLSSSR-Evidence/SR-B0/Accepted-73209a2/SHA256SUMS.txt) 中签收 `DESIGN.md` SHA-256：`764db854d74dacf62e6c9049ca5e488962f0f6704b17c4559d2993f04e3642f6`；新 §12 为追加，B0 文本未改。 |
| ABI/DTO v1 | DESIGN §12 定稿。独立技术审查发现的 Frame/Release/Close 交接、关停判据与状态证据缺口已补齐。[离线证据](file:///E:/DLSSSR-Evidence/SR-ABI/Layout-v1-01/SHA256SUMS.txt)：MSVC x64 155 条 size/offset 断言及 .NET x64 15 个大小、139 个偏移通过；本证据不覆盖生产 P/Invoke 或 SDK/GPU 执行。 |
| B1 托管切片 | 已加入独立 SR DTO、P/Invoke 声明、后端注册、相机帧互斥与交接模型。[实际托管源码布局](file:///E:/DLSSSR-Evidence/SR-B1/ManagedLayout-01/ManagedLayout.log#L1) 15 个大小、139 个偏移通过；[Windows x64 CLR 离线用例](file:///E:/DLSSSR-Evidence/SR-B1/ManagedLogic-03/Logic.log#L14) 13/13（零 P/Invoke / evaluate），不等于 Unity 证据。[首次 Unity EditMode](file:///E:/DLSSSR-Evidence/SR-B1/Managed-01/Results.xml#L2) SR 11/11，整体 93/95；两项 RR 测试分别需 cold bridge DLL 与 D3D12 SDK 夹具，本次 Null 设备无 staging，原失败保留。[无图形复验](file:///E:/DLSSSR-Evidence/SR-B1/Managed-02/Results.xml#L2) SR 13/13 + RR 纯离线 82/82，两项 RR 专用用例为 Explicit 跳过（不计通过）；核验输入与输出哈希一致。RR 专用夹具单独记账，未计入 95 项。
| B1 原生切片 | [NativeMock-01](file:///E:/DLSSSR-Evidence/SR-B1/NativeMock-01/manifest.json) CTest 5/5（SR 573 条运行断言、4 项既有 RR 回归）。capability、optimal settings、逻辑 viewport 与首帧 ticket 的成功及拒绝路径仅在测试可执行文件中模拟；真实 DLL 无会话、票据或回调。对照 HEAD 保留 24 个 RR 导出名称与 ordinal，16 个 SR v1 导出较上一版不变。[上一版 RR SDK-free cold ABI](file:///E:/DLSSSR-Evidence/SR-B1/ColdAbi-01/Results.xml#L2) 1/1；RR D3D12 SDK 专用夹具未执行，不计通过。 |
| B1 冷态集成 | [ColdAbi-02](file:///E:/DLSSSR-Evidence/SR-B1/ColdAbi-02/manifest.json)：最新 `NativeMock-01` DLL 在 Unity SDK-free Null 图形隔离副本中通过 [SR 1/1](file:///E:/DLSSSR-Evidence/SR-B1/ColdAbi-02/SR.Results.xml#L2) 和 [RR 1/1](file:///E:/DLSSSR-Evidence/SR-B1/ColdAbi-02/RR.Results.xml#L2)。SR 实际 P/Invoke 调用全部 16 个 v1 导出，无会话、viewport、票据或回调；哈希已核验，旧暂存已恢复。不是后端或真实宿主准入证据。 |
| SR-B1 签收 | 2026-12-27，项目 owner 通过「确认签收 B1」确认 Native / Runtime / Validation owner 同意离线范围；未运行的 RR D3D12 SDK 夹具不计通过，也不阻断这次离线签收。[B1 签收原件与源码/证据哈希](file:///E:/DLSSSR-Evidence/SR-B1/Accepted-73209a2/manifest.json)。 |
| B2 预检 | [静态候选原件](file:///E:/DLSSSR-Evidence/SR-B2/Preflight-01/manifest.json)与 [独立 D3D12 夹具](file:///E:/DLSSSR-Evidence/SR-B2/D3D12Host-01/manifest.json)已封存。真实 RTX swapchain 在两种尺寸各 Present 一次，整帧像素读回与三个 fence 目标均通过；未接入 Streamline，不计 `presentCommon` 或 SR 实跑证据。 |
| B2 空间写入预检 | [独立 D3D12 日志](file:///E:/DLSSSR-Evidence/SR-B2/SpatialWriter-01/Spatial.log#L4)显示 2×2 RGBA8 输入在 resize 前后各以一次 draw 写满输出，76,800 / 230,400 像素逐项吻合，三个 fence 完成。[原件与命令](file:///E:/DLSSSR-Evidence/SR-B2/SpatialWriter-01/manifest.json)；仅 SDK-free 最近邻写入，未取证真实 evaluate 失败、HDRP 纹理或 Unity 命令状态恢复。 |
| B2 启动探针 | [默认关闭版](file:///E:/DLSSSR-Evidence/SR-B2/SdkProbeBuild-01/manifest.json)三项输入拒绝通过，SDK-free 夹具复验通过。项目 owner 确认仅准备包含 SDK 内部初始化的启动版；[待审批启动版](file:///E:/DLSSSR-Evidence/SR-B2/StartupCandidate-01/manifest.json)已编译封存，尚无 SR 专项 App ID 的本机授权引用或单次实跑批准，未暂存、加载 SDK 或运行该二进制。 |
| B2 遮蔽失败项 | `SR-FAIL-01` 该项 `Blocked`：锁版公开接口未找到与当前提交同步关联的 NGX 结果或具备失败写入保证的 GPU 有效性信号。[源码核对](research.md#b2-静态预检)不替代签名 DLL 的授权实测。 |
| 主工程接线 | 项目 owner 确认允许 HDRP 接线开发，并确认尚无 SR 专项 App ID 授权（当前 App ID 为 0）；水印暂不作为本次接线开发的阻断项。已接入既有 Asset 许可显示、Editor 请求菜单、Player 游戏内控制台与共用用户设置 API；无准入后端时，显式 SR 请求走提交前 Classic，未改 RR 已 pin 分支。[SDK-free EditMode 6/6](file:///E:/DLSSSR-Evidence/SR-Configuration/WindowsEntry-02/Results.xml#L2) 覆盖序列化字段、Editor 菜单、Player 命令分发和 Classic 选择辅助函数。[Windows Player 入口烟测](file:///E:/DLSSSR-Evidence/SR-Configuration/WindowsEntry-02/manifest.json)以空场景、Null 图形实际运行两次，覆盖命令自动注册、开启写入、跨进程读回和关闭；RR 托管服务始终为 Off，未加载原生后端。首次[夹具错误](file:///E:/DLSSSR-Evidence/SR-Configuration/WindowsEntry-01/write.log#L60)已保留。证据不覆盖生产场景、实际渲染帧、DRS 调用点或 evaluate 后回退；未改主工程场景/质量资产，生产后端未注册。 |
| HDRP Inspector | [SDK-free EditMode 7/7](file:///E:/DLSSSR-Evidence/SR-Configuration/Inspector-02/Results.xml#L2)：Pipeline Asset 和 Camera 的许可、质量配置不再由旧 NVIDIA 模块宏控制；Asset 也可配置三个注入点。复用旧字段，验证 0–3 及三个注入点序列化往返；DLAA 不暴露给共用旧序列化字段的 Inspector。未执行视觉交互或注入点画面验证。 |
| HDRP 提交前拒绝 | Game Camera 未取得 RR pin 时，显式 SR 请求现可报告 Asset/Camera 许可、DRS、XR、图形宿主、输出范围、质量值、注入点或生产后端未准入等拒绝原因。Camera Inspector 显示上次相机设置的结果；不变更 RR pin 或用户请求，不查询后端。[SDK-free EditMode 复验](file:///E:/DLSSSR-Evidence/SR-Configuration/Eligibility-02/manifest.json)：SR 资格/设置 16、SR B1 13、RR 纯离线 82，共 111 通过；3 项原生夹具跳过，不计通过。未测试真实宿主、XR、视觉交互或 evaluate。[首次运行](file:///E:/DLSSSR-Evidence/SR-Configuration/Eligibility-01/Results.xml#L44)因筛选遗漏显式冷 ABI 用例且未暂存 DLL 失败，原件保留。 |
| 设置覆盖审计 | SR 只读当前 Pipeline Asset 与 Camera 的既有许可、DRS、质量与注入点；未覆写 Pipeline/Quality Settings、Frame Settings、Volume Profile 或 Volume Stack。SR 不依赖 RR 的 Ray Tracing、SSR、SSGI 或 Volume 配置。保留显式请求、Asset/Camera 许可、HDRP 原有 DRS 限制及 RR 互斥。 |
| 授权 | `PARTIAL`：允许 HDRP 源码接线及隔离启动探针的编译准备；SR 专项身份、SDK 启动实跑、evaluate、Editor/Player 生产准入与发布未获批准。`PARTIAL` 不是实跑许可或 B2 通过。 |
| 未开放 | B2–B4、Editor/Player 宿主准入、独立退役和发布均未签收；未授权 evaluate。真实旧插件画面对照仍是 B3 必验。 |

## 下一轮目标与下一跳

正式把 DLSS-SR 接入主工程 HDRP，并在获准的 Windows D3D12 Editor 与 Player 中分别观察真实出帧。以用户显式开启后走 Streamline SR、同帧成功与输出可关联、失败按 DESIGN 安全回退且 RR 不被改动为验收；不以启动、Classic 画面或外层 `eOk` 代替真实 SR 出帧。授权继续记 `PARTIAL`，未批准的运行保持关闭。

1. `SR-B2-VENDOR` 的[身份与逐提交结果两问](research.md#nvidia-待确认项目身份与逐提交结果)已备好，尚未外发。下一跳是项目 owner 确认发送范围，由 `SR-N` 走 NVIDIA 支持渠道；Project ID 路径未获厂商或 owner 确认，不替代现有 App ID 要求。
2. `SR-I` / 项目 owner 取得 SR 专项授权后，按已封存候选的宿主、二进制、App ID、命令、帧数及 Present/common 路径单独审批 B2 启动探针；启动批准不包含 evaluate。
3. `SR-V` 拿到受支持的故障取证路径及单独 evaluate 批准后，用 D3D12 合成夹具验证 `SR-FAIL-01`；在此之前不注册生产后端，不将 SDK 外层返回成功视为帧成功。

# 03 · DLSS-SR 源码证据与未证实项

迁移基线 `f3e1531a45be39b58d48aee0eae16d368190e2f8`；本次复核 HEAD `73209a2557d4c45729f4bc74e1cb23f9a4508249`。本页是出处与观察，不定义契约、授权或通过条件，见 [DESIGN](DESIGN.md)。

## 锁版 Streamline 2.14.16

本机 `E:/GitHub/Streamline` 的 `v2.14.16` 指向 `625db07d4bca5abc67d781c42af7e7fb0761f1b6`。读取的 `include/sl_dlss.h` SHA-256 `d2c8c61fa71794c8ba424cebce5b3079ebfab8e47ed98b4b00cf8b257ecfd6b5`，`docs/ProgrammingGuideDLSS.md` SHA-256 `3153a3efdc3e637df2fdb4d5f6ba69f90f03f5d2c5e7dda28f46c980b817db9e`。公开出处：[锁版头文件](https://github.com/NVIDIA-RTX/Streamline/blob/v2.14.16/include/sl_dlss.h)、[DLSS guide](https://github.com/NVIDIA-RTX/Streamline/blob/v2.14.16/docs/ProgrammingGuideDLSS.md)、[Manual Hooking guide](https://github.com/NVIDIA-RTX/Streamline/blob/v2.14.16/docs/ProgrammingGuideManualHooking.md)。

| 锁版出处 | 静态观察（不是本项目真机验证） |
|---|---|
| `include/sl_dlss.h:34–68,71–104,111–125,140–194` | `kFeatureDLSS` 导入 `slDLSSGetOptimalSettings`、`slDLSSGetState`、`slDLSSSetOptions`，三者非线程安全。`DLSSOptions` v3 含 mode、目标尺寸、HDR、preExposure/exposureScale（初值 1）、每档 preset、`useAutoExposure`、alpha；sharpness 已 deprecated。Mode 顺序是 Off、MaxPerformance、Balanced、MaxQuality、UltraPerformance、UltraQuality、DLAA。`eDefault` 可随 OTA 变化；K 为 DLAA/Balanced/Quality 默认，M 为 Performance，L 为 UltraPerformance，J 是候选而非普遍默认；E/F deprecated、A–D removed、G/H/I/N/O 退回 default。 |
| `docs/ProgrammingGuideDLSS.md:128–158,189–197,342` | 四个必需标签是 render-res color、final-res output、Depth、Mvec；动态分辨率为**每个已标记资源**传当前有效 extent；示例 Exposure 是 1×1，缺 Exposure tag **或** auto=true 则自动曝光。SDK 管理 tagged resource states 不等于 Unity 后续状态已恢复。Off 不释放资源，需 `slFreeResources`。MVLowRes 依据 MV size/extent 处理。 |
| `include/sl_core_types.h:68,331–369,391–426`、`include/sl_consts.h:143–148` | 锁版头文件使用 `kBufferTypeMotionVectors`，而非 DLSS 指南示例的 `kBufferTypeMvec`。D3D12 `Resource` 要提供实际 `ID3D12Resource*` 与使用时正确的 `state`；`view`/description 仅在 Vulkan 侧必需。`Extent` 布局是 `top,left,width,height`；tag 生命周期区别于 Unity GPU fence。SRC 核对：`sl_core_types.h` SHA-256 `f420cb052ce14489fc9fa0d933c3ed81a010deb01fa13b1aa8d45da1c5ba3234`。 |
| `source/plugins/sl.dlss/dlssEntry.cpp:513–575,580–600,666–734` | 四个必需标签、Exposure/Bias 可选标签与实际读取一致。DX 路径向 NGX 转发底层资源指针，按各 tag 的 extent 设置相应 subrect；零 source extent 会回取物理宽高。output 在 SDK 内转 `eStorageRW`。`RG16F` 是 SDK 自建的相机 MV 合成纹理，不是 HDRP 传入 MV 格式白名单；无 HDRP typed/typeless 等效证据。源码 SHA-256 `498dd81b20975c2f7fac4872af40b013e724423219e4f8e4f890a7342a0dded9`。 |
| `source/plugins/sl.common/commonEntry.cpp:772–794`、`source/plugins/sl.dlss/dlssEntry.cpp:738–785,953` | D3D12 NGX wrapper 在失败时记录 error 并返回 `false`，但 SR 的 `dlssEndEvent` 调用时未检查该值，函数尾仍返回 `eOk`。这是锁版源码事实，不是对签名发布 DLL、错误回调时序或失败像素写入的实测；这些需由 B2 分开验证。 |
| `docs/ProgrammingGuideManualHooking.md:80–88` | 手动 hooking 要求 `presentCommon()` 每帧恰一次，resize 前后均需可观测；安装 hook、观察了 swapchain 或有 fence 不等同该调用发生。 |

### 本机候选 DLL 静态检查

从 [RR 环境记录](../../02-DLSS_RR-Integration/validation/B0/Environment.md#external-dependencies-and-approval) 的既有官方包目录 `E:/DLSSRR-Evidence/Build/N0SLDiagnostic-20261222/Official-2.14.16-Candidate/bin/x64` 做静态检查；2026-12-28 仅将 development 的 `sl.dlss.dll` 与 `nvngx_dlss.dll`（哈希与下表一致）复制到本机 `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/` 供新 Editor/Player 开发宿主使用，production 候选未复制。四项 Authenticode 均为 `Valid`，签名者 NVIDIA Corporation；签名不能单独证明 SR 授权、运行兼容或可再分发，开发副本不进入发布/再分发。

| 集合 | DLL / 文件版本 | SHA-256 |
|---|---|---|
| development | `sl.dlss.dll` / 2.14.16.0 | `5217b86377b60a805c7ecc6e7fa31870c4458fdb5b499aa36eb93c0aaa75a4c6` |
| development | `nvngx_dlss.dll` / 310.9.16.0 | `90f2f70d4d48978e0314900e85ef2e74dc79113c0a4e6b9841a1e50a1bf2b940` |
| production 候选 | `sl.dlss.dll` / 2.14.16.0 | `18871eea87c90345da97d8109faa81ea7d5840e8d99b51b55b0e46cfa177f84e` |
| production 候选 | `nvngx_dlss.dll` / 310.9.16.0 | `d00b5b0ab29c3ca101b70c3a5ecb3a01b7ef33766a3383a28a18623083e6123e` |

共同组件与许可证既有指纹见 RR 环境记录，不能当作 SR 整套配方已经验证。未见 SR 专项 App ID、诊断偏离、生产包再分发审批；RR 的本机许可/偏离范围仍只属于 RR。

## HDRP／旧 Unity 插件

路径相对于 `Custom_HDRP`。现行源码的行号用于定位，不将 HEAD 的 RR 行为倒推到迁移基线。

| 位置 | 源码观察 |
|---|---|
| `Packages/...high-definition@14.0.12/Runtime/RenderPipeline/HDRenderPipeline.PostProcess.cs:562–574,588–700` | resolved depth 与 resolved MV 跨三注入点取自同一 prepass；未启用 MV 时旧路径使用黑纹理。BeforePost 在 StopNaNs/动态曝光之后、BeforeTAA custom 之前；AfterDoF 紧随 DoF（其实现可含 post-DoF TAA）；AfterPost 位于 Uber/custom/FXAA 之后、FinalPass 之前。关闭 post/AA 的分支也调用前两点。 |
| 同文件 `:787–818,828–878,5322–5359` | 旧 R8G8B8A8_UNorm mask 来自 stencil `ExcludeFromTUAndAA`；Graph 登记源/输出/depth/MV/mask，执行回调才解析；旧 `GpuExposureValue()` clamp `[0.35,2.0]` 并非同帧 GPU tag 证明。旧 FinalPass 按选择布尔值跳额外上采样，另行读 UI。 |
| `RenderPass/DLSSPass.SR.cs:9–41,180–258,333–373,413–451,483–507` | `SetupSuperResolution` 检查模块和设备版本并创建 NVIDIA device；旧上下文依分辨率/quality/optimal 状态重建；旧 jitter 取负，MV scale 取负输入尺寸，`invertYAxis=1`，支持 XR 临时 view copy。这些数值不能直接作为 Streamline 输入常量。 |
| Core `Runtime/Common/GlobalDynamicResolutionSettings.cs:73–92`；HDRP `Runtime/RenderPipeline/Camera/HDAdditionalCameraData.cs:386` | Asset/camera 质量为 `uint`，默认 0，Camera override 的选择见 `DLSSPass.SR.cs:493–497`。 |
| Unity 2022.3.62f1 `Editor/Data/Managed/UnityEngine/UnityEngine.NVIDIAModule.dll` | `ildasm -text -nobar -item:UnityEngine.NVIDIA.DLSSQuality`：`MaximumPerformance=0, Balanced=1, MaximumQuality=2, UltraPerformance=3`，无 DLAA。模块 SHA-256 `6ed7cdd784aa8b6adf7c4cdd6f701222b4b105ae6fc9050e0208e7d92c99935a`，内置 manifest 标明 `com.unity.modules.nvidia` 版本 `1.0.0`；此结果来自 IL，不启动 Unity。 |
| `Assets/Plugins/Glx.DLSSRR/Tests/PlayMode/WP-V/CameraRegressionTests.cs:23` 与 `WP-B/RRUnsupportedTests.cs:19` | `B1SR` 与 `W2SRFallback` 是旧插件 Explicit tests，前者反射 `DLSSContext`，后者覆盖 RR 不支持时的旧 SR。均不是新 SR failure fallback。 |
| `Assets/Plugins/Glx.DLSSRR/Editor/DlssRREditorHost.cs:121`、`Runtime/DlssRRPlayerHost.cs:16`、`Native/PlayerHostPresent.cpp:17` | 当前存在 RR Editor 宿主及显式 opt-in Development Player 实现；旧“公开路径均未接通”的说法已过时。证据范围与正式缺口见 [RR B2 状态](../../02-DLSS_RR-Integration/validation/B2/Summary.md) 和 [RR B3 状态](../../02-DLSS_RR-Integration/validation/B3/Summary.md)，不反向证明 SR 生产宿主。 |

## 旧 NVUnityPlugin 启动观察（非 Streamline）

在 `f3e1531` 隔离副本、Unity 2022.3.62f1、RTX 5060 Ti / 595.97 下，[D3D12 探测](file:///E:/DLSSSR-Evidence/SR-B0/Init-f3e1531-02/Editor.log#L374) 调用既有 `DLSSPass.SetupFeature(null)`，`nvUnityPlugin=True`、`deviceVersion=0x4`、`hdrpLegacySRSupported=True`。日志记录实际进程加载的 NVUnityPlugin、驱动 `_nvngx` 和 Unity 自带 `nvngx_dlss` 指纹；探测未创建 feature context 或渲染。安装目录的 `NVUnityPlugin.dll` 静态签名状态是 `NotSigned`，仅作为本机 legacy baseline 的指纹，不构成 Streamline 签名例外。首次证据采集因误枚举 Unity 内存程序集退出 2，修正后退出 0；两次均独立留证。

## B2 静态预检

- [候选文件与锁版源码指纹](file:///E:/DLSSSR-Evidence/SR-B2/Preflight-01/manifest.json)：官方 development 包的四个 SR 核心文件及 `WinPixEventRuntime.dll`、`NvLowLatencyVk.dll` 共六项 Authenticode 为 `Valid`。PE 依赖表中 `sl.common.dll` 列出 `NvLowLatencyVk.dll`；静态清单不证明运行时实际加载集合。未暂存、未加载 DLL，未使用 App ID。
- [Manual Hooking 指南](file:///E:/GitHub/Streamline/docs/ProgrammingGuideManualHooking.md#L80) 建议升级呈现接口并验证 `presentCommon()`；[未链接 interposer 的 D3D12 示例](file:///E:/GitHub/Streamline/docs/ProgrammingGuideManualHooking.md#L195) 通过升级后的 DXGI factory 创建 proxy swapchain。[common 实现](file:///E:/GitHub/Streamline/source/plugins/sl.common/commonInterface.cpp#L771) 显示 `Present` / `Present1` 的 hook 会调用 `presentCommon()`。因此独立持有设备、队列和窗口 swapchain 的合成进程有文档支持的候选路径；该路径尚未运行，不代表已观察到每帧恰一次，也不证明 Unity Editor 或 Player 接入。
- [官方 PDB 身份核对](file:///E:/DLSSSR-Evidence/SR-B2/CommonSymbols-01/manifest.json#L27)：`symbols/sl.common.pdb` 的 GUID/age 与签名 development `sl.common.dll` 一致、与 production DLL 不一致；[DbgHelp 离线结果](file:///E:/DLSSSR-Evidence/SR-B2/CommonSymbols-01/DbgHelpSymbols.json)可解析该 development 模块的 `sl::presentCommon` 函数符号。该结果可作为授权探针的断点取证输入，未加载 SDK 或观察任何命中。
- [日志回调签名](file:///E:/GitHub/Streamline/include/sl_core_types.h#L501) 只携带类型和消息；[锁版实现](file:///E:/GitHub/Streamline/source/core/sl.log/log.cpp#L384) 通过 `sl.log` worker 调度回调，而 [DLSSState](file:///E:/GitHub/Streamline/include/sl_dlss.h#L130) 仅公开预计显存用量。二者都不能证明当前票据的底层返回。仍未发现可从这两个接口在同帧区分 NGX 潜在失败和真正成功的支持路径；签名 DLL 是否另有受支持机制仍未核实。判据见 [DESIGN](DESIGN.md) §7、§9。

- [公开错误回调](file:///E:/GitHub/Streamline/include/sl_core_types.h#L508)面向 DXGI/Vulkan 呈现/取图错误；公开注册项只出现在 [DLSS-G options](file:///E:/GitHub/Streamline/include/sl_dlss_g.h#L107)，不是 SR evaluate 结果。[Common evaluate](file:///E:/GitHub/Streamline/source/plugins/sl.common/commonInterface.cpp#L521)返回插件回调的 SL 状态；[D3D12 队列代理](file:///E:/GitHub/Streamline/source/core/sl.interposer/d3d12/d3d12CommandQueue.cpp#L183)只转发提交和 fence 信号。[SR 目标绑定](file:///E:/GitHub/Streamline/source/plugins/sl.dlss/dlssEntry.cpp#L706)将同一输出直接传给 NGX，后面的缓存拷贝在 `#if 0` 中；未见失败不写或原子写入的公开保证。预填、GPU 哨兵或 fence 因此不能补出该结果。尚缺 NVIDIA 支持的逐提交同步结果，或在首个消费者前可判定且有失败写入语义的 GPU 有效性信号；静态审查不等于签名 DLL 的故障实测。

- [锁版插件装载宏](file:///E:/GitHub/Streamline/source/core/sl.plugin/plugin.h#L156)在 `slOnPluginLoad` 构造插件级对象；[SR 实例化](file:///E:/GitHub/Streamline/source/plugins/sl.dlss/dlssEntry.cpp#L180)传入 `DLSSContext`。D3D12 设备绑定触发插件启动，SR 的 [启动函数](file:///E:/GitHub/Streamline/source/plugins/sl.dlss/dlssEntry.cpp#L953)注册回调并创建内部 MV kernel。它们不同于为某个 viewport 创建 NGX feature handle 或提交 evaluate，但「无 evaluate」并不等于「无 SDK 对象初始化」；签名二进制仍未运行。

- 2026-12-27 对 [NVIDIA 官方 Streamline 仓库](https://github.com/NVIDIA-RTX/Streamline)执行只读 `git ls-remote --symref origin HEAD 'refs/tags/v2.*'`：公开 `main` 与最高可见标签 `v2.14.16^{}` 均解析为 `625db07d4bca5abc67d781c42af7e7fb0761f1b6`。[该版本 SR 实现](file:///E:/GitHub/Streamline/source/plugins/sl.dlss/dlssEntry.cpp#L738)丢弃 `evaluateFeature` 的布尔结果，路径末尾仍返回 `eOk`。未发现更高公开版本可直接核验修复；不排除 NVIDIA 有未公开的受支持机制或修正版。未下载/替换 SDK 二进制。

## NVIDIA 待确认：项目身份与逐提交结果

- **身份路径的文档与实现并不完全一致。** [SR 专用指南](file:///E:/GitHub/Streamline/docs/ProgrammingGuideDLSS.md#L21)示例将 NVIDIA 提供的 `applicationId` 标为 NGX required、`projectId` 标为 optional；[通用 Preferences](file:///E:/GitHub/Streamline/include/sl_core_types.h#L585)允许 engine 身份路径，并定义 [`EngineType::eUnity`](file:///E:/GitHub/Streamline/include/sl_appidentity.h#L12)。[Plugin Manager](file:///E:/GitHub/Streamline/source/core/sl.plugin-manager/pluginManager.cpp#L160)把 `applicationId=0` 内部映射为临时值，但仍独立传递 engine/version/project；[common D3D12 初始化](file:///E:/GitHub/Streamline/source/plugins/sl.common/commonEntry.cpp#L1494)在 `engineVersion` 与 `projectId` 均非空时走 `Init_with_ProjectID`，否则生产分支可因临时 App ID 拒绝 NGX。源码中的调用路径不等于签名包有效、获厂商许可或获项目 owner 授权；当前不复用 Unity 旧字段、不构造新 ID、不改探针。
- **供应商问题 1：** For a custom Unity/HDRP Windows D3D12 integration using only `sl::kFeatureDLSS` with Streamline 2.14.16, is `EngineType::eUnity` plus an approved `engineVersion` and `projectId` officially supported for both developer binaries and redistribution, or is a NVIDIA-issued numeric `applicationId` required? If project identity is supported, please specify its provisioning/validation process and whether the owned-window diagnostic, Unity Editor, and packaged Player have distinct approval scopes.
- **供应商问题 2：** In 2.14.16, [sl.common's D3D12 NGX call](file:///E:/GitHub/Streamline/source/plugins/sl.common/commonEntry.cpp#L772) returns `false` on NGX failure, but [sl.dlss](file:///E:/GitHub/Streamline/source/plugins/sl.dlss/dlssEntry.cpp#L738) drops that return value and its outer path can return `eOk`. Does the signed package expose a supported per-evaluation result attributable to the exact frame token and viewport, before the first downstream GPU consumer? If not, is there a compatible signed fix? Please identify the exact SDK/plugin version, a supported way to exercise the failure in an isolated fixture, and the guarantees for queued work, output/resource state and command-list restoration on failure, including whether a full-size fallback can safely overwrite on the original queue.

上面两问尚未对外发送，无厂商回复。公开源码即可复核，不需披露本地 App ID、Project ID、项目资产、机器标识或用户日志。候选包/命令和审批指针见 HANDOFF；适用判据只见 DESIGN。

## Streamline SR 尚无运行证据

2026-12-29 已修复 Unity D3D12 FLOAT 族 RenderTexture 的 typeless backing 格式上报、移除宿主多余 backing 相等拒绝并恢复 `mvecScale=(1,1)`，重新编译 DLL 与测试同步；`GLX_SR_HOST` 原生宿主与托管 `DlssSRHostBackend`（Editor/Player 共用）仍未执行修复后的真实 Play Mode / Player SR 帧；SR 的 MV/jitter 精确符号与单位、三注入点曝光域和 mask 对应、实际 color/depth/MV typed view/typeless backing 与状态恢复、DRS 范围内复用、Editor/Player 生产 Present、XR per-view 均待证。证据要求、owner 和截止门只见 [DESIGN](DESIGN.md) §11.5 及 2026-12-28 增补。

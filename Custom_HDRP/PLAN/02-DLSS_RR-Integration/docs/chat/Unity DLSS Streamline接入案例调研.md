# Unity DLSS Streamline接入案例调研

## 🧑‍💻 User

搜下unity dlss streamline接入案例

---
## 😀 默认助手 (7)

# Unity × DLSS × Streamline 接入案例调研

先说核心结论（截至 2026 年底）：

- **Unity 官方没有开放 Streamline 接入**。Unity 内置的 DLSS 只做“超分”（Super Resolution / DLAA），集成方式是 HDRP 里的内置 **NVIDIA package**（NGX 直连，HDRP 文档中叫 "Install NVIDIA Package"），**不支持 Streamline 的帧生成 (FG)、光线重建 (RR)、Reflex**。NVIDIA 官方的“引擎级插件”目前只有 **Unreal Engine 5** 版本（DLSS 4.5 插件，内含 SL 2.14.16 / NGX 310.9.16）。
- 因此在 Unity 里想用 **Streamline 全家桶（DLSS 4/4.5 + MFG + RR + Reflex）**，现实路径只有两条：**自己写原生插件把 Streamline 桥进 Unity**，或者**参考社区已经跑通的开源实现**（多数是直接包 NGX，而非包 Streamline，但架构可照抄）。
- 公开可参考的“Unity 接入案例”集中在以下 4–6 个开源仓库，下面按“官方资料 → 社区案例 → 自己接的要点 → 中文资料”整理。

---

## 一、官方一手资料（先读这些）

| 资料 | 链接 | 说明 |
|---|---|---|
| Streamline SDK 仓库 | [NVIDIA-RTX/Streamline](https://github.com/NVIDIA-RTX/Streamline) | 最新 **v2.14.16**（2026-10-16）。注意：**2.7.32 起二进制不再进仓库**，要从 [Releases](https://github.com/NVIDIA-RTX/Streamline/releases) 下载（`streamline-sdk-v2.14.16.zip` 约 276 MB）；**DLSS-G 插件只有预编译版**，不能从源码编。 |
| Streamline 官方示例 | [NVIDIA-RTX/Streamline_Sample](https://github.com/NVIDIA-RTX/Streamline_Sample) | DX11/DX12/Vulkan 示例，非 Unity，但 hook 点/资源标签写法可直接抄。 |
| 集成总指南 | `docs/ProgrammingGuide.md` | `slInit` / `slSetD3DDevice` / `slSetTag` / `slEvaluateFeature` / `slShutdown` 全流程。 |
| 手动 Hook 指南 | `docs/ProgrammingGuideManualHooking.md` | **Unity 最相关**：`PreferenceFlag::eUseManualHooking`、`slGetNativeInterface` / `slUpgradeInterface`、必 hook 的函数表（`IDXGIFactory_CreateSwapChain*`、`IDXGISwapChain_Present/Present1/GetBuffer/ResizeBuffers*/GetBackBufferIndex/SetFullscreenState`、`ID3D12Device_CreateCommandQueue`）。**每帧必须走 `presentCommon()`**，否则显存泄漏/崩溃。 |
| 分功能指南 | `docs/ProgrammingGuideDLSS.md`、`ProgrammingGuideDLSS_G.md`、`ProgrammingGuideReflex.md`、`ProgrammingGuideNIS.md` | FG 文档里有最大 6× 倍率、低刷新率 + VSync 高延迟阈值表等约束。 |
| NVIDIA 博客 | [How to Integrate NVIDIA DLSS 4 into Your Game with NVIDIA Streamline](https://developer.nvidia.com/blog/how-to-integrate-nvidia-dlss-4-into-your-game-with-nvidia-streamline/) | DLSS 4 + Streamline 的官方入门。 |
| Unity 官方 DLSS（仅超分） | [HDRP DLSS 手册](https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/deep-learning-super-sampling-in-hdrp.html) | 平台仅 Win64 DX11/DX12/Vulkan，不支持 Metal/Linux/Win32；步骤：HDRP Asset → Dynamic Resolution → *Install NVIDIA Package* → Enable DLSS → 相机 Allow DLSS。 |

---

## 二、社区开源接入案例（重点，按可参考度排序）

| 仓库 | 管线/版本 | 覆盖功能 | 底层 | 备注 |
|---|---|---|---|---|
| [Kuan-Mi/UnityDLSSNR](https://github.com/Kuan-Mi/UnityDLSSNR)（⭐53） | Unity 6.3 + URP 17 + RenderGraph，D3D12 | DLSS **SR**（URP `IUpscaler`）、**Frame Generation**（Renderer Feature + 原生 Present hook）、DLSS **Neural Rendering**，SR/NR 支持 XR | **直连 NGX**（`nvngx_dlss.dll` / `nvngx_dlssg.dll` / `nvngx_dlssnr.dll`），非 Streamline | 目前**最完整、最像“接入教程”的 Unity 案例**；原生包必须放在 `Packages/top.kuanmi.unityrhi.native` 作为 embedded package，因为要在 D3D12 设备创建前做 preload。 |
| [AkiKurisu/IllusionRP](https://github.com/AkiKurisu/IllusionRP)（⭐410） | Unity 2022.3 / 2023.2 / 6.x，URP | **DLSS Ray Reconstruction**（路径追踪降噪）、实验性 DLSS Neural Rendering、RTGI/PT；UI 一键集成 | 用 UnityRHI（Kuan-Mi 的 fork）直连 NGX | 知乎有一手实践文章系列，是 URP 里做 DLSS RR 的稀缺样本；`Documentations/DLSSNeuralRendering.md` 写了 DLL 放置与 Volume 参数。 |
| [af8a2a/VividRP](https://github.com/af8a2a/VividRP)（⭐41） | Unity `7000.0.0a22`（实验性 SRP），DX12/DXR | DLSS SR + **Ray Reconstruction**（需额外插件） | 定义宏 `DLSS_PLUGIN_INTEGRATE` 接入 NVIDIA 插件 | 自研 RenderGraph SRP，展示了在自定义管线里挂 NVIDIA DLSS 的接口位。 |
| [emptyStory/DLSS5_Unity_HDRP](https://github.com/emptyStory/DLSS5_Unity_HDRP) | HDRP | DLSS 5 神经渲染插件（个人实验） | — | 规模很小（1⭐），仅作“HDRP 上挂 DLSS5”的思路参考，不建议生产使用。 |
| [Tanshaydar/Unity-2021.3-HDRP-DLSS-AMD-FSR-Fixes](https://github.com/Tanshaydar/Unity-2021.3-HDRP-DLSS-AMD-FSR-Fixes) | Unity 2021.3 HDRP | HDRP 内置 DLSS 与 FSR 混用的修复案例 | HDRP 内置 NVIDIA package | 老版本，可看 HDRP 内置 DLSS 的接入坑（动态分辨率/FSR 冲突）。 |
| [cdozdil/UnityUpscalerBridge](https://github.com/cdozdil/UnityUpscalerBridge)（⭐65） | 已发布的 Unity 游戏（注入式） | 通过 OptiScaler 给 Unity 游戏注入 DLSS/FSR/XeSS（无 TAA 也能用） | 外部注入 + OptiScaler | 属于“玩家侧 Mod”路线（GPL-3.0），**不是引擎内正式接入**，但可参考它如何处理 Unity 的深度/运动矢量约定。 |
| [NopepYCO/isolated-island](https://github.com/NopepYCO/isolated-island) | Unity 6（URP 17.3） | FSR4 / XeSS 集成 showcase | 原生插件 | 与 DLSS 无关，但同样演示了 URP 接超分插件的工程结构。 |

### 案例里最值得抄的架构要点（来自 Kuan-Mi `top.kuanmi.dlss.urp` 的 README）

```text
包结构：
Packages/top.kuanmi.unityrhi.native   // 原生 DLL（embedded package，必须在 Unity 创建 D3D12 device 之前 preload）
Packages/top.kuanmi.unityrhi          // C# 运行时、命令流、互操作
Packages/top.kuanmi.dlss.urp          // DLSS SR / FG / NR 的 URP 接入
```

- **超分**：走 URP 的 `IUpscaler` 框架（脚本宏 `ENABLE_UPSCALER_FRAMEWORK`）；Upscaling Filter = IUpscaler，Render Scale = 1，MSAA Off，**关掉相机 TAA**（jitter 交由 IUpscaler 自己加）；Scene 视图保持原生分辨率，只有 Game 相机协商低分辨率。
- **帧生成**：做成 Renderer Feature，挂在 **After Rendering Post Processing**；**仅 Player 生效，编辑器 Game 视图不插帧**；开启后自动清掉 VSync 和 `targetFrameRate`（NVIDIA frame pacing）；只处理相机栈里最后一个 Game 相机，XR 和渲染到 `targetTexture` 的相机跳过；统计帧率要用 `DisplayedPresentCount`，不能用 `Time.deltaTime`；深度/运动矢量保持在渲染分辨率，所以可以和 SR 叠加。
- **运动矢量约定**：Unity 的 motion texture 需要转成 **current-to-previous** 像素位移才能喂给 DLSS，且矩阵不能带 jitter；它内置了 Debug View（Device Depth / Linear Depth / Motion Vectors / Camera Motion / Motion Error / Motion Comparison）来逐项校验输入 —— 这基本是 DLSS 接入最大的坑点。
- **Renderer Feature 顺序**（SDR）：`光栅 → NR → IUpscaler(SR) → 其余后处理`，或反序 `后处理 → NR`。

---

## 三、如果你要自己把 Streamline 桥进 Unity（可行路径与坑）

<details>
<summary>展开看具体步骤和 API（基于 Streamline 2.14.x 文档）</summary>

1. **SDK 准备**
   - 从 Streamline Releases 下载 `streamline-sdk-v2.14.16.zip`，用 `bin/x64`（`sl.interposer.dll`、`sl.common.dll`、`sl.dlss.dll`、`sl.dlss_g.dll`、`sl.reflex.dll`、`sl.pcl.dll` …）和 `include/`、`lib/`。
   - 目标机器要求 Win10 20H1+，NVIDIA 驱动 512.15+，DX11/DX12/Vulkan。

2. **C++ 原生插件（`IUnityGraphicsD3D12v7`）**
   - `UnityPluginLoad` 里拿 `ID3D12Device*`（`kUnityGfxDeviceEventInitialize` 时 `GetDevice()`）。
   - **尽早 `slInit(pref)`**：全局 hook 模式下必须在 Unity 第一次调用 `CreateSwapChainForHwnd` 之前；手动 hook 模式下需 `pref.flags |= PreferenceFlag::eUseManualHooking`，步骤改为 `slUpgradeInterface` 包装 device / swapchain → `slGetNativeInterface` 取原始接口。
   - 每帧通过 `CommandBuffer.IssuePluginEventAndData` 把 native `ID3D12GraphicsCommandList*` 甩进插件，再 `slSetTagForFrame(frameIndex, viewport, &tag, 1, cmdList)`、`slSetConstants(viewToClip / prevViewToClip / jitter 等)`、`slEvaluateFeature(kFeatureDLSS, viewport, cmdList, nullptr)`。
   - `slEvaluateFeature` 会改 command list 状态，**手动 hook 模式必须自己恢复 pipeline / descriptor heap / root signature**（文档 7.1 节给了还原代码）。

3. **最大难点：Swapchain & Present 在 Unity 手里**
   - Streamline 必须接管的 hook 列表（`sl_hooks.h`）包含 `IDXGIFactory_CreateSwapChainForHwnd`、`IDXGISwapChain_Present/Present1/GetBuffer/ResizeBuffers*`、`ID3D12Device_CreateCommandQueue`，而这些调用是 Unity 引擎内部发起的，插件拿不到 swapchain ——
     - 路线 A：调用 `slInit` 走 **全局自动 hook（interposer 代理 DXGI/D3D12）**，要求 DLL 在引擎创建设备前被 `LoadLibrary`（参考 Kuan-Mi 的 “preload 函数必须在 Unity 创建 D3D12 device 之前执行” 的做法）；Unity 打包后把 `sl.interposer.dll` 等放 exe 旁、原生插件里早期加载并 `slInit`。
     - 路线 B：用 Detours/MinHook 自己 hook `CreateSwapChainForHwnd` 与 `Present*`，在 hook 里走 `slUpgradeInterface`/`presentCommon()`。
   - **帧生成 (DLSS-G)** 必须在 Present 路径上工作，且只能看 SwapChain backbuffer；`sl.dlss_g.dll` 只有预编译版。最大 6× 倍率，低刷新率显示器 + VSync 高倍率会显著增加延迟（文件里有阈值表）。

4. **和 Unity 渲染管线对接**
   - Unity 6 用 **RenderGraph 的 UnsafePass**（或 `ScriptableRenderPass` + `CommandBuffer`）插入 SR/RR 时机；超分放在后处理之前、FG 放在后处理之后。
   - 需要 jitter（关闭 TAA 自己加）；depth 用 `R32_SFloat` device depth、motion 用 `R16G16_SFloat` 并统一左上角原点、转 current-to-previous。
   - 资源 state 必须在 **SL 真正使用该资源时** 正确（文档强调 tag 时不一定，但 `slEvaluateFeature` 时必须对）。
   - `slShutdown()` 必须在销毁 D3D/DXGI 对象之前调用。

5. **文档没写但实战会遇到的坑**
   - Unity Editor 里 Graphic API 需选 **D3D12** 并重启；`D3D11` 下 FG 不支持。
   - 帧生成在 Editor Game 视图不会插帧，必须 build Windows x64 Player 验证。
   - XR 需要每眼单独 NGX/SL 实例（Kuan-Mi 做了）；`targetTexture` 相机跳过。
   - 关闭 VSync / targetFrameRate 否则 FG 帧率统计和 pacing 会异常。
   - Unity 6.3 的 `IUpscaler` 框架需要 `ENABLE_UPSCALER_FRAMEWORK` 宏。

</details>

---

## 四、中文社区资料（质量参差，仅列可用的）

- **知乎 · AkiKurisu 系列**（IllusionRP 作者，一手实践）：《IllusionRP: Unity URP 实时光线/路径追踪实践》《Unity6 RenderGraph 升级实践》《IllusionRP：Unity URP 高质量渲染开发实践》——目前**中文里最扎实的 URP + DLSS RR/NR 案例**（知乎直接抓取 403，从仓库 README 的链接进入）。
- **CSDN**：能搜到《Streamline 与 Unity 集成：游戏引擎适配最佳实践指南》（2025-11）、《如何快速集成 DLSS 到游戏：Streamline 框架 10 个关键步骤》等，内容基本是对 Streamline 官方文档的 AI 摘要/搬运，**没有 Unity 工程代码**，只能当关键词索引。
- 其余 CSDN/掘金“Unity 开启 DLSS”类文章基本都在讲 HDRP 内置开关（Unity 2021.2+ 的 NVIDIA package），与 Streamline 无关。
- 说明：本轮搜索时 Bing/DDG/Mojeek 均被限流或返回缓存噪声、知乎 403，以上结论主要来自**直接读取官方仓库 README / 文档原文**与 GitHub API 数据，链接均可自行复核。

---

## 五、给你的选型建议

| 需求 | 推荐路线 |
|---|---|
| HDRP 只要 DLSS 超分 | 用 Unity 内置：HDRP Asset → Dynamic Resolution → *Install NVIDIA Package* → Enable DLSS（零代码） |
| URP 只要 DLSS 超分 / DLAA | 参考 **Kuan-Mi/UnityDLSSNR** 的 `top.kuanmi.dlss.urp`（IUpscaler 接入） |
| URP + DLSS RR（路径追踪降噪） | 参考 **AkiKurisu/IllusionRP**（UnityRHI + RR） |
| 要 DLSS 帧生成 / Multi Frame Generation / Reflex（Streamline 能力） | **没有现成 Unity 轮子**：按上面第三节自研 Streamline 原生桥；底层实现可抄 Kuan-Mi 的 Present hook + Renderer Feature 架构，SL API 按官方 Manual Hooking 与 DLSS_G 指南写 |
| 只想让已发布的 Unity 游戏“用上 DLSS/FSR” | OptiScaler / [cdozdil/UnityUpscalerBridge](https://github.com/cdozdil/UnityUpscalerBridge)（玩家向注入，GPL，不适合作为产品接入） |

如果你确定要做 Unity + Streamline 的自研桥，我可以下一步把 **C++ 插件骨架（`IUnityGraphicsD3D12v7` + `slInit` + `slSetTagForFrame` + `slEvaluateFeature`）** 和 **URP RenderGraph UnsafePass 的 C# 侧调用示例** 写出来。

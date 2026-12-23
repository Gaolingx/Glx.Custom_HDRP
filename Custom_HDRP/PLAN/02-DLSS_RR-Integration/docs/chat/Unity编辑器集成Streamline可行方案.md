# Unity编辑器集成Streamline可行方案

## 🧑‍💻 User

Unity 2022.3 Editor 不暴露 swapchain怎么集成streamline

---
## 😀 默认助手 (7)

# TL;DR

- **Unity 2022.3 的 Editor 里，你确实拿不到 swapchain，也不该去拿**：`IUnityGraphicsD3D11/12` 只给设备（D3D12 再加个 `ID3D12CommandQueue`），Game View 的 `CameraTarget` 是 Editor 自己的离屏 RT 而不是 DXGI 后备缓冲。
- **但 Streamline 里真正依赖 swapchain 的只有 DLSS-G（Frame Generation）**。DLSS SR / DLAA / NIS 全部是"纹理进、纹理出"；Reflex 在 Streamline 里是应用自己调 `slReflexSleep` + PCL marker，也不强制要 swapchain。
- 所以正确姿势是：**按 feature 拆分**。Editor 里用 **Manual Hooking 模式**（`PreferenceFlags::eUseManualHooking` + `slSetD3DDevice`，不依赖 interposer 的 DXGI hook）做 **DLSS SR / DLAA**，输出写进**你自己的 RT**，最后由 Unity 自己 blit 到 backbuffer（这条路径完全不需要你碰 swapchain）。**DLSS-G 在 Editor 里直接放弃**，只能在 Player 构建里做，或者换方案。

| Feature | 需要 swapchain？ | Editor (2022.3) 可行性 | 关键 API |
|---|---|---|---|
| DLSS SR / DLAA | ❌ 否（纯纹理） | ✅ 可做 | `slSetTagForFrame` / `slSetConstants` / `slDLSSGetOptimalSettings` / `slEvaluateFeature` |
| NIS | ❌ 否 | ✅ | 同上 |
| Reflex（低延迟 + PCL） | ⚠️ 不强制，但精度/睡眠时机依赖你的 Present | 🔶 机制上能跑，Editor 里没意义（没有真实 Present） | `slReflexSetOptions` / `slReflexSleep` / `slPCLSetMarker` |
| **DLSS-G (Frame Gen)** | ✅ **强制**（必须接管 `Present`/`GetBuffer`/`GetCurrentBackBufferIndex`/`ResizeBuffers`） | ❌ **不行** | `slDLSSGSetOptions` / `kBufferTypeBackbuffer` / interposer |

<details>
<summary><b>为什么 2022.3 Editor 里拿不到 swapchain（以及为什么 hook 也没意义）</b></summary>

1. **托管侧**：Game View 相机的 `Camera.targetTexture == null`，`BuiltinRenderTextureType.CameraTarget` 在 Editor 中解析为 Editor 为 Game View 创建的**内部 RenderTexture**，不是 DXGI 后备缓冲；`RenderTexture.GetNativeTexturePtr()` 只对你自己创建的 RT 有效。
2. **原生侧**：`IUnityGraphicsD3D11::GetDevice()`、`IUnityGraphicsD3D12::GetDevice()` + `GetCommandQueue()` 是 2022.3 公开接口能拿到的全部（以你本机 `Editor/Data/.../IUnityGraphicsD3D12*.h` 的最高版本接口为准，2022.3 我没有看到 swapchain 相关成员）。Unity 从不把 swapchain 交给插件。
3. **Editor 的 swapchain 结构上就不对**：整个 Editor 主窗口只有一条 DXGI swapchain，Game View / Scene View / 各种检视面板都是先渲染到内部 RT 再被 Editor UI 合成上去；Game View 只是主窗口里的一个矩形。就算把它 hook 到手，你也在给"整个 Editor 界面"插帧。
4. **时机不对**：interposer 的全局 hook 必须在**任何 DXGI/D3D 调用之前** `slInit`；而 Editor 的设备和交换链在 native 插件加载之前就已经建好了（`[InitializeOnLoad]` 更晚）。所以 `CreateSwapChainForHwnd` / `D3D12CreateDevice` 的 hook 抓不到它。
5. **另一个隐性冲突**：Unity 2022.2+ 的 HDRP DLSS 自己就走 Streamline，Editor 进程里可能已经 `slInit` 过并加载了 `sl.interposer.dll`。`slInit` 只能成功一次，你自己再初始化就可能失败或互相干扰——先 `GetModuleHandle("sl.interposer.dll")` 查一下；要用自己的链路就把 HDRP 的 DLSS 关掉。

</details>

---

## 一、Editor 里做 DLSS SR / DLAA 的完整路径（Manual Hooking）

### 1. 原生插件侧（C++，`IUnityGraphicsD3D11` / `IUnityGraphicsD3D12`）

```cpp
#include "IUnityInterface.h"
#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D11.h"
#include "IUnityGraphicsD3D12.h"
#include "sl.h"            // 建议用你项目自带的一份 Streamline，别混用 Editor 里那份
#include "sl_dlss.h"

static ID3D11Device*   g_Dev11 = nullptr;
static ID3D12Device*   g_Dev12 = nullptr;
static ID3D12CommandQueue* g_Queue12 = nullptr;
static uint32_t        g_FrameIndex = 0;
static sl::ViewportHandle g_Viewport{ 1 };   // 只给 Game View 用，Scene View 用别的 id 并且不跑 DLSS

static void UNITY_INTERFACE_API OnGfxDeviceEvent(UnityGfxDeviceEventType type)
{
    switch (type)
    {
    case kUnityGfxDeviceEventInitialize:    InitStreamline();      break;   // slInit + slSetD3DDevice
    case kUnityGfxDeviceEventShutdown:      ShutdownStreamline();  break;   // slShutdown
    case kUnityGfxDeviceEventBeforeReset:   FlushAndFreeDLSS();    break;   // 分辨率/设备变化
    case kUnityGfxDeviceEventAfterReset:    RecreateDLSS();        break;
    }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API
UnityPluginLoad(IUnityInterfaces* ifaces)
{
    auto* gfx = ifaces->Get<IUnityGraphics>();
    gfx->RegisterDeviceEventCallback(OnGfxDeviceEvent);
    OnGfxDeviceEvent(gfx->GetRenderer());          // 插件加载时设备已存在，必须手动补一次

    if (auto* d11 = ifaces->Get<IUnityGraphicsD3D11>())        g_Dev11 = d11->GetDevice();
    if (auto* d12 = ifaces->Get<IUnityGraphicsD3D12v7>()) {     // 版本号按你本地头文件取可用最高
        g_Dev12  = d12->GetDevice();
        g_Queue12= d12->GetCommandQueue();
    }
}
```

`slInit` —— **关键就是 manual hooking 模式（不 hook 任何东西、设备可以先存在）**：

```cpp
static const sl::Feature kFeatures[] = { sl::kFeatureDLSS };   // 只加载要用的
static void InitStreamline()
{
    sl::Preferences pref{};
    pref.logLevel              = sl::LogLevel::eDefault;
    pref.logMessageCallback    = &OnSlLog;                       // 一定要接，Editor 输出到 Console
    pref.pathsToPlugins        = kPluginPaths;                   // "sl.dlss.dll" 所在目录（wchar_t**）
    pref.numPathsToPlugins     = 1;
    pref.featuresToLoad        = kFeatures;
    pref.numFeaturesToLoad     = 1;
    pref.engine                = sl::EngineType::eUnity;         // sl_appidentity.h 里确实有 eUnity
    pref.engineVersion         = "2022.3.x";
    pref.renderAPI             = g_Dev11 ? sl::RenderAPI::eD3D11 : sl::RenderAPI::eD3D12;
    pref.flags                 = sl::PreferenceFlags::eUseManualHooking
                               | sl::PreferenceFlags::eUseFrameBasedResourceTagging
                               | sl::PreferenceFlags::eDisableCLStateTracking;
    if (SL_FAILED(r, slInit(pref))) { /* 查 log，多半是版本冲突/驱动/OS */ }

    // 顺序很重要：先 slInit，再 slSetD3DDevice；之后才能 slGetFeatureFunction 拿 helper
    if (SL_FAILED(r, slSetD3DDevice(g_Dev11 ? (void*)g_Dev11 : (void*)g_Dev12))) { /* ... */ }
}
```

> manual hooking 官方文档明确说：D3D 下 `slInit` 与建设备谁先谁后都可以 —— 正好对应 Unity Editor（设备早于插件）。Vulkan 不行。

### 2. 每帧：constants → tags → evaluate（渲染线程）

```cpp
// 由 C# 在正确的 RP 时点通过 CommandBuffer.IssuePluginEventAndData 传进来（或 GL.IssuePluginEventAndData）
struct FrameData {
    void* colorIn; void* colorOut; void* depth; void* mvec; void* exposure; // 纹理原生指针
    uint32_t inW, inH, outW, outH;
    float viewToClip[16], clipToView[16], clipToPrevClip[16], prevClipToClip[16];  // row-major，都不含 jitter
    float jitterX, jitterY;        // 像素单位！
    float camPos[3], camUp[3], camRight[3], camFwd[3];
    float nearZ, farZ, aspect;
    bool depthInverted; bool cameraMotionIncluded;
};

static void UNITY_INTERFACE_API OnSlEvent(int eventID, void* data)
{
    auto* d = static_cast<FrameData*>(data);

    sl::FrameToken* token{};
    slGetNewFrameToken(token, &g_FrameIndex);          // 用自己递增的 frameIndex 最稳

    sl::Constants c{};
    // ... 填矩阵（row-major）、jitterOffset、mvecScale、cameraPos/Up/Right/Fwd、near/far/fov/aspect ...
    c.jitterOffset        = { d->jitterX, d->jitterY };
    c.mvecScale           = { 1.f / d->inW, 1.f / d->inH };  // 若 MV 是像素空间；已归一化到 [-1,1] 则 {1,1}
    c.depthInverted       = d->depthInverted ? sl::Boolean::eTrue : sl::Boolean::eFalse; // D3D 反转 Z → eTrue
    c.cameraMotionIncluded= d->cameraMotionIncluded ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    c.motionVectorsJittered = sl::Boolean::eFalse;
    slSetConstants(c, *token, g_Viewport);

    sl::DLSSOptions opt{};                              // 一般只在 mode/输出尺寸变化时调一次
    opt.mode        = sl::DLSSMode::eQuality;           // 或 eDLAA（= 全分辨率不缩放）
    opt.outputWidth = d->outW;
    opt.outputHeight= d->outH;
    opt.colorBuffersHDR = sl::Boolean::eTrue;           // 看你管线是不是 HDR
    slDLSSSetOptions(g_Viewport, opt);                  // 或走 slGetFeatureFunction("slDLSSSetOptions")

    sl::Resource rIn { sl::ResourceType::eTex2d, d->colorIn };
    sl::Resource rOut{ sl::ResourceType::eTex2d, d->colorOut };
    sl::Resource rDep{ sl::ResourceType::eTex2d, d->depth };
    sl::Resource rMv { sl::ResourceType::eTex2d, d->mvec };
    sl::Extent full{ 0, 0, d->outW, d->outH };

    sl::ResourceTag tags[] = {
        { &rIn,  sl::kBufferTypeScalingInputColor,  sl::ResourceLifecycle::eOnlyValidNow, &full }, // 低分辨率、已做后处理、无 UI
        { &rOut, sl::kBufferTypeScalingOutputColor, sl::ResourceLifecycle::eOnlyValidNow, &full }, // 全分辨率输出（你自己的 RT）
        { &rDep, sl::kBufferTypeDepth,              sl::ResourceLifecycle::eValidUntilPresent, &full },
        { &rMv,  sl::kBufferTypeMotionVectors,      sl::ResourceLifecycle::eOnlyValidNow, &full },
    };
    slSetTagForFrame(*token, g_Viewport, tags, _countof(tags), nullptr);  // D3D11: cmdBuffer 传 null

    const sl::BaseStructure* inputs[] = { &g_Viewport };
    if (SL_FAILED(r, slEvaluateFeature(sl::kFeatureDLSS, *token, inputs, _countof(inputs), nullptr)))
        OnSlLog(...);   // 打印 sl::Result
}
```

> 上面用到的枚举/函数签名都是当前 Streamline `include/*.h` 里的（`kBufferTypeScalingInputColor / kBufferTypeScalingOutputColor / kBufferTypeDepth / kBufferTypeMotionVectors / kBufferTypeBackbuffer`、`slSetTagForFrame`、`slEvaluateFeature(feature, frame, inputs, numInputs, cmdBuffer)`）。**你手上 SL 版本如果偏老（Unity 自带的那份往往较老），可能只有 `slSetTag(viewport, tags, n, cmd)`，且没有 `eUseFrameBasedResourceTagging`** —— 按本地 `sl.h` 对齐即可，逻辑不变。

### 3. Unity 侧注入点

- **最省事的第一步验证（Editor 友好，推荐先这么干）**：`camera.targetTexture = lowResRT`（低分辨率）→ 渲染完在渲染线程调 DLSS → 输出到 `outRT`（全分辨率，你自己 `new RenderTexture`）→ 用一个 `RawImage`/`Blitter.BlitTexture` 把 `outRT` 显示出来。全程不碰 `CameraTarget`，Editor 里 100% 可控，先确认图像正确再去接管线。
- **URP（2022.3）**：写 `ScriptableRendererFeature` + `ScriptableRenderPass`，放在后处理之后（`RenderPassEvent.AfterRenderingPostProcessing`，按版本确认枚举存在）：
  - 输入：`cameraData.renderer.cameraColorTargetHandle`（低分辨率色）、`_CameraDepthTexture`、`_CameraMotionVectorsTexture`（**URP 2022.3 需要确认 motion vector pass 是否可用，不可用就得自己渲一份 MV 或者改用 HDRP**）；
  - 输出：你自己的全分辨率 RT，再 `cmd.Blit` 到最终目标。
  - 渲染分辨率：URP 2022.3 只有 Asset 级 `renderScale`，把 `renderScale` 设成 DLSS 模式对应的比例（如 eQuality $\approx 1/1.5 \approx 0.667$、ePerformance $0.5$、eBalanced $\approx 1/1.7 \approx 0.588$、eUltraPerformance $\approx 1/3$、eDLAA $1.0$），**并且以 `slDLSSGetOptimalSettings()` 返回的 `optimalRenderWidth/Height` 为准**，不要自己猜比例。
  - 用 `cmd.IssuePluginEventAndData(GetRenderEventFunc(), kEventEvaluate, dataPtr)` 把调用塞进渲染线程；数据用 `GCHandle.Alloc` 固定的 struct，回调里立刻拷贝。
- **内置管线**：`CameraEvent.BeforeFinalPass / AfterImageEffects` 附近用 `CommandBuffer.IssuePluginEventAndData` 或 `OnRenderImage`，逻辑相同。
- **HDRP**：2022.3 HDRP **自带官方 DLSS（DLAA）**，走的就是 Streamline —— 能直接用就别自己写；要自己集成就把 HDRP 的 DLSS 关掉（避免 `slInit` 冲突），用 CustomPass 注入。

<details>
<summary><b>最容易翻车的几个换算（jitter / motion vector / depth / 分辨率变化）</b></summary>

1. **jitter 是像素单位**：`Constants::jitterOffset` 要的是像素偏移；Unity 的 TAA jitter 通常在 NDC（[-1,1]），换算时要乘 $(renderW/2,\;renderH/2)$ 并确认 y 方向；同时 `cameraViewToClip` 必须**不含 jitter** 的矩阵（把 jitter 拆出去）。
2. **motion vector 坐标系**：DLSS 要 UV 空间、指向上一帧该像素位置；Unity 的 `_CameraMotionVectorsTexture` 约定不同（常见做法是翻转 y 并注意符号）。`mvecScale` 填 `{1/W, 1/H}`（像素空间）或 `{1,1}`（已归一化到 [-1,1]）。
3. **depth**：D3D + Unity reversed-Z → `depthInverted = eTrue`（用 `SystemInfo.usesReversedZBuffer` 判断）。
4. **尺寸变化**：Editor 里 Game View 分辨率随窗口/Free Aspect 随时变。每帧比对 `camera.pixelWidth/Height`，变化就重建 RT，并调用 `slFreeResources(sl::kFeatureDLSS, viewport)` → 下次 `slEvaluateFeature` 自动 `slAllocateResources`（或显式 `slAllocateResources(nullptr, ...)`），别让 SL 拿着旧尺寸的内部资源跑。
5. **每帧重新 `slSetTagForFrame`**：RT 被 `RTHandleSystem` 释放/重建后原生指针会变，不要缓存 `sl::Resource`。
6. **`presentCommon()`**：manual hooking 文档要求在 Present 路径上每帧调用一次 common 插件的 `presentCommon()`，而 Editor 里没有你能接管的 Present → 这条链路是不完整的（SR 一般能跑，但 resize 后偶发问题就用上面第 4 条兜底）。**所以真正的回归测试一定要在 Player 构建里做。**
7. **Editor 生命周期**：`slInit` 只能一次；domain reload / play mode 切换不会卸载原生插件 → 在 `[InitializeOnLoad]` 里 init、`EditorApplication.quitting` 里 `slShutdown`，不要每次进 Play 都 init。
8. **D3D12 in Editor**：`slEvaluateFeature` 需要 `ID3D12GraphicsCommandList*`，Unity 不给 → 只能自建 cmdList/allocator 并在 `GetCommandQueue()` 拿到的队列上 `ExecuteCommandLists`（还要自己处理与 Unity 的 fence 同步）。**Editor 里先用 D3D11（Editor 默认后端）验证，别一上来碰 D3D12。**

</details>

---

## 二、DLSS-G：Editor 里别想，原理说清楚

<details>
<summary><b>为什么 DLSS-G 在 Editor 里结构上不可能（以及 build 里怎么做）</b></summary>

DLSS-G 不是"纹理进纹理出"，它必须：

- **接管 swapchain**：`sl_hooks.h` 里被列为 mandatory 的 hook 包括 `IDXGIFactory::CreateSwapChain*`、`IDXGISwapChain::Present / Present1 / GetBuffer / ResizeBuffers / GetCurrentBackBufferIndex / SetFullscreenState`。DLSS-G 在这条链路上插入生成帧、直接写各张 backbuffer。
- **要求应用走 proxy**：`DLSSGStatus::eFailGetCurrentBackBufferIndexNotCalled` —— 必须通过 interposer 的 proxy swapchain 调 `GetCurrentBackBufferIndex`。
- **要求打 `kBufferTypeBackbuffer` tag**（`sl_core_types.h` 里 `kBufferTypeBackbuffer = 53`，"Swapchain buffer to be presented"），并且 `eValidUntilPresent` 生命周期（头文件明确写了 DLSS-G 属于需要 `eValidUntilPresent` 的 feature），还要配合 `kBufferTypeHUDLessColor`、`kBufferTypeUIColorAndAlpha`/`kBufferTypeUIAlpha`、depth、mvec。
- **要求环境**：Reflex 必须开（`eFailReflexNotDetectedAtRuntime`）、VSync 关（`FeatureRequirementFlags::eVSyncOffRequired`）、系统开 HAGS（`eHardwareSchedulingRequired`）、flip model + `ALLOW_TEARING`；配置走 `slDLSSGSetOptions(viewport, DLSSGOptions{ mode, numFramesToGenerate })`，状态用 `slDLSSGGetState` 查。
- **`slGetFeatureRequirements(kFeatureDLSS_G, reqs)` 先行**。

Editor 里：整窗一条 swapchain、Game View 是子矩形、Editor UI 混在同一张 backbuffer 里（UI/HUD-less 拆分做不到）、Scene View 也在同一帧里渲染、hook 时机又晚于建链 —— **没有一条能成立**。另外 Editor 进程可能已被 HDRP DLSS 自己 `slInit` 过。

**Player 构建里同样是"Unity 持有 swapchain、不给你"**，所以只有三条路：

1. **升级到 Unity 6.x**，用官方管线里的帧生成/超分支持（URP/HDRP 的新版官方支持里才有 DLSS-FG / FSR3-FG 一类能力；2022.3 官方只有 HDRP 的 DLSS SR/DLAA，没有 FG。**具体从哪个 6.x 小版本、哪个管线开始，请查对应 Release Notes 确认**）—— 最省事、最不容易被 Unity 更新打破。
2. **NVIDIA 官方/第三方 Unity DLSS 插件**（基于 Streamline 的现成包）—— 先确认它支持 2022.3 + 你的管线 + **Player 构建**。
3. **自己 hook DXGI**：必须让 interposer 在 Unity 建 swapchain **之前**就位，而 Unity 建 swapchain 早于任何托管代码 → 只能是 **`dxgi.dll` 代理/劫持** 或者在很早期加载 native DLL 并 detour `CreateSwapChainForHwnd`；配 `slUpgradeInterface` 把 factory/swapchain 换成 proxy。工程量大、随 Unity 版本易碎、也可能跟 overlay/反作弊打架。**不要在 Editor 里尝试这条路**（`dxgi.dll` 代理进 Editor 目录更别碰）。

</details>

---

## 三、Reflex 在 Editor 里能做多少

Streamline 的 Reflex 是**应用驱动**的：`slReflexSetOptions(ReflexOptions{mode, frameLimitUs})` → 每帧 `slReflexSleep(frameToken)`（放在你希望"睡眠"的位置，通常是渲染提交完毕、prepare present 之前）+ `slPCLSetMarker(...)` 打 simulation/present 等 marker（PCL stats 还要一个 `statsWindowMessage` 的隐藏窗口）。

- 机制上：不依赖 swapchain，**在 Editor 里能调通**；`slReflexGetState` 的 `lowLatencyAvailable` 也照常返回。
- 但是：Editor 里"Present"不是你的时机，marker 时间点和 `slReflexSleep` 的位置都是近似的，**延迟优化效果和 Reflex 验证工具（ReflexTest / Verification HUD）都只对 Player 构建有意义**。Editor 里最多拿来确认 API 通了。

---

## 四、建议的落地顺序（务实版）

1. **先问自己 DLSS-G 是否硬需求**。是 → 直接评估升级 Unity 6.x 或官方插件，别在 2022.3 Editor 上耗。
2. 只需要 SR/DLAA：
   - 若在 **HDRP**：直接用 HDRP 2022.3 自带 DLSS（零集成，Editor 和 build 都可用）。
   - 若在 **URP / 内置管线**：按上面 manual hooking 的路径写 native 插件，**先在 Editor 里用"`targetTexture` 低分辨率 RT + 自己全分辨率输出 RT + RawImage 显示"做正确性验证**（确认 jitter/MV/depth 三个换算对了），再接进 `ScriptableRenderPass`。
3. 在 **Player 构建**里做最终验证（`presentCommon` / 分辨率变化 / 多相机）。
4. 全程：`logMessageCallback` 必接、`slGetFeatureRequirements` 先查、`slIsFeatureSupported(feature, adapterInfo)` 用 `DXGI_ADAPTER_DESC::AdapterLuid` 查、`slInit` 只调一次、别和 HDRP 自带 DLSS 同时开。

---

## 五、一句话总结

> **"Editor 不暴露 swapchain" 只挡死了 DLSS-G；对 DLSS SR / DLAA / Reflex 来说 swapchain 本来就不是必需品。** 用 `eUseManualHooking` + `slSetD3DDevice` 在 Editor 里把 SR 跑通（输出到自己的 RT，让 Unity 去负责最后的 blit），把 DLSS-G 留到 build（或升级 Unity 6.x / 用官方插件）——不要把精力花在 hook Editor 的 swapchain 上，那是死路。

Sources: Streamline `include/*.h`（`sl_core_types.h`、`sl_core_api.h`、`sl_dlss.h`、`sl_dlss_g.h`、`sl_consts.h`、`sl_appidentity.h`）、`docs/ProgrammingGuideDLSS.md`、`docs/ProgrammingGuideReflex.md`、`docs/ProgrammingGuideManualHooking.md`（GitHub `NVIDIA-RTX/Streamline`，v2.14.16）。Unity 侧接口以你本地 2022.3 安装目录里的 `IUnityGraphicsD3D11/12*.h` 为准。

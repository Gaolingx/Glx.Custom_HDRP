# NVIDIA Streamline SDK使用指南

## 🧑‍💻 User

streamline sdk nvidia如何使用

---
## 😀 默认助手 (7)

# NVIDIA Streamline SDK 使用指南

一句话概括：**Streamline（SL）是 NVIDIA 开源的跨 IHV 图形特性集成框架。你的引擎只要接入一次它的统一 API，就能启用 DLSS 超分（DLSS-SR）、DLSS 帧生成（DLSS-G）、Reflex 低延迟、NIS、PCL 等特性**；SL 通过 `sl.interposer.dll` 代理 DXGI/D3D11/D3D12/Vulkan 调用，把特性“注入”到渲染管线的指定位置。

| 项目 | 现状 |
|---|---|
| 仓库 | `https://github.com/NVIDIA-RTX/Streamline`（原 `NVIDIAGameWorks/Streamline`） |
| 最新版本 | **v2.14.16**（Releases 提供 `streamline-sdk-v2.14.16.zip`，另有 `aarch64`、`arm64ec` 包） |
| 官方示例 | `https://github.com/NVIDIA-RTX/Streamline_Sample`（基于 Donut/nvrhi 的完整可跑的 D3D11/D3D12/Vulkan 集成） |
| 系统要求 | Windows 10 20H1+（DLSS-G 需 2004/build 19041+ 且开启 **HAGS**），GPU 支持 D3D11 / Vulkan 1.2，NVIDIA 驱动 ≥ 512.15（各特性另有要求） |

> ⚠️ 自 2.7.32 起，**仓库里不再包含二进制 DLL**，必须从 [Releases 页面](https://github.com/NVIDIA-RTX/Streamline/releases) 下载 zip 才能拿到 `bin/` 下的 DLL。

---

## 1. 获取 SDK 与目录说明

下载 `streamline-sdk-v2.14.16.zip` 解压后：

| 目录 | 内容 |
|---|---|
| `include/` | `sl.h`、`sl_consts.h`、`sl_core_types.h`、`sl_dlss.h`、`sl_dlss_g.h`、`sl_reflex.h`、`sl_pcl.h`、`sl_nis.h`、`sl_hooks.h`、`sl_security.h` 等 |
| `lib/x64/` | `sl.interposer.lib` 等（编译链接） |
| `bin/x64/` | `sl.interposer.dll`、`sl.common.dll`、`sl.dlss.dll`、`sl.dlss_g.dll`、`sl.reflex.dll`、`sl.nis.dll`、`nvngx_dlss.dll` 等（运行时） |
| `docs/` | `ProgrammingGuide.md`、`ProgrammingGuideDLSS.md`、`ProgrammingGuideDLSS_G.md`、`ProgrammingGuideReflex.md`、`ProgrammingGuideManualHooking.md` 等 |
| `utils/` | Reflex 验证工具等 |

<details>
<summary>可选：从源码构建（一般开发者不需要）</summary>

```bat
:: 需要 VS2019+ / Win SDK 10.0.19041+ / git，且必须是 NTFS 磁盘（用到符号链接）
setup.bat                :: 用 packman 拉依赖并用 premake 生成 _project\vs2019\streamline.sln
build.bat -production -amd64
package.bat -production  :: 打包到 _sdk 目录，可整体拷贝到工程里
```

- 产物在 `_artifacts\sl.*\`；**DLSS-G 插件 `sl.dlss_g.dll` 只提供预编译版本**，无法从源码构建。
- 发布必须用 `production` 配置；开发版 DLL 未签名。
- 不要直接改 `.vcxproj`，改 `premake5.lua` 后重跑 `setup.bat`。
</details>

---

## 2. 两种集成模式

| 模式 | 做法 | 适用 |
|---|---|---|
| **默认 Interposer 模式** | 链接 `sl.interposer.lib`（或动态加载 `sl.interposer.dll`）替代 `dxgi.lib`/`d3d12.lib`，SL 自动 hook 所有 DX/VK 调用 | 快速跑通、通用接入 |
| **手动 Hook 模式（推荐给引擎/发布版）** | `pref.flags |= sl::PreferenceFlags::eUseManualHooking`，用 `slUpgradeInterface()` / `slGetNativeInterface()` 只接管必要接口（`sl_hooks.h` 里列出的那些） | 开销最低、对第三方库/overlay 友好 |

下面先讲默认模式，手动 Hook 的要点放在折叠块里。

---

## 3. D3D12 接入核心流程（含代码骨架）

### 3.1 工程配置

1. 把 `bin/x64/*.dll` 复制到 exe 同目录（或后面用 `Preferences::pathsToPlugins` 指定绝对路径）。
2. `include/` 加进头文件搜索路径；链接 `sl.interposer.lib`。
3. **不要同时链接 `dxgi.lib` / `d3d12.lib` / `d3d11.lib`** —— 它们会和 interposer 打架，典型症状是 `Present` 崩溃。若不想动链接配置，就保留标准库链接，改成**动态加载** `sl.interposer.dll`，用它的导出函数 `CreateDXGIFactory*`、`D3D12CreateDevice`、`DXGIGetDebugInterface1` 代替系统 API。
4. CMake：SDK 自带 `CMakeLists.txt`，在工程里 `add_subdirectory(streamline)`，并打开需要的特性开关：
   `STREAMLINE_FEATURE_DLSS_SR`、`STREAMLINE_FEATURE_DLSS_FG`、`STREAMLINE_FEATURE_REFLEX`、`STREAMLINE_FEATURE_NIS`、`STREAMLINE_FEATURE_IMGUI`、`STREAMLINE_IMPORT_AS_INTERFACE`。

### 3.2 初始化 `slInit`（必须最早调用）

> 必须在**任何 DXGI / D3D / Vulkan 调用之前**调用，且**不能在 `DllMain` 里调用**（会死锁）。

```cpp
#include <sl.h>
#include <sl_consts.h>
#include <sl_dlss.h>
#include <sl_dlss_g.h>
#include <sl_reflex.h>
#include <sl_pcl.h>

sl::Preferences pref{};
pref.showConsole       = true;                     // 开发期开调试控制台，发布版设 false
pref.logLevel          = sl::LogLevel::eDefault;
pref.renderAPI         = sl::RenderAPI::eD3D12;    // 用 Vulkan 时务必改成 eVulkan
pref.pathToLogsAndData = L"D:/MyGame/logs";        // 可选：可写目录，输出 sl.log

// 插件不在 exe 旁边时，给绝对路径（最高优先级在前）
static const wchar_t* kPluginDirs[] = { L"D:/MyGame/streamline/bin/x64" };
pref.pathsToPlugins    = kPluginDirs;
pref.numPathsToPlugins = 1;

// 强烈建议：接住 SL 的同步/异步日志，出错时靠它定位
pref.logMessageCallback = [](sl::LogType type, const char* msg) {
    if (type != sl::LogType::eInfo) { /* 写自己的日志或 OutputDebugStringA */ }
};

// 要加载哪些特性 —— 不填则一个都不会加载！
sl::Feature features[] = {
    sl::kFeatureDLSS,     // DLSS 超分
    sl::kFeatureDLSS_G,   // DLSS 帧生成
    sl::kFeatureReflex,   // Reflex 低延迟
    sl::kFeaturePCL,      // PC Latency Stats（Reflex 配套）
};
pref.featuresToLoad    = features;
pref.numFeaturesToLoad = _countof(features);

// DLSS / DLSS-G 属于 NGX 组件：需要 NVIDIA 分配的 applicationId
// （没有的话改用 engine + engineVersion）
pref.applicationId = kMyNvidiaAppId;
pref.engine        = sl::EngineType::eCustom;      // 或 eUnreal / eUnity
pref.engineVersion = "1.0";
pref.projectId     = "xxxx-xxxx-xxxx";             // 可选

// 默认 flags 已含 eDisableCLStateTracking | eAllowOTA | eLoadDownloadedPlugins
// 要用 slSetTagForFrame（逐帧打标）必须再加这一位：
pref.flags |= sl::PreferenceFlags::eUseFrameBasedResourceTagging;

sl::Result res{};
if (SL_FAILED(res, slInit(pref, sl::kSDKVersion))) {
    // 查看 res 和日志后回退到自己的 TAAU / 原生实现
}
```

### 3.3 检查支持情况与硬性要求

```cpp
// 对具体适配器检查（枚举 adapter，用 LUID；Vulkan 用 adapterInfo.vkPhysicalDevice）
sl::AdapterInfo adapterInfo{};
adapterInfo.deviceLUID            = reinterpret_cast<uint8_t*>(&adapterDesc.AdapterLuid);
adapterInfo.deviceLUIDSizeInBytes = sizeof(LUID);

if (SL_FAILED(res, slIsFeatureSupported(sl::kFeatureDLSS, adapterInfo))) {
    switch (res) {
        case sl::Result::eErrorOSOutOfDate:             // 提示用户升级系统
        case sl::Result::eErrorDriverOutOfDate:         // 提示用户升级驱动
        case sl::Result::eErrorNoSupportedAdapterFound:
        case sl::Result::eErrorAdapterNotSupported:     // 非 RTX / 太老的卡
        default: break;
    }
    // → 该适配器不能用，回退
}

// 查 OS/驱动/API 要求、必需 tag、最大视口数等
sl::FeatureRequirements req{};
if (!SL_FAILED(res, slGetFeatureRequirements(sl::kFeatureDLSS, req))) {
    bool d3d12Ok = (req.flags & sl::FeatureRequirementFlags::eD3D12Supported);
    // req.requiredTags / req.numRequiredTags → 该特性要求的资源 tag 列表
}
```

### 3.4 创建设备并 `slSetD3DDevice`

```cpp
// 因为链接的是 sl.interposer.lib，这两个函数实际走的是 SL 的代理实现
IDXGIFactory2* factory = nullptr;
CreateDXGIFactory2(0, IID_PPV_ARGS(&factory));

ID3D12Device* device = nullptr;
D3D12CreateDevice(adapter, D3D_FEATURE_LEVEL_12_0, IID_PPV_ARGS(&device));

// 设备一创建就立刻告诉 SL（即便是 AGS 等第三方 SDK 绕过 SL 创建的设备也必须调）
if (SL_FAILED(res, slSetD3DDevice(device))) { /* 处理错误 */ }

// 之后正常建 swapchain / 命令队列，SL 会自动接管
factory->CreateSwapChainForHwnd(queue, hwnd, &scDesc, nullptr, nullptr, &swapChain);
```

- Vulkan：要么用 SL 代理的 `vkCreateInstance`/`vkCreateDevice`（动态加载 `sl.interposer.dll` 替代 `vulkan-1.dll`，从它拿 `vkGetInstanceProcAddr`），要么自己建完后调 `slSetVulkanInfo(sl::VulkanInfo{...})`（细节见 `docs/ProgrammingGuideManualHooking.md`）。
- ⚠️ 第三方 overlay（Steam/Discord 等）可能让 interposer 失效，所以**务必显式调用 `slSetD3DDevice` / `slSetVulkanInfo`**。

### 3.5 计算渲染分辨率与 DLSS 选项

```cpp
sl::ViewportHandle viewport{0};    // 自己定的唯一 id，单视口用 0

sl::DLSSOptions dlssOpt{};
dlssOpt.mode         = sl::DLSSMode::eBalanced;   // eMaxPerformance / eBalanced / eMaxQuality
                                                  // / eUltraPerformance / eUltraQuality / eDLAA / eOff
dlssOpt.outputWidth  = 2560;                      // 最终输出分辨率
dlssOpt.outputHeight = 1440;
dlssOpt.colorBuffersHDR  = sl::Boolean::eTrue;    // HDR 管线为 eTrue，SDR 为 eFalse
dlssOpt.useAutoExposure  = sl::Boolean::eFalse;   // 有 exposure 贴图时设 false
// 可选：把各档位的 DLSS 模型 preset 固定下来（默认 eDefault 即可）
dlssOpt.dlaaPreset             = sl::DLSSPreset::ePresetK;
dlssOpt.qualityPreset          = sl::DLSSPreset::ePresetK;
dlssOpt.balancedPreset         = sl::DLSSPreset::ePresetK;
dlssOpt.performancePreset      = sl::DLSSPreset::ePresetM;
dlssOpt.ultraPerformancePreset = sl::DLSSPreset::ePresetL;

// 必须调：算出内部渲染分辨率
sl::DLSSOptimalSettings optimal{};
if (!SL_FAILED(res, slDLSSGetOptimalSettings(dlssOpt, optimal))) {
    renderWidth  = optimal.optimalRenderWidth;    // 用这个重建渲染目标
    renderHeight = optimal.optimalRenderHeight;
    // optimal.renderWidthMin/Max 可用于动态分辨率
}

if (SL_FAILED(res, slDLSSSetOptions(viewport, dlssOpt))) { /* 处理错误 */ }
```

> 旧文档/示例里的 `DLSSOptions::sharpness` 在新版头文件中已标记 `deprecated`（不再支持）。

### 3.6 每帧流程

```cpp
// ---- 帧开始：拿帧令牌 ----
sl::FrameToken* frame = nullptr;
uint32_t frameIndex   = renderFrameIndex;      // 可选：自己维护的帧号，需与 Present 那一帧对应
if (SL_FAILED(res, slGetNewFrameToken(frame, &frameIndex))) { /* ... */ }
const sl::FrameToken& tok = *frame;

// ---- 相机常量：越早越好，逐帧提供 ----
sl::Constants c{};
c.cameraViewToClip = ToSL(viewProjNoJitter);       // 行主序矩阵，且不能含 TAA jitter
c.clipToCameraView = ToSL(viewProjNoJitterInv);
c.clipToPrevClip   = ToSL(prevViewProj * curViewProjInv);  // clipToView * viewToViewPrev * viewToClipPrev
c.prevClipToClip   = ToSL(curViewProj * prevViewProjInv);
c.jitterOffset     = { jitterX, jitterY };          // 像素空间
c.mvecScale        = { 1.0f / renderWidth, 1.0f / renderHeight }; // mvec 是像素单位时
// 若你的 mvec 已在 [-1,1] 范围，则写 { 1.0f, 1.0f }
c.cameraPos = ...; c.cameraUp = ...; c.cameraRight = ...; c.cameraFwd = ...;
c.cameraNear = nearZ; c.cameraFar = farZ;
c.cameraFOV  = fovRadians; c.cameraAspectRatio = aspect;
c.depthInverted         = sl::Boolean::eFalse;      // 反向 Z → eTrue
c.cameraMotionIncluded  = sl::Boolean::eTrue;
c.motionVectors3D       = sl::Boolean::eFalse;
c.motionVectorsDilated  = sl::Boolean::eFalse;
c.motionVectorsJittered = sl::Boolean::eFalse;
c.reset                 = sl::Boolean::eFalse;
if (SL_FAILED(res, slSetConstants(c, tok, viewport))) { /* ... */ }

// ---- 资源打标（SL 会自己管 state，无需你为它做 barrier，但要传真实当前 state）----
sl::Extent inExtent { 0, 0, renderWidth,  renderHeight };   // 字段顺序：top, left, width, height
sl::Extent outExtent{ 0, 0, outputWidth,  outputHeight };

// Resource 构造：{type, nativePtr, deviceMemory(nullptr for DX), view(nullptr for DX), state}
sl::Resource colorIn { sl::ResourceType::eTex2d, colorInTex , nullptr, nullptr, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE };
sl::Resource colorOut{ sl::ResourceType::eTex2d, colorOutTex, nullptr, nullptr, D3D12_RESOURCE_STATE_UNORDERED_ACCESS };
sl::Resource depth   { sl::ResourceType::eTex2d, depthTex   , nullptr, nullptr, D3D12_RESOURCE_STATE_DEPTH_READ };
sl::Resource mvec    { sl::ResourceType::eTex2d, mvecTex    , nullptr, nullptr, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE };
// D3D11 时 state 一律传 0

sl::ResourceTag tags[] = {
    { &colorIn , sl::kBufferTypeScalingInputColor , sl::ResourceLifecycle::eOnlyValidNow,     &inExtent  },
    { &colorOut, sl::kBufferTypeScalingOutputColor, sl::ResourceLifecycle::eOnlyValidNow,     &outExtent },
    { &depth   , sl::kBufferTypeDepth             , sl::ResourceLifecycle::eValidUntilPresent, &inExtent  },
    { &mvec    , sl::kBufferTypeMvec              , sl::ResourceLifecycle::eOnlyValidNow,     &inExtent  },
};
if (SL_FAILED(res, slSetTagForFrame(tok, viewport, tags, _countof(tags), cmdList))) { /* ... */ }

// ---- 在原本做上采样（TAAU 等）的位置注入 DLSS ----
const sl::BaseStructure* inputs[] = { &viewport };
if (SL_FAILED(res, slEvaluateFeature(sl::kFeatureDLSS, tok, inputs, 1, cmdList))) {
    // 失败 → 走自己的上采样兜底
} else {
    // ⚠️ slEvaluateFeature 会改动 command list 状态，调用方负责恢复
    RestoreCommandListState(cmdList);
}

// ---- 正常 Present；若启用了 DLSS-G，它已自动挂在 Present 上，不需要 slEvaluateFeature ----
swapChain->Present(1, 0);
```

> 也可以在 `slEvaluateFeature` 的 `inputs[]` 里直接塞 `&tag`（局部 tag），省掉单独的 `slSetTagForFrame` 调用。

### 3.7 关闭

```cpp
// 必须在销毁 swapchain / device / instance 之前调用
if (SL_FAILED(res, slShutdown())) { /* ... */ }
```

---

## 4. 各特性要点速查

| 特性 | Feature 常量 | 核心 API | 必需资源 tag | 备注 |
|---|---|---|---|---|
| **DLSS-SR** | `sl::kFeatureDLSS` | `slDLSSGetOptimalSettings` / `slDLSSSetOptions` / `slEvaluateFeature` | `Depth`、`Mvec`、`ScalingInputColor`、`ScalingOutputColor`；可选 `Exposure` | 需要 `applicationId`；`mode = eOff` 即关闭（不释放资源，释放用 `slFreeResources`） |
| **DLSS-G** | `sl::kFeatureDLSS_G` | `slDLSSGSetOptions` / `slDLSSGGetState`；**不调 `slEvaluateFeature`** | `Depth`、`Mvec`、`HUDLessColor`，强烈建议 `UIAlpha`（优先）或 `UIColorAndAlpha` | 需 Win10 20H1+、**HAGS**、**必须同时启用 Reflex**；暂停/菜单/读盘/切分辨率时 `mode = eOff`；开关时重建 swapchain；`numFramesToGenerate` 控制 2x/3x/4x |
| **Reflex** | `sl::kFeatureReflex` | `slReflexGetState` / `slReflexSetOptions` / `slReflexSleep` | 无 | `slReflexSleep` 每帧都要调，即使 mode 为 `eOff` |
| **PCL** | `sl::kFeaturePCL` | `slPCLSetMarker(marker, frame)` | 无 | 标记顺序：`eSimulationStart` → `eSimulationEnd` → `eRenderSubmitStart/End` → `ePresentStart/End`；鼠标左键触发 `eTriggerFlash`；`ePCLatencyPing` 默认；**与 Reflex 开关无关，每帧都发** |
| **NIS** | `sl::kFeatureNIS` | 见 `sl_nis.h` | 见文档 | 与 DLSS 互斥使用 |

Reflex 代码要点：

```cpp
#include <sl_reflex.h>
#include <sl_pcl.h>

sl::ReflexOptions ro{};
ro.mode = sl::ReflexMode::eLowLatency;   // eOff / eLowLatency / eLowLatencyWithBoost
// ro.frameLimitUs = 0;                  // FPS 上限（微秒），0 = 不限
slReflexSetOptions(ro);                  // 至少调一次

// 每帧（即使 Reflex 关闭也调）
slReflexSleep(tok);

// PCL 标记（即使 Reflex 关闭也调；可跨线程）
slPCLSetMarker(sl::PCLMarker::eSimulationStart, tok);
// ... 渲染提交 / 呈现阶段对应标记 ...
slPCLSetMarker(sl::PCLMarker::ePresentEnd, tok);
```

---

## 5. 调试与验证

<details>
<summary>展开：日志、ImGUI、dumpbin 验证、Reflex 测试工具</summary>

- **控制台**：`pref.showConsole = true`（仅开发期），错误红色、警告黄色。
- **日志回调**：`logMessageCallback` 能抓到很多**异步**错误（interposer 模式下的很多问题不会从 API 返回值体现）。
- **日志重定向**（2.7+）：可用环境变量或注册表覆盖 `sl.log` 行为：
  `SL_LOG_LEVEL`（0–2）、`SL_ENABLE_CONSOLE_LOGGING`（0/1）、`SL_LOG_PATH`、`SL_LOG_NAME`；或导入仓库里的 `streamline_logging_enable.reg` / `streamline_logging_disable.reg`。
- **SL ImGUI**：用 development 版 DLL 并把 `sl.imgui.dll`（及 `sl.interposer.json`）放到 exe 目录，可实时查看 DLSS 输入（相机矩阵、jitter、mvec 等）是否正确。
- **验证依赖**：用 VS 开发者命令提示符
  ```bat
  dumpbin /dependents mygame.exe
  ```
  如果用了“替换标准库”的接法，结果里应该**只有 `sl.interposer.dll`**，没有 `dxgi.dll` / `d3d12.dll` / `d3d11.dll` / `vulkan-1.dll`。
- **Reflex 验证**：`utils/reflex/` 下的 `ReflexTestSetup.bat` + FrameView SDK（验证 HUD 看 `App_Called_Sleep`、各模式、Flash Indicator）。
- **先跑官方 Sample** 对比：`Streamline_Sample` 支持 `-d3d12`、`-d3d11`、`-vk`、`-DLSS_mode 2`、`-Reflex_mode 1`、`-sllog`、`-verbose`、`-noSigCheck` 等参数。
</details>

<details>
<summary>展开：常见坑 Checklist</summary>

1. **链接冲突**：`dxgi.lib`/`d3d12.lib` 与 `sl.interposer.lib` 同时链接 → `Present` 崩溃或 SL 不生效。
2. **顺序错误**：`slInit` 必须早于任何 DXGI/D3D/VK 调用；`slShutdown` 必须晚于所有设备销毁；都不能在 `DllMain` 中调用。
3. **矩阵与抖动**：所有矩阵必须是 **row-major（行主序）**，且**不能包含 TAA jitter**；jitter 放在 `Constants::jitterOffset`，单位是**像素**。
4. **mvecScale**：mvec 是像素单位 → `{1/renderWidth, 1/renderHeight}`；mvec 已归一化到 $[-1,1]$ → `{1,1}`。
5. **资源状态**：tag 时必须传资源在命令列表上的真实 `D3D12_RESOURCE_STATES`/`VkImageLayout`；D3D11 传 0；不需要自己为 SL 做状态转换，SL 用完会还原。
6. **生命周期**：`eOnlyValidNow` 可能触发内部拷贝从而浪费显存，优先 `eValidUntilPresent`；DLSS-G 的所有输入（depth/mvec/hudless/UI）必须 `eValidUntilPresent`；资源要销毁/复用时记得把 tag 设为 `nullptr` 释放引用。
7. **DLSS-G 状态**：菜单/暂停/读盘/视频/切分辨率时要 `DLSSGMode::eOff`；`DLSSGState::status` 会提示 `eFailReflexNotDetectedAtRuntime`、`eFailHDRFormatNotSupported`、`eFailCommonConstantsInvalid` 等。
8. **多 swapchain**：默认只 hook 第一个，其它会警告；需要多交换链请用手动 Hook + `slUpgradeInterface`。
9. **手动 Hook 必做**：保证 common 插件的 `presentCommon()` 每帧被调用（建议创建 swapchain 后立刻 `slUpgradeInterface`），否则会在 resize 等场景漏 GC、显存上涨。
10. **第三方 overlay / AGS**：绕过了 interposer 的设备也要 `slSetD3DDevice`；Steam overlay 需在 `SteamAPI_Init()` 之后再调 D3D/DXGI。
11. **安全**：发布必须用 NVIDIA 签名的 production DLL，并在 `LoadLibrary` 前用 `sl::security::verifyEmbeddedSignature(完整路径)`（或 `WinVerifyTrust`）校验 `sl.interposer.dll`；开发版 DLL 未签名，需临时关掉校验。
12. **OTA**：保留默认的 `eAllowOTA | eLoadDownloadedPlugins`，可让新硬件上的 DLSS 不落伍。
</details>

<details>
<summary>展开：手动 Hook 模式（进阶，性能最优）</summary>

1. `pref.flags |= sl::PreferenceFlags::eUseManualHooking`，`slInit` 仍要早于被 hook 的调用。
2. 两种用法：
   - **静态链接 `sl.interposer.lib`**：`D3D12CreateDevice()` 返回的是代理设备，用 `slGetNativeInterface(proxy, &native)` 拿原生接口；swapchain 通过代理工厂创建后再 `slGetNativeInterface`。
   - **不链接 SL**：正常建原生 device/factory，再 `slUpgradeInterface(&nativeDevice)`、`slUpgradeInterface(&nativeFactory)`；proxy 里创建 swapchain 后 `slUpgradeInterface(&proxySwapChain)` / 或 `slGetNativeInterface` 拿原生。
3. **只用代理调用 `sl_hooks.h` 中列出的被 hook 接口**：`IDXGIFactory::CreateSwapChain*`、`IDXGISwapChain::{Present, Present1, GetBuffer, ResizeBuffers, ResizeBuffers1, GetCurrentBackBufferIndex, SetFullscreenState}`、`ID3D12Device::CreateCommandQueue`、Vulkan 的 `vkPresentKHR`/`vkCreateSwapchainKHR` 等；其它一律走原生接口（比如 NVAPI 必须传原生 device）。
4. 未链接 SL 时，特性相关的 helper 函数只能通过 `slGetFeatureFunction(feature, "函数名", (void*&)fn)` 获取函数指针（`slGetFeatureFunction` 必须在 `slSetD3DDevice` 之后用）。
5. 手动 Hook 下 `slSetVulkanInfo` 的要求、`presentCommon()` 注意事项详见 `docs/ProgrammingGuideManualHooking.md`。
</details>

---

## 6. 参考链接

- 仓库：<https://github.com/NVIDIA-RTX/Streamline>
- Releases（下载 SDK）：<https://github.com/NVIDIA-RTX/Streamline/releases>
- 示例工程：<https://github.com/NVIDIA-RTX/Streamline_Sample>
- 官方文档（仓库内）：
  - `docs/ProgrammingGuide.md`（总览 / Preferences / 常量 / 打标 / 多帧）
  - `docs/ProgrammingGuideDLSS.md`、`docs/ProgrammingGuideDLSS_G.md`、`docs/ProgrammingGuideReflex.md`、`docs/ProgrammingGuideNIS.md`、`docs/ProgrammingGuideManualHooking.md`
  - 调试：`docs/Debugging - SL ImGUI (Realtime Data Inspection).md`、`docs/Debugging - JSON Configs (Plugin Configs).md`
- NVIDIA 开发者页：<https://developer.nvidia.com/rtx/streamline>（`applicationId` 申请、UI 规范 PPT 等）
- 支持邮箱：`StreamlineSupport@nvidia.com`

如果你告诉我目标环境（例如 D3D12 还是 Vulkan、自研引擎还是 UE/Unity、只上 DLSS-SR 还是要 DLSS-G+Reflex），我可以把上面的骨架细化成贴合你工程结构的具体改法。

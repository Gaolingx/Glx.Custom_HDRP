# Streamline 与 NGX 兼容映射查找方法

## 🧑‍💻 User

nvidia streamline 与 NGX 的兼容映射怎么找

---
## 😀 默认助手 (7)

NVIDIA 没有发布过一张统一的“Streamline 版本 ↔ NGX 版本”对照表。真实对应关系分散在 **4 个层面**，都可以从公开仓库 [`NVIDIA-RTX/Streamline`](https://github.com/NVIDIA-RTX/Streamline)（原 `NVIDIAGameWorks/Streamline` 会重定向到这里）和运行时 API 中找到。

## 1. Feature 级映射（插件 ↔ NGX Feature ID）

| Streamline 插件 | `sl::Feature`（值） | NGX Feature（值） | NGX 侧模块 | 是否走 NGX |
|---|---|---|---|---|
| `sl.dlss` | `kFeatureDLSS` = 0 | `NVSDK_NGX_Feature_SuperSampling` = 1 | `nvngx_dlss.dll` | ✅ |
| `sl.dlss_d`（Ray Reconstruction） | `kFeatureDLSS_RR` = 1001 | `NVSDK_NGX_Feature_RayReconstruction` = 13 | `nvngx_dlssd.dll` | ✅ |
| `sl.dlss_g`（Frame Generation） | `kFeatureDLSS_G` = 1000 | `NVSDK_NGX_Feature_FrameGeneration` = 11 | `nvngx_dlssg.dll` | ✅（插件闭源） |
| `sl.deepdvc` | `kFeatureDeepDVC` = 5 | `NVSDK_NGX_Feature_DeepDVC` = 12 | NGX DeepDVC | ✅ |
| `sl.nis` | `kFeatureNIS` = 2 | — | 自带 shader | ❌ |
| `sl.reflex` / `sl.pcl` | `kFeatureReflex` = 3 / `kFeaturePCL` = 4 | — | Reflex SDK / NVAPI | ❌ |
| `sl.directsr` | `kFeatureDirectSR` = 1003 | — | DirectSR | ❌ |
| `sl.nvperf` | `kFeatureNvPerf` = 1002 | — | Nsight Perf SDK | ❌ |
| `sl.dlss_nr`（2.14+ 新增） | `kFeatureDLSS_NR` = 1004 | 公开 NGX 头里暂无对应枚举 | — | 需查发布包/二进制 |

依据文件：
- `include/sl_core_types.h` → `sl::Feature`、`kFeature*` 常量
- `external/ngx-sdk/include/nvsdk_ngx_defs.h` → `NVSDK_NGX_Feature` 枚举

## 2. 版本级映射（SL 版本 ↔ NGX 版本）

这是最关键的“兼容映射”，有三条查法：

**① 运行时 API（最权威）** — `slGetFeatureVersion()`：

```cpp
sl::FeatureVersion v{};
if (slGetFeatureVersion(sl::kFeatureDLSS, v) == sl::Result::eOk) {
    // v.versionSL  -> 例如 2.14.16  （sl.dlss 插件版本）
    // v.versionNGX -> 例如 310.x.y  （实际加载的 nvngx_dlss.dll 的 FileVersion）
    //                 非 NGX 的 feature 返回 {0,0,0}
}
```

实现位于 `source/core/sl.api/sl.cpp` 的 `slGetFeatureVersion()`：它读取每个插件**内嵌 JSON 配置**里的 `version.sl` 和 `version.ngx` 两个字符串（对应 JSON 路径 `external.version.sl` / `external.version.ngx`），然后 `sscanf` 成 `sl::FeatureVersion`。

**② `version.ngx` 的源头** — 插件启动时用 `updateEmbeddedJSON()` 从 NGX feature DLL 的文件版本读出来。以 `sl.dlss` 为例（`source/plugins/sl.dlss/dlssEntry.cpp`）：

```cpp
config["external"]["version"]["sl"] = "2.14.16";
func("nvngx_dlss.dll", "FileVersion", ngxVersion);   // 读 DLL 的 FileVersion
config["external"]["version"]["ngx"] = ngxVersion;
```

也就是说：**SL 并不固定一个 NGX 发行版本**；`nvngx.dll`（NGX 核心）由驱动提供，`nvngx_dlss.dll` 等 feature 库可随游戏分发、也可被 OTA 更新（`sl.ota`、`PreferenceFlags::eAllowOTA`）。真正的兼容关系是运行时确定的。

**③ 静态查某个 SL tag 对应的 NGX SDK 头** — 仓库把 NGX SDK 头直接放在 `external/ngx-sdk/` 下：

```
include/sl_version.h                          # SL 版本（当前 main：2.14.16）
external/ngx-sdk/include/nvsdk_ngx_defs.h     # NVSDK_NGX_VERSION_API_MACRO = 0x0000015（注释 NGX_VERSION_DOT 1.5.0）
                                              # 以及 NGX Feature 枚举、NVSDK_NGX_Parameter_* 宏
```

想自己构建“SL release ↔ NGX SDK 头版本”表，对每个 tag 检查这两个文件即可：

```bash
git clone https://github.com/NVIDIA-RTX/Streamline
cd Streamline
git log --oneline -- external/ngx-sdk
git diff v2.7.2 v2.14.16 -- external/ngx-sdk/include/nvsdk_ngx_defs.h
```

> 注意两个“版本”不是一回事：`NVSDK_NGX_VERSION_API_MACRO`（x15）是**编译期 NGX API 版本**，会通过 `NVSDK_NGX_FeatureDiscoveryInfo.SDKVersion` / NGX Init 传入；而 `sl::FeatureVersion.versionNGX` 是运行时 `nvngx_*.dll` 的**文件版本**。

<details>
<summary>其他快捷查看方式（日志 / ImGui / 文件版本）</summary>

- 非 production 构建下，`sl.dlss` 的 ImGui 面板会显示 `NGX v<ctx.ngxVersion>`（`dlssEntry.cpp`）；
- `sl.log`：可设 `SL_LOG_LEVEL=2`（或注册表 `HKLM\SOFTWARE\NVIDIA Corporation\Global\Streamline\LogLevel`）开 verbose，搜 `NGX` / `nvngx`；
- PowerShell 直接看 DLL：
  ```powershell
  (Get-Item .\nvngx_dlss.dll).VersionInfo | Format-List FileVersion,ProductVersion
  ```
- 对应关系：`sl.dlss.dll` → `nvngx_dlss.dll`，`sl.dlss_d.dll` → `nvngx_dlssd.dll`，`sl.dlss_g.dll` → `nvngx_dlssg.dll`。

</details>

## 3. 参数级映射（SL 选项 ↔ NGX 参数）

SL 插件源码本身就是映射层（`sl.dlss`、`sl.dlss_d`、`sl.deepdvc` 开源；`sl.dlss_g` 只有预编译）。公共 NGX 封装在 `source/plugins/sl.common/commonInterface.h` → `common::NGXContext`（`createFeature` / `evaluateFeature` / `releaseFeature` / `updateFeature`）。

以 `source/plugins/sl.dlss/dlssEntry.cpp` 为例，几个明确写死的对应：

- `sl::DLSSMode` → `NVSDK_NGX_Parameter_PerfQualityValue = (uint32_t)mode - 1`

| `sl::DLSSMode` | `NVSDK_NGX_PerfQuality_Value` |
|---|---|
| `eMaxPerformance` (1) | `NVSDK_NGX_PerfQuality_Value_MaxPerf` (0) |
| `eBalanced` (2) | `Balanced` (1) |
| `eMaxQuality` (3) | `MaxQuality` (2) |
| `eUltraPerformance` (4) | `UltraPerformance` (3) |
| `eUltraQuality` (5) | `UltraQuality` (4) |
| `eDLAA` (6) | `DLAA` (5) |

- `sl::DLSSPreset`（`dlaaPreset`/`qualityPreset`/`balancedPreset`/`performancePreset`/`ultraPerformancePreset`）→ `NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_{DLAA,Quality,Balanced,Performance,UltraPerformance}`；枚举数值与 `NVSDK_NGX_DLSS_Hint_Render_Preset` 一致（`eDefault=0`、J=10、K=11、L=12、M=13）。
- 结构创建标志：`colorBuffersHDR`→`NVSDK_NGX_DLSS_Feature_Flags_IsHDR`、`depthInverted`→`_DepthInverted`、`motionVectorsJittered`→`_MVJittered`、`alphaUpscalingEnabled`→`_AlphaUpscaling`、`useAutoExposure`/Exposure 纹理→`_AutoExposure`、默认 `_MVLowRes`（高分辨率 mvec 时清掉）、`sharpness>0`→`_DoSharpening`（已弃用）。
- 每帧参数：`preExposure`→`NVSDK_NGX_Parameter_DLSS_Pre_Exposure`、`exposureScale`→`..._DLSS_Exposure_Scale`、`sharpness`→`Sharpness`、`Constants.reset`→`Reset`、`mvecScale`→`MV.Scale.X/Y`、`jitterOffset`→`Jitter.Offset.X/Y`。
- 缓冲 tag：`kBufferTypeScalingInputColor`→`Color`、`kBufferTypeScalingOutputColor`→`Output`、`kBufferTypeDepth`→`Depth`、`kBufferTypeMotionVectors`→`MotionVectors`、`kBufferTypeTransparencyHint`→`TransparencyMask`、`kBufferTypeExposure`→`ExposureTexture`、`kBufferTypeBiasCurrentColorHint`→`DLSS.Input.Bias.Current.Color.Mask`、`kBufferTypeAnimatedTextureHint`→`AnimatedTextureMask`、`kBufferTypeRaytracingDistance`→`RayTracingHitDistance`、`kBufferTypeReflectionMotionVectors`→`MotionVectorsReflection`、`kBufferTypeParticleHint`→`IsParticleMask`。
- 回调：`slDLSSGetOptimalSettings` → `NVSDK_NGX_Parameter_DLSSOptimalSettingsCallback`（`OutWidth/OutHeight` → `optimalRenderWidth/Height` 等）；`slDLSSGetState` → `NVSDK_NGX_Parameter_DLSSGetStatsCallback`（`SizeInBytes` → `estimatedVRAMUsageInBytes`）；插件启动前检查 `NVSDK_NGX_Parameter_SuperSampling_Available`。

<details>
<summary>怎么系统枚举全部参数映射</summary>

NGX 侧全部 key 都在 `external/ngx-sdk/include/nvsdk_ngx_defs.h`（`NVSDK_NGX_Parameter_*` 宏）。在仓库里：

```bash
rg -n "NVSDK_NGX_" source/plugins/sl.dlss source/plugins/sl.dlss_d source/plugins/sl.deepdvc
```

就能看到每个 SL 字段实际 `Set()` 成了哪个 NGX 参数（`sl.dlss_g` 闭源，只能查它的内嵌 JSON、`slGetFeatureVersion` 或二进制）。

</details>

## 4. 要求级映射（驱动 / OS / GPU 兼容要求）

- 查询接口：`slIsFeatureSupported()` / `slGetFeatureRequirements()` → `sl::FeatureRequirements`（`driverVersionDetected/Required`、`osVersionDetected/Required`、`requiredTags`、`flags` 里的 `eVSyncOffRequired` / `eHardwareSchedulingRequired`，Vulkan 扩展等）。
- 数据来源：插件内嵌 JSON（`updateEmbeddedJSON()`）。`sl.dlss` 里先给 SL 默认值（`minDriver = 512.15`、`minGPUArchitecture = NV_GPU_ARCHITECTURE_TU100`、`minOS 10.0.0`、`needsNGX = true`），再调用 NGX 的 feature requirements 接口 `getFeatureRequirements(NVSDK_NGX_Feature_SuperSampling, info)` 用 NGX 返回的最低要求覆盖（SL 侧是 `kPFunNGXGetFeatureRequirements`）。
- NGX 对应物：`NVSDK_NGX_FeatureDiscoveryInfo`、`NVSDK_NGX_FeatureRequirement`、`NVSDK_NGX_Feature_Support_Result`（`DriverVersionUnsupported` 等），以及 `NVSDK_NGX_Parameter_<Feature>_Available` / `_NeedsUpdatedDriver` / `_MinDriverVersionMajor` / `_MinDriverVersionMinor`。
- 常见 NGX 错误码可以帮你判断兼容性：`NVSDK_NGX_Result_FAIL_OutOfDate`（驱动/feature 库太旧）、`FAIL_NotImplemented`、`FAIL_UnsupportedParameter`、`FAIL_FeatureNotSupported`；在 SL 里通常表现为 `sl::Result::eErrorNGXFailed` 或 `eErrorDriverOutOfDate`（失败原因会写进 `sl.log`）。

## 最短路径总结

- **只想查某 SL 版本配的哪版 NGX**：看该 tag 的 `external/ngx-sdk/include/nvsdk_ngx_defs.h`（API 宏 + Feature 枚举）；真正运行时版本用 `slGetFeatureVersion()`，或直接看 `nvngx_*.dll` 的 `FileVersion`。
- **想把 SL API 对照到 NGX API**：读 `source/plugins/sl.dlss/dlssEntry.cpp` 等插件源码 + `nvsdk_ngx_defs.h`，对照表即上面第 3 节。
- **想排查“为什么这个 feature 不可用”**：`slGetFeatureRequirements()` / `slIsFeatureSupported()` + `sl.log`，并与 NGX 的 `*_Available` / `*_NeedsUpdatedDriver` / `*_MinDriverVersion*` 参数、`NVSDK_NGX_Result_FAIL_*` 错误码核对。
- **相关入口**：Streamline 仓库 `https://github.com/NVIDIA-RTX/Streamline`（releases 里有 `streamline-sdk-vX.Y.Z.zip`）；NGX SDK 页面 `https://developer.nvidia.com/rtx/ngx`（SL 仓库里的 `external/ngx-sdk` 就是它当前 pin 的头文件）。

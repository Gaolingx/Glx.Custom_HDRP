# DLSS接入画面高频抖动排查

## 🧑‍💻 User

sl接入dlss-sr画面高频抖动可能是哪些原因

---
## 😀 默认助手 (7)

> 下面按 **SL = NVIDIA Streamline（`sl.interposer` / `sl.dlss`，SL 2.x）**、**DLSS-SR = `sl::kFeatureDLSS`** 来回答。字段名我按当前 main 分支的 `include/sl_dlss.h`、`sl_consts.h` 和官方 `docs/ProgrammingGuideDLSS.md` 核对过。

**一句话结论**：DLSS-SR 的“高频抖动”绝大多数不是 DLSS 模型本身，而是**喂给 DLSS 的每帧元数据（jitter / MV / depth / 矩阵 / 缩放）和“实际渲染那一帧用的值”不一致**，或 **DLSS 实际没跑 / 历史每帧被清**。另外 SL 2.x 里这些字段已经从 `sl::DLSSOptions` 挪到了 `sl::Constants`，照抄旧教程会直接失效。

---

## 0. 先按症状分类，别乱猜

| 现象 | 最可能的原因 |
|---|---|
| 整幅画面高频轻微晃动（1–2px，**相机静止也抖**） | jitter 补偿链路错：符号 / 单位 / 一帧错位 / 双重施加；或 DLSS 根本没执行但引擎还在抖相机 |
| **只在水平或只在垂直方向**抖 | jitter 的 y 符号 / NDC↔像素换算错（D3D 与 Vulkan 的 NDC y 方向、`clipToPrevClip` y 轴） |
| 静止不抖、**一动就抖** | 运动矢量：`mvecScale` 错、单位错（UV vs 像素）、用 jittered 矩阵算 MV、`cameraMotionIncluded` 设错、动态分辨率下没跟着改 |
| 边缘细碎闪烁（shimmer、爬行锯齿） | jitter 序列不对（幅度不是亚像素、步进多次、该 reset 没 reset，或**每帧都 reset** 导致历史不累积） |
| 只有 **UI / 文字 / 准星** 抖 | UI 画在 upscale 之前，被 DLSS 当场景一起处理 |
| 只有 **第一人称武器 / 天空 / 粒子 / 透明** 抖 | 这些内容用了不同的相机或投影、没写 MV、或 MV 是 NaN/Inf |
| 跳转/切场景/改分辨率后开始抖 | 没给 `sl::Constants::reset`，历史是脏的 |
| 亮度闪（flicker）而非几何抖 | `preExposure` / `exposureScale` / `colorBuffersHDR` / `useAutoExposure` 与曝光贴图 |
| 开了帧生成才抖 | 是 DLSS-G 的 HUDless / UI 合成 / MV 低分辨率问题，先关 FG 隔离 |

---

## 1. 最优先：jitter 补偿链路（占绝大多数）

官方 TROUBLESHOOTING 里这两条是原文：`mvecScale` 按 MV 单位选 `{1/W_render, 1/H_render}` 或 `{1,1}`；**“Make sure that jitter offset values are in pixel space”**。

- **单位错**：`sl::Constants::jitterOffset` 是**渲染分辨率像素单位**，范围 `[-0.5, 0.5)`。传 NDC（量级 $2j/W$，约 0.0005）→ DLSS 只补偿极小部分 → 残留每帧 ±0.5px 的抖。反过来传成像素值但引擎按 NDC 施加，则彻底错。
- **字段位置错（2.x 高发）**：`jitterOffsetX/Y`、`motionVectorScaleX/Y`、`depthInverted`、`motionVectorsJittered` 在 **SL 2.x 的 `sl::DLSSOptions` 里已经不存在**，改到 `sl::Constants::jitterOffset / mvecScale / depthInverted / motionVectorsJittered`（每帧 `slSetConstants`）。`sl::DLSSOptions` 只剩 `mode / outputWidth / outputHeight / preExposure / colorBuffersHDR / 各 preset / useAutoExposure / alphaUpscalingEnabled` 等。照旧文档写 → jitter 永远没传到 DLSS。
- **符号反**：`jitterOffset` 必须与你**实际加到投影矩阵上的偏移**一致。符号反了 = 2 倍误差，正好表现为“高频小幅抖”。注意 SL 的矩阵字段要求 “must NOT contain temporal AA jitter offset”，即：
  - 给 SL 的 `cameraViewToClip` / `clipToPrevClip` 用**无 jitter** 矩阵；
  - 渲染 color **和 depth** 用**带 jitter** 的矩阵；
  - jitter 值单独放 `jitterOffset`。
  如果矩阵里也带了 jitter、又传了 `jitterOffset` → 双重计数 → 抖。
- **一帧错位**：传给 DLSS 的 jitter 必须是**这一帧 color buffer 用的**那一个。典型：jitter 序列在渲染线程推进、`slSetConstants` 在另一个时机用下一帧的值；或 `slSetConstants` 用的 `frameToken`/`viewport` 和 `slEvaluateFeature` 不一致（官方明确要求三者一致）。
- **jitter 序列**：序列每次 **渲染帧** 只推进一次（不要在 depth pre-pass / 多 pass / 多 target 里重复推进）；幅度必须是亚像素 `Halton - 0.5`，不能直接传 `[0,1)` 的 Halton。
- **施力点错**：jitter 加在投影矩阵 = 纯 2D 平移（DLSS 的假设）。如果加在 view matrix / 相机位置 → 近处偏移比远处大（视差），DLSS 按 2D 平移补偿 → 深度相关的抖；在 VS 里做屏幕空间偏移同理。
- **同一 buffer 混合了不同相机的几何**：第一人称武器（不同 FOV）、反射相机、阴影/SSR 相机等，jitter 关系不一致 → 只有它们抖。这类内容应单独渲染、在 upscale 之后合成。
- **离轴/偏心投影**：有镜头移位、VR 单眼、tiled 渲染时，`sl::Constants::cameraPinholeOffset` 要填，否则 DLSS 对 jitter 方向/位置的假设会偏。

**10 秒验证法**：把 jitter 故意放大到 ±2px 再看。
- 画面晃动幅度 ≈ 4px（2×）→ 符号反或双重施加；
- 晃动幅度 ≈ 2px（等于 jitter 本身）→ **DLSS 根本没在补偿**（没执行 / fallback / constants 没生效）；
- 变清晰不晃 → jitter 链路是对的。

---

## 2. 运动矢量 / 深度 / `sl::Constants` 细节

<details>
<summary><b>展开：MV、深度、Boolean 字段、结构体版本（问题第二大来源）</b></summary>

**Motion Vectors**
- `mvecScale`：像素空间 MV → `{1/renderW, 1/renderH}`；已是 `[-1,1]` 归一化 → `{1,1}`。常见错：用了 **output** 分辨率；UV 空间 MV 给了 `{1,1}`；像素 MV 给了 `{1,1}`。
- MV 方向约定是“当前像素 → 它在上帧的位置”，y 向下（D3D 屏幕空间）。y 翻转 = 反向重投影，移动时高频抖。
- MV 必须用**无 jitter** 矩阵算：`clipToPrevClip = clipToView * viewToViewPrev * viewToClipPrev`（`sl_matrix_helpers.h` 有 `calcCameraToPrevCamera` 可用，且规避了 fp32 精度问题）。若 MV 里已含 jitter 差量 → 设 `motionVectorsJittered = eTrue`，否则设 `eFalse`；设错在**静态画面**也会抖。
- `cameraMotionIncluded`：MV 只含物体运动（velocity pass 不含相机）→ `eFalse`，SL 用 `clipToPrevClip` 补；已含相机运动 → `eTrue`。
- 天空/背景/被裁剪三角形写 **NaN / Inf / 超大值** → 污染历史 → 局部或整屏高频噪点。用 `motionVectorsInvalidValue` 标无效值并 clamp。
- MV buffer 必须是 **render 分辨率**（`MVLowRes` 由 tag 的 size/extent 自动判定）；格式用 `R16G16_FLOAT`（或 32F），不要用 unorm 量化，否则静态相机会出现 1/65535 级别的跳变。
- `motionVectorsDilated` / `motionVectors3D` 设错同样会抖。
- 动态分辨率：分辨率一变，`mvecScale`、jitter 幅度、`Extent` 都得跟着变，并考虑 `reset`。

**Depth**
- `depthInverted`：reverse-Z → `eTrue`，否则 `eFalse`。设错 → 深度关系全乱，边缘重影/闪。
- 必须是**渲染 color 的那一张**、同分辨率、同 jittered 投影；不要拿 SSR/阴影用的低精深度。强依赖 depth 的 tag 要用和 color 一致的 `Extent`。

**`sl::Constants` 全必填，注意 `Boolean` 的坑**
- enum 是 `eFalse=0 / eTrue=1 / eInvalid=2`。`sl::Constants c;` 默认构造是 `eInvalid`；`sl::Constants c = {};` 则全变 `eFalse`。`depthInverted / cameraMotionIncluded / reset / motionVectorsJittered / orthographicProjection` 留 `eInvalid` 会走失败或错误分支 → 抖。
- `orthographicProjection = eTrue` 用于正交相机（2D / UI 相机），漏设 → 重投影全错。
- 矩阵 **row-major**，且 `clipToCameraView` 是 `cameraViewToClip` 的逆；`prevClipToClip` 是 `clipToPrevClip` 的逆。
- `cameraNear/Far/FOV/AspectRatio/Pos/Up/Right/Fwd` 在 `cameraMotionIncluded = eFalse`、以及 DLSS-G 时会被用到，别留 `INVALID_FLOAT`。
- `slSetConstants` 要**每帧、尽早**、同一个 `frameToken` + `viewport`；多线程下如果 constants 存成单份全局变量被多帧覆盖 → 偶发 jitter 帧。
- **结构体版本一致性**：`sl::Constants` 是 `kStructVersion2`。`include/` 头文件、`sl.interposer.dll`、`sl.dlss.dll`、`nvngx_dlss.dll` 必须来自**同一次 release**；版本错位时新/旧字段会被忽略或报错，表现就是常量“没生效”。可用 `slGetFeatureVersion` 打印核对。

**`reset`：两头都会出问题**
- 传送/切镜头/过场/改分辨率/改 `DLSSMode`/切 preset/丢帧后 → 必须 `reset = eTrue` 一次，否则 ghost。
- **每帧都 `eTrue`** → 历史永不累积 → 画面像没 TAA，边缘高频 shimmer，用户也会描述成“抖”。

</details>

---

## 3. 其余常见来源

<details>
<summary><b>展开：DLSS 是否真执行、资源状态/同步、TAA/UI、版本与 OTA、多视口</b></summary>

- **DLSS 没真正执行（但引擎还在 jitter）**：`slInit` 必须在 DXGI/D3D12 调用之前；`slSetD3DDevice` 在 device 创建后；`slIsFeatureSupported(sl::kFeatureDLSS, adapterInfo)` 和 `slGetFeatureRequirements` 要查（`eVSyncOffRequired`、`eHardwareSchedulingRequired`、`maxNumViewports`、`requiredTags`）；swapchain 必须经 interposer 创建（手动 hook 模式要自己接）；**`slEvaluateFeature` 的返回值必须检查**，失败就 fallback 但仍施加 jitter → 整屏抖。
- **tag 错/生命周期错**：`kBufferTypeScalingInputColor`（**带 jitter 的原始渲染**）、`kBufferTypeScalingOutputColor`、`kBufferTypeDepth`、`kBufferTypeMotionVectors`，可选 `kBufferTypeExposure`。`ResourceLifecycle::eOnlyValidNow` 的资源在 evaluate 前被复用/改写 = 读到下一帧数据 → 典型的“每帧交替”抖；多帧 in-flight 时要特别小心。`sl::Resource::state`（D3D12）是 mandatory 且必须对。
- **状态恢复**：默认 `eDisableCLStateTracking` 开启，`slEvaluateFeature` 之后 **host 必须恢复 command list state**，否则后面 UI/post 的 pipeline state 被污染 → 看起来像 UI/后处理在抖。
- **资源状态由 SL 管理**（文档：tagged 资源无需手动 transition），但**不要 in-place**：输入/输出颜色 buffer 不能是同一块。
- **TAA 叠加**：引擎自带 TAA/TSR 没关、或 TAAU 先做了一次上采样再给 DLSS → jitter 打架 + 双重上采样。
- **UI**：必须在 DLSS 之后合成；或在用 DLSS-G 时正确提供 `kBufferTypeHUDLessColor` / `kBufferTypeUIColorAndAlpha`（alpha 精度不能是 R10G10B10A2）。
- **多视口/立体**：`sl::ViewportHandle` 每个 view 唯一；`slSetTag` / `slSetConstants` / `slDLSSSetOptions` / `slEvaluateFeature` 用的 `viewport` 与 `frameToken` 必须完全一致；`slDLSSSetOptions` 非线程安全。
- **版本 / OTA / preset**：`eAllowOTA` + `eLoadDownloadedPlugins` 会下载新模型/新 preset，`ePresetJ` 官方注明“less ghosting 但 more flickering”，默认会切 K/L/M。如果“以前不抖最近开始抖”，先看是否 OTA/驱动换了预设，可临时强制 `ePresetK` 对比。
- **Vulkan 专项**：NDC y 方向、depth `[0,1]`、`SubresourceRange`、imageLayout、`slSetVulkanInfo`；直接套 D3D 的 MV 约定会出现“只上下抖”。
- **时序**：SL 可能在内部异步计算队列上执行 DLSS；与前后 pass 的 fence/sync、`eOnlyValidNow` 复用、半帧率/帧重复渲染都会表现为高频跳动。

</details>

---

## 4. 建议的排查顺序（10 分钟内能定位到类别）

1. **`dlssOptions.mode = eOff`** 走正常 upscale 对比：不抖 → 问题在 DLSS 链路内；还抖 → 先查引擎自身的相机/时间步长。
2. **冻结相机**（暂停、相机不动）：还抖 → jitter / 帧序 / MV 含 jitter；不抖 → MV 类。
3. **jitter 置 0**（投影也不加）：画面安稳只是边缘变糙 → jitter 链路；仍晃 → 帧序 / 异步竞争 / MV 无效值。
4. **放大 jitter 到 ±2px**（见上面验证法），一眼区分“符号反 / 没补偿 / 正常”。
5. **逐帧打日志**：`frameIndex`、实际施加的 `(jx, jy)`、传给 SL 的 `jitterOffset`、`mvecScale`、render 尺寸、`reset` 值，逐帧 diff 找延迟/重复。
6. **看 SL 实际收到的 buffer**：打开 SL 自带的 **ImGui 调试插件**（`sl::kFeatureImGui` / `kFeatureImGUI = 9999`）实时看 color/depth/MV/constants；同时 `SL_LOG_LEVEL=2`、`SL_LOG_PATH`、`SL_ENABLE_CONSOLE_LOGGING=1` 看 `sl.log` 里有没有 error/validation。
7. **把 MV 直接可视化**：静止相机应接近 0；若等于 jitter 差量 → MV 含 jitter → 改 `motionVectorsJittered` 或用无 jitter 矩阵重算。
8. 最后才用 **RenderDoc / Nsight Graphics** 抓帧核对 DLSS 的输入与输出（因为 SL 内部有状态管理，抓帧时注意它的资源）。

---

## 5. 正确的每帧调用顺序（伪代码，签名以你手上版本的 `include/` 为准）

```cpp
// ---- 每帧 ----
sl::FrameToken* token = nullptr;
slGetNewFrameToken(token, &frameIndex);                 // 每帧一个新 token
const sl::ViewportHandle vp(kViewportId);               // 每个 view 唯一

// 1) 亚像素 jitter：像素单位，[-0.5, 0.5)
const float jx = Halton(2, frameIndex) - 0.5f;
const float jy = Halton(3, frameIndex) - 0.5f;

// 2) 渲染用带 jitter 投影；给 SL 的矩阵不带 jitter
Mat4 projNoJitter = makeProjection(...);
Mat4 projJitter   = projNoJitter;
projJitter(2,0) += 2.0f * jx / renderW;                 // 行/列/符号按你的矩阵约定，且必须与 jitterOffset 一致
projJitter(2,1) += 2.0f * jy / renderH;

// 3) color / depth 用 projJitter 渲染；MV 用无 jitter 矩阵算（clipToPrevClip）

// 4) tag：frameToken + viewport 与后面 evaluate 完全一致
sl::ResourceTag tags[] = {
  {&colorIn,  sl::kBufferTypeScalingInputColor,  sl::ResourceLifecycle::eOnlyValidNow,     &extent},
  {&colorOut, sl::kBufferTypeScalingOutputColor, sl::ResourceLifecycle::eOnlyValidNow,     &extent},
  {&depth,    sl::kBufferTypeDepth,              sl::ResourceLifecycle::eValidUntilPresent, &fullExtent},
  {&mvec,     sl::kBufferTypeMotionVectors,      sl::ResourceLifecycle::eOnlyValidNow,     &fullExtent},
};
slSetTagForFrame(*token, vp, tags, _countof(tags), cmdList);   // 老版本为 slSetTag(vp, ...)

// 5) 每帧 constants：全部必填，Boolean 不要留 eInvalid / 不要被 memset 成 eFalse
sl::Constants c = {};                                   // 注意值初始化语义
c.cameraViewToClip  = toSl(projNoJitter);               // 不含 jitter，row-major
c.clipToCameraView  = toSl(inverse(projNoJitter));
c.clipToPrevClip    = clipToPrevClipNoJitter;           // 见 sl_matrix_helpers.h::calcCameraToPrevCamera
c.prevClipToClip    = toSl(inverse(clipToPrevClipNoJitter));
c.jitterOffset      = { jx, jy };                       // ★ 像素单位
c.mvecScale         = { 1.0f / renderW, 1.0f / renderH }; // 像素空间 MV；UV 空间则是 {1,1}
c.depthInverted     = reversedZ ? sl::Boolean::eTrue : sl::Boolean::eFalse;
c.cameraMotionIncluded  = sl::Boolean::eTrue;           // 视你的 MV 而定
c.motionVectorsJittered = sl::Boolean::eFalse;          // MV 用无 jitter 矩阵算 → false
c.reset             = needReset ? sl::Boolean::eTrue : sl::Boolean::eFalse; // 切镜头/改分辨率那一帧为 true
slSetConstants(c, *token, vp);

// 6) options：这里没有 jitterOffset / mvecScale / depthInverted（SL 2.x）
sl::DLSSOptions o{};
o.mode = sl::DLSSMode::eMaxQuality;
o.outputWidth = outW; o.outputHeight = outH;
o.colorBuffersHDR = hdr ? sl::Boolean::eTrue : sl::Boolean::eFalse;
slDLSSSetOptions(vp, o);

// 7) 执行并检查返回值：失败 = 没补偿但 jitter 还在 → 整屏抖
const sl::BaseStructure* in[] = { &vp };
if (SL_FAILED(res, slEvaluateFeature(sl::kFeatureDLSS, *token, in, 1, cmdList))) { /* 必须 fallback */ }

// 8) 恢复 command list state；9) 再做 UI 合成
```

---

**如果只记 5 条**：① `jitterOffset` 是**像素单位**且在 `sl::Constants` 不在 `DLSSOptions`；② 给 SL 的矩阵无 jitter、渲染用 jittered 投影、两者 jitter 数值必须同帧同值且符号对；③ `mvecScale` 要和 MV 的单位匹配（render 分辨率，不是 output）；④ MV 用无 jitter 矩阵算、`motionVectorsJittered` 设对、别写 NaN；⑤ `reset` 该设时设、不该设时别每帧设，且 `slEvaluateFeature` 返回值必须检查。

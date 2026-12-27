# B3 DoF 与独立 UI 顺序 active RR 正例（2026-12-27）

**判定：Hard Gate 2 / T10 的受控 Editor active RR 切片 PASS（强制 DoF 在 RR 后、独立 UI 不进 RR 输入/DoF 读回、最终输出保持 640×360）。** 本次补齐“DoF + 独立 UI 的 active RR 正例与 UI 不入输入”缺口；B3 总体仍 **NOT PASSED**（R5b/D10 item 8、B2 item 2/3 冻结 FAIL 由开发版 SDK 水印造成，见 [RootCause-Watermark.md](RootCause-Watermark.md)）。未修改冻结阈值/ROI/水印/原始画面，未改生产 RR 接线；新增 `-glxRRDofUi` 分支只属于验证驱动夹具。

## 会话与证据

- 证据目录 `E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/`（[Command.txt](file:///E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/Command.txt)、[Env.txt](file:///E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/Env.txt)、[B2Capture.xml](file:///E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/B2Capture.xml)、[Control.xml](file:///E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/Control.xml)、[SdkStop.xml](file:///E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/SdkStop.xml)、[FirstRR.xml](file:///E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/FirstRR.xml)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/Evidence.sha256) 53/53 校验一致、[Protected.before.sha256](file:///E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/Protected.before.sha256) / [Protected.after.sha256](file:///E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5/Protected.after.sha256)）。
- 运行参数：`-force-d3d12 -force-d3d12-debug -glxRRLocalEditorHost -glxRRLiveEvaluation -glxRRB2Capture -glxRRDofUi -glxRRReleaseInfoQueueProbe -executeMethod GlxRREditorHostControl.Start`。
- 会话 `0b57d6a7d68b4a739d8d5c7340874500`，`67` 相机帧 / `2` 真实 RR evaluate（`2/2 Success`、`0 fallback`；static Noisy/Classic lane 各 0 evaluate，static RR lane 2 evaluate；moving 段为累计计数占位、无采集样本）；预算 1 会话 / 67 ≤ 2100 帧 / 2 ≤ 700 evaluate。
- 执行窗口：3 个 InfoQueue 窗口（allocation ticket 3/4 与 retirement ticket 5）全部 `observedCorruption=0 observedError=0 observed708=0`，`Editor.log` 无 `Error 527` / `severity=Error`；RELEASE ticket 5 lastWork 214 → target 261 / completed 262 精确 ACK；首票 `submittedReset=true`、第二票 `false`，固定曝光 `0.208333328`。
- 退出：SDK shutdown `0`（target 267 / completed 269）、Present restore `0`、`unloadResult=1`（`nvngx_dlssd.dll` 仍驻留，已知 PARTIAL 延后项）；`Control.xml` 的 `Incomplete` 仅记录该已知卸载错误。受保护文件 `Protected.before == Protected.after`（6/6）。

## 受控 DoF + 独立 UI 夹具

- DoF：主相机帧设置启用 `DepthOfField`，Volume 使用 `Manual` 对焦，`focusDistance=0.45`、`nearFocusStart=0`、`nearFocusEnd=0.225`、`farFocusStart=0.5`、`farFocusEnd=0.9`；场景前方放置两块 4×4 黑色立方体探针板（`HDRP/Unlit` opaque，layer 0），近板深度 `0.45`（`nearProbeRect=352,36,498,136`），远板深度 `1.35`（`farProbeRect=352,209,498,309`，超过 `farFocusEnd`）。
- 独立 UI：独立正交相机（layer 30，`cullingMask=1<<30`、`volumeLayerMask=0`、`clearColorMode=Color`、背景 `0,0,0,0`、关闭 Postprocess/DoF/Tonemapping/Antialiasing 等帧设置）渲染到独立 `640×360 RGBA8_SRGB` UI 目标；其上 `ScreenSpaceCamera` Canvas 含一个 96×64 品红 Image（`uiRect=24,24,96,64`，对应 raw 坐标 `x=24..119, y=272..335`）。UI 相机目标不进入主相机或 RR 输入，随后以 `AlphaOverAfterDof` 在最终合成阶段 alpha-over 到主相机输出（`uiComposite` 回执），对应 HDRP RR/DoF 后独立 UI 合成顺序。
- 之前失败尝试 `-1..-4` 保留但不计 PASS：`-1` 无 DoF/UI 探针且场景过曝；`-2/-3` 直接把 UI 相机以 `clearColorMode=None` 渲染到主目标，HDRP 会在 UI 相机渲染时重建/覆盖无 DoF 整帧（`uiOutside≈9,496`，远板由模糊变清晰）；`-4` 禁用场景 Renderer 仍被无清空内部缓冲覆盖，证明必须走独立 UI 目标 + 后置合成。`-5` 修正后正式证据。

## 顺序断言与实测结果（§5 同口径）

- **DoF 在 RR 之后（同帧 RR 输出 → DoF）**：对 RR lane admission 52/53 的 `execution/<admission>/PostChainInput.rgba16f`（RR 输出、post/DoF 前，640×360 RGBA16F）与 `dofui/static/RR/00N-PreUi.raw`（DoF 后、UI 合成前，640×360 RGBA8）作同一 Reinhard+gamma 归一化梯度度量：

| admission | PostChainInput near | PostChainInput far | PreUi near | PreUi far | nearKeep | farKeep | PreUi far/near |
|---|---|---|---|---|---|---|---|
| 52 | 0.075561 | 0.079445 | 0.072861 | 0.023313 | 0.9643 | 0.2934 | 0.3200 |
| 53 | 0.076576 | 0.080258 | 0.073803 | 0.024939 | 0.9638 | 0.3107 | 0.3379 |

  RR 输出前近/远板都清晰（far/near 1.051 / 1.048）；DoF 后近板保持清晰（nearKeep 0.964 / 0.964），远板清晰度降到 0.293 / 0.311（far/near 0.320 / 0.338），证明 DoF 作用于 RR 输出之后且对焦选择符合夹具。Noisy/Classic lane 的 `PreUi` 也呈现近板清晰、远板模糊（DoF 对三路同样生效）。
- **UI 不进 RR 输入 / DoF 读回**：RL admission 52/53 的五个 `execution/<admission>/{BeforeNative,Fallback,NativeOutput,BeforePost,PostChainInput}.rgba16f` 全部为 640×360×8 = 1,843,200 bytes，全帧品红像素（UI 标记色）计数均为 `0`；`captures/static/{noisy,classic,rr}/00N-LDR.raw` 与对应 `PreUi.raw` 逐字节相同且品红像素为 `0`，证明最终采集帧是 UI 合成前的有效 RR+DoF 画面。
- **独立 UI 仅在最终合成进入**：6 个 `dofUiSample`（三路各 2 帧）均 `dofActive=true`、`uiChanged=6144`、`uiInside=6144`、`uiOutside=0`、`uiMinX=24 uiMinY=272 uiMaxX=119 uiMaxY=335`、`uiDisabledSceneRenderers=249`、`mainCameraEnabled=false`；独立复算 `PreUi.raw` vs `PostUi.raw` 逐字节差仅 96×64 品红框，框外 0 字节变化；`UiOverlay.raw` alpha 非零像素恰为 6,144 且全为 255、bbox 精确匹配 UI 框；`PostUi.raw` 品红框内 6,144 像素全为品红，`PreUi.raw` 全帧 0 品红。
- **输出分辨率**：主相机目标、`PreUi/PostUi`、独立 UI 目标、`PostChainInput` 与采集帧均为 `640×360`（与 B2/当前相机固定输入尺寸一致，无 DRS/尺寸漂移）。

## 离线审计

- 脚本：[Verify-DofUi.py](Verify-DofUi.py)（stdlib-only，只读证据目录，不修改冻结 `Measure-CVal01.py` 或 `Audit-RRRunBudget.py`）。
- 命令：`python validation/B3/Verify-DofUi.py --evidence E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5 --json validation/B3/DofUiAudit.json --txt validation/B3/DofUiAudit.txt`
- 结果：**124/124 检查通过，`verdict=PASS`**；产出 [DofUiAudit.json](DofUiAudit.json) / [DofUiAudit.txt](DofUiAudit.txt)。

## 范围与未覆盖

- 本结果是受控 Editor 探针的 active RR 正例：验证“RR 后 DoF、独立 UI 不进入 RR 输入、最终输出分辨率保持”；不改变 B2/R5b 冻结画质/曝光判定，也不替代正式 B2 三路或 Player 定量。
- 生产 Game View 的 HDRP UI overlay 路径未在本切片内改动；本受控切片使用独立 UI 目标 + 最终 alpha-over（等价 HDRP FinalPass 在 RR/DoF 后合成 UI 的顺序断言），原 HDRP/RR 生产接线保持不变。
- 剩余 B3 缺口（active RR cut/resize/重建、SR↔RR 互斥、真实 evaluate 失败 fallback/latch、SSS/通用 Forward 同链、T11 Player 定量、T12 全口径）见 [Summary.md](Summary.md)。

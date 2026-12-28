# 新宿主 P1 配置矩阵、受控资产 Player 与 Debug EditorWindow 实跑

日期：2026-12-28；范围：本机 Windows D3D12 RTX，仅本机开发验收，不代表厂商支持、Release 发布/再分发许可或历史 B2/B3 定量改判。原始证据根：`E:/DLSSRR-Evidence/NewHostP1/`；受控资产 Player 构建输出：`E:/DLSSRR-Evidence/Build/NewHostP1Player/Controlled01/`；驱动留档：`E:/DLSSRR-Evidence/NewHostP1/Drivers/`。

环境：Unity `2022.3.62f1`，RTX 5060 Ti（driver `32.0.15.9597`），D3D12；场景 `Assets/Art/ClassicSponza/Scenes/Sponza_2.unity`。

## 本轮改动与外部工程

- 主线仓库本轮**无代码 bug fix**：P1 所有用例在外部工程副本 `E:/DLSSRR-Evidence/NewHostP1/Project` 实跑通过，未发现需要回移的宿主缺陷；主线仅新增本证据文档并同步入口文档。
- `Assets/Plugins/Glx.DLSSRR/Editor/P1ConfigDriver.cs`（仅外部工程，firstpass Editor 程序集）：通过 `SerializedObject(asset).FindProperty("m_RenderPipelineSettings")` 修改 `allowDLSSRayReconstruction` / `allowDLSSRRPresent` / `dlssRRRenderScale` / `dlssRRPreset`（与 HDRP Inspector 绑定的序列化属性一致），`SetDirty` + `SaveAssets` 后进入 Play Mode 验证自动启动、真实 evaluate、可见帧与停止清理，退出时恢复原值；`reject` 模式在 Play Mode 内确认宿主永不启动。SHA-256 `074d3f07679e3834927aa44dbc3b2d2b060ddace520a63e4c2ebe28e435e807d`。
- `Assets/Plugins/Glx.DLSSRR/Editor/P1DebugWindowDriver.cs`（仅外部工程）：打开真实 `DlssRRDebugWindow` 窗口驱动 Run/Stop、Apply Display、非法尺寸、窗口关闭/重开、Play Mode 解耦与二次 Run，退出恢复 EditorPrefs/活动管线。SHA-256 `bd8e25e913dfc21e9a1467fc8a4e14595fcf31a8f4bc13179115775fde1713f9`。
- 受控管线资产：主线既有 `Assets/Plugins/Glx.DLSSRR/Config/SponzaRREnabledPipeline.asset`（GUID `7b6c5d4e3f2a4190b8c7d6e5f4a3b2c1`，SHA-256 `a4b4740c96d82a6e40f597729f4d56a68cb46ffcd7ee42563146ed4de8979bf2`；`allowDLSSRayReconstruction=1`、`allowDLSSRRPresent=1`、`dlssRRRenderScale=0.6666667`、`dlssRRPreset=Default`）。外部工程构建前将 `ProjectSettings/QualitySettings.asset` 的 Very High/Ultra `customRenderPipeline` 与 `GraphicsSettings.asset` 的 `m_CustomRenderPipeline` 从本地 `HDRP High Fidelity`（GUID `420ac17848b2c144191d8517fe57928d`）/`HRenderPipelineAsset`（GUID `2c66963e191b00a4d9c2521f0a3688ba`）切换为该受控资产（原文件备份于 `Evidence/ControlledPlayerBuild01/QualitySettings.original.asset`、`GraphicsSettings.original.asset`），构建完成后已恢复外部工程原配置与资产主本一致。该方式不依赖本地工作区未提交的 `HDRP High Fidelity` RR 字段。

## Editor：Pipeline 配置矩阵实测（真实 SDK + 可见帧）

全部在外部工程以 `-force-d3d12 -executeMethod Glx.P1Acceptance.P1ConfigDriver.Start` 图形 Editor 运行，OffscreenPreview 1920×1080；`start` 模式等待 `Active && SuccessfulFrames>=4 && VisibleProofVerified` 后经 `RequestStop()` 停止并校验 applied quality/preset/输入/输出与清理状态；`reject` 模式确认宿主未启动。

| 用例 | 资产/CLI 配置 | 实际生效与结果 | P1Result.xml SHA-256 |
|---|---|---|---|
| 固定 0.75 + preset E | asset `allowRR=1, allowPresent=1, scale=0.75, preset=E` | `Quality/E`，实际输入 1440×810（optimal 1280×720）；4 frames / eval 6 / Success / sdkResult 0 / visibleProof true；stop 0、Present restore 0、host reset 0、unload 1；exit 0 **Pass** | `4e78a0af5ebeda7527f3796c59d4a443504fb5a33efeef910adb78de4879a53c` |
| `scale=0`（optimal）+ preset Default | asset `scale=0, preset=Default` | `Quality/Default`，实际输入 1280×720（=optimal）；4 frames / eval 6 / Success / visibleProof true；清理全 0；exit 0 **Pass** | `4685b0295e52c65cbf1d0825ac0e4fbea77a72556ec7ac91f9ba6f103e66ffeb` |
| `scale=0`（optimal）+ preset D | asset `scale=0, preset=D` | `Quality/D`，实际输入 1280×720（=optimal）；4 frames / eval 6 / Success / visibleProof true；清理全 0；exit 0 **Pass** | `9d5c3212b009c111e81e451555fe53d85163fb4350a138e680a5ceecfacad774` |
| 固定 0.5 + preset F | asset `scale=0.5, preset=F` | `Performance/F`（0.5 落入 `QualityForScale` 的 Performance 档），实际输入 960×540；4 frames / eval 6 / Success / visibleProof true；清理全 0；exit 0 **Pass** | `4f00d4406ca25b7b018817fd69c5bd62a6c3b4751af9d07c9c08ba9ace344bc9` |
| `allowDLSSRRPresent=false` 拒绝 | asset `allowRR=1, allowPresent=0` | Play Mode 内宿主保持 `Idle`、`Active=false`、`HostLogDirectory=null`、0 frames / 0 evaluate、`NotSubmitted`；Editor.log 第 477 行 `Active HDRP pipeline asset does not allow DLSS Ray Reconstruction and Present; falling back to Classic.`；exit 0 **Pass** | `5f90fdd0e69a140996942e1b6d97d5c45dd60b9d3190ec90c1acd86751bb5334` |
| CLI 锁定优先于资产 | asset `scale=0.5, preset=F` + CLI `-glxRRQuality=Quality -glxRRPreset=D` | 实际生效 `Quality/D`、固定输入 960×540（Editor.log 第 490 行 `input=960x540 ... optimal=1280x720 quality=Quality preset=D`）；4 frames / eval 6 / Success / visibleProof true；清理全 0；exit 0 **Pass** | `f9b00e95181e2aff70a0fac4e8e377180aedb87a41fab7f54ca60464fccb2432` |
| CLI `-glxRRMode=Off` 拒绝 | asset RR 开 + CLI `-glxRRMode=Off` | 宿主未启动（同 reject 断言、0 frames / 0 evaluate）；Editor.log 第 543/554/565 行 `Editor RR host not started: RR is not requested (a CLI mode lock or runtime override may block it).`；exit 0 **Pass** | `aa2f6423269c77e3a4f01cd2c96d4dabf0ca7f308839f10a1230ad9fe058ed97` |

说明：`Config-Fixed075-PresetE-Offscreen/`（驱动编译失败）与 `Config-PresetF-Fixed05/`（驱动期望 quality 误填为 `Quality`，宿主实际按阈值输出 `Performance`，4 frames / eval 6 / Success / visibleProof true）仅留档，不计入结果；均已由上述目录重跑封存。Inspector 控件路径由上表 `SerializedObject` 序列化属性修改 + `SaveAssets` 自动生效证明，无需任何菜单开关。

## Editor：独立 Debug EditorWindow 实跑

`DebugWindow01/DebugWindow.xml`（SHA-256 `5bb24a13d4e3eadbd93f543088606d434d269b44a0350222c9d80f5f66622c74`）`result="Pass"`；驱动打开真实 `DlssRRDebugWindow`（`title="GLX DLSS-RR Debug"`, `shown="true"`），起始态 `pipelineAllowsRR=true`、`follow=true`、`hostDisplay=GameView`、`hostOutput=1920x1080`、`active=false`、`state=Idle`。Editor.log SHA-256 `22c2ba6bbf34e57a1954501cbbe8a2d3bce020dabae651c92442af59a484c77e`。

| 步骤 | 关键观测 |
|---|---|
| Edit Mode 点 Run（`RunFromDebugWindow()`） | 自动进入 Play Mode（`isPlaying=true`）；GameView 1920×1080，optimal 输入 1280×720，`Quality/Default`，4 frames / eval 6 / Success / sdkResult 0，`visibleProofVerified=true`，`previewTexture=false` |
| Apply Display → OffscreenPreview 1280×720 | 驱动置窗口字段并调用私有 `ApplyDisplay()`（模拟 UI Apply 按钮）；宿主自动停止并新建日志目录，`Editor RR host display settings changed`；OffscreenPreview 1280×720，输入 854×480，4 frames / eval 6 / Success，`visibleProofVerified=true`，`previewTexture=true` |
| 非法奇数尺寸 1279 | 窗口提示 `Output width and height must be even.`，`hostLogUnchanged=true`（未重启、未打断在跑宿主） |
| 关闭窗口后宿主继续 | 关闭真实窗口后宿主仍 `Active/Running`、同一日志目录、frames 4→11、eval 6→13、`visibleProofVerified=true`、`isPlaying=true` |
| 重开窗口 | 窗口重开后 `Active=true`、`state=Running` |
| Stop（Play Mode 内） | `RequestStop()`（窗口 Stop 路径）后宿主 `Completed=true`、`Active=false`、`State=Stopped`；`isPlaying=true`（未退出 Play Mode）；13 frames / eval 15，`releaseSubmitted=true`，`sdkStopStatus=0`、`unload=1`、`presentRestoreStatus=0`、`hostResetStatus=0` |
| Stop 后等待 2 秒 | `isPlaying=true`、`Active=false`、`State=Stopped`，无自动重启（与 Play Mode 解耦） |
| Play Mode 内再次 Run | `RunFromDebugWindow()` 新建日志目录并启动：OffscreenPreview 1280×720、输入 854×480、4 frames / eval 6 / Success / visibleProof true / `previewTexture=true` |
| 最终 Stop | `Active=false`、`State=Stopped`、`isPlaying=true`，`sdkStopStatus=0`、`unload=1`、`presentRestoreStatus=0`、`hostResetStatus=0`，`result=Pass` |

Editor.log 中的堆栈文本为 `Debug.Log` 正常输出（非异常）；另有 Unity 内部 Android ADB 扫描产生的 `Attempted to call .Dispose on an already disposed CancellationTokenSource` 提示，与本插件无关。

## Player：受控管线资产、非 Development 构建与无 RR 参数运行

- 构建命令：`-batchmode -quit -projectPath E:/DLSSRR-Evidence/NewHostP1/Project -executeMethod Glx.DLSSRR.Editor.GlxDLSSRRWindowsPlayerBuild.BuildBatch`，`DLSSRR_BUILD_CONFIG=Release`，`DLSSRR_BUILD_DIR=E:/DLSSRR-Evidence/Build/NewHostP1Player/Controlled01`。构建日志 `ControlledPlayerBuild01/Build.log`（SHA-256 `56171035e6135aa7ff1a3067b070a434808e46c56ccb68d6d7263d6524528250`）第 337 行 `DLSS-RR Windows Player: None, ...`、第 10325 行 `Build Finished, Result: Success.`、第 10339 行 `DLSS-RR Windows Player build result: Succeeded`；输出 310 MB，`GlxDLSSRR_Data/boot.config`（SHA-256 `df50c25e828b070145ff4be7af3f11dec2d255b82f701b882e557ba0fba668dd`）无 development 标记；`GlxDLSSRR_Data/globalgamemanagers.assets`（SHA-256 `5e37e3b0d215bd54fb7016f14fde8c1162b392a16aa328f941324012ac07de75`）可检索到 `SponzaRREnabledPipeline`，不可检索到 `HDRP High Fidelity`。`GlxDLSSRR.exe` SHA-256 `0b62e9914456f6315d2d5799314c3cdcd398bd59f15ea24662c41a356a4e8669`（与 P0 相同引导 stub 哈希）。
- 活动资产独立验证：SL 日志 `Created DLSSDContext feature (427,320)(optimal) -> (640,480) for viewport 1`（Run 01 `sl.log` 第 1215 行），对应受控资产 `renderScale=0.6666667`、preset Default；Player 默认 640×480 输出窗口（P0 同样为 640×480）。
- 运行方式：直接启动 `GlxDLSSRR.exe`，无任何 `-glxRR*`/`-glxRRMode` 参数，仅传标准 Unity `-logFile` 用于取证；首帧交付后约 25 秒发送 `CloseMainWindow` 触发正常退出流程（`RunPlayer.ps1` 位于各运行证据目录）。

| 轮次 | 关键结果 |
|---|---|
| Run 01（`ControlledPlayerRun01/`） | `Player RR host starting from pipeline configuration.`；registered viewport=9026 ticket=1 target=172 completed=173；first frame `frame=10 target=175 boundary=175 preExposure=0.00292123 reset=True`；`release/retirement verified: lastWork=1280 target=1281 completed=1281`；`Present restored and native host reset.`；`host stopped (application quit) after 551 successful RR frame(s)`；进程退出码 0 |
| Run 02（重复启动，`ControlledPlayerRun02/`） | registered viewport=9026 ticket=1 target=173 completed=173；first frame `frame=11 target=176 boundary=176 preExposure=0.00292123 reset=True`；retirement `lastWork=2480 target=2481 completed=2481`；Present restored；`after 1150 successful RR frame(s)`；退出码 0 |
| CLI Off 拒绝（`ControlledPlayerCliOff01/`） | 仅额外传 `-glxRRMode=Off`；`PlayerCliOff.log` 第 25 行 `[Glx.DLSSRR] Player RR host not started: the runtime service did not request RayReconstruction.`；退出码 0 |

Present 路由证据（`Dxgi.csv` / `sl.log`）：Run 01 640×480 交换链 `Present1` begin/end 687 对、`common-before`/`common-after` 各 563、`Streamline sdk-open`/`sdk-close` 各 1，Present 行 `callHr` 全 0（`descHr`/`countHr` 非零仅出现在 sdk-open/sdk-close 元数据行 `80004005`，与 P0 一致）；Run 02 begin/end 1286 对、common 各 1162、sdk-open/close 各 1、`callHr` 全 0。两次 `sl.log` 均记录 `Releasing DLSSDContext` 与 shutdown 延迟销毁资源清空。SDK 卸载仍报告 `unload result: 1`（`nvngx_dlssd.dll` 驻留），属既有已知残留，不计干净卸载。

关键哈希：`PlayerRun01.log` `d9c4de1eebd1539517ea6b4f8d3f957a4f50af05a58e4fa017b99720e1b70763`；`ControlledPlayerRun01/hostlogs/Dxgi.csv` `5c00f137630dcccaa29e6b188ba1e37c25b3bdbdbb974016199fe5e0962f9aef`；`ControlledPlayerRun01/hostlogs/sl.log` `e64f7da432c5c25f800032e07ad01dd6eeb716ab915b4d4df28958819af67e55`；`PlayerRun02.log` `f14c49fb509eba9d7d5f1ee214f42c6d575b88c803f8e2d0d88e07edf76cfd4f`；`ControlledPlayerRun02/hostlogs/Dxgi.csv` `d100a37bb12a041953f5babb07f5ba77a9360f3cb3635684f886addffa4a8d11`；`ControlledPlayerRun02/hostlogs/sl.log` `827a5f6d51bd445b79a52458698ec882570d6cbfcc5d70d32ddc1ba9a046f30a`；`PlayerCliOff.log` `bd8d21e9c2544d3471d43b0ed5db9300168d08e86fa62b6c0238e5dfa84a782a`。

## 仍未覆盖（不因本轮改判）

- 新宿主防御与失败路径：缺/无效 profile、动态 slot/材质拒绝、Decal/Custom/折射、coverage 拒绝→Classic→RR 恢复、Native 缺失/不可读回退日志；SR↔RR 真实设备互斥（当前工程无真实 SR 设备）；可选合成 profile 与磁盘 profile 真实场景兼容性。
- P2：新宿主 Player 性能/VRAM/GC/退出内存定量；完整 C-VAL-01、R5b/D10、B2 三路画质与曝光定量（仍依赖正式授权 SDK/App ID）；通用 Forward/StackLit/LayeredLit 验收链；N3 Explicit 测试进程隔离。
- P3：NVIDIA 正式 SDK / 获批 App ID、厂商支持、Release 发布/再分发与许可签收。
- 已知残留：Editor 与 Player 的 `nvngx_dlssd.dll` 停机后仍驻留（`unload=1`），不计干净卸载；历史 B2/B3 冻结 FAIL/NOT PASSED 结论不变。

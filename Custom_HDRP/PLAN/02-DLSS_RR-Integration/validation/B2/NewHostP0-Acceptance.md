# 新宿主 P0 最小真实首帧闭环（Editor + Windows Standalone Player）

日期：2026-12-28；范围：本机 Windows D3D12 RTX，仅本机开发验收，不代表厂商支持、Release 发布/再分发许可或历史 B2/B3 定量改判。原始证据根：`E:/DLSSRR-Evidence/NewHostAcceptance/`。

环境：Unity `2022.3.62f1`，RTX 5060 Ti（driver `32.0.15.9597`），D3D12；场景 `Assets/Art/ClassicSponza/Scenes/Sponza_2.unity`。

## 本轮代码修复

- `DlssRRLocalAcceptance.cs`：环境变量（`GLX_RR_HOST_PRESET` / `GLX_RR_HOST_QUALITY` / `GLX_RR_HOST_INPUT`）原先在进入 Play Mode 域重载时被还原，宿主实际读取资产默认值；且重构时 `RenderPipelineSettings` 按值传参丢失覆盖。现改为 `ref` 传参并在 Play Mode 域重载后的 `InitializeOnLoad` / `EnteredPlayMode` 重新应用，退出/重入时恢复原始字段。
- `DlssRRLocalAcceptance.cs`：ReenterPlay 第二次进入 Play Mode 依赖单次 `delayCall`，在本轮时序下未触发并超时；改为 Tick 在条件满足时重试 `EnterPlaymode()`。
- `GlxDLSSRRWindowsPlayerBuild.cs`：`BuildBatch` 的 `DLSSRR_BUILD_CONFIG` 增加 `Release` / `NonDevelopment`（`BuildOptions.None`），并新增菜单项 `Tools/DLSS-RR/Build Windows Release Player`。
- `DlssRRPlayerHost.cs`：退出清理日志补充 release/retirement 精确回执、SDK stop/unload 结果与 Present 恢复确认。
- `Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRR.dll`：由外部 `E:/DLSSRR-Evidence/Build/NewHostPlayer`（`GLX_RR_BUILD_PLAYER_DEV_HOST=ON`）重新部署（SHA-256 `47d86966b34a7854aa816b398fe47692b86479d4285e5dd1020606f9e1c94eec`），与源码 `4ff19b2` 对齐。

## Editor：pipeline asset 驱动的 LocalAcceptance

全部以 `-force-d3d12 -executeMethod Glx.DLSSRR.Editor.DlssRRLocalAcceptance.Start` 图形 Editor 运行，`pipelineAsset=Assets/Plugins/Glx.DLSSRR/Config/SponzaRREnabledPipeline.asset`（SHA-256 `a4b4740c96d82a6e40f597729f4d56a68cb46ffcd7ee42563146ed4de8979bf2`），无观察窗弹窗；每轮两周期均 `LocalPass`。

| 轮次 | 目录 | 关键结果 |
|---|---|---|
| 普通启停循环（默认参数） | `EditorPlain01/` | 2 cycles，OffscreenPreview 1920×1080，4 frames / evaluate 6 / Success / sdkResult 0，visibleProofVerified=true，SDK stop 0、Present restore 0、host reset 0；每轮 `nvngx_dlssd.dll` 仍驻留（unload=1） |
| 环境变量 render scale/preset | `EditorEnv-GameView-PerfF04/` | GameView 1920×1080，`Quality=Performance`、`Preset=F`，固定输入 960×540；2 cycles 全通过，visibleProofVerified=true |
| `renderScale=0`（optimal）+ OffscreenPreview | `EditorEnv-Offscreen-OptimalD01/` | OffscreenPreview 1920×1080，`Preset=D`，optimal 输入 1280×720；2 cycles 全通过，产出 `FirstRR.png`（3,413,267 B） |
| ReenterPlay 新会话 | `EditorReentry02/` | GameView 2 cycles，两个独立 host log 目录，resourceGeneration 1→2，两轮均 4 frames / evaluate 6 / Success / visibleProof，退出清理与 Present 恢复全 0，`result=LocalPass` |
| GameView resize 回归 | `EditorResize01/` | GameView 1920×1080→2560×1440，resourceGeneration 1→2、registrationTicket 1→2（同一 SDK 会话内重建），`result=LocalPass` |

关键 Acceptance.xml SHA-256：`EditorPlain01` `ac00b9d50285410c032b9e93806c399757ccf8c9f333b3e50f4768b35299b6e6`；`EditorEnv-GameView-PerfF04` `9318efec995379a24d6f7681b87e0bbc36e584414f8c4af2d1c3751016a45d4e`；`EditorEnv-Offscreen-OptimalD01` `af2f1f8d78ec2913461ee50e4ff07ca964f67a2686913a4d76d2d233b39fe6e9`；`EditorReentry02` `cc67bcf197f8479a4956facc5755e442543ac82b80416d63538c19bd64b89cf0`；`EditorResize01` `805e78d9ce609513cdff8a8448ff691d778edd59e62006589d3f1f88176ca748`。

## Player：非 Development 构建、无 RR 专用启动参数

- 构建：`-batchmode -quit -buildTarget StandaloneWindows64 -executeMethod Glx.DLSSRR.Editor.GlxDLSSRRWindowsPlayerBuild.BuildBatch`，`DLSSRR_BUILD_CONFIG=Release`，输出 `E:/DLSSRR-Evidence/NewHostAcceptance/PlayerRelease01/`（330 MB，构建日志 `PlayerBuild-Release01.log`）。构建日志记录 `DLSS-RR Windows Player: None` 与 `build result: Succeeded`；`GlxDLSSRR_Data/boot.config` 无 development 标记。
- 活动管线资产：Player 读取工程当前活动管线 `Assets/Art/ClassicSponza/Settings/HDRP/HDRP High Fidelity.asset`（本地工作区字段 `allowDLSSRayReconstruction=1`、`allowDLSSRRPresent=1`、`dlssRRRenderScale=0.5`、`dlssRRPreset=F`，SHA-256 `89cff8bb8f0c9a289689c46b32639b2a9ccf4cb88ddeae316209633535c90766`）。两次运行均未传任何 `-glxRR*` / `-glxRRMode` 参数，也未传其它参数（仅标准窗口默认值）。
- 运行方式：直接启动 `GlxDLSSRR.exe`（无参数）；首帧交付后等待约 3 秒，向主窗口发送 `CloseMainWindow` 触发正常退出流程。

| 轮次 | 日志 | 结果 |
|---|---|---|
| Run 01 | `PlayerRun01.log`、`PlayerRun01-hostlogs/` | D3D12 RTX；`[Glx.DLSSRR] Player RR host starting from pipeline configuration.`；registered viewport=9028 ticket=1 target=173 completed=173；first frame `frame=10 target=175 boundary=175 preExposure=0.00456776 reset=True`；`release/retirement verified: lastWork=536 target=537 completed=537`；`Present restored and native host reset.`；`stopped (application quit) after 180 successful RR frame(s)`；退出码 0 |
| Run 02（重复启动） | `PlayerRun02.log`、`PlayerRun02-hostlogs/` | 同样无参数启动；registered ticket=1 target=170 completed=171；first frame `frame=9 target=173 boundary=173 preExposure=0.003859116 reset=True`；retirement `lastWork=564 target=565 completed=565`；Present restored；`after 195 successful RR frame(s)`；退出码 0 |

Present 路由证据（外部 `Dxgi.csv`）：Run 01 640×480 交换链 `Present1` begin/end 312 对、`common-before`/`common-after` 各 188、`Streamline sdk-open`/`sdk-close` 各 1，`callHr` 全 0；Run 02 begin/end 327 对、common 各 204、sdk-open/close 各 1，`callHr` 全 0。`sl.log` 末尾记录 shutdown 与延迟销毁资源清空。SDK 卸载仍报告 `unload result: 1`（`nvngx_dlssd.dll` 驻留），属既有已知残留，不计干净卸载。

关键哈希：`PlayerRun01.log` `16be6088564b1819c72255257c8f197796881c1bd4352944bdb95d62a6fa6dc9`；`PlayerRun02.log` `67e2bb2a8cb0b3d34fc4819def2aa8143d4ebf81574088e0ad2ac554af5abaf6`；`PlayerRun01-hostlogs/Dxgi.csv` `64af714af018c1218ce1a11461bbc1f5c41e7f95ef644783d4113ac6e34d971b`；`GlxDLSSRR.exe` `0b62e9914456f6315d2d5799314c3cdcd398bd59f15ea24662c41a356a4e8669`。

## 仍未覆盖（不因本轮改判）

- P1：`allowDLSSRRPresent` 关闭/CLI 锁定优先级/Inspector 控件真实对照；独立 Debug EditorWindow 实跑；新宿主防御与失败路径（缺/无效 profile、动态 slot/材质拒绝、Decal/Custom/折射、coverage 拒绝→Classic→RR 恢复）；SR↔RR 真实设备互斥；可选合成 profile 与磁盘签名 profile 真实场景；Native 缺失/不可读回退日志。
- P2：新宿主 Player 性能/VRAM/GC/退出内存定量；完整 C-VAL-01、R5b/D10、B2 三路画质与曝光定量（仍依赖正式授权 SDK/App ID）；通用 Forward/StackLit/LayeredLit 验收链；N3 Explicit 测试进程隔离。
- P3：NVIDIA 正式 SDK / 获批 App ID、厂商支持、Release 发布/再分发与许可签收。

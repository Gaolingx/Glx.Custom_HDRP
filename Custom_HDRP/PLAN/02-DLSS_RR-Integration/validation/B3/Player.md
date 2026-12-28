# B3 Windows Player 冒烟 / 清理验收状态（任务 V8 / T11）

**判定（2026-12-27 旧显式 opt-in 宿主历史证据）：PARTIAL（Development Player 显式 opt-in 与 Classic 回退通过；无 Player 画面/亮度定量、无 Release/再分发、DLL 驻留未闭）。** 基线 `1109b3b`，2026-12-27。**2026-12-28 更新：** 现行 Player 宿主已改为由 pipeline asset 驱动、通过 `GetSwapChain()` 接入且不再要求 Development Build/显式 `-glxRRPlayerHost/-glxRRMode`；本页旧 host 证据不能替代新宿主实跑验收，见 [DESIGN 增补](../../docs/DESIGN.md#2026-12-28-owner-approved-production-host-simplification当前生效) 与 [HANDOFF 验收缺口](../../docs/HANDOFF.md#2026-12-28-新宿主验收缺口尚未实跑)。

## 已通过（仅本机 Development Player 开发范围）

- **构建与资源**：`E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerBuild05.log`（`DLSSRR_BUILD_DIR=E:/DLSSRR-Evidence/B2-PlayerHost01/PlayerBuild05`、`DLSSRR_BUILD_CONFIG=Development`）构建成功；补 `HDRenderPipelineGlobalSettings.asset` 的 `m_RenderPipelineRayTracingResources` 引用后 Player 包含 HDRP 光追资源；Guide 资源由 `RRGuideAssets` 资产随包提供；`RRGuideAssetsTests.RuntimeResourcesProvideGuideShaders` [GuideAssets-PlayMode.xml](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/GuideAssets-PlayMode.xml) 1/1 通过。
- **显式 opt-in RR 运行**：[PlayerRun05.log](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05.log#L33) 使用 `-force-d3d12 -force-d3d12-debug -glxRRPlayerHost -glxRRMode=RayReconstruction -screen-width 1280 -screen-height 720`：
  - 设备观察 `generation=1`；[资源注册](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05.log#L68) `viewport=9012 generation=1 ticket=1 target=171 completed=172`；
  - [首帧交付](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05.log#L79) `frame=9 target=174 boundary=174 preExposure=0.002562477 reset=True`；
  - [退出](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05.log#L101) `wantsToQuit` 清理后共完成 `1370` 个成功 RR 帧，进程退出码 `0`；
  - SDK stop 与 Present restore 成功；[卸载结果 `1`](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05.log#L90)（`nvngx_dlssd.dll` 仍驻留，沿用已知未关闭项）。
- **启动前提 fail-closed**：无 `-force-d3d12-debug` 时首个执行帧在 `ID3D12DebugCommandList` 资源状态断言处失败（`PlayerRun03.log`：`Editor registration execution and post fence: Device.`），开发宿主明确要求 debug layer 标志。
- **无 opt-in 回退**：[PlayerRun06-Fallback.log](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun06-Fallback.log#L34) 记录 `support 1: RR Player host is off.`，未启动宿主，以 Classic 运行并退出码 `0`。

## Present1 定量补充（2026-12-27）

- 从既有 `PlayerRun05` 的 Player host 临时日志归档 `Dxgi.csv`/`sl.log` 到 `E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05-PlayerHostLogs/`（`Evidence.sha256` 2/2 一致），并用 [Measure-PlayerPresent.py](Measure-PlayerPresent.py) 离线复算（**7/7 PASS**，[PlayerQuant.md](PlayerQuant.md)、[PlayerQuant.json](PlayerQuant.json)）：1280×720 Present1 1505 sequences / 27.366 s，平均 54.996 pres/s；稳态（presentCount≥170）Present→Present mean 16.7066 / p50 16.6443 / p95 17.8151 / p99 18.1703 ms（启动期 2 次尖峰 2103.7/159.4 ms 单列）；Present1 CPU 调用 mean 0.1725 / p95 0.2190 ms。该数据只补呈现节奏/CPU 调用时长，不是 GPU 隔离计时、无 Classic/Release 对比、无 Player 画面/亮度定量；T11 维持 **PARTIAL**。

## 仍缺 / PARTIAL

- 未做 Player 画面质量、亮度/曝光（C-VAL-01 item 8）、三路对照或透明/运动验收；该证据只证明注册、逐帧执行、回退与退出链路。
- Release/发布构建与再分发不在本轮范围；Player 专用 `GlxDLSSRR.dll` 与锁版 dev `sl.common` 仅本机开发验证，不入库、不发布。
- SDK 模块卸载仍为 `unloadResult=1`（PARTIAL/延后研究，不强制卸载）。
- `Custom_HDRP/Builds` 等构建产物未入库（仓库卫生审计见 [OfflineChecks.md](OfflineChecks.md)）。

结论：T11 记 **PARTIAL**；Development Player 冒烟在明确开发 opt-in 范围签收，B3 的 Release/质量定量与模块卸载项保持开放。

## 退出内存快照补充

[PlayerMemory.md](PlayerMemory.md)：既有 `PlayerRun05.log` 退出 `MemoryLeaks` 记录 111,003 B（JobScheduler 48,576 B、Manager 33,067 B、HashMap 14,592 B、Thread 5,760 B；标签合计一致）及分配器峰值；仅为退出快照，无逐帧内存/GC/VRAM 序列，T11/T12 维持 PARTIAL，`unloadResult=1` 维持已知延后。

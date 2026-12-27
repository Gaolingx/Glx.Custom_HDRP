# B3 移动刚体真实 RR 与运行时 MV/jitter 日志（2026-12-27）

**判定：live 移动刚体 RR 运行时切片 PASS（单 RR lane、640×360、固定曝光、1 会话 108 相机帧 / 60 真实 evaluate 全 Success）。** 本次补齐“移动刚体真实 RR 与运行时 MV/jitter 日志”缺口；T8/Motion 总体仍 **FAIL**，因为冻结口径下 B2 运动/遮挡解除画质项仍 FAIL（根因见 [RootCause-Watermark.md](RootCause-Watermark.md)），且 active RR 下的 cut/resize/重建与三路 B2 仍缺。冻结阈值/ROI/水印/原始画面未改，未修改生产路径接线，仅扩展了验证驱动的 `-glxRRB2Rigid` 分支。

## 会话与证据

- 证据目录 `E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/`（[Command.txt](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/Command.txt)、[Env.txt](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/Env.txt)、[Control.xml](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/Control.xml)、[RigidLive.xml](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/RigidLive.xml)、[RigidReplay.xml](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/RigidReplay.xml)、[RenderBudget.jsonl](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/RenderBudget.jsonl)、[Editor.log](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/Editor.log)、[SdkStop.xml](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/SdkStop.xml)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/Evidence.sha256)、[Protected.before.sha256](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/Protected.before.sha256) / [Protected.after.sha256](file:///E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3/Protected.after.sha256)）。
- 运行参数：`-force-d3d12 -force-d3d12-debug -glxRRLocalEditorHost -glxRRB2Capture -glxRRLiveEvaluation -glxRRB2Rigid -executeMethod GlxRREditorHostControl.Start`。
- 会话 `${session}`，`108` 相机帧 / `60` 真实 evaluate，`60/60 Success`、`0 fallback`；每 session 预算上限 `2100` 帧 / `700` evaluate，本次远低于上限。
- 受保护文件 `Protected.before == Protected.after`（6/6）；`Evidence.sha256` 557 条清单逐条 `sha256sum -c` 通过；`FirstRR.xml`：session、admission `48`、unity `49`、ticket `3`、boundary `178`、completed `186`、`sdkResult=0`、`reset=true`；`execution/48` 保存 FP16 读回与 `Final.png`。
- D3D12/InfoQueue：`60` 个 evaluate 窗口全部 `observedCorruption=0 observedError=0 observed708=0`，`Editor.log` 无 `Error 527` / `severity=Error`；`RELEASE` ticket `63`，lastWork `945` → target `954` / completed `955` 精确 ACK。
- 退出：SDK shutdown `0`（960/961）、Present restore `0`、`unloadResult=1`（`nvngx_dlssd.dll` 仍驻留，已知 PARTIAL 延后项）；`Control.xml` 的 `Incomplete` 仅记录该已知卸载错误。

## 移动刚体与运行时 MV/jitter

- 夹具：`RigidReplay` profile `295`，固定 `CVAL stationary probe`（motion mode `Camera`）与移动 `CVAL moving probe`（motion mode `Object`），两者均为 HDRP/Lit Deferred；相机与移动探针同动，静止探针世界坐标保持 `delta=0.0`，移动探针 60 帧世界位移 `0.460231`（`(0.9681263, 5.74999857, 5.39573526) → (0.507895052, 5.74999857, 5.55420542)`），屏幕中心投影随之变化；相机位置从 `(0.9966907, 5.75, 7.50113964)` 移动到 `(0.8014411, 5.75, 7.56836939)`。
- 运行时 jitter：每样本记录 `HDCamera.taaJitter` 与 `RRReplayGeometry` 实测光栅偏移。60 样本覆盖 `32` 个 jitter 相位，首末 `(-0.484375, 0.290123463) → (0.34375, -0.487654328)`；`taaJitter` 与光栅偏移在 x 取反、y 同号下最大误差 `9.6e-06` 像素。提交常量按运行时契约记录为 `mvecScale=1,1`、`motionVectorsJittered=false`、`depthInverted=true`、`depthJittered=true`，`jitterOffset = -taaJitter.xy`（`CreateRRFrameConstants` 约定）。
- MV/Depth：每样本导出同帧 `640×360` `R32_SFloat` 深度与 `R16G16_SFloat` 运动矢量原始读回（共 `180` 个 raw 文件，`60/60` Depth/MV 哈希唯一且与 `RigidReplay.xml` 逐条一致）；每帧 MV 非零像素最少 `227,183`，证明移动探针/相机运动真实进入 MV 缓冲。
- 首票 `submittedReset=true`，其余 59 票 `false`；固定曝光 `0.208333328`。

## 可复算审计

- 脚本：[Verify-RigidLive.py](Verify-RigidLive.py)（stdlib-only，只读证据目录；不修改冻结 `Audit-RRRunBudget.py`）。
- 命令：`python validation/B3/Verify-RigidLive.py --json validation/B3/RigidLiveAudit.json --txt validation/B3/RigidLiveAudit.txt`
- 结果：**295/295 检查通过，`verdict=PASS`**。产出 [RigidLiveAudit.json](RigidLiveAudit.json) / [RigidLiveAudit.txt](RigidLiveAudit.txt)。
- 说明：`Audit-RRRunBudget.py b2` 的正式 B2 模式要求三路齐备，本会话为单 RR lane 的受控刚体补充会话，故不通过该三路检查分支；预算（1 会话 / 108 帧 / 60 evaluate）由本脚本独立核对并在上限内，不冒充正式 B2 三路会话。

## 重跑与保留记录

- `E:/DLSSRR-Evidence/RR-B3RigidLive-20261227/`：首次启动的完整会话输出被一次空会话重启覆盖了 `Control.xml`/`Editor.log`；原始 `RigidLive.xml` 保留但不作为本切片正式证据。
- `E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-2/`：60/60 evaluate 与运行时日志完整，但当时驱动未把刚体实例赋给 `s_RigidReplay`，只有相机移动、移动探针世界坐标未变；保留为“仅相机移动”对照，不计入移动刚体 PASS。
- 修正 `s_RigidReplay` 指向后在新目录 `-3` 重跑，得到本文件引用的正式证据；`-3` 未被后续启动覆盖，`Protected.before/after` 一致。

## 对 Gate/T8 的影响与仍缺

- Hard Gate 4 / T8：已补“移动刚体真实 RR + 运行时 MV/jitter 日志”实际切片；但 item 2/3 画质判定仍按冻结全帧口径 **FAIL**（开发版 SDK 水印根因），且 active RR 下的 cut/resize/重建与真实切镜仍未采，因此 Gate 4 维持 PARTIAL、T8 维持 FAIL。
- 透明/粒子、SSS、通用 Forward 同链覆盖、SR↔RR 互斥、真实 evaluate 失败 fallback/latch、DoF+独立 UI 顺序、Player 定量与 T12 性能/VRAM/GC/1000 帧稳态仍按 [Summary.md](Summary.md) 状态表推进。

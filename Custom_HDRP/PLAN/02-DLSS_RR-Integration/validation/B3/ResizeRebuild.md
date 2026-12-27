# B3 resize / 重建 / reset 当前构建控制实测（2026-12-27）

**判定：resize + 重建 + SDK reset 的分配/退役控制路径在当前构建 PASS（zero-evaluate 范围）；active RR 连续 evaluate 中切尺寸/切模式与恢复仍未测 → Hard Gate 7 维持 PARTIAL。** 冻结阈值/ROI/水印/原始画面未改，不修改生产接线。

## 会话与证据

- 证据目录 `E:/DLSSRR-Evidence/RR-B3ResizeControl-20261227/`（[Allocation.xml](file:///E:/DLSSRR-Evidence/RR-B3ResizeControl-20261227/Allocation.xml)、[Rebuilt-Allocation.xml](file:///E:/DLSSRR-Evidence/RR-B3ResizeControl-20261227/Rebuilt-Allocation.xml)、[Control.xml](file:///E:/DLSSRR-Evidence/RR-B3ResizeControl-20261227/Control.xml)、[SdkStop.xml](file:///E:/DLSSRR-Evidence/RR-B3ResizeControl-20261227/SdkStop.xml)、[Editor.log](file:///E:/DLSSRR-Evidence/RR-B3ResizeControl-20261227/Editor.log)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/RR-B3ResizeControl-20261227/Evidence.sha256) 25/25 校验一致）。
- 运行参数：`-force-d3d12 -force-d3d12-debug -glxRRLocalEditorHost -glxRRAllocateProductionResources -glxRRResizeAllocationControl -executeMethod GlxRREditorHostControl.Start`（[Command.txt](file:///E:/DLSSRR-Evidence/RR-B3ResizeControl-20261227/Command.txt)、[Env.txt](file:///E:/DLSSRR-Evidence/RR-B3ResizeControl-20261227/Env.txt)）。
- 预算/规模：47 相机帧 / 0 次 evaluate（allocation-only 控制路径，`RenderBudget.jsonl` `stage=editor-control`、`dryRun=true`、`nativeEvaluateCalls=0`）。
- 受保护文件：`Protected.before.sha256 == Protected.after.sha256` 6/6 一致。

## 640×360 → 768×432 重建结果

| 阶段 | 目标/读回 | registration | allocation | release | 结果 |
|---|---|---|---|---|---|
| 初始分配 | 640×360，FP16 `R16G16B16A16` | generation=1、ticket=1、target=115/completed=118 | handle=1、create=1、ticket=2、target/boundary/completed=120、`sdkResult=0`、`sdkCode=0` | ticket=3、lastWork=120、target=123/completed=124 精确 ACK | Completed，evaluate=0 |
| resize 后重建 | 768×432，同 pipeline (`samePipeline=true`) | generation=2、ticket=2、target=129/completed=130 | handle=2、create=4、ticket=5、target/boundary=133/completed=136、`sdkResult=0`、`sdkCode=0` | ticket=6、lastWork=133、target=139/completed=140 精确 ACK | Completed，evaluate=0 |

- 两次分配均 `BeforeNative` / `BeforePost` / `Fallback` / `NativeOutput` FP16 读回完整（640×360 各 1,843,200 字节；768×432 各 2,654,208 字节）；Uber 输入格式 `R16G16B16A16_SFloat`、viewport 分别为 640×360 / 768×432，`beforePostFrame == uberFrame`；`outputTargetId` 两次不同（-7178 → -12882），相机始终使用预期目标。
- D3D12/InfoQueue：两次 allocation 窗口（ticket 2 target 120、ticket 5 target 133）与两次 retirement 窗口（ticket 3/6）均 `observedError=0 observedCorruption=0 observed708=0`，`sdkReset=1`、`windowEnd=acknowledged`；`Editor.log` 0 条 severity Error、无 Error 527。
- 退出：SDK shutdown `0`（target 145 / completed 149）、Present restore `0`、`unloadResult=1`（`nvngx_dlssd.dll` 仍驻留，已知 PARTIAL 延后项）；`Control.xml` 的 `Incomplete` 仅记录该已知卸载错误。

## 与真实 evaluate reset 的组合证据

- 本次控制路径证明当前构建下 640×360 → 768×432 resize 会驱动资源 generation 1→2 的真实重建、SDK `sdkReset=1` 分配与 RELEASE/ACK，且保持同一 HDRP pipeline。
- 真实 RR evaluate 的 reset 证据已在既有 B2/R5b 会话中记录：B2 首票 RR evaluate `reset=true`（admission 246，随后 180 次 evaluate 全 Success）；R5b 自动曝光会话的 automatic cut 后首票 reset 与自动曝光 cut 检查通过。二者与本控制的分配/重建路径共同支撑 Gate 7，但不替代 active RR 连续 evaluate 中切尺寸/切模式/恢复的全链验证。

## 仍缺（Hard Gate 7 维持 PARTIAL）

- active RR 连续 evaluate 期间的实际 cut → resize/模式切换 → Native/HDRP 同链重建 → 恢复后继续 evaluate 的完整会话与逐帧状态/画质证据；
- 与 SR/Classic 往返矩阵（Hard Gate 6）的同链切换证据，以及真实 evaluate 失败 fallback/latch 的完整状态机证据。

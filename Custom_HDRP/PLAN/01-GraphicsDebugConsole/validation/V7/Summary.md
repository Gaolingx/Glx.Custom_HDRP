# V7 Editor PlayMode 端到端验证

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
证据：`validation/V7/PlayMode.xml`（与 `validation/B2/PlayMode.xml` 同一轮）

## 用例

1. `RealAssetEndToEndTests.QualitySwitchBetweenDistinctAssetsUpdatesQualityAndClearsBusy`
   - 通过 `DebugConsoleBootstrap.Console.Commands` 发送 `SwitchQualityPreset` 从初始档切到绑定不同 RP 资产的档位（Low/Performant ↔ Medium/Balanced）。
   - 断言：`QualitySettings.GetQualityLevel()` 变化、`DebugStateSnapshot.ActiveQualityIndex` 与 `IsActive` 徽标同步、跨资产切换期间观察到 `Busy`、最终回到 `Idle` 且无残留 Busy；随后切回初始档并再次断言收敛。
2. `RealAssetEndToEndTests.RpDraftApplyTriggersRebuildAndRestoreOriginalReturnsBaseline`
   - `EditRpField` 修改 `lightLoop.maxDirectionalLightsOnScreen` → 断言 `AnyDirty/IsDirty/PendingValue`。
   - `ApplyRpEdits` → 断言观察到 Busy、重建确认后回到 Idle、`Value` 等于目标且草稿清空；日志中无 `Pipeline apply not confirmed`（超时路径未触发）。
   - `RestoreRpOriginal` → 断言 `Value` 回到测试开始时读取的会话基线值。

## TearDown

- 销毁 Prefab 实例；恢复测试开始时的 Quality 档位与活动 HDRP 资产的 `currentPlatformRenderPipelineSettings`（内存恢复，不写磁盘资产）。

## 结果

- PlayMode 8/8 通过（6 项 V6/V12 + 2 项 V7）；`skipped=0`；无异常日志、无重建超时警告。

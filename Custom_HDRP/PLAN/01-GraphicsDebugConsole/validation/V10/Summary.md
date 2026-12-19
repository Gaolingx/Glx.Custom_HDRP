# V10 负向 / 降级路径（I5）

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
基线：`c3eb33d` + 本轮 W3 工作区改动
证据：`validation/B3/EditMode.xml`（65/65）、`validation/B3/PlayMode.xml`（15/15）、`validation/V8/Summary.md`

## 覆盖矩阵

| 降级路径 | 覆盖层 | 用例 / 证据 | 结果 |
|---|---|---|---|
| **非 HDRP 管线**：当前管线为空或非 `HDRenderPipelineAsset` | EditMode（注入 `activePipelineProvider`） | `NegativePathTests.ReadCurrentReportsNonHdrpForNullAndNonHdrpAsset` | ✅ 返回 `IsHdrp=false`，不抛异常 |
| 非 HDRP：Pipeline 草稿编辑与 Apply 被拒绝 | EditMode | `NegativePathTests.NonHdrpEditAndApplyAreRejectedWithoutExceptions` | ✅ 记录错误日志、不写入、不抛异常 |
| 非 HDRP：状态快照保持只读 | EditMode | `NegativePathTests.StateBuilderProducesReadOnlySnapshotWhenNotHdrp` | ✅ 所有字段 `NotSupportedOnPipeline` |
| 非 HDRP：Quality 切档仍可用 | EditMode | `NegativePathTests.NonHdrpQualitySwitchStillInvokesQualityBackend` | ✅ NoOp 同资产 / NeedsRebuild 跨资产均调用质量后端 |
| 非 HDRP：Pipeline 页只读提示与禁用 Apply/Restore/控件 | PlayMode UI（`FakeStateSource` 提供非 HDRP 状态） | `InteractionDegradeTests.NonHdrpPipelinePageIsReadOnlyAndQualitySwitchStillSendsCommand` | ✅ 提示“非 HDRP 管线”，Apply/Restore/字段控件不可交互，原因文案可见；Quality 行点击仍发送 `SwitchQualityPreset(1)` |
| 非 HDRP：多语言切换后提示/待应用标签同步 | PlayMode UI | `InteractionDegradeTests.NonHdrpStringsSwitchWithLanguageToggle` | ✅ 中文/英文提示与“无待应用修改 / No pending changes”同步 |
| **空覆盖资产**：关→开拒绝、关/数值允许 | EditMode | `RuntimeContractTests.EmptyCoverageRejectsUncoveredFeatureEnable`、`CoreToolsTests.FeatureCoverageAllowsDisableButRejectsUncoveredEnable`、`FeatureCoverageEditorTests.CoverageGateAllowsDisableAndRejectsUncoveredEnable` | ✅ 默认拒绝未覆盖开启 |
| 未覆盖特性：字段行禁用 + 原因 + 覆盖提示 | EditMode + PlayMode UI | `RuntimeDraftTests.UncoveredFeatureEnableDraftIsRejected`、`InteractionDegradeTests.UncoveredFeatureShowsDisabledRowAndCoverageHint` | ✅ 草稿拒绝；UI 行禁用并显示原因，顶部覆盖提示可见，Restore 仍可交互 |
| **无 IngameDebugConsole 实例**：ring buffer 回退导出 | EditMode + Windows Player | `LogExportServiceTests.FallbackRingKeepsAtMostTwoThousandEntries`、`validation/V8/Summary.md`（Player 无实例导出头部正确） | ✅ ring 上限淘汰；Player 导出成功 |

## 实现说明

- `HdrpPipelineBackend` 构造函数新增可选 `Func<RenderPipelineAsset> activePipelineProvider`（默认读取 `GraphicsSettings.currentRenderPipeline`），使非 HDRP 路径可在 EditMode 注入测试而不修改 `ProjectSettings`/资产；所有 `GraphicsSettings.currentRenderPipeline` 读取统一走 provider（`ReadCurrent`/恢复/切档重建确认）。
- UI 降级交互测试使用真实 Prefab 实例 + `FakeStateSource`/`RecordingCommandBus`，只验证视图行为与命令发出，不写磁盘资产或质量档。
- 所有负向路径均无未处理异常；EditMode/PlayMode 最终回归 0 error、0 failed。

## 结论

V10 通过：三种降级/负向路径均有代码、自动化交互断言与证据支撑；无覆盖时默认拒绝，非 HDRP 时 Pipeline 只读而 Quality 仍可用，无控制台插件时导出回退 ring buffer。

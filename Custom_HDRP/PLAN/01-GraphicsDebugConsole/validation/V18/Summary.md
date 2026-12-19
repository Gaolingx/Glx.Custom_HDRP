# V18 Coverage 开发包验证

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
基线：`b9e55f4` + W4 工作区改动
平台：Windows Standalone Development Player（`StandaloneWindows64`，1280×720 窗口）
构建结果：`GDC_W4_BUILD result=Succeeded errors=0 warnings=1 size=165562172`

## 执行方式

- 按 Q2 口径显式选择纳入构建覆盖的 HDRP Asset：临时 harness 调用 `FeatureCoverageWindow.ApplyManagedLabel` 与 `AssetDatabase.SetLabels` 为 4 个 HDRP 资产添加 `HDRP:IncludeInBuild` 标签（记录于 `GDC_V18_SELECTION`），并通过 EditorPrefs ManagedPaths 固定选择；重新运行 `FeatureCoverageGenerator.Collect()` / `SetGeneratedData` 生成覆盖，覆盖结果为 4 资产、15 特性（含 SSR 与 RT）。
- 由临时 harness 构建仅含 Prefab 实例与 `PlayerVerifyW4Probe` 的 Development Player。
- 构建完成后立即撤销本工具添加的 `HDRP:IncludeInBuild` 标签（原状态为空，`GDC_V18_RESTORE labels=`）、恢复 EditorPrefs 并重新生成 Coverage；恢复后纳入资产仍为同 4 个、特性仍为同 15 个，覆盖资产与构建时一致。
- 临时探针/场景构建输出/原始日志已删除；HDRP 资产 `.meta` 未被改动。

## 结果

### 覆盖与构建选择

- 选择：`GDC_V18_SELECTION labels=HDRP:IncludeInBuild included=.../HDRP Balanced.asset;.../HDRP High Fidelity.asset;.../HDRP Performant.asset;.../HDRenderPipelineAsset.asset features=Decals,Distortion,DitheringCrossFade,LightLayers,MotionVectors,RT,ShadowMask,SSAO,SSGI,SSR,SubsurfaceScattering,TransparentBackface,TransparentDepthPostpass,TransparentDepthPrepass,Volumetrics`
- 恢复：`GDC_V18_RESTORE labels= included=<同 4 资产> features=<同 15 特性>`
- 构建：Succeeded，errors=0，warnings=1（约 165.56MB），无 `UnityEditor` 泄漏错误。

### Player 内特性门控与写回

Player 当前 HDRP 资产为 `HDRP High Fidelity`：

- 初始状态：`GDC_CHECK v18_state_ready=PASS hdrp=True asset=HDRP High Fidelity ssrValue=False ssrAvail=Available ssrTransparentAvail=DisabledByBuildCoverage`。
- 覆盖门控：`v18_coverage_gate=PASS ssrAvail=Available ssrTransparentAvail=DisabledByBuildCoverage ssrTransparentValue=False`（SSR 已覆盖可用；SSRTransparent 未覆盖保持禁用）。
- 草稿：切换已覆盖的 SSR 开关 → `v18_draft_toggle=PASS anyDirty=True pending=True`。
- Apply：`GDC_V18_APPLY applied=True sawBusy=True warnings=0 value=True errorsDelta=0 renderBeforeMean=0.1718 renderAfterMean=0.1718 renderAfterMin=0.0409 renderAfterMax=1.0000 renderAfterVariance=0.0104`；`v18_covered_feature_apply=PASS applied=True sawBusy=True warnings=0`。重建确认并出现/结束 Busy，无告警、无错误日志。
- 重建后渲染：1280×720 抓帧 921600 像素，`mean=0.1718 variance=0.0104`，`v18_render_after_rebuild=PASS valid=True mean=0.1718 errorsDelta=0`；无缺着色器/黑屏/异常日志。
- 未覆盖特性拒绝：尝试对 `SSRTransparent`（`DisabledByBuildCoverage`）写回 → `v18_uncovered_rejected=PASS anyDirty=False warnDelta=0 errorDelta=0 lastWarning=-`；Player 日志出现 `[GraphicsDebugConsole] HDRP settings apply rejected: Feature is not covered by the build: SSRTransparent`，草稿保持干净且值未变。（本探针未订阅门面 `Warning` 事件，故 GDC 行 `lastWarning=-`，拒绝以 Player 日志行确认。）
- 恢复：`v18_restore=PASS value=False warnings=0`。
- 汇总：`GDC_RESULT=PASS v17=PASS v18=PASS errorLogs=0`；Exception/NullReference 0 条。

## 结论

V18 通过：显式选择 HDRP Asset（`HDRP:IncludeInBuild`）生成 Coverage 后构建的 Development Player 中，已覆盖特性（SSR）可从关→开并完成管线重建与正常渲染（无缺着色器/错误），未覆盖特性（SSRTransparent）仍被默认拒绝并保持禁用；构建后标签/EditorPrefs/Coverage 已恢复原状。完整脱敏 GDC 行见 `PlayerVerify.log`。

## 清理

- 临时探针 `Runtime/Verify/PlayerVerifyW4Probe.cs`、临时 harness `Editor/PlayerVerifyW4Harness.cs`、临时场景/材质 `VerifyTemp/`、构建输出 `Logs/PlayerVerifyW4/` 与原始日志均已删除。
- `HDRP:IncludeInBuild` 标签已撤销（4 个资产原标签为空）；`HDRenderPipelineAsset.asset.meta` 的意外换行差异已还原；Coverage 资产未变化（4 资产/15 特性）。

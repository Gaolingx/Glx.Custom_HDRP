# V13 清理与留存核对

日期：2026-12-19
范围：W3（V9/V10/V12 + 字体/主题/多语言）+ 最终 B3 签收工作区改动

## 留存（入库）

- 插件实现：`Assets/Plugins/Glx.GraphicsDebugConsole/**`
  - Runtime：Core/Commands、Core/Scheduling、Scheduling、Bootstrap、Backends、UI/Views、UI/Inspector、UI/Common、UI/Layout、UI/Localization、UI/Theme、Services 等改动与新增文件。
  - Editor：`DebugConsolePrefabBuilder.cs`（Theme 颜色/字体/字号/行高 token 化 + 字体/多语言 + ConfirmDialog 卡片）、`DebugUiThemeBuilder.cs`（生成/重建 Theme 与动态 SDF 字体资产）；圆角/字段高/间距 token 已定义但未全部在构建器消费（已知限制）。
  - Theme：`Theme/DebugUiTheme.asset`、`Theme/Fonts/NotoSansSC-Regular.otf`（SIL OFL 1.1）、`Theme/Fonts/NotoSansSC-Regular SDF.asset`（2048 动态图集）、`Theme/Fonts/OFL.txt` 及 `.meta`。
  - Tests：EditMode `WP-A/IdleOverheadCoreTests.cs`、`WP-B/NegativePathTests.cs`；PlayMode `WP-B/InteractionDegradeTests.cs`、`WP-C/IdleLayoutTests.cs`、`WP-C/LocalizationFontTests.cs`、`WP-C/ResponsivePrefabTests.cs`（新增 Canvas 缩放回归）。
  - 生成物：`Prefabs/GraphicsDebugConsole.prefab`（由 Editor 构建器重建）、`Config/DebugFeatureCoverage.asset` 与 `Config/FeatureCoverageBuildSettings.asset`。
- 计划与证据：`PLAN/01-GraphicsDebugConsole/docs/{DESIGN,HANDOFF,todolist}.md`、`validation/{B1,S4,B2,V7,V8,V9,V10,V12,B3}/**`、`validation/V13/Cleanup.md`。
- 不入库：`Logs/**` 原始 Unity/Player 日志与构建输出、`Library/**`、`Temp/**`、`Builds/**`、本地导出文件。

## 清理记录

- 本轮 Player 抽检临时产物已删除：`Runtime/Smoke/PlayerVerifyProbe.cs(.meta)`、`Runtime/Smoke.meta` 与 `Runtime/Smoke/` 目录、`Editor/PlayerVerifyHarness.cs(.meta)`、临时场景目录 `Smoke/`（若生成）、`Logs/PlayerVerify/**` 构建输出、`Logs/GraphicsDebugConsole-player-verify-build.log`、`Logs/GraphicsDebugConsole-player-verify-run.log`。
- 历史清理：V8 的 `Runtime/Smoke/PlayerSmokeProbe.cs`、`Editor/PlayerSmokeHarness.cs`、`Smoke/PlayerSmoke.unity`、`Logs/PlayerSmoke/**` 与本地导出文件；S4/B1 临时 harness、场景对象与 Player 构建输出均已清理，无残留。
- 归档证据：`validation/V12/PlayerVerify.log` 仅为 `GDC_*` 检查行（不含设备标识/路径/原始堆栈）；`validation/V9|V10|V12|B3/Summary.md` 记录执行命令与数值；测试 XML 从最终门禁原样复制。
- `GraphicsDebugConsole.prefab` 为 Editor 生成物；未手工改写 YAML。
- 既有噪声文件 `Custom_HDRP/Assets/Art/ClassicSponza/HDRPDefaultResources/DefaultSettingsVolumeProfile.asset` 与 `Custom_HDRP/ProjectSettings/GraphicsSettings.asset` 仅有换行状态差异，未纳入改动/提交。

## 测试收尾

- 最终门禁：EditMode 65/65、PlayMode 15/15 通过（`validation/B3/EditMode.xml`、`validation/B3/PlayMode.xml`）。
- PlayMode 日志 TMP 缺字警告 0 条；Player 日志缺字警告 0 条、无 Exception/NullReference。
- 所有 PlayMode 测试通过 `UnityTearDown` 销毁 Prefab 实例并恢复初始 Quality 档位与 HDRP 资产内存设置（V7 断言恢复后值等于基线）；EditMode 测试仅操作值拷贝/草稿字典，不写磁盘资产。
- 本轮无未恢复的资产或场景改动。

## 最终 git status 核对

- 预期改动/新增：
  - `Custom_HDRP/Assets/Plugins/Glx.GraphicsDebugConsole/**`（含 Theme 资产与字体/OFL，需随提交入库；字体资产约 24MB）；
  - `Custom_HDRP/PLAN/01-GraphicsDebugConsole/**`（docs 与 validation）。
- 未入库且不属于本轮：
  - `DefaultSettingsVolumeProfile.asset`、`GraphicsSettings.asset`（既有换行噪声，保持 unstaged）。
- 不包含任何临时探针/场景/构建输出/原始日志路径。

## 状态

- V13 通过；V7–V13 与 B3 验收台账见 `HANDOFF.md`；最终提交为本地提交，未 push。

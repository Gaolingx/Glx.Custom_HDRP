# V13 清理与留存核对

日期：2026-12-19
范围：W3（V9/V10/V12 + 字体/主题/多语言）+ W4（主题 9-slice/token、Dropdown/InputField/Compact、V17/V18）+ 最终 B3/B4 签收工作区改动

## W4 留存与清理记录（2026-12-19）

- 入库（W4 增量）：
  - Editor：`DebugUiThemeBuilder.cs`（生成 3 张 9-slice PNG）、`DebugConsolePrefabBuilder.cs`（应用 Sliced 精灵、消费 spacing/fieldHeight/rowHeight、Dropdown/InputField 模板与 Compact 行）。
  - Runtime：`Theme/DebugUiTheme.cs`、`UI/Common/CompactRowLayout.cs(.meta)`、`UI/Inspector/InspectorEnumFieldView.cs(.meta)`、`UI/Inspector/InspectorNumberFieldView.cs`、`UI/Inspector/InspectorTreeView.cs`、`UI/Views/DisplayPageView.cs`、`UI/Views/PipelinePageView.cs`、`Bootstrap/DebugUiInstaller.cs`、`Scheduling/DebugConsoleScheduler.cs`、`Core/Model/StateModels.cs`。
  - Theme：`Theme/DebugUiTheme.asset`、`Theme/Sprites.meta`、`Theme/Sprites/Rounded{Panel,Card,Button}.png(.meta)`；`Theme/Fonts/NotoSansSC-Regular SDF.asset` 因 PlayMode 动态字形补齐更新（git diff --numstat：613 行新增/81 行删除）。
  - Tests：`Tests/PlayMode/WP-C/W4ControlsAndThemeTests.cs(.meta)`、`Tests/EditMode/WP-A/IdleOverheadCoreTests.cs`（新增 NaN Perf 相等用例）。
  - 生成物：`Prefabs/GraphicsDebugConsole.prefab` 由 `DebugConsolePrefabBuilder.BuildMenu` 重新生成（未手写 YAML）。
  - 证据：`validation/V17/{Summary.md,PlayerVerify.log}`、`validation/V18/{Summary.md,PlayerVerify.log}`、`validation/B4/{Summary.md,EditMode.xml,PlayMode.xml}`。
- W4 临时产物已删除（测后核对无残留）：
  - `Runtime/Verify/PlayerVerifyW4Probe.cs(.meta)` 与 `Runtime/Verify/`、`Runtime/Verify.meta`；
  - `Editor/PlayerVerifyW4Harness.cs(.meta)`；
  - 临时场景/材质目录 `VerifyTemp/`（`VerifyW4.unity`、`VerifyW4Lit.mat`）；
  - Player 构建输出 `Logs/PlayerVerifyW4/`、原始构建/运行日志与 `Logs/GraphicsDebugConsole-*w4*.log`。
- 资产恢复：`HDRP:IncludeInBuild` 标签已撤销（4 个 HDRP 资产原标签为空）、EditorPrefs ManagedPaths 已恢复、Coverage 资产未变化（4 资产/15 特性）；`HDRenderPipelineAsset.asset.meta` 意外换行差异已用 `git checkout --` 还原。
- 归档证据：`validation/V17|V18/PlayerVerify.log` 仅含脱敏 `GDC_*` 检查行；`validation/B4/Summary.md` 记录 builder/测试命令与数值；测试 XML 从最终门禁原样复制。
- 最终门禁：`DebugConsolePrefabBuilder.BuildMenu` 返回码 0；EditMode 66/66、PlayMode 23/23 通过（`validation/B4/*.xml`，含真实射线点击、Dropdown 弹层与顶部区域高度回归）；PlayMode 日志 TMP 缺字警告 0；无 Exception/NullReference。
- 追加修复清理：`Backdrop` 兄弟顺序、Dropdown 弹层排序与固定高度 flex 修复涉及 `DebugConsolePrefabBuilder.cs`、新增 `Runtime/UI/Common/DebugDropdown.cs(.meta)`、重建 `GraphicsDebugConsole.prefab`、`W4ControlsAndThemeTests.cs` 与证据/文档；临时探针（`DropdownProbeTests.cs`、`LayoutProbeTests.cs`）与复现/调试日志均不入库。
- 最终 `git status` 核对：仅插件实现/主题资产/精灵/字体更新/测试/计划文档与证据（W4 增量 + W3 已有）+ 2 既有噪声文件（`DefaultSettingsVolumeProfile.asset`、`GraphicsSettings.asset`）；无临时探针/场景/构建输出/原始日志。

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

- 最终门禁：EditMode 66/66、PlayMode 23/23 通过（`validation/B4/EditMode.xml`、`validation/B4/PlayMode.xml`；W3 基线 65/65、15/15 见 `validation/B3/`）。
- PlayMode 日志 TMP 缺字警告 0 条；Player 日志缺字警告 0 条、无 Exception/NullReference。
- 所有 PlayMode 测试通过 `UnityTearDown` 销毁 Prefab 实例并恢复初始 Quality 档位与 HDRP 资产内存设置（V7 断言恢复后值等于基线）；EditMode 测试仅操作值拷贝/草稿字典，不写磁盘资产。
- 本轮无未恢复的资产或场景改动。

## 最终 git status 核对

- 预期改动/新增：
  - `Custom_HDRP/Assets/Plugins/Glx.GraphicsDebugConsole/**`（含 Theme 资产、圆角精灵、字体/OFL 与动态字形更新，需随提交入库；字体资产约 24MB）；
  - `Custom_HDRP/PLAN/01-GraphicsDebugConsole/**`（docs 与 validation，含 V17/V18/B4）。
- 未入库且不属于本轮：
  - `DefaultSettingsVolumeProfile.asset`、`GraphicsSettings.asset`（既有换行噪声，保持 unstaged）。
- 不包含任何临时探针/场景/构建输出/原始日志路径。

## 状态

- V13 通过；V7–V13/V17/V18 与 B3/B4 验收台账见 `HANDOFF.md`；最终提交为本地提交，未 push。

## W5（Volume 体积页）清理核对

- 新增/修改仅限 `Assets/Plugins/Glx.GraphicsDebugConsole/**`（Core 模型/命令、`Runtime/Backends/VolumeBackend.cs`、`Runtime/UI/Views/Volume{Page,Tree}View.cs`、`Editor/DebugConsolePrefabBuilder.cs`、Prefab 重建、Inspector 行视图命令键通用化、Installer/Panel/TabBar、EditMode `WP-B/VolumeBackendTests.cs`、PlayMode `WP-C/VolumePageTests.cs`）与 `PLAN/01-GraphicsDebugConsole/**`（docs、validation/B5、V13 本记录）。
- `Theme/Fonts/NotoSansSC-Regular SDF.asset` 为由 Prefab/PlayMode 动态字形补齐产生的既有资产更新（新增“体积”等字形），随提交入库。
- `GraphicsDebugConsole.prefab` 由 `DebugConsolePrefabBuilder.BuildMenu` 重新生成，未手写 YAML。
- 临时原始日志位于 `Logs/`，未入库；`validation/B5/EditMode.xml`（73/73）与 `PlayMode.xml`（26/26）为最终门禁原样复制。
- 既有噪声文件 `DefaultSettingsVolumeProfile.asset`、`GraphicsSettings.asset` 仍保持 unstaged；无临时探针/场景/构建输出残留。
- 状态：W5/B5 通过（EditMode 73/73、PlayMode 26/26；builder 返回码 0；PlayMode 缺字警告 0、无异常）。

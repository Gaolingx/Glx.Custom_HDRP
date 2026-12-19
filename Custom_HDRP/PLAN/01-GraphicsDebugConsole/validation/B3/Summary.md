# B3 阶段验收摘要（W3）

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
基线：`c3eb33d` + 本轮 W3 工作区改动
Unity 路径：`D:/Program Files/Unity/Hub/Editor/2022.3.62f1/Editor/Unity.exe`

## 最终门禁命令

```text
Unity.exe -batchmode -projectPath <proj> -runTests -testPlatform EditMode \
  -testFilter Glx.GraphicsDebug.Tests.EditMode \
  -testResults <proj>/Logs/EditMode-b3.xml -logFile <proj>/Logs/GraphicsDebugConsole-editmode-b3.log
Unity.exe -batchmode -projectPath <proj> -runTests -testPlatform PlayMode \
  -testFilter Glx.GraphicsDebug.Tests.PlayMode \
  -testResults <proj>/Logs/PlayMode-b3.xml -logFile <proj>/Logs/GraphicsDebugConsole-playmode-b3.log
```

## 结果

| 项 | 结果 | 证据 |
|---|---|---|
| 编译 | EditMode/PlayMode 均 0 error（返回码 0） | 门禁日志 |
| EditMode | 65/65 passed，failed=0 | `validation/B3/EditMode.xml` |
| PlayMode | 15/15 passed，failed=0 | `validation/B3/PlayMode.xml` |
| TMP 缺字警告 | PlayMode 最终日志 0 条（`NotoSansSC`）；Player 日志 0 条 | 门禁日志 / `validation/V12/PlayerVerify.log` 运行记录 |
| V7（Editor PlayMode E2E） | 真实资产切档 Low↔Medium 与 RP 草稿 Apply/Restore 2 项仍在 PlayMode 15 项中通过 | `validation/V7/Summary.md`、`validation/B3/PlayMode.xml` |
| V8（Windows Player 构建冒烟） | Succeeded errors=0；运行 pass；ring buffer 导出 | `validation/V8/Summary.md` |
| V9（空闲开销） | 30 帧托管分配 0 B、Profiler GC 0 B、布局重算 0；平均帧间隔 16.644 ms | `validation/V9/Summary.md` |
| V10（负向/降级） | 非 HDRP / 空覆盖 / 无控制台三路径自动化与交互断言通过 | `validation/V10/Summary.md` |
| V12（Player 窗口/分辨率） | 5 轮真实分辨率切换 90/90 检查通过，退出码 0 | `validation/V12/Summary.md`、`validation/V12/PlayerVerify.log` |
| V13（清理/留存） | 临时探针/场景/构建输出/原始日志已清理；工作区仅预期文件 + 2 既有噪声文件 | `validation/V13/Cleanup.md` |

## W3 新增覆盖

- **空闲开销（I4）**：`CommandCoalescer` 空队列零分配、`DebugSchedulerCore.PeriodicRefreshEnabled` 按面板/HUD 门控、`DebugConsoleScheduler.PublishState` 脏/变化才发布；`IdleOverheadCoreTests` 3 项、`IdleLayoutTests.SteadyStateDoesNotReapplyLayout` 1 项。
- **负向/降级（I5）**：`HdrpPipelineBackend` 可注入当前管线 provider；`NegativePathTests` 4 项、`InteractionDegradeTests` 3 项。
- **中文字体 / 主题 / 多语言**（owner 决策“先引入中文字体，然后做多语言切换显示”）：
  - 引入 Noto Sans CJK SC Regular OTF（SIL OFL 1.1，`Theme/Fonts/OFL.txt` 随附），由 `DebugUiThemeBuilder` 生成 2048 动态 SDF TMP 字体资产（AtlasPopulationMode.Dynamic）；构建器 `DebugConsolePrefabBuilder` 的颜色/字体/字号/行高读取 `DebugUiTheme` token，替换硬编码色值（透明射线热区除外）；圆角/字段高/间距 token 已定义在主题资产中，但纯色 Image 未生成 9-slice 圆角精灵、部分容器间距仍为布局字面量（已知限制）；
  - 新增 `DebugLocalization` / `LocalizedText`，静态文案支持中/英切换，动态视图（Quality/Display/Pipeline/Tools/StatusBar/Transition/字段提示/组标题/只读提示等）随语言事件重渲染；Header 新增 `LanguageButton`（中/EN）；
  - 替换 Noto Sans SC 不支持的符号：展开/折叠 `▶`/`▼`、勾选 `■`/`□`、脏点 `●`；ConfirmDialog 卡片布局（遮罩下的居中 420×220 Card、按钮行）、ToastLayer 安全宽度在响应式重排中按安全区宽度夹紧；
  - 测试：`LocalizationFontTests` 2 项（全部 TMP_Text 共用 NotoSansSC 动态字体且含中文字形；语言按钮切换静态/动态文案）、`ResponsivePrefabTests.LayoutMetricsUseCanvasScaleFactor`。
- **Player 分辨率缺陷修复**：`ResponsiveLayoutController.ReadMetrics` 改为读取 `Canvas.scaleFactor`（原读 `CanvasScaler.scaleFactor` 在 ScaleWithScreenSize 模式下恒为 1），修复非 1080p 下布局尺寸/比例错误（见 `validation/V12/Summary.md`）。

## 已知限制

- Display/Pipeline 的枚举/数值控件仍为步进/循环按钮（TMP InputField 仅用于自定义分辨率宽高）；Dropdown/InputField 形态属于可选视觉打磨，未纳入本轮。
- 主题圆角/字段高/间距 token 已定义但未全部在构建器消费（当前 UI 为纯色直角 Image + 部分布局间距字面量）；如需完整视觉主题化，后续补 9-slice 圆角精灵与间距替换。
- Windows Player 抽检的安全区为整屏（`safe=0,0,1280,720`）；刘海/挖孔安全区由 EditMode 求解器矩阵与 PlayMode 断言覆盖，未在真机刘海设备上抽检（Android 真机验收按 Q4 不在 v1）。
- Player 构建体积因内嵌 CJK OTF/SDF 资产约增加 24MB（`NotoSansSC-Regular.otf` 16MB + 动态 SDF 8.2MB）；如后续发布包体积敏感，可改为按需字符集/精简字重或运行时外部字体，需另立条目。

## 结论

B3 通过：V7–V13 全部有可复跑证据，最终门禁 EditMode 65/65、PlayMode 15/15，Player V9/V12 通过且临时产物已清理；文档与证据索引已同步。

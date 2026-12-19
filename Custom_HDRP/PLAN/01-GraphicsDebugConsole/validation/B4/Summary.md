# B4 阶段验收摘要（W4）

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
基线：`b9e55f4` + 本轮 W4 工作区改动
Unity 路径：`D:/Program Files/Unity/Hub/Editor/2022.3.62f1/Editor/Unity.exe`

## 执行命令

```text
Unity.exe -batchmode -projectPath <proj> -executeMethod Glx.GraphicsDebug.Editor.DebugConsolePrefabBuilder.BuildMenu -quit \
  -logFile <proj>/Logs/GraphicsDebugConsole-builder-w4.log
Unity.exe -batchmode -projectPath <proj> -runTests -testPlatform EditMode \
  -testFilter Glx.GraphicsDebug.Tests.EditMode \
  -testResults <proj>/Logs/EditMode-w4.xml -logFile <proj>/Logs/GraphicsDebugConsole-editmode-w4.log
Unity.exe -batchmode -projectPath <proj> -runTests -testPlatform PlayMode \
  -testFilter Glx.GraphicsDebug.Tests.PlayMode \
  -testResults <proj>/Logs/PlayMode-w4.xml -logFile <proj>/Logs/GraphicsDebugConsole-playmode-w4.log
```

## 结果

| 项 | 结果 | 证据 |
|---|---|---|
| 编译 | EditMode/PlayMode 均 0 error（返回码 0） | 门禁日志 |
| EditMode | 66/66 passed，failed=0（新增 1 项） | `validation/B4/EditMode.xml` |
| PlayMode | 23/23 passed，failed=0（新增 8 项，含真实射线点击、Dropdown 弹层与顶部区域高度回归） | `validation/B4/PlayMode.xml` |
| TMP 缺字警告 | PlayMode 最终日志 0 条 | 门禁日志 |
| Prefab/Theme 重建 | `BuildMenu` 返回码 0；重建后主题资产与 3 张精灵 PNG 字节一致；Prefab 由 builder 重新生成（Unity 每次重建会重排对象 fileID/顺序），重建后全部 PlayMode 用例通过 | builder 日志、哈希对比、`validation/B4/PlayMode.xml` |
| V17（V9b 展开态开销） | 120 帧展开 Pipeline（29 字段）：111 帧 0 B；4Hz 刷新帧 9 帧（首帧 4602 B + 8×15023 B），刷新帧平均 16.672ms/最大 16.683ms；滚动 60 帧 56 帧 0 B、最大 16.750ms；`stateChanges=0 applyDelta=0` | `validation/V17/Summary.md`、`validation/V17/PlayerVerify.log` |
| V18（Coverage 开发包） | 构建 Succeeded errors=0；已覆盖 SSR 关→开成功、Busy/重建/渲染正常（1280×720 mean=0.1718 variance=0.0104）；未覆盖 SSRTransparent 被拒绝；标签/EditorPrefs/Coverage 恢复 | `validation/V18/Summary.md`、`validation/V18/PlayerVerify.log` |
| 清理/留存 | 临时探针/场景/构建输出/原始日志已清理；仅预期文件 + 2 既有噪声文件 | `validation/V13/Cleanup.md`（W4 记录） |

## W4 新增覆盖

- **主题 token 消费（P0）**：
  - `DebugUiTheme` 新增 `panelSprite/cardSprite/buttonSprite`；`DebugUiThemeBuilder` 生成三张 64×64 RGBA32 9-slice 圆角精灵（`Theme/Sprites/RoundedPanel.png`、`RoundedCard.png`、`RoundedButton.png`，border=radius+1，PPU=100，无 mipmap），已写入主题资产。
  - `DebugConsolePrefabBuilder` 为面板/卡片/行/按钮/输入框/Dropdown/Toast/Busy/Confirm 等应用对应 Sliced 精灵；间距/字段高/行高布局值改为读取主题 `spacing/fieldHeight/rowHeight` token。
  - PlayMode `PrefabUsesThemeSpritesAndLayoutTokens` 断言主题资产引用与 prefab Image 精灵/类型/布局参数；既有 R1–R9 响应式/布局用例全部回归通过。
- **Display/Pipeline 控件打磨（P0）**：
  - Display 页：帧率、VSync、全屏模式、分辨率改为 `TMP_Dropdown`（含当前未知值追加项、分辨率去重）；自定义宽/高改为 `TMP_InputField`，`onEndEdit`/`onSubmit` 双提交去重，范围 320–16384，非法显示本地化校验文本并回退；Busy 时禁用控件；保留快捷按钮与写后回读。
  - Pipeline 页：枚举字段改为 `TMP_Dropdown`（`InspectorEnumFieldView` 新文件），数值字段改为 `TMP_InputField`（`InspectorNumberFieldView` 重写，支持整数/小数、Min/Max 校验、提交后进入草稿、脏点/不可用原因）；`InspectorTreeView` 支持 bool/enum/number 模板分发。
  - 新增 `CompactRowLayout : MonoBehaviour, ILayoutGroup`，行级同时实现横排与 Compact 两行（标签在上/控件在下）布局并保留 MinTouch；`InspectorTreeView`/`DisplayPageView`/`PipelinePageView` 接入 `SetCompact`/`SetMinTouch`，`DebugUiInstaller` 按 `LayoutPlan` 应用。
  - 草稿/Apply/Reset/Restore 语义保持不变；PlayMode `DisplayDropdownsInputsAndBusyStateWork`、`PipelineEnumDropdownAndNumberInputUpdateDraftsWithValidation`、`CompactLayoutTurnsDisplayAndPipelineRowsIntoTwoLines` 覆盖。
- **4Hz 稳态发布（P1/V17）**：`DebugConsoleScheduler.PublishState` 仅在 `force` 或快照与当前不相等时替换/通知，并在构建后清脏；`DebugStateSnapshot.PerfSnapshotsEqual` 对不可用 Perf 的 NaN 比较相等（EditMode `IdleOverheadCoreTests.SnapshotsWithUnavailablePerfAreEqual`）。PlayMode `ExpandedPipelinePageSteadyStateDoesNotRepublishUnchangedState` 断言展开 Pipeline 稳态不重复发布/不触发变更事件。
- **V18 开发包验证（P1）**：按 Q2 显式选择 HDRP 资产并管理 `HDRP:IncludeInBuild` 标签生成 Coverage；Development Player 中已覆盖特性可写回重建并正常渲染，未覆盖特性仍被拒绝；构建后标签/EditorPrefs/覆盖恢复。
- **P2 owner 决策项（未实现，沿用 v1 范围）**：字体/包体精简（当前 CJK OTF + 动态 SDF 约 24MB）与 Android/IL2CPP 真机/安全区验收不在本轮 v1 实施范围内，待 owner 决策；v1 仍按 Q4 保留平台无关实现与安全区适配。
- **真实点击回归修复（W4 追加）**：
  - 现象：Prefab 拖入场景进入 PlayMode，悬浮球可打开面板，但面板内页签/按钮点击无效。
  - 根因：`DebugConsolePrefabBuilder` 将 `Backdrop` 创建在 `SafeRoot` 之后；UGUI 后兄弟节点绘制并优先接收射线。面板展开时 `Backdrop` CanvasGroup `blocksRaycasts=true`，全屏遮罩盖住 `SafeRoot`（面板/Toast/Confirm），真实点击顶部命中 `GraphicsDebugConsole(Clone)/Backdrop`（复现断言：`Panel click was blocked; top hit=GraphicsDebugConsole(Clone)/Backdrop`）。此前 15+5 项测试主要直接调用 `onClick.Invoke()`，未覆盖 GraphicRaycaster 真实射线路径。
  - 修复：`DebugConsolePrefabBuilder` 先创建 `Backdrop`（初始 `alpha=0, interactable=false, blocksRaycasts=false`）再创建 `SafeRoot`，与 DESIGN §5.1 层级一致：Backdrop → SafeRoot(Panel/Ball/Toast/Confirm) → TransitionOverlay/EventSystem/Services。重新运行 `BuildMenu` 生成 Prefab。
  - 回归：新增 PlayMode `RealPointerClicksReachBallTabsAndCloseButton`：经 `GraphicRaycaster.Raycast` + `ExecuteEvents.GetEventHandler<IPointerClickHandler>` 真实点击悬浮球打开面板，再点击 `TabButton2` 与 `CloseButton`，断言顶部命中不被 Backdrop 屏蔽、页签切换为 2、关闭成功。修复前该用例失败，修复后通过；最终门禁 EditMode 66/66、PlayMode 21/21。
- **Dropdown 弹层被面板遮挡修复（W4 追加）**：
  - 现象：点击 Display/Pipeline 的 Dropdown 后，选项列表被面板/状态栏盖住或只隐约可见，无法正常看到并点击选项。
  - 根因：`TMP_Dropdown.SetupTemplate` 在首次 Show 时将弹层 `Canvas.overrideSorting=true, sortingOrder=30000`，与本系统根 Canvas 的 `sortingOrder=30000` 相同；弹层 Canvas 与根 Canvas 同序导致列表绘制在根面板之下（探针观测：`list order=30000 override=True`，根 Canvas `order=30000`）。
  - 修复：新增 `Runtime/UI/Common/DebugDropdown.cs`（`TMP_Dropdown` 子类）覆写 `CreateDropdownList`，将弹层 Canvas `sortingOrder` 设为 `rootCanvas.sortingOrder + 10`（根 30000 → 弹层 30010，TMP 全屏 Blocker 自动为 30009 位于面板之上、弹层之下）；`DebugConsolePrefabBuilder` 所有 Dropdown 改用 `DebugDropdown` 并重建 Prefab。
  - 回归：新增 PlayMode `DropdownPopupRendersAbovePanelAndReceivesClicks`：真实射线点击打开 Display 帧率 Dropdown，断言弹层 Canvas `overrideSorting` 且 `sortingOrder > rootCanvas.sortingOrder`，在弹层选项中用 `EventSystem.RaycastAll` 射线点击 `90`，断言顶部命中属于 Dropdown List、发出 `SetTargetFrameRate=90` 命令且弹层关闭。修复前失败（`Expected: greater than 30000 But was: 30000`），修复后通过；最终门禁 EditMode 66/66、PlayMode 22/22。
- **顶部 Header/TabBar 区域高度被弹性拉伸修复（W4 追加）**：
  - 现象：面板 Header 与 TabBar 占据约一半面板高度，下方 Content/Inspector 只剩约 1/4 高度。
  - 根因：运行时探针显示 `Header=309.83`、`TabBar=297.83`、`StatusBar=285.83`（`LayoutElement` 明明设了 `min/pref=56/44/32`）。`LayoutElement.flexibleHeight` 默认 `-1` 会被布局系统忽略，而 Header/TabBar/StatusBar 自身挂有 `HorizontalLayoutGroup(childForceExpandHeight=true)`，其上报的 `flexibleHeight`（子控件数量）被 DebugPanel 的 VerticalLayoutGroup 当作弹性需求分配剩余空间，挤占 `Content`（仅剩 253.83）。
  - 修复：`DebugConsolePrefabBuilder.SetPreferredHeight` 统一写入 `flexibleHeight=0`，并对 ConfirmButtons、PresetRowTemplate、DisplayQuickRow、PipelineFooter、GroupHeaderTemplate、CreateCard、SetupTwoLineRow 等固定高度 LayoutElement 显式 `flexibleHeight=0`，确保固定高度区域不参与弹性分配；重新运行 `BuildMenu` 生成 Prefab。
  - 回归：新增 PlayMode `HeaderTabsAndStatusKeepCompactHeightForContent`：展开面板后断言 Header=`theme.rowHeight`(56)、TabBar=`max(44, fieldHeight)`、StatusBar=32、三者 `flexibleHeight=0`，Content 高度等于面板剩余高度且占面板 >75%（修复前约 22%，修复后约 88%）；最终门禁 EditMode 66/66、PlayMode 23/23。

## 已知限制

- Prefab 由 Unity `PrefabUtility.SaveAsPrefabAsset` 重新生成时对象 fileID/序列化顺序不保证字节级一致；每次重建后需通过 PlayMode 门禁验证结构与引用（本轮已通过）。主题资产与圆角精灵 PNG 重建前后字节一致。
- 4Hz 刷新帧仍有约 15KB 的托管分配（每 0.25s，约 60KB/s），刷新间隔帧为 0；属当前快照/视图刷新路径开销，已隔离在刷新帧且未影响帧时间（16.672ms 平均）。
- V17 分配读数使用 `ProfilerRecorder`（`GC Allocated In Frame`）而非 `GC.GetAllocatedBytesForCurrentThread()`：后者在本 Player 构建中对 64KB 自测分配仍返回 0，已通过自测行记录偏差依据。
- V18 探针未订阅门面 `Warning` 事件，未覆盖拒绝由 Player 日志行确认；后续如需要可扩展探针同时采集告警事件。
- 动态 SDF 字体资产在 PlayMode 字形补齐后会更新字形表/图集（本轮 `NotoSansSC-Regular SDF.asset` 新增约 613 行字形记录），随提交入库以保证中文文案直接可用。
- Windows Player 安全区抽检仍为整屏；刘海/挖孔真机与 Android/IL2CPP 按 Q4 不在 v1。

## 结论

B4 通过：W4 的 P0（主题 9-slice/间距 token 消费、Display/Pipeline Dropdown/InputField 与校验、Compact 两行布局）与 P1（V17 展开态开销、V18 Coverage 开发包验证）均有代码、PlayMode 用例与 Player 证据闭环；追加修复 `Backdrop` 层级遮挡真实点击、Dropdown 弹层 Canvas 同序被面板遮挡与顶部 Header/TabBar 被弹性拉伸挤占 Inspector 空间并纳入回归；最终门禁 EditMode 66/66、PlayMode 23/23；临时产物已清理；P2 owner 决策项保留待定。

# B5 阶段验收摘要（W5 · Volume 体积页）

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
Unity 路径：`D:/Program Files/Unity/Hub/Editor/2022.3.62f1/Editor/Unity.exe`

## 执行命令

```text
Unity.exe -batchmode -projectPath <proj> -executeMethod Glx.GraphicsDebug.Editor.DebugConsolePrefabBuilder.BuildMenu -quit \
  -logFile <proj>/Logs/GraphicsDebugConsole-builder-volume.log
Unity.exe -batchmode -projectPath <proj> -runTests -testPlatform EditMode \
  -testFilter Glx.GraphicsDebug.Tests.EditMode \
  -testResults <proj>/Logs/EditMode-volume.xml -logFile <proj>/Logs/GraphicsDebugConsole-editmode-volume.log
Unity.exe -batchmode -projectPath <proj> -runTests -testPlatform PlayMode \
  -testFilter Glx.GraphicsDebug.Tests.PlayMode \
  -testResults <proj>/Logs/PlayMode-volume.xml -logFile <proj>/Logs/GraphicsDebugConsole-playmode-volume.log
```

## 结果

| 项 | 结果 | 证据 |
|---|---|---|
| 编译 | 0 error（builder / EditMode / PlayMode 返回码 0） | 门禁日志 |
| Prefab 重建 | `BuildMenu` 返回码 0；Prefab 含 `VolumePage`、`TabButton4`、`VolumeTreeView` | builder 日志、Prefab |
| EditMode | 73/73 passed，failed=0（新增 7 项 VolumeBackendTests） | `validation/B5/EditMode.xml` |
| PlayMode | 26/26 passed，failed=0（新增 3 项 VolumePageTests） | `validation/B5/PlayMode.xml` |
| TMP 缺字警告 | PlayMode 日志 0 条（`●/○` 与中文“体积”无缺字） | 门禁日志 |
| 异常日志 | PlayMode 日志无 Exception/NullReference/ArgumentException | 门禁日志 |

## W5 新增覆盖

- **Core 契约**：新增 `VolumeSnapshot / VolumeItemViewState / VolumeFeatureViewState` 并纳入 `DebugStateSnapshot` 值比较；`RpFieldDescriptor` 增加向后兼容的 `EditCommand / EditPhase / CommandKeyPrefix`（默认 `EditRpField`/`Pipeline`/`rp:`，既有 RP 视图与测试不变）；新增命令 `EditVolumeField / RestoreVolumeEdits / SetVolumeScanning`（均 Immediate）。
- **Runtime `VolumeBackend`**：
  - 使用 `FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None)` 扫描当前场景全部 Volume（含禁用组件与非激活 GameObject），按层级路径稳定排序。
  - 可编辑 Volume 属性：`Enabled / Global / Weight(0–1) / Priority(±10000) / BlendDistance(0–10000)`；可编辑每个 Feature 的 `Active` 与参数。
  - 参数支持 Bool / Int / Float / Enum（含 `Clamped*` 的 min/max 校验与 HDRP 自定义枚举参数），修改自动置 `overrideState=true` 并以 `●/○` 在行首指示；Color / Vector / Texture / Object 参数 v1 只读展示（`N/A`/格式化字符串）。
  - Profile 编辑先创建 `VolumeProfile` 运行时深拷贝并通过 `volume.profile` 赋值，不修改 `sharedProfile` 资产；首次编辑前记录属性与原内部 Profile 引用（兼容场景中已存在的运行时 Profile），`RestoreVolumeEdits` 或控制台 `Shutdown` 时恢复属性、还原内部 Profile 引用并销毁运行时副本。
  - `ScanningEnabled` 仅在 Volume 页签可见时开启（`SetVolumeScanning`），面板收起/其它页签不扫描场景。
- **UI / Prefab**：
  - 新增第 4 个页签“体积 / Volume”（索引 3），工具页顺延至索引 4；`DebugPanelView/TabBarView` 扩为 5 页，`DebugUiInstaller` 更新绑定、MinTouch/Compact 布局与页签流控索引；既有 `ResponsivePrefabTests` 工具页签改为 `TabButton4`。
  - 新增 `VolumePageView` 与 `VolumeTreeView`：三层折叠树 `Volume（属性）→ Feature（Active/参数数）→ 参数行`，复用既有 Inspector 行模板；顶部摘要卡显示 Volume/已修改数量与“仅运行时副本、不写回资产”提示，底部“恢复原始”按钮。
- **测试**：
  - EditMode `VolumeBackendTests` 7 项：属性/Feature/参数类型枚举与只读标记、禁用/非激活扫描与排序、即时编辑 + 运行时克隆隔离 + 恢复、既有内部 Profile 还原、只读/未知字段拒绝且不创建副本、扫描开关、命名格式化。
  - PlayMode `VolumePageTests` 3 项：5 页签顺序与 `VolumePage` 切换、Volume 树渲染与即时命令/Dropdown/恢复按钮、经真实调度器扫描场景 Volume 并完成属性/参数编辑与恢复。

## 已知限制（v1 范围）

- 非标量参数（Color / Vector2/3/4 / Texture / Object）暂为只读展示，可后续扩展为专用编辑行。
- 参数暂不支持在面板中关闭 `overrideState`；编辑值时自动开启，并展示 `●/○` 状态。
- 仅扫描已加载场景中的 `Volume` 组件，不包含 Project 资产或未加载场景中的 Volume。
- Volume 修改为即时应用，无草稿/Apply 流程；通过底部“恢复原始”或退出控制台恢复。

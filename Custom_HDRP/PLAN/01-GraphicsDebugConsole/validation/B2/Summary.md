# B2 阶段验证摘要

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
基线：`3e30bdb` + 本轮 W2 工作区改动

## 执行命令

```text
Unity.exe -batchmode -projectPath <proj> -runTests -testPlatform EditMode \
  -testFilter Glx.GraphicsDebug.Tests.EditMode \
  -testResults <proj>/Logs/EditMode-gate2.xml -logFile <proj>/Logs/GraphicsDebugConsole-editmode-gate2.log
Unity.exe -batchmode -quit -projectPath <proj> \
  -executeMethod Glx.GraphicsDebug.Editor.FeatureCoverageGenerator.RebuildMenu \
  -logFile <proj>/Logs/GraphicsDebugConsole-generator.log
Unity.exe -batchmode -quit -projectPath <proj> \
  -executeMethod Glx.GraphicsDebug.Editor.DebugConsolePrefabBuilder.BuildMenu \
  -logFile <proj>/Logs/GraphicsDebugConsole-builder.log
Unity.exe -batchmode -projectPath <proj> -runTests -testPlatform PlayMode \
  -testFilter Glx.GraphicsDebug.Tests.PlayMode \
  -testResults <proj>/Logs/PlayMode-gate.xml -logFile <proj>/Logs/GraphicsDebugConsole-playmode-gate.log
```

## 结果

- **编译**：Editor 程序集编译 0 error（首次修复 `SystemInfoSnapshot` 歧义、测试 asmdef `UnityEngine.UI`/HDRP 引用与 `RpFieldDescriptor.Editable` 后通过）。
- **EditMode**：`EditMode.xml`，total=58、passed=58、failed=0（WP-A 16、WP-B 15、WP-C 14、WP-D 13；新增 `RuntimeDraftTests` 5 项覆盖草稿存储/只读拒绝/快照 IsDirty/枚举名/未覆盖特性拒绝）。
- **Feature Coverage**：`FeatureCoverageGenerator.RebuildMenu` 返回码 0，4 个 HDRP 资产并集：Balanced / High Fidelity / Performant / HDRenderPipelineAsset；覆盖 15 项 Feature（Decals、Distortion、DitheringCrossFade、LightLayers、MotionVectors、RT、ShadowMask、SSAO、SSGI、SSR、SubsurfaceScattering、TransparentBackface、TransparentPostpass/Prepass、Volumetrics）。
- **Prefab Builder**：返回码 0，重建 `Prefabs/GraphicsDebugConsole.prefab`（四页静态骨架、模板、Footer、HUD、StatusBar、Toast/Confirm/Transition 引用，覆盖率资产序列化引用已写入 Prefab）；无 Missing 脚本引用（PlayMode 日志 0 条 missing script）。
- **PlayMode**：`PlayMode.xml`，total=8、passed=8、failed=0：prefab 实例化/EventSystem/核心视图、悬浮球点击展开与页签/关闭、Quality 预设行、横竖屏 5 次折叠重排保留 Tab/草稿/节点数、Tools 页 HUD 开关与退出确认取消；另含 V7 真实资产切档与 RP 草稿 Apply/Restore 端到端 2 项（详见 `validation/V7/Summary.md`）。

## W2 实现要点

- **草稿模型**：`HdrpPipelineBackend` 按资产保存草稿；`EditRpField` 校验只读与 Feature Coverage（关→开未覆盖拒绝并告警），`ResetRpDrafts` 清空，`ApplyRpEdits` 以当前资产设置为基准写回一次并清空草稿；`DebugStateBuilder` 输出 `PendingValue/IsDirty/AnyDirty`。
- **Q1 只读分组**：DynamicRes/Rendering/Scalable 使用只读描述符与只读行模板；编辑组为 LightLoop/Shadows/PostProcess/Decals/Features。
- **Q2 拒绝路径**：未覆盖特性草稿被拒绝；Pipeline 页顶部显示 Feature Coverage 未声明数量提示；字段行禁用并显示原因。
- **Q3 恢复路径**：`DebugConsoleBootstrap.Shutdown/OnApplicationQuit/OnDestroy` → Scheduler Shutdown：恢复被改写 RP 资产原始设置、初始 Quality 档、帧率/VSync，不强制恢复分辨率。
- **警告与 Toast**：Backend/Quality/Display 告警统一经 `DebugConsoleScheduler.Warn` 去前缀后触发 `Warning` → `ToastView`；Pipeline 重建确认超时仍经 Core Warning 路径。

## 已知问题 / 未在本轮闭环

- **中文字体缺失**：项目仅有 LiberationSans SDF（无 CJK 字形），中文文案触发 TMP 缺字警告并显示为占位符（PlayMode 日志 2271 条字形警告，不阻断测试）。需 owner 决定在 Theme 接入中文字体资产或切换英文文案。
- **控件形态**：Display/Pipeline 的枚举/数值控件以“上一项/下一项”步进与循环按钮实现（未使用 TMP Dropdown/InputField 组合），功能等价；`TMP_InputField` 仅用于自定义分辨率宽高。
- **W3 待做**：Editor PlayMode 真实资产切档/RP Apply 重建 E2E（V7）、Windows Player 构建与冒烟（V8）、空闲开销（V9）、负向降级（V10）、Player 分辨率切换抽检与 V13 清理清单；B2 仅覆盖 V6/V12 的 prefab/响应式基础用例。
- 工作区保留 `DefaultSettingsVolumeProfile.asset` 与 `GraphicsSettings.asset` 的换行噪声改动，未纳入本轮变更。

# V13 清理与留存核对

日期：2026-12-19
范围：W2 + V7 + V8 工作区改动

## 留存（入库）

- 插件实现：`Assets/Plugins/Glx.GraphicsDebugConsole/**`（Runtime/Services/Backends/Scheduling/UI/Inspector/Views/Common、Editor、Tests、Config/DebugFeatureCoverage.asset、Prefabs/GraphicsDebugConsole.prefab、对应 `.meta`）。
- 计划与证据：`PLAN/01-GraphicsDebugConsole/docs/**`、`validation/B1|S4|B2|V7|V8/**`（摘要 + 测试 XML + 脱敏导出样本）。
- 不入库：`Logs/**` 原始 Unity/Player 日志与构建输出、`Library/**`、`Builds/**`、本地 `%LOCALAPPDATA%` 导出文件。

## 清理记录

- Player 冒烟临时产物已删除：`Runtime/Smoke/**`（含 `.meta`）、`Editor/PlayerSmokeHarness.cs(.meta)`、`Smoke/PlayerSmoke.unity` 及目录（含 `.meta`）、`Logs/PlayerSmoke/**` 构建输出、本地导出的 `gdc_20261219-040534.log`。
- V8 导出样本已脱敏（device/cpu/gpu 字段替换为 `<redacted>`）后归档为 `validation/V8/ExportSample.log`。
- S4/B1 临时 harness、场景对象与 Player 构建输出此前已清理，无残留。
- `GraphicsDebugConsole.prefab` 为 Editor 构建器生成物；`git diff --check` 仅报告 Unity YAML 既有格式（`m_Name:`/`m_EditorClassIdentifier:` 行尾空白）与仓库配置的 CRLF 提示，非手工空白错误，不修改生成物 YAML。
- 工作区 `DefaultSettingsVolumeProfile.asset` 与 `GraphicsSettings.asset` 仅有换行状态噪声，未纳入本轮改动。

## 测试收尾

- 所有 PlayMode 测试通过 `UnityTearDown` 销毁 Prefab 实例并恢复初始 Quality 档位与 HDRP 资产内存设置（V7 已断言恢复后值等于基线）；EditMode 测试仅操作值拷贝/草稿字典，不写磁盘资产。
- 本轮无未恢复的资产或场景改动。

## 状态

- `git status` 仅包含上述插件实现、生成物、测试、计划文档与证据文件，以及 2 个既有换行噪声文件。
- 尚未执行：V9 空闲开销测量（I4）、V10 非 HDRP 管线负向用例（无覆盖资产与无 IngameDebugConsole 回退已在 EditMode/V8 覆盖）、可选只读审查子代理。

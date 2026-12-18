# B1 阶段验证摘要

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12

## 已完成

- Unity 批处理编译通过：`validation/B1` 前置编译日志最终返回码 0，Runtime asmdef 已位于插件 `Runtime/` 根目录，Editor 直接引用 Core/UI/Runtime、HDRP Runtime/Editor、Core Runtime/Editor、UGUI、TMP。
- EditMode 过滤测试通过：`EditMode-v14.xml`，`total=31`、`passed=31`、`failed=0`。
  - WP-A：命令合并、调度状态机、质量档映射、FPS/日志格式。
  - WP-B/V14：Coverage Gate 与 `HDRP:IncludeInBuild` 标签保留/撤销规则。
  - WP-C：响应式布局矩阵、布局断点、MinTouch、文本缩放、异常输入。
  - WP-D：性能采样、系统信息刷新、日志导出、退出服务。
- Feature Coverage 生成器通过：`FeatureCoverageGenerator.RebuildMenu` 返回码 0，生成 `Config/DebugFeatureCoverage.asset`，记录 4 个 HDRP 资产及当前资产并集 Feature。
- Prefab Builder 通过：`DebugConsolePrefabBuilder.BuildMenu` 返回码 0，生成 `Prefabs/GraphicsDebugConsole.prefab`；日志无异常。

## S4 写回→重建

- S4 报告已归档：`validation/S4/Report.md`。
- Editor PlayMode：`RESULT=confirmed`，第 3 个观察帧确认；第 2 个观察帧执行受控 self-assignment；15 帧超时窗口。
- Windows Player：`RESULT=confirmed`，第 1 个观察帧确认；无需受控刷新；15 帧超时窗口。
- 两种运行方式均在结束时恢复会话 baseline，临时 spike 脚本、场景对象和 Player 构建输出已清理。

## B1 结论

- W1 门禁证据、S4 双端实测和临时产物清理均已完成；`git diff --check` 无错误，工作区只保留插件实现、计划文档和摘要/XML 证据等预期变更。

## 备注

首次未过滤的 EditMode 运行包含 HDRP 包测试，结果为工程总计 268 项，其中 GraphicsDebugConsole 自有程序集 29 项；该结果不作为本系统门禁依据。过滤运行只选择 `Glx.GraphicsDebug.Tests.EditMode`。

# S4 写回→重建 Spike 报告

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12

## Editor PlayMode

执行记录：本节归档关键日志行；原始 Unity 日志已按规则清理。

- 运行方式：Unity batchmode，`Glx.GraphicsDebug.Editor.S4.S4SpikeHarnessWindow.RunBatchSpike`，内存临时场景，不保存场景或资产。
- 基线：`AssetId=724`，`GraphicsPipelineId=724`，`OnValidateGate=True`。
- 写回：第 1 帧写入 `currentPlatformRenderPipelineSettings`，`OnValidateGate=True`。
- 第 2 帧：尚未确认管线实例变化。
- 第 3 帧：执行受控 self-assignment 刷新。
- 第 4 帧：确认 `RenderPipelineManager.currentPipeline` 变为 `UnityEngine.Rendering.HighDefinition.HDRenderPipeline`，`PipelineChanged=True`、`AssetActive=True`。
- 结果：`RESULT=confirmed framesObserved=3 timeoutFrames=15 refreshAttempted=True`。
- 恢复：第 4 帧恢复 baseline。

### Editor 结论

Editor PlayMode 中，写回会触发 HDRP 管线重建；本次运行在受控刷新后第 3 个观察帧确认。Runtime 实现保留 15 帧超时，并在第 2 个观察帧执行一次受控 self-assignment；写回和恢复都必须基于会话 baseline，不能保存磁盘资产。

## Windows Player

执行记录：本节归档关键日志行；原始 Unity 日志已按规则清理。

- 运行方式：Windows Standalone Development Player，使用临时空场景和同一 spike probe；Player 启动后自动运行并退出。
- 基线：`AssetId=106`，`GraphicsPipelineId=106`，`RenderPipelineType=null`，`OnValidateGate=True`。
- 写回：第 1 帧写入 `currentPlatformRenderPipelineSettings`，`OnValidateGate=True`。
- 第 1 个观察帧：`RenderPipelineManager.currentPipeline` 变为 `UnityEngine.Rendering.HighDefinition.HDRenderPipeline`，`PipelineChanged=True`、`AssetActive=True`。
- 受控刷新：未执行，`refreshAttempted=False`。
- 结果：`RESULT=confirmed framesObserved=1 timeoutFrames=15 refreshAttempted=False`。
- 恢复：第 2 帧恢复 baseline。

### Windows Player 结论

Windows Player 中，写回会触发 HDRP 管线重建，并在第 1 个观察帧确认；本次运行无需受控 self-assignment。恢复基于会话 baseline 完成。

## S4 结论

Editor PlayMode 与 Windows Player 均确认写回能够触发 HDRP 管线重建。Runtime 保留 15 帧确认超时，并在第 2 个观察帧仍未确认时执行一次受控 self-assignment；写回和恢复都基于会话 baseline，不保存运行时修改到磁盘资产。

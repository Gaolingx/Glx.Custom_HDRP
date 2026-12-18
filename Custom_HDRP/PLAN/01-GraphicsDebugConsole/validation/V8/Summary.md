# V8 Windows Player 构建与冒烟

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
基线：`3e30bdb` + 本轮 W2/W3 工作区改动

## 构建

- 方式：临时 `PlayerSmokeHarness.Build`（Editor）创建内存场景：Prefab 实例 + `PlayerSmokeProbe`，构建后立即清理临时脚本/场景。
- 命令：`Unity.exe -batchmode -quit -projectPath <proj> -executeMethod Glx.GraphicsDebug.Editor.PlayerSmokeHarness.Build`
- 结果：`SMOKE_BUILD_RESULT=Succeeded errors=0 size=143785568`（StandaloneWindows64 Development），返回码 0；无 UnityEditor 引用泄漏编译错误。

## 运行冒烟

- 命令：`Logs/PlayerSmoke/Smoke.exe -screen-width 1280 -screen-height 720 -screen-fullscreen 0 -logFile <proj>/Logs/GraphicsDebugConsole-player-run.log`
- 进程退出码：0（`SMOKE_RESULT=pass`）。
- 探针步骤（Player 日志）：
  - `bootstrap=True eventSystem=True`
  - `views=True`（DebugPanel / Quality / Display / Pipeline / Tools 视图均实例化）
  - `tabs=True`（Pipeline → Tools 页签切换）
  - `hud=True`（PerfHUD 开关往返）
  - `confirm=True`（退出确认打开 + Cancel 关闭，未触发实际退出）
  - `export=True`：点击 Export Logs 后文件存在且含头部 `=== GLX GraphicsDebugConsole log export ===`；场景中无 IngameDebugConsole 实例，走自有 ring buffer 回退路径（V10 部分覆盖）。
- 导出样本头部见 `ExportSample.log`（设备/CPU/GPU 字段已脱敏）。
- Player 日志无 Exception/NullReference；含 766 条 TMP 中文字形缺失警告（已知限制，见 B2 Summary）。

## 清理

- 临时 `Runtime/Smoke/PlayerSmokeProbe.cs`、`Editor/PlayerSmokeHarness.cs`、临时场景 `Smoke/PlayerSmoke.unity`、`Logs/PlayerSmoke` 构建输出与本地导出文件均已删除；`git status` 无残留。

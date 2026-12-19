# V12 Player 真实窗口 / 分辨率抽检

日期：2026-12-19
工程：Unity 2022.3.62f1 / HDRP 14.0.12
基线：`c3eb33d` + 本轮 W3 工作区改动
平台：Windows Standalone Development Player（`StandaloneWindows64`，窗口模式）

## 执行方式

- 临时 `PlayerVerifyHarness.Build` 生成仅含 Prefab 实例 + `PlayerVerifyProbe` 的临时场景并构建 Player；构建结果 `GDC_VERIFY_BUILD result=Succeeded errors=0 size=164480940`。
- 运行命令：

```text
Logs/PlayerVerify/Verify.exe -screen-width 1280 -screen-height 720 -screen-fullscreen 0 \
  -logFile <proj>/Logs/GraphicsDebugConsole-player-verify-run.log
```

- 进程退出码：`0`；结果：`GDC_VERIFY_RESULT=PASS checks=90 failed=0`；TMP 缺字警告 `0` 条；无 Exception/NullReference。
- 原始 GDC 行已脱敏抽取至 `PlayerVerify.log`；临时探针、临时场景、`Logs/PlayerVerify` 构建输出与原始日志测后已删除。
- 启动环境：`GDC_ENV screen=1280x720 dpi=168 scale=0.667 safe=0,0,1280,720 targetFps=-1 vsync=1 locale=Chinese`。

## 分辨率序列与结果

每轮使用 `Screen.SetResolution(w,h,FullScreenMode.Windowed)`，等待真实 `Screen.width/height` 与 4 帧；每轮断言（全部 PASS）：

- `_applied`：实际分辨率等于请求；
- `_layout_once`：非首轮每次分辨率变化恰好触发 1 次布局重算；首轮 1280×720 在探针启动前已由启动流程完成 1 次布局（`startupApplies=1`，切换期间 0 次额外重算）；
- `_mode`：`CurrentPlan` 与 `ResponsiveLayoutSolver.Solve(controller.ReadMetrics())` 的 Mode/PanelSize/PanelAnchoredPosition 一致；
- `_safe_anchor`：SafeRoot 锚点匹配 `Screen.safeArea / Screen` 且屏幕矩形位于安全区内；
- `_collapsed_no_raycast`：面板收起时 `blocksRaycasts=false`（R7）；
- `_ball_inside_safe`：悬浮球在安全区与 SafeRoot 内、吸附 X 与期望一致、可射线拦截（R1/R2/R4）；
- `_hud_inside_safe`：PerfHUD 显示时在安全区内；
- `_toast_inside_safe`：ToastLayer 与 ToastItem 均在安全区内；
- `_confirm_inside_safe` / `_confirm_closed`：ConfirmDialog 卡片居中且在安全区/SafeRoot 内，宽度 ≤ `min(420, 0.92*safeWidthUi)`，取消后关闭；
- `_busy_overlay_blocks`：TransitionOverlay 显示时可拦截、隐藏后关闭（R7）；
- `_panel_inside_safe`：展开面板位于安全区/SafeRoot 内，边距（横屏右边距/竖屏底边距）符合 `PanelMargin ± 1.5` UI 单位，`sizeDelta` 与 `anchoredPosition` 等于计划值，屏幕尺寸不超过安全区（R1/R2/R4/R6）；
- `_ball_hidden_expanded`：面板展开时球隐藏且不可点（R7）；
- `_chrome_inside_panel`：Header/TabBar/StatusBar/Content 均在面板矩形内；
- `_pipeline_footer_inside_panel`：Pipeline Footer 与 Apply 按钮在面板及安全区内；
- `_collapsed_after_close`：关闭后恢复收起且不拦截射线；
- `_steady_no_recalc`：切换并收起后 10 帧额外重算 0 次；
- `GDC_R8_*`：10 帧稳态托管分配 0 B；
- `v12_node_count_stable`：全过程节点数 446 → 446，无重建/泄漏；
- `player_language_toggle`：`zh=图形调试` → `en=Graphics Debug` → 回中文通过。

| 轮次 | 请求分辨率 | Canvas scale | 计划（UI 单位） | 屏幕实测关键值 | 判定 |
|---|---|---|---|---|---|
| 1 | 1280×720 | 0.667 | LandscapeDrawer，面板 680×993.6，边距 12，MinTouch 75.6 | 面板 `[818.7,28.8 453.3×662.4]`；球 `50.4×50.4` 于 `[1218.9,334.8]`；HUD `[8,680 413.3×32]`；Toast `[466.7,16 346.7×29.3]`；Confirm `[500,286.7 280×146.7]` | ✅ 19/19 |
| 2 | 1024×768 | 0.616 | LandscapeDrawer，面板 680×1147.31，边距 12，MinTouch 81.84 | 面板 `[597.8,30.7 418.8×706.6]`；球 `[963.7,358.8 50.4×50.4]`；Toast `[351.9,14.8 320.2×27.1]`；Confirm `[382.7,316.3 258.7×135.5]` | ✅ 19/19 |
| 3 | 800×600 | 0.481 | LandscapeDrawer，面板 680×1147.31，边距 12，MinTouch 104.75 | 面板 `[467.1,24 327.2×552]`；球 `[741.9,274.8 50.4×50.4]`；Toast `[274.9,11.5 250.2×21.2]`；Confirm `[299,247.1 202.1×105.8]` | ✅ 19/19 |
| 4 | 600×800 | 0.481 | PortraitSheet，面板 1231.08×1197.19，底边距 8，bottomSheet=true，MinTouch 104.75 | 面板 `[3.8,3.8 592.3×576]`；球 `[541.9,374.8 50.4×50.4]`；Toast `[174.9,11.5 250.2×21.2]`；Confirm `[199,347.1 202.1×105.8]` | ✅ 19/19 |
| 5 | 1280×720 | 0.667 | 与第 1 轮完全一致（含 Plan/Screen），切换触发 1 次重排 | 面板 `[818.7,28.8 453.3×662.4]`；其余同第 1 轮 | ✅ 19/19 |

完整 90 项 PASS 行见 `PlayerVerify.log`。

## 抽检发现并修复的缺陷

首轮 Player 抽检出现 5 项 `_panel_inside_safe` 失败：面板尺寸/位置在非 1080p 分辨率下只有设计比例的一部分（1280×720 面板屏幕高 441.6px，仅占 61%；600×800 仅 34%）。

- **根因**：`ResponsiveLayoutController.ReadMetrics()` 读取 `CanvasScaler.scaleFactor`。UGUI 在 `ScaleWithScreenSize` 模式下 `CanvasScaler.SetScaleFactor` 只更新 `Canvas.scaleFactor`，`CanvasScaler.scaleFactor` 字段（`m_ScaleFactor`）保持序列化初值 1；因此玩家分辨率下求解器把屏幕像素当成 UI 单位，布局计划高/宽度偏小。
- **修复**：`ResponsiveLayoutController` 改为读取所属 `Canvas.scaleFactor`（缓存 Canvas，回退 `CanvasScaler.scaleFactor`），并处理非正/NaN/Inf。修复后求解器使用真实 UI 参考单位（1280×720 → 1920×1080 UI 空间），面板高度恢复 `0.92*safeHeight`（993.6 UI / 662.4 px），竖屏宽/高与边距同样符合 §5.7 公式。
- **回归**：新增 PlayMode 用例 `ResponsivePrefabTests.LayoutMetricsUseCanvasScaleFactor`（断言 `controller.ReadMetrics().ScaleFactor == canvas.scaleFactor` 且 `CurrentPlan` 与 `Solve(metrics)` 一致）；最终门禁 15/15 通过。

## 结论

V12 通过：5 轮真实窗口分辨率切换 90/90 检查全部通过，R1/R2/R4/R7/R8 在实际 Player 中满足；切换后布局精确应用一次、节点数不增长、稳态 0 分配；首轮发现的缩放缺陷已修复并纳入回归。

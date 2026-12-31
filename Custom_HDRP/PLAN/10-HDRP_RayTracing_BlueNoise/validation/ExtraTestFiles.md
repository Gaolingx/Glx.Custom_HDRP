# BN 额外测试文件清单（`BN-SCOPE-01` §3.1 第 3 条）

除契约显式列出的 `RRCallsiteTests.cs` 与 `RRBranchTests.cs` 外，实施前全仓 grep 确认以下测试文件引用了被更名探针字段，须同步更新并在提交说明中列出：

- `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Tests/PlayMode/WP-G/ProductionGuideCaptureTests.cs`
  - 原因：引用被更名探针字段 `rtgiQualitySampleFrame`（Quality RTGI 分支观测断言与日志），同步改为 `probe.qualityDirectionSampleIndexBase`（noisy/RR 为 `(int)(F & 0x7fffffff)`，Classic 为 `_RaytracingFrameIndex * gi.sampleCount`）与新增 `probe.qualityDirectionSampleDimBase`（noisy 72 / Classic 0）。
  - 其余生产代码、插件程序集或其它测试文件无被删采样符号引用。

另注（白名单内 `RRBranchTests.cs`）：
- 仅在 `MeasureFreshNoisyShadow`（B7 阴影探针方法，非 `BNB2*`/`BNB3*` 采集方法）中将旧字段 `probe.rrShadowSampleFrame` 断言改为新字段 `directionSampleIndexBase`（反射读取）与 `directionSampleDimBase`，消除悬空编译引用；`CaptureBN` 及全部 `BNB2*`/`BNB3*` 采集代码与基线采集轮次保持逐字节等价语义（仅方法体位置未动，文件 SHA256 因该处断言更新而改变并如实记录）。

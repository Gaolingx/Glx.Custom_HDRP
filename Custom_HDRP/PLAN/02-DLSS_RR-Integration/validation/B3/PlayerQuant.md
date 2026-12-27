# Development Player RR opt-in Present1 定量补充（2026-12-27）

**判定：补充测量 PASS（仅 Present1 呈现节奏与 CPU 调用时长；T11 仍 PARTIAL）。** 对既有 Development Player 显式 opt-in RR 运行（[PlayerRun05.log](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05.log)，1370 个成功 RR 帧）的 Player host 自动生成 `Dxgi.csv` 做离线复算，得到真实 Player 运行中的 Present1 呈现节奏与调用开销数据；不改生产接线、不重跑既有切片、不代替 Player 画面/亮度/三路对照或 Release 验收。

## 证据与复算

- 证据目录：`E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05-PlayerHostLogs/`（由 Player host 临时日志目录归档，[Dxgi.csv](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05-PlayerHostLogs/Dxgi.csv)、[sl.log](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05-PlayerHostLogs/sl.log)、[Evidence.sha256](file:///E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05-PlayerHostLogs/Evidence.sha256) 2/2 一致）。
- 运行条件沿用既有 `PlayerBuild05` / `PlayerRun05`：Development Player、D3D12 debug layer、1280×720、`-glxRRPlayerHost -glxRRMode=RayReconstruction`、RTX 5060 Ti、Streamline v2.14.16.b742680bf（sl.log 记录）锁版 dev SDK。
- 工具：[Measure-PlayerPresent.py](Measure-PlayerPresent.py)（stdlib-only，只读 `Dxgi.csv`）；命令：`python validation/B3/Measure-PlayerPresent.py --json validation/B3/PlayerQuant.json --txt validation/B3/PlayerQuant.txt`。
- 结果：**7/7 检查通过，`verdict=PASS`**（[PlayerQuant.json](PlayerQuant.json) / [PlayerQuant.txt](PlayerQuant.txt)）：`Present1 begin/end` 各 1505 条、单进程、`width/height=1280/720`、Streamline `common-before/after` 各 1381 条。

## 测量结果（Present1 轨迹，1280×720）

| 指标 | 数值 |
|---|---|
| Present1 序列 / 总跨度 | 1505 sequences / 27.366 s |
| 平均 presentation 频率 | 54.996 presents/s |
| Present→Present 间隔（全段） | mean 18.1951 / p50 16.6450 / p95 17.8451 / p99 18.3824 / max 2103.7413 ms |
| Present→Present 稳态（自 presentCount≥170，排除启动期 2 次尖峰） | mean 16.7066 / p50 16.6443 / p95 17.8151 / p99 18.1703 / max 75.2881 ms |
| 启动期尖峰 | 2103.7413 ms（158→159）、159.3929 ms（162→163） |
| Present1 CPU 调用时长（end-begin） | mean 0.1725 / p50 0.1622 / p95 0.2190 / max 1.6229 ms |

- 稳态 p50 16.644 ms 对应约 60.08 presents/s，p95 17.815 ms；启动期 2 次尖峰来自 RR 首帧/资源注册前后，稳态段无 >100 ms 间隔。
- 证据中 `common-before/after` 1381 对标记覆盖 RR host 活动期间（1370 个成功 RR 帧 + 注册/清理前后若干帧）；与 PlayerRun05 日志的 1370 成功 RR 帧和退出码 0 一致归档，不把二者强行逐帧等同。

## 范围与未覆盖（T11 仍 PARTIAL）

- 本测量仅说明 Development Player RR opt-in 运行在 1280×720 D3D12 debug layer 下的呈现节奏与 Present1 CPU 调用时长；**不是 GPU 级隔离开销**，无帧时间/GPU 瓶颈归因，也无 Classic lane 或 Release 对比。
- 无 Player 画面/亮度（C-VAL-01 item 8）、三路对照、透明/运动验收；无 SR lane；`unloadResult=1` 维持已知 PARTIAL 延后。
- 结论：[Player.md](Player.md) T11 保持 **PARTIAL**；本切片作为 Player 定量补充证据签收，不替代 Player 画质/Release 正式验收。

# B3 性能 / VRAM / 稳态验收状态（任务 V9 / T12）

**判定：FAIL（未测量，缺证据）；不以此前向推断性能通过。** 基线 `1109b3b`，2026-12-27。

## 现状

- 当前仓内/外置证据目录未找到 Classic/SR/RR 的帧时间 CSV、GPU 主要开销记录、`slDLSSDGetState` VRAM 序列、稳定段托管 GC Alloc/frame 对比或 1000 帧稳态数据。
- 现有运行日志可证明功能链路（例如 Development Player `PlayerRun05.log` 记录 1370 个成功 RR 帧并正常退出；Game View LocalPass 记录 2 轮各 4 帧成功），但不含可复算的帧时间/VRAM/GC 统计，不能替代 T12。
- 不得以“1440p/1080p 预览可运行”或日志帧数推断性能/显存稳态通过；也不以性能为由跳过功能 gate。

## 待补验收（下一授权会话）

- 对比 Classic/SR/RR 的帧时间、GPU 主要开销与 `slDLSSDGetState` VRAM；记录 guide/副本显存占用、分辨率与场景条件。
- 稳态段托管 GC Alloc/frame 与基线差 ≤ 1 KB；无每帧托管泄漏/资源重复分配；按 C-VAL-01/任务 V9 产出 CSV 与可复算摘要。
- 1000 帧稳态运行无崩溃/device removed（L5），与运行日志/回执一并归档。
- 结果写入 `validation/B3/Perf` 新增 Run 证据并引用原始 CSV/SHA-256；本轮不改代码、不伪造数值。

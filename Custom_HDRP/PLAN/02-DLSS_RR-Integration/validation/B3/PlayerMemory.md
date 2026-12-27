# Development Player 退出内存快照补充（2026-12-27）

**判定：PARTIAL（离线快照分析完成；T11/T12 内存与泄漏口径仍未证实）。** 从既有 `PlayerRun05.log` 解析 Unity 退出 `MemoryLeaks` 记录与分配器峰值，补充 Development Player RR opt-in 运行的退出内存事实；不改生产接线、不重跑既有切片、不代表逐帧泄漏序列或 RR 专属归因。

## 工具与命令

- 脚本：[Analyze-PlayerMemory.py](Analyze-PlayerMemory.py)（stdlib-only，只读 `E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05.log`）。
- 命令：`python validation/B3/Analyze-PlayerMemory.py --json validation/B3/PlayerMemory.json --txt validation/B3/PlayerMemory.txt`；**8/8 检查通过，工具 verdict 固定 `PARTIAL`**（[PlayerMemory.json](PlayerMemory.json) / [PlayerMemory.txt](PlayerMemory.txt)）。
- 设备字段：NVIDIA GeForce RTX 5060 Ti、driver `32.0.15.9597`、`VRAM=16052 MB`、`App VRAM Budget=15284 MB`；日志记录 host 停止于 1370 个成功 RR 帧后，退出清理 `deviceEvent=1 generation=1 stopped=1 SDK=0 generationExit=0`。

## 快照结果

| 项目 | 数值 |
|---|---|
| `ALLOC_DEFAULT_MAIN` 峰值 | 135.0 MB |
| `ALLOC_DEFAULT_THREAD` 峰值 | 88.6 MB |
| `ALLOC_CACHEOBJECTS_MAIN` 峰值 | 134.5 MB |
| `ALLOC_CACHEOBJECTS_THREAD` 峰值 | 21.5 MB |
| `ALLOC_PROFILER` 峰值 | 33.3 MB |
| `ALLOC_GFX_MAIN` 峰值 | 242.1 KB |
| 退出 `MemoryLeaks.allocatedMemory` | 111,003 B |
| 退出泄漏标签前四 | JobScheduler 48,576 B、Manager 33,067 B、HashMap 14,592 B、Thread 5,760 B |

- 退出 `MemoryLeaks` 记录 111,003 B（标签合计一致），是 Unity 进程退出时的分配标签快照；标签以引擎 JobScheduler/Manager 等为主，未指示 RR 专属托管泄漏，但也不能证明无泄漏或证明与 `unloadResult=1` 无关。
- 仅有退出快照与分配器峰值，**没有逐帧内存/GC/VRAM 时间序列**，不能替代 T12 稳态泄漏判定；T11/T12 维持 **PARTIAL**，`unloadResult=1` 维持已知 PARTIAL 延后。

# B3 离线复算与提交卫生审计（2026-12-27，基线 1109b3b）

本文件记录无需启动新 Unity/SDK 会话即可复现的校验命令与结果；不改变任何冻结阈值、ROI、水印或原始证据。

## 1. 冻结测量器离线自测

- `python validation/Test-CVal01Offline.py`
  - 输出：`Ran 16 tests in 0.099s` / `OK`，退出码 `0`。
  - 覆盖 C-VAL-01 luma/MAD/Laplacian/ROI/mask 校验与 `static`/`moving`/`disocclusion`/`exposure`/`coverage` 边界及 CLI 退出码；测量器 SHA-256 `b3de39e024f458b08edf9624a79d3d90a53385ebcde38b163fafd3044bef9fd4`（本轮两个真实会话归档副本哈希一致）。
- `python validation/Test-RRRunBudgetOffline.py`
  - 输出：`Ran 33 tests in 0.741s` / `OK`，退出码 `0`。
  - 覆盖 R5b `1 会话 / 128 帧 / 16 evaluate`、B2 `1 会话 / 2100 帧 / 700 evaluate` 预算、诊断/干跑不计正式等口径；新增 `PostChainInput` 读回键兼容用例。

## 2. 最新真实会话测量复算（冻结口径）

### 2.1 R5b/D10 `0xC0` 会话（`a73cc5e1…`）

- 证据：`E:/DLSSRR-Evidence/RR-B3R5bD10-C0-20261227-2/`；归档结果 [R5bD10-C0-Fixed.json](R5bD10-C0-Fixed.json) / [R5bD10-C0-Auto.json](R5bD10-C0-Auto.json) / [R5bD10-C0-Verdict.json](R5bD10-C0-Verdict.json)。
- 固定曝光：`verdict=FAIL`，`ratioMin=0.971331126593415`、`ratioMax=0.9716532155525345`、`maxFrameChangeRR=0.00021463580211015414`、`maxFrameChangeClassic=0.0001048089029489174`、`badFrames=[0,1,2,3]`。
- 自动曝光：`verdict=FAIL`，`ratioMin=0.9612126475347427`、`ratioMax=0.9630291182365315`、`maxFrameChangeRR=0.002519783543390573`（0.252% ≤ 0.5%）、`maxFrameChangeClassic=0.0026066674973443628`、`badFrames=[0,1,2,3]`。
- 预算审计：`python validation/Audit-RRRunBudget.py r5b --capture-root E:/DLSSRR-Evidence/RR-B3R5bD10-C0-20261227-2/captures --execution-root E:/DLSSRR-Evidence/RR-B3R5bD10-C0-20261227-2/execution E:/DLSSRR-Evidence/RR-B3R5bD10-C0-20261227-2/RenderBudget.jsonl` → 退出码 `0`；`cameraFrames=112`、`nativeEvaluateCalls=8`、`success=8`、`sdkFailureFallback=0`。
- D3D12：9 个 InfoQueue 窗口均 `observedError=0 observedCorruption=0 observed708=0`，0 条 severity Error/Corruption、无 Error 527；RELEASE 11 lastWork 451 → target/completed 459/461 精确 ACK。

### 2.2 B2 单会话三路（`2f890f88…`）

- 证据：`E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/`；归档结果 [B2-Verdict.json](B2-Verdict.json)、[B2-Static.json](B2-Static.json)、[B2-Moving.json](B2-Moving.json)、[B2-Disocclusion.json](B2-Disocclusion.json)、[B2-StaticExposure.json](B2-StaticExposure.json)。
- item 1 静态：三路 `PASS`；RR `maxRelativeLumaChange=0.00022298998702646088`、`maxTemporalMAD=0.0004357293551556609`、`allBlackFrames=0`。
- item 2 运动：`FAIL`；`madRRClassicMean=0.029246968282769202`、`madRRClassicMax=0.029465020264240076`、`lapRatioMin=35.024257197409305`、`lapRatioMax=43.1246413711012`、`lapAbsolute={rr:0.009866067183119687, classic:0.0002447217567363207, noisy:0.0016235881068929847}`、`badFrameCount=120`。
- item 3 窗口 0–7：`FAIL`；`madRRClassicMax=0.029452339844523154`、`fractionOverPixelDeltaMax=0.031176215277777777`、`overThresholdFrames=8`、`maxConsecutiveOverThreshold=8`、`ghostingFail=true`。
- 补充静态曝光：`FAIL`；`ratioMin=0.9713089028157335`、`ratioMax=0.971720467820058`、`maxFrameChangeRR=0.00022298998702646088`。
- 预算审计：`python validation/Audit-RRRunBudget.py b2 --capture-root E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/captures --execution-root E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/execution E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/RenderBudget.jsonl` → 退出码 `0`；`cameraFrames=756`、`nativeEvaluateCalls=180`、`success=180`、`sdkFailureFallback=0`；static/moving 各 60/120 样本/路，640×360、全帧 ROI、曝光 0.208333328。
- D3D12：180 个 InfoQueue 窗口全 `observedError=0 observedCorruption=0 observed708=0`、无 527；RELEASE 183 lastWork 3944 → target/completed 3951/3953 精确 ACK。

## 3. 原正式 R5b/D10 与全部证据完整性

- 原唯一正式 R5b/D10 复算（保留不覆盖）：固定 `ratioMin=0.9715255…`、自动 `ratioMin=0.9543382…`、自动 `maxFrameChangeRR=0.0055130866…` → 均 FAIL；见 [R5bD10-FixedRecompute.json](R5bD10-FixedRecompute.json) / [R5bD10-AutoRecompute.json](R5bD10-AutoRecompute.json) 与 [R5bD10.md](R5bD10.md)。
- `E:/DLSSRR-Evidence/RR-FormalR5bD10-SponzaCamera1/Evidence.sha256`：95/95 匹配（原正式清单保留）。
- `E:/DLSSRR-Evidence/RR-B3R5bD10-C0-20261227-2/Evidence.sha256`：97 条，本次逐条 SHA-256 复核 **97/97 匹配**（0 missing / 0 mismatch）；`Protected.before.sha256 == Protected.after.sha256`。
- `E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/Evidence.sha256`：1,658 条，本次逐条 SHA-256 复核 **1,658/1,658 匹配**（0 missing / 0 mismatch）；`Protected.before.sha256 == Protected.after.sha256`。
- 关键外部证据 SHA-256 见 [EvidenceHashes.txt](EvidenceHashes.txt)。

## 4. 提交卫生审计（B3 通过门槛之一）

- 跟踪文件中无 `*.dll` / `*.exe` / `*.pdb`；无 `*.raw` / `*.rgba16f` / `*.rgba8`；`Custom_HDRP/Builds` 未被跟踪。
- `PLAN/02-DLSS_RR-Integration` 下无 `>1 MiB` 文件；原始日志/大体积捕获保留在本机外部证据目录 `E:/DLSSRR-Evidence/`，不入库。
- 临时编译暂存 `Custom_HDRP/Assets/Editor/` 与 `Assets/Editor.meta` 及 `validation/__pycache__/` 已清理；无临时文件残留于仓库。
- 当前工作树有意保留未提交改动（本轮未获提交授权）：`docs/HANDOFF.md`、`docs/todolist.md`、`validation/B2/Summary.md`、`validation/Audit-RRRunBudget.py`、`validation/Test-RRRunBudgetOffline.py`、`validation/Run-EditorHostControl.cs`（测试驱动，不涉及生产接线）及新增 `validation/B3/`。
- 注：当前 `ProjectSettings.asset` / `QualitySettings.asset` 的本地场景/设置改动按既定口径保留不动；新会话均各自重新记录 `Protected.before/after.sha256` 并在前后一致，不沿用旧快照。
- 另有一个早前遗留的隔离工程 Unity 进程（PID 57912，`E:/DLSSRR-Evidence/B2-SponzaMontage01/Project`，创建于 12:54），不属于本项目、本轮未启动也未触碰；本项目主工程无运行中的批处理 Unity 进程或项目锁。

## 5. 未执行项

- 未重新打开 R5b/D10 或 B2 会话；本轮两次真实会话结果已封存。
- 未导出 item 5 RR/Noisy 贡献 mask；未改生产接线、冻结阈值、ROI、水印或原始画面；未做 Player 画质/性能定量。

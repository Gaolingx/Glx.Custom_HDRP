# B3 运动 / Jitter / MV 验收状态（任务 V6 / T8）

**判定：FAIL（真实移动相机三路已采并测得 item 2/3 FAIL；零调用刚体排演通过；仍无移动刚体真实 RR 样本）。** 基线 `1109b3b`，2026-12-27。

| 项目 | 判定 | 证据 | 缺口 |
|---|---|---|---|
| 真实移动相机三路画质（B2 单会话） | **FAIL** | [B2-Verdict.json](B2-Verdict.json)、[B2-Moving.json](B2-Moving.json)、[B2-Disocclusion.json](B2-Disocclusion.json)、`E:/DLSSRR-Evidence/RR-B3B2Capture-20261227/`（会话 `2f890f88…`，756/2100 帧、180/700 evaluate） | 相机平移 120 帧/路三路真实采集与 180 次真实 RR 消费已完成；item 2 FAIL（RR-vs-Classic MAD 均值 2.9247% >2%、最大 2.9465% ≤4%；Laplacian 方差比 35.02–43.12 超 0.7–1.3），item 3 FAIL（窗口 0–7 MAD 2.945% >2%、|ΔY|>0.10 像素 3.118% >0.5%、8/8 连续超阈）。缺：移动刚体真实 RR、运行时 MV/jitter 日志（mvecScale/符号/motionVectorsJittered）、切镜/重建 |
| 三路刚体轨迹（Classic / Noisy / RR 空间回退） | PASS（零调用排演范围） | [RR-FullRigidRehearsal-shx3_ra7/VerifiedDiagnostics.json](file:///E:/DLSSRR-Evidence/RR-FullRigidRehearsal-shx3_ra7/VerifiedDiagnostics.json)、`GeometryAudit.json`、`TeardownAudit.json`；B2 RunSummary「Dedicated Editor full rigid replay rehearsal — 2026-12-26」 | 仅零调用干跑；不含 SDK evaluate 消费及 C-VAL-01 画质判定 |
| 相机/刚体同动、深度/MV、jitter | PASS（排演范围） | 三路各 30 帧预热 + 120 帧连续采样（489 相机帧 / 0 evaluate）；测量段深度/MV 三路逐位一致；GPU MV 对独立投影最大误差 `1.014e-6`；Halton 光栅偏移误差 `9.6e-6` 像素；序号 30–37 连续共同遮挡解除，每帧 `132/266/132/198/200/66/333/332` 个新显露像素 | 真实 evaluate 下 jitter/MV 约定与运行时符号/mvecScale 日志尚未采集；移动相机画质已在 B2 测得 FAIL，移动刚体未采 |
| 150 张干跑 RR 票与退役 | PASS（干跑） | 每票 fresh-noisy HDR → 同帧 InputColor / 独立空间回退 → 实际 Uber FP16 全帧逐位相等；RELEASE 153、lastWork 3977、fence `3991/3991` 精确 ACK；资源引用警告与 InfoQueue Error/Corruption/708 为 0；`unloadResult=1` 仍需保留为 PARTIAL | 不是 SDK tag 消费或真实 evaluate 后退役（真实退役已在 B2/R5b 新会话复核干净，仅驻留项延后） |

结论：T8 记 **FAIL（真实运动相机画质未达标）**；零调用刚体排演通过不替代真实画质验收。后续需定位 RR 在运动/遮挡解除下 Laplacian 方差与 MAD 异常、亮度偏暗 ~2.87% 的根因，并补：移动刚体真实 RR、运行时 MV/jitter 日志、切镜 reset 与 resize/重建；用冻结 `Measure-CVal01.py moving`/`disocclusion` 复测。不得用零调用排演替代画质验收。

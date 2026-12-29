# 04 · DLSS Native 插件与 HDRP 桥接解耦清理 — 执行交接与状态索引

> 本文件只记录状态、证据索引、决策签收状态与执行入口（`CL-GOV-01`）。契约规则、数值阈值、白名单、命令参数表、`SessionState` 键定义的唯一来源是 [DESIGN.md](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/DESIGN.md)，本文件不复述。

## 1. 文档基线与当前总体状态

| 项 | 值 / 状态 |
|---|---|
| 总体阶段 | `design-ready-awaiting-owner-signoff`（设计文档已完成待 Owner 签收，**未开始任何代码清理实施**） |
| 设计契约文档 | [DESIGN.md](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/DESIGN.md)（版本 `rev1`；SHA256 `ca4953746064e60703c2043e88de8cb5850cb2fe1c90ce0a8547050486c22c12`；SHA256 对应的是写入本文件前的 DESIGN 定稿字节，若后续修订 DESIGN 需重算更新本行） |
| 仓库与分支 | `E:/GitHub/Glx.Custom_HDRP` · 分支 `main` |
| 记录时代码 `HEAD` | `3eb53467263f977111c52efde810052c3dd1151c`（与 DESIGN 头部基线一致，本地未推送状态未在本轮改变） |
| 上游只读文档 | [02 DESIGN](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/02-DLSS_RR-Integration/docs/DESIGN.md)、[03 DESIGN](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/03-DLSS_SR-Integration/docs/DESIGN.md) —— 本目录相对它们的 `git diff` 当前为 `0` 改动 |
| 本轮已执行的动作 | 仅编写/修订 `PLAN/04-DLSS_Plugin_Clean/DESIGN.md` 与重写本 `HANDOFF.md`；只读核对了 C++/C# 引用事实与文件 SHA256 |
| 本轮未执行的动作 | 未启动 Unity、未编译 CMake、未安装或修改任何 DLL/`.meta`/资产、未运行测试、未修改 `Assets/`、`Packages/`、`ProjectSettings/` 或 `chat/`、未执行任何 `git commit` / `git push` |
| Git 工作区注意 | `Custom_HDRP/ProjectSettings/GraphicsSettings.asset` 为会话开始前已有的用户未提交改动（非本轮产生，受保护）；`PLAN/04-DLSS_Plugin_Clean/` 当前为未跟踪新目录 |

## 2. 任务与验证屏障执行状态

状态枚举：`pending`（未开始）/ `in_progress` / `blocked-on-decision` / `passed` / `halted` / `deferred-by-owner` / `not-run`。任务定义只按 ID 见 [DESIGN §11](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/DESIGN.md)。

| 任务 ID | 当前状态 | 合并单元 / Patch 位置 | 最近证据链接 |
|---|---|---|---|
| `CL-T-01` | `pending` | — | — |
| `CL-T-02` | `pending` | — | — |
| `CL-T-03` | `pending` | — | — |
| `CL-T-04` | `pending` | — | — |
| `CL-T-05` | `pending` | — | — |
| `CL-T-06` | `pending` | — | — |
| `CL-T-07` | `pending` | — | — |
| `CL-T-08` | `pending` | — | — |
| `CL-T-09` | `pending` | — | — |
| `CL-T-10` | `pending` | — | — |
| `CL-T-11` | `pending` | — | — |
| `CL-T-12` | `pending` | — | — |
| `CL-T-13` | `pending` | — | — |
| `CL-T-14` | `pending` | — | — |
| `CL-T-15` | `pending` | — | — |
| `CL-T-16` | `pending` | — | — |
| `CL-T-17` | `pending` | — | — |
| `CL-T-18` | `pending` | — | — |
| `CL-T-19` | `pending`（是否执行取决于 `D-CL-14`） | — | — |
| `CL-T-20` | `pending` | — | — |

| 屏障 ID | 当前状态 | 证据目录（`file:///` 链接） | `SHA256SUMS.txt` 链接 |
|---|---|---|---|
| `CL-B0` | `not-run` | — | — |
| `CL-B1` | `not-run` | — | — |
| `CL-B2`（按合并单元逐行追加） | `not-run` | — | — |
| `CL-B3`（按 Wave/批次逐行追加） | `not-run` | — | — |
| `CL-B4` | `not-run` | — | — |

当前 `V-CTEST` 执行记录 `N` 值：尚未在本任务轮次实测登记（引用 [DESIGN `V-CTEST`](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/DESIGN.md) 在 `CL-T-01` 实测后填写本行实测 `N`）。冻结接口 SHA256 清单（`interface_freeze_sha256`）：尚未生成（在 `CL-B1` 通过后追加于此）。

## 3. `D-CL` 决策签收状态表

选项语义与未签收时允许推进到哪一阶段，按 [DESIGN §12.1](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/DESIGN.md) 与 [§12.2](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/DESIGN.md) 判读（本表只记签收状态与所选字母）。推荐默认字母仅为状态参考，**不等于** Owner 已签收。

| 决策 ID | 推荐默认字母（参考） | Owner 已选选项 | 签收状态 | 裁决时间 | Owner 原话摘要 / 备注 |
|---|---|---|---|---|---|
| `D-CL-01` | `A` | — | `pending` | — | — |
| `D-CL-02` | `A` | — | `pending` | — | — |
| `D-CL-03` | `A` | — | `pending` | — | — |
| `D-CL-04` | `A` | — | `pending` | — | — |
| `D-CL-05` | `A` | — | `pending` | — | — |
| `D-CL-06` | `A` | — | `pending` | — | — |
| `D-CL-07` | `A` | — | `pending` | — | — |
| `D-CL-08` | `A` | — | `pending` | — | — |
| `D-CL-09` | `A` | — | `pending` | — | `/GR-` 子项编译探针结果待 `CL-B0` 后回填：未测 |
| `D-CL-10` | `A` | — | `pending` | — | — |
| `D-CL-11` | `A` | — | `pending` | — | — |
| `D-CL-12` | `B` | — | `pending` | — | — |
| `D-CL-13` | `A` | — | `pending` | — | — |
| `D-CL-14` | `A` | — | `pending` | — | — |

## 4. 现场保护文件基线快照与证据根索引

以下为编写本文件时**只读实测**的当前文件字节 SHA256（仅作后续 `V-ASSET` 对照起点参考；正式屏障 pre-run 快照以各轮 `CL-T-*` 执行时实测为准）。带“用户原有未提交改动”标记的文件，恢复目标永远是它**当时的 pre-run 现场字节**。

| 文件（`file:///` 链接） | 当前 SHA256 | 现场状态标记 |
|---|---|---|
| [Custom_HDRP/ProjectSettings/GraphicsSettings.asset](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/ProjectSettings/GraphicsSettings.asset) | `d86a4d9642074991629e8b57c8f24b46cf560c2c568d2dbe31931f7c517c1dd5` | `protected-preexisting-dirty`（用户原有未提交改动） |
| [Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Config/SponzaRREnabledPipeline.asset](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Config/SponzaRREnabledPipeline.asset) | `a4b4740c96d82a6e40f597729f4d56a68cb46ffcd7ee42563146ed4de8979bf2` | 本轮 0 修改 |
| [Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2.unity](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2.unity) | `60f2ffb91ab0d3035e770577371c0704b66fcd7ffb9d50a6d82e3fcab8c42e7c` | 本轮 0 修改 |
| [Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRR.dll](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRR.dll) | `8da3c872406f0a6dadb915bb218e5c72e1d08cf176dcf8f3946785dcbf0ce471` | 当前已安装部署 DLL（本轮 0 重编/0 替换） |
| [Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRREditorHost.dll](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRREditorHost.dll) | `b090b3c7072b82b9e8538c8f9206dc0b155d0ce2f34a262196535b7b17caf84d` | 当前已安装部署 DLL（本轮 0 重编/0 替换） |
| [Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRRN0SLDiagnostic.dll](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRRN0SLDiagnostic.dll) | 未改动 | 探针 DLL 仍在 `x86_64/`，其 `.meta` 本轮尚未修改（`CL-T-01` 待执行项） |

外置证据根目录约定位置：`E:/DLSSRR-Evidence/04-Plugin-Clean/`（[目录链接](file:///E:/DLSSRR-Evidence/04-Plugin-Clean/)）。当前状态：`not-created-by-this-task`（尚未为本清理轮创建 `Run-*` 证据目录；后续每次封存按 §2 屏障表与 `V-SEAL` 登记具体 `Run-*` 目录、`manifest.json` 与 `SHA256SUMS.txt` 链接）。退役文件字节备份（若 Wave 4 执行）将在对应 `Run-*` 下 `retired-backup/<TaskId>/` 生成并在此追加链接。

## 5. 结论三态分层与历史判定保护

- **已证通过（`verified-pass`）**：
  - 仅设计文档结构与自洽性静态自检：`CL-*` 契约索引齐全且全文引用的契约编号均在索引内（无未知 `CL-*` 编号）；`CL-T-01`..`CL-T-20` 各有唯一任务卡与唯一总览行；`D-CL-01`..`D-CL-14` 与 `RSK-01`..`RSK-22` 各唯一定义一次；上游 `PLAN/02`、`PLAN/03` 与 `chat/` 目录 `git diff` 为空。**这不代表任何运行时清理行为已验证。**
- **证据不足待核对（`evidence-insufficient-pending`）**：
  - 全部 Native/托管解耦、导出白名单收口、路由/Bypass/格式表收口与探针退役任务的运行时等价性：均待 `CL-B0`..`CL-B4` 实跑证据（见 §2，全 `not-run`/`pending`）。
  - `03` SR 新宿主 PlayMode/Player 实跑正式签收：仍待完成（状态引用 [03 DESIGN](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/03-DLSS_SR-Integration/docs/DESIGN.md) 与 [03 HANDOFF](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/03-DLSS_SR-Integration/docs/HANDOFF.md)）。
- **正式 FAIL / 未闭合项（`formal-fail-open`）**：
  - `SR-FAIL-01`：**未闭合（OPEN）**。上游已批准的 2026-12-28 外层 `eOk` 偏离不等于 feature 内 correlation 验收通过；本清理保持原代码行为，绝不宣称关闭（定义与记录见 [03 DESIGN](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/03-DLSS_SR-Integration/docs/DESIGN.md) 的 `SR-FAIL-01` 条目）。
  - 02 正式画质验收中的开发版水印相关历史 `FAIL`（含 `R5b/D10`、`B2/B3` 相关历史判定）：**保留原 `FAIL` 判定与原因**，不因本轮本地 `V-GFX` 将来可能取得 `LocalPass` 而翻案（历史判定见 [02 DESIGN](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/02-DLSS_RR-Integration/docs/DESIGN.md) 与 [02 HANDOFF](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/02-DLSS_RR-Integration/docs/HANDOFF.md)）。
  - 本地验收口径提示：`V-GFX` 的 `LocalPass` 仅证明本地宿主生命周期等价性（口径见 [DESIGN §10.3](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/DESIGN.md)），不替代正式验收。

## 6. 下一步执行入口（给 Owner 与下一轮 Integrator）

1. **当前停点**：按 [DESIGN `CL-B0` 进入条件](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/DESIGN.md) 与 `CL-GIT-01`，本轮停在**设计待签收、代码零改动、Git 零提交**状态，等待 Owner 决定是否开工。
2. **Owner 最短签收回复示例**（仅作指令格式示例，规则仍以 DESIGN 为准）：
   - 只签收部分决策：`签收 DESIGN rev1；D-CL-09=A，D-CL-02=A，D-CL-13=A；其余 D-CL 先按 §12.1 推荐默认记录，Wave 4 前我再确认。`
   - 一次性全部按推荐默认签收：`签收 DESIGN rev1 开工；D-CL-01..D-CL-14 全部按 §12.1 推荐默认执行。`
3. **签收后的执行入口顺序（只列任务与屏障 ID 链，参数见 [DESIGN §10](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/DESIGN.md)）**：
   - `CL-T-01`（过 `CL-B0`，回填实测基线与冻结骨架 SHA256，并在 §3/§4 更新裁决和证据链接）→
   - `CL-T-02` ∥ `CL-T-03` ∥ `CL-T-04`（各自合并单元过 `CL-B2` 后汇至 `CL-B1`）→
   - Wave 2：`CL-T-05` ∥ `CL-T-06` ∥ `CL-T-07`（按 §11 内部切片顺序，合入后过 `CL-B3`）→
   - Wave 3：`CL-T-08` ∥ `CL-T-09` ∥ `CL-T-10`（合入后过 `CL-B3`）→
   - Wave 4：`CL-T-11` → `CL-T-12` → … → `CL-T-18` 严格串行（已裁决项；`CL-T-19` 仅在 `D-CL-14` 批准时执行）→
   - Wave 5：`CL-T-20`（`CL-B4` 与 `V-SEAL`）→ 更新本 `HANDOFF.md` 终稿 → 停下等 Owner 按 `CL-GIT-01` 决定验收与提交。
4. **子代理发车与验收工具入口**：子代理 Prompt 只按 [DESIGN §8.4 模板](file:///E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/PLAN/04-DLSS_Plugin_Clean/DESIGN.md) 填充，ownership 清单放在仓库外 `GLX_CL_WORKDIR`（路径定义见 DESIGN §10.1）；子代理不得开 Unity、不得改 `.meta`、不得自行 `git add`/`commit`。每次屏障或合并单元收尾时，由 Integrator 同步更新本文件 §2、§3、§4 的状态与 `file:///` 证据链接，并在证据目录生成 `SHA256SUMS.txt`。

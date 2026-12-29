# 03 · DLSS-SR 任务、依赖与 owner

只分派任务，不定义契约、准入或签收判据；唯一来源为 [DESIGN](DESIGN.md)。文件写入者见 DESIGN §11.4，各门签收角色见 §11.5；角色不是代签授权。

| 阶段 | 任务／owner | 依赖 | 产物或记录 |
|---|---|---|---|
| `SR-P0-01` | `SR-I` 复核基线、HEAD/工作树、RR 保护和文档职责 | `f3e1531`、现行 HEAD | 交接状态/跨文档审计 |
| `SR-P0-02` | `SR-H` / `SR-U` 审三注入点、路由、序列化和文件清单；`SR-B` 只读 RR 审计 | HDRP 调用点、Unity 枚举 IL、RR 合同 | `research` 出处，`SR-I` 串行汇合至 DESIGN §11.2–§11.4 |
| `SR-P0-03` | `SR-N` / `SR-C` 审锁版 SDK 与 SR ABI 字段；Native host owner 审 Editor/Player 授权清单 | 2.14.16 头/指南、候选 DLL 元数据 | `research` 出处，`SR-I` 串行汇合至 DESIGN §11.1、§11.5 |
| `SR-P0-04` | `SR-V` 封存独立 baseline 与复跑清单、取证目录、清理清单，审测试落点/差异 | `f3e1531`、Unity 的 NVIDIA module、牵涉运行的授权 | 外置快照、命令/日志/manifest；缺口报 `SR-I` |
| `SR-P0-05` | `SR-I` 串行做交叉审计、召集各 owner review，项目 owner 签收 | `SR-P0-01…04` | B0 签收记录或阻断项 |
| `SR-ABI` | `SR-N` / `SR-C` 核对 C ABI 与托管 DTO；`SR-I` 整合技术审查结果 | B0 已签收 | DESIGN §12 的布局/版本/字段/调用者对照及离线布局核验；`SR-ABI-01` |
| `SR-B1` | `SR-N` no-evaluate adapter/optimal settings；`SR-C` contracts/registry/fake/coordinator；`SR-V` 离线布局、拒绝/互斥/共享 RR 快回归 | `SR-ABI` | 编译、CTest、EditMode、无 evaluate 证据；门见 DESIGN §9 |
| `SR-B2-PREP` | `SR-N` / `SR-V` 准备独立 D3D12 夹具及 SDK-free 预检；`SR-I` 汇总供项目 owner 审批的运行范围 | B1 | 外置构建与预检证据、候选签名/哈希、待审批宿主/命令/帧预算/App ID 引用；准入见 DESIGN §3.5、§11.5 |
| `SR-B2-VENDOR` | `SR-N` 通过项目 owner 的 NVIDIA 支持渠道提交身份与逐提交失败两问；`SR-I` 收录答复并组织差异评审 | [research 待确认问题](research.md#nvidia-待确认项目身份与逐提交结果)、项目 owner 确认外部发送范围 | 厂商答复、适用 SDK/二进制及支持范围；若需变更冻结项，由 owner 审批后才写入 DESIGN |
| `SR-B2` | `SR-N` / `SR-V` 授权合成 SR 队列、资源、fallback、状态与退役 | `SR-B2-PREP`、SR 专项运行授权、SDK 帧簿记/偏离批准、`SR-FAIL-01` 的受支持取证路径 | 同帧和跨世代关联原件；门见 DESIGN §3.5、§7–§9 |
| `SR-B3` | `SR-H` 接 HDRP 三注入点、DRS、AA 与 Classic 上采样恢复；`SR-U` 接 Pipeline Asset/Camera UI（2026-12-28 已移除显式用户请求入口与 Present 许可控件，改为资产驱动）；`SR-C` 已建 Editor/Player `DlssSRHostBackend` 与原生 `GLX_SR_HOST`（编译核验通过、真机未跑）；`SR-V` 隔离对照 | 授权后的 B2、baseline（2026-12-28 Owner 批准先行简化宿主） | 三注入点真机对照及差异签收；门见 DESIGN §5–§9、§11 及 2026-12-28 增补 |
| `SR-HOST-E` | Native host、`SR-C`、`SR-V` 对应 Editor 采证并送签（实现、typeless backing 修复与托管编译已就绪；修复后 Play Mode 真实 SR 出帧/退役/Present 恢复待复跑） | B3 对照、SR Editor 授权 | 单独的 Editor 准入记录；见 DESIGN §3.5/§11.5、2026-12-28 增补 |
| `SR-HOST-P` | Native host、`SR-C`、`SR-V` 对应 Player 采证并送签（实现、typeless backing 修复与托管编译已就绪；修复后 Player 真实 SR 出帧/退役/Present 恢复待复跑） | B3 对照、SR Player 授权 | 单独的 Player 准入记录；见 DESIGN §3.5/§11.5、2026-12-28 增补 |
| `SR-B4` | `SR-I` / `SR-H` / `SR-V` 联合验收，`SR-B` 审 RR 不变；`SR-H` 补 XR 处置与验证 | B3、对应宿主门、现有 RR 路径及授权 | 联合矩阵、Editor/Player 各自生产 smoke、互斥、切换、退出、性能；门见 DESIGN §9 |
| `SR-RETIRE` | `SR-I` 创建独立退役候选，`SR-V` 审计复跑/回滚，发布 owner 审包 | B4、对应宿主和发布授权、项目 owner 候选批准 | 独立候选与发布审计；见 DESIGN §10 |

**2026-12-29 状态：** `78f321c` 的 HDRP Play Mode 质量切换与 `f7793c0` 的回执/关闭隔离已进入基线，定向证据见 [HANDOFF](HANDOFF.md#验证索引)。`SR-HOST-E` / `SR-HOST-P` 的真实出帧及退役、`SR-FAIL-01` 和真机 SR↔RR 双向互切仍未签收；RR Editor 的本机验收不代签 SR。

## 验证执行索引（`SR-V`）

- B0：快照、复跑 overlay、无图形导入与 D3D12 初始化探测分别归档，入口见 HANDOFF。旧 Explicit 测试及 NVUnityPlugin 画面对照留给授权阶段。
- B1：Native CMake/CTest 外置 build、现有 RR 快速门与新增 SR-only EditMode；覆盖 malformed、wrong feature/generation、重复/迟到、未知交接、错误布局与无后端。
- B2：`SR-N` / `SR-V` 分别取证 SDK 外层报错与底层 NGX 失败（见 `SR-FAIL-01`），连同同帧输出、跨世代退役、回执和关闭证据独立归档。
- B3/B4：独立 Editor/Player runner；按 DESIGN §8/§11.5 组织必跑、批准跳过及差异签收；归档后再清理。

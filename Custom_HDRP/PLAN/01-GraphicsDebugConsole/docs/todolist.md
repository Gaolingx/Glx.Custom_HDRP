# 01-GraphicsDebugConsole 任务实施计划

**状态：W0（设计冻结）完成，B0 通过；W1/B1、W2/B2、W3/B3、W4/B4 与 W5/B5（Volume 体积页）全部完成（最终门禁 EditMode 73/73、PlayMode 26/26；Player V9/V12/V17/V18 通过；V13 清理核对完成；P2 owner 决策项待定）。** 全部来自 [DESIGN.md](DESIGN.md) 与 [research.md](research.md)；本文定义“怎么拆、谁负责、何时合并（Barrier）、怎么验收”。任务 ID 是可独立复跑的工作单元；任何签名以 DESIGN §4 冻结契约为准。

---

## 1. 实施方案（v1 骨架）

```text
UI 程序集 (UGUI views, 只发命令/只读 ViewState)
   │  DebugCommand (Immediate|Display|Pipeline, Key 合并)
   ▼
Core 程序集: DebugSchedulerCore (LateUpdate 单点排空)
   ├─ Immediate: targetFps / vsync / HUD / quit  → 直接 O(1) 应用
   ├─ Display:   分辨率/全屏合并为一次 Screen.SetResolution → settle 2 帧回读
   └─ Pipeline:  切档 + RP 草稿写回合并为一次 ApplyBatch
                  → Rebuilding 遮罩 → VerifyRebuild → Idle → StateInvalidated
   ▼
Runtime 程序集: QualitySettingsBackend | DisplayBackend | HdrpPipelineBackend(白名单委托, 快照/恢复)
                FeatureCoverageAsset(默认拒绝) | PerfSampler/SystemInfo/LogExport/Quit
   ▼
状态回传: DebugStateSnapshot → StateStore(去重) → UI 4Hz/事件刷新
```

四条不变量：

- **解耦**：UI 不引用 HDRP/Runtime；Core 不引用 HDRP/UI/UnityEditor；HDRP 访问只在 `HdrpPipelineBackend`/`RpTunableCatalog`。
- **单点调度**：只有调度器 `LateUpdate` 能写管线/显示；重建期间命令按 Key 合并延迟，不阻塞主线程。
- **快照语义**：RP 写回基于资产原始快照 + 草稿；Apply 一次写回；Reset/Restore/退出自动恢复。
- **默认拒绝**：特性开关从关→开必须由 `DebugFeatureCoverage`（构建覆盖事件声明的并集）放行；没有清单时只允许调数值与关闭。

---

## 2. 任务分解与分工

按“单一所有者”分 4 条工作流 + 1 条集成流。“分工”指代码/验收归属，不指人员。

### 2.1 工作流与任务表

| 工作流 | 任务 ID | 交付物（落点） | 依赖 | 签收要点 |
|---|---|---|---|---|
| **WS1 Core 纯逻辑**（WP-A） | C1 命令与合并 | `Runtime/Core/Commands/`：`DebugCommand`、`CommandKey`、`CommandCoalescer` | W0 契约 | 同键后者覆盖；阶段排序；Switch 丢弃旧 RP 编辑；Restore 清空队列 |
| | C2 调度状态机 | `Runtime/Core/Scheduling/DebugSchedulerCore.cs`（无 MonoBehaviour，Tick 驱动） | C1 | 状态迁移/超时/重建期延迟合并/不可重入全覆盖；fake 时钟单测 |
| | C3 模型与契约 | `Runtime/Core/{Contracts,Model,FeatureCoverage}/`：`GraphicsType`、`QualityPresetInfo`、`PresetCatalog` 纯映射逻辑、`RpFieldDescriptor/Edit`、`DebugStateSnapshot`、接口定义 | W0 契约 | 名称归一化/未知档位 Custom；快照值相等比较；接口与 DESIGN §4 一致 |
| | C4 工具纯逻辑 | `Runtime/Core/Tools/`：`FpsMath`、`LogRingBuffer`（线程安全入队）、`LogExportFormatter` | W0 契约 | 窗口/最差帧数值正确；ring 上限淘汰；头部格式逐字段断言 |
| **WS2 Runtime 后端与构建工具**（WP-B） | S1 质量/显示后端 | `Runtime/Backends/QualitySettingsBackend.cs`、`DisplayBackend.cs`（实现 `IQualityBackend`/`IDisplayBackend`） | C3 | 6 档读取、同资产不等待重建、`SetResolution` 校验与 settle 回读、无效值拒绝 |
| | S2 HDRP 管线后端 | `Runtime/Backends/HdrpPipelineBackend.cs`：读取当前资产、baseline 快照/恢复、一次写回、重建检测与未确认路径、非 HDRP 降级 | C3、S4 结论 | 不写磁盘；异常不冒泡；验证逻辑与 spike 结论一致 |
| | S3 白名单与覆盖 | `Runtime/Catalog/RpTunableCatalog.cs`（强类型 getter/setter 委托）、`Runtime/Catalog/FeatureCoverageAsset.cs`、`Editor/FeatureCoverageGenerator.cs`、`Editor/FeatureCoverageWindow.cs`、`Config/FeatureCoverageBuildSettings.asset`、生成 `Config/DebugFeatureCoverage.asset` | C3 | 往返 get/set 一致；`Gate` 判定正确；面板仅 Apply 后管理用户显式选择资产的 `HDRP:IncludeInBuild` 标签；保留其它标签，只撤销本工具添加的标签且不改 `allowShaderVariantStripping`；生成器与 HDRP 实际资产并集一致（V4/V14） |
| | S4 **技术 spike：写回→重建行为** | `PLAN/01-GraphicsDebugConsole/validation/S4/Report.md` + 可复跑脚本/测试（Editor PlayMode 与 Windows Player） | 无（可与 C 并行，需最小临时 harness） | 回答：写回后是否重建？实例如何变化？`OnValidate` 门控影响？失败时受控刷新手段？超时窗口取几帧？把结论写回 DESIGN §6.2 |
| | S5 状态组装与门面 | `Runtime/Scheduling/DebugConsoleScheduler.cs`、`DebugConsoleFacade.cs`、`DebugStateBuilder.cs`（构造 `DebugStateSnapshot`） | C2、S1、S2、S3 | 快照字段齐全；StateChanged 仅在变化时触发；Busy 状态正确 |
| **WS3 UI 外壳与通用组件**（WP-C） | U1 Prefab 构建器与 Bootstrap | `Editor/DebugConsolePrefabBuilder.cs`（菜单/批处理按 DESIGN §5.1 层级 + §5.1.2 布局参数生成 prefab 与引用；W1 必须生成全部四页静态容器/Footer/按钮与序列化引用槽，页面动态行/抽屉由视图运行时池化生成）、`Runtime/Bootstrap/DebugConsoleBootstrap.cs`、`DebugUiInstaller.cs` | C3 | 节点/命名/anchor 尺寸与 DESIGN §5.1 一致；单例防重；`DontDestroyOnLoad`；无 EventSystem 时自建；反复进出 Play 不泄漏静态事件 |
| | U2 悬浮球 | `Runtime/UI/Views/FloatingBallView.cs` | C3、U8 | 拖拽/点击阈值/吸附缓动/边界夹紧/安全区；Pointer 事件鼠标+触摸通用；MinTouch 触点；视口变化时取消拖拽并重吸附（R1/R3/R7） |
| | U3 面板外壳 | `Runtime/UI/Views/DebugPanelView.cs`、`TabBarView.cs`、页面容器、开合动画（横屏右滑入/竖屏底部滑入） | U1、U2、U8 | 展开/收起 0.18s；默认页 Quality；页签互斥；收起不拦截射线；布局模式切换时不重建页面（R1/R2/R3） |
| | U4 主题与通用控件 | `Theme/DebugUiTheme.asset`（含 token/圆角/9-slice/TMP 字体/`textScale`）、`Runtime/UI/Common/{SafeAreaFitter,UiTween,ToastView,ConfirmDialogView,TransitionOverlayView}.cs` | U1 | 视觉不硬编码字体/颜色；toast 队列；确认框模态；Transition 拦截射线；字号 0.9–1.2 不裁切（R5） |
| | U8 响应式布局与指标 | `Runtime/UI/Layout/{UiConstants,UiMetrics,ResponsiveLayoutSolver,LayoutPlan}.cs`（纯逻辑）、`Runtime/UI/Common/{ResponsiveLayoutController,UiViewportWatcher}.cs` | C3（纯求解器可与 U1 并行先行）；U1（控制器/prefab 接入） | `LayoutPlan` 与 DESIGN §5.7 公式一致；V11 求解器矩阵全绿；`UiViewportWatcher` 稳态 0 分配；重排只写锚点/尺寸并保留 Tab/草稿/展开态；R1–R4/R8/R9 通过 |
| **WS4 工具与诊断服务**（WP-D） | T1 PerfSampler | `Runtime/Services/PerfSampler.cs`（按需 Start/Stop/Dispose 的 ProfilerRecorder 集合） | C4 | 仅在可见时采样；释放正确；无记录器时显示 N/A；不依赖 `Fps.cs` |
| | T2 SystemInfoProvider | `Runtime/Services/SystemInfoProvider.cs`（静态缓存 + 4Hz 动态字段） | C3 | 字段覆盖 DESIGN §5.4；缺项安全 |
| | T3 LogExportService | `Runtime/Services/LogExportService.cs`（IngameDebugConsole 适配 + ring 回退，UTF-8 带头部写文件） | C4 | 两种模式导出内容正确；目录创建；失败返回错误不抛异常 |
| | T4 QuitService | `Runtime/Services/QuitService.cs`（帧末 `Application.Quit`；Editor 停 Play） | 无 | Player 编译无 UnityEditor 引用；确认流程由 UI 发起 |
| **WS5 页面**（W2，三个并行 WP） | U6 Quality + Display 页（WP-E） | `Runtime/UI/Views/QualityPageView.cs`、`DisplayPageView.cs` 及其子控件 | S5、U3、U8 | 预设列表/当前徽标/绑定资产名；基础参数写后回读；显示重建遮罩联动；快捷分辨率；Compact 两行式布局（R2） |
| | U5 Pipeline 页 + 字段树（WP-F） | `Runtime/UI/Inspector/`（`InspectorTreeView`、`InspectorFieldView`、各 drawer）、`Runtime/UI/Views/PipelinePageView.cs` | S3、S5、U3、U8 | 分组折叠/池化/4Hz；草稿/脏标记/Apply(N)/Reset/Restore；不可用禁用+原因；非 HDRP 只读；竖屏/Compact 下字段行不重叠、Footer 可点（R1/R2） |
| | U7 Tools 页 + PerfHud（WP-G） | `Runtime/UI/Views/ToolsPageView.cs`、`PerfHudView.cs`；绑定 T1–T4 | S5、T1–T4、U3、U8 | 性能/系统信息/复制/导出/退出确认；HUD 开关控制采样；与控制台共存；HUD 宽缩略/安全区锚定（R1/R4） |
| **WS6 集成与验收**（W3，集成者） | I1 最终 prefab 装配 | 运行 `DebugConsolePrefabBuilder` 生成最终 prefab、Theme、Coverage 资产并入库 | B2 后全部 U | prefab 无缺引用/无 Missing；拖入空场景即可用 |
| | I2 Editor PlayMode E2E | 真实 6 档/3 资产切换 Low→Medium→Low；Apply/Reset/Restore；Busy 出现/消失 | I1 | 按 S4 固化口径判定；无 Error/Exception；无残留 Busy |
| | I3 Windows Player 冒烟 | Development/Standalone 构建运行：球/面板/切档/导出日志（文件存在且头部正确）/退出进程结束；构建无 UnityEditor 泄漏 | I1 | V8 全部通过；记录构建 GUID/设置恢复 |
| | I4 稳态开销 | Profiler 记录面板收起+HUD 关 30 帧 GC Alloc 与耗时 | I1 | 满足 DESIGN §2.2 空闲预算或给出可信归因 |
| | I5 负向/降级 | 无覆盖资产、非 HDRP 管线、无 IngameDebugConsole 实例 | I1 | 三种路径均只读/降级提示且无异常（V10） |
| | I6 文档与交接 | 更新 HANDOFF 状态/验收台账/风险；DESIGN 若有实现修正同步；记录证据索引 | I2–I5 | 文档与代码/证据一致；无“计划当已支持”表述 |
| | I7 清理/留存/回归冻结 | 按 DESIGN §8.3 清理临时 harness 与生成产物、核对 `git status` 仅预期文件、归档 `validation/` 摘要/XML/命令、确认测试 TearDown 恢复；输出 `validation/V13/Cleanup.md` | I1–I6 | V13 通过；无构建产物/原始大日志入库；文档/证据索引齐全 |

### 2.2 文件所有权矩阵（并行期有效）

| 路径 | 所有者 | 备注 |
|---|---|---|
| `PLAN/01-GraphicsDebugConsole/**` | **集成者（主代理）** | 子代理只回报，不直接改计划；证据由集成者归档 |
| `Assets/Plugins/Glx.GraphicsDebugConsole/Runtime/Core/**` | WP-A | W2 起如需追加契约需主代理批准 |
| `Assets/Plugins/Glx.GraphicsDebugConsole/Runtime/Backends/**`、`Catalog/**`、`Scheduling/**`、`Bootstrap/**` | WP-B | W1 内 WP-B 独占；W2 后只集成者可改胶水 |
| `Assets/Plugins/Glx.GraphicsDebugConsole/Runtime/Services/**` | WP-D | — |
| `Assets/Plugins/Glx.GraphicsDebugConsole/Runtime/UI/Views/FloatingBall*`、`DebugPanelView*`、`TabBar*`、`Runtime/UI/Common/**`、`Runtime/UI/Layout/**` | WP-C | 含 U8 响应式求解器/视图（`Layout/`、`Common/ResponsiveLayoutController.cs`、`UiViewportWatcher.cs`） |
| `Assets/Plugins/Glx.GraphicsDebugConsole/Runtime/UI/Views/QualityPage*`、`DisplayPage*`、对应子控件 | WP-E（W2） | W1 不创建 |
| `Assets/Plugins/Glx.GraphicsDebugConsole/Runtime/UI/Views/PipelinePage*`、`Runtime/UI/Inspector/**` | WP-F（W2） | W1 不创建 |
| `Assets/Plugins/Glx.GraphicsDebugConsole/Runtime/UI/Views/ToolsPage*`、`PerfHud*` | WP-G（W2） | W1 不创建 |
| `Assets/Plugins/Glx.GraphicsDebugConsole/Editor/**` | WP-B（覆盖生成器/Feature Coverage 面板）、WP-C（prefab 构建器，W1 需按 DESIGN §5.1 生成全量静态骨架与页面容器/序列化引用）；Barrier B1 起仅集成者 | 页面 WP（W2）只写视图逻辑/动态列表；缺静态节点走变更请求由集成者改 builder/prefab |
| `Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/**`、`Theme/**`、`Config/**` | 集成者（Prefab/Coverage 由 Editor 构建器生成；构建覆盖设置由 Editor 面板维护） | 任何子代理不手写 prefab YAML |
| `Assets/Plugins/Glx.GraphicsDebugConsole/Tests/EditMode/`、`PlayMode/` | 各 WP 仅新增自己子目录 `<WP>/`；asmdef 与公共 fake 由 WP-A/WP-B 在 W1 提供 | 避免同名文件冲突 |
| 现有 `Assets/Scripts/Fps.cs`、`Assets/ThirdParty/UnityIngameDebugConsole/**`、`Packages/**`、`ProjectSettings/**` | **禁止修改** | 除 owner 批准；任何需要改包/插件源码的方案默认拒绝 |

---

## 3. 依赖关系

```text
W0 契约冻结 (DESIGN/research/todolist/HANDOFF)
  ├─ WP-A (C1..C4) ────────────────┐
  ├─ WP-B (S1..S5, 含 S4 spike) ───┤
  ├─ WP-C (U1..U4,U8 prefab builder) ─┤ 并行（代码级）
  └─ WP-D (T1..T4) ────────────────┤
                                   ▼
                          Barrier B1（单次 Unity 门禁）
                                   │
       ┌───────────────────────────┼───────────────────────────┐
       ▼                           ▼                           ▼
 WP-E (U6 Quality/Display)   WP-F (U5 Pipeline+字段树)   WP-G (U7 Tools+PerfHud)   ← 并行
       └───────────────────────────┼───────────────────────────┘
                                   ▼
                          Barrier B2（单次 Unity 门禁 + PlayMode smoke）
                                   ▼
                 WP-H / 集成者: I1..I7（装配、E2E、Player、性能、负向、文档、清理/留存）
                                   ▼
                          Barrier B3（验收签收 / 交接）
```

硬前置：U5/U6/U7 必须等 Barrier B1 冻结的 `DebugStateSnapshot` 与命令契约；S3 覆盖清单必须先于 U5 的可用性判定；I2 必须基于 S4 固化的重建判定口径；Player 验收（I3）必须等 I1 prefab 入库。

可并行：S4 spike 与 C/C4/U 壳并行（先写最小 harness 验证）；T1–T4 不依赖后端；U1–U4 只依赖 Core 契约（用 fake 数据可先跑）。

禁止反向依赖：UI 不得直连后端/HDRP；Core 不得引用 Runtime/UI/HDRP；Runtime 不得依赖 UI 的内部实现（只依赖视图接口/installer 注入）。

---

## 4. 并行子代理与 Barrier 协议

### 4.1 波次表

| 波次 | 并行工作包（子代理） | 输入 | 输出 | 结束条件 |
|---|---|---|---|---|
| W0 | 集成者（已完成） | 用户需求 + 上一轮可行性分析 + 参考 `20-Ray_tracing` 文档 | 本目录 4 份文档 | B0：文档一致、契约冻结（**已通过**） |
| W1 | **4 个并行**：WP-A、WP-B、WP-C、WP-D | DESIGN §3–§6（含 §5.1/§5.1.2/§5.7/§6.5）、research §1–§5 | Core、Runtime 后端/spike/Feature Coverage 面板、UI 壳+构建器+响应式求解器、工具服务，各自单测 | B1 门禁通过：编译 0 error、EditMode V1–V5 + V11 + V14 绿、spike 报告有结论、覆盖面板/生成器验证通过、prefab 构建器可生成骨架 |
| W2 | **3 个并行**：WP-E、WP-F、WP-G | B1 产物 + DESIGN §5 | 三个页面 + 字段树 + HUD | B2：prefab 集成（经 builder）、PlayMode V6/V12 绿、R1–R9 自查通过、V1–V5/V11/V14 不回归 |
| W3 | 集成者（+ 可选 1 个只读审查子代理并行审计） | 全部产物 | I1–I7 证据与文档 + V13 清理清单 | B3：V7–V13 通过（含 R1–R9）、HANDOFF 更新、验收台账填完 |

### 4.2 Barrier 定义与门禁清单

| Barrier | 执行者 | 门禁检查（全部满足才算过） |
|---|---|---|
| **B0**（W0 末） | 主代理/owner | 4 份文档存在且相互一致；契约签名冻结；Q1–Q4 决策记录；状态表初始化 |
| **B1**（W1 末） | 集成者单次执行 Unity 门禁 | ① 所有 W1 asmdef 编译 0 error（Editor 与 Player 目标分别检查，确认 runtime asmdef 无 UnityEditor 泄漏）；② EditMode V1–V5、V11、V14 全绿；③ 检查 `FeatureCoverageWindow` 的资产预览/选择与标签管理，运行 `FeatureCoverageGenerator` 生成覆盖资产并核对 HDRP 实际资产并集；④ 运行 `DebugConsolePrefabBuilder` 生成骨架 prefab 无 Missing，且层级/anchor/尺寸与 DESIGN §5.1/§5.1.2 一致；⑤ S4 spike 报告存在并有明确结论；⑥ 各 WP 回报无未解决阻塞；⑦ 门禁后清理检查：`git status` 仅预期文件 |
| **B2**（W2 末） | 集成者单次执行 Unity 门禁 | ① 编译 0 error；② EditMode V1–V5、V11、V14 仍绿；③ 重新运行 builder 装配三页面与抽屉池后 PlayMode V6、V12 全绿（无 Error/Exception）；④ 关键交互自查表（展开/收起、切页、改草稿/Apply 按钮禁用态、toast/confirm/overlay、横竖屏/折叠序列/安全区/触控目标 = R1–R9）逐项通过；⑤ 契约若变更已同步 DESIGN 并广播；⑥ 清理检查：无临时产物/未恢复资产 |
| **B3**（W3 末） | 集成者 + 审查子代理（只读） | ① V7–V13（含 R1–R9 与清理/留存核对）通过并留证据；② Windows Player 构建冒烟通过（含窗口/分辨率切换抽检）；③ 性能预算达标或有可信归因；④ HANDOFF/验收台账/DESIGN 同步；⑤ 审查子代理核对“声称→代码→证据”一致，无虚假通过 |

**门禁执行规则（关键：Unity 单实例锁）**

- 同一时间只允许**集成者**启动 Unity（Editor 批处理/测试/构建）；并行子代理**只写代码与测试，不启动 Unity**，避免项目锁冲突与并发测试互踩。
- 每个子代理完成时输出“ready-for-gate 回报”（§4.4），由集成者汇总后在**一次** Unity 调用中完成编译+测试+生成器，减少导入/编译时间。
- 门禁失败：集成者把错误按文件归属路由回对应 WP 修复，修复后重跑门禁；单波次连续 2 次失败仍不过 → 停止推进，记录到 HANDOFF 并由 owner 决策（见 §7）。
- 一个 WP 不得修改另一个 WP 的文件；跨 WP 需要改动（例如契约补字段）→ 向集成者提交变更请求（包含：要改的签名/原因/受影响 WP），集成者批准后更新 DESIGN 并告知所有相关 WP；未批准不得改。

### 4.3 契约变更与接口冻结

冻结内容：DESIGN §4 的全部类型名、字段名、命令 Kind/Key 语义、接口方法签名、程序集名与目录路径。W0 后如需变更仅允许**向后兼容的增量**（新增命令/字段/接口方法带默认实现或 optional），破坏性变更必须升级到下一轮计划并更新全部文档。

### 4.4 子代理输入/回报模板

**下发 brief（集成者 → 子代理）必须包含**：

1. 角色与 WP 编号、目标（一句话）与验收标准（对应任务 ID/V 编号）。
2. 必读输入：`PLAN/01-GraphicsDebugConsole/docs/DESIGN.md` 指定章节、`research.md` 指定章节、本 todolist §2/§4。
3. 允许创建/修改的路径清单（来自 §2.2）与禁止修改清单（其他 WP 路径、现有 `Fps.cs`、ThirdParty、Packages、ProjectSettings、PLAN）。
4. 约束摘要：不改公开契约、不引第三方包、不启 Unity、不写注释的默认原则（除非必要说明）、不用反射访问 HDRP、纯逻辑必须可 EditMode 测试。
5. 回报格式要求。

**子代理回报（ready-for-gate）必须包含**：

```text
WP: <编号>  状态: ready | blocked
交付文件: <路径列表>
编译/静态自查: <如何确认；已知风险>
测试: <新增测试文件 + 用例列表；是否运行过（未运行则说明由门禁运行）>
契约偏差: 无 | <列出需批准的变更请求>
已知问题/未覆盖: <列出>
证据/备注: <生成器输出、spike 数据等（如有）>
```

### 4.5 并行冲突处理

- 同名文件冲突：由 §2.2 所有权避免；公共类型（如 `IClipboard` 小工具）由集成者先建占位或归入指定 WP。
- asmdef/公共 fake：由 WP-A/WP-B 在各自首轮提交中提供；其他 WP 只引用不修改（需要增引用 → 变更请求）。
- 子代理之间不直接通信；依赖信息通过已冻结契约与集成者转达；集成者是唯一写 PLAN 与合并结论的人。

---

## 5. 执行顺序

| 波次 | 内容 | 门禁 |
|---|---|---|
| W0（完成） | 设计/研究/计划/交接 4 份文档冻结；契约冻结；开放问题列出 | B0 通过（2026-12-19） |
| W1 | WP-A(C1–C4) ∥ WP-B(S1–S5，优先 S4 spike) ∥ WP-C(U1–U4,U8 + prefab builder) ∥ WP-D(T1–T4)；集成者建 asmdef/测试骨架与公共 fake（如需） | B1 |
| W2 | WP-E(U6) ∥ WP-F(U5) ∥ WP-G(U7)；集成者用 builder 装配 prefab 并跑 smoke + R1–R9 自查 | B2 |
| W3 | 集成者 I1–I7（含 V13 清理/留存）；可选只读审查子代理并行核对声称/代码/证据 | B3 |
| W4（可选，owner 决定后） | P2：Volume/相机 FrameSettings 轻量实时调参、DynamicRes/Scalable 抽屉、Android 验证（Q1/Q4） | 另立条目 |

**W1 内建议顺序**：WP-B 的 S4 spike 最先产出结论（哪怕先用临时未提交脚本）；WP-A 的 C1–C3 先于 C4；WP-C 的 U8 纯求解器（不依赖 U1）与 U1 prefab builder 并行先行，U2–U4 依赖 U8 与 U1；WP-D 可全程并行。集成者在 W1 第一小时内创建目录/asmdef/测试 asmdef 骨架与 `Tests/Shared/Fakes/`，避免四个子代理各自建冲突。

---

## 6. 验证矩阵与证据落点

| 验证 ID | 方式 | 对应任务 | 证据落点 |
|---|---|---|---|
| V1 | EditMode：合并器/合同 | C1 | `Tests/EditMode/WP-A/`；证据 `validation/V1/` |
| V2 | EditMode：调度状态机 | C2、S5 | `Tests/EditMode/WP-A/`；`validation/V2/` |
| V3 | EditMode：预设目录映射 | C3、S1 | `Tests/EditMode/WP-A|WP-B/`；`validation/V3/` |
| V4 | EditMode：白名单往返 + 覆盖 Gate（`RenderPipelineSettings` 值拷贝，不写磁盘资产） | S3 | `Tests/EditMode/WP-B/`；`validation/V4/` |
| V5 | EditMode：FpsMath/Ring/Formatter/草稿 diff | C4、T1–T3 | `Tests/EditMode/WP-A|WP-D/`；`validation/V5/` |
| V6 | PlayMode：prefab 实例化/单例/球/面板/切页/控制台共存 | U1–U4、I1 | `Tests/PlayMode/`；`validation/V6/` |
| V7 | PlayMode（Editor）：真实资产切档 + RP Apply/Reset/Restore（按 S4 口径） | I2 | `validation/V7/`（摘要 + 日志摘录） |
| V8 | Player（Windows）：构建冒烟 + 交互 + 导出文件 + 退出 + 无 Editor 泄漏 | I3 | `validation/V8/`（构建 GUID、运行记录、导出文件样本） |
| V9 | Player/Profiler：空闲开销 | I4 | `validation/V9/`（采集窗口/数值/归因） |
| V10 | 负向：无覆盖/非 HDRP/无控制台插件 | I5 | `Tests/EditMode|PlayMode`；`validation/V10/` |
| V11 | EditMode：响应式求解器/指标矩阵（DESIGN §5.7.5 R1/R2/R4/R5/R6/R9 对应视口、dpi、textScale、安全区、异常输入） | U8 | `Tests/EditMode/WP-C/`；`validation/V11/` |
| V12 | PlayMode + Player 抽检：响应式 prefab 边界/重叠断言 + 折叠/分屏序列状态保持（R3）+ Player 真实窗口/分辨率切换（R1/R2/R4/R7/R8） | U8、U2–U4、U5–U7、I3 | `Tests/PlayMode/WP-C/`；`validation/V12/` |
| V13 | 收尾核对：清理/留存清单（DESIGN §8.3）、`git status` 仅预期文件、验证证据/命令齐全、TearDown 恢复 | I7 | `validation/V13/Cleanup.md` |
| V14 | EditMode/Editor：覆盖面板资产选择/`HDRP:IncludeInBuild` 标签管理与 FeatureCoverageGenerator 输出一致；不改其它标签或 `allowShaderVariantStripping` | S3 | `Tests/EditMode/WP-B/`；`validation/V14/` |
| S4 | Spike：运行时写回重建行为（Editor + Player） | S4 | `validation/S4/Report.md` + 脚本/日志 |

证据规则：每条证据写清基线 SHA、Unity 版本、平台/API、被测资产与档位、执行方式（批处理命令/测试筛选项）、实际值 vs 门槛、pass/fail/blocked；失败与降级也入库；不覆盖旧快照。

### 6.1 验证/收尾/清理流程（与 DESIGN §8.1–§8.4 同步执行）

- **门禁流程**：子代理 ready-for-gate 回报 → 集成者单次 Unity 门禁（编译 Editor/Player → EditMode V1–V5/V11/V14 → coverage panel/generator → builder → PlayMode V6/V12）→ 证据入 `validation/<ID>/` → 修复路由与重跑（同 Barrier 连续 2 次失败停波）→ 清理检查（`git status` 仅预期文件）→ 更新 HANDOFF/todolist/DESIGN → 集成者按里程碑本地提交（不 push）。
- **测试改动**：本项目当前无既有自动化测试目录，**不改任何现有测试**；新增独立 `Tests/EditMode|PlayMode`（asmdef 归集成者，测试文件按 WP 子目录）；V4 只操作值拷贝不写磁盘资产，V7 TearDown 恢复初始质量档与显示参数并断言。详见 DESIGN §8.2。
- **清理/留存**：代码/文档/验证摘要与 Test XML 入库；原始 Unity 日志、大截图、Player 构建产物、Library/Temp/Logs/Builds 不入库；S4 临时 harness 结论落盘后删除；详见 DESIGN §8.3 与 V13。

---

## 7. 停止条件与回退

1. **S4 spike 失败/不确定**（Player 中写回 `currentPlatformRenderPipelineSettings` 无法确认重建、且无可行受控刷新）：Pipeline 页降级为只读展示 + 预设切换；不阻塞 Quality/Display/Tools 交付；把结论写入 DESIGN 与 HANDOFF，作为降级发布。
2. **构建覆盖无法保证**（生成器/面板口径与实际构建资产集不一致，或开关后缺变体/报错）：保持运行时默认拒绝 + 维持各资产原有 `allowShaderVariantStripping`；只允许通过 Feature Coverage 面板显式选择现有资产并管理 `HDRP:IncludeInBuild`，仍需开发包验证，不得凭空声明 Feature 覆盖。
3. **门禁连续两次失败**（同一 Barrier 修复后仍编译/测试不过）：停止进入下一波，集成者总结失败项更新 HANDOFF，交 owner 决策；禁止跳过门禁或降低验收门槛。
4. **解耦/运行时边界被破坏**（UI 引用 HDRP、runtime asmdef 引用 UnityEditor、Core 依赖 MonoBehaviour）：门禁直接判失败并要求重构，不接受“先过后面再改”。
5. **意外范围扩大**：引入新第三方包、修改 HDRP/Core 包源码、修改 IngameDebugConsole 源码、修改 `Fps.cs` —— 默认拒绝，需 owner 书面批准。
6. **UI PlayMode smoke 出现异常/事件泄漏**：阻断 B2，不允许带病进入 W3。
7. **响应式验收不通过**（R1–R9 任一在竖屏/折叠序列/安全区/最小触点场景下失败）：阻断 B2/B3；不得以“桌面能用”代替或降低 §5.7.5 门槛；修复后重跑 V11/V12。

回退：W1/W2 各 WP 独立目录、独立提交（由集成者按里程碑提交），失败可整体回退对应 WP 而不影响其他模块；禁止删除用户已有资产/场景。

---

## 8. 任务状态表

| 任务 | 状态 | 负责人（WP） | 证据/备注 |
|---|---|---|---|
| D0 设计文档（DESIGN/research/todolist/HANDOFF） | ✅ 完成（2026-12-19） | 主代理 | 本目录 4 份文档 |
| S4 Spike：写回重建行为 | ✅ 完成（2026-12-19） | WP-B | Editor PlayMode 与 Windows Player 均 `RESULT=confirmed`；`validation/S4/Report.md` |
| C1–C4 Core | ✅ 完成（2026-12-19） | WP-A | EditMode 过滤测试包含 Core 用例，31/31 通过 |
| S1–S5 Runtime 后端/覆盖/门面 | ✅ 完成（2026-12-19） | WP-B | 编译通过；Coverage generator/window 与 S4 证据已归档 |
| U1–U4,U8 UI 外壳/悬浮球/主题/响应式 | ✅ 完成（2026-12-19） | WP-C | Prefab Builder 成功；响应式矩阵 10/10 通过 |
| T1–T4 工具服务 | ✅ 完成（2026-12-19） | WP-D | Services 用例 7/7 通过 |
| U6 Quality/Display 页 | ✅ 完成（2026-12-19，B2） | WP-E | QualityPageView/PresetRowView/DisplayPageView；PlayMode 预设行与响应式用例通过 |
| U5 Pipeline 页/字段树 | ✅ 完成（2026-12-19，B2） | WP-F | PipelinePageView + InspectorTreeView/字段行；草稿/只读/未覆盖提示；EditMode 草稿用例 5 项与 PlayMode 草稿重排用例通过 |
| U7 Tools/PerfHud | ✅ 完成（2026-12-19，B2） | WP-G | ToolsPageView/PerfHudView/StatusBarView；HUD/退出确认 PlayMode 用例通过 |
| I1–I7 集成、验收、清理/留存 | ✅ 完成（2026-12-19，B3） | 集成者 | I1 Prefab/Theme/Coverage 重建；I2 V7（PlayMode 15 项内 2 项 E2E）；I3 V8 Player 冒烟；I4 V9 空闲 0 B/帧；I5 V10 三降级路径；I6 HANDOFF/DESIGN/todolist 同步；I7 V13 清理核对。证据：`validation/B2/`、`V7/`、`V8/`、`V9/`、`V10/`、`V12/`、`V13/`、`B3/` |
| W4 P0 主题 token 消费 | ✅ 完成（2026-12-19，B4） | 集成者 | `DebugUiTheme` 圆角精灵引用 + `DebugUiThemeBuilder` 生成 3 张 9-slice PNG；`DebugConsolePrefabBuilder` 应用 Sliced 精灵并消费 spacing/fieldHeight/rowHeight；PlayMode `PrefabUsesThemeSpritesAndLayoutTokens` |
| W4 P0 控件打磨 | ✅ 完成（2026-12-19，B4） | 集成者 | Display/Pipeline `TMP_Dropdown`/`TMP_InputField` 校验/keyboard submit/禁用态；`CompactRowLayout` Compact 两行 + MinTouch；草稿语义与既有 15 项回归通过 |
| W4 P1 V17 展开态开销（V9b） | ✅ 完成（2026-12-19，B4） | 集成者 | Player 展开 Pipeline 29 字段 120 帧：111 帧 0 B、刷新帧 9×约 15KB/次、平均 16.672ms；滚动最大 16.750ms；`validation/V17/` |
| W4 P1 V18 Coverage 开发包 | ✅ 完成（2026-12-19，B4） | 集成者 | 4 资产 15 特性 Coverage 构建 Player；已覆盖 SSR 关→开重建渲染正常；未覆盖 SSRTransparent 拒绝；标签/Coverage 恢复；`validation/V18/` |
| W4 最终门禁与清理 | ✅ 完成（2026-12-19，B4） | 集成者 | Builder 返回码 0；EditMode 66/66、PlayMode 23/23（含真实射线点击、Dropdown 弹层与顶部区域高度回归）；缺字警告 0；临时产物清理；`validation/B4/`、`validation/V13/Cleanup.md` |
| W5 Volume 体积页 Core/Runtime（扫描、编辑、克隆、恢复） | ✅ 完成（2026-12-19，B5） | 集成者 | `VolumeModels.cs` + `VolumeBackend.cs`；扫描场景全部 Volume（含禁用/非激活），运行时 Profile 克隆隔离；EditMode `VolumeBackendTests` 7 项通过 |
| W5 Volume 体积页 UI/Prefab（页签、三层树、恢复） | ✅ 完成（2026-12-19，B5） | 集成者 | `VolumePageView`/`VolumeTreeView`；第 4 页签“体积”（索引 3），工具页延至 4；`DebugConsolePrefabBuilder` 重建 Prefab；PlayMode `VolumePageTests` 3 项通过 |
| W5 最终门禁与清理 | ✅ 完成（2026-12-19，B5） | 集成者 | Builder 返回码 0；EditMode 73/73、PlayMode 26/26；缺字警告 0；证据 `validation/B5/`、`validation/V13/Cleanup.md` |
| P2 owner 决策项 | ⬜ 待 owner 决策 | owner | 字体/包体精简、Android/IL2CPP 真机/安全区验收；本轮未实现，v1 沿用 Q4 |

**W0 完成记录（2026-12-19）**：读取参考计划 `E:/GitHub/Glx.CustomURP/URPSample01/PLAN/Done/20-Ray_tracing`（HANDOFF/todolist/research 结构），核实项目 Unity 2022.3.62f1 / HDRP 14.0.12 / Quality 6 档 3 资产映射 / 4 个 HDRP 资产特性开关 / 旧 Input Manager / Test Framework 1.1.33 / IngameDebugConsole v1.9.1 API / HDRP 运行时写回与构建期变体裁剪源码行号；输出 DESIGN.md、research.md、todolist.md、HANDOFF.md。未修改任何代码/资产/包。

**W0 rev1（2026-12-19）**：补充 DESIGN §5.1 prefab 详细层级、§5.1.1 线框示意图（收起/横屏四页/竖屏底部抽屉/状态层/折叠屏切换）、§5.1.2 布局参数表、§5.7 响应式/比例/折叠屏规范与 R1–R9 验收标准；新增 U8 任务、V11/V12 验证与 B1–B3 门禁项（求解器矩阵、PlayMode 边界断言、状态保持与 Player 抽检）。

**W0 rev2（2026-12-19，自审修订）**：消除 ID 冲突（WS2 任务 B1–B5 更名 S1–S5，spike 更名 S4，Barrier 保持 B0–B3）；新增 DESIGN §3.3 模块改动清单、§8.1 验证与收尾流程、§8.2 测试改动与落点、§8.3 产物清理与留存、§8.4 善后工作；新增 I7/V13 与 B1–B3 清理检查项；冻结 v1 可编辑组与只读组（Q1 推荐值）；修正球尺寸/拖拽阈值/草稿基准/响应式 R1 等表述；补 `GetRenderPipelineAssetAt` Player 兜底与测试误写资产风险。

**W0 rev3（2026-12-19，owner 决策与路径更新）**：确认 Q1–Q4；插件根目录统一为 `Assets/Plugins/Glx.GraphicsDebugConsole/`；Q2 增加 Feature Coverage Editor 面板，按显式选择管理 `HDRP:IncludeInBuild` 标签并沿用各资产现有 stripping 设置；新增 S3 交付与 V14/B1 验收。

---

## 9. 执行日志（追加式；由集成者在每个 Barrier 后追加）

```text
[2026-12-19] W0 完成：设计冻结，B0 通过。无代码改动。下一步：启动 W1 四个并行 WP，优先 S4 spike。
[2026-12-19] W0 rev1：补充 UI 线框图/详细 prefab 层级/布局参数与响应式规范（DESIGN §5.1/§5.1.2/§5.7），新增 U8 + V11/V12 + R1–R9 验收门槛。
[2026-12-19] W0 rev3：确认 Q1–Q4 并统一插件产物目录；Q2 增加 Feature Coverage Editor 面板与 V14 验收要求。
[2026-12-19] W1 启动：创建插件根目录、六个 asmdef 骨架与 Tests/Shared/Fakes/；WP-A/B/C/D 已并行下发，子代理不得启动 Unity。
[2026-12-19] B1 前置：Unity 编译返回码 0；限定 EditMode 29/29 通过；Feature Coverage 生成 4 个 HDRP 资产并集；Prefab Builder 生成骨架成功。首次未过滤测试生成的 HDRP 包临时资产已清理；V14/S4 待完成。
[2026-12-19] B1 完成：EditMode-v14 31/31；V14 标签与 Coverage Gate 通过；Feature Coverage Generator 与 Prefab Builder 成功；S4 Editor PlayMode `confirmed`（3 个观察帧）与 Windows Player `confirmed`（1 个观察帧）均已归档。S4 临时脚本、场景对象、Player 构建输出和原始日志已按规则清理。
[2026-12-19] B2 完成：修复编译阻塞（SystemInfoSnapshot 歧义、测试 asmdef 与 Editable 字段、FloatingBall 零尺寸 clamp）；实现草稿模型、告警/Toast、SetPerfSampling；四页/字段树/PerfHUD/StatusBar 与 Prefab 四页骨架落盘；ToastItem 拆分与 ConfirmDialog/Transition 激活修复；Coverage 重建 4 资产 15 特性；EditMode 58/58、PlayMode 6/6 通过。已知限制：缺 CJK TMP 字体（中文显示占位符）待 owner 决策。证据：validation/B2/。
[2026-12-19] V7 完成：Editor PlayMode 端到端（真实资产切档 Low↔Medium、RP 草稿 Apply/Restore 与 Busy/Idle 收敛）2 项通过，PlayMode 总计 8/8；无重建超时警告。证据：validation/V7/。
[2026-12-19] V8 完成：Windows Standalone Development Player 构建 Succeeded（errors=0）；Player 冒烟通过（bootstrap/EventSystem/四页/页签/HUD/退出确认取消/日志导出回退路径），退出码 0；临时探针/场景/构建输出/本地导出已清理，脱敏样本见 validation/V8/。V13 阶段核对：validation/V13/Cleanup.md；待收尾：V9 开销、V10 非 HDRP 负向、最终 B3 签收。
[2026-12-19] W3/B3 完成：
  1) V9/I4 空闲开销：修复 CommandCoalescer 空队列分配、PublishState 每帧构建、周期刷新无门控；Player 30 帧托管/Profile GC 0 B、watcher 布局重算 0、平均 16.644ms；5 轮分辨率后稳态 10 帧 0 B/0 重算。证据 validation/V9/。
  2) V10/I5 负向降级：HdrpPipelineBackend 注入 provider；EditMode NegativePathTests 4 项 + PlayMode InteractionDegradeTests 3 项；空覆盖拒绝（既有）与无控制台 ring buffer 回退（V8）沿用。证据 validation/V10/。
  3) 中文字体/主题/多语言（owner：先引入中文字体，然后做多语言切换显示）：Noto Sans SC Regular OTF（OFL，Theme/Fonts/OFL.txt）+ DebugUiThemeBuilder 生成 2048 动态 SDF 字体资产；DebugUiTheme token 化构建器；DebugLocalization/LocalizedText 中/EN 切换 + Header LanguageButton；ConfirmDialog Card/Toast 安全宽度、符号替换；LocalizationFontTests 2 项通过，PlayMode/Player 缺字警告 0。
  4) V12 Player 分辨率抽检：5 轮（1280x720/1024x768/800x600/600x800/1280x720）90/90 PASS；发现并修复 ResponsiveLayoutController.ReadMetrics 误读 CanvasScaler.scaleFactor（ScaleWithScreenSize 下恒为 1）导致非 1080p 面板比例错误，改为 Canvas.scaleFactor 并新增 PlayMode LayoutMetricsUseCanvasScaleFactor 回归。证据 validation/V12/Summary.md + PlayerVerify.log。
  5) 最终门禁：EditMode 65/65、PlayMode 15/15（validation/B3/EditMode.xml、PlayMode.xml）；临时探针/临时场景/Player 构建输出/原始日志已清理；V13 核对更新（validation/V13/Cleanup.md）；文档同步（HANDOFF rev8、DESIGN、todolist）。B3 通过。
[2026-12-19] W4/B4 完成：
  1) 主题 token 消费（P0）：DebugUiTheme 增加 panelSprite/cardSprite/buttonSprite；DebugUiThemeBuilder 生成 Theme/Sprites/Rounded{Panel,Card,Button}.png（64x64 RGBA32、9-slice border=radius+1）；DebugConsolePrefabBuilder 应用 Sliced 精灵并消费 spacing/fieldHeight/rowHeight token；PlayMode PrefabUsesThemeSpritesAndLayoutTokens。
  2) 控件打磨（P0）：Display 页帧率/VSync/全屏/分辨率改 TMP_Dropdown，自定义宽高改 TMP_InputField（320–16384 校验/键盘提交/回退/禁用态）；Pipeline 枚举改 InspectorEnumFieldView（Dropdown），数值改 InspectorNumberFieldView（InputField+Min/Max 校验+脏点/原因）；新增 CompactRowLayout（ILayoutGroup）实现 Compact 两行并接入 SetMinTouch/SetCompact；新增 PlayMode W4ControlsAndThemeTests 5 项，既有 15 项回归通过。
  3) 稳态发布（V17 相关）：PublishState 快照未变不重复发布，Perf NaN 相等比较；EditMode SnapshotsWithUnavailablePerfAreEqual + PlayMode ExpandedPipelinePageSteadyStateDoesNotRepublishUnchangedState。
  4) V17/V9b 展开态开销：Windows Development Player，面板展开 Pipeline 29 字段、4Hz；120 帧 111 帧 0 B、9 非零帧（4602 + 8×15023 B），刷新帧平均 16.672ms/最大 16.683ms，stateChanges=0/applyDelta=0；滚动 60 帧 56 帧 0 B、最大 16.750ms；ProfilerRecorder GC Allocated In Frame + 64KB 自测验证。证据 validation/V17/。
  5) V18 Coverage 开发包：Q2 显式选择 4 个 HDRP 资产（HDRP:IncludeInBuild）生成 4 资产 15 特性 Coverage；Development Player 构建 Succeeded errors=0；已覆盖 SSR 关→开 Apply 成功/Busy/重建/1280x720 渲染正常（mean=0.1718 variance=0.0104）；未覆盖 SSRTransparent 被拒绝（Player 日志行）；标签/EditorPrefs/Coverage 恢复。证据 validation/V18/。
  6) 最终门禁：DebugConsolePrefabBuilder.BuildMenu 返回码 0（主题/精灵哈希一致；Prefab 重建后测试通过）；EditMode 66/66、PlayMode 20/20（追加真实点击修复后 21/21）；缺字警告 0；临时探针/场景/构建输出/原始日志清理；证据 validation/B4/、V13/Cleanup.md 追加 W4 记录；文档同步（HANDOFF rev9、DESIGN、todolist）。P2（字体/包体精简、Android/IL2CPP 真机/安全区）待 owner 决策。B4 通过。
[2026-12-19] W4 追加修复（真实点击）：
  1) 复现：新增 PlayMode 射线点击用例（GraphicRaycaster + ExecuteEvents）模拟点击悬浮球打开面板→点击 TabButton2/CloseButton；修复前失败，顶部命中 `GraphicsDebugConsole(Clone)/Backdrop`。
  2) 根因：Prefab 根子节点顺序为 SafeRoot → Backdrop → TransitionOverlay，展开时 Backdrop CanvasGroup blocksRaycasts=true 位于面板上层，全屏遮挡面板/确认框/Toast 的真实射线；旧测试均直接 onClick.Invoke 未覆盖射线路径。
  3) 修复：DebugConsolePrefabBuilder 先创建 Backdrop（初始 alpha=0/interactable=false/blocksRaycasts=false）再创建 SafeRoot，恢复 DESIGN §5.1 的 Backdrop → SafeRoot → Overlay 顺序；重新 BuildMenu 生成 Prefab。
  4) 回归与门禁：RealPointerClicksReachBallTabsAndCloseButton 通过；EditMode 66/66、PlayMode 21/21；B4 XML 与 Summary、HANDOFF、V13 更新；本地提交（不 push）。
[2026-12-19] W4 追加修复（Dropdown 弹层）：
  1) 复现：临时探针观察到 TMP Dropdown 弹层 Canvas `override=True`, `sortingOrder=30000`，与根 Canvas `30000` 同序；新增 PlayMode DropdownPopupRendersAbovePanelAndReceivesClicks 在修复前失败：`Expected >30000 But was 30000`。
  2) 根因：TMP_Dropdown.SetupTemplate 固定将弹层 Canvas sortingOrder 设为 30000，与本系统根 Canvas 相同，弹层绘制在面板/状态栏下层被遮挡。
  3) 修复：新增 Runtime/UI/Common/DebugDropdown.cs（TMP_Dropdown 子类）覆写 CreateDropdownList，将弹层 Canvas sortingOrder = rootCanvas.sortingOrder + 10（30010；Blocker 30009）；DebugConsolePrefabBuilder 所有 Dropdown 改用 DebugDropdown 并重建 Prefab。
  4) 回归与门禁：DropdownPopupRendersAbovePanelAndReceivesClicks 通过（射线打开→断言排序→射线点选 90fps→命令/关闭）；EditMode 66/66、PlayMode 22/22；B4 XML/Summary、HANDOFF、DESIGN、V13 更新；本地提交（不 push）。
[2026-12-19] W4 追加修复（顶部区域高度/Inspector 空间）：
  1) 探针：运行时 Header=309.83/TabBar=297.83/StatusBar=285.83/Content=253.83（面板 1147.31），虽 min/pref 为 56/44/32。
  2) 根因：LayoutElement.flexibleHeight 默认 -1 被忽略，回退使用 Header/TabBar/StatusBar 自身 HorizontalLayoutGroup 上报的弹性高度，被 DebugPanel VerticalLayoutGroup 分配剩余空间。
  3) 修复：DebugConsolePrefabBuilder.SetPreferredHeight 统一 flexibleHeight=0，并对 ConfirmButtons/PresetRowTemplate/DisplayQuickRow/PipelineFooter/GroupHeaderTemplate/CreateCard/SetupTwoLineRow 固定高度 LayoutElement 写 flexibleHeight=0；重建 Prefab。
  4) 回归与门禁：新增 HeaderTabsAndStatusKeepCompactHeightForContent（Header=56/TabBar=max(44,Field)/Status=32/Content=剩余且 >75% 面板）；EditMode 66/66、PlayMode 23/23；B4 XML/Summary、HANDOFF、DESIGN、V13 更新；本地提交（不 push）。
[2026-12-19] W5/B5 完成（Volume 体积页）：
  1) Core/Runtime：新增 VolumeSnapshot/VolumeItemViewState/VolumeFeatureViewState、命令 EditVolumeField/RestoreVolumeEdits/SetVolumeScanning（Immediate）；RpFieldDescriptor 增加 EditCommand/EditPhase/CommandKeyPrefix 向后兼容字段；VolumeBackend 扫描场景全部 Volume（FindObjectsByType + FindObjectsInactive.Include）并稳定排序；属性 Enabled/Global/Weight/Priority/BlendDistance 与 Feature Active/参数（Bool/Int/Float/Enum）可编辑，Color/Vector/Texture 只读；Profile 编辑通过 volume.profile 运行时深拷贝，不写回 sharedProfile；首次编辑记录基线，RestoreVolumeEdits/Shutdown 恢复属性、还原内部 Profile 并销毁副本；仅 Volume 页签可见时扫描。
  2) UI/Prefab：新增第 4 页签“体积/Volume”（索引 3，工具页顺延索引 4）；VolumePageView + VolumeTreeView 三层折叠树（复用 Inspector 行模板，●/○ 指示 overrideState）；摘要卡与“恢复原始”按钮；DebugPanelView/TabBarView 扩至 5 页；DebugUiInstaller 绑定、MinTouch/Compact 与页签流控索引更新；ResponsivePrefabTests 工具页签改 TabButton4；DebugConsolePrefabBuilder 重建 Prefab（含 VolumePage/TabButton4）。
  3) 测试与门禁：EditMode 新增 VolumeBackendTests 7 项；PlayMode 新增 VolumePageTests 3 项；最终 EditMode 73/73、PlayMode 26/26；builder 返回码 0；PlayMode 缺字警告 0、无异常；证据 validation/B5/、V13 更新。v1 限制：非标量参数只读、暂不能关闭 overrideState、仅已加载场景 Volume。
```

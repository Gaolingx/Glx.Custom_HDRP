# 08 · Standalone 正式 Player SR SDK 激活、SR/RR 联合会话热切换与 Legacy 清理 — 设计契约

- 文档状态：设计契约终稿（单一终稿状态，作为下一轮代码实施与验收的唯一契约定义；验证矩阵只写判据、不回填结果）
- 代码基线：仓库 `E:\GitHub\Glx.Custom_HDRP`，分支 `main`，实施前代码基线提交 `f51956c`（已落地并实跑通过的 Editor 联合会话提交）。
- 总目标：**统一原生会话宿主模型——Player `GlxDLSSRR.dll`（正式 `GLX_RR_UNITY_HOST` 会话宿主，不再依赖 `PLAYER_DEV_HOST`）完整激活 Streamline DLSS-SR SDK 并具备 RR/SR 会话生命周期 ABI；Standalone Player 内 SR、RR 与 Classic 之间基于进程内单一联合会话热切换；同时清理开发阶段遗留的 legacy C ABI 导出、测试/witness 桩导出、探针目标与 CLI 探针开关代码（不保留旧 ABI 兼容层，允许重写调用与测试）。**
- 上游只读契约：`PLAN/02-DLSS_RR-Integration/docs/DESIGN.md`、`PLAN/03-DLSS_SR-Integration/docs/DESIGN.md`、`PLAN/04-DLSS_Plugin_Clean/DESIGN.md`、`PLAN/05-DLSS_Resolution_Panel/docs/DESIGN.md`、`PLAN/06-DLSS_RR_Debug_Panel_Removal/docs/DESIGN.md`、`PLAN/07-DLSS_RR_Editor_Host_Slim/docs/DESIGN.md`、`PLAN/08-DLSS_RR_Multi_Flight/docs/Editor/DESIGN.md`（下称 **08 Editor DESIGN**）均**只读不改**，仅通过 §0.2 登记有限覆盖。
- 触发输入：Owner 确认 Standalone 需要热切换并一并放开正式 `GLX_RR_UNITY_HOST` 构建的 SR SDK 激活；在已跑通 SR/RR 全流程的前提下，明确要求一并清理开发阶段调试遗留的 legacy 符号与冗余开关代码（不介意重写、不做旧 ABI 迁移兼容），并遵循本工程“非生产、不做迁移兼容”口径。

---

## 0. 治理、范围与契约索引

### 0.1 文档纪律（`PJ-GOV-01`）

1. 本文所有 `PJ-*` 契约（含超时、重试退避等常量与删除/保留名单）只在对应章节集中定义一次；其他章节、代码注释、测试断言说明与提交说明只按契约 ID 或名单章节引用，不另立第二份数值或删除清单。
2. 本文落库后作为唯一实施契约。下一轮代码与测试、重编双 DLL 的改动在 `PJ-VER-01` 全部验收通过后合并为**一个** `feat(dlss-rr):` 提交，不推送（push）、不设验收前代码提交、不做中间检查点提交。本文档内不回填验收实测数据（实测统计、删除用例清单与证据目录写入代码提交说明和交付回复）。
3. Editor 侧已验证的联合会话行为（提交 `f51956c` 的冷启动与双宿主互斥效果）不回退：Editor 宿主菜单与公开静态面、`RrHostRetirementFence` 既有方法签名与 `SessionState` 键名不变；清理宏与 legacy 符号后 Editor DLL 必须重新通过 Editor 图形化回归（`PJ-VER-01`）。共享托管文件 `Runtime/DlssRREditorRegistrationBackend`（迁移后）与 `NativeRR.cs`/`NativeSR.cs` 的清理须保证 Editor 宿主编译与运行不变。
4. 所有批处理测试、构建和图形化/Player 实跑前记录工作区未提交改动的文件清单与 SHA256 基线，运行后核对清理测试临时产物（`HDGlobalSetttingsTests_*`、`Assets/Temporary*` 等）。**严禁**用 `git checkout`/`git restore`/`git reset` 覆盖或丢弃 Owner 未提交的改动；若 Owner 在验收前新改了资产/ProjectSettings，用运行前字节备份精确还原或先保留 Owner 版本并确认无测试污染。提交前核对 `git diff --cached --name-only` 只含 §4 清单项；临时验收驱动 `.cs` 及其 `.meta` 用完即删、绝不入库。
5. 清理范围必须可机械验证：所有删除的导出符号、CMake `option`、CLI flag、源码/测试/DLL 文件以 `PJ-LEGACY-01` 名单为准，禁止顺手删除名单外的生产租约、多 flight、代际或跨域恢复底层能力；若编译或测试暴露名单外仍有引用的符号，先回到本文补登记再删（本文已入库时，只能把该符号改为保留并在提交说明记录偏差，不得扩大黑名单绕过编译）。

### 0.2 上游覆盖登记（仅以下条目；其余上游契约原样生效）

| 覆盖项 | 上游出处 | 本文修订 | 保留 |
|---|---|---|---|
| `glx_rr_editor_host_*` 不得从 `GlxDLSSRR.dll` 剥离、不得改名；以及 04 DESIGN `CL-EXP-01` 的双 DLL 导出白名单目标 | 04 DESIGN §0.4（行 111）、§1.2（行 133）与 `CL-EXP-01` 索引 | 仅对 `PJ-LEGACY-01` 明确列出的非 `editor_host` legacy RR 导出、`force_reset`、零引用测试/witness 导出与 `glx_rr_test_*` 实施删除；生产在用的 `glx_rr_editor_host_*`（除名单内 `force_reset` 外）**不改名、不剥离、保留符号拼写** | 生产会话/呈现/租约/曝光栅栏 `editor_host_*` ABI 的参数顺序、结构体二进制布局与枚举值不变；仍不引入 `.def` 文件（用编译宏与 PE 导出测试双向核对导出集合） |
| `GLX_RR_BUILD_UNITY_HOST` “with SDK activation closed” 与 `GLX_RR_BUILD_PLAYER_DEV_HOST` 分离的宿主 flavor 开关 | `CMakeLists.txt:4,138,148-168` 与 `GlxDLSSRR.cpp:22-24,273-286` 现行实现 | `PJ-LEGACY-01` / `PJ-NATIVE-01`：消除全部宿主 flavor 与 probe `option`；CMake 只产出 `GlxDLSSRR.dll`（Player）与 `GlxDLSSRREditorHost.dll`（Editor）两个会话宿主 DLL，均含 `GLX_SR_HOST` 真身与各自 Present 桥 | `GlxDLSSSR.cpp` 的非 `GLX_SR_HOST` 纯参数校验桩段仅为离线 `GLX_SR_TEST_MAPPINGS_ONLY` 测试保留（删其中 witness 子分支）；legacy `glx_rr_init` 不是保留关闭而是**直接删除导出**（`PJ-LEGACY-01`） |
| `DlssRRDevelopmentProbe.cs` 文件内含生产后端 `DlssRREditorRegistrationBackend` | 现行 `Runtime/DlssRRDevelopmentProbe.cs:11-198`（N1 探针）与 `:200+`（生产后端）混居同一文件 | `PJ-LEGACY-01`：生产后端类迁到干净命名的新文件，删除 N1 探针类/接口/配置与纯探针测试；收敛 `ExecutionStage` 为生产 `User` | `DlssRREditorRegistrationBackend` 的 public 类名、命名空间 `Glx.DLSSRR.Runtime` 及 HDRP 包调用的属性/方法签名（`ExecutionStage.User = 4`、`BoundExecutionStage`、`LiveExecution`、`UsesPipelineScheduling`、`AllocationReadback`、`TrySubmitExecution` 等）不变，HDRP 包源码零改动 |
| SR Player 关闭末尾 `present_stop`/`reset`、RR Player `Cleanup` 的 `ShutdownSdk`/`RestoreHost`；Player runner 单次拉起自停 | `DlssSRPlayerHost.cs:845-846`、`DlssRRPlayerHost.cs:691-739` 与两 `StartAfterSceneLoad` 现行实现 | `PJ-HOST-01` / `PJ-SRHOST-01` / `PJ-JOINT-01`：改为常驻监督 + 逻辑 attach/detach，正常热切换不触碰 `slShutdown`/`FreeLibrary`/`closeSdkCommon`/`present_stop`/`reset` | `MF-WIN-01` 多 flight 窗口参数与背压顺序不变量（08 Editor DESIGN `MF-HOST-01`）；`SrUnitySessionOwnership` 预留/`ObserveClose` 验证与冷却帧（`CL-RET-01`/`CL-SESS-01`）；lease 释放回执→销毁→ACK 顺序（`CL-RES-01`） |
| 运行时切换触发与 `SetUpscalerMode` 模式字段规则 | 05 DESIGN `UR-MODEL-01`/`UR-RESOLVE-01`；`RpTunableCatalog.SetUpscalerMode` 与 `HdrpPipelineBackend` 写入链 | `PJ-ACT-01`：明确 Player 热切换规范触发面、与 `FollowPipelineAsset`/`TryClearUserOverride` 的同步次序及单开关兼容 | 产品向 CLI `-glxRRMode=`（`lockMode`）与显式 `userModeOverride` 优先级（`RuntimeUserSwitchTests` 口径）；`UR-RESOLVE-01` 分辨率解析与 pin 规则；`UR-HOST-01` 分辨率拒绝降级 Classic 规则 |

### 0.3 契约索引

| 契约 ID | 名称 | 章节 |
|---|---|---|
| `PJ-GOV-01` | 文档纪律、提交顺序与工作区保护 | §0.1 |
| `PJ-AUDIT-01` | 原生宏缺口、Player 宿主生命周期与 legacy 符号普查审计 | §1 |
| `PJ-CONST-01` | 常量与超时参数单一定义 | §2.1 |
| `PJ-LEGACY-01` | Legacy 导出、测试/witness 导出、CMake 开关与探针代码清理契约 | §2.2 |
| `PJ-NATIVE-01` | 统一原生会话宿主目标与宏模型、正式 Player SR 激活规则 | §2.3 |
| `PJ-JOINT-01` | 原生联合会话接口与 Player 复用语义不变量 | §2.4 |
| `PJ-RTJOINT-01` | 托管 `PlayerStreamlineJointSession` 常驻会话与冷启动契约 | §2.5 |
| `PJ-HOST-01` | Player RR 宿主常驻监督、逻辑退役与栅栏收尾 | §2.6 |
| `PJ-SRHOST-01` | Player SR 宿主常驻监督、逻辑开关与互斥交接 | §2.7 |
| `PJ-ACT-01` | 运行时切换触发面、模式字段与优先级规则 | §2.8 |
| `PJ-FAIL-01` | 失败分类、Classic 回退与 fail-closed 边界 | §2.9 |
| `PJ-VER-01` | 验证矩阵与量化判据 | §3 |
| `PJ-TASK-01` | 实施文件清单（新增/修改/删除）与提交边界 | §4 |
| `PJ-DEC-01` | 已决事项记录 | §5 |

### 0.4 非目标

- 不覆盖 `lockMode`（CLI `-glxRRMode=`）锁定下的模式优先级，也不清除用户显式 `TrySetUserMode` 手动覆盖来强切 RR；规范运行时热切换入口按 `PJ-ACT-01` 走。
- 不支持真实设备丢失/TDR 或外部工具截走 Present 后进程内无重启恢复 SDK 会话；设备丢失仍保留 `GetDeviceRemovedReason` 检测与 Classic 回退。不支持 Nsight/RenderDoc/OBS 注入 hook 与常驻 `editorPresent` 桥同时共存。
- 不改 Streamline SDK 版本与 SDK 文件 SHA256 pin（`check_sdk` 段保留）、`eUseManualHooking` 契约、每帧 `slHookPresent1`/`slHookAfterPresent`/`slHookResizeSwapChainPre` 簿记链；不改 `PlayerHostPresent.cpp`/`EditorHostPresent.cpp` 的 vtable 槽位归属与 fault 判定。
- 不改内嵌 HDRP 包源码（`HDCamera.cs`、`HDRenderPipeline*.cs`、`RRGuideCapture.cs` 等调用的后端接口签名按 `PJ-LEGACY-01` 保留不变）；不改 `PlayerPrefs` 用户偏好语义、`FollowPipelineAsset` 默认值与 `UR-*` 分辨率规则。
- 保留原生 `stage_sdk_stop_v2`/`sdk_unload_result_v2`/`rr_restart_with_resident_ngx_v2`（Editor）等底层退役/兜底导出及 Editor `Recovery.cs` 跨域恢复支撑，不在本轮重写跨域恢复测试体系；但正常热切换路径**禁止**调用它们（`PJ-HOST-01`/`PJ-SRHOST-01` 已约束）。

---

## 1. `PJ-AUDIT-01` 原生宏缺口、Player 宿主生命周期与 legacy 符号普查审计（基线 `f51956c`）

### 1.1 原生编译形态与宏面现状

`GlxDLSSRR.cpp:22-24` 仅在 `GLX_RR_EDITOR_DEV_HOST || GLX_RR_PLAYER_DEV_HOST` 时派生 `GLX_RR_DEV_HOST`。现状四种形态：

| 形态 | 宏与源文件 | SR 原生实现 | 呈现桥与 `editor_host_*` 生命周期导出 |
|---|---|---|---|
| 非 Unity N1 离线库（`GLX_RR_BUILD_N1=ON` 且无 `GLX_RR_BUILD_UNITY_HOST`） | 无 `GLX_RR_UNITY_HOST`、无 `GLX_RR_DEV_HOST`、无 `GLX_SR_HOST` | `#else // GLX_SR_HOST` 导出桩（`session_open` 恒 `GLX_SR_UNAVAILABLE`） | 无 `PlayerHostPresent.cpp`，无 `editor_host_*` 生命周期导出 |
| 正式 `GLX_RR_UNITY_HOST`（`PLAYER_DEV_HOST=OFF`） | 仅 `GLX_RR_UNITY_HOST`；无 `GLX_RR_DEV_HOST`、无 `GLX_SR_HOST` | **桩** | **不编译 `PlayerHostPresent.cpp`、不编译约 40 个 `glx_rr_editor_host_*` 生命周期导出** |
| Player dev host（`PLAYER_DEV_HOST=ON`） | `GLX_RR_UNITY_HOST` + `GLX_RR_PLAYER_DEV_HOST` → 派生 `GLX_RR_DEV_HOST`，另有 `GLX_SR_HOST` | 真身 | 编译 `PlayerHostPresent.cpp`（内含 `namespace editorPresent`），导出生命周期接口 |
| Editor 宿主 | `GLX_RR_UNITY_HOST` + `GLX_RR_EDITOR_DEV_HOST` → 派生 `GLX_RR_DEV_HOST`，另有 `GLX_SR_HOST` | 真身 | 编译 `EditorHostPresent.cpp`（亦含 `namespace editorPresent`），导出生命周期接口 |

`GLX_RR_PLAYER_DEV_HOST` 全 C++ 源码仅出现 2 处（`GlxDLSSRR.cpp:22` 派生与 `:364` `editorDevHostOptedIn` 跳过 `Unity.exe` 进程名判断）；`GLX_RR_DEV_HOST` 共 26 处引用，包裹的全是 Unity 会话宿主状态与生命周期实现，并非测试专用代码。离线 CTest 可执行文件 `GlxRRN2Tests`/`GlxRRN3Tests` 通过 `#include "GlxDLSSRR.cpp"` 白盒编译且**不定义** `GLX_RR_DEV_HOST`/`GLX_RR_UNITY_HOST`（只用 `configure_bridge` 与可选 `GLX_RR_N3_WARP_TESTS`）；`GlxSRB1Tests` 定义 `GLX_SR_TEST_MAPPINGS_ONLY` 并链接主库。因此把 `GLX_RR_DEV_HOST` 全部并入 `GLX_RR_UNITY_HOST` 对离线可执行文件的编译结果**零变化**（两宏在离线可执行中原本同为未定义）。

### 1.2 Player 托管宿主现状障碍

- **Library 绑定**：Player 下 `NativeRR`/`NativeRREditorHost`/`NativeSR` 均绑定 `GlxDLSSRR`；`DlssRRPlayerHost`/`DlssSRPlayerHost`/`HDCamera` 依赖 `glx_rr_editor_host_*` 运行时 ABI。正式 `PLAYER_DEV_HOST=OFF` 构建缺失这些导出与 Present 桥，因此“只放开 SR”必须连同会话生命周期与 `PlayerHostPresent.cpp` 一起成为标准 Player 会话宿主。
- **单次拉起自毁、关闭即拆桥**：两 Player 宿主 `StartAfterSceneLoad` 只在场景首次加载后各拉起一次；SR 关闭尾部调 `present_stop`/`reset`（`DlssSRPlayerHost.cs:845-846`），RR `Cleanup` 调 `ShutdownSdk`（`stage_sdk_stop_v2` → `slShutdown` + 卸载校验）与 `RestoreHost`（`DlssRRPlayerHost.cs:691-739`）。SR `ActivePipelineAllowsSR`（`:501-515`）只看 `enableDLSS` 未排除 RR 双真。
- **Player 无跨域恢复**：`RrHostRetirementFence` 非 Editor 下 `Complete(owner, false)` 永久置 `s_Faulted = true`（进程级不可恢复）；`SrUnitySessionOwnership` 通过 `m_Reserved` 与 `m_CloseObservedFrame` 在验证 close 前持续阻塞 RR。
- **可复用基础**：`PlayerHostPresent.cpp` 实现 `namespace editorPresent`，`arm` 接受 `window = IntPtr.Zero`，自取 `v8->GetSwapChain()` 与 root HWND 并立即绑定 `bridge.identity/hwnd`，首个匹配线程 Present1 后 `state()` 即为 1，无 Editor 桥“32 次连续 Present”窗口；`closeSdkCommon` 只清回调保留 vtable 钩子，仅 `stop` 才 unpatch。`f51956c` 的 joint 原生代码只依赖 `GLX_RR_DEV_HOST` 全局状态与 `editorPresent` 公共符号，宏放宽即可跨 Editor/Player 复用。HDRP `ApplyRuntimeDynamicResolutionSettings` 原地写 `m_RenderPipelineSettings` 不触发 `OnValidate()`；`IsRRPlatformSupported` 与 RR Player preflight 均支持 `WindowsPlayer` + D3D12。

### 1.3 Legacy 导出、探针与冗余开关实测普查（删除名单的事实依据）

1. **PE 导出普查**：当前已部署 `GlxDLSSRR.dll` 85 个导出，`GlxDLSSRREditorHost.dll` 89 个导出（Editor 多 `joint_status`、`joint_stop_feature`、`glx_sr_joint_active_session_v1`、`rr_restart_with_resident_ngx_v2` 4 个）。`NativeRR` 类的 21 个 legacy RR 非 `editor_host` extern（`init`/`shutdown`/`create_viewport` 等）在排除 `NativeRR.cs` 声明后，生产调用点**仅出现在** N1 探针类 `DlssRRDevelopmentProbe.WindowsApi`（`:37-54`），正式 SR/RR 宿主与 HDRP 均不调用它们。例外必须保留的同名符号：`glx_rr_get_optimal_settings` 与 `glx_rr_get_optimal_settings_range` 同时被 `NativeRREditorHost`（`NativeRR.cs:205,207`）的生产后端使用；`glx_rr_get_last_error` 与 `glx_rr_get_host_device_generation` 被生产宿主广泛使用。
2. **零引用/测试专用导出**：`glx_rr_editor_host_force_reset` 在 C++ 中恒返回 `GLX_RR_E_UNAVAILABLE` 且全 C# 0 引用；`glx_sr_force_reset_v1` 在 `NativeSR.cs` 中无 P/Invoke 声明；`glx_sr_test_stage_retirement` 在 `GLX_SR_UNITY_RETIREMENT_WITNESS` 下编译且 0 C# 引用；15 个 `glx_rr_test_*` 函数在 `GLX_RR_UNITY_HOST` witness 块下编译，只被 `N3UnityPreflightTests.cs` 引用。`glx_rr_host_diagnostics_v1` 无 C# 调用，仅 `GlxRRN3Tests.cpp:1528-1531` 断言引用。
3. **CLI 探针开关**：`editorDevHostOptedIn` 共被 14 个 `-glxRR*` flag 调用（`PJ-LEGACY-01` C 列出全部名单）。在离线 CTest 可执行文件中（进程名非 `Unity.exe` 或缺 flag）该函数恒返回 `false`，故把全部调用点按 `false` 常量折叠后**离线 CTest 条件完全不变**，而运行期探针 dry-run/force 分支被干净移除；生产 `User` stage（`userExecution`）本就不依赖这些 flag。
4. **纯探针文件与测试耦合**：
   - `Runtime/DlssRRDevelopmentProbe.cs` 共两段：`:11-198` 是 `DlssRRDevelopmentConfig`/`IN1Api`/`DlssRRDevelopmentProbe` N1 探针，全仓外部引用只在 `RuntimeW2aTests.cs`；`:200+` 是生产 `DlssRREditorRegistrationBackend`。其嵌套 `ExecutionStage { R5b=1, B2=2, BeforeEvaluate=3, User=4 }` 的非 `User` 枚举值**外部引用为 0**（仅本文件 `:323,589` 使用），而 HDRP 包（`HDCamera.cs:550`、`HDRenderPipeline.RRDispatch.cs:41,77,142`、`RRGuideCapture.cs:178-210`）只读 `ExecutionStage.User`/`BoundExecutionStage`/`LiveExecution`/`UsesPipelineScheduling`/`AllocationReadback`。
   - 三个纯 legacy/witness 测试文件：`Tests/PlayMode/N0EventProbeTests.cs`（321 行，唯一引用 `GlxDLSSRRN0Probe`/`GlxDLSSRRN0SLDiagnostic` 的文件）、`Tests/PlayMode/N3UnityPreflightTests.cs`（3193 行，唯一引用 `GlxDLSSRRN3Preflight`、15 个 `glx_rr_test_*` 及大量 legacy `glx_rr_*` 的文件）、`Tests/EditMode/WP-R/RuntimeW2aTests.cs`（307 行，测试 `DlssRRDevelopmentProbe` 与 `GlxDLSSRRN3Live`）。
   - `RuntimeW1Tests.cs`（1225 行）不能整体删除：大部分用例是不加载 DLL 的纯托管服务/profile/帧批处理测试，仅 `X64LayoutAndImportMetadataWithoutLoadingLibrary`（`:1126`）与 `InteropRejectsInvalidEnumsAndMalformedBuffers`（`:1206`）硬编码断言了 legacy P/Invoke 声明面，需改写而非删除整个文件。
   - `x86_64/` 中 `GlxDLSSRRN0Probe.dll` 与 `GlxDLSSRRN0SLDiagnostic.dll` 两个已跟踪探针 DLL 的 GUID（`4e3dfaba...`、`bf2cb154...`）在 `ProjectSettings`/`Assets` 其他文件中均无引用；`GlxSRB2Host.cpp` 无任何 C# `DllImport` 引用。

---

## 2. 重构契约

### 2.1 常量与超时参数单一定义（`PJ-CONST-01`）

以下常量是本文唯一的数值定义点；其他章节与代码注释只引用名称，不再重复字面量：

| 常量名 | 冻结值 | 用途 |
|---|---|---|
| `JointSdkStartTimeoutSeconds` | `45.0` | `PlayerStreamlineJointSession` 冷启动（设备观察 + Present 候选 + SDK start fence）总超时 |
| `JointPresentStopTimeoutSeconds` | `5.0` | 冷启动前置 `present_stop` 排空超时（仅冷启动用一次） |
| `JointPresentArmMaxAttempts` | `3` | 冷启动 `present_observe`/`present_candidate` 最大尝试次数 |
| `JointFeatureStopTimeoutSeconds` | `10.0` | `joint_stop_feature` 轮询非 `Pending` 超时 |
| `LogicalAttachTimeoutSeconds` | `30.0` | Player 单个 SR/RR 逻辑会话 attach（逻辑 open/registration 等待）与关闭回执监督超时 |
| `LeaseRetirementTimeoutSeconds` | `20.0` | Player RR 停止时 lease release 回执与 GPU fence 等待超时（沿用现行 Player `Cleanup` 口径） |
| `HostRetryBackoffSeconds` | `2.0` | 可重试的逻辑会话启动失败后的监督重试退避间隔 |
| `SwitchSettleSeconds` | `3.0` | 验收驱动判定某模式进入稳态所需的连续健康时长 |

### 2.2 Legacy 导出、测试/witness 导出、CMake 开关与探针代码清理契约（`PJ-LEGACY-01`）

本节是全部删除名单与保留红线的**唯一**定义处；`PJ-NATIVE-01`、`PJ-VER-01`、`PJ-TASK-01` 只按本节条目执行与核验，不另写第二份删除清单。

#### A. 原生导出符号删除名单（C++ 导出定义连同对应头文件声明一起删除）

1. **基础 20 个 legacy 非 `editor_host` RR C ABI 导出（精确符号名；再加 A.2 的 `glx_rr_host_diagnostics_v1` 共 21 个）**：
   - `glx_rr_init`、`glx_rr_shutdown`、`glx_rr_set_d3d12_device`、`glx_rr_query_support`
   - `glx_rr_create_viewport`、`glx_rr_allocate_viewport`、`glx_rr_update_viewport`、`glx_rr_destroy_viewport`
   - `glx_rr_get_state`、`glx_rr_submit_frame`、`glx_rr_get_submission_result`、`glx_rr_get_render_event_func`
   - `glx_rr_register_resource_generation`、`glx_rr_cancel_unhanded_batch`、`glx_rr_prepare_allocation_only`
   - `glx_rr_prepare_shutdown`、`glx_rr_begin_retirement`、`glx_rr_prepare_release`、`glx_rr_get_release_receipt`、`glx_rr_ack_host_retired`
   - 上述 5 行每行 4 个共 20 个符号，另加下条第 1 项中的 `glx_rr_host_diagnostics_v1`，合计 21 个非 `editor_host` RR 删除符号（下表为无歧义的扁平名单）。
2. **扁平精确删除名单（源码层面共 24 个命名符号 + 15 个 `glx_rr_test_*` 前缀符号；其中 `glx_sr_test_stage_retirement` 与 15 个 `glx_rr_test_*` 属 witness 宏块，在基线 DLL 中原本未编译，故当前已部署 PE 实际净减 23 个导出：Player 85→65、Editor 89→66）**：
   - 非 `editor_host` RR（21 个）：上述第 1 条的 20 个符号（4+4+4+4+4 = 20，即 `glx_rr_init`、`glx_rr_shutdown`、`glx_rr_set_d3d12_device`、`glx_rr_query_support`、`glx_rr_create_viewport`、`glx_rr_allocate_viewport`、`glx_rr_update_viewport`、`glx_rr_destroy_viewport`、`glx_rr_get_state`、`glx_rr_submit_frame`、`glx_rr_get_submission_result`、`glx_rr_get_render_event_func`、`glx_rr_register_resource_generation`、`glx_rr_cancel_unhanded_batch`、`glx_rr_prepare_allocation_only`、`glx_rr_prepare_shutdown`、`glx_rr_begin_retirement`、`glx_rr_prepare_release`、`glx_rr_get_release_receipt`、`glx_rr_ack_host_retired`）**加上** `glx_rr_host_diagnostics_v1`（第 21 个）。
   - `editor_host` 死桩（1 个）：`glx_rr_editor_host_force_reset`。
   - SR 侧（2 个，来自 SR 的 `force_reset`/`witness` 非生产面）：`glx_sr_force_reset_v1`（连同 `#ifndef GLX_SR_TEST_MAPPINGS_ONLY` 外的普通定义与 `#else // GLX_SR_HOST` 分支里的同名桩函数一起删除）与 `glx_sr_test_stage_retirement`（随 `GLX_SR_UNITY_RETIREMENT_WITNESS` 块整体删除）。
   - witness/test 前缀符号（15 个，随 `GLX_RR_UNITY_HOST` 中 `GLX_RR_UNITY_HOST_WITNESS` 宏块删除）：`glx_rr_test_generation_register_lifetime`、`glx_rr_test_generation_register_allocation_lease`、`glx_rr_test_generation_prepare`、`glx_rr_test_generation_prepare_allocation_only`、`glx_rr_test_generation_cancel`、`glx_rr_test_generation_stop`、`glx_rr_test_generation_release`、`glx_rr_test_generation_arm_foreign_fence`、`glx_rr_test_generation_receipt`、`glx_rr_test_generation_ack`、`glx_rr_test_host_event`、`glx_rr_test_host_snapshot`、`glx_rr_test_render_buffer_lease_result`、`glx_rr_test_shutdown_result`、`glx_rr_test_stage_render_buffer_lease`。
   - 同步删除因上述删除而不再有任何生产/离线测试引用的内部死函数（至少包括 `activationGate`；若 legacy `request()`/`create`/`submit` 内部 dispatch 仅服务已删导出且无离线测试引用则一并删除，以编译器确认无引用且 CTest 全过为准）。

#### B. 原生导出与内部能力的保留红线（明确不删）

- 保留 `UnityPluginLoad`/`UnityPluginUnload`、`glx_rr_get_last_error`、`glx_rr_get_host_device_generation`、`glx_rr_get_optimal_settings`、`glx_rr_get_optimal_settings_range`（后两者经 `NativeRREditorHost` 被生产后端调用）。
- 除 A 节 `glx_rr_editor_host_force_reset` 外，**所有现存 `glx_rr_editor_host_*` 导出保留拼写与签名**（含冷启动前置清理用的 `present_stop`/`reset`、会话启动/查询用的 `stage_sdk_start_v2`/`sdk_result_v2`/`query_support`、以及保留作底层故障退役与跨域恢复支撑的 `stage_sdk_stop_v2`/`sdk_unload_result_v2`/`rr_restart_with_resident_ngx_v2`（Editor）、lease 释放与恢复用到的 `stage_allocation_*`/`cancel_unhanded_*`/`prepare_allocation_release` 等）。
- **清理后 PE 导出精确计数红线**：Player `GlxDLSSRR.dll` 导出集合大小 **65**（其中 `glx_rr_editor_host_*` 恰好 **41** 个：基线 Player 为 40 个，减去 `force_reset`、加上 `joint_status`/`joint_stop_feature` 后为 40−1+2=41；Editor 基线为 43 个（已含 joint 两个与 `rr_restart_with_resident_ngx_v2`），减去 `force_reset` 后为 43−1=42 个；`glx_sr_` **18** 个；非 `editor_host` 非 SR 的 6 个 = `UnityPluginLoad`/`UnityPluginUnload`/`glx_rr_get_last_error`/`glx_rr_get_host_device_generation`/`glx_rr_get_optimal_settings`/`glx_rr_get_optimal_settings_range`）；Editor `GlxDLSSRREditorHost.dll` 导出集合大小 **66**，与 Player 的唯一差集为 Editor 多出 `glx_rr_editor_host_rr_restart_with_resident_ngx_v2`（`P - E = ∅`，`E - P = {glx_rr_editor_host_rr_restart_with_resident_ngx_v2}`）。若实现发现基线 `editor_host_*` 计数与 42 不符（上述计数已用脚本对基线两 DLL 实测核验），以集合包含关系 + 仅差 `force_reset` 删除项为准并记录。
- 保留全部 17 个既有 `glx_sr_*_v1` 会话/资源/回执导出加上 `glx_sr_joint_active_session_v1`（清理后 `glx_sr_` 前缀 PE 导出合计 **18** 个，逐一枚举：`ack_host_retired_v1`、`begin_handoff_v1`、`begin_retirement_v1`、`cancel_unhanded_batch_v1`、`complete_handoff_v1`、`get_close_result_v1`、`get_frame_result_v1`、`get_optimal_settings_v1`、`get_recorded_frame_v1`、`get_release_receipt_v1`、`get_render_event_v1`、`joint_active_session_v1`、`prepare_close_v1`、`prepare_frame_v1`、`prepare_release_v1`、`query_support_v1`、`reserve_viewport_v1`、`session_open_v1`）；保留 `n3`/`n4` 命名空间的 `GenerationHost`/`SubmissionRing`/票据退役核心；保留 `unityHost`/`UnityDeviceHost` 设备世代与 fence 快照逻辑；保留 `GlxDLSSSR.cpp` 在非 `GLX_SR_HOST` 下供离线 `GLX_SR_TEST_MAPPINGS_ONLY` 使用的纯参数校验桩段（**删除其中所有 `#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS` 子分支**）。

#### C. 宏、CMake 开关、CLI flag 与探针文件删除名单

1. **C++ 编译宏清理**（源码中不再出现的宏名）：`GLX_RR_DEV_HOST`、`GLX_RR_PLAYER_DEV_HOST`、`GLX_RR_EDITOR_DEV_HOST`、`GLX_RR_UNITY_HOST_WITNESS`、`GLX_SR_UNITY_RETIREMENT_WITNESS`、`GLX_RR_N3_UNITY_LIVE`。它们的去向按 `PJ-NATIVE-01` 精确映射（`GLX_RR_DEV_HOST` 并入 `GLX_RR_UNITY_HOST`；`GLX_RR_EDITOR_DEV_HOST` 非 joint 的 Editor 驻留 NGX 重启块改 `GLX_RR_EDITOR_HOST`，joint 块改 `GLX_RR_UNITY_HOST`；witness/dev 专属块删除）。
2. **CMake `option` 全部清零**：`Native/CMakeLists.txt` 中删除全部 `option(...)` 定义（清理前 17 个：`GLX_RR_BUILD_N1`、`GLX_RR_BUILD_EDITOR_DEV_HOST`、`GLX_SR_B1_TESTS`、`GLX_SR_BUILD_B2_PREFLIGHT`、`GLX_SR_BUILD_B2_SDK_PROBE`、`GLX_SR_ENABLE_B2_SDK_STARTUP`、`GLX_SR_B2_DEV_APPID_ZERO`、`GLX_SR_B2_PRESET_QUERY`、`GLX_SR_B2_EVALUATE_CANDIDATE`、`GLX_RR_BUILD_UNITY_HOST`、`GLX_RR_UNITY_HOST_WITNESS`、`GLX_RR_BUILD_PLAYER_DEV_HOST`、`GLX_SR_UNITY_RETIREMENT_WITNESS`、`GLX_RR_N3_UNITY_LIVE`、`GLX_RR_N2_TESTS`、`GLX_RR_N3_TESTS`、`GLX_RR_N3_WARP_TESTS`）。两个生产 DLL 与全部离线测试目标**无条件构建**；删除 `GLX_RR_BUILD_B2` 相关 `if`/`return()` 分支与 `add_subdirectory(spike)`（保留工作树外构建目录检查、`STREAMLINE_INCLUDE_DIR` 绝对路径检查与全部 `check_sdk` SHA256 校验段）。
3. **删除原生探针源码目录与文件**（含 Unity `.meta` 一并删除）：
   - 整个 `Native/spike/` 目录：`CMakeLists.txt`、`N0EventProbe.cpp`、`N0StreamlineDiagnostic.cpp`、`N3UnityPreflight.cpp`、`N0Preparation.md` 及上述全部 `.meta`。
   - `Native/GlxSRB2Host.cpp` 及 `.meta`。
4. **删除已部署探针 DLL**（含 `.meta`）：`Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRRN0Probe.dll`、`GlxDLSSRRN0SLDiagnostic.dll` 及各自 `.meta`。清理后 `x86_64/` 只剩 2 个自研 DLL + 7 个厂商 SDK DLL = **9 个 git 跟踪 DLL**。
5. **删除 `editorDevHostOptedIn` 函数及全部 14 个探针命令行 flag 读取逻辑**：`-glxRRLocalEditorHost`、`-glxRRReleaseInfoQueueProbe`、`-glxRRAllocationTagClearProbe`、`-glxRRTagStateRoundTripProof`、`-glxRRScenarioMotionDryRun`、`-glxRRLiveEvaluation`、`-glxRRBeforeEvaluateProof`、`-glxRRScenarioFullRigidDryRun`、`-glxRRScenarioRigidDryRun`、`-glxRRScenarioDryRun`、`-glxRRExposureFenceDryRun`、`-glxRRAllocateProductionResources`、`-glxRRFrameHandoffDryRun`、`-glxRRLiveExposureFence`。
   - 折叠规则：所有 `editorDevHostOptedIn(...)` 表达式按常量 `false` 代入并让编译器消除死分支（离线 CTest 原本就在 `false` 下运行，故离线测试条件零变化；生产 `User` stage 路径保持激活）。`<shellapi.h>` 若仅该函数使用则一并移除 `#include`。
   - **保留**产品向 `-glxRRMode=`（`lockMode`）与 `-glxRRInfoQueue` 类的生产日志开关/接口（若存在）；不把 `lockMode` 当探针删除。

#### D. 托管生产/探针拆分与 P/Invoke 清理

1. `Runtime/DlssRRDevelopmentProbe.cs` **整体删除**（连同 `.meta`），其中生产后端类 `DlssRREditorRegistrationBackend` 先迁移到新文件 `Runtime/DlssRRExecutionBackend.cs`：
   - 保持 `namespace Glx.DLSSRR.Runtime`、`public sealed class DlssRREditorRegistrationBackend`（及其实现的 `IDlssRRBackend`、`IDlssRRRenderSizeRangeBackend` 接口）与 public/internal 被外部调用的方法签名不变。
   - 嵌套枚举收敛为 `public enum ExecutionStage : uint { User = 4 }`（保留数值 `4` 与 `BoundExecutionStage`、`LiveExecution`、`UsesPipelineScheduling`、`AllocationReadback` 属性名，HDRP 包零改动）；删除 `R5b`/`B2`/`BeforeEvaluate` 值及 backend 内 `:323` 的 `BeforeEvaluate` 额外接受分支、`:589` 的 `proof` 分支与相关非 `User` 探针辅助方法（仅限无任何生产/HDRP 调用者的私有/内部探针方法；若某 public 方法被测试以外调用则保留）。
   - `BeginExecution` 改为单参数 `BeginExecution(ulong deviceGeneration)` 固定 `ExecutionStage.User`（或保留双参数但调用方只传 `User`，本契约选定**单参数**并同步更新 `DlssRRPlayerHost.cs` 与 `Editor/DlssRREditorHost.Session.cs` 两处调用点——Editor 调用点的改动仅限去掉 `ExecutionStage.User` 实参，不改其他逻辑）。
   - 同步删除原文件中 `DlssRRDevelopmentConfig`、`IN1Api`、`DlssRRDevelopmentProbe`（含 `WindowsApi`）三个纯探针类型。
2. `Runtime/NativeRR.cs` 清理：
   - 删除 `NativeRR` 类中对应 A 节已删原生导出的 21 个 legacy extern 声明（`init`/`shutdown`/`set_d3d12_device`/`query_support`/`create_viewport`/`allocate_viewport`/`update_viewport`/`destroy_viewport`/`get_optimal_settings`（仅 `NativeRR` 类里的这一份重复声明，`NativeRREditorHost` 中的同名声明保留）/`get_state`/`submit_frame`/`get_submission_result`/`register_resource_generation`/`cancel_unhanded_batch`/`prepare_allocation_only`/`prepare_shutdown`/`begin_retirement`/`prepare_release`/`get_release_receipt`/`ack_host_retired`/`get_render_event_func`）。
   - `NativeRR` 类若还剩 `glx_rr_get_last_error`/`glx_rr_get_host_device_generation`：将 Player 宿主里仅有的 2 处 `NativeRR.glx_rr_get_last_error`（`DlssRRPlayerHost.cs`、`DlssSRPlayerHost.cs`）改到 `NativeRREditorHost` 的同名声明（确保 `NativeRREditorHost` 内只有一份 `glx_rr_get_last_error` 声明且 Player 下 `Library` 仍为 `GlxDLSSRR`），随后删除空壳 `NativeRR` 静态类；保留 `NativeRRInitDesc`/`NativeRRSupport`/`NativeRRViewportDesc` 等仍被 `NativeRREditorHost` 或生产代码引用的 struct DTO（只删编译确认零引用的 DTO），保留 `NativeRRConvert`（若其中 `OptimalSettings` 等方法被生产 backend 使用则保留被用部分）。
   - 按 `PJ-RTJOINT-01` 在 `NativeRREditorHost` 增加 joint P/Invoke 声明；`Runtime/NativeSR.cs` 按 `PJ-RTJOINT-01` 增加 `glx_sr_joint_active_session_v1`，不新增已删 legacy 符号的 P/Invoke。

#### E. 离线 C++ 测试对 legacy 断言的精确适配（保持 14 个 CTest `add_test` 名称与数量不变）

`GlxRRN2Tests`/`GlxRRN3Tests` 以 `#include "GlxDLSSRR.cpp"` 白盒编译且不定义 `GLX_RR_UNITY_HOST`；删除 legacy C 函数后下列测试行会编译失败，必须按本条改写而非保留 legacy 导出：
- `GlxRRN2Tests.cpp`：`queries()` 中 `:109,111,113,115,117` 的 5 处 `glx_rr_get_state` `CHECK` 全部删除；`commands()` 中 `:127`（`glx_rr_create_viewport`）、`:128`（`glx_rr_get_render_event_func`）删除；保留 `querySize()`、`planViewport()` 与 `ViewportPlan` 等其余全部断言。
- `GlxRRN3Tests.cpp`：删除 `disconnectedABI()` 函数定义（`:251`）及其在测试入口中的唯一调用；`warpResourceRegistrationAbi()` 中 `:836` 的 `CHECK(glx_rr_register_resource_generation(...) == GLX_RR_E_NOT_INITIALIZED)` 删除（同函数其余 `n4::GenerationHost` 断言全部保留）；`warpDeviceRemoval()` 中 `:1528-1533` 针对 `glx_rr_host_diagnostics_v1` 与 `GlxRRHostDiagnosticsV1` 的断言块删除（保留后续设备移除下 `n4`/`GenerationHost` 核心断言；若 `GlxRRHostDiagnosticsV1` 在 `.cpp` 中因此零引用则连同 `.h` 声明一并删除，否则保留 struct）。
- `GlxSRB1Tests.cpp`：已核实无 `glx_sr_force_reset_v1`/`glx_sr_test_stage_retirement`/`GLX_SR_UNITY_RETIREMENT_WITNESS` 引用，**保持原文件不变**（`#define GLX_SR_TEST_MAPPINGS_ONLY` + `#include "GlxDLSSSR.cpp"` 编译非 `GLX_SR_HOST` 纯映射路径，验证 B 节保留的桩段不被误删）。
- CMake 中原有的 14 个 `add_test`（`SRB1Offline`、`N2Offline`、`N3Offline`、`N4SubmissionRing`、`EditorRunBudget` 与 9 个 WARP 测试项）名称与命令行参数全部不变；`GlxRRN3Tests` 无条件定义 `GLX_RR_N3_WARP_TESTS` 并链接 `d3d12 dxgi`。

---

### 2.3 统一原生会话宿主目标与宏模型、正式 Player SR 激活规则（`PJ-NATIVE-01`）

1. **CMake 只产两个会话宿主 DLL**（`Native/CMakeLists.txt`，零 `option`）：
   - 目标 `Glx.DLSSRR.Native`（`OUTPUT_NAME` 为 `GlxDLSSRR`）无条件定义：`add_library(Glx.DLSSRR.Native SHARED GlxDLSSRR.cpp GlxDLSSRR.h GlxDLSSSR.cpp GlxDLSSSR.h PlayerHostPresent.cpp)`，`target_compile_definitions` 包含 `GLX_RR_UNITY_HOST`、`GLX_SR_HOST`（`GlxDLSSSR.cpp` 源文件属性 `GLX_SR_EXPORTS` 保留，`configure_bridge` 的 `GLX_RR_EXPORTS` 保留），链接 `shell32 dxgi user32 d3d12`。
   - 目标 `GlxDLSSRREditorHost` 无条件定义：源为 `GlxDLSSRR.cpp GlxDLSSRR.h GlxDLSSSR.cpp GlxDLSSSR.h EditorHostPresent.cpp`，定义 `GLX_RR_UNITY_HOST`、`GLX_RR_EDITOR_HOST`、`GLX_SR_HOST`、`GLX_SR_EXPORTS`，链接 `shell32 dxgi user32 d3d12`。
   - 离线测试目标 `GlxRRN2Tests`、`GlxRRN3Tests`（含全部既有 `N3Offline`/`N4SubmissionRing`/`EditorRunBudget`/WARP 子测试 `add_test`，以及 `GlxRRN3Tests` 的 `GLX_RR_N3_WARP_TESTS` 宏）与 `GlxSRB1Tests` 无条件构建；`GlxRRN2Tests`/`GlxRRN3Tests` **不定义** `GLX_RR_UNITY_HOST`（保持 `#include` 白盒测试的非 Unity 会话宿主编译路径）。`GlxSRB1Tests` 定义 `GLX_SR_TEST_MAPPINGS_ONLY` 并链接 `Glx.DLSSRR.Native`（与基线多选项合并 CTest 构建方式一致）。
   - 清理后 `GlxDLSSRR.dll`（Player 正式 DLL）在 CMake 层面不再有任何“关闭 SR”或“关闭会话宿主导出”的变体：它永远带 `GLX_SR_HOST` 真身与 `PlayerHostPresent.cpp` 与完整 `editor_host_*` 生命周期 ABI。CMake 选项表为空（0 个 `option`）。
2. **C++ 宏精确映射规则**（唯一映射表；`GlxDLSSRR.cpp` 与 `GlxDLSSSR.cpp` 严格按下表替换，不自行发挥）：
   - 所有 `#ifdef GLX_RR_DEV_HOST` 改为 `#ifdef GLX_RR_UNITY_HOST`；所有 `defined(GLX_RR_DEV_HOST)` 改为 `defined(GLX_RR_UNITY_HOST)`（含 `:39,91` 的 `defined(GLX_RR_DEV_HOST) || defined(GLX_RR_N3_WARP_TESTS)` 改为 `defined(GLX_RR_UNITY_HOST) || defined(GLX_RR_N3_WARP_TESTS)`）。`GlxDLSSRR.cpp:22-24` 的派生宏 `#define GLX_RR_DEV_HOST` 整段删除。
   - `GLX_RR_UNITY_HOST` 原有块（如 `:25,147,209,686,1145` 等）：`glx_rr_init` 内的分支随 `glx_rr_init` 删除而删除；其余保留的 `GLX_RR_UNITY_HOST` 块原样保留（现在对两个 DLL 同时生效）。
   - `GLX_RR_EDITOR_DEV_HOST` 块分两路处理：
     - joint 相关块（`GlxDLSSRR.cpp` 的 `g_JointSdkStarted/g_JointSdkDeviceGen` 全局定义、`:909` 置位块、`joint_status` 导出、`joint_stop_feature` 导出、内部链接函数 `glx_editor_joint_sdk_table` 及其定义块；`GlxDLSSSR.cpp` 的 forward 声明、`shutdownSdk` joint 分支、`openSdkLocked` joint 分支、`glx_sr_joint_active_session_v1`）：改为 `#ifdef GLX_RR_UNITY_HOST`。
     - Editor 驻留 NGX 重启专属块（`GlxDLSSRR.cpp` 的 `editorNgxIndex`/`editorRetiredNgx` 等定义与 `sameFile` 段、`start()` 内 `:607` 驻留核验块、`closeEditorSdk` 内 3 处 `editorNgx` 记录块、`glx_rr_editor_host_rr_restart_with_resident_ngx_v2` 导出）：改为 `#ifdef GLX_RR_EDITOR_HOST`。
     - 完成后全原生代码 grep `GLX_RR_EDITOR_DEV_HOST` 与 `GLX_RR_DEV_HOST` 结果必须为 0。
3. **legacy `glx_rr_init` 删除后 `unityHost` 初始化不变**：`UnityPluginLoad`/`UnityPluginUnload` 与 Unity 原生插件 device setup 渲染事件（建立 `unityHost.graphics/interfaces/eventId/generation` 的既有路径）保持不变；会话 SDK 启动唯一入口为 `glx_rr_editor_host_stage_sdk_start_v2` 渲染事件链 → `openEditorSdk` → `start(desc, editorSdk.joint)` → `session.bind`。
4. **SR SDK 激活链路**：Player `NativeSR` 调用主 DLL 上真实的 `glx_sr_session_open_v1`（`GLX_SR_HOST` 分支），`openSdkLocked` 在非 joint 回退与 joint 模式下行为按 `PJ-JOINT-01`；参数准入（`profileMask` 1/3、`hostScope` 1–4、`deviceGeneration != 0`、`reserved == 0`、UTF-8 `runtimeRoot` 绝对目录与 `authorizationRef` 长度上限）原样保留；`glx_sr_host_unity_snapshot` 事件预留自动走 `GLX_RR_UNITY_HOST` 分支（含曝光栅栏 + SR 事件区间）。
5. **头文件声明同步**：`GlxDLSSRR.h` 删除 A 节已删 RR 导出声明（及其仅服务 legacy 的 struct 声明，若不被保留 ABI 使用）；`GlxDLSSSR.h` 删除 `glx_sr_force_reset_v1` 声明（`glx_sr_test_stage_retirement` 若在头文件声明一并删）。`glx_rr_editor_host_joint_status` 与 `glx_rr_editor_host_joint_stop_feature` 若之前未写入 `.h`，本次补齐声明（`GLX_RR_API`），不新增 `.def` 文件。

---

### 2.4 原生联合会话接口与 Player 复用语义不变量（`PJ-JOINT-01`）

Editor 联合会话在 `f51956c` 已实跑通过（同一进程内 SR→RR→SR→RR 与跨 PlayMode 进入共享同一 `jointFence`，无二次 `slInit`/`slShutdown`）。本轮把该原生能力按 `PJ-LEGACY-01` 的宏映射放开到 Player 正式 DLL `GlxDLSSRR.dll`（与 Editor `GlxDLSSRREditorHost.dll` 同源同语义），原生逻辑本身除宏门控与删除 legacy 导出外**不改写算法**。

1. **进程级一次 `slInit`，特性集合固定为 `{kFeatureDLSS, kFeatureDLSS_RR}`**：
   - `stage_sdk_start_v2` 请求结构 `flags` 的 bit0（`flags & 1u`）为 joint 请求位；`openEditorSdk` 置 `editorSdk.joint = (desc->flags & 1u) != 0`，随后 `start(desc, editorSdk.joint)` 在 `joint=true` 时以 `flags=1` 加载 DLSS 与 DLSS_RR 两个特性。
   - 启动成功后 `g_JointSdkStarted = true`、`g_JointSdkDeviceGen` 记录设备世代；非 joint 的 `stage_sdk_start_v2` 在 `g_JointSdkStarted` 已为真且设备世代不匹配时按既有门控拒绝，不允许在进程内二次 `slInit` 覆盖联合会话。
   - 会话存续期间 Present vtable 钩子（`PlayerHostPresent.cpp` 的 `namespace editorPresent`）与 `sl.common` 的 `presentCommon` GC 簿记**始终激活**——即使当前只有 SR 在跑、RR 逻辑会话已停止，也不 unpatch、不 `present_stop`（`present_stop` 只允许出现在 `PJ-RTJOINT-01` 的冷启动前置清理一次）。
2. **三个原生入口的签名与语义（两 DLL 均导出前两个并导出第三个 SR 符号）**：
   - `glx_rr_editor_host_joint_status(uint64_t* outDeviceGeneration, uint64_t* outBeginFenceTarget)`（返回 `GlxRRResult`）：`g_JointSdkStarted && session.module && session.initialized && session.bound && editorPresent::state() == 1 && editorSdk.end.id < 0` 且 `editorPresentDevice(unityHost.generation) == GLX_RR_OK` 时返回 `GLX_RR_OK`（0），输出当前 `unityHost.generation` 与 `editorSdk.begin.fenceTarget`（非 0）；未就绪返回 `GLX_RR_E_UNAVAILABLE`。托管端判 Ready 必须同时满足返回码 `== 0`、`outDeviceGeneration != 0`、`outBeginFenceTarget != 0`。
   - `glx_rr_editor_host_joint_stop_feature(uint64_t generation)`（返回 `GlxRRResult`）：只做 **RR 逻辑执行面的原地复位**，不触碰 `session.module`/`slShutdown`/vtable 钩子。若 `editorLeaseBusy() || editorAllocation.handle || editorAllocation.started || editorExecSlotsPending() || (editorGenerations && !editorGenerations->canShutdown(generation))` 返回 `GLX_RR_E_PENDING`（调用方继续轮询）；否则 reset `editorExecutionBudget`、清 `editorExecutionDevice`、`clearEditorExecutionSlots()`、reset `editorGenerations`/`editorExposureFences`/`editorRegistration`/`editorAllocation`/`editorSdk.end` 并返回 `GLX_RR_OK`。
     - 复位后 `editorSdk.generation`（`session` 绑定世代）**保持非 0 不变**：这有意使任何旧式 `stage_sdk_start_v2`（非幂等重入路径）或 legacy 重启路径不会误以为 SDK 已卸载；下一轮 RR 逻辑 attach 复用 `session` 的既有 `openSdk`/registration 入口重新注册 backend 与 generation lease（与 Editor `f51956c` 已验证路径一致）。
   - `glx_sr_joint_active_session_v1(uint64_t* outSession, uint64_t* outDevice)`（`glx_sr_*_v1` ABI，返回 `GLX_SR_*` 码）：输出 `host.initialized ? host.sessionGeneration : 0` 与 SR 已绑定设备世代（未绑定时为 0），供 Player SR 宿主/诊断核验 SR 会话确为当前活跃逻辑会话；null 指针返回 `GLX_SR_INVALID_ARGUMENT`。
3. **SR 在联合会话上的打开与关闭**（`GlxDLSSSR.cpp` `openSdkLocked`/`shutdownSdk`/`unloadSdk`，宏改为 `GLX_RR_UNITY_HOST` 后对 Player/Editor 同时生效）：
   - `openSdkLocked` 在 `g_JointSdkStarted` 可用（`glx_editor_joint_sdk_table(table)` 返回 true）时走 joint 分支：10 个函数指针（`slGetNewFrameToken`、`slSetConstants`、`slSetTagForFrame`、`slEvaluateFeature`、`slFreeResources`、`requirements`、`support`、`version`、`slDLSSGetOptimalSettings`、`slDLSSSetOptions`）全部非空才继续；设置 `h.jointSession = true`、`h.module = nullptr`，**跳过** `openSdkCommon` 的 `slInit`/`LoadLibrary`。
   - `glx_editor_joint_sdk_table` 为普通 `extern "C"` 内部链接符号（**不加** `GLX_RR_API`，不导出到 PE 导出表；其声明与定义门控同为 `GLX_RR_UNITY_HOST`）。
   - `shutdownSdk` 的 joint 分支：完成 SR 自身资源 `slFreeResources`/常量与 tag 清理后**提前返回 `GLX_SR_OK`**，**不调用** `closeSdkCommon`（不注销 joint 回调表、不 `slShutdown`）。`unloadSdk` 因 `h.module == nullptr` 跳过 `FreeLibrary`。
   - SR 非 joint 回退路径（非 joint 会话下的 `stage_sdk_start` 单独启动）保留既有行为供兼容冷启动边界与底层测试，但 Player 正式宿主只允许使用 joint 路径。
4. **DLL 局部性规则（防跨 DLL 双份全局状态）**：Player 进程内托管代码对 `editor_host_*`、`joint_*`、`glx_rr_get_*` 与 `glx_sr_*_v1` 的所有 P/Invoke **只绑定 `GlxDLSSRR.dll`**（`NativeRREditorHost` 在 `UNITY_STANDALONE_WIN && !UNITY_EDITOR` 下 `Library = "GlxDLSSRR"`，`NativeSR` 同理）；Editor 进程内只绑定 `GlxDLSSRREditorHost.dll`（Editor 下 `GlxDLSSRREditorHost.dll` 与 `GlxDLSSRR.dll` 各自持有独立的 `unityHost`/`session`/`editorPresent` 静态状态，严禁同一进程混调两个 DLL 的会话接口）。验证驱动若需直接调 `joint_status`，Player 下 `DllImport("GlxDLSSRR")`，Editor 下 `DllImport("GlxDLSSRREditorHost")`。

---

### 2.5 托管 PlayerStreamlineJointSession 常驻会话与冷启动契约（`PJ-RTJOINT-01`）

1. **新增文件与形态**：`Runtime/PlayerStreamlineJointSession.cs`（连同 Unity 生成的 `.meta`），命名空间 `Glx.DLSSRR.Runtime`，`internal static class PlayerStreamlineJointSession`；运行实现置于 `#if UNITY_STANDALONE_WIN && !UNITY_EDITOR` 内（非 Player Windows 目标提供同签名 `IsReady => false`/`EnsureStarted` 空实现以便 Editor 编译公共测试代码，或直接以条件编译保护调用方——选定前者提供最小 fail-closed 桩）。**严禁引用任何 `UnityEditor` API 或 `SessionState`**；计时一律使用 `Time.realtimeSinceStartup`（double 秒）。
2. **P/Invoke 落点与 DLL 绑定**：遵守单一 P/Invoke 声明面规则，所有 native extern 只写在 `Runtime/NativeRR.cs`（挂到既有 `internal static class NativeRREditorHost`）与 `Runtime/NativeSR.cs`（挂到 `NativeSR`）：
   - `NativeRREditorHost`（位于 `Runtime/NativeRR.cs`）**只新增 2 个声明**：`glx_rr_editor_host_joint_status(out ulong outDeviceGeneration, out ulong outBeginFenceTarget)`、`glx_rr_editor_host_joint_stop_feature(ulong generation)`（`RRResult` 返回，风格与同类的 `RRResult` extern 一致）。其余冷启动/收尾所需的 `glx_rr_editor_host_present_stop`、`glx_rr_editor_host_reset`、`glx_rr_editor_host_observation_event`、`glx_rr_editor_host_present_observe`、`glx_rr_editor_host_present_candidate`、`glx_rr_editor_host_stage_sdk_start_v2`（参数类型 `in NativeRRInitDesc`）、`glx_rr_editor_host_sdk_result_v2`、`glx_rr_editor_host_end_user_execution`、`glx_rr_get_host_device_generation`、`glx_rr_get_last_error` **全部已存在于 `NativeRREditorHost`**（`NativeRR.cs:174-200`），直接复用，严禁重复声明。
   - `NativeSR` 新增：`glx_sr_joint_active_session_v1(out ulong session, out ulong device)`。
   - 驱动 `CommandBuffer.IssuePluginEvent` 所需的 `UnityEngine.Rendering.CommandBuffer` 在 `PlayerStreamlineJointSession` 内部直接 `new CommandBuffer()` 使用（用完 `Release()`，或挂在持久泵对象上复用并在一帧渲染后 `Clear()`）。
3. **公开/内部接口面**（供 Player RR/SR 宿主与 EditMode 测试调用）：
   - `static bool IsReady(out ulong deviceGeneration)`：调 `NativeRREditorHost.glx_rr_editor_host_joint_status`，返回 `ret == 0 && deviceGeneration != 0 && fenceTarget != 0`；同时把最近已知 fenceTarget 暴露为 `static ulong JointFenceTarget { get; }`（供验收观测）。
   - `static bool Faulted { get; }`：一旦 `stage_sdk_start_v2` 已被成功递交/执行而后续冷启动步骤失败或超时，或 `IsReady` 曾成功后出现不可恢复的原生会话错误，置 `true` 并保持到进程结束（不自动第二次 `slInit`）。
   - `static ulong DeviceGeneration { get; private set; }`：冷启动完成后记录的设备世代（与 `IsReady` 返回世代一致）。
   - `static IEnumerator EnsureStarted(string pluginsDirectory)`：幂等入口。若 `IsReady` 已为真立即完成；若已有冷启动在途（共享 `ColdStartState`）则 **yield 等待同一状态机**直至完成或失败，**绝不并发发起第二次冷启动**。调用方协程被取消/宿主对象销毁不影响共享 `ColdStartState` 的推进（由常驻泵驱动）。
   - `static int StopFeatureOnce(ulong generation)`：`IsReady` 为假或 `generation == 0` 时返回 `0`（视为已停）；否则调用 `glx_rr_editor_host_joint_stop_feature(generation)` 原样返回状态码（`0` 成功、`GLX_RR_E_PENDING` 继续等、其他为错误）。
   - `static IEnumerator StopFeature(ulong generation)`：`IsReady` 为假直接 yield break；否则轮询 `StopFeatureOnce` 直至返回 `0`；超时 `JointFeatureStopTimeoutSeconds`（来自 `PJ-CONST-01`）未完成则视为特性停止失败（交由 `PJ-FAIL-01` 分类处理，**不调用** `stage_sdk_stop_v2`/`slShutdown` 强杀）。
4. **冷启动状态机（共享 `ColdStartState` + 常驻泵）**：
   - 持久泵：首个 `EnsureStarted` 调用时创建隐藏 GameObject（`HideFlags.HideAndDontSave`）+ `DontDestroyOnLoad`，挂内部 `MonoBehaviour`（`PlayerJointSessionPump`），在其 `Update()` 中驱动 `PumpColdStart()`，直到 `ColdStartState` 完成或进入终态后才自毁（会话本身保持常驻无需泵；后续若需重新驱动可再次创建）。`ColdStartState` 的推进**不依赖任何发起者协程存活**，避免 RR/SR 同时请求冷启动时重复 `present_stop`/`arm` 互相打断（Editor 已验证的同一教训）。
   - 冷启动 6 步顺序（总预算 `JointSdkStartTimeoutSeconds`，自冷启动状态创建起算；超时且 `stage_sdk_start_v2` 尚未提交 → 清理临时 CommandBuffer、回到未就绪可由下次 `EnsureStarted` 重试；超时发生在 `stage_sdk_start_v2` 提交之后 → 置 `Faulted = true`）：
     1. **前置桥清理（仅这一次）**：若 `present_stop` 需要排空则调用并等待至多 `JointPresentStopTimeoutSeconds`（来自 `PJ-CONST-01`）使其退出非空闲态，随后调 `reset` 一次（原生 `reset` 内部已守卫 `session.module != null` 返回 `PENDING`，正常未启动时应返回 OK）。若原生报告 `session.module` 已存在且非 joint Ready，视为异常驻留，置 `Faulted = true` 并记录日志（不强行卸载）。
     2. **设备世代观察**：调 `observation_event(out eventId, out generation)`，用临时 `CommandBuffer` `IssuePluginEvent` 提交该事件，跨帧等待 `glx_rr_get_host_device_generation(out deviceGen)` 返回成功且 `deviceGen != 0`。
     3. **Present 桥绑定与候选确认**：调 `present_observe(deviceGen, IntPtr.Zero, ...)`（Player `window` 传 `IntPtr.Zero`，由 `PlayerHostPresent.cpp` 自取 swapchain 与 root HWND）与 `present_candidate(deviceGen)`；未成功则按 `PJ-CONST-01` 的 `JointPresentArmMaxAttempts` 上限重试（每次间隔退避 `HostRetryBackoffSeconds`），每次尝试使用不同的诊断日志文件名或复用既有日志接口（不残留文件句柄）；总耗时受 `JointSdkStartTimeoutSeconds` 约束。验证 `editorPresent::state() == 1`（通过 `present_candidate`/`joint_status` 的就绪返回体现）。
     4. **递交联合会话 SDK 启动**：`NativeRRInitDesc`（`NativeRR.cs:11` 既有结构，字段 `structSize`/`pluginDir`/`logDir`/`appId`/`engineVersion`/`logLevel`/`flags`，`structSize = (uint)Marshal.SizeOf<NativeRRInitDesc>()`）中 `pluginDir = Marshal.StringToCoTaskMemUTF8(pluginsDirectory)`、`logDir` 指向新建的独立诊断目录（`Path.Combine(Application.persistentDataPath, "GlxDLSSRR", "PlayerJoint-" + timestamp + guid)`，创建目录供 Present 观测与 Streamline 日志写入；`present_observe` 的 `path` 参数用该目录下 `Dxgi.csv`、重试时 `Dxgi-{attempt}.csv`）、`appId` UTF-8 `"0"`、`engineVersion` UTF-8 `Application.unityVersion`、`logLevel = 2`、`flags = 1u`（常量 `JointFeatureFlags = 1`）。调 `stage_sdk_start_v2(deviceGen, config, out eventId, out ticket, out callback)`，用 `finally` 释放 `Marshal.FreeCoTaskMem` 分配的 4 个非托管字符串。随后用一次性 `CommandBuffer`（`using`）调 `commands.IssuePluginEventAndData(callback, eventId, new IntPtr(ticket))` 并 `Graphics.ExecuteCommandBuffer(commands)` 提交（`callback != IntPtr.Zero && eventId >= 0` 为前置校验）。`stage_sdk_start_v2` 一旦返回成功 ticket 即标记 `SdkStartSubmitted = true`（此后任何失败或超时置 `Faulted = true`）。
     5. **等待启动回执**：轮询 `sdk_result_v2(deviceGen, ticket, out target, out completed)`（`PENDING` 继续 yield），要求最终返回 `OK` 且 `target != 0 && completed >= target && completed != ulong.MaxValue`；随后再调一次 `present_candidate(deviceGen)` 要求返回 `OK` 并确认 `IsReady(out activeGen)` 为真（原生 `g_JointSdkStarted` 已在启动渲染事件完成时置位）。
     6. **完成**：写 `DeviceGeneration = activeGen`（应等于第 2 步 `deviceGen`），`Debug.Log($"[Glx.DLSSRR] Player joint Streamline session started (DLSS + DLSS_RR): device={activeGen} sdkFence={startTarget}.")`（该日志每个进程只输出一次）。第 2 步 observation 事件同样使用 `IssuePluginEventAndData(function, observationId, new IntPtr(checked((long)generation)))` 提交。此后会话一直驻留至进程退出，**永不调用 `slShutdown`/`stage_sdk_stop_v2`/`present_stop`**。

---

### 2.6 Player RR 宿主常驻监督、逻辑退役与栅栏收尾（`PJ-HOST-01`）

目标：Player RR 从“一次性拉起 + 关闭即 `slShutdown` 并拆 Present 桥”改为“**常驻监督协程 + 按需逻辑 attach/detach + 共享 `PlayerStreamlineJointSession`**”。正常用户切换模式**永不**触发 `stage_sdk_stop_v2`、`slShutdown`、`FreeLibrary`、`present_stop`、`reset` 或 `RrHostRetirementFence.Complete(owner, false)`。

1. **常驻监督器的拉起条件与唯一性**：
   - 修改 `DlssRRPlayerHost`（`Runtime/DlssRRPlayerHost.cs`，整体仍受 `#if UNITY_STANDALONE_WIN && !UNITY_EDITOR` 保护）：
     - 新增 `internal static bool PlatformSupported => Application.platform == RuntimePlatform.WindowsPlayer && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12;` 与 `internal static bool SupervisionPluginsPresent(out string missing)`：检查 `GlxDLSSRR.dll`、`sl.interposer.dll`、`sl.common.dll`、`sl.dlss.dll`、`sl.dlss_d.dll`、`nvngx_dlss.dll`、`nvngx_dlssd.dll`、`NvLowLatencyVk.dll` 同时存在于 `PluginDirectory`（取原 RR 与 SR 两集合的并集，一次冷启动加载双特性必须两套特性 DLL 都齐）。
     - `StartAfterSceneLoad` 改为：只要 `PlatformSupported` 且 `SupervisionPluginsPresent` 通过（**不再要求启动时 `ActivePipelineAllowsRR()` 或 `RequestedMode == RayReconstruction`**，用户可能在运行后才在设置里打开 RR）就创建唯一 `GameObject("Glx DLSS-RR Player Host")`（`HideFlags.HideAndDontSave`）+ `DontDestroyOnLoad` + `DlssRRPlayerHostRunner`。静态 `s_Runner` 引用保证只存在一个实例（重复回调直接 return）。若平台/插件不满足则保持原 Classic 行为（记一次 info 日志，不报错）。
     - 保留 `ProvideBackend`（供管线初始请求 RR 时给 service 装 `DeferredBackend` 占位）逻辑；`s_Requested` 不再作为监督器运行的前置条件。
2. **Runner 的常驻监督循环与 `WantsRr` 判定**：
   - `DlssRRPlayerHostRunner` 的 `Start()` 不再只跑一次 `Run()` 然后自毁 GameObject，而是常驻 `while (!m_QuitRequested)` 监督循环，维护逻辑子状态：`Idle` → `Attaching` → `Running` → `Detaching` → `Idle`（非用户期望的变化如 `camera changed`/`output resolution changed`/`active scene changed`/`registration` 重开需求也走 `Detaching` 后按最新条件重新 `Attaching`，**不销毁监督器 GameObject、不关 joint SDK**）。
   - `WantsRr` 布尔条件（每帧/每次循环判定）全部满足才发起或维持 RR 逻辑会话：
     1. `PlatformSupported`、`DlssRRPlayerHost.ActivePipelineAllowsRR()` 为真；
     2. `service != null && ReferenceEquals(DlssRRServiceRegistry.Service, service)` 且 `service.RequestedMode == DlssRRRequestedMode.RayReconstruction`（`service` 为 `DlssRRServiceRegistry.Service as DLSSRRRuntimeService`；`RequestedMode` 由既有 `DlssRRPlayerHost`/`ApplyPipelineSettings` 每帧同步的管线字段与 `userModeOverride` 优先级规则决定，监督器不新增覆盖逻辑）；
     3. `!PlayerStreamlineJointSession.Faulted`；
     4. 当前不处于 SR 活跃占用：`!DlssSRPlayerHost.IsLogicalSessionActive`（见 `PJ-SRHOST-01`）且 `!NativeSR.BlocksRrHost`。
   - 进入 `Attaching` 的前置顺序严格如下：
     a. 先轮询等待 `RrHostRetirementFence.State == SrTransitionState.Ready && !NativeSR.BlocksRrHost`（期间若 `WantsRr` 变 false 直接回 `Idle`）；
     b. `yield return PlayerStreamlineJointSession.EnsureStarted(DlssRRPlayerHost.PluginDirectory)`（若并发已被 SR 侧启动则复用同一 `ColdStartState`）；完成后若 `Faulted` 或 `!IsReady(out gen)` 则按 `PJ-FAIL-01` 退避重试或判 C 类；
     c. 调 `srRetirementFence = RrHostRetirementFence.Begin()` 领取租约票据；返回 `null` 时**不报错退出**，`yield return null` 下一帧重试（而非旧代码的 `Complete()` 自毁）。
   - `Run` 中删除 `:342-343` `present_stop`/`reset`、`:354-380` `observation_event`/`present_observe`/`present_candidate` 与 `:383-412` `stage_sdk_start_v2`/`sdk_result_v2` 整段；直接 `generation = PlayerStreamlineJointSession.DeviceGeneration`（`m_Generation`/`generation` 字段填该值）。保留：`NativeRREditorHost.glx_rr_editor_host_set_info_queue_logging(...)`（产品 `-glxRRInfoQueue` 开关）、相机等待与偶数且 ≥64 输出尺寸预检、`ResetHDCamera(camera)`、`service.RequestResetHistory(cameraId)`、`BeginExecution`（按 `PJ-LEGACY-01` 改为单参数 `DlssRREditorRegistrationBackend.BeginExecution(generation)`）、`service.TryInstallBackend`、preset mask 0xF 补齐、`AdmitPipelineFrame` 背压/多 flight 窗口逻辑、`TryFinishRegistration` 栅栏回执校验与 `DrainReadyReceipts`。`nativeHostTouched` 语义改为“已持有 RR 逻辑注册”，不再意味着可调用 `ShutdownSdk`。
   - `Running` 循环（替换原 `:508-524`）：每帧执行 `backend.Pump()`（若原循环无显式 Pump 则保持原样调用 `DrainReadyReceipts()`）、`DrainReadyReceipts()`，并检查 `WantsRr` 及运行健康条件（相机失效/切换、`activeScene` 变化、`output resolution` 变化、`service` 或 `RequestedMode` 变化、`backend` 报告非致命 `SpatialFallback` 不拆会话，仅回执硬失败 `Require(ok...)` 抛出才走异常路径）。当 `WantsRr` 变 false（用户切到 SR 或 Classic）或相机/分辨率/场景变化导致需要重绑时：置 `stopReason = "logical detach: <原因>"`，`Stop(reason)` 停准入，跳出 `Running` 进入正常 `Cleanup`。
3. **正常逻辑退役 `Cleanup`（替代旧 `:637-650` 的 `ShutdownSdk`/`RestoreHost`）**：
   - 保留 backend 退役段（`:533-620`）：`StopExecutionAdmission()`、`AdmitPipelineFrame = null`、`TrySubmitCancelledAllocationBoundary()`、drain `TryFinishExecution` 与注册中等待 `TryFinishRegistration`、`TrySubmitRelease()` + `TryFinishRetirement(out _, out var lastWork, out var releaseTarget, out var releaseCompleted)`，必须满足 `lastWork == lastTarget && releaseTarget > lastBoundary && releaseCompleted >= releaseTarget && releaseCompleted != ulong.MaxValue`（各步超时统一使用 `PJ-CONST-01` 的 `LeaseRetirementTimeoutSeconds`）。lease 释放回执验证后，由 backend 既有路径完成释放资源确认与 native ACK（保持现有 `TryFinishRetirement`/`HasActiveRegistration == false` 口径，不额外发明 API）。
   - 随后若 `jointOk = PlayerStreamlineJointSession.IsReady(out _)` 且 `leaseRetirementVerified` 为真：调用 `NativeRREditorHost.glx_rr_editor_host_end_user_execution(generation)`（返回 `RRResult.Ok` 或幂等可接受码）并执行 `yield return PlayerStreamlineJointSession.StopFeature(generation)`（内部受 `JointFeatureStopTimeoutSeconds` 约束）。
   - **删除** `ShutdownSdk(...)`、`RestoreHost()` 在正常逻辑 `Cleanup` 中的调用（这两个方法体若不再有任何调用者则一并删除私有死方法，符合 `PJ-LEGACY-01` 死代码清理；底层 `stage_sdk_stop_v2`/`sdk_unload_result_v2` extern 保留在 `NativeRREditorHost`）。**删除** `Cleanup` 尾部 `present_stop`/`reset` 分支。
   - 无论成败都恢复 `service.TryInstallBackend(new DlssRRPlayerHost.DeferredBackend(), out _)`、`backend.AdmitPipelineFrame = null`、`backend = null`、`registered = false`；若还有新相机/下次 `WantsRr` 需求，监督器循环在退避后重新进入 `Attaching`（同一 GameObject 与同一 Runner 实例复用，内部字段 `state`/`stopReason`/`failure`/`lastAdmittedFrame`/`lastTarget`/`lastBoundary`/`registered` 在每次重新 `Attaching` 前重置——为此将单次逻辑 attach 体抽为 `IEnumerator RunLogicalSession()` 由监督 `Start()` 循环驱动，字段重置放在每次迭代开头）。
4. **`RrHostRetirementFence` 收尾与退出安全**：
   - 每次逻辑会话释放租约处统一为：`bool verified = leaseRetirementVerified && featureStoppedOk;` `RrHostRetirementFence.Complete(srRetirementFence, verified); srRetirementFence = null;`（`verified == true` 时 `Complete` 清空 `s_Owner` 并记 `s_ReleaseFrame = Time.frameCount`，下一帧 `State` 自动从 `DrainingSafe` 变为 `Ready`，SR 侧据此安全接管）。
   - `OnDestroy()` 中原 `:748` 的 `RrHostRetirementFence.Complete(srRetirementFence, false)` 改为：若 `srRetirementFence != null` 且本次非已验证退役（例如宿主对象被外部强杀/异常销毁导致未能跑完 `Cleanup`）才传 `false`；正常监督器生命周期内不主动 `Destroy(gameObject)`，因此正常切换永不触发 `s_Faulted = true`。`Application.wantsToQuit` 退出路径：退出时允许走正常逻辑 `Detaching` 后返回 `true` 放行退出（若已验证退役），或在超时保护后放行退出；进程退出时原生会话随进程回收，仍不调 `slShutdown` 卡退出。
   - 正常热切换路径的日志与失败日志区分：C 类失败才允许输出 `Debug.LogError("[Glx.DLSSRR] Player RR host failed: ...")`；A/B 类切换只输出普通 `Debug.Log`（如 `Player RR logical session stopped: <reason>`），避免验收与用户对正常切换产生误导性报错。

---

### 2.7 Player SR 宿主常驻监督、逻辑开关与互斥交接（`PJ-SRHOST-01`）

1. **`ActivePipelineAllowsSR` 排除 RR 双真**（`Runtime/DlssSRPlayerHost.cs:501-515`）：
   - 保持反射读取 `dynamicResolutionSettings` 的方式，在原 `enableDLSS == true` 基础上追加：读取同 settings 对象上的 `allowDLSSRayReconstruction` 与 `allowDLSSRRPresent`（若字段存在），当两者同时为 `true` 时返回 `false`。即 `ActivePipelineAllowsSR() == enableDLSS && !(allowDLSSRayReconstruction && allowDLSSRRPresent)`。
   - 这样即使用户在 UI 或管线设置里只改了 `enableDLSS=true` 而没同时清 `allowDLSSRayReconstruction`（单字段切换），SR 逻辑宿主也不会与 RR 争抢会话。
   - `PluginsPresent` 在监督拉起时改用与 `PJ-HOST-01` 相同的并集插件集合（`GlxDLSSRR.dll` + `sl.interposer.dll` + `sl.common.dll` + `sl.dlss.dll` + `sl.dlss_d.dll` + `nvngx_dlss.dll` + `nvngx_dlssd.dll` + `NvLowLatencyVk.dll`），保证 `slInit` 双特性不会缺 DLL。
2. **常驻监督器与静态状态面**：
   - `DlssSRPlayerHost` 新增内部静态属性供 RR 宿主与测试读取：`internal static bool IsLogicalSessionActive => s_Backend != null && !s_Backend.MarkedClosing && s_Backend.SessionOpen;`（若 `DlssSRHostBackend` 尚无公开 `SessionOpen`/`MarkedClosing` 属性，则添加只读 internal 属性暴露既有 `m_SessionClosed`/`m_Closing`：`SessionOpen => !m_SessionClosed`、`MarkedClosing => m_Closing`；不得改变 backend 行为）。
   - `StartAfterSceneLoad`（`:575-591`）改为与 RR 同构：在 `PlatformSupported`（WindowsPlayer + D3D12）且并集 `PluginsPresent` 满足时即创建唯一常驻 `GameObject("Glx DLSS-SR Player Host")`（`DontDestroyOnLoad`）+ `DlssSRPlayerHostRunner`，不再要求初始 `ActivePipelineAllowsSR()`。静态 `s_Runner` 防重复。
   - `TryProvide` 的“无 backend 返回 false、绝不伪造 backend”约束原样保留（`s_Backend`/`s_Service` 仅在真实 SR 会话打开并注册成功时非空，逻辑退役完成后立即 `SetActive(null, null)`）。保留 `Initialize()`（SubsystemRegistration）把 `s_Backend`/`s_Service`/`s_Runner` 清空。
3. **Runner 监督循环与 `WantsSr` 判定**：
   - `WantsSr` 条件（全部满足才 attach 或保持 attach）：
     1. `DlssSRPlayerHost.ActivePipelineAllowsSR()` 为 true；
     2. `!PlayerStreamlineJointSession.Faulted`；
     3. RR 侧未在运行或正在 attach：通过内部共享状态（例如给 `DlssRRPlayerHost` 加 `internal static bool IsLogicalSessionActiveOrAttaching` 由 Runner 状态设置）与 `RrHostRetirementFence.State == SrTransitionState.Ready` 双重判定；
     4. `!NativeSR.BlocksRrHost`（表示没有未关闭 SR 预留或未完成 retirement 占坑）。
   - `Run` 逻辑会话 attach 重写为基于 joint 会话的精简版（**删除**旧 `:709-756` 的 `present_stop`/`reset`、`observation_event`、`present_observe`/`present_candidate`）：
     a. `yield return PlayerStreamlineJointSession.EnsureStarted(DlssSRPlayerHost.PluginDirectory)`；要求 `!PlayerStreamlineJointSession.Faulted && PlayerStreamlineJointSession.IsReady(out ulong deviceGen)`；
     b. 再查一次 `WantsSr` 仍成立（避免冷启动期间用户已切 RR）；
     c. `SrSessionOpenV1` 参数：`profileMask = 1`（SR-only profile）、`hostScope = (uint)SrHostScope.AdmittedPlayer`、`adapterLuid = 0`、`deviceGeneration = deviceGen`、`runtimeRoot`/`runtimeRootBytes` 为 `DlssSRPlayerHost.PluginDirectory` UTF-8、`authorizationRef`/`authorizationRefBytes` 为 `Application.unityVersion` UTF-8、`appId = 0`、`reserved = 0`（字段赋值顺序与现有 `:759-768` 一致），调 `NativeSR.glx_sr_session_open_v1(in open, ref stateResult)` 并校验 `opened == SrApiResult.Ok && stateResult.sessionGeneration != 0`。
        - 若返回 `SrApiResult.Unavailable`（例如 native 侧检测到 RR 资源尚未完全退净而暂时拒绝）：不抛错标 failed，清理 `open` 非托管内存后 `yield return new WaitForSecondsRealtime(HostRetryBackoffSeconds)`（`PJ-CONST-01`），只要 joint `IsReady` 仍为真即可重新尝试逻辑 open（`glx_sr_session_open_v1` 对已持有的 native reservation 行为按原生幂等返回处理，不重复 `slInit`）。
        - 若返回参数/状态硬错误（非 `Unavailable` 的非 OK 值）：按 `PJ-FAIL-01` 分类（逻辑会话已开过但参数不符为宿主配置错误，停止 attach 并 Classic 回退，不污染 joint `Faulted`；若是 native 会话状态损坏导致无法关闭才走 C 类）。
     d. 打开成功后保留原有 `glx_sr_query_support_v1(..., featureKind = 1, ...)` 查询、`new DlssSRHostBackend(stateResult.sessionGeneration, stateResult.deviceGeneration, SrHostScope.AdmittedPlayer, availability, reason, support.sdkMajor, support.sdkMinor, support.sdkPatch, ...)` 构造、`DlssSRBackendRegistry.TryRegister(backend, out service)` 与 `DlssSRPlayerHost.SetActive(backend, service)`，进入 `Running`（每帧 `Update()` 中 `backend?.Pump()`，或循环内 Pump）。
     e. `Running` 中当 `!WantsSr`（含 `ActivePipelineAllowsSR` 因切 RR/Classic 变 false，或 `RrHostRetirementFence.State != Ready` 非 DrainingSafe 正常让位信号）或 `service` 失效时，调用 `backend.MarkClosing()` 并进入 `Cleanup`。
4. **SR 正常逻辑关闭 `Cleanup`（保留已验证的 close 链，删掉拆桥尾部）**：
   - 保留 `backend.Shutdown(LogicalAttachTimeoutSeconds)`（`PJ-CONST-01`）协程——其内部已实现：`m_Closing = true`、所有 entry `Retiring = true` 并轮询 `Pump()` 直至 `m_Entries.Count == 0`（viewport 退役）、`glx_sr_prepare_close_v1` 获取 `closeTicket`、`glx_sr_get_render_event_v1(3, ...)` + `glx_sr_begin_handoff_v1` + `IssuePluginEventAndData` + `glx_sr_complete_handoff_v1(Handed)`、轮询 `glx_sr_get_close_result_v1` 并严格校验 `SameHeader`、`sessionGeneration`/`deviceGeneration`/`closeTicket` 匹配、`stopStatus == Ok`、`fenceObserved >= fenceTarget && fenceObserved != ulong.MaxValue`，最后 `NativeSR.ObserveUnitySessionClose(in close)` 释放 native `m_Reserved`。
   - 检查 `shutdownFailed == false && backend.SessionClosed` 作为 `verified`；随后照旧 `backend.Dispose()`、`service.Dispose()`、`DlssSRPlayerHost.SetActive(null, null)` 清空静态引用。
   - **删除** `:844-850` 的 `present_stop()`/`reset()` 尾部调用（joint 会话与 Present 桥常驻）。
   - 监督器 runner **不调用** `Destroy(gameObject)`、不永久 `finished` 退出（除非应用退出）；正常关闭后 `state` 回到 `"Idle"` 继续监督。若 close 超时或回执校验失败（`shutdownFailed`）：该次判 C 类（见 `PJ-FAIL-01`），保留 native 未释放的 `m_Reserved`/`m_Quarantine` 语义不伪造 `ObserveUnitySessionClose`，置本 runner `s_SrFaulted = true`（后续 `WantsSr` 恒 false，防止带伤反复 open），并清除逻辑 `s_Backend`/`s_Service` 引用（HDRP 自动回 Classic）。
5. **SR→RR 与 RR→SR 互斥交接不变量（两条必须同时成立）**：
   - **同一时刻最多一个活跃逻辑会话**：`DlssSRPlayerHost.IsLogicalSessionActive` 与 RR 侧 `IsLogicalSessionActiveOrAttaching` 不得同时为真。SR 侧看到 RR `WantsRr` 或 RR `Begin` 租约前置时主动 `MarkClosing`；RR 侧 `RrHostRetirementFence.Claim()` 本身已有 `NativeSR.BlocksRrHost` 硬门控（未收到 verified close 前 `m_Reserved` 不释放，`BlocksRrHost` 保持 true，`Begin()` 返回 null 下一帧再试）。
   - **交棒顺序与 Classic 桥接**：
     - SR→RR：SR 检测 `ActivePipelineAllowsSR()` false（或 `WantsRr`）→ `MarkClosing` → `backend.Shutdown` 完成全部 SR viewport 退役 + verified close receipt + `ObserveUnitySessionClose`（释放 `m_Reserved`）→ `SetActive(null, null)`；RR 侧等到 `!NativeSR.BlocksRrHost && RrHostRetirementFence.State == Ready` 后 `Begin()` 领取新 owner 票据并 attach RR。期间画面由 HDRP Classic/既有上采样回退路径桥接（`DualFeatureCoordinator` 的 `DrainingSafe`/`Classic` 分支负责，不改其算法）。
     - RR→SR：RR 检测 `WantsRr == false`（含 `RequestedMode` 不再是 `RayReconstruction`）→ 停准入、lease release + GPU fence verified → `end_user_execution` + `joint_stop_feature` 完成 → `RrHostRetirementFence.Complete(owner, true)`；此后 `State` 在释放帧为 `DrainingSafe`、下一帧为 `Ready`（`DualFeatureCoordinator.cs:109-110` 天然实现 1 帧冷却），SR 侧仅在 `State == Ready` 且 `!NativeSR.BlocksRrHost` 后发起 `glx_sr_session_open_v1`。
     - 由于两宿主各自使用独立的监督协程与共享栅栏/`NativeSR` 预留锁，且冷启动使用共享 `ColdStartState`，正常反复切换（含快速连续拨动）次数不设上限，不存在进程级 `s_Faulted` 锁死。

---

### 2.8 运行时切换触发面、模式字段与优先级规则（`PJ-ACT-01`）

1. **切换唯一合法写入通道**：
   - 运行时（Player 与 Editor PlayMode 一致）改变 DLSS 模式唯一使用 HDRP `HDRenderPipelineAsset.ApplyRuntimeDynamicResolutionSettings(in GlobalDynamicResolutionSettings settings, bool allowDLSSRayReconstruction, bool allowDLSSRRPresent, DlssRRPreset dlssRRPreset, DlssResolutionMode dlssResolutionMode, DlssResolutionPreset dlssResolutionPreset, float dlssResolutionCustomScale, bool dlssRRUseCustomContentProfile, ulong dlssRRContentProfileId, uint dlssRRContentProfileVersion, uint dlssRRContentProfileProducerVersion, DlssRRRenderableClass dlssRRContentSupportedClasses, DlssRRTransparencyPolicy dlssRRContentTransparencyPolicy, bool dlssRRContentSssGuideExpected, bool dlssRRContentRtSssGuideExpected, bool dlssRRContentSpecularHitDistanceExpected)`（`HDRenderPipelineAsset.cs:107`）。该方法原地写 `m_RenderPipelineSettings` 的对应字段，**不调用 `OnValidate`、不触发 RenderPipeline 重建**。
   - 调用方法：先从 `asset.currentPlatformRenderPipelineSettings` 取出当前 `RenderPipelineSettings` 值副本 `cur`，构造修改后的 `var drs = cur.dynamicResolutionSettings;`（`GlobalDynamicResolutionSettings` 为 struct，必须赋回 `drs` 局部变量），把 `drs`、`rrAllowed`、`rrPresent` 连同 `cur` 其余未改字段作为参数传给 `asset.ApplyRuntimeDynamicResolutionSettings(...)`（Player 正式 `GlxDLSSRR` 宿主 asmdef 不引用 HDRP 程序集，宿主自身只通过既有反射 `ActivePipelineField` 读结果；切换动作的调用方是调试台/用户设置代码或验收驱动——验收驱动放在 `Assembly-CSharp` 可直接强类型调用该方法）。
   - **禁止**调用 `currentPlatformRenderPipelineSettings` 的 setter、`EditorUtility.SetDirty(asset)` 或写盘。Editor 图形化回归驱动若在进 Play 前改了管线资产磁盘上的字段做初始夹具，必须按 `PJ-GOV-01` 在运行前备份资产原始字节并在收尾时原样写回校验 SHA256。
2. **三种目标模式的规范字段组合**（与 `RpTunableCatalog.SetUpscalerMode(ref RenderPipelineSettings, int mode)` 的模式码语义一致，作为本文唯一定义，不依赖 GraphicsDebugConsole 程序集）：
   - **SR 模式（模式码 3）**：`drs.enabled = true`、`drs.enableDLSS = true`、`allowDLSSRayReconstruction = false`、`allowDLSSRRPresent = false`（`drs.upsampleFilter` 若原为 `TAAU` 改为 `CatmullRom`）。
   - **RR 模式（模式码 4）**：`drs.enabled = false`、`drs.enableDLSS = false`、`allowDLSSRayReconstruction = true`、`allowDLSSRRPresent = true`。
   - **Classic 模式（模式码 0）**：`drs.enabled = false`、`drs.enableDLSS = false`、`allowDLSSRayReconstruction = false`、`allowDLSSRRPresent = false`。
3. **模式同步与优先级规则（防 `userModeOverride` 陷阱）**：
   - 已知机制（`DLSSRRRuntimeService.cs:87-158`）：直接给 `service.RequestedMode` 赋值（或 `TrySetUserMode`）会把 `userModeOverride` 置 `true`；此后 `ApplyPipelinePermission()` 直接 return，`pipelineAllowsRayReconstruction` 变化将不再驱动 `requested`。
   - 因此正常跟随管线字段的模式切换必须按以下顺序：
     a. 确保 `DlssRRUserSettings.FollowPipelineAsset` 为 true（`SetFollowPipelineAsset(true)` 内部会 `PlayerPrefs.SetInt` + `TryClearUserOverride`；验收驱动若调用它，须在测试结束按原 PlayerPrefs 值还原——若原值未显式设置过则用 `PlayerPrefs.DeleteKey(FollowPipelineAssetPreferenceKey)` 恢复）；
     b. 若曾直接赋值过 `RequestedMode`，必须调 `service.TryClearUserOverride(out var reason)` 清除 `userModeOverride`；
     c. `DlssRRPlayerHost` 的常驻监督循环每帧（或每次迭代）调用既有 `ApplyPipelineSettings(service)`（内部 `service.SetPipelineAllowsRayReconstruction(ActivePipelineField("allowDLSSRayReconstruction"))`）——把 `:158` 单次调用提升为监督循环幂等同步；`ApplyPipelinePermission` 据此在 `!lockMode && !userModeOverride` 时自动把 `requested` 同步为 `RayReconstruction` 或 `Off`，无需也不允许宿主直接给 `RequestedMode` 赋值。
   - `lockMode`（`-glxRRMode=` 命令行锁定）与 `userModeOverride` 优先级规则完全不改；Player 正式验收启动参数**不得**携带 `-glxRRMode=`。
4. **相机与内容前提不放宽**：
   - 主相机 `HDAdditionalCameraData` 需满足 DLSS 路径要求（`allowDeepLearningSuperSampling` 等既有检查，验收驱动用反射或公开字段核对），项目设置/相机开启 Motion Vectors，并确保 Frame Debugger 未开启。
   - 若场景不含光追命中距离生产者（Quality RTR 等）或 SSGI 历史拒绝，RR 由 HDRP 自然回 Classic——属于 A 类内容回退，宿主不视为失败也不拆会话。验收驱动按 `V-PLAYER-FORMAL-JOINT` 夹具配置 Performance RayTracing SSR 与非历史 GI，保证真实 RR 引导信号。

### 2.9 失败分类、Classic 回退与 fail-closed 边界（`PJ-FAIL-01`）

将运行期所有异常与退出严格分为三类，防止“可自愈回退”被误判成永久 `s_Faulted`/`Faulted`：

1. **A 类：内容、布局或暂时性负载回退（可自愈，零原生会话动作）**：
   - 触发条件：未开启 RR 内容前提（Quality RTR、历史颜色依赖等导致 HDRP 拒绝 RR）、相机输出尺寸变化或奇数尺寸导致偶数预检失败、非主相机或 `Camera.main` 切换、活动场景切换、帧回执出现非 `Success` 的 `SpatialFallback` 但 SDK 未返回致命错误、SR `query_support` 返回不支持当前视图条件。
   - 处理：当前帧或该轮逻辑会话回 Classic（不注册或释放 backend 注册后重装 `DeferredBackend`）；joint 会话保持 Ready，Present 桥不动，**不调用** `RrHostRetirementFence.Complete(..., false)`，**不置** `s_Faulted`/`Faulted`。其中纯输出尺寸/相机/场景变化需要重绑 viewport 时走正常 B 类 `Detaching` 后自动重新 `Attaching`；持续布局不满足时每帧回 Classic 并等待条件满足（不在每帧疯狂重开逻辑会话，重试间隔至少 `HostRetryBackoffSeconds`）。
2. **B 类：已验证的逻辑退役（正常热切换与让位，不锁死）**：
   - 触发条件：用户切换模式（RR↔SR↔Classic）、`lockMode`/override 主动改变、`WantsRr`/`WantsSr` 变 false 而执行的 lease release / close 流程全部拿到合法回执与 GPU fence 证据。
   - 处理：RR 侧满足 `leaseRetirementVerified && featureStoppedOk` 才 `RrHostRetirementFence.Complete(owner, true)`；SR 侧 `backend.Shutdown` 完整通过（`SessionClosed == true`）且已 `ObserveUnitySessionClose`。joint `Faulted` 保持 false，`RrHostRetirementFence` 不进入 `UnknownOrFaulted`。
3. **C 类：无法证明 GPU/会话已安全退役或设备已丢失（fail-closed 隔离）**：
   - 触发条件（满足任一）：
     - RR lease release 超时（`LeaseRetirementTimeoutSeconds`）或 release receipt 非法（`lastWork != lastTarget` 等）导致 `leaseRetirementVerified == false`；
     - RR `joint_stop_feature` 超过 `JointFeatureStopTimeoutSeconds` 仍 `PENDING` 或返回非 OK/PENDING 错误码；
     - SR `backend.Shutdown` 超时（`LogicalAttachTimeoutSeconds`）或 close receipt 校验失败、close 抛异常；
     - `stage_sdk_start_v2` 已提交成功后 fence 超时或回执非法（`PJ-RTJOINT-01` 第 4/5 步）；
     - 原生返回 device removed / `GetDeviceRemovedReason` 非 `S_OK` 或会话 `session.initialized` 异常丢失。
   - 处理（严格按各域隔离，**不试图进程内重启 Streamline**）：
     - RR 侧：调 `RrHostRetirementFence.Complete(srRetirementFence, false)`（原生/托管栅栏按既有语义置 `s_Faulted = true`，进程级阻止后续 RR 重开），重装 `DeferredBackend` 使画面回 Classic；`PlayerStreamlineJointSession` 若涉 SDK 启动失败或会话损坏则同时置 `Faulted = true`；输出明确日志 `[Glx.DLSSRR] Player RR session quarantined (restart Player required): <reason>`。
     - SR 侧：不伪造 `ObserveUnitySessionClose`，保留 native `m_Reserved`（`NativeSR.BlocksRrHost` 持续 true 从而阻止 RR 在不安全状态下启动），将 SR runner 标记 `s_SrFaulted = true` 并回 Classic，输出 `[Glx.DLSSRR] Player SR session quarantined (restart Player required): <reason>`。
     - 底层保留的 `stage_sdk_stop_v2`/`sdk_unload_result_v2` 只用于外部显式诊断/非热切换路径（本契约的正常宿主与热切换路径**禁止**调用它们去强杀 joint SDK）。
4. **冷启动前置阶段（`stage_sdk_start_v2` 提交之前）失败的有限重试**：
   - 设备观察超时、Present candidate 在 `JointPresentArmMaxAttempts` 内未就绪等发生在 `SdkStartSubmitted == false` 之前：不置 `Faulted = true`（原生 `slInit` 尚未发生），清理临时 CommandBuffer 后等待 `HostRetryBackoffSeconds` 再允许下一次 `EnsureStarted`；但同一 `ColdStartState` 在单次冷启动内最多重试 `JointPresentArmMaxAttempts` 次 Present arm 后失败退出（返回调用方下次触发时再按退避重试，避免死循环刷 Present hook）。`stage_sdk_start_v2` 已提交后任何失败直接归 C 类（置 `Faulted = true`），杜绝第二次 `slInit`。

---

## 3. 验证矩阵与量化判据（`PJ-VER-01`）

### 3.1 公共验证纪律与工具路径

1. **证据根目录**：`E:\Glx-Joint-Evidence\PlayerJoint\`（所有 XML、日志、`summary.txt`、SHA256 清单与截图/CSV 均放此目录下各子目录；不写入仓库目录）。临时验证脚本/driver 一律放在 `Custom_HDRP/Assets/TempPlayerJointVerify.cs` 或 `Custom_HDRP/Assets/TempEditorJointRegress.cs`（`.cs` 后缀属于 predefined `Assembly-CSharp` / `Assembly-CSharp-Editor`，可访问 public API 与 `Glx.DLSSRR` 命名空间），**验收结束后连同 `.meta` 删除**，不进入提交。
2. **基线与保护**：
   - 实施开始前记录 `git status --short`、仓库 HEAD、用户资产（`ProjectSettings` 下 Quality/Graphics/EditorBuildSettings 等、`Assets/Plugins/Glx.DLSSRR` 下未改动的 asset/管线资产与 `UR-*` PlayerPrefs 若涉及）的 SHA256 快照到证据目录；若 Owner 工作树存在未提交改动，先备份对应文件副本，严禁 `git checkout`/`git restore`/`git reset --hard` 丢弃。
   - 测试或构建若修改了 `ProjectSettings`（如 `ProjectSettings.asset`/`QualitySettings.asset` 序列化回写）或管线资产，验证结束后按字节备份还原并核对 SHA256 与基线一致；清除 Unity 批处理产生的 `Assets/HDGlobalSetttingsTests_*`/`Assets/Temporary*` 及对应 `.meta` 残留。
3. **Unity 与工具绝对路径**（本机已核实）：
   - `UNITY = D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe`
   - `CMAKE = C:\Program Files\Microsoft Visual Studio\2022\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe`，`CTEST` 为同目录 `ctest.exe`。
   - Streamline 头：`STREAMLINE_INCLUDE_DIR = E:/GitHub/Streamline/include`；Unity PluginAPI：`UNITY_PLUGIN_API_DIR = D:/Program Files/Unity/Hub/Editor/2022.3.62f1/Editor/Data/PluginAPI`。
4. **批处理纪律**：Unity `-runTests` 批处理命令**不得携带 `-quit`**（`-quit` 与 `-runTests` 同用会在测试框架写出 XML 前退出进程造成假阳性）。每个命令结束后判读**新生成的 XML 文件修改时间、`total`/`passed`/`failed` 数字与失败项 `fullname` 列表**，或验收脚本自写的 `summary.txt`，绝不单凭进程退出码判 PASS。运行 Unity 前确保无残留 `Unity.exe`/`GlxDLSSRR.exe` 锁工程或插件 DLL（构建 Player 或拷贝 DLL 前尤其检查）。

### 3.2 验证矩阵

| 编号 | 验证项 | 执行方式（要点） | 量化 PASS 判据（全部满足才算过） |
|---|---|---|---|
| `V-NATIVE-CTEST` | 零 `option` 原生全量构建与 CTest | 全新工作树外构建目录（如 `E:\Temp\GlxNative-Clean-<时间戳>`）。先静态检查 `Native/CMakeLists.txt` 中 `option(` 出现次数为 **0**、无 `add_subdirectory(spike)`、无 `GlxSRB2Host.cpp` 目标引用。运行 `"<CMAKE>" -S <Native绝对路径> -B <新目录> -G "Visual Studio 17 2022" -A x64 -DSTREAMLINE_INCLUDE_DIR=E:/GitHub/Streamline/include -DUNITY_PLUGIN_API_DIR="D:/Program Files/Unity/Hub/Editor/2022.3.62f1/Editor/Data/PluginAPI"`（**不传任何 `GLX_*` 开关**）→ `"<CMAKE>" --build <新目录> --config Release` → `"<CTEST>" --test-dir <新目录> -C Release --output-on-failure`。 | 配置与 Release 构建 0 error（含 `GlxDLSSRR.dll`、`GlxDLSSRREditorHost.dll`、`GlxRRN2Tests`、`GlxRRN3Tests`、`GlxSRB1Tests` 全部生成）；CTest 精确运行 **14/14** 项且 14/14 Passed、0 failed（测试项名称与基线 14 项集合完全一致）。 |
| `V-EXPORTS-PE` | PE 导出表黑白名单与文件数 | 对刚构建的 Release `GlxDLSSRR.dll` 与 `GlxDLSSRREditorHost.dll` 用 Python PE 导出解析器（或 `dumpbin /exports`）解析导出符号集合 `P`、`E`。 | (1) `PJ-LEGACY-01` A 节全部 24 个命名符号及 15 个 `glx_rr_test_*` 符号、`glx_sr_test_stage_retirement` 在 `P` 与 `E` 中均**不存在**；也不存在任何以 `glx_rr_test_` 为前缀的导出。(2) 两集合均**包含**：`UnityPluginLoad`、`UnityPluginUnload`、`glx_rr_get_last_error`、`glx_rr_get_host_device_generation`、`glx_rr_get_optimal_settings`、`glx_rr_get_optimal_settings_range`、`glx_rr_editor_host_joint_status`、`glx_rr_editor_host_joint_stop_feature`、`glx_rr_editor_host_stage_sdk_start_v2`、`glx_rr_editor_host_sdk_result_v2`、`glx_rr_editor_host_present_observe`、`glx_rr_editor_host_present_candidate`、`glx_rr_editor_host_end_user_execution`、全部 17 个保留 `glx_sr_*_v1` 加 `glx_sr_joint_active_session_v1`（共 18 个 `glx_sr_` 导出）；且精确导出总数 `|P| == 65`、`|E| == 66`，Player 的 `editor_host_*` 数 = 41、Editor 的 `editor_host_*` 数 = 42。(3) 内部符号 `glx_editor_joint_sdk_table` **不在**导出表中。(4) `E - P == { "glx_rr_editor_host_rr_restart_with_resident_ngx_v2" }` 且 `P - E == ∅`（已用基线 PE 脚本实测验证：该唯一差集为 Editor 驻留 NGX 重启导出，属预期保留项）。(5) `GlxSRB1Tests` 不链接 DLL 导出桩缺失符号（已由链接通过佐证）。 |
| `V-NATIVE-INSTALL` | 新 DLL 部署到插件目录 | 确认无 `Unity.exe`/`GlxDLSSRR.exe` 运行；把 Release `GlxDLSSRR.dll` 与 `GlxDLSSRREditorHost.dll` 复制到 `Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/`，按 `PJ-LEGACY-01` 删除 2 个探针 DLL 与 `.meta`。 | 部署后源与目标 `sha256sum` 两两相等；`x86_64/*.dll` 磁盘 `.dll` 文件数 = **9**（2 自研 + 7 厂商 SDK），git 跟踪 `.dll` 数 = 9。 |
| `V-EM` | 全量 EditMode 回归（无 `-testFilter`） | `"<UNITY>" -batchmode -projectPath <Custom_HDRP绝对路径> -runTests -testPlatform EditMode -testResults E:\Glx-Joint-Evidence\PlayerJoint\EditMode\results.xml -logFile E:\Glx-Joint-Evidence\PlayerJoint\EditMode\unity.log`（不加 `-quit`）。 | 读 XML `test-run`：`failed` 用例的 `fullname` 集合 ⊆ 基线 2 个失败集合 `{ "Glx.DLSSRR.Tests.EditMode.SrHostSubmissionTests.HdrpExecutionCoreFailsClosedOnPartialLeaseBindingFailure", "UnityEngine.Rendering.HighDefinition.Tests.HDCameraTests.TestCameraRelativeRendering" }`（若其中某个基线失败因本次清理自然消失，记录实证允许减少，但绝不允许新增失败）。按 `PJ-LEGACY-01` 精确核对删除的测试类/测试文件与新增测试数，使 `total` 差值 = 新增数 − 删除数；所有保留的非删除用例一个不少。无 `compile errors`/`Scripts have compiler errors`。 |
| `V-EM-PLAYER-JOINT` | 新增托管契约 EditMode 测试 | 新增 `Tests/EditMode/PlayerJointContractTests.cs`（归属 `Glx.DLSSRR.EditModeTests` 程序集，已有 `InternalsVisibleTo`）纳入 `V-EM` 一起跑（也可先单独 `-testFilter PlayerJointContractTests` 预检，但最终以 `V-EM` 全量 XML 为准）。测试必须纯托管、可在 Editor 批处理运行（不依赖真实 Player 原生 DLL）：<br>1. 模式字段与公式：`ActivePipelineAllowsSR` 的四真值组合（`enableDLSS` 与 `allowDLSSRayReconstruction && allowDLSSRRPresent` 组合）与 canonical SR/RR/Classic 字段映射公式一致（用与宿主同一判定函数或抽取的纯函数测试）；<br>2. 纯交接策略（把 `PJ-SRHOST-01`/`PJ-HOST-01` 的 `WantsRr`/`WantsSr` 互斥判定抽成 `internal static` 纯函数，如 `PlayerJointHandoffPolicy.WantsRr(...)`/`WantsSr(...)`，供宿主调用、EditMode 直接测）：遍历 SR→RR→SR→Classic→RR 与输入条件交错翻转序列，断言任意输入组合下**不可能同时允许双方 attach**（`WantsRr && WantsSr` 恒 false），且 `RrHostRetirementFence` 非 `Ready`/`BlocksRrHost` 时 RR 不 attach；<br>3. 冷启动合并纯状态（把 `PJ-RTJOINT-01` 共享 `ColdStartState` 的“获取或创建在途冷启动”抽成 `internal static` 纯托管辅助类/方法，Editor 可编译）：模拟并发 3 个调用者取得同一实例，仅首个创建底层冷启动例程；其中 1 个调用者取消后剩余调用者仍观察到同一实例完成；完成后再次 `EnsureStarted` 幂等不再触发新冷启动；<br>4. P/Invoke 黑名单守卫：反射 `typeof(NativeRREditorHost)`（以及 `NativeSR` 的所有声明类型）的全部 `DllImport` 方法 `EntryPoint ?? Name`，断言与 `PJ-LEGACY-01` A 节删除名单交集为空、`glx_rr_test_` 前缀为空、`glx_editor_joint_sdk_table` 不存在；并断言 `joint_status`、`joint_stop_feature`、`glx_sr_joint_active_session_v1`、`get_optimal_settings`/`range`、`get_last_error`、`end_user_execution` 声明存在且 `Library` 在非 Editor Player 编译分支指向 `GlxDLSSRR`（Editor 下 `NativeRREditorHost` `Library` 常量值符合 `#if` 条件预期）。 | 新增测试 **0 failed / 0 skipped**（无 `Explicit`），全部包含在 `V-EM` 全量结果内通过。 |
| `V-PLAYMODE` | 既有 PlayMode 关键用例回归 | 编译通过后运行非 batchmode 或 batchmode PlayMode：对非 `Explicit` 用例用 `-testFilter` 指定类名（`Glx.DLSSRR.Tests.PlayMode.WPV.CameraRegressionTests` 与 `Glx.DLSSRR.Tests.PlayMode.WPV.DlssResolutionPlayModeTests` 的非 `Explicit` 用例，可用 `Name~...` 排除 `:94` 的 `[Explicit]` 用例，或对命中的非 Explicit 用例逐个核对 XML）。 | 命中运行的非 Explicit 用例 0 failed；其中 `VerifiedRrRetirementAllowsSrOnTheNextFrame` 与 `RuntimeDynamicResolutionSettingsApplyWithoutRebuildingPipeline` 必须实际执行（XML 中 `result="Passed"` 且 `duration` 合理，非 skipped）且通过。 |
| `V-GFX-EDITOR-REGRESSION` | Editor 联合会话热切换非回归（图形化非批处理） | 临时 `Assets/TempEditorJointRegress.cs`（Editor 程序集，用 `[InitializeOnLoad]`/菜单或 `-executeMethod` 启动，注意 `-executeMethod` 驱动内不要 `-quit` 提前杀进程，等 `EditorApplication.Exit(0)`）。必须落实已验证经验：① 进入 Stage 前先初始化 `Since=EditorApplication.timeSinceStartup` 与 `Deadline=Since+120`；② `GameView` `maximized = true`（保存原值收尾恢复）避免 Scene View 与 Game View 多 swapchain 交错导致 32 连续 Present 候选超时；③ 进 PlayMode 前先设好初始 SR 配置（避免 RR 自动拉起与 SR 抢冷启动），Volume SSR 设为 `RayTracingMode.Performance` 且 `GlobalIllumination.enable=false`（提供 RR 命中距离且避免历史色拒绝）；④ 模式切换用运行时 `ApplyRuntimeDynamicResolutionSettings` 或 canonical 字段切换（单拨 `enableDLSS` 时验证 `ActivePipelineAllowsSR` 排除逻辑不卡死）；⑤ 跨 Play 重进阶段必须等 `Application.isPlaying` 变 true 后推进状态，不能因 `isPlaying` 为 true 提前 return 卡死。流程：进 Play → P1 SR → 热切换 RR → 热切换回 SR → 再热切换 RR → 停 Play → 再进 Play RR（或 SR）验证同 joint 复用与跨域恢复。 | `summary.txt` 写入 `result=PASS` 且含 `P1_SR_OK`、`HOT_SR_TO_RR_OK`、`HOT_RR_TO_SR_OK`、`HOT_SR_TO_RR_AGAIN_OK`、跨 Play 验证行；所有 RR 轮次与跨 Play 的 `jointFence`（`beginFenceTarget`）完全相等且非 0，跨 Play `sameJointFenceAsPlay1=True`；`Editor.log` 中只有 **1 次** `Editor joint Streamline session started (DLSS + DLSS_RR)`，无 `Editor RR host failed`/`Editor SR host failed`/quarantine/新 `Exception` 栈（除已知无害警告）；`EditorApplication.Exit(0)` 退出码 0。结束后删除临时 `.cs` 与 `.meta` 并恢复 GameView 最大化与资产 SHA256。 |
| `V-PLAYER-FORMAL-JOINT` | Player 正式 `GlxDLSSRR.dll` 上 SR SDK 激活与热切换（Development 与 Release 各一次） | 见下方 3.3 专节详细契约（每次构建全新外部目录、Development 与 Release 两套各自跑一遍完整阶段机）。 | 两套配置均满足 3.3 全部量化判据、外部观测到进程退出码 0 **且** `summary.txt` 含 `result=PASS`；两套日志中 `Player joint Streamline session started (DLSS + DLSS_RR)` 均恰好 **1 次**。 |

### 3.3 `V-PLAYER-FORMAL-JOINT` Player 实跑验收契约

1. **构建**：临时写入 `Assets/TempPlayerJointVerify.cs` 后再构建 Player（保证验收脚本编进 Player；两套配置构建完成后统一删临时脚本再跑 Editor 批处理也可以，但部署的 DLL 在构建前必须已是 `V-NATIVE-INSTALL` 安装的新正式 DLL）。对 `Development` 和 `Release` 分别执行：
   - 环境变量 `DLSSRR_BUILD_DIR = <全新外部绝对路径，不在仓库内且调用前不存在>`，`DLSSRR_BUILD_CONFIG = Development` 或 `Release`。
   - 命令：`"<UNITY>" -batchmode -projectPath <Custom_HDRP绝对路径> -buildTarget StandaloneWindows64 -executeMethod Glx.DLSSRR.Editor.GlxDLSSRRWindowsPlayerBuild.BuildBatch -logFile <证据目录>/build.log -quit`（构建批处理允许 `-quit`；构建脚本自身在失败时抛 `BuildFailedException`）。注意 `GlxDLSSRRWindowsPlayerBuild` 是 `internal static class`：若 `-executeMethod` 找不到 internal 类型，则在临时 Editor 脚本 `Assets/Editor/TempPlayerBuildEntry.cs` 里加 `public static void Build()` 转调 `Glx.DLSSRR.Editor.GlxDLSSRRWindowsPlayerBuild.BuildBatch()`，验收后连同 `.meta` 删除（优先使用临时公开包装入口保证可靠）。
   - Build Settings 场景：保持当前已启用的启用场景（基线为 `Sponza_2.unity` 已启用）不变；构建脚本输出 `<DLSSRR_BUILD_DIR>/GlxDLSSRR.exe`。核对 Player 构建产物内 `GlxDLSSRR_Data/Plugins/x86_64/`（或 Player 实际插件目录，同时核对 `Application.dataPath + "/Plugins/x86_64"` 解析到的目录——Unity Standalone 下 `Application.dataPath` 为 `<exe目录>/GlxDLSSRR_Data`，因此 PlayerHost 的 `PluginDirectory` 解析为 `GlxDLSSRR_Data/Plugins/x86_64`，必须确认 Unity 插件导入设置已把 9 个 DLL 放进该目录，若缺失则从 `x86_64/` 补齐自研与 SDK DLL 到该运行目录后再实跑并记录）包含新的 `GlxDLSSRR.dll`（SHA256 与刚部署的 Release 主 DLL 相同）。
2. **临时验收驱动 `Assets/TempPlayerJointVerify.cs`**（predefined `Assembly-CSharp`，仅当 `Environment.GetCommandLineArgs()` 含 `-glxPlayerJointVerify` 时自启，避免污染其他运行）：
   - 自启入口 `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]`：创建 `DontDestroyOnLoad` 协程宿主对象，设 `Application.runInBackground = true`、`Application.targetFrameRate = -1`、`QualitySettings.vSyncCount = 0`（若外部窗口被遮挡以 `runInBackground` 保证持续渲染），启动主协程 `RunAll()`。
   - 输出目录从命令行 `-glxEvidenceDir=<绝对目录>` 读取（缺省则报错退出码 2），写逐阶段进度行到 `<目录>/progress.txt`（每次 `File.WriteAllText` 覆盖最新状态，供外部监视），最终写 `<目录>/summary.txt` 首行 `result=PASS` 或 `result=FAIL` 及每个阶段键值行。
   - 原生直读：驱动内自有 `[DllImport("GlxDLSSRR")] static extern int glx_rr_editor_host_joint_status(out ulong dev, out ulong fence);` 与 `[DllImport("GlxDLSSRR")] static extern int glx_rr_editor_host_execution_counts(ulong gen, out uint frames, out uint evaluates);` 直接读正式主 DLL 状态；`joint_status` 返回 0 且 `dev != 0 && fence != 0` 记为 joint 健康。
   - 运行时夹具（全部内存操作，不 `SetDirty` 不写盘）：
     - 断言 `Application.platform == RuntimePlatform.WindowsPlayer` 且 `SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12`，记录显卡型号。
     - 取 `asset = QualitySettings.renderPipeline ?? GraphicsSettings.currentRenderPipeline` 强转 `HDRenderPipelineAsset`；若 `supportRayTracing` 为 false，仅通过反射写 `m_RenderPipelineSettings` 字段 `supportRayTracing = true`（或先用既有 `SetSupportRayTracing` 内存方法若存在；严禁 `TurnOffRayTracing`/写盘），使本进程内支持光追。
     - 主相机（无 `Camera.main` 时取场景启用相机并设 `tag = "MainCamera"`）：确保启用、开启 `allowDynamicResolution`、DLSS 许可（`HDAdditionalCameraData` 对应 DLSS 开关）与 Motion Vectors（相机 `FrameSettingsField` / HDRP 默认 FrameSettings 确保 MotionVectors 开启）；窗口分辨率固定为偶数（若 `Screen.width` 为奇数调 `Screen.SetResolution` 为偶数，最小 1280×720 或不低于 640×360 偶数），Frame Debugger 保持关闭。
     - 建运行时全局 Volume GameObject（layer 与主相机一致或默认层并在相机 Volume mask 中包含）：`Volume.isGlobal = true`、`priority = 1000`；添加 `ScreenSpaceReflection` override：`enabled = true`、`tracing = RayTracing`、`mode = RayTracingMode.Performance`（确保非 Quality RTR、有命中距离生产者）；添加 `GlobalIllumination` override：`enabled = true` 并关闭 SSGI（若 `GlobalIllumination` 在 HDRP 中对应 SSGI 且 `enable` 开关打开 SSGI 会引发历史色拒绝，则按其真实字段把 SSGI `enable` 设 `false`——与 Editor 驱动 `GlobalIllumination.enable=false` 语义保持一致：关闭屏幕空间 GI 历史拒绝源，同时确保屏幕空间反射走 RayTracing Performance 提供命中距离，若 RR 内容检测要求 RTR/光追内容开关则同步在 FrameSettings 打开 RayTracing 透明/反射光追项；以实测 RR `ActiveMode == RayReconstruction` 且无内容拒绝为最终判据）。
     - 调用 `DlssRRUserSettings.SetFollowPipelineAsset(true)`（记录进入前 `DlssRRUserSettings.FollowPipelineAsset` 与 `PlayerPrefs.HasKey`，收尾还原）；确保未带 `-glxRRMode=`（若意外带了直接 FAIL 并写明）。
   - **阶段状态机**（每个阶段先用 `SetMode(mode)` 改内存 `GlobalDynamicResolutionSettings` 后调 `ApplyRuntimeDynamicResolutionSettings` 并调用 `service.SetPipelineAllowsRayReconstruction` 由监督循环同步，切换间不调 `Thread.Sleep` 阻塞主线程渲染，而用 `yield return null`/`WaitForSecondsRealtime` 跨帧等待）：
     - 常量 `StageSteadyFrames = 20`（本处唯一定义）与稳态健康连续时长 `SwitchSettleSeconds`（引用 `PJ-CONST-01`，不在此重复数字）。
     - **P1（SR）**：初始 `SetMode(3)`（SR 规范字段）。等待并断言在总超时 `LogicalAttachTimeoutSeconds`×2（90s 冷启动余量，代码里直接用 90f 局部上限）内达到健康并连续保持 `SwitchSettleSeconds` 且 `Time.frameCount` 前进 ≥ `StageSteadyFrames`：`hdCam.streamlineSRActive == true`、`hdCam.streamlineSRRejectionName == "None"`（若存在 `streamlineSRSubmittedOptionsRevision` 用反射读 internal 属性/字段要求 != 0）、`glx_sr_joint_active_session_v1`（驱动自有 `DllImport("GlxDLSSRR")` 声明）返回 `Ok` 且 `outSession != 0`。记录 `fence0 = joint_status` 的 `beginFenceTarget`（非 0），记日志行 `P1_SR_OK`。
     - **H1（SR→RR）**：`SetMode(4)`（RR 规范字段）。在 `LogicalAttachTimeoutSeconds`×2 内达到并连续保持 `SwitchSettleSeconds` 健康：`DlssSRPlayerHost` SR 已逻辑关闭（通过 `NativeSR.BlocksRrHost == false` 且 `glx_sr_joint_active_session_v1` 返回 `outSession == 0` 证明 SR native 会话已 close，而非仅路由 flag 关闭）、`RrHostRetirementFence.State != UnknownOrFaulted`（反射读 internal `RrHostRetirementFence.State`，下同）、`service.RequestedMode == DlssRRRequestedMode.RayReconstruction`、`service.GetCameraSnapshot(camId).ActiveMode == DlssRRActiveMode.RayReconstruction` 且无 `FailureReason`；且在健康后观测窗口内 `glx_rr_editor_host_execution_counts(dev, out f0, out e0)（`dev` 即 `joint_status` 输出的设备世代）` 到窗口末 `e1 > e0`（evaluate 增量 ≥ `StageSteadyFrames`，证明真实 RR evaluate 在执行而非仅枚举标志）。`joint_status` 仍 OK 且 `jointFence == fence0`。写 `H1_SR_TO_RR_OK fence=<fence0> evalDelta=<...>`。
     - **H2（RR→SR）**：`SetMode(3)`。在 `LogicalAttachTimeoutSeconds`×2 内回到 P1 的 SR 健康条件并保持 `SwitchSettleSeconds` 且 `frameCount` 前进 ≥ `StageSteadyFrames`；期间 `RrHostRetirementFence.State` 不得出现 `UnknownOrFaulted`；`glx_rr_editor_host_joint_status` 始终 OK 且 `jointFence == fence0`（若切换中极短瞬态 `PENDING` 不判失败，要求进入健康稳态后为 0）。写 `H2_RR_TO_SR_OK fence=<fence0>`。
     - **H3（再切 SR→RR）**：`SetMode(4)`，重复 H1 全部判据且 `jointFence == fence0`。写 `H3_SR_TO_RR_AGAIN_OK fence=<fence0>`。
     - **Z（RR→Classic→SR）**：`SetMode(0)`，断言 SR 会话 close（`outSession == 0`）且 RR 停（`service.GetCameraSnapshot(camId).ActiveMode == DlssRRActiveMode.Off` 且连续 1s `execution_counts` evaluate 增量 == 0），`Time.frameCount` 在 2s 内前进 ≥ `StageSteadyFrames`，`joint_status` OK 且 `jointFence == fence0`，写 `Z_CLASSIC_OK`；随后 `SetMode(3)` 恢复到 P1 健康 `SwitchSettleSeconds`，写 `Z_BACK_TO_SR_OK`。
     - **终检**：进程收尾前再次断言 `RrHostRetirementFence.State != UnknownOrFaulted`、`PlayerStreamlineJointSession.Faulted == false`（反射或公开/内部属性在驱动中用反射读），扫描自身 Player `log`（外部脚本在退出后扫 `-logFile` 全文）无 `Player RR host failed`、`Player SR session quarantined`、`Player RR session quarantined`、`slShutdown` 调用痕迹、`already loaded outside session`、未处理 `Exception:`/`NullReferenceException`。
   - **结束行为**：全部通过 → 还原 `FollowPipelineAsset` PlayerPrefs 原状态 → `File.WriteAllText(summaryPath, "result=PASS\n" + 全部阶段行)` → `yield return null` → `Application.Quit(0)`。任一步超时/断言失败 → catch 异常写 `"result=FAIL\nerror=" + ex.Message` 到 `summary.txt` 并 `Application.Quit(2)`。
3. **外部执行与判读**：窗口化非最小化启动 `<DLSSRR_BUILD_DIR>/GlxDLSSRR.exe -force-d3d12 -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -glxPlayerJointVerify -glxEvidenceDir=<证据子目录> -logFile <证据子目录>/player.log`；外部 PowerShell/Python 脚本设置最长 15 分钟看门狗（超时才杀进程判 FAIL），正常等待进程退出。判 PASS 必须同时满足：进程 `ExitCode == 0`、`summary.txt` 首行 `result=PASS`、所有阶段键（`P1_SR_OK`、`H1_SR_TO_RR_OK`、`H2_RR_TO_SR_OK`、`H3_SR_TO_RR_AGAIN_OK`、`Z_CLASSIC_OK`、`Z_BACK_TO_SR_OK`）存在且各自记录的 `fence` 全等、日志只有 1 次 `Player joint Streamline session started (DLSS + DLSS_RR)` 且无任何终检禁用字符串。Development 与 Release 两套证据分别存 `PlayerJoint/Dev/` 与 `PlayerJoint/Release/`。

---

## 4. 实施文件清单（新增/修改/删除）与提交边界（`PJ-TASK-01`）

### 4.1 提交时机与原子边界

- 实现轮严格遵循 `PJ-GOV-01`：按 §2 契约编码 → 跑完 `PJ-VER-01` 全部验证行并全过 → 清理全部临时 driver/构建辅助脚本/测试残留并核对 Owner 资产 SHA256 还原 → 最后做**唯一一次**代码提交。
- 本轮设计文档提交（`docs(dlss-rr): ...`）与下一轮代码提交分离；代码提交前不再改动本文件数值或契约（若实现中发现契约客观不可执行，先停下报告 Owner 修订契约，不私自在代码里偏离）。**不执行 `git push`**，commit 不带 `Co-authored-by` 尾注。

### 4.2 精确文件清单（根路径：`Custom_HDRP/Assets/Plugins/Glx.DLSSRR/`）

#### A. 新增（含 Unity 自动生成的 `.meta` 一并 `git add`）

1. `Runtime/DlssRRExecutionBackend.cs`（`+ .meta`）：自 `DlssRRDevelopmentProbe.cs` 迁入 `DlssRREditorRegistrationBackend`（按 `PJ-LEGACY-01` D 精简，命名空间 `Glx.DLSSRR.Runtime` 与 public 类名不变）。
2. `Runtime/PlayerStreamlineJointSession.cs`（`+ .meta`）：`PlayerStreamlineJointSession`、`PlayerJointSessionPump`、共享 `ColdStartState` 与泵驱动；并把 `PlayerJointHandoffPolicy`（`WantsRr`/`WantsSr` 互斥纯判定）与 `PlayerJointColdStartGate`（共享 `ColdStartState` 获取/创建合并的纯托管门）作为 `internal` 类型放在同一文件且在 `#if UNITY_STANDALONE_WIN` 之外，使 `Glx.DLSSRR.EditModeTests` 在 Editor 下可直接测纯逻辑。
3. `Tests/EditMode/PlayerJointContractTests.cs`（`+ .meta`）：归属既有 `Glx.DLSSRR.EditModeTests` 程序集（不新建 asmdef），实现 `V-EM-PLAYER-JOINT` 全部测试（记新增 `[Test]`/`[UnityTest]` 数为 `N_added`，无 `Explicit`）。

#### B. 修改（文本或二进制替换）

- 原生构建与源码：
  - `Native/CMakeLists.txt`：零 `option`、删除 B2/spike/N3Live 分支与 `add_subdirectory(spike)`，无条件构建两生产 DLL（按 `PJ-NATIVE-01` 定义、宏与链接库，保留 `configure_bridge`/`check_sdk`/外部 `-B` 目录与 `STREAMLINE_INCLUDE_DIR`/`UNITY_PLUGIN_API_DIR` 绝对路径检查及 DLL target 对 `UNITY_PLUGIN_API_DIR` 的 include）与 4 个离线测试目标（14 个 `add_test`）。
  - `Native/GlxDLSSRR.cpp`：按 `PJ-NATIVE-01` 映射宏，删除 `GLX_RR_DEV_HOST` 派生、witness 块、A 节 21 个 legacy RR 导出与 `glx_rr_editor_host_force_reset`、`activationGate` 与探针 `editorDevHostOptedIn` 及 14 flag 调用点常量折叠。
  - `Native/GlxDLSSRR.h`：删除已删导出声明与零引用 legacy-only struct（如确认零引用的 `GlxRRHostDiagnosticsV1`/`GlxRRInitDesc` 等，以保留 ABI 与编译通过为准），补齐 `glx_rr_editor_host_joint_status`/`glx_rr_editor_host_joint_stop_feature` 声明。
  - `Native/GlxDLSSSR.cpp`：joint 4 处宏改 `GLX_RR_UNITY_HOST`，删除 `glx_sr_force_reset_v1`（含非 host 桩段里的同名定义）与所有 `GLX_SR_UNITY_RETIREMENT_WITNESS` 分支（含 `glx_sr_test_stage_retirement`），保留纯参数校验桩段。
  - `Native/GlxDLSSSR.h`：删除 `glx_sr_force_reset_v1`（及 `glx_sr_test_stage_retirement` 若有）声明，核对 `glx_sr_joint_active_session_v1` 声明。
  - `Native/GlxRRN2Tests.cpp`、`Native/GlxRRN3Tests.cpp`：严格按 `PJ-LEGACY-01` E 删除/改写 legacy 断言，14 个 `add_test` 名称与入口不变。
- 托管代码：
  - `Runtime/NativeRR.cs`：删 `NativeRR` 类及其 21 个 legacy extern，把 `NativeRR.glx_rr_get_last_error` 的外部调用者迁到 `NativeRREditorHost.glx_rr_get_last_error` 后删除 `NativeRR`；`NativeRREditorHost` 新增 `joint_status`/`joint_stop_feature` 两个 extern（复用既有其余声明）；删除编译确认零引用的 DTO/`NativeRRAdapterInfo`/`NativeRRRenderEventFunc`（保留被 `NativeRREditorHost` 或 `NativeRRConvert` 使用的 DTO）。
  - `Runtime/NativeSR.cs`：新增 `glx_sr_joint_active_session_v1` P/Invoke。
  - `Runtime/DlssRRPlayerHost.cs`：按 `PJ-HOST-01`/`PJ-ACT-01` 改为常驻监督 + joint 会话 + 单参数 `BeginExecution` + lease 验证与 `joint_stop_feature` 收尾 + 每帧同步 `ApplyPipelineSettings` + `LastNativeError` 改 `NativeRREditorHost` + 提供 `internal static bool IsLogicalSessionActiveOrAttaching`。
  - `Runtime/DlssSRPlayerHost.cs`：按 `PJ-SRHOST-01` 修改 `ActivePipelineAllowsSR`、常驻监督器、`IsLogicalSessionActive` 等只读状态、joint 冷启动复用、`glx_sr_session_open_v1` 参数不变、正常 close 保留但去掉 `present_stop`/`reset` 尾部、`LastNativeError` 改 `NativeRREditorHost`；`DlssSRHostBackend` 仅按需要加只读 internal 属性 `SessionOpen`/`MarkedClosing`（不改其 Shutdown 算法）。
  - `Editor/DlssRREditorHost.Session.cs`：**唯一改动**是 `:346` 的 `BeginExecution(m_Generation, ExecutionStage.User)` 改为单参数 `BeginExecution(m_Generation)`（其余 Editor 逻辑、Editor 宿主生命周期、`EditorStreamlineJointSession.cs`、`Recovery.cs` 完全不动）。
- 测试适配：
  - `Tests/EditMode/WP-R/RuntimeW1Tests.cs`：只改写 `X64LayoutAndImportMetadataWithoutLoadingLibrary`（`:1126-1192`）——保留所有仍编译存在的 `Marshal.SizeOf`/`OffsetOf`/`NativeRRConvert` struct 布局断言（仅删除因 `PJ-LEGACY-01` 真正零引用而被删 struct 的行），将 `typeof(NativeRR)` 的 23 项 legacy `expected` 数组与 `glx_rr_get_render_event_func` delegate 断言替换为对 `NativeRREditorHost` 的检查：包含保留的 `glx_rr_get_optimal_settings`、`glx_rr_get_optimal_settings_range`、`glx_rr_get_last_error`、joint 两导出等，且不含任何 `PJ-LEGACY-01` 已删 legacy 入口名；`InteropSignature` 辅助方法若仍被该方法使用则保留，否则删除；`InteropRejectsInvalidEnumsAndMalformedBuffers` 与其余全部纯托管测试**一字不改**。保留测试数变化记录：`RuntimeW1Tests` 内测试方法数量**不减少**（只改写不删测试方法）。
- 二进制部署：
  - `x86_64/GlxDLSSRR.dll`、`x86_64/GlxDLSSRREditorHost.dll`：用 `V-NATIVE-CTEST` 产出的 Release 双 DLL 替换（`.meta` 的 GUID 保持不变）。

#### C. 删除（连同 `.meta` 一起删除并暂存）

1. `Runtime/DlssRRDevelopmentProbe.cs`（`.cs` + `.meta`）
2. `Native/GlxSRB2Host.cpp`（`.cpp` + `.meta`）
3. 整个 `Native/spike/` 目录（`CMakeLists.txt`、`N0EventProbe.cpp`、`N0StreamlineDiagnostic.cpp`、`N3UnityPreflight.cpp`、`N0Preparation.md` 各文件 + 5 个 `.meta`），并删除目录元文件 `Native/spike.meta`（已确认存在）。
4. `x86_64/GlxDLSSRRN0Probe.dll`（`.dll` + `.meta`）与 `x86_64/GlxDLSSRRN0SLDiagnostic.dll`（`.dll` + `.meta`）。
5. `Tests/PlayMode/N0EventProbeTests.cs`（`.cs` + `.meta`，4 个 PlayMode 测试方法，类名 `N0EventProbeTests`，完整类名以原文件 namespace 为准记入 commit）。
6. `Tests/PlayMode/N3UnityPreflightTests.cs`（`.cs` + `.meta`，33 个 PlayMode 测试方法）。
7. `Tests/EditMode/WP-R/RuntimeW2aTests.cs`（`.cs` + `.meta`，9 个 EditMode 测试方法，类名 `RuntimeW2aTests`）。

#### D. 明确不改动的文件（防误伤）

- `Editor/DlssRREditorHost.cs`、`Editor/DlssRREditorHost.Recovery.cs`、`Editor/DlssSREditorHost.cs`、`Editor/EditorStreamlineJointSession.cs`（除 `Editor/DlssRREditorHost.Session.cs` 那一行参数精简外，Editor 侧 `.cs` 不改）。
- `Runtime/DualFeatureCoordinator.cs`（`RrHostRetirementFence`、`DualFeatureCoordinator` 现有算法完全满足契约，不改）、`Runtime/DLSSRRRuntimeService.cs`、`Runtime/DlssRRUserSettings.cs`（均不改）。
- HDRP 内嵌包 `Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/` 下任何文件**零改动**（`ApplyRuntimeDynamicResolutionSettings` 与 `streamlineSR*` 既有成员已够用）；`Glx.GraphicsDebugConsole` 插件代码零改动（契约只借鉴 `SetUpscalerMode` 的字段值映射，不新增程序集引用）；上游 PLAN 文档与 `PLAN/08-DLSS_RR_Multi_Flight/docs/Editor/DESIGN.md` 零改动。
- 所有保留资产的 `.meta` GUID 不改；不新增 `.def`、不改 SDK 厂商 DLL 与其 `.meta`。

### 4.3 提交前自检与 commit message

1. 全局 grep 检查（排除 `PLAN/` 文档、外部证据目录以及负向断言测试/字符串里的删除名）：
   - `Native/` 源码中 `GLX_RR_DEV_HOST`、`GLX_RR_PLAYER_DEV_HOST`、`GLX_RR_EDITOR_DEV_HOST`、`GLX_RR_UNITY_HOST_WITNESS`、`GLX_SR_UNITY_RETIREMENT_WITNESS`、`GLX_RR_N3_UNITY_LIVE`、`editorDevHostOptedIn` 匹配数为 0。
   - `Runtime/`、`Editor/`、`Tests/` C# 源码中 `DlssRRDevelopmentProbe`（类名/文件名引用；负向断言检查 `NativeRR` 不存在等字符串不含该类名）、`DlssRRDevelopmentConfig`、`ExecutionStage.R5b`、`ExecutionStage.B2`、`ExecutionStage.BeforeEvaluate` 匹配数为 0；不存在对 `NativeRR.` 或 `typeof(NativeRR)` 的静态引用（负向测试断言里也不引用已删类型名，改用 `Type.GetType` 或直接测 `NativeRREditorHost`）。
   - `git diff --name-only` 与 `git status --short` 中只出现 §4.2 A/B/C 三类文件（及必要的 `.meta`），无 `Temp*.cs`、无 `*.csproj`/`Library`/`Temp` 缓存、无 Owner 未授权资产改动、无 `ProjectSettings` 残留改动。
2. 验证计数与 commit 说明：提交前从 `V-EM` 的基线与最终 XML 精确计算 `|A| − |D|`（`A` = 新增测试方法全名集，`D` = 删除测试方法全名集，EditMode 删除集即 `RuntimeW2aTests` 的 9 个方法、`N_added` = `PlayerJointContractTests` 方法数，`total_final − total_base == N_added − 9`），核对所有未删用例仍全部在 XML 中。
3. 单次提交命令示例（在仓库根执行）：
   - `git add` §4.2 列出的具体路径（或先逐一核对 `git status --short` 确认仅含预期项后用 `git add -A -- <paths>`），随后 `git commit`：
   - 标题：`feat(dlss-rr): enable Player SR SDK activation and joint hot-switch with legacy cleanup`
   - body（纯文本多行）必须包含：① `CTest 14/14 pass`；② EditMode `base -> final total`（`N_added - 9` 净变化）与 2 个既有基线失败全名核对结论、删除的测试文件与测试类名（`RuntimeW2aTests` 9 个、`N0EventProbeTests` 4 个、`N3UnityPreflightTests` 33 个 PlayMode 方法）及保留改写的 `RuntimeW1Tests` 说明；③ `V-PLAYER-FORMAL-JOINT` Development 与 Release 的 `summary.txt` 绝对路径与 `result=PASS`、共用 `jointFence` 值；④ `V-GFX-EDITOR-REGRESSION` 的 `summary.txt` 绝对路径与 `result=PASS`；⑤ PE 导出计数（Player 65 / Editor 66）与 CMake `option` 为 0 的声明。无 `Co-authored-by`。提交后 `git status` 干净、`git log -1` 验证，`git push` 不执行。

---

## 5. 已决事项记录（`PJ-DEC-01`）

以下决策已在本契约内定稿，实现轮不再反复权衡：

1. **`D-PJ-01` 复用既有 `editor_host_*` 会话生命周期 ABI 而非新造 Player 专用原生导出**：`PlayerHostPresent.cpp` 已提供 `editorPresent` 同名桥接，`GlxDLSSRR.dll` 原本就在 dev host 形态下承载这些导出供 `DlssRRPlayerHost`/`DlssSRPlayerHost`/`HDCamera` 调用；因此让正式 Player DLL 无条件编译同一套生命周期 ABI，只把 legacy 非 `editor_host` ABI 与零引用死桩/witness 按 Owner 授权的 `PJ-LEGACY-01` 精确名单删除。上游 `CL-EXP-01` 的“导出集合不得删”只在被本节列名的 legacy/死桩符号上按 Owner 新指令覆盖，其余生产 `editor_host_*` 名字与签名照旧保护。
2. **`glx_rr_init` 与 `activationGate` 直接删除而非保留关闭门控**：`glx_rr_init` 仅剩 N1 探针调用，正式 SDK 启动早已走 `stage_sdk_start_v2` 渲染事件链；删除 `glx_rr_init` 同时把 `GLX_RR_DEV_HOST` 全量并入 `GLX_RR_UNITY_HOST`（不再保留 legacy init 关闭分支），`UnityPluginLoad`/`UnityPluginUnload` 与 `unityHost` 设备观察不受影响。原始 `NativeRR` 静态类在迁走唯一 2 处 `get_last_error` 调用后整体删除。
3. **CMake 零 `option`、两个正式会话宿主 DLL 与固定 14 项 CTest 无条件构建**：消除 `GLX_RR_BUILD_*`/`GLX_SR_*` 开关矩阵导致的“同名 `GlxDLSSRR.dll` 有时是 SR 桩、有时无 `PlayerHostPresent`”事故源；离线白盒测试目标（`GlxRRN2Tests`/`GlxRRN3Tests`）不定义 `GLX_RR_UNITY_HOST` 保持非 Unity 路径，`GlxSRB1Tests` 继续以 `GLX_SR_TEST_MAPPINGS_ONLY` 保留非 host 参数桩覆盖。为此对 N2/N3 中专门测 legacy 断线视口/submit/diagnostics 的少量断言做定点清除，而保留全部 14 个 CTest 注册项与 n3/n4 核心覆盖。
4. **宏模型收敛为 `GLX_RR_UNITY_HOST`（会话宿主通用）+ `GLX_RR_EDITOR_HOST`（仅 Editor 驻留 NGX 重启恢复专属）**：`GLX_RR_DEV_HOST` 并入 `GLX_RR_UNITY_HOST` 后离线 `#include` 测试（两者原本均未定义）预处理结果不变；`editorDevHostOptedIn` 在离线 CTest 中原本恒返回 `false`，故 14 个探针 flag 常量折叠为 `false` 对离线测试零行为变化，同时彻底删除运行期 dry-run/force 探针分支。`-glxRRMode=`（`lockMode`）等产品开关保留。
5. **热切换正常路径以“已验证的逻辑退役”收尾并调 `RrHostRetirementFence.Complete(owner, true)`**：Player 旧代码非 Editor 下 `Complete(false)` 会永久锁死 `s_Faulted`，且 SR `Cleanup` 尾部 `present_stop`/`reset` 会拆掉 joint Present 桥。契约要求 RR 完成 lease GPU fence 验证 + `end_user_execution` + `joint_stop_feature`，SR 完成既有 `Shutdown` 全链 close receipt + `ObserveUnitySessionClose` 后，才释放栅栏并进入下一逻辑会话；仅无法证明 GPU 安全退役时才走 C 类 fail-closed。
6. **进程内永不调 `slShutdown`/`stage_sdk_stop_v2`/`present_stop`（除冷启动前置一次）**：会话生命周期绑定进程生命周期，规避 Streamline/NGX 卸载不干净的物理约束；`joint_stop_feature` 只复位 RR 执行面且刻意保留 `session` 绑定世代，正常关闭保留 `presentCommon` GC 簿记与 Present vtable 钩子。
7. **两个独立常驻监督器（RR Runner + SR Runner）配合纯互斥策略函数，而非合并重写成一个巨型宿主**：改动集中在既有 `DlssRRPlayerHost` 与 `DlssSRPlayerHost` 的生命周期外壳，复用各自已验证的 backend 安装/注册/close 代码；共享冷启动收敛在 `PlayerStreamlineJointSession`（共享 `ColdStartState` + 常驻 MonoBehaviour `Update` 泵，与调用者生命周期解耦），互斥条件抽成纯函数便于 EditMode 全组合证明不双开。同时通过 `ActivePipelineAllowsSR` 排除 RR 双真字段和每帧同步 `ApplyPipelineSettings` 处理单字段拨动与运行时管线内存更新。
8. **生产 backend 迁出探针文件并保留 HDRP 依赖签名，同时彻底删除 N1 探针与纯探针测试**：`DlssRREditorRegistrationBackend` 类名、`ExecutionStage.User = 4` 及 HDRP 读取的属性名不变，`BeginExecution` 收敛为单参数并仅同步 2 处调用点；`RuntimeW1Tests.cs` 因大部分用例仍有价值只定点改写元数据断言方法而不整体删除，其余 3 个纯 legacy/witness 测试文件整删。底层 `stage_sdk_stop_v2`/`sdk_unload_result_v2` 与 Editor `rr_restart_with_resident_ngx_v2` 及 `Recovery.cs` 保留用于底层故障诊断/Editor 跨域支撑，不纳入正常热切换路径（爆炸半径最小）。
9. **验证自证驱动用完即删、文档与结果分离**：Player 验收使用放入 `Assembly-CSharp` 的临时驱动（带 `-glxPlayerJointVerify` 命令行门控、自写 `summary.txt`、`Application.Quit(0/2)`），同时实跑 Development 与 Release 两种 Player 构建验证正式 DLL 行为；Editor 回归复用已验证过的 GameView 最大化/共享冷启动/Performance RTR 夹具与跨 Play 阶段推进经验。全部证据落在外部 `E:\Glx-Joint-Evidence\PlayerJoint\`，不回填进本文档，提交只含 §4.2 代码/二进制变更。

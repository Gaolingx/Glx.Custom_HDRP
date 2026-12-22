# B1 — W1 integration

**B1 PASS — 2026-12-22, integrator decision for W1 local development only.** Includes explicit Editor-only test import and isolated SR configuration documented below. W2 not started; no RR evaluate. Final preflight remains the W0.5 Off stub; C3 allow/fallback is not a B1 claim. Production App ID and redistribution are not approved.

## Baseline and scope

- Source baseline `0f63d4f` (N0 `03e2109`). The four chat references in `0f63d4f` are already tracked and are not contracts. There were no outstanding untracked chat documents. `ProjectSettings.asset` has local `appleEnableAutomaticSigning` 0→2 and Standalone backend 0; provenance not conclusively attributable to a particular run. Not required by W1; retained locally. `QualitySettings.asset` has identical blob `ef9999acea2b7cef4a99991c041267bb2f512cb4` to HEAD. Both backed up outside the worktree; neither included in W1.
- [B0 environment](../B0/Environment.md), [N0 decision](N0/Report.md): Windows x64 build 20348, RTX 5060 Ti / 595.97, Unity 2022.3.62f1, HDRP/Core 14.0.12, D3D12. Reviewed four updated-driver XML SHA-256 values and the Editor NGX log hash against N0 lines 97–99. All match. The five official development DLLs in `E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Official-2.14.16-Candidate\bin\x64\development` match N0 line 92 and have Valid Authenticode signatures. Ignored local staging matches `N0Driver-20261222\OriginalRuntimeBackup`, **not** the approved set; no preloading, do not use staging for SL. No change to approved N0 inputs, no rerun. Sign-off only for the recorded development scope.
- External root `R=E:\DLSSRR-Evidence\B1-W1-01`. Logs and builds stay outside git.

## N1 — build and ABI negative checks

From repository root in PowerShell (`$r='E:\DLSSRR-Evidence\B1-W1-01'`):

```powershell
$cmake='C:\Program Files\Microsoft Visual Studio\2022\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
& $cmake -S Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native -B "$r/N1" -G 'Visual Studio 17 2022' -A x64 -DGLX_RR_BUILD_N1=ON -DSTREAMLINE_INCLUDE_DIR=E:/GitHub/Streamline/include
& $cmake --build "$r/N1" --config RelWithDebInfo --target Glx.DLSSRR.Native
& 'C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Tools\MSVC\14.44.35207\bin\Hostx64\x64\dumpbin.exe' /exports /dependents "$r/N1/RelWithDebInfo/GlxDLSSRR.dll"
python "$r/negative.py"
```

MSVC 19.44.35228.0 / SDK 10.0.26100.0 / Streamline v2.14.16 `625db07d4bca5abc67d781c42af7e7fb0761f1b6`. PASS for build, 48/16/280-byte ABI assertions and four exports. DLL SHA-256 `c0ee52b248167af6c98aeeeb3ab124152b7d8d875e6e0f29f947cb23cb0f63cd`. Logs under R: `configure.log`, `build.log`, `exports.log`, `negative.log`. Cold query, null device, absent ID, missing directory with explicit dev ID, unavailable reason, repeated shutdown and cold query after shutdown returned expected results. No Streamline runtime calls; positive product device binding and managed Native capability integration not established by this check.

## Managed and graphics gates

Integrator review 2026-12-22: W1 only. WP-N product bridge separate from spike; C1/C2 facade + SR; B1–5/B8 camera and bypass; G0/G1/G3a new resources, unpack and mock descriptors only; R0/R1a/R2a/R5a service, fake, ABI declarations and exposure mapping; V0 fixtures and runner. No outstanding W1 interface conflict. Runtime references Contracts, not HDRP; HDRP references Contracts only among RR assemblies, no backend, Runtime or Native calls. Contracts has no assembly references or engine types. The stub at `HDRenderPipeline.RRDispatch.cs:8` returns Off after Resize, before BeginPostProcessFrame. No RR active bypass claim.

`E:\DevEnv\node\node.exe E:\DLSSRR-Evidence\B1-W1-01\Check.js CompileFinal` checked sources, assembly references and recompiled HDRP with Unity Roslyn using the current Editor Bee response, `UNITY_STANDALONE_WIN`, `UNITY_EDITOR_WIN`, `ENABLE_NVIDIA`. Baseline `ENABLE_NVIDIA_MODULE` absent; second build added it and the 2022.3.62f1 NVIDIA assembly. Both exit 0, zero errors. See `R\CompileFinal.log` and `R\CompileFinal\{off,on}\compile.{rsp,log}`. Unity Test Runner compiled the integrated assemblies.

### Final evidence (total / passed / failed / skipped)

| Suite | XML | Counts |
|---|---|---|
| Contracts + Runtime EditMode | [XML](Final/Run-20261222-221617-621/ContractsRuntime-EditMode.xml) | 24 / 24 / 0 / 0 |
| HDRP Runtime.Tests EditMode, original project, Editor-only test import | [XML](OriginalEdit/Run-20261222-221544-354/HDRPEdit-EditMode.xml) | 35 / 35 / 0 / 0 |
| HDRP Runtime.Tests PlayMode, original import restored | [XML](Final/Run-20261222-221617-621/HDRPRuntime-PlayMode.xml) | 35 / 35 / 0 / 0 |
| Fake backend, viewport lifecycle, Sponza pin/unpin | [XML](Final/Run-20261222-221617-621/FakeBackend-PlayMode.xml) | 3 / 3 / 0 / 0 |
| Sponza Classic | [XML](Final/Run-20261222-221617-621/Classic-PlayMode.xml) | 1 / 1 / 0 / 0 |
| Sponza SR, isolated NVIDIA-enabled variant | [XML](B1-SR/Run-20261222-221447-771/SR-PlayMode.xml) | 1 / 1 / 0 / 0 |

All final processes exited 0, D3D12 confirmed in logs, all test cases passed. Counts are per invocation, not distinct tests. Both HDRP runs contain the same 35 full names (WP-C 9, WP-B 19, WP-G 5, generic examples 2). GPU synthetic 4×1 RGBA16F readbacks: `R\Final\Run-20261222-221617-621\WPG_DeferredMock_*.rgba16f`, 32 bytes each, albedo/specular/normal-roughness. Not production guide coverage. Scene details: [SR/Classic](SRRegression.md).

### Reproduction and exceptions

From the repo root, `$r` as above, use [Run-WPV.ps1](../Run-WPV.ps1). All invocations use the B0 Editor with `-batchmode -force-d3d12 -projectPath <project> -runTests -testPlatform <mode> -assemblyNames <assembly> [-testCategory <category>] -testResults <xml> -logFile <log>`. Exact expanded commands are in same-name `.command.txt` beside `.log`, `.counts.json` and raw `.xml`. Prefix archived XML paths with `R\` for Base, Scene, OriginalEdit and Final; `E:\DLSSRR-Evidence\` for B1-SR and B1-EditorOnly. All 16 XML copies byte-compared to originals. No `-quit`, `-nographics`, N0 category or RR evaluate.

```powershell
$runner='PLAN\02-DLSS_RR-Integration\validation\Run-WPV.ps1'
# Original project, Editor-only test assembly import as described below
& ".\Custom_HDRP\$runner" -Suite HDRPEdit -EvidenceRoot "$r\OriginalEdit" -Execute
# Original test assembly import restored
& ".\Custom_HDRP\$runner" -Suite ContractsRuntime,HDRPRuntime,FakeBackend,Classic -EvidenceRoot "$r\Final" -Execute
# Isolated SR configuration only
& "$r\Variant\$runner" -Suite SR -EvidenceRoot 'E:\DLSSRR-Evidence\B1-SR' -Execute
```

- [Default discovery](Base/Run-20261222-220533-308/HDRPEdit-EditMode.xml) was 0/0/0/0, rejected despite Unity exit 0. Test Framework 1.1.33 `EditorLoadedTestAssemblyProvider.cs:60` groups non-Editor-only assemblies under PlayMode. With Unity closed, change only `includePlatforms` from `[]` to `["Editor"]` on the existing `Unity.RenderPipelines.HighDefinition.Runtime.Tests.asmdef` for HDRPEdit. No new assembly, test source change, skip or filter substitution. Verified first in [isolated copy](B1-EditorOnly/Run-20261222-220800-823/HDRPEdit-EditMode.xml), then in the original project. Restore `[]` before PlayMode. SHA-256 before/after `7db4648e4e3be7d6614c3c7a001fe3f6fcd4f73f3daba15db512a066c46b2db9`. A default checkout still needs this test-only import step for EditMode.
- [Initial PlayMode](Base/Run-20261222-220549-417/HDRPRuntime-PlayMode.xml) 35/30/5/0: NUnit rejected hyphenated category `WP-G` before fixture execution. Renamed category `WPG`, [rerun](Base/Run-20261222-220730-526/HDRPRuntime-PlayMode.xml) 35/35/0/0. Earlier passing Base and Scene XML retained. Initial variant evidence root was refused by the runner before Unity launch; later runs used separate sibling roots.
- Open beyond W1: actual SL product binding, Native queue and lifecycle, coverage, same-frame exposure availability/R5b, real fallback and final preflight, guide validation and B2. Production App ID and redistribution unresolved. Historical failed camera-format observations remain in B0. No changes to the two local settings files (both SHA-256 unchanged).

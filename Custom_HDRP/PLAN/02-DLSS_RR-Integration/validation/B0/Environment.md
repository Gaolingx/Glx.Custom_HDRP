# W0.5 Environment Record

## Status

W0.5 skeleton preparation is in progress following B0 owner sign-off. Environment freeze is incomplete: values marked `BLOCKED` must be supplied or measured before N0 runtime execution. No Streamline API, `slInit`, or support query has been executed.

## Project and host

| Item | Recorded value | Status |
|---|---|---|
| Unity project | `E:\GitHub\Glx.Custom_HDRP\Custom_HDRP` | Recorded |
| Unity version | `2022.3.62f1` (`4af31df58517`) | Recorded from `ProjectSettings/ProjectVersion.txt` |
| Unity Editor executable | `D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe`; ProductVersion `2022.3.62f1_4af31df58517`, FileVersion `2022.3.62.4911901`; configured in Unity Hub secondary install path | Recorded; D3D12 Editor rendering exercised by the independent HDRP color-format measurement; N0 probe remains unverified |
| Unity native plugin headers | `IUnityGraphicsD3D12.h` SHA-256 `cd983f36ca23869df1311c78a72f12b9dd60610e4a602d237b7ffa7b220b8e0b`; `IUnityGraphics.h` SHA-256 `dfb6dd52eef1f1b6a95a9d122ce4356e79aff5d216282ee4cd90b69137bc1b1f`; under `D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Data\PluginAPI` | Recorded from exact project Editor version |
| HDRP / Core | `14.0.12` embedded packages | Recorded |
| OS build | `10.0.20348.5139` | Recorded from host command output |
| Render backend / target | D3D12 / Windows x64 Editor and StandaloneWindows64 | D3D12 runtime confirmed in Editor by HDRPColorFormat; StandaloneWindows64 N0 runtime remains unverified |
| HDRP camera color format | `B10G11R11_UFloatPack32`, read from the active `Sponza_2/Camera_1` Custom Pass `cameraColorBuffer.rt.graphicsFormat` in a D3D12 PlayMode run; camera instance ID `31138`, RTHandle instance ID `-5660` | Measured in the target camera render context on D3D12; this value is specific to the tested Windows Editor quality/scene configuration |
| GPU / driver | NVIDIA GeForce RTX 5060 Ti / `576.80` | Recorded from `nvidia-smi`; D3D12 capability not yet tested |
| MSVC toolset | `14.44.35207`; `cl.exe` reports compiler `19.44.35228`, linker `14.44.35228.0` | Recorded from `C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Tools\MSVC`; SDK-independent N0 probe build verified, Streamline Native linkage remains blocked |
| Windows SDK | `10.0.26100.0` | Recorded from `C:\Program Files (x86)\Windows Kits\10\Include`; SDK-independent N0 probe build verified |
| CMake | `3.31.6-msvc6` | Recorded from `C:\Program Files\Microsoft Visual Studio\2022\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe` |
| N0 D3D12 inspection/copy probe build | Release x64 DLL built outside the worktree at `E:\DLSSRR-Evidence\Build\N0ProbeD3D12\spike\Release\GlxDLSSRRN0Probe.dll`; SHA-256 `46a80ff7eac8aa3982f0c7aeac78d178d435131db0c3e004a67806fed93bb730`; exports `UnityPluginLoad`, `UnityPluginUnload`, `glx_n0_get_command_list_available`, `glx_n0_get_copy_event_func`, `glx_n0_get_copy_event_id`, `glx_n0_get_copy_restore_recorded`, `glx_n0_get_copy_result`, `glx_n0_get_device_available`, `glx_n0_get_event_count`, `glx_n0_get_last_data`, `glx_n0_get_queue_available`, `glx_n0_get_render_event_and_data_func`, `glx_n0_get_render_event_id`, `glx_n0_get_renderer`, `glx_n0_reset_copy_probe`, `glx_n0_reset_probe` | CMake configure/build succeeded with VS 2022, SDK 10.0.26100.0, MSVC 19.44.35228.0 and matching Unity PluginAPI headers; `dumpbin` confirms x64 and expected exports; only MSVC/UCRT and `KERNEL32` imports; runtime not run; no Streamline APIs/DLLs included |
| uGUI / TMP | `1.0.0` / `3.0.7` | Recorded from `Packages/manifest.json` |
| Unity Test Framework | `1.1.33` resolved in `Packages/packages-lock.json` (manifest does not directly pin it) | Recorded |

## External dependencies and approval

| Item | Recorded value | Status |
|---|---|---|
| Streamline SDK path/version | No SDK headers/runtime found in checked common NVIDIA install locations, user Downloads/Documents (depth ≤5), D:\Program Files (depth ≤5), or workspace; research snapshot `2.14.16` is documentation evidence only | BLOCKED; owner to provide actual SDK path, exact version, release/tag/commit, and applicability; search was not exhaustive across all volumes |
| Streamline headers | Actual SDK header paths and SHA-256 for `sl_dlss_d.h`, `sl_core_types.h`, and `sl_consts.h` not available | BLOCKED; record against the owner-provided SDK |
| Streamline license / redistribution terms | Not provided | BLOCKED; license owner to confirm permitted use and redistribution terms and provide the canonical notices path |
| Runtime plugin and DLL hashes | Actual `GlxDLSSRR`, `sl.common`, `sl.dlss_d`, and `nvngx_dlssd` paths, versions, and hashes not available; record `sl.interposer` if manual hook is selected | BLOCKED; freeze only after approved SDK staging |
| NGX App ID | Not provided; do not enter an unapproved value | BLOCKED; owner must provide the approved externally configured value |
| NGX approval | `STATE=missing`, `DATE=2026-12-22`, `OWNER=unassigned`; validity/expiry and applicable environments not provided | BLOCKED; owner must provide approval evidence, validity period, and Editor/Player applicability |
| Dev DLL policy | No SDK/DLL is present in the project; dev DLLs must remain outside release paths | Recorded policy; license confirmation pending |

## Batch validation commands

The Unity executable is recorded above; these are reusable command templates with `<RUN_DIR>` set to a unique directory under the external evidence root for each run. Use D3D12 and omit `-nographics` for PlayMode/graphics validation. Current test inventory: `Glx.DLSSRR.EditModeTests` has no C# test fixtures; `Glx.DLSSRR.PlayModeTests` contains two explicit `N0Runtime` cases and one explicit `HDRPColorFormat` measurement case in `N0EventProbeTests`; HDRP Runtime.Tests contains runtime test sources.

```text
<UNITY_EXE> -batchmode -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform EditMode -assemblyNames "Glx.DLSSRR.EditModeTests" -testResults "<RUN_DIR>\ContractsRuntime-EditMode.xml" -logFile "<RUN_DIR>\ContractsRuntime-EditMode.log"
<UNITY_EXE> -batchmode -force-d3d12 -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform PlayMode -testCategory "N0Runtime" -testResults "<RUN_DIR>\Project-PlayMode.xml" -logFile "<RUN_DIR>\Project-PlayMode.log"
<UNITY_EXE> -batchmode -force-d3d12 -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform PlayMode -assemblyNames "Unity.RenderPipelines.HighDefinition.Runtime.Tests" -testResults "<RUN_DIR>\HDRP-Runtime-PlayMode.xml" -logFile "<RUN_DIR>\HDRP-Runtime-PlayMode.log"
```

Each report must record the command line and read XML `total`, `passed`, `failed`, and `skipped` counts. HDRP Runtime EditMode attempts using `-testFilter` and `-assemblyNames` both produced XML with `total=0`, `passed=0`, `failed=0`, `skipped=0`; neither is a test pass. The correct command-line option semantics were checked against the resolved Test Framework 1.1.33 source. The same assembly was then run in PlayMode with `-assemblyNames`; result was `total=2`, `passed=2`, `failed=0`, `skipped=0` (generic `RuntimeExampleTest` samples, not DLSS-RR contract coverage). These are not N0 results. On 2026-12-22, a compile-only Editor pass (`<UNITY_EXE> -batchmode -nographics -quit -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -logFile "E:\DLSSRR-Evidence\Build\N0ProbeD3D12\UnityCompileOnly.log"`) exited 0; Bee reported `Tundra build success`, including `Glx.DLSSRR.PlayModeTests.dll`, with no C# compiler errors. No tests ran, so this is compile evidence only, not N0 evidence. A separate Explicit `HDRPColorFormat` PlayMode measurement was compiled and attempted with D3D12 on 2026-12-22; both attempts produced `total=1, passed=0, failed=1` after 180 seconds because the targeted Custom Pass observed `cameraColorBuffer.rt == null` and could not capture an active camera format. XML/log artifacts are `E:\DLSSRR-Evidence\Build\N0ProbeD3D12\HDRPColorFormat-PlayMode.xml` and `.log`; this is a failed measurement, not a format value and not N0 evidence. ProjectSettings does reference the HDRP asset (`GraphicsSettings.asset:m_CustomRenderPipeline`), and the asset enables Custom Pass support; however, the PlayMode log contains no camera/HDRP RenderGraph execution evidence. Classify this run as an incomplete camera-render fixture, not as evidence that the camera format is unavailable. A follow-up fixture loads `Assets/Art/ClassicSponza/Scenes/Sponza_2.unity`, selects its active `Camera_1`, attaches the read-only probe volume, disables XR for the non-XR Windows target, and explicitly calls `Camera.Render()` to guarantee that the camera enters HDRP. Four earlier D3D12 batch attempts failed before entering `CameraColorFormatProbePass.Execute`; their failure status is unchanged. The subsequent explicit-render run passed with `total=1, passed=1, failed=0, skipped=0` and logged `graphicsFormat=B10G11R11_UFloatPack32`, `cameraId=31138`, `handleId=-5660`. Command: `"D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe" -batchmode -force-d3d12 -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform PlayMode -testCategory HDRPColorFormat -assemblyNames Glx.DLSSRR.PlayModeTests -testResults "E:\DLSSRR-Evidence\Build\N0ProbeD3D12\HDRPColorFormat-ExplicitRender-PlayMode.xml" -logFile "E:\DLSSRR-Evidence\Build\N0ProbeD3D12\HDRPColorFormat-ExplicitRender-PlayMode.log"`. Raw XML/log: `E:\DLSSRR-Evidence\Build\N0ProbeD3D12\HDRPColorFormat-ExplicitRender-PlayMode.xml` and `.log`. Unity also logged `The referenced script (Unknown) on this Behaviour is missing!`; the measured pass still ran on the expected camera and returned the non-None format above. This is an HDRP camera color RT measurement for the tested Editor scene/quality configuration; it is not N0 evidence. The Windows Development Player entry point is `Tools/DLSS-RR/Build Windows Development Player`; it uses enabled `EditorBuildSettings` scenes and writes outside the repository when invoked.

## Evidence storage

Raw evidence root outside the git worktree: `E:\DLSSRR-Evidence` (created and verified absent before creation on 2026-12-21). Store raw logs, videos, RenderDoc captures, and dumps under this root, not in the worktree. Canonical summaries and test XML belong under `validation/B0`–`B4` and `validation/evidence/V1`–`V9/Run-nn` as specified by DESIGN C-VAL-01. If a local in-worktree staging path becomes unavoidable, add a precise local ignore rule and record `git check-ignore -v` evidence before writing files.

## N0 gate

N0 preparation contains an SDK-independent Unity render-event and D3D12 probe compiled against the matching Unity 2022.3.62f1 PluginAPI headers. It includes read-only renderer/device/queue/command-list availability checks and a separate explicit test path for probe-owned buffer copy/readback with a source-state restore and frame-fence polling. Neither path has run; Unity command-list semantics, GPU data round-trip, and state restore remain unverified. N0 runtime remains blocked on actual Streamline SDK version/path/license and approved NGX App ID state. No `slInit`, support query, Streamline headers/linkage, or Streamline API call is authorized by this environment record while those external gates remain blocked.

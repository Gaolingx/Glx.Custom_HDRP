# W0.5 Environment Record

## Status

W0.5 skeleton preparation is in progress following B0 owner sign-off. Environment freeze is incomplete: values marked `BLOCKED` must be supplied or measured before N0 runtime execution. No Streamline API, `slInit`, or support query has been executed.

## Project and host

| Item | Recorded value | Status |
|---|---|---|
| Unity project | `E:\GitHub\Glx.Custom_HDRP\Custom_HDRP` | Recorded |
| Unity version | `2022.3.62f1` (`4af31df58517`) | Recorded from `ProjectSettings/ProjectVersion.txt` |
| Unity Editor executable | Not found in common Unity Hub paths or PATH | BLOCKED; owner/integrator to provide exact path |
| HDRP / Core | `14.0.12` embedded packages | Recorded |
| OS build | `10.0.20348.5139` | Recorded from host command output |
| Render backend / target | D3D12 / Windows x64 Editor and StandaloneWindows64 | Required; not yet runtime-verified |
| GPU / driver | NVIDIA GeForce RTX 5060 Ti / `576.80` | Recorded from `nvidia-smi`; D3D12 capability not yet tested |
| MSVC toolset | Not located | BLOCKED; record exact version and runtime linkage before Native build |
| Windows SDK | Not located | BLOCKED; record exact installed SDK version before Native build |
| CMake | Not available on PATH | BLOCKED for local Native probe build; record exact version when installed |
| uGUI / TMP | `1.0.0` / `3.0.7` | Recorded from `Packages/manifest.json` |
| Unity Test Framework | Project test assemblies exist; package version not identified from manifest | BLOCKED; record resolved package/version |

## External dependencies and approval

| Item | Recorded value | Status |
|---|---|---|
| Streamline SDK path/version | Not provided; research snapshot `2.14.16` is documentation evidence only | BLOCKED; owner to provide actual SDK and exact version |
| Streamline license / redistribution terms | Not provided | BLOCKED; license owner to confirm and provide canonical notice location |
| Runtime plugin and DLL hashes | Not available | BLOCKED; freeze only after approved SDK staging |
| NGX App ID | Not provided; do not enter an unapproved value | BLOCKED |
| NGX approval | `STATE=missing`, `DATE=2026-12-22`, `OWNER=unassigned` | BLOCKED; owner must provide approved state and applicable Editor/Player environments |
| Dev DLL policy | No SDK/DLL is present in the project; dev DLLs must remain outside release paths | Recorded policy; license confirmation pending |

## Batch validation commands

The exact Unity executable is unknown, so the following are command templates, not runnable commands. Replace `<UNITY_EXE>` only after verifying the Editor path. Run with D3D12 and without `-nographics` for PlayMode/graphics validation.

```text
<UNITY_EXE> -batchmode -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform EditMode -testFilter "Glx.DLSSRR.EditModeTests" -testResults "<RUN_DIR>\ContractsRuntime-EditMode.xml" -logFile "<RUN_DIR>\ContractsRuntime-EditMode.log" -quit
<UNITY_EXE> -batchmode -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform PlayMode -testFilter "Glx.DLSSRR.PlayModeTests" -testResults "<RUN_DIR>\Project-PlayMode.xml" -logFile "<RUN_DIR>\Project-PlayMode.log" -quit
<UNITY_EXE> -batchmode -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform EditMode -testFilter "Unity.RenderPipelines.HighDefinition.Runtime.Tests" -testResults "<RUN_DIR>\HDRP-Runtime-EditMode.xml" -logFile "<RUN_DIR>\HDRP-Runtime-EditMode.log" -quit
```

Each report must record the command line and read XML `total`, `passed`, `failed`, and `skipped` counts. These templates and paths remain unvalidated until Unity is available. The Windows Development Player entry point is `Tools/DLSS-RR/Build Windows Development Player`; it uses enabled `EditorBuildSettings` scenes and writes outside the repository when invoked.

## Evidence storage

Raw evidence root outside the git worktree: `BLOCKED — owner/integrator to choose and record an absolute path`. Do not store raw logs, videos, RenderDoc captures, or dumps under the worktree until that root is frozen. Canonical summaries and test XML belong under `validation/B0`–`B4` and `validation/evidence/V1`–`V9/Run-nn` as specified by DESIGN C-VAL-01. If a local in-worktree staging path becomes unavoidable, add a precise local ignore rule and record `git check-ignore -v` evidence before writing files.

## N0 gate

N0 preparation currently contains an SDK-independent Unity render-event probe only; it verifies callback/eventId/data transport and performs no D3D12 command. Unity native plugin headers, including `IUnityGraphicsD3D12.h`, were not found in the repository, so device/queue/command-list inspection and D3D12 no-op/copy/restore remain unprepared. N0 runtime is blocked until the Unity executable, exact Unity native headers, MSVC/Windows SDK, actual Streamline SDK version/path/license, and approved NGX App ID state are recorded. No `slInit`, support query, Streamline headers/linkage, or Streamline API call is authorized by this environment record while those fields remain blocked.

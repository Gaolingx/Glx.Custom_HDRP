# N0 Preparation: Unity Render Event Probe

## Scope

This SDK-independent probe validates `CommandBuffer.IssuePluginEventAndData` delivery, event ID, opaque data transport, and read-only access to Unity's D3D12 renderer/device/queue/recording command list. A separate explicit test path records a probe-owned buffer copy, reads it back after a Unity frame-fence check, and transitions its source resource back to its initial state. Neither PlayMode path has run. It does not call/link/include Streamline and is not an N0 runtime pass.

The matching Unity 2022.3.62f1 Editor and native plugin headers are available at `D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor`; `IUnityGraphicsD3D12.h` and `IUnityGraphics.h` are under `Editor\Data\PluginAPI` and their SHA-256 values are recorded in `validation/B0/Environment.md`. Use these installed headers directly; do not invent or vendor Unity interface declarations. The current source and DLL include read-only D3D12 interface inspection plus a separately selected probe-owned upload/copy/readback path. Any runtime execution remains gated by the approved Streamline SDK/license and NGX App ID state; no Streamline headers, linkage, or API calls belong in this preparation.

## Preparation files

- `CMakeLists.txt` builds `GlxDLSSRRN0Probe.dll` for Windows x64.
- `N0EventProbe.cpp` exports Unity plugin load/unload hooks, the read-only event callback, a separate copy callback, and result counters.
- `Tests/PlayMode/N0EventProbeTests.cs` contains two explicit PlayMode tests in category `N0Runtime`; both are excluded from ordinary test runs unless selected explicitly.

## SDK-independent D3D12 preparation

The SDK-independent probe now includes these compiled but unrun checks without Streamline dependencies:

1. Reserve two plugin event IDs with `IUnityGraphics::ReserveEventIDRange` and configure them during plugin load with `IUnityGraphicsD3D12v7::ConfigureEvent` using `kUnityD3D12GraphicsQueueAccess_DontCare`; do not use `Allow`, which disables access to Unity's current command buffer. The read-only event queries renderer, device, command queue, and `CommandRecordingState`.
2. A separately selected copy event creates probe-owned upload/default/readback buffers, records an upload copy and a readback copy on Unity's recording command list, transitions the source from COPY_DEST to COPY_SOURCE and back, and polls the Unity frame fence before mapping readback. It keeps resources until the copy fence completes; the restore counter confirms the barrier was recorded, while the readback result confirms the copy completed. A pending operation cannot be reset or safely drained during plugin unload; on timeout it remains pending and its resources are retained until process teardown.
3. The source-state restore only covers probe-owned resources. It does not establish Streamline's command-list or Unity-owned resource state restoration.
4. Build is allowed before external gates close; do not run either D3D12 runtime test until the C-ENV-01 runtime gates in the next section are closed.

Do not initialize, query, link, or include Streamline in this harness. The first runtime evidence after gate closure must still cover Editor and Player separately; this preparation is not an N0 pass.

## Build and stage

Build outside the worktree using an x64 MSVC developer environment and the matching Unity PluginAPI headers:

```powershell
cmake -S "<PROJECT>\Assets\Plugins\Glx.DLSSRR\Native" -B "$env:TEMP\GlxDLSSRR-N0" -A x64 -DUNITY_PLUGIN_API_DIR="D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Data\PluginAPI"
cmake --build "$env:TEMP\GlxDLSSRR-N0" --config Release
```

After recording the external staging path and confirming the local ignore rule with `git check-ignore -v`, stage the generated `GlxDLSSRRN0Probe.dll` only at `Assets/Plugins/Glx.DLSSRR/x86_64/` for the local probe. Do not commit the generated DLL.

## Runtime execution gate

Do not run the explicit PlayMode tests until all C-ENV-01 N0 runtime gates are closed: verified Unity 2022.3.62f1 executable/project, Windows x64 D3D12, MSVC and Windows SDK versions, approved actual Streamline SDK/version/license, and NGX App ID approval state. The probe itself does not use Streamline; this gate keeps the N0 runtime evidence sequence under the project's approved environment record.

When gates are closed, use the fixed Unity executable and `validation/B0/Environment.md` test command shape with category filter `-testCategory "N0Runtime"`. Run Editor and Windows Player separately. The inspection test expects one callback, an unchanged opaque marker, D3D12 renderer, and available device/queue/recording command list. The copy test expects status `2` after readback and a restore-recorded value of `1`. Preserve commands, XML, logs, Unity/OS/GPU/driver details, callback data, copy result, and validation-layer output. Record `slInit`, support query, and Streamline state restore separately; they are **not exercised by these tests**.

## N0 Report template

Save the completed runtime report to `validation/B1/N0/Report.md` only after evidence collection.

```text
Status: NOT RUN / PASS / FAIL
Probe scope: read-only event/interface test plus explicit probe-owned D3D12 copy/readback/source-state restore test; no Streamline API
Unity executable/version:
Project path:
OS build:
Render backend:
GPU / driver:
MSVC / Windows SDK:
Streamline SDK version / license:
NGX App ID approval STATE / DATE / OWNER:
Editor command / result XML / log:
Player command / result XML / log:
Expected event count / observed event count:
Expected opaque data / observed opaque data:
Unity D3D12 renderer/device/queue/command-list availability: NOT RUN; if runtime executed, record each result
D3D12 probe-owned copy/readback/source-state restore: PREPARED; NOT RUN. Streamline/Unity-owned resource state restore: NOT TESTED.
slInit / support query / RR evaluate: NOT CALLED
Editor vs Player differences:
Issues and evidence paths:
Integrator decision and date:
```

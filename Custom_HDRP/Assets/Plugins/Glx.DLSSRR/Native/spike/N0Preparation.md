# N0 Preparation: Unity Render Event Probe

## Scope

This SDK-independent probe validates only `CommandBuffer.IssuePluginEventAndData` callback delivery, event ID, and opaque data transport. It does not access D3D12 device/queue/command-list interfaces, issue GPU commands, perform a copy, or call/link/include Streamline. It is not an N0 runtime pass and cannot establish command-list state restoration.

The project does not contain Unity native plugin headers, and the Unity Editor executable is not available on this host. Do not invent or vendor Unity interface declarations. Once the approved Unity installation is available, obtain `IUnityGraphicsD3D12.h` and related headers from that exact Unity version before extending the probe to device/queue/command-list inspection and no-op/copy/restore.

## Preparation files

- `CMakeLists.txt` builds `GlxDLSSRRN0Probe.dll` for Windows x64.
- `N0EventProbe.cpp` exports the Unity render-event callback and atomic event/data counters.
- `Tests/PlayMode/N0EventProbeTests.cs` is an explicit PlayMode test in category `N0Runtime`; it is excluded from ordinary test runs unless selected explicitly.

## Build and stage

Build outside the worktree using an x64 MSVC developer environment:

```powershell
cmake -S "<PROJECT>\Assets\Plugins\Glx.DLSSRR\Native" -B "$env:TEMP\GlxDLSSRR-N0" -A x64
cmake --build "$env:TEMP\GlxDLSSRR-N0" --config Release
```

After recording the external staging path and confirming the local ignore rule with `git check-ignore -v`, stage the generated `GlxDLSSRRN0Probe.dll` only at `Assets/Plugins/Glx.DLSSRR/x86_64/` for the local probe. Do not commit the generated DLL.

## Runtime execution gate

Do not run the explicit PlayMode test until all C-ENV-01 N0 runtime gates are closed: verified Unity 2022.3.62f1 executable/project, Windows x64 D3D12, MSVC and Windows SDK versions, approved actual Streamline SDK/version/license, and NGX App ID approval state. The probe itself does not use Streamline; this gate keeps the N0 runtime evidence sequence under the project's approved environment record.

When gates are closed, use the fixed Unity executable and `validation/B0/Environment.md` test command shape with filter `N0EventProbeTests`. Run Editor and Windows Player separately. Expected event count is exactly one and the opaque marker must round-trip unchanged. Preserve the command, XML, log, Unity/OS/GPU/driver details, event count and observed data marker. Record `slInit`, support query, copy, and state-restore as **not exercised by this event-only probe**.

## N0 Report template

Save the completed runtime report to `validation/B1/N0/Report.md` only after evidence collection.

```text
Status: NOT RUN / PASS / FAIL
Probe scope: IssuePluginEventAndData event-only; no D3D12 copy/restore; no Streamline API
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
Device / queue / command-list access: NOT TESTED by this probe
D3D12 no-op / copy / restore: NOT TESTED by this probe
slInit / support query / RR evaluate: NOT CALLED
Editor vs Player differences:
Issues and evidence paths:
Integrator decision and date:
```

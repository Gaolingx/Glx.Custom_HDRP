# N0 Report

Status: `N0-prep/probe PASS`; official signed development `N0 SL-diagnostic` API checks `PASS` in Editor and StandaloneWindows64 Player on driver `595.97`; complete N0 `PASS` for the owner-authorized local development scope. No RR evaluation was performed; production App ID authorization remains separate and unresolved.

## Scope

The SDK-independent Unity render-event and D3D12 probe was run separately in the Unity Editor and StandaloneWindows64 Development Player. It validates plugin-event delivery, renderer/device/queue/recording-command-list availability, probe-owned buffer copy/readback, frame-fence polling, and source-resource state restoration. It does not include Streamline headers, linkage, DLLs, initialization, support queries, or RR evaluation.

## Frozen probe inputs

- Unity: `2022.3.62f1` (`4af31df58517`)
- Project: `E:\GitHub\Glx.Custom_HDRP\Custom_HDRP`
- OS: `10.0.20348.5139`
- Target: Windows x64, D3D12
- GPU/driver: NVIDIA GeForce RTX 5060 Ti / `576.80`
- MSVC: `19.44.35228`; Windows SDK: `10.0.26100.0`
- Probe DLL: `E:\DLSSRR-Evidence\Build\N0ProbeD3D12\spike\Release\GlxDLSSRRN0Probe.dll`
- Probe SHA-256: `46a80ff7eac8aa3982f0c7aeac78d178d435131db0c3e004a67806fed93bb730`

## Editor evidence

Command:

```text
D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe -batchmode -force-d3d12 -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform PlayMode -testCategory N0Runtime -assemblyNames "Glx.DLSSRR.PlayModeTests" -testResults "E:\DLSSRR-Evidence\Build\N0ProbeD3D12\N0Runtime-Editor-Final-20261222\Project-PlayMode.xml" -logFile "E:\DLSSRR-Evidence\Build\N0ProbeD3D12\N0Runtime-Editor-Final-20261222\Project-PlayMode.log"
```

Result: `total=2, passed=2, failed=0, skipped=0`.

- `IssuePluginEventAndDataExposesD3D12RecordingState`: PASS
- `D3D12CopyRoundTripsDataAndRestoresProbeResourceState`: PASS
- XML: `E:\DLSSRR-Evidence\Build\N0ProbeD3D12\N0Runtime-Editor-Final-20261222\Project-PlayMode.xml`
- Log: `E:\DLSSRR-Evidence\Build\N0ProbeD3D12\N0Runtime-Editor-Final-20261222\Project-PlayMode.log`
- Log confirms D3D12 and NVIDIA GeForce RTX 5060 Ti.

The earlier combined Editor run is retained as a historical failure because its copy case used `WaitForEndOfFrame` in batchmode. The corrected isolated copy run passed independently; the final combined Editor run above also passed both cases.

## Player evidence

Command:

```text
D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe -batchmode -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform StandaloneWindows64 -testCategory N0Runtime -assemblyNames "Glx.DLSSRR.PlayModeTests" -testSettingsFile "E:\DLSSRR-Evidence\Build\N0ProbeD3D12\Player-D3D12-TestSettings.json" -playerHeartbeatTimeout 600 -testResults "E:\DLSSRR-Evidence\Build\N0ProbeD3D12\N0Runtime-Player-20261222\Project-PlayMode.xml" -logFile "E:\DLSSRR-Evidence\Build\N0ProbeD3D12\N0Runtime-Player-20261222\Project-PlayMode.log"
```

Result: `total=2, passed=2, failed=0, skipped=0`.

- `IssuePluginEventAndDataExposesD3D12RecordingState`: PASS
- `D3D12CopyRoundTripsDataAndRestoresProbeResourceState`: PASS
- XML: `E:\DLSSRR-Evidence\Build\N0ProbeD3D12\N0Runtime-Player-20261222\Project-PlayMode.xml`
- Log: `E:\DLSSRR-Evidence\Build\N0ProbeD3D12\N0Runtime-Player-20261222\Project-PlayMode.log`
- The Player log confirms Direct3D 12, NVIDIA GeForce RTX 5060 Ti, and copies `GlxDLSSRRN0Probe.dll` into the Player test data plugin directory.

## SL-diagnostic evidence

The independent SL-diagnostic harness was built and staged locally without using the product bridge. It does not call `slEvaluateFeature(kFeatureDLSS_RR)`. CMake was also verified in two configurations: the SDK-independent `GlxDLSSRRN0Probe` builds without `STREAMLINE_INCLUDE_DIR`, while the diagnostic target builds only when the explicit Streamline include path is supplied.

Editor command:

```text
D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe -batchmode -force-d3d12 -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform PlayMode -testCategory N0SLDiagnostic -assemblyNames "Glx.DLSSRR.PlayModeTests" -testResults "E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Editor\Project-PlayMode-final.xml" -logFile "E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Editor\Project-PlayMode-final.log"
```

Result: `total=1, passed=0, failed=1, skipped=0`.

- Harness source: `Assets/Plugins/Glx.DLSSRR/Native/spike/N0StreamlineDiagnostic.cpp`; tested DLL SHA-256: `23c427b743f29936d0892844fbe710228000131f0b31817794f29ab7d83fa6bf`
- `state=-1`, `slInit=8`
- `slSetD3DDevice=-1`, requirements/support/version/shutdown remained `-1` because initialization stopped first
- `slEvaluateFeature(kFeatureDLSS_RR)`: NOT CALLED
- Captured loaded path: `sl.interposer.dll` from the project plugin directory; the remaining module path slots were empty
- Unity log records `sl.common.dll` and `sl.dlss_d.dll` as `NOT correctly signed - Streamline will not load unsecured modules`
- XML: `E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Editor\Project-PlayMode-final.xml`
- Log: `E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Editor\Project-PlayMode-final.log`

Player SL-diagnostic with the official signed development candidate: completed as a separate evidence case; no RR evaluation was part of either run.

### Official signed production candidate rerun

- Package: `E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\streamline-sdk-v2.14.16-official.zip`
- Published/downloaded SHA-256: `32041e51db0cab709a271b72a352281b690c2abbd669a827809401a5dd23956b`
- Extracted candidate: `E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Official-2.14.16-Candidate\bin\x64`
- Authenticode: all 16 production x64 DLLs `Valid`; Streamline DLLs signed by NVIDIA, and NGX DLLs signed by NVIDIA
- Relevant hashes: `sl.interposer.dll` `b1d7395aebd7b9722841d64dcf7433680020b6a8e421f851c16d5ba0c2182edf`; `sl.common.dll` `38eea3b4209aafc455636ea372b5933d65fcc13becec6c84d101dcfc4d8648f75`; `sl.dlss_d.dll` `8dff36fd063094eb1f659e8d4dcd52c7423859a9c4a3df3796084c48412d60ac`; `nvngx_dlssd.dll` `b49435ae346f227feafe7bbe937d88277ea0ee7323975ec06488f377fdb46cee`; `NvLowLatencyVk.dll` `2a77dc3e1c724b7eea5755be0ae7423752e79a2459fae72181a9f00e3507e5d6`
- Rerun XML/log: `E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Editor-Official-2.14.16\Project-PlayMode.xml` and `Project-PlayMode.log`; copied Streamline runtime log `sl-official-runtime.log` SHA-256 `df55f645e6508642ac69b2d4c3c50918f8abc4d4745f1d620aa0538d8f252652`
- Result: `total=1, passed=0, failed=1, skipped=0`; `state=2`, `slInit=0`, `slSetD3DDevice=0`, `requirements=0`, `support=32`, `version=0`, `shutdown=0`, `d3d12Supported=1`
- Streamline log confirms `sl.common` and `sl.dlss_d` mapped, then production NGX rejected temporary `applicationId=0`, disabled NGX, and unloaded DLSSD. The captured `sl.dlss_d.dll` path is empty.
- `slEvaluateFeature(kFeatureDLSS_RR)`: NOT CALLED

### Official signed development candidate diagnostics

- Candidate source: official package `bin/x64/development`; Authenticode is `Valid` for every selected DLL.
- Relevant SHA-256: `sl.interposer.dll` `809fd5a595b52daa57288f7ac94843b28f06a7e8e99f3f5dea20cfd5fcec94d5`; `sl.common.dll` `0ebd09bd8fe3ed12b08a40d38554ea7a63ae51d5fdecc4a60b9daf785d9bba4f`; `sl.dlss_d.dll` `4097d001b6e4cc653d7ad95d82a62700b0ccd82e9ff7c0f4e55ee299a8fc2283`; `nvngx_dlssd.dll` `c81bbf920c5cc710ca07b304ba1994ab5f8b003892c8f1d07e411850480f2120`; `NvLowLatencyVk.dll` `2a77dc3e1c724b7eea5755be0ae7423752e79a2459fae72181a9f00e3507e5d6`.
- Editor XML/log: `E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Editor-Official-2.14.16-Development\Project-PlayMode.xml` and `Project-PlayMode.log`; Unity log SHA-256 `4b5ea9766696460bd8ae77832a629e09c5520440e9592c5e4f0d42cbbd84de6e`; XML SHA-256 `bbe425ef2b8f2a6addadbecd9f72e44829de90c3df0107b4eeb1c96dc19d2da3`.
- Player command: `D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe -batchmode -projectPath "E:\GitHub\Glx.Custom_HDRP\Custom_HDRP" -runTests -testPlatform StandaloneWindows64 -testCategory N0SLDiagnostic -assemblyNames "Glx.DLSSRR.PlayModeTests" -testSettingsFile "E:\DLSSRR-Evidence\Build\N0ProbeD3D12\Player-D3D12-TestSettings.json" -playerHeartbeatTimeout 600 -testResults "E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Player-Official-2.14.16-Development\Project-PlayMode.xml" -logFile "E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Player-Official-2.14.16-Development\Project-PlayMode.log"`
- Player XML/log: `E:\DLSSRR-Evidence\Build\N0SLDiagnostic-20261222\Player-Official-2.14.16-Development\Project-PlayMode.xml` SHA-256 `4b4a96d913416428cdf4f45e94a036367a095231cda8452f22e7ee91721f7741`; `Project-PlayMode.log` SHA-256 `3371e738419a36e30fd7bb40ac7cdbbd1b154e7b1cd5c1916b9ea23bee95b215`; `total=1, passed=1, failed=0, skipped=0`; captured module paths point to Unity `PlayerWithTests_Data\Plugins\x86_64` and include interposer, common, DLSSD and NGX RR DLLs. Unity removed the temporary Player data directory after the test, so its native Streamline `sl.log` was not preserved.
- Original-driver Editor/Player results: each `total=1, passed=1, failed=0, skipped=0`; fields `state=2`, `init=0`, `device=0`, `requirements=0`, `support=0`, `version=0`, `shutdown=0`, `d3d12Supported=1`. Those runs used driver `576.80` and remain historical evidence for the old driver-floor failure.
- Updated-driver probe evidence: SDK-independent N0Runtime passed `2/2` in Editor (XML SHA-256 `4b25ad38f480afb23acd809c1864cdc7d6d67cc8cb48ae9d265b2a5bb7f4fccc`) and Player (XML SHA-256 `995bd7871031e7b332849fc85e0818db929d565598067dcd16209e8b07c8e041`).
- Updated-driver signed development SL-diagnostic passed `1/1` in Editor (XML SHA-256 `f6bcf07608cd5318b2641b84bb12c8ec6500e9fee84f6ceff6c6bd8333d64f01`; Unity log SHA-256 `5aee2a1d8d5d70b33ddb94b986968bfaba512311868057600912783528fc80d7`) and Player (XML SHA-256 `016c9355811ab655765a6403be51494d9d3689c79e5761156fb142c447a928cb`; Unity log SHA-256 `097ff59ae7aa2a88ae09205cda01ca83d382c5afa1775ca80494c601d0050a54`). Both report `state=2`, all API result codes `0`, and `d3d12Supported=1`; loaded module paths are in the corresponding XML output.
- The updated Editor Streamline/NGX runtime log is preserved at `E:\DLSSRR-Evidence\Build\N0Driver-20261222\SLDiagnostic\Editor\sl-official-development-runtime.log`, SHA-256 `14dbd70366ddca6b5ca8b0224821684e94e558412223852fdfe6dac70f92c75c`. It records NVIDIA driver `595.97`, loads `sl.common` and `sl.dlss_d` as official development plugins, initializes NGX, and records standalone RR cubin setup; it does not contain the previous `RR2 pipeline disabled` driver-floor message. The run remains no-evaluate: `slEvaluateFeature(kFeatureDLSS_RR)` was NOT CALLED. `support=0` is the successful API result code, not a boolean feature flag; the no-driver-floor log plus successful support call are the available N0 compatibility evidence.

## Decision

The SDK-independent N0-prep/probe layer passes in both Editor and StandaloneWindows64 Development Player. The original local Streamline build failed signature validation; the official signed production candidate loaded core/DLSSD but rejected temporary `applicationId=0`, disabled NGX, and failed support query with result 32. The official signed development candidate passes the no-evaluate diagnostic in both Editor and Player under the owner-confirmed local-development App ID 0 scope. After the owner updated the driver, the current Editor and Player runs report driver `595.97`, all diagnostic API result codes are `0`, and the Editor NGX runtime log no longer reports the RR2 driver-floor disablement; complete N0 is therefore `PASS` for this local development scope. This is not a production authorization and does not include `slEvaluateFeature(kFeatureDLSS_RR)`. N1/W1 may proceed only within the stated staged gate sequence; N2/W2 remain gated by B1.

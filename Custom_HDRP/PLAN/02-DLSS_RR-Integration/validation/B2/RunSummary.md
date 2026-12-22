# W2a — no-evaluate integration runs

2026-12-22, B1 base `d8291e5`, native slice `c4b66c2`. Windows x64 20348, Unity 2022.3.62f1, D3D12, RTX 5060 Ti 595.97, HDRP/Core 14.0.12. External root `R=E:\DLSSRR-Evidence\B2-W2a-01`; paths below are relative to R. Archived XML uses the same relative path in this directory. Unity `.log` and expanded `.command.txt` are next to external XML. Counts are total/passed/failed/skipped. No N0 rerun, no production or RR evaluate.

## N2 offline

MSVC 19.44.35228.0, Windows SDK 10.0.26100.0, Streamline 2.14.16. Visual Studio Community CMake from B1. From repo root:

```powershell
$r='E:\DLSSRR-Evidence\B2-W2a-01'
cmake -S Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native -B "$r/N2" -G 'Visual Studio 17 2022' -A x64 -DGLX_RR_BUILD_N1=ON -DGLX_RR_N2_TESTS=ON -DSTREAMLINE_INCLUDE_DIR=E:/GitHub/Streamline/include
cmake --build "$r/N2" --config RelWithDebInfo
ctest --test-dir "$r/N2" -C RelWithDebInfo --output-on-failure --output-junit "$r/N2Offline.xml"
```

[N2Offline.xml](N2Offline.xml) 1/1/0/0. `N2Build.log`, `exports.log`, 11 exports; DLL SHA-256 `c3cf0d66dddf3f63ad11de75f42cc37935af4e0eec49069f2eb7331bdee9dc23`. Mock resolver, options, size and state checks, rebuild planning. No successful viewport events, callback, real settings comparison, live VRAM or real device verification. `Static01.log` is source-only. `Offline01.log` is Python unittest output (no XML emitted); `B1Replay.log` is historical replay, not W2 evidence.

## Final checks and limitations

- `Test-WPVStatic.ps1` passed (`StaticFinal.log`). `E:\DevEnv\node\node.exe E:\DLSSRR-Evidence\B2-W2a-01\Check.js Roslyn-02` compiled both ENABLE_NVIDIA_MODULE states, exit 0 (`Roslyn-02.log`). V2 replay passed (`V2.log`) using Integration and Run-SR02, where `SR-PlayMode.xml` is a byte-identical local alias for `B1SR.xml`. V3 and V4a rejected missing measured branch data and masks (`Review.log`).
- `Hit/Run-20261222-231620-890/HDRPRuntime-PlayMode.log`: CS0128, repeated test declarations; timed out without XML. Removed duplicate blocks. [Hit02](Hit02/Run-20261222-233319-826/HDRPRuntime-PlayMode.xml) `Run-WPV.ps1 -Suite HDRPRuntime -EvidenceRoot E:\DLSSRR-Evidence\B2-W2a-01\Hit02 -Execute` 49/49/0/0. Temporary full-resolution Performance RTR fixture: min smoothness 0, fade .05, ray length 100, all layers, warmup. `python guide_stats.py Hit02` from R: 283850 positive hits (8.34e-6 to 25.16922), 23350 exact FP32_MAX misses, distance SHA-256 `618b193f454d6f7897cc3600dd639bd10f475c64879503e57bcd013704ceb7c0`. Five dumps finite. Static MV all zero; no moving-scene or per-pixel reference proof. Earlier all-miss capture retained. This does not prove G8 or authorize evaluate.

## Unity

```powershell
$v='Custom_HDRP\PLAN\02-DLSS_RR-Integration\validation'
& "$v\Run-WPV.ps1" -Suite HDRPRuntime,FakeBackend,Classic,ContractsRuntime -EvidenceRoot "$r\Integration" -Execute
python "$r\SyncAll.py"
& "$r\RunSR.ps1" -Run Run-SR02
```

- [Base](Base/Run-20261222-223925-361): ContractsRuntime EditMode 30/30/0/0; HDRPRuntime PlayMode 49/48/1/0, no MainCamera in test scene. Next `Base/Run-20261222-224937-186/HDRPRuntime-PlayMode.log`: CS1503 for nonconstant int mask index; batch wrapper timed out, no XML. Corrected to uint. No lock removed.
- [Integration](Integration/Run-20261222-230723-545): HDRPRuntime PlayMode 49/49/0/0, FakeBackend 3/3/0/0, Classic 1/1/0/0, ContractsRuntime EditMode 30/30/0/0. G2/C3 report is diagnostic-only and refuses production routing. Uncertified candidate does not repin on the next request. Sponza missing-script warning remains. Classic diagnostic uses an existing ray-tracing asset and a temporary Performance RTR volume, restoring quality settings afterwards. Five 640×480 dumps under `WPG_Classic_*`: depth D32 sampled to R32, RG16F MV, R32F distance, B10G11R11 color before transparency, R16F SSS. `python "$r\guide_stats.py" Integration` found no NaN/Inf. MV all zero on static camera; SSS 305 nonzero pixels; distance **307200/307200 FP32_MAX**. Passing readback alone did not establish reflection hits. Not V4a/G8.
- [Run-SR01](Run-SR01) WP-B only and [Run-SR02](Run-SR02) integrated source: `W2SRFallback` and `B1SR` each 1/1/0/0 per run. `SRProject` copied from B1 NVIDIA-enabled variant excluding x86_64 staging; `SyncB.py` then `SyncAll.py` (manifest `SR02Sources.log`). `RunSR.ps1` invokes PlayMode D3D12 `Glx.DLSSRR.PlayModeTests` by category. Observed SR enabled → RR unsupported code 3, SR disabled on two frames → SR restored. Fake support only. SR enabled asset is not the default Low configuration.

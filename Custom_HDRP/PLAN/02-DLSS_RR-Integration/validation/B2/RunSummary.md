# W2a — no-evaluate integration runs

2026-12-22, B1 base `d8291e5`, native slice `c4b66c2`. Windows x64 20348, Unity 2022.3.62f1, D3D12, RTX 5060 Ti 595.97, HDRP/Core 14.0.12. External root `R=E:\DLSSRR-Evidence\B2-W2a-01`; paths below are relative to R. Archived XML uses the same relative path in this directory. Unity `.log` and expanded `.command.txt` are next to external XML. Counts are total/passed/failed/skipped. No N0 rerun, no production or RR evaluate.

## W2a follow-up: Classic Deferred mask readback

External root for this section only: `E:\DLSSRR-Evidence\B2-W2a-02`. Run `Run-WPV.ps1 -Suite HDRPRuntime -Execute -EvidenceRoot <root>\<attempt>` on D3D12. The Sponza scene reports a missing script warning; no content certification inferred.

- [Deferred01](Deferred01/Run-20261222-234201-120/HDRPRuntime-PlayMode.xml) 49/49: same-frame GBuffer unpack and stencil mask. Poison before unpack, check all three RGBA16F outputs for missed stores, finite channels, defaults, alpha and unit normals.
- [Mask01](Mask01/Run-20261222-234526-784/HDRPRuntime-PlayMode.xml) 48/49: R8 UInt async readback unsupported. Switched diagnostic MRT to R32 UInt with checked byte conversion.
- [Mask02](Mask02/Run-20261222-234633-061/HDRPRuntime-PlayMode.xml) 48/49: missing snapshot, hit and SSS readbacks despite scheduling. Core 14 tracks the last write for imported-resource side effects; prevent culling of passes with mask readback.
- [Mask03](Mask03/Run-20261222-234737-293/HDRPRuntime-PlayMode.xml) 49/49: `G8ClassicGuideCapture`, 640x480, frame 1307. `python Test-WPVEvidence.py E:/DLSSRR-Evidence/B2-W2a-02/Mask03/Run-20261222-234737-293 --gate V4a` passed for the external Classic index and C-RT-03..10 dumps only. D32 sampled as R32 without linearization; depth and MV share one draw (remove sentinel bit for depth). Depth/MV/snapshot 307200 each; 2255 ForceNoMotion cube pixels mapped to exact zero. Shared Deferred mask 301578 applicable / 5622 defaults, matching the resolved depth > 0 split pixel-for-pixel. Performance RTR 283817 hits / 23383 misses. SSS stencil 312 applicable, remaining 306888 exact zero. No NaN/Inf. This does not test Forward/other content, RTSSS, production readiness, V4b or RR evaluation.

## Forward Opaque diagnostic — 2026-12-23

External `E:\DLSSRR-Evidence\B2-W2a-02`. [Forward01](Forward01/Forward.xml) 0/1: Lit-only ZTest Equal pass wrote 262595 surfaces; 38983 more opaque pixels had depth but only default guides. ClassicSponza material asset inventory includes 32 Lit and 6 LayeredLit references (not a visible renderer inventory). Added the shared pass using LayeredLitData and its own cull mode. [Forward02](Forward02/Run-20261223-010738-057/HDRPRuntime-PlayMode.xml) HDRPRuntime 59/59; cloned ForwardOnly asset for G8ForwardGuideCapture, original Deferred asset for G8ClassicGuideCapture. Forward01 and Forward02 Forward resolved depth dumps byte-identical; mask transitions 3→3: 262595, 2→3: 38983, 2→2: 5622. Both Forward02 views had zero depth disagreements, 301578 surfaces, 5622 defaults, 2255 forced zero vectors, 312 SSS pixels and 283817 RTR hits. `python Test-WPVEvidence.py E:/DLSSRR-Evidence/B2-W2a-02/Forward02/Run-20261223-010738-057 --gate V4a` passed on Forward frame 1456. No Decal sampling, StackLit, mixed ForwardOnly coverage, release variant count, production readiness or RR activation demonstrated. Depth comparison applies only to this fixture.

## Object motion and scattering — 2026-12-23

[Motion01](Motion01/Run-20261223-011019-090/HDRPRuntime-PlayMode.xml) 59/61: incorrect vertical reference and duplicate shadow light on the next scene. Use non-jittered GPU projection of the moving face and execute nested assertions within scene cleanup. No production MV change.

[Motion02](Motion02/Run-20261223-011129-182/HDRPRuntime-PlayMode.xml) D3D12 61/61. `python Test-WPVEvidence.py E:/DLSSRR-Evidence/B2-W2a-02/Motion02/Run-20261223-011129-182 --gate ClassicGuides` passed four XML-bound captures (31 raw guides), 640x480 each. Frames 1442 Deferred, 1450 Forward, 1459 moving object without SSS, 1468 RTSSS. Surface/depth mismatches 0, ForceNoMotion 2255 per capture. Object center 8x8 expected (0.06253146,-0.03126571), max error 3.145635e-5 (<0.0002); no SSS producer, raw or mask. RTSSS 312 applicable, 300 nonzero, exact zero elsewhere. Offline tests 5/5. No device removal or duplicate light error in Motion02 log; missing script warning persists. Classic diagnostics only, not production V4a.

## Camera translation — 2026-12-23

[Camera01](Camera01/Run-20261223-012438-156/HDRPRuntime-PlayMode.xml) 61/62. Static Camera-mode cube, camera translated parallel to the image plane. At y=240, x=120,320,480 device depth varied (.01605, .50010, .06020) but MV.x was .00003749 throughout. Center 8x8 max error .06249404. CameraMotionVectors.shader reads _CameraDepthTexture, not the stencil attachment. Bound current pyramid mip 0 via a draw-local property block and declared the RenderGraph read for non-MSAA cameras. No Guide encoding or threshold change.

[Camera02](Camera02/Run-20261223-012601-757/) HDRPRuntime 62/62, FakeBackend 3/3, Classic 1/1. Camera01 frame 1375 and Camera02 frame 1471 depth dumps byte-identical. MV.x now .002043, .0625, .007557 respectively. Center reference (.06253153,-.03126597), max error 3.15308571e-5; 2386 ForceNoMotion pixels zero. Jitter zero; not RR jitter validation. MSAA unchanged and untested. From validation run `python Test-WPVEvidence.py E:/DLSSRR-Evidence/B2-W2a-02/Camera02/Run-20261223-012601-757 --gate ClassicGuides` (five required captures, supersedes four-case Motion02 reviewer) and repeat with `--gate V3`; both passed. No SR run in Camera02.

## Classic TAA jitter — 2026-12-23

Jitter01/Run-20261223-012904-088 failed compilation (CS0136 in RRGuideTests; stopped wrapper, no test result). [Jitter02](Jitter02/Run-20261223-013235-876/HDRPRuntime-PlayMode.xml) D3D12 HDRPRuntime 64/64. `python Test-WPVEvidence.py E:/DLSSRR-Evidence/B2-W2a-02/Jitter02/Run-20261223-013235-876 --gate ClassicGuides` passed seven captures (55 raw guides), superseding the five-case reviewer. `python Test-WPVOffline.py -v` 6/6.

Manual persistent camera, 640x480. Frames 1454→1455 translation and 1463→1464 static: (-.25,.166666687)→(.25,-.3888889) pixels. Recomputed each non-sentinel MV from device depth z: translation (.0625,-.03125) × .6 × (z/.3 + (1-z)/1000), static zero. Sentinel pixels independently required exact zero. Maximum component errors 3.137495e-5 and 0 (<.0002). No RR activation, SDK jitter sign, overlay, rotation or reset validation.

## G7 Classic previews — 2026-12-23

Scope follows [DESIGN §7.3](../../docs/DESIGN.md): no independent TransparencyLayer/Opacity, DOF Guide, Alpha/ScalingOutputAlpha, ResponsivityMask or SpecularMotionVectors preview or tag in this diagnostic. BeforeTransparency and Distance are not evidence of transparent separation, alpha upscaling, DOF ordering or specular motion.

[Preview01](Preview01/Run-20261223-013608-026/HDRPRuntime-PlayMode.xml) 65/65 and seven ClassicGuides captures passed, but PNG inspection showed inverted images. Removed redundant row reversal. [Preview02](Preview02/Run-20261223-013745-771/HDRPRuntime-PlayMode.xml) 65/65 includes lower-left depth landmark, ten 640x480 PNG round trips, static Motion and Jitter pixel checks, Off and omitted SSS rejection. External `E:/DLSSRR-Evidence/B2-W2a-02/Preview02/Run-20261223-013745-771/Channels.png`. Separate camera draws, not same-frame numeric evidence.

Attach RRGuideDebug only to a diagnostic camera in an Editor or Development-only scene. Assign RRGuideCapture.shader and RRGuideUnpack.compute, select a non-Off channel, cycle with the channel button, Capture then Save PNG (persistentDataPath). Capture forces a camera render and waits for readbacks; do not profile or compare temporal sequences during capture. RGB diffuse/specular clamped, normal remapped, roughness linear, distance log2(1+t)/7 with magenta misses, pre-transparent RGB c/(1+c), SSS negative red/positive green ×8, motion RG .5+8mv, depth sqrt(device Z), jitter RG .5+pixel offset. Player stripping and interactive controls unverified; no component added to project scenes.

### G7 Development Player — standalone Classic diagnostic

External `E:/DLSSRR-Evidence/B2-W2a-02/G7Player`, isolated copy with 55 source hashes verified, no DLL in Assets. `python Run.py Build01`: Win64 Development StrictMode build succeeded, GUID `2caa0e1f892c48bc862a3cec350c6f66`, Player exit 12. RTX 5060 Ti D3D12 reported RT support but Guide.log:52 warned that RT resources were not included. Distance unavailable at frame 8, nine PNGs, Off and omitted SSS rejected. Sponza asset present in Low quality; saved global RT resource reference null. Preserved Build01 script and configuration outside repository. BuildPipeline/Player diagnostic, no NUnit XML.

`python Run.py Build02`: external G7Build explicitly serialized the HDRP package HDRenderPipelineRayTracingResources asset into the copy's global settings before BuildPlayer. G7RT reported empty previous reference. Editor and Player exit 0, matching GUID `63ed56d451b04511bc4e993105beb700`. D3D12 RTX 5060 Ti frames 4–13, ten 640×480 RGBA PNGs checked, Off and omitted Scattering rejected. Distance 21439 magenta pixels, Motion RG 127/127, Jitter RG 191/28. `Build02/Channels.png`, commands, exit codes and logs external. Missing ScreenshotCameras script warning persists; missing RT resource warning gone. Package includes SR nvngx_dlss.dll and managed Contracts/Runtime, no sl.* DLL, nvngx_dlssd or native RR bridge found. No release stripping, interactive UI, V8 or RR proof. Original settings hashes unchanged.

## Mixed ForwardOnly negative control — 2026-12-23

`Run-WPV.ps1 -Suite HDRPRuntime,FakeBackend,Classic -Execute -EvidenceRoot E:/DLSSRR-Evidence/B2-W2a-02/Mixed03` (change attempt suffix for earlier runs). [Mixed01](Mixed01/Run-20261223-020125-362/HDRPRuntime-PlayMode.xml) 65/66: FindPass returned -1 before warmup. Explicit package Unlit and post-warmup LightMode inspection confirmed ForwardOnly without GBuffer. [Mixed02](Mixed02/Run-20261223-020225-743/HDRPRuntime-PlayMode.xml) 65/66: frame 1518 all 2255 near ForceNoMotion Unlit pixels marked Deferred with background values.

[Mixed03 HDRP](Mixed03/Run-20261223-020407-312/HDRPRuntime-PlayMode.xml) 66/66. Pre-lighting unpack retained; resolve against stencil after ForwardOpaque. G8MixedUnlitRejected frame 1505: same depth bytes and MV mask as Mixed02, Albedo.mask 3→2 exactly on 2255 sentinels; 299323 applicable and 5622 other defaults unchanged. Each of the three RGBA16F dumps differed only on those 2255 pixels. G2 explicitly rejects the simulated Unlit declaration. No Unlit producer or automatic inventory implied. ClassicGuides replay passed the seven positive captures separately. G7 Build02 predates this change.

[Mixed03 FakeBackend](Mixed03/Run-20261223-020407-312/FakeBackend-PlayMode.xml) **FAILED 2/3**, process exit -1073741819. ViewportLifecycleAcrossRequestChanges, FakeBackend-PlayMode.log:522/542/554 fence returned UINT64_MAX, CreateCommandAllocator 0x887A0005, removal reason 0x887A0006. System Display 4101 at 02:05:02. Trigger unknown, no TDR change. Classic not started; V3 not passed in this run.

### Device isolation and Mixed04

External root `E:/DLSSRR-Evidence/B2-W2a-02`. Mixed03 FakeBackend logged the fence error between simulated Create and Allocate, not an actual plugin event. The preceding camera test issued real renders. Log lines 554–566 report no local/non-local memory exhaustion. No causal attribution. Isolate01 used separate Unity PlayMode processes with `-force-d3d12 -force-d3d12-debug -testFilter` and exact test names from the failed batch (commands next to logs). [Mock](Isolate01/Mock.xml) 2/2 and [Camera](Isolate01/Camera.xml) 1/1 before cleanup changes. Debug flag requested, layer activation not independently verified.

[Mixed04](Mixed04/Run-20261223-020753-524/) `Run-WPV.ps1 -Suite HDRPRuntime,FakeBackend,Classic,ContractsRuntime -Execute -EvidenceRoot E:/DLSSRR-Evidence/B2-W2a-02/Mixed04`: 66/66, 3/3, 1/1, 32/32 respectively, exit 0, no skipped tests. Camera fixture now deactivates roots and awaits scene unload; FakeBackend log line 501 confirms unload before mock step 1 at 520. This is not a GPU fence. No further System 4101/153 events observed through review. New runner log guard rejected the historical Mixed03 failure at line 522. Root cause remains open.

`python Test-WPVEvidence.py E:/DLSSRR-Evidence/B2-W2a-02/Mixed04/Run-20261223-020753-524 --gate ClassicGuides` and `--gate V3` passed. Eight captures including mandatory Unlit rejection supersede the seven-case reviewer. `python Test-WPVOffline.py -v` 7/7. No SR test or RR submission in this batch.

## RTGI direction sampling — 2026-12-23

External root `E:/DLSSRR-Evidence/B2-W2a-02`. [Period01](Period01/RTGI.xml) D3D12 PlayMode `-testFilter UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.RTGIDirectionPeriodProbe` 1/1 measured the old periodic output before adding rejection assertions. [Period02](Period02/Run-20261223-021315-871/) `Run-WPV.ps1 -Suite HDRPRuntime,FakeBackend -Execute -EvidenceRoot E:/DLSSRR-Evidence/B2-W2a-02/Period02`: 67/67 and 3/3, exit 0, V3 and ClassicGuides replay passed. Each external XML directory contains 33 `B7_RTGI_<frame>.raw` files. [B7a measurements and limitations](WP-B/B7-Sampling.md). No actual RR submission or full noise acceptance.

## SR switch regression — 2026-12-23

Isolated copy of the previous NVIDIA-enabled variant at `E:/DLSSRR-Evidence/B2-W2a-02/SR03/Project`. [SR03](SR03/Run-20261223-024811-155/SRFallback-PlayMode.xml) failed: disabling the camera triggered primary-camera rejection -1 rather than fake support code 3. Restored enabled camera and checked Camera.main every step. Unity discarded orphan DLL metadata in the copy; source comparison stopped before launch and was repeated excluding x86_64 staging. `SR03/SR04Verified.sha256` covers 3120 matching HDRP/plugin sources, metadata and runner; no DLL under the copy's Assets. No project settings copied from the working tree.

In that copy, `Run-WPV.ps1 -Suite SRFallback,SR -EvidenceRoot E:/DLSSRR-Evidence/B2-W2a-02/SR04Results -Execute`: [SR04 switch](SR04/Run-20261223-025024-673/SRFallback-PlayMode.xml) and [SR](SR04/Run-20261223-025024-673/SR-PlayMode.xml) each 1/1 exit 0. Five observations 1393–1397: SR context present, two unsupported RR requests (3) with camera SR permissions still on but SR disabled, explicit Classic at full size (Off plus camera DRS/DLSS disabled), SR context present. No candidate, RR activation or fake viewport/frame attempts. Not a service-only Off test or C4. Separate SR case retained the same context for three renders; last input 320×240 output 640×480. Existing missing script warning persists. V2 and SRFallback replay with Fence02 and `--sr-run` pointing at SR04 passed; offline 8/8. `E:/DevEnv/node/node.exe E:/DLSSRR-Evidence/B2-W2a-01/Check.js Roslyn-Fence02` compiled HDRP off/on with 0/1 ENABLE_NVIDIA_MODULE defines and 0/1 module references, both exit 0.

## Area shadow warmup and device failure detection — 2026-12-23

[Paired sampling](WP-B/B7-Sampling.md) Period03/05 used the Period01 test filter with both direction buffers. Period04 failed before that test, during AreaShadow Classic; no DRED breadcrumbs found in the Unity log. [Fence01](Fence01/Run-20261223-023743-535/HDRPRuntime-PlayMode.xml) 56/67: `SystemInfo.supportsGraphicsFence` false in ten branch tests and one stale BND source assertion. Updated the assertion to check both classic and noisy paths including GGX retries. Replaced the attempted fence with an AreaShadow warmup texture readback, separate from the three measured frames. This is not a queue fence or Native lifecycle proof.

`Run-WPV.ps1 -Suite HDRPRuntime,FakeBackend,Classic,ContractsRuntime -EvidenceRoot E:/DLSSRR-Evidence/B2-W2a-02/Fence02 -Execute` → [Fence02](Fence02/Run-20261223-023915-266/) 67/67 + 3/3 + 1/1 + 32/32; all exits 0. External HDRPRuntime log lines 463–654: warmup submitted 1333, callback observed 1341, measured frames 1342–1344 one dispatch and readback each. No newer 4101/153 observed than 02:25:55. V1 static, offline 7/7, V3 and ClassicGuides passed; Measure-B7Pair reproduced Period05 metrics. No fresh SR evidence here. The runner checks logs during the process and before XML parsing; replay rejected Inventory01:442 (unprefixed descriptor heap error), Mixed03:522 and Period04:836, accepted Period05. It reports the editor PID without killing it; check process ownership before another run. No root cause or stability sign-off.

## W2a follow-up: V3 partial

[Branch01](Branch01/Run-20261222-235115-496/HDRPRuntime-PlayMode.xml), external `E:\DLSSRR-Evidence\B2-W2a-02\Branch01\Run-20261222-235115-496`, HDRPRuntime D3D12 PlayMode 52/52. Editor-only camera-scoped raw branch selection, not an RR activation or preflight override. RTGI frames 1392–1394, opaque Performance RTR 1405–1407, SSGI 1417–1419. Each Classic → noisy → Classic sequence recorded 40×30 → 80×60 → 40×30 dispatch groups, one completed GPU readback per measured draw of the camera (direction generation for RTGI/RTR, reprojection for SSGI), and 1 → 0 → 1 entries into each effect's denoise and upscale methods. These are method calls, not individual filter kernel counts. No claim of noise independence or removal of SSGI history inputs. RTAO, RTSSS and shadows were not measured in Branch01.

[Branch02 HDRP](Branch02/Run-20261222-235435-310/HDRPRuntime-PlayMode.xml) 56/56 and [FakeBackend](Branch02/Run-20261222-235435-310/FakeBackend-PlayMode.xml) 3/3 under `E:\DLSSRR-Evidence\B2-W2a-02\Branch02\Run-20261222-235435-310`. Reproduce review from validation: `python Test-WPVEvidence.py B2/Branch02/Run-20261222-235435-310 --gate V3`. PASS, seven Editor branch sequences (21 successful readbacks), no RR activation. In addition to the three compute paths, RTAO, RTSSS and directional/point soft shadows dispatched 640×480 rays at all three phases, denoise entries 1 → 0 → 1. These four paths have no separate upscaler. RTSSS readback follows deferred lighting. Review uses XML output rather than a self-reported JSON summary; `python Test-WPVOffline.py -v` 3/3. Area shadows, history quality and RR-active integration remain outside this evidence.

[Branch03 HDRP](Branch03/Run-20261222-235830-696/HDRPRuntime-PlayMode.xml) 58/58 and [FakeBackend](Branch03/Run-20261222-235830-696/FakeBackend-PlayMode.xml) 3/3, same external root and relative paths. Use `python Test-WPVEvidence.py B2/Branch03/Run-20261222-235830-696 --gate V3` for the current reviewer; Branch02 predates mandatory spot coverage. Spot frames 1507–1509: 640×480, one readback per phase, denoise 1 → 0 → 1. Separate area fixture frames 1422–1424: manually toggling filter on/off/on produced shadow history updates 1/0/1, unfiltered resolves 0/1/0 and finite RG. Area dispatch count measures output checkpoints, not all kernels. Does not prove RR routing, history validity on restoration or lighting contribution.

## 2026-12-23 — content inventory and Native offline

External root `E:\DLSSRR-Evidence\B2-W2a-02`. [Inventory01 EditMode](Inventory01/Run-20261223-004001-887/ContractsRuntime-EditMode.xml) 32/32 including camera binding, invalid profiles and dynamic declarations. Registration alone cannot certify content. The owner must supply an independent inventory and invalidate before untracked changes; no automatic discovery inferred.

Inventory01 HDRPRuntime **FAILED without XML**. `Inventory01/Run-20261223-004001-887/HDRPRuntime-PlayMode.log:442–475`: first Sponza load, RRBranchTests.Measure manual render, Submit, CreateDescriptorHeap failed 0x887A0005 then SIGSEGV in D3D12RayTracingState::SetDescriptorHeaps. Windows System events nvlddmkm 153 at 00:40:40/42 and Display 4101 at 00:40:41. Driver 595.97. Device removal confirmed; triggering workload not isolated. No branch identity in crash log. No FakeBackend/Classic results for this attempt. Branch03 is earlier evidence, not a successful rerun.

[Area01](Area01/Area.xml) isolated area toggle passed 1/1 with automatic camera rendering disabled and explicit warmup/submit logging. [Inventory02](Inventory02/Run-20261223-005915-959/HDRPRuntime-PlayMode.xml) 57/58: SSGI first Classic phase had zero dispatches. HDRP drops disabled camera history unless persistent (HDCamera.cs:1194), while SSGI requires a valid previous pyramid. Set hasPersistentHistory on the temporary manual test camera only. This preserves the original assertions and does not remove production SSGI history dependence.

[Inventory03](Inventory03/Run-20261223-010025-166/) D3D12 HDRPRuntime 58/58, FakeBackend 3/3, Classic 1/1. V3 reviewer passed for eight branches plus separate area diagnostic. No further Display 4101 or nvlddmkm 153 events during the isolated and follow-up tests. Inventory01 device loss was not reproduced; root cause remains open. No TDR setting changes.

[Native03 CTest](Native03/Offline.xml) 2/2 N2Offline and N3Offline (mock). N2 build procedure below with `-DGLX_RR_N3_TESTS=ON` added, separate Native03 directory. 14 exports in `Native03/exports.log`. Checked synthetic resource snapshots, mock command order, restore and fallback failures; no live device state restoration, ticket issuance, allocation or RR evaluation.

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

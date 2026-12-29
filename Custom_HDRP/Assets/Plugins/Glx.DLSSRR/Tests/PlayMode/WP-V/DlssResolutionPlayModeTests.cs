using System;
using System.Collections;
using System.Linq;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.TestTools;

namespace Glx.DLSSRR.Tests.PlayMode.WPV
{
    public sealed class DlssResolutionPlayModeTests
    {
        const string RrCustomDetail =
            "output=2560x1440 scale=0.49 input=1254x706 optimal=1280x720 allowed=1280x720..2560x1440";
        const string SrCustomDetail =
            "output=1920x1080 scale=0.49 input=940x530 optimal=1280x720 allowed=1280x720..1920x1080";

        sealed class FakeSrGraphBackend : ISrBackend, ISrExecutionBackend, ISrResourceLeaseBackend, ISrViewportBackend
        {
            public int Queries;
            public SrQuality LastQuality;
            public uint LastOutputWidth, LastOutputHeight;

            public SrCapabilitySnapshot Capability { get; } =
                new SrCapabilitySnapshot(true, SrAvailability.Available, SrHostScope.IsolatedHDRP, 1, 2, 2, 14, 16, SrApiResult.Ok);

            public SrOptimalSize GetOptimalSettings(in SrSettings settings)
            {
                ++Queries;
                LastQuality = settings.Quality;
                LastOutputWidth = settings.Width;
                LastOutputHeight = settings.Height;
                uint width, height, minWidth, minHeight;
                switch (settings.Quality)
                {
                    case SrQuality.UltraPerformance:
                        width = 640; height = 360; minWidth = 640; minHeight = 360; break;
                    case SrQuality.Performance:
                    case SrQuality.Quality:
                        width = 1280; height = 720; minWidth = 1280; minHeight = 720; break;
                    case SrQuality.Balanced:
                        width = 1114; height = 626; minWidth = 1114; minHeight = 626; break;
                    case SrQuality.DLAA:
                        width = settings.Width; height = settings.Height; minWidth = width; minHeight = height; break;
                    default:
                        return new SrOptimalSize(0, 0, 0, 0, 0, 0, settings.Revision, SrApiResult.InvalidArgument);
                }
                return new SrOptimalSize(width, height, minWidth, minHeight, settings.Width, settings.Height,
                    settings.Revision, SrApiResult.Ok);
            }

            public SrOutcomeSnapshot SubmitFrame(in SrFrameSnapshot frame) =>
                new SrOutcomeSnapshot(true, frame.FrameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Unavailable, 0);

            public bool TryBindResourceLease(in SrLeaseRequest request, in SrResolvedResource resource,
                out SrResourceBinding binding)
            {
                binding = default;
                return false;
            }

            public bool TryRetireResourceLease(ulong leaseId) => false;

            public bool TryGetWritableViewport(int cameraId, uint viewId, ulong frameId, Vector2Int inputExtent,
                in SrSettings settings, out DlssSRHostSubmission host)
            {
                host = null;
                return false;
            }
        }

        static void ApplySettings(HDRenderPipelineAsset asset, bool allowRr, bool allowSr, DlssResolutionMode mode,
            DlssResolutionPreset preset, float scale, ulong profileId = 7, uint profileVersion = 2,
            bool useCustomProfile = true)
        {
            var current = asset.currentPlatformRenderPipelineSettings;
            asset.ApplyRuntimeDynamicResolutionSettings(current.dynamicResolutionSettings,
                allowRr, allowRr && !allowSr, current.dlssRRPreset, mode, preset, scale,
                useCustomProfile, profileId, profileVersion, 1,
                DlssRRRenderableClass.DeferredLit, DlssRRTransparencyPolicy.Unsupported,
                false, false, true);
        }

        [UnityTest, Category("URVAL01")]
        public IEnumerator RrResolutionPresetCustom049RejectRecoverAndInlineProfileLive()
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var oldQualityAsset = QualitySettings.renderPipeline;
            var oldService = DlssRRServiceRegistry.Service;
            Assert.IsInstanceOf<HDRenderPipelineAsset>(GraphicsSettings.currentRenderPipeline);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.supportRayTracing = false;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssResolutionMode = DlssResolutionMode.Preset;
            settings.dlssResolutionPreset = DlssResolutionPreset.Performance;
            settings.dlssResolutionCustomScale = 0.5f;
            settings.dlssRRPreset = DlssRRPreset.F;
            settings.dlssRRUseCustomContentProfile = true;
            settings.dlssRRContentProfileId = 7;
            settings.dlssRRContentProfileVersion = 2;
            settings.dlssRRContentProfileProducerVersion = 1;
            settings.dlssRRContentSupportedClasses = DlssRRRenderableClass.DeferredLit;
            settings.dlssRRContentTransparencyPolicy = DlssRRTransparencyPolicy.Unsupported;
            settings.dlssRRContentSssGuideExpected = false;
            settings.dlssRRContentRtSssGuideExpected = false;
            settings.dlssRRContentSpecularHitDistanceExpected = true;
            var drs = settings.dynamicResolutionSettings;
            drs.enabled = true;
            drs.dynResType = DynamicResolutionType.Software;
            drs.forceResolution = false;
            drs.minPercentage = drs.maxPercentage = 75;
            drs.enableDLSS = false;
            settings.dynamicResolutionSettings = drs;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend
            {
                RenderWidth = 1280, RenderHeight = 720,
                MinRenderWidth = 1280, MinRenderHeight = 720,
                MaxRenderWidth = 2560, MaxRenderHeight = 1440
            };
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            using var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var go = new GameObject("UR-VAL-01 RR camera") { tag = "MainCamera" };
            var camera = go.AddComponent<Camera>();
            var target = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGBHalf);
            try
            {
                Assert.IsNull(Type.GetType("Glx.DLSSRR.Runtime.DlssRRCameraBinding"));
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.targetTexture = target;
                camera.cullingMask = 0;
                var data = go.AddComponent<HDAdditionalCameraData>();
                data.xrRendering = false;
                data.allowDynamicResolution = true;
                data.allowDeepLearningSuperSampling = false;
                Assert.IsFalse(go.GetComponents<Component>().Any(c => c == null));
                Assert.IsFalse(go.GetComponents<Component>().Any(c => c.GetType().Name.Contains("DlssRRCameraBinding")));
                QualitySettings.renderPipeline = asset;
                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                Assert.AreSame(camera, Camera.main);
                camera.Render();
                var pipeline = RenderPipelineManager.currentPipeline;
                Assert.IsInstanceOf<HDRenderPipeline>(pipeline);

                bool Candidate(HDCamera hd) =>
                    (bool)typeof(HDCamera).GetProperty("RRRequestedCandidate",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(hd);

                // ① 2560x1440 Preset Performance enters RR with SDK optimal 1280x720.
                camera.Render();
                var hd = HDCamera.GetOrCreate(camera);
                var snapshot = service.GetCameraSnapshot(camera.GetInstanceID());
                Debug.Log($"[UR-VAL-01] rr preset performance: candidate={Candidate(hd)} " +
                    $"input={hd.actualWidth}x{hd.actualHeight} requested={snapshot.RequestedMode} reason={snapshot.FailureReason}");
                Assert.IsTrue(Candidate(hd));
                Assert.AreEqual(new Vector2Int(1280, 720), new Vector2Int(hd.actualWidth, hd.actualHeight));
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, snapshot.RequestedMode);
                Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts);

                // ⑦ No binding component: inline pipeline profile is pushed to the RR service.
                Assert.IsTrue(service.HasCustomContentProfile);
                Assert.AreEqual(7UL, service.PipelineContentProfile.ProfileId);
                Assert.AreEqual(2u, service.PipelineContentProfile.Version);
                Assert.AreEqual(DlssRRRenderableClass.DeferredLit, service.PipelineContentProfile.SupportedClasses);
                Assert.IsTrue(service.PipelineContentProfile.SpecularHitDistanceExpected);

                // ② Custom 0.49 rejected, session stays alive and camera falls back to Classic.
                ApplySettings(asset, true, false, DlssResolutionMode.CustomScale, DlssResolutionPreset.Performance, 0.49f);
                camera.Render();
                hd = HDCamera.GetOrCreate(camera);
                snapshot = service.GetCameraSnapshot(camera.GetInstanceID());
                Debug.Log($"[UR-VAL-01] rr custom 0.49 reject: candidate={Candidate(hd)} " +
                    $"input={hd.actualWidth}x{hd.actualHeight} availability={snapshot.Availability} " +
                    $"code={snapshot.FailureCode} detail={snapshot.FailureReason}");
                Assert.IsFalse(Candidate(hd));
                Assert.AreEqual(new Vector2Int(1920, 1080), new Vector2Int(hd.actualWidth, hd.actualHeight));
                Assert.AreEqual(DlssRRAvailability.Unsupported, snapshot.Availability);
                Assert.AreEqual(-1, snapshot.FailureCode);
                Assert.AreEqual(RrCustomDetail, snapshot.FailureReason);
                Assert.AreSame(service, DlssRRServiceRegistry.Service);
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome);
                Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts);

                // ③ Same session switches to 0.5 and recovers on the next frame.
                ApplySettings(asset, true, false, DlssResolutionMode.CustomScale, DlssResolutionPreset.Performance, 0.5f);
                camera.Render();
                hd = HDCamera.GetOrCreate(camera);
                snapshot = service.GetCameraSnapshot(camera.GetInstanceID());
                Debug.Log($"[UR-VAL-01] rr custom 0.5 recover: candidate={Candidate(hd)} " +
                    $"input={hd.actualWidth}x{hd.actualHeight} reason={snapshot.FailureReason}");
                Assert.IsTrue(Candidate(hd));
                Assert.AreEqual(new Vector2Int(1280, 720), new Vector2Int(hd.actualWidth, hd.actualHeight));
                Assert.IsFalse(snapshot.FailureReason.Contains("scale="), snapshot.FailureReason);
                Assert.AreSame(service, DlssRRServiceRegistry.Service);

                // ⑧ Play Mode profile/settings change applies on the next frame without a pipeline rebuild.
                ApplySettings(asset, true, false, DlssResolutionMode.Preset, DlssResolutionPreset.Quality, 0.5f,
                    profileId: 8, profileVersion: 3);
                camera.Render();
                hd = HDCamera.GetOrCreate(camera);
                snapshot = service.GetCameraSnapshot(camera.GetInstanceID());
                Assert.AreSame(pipeline, RenderPipelineManager.currentPipeline);
                Assert.IsTrue(Candidate(hd));
                Assert.AreEqual(new Vector2Int(1280, 720), new Vector2Int(hd.actualWidth, hd.actualHeight));
                Assert.IsFalse(snapshot.FailureReason.Contains("scale="), snapshot.FailureReason);
                Assert.IsTrue(service.HasCustomContentProfile);
                Assert.AreEqual(8UL, service.PipelineContentProfile.ProfileId);
                Assert.AreEqual(3u, service.PipelineContentProfile.Version);
            }
            finally
            {
                service.Dispose();
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                QualitySettings.renderPipeline = oldQualityAsset;
                camera.targetTexture = null;
                UnityEngine.Object.Destroy(go);
                UnityEngine.Object.Destroy(target);
                UnityEngine.Object.Destroy(asset);
            }
            yield return null;
        }

        static void ConfigureSrCamera(Camera camera, HDAdditionalCameraData data)
        {
            data.xrRendering = false;
            data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
            data.allowDynamicResolution = true;
            data.allowDeepLearningSuperSampling = true;
            data.customRenderingSettings = true;
            foreach (var field in new[]
                     {
                         FrameSettingsField.MotionVectors, FrameSettingsField.Postprocess, FrameSettingsField.Antialiasing
                     })
            {
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                data.renderingPathCustomFrameSettings.SetEnabled(field, field == FrameSettingsField.MotionVectors);
            }
        }

        [UnityTest, Category("URVAL01")]
        public IEnumerator SrPresetThreeXCustom049RejectRecoveryAndRetirementFence()
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            Assert.IsNull(DlssSRServiceRegistry.Service);
            var oldQualityAsset = QualitySettings.renderPipeline;
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.supportRayTracing = false;
            settings.supportMotionVectors = true;
            settings.allowDLSSRayReconstruction = false;
            settings.allowDLSSRRPresent = false;
            settings.dlssResolutionMode = DlssResolutionMode.Preset;
            settings.dlssResolutionPreset = DlssResolutionPreset.UltraPerformance;
            var drs = settings.dynamicResolutionSettings;
            drs.enabled = true;
            drs.enableDLSS = true;
            drs.DLSSInjectionPoint = DynamicResolutionHandler.UpsamplerScheduleType.BeforePost;
            drs.dynResType = DynamicResolutionType.Software;
            drs.forceResolution = false;
            drs.minPercentage = drs.maxPercentage = 75;
            settings.dynamicResolutionSettings = drs;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeSrGraphBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            var go = new GameObject("UR-VAL-01 SR camera") { tag = "MainCamera" };
            var camera = go.AddComponent<Camera>();
            var data = go.AddComponent<HDAdditionalCameraData>();
            var target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            object retireOwner = null;
            try
            {
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.targetTexture = target;
                camera.cullingMask = 0;
                camera.allowDynamicResolution = true;
                ConfigureSrCamera(camera, data);
                QualitySettings.renderPipeline = asset;
                Assert.AreSame(camera, Camera.main);
                camera.Render();
                var pipeline = RenderPipelineManager.currentPipeline;
                Assert.IsInstanceOf<HDRenderPipeline>(pipeline);

                // ④ SR Preset UltraPerformance (3x): SDK optimal 640x360 is the actual input and SR route starts.
                camera.Render();
                var hd = HDCamera.GetOrCreate(camera);
                Debug.Log($"[UR-VAL-01] sr 3x preset: rejection={data.streamlineSRRejection} " +
                    $"active={hd.StreamlineSRActiveRoute} input={hd.actualWidth}x{hd.actualHeight} " +
                    $"planned={data.streamlineSRPlannedInput} quality={backend.LastQuality} queries={backend.Queries}");
                Assert.AreEqual(HDRenderPipeline.StreamlineSRRejection.None, data.streamlineSRRejection);
                Assert.IsTrue(hd.StreamlineSRActiveRoute);
                Assert.AreEqual(data.streamlineSRPlannedInput, new Vector2Int(hd.actualWidth, hd.actualHeight));
                Assert.That(data.streamlineSRPlannedInput.x, Is.InRange(640, 642));
                Assert.That(data.streamlineSRPlannedInput.y, Is.InRange(360, 362));
                Assert.AreEqual(3f, 1920f / data.streamlineSRPlannedInput.x, 0.02f);
                Assert.AreEqual(SrQuality.UltraPerformance, backend.LastQuality);
                Assert.AreEqual(1920u, backend.LastOutputWidth);
                Assert.AreEqual(1080u, backend.LastOutputHeight);
                Assert.IsEmpty(data.streamlineSRRejectionDetailText);

                // ⑤ SR Custom 0.49 at Performance is rejected with the canonical detail.
                ApplySettings(asset, false, true, DlssResolutionMode.CustomScale, DlssResolutionPreset.Performance, 0.49f,
                    useCustomProfile: false);
                camera.Render();
                hd = HDCamera.GetOrCreate(camera);
                Debug.Log($"[UR-VAL-01] sr custom 0.49 reject: rejection={data.streamlineSRRejection} " +
                    $"active={hd.StreamlineSRActiveRoute} input={hd.actualWidth}x{hd.actualHeight} " +
                    $"detail={data.streamlineSRRejectionDetailText}");
                Assert.AreEqual(HDRenderPipeline.StreamlineSRRejection.InputExtentOutOfRange, data.streamlineSRRejection);
                Assert.IsFalse(hd.StreamlineSRActiveRoute);
                Assert.AreEqual(SrCustomDetail, data.streamlineSRRejectionDetailText);
                Assert.AreEqual(new Vector2Int(1440, 810), new Vector2Int(hd.actualWidth, hd.actualHeight));
                Assert.AreEqual(SrQuality.Performance, backend.LastQuality);

                // Custom 0.5 at UltraPerformance uses the pinned Software DRS scale and recovers.
                ApplySettings(asset, false, true, DlssResolutionMode.CustomScale, DlssResolutionPreset.UltraPerformance, 0.5f,
                    useCustomProfile: false);
                camera.Render();
                hd = HDCamera.GetOrCreate(camera);
                Debug.Log($"[UR-VAL-01] sr custom 0.5 recover: rejection={data.streamlineSRRejection} " +
                    $"active={hd.StreamlineSRActiveRoute} input={hd.actualWidth}x{hd.actualHeight} " +
                    $"planned={data.streamlineSRPlannedInput}");
                Assert.AreEqual(HDRenderPipeline.StreamlineSRRejection.None, data.streamlineSRRejection);
                Assert.IsTrue(hd.StreamlineSRActiveRoute);
                Assert.AreEqual(new Vector2Int(960, 540), new Vector2Int(hd.actualWidth, hd.actualHeight));
                Assert.AreEqual(new Vector2Int(960, 540), data.streamlineSRPlannedInput);
                Assert.IsEmpty(data.streamlineSRRejectionDetailText);

                // ⑥ SR waits for the existing retirement fence before entering again.
                var owner = RrHostRetirementFence.Begin();
                Assert.IsNotNull(owner);
                retireOwner = owner;
                camera.Render();
                hd = HDCamera.GetOrCreate(camera);
                Assert.AreEqual(SrTransitionState.DrainingSafe, RrHostRetirementFence.State);
                Assert.AreEqual(HDRenderPipeline.StreamlineSRRejection.RetirementPending, data.streamlineSRRejection);
                Assert.IsFalse(hd.StreamlineSRActiveRoute);
                RrHostRetirementFence.Complete(owner, true);
                retireOwner = null;
                yield return null;
                camera.Render();
                hd = HDCamera.GetOrCreate(camera);
                Debug.Log($"[UR-VAL-01] sr after retirement fence: rejection={data.streamlineSRRejection} " +
                    $"active={hd.StreamlineSRActiveRoute} input={hd.actualWidth}x{hd.actualHeight}");
                Assert.AreEqual(SrTransitionState.Ready, RrHostRetirementFence.State);
                Assert.AreEqual(HDRenderPipeline.StreamlineSRRejection.None, data.streamlineSRRejection);
                Assert.IsTrue(hd.StreamlineSRActiveRoute);
                Assert.AreEqual(new Vector2Int(960, 540), new Vector2Int(hd.actualWidth, hd.actualHeight));
            }
            finally
            {
                if (retireOwner != null)
                {
                    RrHostRetirementFence.Complete(retireOwner, true);
                }
                service.Dispose();
                QualitySettings.renderPipeline = oldQualityAsset;
                camera.targetTexture = null;
                UnityEngine.Object.Destroy(go);
                UnityEngine.Object.Destroy(target);
                UnityEngine.Object.Destroy(asset);
            }
        }
    }
}

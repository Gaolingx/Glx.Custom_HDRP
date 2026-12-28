using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.DLSSRR.Tests.PlayMode.WPC
{
    public sealed class SignedProfileCoverageTests
    {
        const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SignedSponzaProfileReachesOnlyMissingProducersInRealPreflight()
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                Assert.AreSame(camera, Camera.main);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;

                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out var bound, out int profileCode, out _));
                Assert.AreEqual(0, profileCode);
                Assert.AreEqual(1UL, bound.ProfileId);
                Assert.AreEqual(1u, bound.Version);
                Assert.AreEqual(1u, bound.ProducerVersion);
                Assert.AreEqual(0xB1UL, (ulong)bound.SupportedClasses);
                Assert.AreEqual(DlssRRTransparencyPolicy.ColorBeforeTransparency, bound.TransparencyPolicy);
                Assert.IsTrue(bound.SssGuideExpected);
                Assert.IsFalse(bound.RtSssGuideExpected);
                Assert.IsTrue(bound.SpecularHitDistanceExpected);

                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                camera.Render();
                var hd = HDCamera.GetOrCreate(camera);
                bool candidate = (bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd);
                bool active = (bool)typeof(HDCamera).GetMethod("IsDLSSRREnabled", PrivateInstance).Invoke(hd, null);
                var snapshot = service.GetCameraSnapshot(cameraId);
                Debug.Log($"[C-COV-01] camera={camera.name} candidate={candidate} active={active} " +
                    $"availability={snapshot.Availability} outcome={snapshot.LastExecutionOutcome} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                Assert.IsTrue(candidate);
                Assert.IsFalse(active);
                Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
                Assert.AreEqual(DlssRRAvailability.Unsupported, snapshot.Availability);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome);
                Assert.AreEqual(-1, snapshot.FailureCode);
                Assert.AreEqual(
                    "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B",
                    snapshot.FailureReason);
                Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts);
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out _, out _, out _));
            }
            finally
            {
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaDecalProjectorRejectsSignedProfileBeforeProducerGate()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            const string decalRejection =
                "RR coverage rejected: Unsupported RR renderable classes: Decal visible=2B1 unsupported=200 unknown=4294967295 materials=4294967295 required=5F ready=5B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            GameObject decalObject = null;
            Material decalMaterial = null;
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                string RenderReason(string phase)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    Debug.Log($"[C-COV-01 decal] phase={phase} reason={snapshot.FailureReason}");
                    return snapshot.FailureReason;
                }

                Assert.AreEqual(missingProducers, RenderReason("no projector"));

                decalObject = new GameObject("SignedProfileDecalProbe");
                decalObject.transform.position = camera.transform.position + camera.transform.forward * 3f;
                decalObject.transform.rotation = camera.transform.rotation;
                decalMaterial = new Material(Shader.Find("HDRP/Decal")) { enableInstancing = true };
                var projector = decalObject.AddComponent<DecalProjector>();
                projector.material = decalMaterial;
                projector.size = new Vector3(2f, 2f, 4f);
                projector.pivot = new Vector3(0f, 0f, 2f);
                projector.drawDistance = 100f;
                projector.fadeFactor = 1f;
                Assert.IsTrue(projector.isActiveAndEnabled);

                Assert.AreEqual(decalRejection, RenderReason("with projector"));

                UnityEngine.Object.DestroyImmediate(decalObject);
                decalObject = null;
                UnityEngine.Object.DestroyImmediate(decalMaterial);
                decalMaterial = null;
                Assert.AreEqual(missingProducers, RenderReason("projector removed"));
            }
            finally
            {
                if (decalObject != null) UnityEngine.Object.DestroyImmediate(decalObject);
                if (decalMaterial != null) UnityEngine.Object.DestroyImmediate(decalMaterial);
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaCustomPassOverlapRejectsSignedProfileBeforeProducerGate()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            const string customRejection =
                "RR coverage rejected: Unsupported RR renderable classes: Custom visible=4B1 unsupported=400 unknown=4294967295 materials=4294967295 required=DF ready=5B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            GameObject volumeObject = null;
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;
                data.customRenderingSettings = true;
                void Force(FrameSettingsField field, bool value)
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, value);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                Force(FrameSettingsField.CustomPass, true);
                Force(FrameSettingsField.SubsurfaceScattering, true);
                Force(FrameSettingsField.MotionVectors, true);
                Force(FrameSettingsField.Postprocess, true);
                Force(FrameSettingsField.RayTracing, false);
                Force(FrameSettingsField.SSR, false);
                Force(FrameSettingsField.SSGI, false);

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                string RenderReason(string phase)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    Debug.Log($"[C-COV-01 custom pass] phase={phase} reason={snapshot.FailureReason}");
                    return snapshot.FailureReason;
                }

                Assert.AreEqual(missingProducers, RenderReason("no volume"));

                volumeObject = new GameObject("SignedProfileCustomPassProbe");
                var volume = volumeObject.AddComponent<CustomPassVolume>();
                volume.isGlobal = true;
                volume.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
                Assert.IsNotNull(volume.AddPassOfType(typeof(SignedProfileNoOpPass)));

                Assert.AreEqual(customRejection, RenderReason("with executable pass"));

                UnityEngine.Object.DestroyImmediate(volumeObject);
                volumeObject = null;
                Assert.AreEqual(missingProducers, RenderReason("volume removed"));
            }
            finally
            {
                if (volumeObject != null) UnityEngine.Object.DestroyImmediate(volumeObject);
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaDecalProjectorRequiresDecalsFrameSetting()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            const string decalRejection =
                "RR coverage rejected: Unsupported RR renderable classes: Decal visible=2B1 unsupported=200 unknown=4294967295 materials=4294967295 required=5F ready=5B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            GameObject decalObject = null;
            Material decalMaterial = null;
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;
                data.customRenderingSettings = true;
                void Force(FrameSettingsField field, bool value)
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, value);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                Force(FrameSettingsField.CustomPass, false);
                Force(FrameSettingsField.SubsurfaceScattering, true);
                Force(FrameSettingsField.MotionVectors, true);
                Force(FrameSettingsField.Postprocess, true);
                Force(FrameSettingsField.RayTracing, false);
                Force(FrameSettingsField.SSR, false);
                Force(FrameSettingsField.SSGI, false);
                Force(FrameSettingsField.Decals, false);

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                string RenderReason(string phase)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    Debug.Log($"[C-COV-01 decal toggle] phase={phase} reason={snapshot.FailureReason}");
                    return snapshot.FailureReason;
                }

                Assert.AreEqual(missingProducers, RenderReason("no projector, decals off"));

                decalObject = new GameObject("SignedProfileDecalToggleProbe");
                decalObject.transform.position = camera.transform.position + camera.transform.forward * 3f;
                decalObject.transform.rotation = camera.transform.rotation;
                decalMaterial = new Material(Shader.Find("HDRP/Decal")) { enableInstancing = true };
                var projector = decalObject.AddComponent<DecalProjector>();
                projector.material = decalMaterial;
                projector.size = new Vector3(2f, 2f, 4f);
                projector.pivot = new Vector3(0f, 0f, 2f);
                projector.drawDistance = 100f;
                projector.fadeFactor = 1f;
                Assert.IsTrue(projector.isActiveAndEnabled);

                Assert.AreEqual(missingProducers, RenderReason("projector, decals off"));
                Force(FrameSettingsField.Decals, true);
                Assert.AreEqual(decalRejection, RenderReason("projector, decals on"));
                Force(FrameSettingsField.Decals, false);
                Assert.AreEqual(missingProducers, RenderReason("projector, decals off again"));
            }
            finally
            {
                if (decalObject != null) UnityEngine.Object.DestroyImmediate(decalObject);
                if (decalMaterial != null) UnityEngine.Object.DestroyImmediate(decalMaterial);
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaOwnerInvalidationAndRecertificationGateSignedProfile()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    Debug.Log($"[C-COV-01 owner invalidation] phase={phase} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    return snapshot;
                }

                Assert.AreEqual(missingProducers, Render("certified").FailureReason);

                service.InvalidateContent(cameraId);
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out _, out _, out _));
                var invalidated = Render("invalidated before mutation");
                Assert.AreEqual(-1, invalidated.FailureCode);
                Assert.AreEqual(missingProducers, invalidated.FailureReason);

                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                Assert.AreEqual(missingProducers, Render("recertified").FailureReason);
            }
            finally
            {
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaSignedProfilePreflightFailureLatchesUntilExplicitRetry()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase, bool retry, bool expectCandidate)
                {
                    if (retry) service.RequestRetry(cameraId);
                    camera.Render();
                    var hd = HDCamera.GetOrCreate(camera);
                    bool candidate = (bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd);
                    bool active = (bool)typeof(HDCamera).GetMethod("IsDLSSRREnabled", PrivateInstance).Invoke(hd, null);
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 latch] phase={phase} retry={retry} candidate={candidate} active={active} " +
                        $"availability={snapshot.Availability} outcome={snapshot.LastExecutionOutcome} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.AreEqual(expectCandidate, candidate, phase);
                    Assert.IsFalse(active, phase);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                var first = Render("preflight rejected", true, true);
                Assert.AreEqual(DlssRRAvailability.Unsupported, first.Availability);
                Assert.AreEqual(missingProducers, first.FailureReason);

                var latched = Render("next frame without retry", false, false);
                Assert.AreEqual(DlssRRAvailability.Unsupported, latched.Availability);
                Assert.AreEqual(missingProducers, latched.FailureReason);

                var retried = Render("explicit retry", true, true);
                Assert.AreEqual(DlssRRAvailability.Unsupported, retried.Availability);
                Assert.AreEqual(missingProducers, retried.FailureReason);
            }
            finally
            {
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaProfileDriftRevokesCertificationUntilRebind()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            const string driftRejection = "Invalid RR profile identity";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase, int expectCode, string expectReason)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 profile drift] phase={phase} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.AreEqual(expectCode, snapshot.FailureCode, phase);
                    Assert.AreEqual(expectReason, snapshot.FailureReason, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                Render("certified", -1, missingProducers);

                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Sss;
                var drifted = Render("profile mutated without rebind", 3, driftRejection);
                Assert.AreEqual(DlssRRAvailability.Unsupported, drifted.Availability);
                Assert.IsFalse(service.TryGetCoverageProfile(cameraId, out _, out _, out _));
                Render("still drifted", 3, driftRejection);

                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out _, out _, out _));
                Render("rebound", -1, missingProducers);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                Render("recertified", -1, missingProducers);
            }
            finally
            {
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaDynamicRegistrationRequiresKeyedRecertificationAndRejectsUnsupportedClass()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            const string dynamicRejected = "Dynamic renderer/material unregistered, unsupported or missing guides";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            GameObject dynamicObject = null;
            Material dynamicMaterial = null;
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase, int expectCode, string expectReason)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 dynamic] phase={phase} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.AreEqual(expectCode, snapshot.FailureCode, phase);
                    Assert.AreEqual(expectReason, snapshot.FailureReason, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                Render("static-only certified", -1, missingProducers);

                dynamicObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                dynamicObject.name = "SignedProfileDynamicProbe";
                UnityEngine.Object.Destroy(dynamicObject.GetComponent<Collider>());
                dynamicObject.transform.position = camera.transform.position + camera.transform.forward * 2f;
                dynamicMaterial = new Material(Shader.Find("HDRP/Lit"));
                var renderer = dynamicObject.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = dynamicMaterial;
                Assert.IsTrue(renderer.enabled && renderer.gameObject.activeInHierarchy && !renderer.HasPropertyBlock());

                Assert.IsTrue(service.RegisterDynamic(cameraId, 1UL, renderer, 0, DlssRRRenderableClass.DeferredLit, true));
                Assert.IsFalse(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                Render("dynamic slot, static-only certification refused", -1, missingProducers);

                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, new[] { 1UL }));
                Render("keyed recertification", -1, missingProducers);

                service.RemoveDynamic(cameraId, 1UL);
                Render("dynamic removed", -1, missingProducers);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                Render("re-certified static-only", -1, missingProducers);

                Assert.IsTrue(service.RegisterDynamic(cameraId, 2UL, renderer, 0, DlssRRRenderableClass.Custom, true));
                Assert.IsFalse(service.CertifyContent(cameraId, 1, 1, 1, new[] { 2UL }));
                Render("unsupported dynamic class", 3, dynamicRejected);
            }
            finally
            {
                if (dynamicObject != null) UnityEngine.Object.DestroyImmediate(dynamicObject);
                if (dynamicMaterial != null) UnityEngine.Object.DestroyImmediate(dynamicMaterial);
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaSignedProfileRejectsDisabledMotionVectorsAndSssFrameSettings()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            const string motionVectorsDisabled =
                "RR coverage rejected: Motion vectors disabled visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=0";
            const string sssDisabled =
                "RR coverage rejected: Unsupported RR renderable classes: Sss visible=B1 unsupported=80 unknown=0 materials=4294967295 required=4F ready=4B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;
                data.customRenderingSettings = true;
                void Force(FrameSettingsField field, bool value)
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, value);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                Force(FrameSettingsField.CustomPass, false);
                Force(FrameSettingsField.Decals, false);
                Force(FrameSettingsField.SubsurfaceScattering, true);
                Force(FrameSettingsField.MotionVectors, true);
                Force(FrameSettingsField.Postprocess, true);
                Force(FrameSettingsField.RayTracing, false);
                Force(FrameSettingsField.SSR, false);
                Force(FrameSettingsField.SSGI, false);

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase, int expectCode, string expectReason)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var hd = HDCamera.GetOrCreate(camera);
                    bool candidate = (bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd);
                    bool active = (bool)typeof(HDCamera).GetMethod("IsDLSSRREnabled", PrivateInstance).Invoke(hd, null);
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 frame settings] phase={phase} candidate={candidate} active={active} " +
                        $"code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.IsTrue(candidate, phase);
                    Assert.IsFalse(active, phase);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.AreEqual(expectCode, snapshot.FailureCode, phase);
                    Assert.AreEqual(expectReason, snapshot.FailureReason, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                Render("motion vectors and sss enabled", -1, missingProducers);

                Force(FrameSettingsField.MotionVectors, false);
                Render("motion vectors disabled", -1, motionVectorsDisabled);

                Force(FrameSettingsField.MotionVectors, true);
                Force(FrameSettingsField.SubsurfaceScattering, false);
                Render("subsurface scattering disabled", -1, sssDisabled);

                Force(FrameSettingsField.SubsurfaceScattering, true);
                Render("motion vectors and sss re-enabled", -1, missingProducers);
            }
            finally
            {
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaCameraBindingComponentLifecycleRejectsDetachedProfile()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            const string changedBinding = "Missing or changed RR camera binding";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            DlssRRCameraBinding binding = null;
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                binding = camera.GetComponent<DlssRRCameraBinding>();
                Assert.IsNotNull(binding);
                binding.profile = profile;
                binding.Rebind();
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase, int expectCode, string expectReason)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 binding] phase={phase} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.AreEqual(expectCode, snapshot.FailureCode, phase);
                    Assert.AreEqual(expectReason, snapshot.FailureReason, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                Render("component bound and certified", -1, missingProducers);

                binding.profile = null;
                Render("component profile detached", 3, changedBinding);
                Assert.IsFalse(service.TryGetCoverageProfile(cameraId, out _, out _, out _));

                binding.profile = profile;
                Render("component profile restored without rebind", -1, missingProducers);

                binding.Rebind();
                Render("component rebound", -1, missingProducers);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                Render("component rebound and certified", -1, missingProducers);

                binding.enabled = false;
                Render("component disabled", -1,
                    "RR coverage rejected: Missing RR producers: HitDistance visible=F3 unsupported=0 unknown=0 materials=0 required=DF ready=DB");

                binding.enabled = true;
                Render("component re-enabled", -1, missingProducers);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                Render("component re-enabled and certified", -1, missingProducers);
            }
            finally
            {
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaPostProcessDisableAndOptimalPinFailureFailClosed()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            const string postProcessDisabled = "RR requires post-processing.";
            const string pinFailed = "RR optimal dimensions cannot be pinned with software DRS.";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;
                data.customRenderingSettings = true;
                void Force(FrameSettingsField field, bool value)
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, value);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                Force(FrameSettingsField.CustomPass, false);
                Force(FrameSettingsField.Decals, false);
                Force(FrameSettingsField.SubsurfaceScattering, true);
                Force(FrameSettingsField.MotionVectors, true);
                Force(FrameSettingsField.Postprocess, true);
                Force(FrameSettingsField.RayTracing, false);
                Force(FrameSettingsField.SSR, false);
                Force(FrameSettingsField.SSGI, false);

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase, bool expectCandidate, string expectReason)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var hd = HDCamera.GetOrCreate(camera);
                    bool candidate = (bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd);
                    bool active = (bool)typeof(HDCamera).GetMethod("IsDLSSRREnabled", PrivateInstance).Invoke(hd, null);
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 eligible] phase={phase} candidate={candidate} active={active} " +
                        $"availability={snapshot.Availability} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.AreEqual(expectCandidate, candidate, phase);
                    Assert.IsFalse(active, phase);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.AreEqual(expectReason, snapshot.FailureReason, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                Render("eligible baseline", true, missingProducers);

                Force(FrameSettingsField.Postprocess, false);
                var noPost = Render("post-process disabled", true, postProcessDisabled);
                Assert.AreEqual(DlssRRAvailability.Unsupported, noPost.Availability);
                Assert.AreEqual(-1, noPost.FailureCode);

                Force(FrameSettingsField.Postprocess, true);
                Render("post-process re-enabled", true, missingProducers);

                backend.RenderWidth = 100;
                backend.RenderHeight = 100;
                var unpinned = Render("incompatible optimal dimensions", false, pinFailed);
                Assert.AreEqual(DlssRRAvailability.Unsupported, unpinned.Availability);
                Assert.AreEqual(-1, unpinned.FailureCode);

                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                Render("optimal dimensions restored", true, missingProducers);
            }
            finally
            {
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaSceneLifecycleInvalidatesSignedProfileUntilRecertified()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            Scene probeScene = default;
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase, int expectCode, string expectReason)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 scene lifecycle] phase={phase} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.AreEqual(expectCode, snapshot.FailureCode, phase);
                    Assert.AreEqual(expectReason, snapshot.FailureReason, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                Render("certified", -1, missingProducers);

                probeScene = SceneManager.CreateScene("SignedProfileSceneLifecycleProbe");
                SceneManager.SetActiveScene(probeScene);
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out _, out _, out _));
                Render("active scene switched", -1, missingProducers);

                SceneManager.SetActiveScene(scene);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                Render("recertified after active scene restore", -1, missingProducers);

                var unloadProbe = SceneManager.UnloadSceneAsync(probeScene);
                Assert.NotNull(unloadProbe);
                yield return unloadProbe;
                Assert.IsFalse(probeScene.isLoaded);
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out _, out _, out _));
                Render("probe scene unloaded", -1, missingProducers);

                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                Render("recertified after unload", -1, missingProducers);
            }
            finally
            {
                if (probeScene.IsValid() && probeScene.isLoaded) SceneManager.UnloadSceneAsync(probeScene);
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaCustomPassInjectionPointsAndDisabledPassCoverage()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            const string customRejection =
                "RR coverage rejected: Unsupported RR renderable classes: Custom visible=4B1 unsupported=400 unknown=4294967295 materials=4294967295 required=DF ready=5B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            GameObject volumeObject = null;
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;
                data.customRenderingSettings = true;
                void Force(FrameSettingsField field, bool value)
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, value);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                Force(FrameSettingsField.CustomPass, true);
                Force(FrameSettingsField.SubsurfaceScattering, true);
                Force(FrameSettingsField.MotionVectors, true);
                Force(FrameSettingsField.Postprocess, true);
                Force(FrameSettingsField.RayTracing, false);
                Force(FrameSettingsField.SSR, false);
                Force(FrameSettingsField.SSGI, false);

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase, string expectReason)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 custom pass points] phase={phase} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.AreEqual(expectReason, snapshot.FailureReason, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                Render("baseline", missingProducers);

                foreach (var point in new[]
                {
                    CustomPassInjectionPoint.BeforeRendering,
                    CustomPassInjectionPoint.AfterOpaqueAndSky,
                    CustomPassInjectionPoint.AfterPostProcess
                })
                {
                    volumeObject = new GameObject("SignedProfileCustomPassPointProbe");
                    var volume = volumeObject.AddComponent<CustomPassVolume>();
                    volume.isGlobal = true;
                    volume.injectionPoint = point;
                    var pass = volume.AddPassOfType(typeof(SignedProfileNoOpPass));
                    Assert.IsNotNull(pass);
                    Render($"{point} enabled", customRejection);

                    pass.enabled = false;
                    Render($"{point} disabled", missingProducers);

                    pass.enabled = true;
                    Render($"{point} re-enabled", customRejection);

                    UnityEngine.Object.DestroyImmediate(volumeObject);
                    volumeObject = null;
                    Render($"{point} removed", missingProducers);
                }
            }
            finally
            {
                if (volumeObject != null) UnityEngine.Object.DestroyImmediate(volumeObject);
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

#if UNITY_EDITOR
        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaSignedProfileAssetBindsThroughCameraComponent()
        {
            const string assetPath = "Assets/Plugins/Glx.DLSSRR/Config/SponzaCamera1SignedProfile.asset";
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var profile = AssetDatabase.LoadAssetAtPath<DlssRRContentProfile>(assetPath);
            Assert.IsNotNull(profile);
            Assert.IsTrue(profile.certified);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            DlssRRCameraBinding binding = null;
            AsyncOperation unload;
            try
            {
                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                binding = camera.GetComponent<DlssRRCameraBinding>();
                Assert.IsNotNull(binding);
                Assert.AreSame(profile, binding.profile);
                Assert.IsTrue(binding.CertifyContent(Array.Empty<ulong>()));
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out var bound, out int code, out _));
                Assert.AreEqual(0, code);
                Assert.AreEqual(0xB1UL, (ulong)bound.SupportedClasses);
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase, int expectCode, string expectReason)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 profile asset binding] phase={phase} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.AreEqual(expectCode, snapshot.FailureCode, phase);
                    Assert.AreEqual(expectReason, snapshot.FailureReason, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                Render("asset through camera component", -1, missingProducers);

                binding.InvalidateContent();
                Render("asset invalidated", -1, missingProducers);

                Assert.IsTrue(binding.CertifyContent(Array.Empty<ulong>()));
                Render("asset recertified", -1, missingProducers);
            }
            finally
            {
                service.Dispose();
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaProductionDefaultAssetStaysClosedWithCertifiedProfile()
        {
            const string assetPath = "Assets/Plugins/Glx.DLSSRR/Config/SponzaCamera1SignedProfile.asset";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var profile = AssetDatabase.LoadAssetAtPath<DlssRRContentProfile>(assetPath);
            Assert.IsNotNull(profile);
            Assert.IsTrue(profile.certified);
            var production = (HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            Assert.IsNotNull(production);
            Assert.IsFalse(production.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            DlssRRCameraBinding binding = null;
            AsyncOperation unload;
            try
            {
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                binding = camera.GetComponent<DlssRRCameraBinding>();
                Assert.IsNotNull(binding);
                Assert.AreSame(profile, binding.profile);
                Assert.IsTrue(binding.CertifyContent(Array.Empty<ulong>()));
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out var bound, out int code, out _));
                Assert.AreEqual(0, code);
                Assert.AreEqual(0xB1UL, (ulong)bound.SupportedClasses);
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                service.RequestRetry(cameraId);
                camera.Render();
                var hd = HDCamera.GetOrCreate(camera);
                bool candidate = (bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd);
                bool active = (bool)typeof(HDCamera).GetMethod("IsDLSSRREnabled", PrivateInstance).Invoke(hd, null);
                var snapshot = service.GetCameraSnapshot(cameraId);
                Debug.Log($"[C-COV-01 production default] candidate={candidate} active={active} " +
                    $"availability={snapshot.Availability} outcome={snapshot.LastExecutionOutcome} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                Assert.IsFalse(candidate);
                Assert.IsFalse(active);
                Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome);
                Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts);
                Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                    .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            }
            finally
            {
                service.Dispose();
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaPersistentSceneBindingRequiresExplicitOwnerCertification()
        {
            const string assetPath = "Assets/Plugins/Glx.DLSSRR/Config/SponzaCamera1SignedProfile.asset";
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var profile = AssetDatabase.LoadAssetAtPath<DlssRRContentProfile>(assetPath);
            Assert.IsNotNull(profile);
            Assert.IsTrue(profile.certified);
            var production = (HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            Assert.IsNotNull(production);
            Assert.IsFalse(production.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var previous = SceneManager.GetActiveScene();
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            var asset = UnityEngine.Object.Instantiate(production);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            Scene scene = default;
            AsyncOperation unload = null;
            try
            {
                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
                scene = SceneManager.GetSceneByName("Sponza_2");
                Assert.IsTrue(scene.isLoaded);
                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                var binding = camera.GetComponent<DlssRRCameraBinding>();
                Assert.IsNotNull(binding);
                Assert.AreSame(profile, binding.profile);
                Debug.Log("[C-COV-01 persistent binding] phase=scene loaded without explicit certification");

                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out var initial, out int beforeCode, out _));
                Assert.AreEqual(0, beforeCode);
                Assert.AreEqual(0xB1UL, (ulong)initial.SupportedClasses);

                DlssRRServiceSnapshot Render(string phase, int expectCode, string expectReason)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 persistent binding] phase={phase} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.AreEqual(expectCode, snapshot.FailureCode, phase);
                    Assert.AreEqual(expectReason, snapshot.FailureReason, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                Render("persisted binding before explicit certification", -1, missingProducers);

                Assert.IsTrue(binding.CertifyContent(Array.Empty<ulong>()));
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out var bound, out int code, out _));
                Assert.AreEqual(0, code);
                Assert.AreEqual(0xB1UL, (ulong)bound.SupportedClasses);
                Render("persisted binding explicitly certified", -1, missingProducers);

                binding.InvalidateContent();
                Render("persisted binding invalidated", -1, missingProducers);

                Assert.IsTrue(binding.CertifyContent(Array.Empty<ulong>()));
                Render("persisted binding recertified", -1, missingProducers);
            }
            finally
            {
                service.Dispose();
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                if (scene.IsValid())
                {
                    foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                    unload = SceneManager.UnloadSceneAsync(scene);
                }
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }
#endif

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaOwnerInvalidationBeforeDecalMutationKeepsDecalRejectionAfterRecertification()
        {
            const string missingProducers =
                "RR coverage rejected: Missing RR producers: HitDistance visible=B1 unsupported=0 unknown=0 materials=0 required=5F ready=5B";
            const string decalRejection =
                "RR coverage rejected: Unsupported RR renderable classes: Decal visible=2B1 unsupported=200 unknown=4294967295 materials=4294967295 required=5F ready=5B";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssRRRenderScale = 0f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            GameObject decalObject = null;
            Material decalMaterial = null;
            AsyncOperation unload;
            try
            {
                profile.certified = true;
                profile.profileId = 1;
                profile.version = 1;
                profile.producerVersion = 1;
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                profile.sssGuideExpected = true;
                profile.rtSssGuideExpected = false;
                profile.specularHitDistanceExpected = true;

                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>())
                    .First(c => c.isActiveAndEnabled);
                Assert.AreEqual("Camera_1", camera.name);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;

                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                camera.Render();

                int cameraId = camera.GetInstanceID();
                service.BindProfile(cameraId, profile);
                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                DlssRRServiceSnapshot Render(string phase, int expectCode, string expectReason)
                {
                    service.RequestRetry(cameraId);
                    camera.Render();
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Debug.Log($"[C-COV-01 pre-change invalidation] phase={phase} code={snapshot.FailureCode} reason={snapshot.FailureReason}");
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.AreEqual(expectCode, snapshot.FailureCode, phase);
                    Assert.AreEqual(expectReason, snapshot.FailureReason, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                    return snapshot;
                }

                Render("certified before mutation", -1, missingProducers);

                service.InvalidateContent(cameraId);
                decalObject = new GameObject("SignedProfilePreChangeDecalProbe");
                decalObject.transform.position = camera.transform.position + camera.transform.forward * 3f;
                decalObject.transform.rotation = camera.transform.rotation;
                decalMaterial = new Material(Shader.Find("HDRP/Decal")) { enableInstancing = true };
                var projector = decalObject.AddComponent<DecalProjector>();
                projector.material = decalMaterial;
                projector.size = new Vector3(2f, 2f, 4f);
                projector.pivot = new Vector3(0f, 0f, 2f);
                projector.drawDistance = 100f;
                projector.fadeFactor = 1f;
                Assert.IsTrue(projector.isActiveAndEnabled);
                Render("invalidated before adding decal", -1, decalRejection);

                Assert.IsTrue(service.CertifyContent(cameraId, 1, 1, 1, Array.Empty<ulong>()));
                Render("recertified with decal present", -1, decalRejection);

                UnityEngine.Object.DestroyImmediate(decalObject);
                decalObject = null;
                Render("decal removed", -1, missingProducers);
            }
            finally
            {
                if (decalObject != null) UnityEngine.Object.DestroyImmediate(decalObject);
                if (decalMaterial != null) UnityEngine.Object.DestroyImmediate(decalMaterial);
                service.Dispose();
                UnityEngine.Object.Destroy(profile);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
        }
    }

    public sealed class SignedProfileNoOpPass : CustomPass
    {
        protected override void Execute(CustomPassContext ctx) { }
    }
}
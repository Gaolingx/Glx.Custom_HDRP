using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif
using Slot = Glx.DLSSRR.Contracts.DlssRRResourceSemantic;

namespace Glx.DLSSRR.Tests.PlayMode.WPG
{
    public sealed class ProductionGuideCaptureTests
    {
        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaProductionGuideCaptureWritesSameFrameGuidesWithoutEvaluate()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Production guide shader assets are loaded from the Editor package path in this wiring.");
            yield break;
#else
            const string assetPath = "Assets/Plugins/Glx.DLSSRR/Config/SponzaCamera1SignedProfile.asset";
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var profile = AssetDatabase.LoadAssetAtPath<DlssRRContentProfile>(assetPath);
            Assert.IsNotNull(profile);
            Assert.IsTrue(profile.certified);
            var previous = SceneManager.GetActiveScene();
            var oldService = DlssRRServiceRegistry.Service;
            var oldQualityAsset = QualitySettings.renderPipeline;
            var production = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(
                "Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            Assert.IsNotNull(production);
            Assert.IsFalse(production.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            Assert.IsFalse(((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline)
                .currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate(production);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            Scene scene = default;
            AsyncOperation unload = null;
            GameObject volumeObject = null;
            VolumeProfile volumeProfile = null;
            var raw = new Dictionary<Slot, byte[]>();
            var masks = new Dictionary<Slot, byte[]>();
            var references = new Dictionary<string, byte[]>();
            RRGuideCapture observed = null;
            RRInputCapture layout = default;
            int captureFrame = -1;
            string error = null;
            Exposure exposureOverride = null;
            int observedExposureCamera = 0;
            float observedExposure = 0f, observedExposureScale = 0f;
            bool observedExposureResolved = false, observedExposureReset = false;

            void OnRaw(Slot slot, AsyncGPUReadbackRequest request)
            {
                if (request.hasError || raw.ContainsKey(slot))
                {
                    error = "Invalid raw readback: " + slot;
                    return;
                }
                raw.Add(slot, request.GetData<byte>().ToArray());
            }

            void OnCoverage(Slot slot, AsyncGPUReadbackRequest request)
            {
                if (request.hasError || masks.ContainsKey(slot))
                {
                    error = "Invalid mask readback: " + slot;
                    return;
                }
                masks.Add(slot, Array.ConvertAll(request.GetData<uint>().ToArray(), value => checked((byte)value)));
            }

#if UNITY_EDITOR
            void OnReference(string name, AsyncGPUReadbackRequest request)
            {
                if (request.hasError || references.ContainsKey(name))
                {
                    error = "Invalid reference readback: " + name;
                    return;
                }
                references.Add(name, request.GetData<byte>().ToArray());
            }
#endif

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
                Assert.AreSame(camera, Camera.main);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;
                data.customRenderingSettings = true;
                foreach (var field in new[]
                         {
                             FrameSettingsField.Postprocess, FrameSettingsField.MotionVectors,
                             FrameSettingsField.ObjectMotionVectors, FrameSettingsField.RayTracing,
                             FrameSettingsField.SSR, FrameSettingsField.SubsurfaceScattering,
                             FrameSettingsField.ExposureControl
                         })
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, true);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }

                volumeObject = new GameObject("RR production guide capture");
                var volume = volumeObject.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                volumeProfile = volume.profile;
                var sss = volumeProfile.Add<SubSurfaceScattering>(true);
                sss.rayTracing.Override(false);
                sss.sampleCount.Override(1);
                var reflections = volumeProfile.Add<ScreenSpaceReflection>(true);
                reflections.enabled.Override(true);
                reflections.tracing.Override(RayCastingMode.RayTracing);
                reflections.mode.Override(UnityEngine.Rendering.HighDefinition.RayTracingMode.Performance);
                reflections.quality.levelAndOverride = (0, true);
                reflections.fullResolution = true;
                reflections.minSmoothness = 0f;
                reflections.smoothnessFadeStart = .05f;
                reflections.rayLength = 100f;
                reflections.layerMask.Override(-1);
                exposureOverride = volumeProfile.Add<Exposure>(true);
                exposureOverride.mode.Override(ExposureMode.Fixed);
                exposureOverride.fixedExposure.Override(2f);
                exposureOverride.compensation.Override(0f);

                backend.RenderWidth = (uint)camera.pixelWidth / 2;
                backend.RenderHeight = (uint)camera.pixelHeight / 2;
                service.RequestedMode = DlssRRRequestedMode.Off;
                yield return null;
                yield return null;
                camera.Render();
                var offHd = HDCamera.GetOrCreate(camera);
                var offReflections = offHd.volumeStack.GetComponent<ScreenSpaceReflection>();
                Debug.Log($"[P1 production setup] ssr={offReflections.enabled.value} tracing={offReflections.tracing.value} " +
                    $"mode={offReflections.mode.value} full={offReflections.fullResolution} rtField={offHd.frameSettings.IsEnabled(FrameSettingsField.RayTracing)} " +
                    $"ssrField={offHd.frameSettings.IsEnabled(FrameSettingsField.SSR)} sssField={offHd.frameSettings.IsEnabled(FrameSettingsField.SubsurfaceScattering)}");

                int cameraId = camera.GetInstanceID();
                var binding = camera.GetComponent<DlssRRCameraBinding>();
                Assert.IsNotNull(binding);
                Assert.AreSame(profile, binding.profile);
                Assert.IsTrue(binding.CertifyContent(Array.Empty<ulong>()));
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out var bound, out int profileCode, out _));
                Assert.AreEqual(0, profileCode);
                Assert.AreEqual(0xB1UL, (ulong)bound.SupportedClasses);

                camera.enabled = false;
                RRGuideCapture.ProductionReadback = OnRaw;
                RRGuideCapture.ProductionCoverage = OnCoverage;
                RRGuideCapture.ProductionReference = OnReference;
                RRGuideCapture.ProductionObserved = (hd, capture) =>
                {
                    if (hd.camera != camera) return;
                    observed = capture;
                    captureFrame = Time.frameCount;
                    layout = capture.Layout;
                };
                RRPreflight.ExposureObserved = (id, pre, scale, resolved, reset) =>
                {
                    if (id != cameraId) return;
                    observedExposureCamera = id;
                    observedExposure = pre;
                    observedExposureScale = scale;
                    observedExposureResolved = resolved;
                    observedExposureReset = reset;
                };

                camera.enabled = true;
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                service.RequestRetry(cameraId);
                camera.Render();
                camera.enabled = false;
                Assert.IsNotNull(observed, "Production guide capture was not recorded");
                var snapshot = service.GetCameraSnapshot(cameraId);
                Debug.Log($"[P1 production] frame={captureFrame} scheduled={(uint)observed.scheduled:X} " +
                    $"depth={observed.sourceDepthFormat} motion={observed.sourceMotionFormat} " +
                    $"exposure={observedExposure} scale={observedExposureScale} resolved={observedExposureResolved} reset={observedExposureReset} " +
                    $"code={snapshot.FailureCode} reason={snapshot.FailureReason}");

                const float fixedEv2Multiplier = 1f / (1.2f * 4f);
                Assert.AreEqual(cameraId, observedExposureCamera);
                Assert.IsTrue(observedExposureResolved);
                Assert.AreEqual(1f, observedExposureScale);
                Assert.That(Mathf.Abs(observedExposure - fixedEv2Multiplier), Is.LessThan(1e-4f));
                Assert.AreEqual(-1, snapshot.FailureCode);
                Assert.AreEqual("RR fallback copy/state restore not validated.", snapshot.FailureReason);

                const RRProducer required = RRProducer.DepthMotion | RRProducer.Deferred | RRProducer.HitDistance |
                    RRProducer.BeforeTransparency | RRProducer.Sss | RRProducer.Input;
                Assert.AreEqual(required, observed.scheduled);
                Assert.AreEqual(RRProducer.Sss, observed.scheduled & (RRProducer.Sss | RRProducer.RtSss));
                Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome);
                Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts);
                Assert.AreEqual(new Vector2Int((int)backend.RenderWidth, (int)backend.RenderHeight), layout.input);
                Assert.AreEqual(new Vector2Int(camera.pixelWidth, camera.pixelHeight), layout.output);
                Assert.IsTrue(layout.valid);
                Assert.IsTrue(layout.sss);

                int expectedRaw = layout.sss ? 9 : 8;
                int expectedMasks = layout.sss ? 6 : 5;
                int expectedReferences = 13;
                for (int i = 0; i < 480 && error == null &&
                     (raw.Count < expectedRaw || masks.Count < expectedMasks || references.Count < expectedReferences); ++i)
                    yield return null;
                yield return null;
                Assert.IsNull(error);
                foreach (var slot in new[]
                         {
                             Slot.InputColor, Slot.Depth, Slot.MotionVectors, Slot.Albedo, Slot.SpecularAlbedo,
                             Slot.NormalRoughness, Slot.SpecularHitDistance, Slot.ColorBeforeTransparency,
                             Slot.SubsurfaceScattering
                         })
                    Assert.IsTrue(raw.ContainsKey(slot), "Missing raw guide: " + slot);
                foreach (var slot in new[]
                         {
                             Slot.Albedo, Slot.MotionVectors, Slot.SpecularHitDistance,
                             Slot.ColorBeforeTransparency, Slot.SubsurfaceScattering, Slot.InputColor
                         })
                    Assert.IsTrue(masks.ContainsKey(slot), "Missing coverage mask: " + slot);
                foreach (var name in new[]
                         {
                             "gbuffer0", "gbuffer1", "gbuffer2", "stencil", "resolvedMotion", "sourceDepthRaw",
                             "beforeSssSource", "sssAfterSource", "beforeTransparencySource", "inputSource",
                             "hitDistanceRaw", "hitDirectionRaw", "exposureTexture"
                         })
                    Assert.IsTrue(references.ContainsKey(name), "Missing independent reference: " + name);
                Assert.AreEqual(8, references["exposureTexture"].Length);
                float gpuExposure = BitConverter.ToSingle(references["exposureTexture"], 0);
                Assert.That(Mathf.Abs(gpuExposure - observedExposure), Is.LessThan(1e-4f),
                    $"GPU exposure texture {gpuExposure} differs from preflight consumption {observedExposure}");

                var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                var dir = System.IO.Path.Combine(root, $"WPG_Production_{cameraId}_{captureFrame}_{Guid.NewGuid():N}");
                System.IO.Directory.CreateDirectory(dir);
                foreach (var item in raw)
                {
                    var format = item.Key == Slot.Depth ? GraphicsFormat.R32_SFloat : layout.Format(item.Key);
                    var size = layout.Size(item.Key);
                    Assert.AreEqual(size.x * size.y * GraphicsFormatUtility.GetBlockSize(format), item.Value.Length, item.Key.ToString());
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                        $"{size.x}x{size.y}_{item.Key}_{format}.raw"), item.Value);
                }
                foreach (var item in masks)
                {
                    Assert.AreEqual(layout.input.x * layout.input.y, item.Value.Length, item.Key + " mask");
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, item.Key + ".mask"), item.Value);
                }
                foreach (var item in references)
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "ref_" + item.Key + ".raw"), item.Value);
                int activeProfiles = 0;
                var profileFresnel = new List<string>();
                var pipeline = RenderPipelineManager.currentPipeline;
                if (pipeline != null)
                {
                    const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var table = pipeline.GetType().GetField("m_SSSTransmissionTintsAndFresnel0", flags)?.GetValue(pipeline) as Vector4[];
                    var countValue = pipeline.GetType().GetField("m_SSSActiveDiffusionProfileCount", flags)?.GetValue(pipeline);
                    activeProfiles = countValue is int count ? count : 0;
                    if (table != null)
                        for (int i = 0; i < Math.Min(table.Length, 4); ++i)
                            profileFresnel.Add(table[i].w.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "ref_meta.txt"),
                    $"input={layout.input.x}x{layout.input.y}\noutput={layout.output.x}x{layout.output.y}\n" +
                    $"color={layout.color}\ng0={observed.referenceG0Format}\ng1={observed.referenceG1Format}\ng2={observed.referenceG2Format}\n" +
                    $"hit={observed.referenceHitFormat}\ndirection={observed.referenceDirectionFormat}\n" +
                    $"depth={observed.sourceDepthFormat}\nmotion={observed.sourceMotionFormat}\n" +
                    $"exposure={observedExposure}\nscale={observedExposureScale}\n" +
                    $"profiles={activeProfiles};{string.Join(",", profileFresnel)}\n" +
                    "view=" + string.Join(",", observed.referencePixelToViewDirWS.Select(
                        value => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture))) + "\n");
                TestContext.WriteLine($"production guides frame={captureFrame} input={layout.input} output={layout.output} " +
                    $"color={layout.color} refs={references.Count} dir={dir}");

                RRGuideCapture.ProductionReadback = null;
                RRGuideCapture.ProductionCoverage = null;
                RRGuideCapture.ProductionReference = null;
                RRGuideCapture.ProductionObserved = null;

                exposureOverride.fixedExposure.Override(-2f);
                service.RequestRetry(cameraId);
                camera.enabled = true;
                camera.Render();
                camera.enabled = false;
                Assert.IsTrue(observedExposureResolved);
                Assert.AreEqual(1f, observedExposureScale);
                Assert.That(Mathf.Abs(observedExposure - 1f / (1.2f * 0.25f)), Is.LessThan(1e-4f));
                var lowEv = service.GetCameraSnapshot(cameraId);
                Assert.AreEqual("RR fallback copy/state restore not validated.", lowEv.FailureReason);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, lowEv.LastExecutionOutcome);

                const float physicalAperture = 8f, physicalShutter = 1f / 32f;
                const int physicalIso = 200;
                camera.aperture = physicalAperture;
                camera.shutterSpeed = physicalShutter;
                camera.iso = physicalIso;
                exposureOverride.mode.Override(ExposureMode.UsePhysicalCamera);
                exposureOverride.compensation.Override(0f);
                service.RequestRetry(cameraId);
                camera.enabled = true;
                camera.Render();
                camera.enabled = false;
                float physicalEv = ColorUtils.ComputeEV100(physicalAperture, physicalShutter, physicalIso);
                float physicalExposure = 1f / (1.2f * Mathf.Pow(2f, physicalEv));
                Assert.IsTrue(observedExposureResolved);
                Assert.AreEqual(1f, observedExposureScale);
                Assert.That(Mathf.Abs(observedExposure - physicalExposure), Is.LessThan(1e-4f));
                var physical = service.GetCameraSnapshot(cameraId);
                Assert.AreEqual("RR fallback copy/state restore not validated.", physical.FailureReason);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, physical.LastExecutionOutcome);
                Debug.Log($"[C5 physical] ev={physicalEv} expected={physicalExposure} observed={observedExposure} " +
                    $"scale={observedExposureScale} resolved={observedExposureResolved} reason={physical.FailureReason}");

                exposureOverride.mode.Override(ExposureMode.AutomaticHistogram);
                exposureOverride.fixedExposure.Override(2f);
                service.RequestRetry(cameraId);
                camera.enabled = true;
                camera.Render();
                camera.enabled = false;
                Assert.IsFalse(observedExposureResolved);
                var automatic = service.GetCameraSnapshot(cameraId);
                Assert.AreEqual("RR current-frame exposure unavailable or invalid.", automatic.FailureReason);
                Assert.AreEqual(DlssRRActiveMode.Off, automatic.ActiveMode);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, automatic.LastExecutionOutcome);

                exposureOverride.mode.Override(ExposureMode.Fixed);
                service.RequestRetry(cameraId);
                camera.enabled = true;
                camera.Render();
                camera.enabled = false;
                Assert.IsTrue(observedExposureResolved);
                Assert.AreEqual(1f, observedExposureScale);
                Assert.That(Mathf.Abs(observedExposure - fixedEv2Multiplier), Is.LessThan(1e-4f));
                var restored = service.GetCameraSnapshot(cameraId);
                Assert.AreEqual("RR fallback copy/state restore not validated.", restored.FailureReason);
                var inheritedCamera = HDCamera.GetOrCreate(camera);
                inheritedCamera.resetPostProcessingHistory = true;
                service.RequestRetry(cameraId);
                camera.enabled = true;
                camera.Render();
                camera.enabled = false;
                Assert.IsTrue(observedExposureResolved);
                Assert.IsTrue(observedExposureReset);
                Assert.AreEqual(1f, observedExposureScale);
                Assert.That(Mathf.Abs(observedExposure - fixedEv2Multiplier), Is.LessThan(1e-4f));
                Debug.Log($"[C5 reset] resolved={observedExposureResolved} reset={observedExposureReset} " +
                    $"scale={observedExposureScale} exposure={observedExposure}");
                inheritedCamera.SetParentCamera(inheritedCamera, false, 0f);
                try
                {
                    service.RequestRetry(cameraId);
                    camera.enabled = true;
                    camera.Render();
                    camera.enabled = false;
                    Assert.IsFalse(observedExposureResolved);
                    var inherited = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual("RR current-frame exposure unavailable or invalid.", inherited.FailureReason);
                    Assert.AreEqual(DlssRRActiveMode.Off, inherited.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, inherited.LastExecutionOutcome);
                    Debug.Log($"[C5 inherited] resolved={observedExposureResolved} reason={inherited.FailureReason} " +
                        $"active={inherited.ActiveMode} outcome={inherited.LastExecutionOutcome}");
                }
                finally
                {
                    inheritedCamera.SetParentCamera(null, false, 0f);
                }
                Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts);
            }
            finally
            {
                RRPreflight.ExposureObserved = null;
                RRGuideCapture.ProductionReadback = null;
                RRGuideCapture.ProductionCoverage = null;
                RRGuideCapture.ProductionReference = null;
                RRGuideCapture.ProductionObserved = null;
                service.Dispose();
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                if (scene.IsValid())
                {
                    foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                    unload = SceneManager.UnloadSceneAsync(scene);
                }
                UnityEngine.Object.Destroy(volumeObject);
                if (volumeProfile != null) UnityEngine.Object.Destroy(volumeProfile);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
#endif
        }
    }
}

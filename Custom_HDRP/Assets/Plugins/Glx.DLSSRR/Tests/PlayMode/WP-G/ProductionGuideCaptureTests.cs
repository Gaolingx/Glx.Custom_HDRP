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
        public IEnumerator SponzaProductionGuideCaptureWritesSameFrameGuidesWithoutEvaluate() => CaptureSponza(false);

        [UnityTest, Category("C5CoveragePreflight")]
        public IEnumerator SponzaSignedCameraCoverageReportMatchesSameFrameProductionGuidesWithoutEvaluate() =>
            CaptureSponza(false, signedCoverageWitness: true);

        [UnityTest, Category("C5FallbackOutput")]
        public IEnumerator SponzaBeforePostCopiesEveryFallbackPixelToOutputWithoutEvaluate() => CaptureSponza(true);

        [UnityTest, Category("C5AtomicBatch")]
        public IEnumerator SponzaRejectedBatchCopiesFallbackWithoutPartialTickets() => CaptureSponza(true, 2);

        [UnityTest, Category("C5AtomicBatch")]
        public IEnumerator SponzaNeverHandedBatchCancelsBeforeCopyingFallback() => CaptureSponza(true, 3);

        [UnityTest, Category("C5FreshNoisyRTR")]
        public IEnumerator SponzaProductionInputTracksClassicAndNoisyRTRHistory() => CaptureSponza(false, rtrWitness: true);

        [UnityTest, Category("C5ForwardCoverage")]
        public IEnumerator CertifiedStandardForwardLitWritesProductionSurfaceGuides() => CaptureForwardFixture(false);

        [UnityTest, Category("C5ForwardMaterialGate")]
        public IEnumerator DeclaredForwardLitCannotCertifyUnsupportedMaterialOrDisabledProducer() => CaptureForwardFixture(true);

        [UnityTest, Category("C5ForwardAlphaTestCoverage")]
        public IEnumerator CertifiedForwardLitCutoutReportsSameFrameCoverageAndPreservesHoles() => CaptureForwardFixture(false, true);

        static IEnumerator CaptureForwardFixture(bool materialGate, bool cutout = false)
        {
#if !UNITY_EDITOR
            Assert.Ignore("Production guide capture requires the Editor.");
            yield break;
#else
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var production = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            Assert.IsFalse(production.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var asset = UnityEngine.Object.Instantiate(production);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssResolutionMode = DlssResolutionMode.Preset;
            settings.dlssResolutionPreset = DlssResolutionPreset.Quality;
            settings.dlssRRPreset = DlssRRPreset.F;
            settings.supportedLitShaderMode = RenderPipelineSettings.SupportedLitShaderMode.ForwardOnly;
            const DlssRRRenderableClass forward = DlssRRRenderableClass.ForwardLit;
            const DlssRRRenderableClass alpha = DlssRRRenderableClass.AlphaTest;
            var profile = new DlssRRContentProfileSnapshot(77, 1, RRGuideCoverageBuilder.ProducerVersion,
                cutout ? forward | alpha : forward, DlssRRTransparencyPolicy.Unsupported, false, false, true);
            settings.dlssRRUseCustomContentProfile = true;
            settings.dlssRRContentProfileId = profile.ProfileId;
            settings.dlssRRContentProfileVersion = profile.Version;
            settings.dlssRRContentProfileProducerVersion = profile.ProducerVersion;
            settings.dlssRRContentSupportedClasses = profile.SupportedClasses;
            settings.dlssRRContentTransparencyPolicy = profile.TransparencyPolicy;
            settings.dlssRRContentSssGuideExpected = profile.SssGuideExpected;
            settings.dlssRRContentRtSssGuideExpected = profile.RtSssGuideExpected;
            settings.dlssRRContentSpecularHitDistanceExpected = profile.SpecularHitDistanceExpected;
            asset.currentPlatformRenderPipelineSettings = settings;

            var oldAsset = QualitySettings.renderPipeline;
            var oldService = DlssRRServiceRegistry.Service;
            var backend = new FakeDlssRRBackend { RenderWidth = 160, RenderHeight = 120 };
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            using var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var previous = SceneManager.GetActiveScene();
            var fixture = SceneManager.CreateScene("RR certified Forward fixture");
            var target = new RenderTexture(320, 240, 24);
            var material = new Material(production.defaultMaterial);
            Texture2D opacity = null;
            VolumeProfile reflectionProfile = null;
            AsyncOperation unload = null;
            try
            {
                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                QualitySettings.renderPipeline = asset;
                SceneManager.SetActiveScene(fixture);
                var rig = new GameObject("Forward witness camera") { tag = "MainCamera" };
                var camera = rig.AddComponent<Camera>();
                camera.targetTexture = target;
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.orthographic = true;
                camera.orthographicSize = 2f;
                camera.nearClipPlane = .3f;
                camera.farClipPlane = 20f;
                const int layer = 28;
                camera.cullingMask = 1 << layer;
                camera.enabled = false;
                var hd = rig.AddComponent<HDAdditionalCameraData>();
                hd.xrRendering = false;
                hd.allowDeepLearningSuperSampling = false;
                hd.customRenderingSettings = true;
                hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                foreach (var field in new[] { FrameSettingsField.OpaqueObjects, FrameSettingsField.MotionVectors,
                    FrameSettingsField.ObjectMotionVectors, FrameSettingsField.RayTracing, FrameSettingsField.SSR, FrameSettingsField.Postprocess })
                {
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, true);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                foreach (var field in new[] { FrameSettingsField.SubsurfaceScattering, FrameSettingsField.TransparentObjects,
                    FrameSettingsField.ExposureControl, FrameSettingsField.SSGI })
                {
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, false);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }

                var sample = GameObject.CreatePrimitive(cutout ? PrimitiveType.Quad : PrimitiveType.Cube);
                sample.layer = layer;
                sample.transform.position = new Vector3(0f, 0f, 3f);
                sample.transform.localScale = new Vector3(2f, 1.5f, .1f);
                var renderer = sample.GetComponent<MeshRenderer>();
                Assert.AreEqual("HDRP/Lit", material.shader.name);
                material.SetColor("_BaseColor", Color.green);
                material.SetFloat("_Metallic", 0);
                material.SetFloat("_Smoothness", .5f);
                if (cutout)
                {
                    opacity = new Texture2D(2, 1, TextureFormat.RGBA32, false, true)
                    {
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp
                    };
                    opacity.SetPixels(new[] { new Color(1, 1, 1, 0), Color.white });
                    opacity.Apply(false);
                    material.SetTexture("_BaseColorMap", opacity);
                    material.SetFloat("_AlphaCutoffEnable", 1f);
                    material.SetFloat("_AlphaCutoff", .5f);
                }
                LitAPI.ValidateMaterial(material);
                Assert.AreEqual(cutout, material.IsKeywordEnabled("_ALPHATEST_ON"));
                renderer.sharedMaterial = material;

                var volume = new GameObject("Forward witness RTR").AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                reflectionProfile = volume.profile;
                var reflections = reflectionProfile.Add<ScreenSpaceReflection>(true);
                reflections.enabled.Override(true);
                reflections.tracing.Override(RayCastingMode.RayTracing);
                reflections.mode.Override(UnityEngine.Rendering.HighDefinition.RayTracingMode.Performance);
                reflections.quality.levelAndOverride = (0, true);
                reflections.fullResolution = true;
                reflections.layerMask.Override(1 << layer);

                int id = camera.GetInstanceID();
                bool Certify(ulong[] currentKeys) =>
                    service.CertifyContent(id, profile.ProfileId, profile.Version, profile.ProducerVersion, currentKeys);
                RRGuideCapture capture = null;
                int captureFrame = -1;
                DlssRRGuideCoverageReport? report = null;
                if (cutout) RRPreflight.CoverageObserved = (cameraId, observed) =>
                {
                    if (cameraId == id) report = observed;
                };
                var raw = new Dictionary<Slot, byte[]>();
                uint[] mask = null;
                string error = null;
                RRGuideCapture.ProductionObserved = (current, observed) =>
                {
                    if (current.camera != camera) return;
                    capture = observed;
                    captureFrame = Time.frameCount;
                };
                RRGuideCapture.ProductionReadback = (slot, request) =>
                {
                    if (slot != Slot.Albedo && slot != Slot.SpecularAlbedo && slot != Slot.NormalRoughness && slot != Slot.Depth) return;
                    if (request.hasError || raw.ContainsKey(slot)) error = slot.ToString();
                    else raw.Add(slot, request.GetData<byte>().ToArray());
                };
                RRGuideCapture.ProductionCoverage = (slot, request) =>
                {
                    if (slot != Slot.Albedo) return;
                    if (request.hasError || mask != null) error = "Forward surface mask";
                    else mask = request.GetData<uint>().ToArray();
                };

                DlssRRServiceSnapshot Render()
                {
                    service.RequestRetry(id);
                    camera.enabled = true;
                    try
                    {
                        Assert.AreSame(camera, Camera.main);
                        camera.Render();
                    }
                    finally { camera.enabled = false; }
                    var state = service.GetCameraSnapshot(id);
                    Assert.AreEqual(DlssRRActiveMode.Off, state.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, state.LastExecutionOutcome);
                    Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);
                    return state;
                }

                yield return null;
                Render();
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                Assert.AreEqual("RR fallback copy/state restore not validated.", Render().FailureReason);
                AsyncGPUReadback.WaitAllRequests();
                yield return null;
                raw.Clear();
                error = null;
                mask = null;
                capture = null;
                var keys = new[] { 1UL };
                bool Register() => service.RegisterDynamic(id, keys[0], renderer, 0, profile.SupportedClasses, true);
                if (cutout)
                {
                    foreach (var incomplete in new[] { forward, alpha })
                    {
                        Assert.IsTrue(service.RegisterDynamic(id, keys[0], renderer, 0, incomplete, true));
                        Assert.IsFalse(Certify(keys), $"A Forward cutout cannot be declared as {incomplete} alone.");
                        StringAssert.Contains("lacks a supported", Render().FailureReason);
                        Assert.IsNull(capture);
                    }
                }
                Assert.IsTrue(Register());
                Assert.IsTrue(Certify(keys));
                if (materialGate)
                {
                    const string supported = "RR fallback copy/state restore not validated.";
                    const string unsupported = "Dynamic ForwardLit slot lacks a supported standard opaque Lit RRForwardGuide";
                    Assert.AreEqual(supported, Render().FailureReason);
                    Assert.IsNotNull(capture);
                    AsyncGPUReadback.WaitAllRequests();
                    int sameFrame = Time.frameCount;
                    RRGuideCapture.ProductionReadback = null;
                    RRGuideCapture.ProductionCoverage = null;

                    material.SetShaderPassEnabled("RRForwardGuide", false);
                    Reject("disabled guide");
                    material.SetShaderPassEnabled("RRForwardGuide", true);
                    material.SetFloat("_AlphaCutoffEnable", 1f);
                    LitAPI.ValidateMaterial(material);
                    Reject("alpha cutout");
                    material.SetFloat("_AlphaCutoffEnable", 0f);
                    material.SetFloat("_MaterialID", 2f);
                    LitAPI.ValidateMaterial(material);
                    Reject("anisotropy");
                    material.SetFloat("_MaterialID", 1f);
                    LitAPI.ValidateMaterial(material);

                    var shader = Shader.Find("HDRP/LayeredLit");
                    Assert.IsNotNull(shader);
                    var layered = new Material(shader);
                    try
                    {
                        renderer.sharedMaterial = layered;
                        Reject("LayeredLit relabelled ForwardLit");
                    }
                    finally
                    {
                        renderer.sharedMaterial = material;
                        UnityEngine.Object.Destroy(layered);
                    }
                    Assert.IsTrue(Register());
                    Assert.IsTrue(Certify(keys));
                    Assert.AreEqual(supported, Render().FailureReason);
                    Assert.IsNotNull(capture);
                    Debug.Log($"[C5 Forward material gate] restored frame={Time.frameCount} Off/NotSubmitted evaluate=0");

                    void Reject(string phase)
                    {
                        Assert.IsTrue(Register(), phase);
                        Assert.IsFalse(Certify(keys), phase);
                        capture = null;
                        var result = Render();
                        Assert.AreEqual(sameFrame, Time.frameCount, phase);
                        Assert.AreEqual(3, result.FailureCode, phase);
                        Assert.AreEqual(unsupported, result.FailureReason, phase);
                        Assert.IsNull(capture, phase);
                        Debug.Log($"[C5 Forward material gate] {phase} frame={Time.frameCount} code={result.FailureCode} Off/NotSubmitted evaluate=0");
                    }
                }
                else
                {
                    int frame = Time.frameCount;
                    var positive = Render();
                    Assert.AreEqual("RR fallback copy/state restore not validated.", positive.FailureReason);
                    Assert.AreEqual(LitShaderMode.Forward, HDCamera.GetOrCreate(camera).frameSettings.litShaderMode);
                    Assert.AreEqual(frame, captureFrame);
                    Assert.IsNotNull(capture);
                    const RRProducer required = RRProducer.DepthMotion | RRProducer.Forward | RRProducer.HitDistance |
                        RRProducer.BeforeTransparency | RRProducer.Input;
                    Assert.AreEqual(required, capture.scheduled);
                    if (cutout)
                    {
                        Assert.IsTrue(report.HasValue);
                        var coverage = report.Value;
                        Assert.AreEqual(profile.ProfileId, coverage.ProfileId);
                        Assert.AreEqual(profile.Version, coverage.ProfileVersion);
                        Assert.AreEqual((uint)frame, coverage.FrameIndex);
                        Assert.AreEqual((ulong)(forward | alpha), coverage.VisibleClasses);
                        Assert.Zero(coverage.UnsupportedClasses);
                        Assert.Zero(coverage.UnknownRendererCount);
                        Assert.Zero(coverage.UnsupportedMaterialCount);
                        Assert.Zero(coverage.FailureCode);
                        Assert.IsEmpty(coverage.FailureReason);
                        Assert.AreEqual((uint)required, coverage.RequiredProducerMask);
                        Assert.AreEqual((uint)required, coverage.ReadyProducerMask);
                        Debug.Log($"[C5 Forward AlphaTest report] camera={id} profile={coverage.ProfileId}/{coverage.ProfileVersion} " +
                            $"frame={coverage.FrameIndex} visible={coverage.VisibleClasses:X} required={coverage.RequiredProducerMask:X} " +
                            $"ready={coverage.ReadyProducerMask:X} scheduled={(uint)capture.scheduled:X} unsupported=0 unknown=0 evaluate=0");
                    }
                    Assert.AreEqual(new Vector2Int(160, 120), capture.Layout.input);
                    for (int i = 0; i < 480 && error == null && (mask == null || raw.Count != 4); ++i)
                        yield return null;
                    Assert.IsNull(error);
                    Assert.IsNotNull(mask);
                    Assert.AreEqual(160 * 120, mask.Length);
                    var albedo = raw[Slot.Albedo];
                    var specular = raw[Slot.SpecularAlbedo];
                    var normal = raw[Slot.NormalRoughness];
                    var depth = raw[Slot.Depth];
                    Assert.AreEqual(mask.Length * 4, depth.Length);
                    Assert.AreEqual(mask.Length * 8, albedo.Length);
                    Assert.AreEqual(albedo.Length, specular.Length);
                    Assert.AreEqual(albedo.Length, normal.Length);
                    int litPixels = 0;
                    float Channel(byte[] bytes, int pixel, int channel) => Mathf.HalfToFloat(BitConverter.ToUInt16(bytes, pixel * 8 + channel * 2));
                    for (int i = 0; i < mask.Length; ++i)
                    {
                        float z = BitConverter.ToSingle(depth, i * 4);
                        if (z > 0)
                        {
                            ++litPixels;
                            if (mask[i] != 3 || Channel(albedo, i, 1) < .99f || Channel(albedo, i, 0) != 0 || Channel(albedo, i, 2) != 0 ||
                                !(Channel(specular, i, 0) > 0) || !(Channel(normal, i, 3) > 0))
                                Assert.Fail($"Opaque Forward pixel {i} is missing a valid guide (depth {z}, mask {mask[i]}).");
                        }
                        else if (mask[i] != 2 || Channel(albedo, i, 0) != .5f || Channel(albedo, i, 1) != .5f || Channel(albedo, i, 2) != .5f ||
                            Channel(albedo, i, 3) != 1f || BitConverter.ToUInt64(specular, i * 8) != 0x3c00000000000000UL || BitConverter.ToUInt64(normal, i * 8) != 0)
                            Assert.Fail($"Sky pixel {i} does not match its guide defaults (depth {z}, mask {mask[i]}).");
                    }
                    Assert.Greater(litPixels, 100);
                    Assert.Less(litPixels, mask.Length);
                    if (cutout)
                    {
                        for (int y = 40; y < 80; ++y)
                            for (int x = 52; x < 78; ++x)
                            {
                                Assert.AreEqual(2u, mask[y * 160 + x], "The projected transparent half must leave only sky defaults.");
                                Assert.AreEqual(3u, mask[y * 160 + x + 30], "The projected opaque half must write material guides.");
                            }
                        Assert.AreEqual(1350, litPixels);
                        Debug.Log($"[C5 Forward AlphaTest pixels] frame={frame} opaque={litPixels} independentHoleROI=1040 independentOpaqueROI=1040");
                    }
                    var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                    var dir = System.IO.Path.Combine(root, $"Forward_{id}_{frame}_{Guid.NewGuid():N}");
                    System.IO.Directory.CreateDirectory(dir);
                    foreach (var slot in raw) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"{slot.Key}.raw"), slot.Value);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "SurfaceMask.raw"), Array.ConvertAll(mask, value => checked((byte)value)));
                    Debug.Log($"[C5 Forward] frame={frame} scheduled={(uint)required:X} covered={litPixels} defaults={mask.Length - litPixels} evaluate=0 dir={dir}");

                    service.InvalidateContent(id);
                    material.SetShaderPassEnabled("RRForwardGuide", false);
                    Assert.IsTrue(Register());
                    Assert.IsFalse(Certify(keys));
                    capture = null;
                    var rejected = Render();
                    Assert.AreEqual(3, rejected.FailureCode);
                    StringAssert.Contains("lacks a supported", rejected.FailureReason);
                    Assert.IsNull(capture);
                }
            }
            finally
            {
                RRGuideCapture.ProductionObserved = null;
                RRGuideCapture.ProductionReadback = null;
                RRGuideCapture.ProductionCoverage = null;
                if (cutout) RRPreflight.CoverageObserved = null;
                service.Dispose();
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var go in fixture.GetRootGameObjects()) go.SetActive(false);
                unload = SceneManager.UnloadSceneAsync(fixture);
                QualitySettings.renderPipeline = oldAsset;
                UnityEngine.Object.Destroy(asset);
                UnityEngine.Object.Destroy(material);
                if (opacity != null) UnityEngine.Object.Destroy(opacity);
                UnityEngine.Object.Destroy(target);
                if (reflectionProfile != null) UnityEngine.Object.Destroy(reflectionProfile);
            }
            yield return unload;
#endif
        }

        [UnityTest, Category("C5SponzaAlphaTest")]
        public IEnumerator SponzaAlphaTestGroupsUseDistinctProductionGuidePaths() => CaptureSponza(false, alphaWitness: true);

        [UnityTest, Category("C5FrameDescriptorTopology")]
        public IEnumerator SponzaBatchCandidateUsesCompactInputArrayAndSeparateDestinations() => CaptureSponza(false, descriptorWitness: true);

        [UnityTest, Category("C5FrameCameraConstants")]
        public IEnumerator SponzaBatchCandidateCameraConstantsReprojectAsymmetricMovingView() => CaptureSponza(false, cameraConstantsWitness: true);

        [UnityTest, Category("C5SponzaTransparencyGeometry")]
        public IEnumerator SponzaChainCompositesColorWithoutChangingDepthOrMotion() => CaptureSponza(false, transparencyGeometry: true);

        [UnityTest, Category("C5SsgiPreflight")]
        public IEnumerator SponzaRejectsHistoricalSsgiBeforeGuideLeaseWithoutDisablingClassicGi() => CaptureSponza(false, ssgiWitness: true);

        [UnityTest, Category("C5ResetLifecycle")]
        public IEnumerator SponzaRejectedAutoExposureRetainsRROnlyResetWhenFixedReturns() => CaptureSponza(false, resetWitness: true);

        [UnityTest, Category("C5AutomaticExposureHistory")]
        public IEnumerator SponzaObservesAutomaticExposureHistoryWithoutSubmittingRR() => CaptureSponza(false, automaticHistoryWitness: true);

        [UnityTest, Category("C5InheritedAutomaticExposure")]
        public IEnumerator SponzaCopiesVersionedAutomaticExposureToChildWithoutSubmittingRR() =>
            CaptureSponza(false, automaticHistoryWitness: true, inheritedAutomaticWitness: true);

        [UnityTest, Category("C5ExposureInputProof")]
        public IEnumerator SponzaBindsCompletedAutomaticExposureProofAtBeforePostWithoutSubmittingRR() =>
            CaptureSponza(false, automaticHistoryWitness: true, inheritedAutomaticWitness: true, inputProofWitness: true);

        [UnityTest, Category("C5FreshNoisyRTAO")]
        public IEnumerator SponzaNoisyRTAOComposesCurrentTraceWithoutUpdatingClassicHistory() => CaptureSponza(false, aoWitness: true);

        [UnityTest, Category("C5FreshNoisyRTGI")]
        public IEnumerator SponzaPerformanceRtgiReturnsRawLightingWithoutUpdatingHistory() => CaptureSponza(false, giWitness: RayCastingMode.RayTracing);

        [UnityTest, Category("C5FreshNoisyRTGI")]
        public IEnumerator SponzaMixedRtgiUsesScreenHitsAndReturnsRawLightingWithoutUpdatingHistory() => CaptureSponza(false, giWitness: RayCastingMode.Mixed);

        [UnityTest, Category("C5FreshNoisyQualityRTGI")]
        public IEnumerator SponzaQualityRtgiReturnsRawLightingWithoutUpdatingHistory() =>
            CaptureSponza(false, giWitness: RayCastingMode.RayTracing, qualityGi: true);

        [UnityTest, Category("C5FreshNoisyRTSSS")]
        public IEnumerator SponzaRtsssComposesCurrentLightAndRejectsHistoryAcrossBypass() => CaptureSponza(false, rtsssWitness: true);

        [UnityTest, Category("C5MotionSentinel")]
        public IEnumerator SponzaProductionGuideMapsForceNoMotionSentinelsToZeroWithoutEvaluate() => CaptureSponza(false, motionSentinelWitness: true);

        [UnityTest, Category("WholeFrameFreshNoisy")]
        public IEnumerator SponzaComposesAllSupportedRawRayEffectsIntoSameFrameInputWithoutEvaluate() =>
            CaptureSponza(false, aoWitness: true, giWitness: RayCastingMode.RayTracing, rtsssWitness: true, wholeNoisyWitness: true);

        static IEnumerator CaptureSponza(bool fallbackOutput, int batchCapacity = 0, bool rtrWitness = false, bool alphaWitness = false,
            bool ssgiWitness = false, bool resetWitness = false, bool aoWitness = false, RayCastingMode? giWitness = null,
            bool qualityGi = false, bool rtsssWitness = false, bool transparencyGeometry = false, bool descriptorWitness = false,
            bool cameraConstantsWitness = false, bool motionSentinelWitness = false, bool automaticHistoryWitness = false,
            bool inheritedAutomaticWitness = false, bool wholeNoisyWitness = false, bool inputProofWitness = false,
            bool signedCoverageWitness = false)
        {
#if !UNITY_EDITOR
            Assert.Ignore("Production guide shader assets are loaded from the Editor package path in this wiring.");
            yield break;
#else
            const float fixedEv2Multiplier = 1f / (1.2f * 4f);
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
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
            settings.allowDLSSRRPresent = true;
            settings.dlssResolutionMode = DlssResolutionMode.Preset;
            settings.dlssResolutionPreset = DlssResolutionPreset.Quality;
            settings.dlssRRPreset = DlssRRPreset.F;
            var profile = new DlssRRContentProfileSnapshot(rtsssWitness ? 805UL : 1UL, 1, 1,
                DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest | DlssRRRenderableClass.Transparent |
                DlssRRRenderableClass.Sss | (rtsssWitness ? DlssRRRenderableClass.RtSss : 0),
                DlssRRTransparencyPolicy.ColorBeforeTransparency, true, rtsssWitness, true);
            settings.dlssRRUseCustomContentProfile = true;
            settings.dlssRRContentProfileId = profile.ProfileId;
            settings.dlssRRContentProfileVersion = profile.Version;
            settings.dlssRRContentProfileProducerVersion = profile.ProducerVersion;
            settings.dlssRRContentSupportedClasses = profile.SupportedClasses;
            settings.dlssRRContentTransparencyPolicy = profile.TransparencyPolicy;
            settings.dlssRRContentSssGuideExpected = profile.SssGuideExpected;
            settings.dlssRRContentRtSssGuideExpected = profile.RtSssGuideExpected;
            settings.dlssRRContentSpecularHitDistanceExpected = profile.SpecularHitDistanceExpected;
            if (wholeNoisyWitness)
            {
                settings.colorBufferFormat = RenderPipelineSettings.ColorBufferFormat.R16G16B16A16;
                settings.postProcessSettings.bufferFormat = PostProcessBufferFormat.R16G16B16A16;
            }
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend { BatchCapacity = batchCapacity };
            int batchFrame = -1;
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            Scene scene = default;
            AsyncOperation unload = null;
            GameObject volumeObject = null;
            VolumeProfile volumeProfile = null;
            RenderTexture wholeNoisyTarget = null;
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
                sss.rayTracing.Override(rtsssWitness);
                sss.sampleCount.Override(1);
                if (rtsssWitness) data.hasPersistentHistory = true;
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
                if (giWitness.HasValue)
                {
                    data.hasPersistentHistory = true;
                    data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SSGI, true);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SSGI] = true;
                    var gi = volumeProfile.Add<GlobalIllumination>(true);
                    gi.enable.Override(true);
                    gi.tracing.Override(giWitness.Value);
                    gi.mode.Override(qualityGi ? UnityEngine.Rendering.HighDefinition.RayTracingMode.Quality
                        : UnityEngine.Rendering.HighDefinition.RayTracingMode.Performance);
                    if (qualityGi)
                    {
                        gi.sampleCount.Override(2);
                        gi.bounceCount.Override(2);
                    }
                    gi.quality.levelAndOverride = (0, true);
                    gi.fullResolution = true;
                    gi.denoise = true;
                    gi.secondDenoiserPass = true;
                    gi.halfResolutionDenoiser = false;
                }
                if (aoWitness)
                {
                    data.hasPersistentHistory = true;
                    data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SSAO, true);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SSAO] = true;
                    var ao = volumeProfile.Add<ScreenSpaceAmbientOcclusion>(true);
                    ao.rayTracing.Override(true);
                    ao.intensity.Override(2f);
                    ao.quality.levelAndOverride = (0, true);
                    ao.denoise = true;
                    ao.sampleCount = 2;
                }
                exposureOverride = volumeProfile.Add<Exposure>(true);
                exposureOverride.mode.Override(ExposureMode.Fixed);
                exposureOverride.fixedExposure.Override(2f);
                exposureOverride.compensation.Override(0f);
                if (wholeNoisyWitness)
                {
                    wholeNoisyTarget = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGBHalf);
                    camera.targetTexture = wholeNoisyTarget;
                    data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                    foreach (var field in new[] { FrameSettingsField.ShadowMaps, FrameSettingsField.ScreenSpaceShadows })
                    {
                        data.renderingPathCustomFrameSettings.SetEnabled(field, true);
                        data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                    }
                    var sun = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Light>())
                        .Single(light => light.isActiveAndEnabled && light.type == LightType.Directional);
                    EnableDiagnosticShadow(sun);
                    var point = new GameObject("Fresh-noisy punctual witness", typeof(Light)).GetComponent<Light>();
                    point.type = LightType.Point;
                    point.transform.position = camera.transform.position + camera.transform.forward * 4f + camera.transform.up;
                    var pointData = point.gameObject.AddComponent<HDAdditionalLightData>();
                    pointData.range = 12f;
                    pointData.SetIntensity(800f, LightUnit.Lumen);
                    EnableDiagnosticShadow(point);
                }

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
                Assert.IsTrue(service.CertifyContent(cameraId, profile.ProfileId, profile.Version, profile.ProducerVersion, Array.Empty<ulong>()));
                Assert.IsTrue(service.TryGetCoverageProfile(cameraId, out var bound, out int profileCode, out _));
                Assert.AreEqual(0, profileCode);
                Assert.AreEqual(rtsssWitness ? 0x1B1UL : 0xB1UL, (ulong)bound.SupportedClasses);

                camera.enabled = false;
                if (signedCoverageWitness)
                    yield return VerifySignedCoverage(camera, bound);
                else if (ssgiWitness)
                    yield return VerifySsgiSource(camera, cameraId, data);
                else if (alphaWitness)
                    yield return VerifyAlphaWitness(camera, cameraId);
                else if (transparencyGeometry)
                    yield return VerifyTransparencyGeometry(camera, cameraId);
                else if (cameraConstantsWitness)
                    yield return VerifyCameraConstants(camera, cameraId);
                else if (rtrWitness)
                    yield return VerifyRtrWitness(camera, cameraId);
                else if (resetWitness)
                    yield return VerifyResetLifecycle(camera, cameraId);
                else if (automaticHistoryWitness)
                    yield return VerifyAutomaticExposureHistory(camera, cameraId, inheritedAutomaticWitness);
                else if (wholeNoisyWitness)
                    yield return VerifyWholeNoisyFrame(camera, cameraId);
                else if (aoWitness)
                    yield return VerifyRtaoWitness(camera, cameraId);
                else if (giWitness.HasValue)
                    yield return VerifyRtgiWitness(camera, cameraId, giWitness.Value, qualityGi);
                else if (rtsssWitness)
                    yield return VerifyRtsssWitness(camera, cameraId);
                else if (motionSentinelWitness)
                    yield return VerifyMotionSentinel(camera, cameraId);
                else
                    yield return VerifyExistingCapture(camera, cameraId);
            }
            finally
            {
                RRGuideCapture.ProductionFallbackWitnessCamera = null;
                RRGuideCapture.ProductionBatchWitnessCamera = null;
                RRGuideCapture.ProductionBatchWitness = null;
                RRGuideCapture.BeforePostOperands = null;
                RRGuideCapture.UberInput = null;
                RRGuideCapture.ProductionOpaqueWitness = null;
                RRGuideCapture.ProductionTransparencyWitness = null;
                RRGuideCapture.ProductionTransparencyGeometryCamera = null;
                RRPreflight.ExposureObserved = null;
                RRPreflight.IndirectDiffuseObserved = null;
                if (signedCoverageWitness) RRPreflight.CoverageObserved = null;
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
                if (wholeNoisyTarget != null) UnityEngine.Object.Destroy(wholeNoisyTarget);
                QualitySettings.renderPipeline = oldQualityAsset;
                UnityEngine.Object.Destroy(asset);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);

            IEnumerator VerifySignedCoverage(Camera camera, DlssRRContentProfileSnapshot signedProfile)
            {
                const ulong signedClasses = 0xB1UL;
                const uint signedProducers = 0x5Fu;
                int id = camera.GetInstanceID();
                int reportCalls = 0, captureCalls = 0;
                DlssRRGuideCoverageReport report = default;
                RRPreflight.CoverageObserved = (cameraId, coverage) =>
                {
                    if (cameraId != id) return;
                    ++reportCalls;
                    report = coverage;
                };
                RRGuideCapture.ProductionObserved = (hd, capture) =>
                {
                    if (hd.camera != camera) return;
                    ++captureCalls;
                    observed = capture;
                    captureFrame = Time.frameCount;
                };
                RRGuideCapture.ProductionReadback = OnRaw;
                RRGuideCapture.ProductionCoverage = OnCoverage;
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;

                // Only this manual render can enqueue the camera's production readbacks.
                var accepted = Render("RR fallback copy/state restore not validated.");
                var acceptedReport = report;
                Assert.AreEqual(1, captureCalls);
                Assert.NotNull(observed);
                Assert.AreEqual(acceptedReport.FrameIndex, unchecked((uint)captureFrame));
                Assert.AreEqual(signedProfile.ProfileId, acceptedReport.ProfileId);
                Assert.AreEqual(signedProfile.Version, acceptedReport.ProfileVersion);
                Assert.AreEqual(signedClasses, acceptedReport.VisibleClasses, "VisibleClasses is the signed superset, not a per-draw inventory.");
                Assert.Zero(acceptedReport.UnsupportedClasses);
                Assert.Zero(acceptedReport.UnknownRendererCount);
                Assert.Zero(acceptedReport.UnsupportedMaterialCount);
                Assert.Zero(acceptedReport.FailureCode, acceptedReport.FailureReason);
                Assert.IsEmpty(acceptedReport.FailureReason);
                Assert.AreEqual(signedProducers, acceptedReport.RequiredProducerMask);
                Assert.AreEqual(signedProducers, acceptedReport.ReadyProducerMask & signedProducers);
                Assert.AreEqual(signedProducers, (uint)observed.scheduled);

                AsyncGPUReadback.WaitAllRequests();
                Assert.IsNull(error);
                var guideSlots = new[] { Slot.Depth, Slot.MotionVectors, Slot.Albedo, Slot.SpecularAlbedo, Slot.NormalRoughness,
                    Slot.SpecularHitDistance, Slot.ColorBeforeTransparency, Slot.SubsurfaceScattering, Slot.InputColor };
                var maskSlots = new[] { Slot.MotionVectors, Slot.Albedo, Slot.SpecularHitDistance, Slot.ColorBeforeTransparency,
                    Slot.SubsurfaceScattering, Slot.InputColor };
                CollectionAssert.AreEquivalent(guideSlots, raw.Keys);
                CollectionAssert.AreEquivalent(maskSlots, masks.Keys);
                var captureLayout = observed.Layout;
                Assert.IsTrue(captureLayout.valid && captureLayout.sss);
                int pixels = captureLayout.input.x * captureLayout.input.y;
                foreach (var slot in guideSlots)
                {
                    var format = slot == Slot.Depth ? GraphicsFormat.R32_SFloat : captureLayout.Format(slot);
                    Assert.AreEqual(pixels * (int)GraphicsFormatUtility.GetBlockSize(format), raw[slot].Length, slot.ToString());
                }
                foreach (var slot in maskSlots)
                {
                    Assert.AreEqual(pixels, masks[slot].Length, slot.ToString());
                    Assert.IsTrue(masks[slot].All(value => (value & 2) != 0), $"Unwritten production mask pixels: {slot}.");
                }
                Assert.IsTrue(masks[Slot.Albedo].Any(value => value == 3), "No visible Deferred surfaces wrote material guides.");
                Debug.Log($"[C5 signed coverage] camera={id} frame={acceptedReport.FrameIndex} profile={acceptedReport.ProfileId}/{acceptedReport.ProfileVersion} " +
                    $"visible={acceptedReport.VisibleClasses:X} unsupported=0 required={acceptedReport.RequiredProducerMask:X} " +
                    $"ready={acceptedReport.ReadyProducerMask:X} scheduled={(uint)observed.scheduled:X} readbacks={raw.Count}/{masks.Count} " +
                    $"{accepted.ActiveMode}/{accepted.LastExecutionOutcome} evaluate=0");

                // Invalidation clears tracked dynamic state but no longer gates a static profile.
                yield return null;
                service.InvalidateContent(id);
                raw.Clear();
                masks.Clear();
                error = null;
                var reaccepted = Render("RR fallback copy/state restore not validated.");
                var reacceptedReport = report;
                Assert.AreNotEqual(acceptedReport.FrameIndex, reacceptedReport.FrameIndex);
                Assert.AreEqual(signedProfile.ProfileId, reacceptedReport.ProfileId);
                Assert.AreEqual(signedClasses, reacceptedReport.VisibleClasses);
                Assert.Zero(reacceptedReport.FailureCode, reacceptedReport.FailureReason);
                Assert.AreEqual(signedProducers, reacceptedReport.ReadyProducerMask & signedProducers);
                Assert.AreEqual(1, captureCalls);
                Assert.NotNull(observed);
                AsyncGPUReadback.WaitAllRequests();
                Assert.IsNull(error);
                CollectionAssert.AreEquivalent(guideSlots, raw.Keys);
                CollectionAssert.AreEquivalent(maskSlots, masks.Keys);
                Debug.Log($"[C5 signed coverage] camera={id} frame={reacceptedReport.FrameIndex} invalidated: coverage still accepted; " +
                    $"readbacks={raw.Count}/{masks.Count} {reaccepted.ActiveMode}/{reaccepted.LastExecutionOutcome} evaluate=0");

                DlssRRServiceSnapshot Render(string expectedReason)
                {
                    reportCalls = captureCalls = 0;
                    service.RequestRetry(id);
                    uint frame = unchecked((uint)Time.frameCount);
                    camera.enabled = true;
                    try { camera.Render(); }
                    finally { camera.enabled = false; }

                    Assert.AreEqual(1, reportCalls);
                    Assert.AreEqual(frame, report.FrameIndex);
                    Assert.IsFalse(HDCamera.GetOrCreate(camera).IsAnyDLSSEnabled());
                    var state = service.GetCameraSnapshot(id);
                    Assert.AreEqual(expectedReason, state.FailureReason);
                    Assert.AreEqual(DlssRRActiveMode.Off, state.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, state.LastExecutionOutcome);
                    Assert.Zero(state.LastCompletedFrame);
                    Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);
                    return state;
                }
            }

            static void EnableDiagnosticShadow(Light light)
            {
                var data = light.GetComponent<HDAdditionalLightData>();
                light.lightmapBakeType = LightmapBakeType.Realtime;
                data.EnableShadows(true);
                data.useScreenSpaceShadows = true;
                data.useRayTracedShadows = true;
                data.filterTracedShadow = true;
                data.numRayTracingSamples = 1;
            }

            IEnumerator VerifyWholeNoisyFrame(Camera camera, int cameraId)
            {
                var size = new Vector2Int((int)backend.RenderWidth, (int)backend.RenderHeight);
                int pixels = size.x * size.y;
                var folder = System.IO.Path.Combine(Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ??
                    Application.temporaryCachePath, $"SponzaWholeNoisy_{Guid.NewGuid():N}");
                System.IO.Directory.CreateDirectory(folder);
                byte[] previousNoisy = null;
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                for (int sample = 0; sample < 4; ++sample)
                {
                    yield return null;
                    bool noisy = sample == 1 || sample == 2;
                    string lane = noisy ? "NoisyCaptureOverride" : "Classic";
                    var probes = new Dictionary<string, RRBranchProbe>();
                    RRBranchProbe head = null;
                    foreach (var name in new[] { "RTR", "RTAO", "RTGI", "RTSSS", "Shadow", "PunctualShadow", "SSGI", "AreaShadow" })
                    {
                        head = new RRBranchProbe { camera = camera, branch = name, countersOnly = true,
                            noisy = noisy && name != "SSGI" && name != "AreaShadow", paired = head };
                        probes.Add(name, head);
                    }
                    byte[] input = null, composite = null;
                    int sourceFrame = -1;
                    RRGuideCapture.ProductionReadback = (slot, request) =>
                    {
                        if (slot == Slot.InputColor) input = Crop(request);
                    };
                    RRGuideCapture.ProductionReference = (name, request) =>
                    {
                        if (name == "inputSource") composite = Crop(request);
                    };
                    RRGuideCapture.ProductionObserved = (owner, capture) =>
                    {
                        if (owner.camera != camera) return;
                        Assert.AreEqual(-1, sourceFrame, "More than one production capture in this render.");
                        sourceFrame = Time.frameCount;
                        Assert.AreEqual(GraphicsFormat.R16G16B16A16_SFloat, capture.Layout.color);
                        Assert.AreEqual(size, capture.Layout.input);
                        Assert.That(capture.scheduled.HasFlag(RRProducer.Input | RRProducer.HitDistance | RRProducer.RtSss));
                    };
                    var old = RRBranchProbe.current;
                    int frame = Time.frameCount;
                    Debug.Log($"[WholeFrameFreshNoisy] begin {lane} sample={sample} frame={frame}");
                    try
                    {
                        RRBranchProbe.current = head;
                        service.RequestRetry(cameraId);
                        camera.enabled = true;
                        camera.Render();
                    }
                    finally
                    {
                        camera.enabled = false;
                        RRBranchProbe.current = old;
                    }
                    var status = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual("RR fallback copy/state restore not validated.", status.FailureReason);
                    Assert.AreEqual(DlssRRActiveMode.Off, status.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, status.LastExecutionOutcome);
                    Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);
                    Assert.AreEqual(frame, sourceFrame);
                    var rtr = probes["RTR"];
                    var ao = probes["RTAO"];
                    var gi = probes["RTGI"];
                    var sss = probes["RTSSS"];
                    var sun = probes["Shadow"];
                    var point = probes["PunctualShadow"];
                    var ssgi = probes["SSGI"];
                    var area = probes["AreaShadow"];
                    Assert.AreEqual(1, rtr.dispatches, "RTR trace");
                    Assert.AreEqual(1, rtr.rtrAdjustWeightDispatches);
                    Assert.AreEqual(1, ao.dispatches, "RTAO trace");
                    Assert.AreEqual(1, ao.rtaoComposeDispatches);
                    Assert.AreEqual(1, gi.rtgiTraceDispatches);
                    Assert.AreEqual(1, gi.rtgiLightDispatches);
                    Assert.AreEqual(1, sss.rtsssTraceDispatches);
                    Assert.AreEqual(1, sss.rtsssCombineDispatches);
                    Assert.AreEqual(1, sss.rtsssCompositeDraws);
                    foreach (var shadow in new[] { sun, point })
                    {
                        Assert.AreEqual(1, shadow.dispatches, $"{shadow.branch} raw trace");
                        Assert.AreEqual(1, shadow.shadowWrites, $"{shadow.branch} packed write");
                    }
                    Assert.AreNotEqual(sun.shadowSlot, point.shadowSlot);
                    Assert.Zero(area.dispatches + area.shadowWrites + area.areaHistoryWrites);
                    Assert.AreEqual(1, ssgi.indirectDiffuseSelections);
                    Assert.AreEqual("RayTraced", ssgi.indirectDiffuseRoute);
                    Assert.AreEqual("RayTraced", ssgi.predictedIndirectDiffuseRoute);
                    Assert.AreEqual("None", ssgi.antialiasing);
                    Assert.Zero(ssgi.dispatches);
                    if (noisy)
                    {
                        foreach (var probe in probes.Values)
                            Assert.Zero(probe.denoiseCalls + probe.temporalDispatches + probe.historyCopyDispatches +
                                probe.diffuseDispatches + probe.upscaleCalls, probe.branch);
                        Assert.Zero(rtr.rtrTemporalDispatches + rtr.rtrHistoryCopyDispatches + rtr.rtrUpscaleDispatches + gi.rtgiUpscaleDispatches);
                    }
                    else
                    {
                        Assert.Positive(rtr.denoiseCalls + rtr.rtrTemporalDispatches, "Classic RTR must filter");
                        Assert.Positive(ao.denoiseCalls, "Classic RTAO must filter");
                        Assert.Positive(gi.temporalDispatches, "Classic RTGI must filter");
                        Assert.Positive(sss.temporalDispatches, "Classic RTSSS must filter");
                        Assert.Positive(sun.denoiseCalls, "Classic directional shadow must filter");
                        Assert.Positive(point.denoiseCalls, "Classic punctual shadow must filter");
                    }
                    for (int delay = 0; delay < 24 && (input == null || composite == null); ++delay) yield return null;
                    Assert.AreEqual(pixels * 8, input?.Length);
                    CollectionAssert.AreEqual(composite, input, "Independent final HDR composite differs from InputColor.");
                    for (int i = 0; i < input.Length; i += 2)
                        Assert.AreNotEqual(0x7c00, BitConverter.ToUInt16(input, i) & 0x7c00, "Nonfinite HDR composite.");
                    Assert.IsTrue(Enumerable.Range(1, pixels - 1).Any(i =>
                        BitConverter.ToUInt16(input, i * 8) != BitConverter.ToUInt16(input, 0)), "Constant composite.");
                    if (noisy)
                    {
                        if (previousNoisy != null) CollectionAssert.AreNotEqual(previousNoisy, input, "Distinct noisy frames cannot reuse the same composite.");
                        previousNoisy = input;
                    }
                    var prefix = System.IO.Path.Combine(folder, $"{sample}-{lane}-{frame}");
                    System.IO.File.WriteAllBytes(prefix + "-Composite.rgba16f", composite);
                    System.IO.File.WriteAllBytes(prefix + "-InputColor.rgba16f", input);
                    Debug.Log($"[WholeFrameFreshNoisy] {lane} sample={sample} frame={frame} ROI={size.x}x{size.y} " +
                        $"RTR={rtr.dispatches}/{rtr.rtrAdjustWeightDispatches}/{rtr.denoiseCalls} AO={ao.dispatches}/{ao.rtaoComposeDispatches}/{ao.denoiseCalls} " +
                        $"GI={gi.rtgiTraceDispatches}/{gi.rtgiLightDispatches}/{gi.temporalDispatches} SSS={sss.rtsssTraceDispatches}/{sss.rtsssCombineDispatches}/{sss.temporalDispatches} " +
                        $"sun={sun.dispatches}/{sun.shadowWrites}/{sun.denoiseCalls} point={point.dispatches}/{point.shadowWrites}/{point.denoiseCalls} " +
                        $"area=0 SSGI=0 AA=None identicalPixels={pixels} evaluate=0 dir={folder}");
                }

                byte[] Crop(AsyncGPUReadbackRequest request)
                {
                    Assert.IsFalse(request.hasError);
                    Assert.GreaterOrEqual(request.width, size.x);
                    Assert.GreaterOrEqual(request.height, size.y);
                    var source = request.GetData<byte>();
                    var result = new byte[pixels * 8];
                    for (int row = 0; row < size.y; ++row)
                        Unity.Collections.NativeArray<byte>.Copy(source, row * request.width * 8, result, row * size.x * 8, size.x * 8);
                    return result;
                }
            }

            IEnumerator VerifyExistingCapture(Camera camera, int cameraId)
            {
                bool verifyPostInput = fallbackOutput && batchCapacity == 0;
                DlssRRFrameSubmission postFrame = default;
                Texture inputOperand = null, fallbackOperand = null, outputOperand = null, postSource = null, uberSource = null;
                int operandFrame = -1, uberFrame = -1, operandCalls = 0, uberCalls = 0;
                Vector2Int uberSize = default;
                if (verifyPostInput)
                {
                    var cameraData = camera.GetComponent<HDAdditionalCameraData>();
                    foreach (var field in new[] { FrameSettingsField.DepthOfField, FrameSettingsField.MotionBlur,
                                 FrameSettingsField.PaniniProjection, FrameSettingsField.LensFlareDataDriven, FrameSettingsField.CustomPostProcess,
                                 FrameSettingsField.ColorGrading })
                    {
                        cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                        cameraData.renderingPathCustomFrameSettings.SetEnabled(field, field == FrameSettingsField.ColorGrading);
                    }
                    RRGuideCapture.ProductionReference = OnReference;
                    RRGuideCapture.BeforePostOperands = (input, fallback, output, source) =>
                    {
                        ++operandCalls;
                        operandFrame = Time.frameCount;
                        (inputOperand, fallbackOperand, outputOperand, postSource) = (input, fallback, output, source);
                    };
                    RRGuideCapture.UberInput = (id, source, viewport, cmd) =>
                    {
                        if (id != cameraId) return;
                        ++uberCalls;
                        uberFrame = Time.frameCount;
                        uberSource = source;
                        uberSize = viewport;
                        cmd.RequestAsyncReadback(source, 0, 0, viewport.x, 0, viewport.y, 0, 1,
                            result => OnReference("uberInput", result));
                    };
                }
                RRGuideCapture.ProductionReadback = OnRaw;
                if (fallbackOutput)
                    RRGuideCapture.ProductionFallbackWitnessCamera = camera;
                else
                {
                    RRGuideCapture.ProductionCoverage = OnCoverage;
                    RRGuideCapture.ProductionReference = OnReference;
                }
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

                if (descriptorWitness || batchCapacity > 0 || verifyPostInput)
                {
                    RRGuideCapture.ProductionBatchWitnessCamera = camera;
                    RRGuideCapture.ProductionBatchWitness = (hd, viewport, frame) =>
                    {
                        Assert.AreSame(camera, hd.camera);
                        Assert.AreEqual(-1, batchFrame);
                        batchFrame = (int)frame.FrameIndex;
                        if (verifyPostInput)
                        {
                            postFrame = frame;
                            return;
                        }
                        var constants = new DlssRRConstants(null, null, null, null, null, 0, 0, 1, 1,
                            null, null, null, null, 0, 0, 0, 0, true, false, true);
                        var fakeFrame = new DlssRRFrameSubmission(frame.ViewportId, frame.FrameIndex, frame.PreExposure,
                            frame.ExposureScale, constants, frame.Resources, frame.FallbackColor, frame.RrOutput);
                        var request = new DlssRRFrameBatchRequest(1, viewport, fakeFrame, true);
                        if (descriptorWitness)
                        {
                            Assert.IsTrue(request.MatchesFrameResources());
                            Assert.AreEqual(9, frame.Resources.Length);
                            Assert.IsTrue(frame.Resources.Any(resource => resource.Semantic == Slot.SubsurfaceScattering));
                            Assert.IsFalse(frame.Resources.Any(resource => resource.Semantic == Slot.OutputColor || resource.Semantic == Slot.FallbackColor));
                            var slots = frame.Resources.Select(resource => resource.Semantic);
                            Debug.Log($"[C5 descriptor topology] frame={batchFrame} inputs={string.Join(",", slots)} output={frame.RrOutput.Width}x{frame.RrOutput.Height}; no Native handoff");
                            return;
                        }
                        bool committed = service.TryCommitFrameBatch(cameraId, request, out var batch, out _, out var reason);
                        if (batchCapacity == 2)
                        {
                            Assert.IsFalse(committed, reason);
                            Assert.IsNull(batch);
                            Assert.Zero(backend.IssuedBatchTickets);
                            return;
                        }

                        Assert.IsTrue(committed, reason);
                        Assert.AreEqual(3, backend.ReservedBatchTickets);
                        using var handoff = new RRCommandBufferHandoff("RR managed-only cancellation witness");
                        Assert.IsTrue(handoff.TryCancelNeverHanded(() => service.TryCancelUnhandedFrameBatch(batch)));
                        Assert.AreEqual(RRHandoffState.NeverHanded, handoff.State);
                        Assert.IsFalse(handoff.EnteredUnity);
                        Assert.IsFalse(service.TryCancelUnhandedFrameBatch(batch));
                    };
                }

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

                if (descriptorWitness)
                {
                    Assert.AreEqual(captureFrame, batchFrame);
                    Assert.AreEqual(0x5Fu, (uint)observed.scheduled);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome);
                    Assert.AreEqual("RR fallback copy/state restore not validated.", snapshot.FailureReason);
                    Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);
                    AsyncGPUReadback.WaitAllRequests();
                    yield break;
                }
                Assert.AreEqual(cameraId, observedExposureCamera);
                Assert.IsTrue(observedExposureResolved);
                Assert.AreEqual(1f, observedExposureScale);
                Assert.That(Mathf.Abs(observedExposure - fixedEv2Multiplier), Is.LessThan(1e-4f));
                if (batchCapacity > 0)
                {
                    Assert.AreEqual(captureFrame, batchFrame);
                    Assert.AreEqual(1, backend.BatchAttempts);
                    Assert.AreEqual(batchCapacity == 3 ? 3 : 0, backend.IssuedBatchTickets);
                    Assert.AreEqual(batchCapacity == 3 ? 1 : 0, backend.BatchCancellations);
                    Assert.Zero(backend.ReservedBatchTickets);
                    Assert.AreEqual(DlssRRAvailability.Faulted, snapshot.Availability);
                    Debug.Log($"[C5 atomic batch] frame={batchFrame} capacity={batchCapacity} issued={backend.IssuedBatchTickets} " +
                        $"cancelled={backend.BatchCancellations} outcome={snapshot.LastExecutionOutcome}; no Unity events handed off");
                }
                else
                {
                    Assert.AreEqual(-1, snapshot.FailureCode);
                    Assert.AreEqual("RR fallback copy/state restore not validated.", snapshot.FailureReason);
                }

                const RRProducer required = RRProducer.DepthMotion | RRProducer.Deferred | RRProducer.HitDistance |
                    RRProducer.BeforeTransparency | RRProducer.Sss | RRProducer.Input;
                Assert.AreEqual(required, observed.scheduled);
                Assert.AreEqual(RRProducer.Sss, observed.scheduled & (RRProducer.Sss | RRProducer.RtSss));
                Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
                Assert.AreEqual(batchCapacity > 0 ? DlssRRExecutionOutcome.QueueFailed : DlssRRExecutionOutcome.NotSubmitted,
                    snapshot.LastExecutionOutcome);
                Assert.Zero(snapshot.LastCompletedFrame);
                Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts);
                Assert.AreEqual(new Vector2Int((int)backend.RenderWidth, (int)backend.RenderHeight), layout.input);
                Assert.AreEqual(new Vector2Int(camera.pixelWidth, camera.pixelHeight), layout.output);
                Assert.IsTrue(layout.valid);
                Assert.IsTrue(layout.sss);

                if (fallbackOutput)
                {
                    var colorSlots = new[] { Slot.InputColor, Slot.FallbackColor, Slot.OutputColor };
                    for (int i = 0; i < 480 && error == null && (!colorSlots.All(raw.ContainsKey) ||
                        (verifyPostInput && (!references.ContainsKey("uberInput") || !references.ContainsKey("exposureTexture")))); ++i)
                        yield return null;
                    Assert.IsNull(error);
                    foreach (var slot in colorSlots)
                        Assert.IsTrue(raw.ContainsKey(slot), $"Missing readback: {slot}.");
                    var postSize = HDCamera.GetOrCreate(camera).postProcessScreenSize;
                    Assert.AreEqual(layout.output, new Vector2Int((int)postSize.x, (int)postSize.y));
                    Assert.AreEqual(layout.input * 2, layout.output);
                    int bytesPerPixel = (int)GraphicsFormatUtility.GetBlockSize(layout.color);
                    Assert.AreEqual(layout.input.x * layout.input.y * bytesPerPixel, raw[Slot.InputColor].Length);
                    Assert.AreEqual(layout.output.x * layout.output.y * bytesPerPixel, raw[Slot.OutputColor].Length);
                    CollectionAssert.AreEqual(raw[Slot.FallbackColor], raw[Slot.OutputColor]);
                    var input = raw[Slot.InputColor];
                    var output = raw[Slot.OutputColor];
                    bool varies = false;
                    for (int y = 0; y < layout.output.y; ++y)
                    for (int x = 0; x < layout.output.x; ++x)
                    {
                        int src = (y / 2 * layout.input.x + x / 2) * bytesPerPixel;
                        int dst = (y * layout.output.x + x) * bytesPerPixel;
                        for (int b = 0; b < bytesPerPixel; ++b)
                        {
                            if (input[src + b] != output[dst + b])
                                Assert.Fail($"Fallback sampling mismatch at ({x}, {y}), packed byte {b}.");
                            varies |= output[dst + b] != output[b];
                        }
                    }
                    Assert.IsTrue(varies, "The output must not be a uniform clear or sentinel image.");
                    if (verifyPostInput)
                    {
                        Assert.AreEqual(captureFrame, batchFrame);
                        Assert.AreEqual(captureFrame, operandFrame);
                        Assert.AreEqual(captureFrame, uberFrame);
                        Assert.AreEqual(1, operandCalls);
                        Assert.AreEqual(1, uberCalls);
                        Assert.AreEqual(unchecked((uint)cameraId), postFrame.ViewportId);
                        Assert.AreSame(postSource, uberSource);
                        Assert.AreNotSame(outputOperand, uberSource);
                        Assert.AreEqual(layout.output, uberSize);
                        Assert.AreEqual(layout.color, ((RenderTexture)uberSource).graphicsFormat);
                        var inputDesc = postFrame.Resources.Single(resource => resource.Semantic == Slot.InputColor);
                        Assert.Greater(inputDesc.ResourceGeneration, 0ul);
                        Assert.AreEqual(3, new[] { inputDesc.NativeResource, postFrame.FallbackColor.NativeResource,
                            postFrame.RrOutput.NativeResource }.Distinct().Count());
                        CheckOperand(inputDesc, inputOperand, layout.input, Slot.InputColor);
                        CheckOperand(postFrame.FallbackColor, fallbackOperand, layout.output, Slot.FallbackColor);
                        CheckOperand(postFrame.RrOutput, outputOperand, layout.output, Slot.OutputColor);
                        Assert.IsTrue(references.TryGetValue("uberInput", out var consumed), "Missing Uber input readback.");
                        CollectionAssert.AreEqual(output, consumed);
                        Assert.IsTrue(references.TryGetValue("exposureTexture", out var exposureBytes), "Missing exposure readback.");
                        Assert.AreEqual(8, exposureBytes.Length);
                        float gpuExposure = BitConverter.ToSingle(exposureBytes, 0);
                        Assert.AreEqual(observedExposure, postFrame.PreExposure);
                        Assert.AreEqual(1f, postFrame.ExposureScale);
                        Assert.AreEqual(postFrame.PreExposure, gpuExposure);
                        Assert.Zero(backend.BatchAttempts);
                        var dump = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR");
                        if (!string.IsNullOrEmpty(dump))
                        {
                            foreach (var slot in colorSlots)
                                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dump, $"{slot}.raw"), raw[slot]);
                            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dump, "UberInput.raw"), consumed);
                            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dump, "Exposure.raw"), exposureBytes);
                        }
                        Debug.Log($"[C-RT-02 Uber input] camera={cameraId} frame={captureFrame} generation={inputDesc.ResourceGeneration} " +
                            $"format={layout.color} viewport={uberSize} exactPixels={uberSize.x * uberSize.y} " +
                            $"preExposure={postFrame.PreExposure:R} gpuExposure={gpuExposure:R} scale={postFrame.ExposureScale} evaluate=0");

                        void CheckOperand(DlssRRResourceDesc desc, Texture operand, Vector2Int size, Slot slot)
                        {
                            Assert.AreEqual(slot, desc.Semantic);
                            Assert.AreEqual(inputDesc.ResourceGeneration, desc.ResourceGeneration, slot.ToString());
                            Assert.AreEqual((uint)size.x, desc.Width, slot.ToString());
                            Assert.AreEqual((uint)size.y, desc.Height, slot.ToString());
                            Assert.AreEqual(RRInputCapture.Dxgi(layout.color), desc.DxgiFormat, slot.ToString());
                            Assert.AreEqual(size, new Vector2Int(operand.width, operand.height), slot.ToString());
                            Assert.AreEqual(layout.color, ((RenderTexture)operand).graphicsFormat, slot.ToString());
                            Assert.AreNotEqual(IntPtr.Zero, desc.NativeResource, slot.ToString());
                            Assert.AreEqual(desc.NativeResource, operand.GetNativeTexturePtr(), slot.ToString());
                        }
                    }
                    Debug.Log($"[C5 managed fallback] frame={captureFrame}, {layout.input} -> {layout.output}; " +
                        $"{layout.output.x * layout.output.y} matched pixels; viewport/frame attempts=0");
                }
                else
                    yield return VerifyGuideAndExposure(camera, cameraId);
            }

            IEnumerator VerifyMotionSentinel(Camera camera, int cameraId)
            {
                var renderers = scene.GetRootGameObjects()
                    .SelectMany(go => go.GetComponentsInChildren<Renderer>())
                    .Where(r => r.enabled && !r.forceRenderingOff && (camera.cullingMask & (1 << r.gameObject.layer)) != 0 &&
                        r.sharedMaterials.Any(m => m && m.renderQueue < (int)RenderQueue.Transparent))
                    .ToArray();
                Assert.Greater(renderers.Length, 0, "No opaque renderer for the ForceNoMotion production witness.");
                var modes = renderers.Select(r => r.motionVectorGenerationMode).ToArray();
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
                try
                {
                    foreach (var renderer in renderers)
                        renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                    service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                    service.RequestRetry(cameraId);
                    camera.enabled = true;
                    camera.Render();
                    camera.enabled = false;

                    Assert.IsNotNull(observed, "Production guide capture was not recorded for ForceNoMotion.");
                    Assert.AreEqual(Time.frameCount, captureFrame);
                    Assert.IsTrue((observed.scheduled & RRProducer.DepthMotion) != 0, "DepthMotion guide was not scheduled.");
                    for (int i = 0; i < 480 && error == null && (!masks.ContainsKey(Slot.MotionVectors) ||
                        !raw.ContainsKey(Slot.MotionVectors) || !references.ContainsKey("resolvedMotion")); ++i)
                        yield return null;
                    Assert.IsNull(error);
                    Assert.IsTrue(masks.TryGetValue(Slot.MotionVectors, out var mask), "Missing MV guide mask.");
                    Assert.IsTrue(raw.TryGetValue(Slot.MotionVectors, out var guide), "Missing MV guide raw.");
                    Assert.IsTrue(references.TryGetValue("resolvedMotion", out var source), "Missing resolved MV reference.");
                    int pixels = layout.input.x * layout.input.y;
                    Assert.AreEqual(pixels, mask.Length);
                    Assert.AreEqual(pixels * 4, guide.Length);
                    Assert.AreEqual(pixels * 4, source.Length);
                    int sentinels = 0, zeroed = 0, ordinary = 0, mismatches = 0;
                    var sentinelMask = new byte[pixels];
                    for (int i = 0; i < pixels; ++i)
                    {
                        uint sourceBits = BitConverter.ToUInt32(source, i * 4);
                        bool sentinel = Mathf.HalfToFloat((ushort)(sourceBits & 0xffff)) > 1f;
                        uint guideBits = BitConverter.ToUInt32(guide, i * 4);
                        if (sentinel)
                        {
                            ++sentinels;
                            sentinelMask[i] = 1;
                            if (mask[i] == 7 && guideBits == 0) ++zeroed;
                            else ++mismatches;
                        }
                        else
                        {
                            ++ordinary;
                            if (mask[i] != 3 || guideBits != sourceBits) ++mismatches;
                        }
                    }
                    Assert.Greater(sentinels, 0, "No ForceNoMotion sentinel was written by the production camera.");
                    Assert.Greater(ordinary, 0, "The whole frame unexpectedly consisted of ForceNoMotion sentinels.");
                    Assert.AreEqual(sentinels, zeroed, "A ForceNoMotion sentinel was not mapped to exact zero.");
                    Assert.Zero(mismatches, "Resolved MV to production guide mismatch.");
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome);
                    Assert.AreEqual("RR fallback copy/state restore not validated.", snapshot.FailureReason);
                    Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);
                    var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                    var dir = System.IO.Path.Combine(root, $"WPG_ForceNoMotion_{cameraId}_{captureFrame}_{Guid.NewGuid():N}");
                    System.IO.Directory.CreateDirectory(dir);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "ResolvedMotion.raw"), source);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "GuideMotion.raw"), guide);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "Sentinel.mask"), sentinelMask);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "Mask.raw"), mask);
                    Debug.Log($"[C5 MV sentinel] frame={captureFrame} input={layout.input} opaqueRenderers={renderers.Length} " +
                        $"sentinels={sentinels} ordinary={ordinary} mismatches={mismatches} " +
                        $"{snapshot.ActiveMode}/{snapshot.LastExecutionOutcome} evaluate=0 dir={dir}");
                }
                finally
                {
                    for (int i = 0; i < renderers.Length; ++i)
                        if (renderers[i] != null) renderers[i].motionVectorGenerationMode = modes[i];
                }
            }

            IEnumerator VerifyAutomaticExposureHistory(Camera camera, int id, bool inherited)
            {
                var hd = HDCamera.GetOrCreate(camera);
                int observations = 0, ready = 0, previousFrame = -1;
                int? writerFrame = null;
                float? multiplier = null;
                float? independentMultiplier = null;
                bool expectCompleted = SystemInfo.supportsGraphicsFence;
#if UNITY_EDITOR_WIN
                if (HDCamera.RRExposureFenceWitness.enabled)
                {
                    Assert.AreEqual(RRResult.Ok, NativeRREditorHost.glx_rr_editor_host_reset(),
                        "Reset the native device observation before the exposure witness.");
                    using (var commands = new CommandBuffer { name = "C5 Native device observation" })
                    {
                        Assert.IsTrue(HDCamera.RRExposureFenceWitness.RecordDeviceObservation(commands));
                        Graphics.ExecuteCommandBuffer(commands);
                    }
                    int status = -1;
                    ulong observedGeneration = 0;
                    for (int delay = 0; delay < 24; ++delay)
                    {
                        yield return null;
                        status = HDCamera.RRExposureFenceWitness.glx_rr_get_host_device_generation(out observedGeneration);
                        if (status == 0) break;
                    }
                    Assert.AreEqual(0, status, "Native exposure witness could not confirm the Unity device fence.");
                    Assert.That(observedGeneration, Is.GreaterThan(0UL));
                    expectCompleted = true;
                }
#endif
                if (inherited)
                {
#if UNITY_EDITOR_WIN
                    Assert.IsTrue(HDCamera.RRExposureFenceWitness.enabled, "Run the inherited witness with the dedicated Native fence.");
#else
                    Assert.Ignore("The dedicated Native fence requires a Windows Editor.");
#endif
                    yield return VerifyInheritedAutomaticExposure(camera, id);
                    yield break;
                }
                exposureOverride.mode.Override(ExposureMode.AutomaticHistogram);
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                HDRenderPipeline.rrAutomaticExposureObserved = (candidate, frame, value) =>
                {
                    if (candidate.camera != camera) return;
                    ++observations;
                    writerFrame = frame;
                    multiplier = value;
                };
                try
                {
                    for (int sample = 0; sample < 6; ++sample)
                    {
                        if (sample == 0 || sample == 5) hd.resetPostProcessingHistory = true;
                        int before = observations;
                        service.RequestRetry(id);
                        camera.enabled = true;
                        try { camera.Render(); }
                        finally { camera.enabled = false; }
                        Assert.AreEqual(before + 1, observations);
                        if (sample == 0 || sample == 5)
                        {
                            Assert.IsNull(writerFrame, "Reset cannot use history for the immediate exposure pass.");
                            Assert.IsNull(multiplier);
                        }
                        else
                        {
                            Assert.AreEqual(previousFrame, writerFrame, "Only the writer of the bound history slot is eligible.");
                            Assert.AreEqual(expectCompleted, multiplier.HasValue, "Unexpected producer completion at preflight.");
                            Assert.AreEqual(independentMultiplier, multiplier, "The versioned snapshot differs from the independent GPU texel readback.");
                            if (multiplier.HasValue) ++ready;
                        }
                        var snapshot = service.GetCameraSnapshot(id);
                        Assert.AreEqual("RR current-frame exposure unavailable or invalid.", snapshot.FailureReason);
                        Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
                        Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome);
                        Debug.Log($"[C5 automatic exposure history] frame={Time.frameCount} writer={writerFrame} ready={multiplier.HasValue} multiplier={multiplier:R}");
                        previousFrame = Time.frameCount;
                        if (expectCompleted && sample < 4)
                        {
                            var readback = AsyncGPUReadback.Request(hd.currentExposureTextures.previous.rt, 0);
                            AsyncGPUReadback.WaitAllRequests();
                            Assert.IsTrue(readback.done && !readback.hasError);
                            independentMultiplier = readback.GetData<float>()[0];
                            HDCamera.RRExposureWrite pending = null;
                            for (int delay = 0; delay < 24; ++delay)
                            {
                                yield return null;
                                pending = hd.GetRRExposureWriteForNextInput();
                                if (pending?.completedMultiplier != null) break;
                            }
                            Assert.AreEqual(previousFrame, pending?.frame, "The written slot changed while the camera was idle.");
                            Assert.AreEqual(independentMultiplier, pending?.completedMultiplier,
                                $"Producer evidence not ready after 24 idle frames (graphics fence support: {SystemInfo.supportsGraphicsFence}).");
#if UNITY_EDITOR_WIN
                            if (HDCamera.RRExposureFenceWitness.enabled)
                            {
                                Assert.IsTrue(pending.TryGetNativeFence(out var target, out var completed));
                                Assert.That(target, Is.GreaterThan(0UL));
                                Assert.That(completed, Is.GreaterThanOrEqualTo(target).And.LessThan(ulong.MaxValue));
                                Debug.Log($"[C5 native exposure fence] camera={id} history={pending.historyGeneration} version={pending.contentVersion} writer={pending.frame} target={target} completed={completed} multiplier={independentMultiplier:R}");
                            }
#endif
                        }
                        else yield return null;
                    }
                    Assert.AreEqual(expectCompleted ? 4 : 0, ready);
                    Assert.Zero(backend.BatchAttempts);
                    Assert.Zero(backend.FrameAttempts);
                    Debug.Log($"[C5 automatic exposure history] fence-confirmed and GPU texel matched={ready}/4; SDK evaluate=0");
                }
                finally { HDRenderPipeline.rrAutomaticExposureObserved = null; }
            }

            IEnumerator VerifyInheritedAutomaticExposure(Camera parent, int id)
            {
                var parentHd = HDCamera.GetOrCreate(parent);
                var wasPersistent = parentHd.isPersistent;
                var childObject = new GameObject("C5 automatic exposure child", typeof(Camera), typeof(HDAdditionalCameraData));
                var child = childObject.GetComponent<Camera>();
                var childTarget = new RenderTexture(64, 64, 24);
                var childHd = HDCamera.GetOrCreate(child);
                int observed = 0;
                int? observedWriter = null;
                float? observedMultiplier = null;
#if UNITY_EDITOR_WIN
                var inputProofs = new System.Collections.Generic.Dictionary<(Camera, int), HDCamera.RRExposureInputProof>();
                if (inputProofWitness)
                    HDRenderPipeline.rrExposureInputProofObserved = (consumer, frame, proof) =>
                    {
                        if (consumer == parentHd || consumer == childHd) inputProofs.Add((consumer.camera, frame), proof);
                    };
#endif
                HDRenderPipeline.rrAutomaticExposureObserved = (candidate, frame, multiplier) =>
                {
                    if (candidate.camera != parent) return;
                    Assert.AreSame(parentHd, candidate, "The HDRP camera and history must stay alive between manual renders.");
                    ++observed;
                    observedWriter = frame;
                    observedMultiplier = multiplier;
                };
                try
                {
                    parentHd.isPersistent = childHd.isPersistent = true;
                    child.CopyFrom(parent);
                    child.enabled = false;
                    child.targetTexture = childTarget;
                    child.cullingMask = 0;
                    var data = childObject.GetComponent<HDAdditionalCameraData>();
                    data.customRenderingSettings = true;
                    data.hasPersistentHistory = true;
                    data.xrRendering = false;
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.ExposureControl] = true;
                    data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.ExposureControl, true);
                    if (inputProofWitness)
                    {
                        data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.Postprocess] = true;
                        data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.Postprocess, true);
                    }
                    foreach (var field in new[] { FrameSettingsField.RayTracing, FrameSettingsField.SSR, FrameSettingsField.SSGI })
                    {
                        data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                        data.renderingPathCustomFrameSettings.SetEnabled(field, false);
                    }
                    var fixedSlots = new System.Collections.Generic.Dictionary<RTHandle, byte[]>();
                    for (int sample = 0; sample < 2; ++sample)
                    {
                        yield return null;
                        Render(child, $"child fixed baseline {sample}");
                        Assert.IsTrue(childHd.exposureControlFS);
                        Assert.IsFalse(childHd.frameSettings.IsEnabled(FrameSettingsField.RayTracing));
                        var slot = childHd.currentExposureTextures.current;
                        yield return ReadTexels("child fixed baseline", values => fixedSlots.Add(slot, values[0]), slot);
                    }

                    exposureOverride.mode.Override(ExposureMode.AutomaticHistogram);
                    service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                    parentHd.resetPostProcessingHistory = true;
                    yield return null;
                    int writerFrame = Time.frameCount;
                    RenderParent("parent reset reduction");
                    Assert.AreEqual(1, observed);
                    Assert.IsNull(observedWriter);
                    Assert.IsNull(observedMultiplier);
                    HDCamera.RRExposureWrite sourceWrite = null;
                    for (int delay = 0; delay < 24; ++delay)
                    {
                        yield return null;
                        sourceWrite = parentHd.GetRRExposureWriteForNextInput();
                        if (sourceWrite?.completedMultiplier != null) break;
                    }
                    Assert.IsNotNull(sourceWrite?.completedMultiplier, "The source reduction did not complete.");
                    Assert.AreEqual(writerFrame, sourceWrite.frame);
                    Assert.AreSame(parentHd, sourceWrite.owner);
#if UNITY_EDITOR_WIN
                    if (inputProofWitness)
                        Assert.IsNull(inputProofs[(parent, writerFrame)], "The actual cut frame cannot bind the older history multiplier.");
#endif
                    var source = sourceWrite.target;
                    byte[] written = null;
                    yield return ReadTexels("parent source texel", values => written = values[0], source);
                    Assert.AreEqual(BitConverter.ToSingle(written, 0), sourceWrite.completedMultiplier.Value);
#if UNITY_EDITOR_WIN
                    Assert.IsTrue(sourceWrite.TryGetNativeFence(out var fence, out var completed));
                    Assert.That(completed, Is.GreaterThanOrEqualTo(fence).And.LessThan(ulong.MaxValue));
#endif

                    int nextFrame = Time.frameCount;
                    RenderParent("parent opposite-slot reduction");
                    Assert.AreEqual(2, observed);
                    Assert.AreEqual(writerFrame, observedWriter);
                    Assert.AreEqual(sourceWrite.completedMultiplier, observedMultiplier);
                    Assert.AreSame(source, parentHd.currentExposureTextures.current);
                    Assert.AreNotSame(source, parentHd.currentExposureTextures.previous);
#if UNITY_EDITOR_WIN
                    if (inputProofWitness)
                    {
                        var own = RequireInputProof(parent, nextFrame, parentHd, sourceWrite, source);
                        Assert.IsFalse(own.inherited);
                        Assert.IsTrue(own.Matches(source, null, null));
                        Assert.IsFalse(own.Matches(parentHd.currentExposureTextures.previous, null, null));
                    }
#endif
                    HDCamera.RRExposureWrite nextWrite = null;
                    for (int delay = 0; delay < 24; ++delay)
                    {
                        yield return null;
                        nextWrite = parentHd.GetRRExposureWriteForNextInput();
                        if (nextWrite?.completedMultiplier != null) break;
                    }
                    Assert.IsNotNull(nextWrite?.completedMultiplier, "The opposite-slot reduction did not complete.");
                    Assert.AreEqual(nextFrame, nextWrite.frame);
                    Assert.AreEqual(sourceWrite.historyGeneration, nextWrite.historyGeneration);
                    Assert.That(nextWrite.contentVersion, Is.GreaterThan(sourceWrite.contentVersion));
                    Assert.AreSame(parentHd.currentExposureTextures.previous, nextWrite.target);

                    childHd.SetParentCamera(parentHd, false, 0f);
                    int childFrame = Time.frameCount;
                    Render(child, "child inherited copy");
                    var bound = childHd.currentExposureTextures.current;
                    Assert.AreSame(source, childHd.currentExposureTextures.parent);
                    Assert.AreNotSame(source, bound);
                    Assert.AreSame(sourceWrite, childHd.GetRRExposureWriteForCurrentInput(bound));
                    Assert.IsNull(childHd.GetRRExposureWriteForCurrentInput(source));
#if UNITY_EDITOR_WIN
                    HDCamera.RRExposureInputProof inheritedProof = null;
                    if (inputProofWitness)
                    {
                        inheritedProof = RequireInputProof(child, childFrame, childHd, sourceWrite, bound);
                        Assert.IsTrue(inheritedProof.inherited);
                        Assert.IsTrue(inheritedProof.Matches(bound, source, bound));
                        Assert.IsFalse(inheritedProof.Matches(bound, null, null), "An unrecorded copy is not a proof.");
                        Assert.IsFalse(inheritedProof.Matches(bound, nextWrite.target, bound), "The completed opposite slot cannot certify this copy.");
                        Assert.IsFalse(inheritedProof.Matches(bound, source, source), "The parent is not the actual child destination.");
                        uint frameIndex = unchecked((uint)childFrame);
                        ulong device = inheritedProof.deviceGeneration;
                        float multiplier = inheritedProof.preExposure;
                        bool CanSubmit(HDCamera consumer, uint frame, ulong generation, float preExposure, float scale, RTHandle copySource) =>
                            inheritedProof.AuthorizesSubmission(consumer, frame, generation, preExposure, scale, bound, copySource, bound);
                        Assert.IsTrue(CanSubmit(childHd, frameIndex, device, multiplier, 1f, source));
                        Assert.IsFalse(CanSubmit(parentHd, frameIndex, device, multiplier, 1f, source));
                        Assert.IsFalse(CanSubmit(childHd, frameIndex + 1, device, multiplier, 1f, source));
                        Assert.IsFalse(CanSubmit(childHd, frameIndex, device ^ 1UL, multiplier, 1f, source));
                        Assert.IsFalse(CanSubmit(childHd, frameIndex, device, multiplier * 2f, 1f, source));
                        Assert.IsFalse(CanSubmit(childHd, frameIndex, device, multiplier, 2f, source));
                        Assert.IsFalse(CanSubmit(childHd, frameIndex, device, multiplier, 1f, nextWrite.target));
                    }
#endif
                    Assert.IsTrue(fixedSlots.TryGetValue(bound, out var fixedChild), "The actual child destination was not seeded.");
                    byte[][] postCopy = null;
                    yield return ReadTexels("parent and child after copy", values => postCopy = values, source, bound);
                    CollectionAssert.AreEqual(written, postCopy[0]);
                    byte[] copied = postCopy[1];
                    CollectionAssert.AreEqual(written, copied);
                    CollectionAssert.AreNotEqual(fixedChild, copied);
#if UNITY_EDITOR_WIN
                    Debug.Log($"[C5 inherited automatic GPU copy] parent={id} child={child.GetInstanceID()} childFrame={childFrame} " +
                        $"history={sourceWrite.historyGeneration} sourceVersion={sourceWrite.contentVersion} sourceWriter={writerFrame} " +
                        $"oppositeVersion={nextWrite.contentVersion} oppositeWriter={nextFrame} target={fence} completed={completed} " +
                        $"multiplier={sourceWrite.completedMultiplier.Value:R} texelBytes={BitConverter.ToString(copied)} evaluate=0");
#endif
#if UNITY_EDITOR_WIN
                    if (inputProofWitness)
                    {
                        Assert.AreEqual(BitConverter.ToSingle(copied, 0), inheritedProof.preExposure);
                        Assert.IsFalse(inheritedProof.Matches(bound, source, bound), "A previous frame's proof cannot be reused.");
                        childHd.SetParentCamera(parentHd, true, inheritedProof.preExposure);
                        int fetchedFrame = Time.frameCount;
                        Render(child, "child fetched exposure without parent copy");
                        Assert.IsNull(inputProofs[(child, fetchedFrame)], "The exact same scalar fetched without the copy cannot qualify.");
                        childHd.SetParentCamera(parentHd, false, 0f);
                        yield return null;
                        parentHd.resetPostProcessingHistory = true;
                        int cutFrame = Time.frameCount;
                        Render(child, "child of parent with pending cut");
                        Assert.IsNull(inputProofs[(child, cutFrame)]);
                        Debug.Log("[C5 BeforePost exposure proof] matched source/copy/bound texel; rejected cut, expired frame, wrong slots and fetched scalar; evaluate=0");
                    }
#endif
                    parentHd.resetPostProcessingHistory = true;
                    Assert.IsNull(childHd.GetRRExposureWriteForCurrentInput(bound), "A pending parent cut cannot supply exposure proof.");
                    Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);
                }
                finally
                {
#if UNITY_EDITOR_WIN
                    if (inputProofWitness) HDRenderPipeline.rrExposureInputProofObserved = null;
#endif
                    HDRenderPipeline.rrAutomaticExposureObserved = null;
                    parentHd.isPersistent = wasPersistent;
                    childHd.SetParentCamera(null, false, 0f);
                    UnityEngine.Object.Destroy(childObject);
                    UnityEngine.Object.Destroy(childTarget);
                }

#if UNITY_EDITOR_WIN
                HDCamera.RRExposureInputProof RequireInputProof(Camera consumer, int frame, HDCamera camera,
                    HDCamera.RRExposureWrite writer, RTHandle bound)
                {
                    Assert.IsTrue(inputProofs.TryGetValue((consumer, frame), out var proof), "Missing actual BeforePost observation.");
                    Assert.IsNotNull(proof, "BeforePost did not validate the bound exposure source.");
                    Assert.AreSame(camera, proof.consumer);
                    Assert.AreEqual(camera.cameraFrameCount, proof.cameraFrame);
                    Assert.AreEqual(frame, proof.frame);
                    Assert.AreSame(writer, proof.writer);
                    Assert.AreSame(bound, proof.bound);
                    Assert.AreSame(bound.rt, proof.boundTexture);
                    Assert.AreEqual(writer.completedMultiplier, proof.preExposure);
                    Assert.That(proof.deviceGeneration, Is.GreaterThan(0UL));
                    Assert.That(proof.writeTicket, Is.GreaterThan(0));
                    Assert.That(proof.fenceTarget, Is.GreaterThan(0UL));
                    Assert.That(proof.fenceCompleted, Is.GreaterThanOrEqualTo(proof.fenceTarget).And.LessThan(ulong.MaxValue));
                    Debug.Log($"[C5 bound input] consumer={consumer.GetInstanceID()} frame={frame} bound={bound.rt.GetInstanceID()} " +
                        $"writer={writer.owner.camera.GetInstanceID()}/{writer.frame} source={writer.texture.GetInstanceID()} " +
                        $"history={writer.historyGeneration} version={writer.contentVersion} device={proof.deviceGeneration} " +
                        $"ticket={proof.writeTicket} fence={proof.fenceTarget}/{proof.fenceCompleted} multiplier={proof.preExposure:R}");
                    return proof;
                }
#endif

                void RenderParent(string phase)
                {
                    service.RequestRetry(id);
                    Render(parent, phase);
                    var snapshot = service.GetCameraSnapshot(id);
                    Assert.AreEqual("RR current-frame exposure unavailable or invalid.", snapshot.FailureReason);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome);
                }

                static void Render(Camera camera, string phase)
                {
                    Debug.Log($"[C5 inherited phase] {phase} begin frame={Time.frameCount}");
                    camera.enabled = true;
                    try { camera.Render(); }
                    finally { camera.enabled = false; }
                    Debug.Log($"[C5 inherited phase] {phase} returned frame={Time.frameCount}");
                }

                static IEnumerator ReadTexels(string phase, Action<byte[][]> observe, params RTHandle[] handles)
                {
                    Debug.Log($"[C5 inherited phase] {phase} readback begin frame={Time.frameCount}");
                    var results = new byte[handles.Length][];
                    var requests = new AsyncGPUReadbackRequest[handles.Length];
                    for (int i = 0; i < handles.Length; ++i)
                    {
                        Assert.IsNotNull(handles[i]?.rt);
                        Assert.AreEqual(1, handles[i].rt.width);
                        Assert.AreEqual(1, handles[i].rt.height);
                        requests[i] = AsyncGPUReadback.Request(handles[i].rt, 0);
                    }
                    int remaining = handles.Length;
                    for (int delay = 0; delay < 24 && remaining > 0; ++delay)
                    {
                        for (int i = 0; i < requests.Length; ++i)
                        {
                            if (results[i] != null || !requests[i].done) continue;
                            Assert.IsFalse(requests[i].hasError, phase);
                            results[i] = requests[i].GetData<byte>().ToArray();
                            Assert.AreEqual(8, results[i].Length, phase);
                            --remaining;
                        }
                        if (remaining > 0) yield return null;
                    }
                    Assert.Zero(remaining, $"{phase} readback timed out.");
                    observe(results);
                    Debug.Log($"[C5 inherited phase] {phase} readback complete frame={Time.frameCount}");
                }
            }

            IEnumerator VerifyResetLifecycle(Camera camera, int id)
            {
                int observations = 0;
                RRPreflight.ExposureObserved = (cameraId, pre, scale, resolved, reset) =>
                {
                    if (cameraId != id) return;
                    ++observations;
                    observedExposureResolved = resolved;
                    observedExposureReset = reset;
                };
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                var hd = HDCamera.GetOrCreate(camera);
                const string fallback = "RR fallback copy/state restore not validated.";
                DlssRRFrameBatch warmup = null;
                backend.BatchCapacity = 3;
                RRGuideCapture.ProductionFallbackWitnessCamera = camera;
                RRGuideCapture.ProductionBatchWitnessCamera = camera;
                RRGuideCapture.ProductionBatchWitness = (candidate, viewport, frame) =>
                {
                    Assert.AreSame(camera, candidate.camera);
                    var request = new DlssRRFrameBatchRequest(1, viewport, frame, true).WithReset();
                    Assert.True(service.TryCommitFrameBatch(id, request, out warmup, out _, out var reason), reason);
                    RRGuideCapture.ProductionFallbackWitnessCamera = null;
                    RRGuideCapture.ProductionBatchWitnessCamera = null;
                    RRGuideCapture.ProductionBatchWitness = null;
                };
                Render("candidate warmup", true, true, true, fallback, DlssRRExecutionOutcome.Queued);
                Assert.NotNull(warmup);
                backend.SimulateRecordedBatch(warmup);
                foreach (var ticket in new[] { warmup.Create, warmup.Allocate, warmup.Evaluate })
                {
                    Assert.True(service.TryGetSubmissionResult(ticket.SubmissionId, out var result, out _, out _));
                    Assert.AreEqual(DlssRRExecutionOutcome.Success, result);
                }
                Assert.False(service.HasPendingFrameReset(id));
                yield return null;
                Render("fixed baseline", true, false, false, fallback);
                yield return null;
                exposureOverride.mode.Override(ExposureMode.AutomaticHistogram);
                Render("automatic rejected", false, true, true, "RR current-frame exposure unavailable or invalid.");
                yield return null;
                exposureOverride.mode.Override(ExposureMode.Fixed);
                Render("fixed restored", true, false, true, fallback);
                yield return null;
                hd.resetPostProcessingHistory = true;
                Render("explicit HDRP reset", true, true, true, fallback);
                Assert.AreEqual(1, backend.BatchAttempts, "Only the fake warmup may reserve a batch.");
                Assert.AreEqual(3, backend.IssuedBatchTickets);
                Assert.Zero(backend.ReservedBatchTickets);
                Assert.Zero(backend.ViewportAttempts);
                Assert.Zero(backend.FrameAttempts);

                void Render(string phase, bool resolved, bool preflightReset, bool rrReset, string reason,
                    DlssRRExecutionOutcome expectedOutcome = DlssRRExecutionOutcome.NotSubmitted)
                {
                    int previousObservations = observations;
                    service.RequestRetry(id);
                    camera.enabled = true;
                    camera.Render();
                    camera.enabled = false;
                    Assert.AreEqual(previousObservations + 1, observations, phase);
                    Assert.AreEqual(resolved, observedExposureResolved, phase);
                    Assert.AreEqual(preflightReset, observedExposureReset, phase);
                    Assert.AreEqual(rrReset, service.HasPendingFrameReset(id), phase);
                    Assert.IsFalse(hd.resetPostProcessingHistory, phase);
                    var snapshot = service.GetCameraSnapshot(id);
                    Assert.AreEqual(reason, snapshot.FailureReason, phase);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase);
                    Assert.AreEqual(expectedOutcome, snapshot.LastExecutionOutcome, phase);
                    Debug.Log($"[C5 reset lifecycle] {phase}: frame={Time.frameCount} resolved={resolved} preflightReset={preflightReset} " +
                        $"pendingRRReset={rrReset} hdrpResetAfterPost={hd.resetPostProcessingHistory} {snapshot.ActiveMode}/{snapshot.LastExecutionOutcome}");
                }
            }

            IEnumerator VerifySsgiSource(Camera camera, int id, HDAdditionalCameraData data)
            {
                var gi = volumeProfile.Add<GlobalIllumination>(true);
                gi.enable.Override(true);
                gi.mode.Override(UnityEngine.Rendering.HighDefinition.RayTracingMode.Performance);
                gi.fullResolutionSS.Override(false);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SSGI] = true;
                data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SSGI, true);
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var resourcesField = typeof(HDRenderPipeline).GetField("m_RRGuideResources", flags);
                var serialField = typeof(RRGuideResources).GetField("m_Serial", flags);
                var pipeline = RenderPipelineManager.currentPipeline;
                ulong LeaseSerial() => resourcesField.GetValue(pipeline) is RRGuideResources resources ? (ulong)serialField.GetValue(resources) : 0;
                foreach (var phase in SsgiPhases())
                {
                    yield return null;
                    gi.tracing.Override(phase.tracing);
                    gi.enable.Override(phase.enabled);
                    data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.RayTracing, phase.dxr);
                    if (phase.cold)
                        HDCamera.GetOrCreate(camera).colorPyramidHistoryIsValid = false;
                    int observedFrame = -1;
                    IndirectDiffuseMode actual = IndirectDiffuseMode.Off, withHistory = IndirectDiffuseMode.Off;
                    RRPreflight.IndirectDiffuseObserved = (hd, mode, predicted) =>
                    {
                        if (hd.camera != camera) return;
                        observedFrame = Time.frameCount;
                        actual = mode;
                        withHistory = predicted;
                    };
                    var rtgi = new RRBranchProbe { camera = camera, branch = "RTGI" };
                    var probe = new RRBranchProbe { camera = camera, branch = "SSGI", paired = rtgi };
                    var oldProbe = RRBranchProbe.current;
                    ulong leaseBefore = LeaseSerial();
                    try
                    {
                        RRBranchProbe.current = probe;
                        if (!phase.enabled)
                            service.RequestRetry(id);
                        camera.enabled = true;
                        camera.Render();
                    }
                    finally
                    {
                        camera.enabled = false;
                        RRBranchProbe.current = oldProbe;
                    }
                    Assert.AreEqual(Time.frameCount, observedFrame, phase.name);
                    Assert.AreEqual(phase.actual, actual, phase.name);
                    Assert.AreEqual(phase.withHistory, withHistory, phase.name);
                    int ssgi = actual == IndirectDiffuseMode.ScreenSpace ? 1 : 0;
                    Assert.AreEqual(ssgi, probe.dispatches, phase.name);
                    Assert.AreEqual(ssgi, probe.denoiseCalls, phase.name);
                    Assert.AreEqual(ssgi, probe.upscaleCalls, phase.name);
                    Assert.AreEqual(actual == IndirectDiffuseMode.RayTraced ? 1 : 0, rtgi.rtgiTraceDispatches, phase.name);
                    var snapshot = service.GetCameraSnapshot(id);
                    Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode, phase.name);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase.name);
                    bool historical = withHistory == IndirectDiffuseMode.ScreenSpace;
                    Assert.AreEqual(historical ? "RR does not support screen-space GI that uses previous-frame color." :
                        "RR fallback copy/state restore not validated.", snapshot.FailureReason, phase.name);
                    ulong leaseAfter = LeaseSerial();
                    Assert.AreEqual(historical ? leaseBefore : leaseBefore + 1, leaseAfter, phase.name);
                    Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);
                    Debug.Log($"[C5 SSGI preflight] {phase.name} frame={observedFrame} actual={actual} withValidHistory={withHistory} " +
                        $"lease={leaseBefore}->{leaseAfter} trace/denoise/upscale={probe.dispatches}/{probe.denoiseCalls}/{probe.upscaleCalls} " +
                        $"rtgiTrace={rtgi.rtgiTraceDispatches} {snapshot.ActiveMode}/{snapshot.LastExecutionOutcome} evaluate=0");
                    AsyncGPUReadback.WaitAllRequests();
                }
            }

            static IEnumerable<(string name, bool enabled, RayCastingMode tracing, bool dxr, bool cold,
                IndirectDiffuseMode actual, IndirectDiffuseMode withHistory)> SsgiPhases()
            {
                yield return ("cold SSGI", true, RayCastingMode.RayMarching, true, true, IndirectDiffuseMode.Off, IndirectDiffuseMode.ScreenSpace);
                yield return ("warm SSGI", true, RayCastingMode.RayMarching, true, false, IndirectDiffuseMode.ScreenSpace, IndirectDiffuseMode.ScreenSpace);
                yield return ("cold DXR fallback", true, RayCastingMode.RayTracing, false, true, IndirectDiffuseMode.Off, IndirectDiffuseMode.ScreenSpace);
                yield return ("warm DXR fallback", true, RayCastingMode.RayTracing, false, false, IndirectDiffuseMode.ScreenSpace, IndirectDiffuseMode.ScreenSpace);
                yield return ("DXR restored", true, RayCastingMode.RayTracing, true, false, IndirectDiffuseMode.RayTraced, IndirectDiffuseMode.RayTraced);
                yield return ("GI disabled", false, RayCastingMode.RayMarching, true, false, IndirectDiffuseMode.Off, IndirectDiffuseMode.Off);
            }

            IEnumerator VerifyAlphaWitness(Camera camera, int cameraId)
            {
                var slots = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Renderer>())
                    .Where(renderer => renderer.enabled && !renderer.forceRenderingOff && (camera.cullingMask & (1 << renderer.gameObject.layer)) != 0)
                    .SelectMany(renderer => renderer.sharedMaterials.Where(material => material).Select(material => (renderer, material))).ToArray();
                var groups = new[] { "Ivy", "Vase_Round_Plants" }.Select(name => slots.Where(slot => slot.material.name == name).ToArray()).ToArray();
                var transparent = slots.Where(slot => slot.material.renderQueue >= (int)RenderQueue.Transparent).ToArray();
                Assert.AreEqual(11, groups[0].Length);
                Assert.AreEqual(8, groups[1].Length);
                Assert.AreEqual(4, transparent.Length);
                foreach (var slot in transparent)
                {
                    Assert.AreEqual("Vase_Hanging_Chain", slot.material.name);
                    Assert.IsTrue(slot.material.IsKeywordEnabled("_ALPHATEST_ON"));
                }
                foreach (var group in groups)
                    foreach (var slot in group)
                    {
                        Assert.IsTrue(slot.material.IsKeywordEnabled("_ALPHATEST_ON"));
                        Assert.AreEqual(1, slot.renderer.sharedMaterials.Length);
                        Assert.AreSame(group[0].material, slot.material);
                    }

                var groupNames = new[] { "ivy", "plants" };
                RRGuideCapture.ProductionOpaqueWitness = (hd, graph, capture, depth) =>
                {
                    if (hd.camera != camera) return;
                    for (int i = 0; i < groups.Length; ++i)
                    {
                        var group = groups[i];
                        var name = groupNames[i];
                        var material = group[0].material;
                        int pass = material.FindPass("RRForwardGuide");
                        Assert.GreaterOrEqual(pass, 0, name);
                        capture.ReadCutoutSurfaceReference(graph, depth, group.Select(slot => slot.renderer).ToArray(),
                            material, pass, result => OnReference(name, result));
                    }
                };
                RRGuideCapture.ProductionTransparencyWitness = (hd, graph, capture, color) =>
                {
                    if (hd.camera == camera)
                        capture.ReadColorReference(graph, color, "RR cutout post-transparency reference", result => OnReference("afterTransparency", result));
                };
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
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                service.RequestRetry(cameraId);
                int frame = Time.frameCount;
                camera.enabled = true;
                try { camera.Render(); }
                finally { camera.enabled = false; }
                Assert.AreEqual(frame, captureFrame);
                Assert.NotNull(observed);
                Assert.AreEqual(0x5Fu, (uint)observed.scheduled);
                var state = service.GetCameraSnapshot(cameraId);
                Assert.AreEqual(DlssRRActiveMode.Off, state.ActiveMode);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, state.LastExecutionOutcome);
                Assert.AreEqual("RR fallback copy/state restore not validated.", state.FailureReason);
                Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);
                var names = new[] { "ivy", "plants", "stencil", "afterTransparency" };
                var requiredSlots = new[] { Slot.Albedo, Slot.SpecularAlbedo, Slot.NormalRoughness, Slot.Depth, Slot.ColorBeforeTransparency };
                for (int i = 0; i < 480 && error == null &&
                    (!names.All(references.ContainsKey) || !requiredSlots.All(raw.ContainsKey) || !masks.ContainsKey(Slot.Albedo)); ++i)
                    yield return null;
                Assert.IsNull(error);
                foreach (var name in names) Assert.IsTrue(references.ContainsKey(name), name);
                foreach (var slot in requiredSlots) Assert.IsTrue(raw.ContainsKey(slot), slot.ToString());
                Assert.IsTrue(masks.ContainsKey(Slot.Albedo));
                int pixels = layout.input.x * layout.input.y;
                var counts = new int[2];
                var surface = masks[Slot.Albedo];
                var stencil = references["stencil"];
                var depthRaw = raw[Slot.Depth];
                var normals = raw[Slot.NormalRoughness];
                Assert.AreEqual(pixels, surface.Length);
                Assert.AreEqual(pixels * 4, stencil.Length);
                Assert.AreEqual(pixels * 4, depthRaw.Length);
                Assert.AreEqual(pixels * 8, normals.Length);
                for (int group = 0; group < counts.Length; ++group)
                {
                    var identity = references[groupNames[group]];
                    Assert.AreEqual(pixels * 4, identity.Length);
                    for (int i = 0; i < pixels; ++i)
                    {
                        if (BitConverter.ToUInt32(identity, i * 4) != 3) continue;
                        ++counts[group];
                        if (surface[i] != 3 || (BitConverter.ToUInt32(stencil, i * 4) & (uint)StencilUsage.RequiresDeferredLighting) == 0 ||
                            !(BitConverter.ToSingle(depthRaw, i * 4) > 0) || BitConverter.ToUInt64(normals, i * 8) == 0)
                            Assert.Fail($"{groupNames[group]} visible cutout pixel {i} lacks Deferred Guide coverage.");
                    }
                }
                Assert.Greater(counts.Sum(), 0, "At least one opaque group must be visible at Camera_1.");
                Assert.AreEqual(GraphicsFormat.B10G11R11_UFloatPack32, layout.color);
                var before = raw[Slot.ColorBeforeTransparency];
                var after = references["afterTransparency"];
                Assert.AreEqual(pixels * 4, before.Length);
                Assert.AreEqual(before.Length, after.Length);
                int changed = 0;
                var difference = new byte[pixels];
                for (int i = 0; i < pixels; ++i)
                    if (BitConverter.ToUInt32(before, i * 4) != BitConverter.ToUInt32(after, i * 4))
                    {
                        ++changed;
                        difference[i] = 1;
                    }
                Assert.Greater(changed, 0, "The original transparent group must contribute to the composited image.");

                var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                var dir = System.IO.Path.Combine(root, $"SponzaAlpha_{frame}_{Guid.NewGuid():N}");
                System.IO.Directory.CreateDirectory(dir);
                foreach (var slot in requiredSlots) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"{slot}.raw"), raw[slot]);
                foreach (var name in names) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"{name}.raw"), references[name]);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "surface.mask"), surface);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "transparentDelta.mask"), difference);
                Debug.Log($"[C5 Sponza AlphaTest] frame={frame} input={layout.input}; ivy={counts[0]}/11 slots, " +
                    $"plants={counts[1]}/8 slots (visible pixel counts); transparent RGB delta={changed} for 4 chain slots; evaluate=0; dir={dir}");
            }

            IEnumerator VerifyCameraConstants(Camera camera, int cameraId)
            {
                var data = camera.GetComponent<HDAdditionalCameraData>();
                data.hasPersistentHistory = true;
                var projection = camera.projectionMatrix;
                projection.m02 += .13f;
                projection.m12 -= .07f;
                camera.projectionMatrix = projection;
                var gpuProjection = GL.GetGPUProjectionMatrix(projection, true);
                var position = camera.transform.position;
                var rotation = camera.transform.rotation;
                DlssRRFrameSubmission previous = default;
                Matrix4x4 previousVP = default;
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                RRGuideCapture.ProductionBatchWitnessCamera = camera;
                for (int phase = 0; phase < 3; phase++)
                {
                    yield return null;
                    camera.transform.SetPositionAndRotation(position + rotation * new Vector3(.23f * phase, .11f * phase, .07f * phase),
                        rotation * Quaternion.Euler(1.5f * phase, -3f * phase, .5f * phase));
                    var currentVP = gpuProjection * camera.worldToCameraMatrix;
                    int seen = 0;
                    var testWorld = camera.transform.TransformPoint(new Vector3(.31f, -.22f, 4f));
                    var world = new Vector4(testWorld.x, testWorld.y, testWorld.z, 1f);
                    var clip = currentVP * world;
                    float clipError = 0f, historyError = 0f;
                    RRGuideCapture.ProductionBatchWitness = (hd, viewport, frame) =>
                    {
                        Assert.AreSame(camera, hd.camera);
                        Assert.AreEqual((uint)Time.frameCount, frame.FrameIndex);
                        seen++;
                        var c = frame.Constants;
                        var view = Apply(viewport.WorldToCameraView, world);
                        AssertVector(new Vector4(.31f, -.22f, 4f, 1f), view, "Positive-forward view");
                        AssertVector(world, Apply(viewport.CameraViewToWorld, view), "World roundtrip");
                        clipError = (Apply(c.CameraViewToClip, view) - clip).magnitude;
                        Assert.Less(clipError, 0.0002f, "Unjittered asymmetric clip");
                        AssertVector(view, Apply(c.ClipToCameraView, clip), "Projection roundtrip");
                        Assert.AreEqual(-hd.taaJitter.x, c.JitterOffsetX);
                        Assert.AreEqual(-hd.taaJitter.y, c.JitterOffsetY);
                        Assert.AreEqual(1f, c.MvecScaleX);
                        Assert.AreEqual(1f, c.MvecScaleY);
                        Assert.IsFalse(c.MotionVectorsJittered);
                        Assert.IsTrue(c.DepthInverted);
                        Assert.IsTrue(c.CameraViewToClipPrev.All(v => v == 0));
                        Assert.AreEqual(camera.nearClipPlane, c.CameraNear);
                        Assert.AreEqual(camera.farClipPlane, c.CameraFar);
                        Assert.AreEqual(camera.fieldOfView * Mathf.Deg2Rad, c.CameraFov, .0001f);
                        Assert.AreEqual(camera.aspect, c.AspectRatio, .0001f);
                        var cameraPosition = camera.transform.position;
                        AssertVector(new Vector4(cameraPosition.x, cameraPosition.y, cameraPosition.z, 1f), V(c.CameraPos, 1f), "Position");
                        AssertVector(camera.transform.forward, V(c.CameraForward), "Forward");
                        AssertVector(camera.transform.right, V(c.CameraRight), "Right");
                        AssertVector(camera.transform.up, V(c.CameraUp), "Up");
                        if (phase == 2)
                        {
                            Assert.IsFalse(c.Reset);
                            var prevClip = previousVP * world;
                            Assert.Greater((prevClip - clip).magnitude, .05f);
                            historyError = (Apply(c.ClipToPrevClip, clip) - prevClip).magnitude;
                            Assert.Less(historyError, .0002f, "Current clip to previous clip");
                            AssertVector(clip, Apply(c.PrevClipToClip, prevClip), "Previous clip to current clip");
                            Assert.AreNotEqual(new Vector2(previous.Constants.JitterOffsetX, previous.Constants.JitterOffsetY),
                                new Vector2(c.JitterOffsetX, c.JitterOffsetY));
                        }
                        previous = new DlssRRFrameBatchRequest(1, viewport, frame, false).CopyFrame();
                    };
                    service.RequestRetry(cameraId);
                    camera.enabled = true;
                    try { camera.Render(); }
                    finally { camera.enabled = false; }
                    Assert.AreEqual(1, seen);
                    var state = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual(DlssRRActiveMode.Off, state.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, state.LastExecutionOutcome);
                    Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);
                    Debug.Log($"[C5 camera constants] phase={phase} frame={previous.FrameIndex} clipError={clipError:R} historyError={historyError:R} " +
                        $"jitter={previous.Constants.JitterOffsetX:R},{previous.Constants.JitterOffsetY:R} reset={previous.Constants.Reset} evaluate=0");
                    previousVP = currentVP;
                }

                static Vector4 V(float[] values, float w = 0f) => new Vector4(values[0], values[1], values[2], w);
                static Vector4 Apply(float[] m, Vector4 v) => new Vector4(
                    v.x * m[0] + v.y * m[4] + v.z * m[8] + v.w * m[12],
                    v.x * m[1] + v.y * m[5] + v.z * m[9] + v.w * m[13],
                    v.x * m[2] + v.y * m[6] + v.z * m[10] + v.w * m[14],
                    v.x * m[3] + v.y * m[7] + v.z * m[11] + v.w * m[15]);
                static void AssertVector(Vector4 expected, Vector4 actual, string label) =>
                    Assert.Less((actual - expected).magnitude, .0002f, label);
            }

            IEnumerator VerifyTransparencyGeometry(Camera camera, int cameraId)
            {
                var transparent = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Renderer>())
                    .Where(renderer => renderer.enabled && !renderer.forceRenderingOff && (camera.cullingMask & (1 << renderer.gameObject.layer)) != 0)
                    .SelectMany(renderer => renderer.sharedMaterials)
                    .Where(material => material && material.renderQueue >= (int)RenderQueue.Transparent).ToArray();
                Assert.AreEqual(4, transparent.Length);
                foreach (var material in transparent.Distinct())
                {
                    Assert.AreEqual("Vase_Hanging_Chain", material.name);
                    Assert.IsTrue(material.IsKeywordEnabled("_ALPHATEST_ON"));
                    foreach (var property in new[] { "_TransparentDepthPrepassEnable", "_TransparentDepthPostpassEnable", "_TransparentZWrite", "_TransparentWritingMotionVec", "_ZWrite" })
                    {
                        Assert.IsTrue(material.HasProperty(property), property);
                        Assert.Zero(material.GetFloat(property), property);
                    }
                }
                RRGuideCapture.ProductionTransparencyGeometryCamera = camera;
                RRGuideCapture.ProductionReadback = OnRaw;
                RRGuideCapture.ProductionReference = OnReference;
                RRGuideCapture.ProductionObserved = (hd, capture) =>
                {
                    if (hd.camera != camera) return;
                    observed = capture;
                    captureFrame = Time.frameCount;
                    layout = capture.Layout;
                };
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                service.RequestRetry(cameraId);
                int frame = Time.frameCount;
                camera.enabled = true;
                try { camera.Render(); }
                finally { camera.enabled = false; }
                Assert.AreEqual(frame, captureFrame);
                Assert.NotNull(observed);
                Assert.AreEqual(0x5Fu, (uint)observed.scheduled);
                Assert.AreEqual(GraphicsFormat.B10G11R11_UFloatPack32, layout.color);
                Assert.AreEqual(GraphicsFormat.R16G16_SFloat, observed.sourceMotionFormat);
                var state = service.GetCameraSnapshot(cameraId);
                Assert.AreEqual(DlssRRActiveMode.Off, state.ActiveMode);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, state.LastExecutionOutcome);
                Assert.AreEqual("RR fallback copy/state restore not validated.", state.FailureReason);
                Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);

                var names = new[] { "beforeTransparencyColor", "afterTransparencyColor", "beforeTransparencyDepth", "afterTransparencyDepth",
                    "beforeTransparencyMotion", "afterTransparencyMotion", "sourceDepthRaw", "resolvedMotion" };
                var required = new[] { Slot.ColorBeforeTransparency, Slot.InputColor, Slot.Depth, Slot.MotionVectors };
                for (int i = 0; i < 480 && error == null && (!names.All(references.ContainsKey) || !required.All(raw.ContainsKey)); ++i)
                    yield return null;
                Assert.IsNull(error);
                int pixels = layout.input.x * layout.input.y;
                var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                var dir = System.IO.Path.Combine(root, $"SponzaTransparencyGeometry_{frame}_{Guid.NewGuid():N}");
                System.IO.Directory.CreateDirectory(dir);
                foreach (var name in names)
                {
                    Assert.IsTrue(references.ContainsKey(name), name);
                    Assert.AreEqual(pixels * 4, references[name].Length, name);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".raw"), references[name]);
                }
                foreach (var slot in required)
                {
                    Assert.IsTrue(raw.ContainsKey(slot), slot.ToString());
                    Assert.AreEqual(pixels * 4, raw[slot].Length, slot.ToString());
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, slot + ".raw"), raw[slot]);
                }
                var colorBefore = references["beforeTransparencyColor"];
                var colorAfter = references["afterTransparencyColor"];
                var depthAfter = references["afterTransparencyDepth"];
                var motionAfter = references["afterTransparencyMotion"];
                var difference = new byte[pixels];
                int changed = 0, foreground = 0, motionSentinels = 0;
                for (int i = 0; i < pixels; ++i)
                {
                    int offset = i * 4;
                    if (BitConverter.ToUInt32(colorBefore, offset) != BitConverter.ToUInt32(colorAfter, offset))
                    {
                        difference[i] = 1;
                        ++changed;
                        if (BitConverter.ToSingle(depthAfter, offset) > 0f) ++foreground;
                    }
                    bool sentinel = Mathf.HalfToFloat(BitConverter.ToUInt16(motionAfter, offset)) > 1f;
                    if (sentinel) ++motionSentinels;
                    uint expected = sentinel ? 0u : BitConverter.ToUInt32(motionAfter, offset);
                    if (expected != BitConverter.ToUInt32(raw[Slot.MotionVectors], offset)) Assert.Fail($"Motion Guide mismatch at pixel {i}.");
                }
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "transparentDelta.mask"), difference);
                Assert.Greater(changed, 0, "The actual transparent group must affect HDR color.");
                Assert.AreEqual(changed, foreground, "Changed pixels must retain opaque depth.");
                CollectionAssert.AreEqual(colorBefore, raw[Slot.ColorBeforeTransparency], "Production pre-transparency guide");
                CollectionAssert.AreEqual(colorAfter, raw[Slot.InputColor], "Post-transparency HDR must reach the production input");
                CollectionAssert.AreEqual(references["beforeTransparencyDepth"], depthAfter, "Transparent chain changed depth");
                CollectionAssert.AreEqual(references["beforeTransparencyMotion"], motionAfter, "Transparent chain changed motion");
                CollectionAssert.AreEqual(depthAfter, references["sourceDepthRaw"], "Later resolved depth differs from transparency output");
                CollectionAssert.AreEqual(motionAfter, references["resolvedMotion"], "Later resolved motion differs from transparency output");
                CollectionAssert.AreEqual(depthAfter, raw[Slot.Depth], "Production depth guide");
                Debug.Log($"[C5 Sponza transparency] frame={frame} input={layout.input} slots={transparent.Length} RGB delta={changed} opaque depth={foreground} " +
                    $"depth and motion unchanged={pixels} motion sentinels={motionSentinels} active={state.ActiveMode} evaluate=0 dir={dir}");
            }

            IEnumerator VerifyRtsssWitness(Camera camera, int cameraId)
            {
                int width = (int)backend.RenderWidth, height = (int)backend.RenderHeight;
                int pixels = width * height;
                byte[] classicHistory = null;
                var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                var directory = System.IO.Path.Combine(root, $"SponzaRTSSS_{Guid.NewGuid():N}");
                System.IO.Directory.CreateDirectory(directory);
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                for (int step = 0; step < 4; ++step)
                {
                    bool noisy = step == 1;
                    int frame = Time.frameCount, guideFrame = -1;
                    byte[] trace = null, merge = null, before = null, after = null, guide = null, input = null, mask = null;
                    var probe = new RRBranchProbe { camera = camera, branch = "RTSSS", noisy = noisy };
                    probe.sample = r => trace = Copy(r, 8);
                    probe.rtsssComposeInput = r => merge = Copy(r, 8);
                    RRGuideCapture.ProductionReference = (name, r) =>
                    {
                        if (name == "beforeSssSource") before = Copy(r, 4);
                        if (name == "sssAfterSource") after = Copy(r, 4);
                    };
                    RRGuideCapture.ProductionReadback = (slot, r) =>
                    {
                        if (slot == Slot.SubsurfaceScattering) guide = Copy(r, 2);
                        if (slot == Slot.InputColor) input = Copy(r, 4);
                    };
                    RRGuideCapture.ProductionCoverage = (slot, r) =>
                    {
                        if (slot == Slot.SubsurfaceScattering && !r.hasError)
                            mask = Array.ConvertAll(r.GetData<uint>().ToArray(), x => checked((byte)x));
                    };
                    RRGuideCapture.ProductionObserved = (hdCamera, capture) =>
                    {
                        if (hdCamera.camera != camera) return;
                        guideFrame = Time.frameCount;
                        Assert.AreEqual(RRProducer.RtSss, capture.scheduled & (RRProducer.Sss | RRProducer.RtSss));
                        Assert.AreEqual(GraphicsFormat.B10G11R11_UFloatPack32, capture.Layout.color);
                    };
                    var previous = RRBranchProbe.current;
                    try
                    {
                        RRBranchProbe.current = probe;
                        service.RequestRetry(cameraId);
                        camera.enabled = true;
                        camera.Render();
                    }
                    finally
                    {
                        RRBranchProbe.current = previous;
                        camera.enabled = false;
                    }
                    Assert.AreEqual(frame, guideFrame);
                    Assert.AreEqual(new Vector2Int(width, height), probe.groups);
                    Assert.AreEqual(1, probe.rtsssTraceDispatches);
                    Assert.AreEqual(1, probe.dispatches);
                    Assert.AreEqual(1, probe.rtsssCombineDispatches);
                    Assert.AreEqual(1, probe.rtsssCompositeDraws);
                    Assert.AreEqual(noisy ? 0 : 1, probe.temporalDispatches);
                    Assert.AreEqual(noisy ? 0 : 1, probe.historyCopyDispatches);
                    var hd = HDCamera.GetOrCreate(camera);
                    var history = hd.GetCurrentFrameRT((int)HDCameraFrameHistoryType.RayTracedSubSurface)?.rt;
                    Assert.IsNotNull(history);
                    var historyRequest = AsyncGPUReadback.Request(history);
                    AsyncGPUReadback.WaitAllRequests();
                    var historyBytes = Copy(historyRequest, 8);
                    Assert.AreEqual(pixels * 8, historyBytes?.Length);
                    Assert.AreEqual(pixels * 8, trace?.Length);
                    Assert.AreEqual(pixels * 8, merge?.Length);
                    Assert.AreEqual(pixels * 4, before?.Length);
                    Assert.AreEqual(pixels * 4, after?.Length);
                    Assert.AreEqual(pixels * 4, input?.Length);
                    Assert.AreEqual(pixels * 2, guide?.Length);
                    Assert.AreEqual(pixels, mask?.Length);
                    if (step == 0) classicHistory = historyBytes;
                    if (noisy)
                    {
                        CollectionAssert.AreEqual(classicHistory, historyBytes);
                        CollectionAssert.AreEqual(trace, merge);
                    }
                    int delta = 0;
                    for (int i = 0; i < pixels; ++i)
                    {
                        Assert.IsTrue(mask[i] == 2 || mask[i] == 3);
                        var value = BitConverter.ToUInt16(guide, i * 2);
                        Assert.AreNotEqual(0x7c00, value & 0x7c00);
                        if (mask[i] == 2) Assert.Zero(value);
                        else if (BitConverter.ToUInt32(before, i * 4) != BitConverter.ToUInt32(after, i * 4)) ++delta;
                    }
                    Assert.Greater(delta, 0, "No RTSSS contribution reached the opaque HDR color.");
                    var status = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual(DlssRRActiveMode.Off, status.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, status.LastExecutionOutcome);
                    Assert.AreEqual("RR fallback copy/state restore not validated.", status.FailureReason);
                    Assert.Zero(backend.BatchAttempts + backend.FrameAttempts + backend.ViewportAttempts);
                    var prefix = System.IO.Path.Combine(directory, $"{step}_{frame}");
                    foreach (var (name, bytes) in new[] { ("Trace", trace), ("MergeInput", merge), ("Before", before), ("After", after),
                        ("Guide", guide), ("Mask", mask), ("InputColor", input), ("History", historyBytes) })
                        System.IO.File.WriteAllBytes($"{prefix}_{name}.raw", bytes);
                    Debug.Log($"[C5 RTSSS witness] step={step} frame={frame} {width}x{height} trace/deferred/temporal/copy/combine/draw=" +
                        $"{probe.rtsssTraceDispatches}/{probe.dispatches}/{probe.temporalDispatches}/{probe.historyCopyDispatches}/" +
                        $"{probe.rtsssCombineDispatches}/{probe.rtsssCompositeDraws} validity={probe.maxTemporalValidity} " +
                        $"changedSss={delta} Off/NotSubmitted evaluate=0 dir={directory}");
                    Assert.AreEqual(step == 0 || step == 3 ? 1f : 0f, probe.maxTemporalValidity,
                        "Classic RTSSS must only reuse history from a continuous filtered frame.");
                    yield return null;
                }

                byte[] Copy(AsyncGPUReadbackRequest request, int stride)
                {
                    if (request.hasError || request.width < width || request.height < height) return null;
                    var result = new byte[pixels * stride];
                    var source = request.GetData<byte>();
                    for (int row = 0; row < height; ++row)
                        Unity.Collections.NativeArray<byte>.Copy(source, row * request.width * stride, result, row * width * stride, width * stride);
                    return result;
                }
            }

            IEnumerator VerifyRtgiWitness(Camera camera, int cameraId, RayCastingMode mode, bool quality)
            {
                var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                string route = quality ? "Quality" : mode.ToString();
                var directory = System.IO.Path.Combine(root, $"SponzaRTGI_{route}_{Guid.NewGuid():N}");
                System.IO.Directory.CreateDirectory(directory);
                int width = (int)backend.RenderWidth, height = (int)backend.RenderHeight;
                bool mixed = mode == RayCastingMode.Mixed;
                byte[] baselineHF = null, baselineLF = null;
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                for (int step = 0; step < 3; ++step)
                {
                    bool noisy = step == 1;
                    int frame = Time.frameCount, guideFrame = -1;
                    byte[] trace = null, resolved = null, march = null, hdr = null;
                    var probe = new RRBranchProbe { camera = camera, branch = "RTGI", noisy = noisy };
                    probe.rtgiRawLight = r => trace = Crop(r, 8);
                    probe.rtgiResolvedLight = r => resolved = Crop(r, 8);
                    if (mixed) probe.rtgiMarchDistance = r => march = Crop(r, 4);
                    RRGuideCapture.ProductionObserved = (hd, capture) =>
                    {
                        if (hd.camera != camera) return;
                        guideFrame = Time.frameCount;
                        Assert.AreEqual(new Vector2Int(width, height), capture.Layout.input);
                        Assert.AreEqual(RRProducer.Input, capture.scheduled & RRProducer.Input);
                    };
                    RRGuideCapture.ProductionReadback = (slot, r) =>
                    {
                        if (slot == Slot.InputColor && !r.hasError) hdr = r.GetData<byte>().ToArray();
                    };
                    var oldProbe = RRBranchProbe.current;
                    try
                    {
                        RRBranchProbe.current = probe;
                        service.RequestRetry(cameraId);
                        camera.enabled = true;
                        camera.Render();
                    }
                    finally
                    {
                        RRBranchProbe.current = oldProbe;
                        camera.enabled = false;
                    }

                    var hdCamera = HDCamera.GetOrCreate(camera);
                    var gi = hdCamera.volumeStack.GetComponent<GlobalIllumination>();
                    Assert.IsTrue(gi.denoise && gi.secondDenoiserPass && gi.fullResolution);
                    Assert.AreEqual(mode, gi.tracing.value);
                    if (quality)
                    {
                        Assert.AreEqual(UnityEngine.Rendering.HighDefinition.RayTracingMode.Quality, gi.mode.value);
                        Assert.AreEqual(2, gi.sampleCount.value);
                        Assert.AreEqual(2, gi.bounceCount.value);
                        int sampleIndexBase = noisy ? (int)(hdCamera.GetCameraFrameCount() & 0x7fffffff)
                            : (int)((hdCamera.GetCameraFrameCount() % 8u) * (uint)gi.sampleCount.value);
                        Assert.AreEqual(sampleIndexBase, probe.qualityDirectionSampleIndexBase);
                        Assert.AreEqual(noisy ? 72 : 0, probe.qualityDirectionSampleDimBase);
                    }
                    Assert.AreEqual(frame, guideFrame);
                    if (!quality) Assert.AreEqual(probe.expected, probe.groups);
                    Assert.AreEqual(quality ? 0 : 1, probe.dispatches);
                    Assert.AreEqual(mixed ? 1 : 0, probe.rtgiMarchDispatches);
                    Assert.AreEqual(1, probe.rtgiTraceDispatches);
                    Assert.AreEqual(quality ? 0 : 1, probe.rtgiLightDispatches);
                    Assert.AreEqual(quality || noisy ? 0 : 1, probe.rtgiUpscaleDispatches);
                    Assert.AreEqual(noisy ? 0 : 2, probe.temporalDispatches);
                    Assert.AreEqual(noisy ? 0 : 2, probe.historyCopyDispatches);
                    Assert.AreEqual(noisy ? 0 : 2, probe.diffuseDispatches);
                    if (step == 2) Assert.Zero(probe.maxTemporalValidity);

                    var historyHF = ReadHistory(hdCamera, HDCameraFrameHistoryType.RaytracedIndirectDiffuseHF);
                    var historyLF = ReadHistory(hdCamera, HDCameraFrameHistoryType.RaytracedIndirectDiffuseLF);
                    AsyncGPUReadback.WaitAllRequests();
                    Assert.IsTrue(historyHF.done && !historyHF.hasError && historyLF.done && !historyLF.hasError);
                    var hf = Crop(historyHF, 8);
                    var lf = Crop(historyLF, 8);
                    Assert.IsNotNull(hf);
                    Assert.IsNotNull(lf);
                    Assert.AreEqual(width * height * 8, trace?.Length);
                    Assert.AreEqual(width * height * 8, resolved?.Length);
                    Assert.IsNotNull(hdr);
                    if (mixed) Assert.AreEqual(width * height * sizeof(float), march?.Length);
                    int lit = 0, screenHits = 0;
                    for (int offset = 0; offset < trace.Length; offset += 8)
                    {
                        bool positive = false;
                        for (int channel = 0; channel < 6; channel += 2)
                        {
                            ushort bits = BitConverter.ToUInt16(trace, offset + channel);
                            Assert.AreNotEqual(0x7c00, bits & 0x7c00, "Nonfinite RTGI RGB.");
                            positive |= Mathf.HalfToFloat(bits) > 0f;
                        }
                        if (positive) ++lit;
                        if (mixed && BitConverter.ToSingle(march, offset / 2) > 0f) ++screenHits;
                    }
                    Assert.Greater(lit, 0);
                    if (mixed)
                    {
                        Assert.Greater(screenHits, 0);
                        Assert.Less(screenHits, width * height);
                    }
                    if (noisy)
                    {
                        CollectionAssert.AreEqual(trace, resolved);
                        CollectionAssert.AreEqual(baselineHF, hf);
                        CollectionAssert.AreEqual(baselineLF, lf);
                    }
                    else
                    {
                        Assert.IsFalse(trace.SequenceEqual(resolved), "The Classic full-resolution filters must change the raw light.");
                        if (step == 0) { baselineHF = hf; baselineLF = lf; }
                    }
                    var state = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual(DlssRRActiveMode.Off, state.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, state.LastExecutionOutcome);
                    Assert.AreEqual("RR fallback copy/state restore not validated.", state.FailureReason);
                    Assert.Zero(backend.BatchAttempts + backend.FrameAttempts + backend.ViewportAttempts);
                    var prefix = System.IO.Path.Combine(directory, $"{step}_{frame}");
                    Save("RawLight", trace);
                    Save("ResolvedLight", resolved);
                    Save("HistoryHF", hf);
                    Save("HistoryLF", lf);
                    Save("InputColor", hdr);
                    if (mixed) Save("ScreenDistance", march);
                    Debug.Log($"[C5 RTGI witness] {route} step={step} frame={frame} {width}x{height} samples={gi.sampleCount.value} bounces={gi.bounceCount.value} " +
                        (quality ? $"sampleIndexBase={probe.qualityDirectionSampleIndexBase} dimBase={probe.qualityDirectionSampleDimBase} " : string.Empty) +
                        $"dir/march/trace/light/upscale/temporal/copy/diffuse={probe.dispatches}/{probe.rtgiMarchDispatches}/{probe.rtgiTraceDispatches}/" +
                        $"{probe.rtgiLightDispatches}/{probe.rtgiUpscaleDispatches}/{probe.temporalDispatches}/{probe.historyCopyDispatches}/{probe.diffuseDispatches} " +
                        $"validity={probe.maxTemporalValidity} lit={lit} screenHits={screenHits} Off/NotSubmitted evaluate=0 dir={directory}");
                    yield return null;

                    void Save(string name, byte[] bytes) => System.IO.File.WriteAllBytes($"{prefix}_{name}.raw", bytes);
                }

                byte[] Crop(AsyncGPUReadbackRequest request, int stride)
                {
                    if (request.hasError || request.width < width || request.height < height) return null;
                    var pixels = new byte[width * height * stride];
                    var source = request.GetData<byte>();
                    for (int row = 0; row < height; ++row)
                        Unity.Collections.NativeArray<byte>.Copy(source, row * request.width * stride, pixels, row * width * stride, width * stride);
                    return pixels;
                }

                static AsyncGPUReadbackRequest ReadHistory(HDCamera camera, HDCameraFrameHistoryType kind)
                {
                    var rt = camera.GetCurrentFrameRT((int)kind)?.rt;
                    Assert.IsNotNull(rt);
                    Assert.AreEqual(GraphicsFormat.R16G16B16A16_SFloat, rt.graphicsFormat);
                    return AsyncGPUReadback.Request(rt);
                }
            }

            IEnumerator VerifyRtaoWitness(Camera camera, int cameraId)
            {
                var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                var directory = System.IO.Path.Combine(root, $"SponzaRTAO_{Guid.NewGuid():N}");
                System.IO.Directory.CreateDirectory(directory);
                int width = (int)backend.RenderWidth, height = (int)backend.RenderHeight;
                byte[] priorHistory = null;
                RenderTexture historyTexture = null;
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                for (int step = 0; step < 3; ++step)
                {
                    bool noisy = step == 1;
                    string phase = noisy ? "Noisy" : step == 0 ? "Classic" : "ClassicRestored";
                    byte[] trace = null, composed = null, input = null;
                    int frame = Time.frameCount, guideFrame = -1;
                    RRInputCapture frameLayout = default;
                    var probe = new RRBranchProbe { camera = camera, branch = "RTAO", noisy = noisy };
                    probe.sample = request => trace = CropAO(request);
                    probe.rtaoComposed = request => composed = CropAO(request);
                    RRGuideCapture.ProductionReadback = (slot, request) =>
                    {
                        if (slot == Slot.InputColor && !request.hasError) input = request.GetData<byte>().ToArray();
                    };
                    RRGuideCapture.ProductionObserved = (hdCamera, capture) =>
                    {
                        if (hdCamera.camera != camera) return;
                        guideFrame = Time.frameCount;
                        frameLayout = capture.Layout;
                        Assert.AreEqual(RRProducer.Input, capture.scheduled & RRProducer.Input);
                    };
                    var oldProbe = RRBranchProbe.current;
                    try
                    {
                        RRBranchProbe.current = probe;
                        service.RequestRetry(cameraId);
                        camera.enabled = true;
                        camera.Render();
                    }
                    finally
                    {
                        camera.enabled = false;
                        RRBranchProbe.current = oldProbe;
                    }

                    var hd = HDCamera.GetOrCreate(camera);
                    var ao = hd.volumeStack.GetComponent<ScreenSpaceAmbientOcclusion>();
                    Assert.IsTrue(ao.rayTracing.value && ao.denoise, phase);
                    Assert.AreEqual(2f, ao.intensity.value, phase);
                    Assert.AreEqual(frame, guideFrame, phase);
                    Assert.AreEqual(new Vector2Int(width, height), frameLayout.input);
                    Assert.AreEqual(frameLayout.input, probe.groups);
                    Assert.AreEqual(1, probe.dispatches, phase);
                    Assert.AreEqual(1, probe.rtaoComposeDispatches, phase);
                    Assert.AreEqual(noisy ? 0 : 1, probe.temporalDispatches, phase);
                    Assert.AreEqual(noisy ? 0 : 1, probe.historyCopyDispatches, phase);
                    Assert.AreEqual(noisy ? 0 : 1, probe.diffuseDispatches, phase);
                    if (step == 2) Assert.Zero(probe.maxTemporalValidity, "Recovery must reject AO history from before the gap.");

                    var history = hd.GetCurrentFrameRT((int)HDCameraFrameHistoryType.RaytracedAmbientOcclusion)?.rt;
                    Assert.IsNotNull(history);
                    Assert.AreEqual(GraphicsFormat.R16G16_SFloat, history.graphicsFormat);
                    var historyRead = AsyncGPUReadback.Request(history);
                    AsyncGPUReadback.WaitAllRequests();
                    Assert.IsTrue(historyRead.done && !historyRead.hasError, phase);
                    var historyBytes = historyRead.GetData<byte>().ToArray();
                    if (step == 0)
                    {
                        historyTexture = history;
                        priorHistory = historyBytes;
                    }
                    else if (noisy)
                    {
                        Assert.AreSame(historyTexture, history);
                        CollectionAssert.AreEqual(priorHistory, historyBytes, "Noisy RTAO wrote Classic history.");
                    }

                    Assert.AreEqual(1, probe.readbacks, phase);
                    Assert.AreEqual(width * height, trace?.Length, phase);
                    Assert.AreEqual(width * height, composed?.Length, phase);
                    Assert.AreEqual(width * height * GraphicsFormatUtility.GetBlockSize(frameLayout.color), input?.Length, phase);
                    int nontrivial = 0, maxError = 0;
                    if (noisy)
                    {
                        for (int i = 0; i < trace.Length; ++i)
                        {
                            float visibility = trace[i] / 255f;
                            int reference = Mathf.RoundToInt(255f * (1f - visibility * visibility));
                            if (trace[i] > 0 && trace[i] < 255) ++nontrivial;
                            maxError = Math.Max(maxError, Math.Abs(reference - composed[i]));
                        }
                        Assert.Greater(nontrivial, 0, "The intensity check requires partial-occlusion pixels.");
                        Assert.LessOrEqual(maxError, 1, "ComposeAO must use this frame's unfiltered trace.");
                    }

                    var state = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual(DlssRRActiveMode.Off, state.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, state.LastExecutionOutcome);
                    Assert.AreEqual("RR fallback copy/state restore not validated.", state.FailureReason);
                    Assert.Zero(backend.BatchAttempts + backend.FrameAttempts + backend.ViewportAttempts);
                    var prefix = System.IO.Path.Combine(directory, $"{frame}_{phase}");
                    System.IO.File.WriteAllBytes(prefix + "_TraceAO.raw", trace);
                    System.IO.File.WriteAllBytes(prefix + "_ComposedAO.raw", composed);
                    System.IO.File.WriteAllBytes(prefix + "_ClassicHistory.raw", historyBytes);
                    System.IO.File.WriteAllBytes(prefix + "_InputColor.raw", input);
                    Debug.Log($"[C5 RTAO witness] {phase}: frame={frame} input={width}x{height} format={frameLayout.color} " +
                        $"trace/temporal/copy/diffuse/compose={probe.dispatches}/{probe.temporalDispatches}/{probe.historyCopyDispatches}/" +
                        $"{probe.diffuseDispatches}/{probe.rtaoComposeDispatches} validity={probe.maxTemporalValidity} " +
                        $"partialPixels={nontrivial} maxR8Error={maxError} historySize={history.width}x{history.height}x{history.volumeDepth} " +
                        $"{state.ActiveMode}/{state.LastExecutionOutcome} evaluate=0 dir={directory}");
                    yield return null;
                }

                byte[] CropAO(AsyncGPUReadbackRequest request)
                {
                    if (request.hasError || request.width < width || request.height < height) return null;
                    var data = request.GetData<byte>();
                    var pixels = new byte[width * height];
                    for (int y = 0; y < height; ++y)
                        Unity.Collections.NativeArray<byte>.Copy(data, y * request.width, pixels, y * width, width);
                    return pixels;
                }
            }

            IEnumerator VerifyRtrWitness(Camera camera, int cameraId)
            {
                var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                var directory = System.IO.Path.Combine(root, $"SponzaRTR_{Guid.NewGuid():N}");
                System.IO.Directory.CreateDirectory(directory);
                RenderTexture classicHistory = null;
                byte[] classicHistoryBytes = null;
                int priorFrame = -1;
                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                for (int step = 0; step < 3; ++step)
                {
                    bool noisy = step == 1;
                    string phase = noisy ? "Noisy" : step == 0 ? "Classic" : "ClassicRestored";
                    byte[] input = null, adjusted = null, hitDistance = null;
                    string readbackError = null;
                    int guideFrame = -1;
                    RRInputCapture frameLayout = default;
                    var probe = new RRBranchProbe { camera = camera, branch = "RTR", noisy = noisy };
                    byte[] Copy(AsyncGPUReadbackRequest request, string name)
                    {
                        if (!request.hasError) return request.GetData<byte>().ToArray();
                        readbackError = name;
                        return null;
                    }
                    RRGuideCapture.ProductionReadback = (slot, request) =>
                    {
                        if (slot == Slot.InputColor) input = Copy(request, "InputColor");
                        if (slot == Slot.SpecularHitDistance) hitDistance = Copy(request, "SpecularHitDistance");
                    };
                    RRGuideCapture.ProductionObserved = (hdCamera, capture) =>
                    {
                        if (hdCamera.camera != camera) return;
                        guideFrame = Time.frameCount;
                        frameLayout = capture.Layout;
                        Assert.AreEqual(RRProducer.Input | RRProducer.HitDistance, capture.scheduled & (RRProducer.Input | RRProducer.HitDistance));
                    };
                    probe.rtrAdjustedColor = request => adjusted = Copy(request, "AdjustWeight");
                    var oldProbe = RRBranchProbe.current;
                    int renderFrame = Time.frameCount;
                    try
                    {
                        RRBranchProbe.current = probe;
                        service.RequestRetry(cameraId);
                        camera.enabled = true;
                        camera.Render();
                    }
                    finally
                    {
                        camera.enabled = false;
                        RRBranchProbe.current = oldProbe;
                    }

                    Assert.Greater(renderFrame, priorFrame);
                    Assert.AreEqual(renderFrame, guideFrame);
                    priorFrame = renderFrame;
                    Assert.AreEqual(new Vector2Int((int)backend.RenderWidth, (int)backend.RenderHeight), frameLayout.input);
                    var hd = HDCamera.GetOrCreate(camera);
                    var rtr = hd.volumeStack.GetComponent<ScreenSpaceReflection>();
                    Assert.IsTrue(rtr.fullResolution && rtr.denoise, "Classic RTR filters must be enabled in the volume for this witness.");
                    var state = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual(DlssRRActiveMode.Off, state.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, state.LastExecutionOutcome);
                    Assert.AreEqual("RR fallback copy/state restore not validated.", state.FailureReason);
                    Assert.Zero(backend.BatchAttempts + backend.FrameAttempts + backend.ViewportAttempts);
                    Assert.AreEqual(1, probe.dispatches, phase);
                    Assert.AreEqual(probe.expected, probe.groups, phase);
                    Assert.AreEqual(1, probe.rtrAdjustWeightDispatches, phase);
                    Assert.AreEqual(noisy ? 0 : 1, probe.rtrTemporalDispatches, phase);
                    Assert.AreEqual(noisy ? 0 : 1, probe.rtrHistoryCopyDispatches, phase);
                    Assert.Zero(probe.rtrUpscaleDispatches, phase);

                    var history = hd.GetCurrentFrameRT((int)HDCameraFrameHistoryType.RaytracedReflection)?.rt;
                    Assert.IsNotNull(history);
                    var historyReadback = AsyncGPUReadback.Request(history);
                    for (int i = 0; i < 480 && readbackError == null &&
                        (input == null || adjusted == null || hitDistance == null || !historyReadback.done); ++i)
                        yield return null;
                    Assert.IsNull(readbackError);
                    Assert.IsTrue(historyReadback.done && !historyReadback.hasError);
                    var historyBytes = historyReadback.GetData<byte>().ToArray();
                    if (step == 0)
                    {
                        classicHistory = history;
                        classicHistoryBytes = historyBytes;
                    }
                    else if (noisy)
                    {
                        Assert.AreSame(classicHistory, history);
                        CollectionAssert.AreEqual(classicHistoryBytes, historyBytes, "Noisy RTR modified Classic reflection history.");
                    }

                    int pixels = frameLayout.input.x * frameLayout.input.y;
                    Assert.AreEqual(pixels * GraphicsFormatUtility.GetBlockSize(frameLayout.color), input?.Length);
                    Assert.AreEqual(pixels * 8, adjusted?.Length);
                    Assert.AreEqual(pixels * sizeof(float), hitDistance?.Length);
                    Assert.IsTrue(Enumerable.Range(0, pixels).Any(i =>
                    {
                        float distance = BitConverter.ToSingle(hitDistance, i * sizeof(float));
                        return distance > 0 && distance < float.MaxValue;
                    }), "Real RTR hit distances must be present in the same frame.");
                    Assert.IsTrue(Enumerable.Range(0, pixels).Any(i =>
                        BitConverter.ToUInt16(adjusted, i * 8) != 0 || BitConverter.ToUInt16(adjusted, i * 8 + 2) != 0 ||
                        BitConverter.ToUInt16(adjusted, i * 8 + 4) != 0), "Adjusted reflections must contain RGB signal.");
                    var prefix = System.IO.Path.Combine(directory, $"{renderFrame}_{phase}");
                    System.IO.File.WriteAllBytes(prefix + "_InputColor.raw", input);
                    System.IO.File.WriteAllBytes(prefix + "_AdjustWeight.raw", adjusted);
                    System.IO.File.WriteAllBytes(prefix + "_HitDistance.raw", hitDistance);
                    System.IO.File.WriteAllBytes(prefix + "_ClassicHistory.raw", historyBytes);
                    Debug.Log($"[C5 RTR witness] {phase}: camera={cameraId} frame={renderFrame} input={frameLayout.input} format={frameLayout.color} " +
                        $"dir/adjust/temporal/history/upscale={probe.dispatches}/{probe.rtrAdjustWeightDispatches}/{probe.rtrTemporalDispatches}/" +
                        $"{probe.rtrHistoryCopyDispatches}/{probe.rtrUpscaleDispatches} historyUnchanged={noisy}; evaluate=0; dir={directory}");
                    yield return null;
                }
            }

            IEnumerator VerifyGuideAndExposure(Camera camera, int cameraId)
            {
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
                camera.GetComponent<HDAdditionalCameraData>().hasPersistentHistory = true;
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
                yield return null;
                var parentObject = new GameObject("C5 exposure parent", typeof(Camera), typeof(HDAdditionalCameraData));
                var parent = parentObject.GetComponent<Camera>();
                parent.enabled = false;
                var parentTarget = new RenderTexture(64, 64, 24);
                try
                {
                    parent.CopyFrom(camera);
                    parent.targetTexture = parentTarget;
                    parent.cullingMask = 0;
                    var parentData = parentObject.GetComponent<HDAdditionalCameraData>();
                    parentData.customRenderingSettings = true;
                    parentData.hasPersistentHistory = true;
                    parentData.xrRendering = false;
                    parentData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.ExposureControl] = true;
                    parentData.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.ExposureControl, true);
                    exposureOverride.fixedExposure.Override(-2f);
                    parent.enabled = true;
                    parent.Render();
                    parent.enabled = false;
                    var parentExposure = HDCamera.GetOrCreate(parent).currentExposureTextures.current;
                    Assert.NotNull(parentExposure);
                    var parentReadback = AsyncGPUReadback.Request(parentExposure.rt);

                    exposureOverride.fixedExposure.Override(2f);
                    inheritedCamera.SetParentCamera(HDCamera.GetOrCreate(parent), false, 0f);
                    references.Remove("exposureTexture");
                    RRGuideCapture.ProductionReference = (name, request) =>
                    {
                        if (name == "exposureTexture") OnReference(name, request);
                    };
                    service.RequestRetry(cameraId);
                    camera.enabled = true;
                    camera.Render();
                    camera.enabled = false;
                    Assert.IsFalse(observedExposureResolved);
                    Assert.IsTrue(observedExposureReset);
                    Assert.IsTrue(service.HasPendingFrameReset(cameraId));
                    Assert.IsFalse(inheritedCamera.resetPostProcessingHistory);
                    var inherited = service.GetCameraSnapshot(cameraId);
                    Assert.AreEqual("RR current-frame exposure unavailable or invalid.", inherited.FailureReason);
                    Assert.AreEqual(DlssRRActiveMode.Off, inherited.ActiveMode);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, inherited.LastExecutionOutcome);
                    Assert.AreSame(parentExposure, inheritedCamera.currentExposureTextures.parent);
                    Assert.AreNotSame(parentExposure, inheritedCamera.currentExposureTextures.current);
                    AsyncGPUReadback.WaitAllRequests();
                    Assert.IsFalse(parentReadback.hasError);
                    Assert.IsNull(error);
                    Assert.That(references.TryGetValue("exposureTexture", out var childExposure), Is.True);
                    CollectionAssert.AreEqual(parentReadback.GetData<byte>().ToArray(), childExposure);
                    float multiplier = BitConverter.ToSingle(childExposure, 0);
                    Assert.AreEqual(-2f, BitConverter.ToSingle(childExposure, 4));
                    Assert.AreNotEqual(fixedEv2Multiplier, multiplier);
                    Debug.Log($"[C5 inherited GPU copy] frame={Time.frameCount} parent={parent.GetInstanceID()} child={cameraId} " +
                        $"multiplier={multiplier:R}; exact parent/child texels; RR reset pending; {inherited.ActiveMode}/{inherited.LastExecutionOutcome}");
                }
                finally
                {
                    RRGuideCapture.ProductionReference = null;
                    inheritedCamera.SetParentCamera(null, false, 0f);
                    UnityEngine.Object.Destroy(parentObject);
                    UnityEngine.Object.Destroy(parentTarget);
                }
                Assert.Zero(backend.BatchAttempts + backend.ViewportAttempts + backend.FrameAttempts);
            }
#endif
        }
    }
}

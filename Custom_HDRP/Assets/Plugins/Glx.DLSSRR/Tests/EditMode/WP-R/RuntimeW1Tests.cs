using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Glx.DLSSRR.Tests.EditMode.WPR
{
    public sealed class RuntimeW1Tests
    {
        FakeDlssRRBackend fake;
        DLSSRRRuntimeService service;
        int errors;

        [SetUp]
        public void Setup()
        {
            errors = 0;
            fake = new FakeDlssRRBackend { RenderWidth = 1280, RenderHeight = 720 };
            service = new DLSSRRRuntimeService(fake, new DlssRRRequirements(640, 360, 3840, 2160, 3), _ => errors++);
        }

        [Test]
        public void RegistrationIsIdempotentAndDoesNotUnregisterReplacement()
        {
            var saved = DlssRRServiceRegistry.Service;
            try
            {
                DlssRRServiceRegistry.Unregister(saved);
                service.Register();
                service.Register();
                Assert.AreSame(service, DlssRRServiceRegistry.Service);
                var other = new DLSSRRRuntimeService();
                DlssRRServiceRegistry.Register(other);
                service.Dispose();
                service.Dispose();
                Assert.AreSame(other, DlssRRServiceRegistry.Service);
                Assert.False(service.QuerySupport(out _, out _));
            }
            finally { DlssRRServiceRegistry.Register(saved); }
        }

        [Test]
        public void NoBackendDoesNotProbeNative()
        {
            var missing = new DLSSRRRuntimeService(log: _ => errors++);
            Assert.False(missing.QuerySupport(out int code, out string reason));
            Assert.AreEqual(1, code);
            Assert.IsNotEmpty(reason);
            Assert.AreEqual(DlssRRAvailability.Unsupported, missing.GetCameraSnapshot(1).Availability);
            Assert.False(missing.QuerySupport(out _, out _));
            Assert.AreEqual(1, errors);
        }

        [Test]
        public void ReadyCameraDiagnosticsDoNotLogErrors()
        {
            service.ReportCameraState(1, DlssRRActiveMode.Off, DlssRRAvailability.Ready,
                DlssRRExecutionOutcome.NotSubmitted, -1, "RR fallback copy/state restore not validated.");
            var snapshot = service.GetCameraSnapshot(1);
            Assert.AreEqual(DlssRRAvailability.Ready, snapshot.Availability);
            Assert.AreEqual(-1, snapshot.FailureCode);
            Assert.AreEqual("RR fallback copy/state restore not validated.", snapshot.FailureReason);
            Assert.AreEqual(0, errors);
            service.ReportCameraState(1, DlssRRActiveMode.Off, DlssRRAvailability.Unsupported,
                DlssRRExecutionOutcome.NotSubmitted, -1, "terminal");
            Assert.AreEqual(1, errors);
        }

        [Test]
        public void PendingHostSupportIsRetriedWithoutErrorLog()
        {
            fake.InitializeSucceeds = false;
            fake.FailureCode = (int)RRResult.Pending;
            fake.FailureReason = "RR Editor host is initializing.";
            service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
            Assert.False(service.QuerySupport(out int code, out string reason));
            Assert.AreEqual((int)RRResult.Pending, code);
            Assert.AreEqual(fake.FailureReason, reason);
            Assert.AreEqual(DlssRRAvailability.Initializing, service.GetCameraSnapshot(1).Availability);
            Assert.AreEqual(0, errors);
            fake.InitializeSucceeds = true;
            fake.SupportQuerySucceeds = true;
            Assert.True(service.QuerySupport(out code, out reason));
            Assert.AreEqual(0, code);
            Assert.AreEqual(DlssRRAvailability.Ready, service.GetCameraSnapshot(1).Availability);
            Assert.AreEqual(0, errors);
        }

        [TestCase(false, 2, DlssRRAvailability.Faulted)]
        [TestCase(true, 3, DlssRRAvailability.Unsupported)]
        [TestCase(true, 5, DlssRRAvailability.Faulted)]
        public void CapabilityFailureCachedUntilRetry(bool initialized, int failure, DlssRRAvailability status)
        {
            fake.InitializeSucceeds = initialized;
            fake.SupportQuerySucceeds = false;
            fake.FailureCode = failure;
            fake.FailureReason = "driver or adapter";
            service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
            Assert.False(service.QuerySupport(out int code, out string reason));
            Assert.AreEqual(failure, code);
            Assert.AreEqual(fake.FailureReason, reason);
            var snapshot = service.GetCameraSnapshot(4);
            Assert.AreEqual(status, snapshot.Availability);
            Assert.AreEqual(failure, snapshot.FailureCode);
            Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, snapshot.RequestedMode);
            Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
            fake.InitializeSucceeds = fake.SupportQuerySucceeds = true;
            Assert.False(service.QuerySupport(out _, out _));
            service.RequestRetry(4);
            Assert.True(service.QuerySupport(out _, out _));
            Assert.AreEqual(1, errors);
        }

        [Test]
        public void ConfigurationAndCliOverrideOnlySpecifiedFields()
        {
            var config = ScriptableObject.CreateInstance<DlssRRConfiguration>();
            try
            {
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                config.mode = DlssRRRequestedMode.SuperResolution;
                config.preset = DlssRRPreset.D;
                Assert.True(service.Configure(config, new[] { "-glxRRMode=RayReconstruction", "-glxRRQuality=Balanced" }));
                Assert.AreEqual(DlssRRPreset.D, service.RequestedPreset);
                service.RequestedMode = DlssRRRequestedMode.Off;
                service.RequestedQuality = DlssRRQualityMode.Performance;
                service.RequestedPreset = DlssRRPreset.Default;
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
                Assert.AreEqual(DlssRRQualityMode.Balanced, service.RequestedQuality);
                Assert.AreEqual(DlssRRPreset.Default, service.RequestedPreset);
                Assert.False(service.Configure(config, new[] { "-glxRRPreset=99" }));
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test]
        public void ExactSizePinnedUntilRevisionAndNoUnverifiedPresets()
        {
            bool Size(uint w, uint expected)
            {
                bool ok = service.TryGetOptimalSettings(w, 1080, service.RequestedQuality, out uint width, out uint height, out _, out _);
                Assert.AreEqual(expected, width);
                Assert.AreEqual(ok ? 720 : 0, height);
                return ok;
            }
            Assert.True(Size(1920, 1280));
            uint revision = service.GetCameraSnapshot(1).Revision;
            fake.RenderWidth = 1234;
            Assert.True(Size(1920, 1280));
            Assert.AreEqual(revision, service.GetCameraSnapshot(1).Revision);
            Assert.True(Size(2048, 1234));
            Assert.Greater(service.GetCameraSnapshot(1).Revision, revision);
            fake.RenderWidth = 1100;
            service.RequestedQuality = DlssRRQualityMode.Balanced;
            Assert.True(Size(2048, 1100));
            fake.RenderWidth = 1102;
            service.RequestedPreset = DlssRRPreset.D;
            Assert.True(Size(2048, 1102));
            service.RequestedPreset = DlssRRPreset.F;
            Assert.False(Size(2048, 0));
            service.RequestedPreset = DlssRRPreset.Default;
            Assert.False(Size(0, 0));
            Assert.False(Size(uint.MaxValue, 0));
            fake.RenderWidth = 639;
            Assert.False(Size(1920, 0));
            Assert.AreEqual(4, service.GetCameraSnapshot(1).FailureCode);
            fake.RenderWidth = 1280;
            Assert.False(Size(1920, 0));
            service.RequestRetry(1);
            Assert.True(Size(1920, 1280));
        }

        [Test]
        public void ProfileAndDynamicDeclarationsFailClosed()
        {
            bool Available(out DlssRRContentProfileSnapshot snapshot)
            {
                bool ok = service.TryGetCoverageProfile(1, out snapshot, out int code, out string reason);
                Assert.AreEqual(ok, code == 0);
                Assert.AreEqual(ok, string.IsNullOrEmpty(reason));
                return ok;
            }
            bool Certify(params ulong[] keys) => service.CertifyContent(1, 1, 1, 1, keys);
            var first = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var second = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var material = new Material(Shader.Find("HDRP/Lit"));
            var firstRenderer = first.GetComponent<Renderer>();
            var secondRenderer = second.GetComponent<Renderer>();
            firstRenderer.sharedMaterial = secondRenderer.sharedMaterial = material;
            bool Register(ulong key, DlssRRRenderableClass classes, bool ready) =>
                service.RegisterDynamic(1, key, key == 11 ? secondRenderer : firstRenderer, 0, classes, ready);
            var asset = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            try
            {
                Assert.True(Available(out var unbound));
                Assert.AreEqual(DLSSRRRuntimeService.DefaultProfileId, unbound.ProfileId);
                asset.supportedClasses = DlssRRRenderableClass.DeferredLit;
                asset.specularHitDistanceExpected = true;
                service.BindProfile(1, asset);
                Assert.False(Available(out _));
                asset.profileId = asset.version = asset.producerVersion = 1;
                service.BindProfile(1, asset);
                Assert.True(Available(out var bound));
                Assert.AreEqual(1UL, bound.ProfileId);
                Assert.False(Certify(10));
                service.DeclareDynamic(1, 10);
                Assert.False(Certify(10));
                Register(10, DlssRRRenderableClass.Unlit, true);
                Assert.False(Available(out _));
                Register(10, asset.supportedClasses, false);
                Assert.False(Available(out _));
                Register(10, asset.supportedClasses, true);
                Assert.True(Available(out _));
                Assert.False(Certify(11));
                Assert.True(Certify(10));
                Register(11, asset.supportedClasses, true);
                Assert.True(Available(out _));
                Assert.False(Certify(10, 10));
                Assert.False(Certify(10));
                Assert.True(Certify(11, 10));
                service.RemoveDynamic(1, 11);
                Assert.True(Available(out _));
                Assert.False(Certify(10, 11));
                Assert.True(Certify(10));
                service.InvalidateContent(1);
                Assert.True(Available(out _));
                Assert.True(Certify());
                Assert.False(Certify(10));
                Register(10, asset.supportedClasses, true);
                Assert.True(Certify(10));
                service.BindProfile(1, asset);
                Assert.True(Available(out _));
                Assert.False(Certify(10));
                Assert.True(Certify());
                Assert.False(Register(0, asset.supportedClasses, true));
                Assert.True(Certify());
                asset.version++;
                Assert.False(Available(out _));
                asset.version--;
                service.BindProfile(1, asset);
                Assert.True(Available(out _));
                service.UnbindProfile(1);
                Assert.True(Available(out var fallback));
                Assert.AreEqual(DLSSRRRuntimeService.DefaultProfileId, fallback.ProfileId);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void LiveDynamicSlotsRequireIndependentInventoryAndReattestation()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var renderer = go.GetComponent<Renderer>();
            var first = new Material(Shader.Find("HDRP/Lit"));
            var second = new Material(first);
            var asset = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            try
            {
                renderer.sharedMaterials = new[] { first, second };
                asset.certified = asset.specularHitDistanceExpected = true;
                asset.profileId = asset.version = asset.producerVersion = 1;
                asset.supportedClasses = DlssRRRenderableClass.DeferredLit;
                service.BindProfile(1, asset);
                service.BindProfile(2, asset);
                bool Register(ulong key, int slot, int camera = 1) =>
                    service.RegisterDynamic(camera, key, renderer, slot, DlssRRRenderableClass.DeferredLit, true);
                bool Certify(ulong[] keys, int camera = 1) => service.CertifyContent(camera, 1, 1, 1, keys);
                bool Available(int camera = 1) => service.TryGetCoverageProfile(camera, out _, out _, out _);
                var expectedKeys = new ulong[] { 11, 12 };
                Assert.True(Certify(Array.Empty<ulong>(), 2));
                Assert.True(Register(11, 0));
                Assert.False(Certify(new ulong[] { 11 }), "One registered material cannot attest a two-slot renderer");
                Assert.False(Register(12, 0), "Two keys cannot attest the same slot");
                Assert.False(Certify(expectedKeys));
                Assert.True(Register(12, 1));
                Assert.True(Available());
                Assert.True(Certify(expectedKeys));
                uint revision = service.GetCameraSnapshot(1).Revision;
                renderer.sharedMaterials = new[] { second, first };
                Assert.False(Available());
                Assert.Greater(service.GetCameraSnapshot(1).Revision, revision);
                Assert.True(Available(2));
                Assert.False(Certify(expectedKeys));
                Assert.True(Register(11, 0));
                Assert.True(Register(12, 1));
                Assert.True(Available());
                Assert.True(Certify(expectedKeys));
                first.SetFloat("_Smoothness", .125f);
                Assert.False(Available(), "An in-place material edit invalidates the camera");
                Assert.True(Register(11, 0));
                Assert.True(Register(12, 1));
                Assert.True(Available());
                Assert.True(Certify(expectedKeys));
                renderer.enabled = false;
                Assert.False(Available());
                renderer.enabled = true;
                Assert.True(Available());
                Assert.True(Register(11, 0));
                Assert.True(Register(12, 1));
                Assert.True(Certify(expectedKeys));
                UnityEngine.Object.DestroyImmediate(go);
                Assert.False(Available());
                Assert.False(Certify(expectedKeys));
                Assert.True(Available(2));
                Assert.AreEqual(DlssRRActiveMode.Off, service.GetCameraSnapshot(1).ActiveMode);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, service.GetCameraSnapshot(1).LastExecutionOutcome);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void DynamicRefractionCannotCertifyAsPlainTransparencyOrDeferred()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var renderer = go.GetComponent<Renderer>();
            var material = new Material(Shader.Find("HDRP/Lit"));
            var asset = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            try
            {
                renderer.sharedMaterial = material;
                asset.certified = asset.specularHitDistanceExpected = true;
                asset.profileId = asset.version = asset.producerVersion = 1;
                asset.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.Transparent;
                asset.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                service.BindProfile(1, asset);
                const ulong key = 10;
                var expected = new[] { key };
                material.SetFloat("_SurfaceType", 1f);
                foreach (var (model, keyword) in new[] { (1f, "_REFRACTION_PLANE"), (2f, "_REFRACTION_SPHERE"), (3f, "_REFRACTION_THIN") })
                {
                    material.SetFloat("_RefractionModel", model);
                    material.EnableKeyword(keyword);
                    Assert.That(material.IsKeywordEnabled(keyword));
                    foreach (var classification in new[] { DlssRRRenderableClass.Transparent, DlssRRRenderableClass.DeferredLit })
                    {
                        Assert.True(service.RegisterDynamic(1, key, renderer, 0, classification, true));
                        Assert.False(service.CertifyContent(1, 1, 1, 1, expected));
                        Assert.False(service.TryGetCoverageProfile(1, out _, out _, out var reason));
                        Assert.That(reason, Is.EqualTo("Dynamic HDRP refraction lacks a supported RR guide contract"));
                    }
                    material.DisableKeyword(keyword);
                }
                material.SetFloat("_RefractionModel", 0f);
                Assert.True(service.RegisterDynamic(1, key, renderer, 0, DlssRRRenderableClass.Transparent, true));
                Assert.True(service.CertifyContent(1, 1, 1, 1, expected));
                Assert.True(service.TryGetCoverageProfile(1, out _, out _, out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void CameraBindingRequiresMatchingOwnerInventoryAndCurrentAsset()
        {
            var previous = DlssRRServiceRegistry.Service;
            var go = new GameObject("RR coverage camera", typeof(Camera));
            var asset = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            try
            {
                DlssRRServiceRegistry.Register(service);
                int id = go.GetComponent<Camera>().GetInstanceID();
                var binding = go.AddComponent<DlssRRCameraBinding>();
                binding.profile = asset;
                asset.certified = asset.specularHitDistanceExpected = asset.sssGuideExpected = true;
                asset.profileId = 7;
                asset.version = 3;
                asset.producerVersion = 1;
                asset.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.Sss;
                binding.Rebind();
                var empty = Array.Empty<ulong>();
                Assert.False(service.CertifyContent(id, 8, 3, 1, empty));
                Assert.False(service.CertifyContent(id, 7, 2, 1, empty));
                Assert.False(service.CertifyContent(id, 7, 3, 2, empty));
                Assert.True(service.CertifyContent(id, 7, 3, 1, empty));
                Assert.True(service.TryGetCoverageProfile(id, out var p, out var code, out var reason));
                Assert.AreEqual(0, code);
                Assert.IsEmpty(reason);
                Assert.AreEqual(new DlssRRContentProfileSnapshot(7, 3, 1, asset.supportedClasses,
                    DlssRRTransparencyPolicy.Unsupported, true, false, true), p);
                binding.profile = null;
                binding.Rebind();
                Assert.True(service.TryGetCoverageProfile(id, out var unbound, out code, out reason));
                Assert.AreEqual(0, code);
                Assert.AreEqual(DLSSRRRuntimeService.DefaultProfileId, unbound.ProfileId);
                binding.profile = asset;
                binding.Rebind();
                Assert.True(service.CertifyContent(id, 7, 3, 1, empty));
                binding.enabled = false;
                Assert.False(service.TryGetCoverageProfile(id, out _, out _, out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(asset);
                DlssRRServiceRegistry.Unregister(service);
                if (previous != null) DlssRRServiceRegistry.Register(previous);
            }
        }

        [UnityTest, Explicit("Requires an isolated graphical Windows D3D12 Editor with authorized RR, an RR-enabled HDRP asset and scene, and Play Mode domain reload disabled")]
        public IEnumerator UserStopWhilePausedRetiresRrAcrossTwoPlaySessions()
        {
            Assert.IsFalse(Application.isBatchMode);
            Assert.AreEqual(UnityEngine.Rendering.GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            Assert.IsTrue(UnityEditor.EditorSettings.enterPlayModeOptionsEnabled &&
                (UnityEditor.EditorSettings.enterPlayModeOptions & UnityEditor.EnterPlayModeOptions.DisableDomainReload) != 0);
            Assert.IsFalse(UnityEditor.EditorApplication.isPaused);

            var host = Type.GetType("Glx.DLSSRR.Editor.DlssRREditorHostRuntime, Assembly-CSharp-Editor-firstpass", true);
            const BindingFlags members = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            T Read<T>(string name) => (T)host.GetProperty(name, members).GetValue(null);
            var stop = host.GetMethod("RequestStop", members, null, Type.EmptyTypes, null);
            Assert.IsNotNull(stop);
            Assert.IsFalse(Read<bool>("Active"), "Start in Edit Mode without an active RR host.");

            string previousLogDirectory = null;
            for (int cycle = 1; cycle <= 2; ++cycle)
            {
                yield return new EnterPlayMode(expectDomainReload: false);
                try
                {
                    double deadline = UnityEditor.EditorApplication.timeSinceStartup + 90;
                    while (!Read<bool>("Active") || !Read<bool>("VisibleProofVerified"))
                    {
                        Assert.IsNull(Read<string>("Error"));
                        Assert.Less(UnityEditor.EditorApplication.timeSinceStartup, deadline,
                            $"Play session {cycle}: no live RR frame; host is {Read<string>("State")}.");
                        yield return null;
                    }
                    Assert.Greater(Read<int>("SuccessfulFrames"), 0);
                    var logDirectory = Read<string>("HostLogDirectory");
                    Assert.That(logDirectory, Is.Not.Null.And.Not.Empty.And.Not.EqualTo(previousLogDirectory));
                    previousLogDirectory = logDirectory;

                    UnityEditor.EditorApplication.isPaused = true;
                    yield return null;
                    Assert.IsTrue(UnityEditor.EditorApplication.isPaused && Read<bool>("Active"));
                    stop.Invoke(null, null); // Same Stop action as the RR Debug window; do not exit Play Mode yet.
                    deadline = UnityEditor.EditorApplication.timeSinceStartup + 30;
                    while (Read<bool>("Active"))
                    {
                        Assert.IsTrue(UnityEditor.EditorApplication.isPaused && UnityEditor.EditorApplication.isPlaying);
                        Assert.Less(UnityEditor.EditorApplication.timeSinceStartup, deadline,
                            $"Play session {cycle}: RR Stop stalled while paused in {Read<string>("State")}.");
                        yield return null;
                    }
                    Assert.IsTrue(UnityEditor.EditorApplication.isPaused && UnityEditor.EditorApplication.isPlaying);
                    Assert.IsNull(Read<string>("Error"));
                    Assert.AreEqual("Stopped", Read<string>("State"));
                    Assert.Zero(Read<int>("SdkStopStatus"));
                    ulong target = Read<ulong>("SdkStopFenceTarget");
                    Assert.Greater(target, Read<ulong>("SdkStartTarget"));
                    Assert.That(Read<ulong>("SdkStopFenceCompleted"), Is.GreaterThanOrEqualTo(target).And.Not.EqualTo(ulong.MaxValue));
                    Assert.Zero(Read<int>("PresentRestoreStatus"));
                    Assert.Zero(Read<int>("HostResetStatus"));
                }
                finally
                {
                    UnityEditor.EditorApplication.isPaused = false;
                    if (Read<bool>("Active")) stop.Invoke(null, null);
                }
                yield return new ExitPlayMode();
            }
        }

        [UnityTest]
        public IEnumerator LoadedSceneChangesRevokeCoverageUntilReattested()
        {
            const string path = "Assets/Scenes/SampleScene.unity";
            yield return new EnterPlayMode();
            var runtime = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            Assert.IsNotNull(runtime);
            runtime.Register();
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            profile.certified = profile.specularHitDistanceExpected = true;
            profile.profileId = profile.version = profile.producerVersion = 1;
            profile.supportedClasses = DlssRRRenderableClass.DeferredLit;
            const int first = 1, second = 2, provisional = 3;
            bool Certify(int id) => runtime.CertifyContent(id, 1, 1, 1, Array.Empty<ulong>());
            void Attest()
            {
                Assert.True(Certify(first));
                Assert.True(Certify(second));
                Assert.True(runtime.TryGetCoverageProfile(first, out _, out _, out _));
                Assert.True(runtime.TryGetCoverageProfile(second, out _, out _, out _));
                Assert.True(runtime.DeclareDynamic(provisional, 11));
            }
            void Invalidated(string change, uint before)
            {
                Assert.AreEqual(before + 3u, runtime.Revision, change);
                foreach (int id in new[] { first, second, provisional })
                {
                    Assert.True(runtime.TryGetCoverageProfile(id, out _, out var code, out _), change);
                    Assert.AreEqual(0, code, change);
                }
                Assert.False(runtime.CertifyContent(provisional, 1, 1, 1, new ulong[] { 11 }),
                    "The provisional dynamic registration must not survive a scene change");
                Debug.Log($"[RR coverage] {change}: dynamic inventory cleared while the profile stays usable");
            }

            var original = SceneManager.GetActiveScene();
            Assert.False(SceneManager.GetSceneByPath(path).isLoaded);
            try
            {
                runtime.BindProfile(first, profile);
                runtime.BindProfile(second, profile);
                runtime.BindProfile(provisional, profile);
                Attest();
                uint revision = runtime.Revision;
                var load = EditorSceneManager.LoadSceneAsyncInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Additive));
                Assert.IsNotNull(load);
                yield return load;
                var added = SceneManager.GetSceneByPath(path);
                Assert.True(added.isLoaded);
                Assert.AreEqual(original, SceneManager.GetActiveScene());
                Invalidated("additive load", revision);

                Attest();
                revision = runtime.Revision;
                Assert.True(SceneManager.SetActiveScene(added));
                Invalidated("active scene switch", revision);

                Assert.True(SceneManager.SetActiveScene(original));
                Attest();
                revision = runtime.Revision;
                var unload = SceneManager.UnloadSceneAsync(added);
                Assert.IsNotNull(unload);
                yield return unload;
                Assert.False(SceneManager.GetSceneByPath(path).isLoaded);
                Invalidated("additive unload", revision);

                Assert.True(Certify(first));
                Assert.True(runtime.TryGetCoverageProfile(first, out _, out _, out _));
                Assert.True(runtime.TryGetCoverageProfile(second, out _, out _, out _));
                Assert.AreEqual(DlssRRActiveMode.Off, runtime.GetCameraSnapshot(first).ActiveMode);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, runtime.GetCameraSnapshot(first).LastExecutionOutcome);
            }
            finally
            {
                runtime.UnbindProfile(first);
                runtime.UnbindProfile(second);
                runtime.UnbindProfile(provisional);
                UnityEngine.Object.Destroy(profile);
            }
            yield return new ExitPlayMode();
        }

        [Test]
        public void InvalidProfileDeclarationsCannotBeCertified()
        {
            var asset = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            try
            {
                asset.certified = true;
                asset.profileId = asset.version = asset.producerVersion = 1;
                void Reject(DlssRRRenderableClass classes)
                {
                    asset.supportedClasses = classes;
                    service.BindProfile(1, asset);
                    Assert.False(service.CertifyContent(1, 1, 1, 1, Array.Empty<ulong>()));
                    Assert.False(service.TryGetCoverageProfile(1, out _, out var code, out var reason));
                    Assert.AreNotEqual(0, code);
                    Assert.IsNotEmpty(reason);
                }
                Reject(DlssRRRenderableClass.DeferredLit);
                asset.specularHitDistanceExpected = true;
                Reject(0);
                Reject((DlssRRRenderableClass)(1UL << 63));
                Reject(DlssRRRenderableClass.Sss);
                Reject(DlssRRRenderableClass.RtSss);
                Reject(DlssRRRenderableClass.Transparent);
                asset.transparencyPolicy = (DlssRRTransparencyPolicy)99;
                Reject(DlssRRRenderableClass.DeferredLit);
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void SignedSponzaDeclarationBindsAndCertifiesStaticOnlyContent()
        {
            var asset = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            try
            {
                asset.certified = true;
                asset.profileId = 1;
                asset.version = 1;
                asset.producerVersion = 1;
                asset.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                    DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss;
                asset.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
                asset.sssGuideExpected = true;
                asset.rtSssGuideExpected = false;
                asset.specularHitDistanceExpected = true;
                service.BindProfile(1, asset);
                Assert.True(service.CertifyContent(1, 1, 1, 1, Array.Empty<ulong>()));
                Assert.True(service.TryGetCoverageProfile(1, out var profile, out var code, out var reason));
                Assert.AreEqual(0, code);
                Assert.IsEmpty(reason);
                Assert.AreEqual(0xB1UL, (ulong)profile.SupportedClasses);
                Assert.AreEqual(DlssRRTransparencyPolicy.ColorBeforeTransparency, profile.TransparencyPolicy);
                Assert.True(profile.SssGuideExpected);
                Assert.False(profile.RtSssGuideExpected);
                Assert.True(profile.SpecularHitDistanceExpected);
                asset.rtSssGuideExpected = true;
                Assert.False(service.CertifyContent(1, 1, 1, 1, Array.Empty<ulong>()));
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void VramAndReportsArePerCamera()
        {
            fake.EstimatedVramBytes = 1UL << 35;
            Assert.True(service.TryGetVram(1, out ulong bytes, out _, out _));
            Assert.AreEqual(bytes, service.GetCameraSnapshot(1).EstimatedVramBytes);
            Assert.AreEqual(0, service.GetCameraSnapshot(2).EstimatedVramBytes);
            service.ReportCameraState(2, DlssRRActiveMode.Off, DlssRRAvailability.Unsupported,
                DlssRRExecutionOutcome.NotSubmitted, 42, "coverage");
            Assert.AreEqual(42, service.GetCameraSnapshot(2).FailureCode);
            Assert.AreEqual(0, service.GetCameraSnapshot(1).FailureCode);
        }

        bool Create()
        {
            service.ReportCameraState(1, DlssRRActiveMode.RayReconstruction, DlssRRAvailability.Ready,
                DlssRRExecutionOutcome.NotSubmitted, 0, null);
            fake.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), 1, 11, 9);
            return service.TryQueueViewportCommand(DlssRRViewportCommand.Create, 1, default, out _, out _, out _);
        }

        [Test]
        public void QueueFaultSurvivesReportsAndResetButRevisionRechecksSupport()
        {
            fake.QueueSucceeds = false;
            fake.FailureCode = 6;
            Assert.False(Create());
            Assert.AreEqual(DlssRRActiveMode.RayReconstruction, service.GetCameraSnapshot(1).ActiveMode);
            service.ReportCameraState(1, DlssRRActiveMode.Off, DlssRRAvailability.Ready, DlssRRExecutionOutcome.NotSubmitted, 0, null);
            service.RequestResetHistory(1);
            var snapshot = service.GetCameraSnapshot(1);
            Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
            Assert.AreEqual(DlssRRExecutionOutcome.QueueFailed, snapshot.LastExecutionOutcome);
            Assert.AreEqual(6, snapshot.FailureCode);
            Assert.AreEqual(DlssRRAvailability.Faulted, snapshot.Availability);
            fake.QueueSucceeds = true;
            Assert.False(Create());
            fake.SupportQuerySucceeds = false;
            service.RequestedPreset = DlssRRPreset.D;
            Assert.False(service.QuerySupport(out _, out _));
            fake.SupportQuerySucceeds = true;
            service.RequestRetry(1);
            Assert.True(Create());
        }

        [Test]
        public void PendingCodeRetainsTicketAndStaleFaultCannotPoisonRetry()
        {
            Assert.True(Create());
            var ticket = fake.Ticket;
            fake.Ticket = default;
            fake.FailureCode = 8;
            Assert.False(service.TryGetSubmissionResult(11, out var outcome, out int code, out _));
            Assert.AreEqual(DlssRRExecutionOutcome.Queued, outcome);
            Assert.AreEqual(0, code);
            Assert.AreEqual(0, errors);
            service.RequestRetry(1);
            fake.Ticket = ticket;
            fake.SubmissionOutcome = DlssRRExecutionOutcome.SpatialFallback;
            Assert.True(service.TryGetSubmissionResult(11, out _, out _, out _));
            Assert.True(service.QuerySupport(out _, out _));
            Assert.AreEqual(DlssRRAvailability.Ready, service.GetCameraSnapshot(1).Availability);
        }

        [Test]
        public void WrongEventAndDuplicateTicketFailClosed()
        {
            fake.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), (int)RREvent.Update, 12, 9);
            Assert.False(service.TryQueueViewportCommand(DlssRRViewportCommand.Create, 1, default, out var ticket, out int code, out _));
            Assert.AreEqual(0, ticket.SubmissionId);
            Assert.AreEqual(4, code);
            service.RequestRetry(1);
            Assert.True(Create());
            fake.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), (int)RREvent.Allocate, 11, 9);
            Assert.False(service.TryQueueViewportCommand(DlssRRViewportCommand.Allocate, 1, default, out ticket, out code, out _));
            Assert.AreEqual(0, ticket.SubmissionId);
            Assert.AreEqual(4, code);
            Assert.AreEqual(DlssRRExecutionOutcome.QueueFailed, service.GetCameraSnapshot(1).LastExecutionOutcome);
        }

        [Test, Category("C5AtomicBatch")]
        public void BatchRequestFreezesCallerArraysAndReuseNeedsRecordedBootstrap()
        {
            fake.BatchCapacity = 3;
            var matrix = new float[16];
            matrix[0] = 1;
            var resources = FrameInputs(7);
            var initial = FrameBatch(12, true, true, 3, 7, matrix, resources);
            matrix[0] = 5;
            resources[0] = default;
            initial.CopyFrame().Constants.CameraViewToClip[0] = 9;
            initial.CopyFrame().Resources[0] = default;
            initial.CopyViewport().WorldToCameraView[0] = 9;
            Assert.AreEqual(1f, initial.CopyFrame().Constants.CameraViewToClip[0]);
            Assert.AreEqual(1f, initial.CopyViewport().WorldToCameraView[0]);
            Assert.AreEqual(new IntPtr(1), initial.CopyFrame().Resources[0].NativeResource);

            Assert.True(service.TryCommitFrameBatch(1, initial, out var bootstrap, out _, out _));
            Assert.AreEqual(new[] { (int)RREvent.Create, (int)RREvent.Allocate, (int)RREvent.Evaluate },
                new[] { bootstrap.Create.EventId, bootstrap.Allocate.EventId, bootstrap.Evaluate.EventId });
            var reuse = FrameBatch(13, false, false, 3, 7);
            Assert.False(service.TryCommitFrameBatch(1, reuse, out var pending, out _, out _));
            Assert.IsNull(pending);
            Assert.AreEqual(1, fake.BatchAttempts);
            fake.SimulateRecordedBatch(bootstrap);
            Assert.True(service.TryGetSubmissionResult(bootstrap.Create.SubmissionId, out _, out _, out _));
            Assert.True(service.TryGetSubmissionResult(bootstrap.Allocate.SubmissionId, out _, out _, out _));
            Assert.True(service.TryGetSubmissionResult(bootstrap.Evaluate.SubmissionId, out var outcome, out _, out _));
            Assert.AreEqual(DlssRRExecutionOutcome.Success, outcome);
            Assert.False(service.TryCancelUnhandedFrameBatch(bootstrap));
            Assert.False(service.TryCommitFrameBatch(1, FrameBatch(12, false, false, 3, 7), out _, out _, out _));
            Assert.False(service.TryCommitFrameBatch(1, FrameBatch(13, false, false, 4, 7), out _, out _, out _));
            Assert.False(service.TryCommitFrameBatch(1, FrameBatch(13, false, false, 3, 8), out _, out _, out _));
            Assert.False(service.TryCommitFrameBatch(1, FrameBatch(13, false, false, 3, 7, preset: DlssRRPreset.D), out _, out _, out _));
            Assert.AreEqual(1, fake.BatchAttempts);
            Assert.True(service.TryCommitFrameBatch(1, reuse, out var next, out _, out _));
            Assert.Zero(next.Create.SubmissionId);
            Assert.Zero(next.Allocate.SubmissionId);
            Assert.AreEqual(4, next.Evaluate.SubmissionId);
            Assert.AreEqual(13u, next.Evaluate.FrameIndex);
        }

        [Test, Category("C5AtomicBatch")]
        public void BatchCapacityFailurePublishesNothingAndCannotReuseCancelledGeneration()
        {
            fake.BatchCapacity = 2;
            Assert.False(service.TryCommitFrameBatch(1, FrameBatch(0, true, true, 3, 7), out _, out _, out _));
            Assert.False(service.TryCommitFrameBatch(1, FrameBatch(12, true, false, 3, 7), out _, out _, out _));
            Assert.Zero(fake.BatchAttempts);
            var request = FrameBatch(12, true, true, 3, 7);
            Assert.False(service.TryCommitFrameBatch(1, request, out var rejected, out _, out _));
            Assert.IsNull(rejected);
            Assert.Zero(fake.ReservedBatchTickets);
            Assert.Zero(fake.IssuedBatchTickets);
            Assert.AreEqual(DlssRRExecutionOutcome.QueueFailed, service.GetCameraSnapshot(1).LastExecutionOutcome);

            fake.BatchCapacity = 3;
            service.RequestRetry(1);
            Assert.True(service.TryCommitFrameBatch(1, request, out var batch, out _, out _));
            Assert.AreEqual(1, batch.Create.SubmissionId);
            Assert.False(service.TryCancelUnhandedFrameBatch(new DlssRRFrameBatch(request, batch.Create, batch.Evaluate, batch.Allocate)));
            Assert.Zero(fake.BatchCancellations);
            Assert.True(service.TryCancelUnhandedFrameBatch(batch));
            Assert.False(service.TryCancelUnhandedFrameBatch(batch));
            Assert.AreEqual(1, fake.BatchCancellations);
            Assert.Zero(fake.ReservedBatchTickets);
            Assert.False(service.TryGetSubmissionResult(batch.Evaluate.SubmissionId, out _, out _, out _));
            service.RequestRetry(1);
            Assert.False(service.TryCommitFrameBatch(1, FrameBatch(13, true, true, 3, 8), out _, out _, out _));
            Assert.AreEqual(2, fake.BatchAttempts);
        }

        [Test, Category("C5ResetLifecycle")]
        public void FrameResetWaitsForTheMatchingEvaluateAndPreservesANewerRequest()
        {
            fake.BatchCapacity = 3;
            service.StageFrameReset(1);
            var bootstrap = Commit(12, true);
            fake.SimulateRecordedBatch(bootstrap);
            Assert.True(service.TryGetSubmissionResult(bootstrap.Create.SubmissionId, out _, out _, out _));
            Assert.True(service.TryGetSubmissionResult(bootstrap.Allocate.SubmissionId, out _, out _, out _));
            Assert.True(service.HasPendingFrameReset(1));
            Record(bootstrap);
            Assert.False(service.HasPendingFrameReset(1));

            service.RequestResetHistory(1);
            var request = FrameBatch(13, false, false, 3, 7);
            Assert.True(service.TryCommitFrameBatch(1, request, out var firstReset, out _, out _));
            Assert.False(request.CopyFrame().Constants.Reset);
            Assert.True(firstReset.Request.CopyFrame().Constants.Reset);
            Assert.False(service.TryGetSubmissionResult(firstReset.Evaluate.SubmissionId, out var outcome, out _, out _));
            Assert.AreEqual(DlssRRExecutionOutcome.Queued, outcome);
            service.StageFrameReset(1);
            service.StageFrameReset(1);
            Assert.False(service.TryCommitFrameBatch(1, FrameBatch(14, false, false, 3, 7), out _, out int code, out _));
            Assert.AreEqual((int)RRResult.Pending, code);
            Assert.AreEqual(2, fake.BatchAttempts);

            fake.SimulateRecordedBatch(firstReset);
            Record(firstReset);
            Assert.True(service.HasPendingFrameReset(1));
            var secondReset = Commit(14);
            Assert.True(secondReset.Request.CopyFrame().Constants.Reset);
            fake.SimulateRecordedBatch(secondReset);
            Record(secondReset);
            Assert.False(service.HasPendingFrameReset(1));
            Assert.False(Commit(15).Request.CopyFrame().Constants.Reset);

            DlssRRFrameBatch Commit(uint index, bool first = false)
            {
                Assert.True(service.TryCommitFrameBatch(1, FrameBatch(index, first, first, 3, 7), out var batch, out _, out var reason), reason);
                return batch;
            }

            void Record(DlssRRFrameBatch batch)
            {
                Assert.True(service.TryGetSubmissionResult(batch.Evaluate.SubmissionId, out var result, out int failure, out _));
                Assert.AreEqual(DlssRRExecutionOutcome.Success, result);
                Assert.Zero(failure);
            }
        }

        [Test, Category("C5ResetLifecycle")]
        public void FrameResetSurvivesCapacityRejectionAndConfirmedCancellation()
        {
            fake.BatchCapacity = 2;
            service.StageFrameReset(1);
            Assert.False(service.TryCommitFrameBatch(1, FrameBatch(12, true, false, 3, 7), out _, out _, out _));
            Assert.Zero(fake.BatchAttempts);
            Assert.True(service.HasPendingFrameReset(1));
            var request = FrameBatch(12, true, true, 3, 7);
            Assert.False(service.TryCommitFrameBatch(1, request, out _, out _, out _));
            Assert.Zero(fake.IssuedBatchTickets);
            Assert.True(service.HasPendingFrameReset(1));
            fake.BatchCapacity = 3;
            service.RequestRetry(1);
            Assert.True(service.TryCommitFrameBatch(1, request, out var batch, out _, out _));
            Assert.True(service.TryCancelUnhandedFrameBatch(batch));
            Assert.False(service.TryGetSubmissionResult(batch.Evaluate.SubmissionId, out _, out _, out _));
            Assert.True(service.HasPendingFrameReset(1));
        }

        [TestCase(false), TestCase(true), Category("C5ResetLifecycle")]
        public void FrameResetSurvivesWrongEpochOrFallbackReceipt(bool stale)
        {
            fake.BatchCapacity = 3;
            service.StageFrameReset(1);
            Assert.True(service.TryCommitFrameBatch(1, FrameBatch(12, true, true, 3, 7), out var batch, out _, out _));
            if (stale)
            {
                service.RequestRetry(1);
                fake.SimulateRecordedBatch(batch);
            }
            else
            {
                fake.Ticket = batch.Evaluate;
                fake.SubmissionOutcome = DlssRRExecutionOutcome.SpatialFallback;
            }
            Assert.True(service.TryGetSubmissionResult(batch.Evaluate.SubmissionId, out var outcome, out _, out _));
            Assert.AreEqual(stale ? DlssRRExecutionOutcome.Success : DlssRRExecutionOutcome.SpatialFallback, outcome);
            Assert.True(service.HasPendingFrameReset(1));
        }

        [Test, Category("C5ResetLifecycle")]
        public void UnknownResetReceiptBlocksFurtherBatchesWithoutConsumingReset()
        {
            fake.BatchCapacity = 3;
            Assert.True(service.TryCommitFrameBatch(1, FrameBatch(12, true, true, 3, 7), out var bootstrap, out _, out _));
            fake.SimulateRecordedBatch(bootstrap);
            Assert.True(service.TryGetSubmissionResult(bootstrap.Evaluate.SubmissionId, out _, out _, out _));
            service.StageFrameReset(1);
            Assert.True(service.TryCommitFrameBatch(1, FrameBatch(13, false, false, 3, 7), out var batch, out _, out _));
            fake.FailureCode = (int)RRResult.Internal;
            Assert.False(service.TryGetSubmissionResult(batch.Evaluate.SubmissionId, out var outcome, out int code, out _));
            Assert.AreEqual(DlssRRExecutionOutcome.Queued, outcome);
            Assert.AreEqual((int)RRResult.Internal, code);
            Assert.True(service.HasPendingFrameReset(1));
            service.RequestRetry(1);
            Assert.False(service.TryCommitFrameBatch(1, FrameBatch(14, false, false, 3, 7), out _, out _, out _));
            Assert.AreEqual(2, fake.BatchAttempts);
        }

        static DlssRRFrameBatchRequest FrameBatch(uint index, bool first, bool reset, ulong device, ulong generation,
            float[] matrix = null, DlssRRResourceDesc[] resources = null, DlssRRPreset preset = DlssRRPreset.F)
        {
            var viewport = new DlssRRViewportDesc(1, 320, 240, 640, 480, DlssRRQualityMode.Quality, preset,
                true, true, false, matrix, matrix);
            var zero = new float[16];
            var vector = new float[3];
            var constants = new DlssRRConstants(matrix ?? zero, zero, zero, zero, zero, 0, 0, 1, 1, vector, vector, vector, vector,
                .1f, 100, 1, 4f / 3f, true, false, reset);
            var frame = new DlssRRFrameSubmission(1, index, 1, 1, constants,
                resources ?? FrameInputs(generation),
                Resource(DlssRRResourceSemantic.FallbackColor, 2, generation, 640, 480),
                Resource(DlssRRResourceSemantic.OutputColor, 3, generation, 640, 480));
            return new DlssRRFrameBatchRequest(device, viewport, frame, first);
        }

        static DlssRRResourceDesc[] FrameInputs(ulong generation, bool sss = false)
        {
            var inputs = new[]
            {
                Resource(DlssRRResourceSemantic.InputColor, 1, generation),
                Resource(DlssRRResourceSemantic.Depth, 4, generation, format: 40),
                Resource(DlssRRResourceSemantic.MotionVectors, 5, generation, format: 34),
                Resource(DlssRRResourceSemantic.Albedo, 6, generation),
                Resource(DlssRRResourceSemantic.SpecularAlbedo, 7, generation),
                Resource(DlssRRResourceSemantic.NormalRoughness, 8, generation),
                Resource(DlssRRResourceSemantic.SpecularHitDistance, 9, generation, format: 41),
                Resource(DlssRRResourceSemantic.ColorBeforeTransparency, 10, generation)
            };
            return sss ? inputs.Append(Resource(DlssRRResourceSemantic.SubsurfaceScattering, 11, generation, format: 54)).ToArray() : inputs;
        }

        static DlssRRResourceDesc Resource(DlssRRResourceSemantic semantic, int pointer, ulong generation,
            uint width = 320, uint height = 240, uint format = 10) =>
            new DlssRRResourceDesc(new IntPtr(pointer), generation, width, height, format, semantic, 0, DlssRRResourceLifetime.ValidUntilPresent, false);

        [TestCase(false), TestCase(true)]
        public unsafe void CompactFrameInputsMarshalWithoutAliasingOutputOrFallback(bool sss)
        {
            var inputs = FrameInputs(7, sss);
            Array.Reverse(inputs);
            var request = FrameBatch(12, true, true, 3, 7, resources: inputs);
            var frame = request.CopyFrame();
            var scratch = stackalloc NativeRRResourceDesc[9];
            Assert.IsTrue(request.MatchesFrameResources());
            Assert.IsTrue(NativeRRConvert.Frame(frame, scratch, 9, out var native));
            Assert.AreEqual(sss ? 9u : 8u, native.resourceCount);
            Assert.IsTrue(native.resources == scratch);
            Assert.AreEqual(2UL, native.fallbackColor.nativeResource);
            Assert.AreEqual(3UL, native.rrOutput.nativeResource);
            for (int i = 0; i < inputs.Length; i++)
            {
                Assert.AreEqual((uint)inputs[i].Semantic, scratch[i].semantic);
                Assert.AreEqual((ulong)inputs[i].NativeResource.ToInt64(), scratch[i].nativeResource);
                Assert.AreEqual(7UL, scratch[i].resourceGeneration);
            }
        }

        [TestCase("missing"), TestCase("output slot"), TestCase("fallback slot"), TestCase("duplicate guide"),
         TestCase("aliased output"), TestCase("aliased fallback"), TestCase("aliased guide"),
         TestCase("stale generation"), TestCase("wrong dimensions"), TestCase("wrong format")]
        public unsafe void InvalidFrameInputsNeverReachBatchReservationOrProduceAbiDescriptor(string fault)
        {
            var inputs = FrameInputs(7);
            switch (fault)
            {
                case "missing": Array.Resize(ref inputs, 7); break;
                case "output slot": inputs[1] = Resource(DlssRRResourceSemantic.OutputColor, 4, 7); break;
                case "fallback slot": inputs[1] = Resource(DlssRRResourceSemantic.FallbackColor, 4, 7); break;
                case "duplicate guide": inputs[4] = Resource(DlssRRResourceSemantic.Albedo, 7, 7); break;
                case "aliased output": inputs[1] = Resource(DlssRRResourceSemantic.Depth, 3, 7, format: 40); break;
                case "aliased fallback": inputs[1] = Resource(DlssRRResourceSemantic.Depth, 2, 7, format: 40); break;
                case "aliased guide": inputs[1] = Resource(DlssRRResourceSemantic.Depth, 5, 7, format: 40); break;
                case "stale generation": inputs[1] = Resource(DlssRRResourceSemantic.Depth, 4, 8, format: 40); break;
                case "wrong dimensions": inputs[1] = Resource(DlssRRResourceSemantic.Depth, 4, 7, width: 640, format: 40); break;
                case "wrong format": inputs[1] = Resource(DlssRRResourceSemantic.Depth, 4, 7, format: 41); break;
                default: Assert.Fail(fault); break;
            }
            var request = FrameBatch(12, true, true, 3, 7, resources: inputs);
            fake.BatchCapacity = 3;
            Assert.False(service.TryCommitFrameBatch(1, request, out var batch, out int code, out _));
            Assert.IsNull(batch);
            Assert.AreEqual((int)RRResult.InvalidArg, code);
            Assert.Zero(fake.BatchAttempts + fake.IssuedBatchTickets + fake.ReservedBatchTickets);
            Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, service.GetCameraSnapshot(1).LastExecutionOutcome);
            var scratch = stackalloc NativeRRResourceDesc[9];
            Assert.IsFalse(NativeRRConvert.Frame(request.CopyFrame(), scratch, 9, out var native));
            Assert.Zero(native.structSize);
            Assert.Zero(native.resourceCount);
            Assert.IsTrue(native.resources == null);
        }

        [Test]
        public void StopKeepsViewportReservedThroughReleaseRecording()
        {
            Assert.True(Create());
            fake.SubmissionOutcome = DlssRRExecutionOutcome.Success;
            Assert.True(service.TryGetSubmissionResult(11, out _, out _, out _));
            service.RequestedMode = DlssRRRequestedMode.SuperResolution;
            fake.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), (int)RREvent.Evaluate, 12, 10);
            var frame = new DlssRRFrameSubmission(0, 10, 1, 1, default, null, default, default);
            Assert.False(service.TryQueueFrame(frame, out _, out _, out _));
            Assert.AreEqual(0, fake.FrameAttempts);

            fake.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), (int)RREvent.Release, 13, 10);
            Assert.True(service.TryQueueViewportCommand(DlssRRViewportCommand.Release, 1, default, out _, out _, out _));
            Assert.False(service.TryQueueViewportCommand(DlssRRViewportCommand.Release, 1, default, out _, out _, out _));
            Assert.False(service.TryQueueViewportCommand(DlssRRViewportCommand.Release, 2, default, out _, out _, out _));
            Assert.True(service.TryGetSubmissionResult(13, out var outcome, out _, out _));
            Assert.AreEqual(DlssRRExecutionOutcome.Success, outcome);

            service.RequestRetry(1);
            fake.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), (int)RREvent.Create, 14, 11);
            var replacement = new DlssRRViewportDesc(1, 1280, 720, 1920, 1080, default, default, false, true, false, null, null);
            Assert.False(service.TryQueueViewportCommand(DlssRRViewportCommand.Create, 1, replacement, out _, out _, out _));
            Assert.False(service.TryQueueViewportCommand(DlssRRViewportCommand.Create, 2, default, out _, out _, out _));
            Assert.AreEqual(2, fake.ViewportAttempts);
        }

        [Test]
        public void ReleaseWaitsForOldObservationsAndDoesNotReplayFailedAttempt()
        {
            Assert.True(Create());
            service.RequestedQuality = DlssRRQualityMode.DLAA;
            Assert.False(service.TryQueueViewportCommand(DlssRRViewportCommand.Release, 1, default, out _, out var code, out _));
            Assert.AreEqual((int)RRResult.Pending, code);
            Assert.AreEqual(1, fake.ViewportAttempts);
            fake.SubmissionOutcome = DlssRRExecutionOutcome.Success;
            Assert.True(service.TryGetSubmissionResult(11, out _, out _, out _));

            fake.QueueSucceeds = false;
            fake.FailureCode = (int)RRResult.Device;
            Assert.False(service.TryQueueViewportCommand(DlssRRViewportCommand.Release, 1, default, out _, out code, out _));
            Assert.AreEqual((int)RRResult.Device, code);
            service.RequestRetry(1);
            fake.QueueSucceeds = true;
            fake.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), (int)RREvent.Release, 12, 10);
            Assert.False(service.TryQueueViewportCommand(DlssRRViewportCommand.Release, 1, default, out _, out code, out _));
            Assert.AreEqual((int)RRResult.Pending, code);
            Assert.AreEqual(2, fake.ViewportAttempts);
        }

        [Test]
        public void UnbindingProfileStopsOnlyItsViewportIntake()
        {
            var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
            try
            {
                service.BindProfile(1, profile);
                Assert.True(Create());
                var other = new DlssRRViewportDesc(1, 1280, 720, 1920, 1080, default, default, false, true, false, null, null);
                fake.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), (int)RREvent.Create, 12, 9);
                Assert.True(service.TryQueueViewportCommand(DlssRRViewportCommand.Create, 2, other, out _, out _, out _));
                service.UnbindProfile(1);
                fake.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), (int)RREvent.Evaluate, 13, 10);
                Assert.False(service.TryQueueFrame(new DlssRRFrameSubmission(0, 10, 1, 1, default, null, default, default), out _, out _, out _));
                Assert.True(service.TryQueueFrame(new DlssRRFrameSubmission(1, 10, 1, 1, default, null, default, default), out _, out _, out _));
                Assert.AreEqual(1, fake.FrameAttempts);
            }
            finally { UnityEngine.Object.DestroyImmediate(profile); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DeviceChangeOrDisposeStopsIntakeButRetainsOldTicket(bool dispose)
        {
            Assert.True(Create());
            if (dispose) service.Dispose();
            else service.DeviceChanged();
            service.RequestRetry(1);
            Assert.False(service.QuerySupport(out var code, out _));
            Assert.AreEqual((int)(dispose ? RRResult.Unavailable : RRResult.Device), code);
            Assert.False(service.TryQueueViewportCommand(DlssRRViewportCommand.Release, 1, default, out _, out _, out _));
            Assert.AreEqual(1, fake.ViewportAttempts);
            Assert.False(service.TryGetSubmissionResult(11, out var outcome, out _, out _));
            Assert.AreEqual(DlssRRExecutionOutcome.Queued, outcome);
            fake.SubmissionOutcome = DlssRRExecutionOutcome.Success;
            Assert.True(service.TryGetSubmissionResult(11, out outcome, out _, out _));
            Assert.AreEqual(DlssRRExecutionOutcome.Success, outcome);
            Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, service.GetCameraSnapshot(1).LastExecutionOutcome);
            Assert.False(service.QuerySupport(out _, out _));
        }

        [TestCase(false, 5)]
        [TestCase(false, 6)]
        [TestCase(true, 5)]
        public void QueryFailureRetainsTicketAndDoesNotClaimFallback(bool evaluate, int failure)
        {
            Assert.True(Create());
            fake.SubmissionOutcome = DlssRRExecutionOutcome.Success;
            Assert.True(service.TryGetSubmissionResult(11, out _, out _, out _));
            var ticket = new DlssRRRenderEventTicket(new IntPtr(1), (int)(evaluate ? RREvent.Evaluate : RREvent.Release), 12, 9);
            fake.Ticket = ticket;
            if (evaluate)
            {
                var frame = new DlssRRFrameSubmission(0, 9, 1, 1, default, null, default, default);
                Assert.True(service.TryQueueFrame(frame, out _, out _, out _));
            }
            else Assert.True(service.TryQueueViewportCommand(DlssRRViewportCommand.Release, 1, default, out _, out _, out _));

            fake.Ticket = default;
            fake.FailureCode = failure;
            fake.FailureReason = "Native query failed";
            Assert.False(service.TryGetSubmissionResult(12, out var outcome, out var code, out var reason));
            Assert.AreEqual(failure, code);
            Assert.AreEqual("Native query failed", reason);
            Assert.AreEqual(DlssRRExecutionOutcome.Queued, outcome);
            var snapshot = service.GetCameraSnapshot(1);
            Assert.AreEqual(DlssRRExecutionOutcome.Queued, snapshot.LastExecutionOutcome);
            Assert.AreEqual(0, snapshot.LastCompletedFrame);
            Assert.AreEqual(DlssRRAvailability.Faulted, snapshot.Availability);
            Assert.False(service.TryGetSubmissionResult(12, out _, out code, out _));
            Assert.AreEqual(failure, code);
            Assert.AreEqual(1, errors);

            fake.Ticket = ticket;
            Assert.True(service.TryGetSubmissionResult(12, out outcome, out code, out _));
            Assert.AreEqual(0, code);
            Assert.AreEqual(DlssRRExecutionOutcome.Success, outcome);
            Assert.AreEqual(DlssRRAvailability.Faulted, service.GetCameraSnapshot(1).Availability);
        }

        [TestCase(DlssRRExecutionOutcome.Success)]
        [TestCase(DlssRRExecutionOutcome.SpatialFallback)]
        [TestCase(DlssRRExecutionOutcome.QueueFailed)]
        public void PendingDoesNotFaultAndTerminalResultUsesFrameTicket(DlssRRExecutionOutcome result)
        {
            Assert.True(Create());
            fake.SubmissionOutcome = DlssRRExecutionOutcome.Success;
            Assert.True(service.TryGetSubmissionResult(11, out _, out _, out _));
            Assert.AreEqual(0, service.GetCameraSnapshot(1).LastCompletedFrame);
            fake.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), 5, 12, 9);
            var frame = new DlssRRFrameSubmission(0, 9, 1, 1, default, null, default, default);
            Assert.True(service.TryQueueFrame(frame, out _, out _, out _));
            fake.SubmissionOutcome = DlssRRExecutionOutcome.Queued;
            Assert.False(service.TryGetSubmissionResult(12, out var outcome, out int code, out _));
            Assert.AreEqual(0, code);
            Assert.AreEqual(DlssRRExecutionOutcome.Queued, outcome);
            Assert.AreEqual(DlssRRAvailability.Ready, service.GetCameraSnapshot(1).Availability);
            fake.SubmissionOutcome = result;
            Assert.True(service.TryGetSubmissionResult(12, out _, out _, out _));
            var snapshot = service.GetCameraSnapshot(1);
            Assert.AreEqual(result == DlssRRExecutionOutcome.QueueFailed ? 0u : 9u, snapshot.LastCompletedFrame);
            Assert.AreEqual(result, snapshot.LastExecutionOutcome);
            Assert.AreEqual(result == DlssRRExecutionOutcome.Success ? DlssRRAvailability.Ready : DlssRRAvailability.Faulted, snapshot.Availability);
        }

        [TestCase(true, false, 0.1f, 8f, 0.1f)]
        [TestCase(true, true, 4f, 8f, 4f)]
        [TestCase(false, false, 4f, 8f, 4f)]
        [TestCase(false, true, 1f, 8f, 8f)]
        public void ExposureMatchesBeforePost(bool fixedMode, bool reset, float source, float next, float expected)
        {
            Assert.True(DlssRRExposure.TryResolve(true, fixedMode, reset, source, next, out float pre, out float scale, out bool history));
            Assert.AreEqual(expected, pre);
            Assert.AreEqual(1, scale);
            Assert.AreEqual(reset, history);
        }

        [Test]
        public void UnprovenExposureRejectsWithoutGuessing()
        {
            Assert.False(DlssRRExposure.TryResolve(true, false, true, 1, null, out _, out _, out bool reset));
            Assert.True(reset);
            foreach (float? invalid in new float?[] { null, 0, -1, float.NaN, float.PositiveInfinity })
            {
                Assert.False(DlssRRExposure.TryResolve(true, false, false, invalid, 1, out _, out _, out reset));
                Assert.True(reset);
            }
            Assert.False(DlssRRExposure.TryResolve(true, false, true, 1, 2, out _, out _, out reset, transformKnown: false));
            Assert.True(reset);
            Assert.True(DlssRRExposure.TryResolve(false, false, true, 1, null, out _, out _, out _));
        }

        [TestCase(0.5f, 8f, 4f)]
        [TestCase(4f, 0.0625f, 0.25f)]
        public void AutomaticResetUsesBothProvenExposureMultipliers(float source, float next, float expected)
        {
            Assert.IsTrue(DlssRRExposure.TryResolve(true, false, true, source, next, out var pre, out var scale, out var reset));
            Assert.AreEqual(expected, pre);
            Assert.AreEqual(1f, scale);
            Assert.IsTrue(reset);
        }

        [TestCase(float.MaxValue, 2f)]
        [TestCase(float.Epsilon, float.Epsilon)]
        public void AutomaticResetRejectsUnrepresentableExposureProduct(float source, float next)
        {
            Assert.IsFalse(DlssRRExposure.TryResolve(true, false, true, source, next, out var pre, out var scale, out var reset));
            Assert.Zero(pre);
            Assert.Zero(scale);
            Assert.IsTrue(reset);
        }

        [Test]
        public void X64LayoutAndImportMetadataWithoutLoadingLibrary()
        {
            Assert.AreEqual(8, IntPtr.Size);
            Assert.AreEqual(48, Marshal.SizeOf<NativeRRInitDesc>());
            Assert.AreEqual(16, Marshal.SizeOf<NativeRRAdapterInfo>());
            Assert.AreEqual(280, Marshal.SizeOf<NativeRRSupport>());
            Assert.AreEqual(172, Marshal.SizeOf<NativeRRViewportDesc>());
            Assert.AreEqual(412, Marshal.SizeOf<NativeRRConstants>());
            Assert.AreEqual(48, Marshal.SizeOf<NativeRRResourceDesc>());
            Assert.AreEqual(544, Marshal.SizeOf<NativeRRFrameDesc>());
            Assert.AreEqual(432, Marshal.OffsetOf<NativeRRFrameDesc>("resources").ToInt32());
            Assert.AreEqual(448, Marshal.OffsetOf<NativeRRFrameDesc>("fallbackColor").ToInt32());
            Assert.AreEqual(280, NativeRRConvert.Support().structSize);
            Assert.AreEqual(24, Marshal.SizeOf<NativeRRGenerationKey>());
            Assert.AreEqual(16, Marshal.OffsetOf<NativeRRGenerationKey>(nameof(NativeRRGenerationKey.viewportId)).ToInt32());
            Assert.AreEqual(24, Marshal.SizeOf<NativeRRReleaseReceipt>());
            Assert.AreEqual(16, Marshal.OffsetOf<NativeRRReleaseReceipt>(nameof(NativeRRReleaseReceipt.completed)).ToInt32());
            Assert.AreEqual(8, Marshal.SizeOf<NativeRRAllocationTickets>());
            Assert.AreEqual(4, Marshal.OffsetOf<NativeRRAllocationTickets>(nameof(NativeRRAllocationTickets.allocate)).ToInt32());
            Assert.AreEqual(typeof(int), Enum.GetUnderlyingType(typeof(RRResult)));
            Assert.AreEqual(typeof(int), Enum.GetUnderlyingType(typeof(DlssRRExecutionOutcome)));

            // Pin rev7 and the signed-off W2b non-evaluate extensions independently of the declarations.
            var expected = new[]
            {
                "RRResult glx_rr_init(in NativeRRInitDesc)",
                "RRResult glx_rr_shutdown()",
                "RRResult glx_rr_set_d3d12_device(IntPtr)",
                "RRResult glx_rr_query_support(in NativeRRAdapterInfo, ref NativeRRSupport)",
                "RRResult glx_rr_create_viewport(in NativeRRViewportDesc, out UInt32, out Int32)",
                "RRResult glx_rr_allocate_viewport(UInt32, out Int32)",
                "RRResult glx_rr_update_viewport(UInt32, in NativeRRViewportDesc, out Int32)",
                "RRResult glx_rr_destroy_viewport(UInt32, out Int32)",
                "RRResult glx_rr_get_optimal_settings(in NativeRRViewportDesc, out UInt32, out UInt32)",
                "RRResult glx_rr_get_state(UInt32, out UInt64)",
                "RRResult glx_rr_submit_frame(in NativeRRFrameDesc, out Int32)",
                "RRResult glx_rr_get_submission_result(Int32, out DlssRRExecutionOutcome, out Int32)",
                "RRResult glx_rr_get_last_error(IntPtr, UInt32)",
                "NativeRRRenderEventFunc glx_rr_get_render_event_func()",
                "RRResult glx_rr_get_host_device_generation(out UInt64)",
                "RRResult glx_rr_register_resource_generation(in NativeRRGenerationKey, in NativeRRViewportDesc, NativeRRResourceDesc*, UInt32)",
                "RRResult glx_rr_prepare_allocation_only(in NativeRRGenerationKey, in NativeRRFrameDesc, out UInt32, out NativeRRAllocationTickets)",
                "RRResult glx_rr_prepare_shutdown(UInt64, out Int32)",
                "RRResult glx_rr_cancel_unhanded_batch(in NativeRRGenerationKey, Int32*, UInt32)",
                "RRResult glx_rr_begin_retirement(in NativeRRGenerationKey, UInt32)",
                "RRResult glx_rr_prepare_release(in NativeRRGenerationKey, UInt32, out Int32)",
                "RRResult glx_rr_get_release_receipt(in NativeRRGenerationKey, UInt32, Int32, out NativeRRReleaseReceipt)",
                "RRResult glx_rr_ack_host_retired(in NativeRRGenerationKey, UInt32, Int32)"
            };
            var imports = typeof(NativeRR).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(m => m.IsDefined(typeof(DllImportAttribute), false)).ToArray();
            CollectionAssert.AreEquivalent(expected, imports.Select(InteropSignature).ToArray());
            foreach (var method in imports)
            {
                var import = method.GetCustomAttribute<DllImportAttribute>();
                Assert.AreEqual("GlxDLSSRR", import.Value, method.Name);
                Assert.AreEqual(method.Name, import.EntryPoint, method.Name);
                Assert.IsTrue(import.ExactSpelling, method.Name);
                Assert.AreEqual(CallingConvention.StdCall, import.CallingConvention, method.Name);
            }

            var callback = imports.Single(m => m.Name == "glx_rr_get_render_event_func");
            Assert.AreEqual(typeof(NativeRRRenderEventFunc), callback.ReturnType);
            Assert.AreEqual(UnmanagedType.FunctionPtr, callback.ReturnParameter.GetCustomAttribute<MarshalAsAttribute>()?.Value);
            Assert.AreEqual(CallingConvention.StdCall, callback.ReturnType.GetCustomAttribute<UnmanagedFunctionPointerAttribute>()?.CallingConvention);
            Assert.AreEqual("Void Invoke(Int32, IntPtr)", InteropSignature(callback.ReturnType.GetMethod("Invoke")));
        }

        static string InteropSignature(MethodInfo method)
        {
            var parameters = method.GetParameters().Select(parameter =>
            {
                var type = parameter.ParameterType;
                string direction = parameter.IsIn ? (parameter.IsOut ? "in/out " : "in ") : parameter.IsOut ? "out " : type.IsByRef ? "ref " : "";
                return direction + (type.IsByRef ? type.GetElementType().Name : type.Name);
            });
            return $"{method.ReturnType.Name} {method.Name}({string.Join(", ", parameters)})";
        }

        [Test]
        public void InteropRejectsInvalidEnumsAndMalformedBuffers()
        {
            var m = new float[16];
            var v = new float[3];
            Assert.False(NativeRRConvert.Viewport(default, out _));
            Assert.False(NativeRRConvert.Resource(default, out _));
            Assert.False(NativeRRConvert.Constants(default, out _));
            Assert.False(NativeRRConvert.OptionsValid((DlssRRQualityMode)0, DlssRRPreset.Default));
            var viewport = new DlssRRViewportDesc(1, 1280, 720, 1920, 1080, DlssRRQualityMode.Quality, DlssRRPreset.D, true, true, false, m, m);
            Assert.True(NativeRRConvert.Viewport(viewport, out var desc));
            Assert.AreEqual(172, desc.structSize);
            Assert.AreEqual(1, desc.preset);
            var c = new DlssRRConstants(m, m, m, m, m, 0, 0, 1, 1, v, v, v, v, 1, 2, 3, 4, true, false, true);
            Assert.True(NativeRRConvert.Constants(c, out var constants));
            Assert.AreEqual(1, constants.reset);
            m[15] = 1;
            Assert.False(NativeRRConvert.Constants(c, out _));
        }
    }
}

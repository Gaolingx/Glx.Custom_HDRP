using System;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;
using UnityEngine;

namespace Glx.DLSSRR.Tests.EditMode.WPR
{
    public sealed class RuntimeUserSwitchTests
    {
        IDlssRRRuntimeService savedService;
        bool hadPreference;
        int preference;

        [SetUp]
        public void SetUp()
        {
            savedService = DlssRRServiceRegistry.Service;
            hadPreference = PlayerPrefs.HasKey(DlssRRUserSettings.FollowPipelineAssetPreferenceKey);
            preference = PlayerPrefs.GetInt(DlssRRUserSettings.FollowPipelineAssetPreferenceKey, 1);
            DlssRRUserSettings.ResetToDefault();
            DlssRRBackendRegistry.ClearProviders();
        }

        [TearDown]
        public void TearDown()
        {
            DlssRRBackendRegistry.ClearProviders();
            var current = DlssRRServiceRegistry.Service;
            if (!ReferenceEquals(current, savedService))
            {
                if (current != null) DlssRRServiceRegistry.Unregister(current);
                if (savedService != null) DlssRRServiceRegistry.Register(savedService);
            }
            if (hadPreference)
            {
                PlayerPrefs.SetInt(DlssRRUserSettings.FollowPipelineAssetPreferenceKey, preference);
                PlayerPrefs.Save();
            }
            else
            {
                DlssRRUserSettings.ResetToDefault();
            }
        }

        static DlssRRConfiguration NewConfiguration()
        {
            var config = ScriptableObject.CreateInstance<DlssRRConfiguration>();
            config.mode = DlssRRRequestedMode.Off;
            config.quality = DlssRRQualityMode.Quality;
            config.preset = DlssRRPreset.Default;
            return config;
        }

        static DLSSRRRuntimeService Boot(DlssRRConfiguration config, DlssRRBackendProvider provider,
            out string reason, string[] arguments = null, Action<string> log = null)
        {
            var service = DLSSRRRuntimeService.Boot(config, arguments ?? Array.Empty<string>(), provider, out reason,
                log ?? (_ => { }));
            return service;
        }

        [Test]
        public void ConfigurationAssetExistsAndDefaultsOff()
        {
            var asset = Resources.Load<DlssRRConfiguration>("DlssRRConfiguration");
            Assert.NotNull(asset);
            Assert.AreEqual(DlssRRRequestedMode.Off, asset.mode);
            Assert.AreEqual(DlssRRQualityMode.Quality, asset.quality);
            Assert.AreEqual(DlssRRPreset.Default, asset.preset);
        }

        [Test]
        public void CapabilityAloneDoesNotRequestRayReconstruction()
        {
            var backend = new FakeDlssRRBackend();
            var config = NewConfiguration();
            try
            {
                DlssRRBackendProvider provider = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
                {
                    created = backend;
                    detail = string.Empty;
                    return true;
                };
                using var service = Boot(config, provider, out _);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                Assert.IsTrue(service.QuerySupport(out _, out _));
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                Assert.Greater(backend.InitializationAttempts, 0);
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test]
        public void PipelinePermissionDrivesRequestedModeWhenFollowingAsset()
        {
            var backend = new FakeDlssRRBackend();
            var config = NewConfiguration();
            try
            {
                DlssRRBackendProvider provider = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
                {
                    created = backend;
                    detail = string.Empty;
                    return true;
                };
                using var service = Boot(config, provider, out _);
                Assert.IsTrue(DlssRRUserSettings.FollowPipelineAsset);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                service.SetPipelineAllowsRayReconstruction(true);
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
                service.SetPipelineAllowsRayReconstruction(false);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test]
        public void ExplicitOverrideWinsOverPipelinePermissionUntilCleared()
        {
            var backend = new FakeDlssRRBackend();
            var config = NewConfiguration();
            try
            {
                DlssRRBackendProvider provider = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
                {
                    created = backend;
                    detail = string.Empty;
                    return true;
                };
                using var service = Boot(config, provider, out _);
                service.SetPipelineAllowsRayReconstruction(true);
                Assert.IsTrue(service.TrySetUserMode(DlssRRRequestedMode.Off, out _));
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                service.SetPipelineAllowsRayReconstruction(true);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                Assert.IsTrue(service.TryClearUserOverride(out _));
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
                service.SetPipelineAllowsRayReconstruction(false);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test]
        public void UncheckedFollowPipelineAssetSuppressesPipelineDrivenMode()
        {
            var backend = new FakeDlssRRBackend();
            var config = NewConfiguration();
            try
            {
                Assert.IsTrue(DlssRRUserSettings.SetFollowPipelineAsset(false));
                DlssRRBackendProvider provider = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
                {
                    created = backend;
                    detail = string.Empty;
                    return true;
                };
                using var service = Boot(config, provider, out _);
                service.SetPipelineAllowsRayReconstruction(true);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                Assert.IsTrue(service.TryClearUserOverride(out _));
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test]
        public void CommandLineOverrideStaysAuthoritativeOverPipelinePermission()
        {
            var backend = new FakeDlssRRBackend();
            var config = NewConfiguration();
            try
            {
                DlssRRBackendProvider provider = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
                {
                    created = backend;
                    detail = string.Empty;
                    return true;
                };
                using var service = Boot(config, provider, out _, new[] { "-glxRRMode=Off" });
                service.SetPipelineAllowsRayReconstruction(true);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                Assert.IsFalse(service.TryClearUserOverride(out var reason));
                StringAssert.Contains("locked", reason);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test]
        public void FollowPipelineAssetGateDisablesAndRestoresPipelineDrivenRR()
        {
            Assert.IsTrue(DlssRRUserSettings.FollowPipelineAsset);
            Assert.IsTrue(DlssRRUserSettings.ResolveRayReconstructionRequested(true));
            Assert.IsFalse(DlssRRUserSettings.ResolveRayReconstructionRequested(false));
            Assert.IsTrue(DlssRRUserSettings.SetFollowPipelineAsset(false));
            Assert.IsFalse(DlssRRUserSettings.FollowPipelineAsset);
            Assert.IsFalse(DlssRRUserSettings.ResolveRayReconstructionRequested(true));
            Assert.IsTrue(DlssRRUserSettings.SetFollowPipelineAsset(true));
            Assert.IsTrue(DlssRRUserSettings.FollowPipelineAsset);
            Assert.IsFalse(DlssRRUserSettings.ResolveRayReconstructionRequested(false));
        }

        [Test]
        public void FollowPipelineAssetToggleDisablesAndRestoresRegisteredRRService()
        {
            var backend = new FakeDlssRRBackend { RenderWidth = 640, RenderHeight = 360 };
            var config = NewConfiguration();
            try
            {
                DlssRRBackendProvider provider = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
                {
                    created = backend;
                    detail = string.Empty;
                    return true;
                };
                using var service = Boot(config, provider, out _);
                service.SetPipelineAllowsRayReconstruction(true);
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
                Assert.IsTrue(service.QuerySupport(out _, out _));

                if (DlssRRServiceRegistry.Service != null) DlssRRServiceRegistry.Unregister(DlssRRServiceRegistry.Service);
                service.Register();
                Assert.IsTrue(DlssRRUserSettings.SetFollowPipelineAsset(false));
                Assert.IsFalse(DlssRRUserSettings.FollowPipelineAsset);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                Assert.IsTrue(DlssRRUserSettings.SetFollowPipelineAsset(true));
                Assert.IsTrue(DlssRRUserSettings.FollowPipelineAsset);
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test]
        public void CommandLineOverrideStaysAuthoritativeOverFollowPipelineAsset()
        {
            var config = NewConfiguration();
            try
            {
                DlssRRBackendProvider provider = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
                {
                    created = new FakeDlssRRBackend();
                    detail = string.Empty;
                    return true;
                };
                using var service = Boot(config, provider, out _, new[] { "-glxRRMode=Off" });
                service.SetPipelineAllowsRayReconstruction(true);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                if (DlssRRServiceRegistry.Service != null) DlssRRServiceRegistry.Unregister(DlssRRServiceRegistry.Service);
                service.Register();
                Assert.IsFalse(DlssRRUserSettings.SetFollowPipelineAsset(true));
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test]
        public void MissingBackendProviderFallsBackWithReason()
        {
            var config = NewConfiguration();
            try
            {
                using var service = Boot(config, DlssRRBackendRegistry.TryCreate, out var reason);
                service.SetPipelineAllowsRayReconstruction(true);
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
                Assert.IsFalse(service.QuerySupport(out var code, out var detail));
                Assert.AreEqual((int)RRResult.Unavailable, code);
                StringAssert.Contains("No RR runtime backend provider", detail);
                StringAssert.Contains("No RR runtime backend provider", reason ?? string.Empty);
                var snapshot = service.GetCameraSnapshot(1);
                Assert.AreEqual(DlssRRAvailability.Unsupported, snapshot.Availability);
                Assert.AreEqual(DlssRRActiveMode.Off, snapshot.ActiveMode);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome);
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test]
        public void FailingProviderDoesNotBlockNextProvider()
        {
            var backend = new FakeDlssRRBackend();
            var config = NewConfiguration();
            DlssRRBackendProvider failing = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
                throw new InvalidOperationException("provider failed");
            DlssRRBackendProvider working = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
            {
                created = backend;
                detail = string.Empty;
                return true;
            };
            DlssRRBackendRegistry.RegisterProvider(failing);
            DlssRRBackendRegistry.RegisterProvider(working);
            try
            {
                using var service = Boot(config, DlssRRBackendRegistry.TryCreate, out _);
                Assert.IsTrue(service.QuerySupport(out _, out _));
                Assert.Greater(backend.InitializationAttempts, 0);
            }
            finally
            {
                DlssRRBackendRegistry.UnregisterProvider(failing);
                DlssRRBackendRegistry.UnregisterProvider(working);
                UnityEngine.Object.DestroyImmediate(config);
            }
        }

        [Test]
        public void LateBackendInstallResetsFallbackState()
        {
            using var service = new DLSSRRRuntimeService(log: _ => { });
            Assert.IsFalse(service.QuerySupport(out _, out var reason));
            StringAssert.Contains("backend unavailable", reason);
            Assert.IsTrue(service.TryInstallBackend(new FakeDlssRRBackend(), out var installReason), installReason);
            Assert.IsTrue(service.QuerySupport(out _, out _));
            Assert.IsFalse(service.TryInstallBackend(null, out _));
        }

        [Test]
        public void CustomInputSizeUsesSdkRangeAndRestoresOptimal()
        {
            var backend = new FakeDlssRRBackend
            {
                RenderWidth = 1280, RenderHeight = 720,
                MinRenderWidth = 960, MinRenderHeight = 540,
                MaxRenderWidth = 1920, MaxRenderHeight = 1080
            };
            using var service = new DLSSRRRuntimeService(backend,
                new DlssRRRequirements(1, 1, 16384, 16384, 0xF), log: _ => { });
            Assert.IsTrue(service.TryGetInputSizeRange(1920, 1080, DlssRRQualityMode.Quality,
                out var optimalW, out var optimalH, out var minW, out var minH, out var maxW, out var maxH, out _, out _));
            Assert.AreEqual(1280u, optimalW);
            Assert.AreEqual(720u, optimalH);
            Assert.AreEqual(960u, minW);
            Assert.AreEqual(540u, minH);
            Assert.AreEqual(1920u, maxW);
            Assert.AreEqual(1080u, maxH);

            Assert.IsTrue(service.TryGetOptimalSettings(1920, 1080, DlssRRQualityMode.Quality,
                out var width, out var height, out _, out _));
            Assert.AreEqual(1280u, width);
            Assert.AreEqual(720u, height);

            service.SetRequestedInputSize(1600, 900);
            Assert.IsTrue(service.TryGetOptimalSettings(1920, 1080, DlssRRQualityMode.Quality,
                out width, out height, out _, out _));
            Assert.AreEqual(1600u, width);
            Assert.AreEqual(900u, height);

            service.SetRequestedInputSize(2560, 1440);
            Assert.IsFalse(service.TryGetOptimalSettings(1920, 1080, DlssRRQualityMode.Quality,
                out _, out _, out var code, out var reason));
            Assert.AreEqual((int)RRResult.InvalidArg, code);
            StringAssert.Contains("input=2560x1440 optimal=1280x720 allowed=960x540..1920x1080", reason);

            service.SetRequestedInputSize(1601, 900);
            Assert.IsFalse(service.TryGetOptimalSettings(1920, 1080, DlssRRQualityMode.Quality,
                out _, out _, out code, out reason));
            Assert.AreEqual((int)RRResult.InvalidArg, code);
            StringAssert.Contains("input=1601x900", reason);

            service.SetRequestedInputSize(1600, 0);
            Assert.IsFalse(service.TryGetOptimalSettings(1920, 1080, DlssRRQualityMode.Quality,
                out _, out _, out code, out reason));
            Assert.AreEqual((int)RRResult.InvalidArg, code);
            StringAssert.Contains("input=1600x0", reason);

            service.SetRequestedInputSize(0, 0);
            Assert.IsTrue(service.TryGetOptimalSettings(1920, 1080, DlssRRQualityMode.Quality,
                out width, out height, out _, out _));
            Assert.AreEqual(1280u, width);
            Assert.AreEqual(720u, height);

            service.RequestedPreset = DlssRRPreset.D;
            Assert.IsTrue(service.TryGetOptimalSettings(1920, 1080, DlssRRQualityMode.Quality,
                out width, out height, out _, out _));
            Assert.AreEqual(1280u, width);
            Assert.AreEqual(720u, height);
            Assert.AreEqual(DlssRRPreset.D, backend.LastOptimalPreset);
        }

        [Test]
        public void OddOptimalSizeIsRoundedToPinnableEven()
        {
            var backend = new FakeDlssRRBackend
            {
                RenderWidth = 853, RenderHeight = 480,
                MinRenderWidth = 640, MinRenderHeight = 360,
                MaxRenderWidth = 1280, MaxRenderHeight = 720
            };
            using var service = new DLSSRRRuntimeService(backend,
                new DlssRRRequirements(1, 1, 16384, 16384, 0xF), log: _ => { });
            Assert.IsTrue(service.TryGetInputSizeRange(1280, 720, DlssRRQualityMode.Quality,
                out var optimalW, out var optimalH, out var minW, out var minH, out var maxW, out var maxH, out _, out _));
            Assert.AreEqual(854u, optimalW);
            Assert.AreEqual(480u, optimalH);
            Assert.AreEqual(640u, minW);
            Assert.AreEqual(360u, minH);
            Assert.AreEqual(1280u, maxW);
            Assert.AreEqual(720u, maxH);
            Assert.IsTrue(service.TryGetOptimalSettings(1280, 720, DlssRRQualityMode.Quality,
                out var width, out var height, out _, out _));
            Assert.AreEqual(854u, width);
            Assert.AreEqual(480u, height);
            Assert.IsTrue(DLSSRRRuntimeService.IsSoftwareDrsPinnable(1280, 720, width, height));
            Assert.IsFalse(DLSSRRRuntimeService.IsSoftwareDrsPinnable(1280, 720, 853, 480));
            Assert.IsTrue(DLSSRRRuntimeService.IsSoftwareDrsPinnable(1920, 1080, 1600, 900));
            Assert.IsFalse(DLSSRRRuntimeService.IsSoftwareDrsPinnable(1920, 1080, 1600, 1000));
        }
    }
}

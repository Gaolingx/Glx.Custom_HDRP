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
            hadPreference = PlayerPrefs.HasKey(DlssRRUserSettings.RayReconstructionPreferenceKey);
            preference = PlayerPrefs.GetInt(DlssRRUserSettings.RayReconstructionPreferenceKey, 0);
            DlssRRUserSettings.ClearSavedChoice();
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
                PlayerPrefs.SetInt(DlssRRUserSettings.RayReconstructionPreferenceKey, preference);
                PlayerPrefs.Save();
            }
            else
            {
                DlssRRUserSettings.ClearSavedChoice();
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
        public void ExplicitUserOptionEnablesRRAndUsesRegisteredBackend()
        {
            var backend = new FakeDlssRRBackend { RenderWidth = 640, RenderHeight = 360 };
            var config = NewConfiguration();
            try
            {
                Assert.IsTrue(DlssRRUserSettings.SetRayReconstructionEnabled(true));
                DlssRRBackendProvider provider = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
                {
                    created = backend;
                    detail = string.Empty;
                    return true;
                };
                using var service = Boot(config, provider, out _);
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
                Assert.IsTrue(service.QuerySupport(out _, out _));

                if (DlssRRServiceRegistry.Service != null) DlssRRServiceRegistry.Unregister(DlssRRServiceRegistry.Service);
                service.Register();
                Assert.IsTrue(DlssRRUserSettings.SetRayReconstructionEnabled(false));
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                Assert.IsTrue(DlssRRUserSettings.SetRayReconstructionEnabled(true));
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
                Assert.IsTrue(DlssRRUserSettings.RayReconstructionEnabled);
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test]
        public void CommandLineOverrideStaysAuthoritativeOverUserOption()
        {
            var config = NewConfiguration();
            try
            {
                Assert.IsTrue(DlssRRUserSettings.SetRayReconstructionEnabled(true));
                DlssRRBackendProvider provider = (DlssRRConfiguration _, out IDlssRRBackend created, out string detail) =>
                {
                    created = new FakeDlssRRBackend();
                    detail = string.Empty;
                    return true;
                };
                using var service = Boot(config, provider, out _, new[] { "-glxRRMode=Off" });
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                if (DlssRRServiceRegistry.Service != null) DlssRRServiceRegistry.Unregister(DlssRRServiceRegistry.Service);
                service.Register();
                Assert.IsFalse(DlssRRUserSettings.SetRayReconstructionEnabled(true));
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
                Assert.IsTrue(DlssRRUserSettings.SetRayReconstructionEnabled(true));
                using var service = Boot(config, DlssRRBackendRegistry.TryCreate, out var reason);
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
    }
}

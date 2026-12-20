using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Backends;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_B
{
    public sealed class RenderDebugBackendTests
    {
        private sealed class FakeMipBiasWidgets
        {
            public bool OverrideValue;
            public float BiasValue;
            public bool ToggleAvailable = true;
            public bool ValueAvailable = true;

            public DebugUI.BoolField CreateToggle()
            {
                if (!ToggleAvailable)
                    return null;
                var field = new DebugUI.BoolField
                {
                    displayName = RenderDebugBackend.MipBiasOverrideDisplayName,
                    getter = () => OverrideValue,
                    setter = value => OverrideValue = value
                };
                return field;
            }

            public DebugUI.FloatField CreateValue()
            {
                if (!ValueAvailable)
                    return null;
                var field = new DebugUI.FloatField
                {
                    displayName = RenderDebugBackend.MipBiasValueDisplayName,
                    getter = () => BiasValue,
                    setter = value => BiasValue = value
                };
                return field;
            }
        }

        [Test]
        public void TogglesLodCrossFadeAndRestoresBaseline()
        {
            bool original = QualitySettings.enableLODCrossFade;
            int originalLimit = QualitySettings.globalTextureMipmapLimit;
            try
            {
                QualitySettings.enableLODCrossFade = true;
                QualitySettings.globalTextureMipmapLimit = 0;
                var backend = new RenderDebugBackend();
                backend.CaptureBaseline();

                Assert.IsTrue(backend.SetLodCrossFade(false));
                Assert.IsFalse(QualitySettings.enableLODCrossFade);
                Assert.IsFalse(backend.BuildSnapshot().LodCrossFade);

                Assert.IsTrue(backend.SetLodCrossFade(true));
                Assert.IsTrue(QualitySettings.enableLODCrossFade);
                Assert.IsTrue(backend.BuildSnapshot().LodCrossFade);

                Assert.IsTrue(backend.SetTextureMipmapLimit(2));
                Assert.AreEqual(2, QualitySettings.globalTextureMipmapLimit);
                Assert.AreEqual(2, backend.BuildSnapshot().TextureMipmapLimit);

                backend.RestoreBaseline();
                Assert.IsTrue(QualitySettings.enableLODCrossFade);
                Assert.AreEqual(0, QualitySettings.globalTextureMipmapLimit);
            }
            finally
            {
                QualitySettings.enableLODCrossFade = original;
                QualitySettings.globalTextureMipmapLimit = originalLimit;
            }
        }

        [Test]
        public void SetsTextureMipmapLimitClampsAndRestoresBaseline()
        {
            int limit = 0;
            string log = null;
            var backend = new RenderDebugBackend(
                message => log = message,
                () => true,
                _ => { },
                () => null,
                () => null,
                () => limit,
                value => limit = value);
            backend.CaptureBaseline();

            Assert.IsTrue(backend.SetTextureMipmapLimit(3));
            Assert.AreEqual(3, limit);
            Assert.AreEqual(3, backend.BuildSnapshot().TextureMipmapLimit);

            Assert.IsTrue(backend.SetTextureMipmapLimit(99));
            Assert.AreEqual(RenderOptionsSnapshot.MaxTextureMipmapLimit, limit);
            StringAssert.Contains("clamped", log);

            Assert.IsTrue(backend.SetTextureMipmapLimit(-1));
            Assert.AreEqual(0, limit);

            backend.RestoreBaseline();
            Assert.AreEqual(0, limit);
        }

        [Test]
        public void MipBiasToggleEnablesOverrideAndDefaultsZeroBias()
        {
            FakeMipBiasWidgets widgets = new FakeMipBiasWidgets();
            var backend = CreateBackend(widgets, out bool crossFade);
            backend.CaptureBaseline();

            Assert.IsTrue(backend.SetGlobalMaterialMipBiasOverride(true));
            Assert.IsTrue(widgets.OverrideValue);
            Assert.AreEqual(RenderDebugBackend.DefaultMipBias, widgets.BiasValue, 0.0001f);
            Assert.IsTrue(backend.BuildSnapshot().GlobalMaterialMipBiasOverride);

            Assert.IsTrue(backend.SetGlobalMaterialMipBiasOverride(false));
            Assert.IsFalse(widgets.OverrideValue);
            Assert.AreEqual(RenderDebugBackend.DefaultMipBias, widgets.BiasValue, 0.0001f);
            Assert.IsFalse(backend.BuildSnapshot().GlobalMaterialMipBiasOverride);

            backend.RestoreBaseline();
            Assert.IsFalse(widgets.OverrideValue);
            Assert.AreEqual(0f, widgets.BiasValue, 0.0001f);
            Assert.IsFalse(crossFade);
        }

        [Test]
        public void MipBiasTogglePreservesNonZeroConfiguredBias()
        {
            FakeMipBiasWidgets widgets = new FakeMipBiasWidgets { BiasValue = 2f };
            var backend = CreateBackend(widgets, out bool crossFade, true);
            backend.CaptureBaseline();

            Assert.IsTrue(backend.SetGlobalMaterialMipBiasOverride(true));
            Assert.IsTrue(widgets.OverrideValue);
            Assert.AreEqual(2f, widgets.BiasValue, 0.0001f);

            backend.RestoreBaseline();
            Assert.IsFalse(widgets.OverrideValue);
            Assert.AreEqual(2f, widgets.BiasValue, 0.0001f);
            Assert.IsTrue(crossFade);
        }

        [Test]
        public void MipBiasToggleCapturesBaselineWhenWidgetAppearsLater()
        {
            FakeMipBiasWidgets widgets = new FakeMipBiasWidgets { ToggleAvailable = false };
            var backend = CreateBackend(widgets, out bool crossFade);
            backend.CaptureBaseline();

            Assert.IsFalse(backend.SetGlobalMaterialMipBiasOverride(true));
            Assert.IsFalse(backend.BuildSnapshot().GlobalMaterialMipBiasOverride);
            widgets.ToggleAvailable = true;
            Assert.IsTrue(backend.SetGlobalMaterialMipBiasOverride(true));
            Assert.IsTrue(widgets.OverrideValue);

            backend.RestoreBaseline();
            Assert.IsFalse(widgets.OverrideValue);
            Assert.AreEqual(0f, widgets.BiasValue, 0.0001f);
            Assert.IsFalse(crossFade);
        }

        [Test]
        public void MipBiasToggleUnavailableLogsAndReturnsFalse()
        {
            FakeMipBiasWidgets widgets = new FakeMipBiasWidgets { ToggleAvailable = false };
            string log = null;
            var backend = new RenderDebugBackend(
                message => log = message,
                () => true,
                _ => { },
                () => widgets.CreateToggle(),
                () => widgets.CreateValue());

            Assert.IsFalse(backend.SetGlobalMaterialMipBiasOverride(true));
            Assert.IsFalse(backend.BuildSnapshot().GlobalMaterialMipBiasOverride);
            StringAssert.Contains("HDRP", log);
            backend.RestoreBaseline();
        }

        private static RenderDebugBackend CreateBackend(FakeMipBiasWidgets widgets, out bool crossFade, bool crossFadeInitial = false)
        {
            bool state = crossFadeInitial;
            var backend = new RenderDebugBackend(
                null,
                () => state,
                value => state = value,
                () => widgets.CreateToggle(),
                () => widgets.CreateValue());
            crossFade = state;
            return backend;
        }
    }
}

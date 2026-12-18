using System;
using NUnit.Framework;
using UnityEngine;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Backends;
using Glx.GraphicsDebug.Runtime.Bootstrap;
using Glx.GraphicsDebug.Runtime.Catalog;
using Glx.GraphicsDebug.Runtime.Scheduling;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_B
{
    public sealed class RuntimeContractTests
    {
        [Test]
        public void RuntimeBackendsImplementCoreContracts()
        {
            Assert.IsInstanceOf<IQualityBackend>(new QualitySettingsBackend());
            Assert.IsInstanceOf<IDisplayBackend>(new DisplayBackend());
            Assert.IsInstanceOf<IPipelineBackend>(new HdrpPipelineBackend());
        }

        [Test]
        public void FacadeExposesCoreConsoleContracts()
        {
            Assert.IsTrue(typeof(IDebugConsole).IsAssignableFrom(typeof(DebugConsoleFacade)));
            Assert.IsTrue(typeof(ICommandBus).IsAssignableFrom(typeof(DebugConsoleFacade)));
            Assert.IsTrue(typeof(IStateSource).IsAssignableFrom(typeof(DebugConsoleFacade)));
        }

        [Test]
        public void EmptyCoverageRejectsUncoveredFeatureEnable()
        {
            FeatureCoverageAsset coverage = ScriptableObject.CreateInstance<FeatureCoverageAsset>();
            try
            {
                coverage.SetGeneratedData(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
                Assert.IsFalse(coverage.CanChange(false, true, "SSR"));
                Assert.IsTrue(coverage.CanChange(true, false, "SSR"));
                Assert.IsFalse(coverage.IsCovered("SSR"));
                Assert.IsFalse(coverage.IsCovered(CoverageFlags.SSR));

                coverage.SetGeneratedData(new[] { "Assets/Test.asset" }, new[] { "SSR" }, Array.Empty<string>());
                Assert.IsTrue(coverage.CanChange(false, true, "SSR"));
                Assert.IsTrue(coverage.IsCovered(CoverageFlags.SSR));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(coverage);
            }
        }

        [Test]
        public void PipelineCoverageRuleDefaultsToRejectFeatureEnable()
        {
            var feature = new RpFieldDescriptor
            {
                Id = "features.supportSSR",
                GroupId = "Features",
                FeatureGate = "SSR"
            };
            var nonFeature = new RpFieldDescriptor
            {
                Id = "decals.drawDistance",
                GroupId = "Decals"
            };

            Assert.IsFalse(HdrpPipelineBackend.CanApplyCoverage(null, feature, false, true));
            Assert.IsTrue(HdrpPipelineBackend.CanApplyCoverage(null, feature, true, false));
            Assert.IsTrue(HdrpPipelineBackend.CanApplyCoverage(null, nonFeature, false, true));

            var ungatedFeature = new RpFieldDescriptor
            {
                Id = "features.ungated",
                GroupId = "Features",
                FeatureGate = null
            };
            Assert.IsFalse(HdrpPipelineBackend.CanApplyCoverage(null, ungatedFeature, false, true));
        }

        [Test]
        public void EveryFeatureBindingHasExplicitGate()
        {
            Assert.IsNotNull(RpTunableCatalog.Find("lightLoop.maxLocalVolumetricFogOnScreen"));
            Assert.IsNotNull(RpTunableCatalog.Find("features.supportSSAO"));
            for (int i = 0; i < RpTunableCatalog.Bindings.Count; i++)
            {
                RpBinding binding = RpTunableCatalog.Bindings[i];
                if (string.Equals(binding.Descriptor.GroupId, "Features", StringComparison.Ordinal))
                    Assert.IsFalse(string.IsNullOrEmpty(binding.Descriptor.FeatureGate), binding.Descriptor.Id);
            }
        }

        [Test]
        public void RuntimeSessionBaselineRestoresCapturedValues()
        {
            var baseline = new RuntimeSessionBaseline(1, 30, 2);
            int quality = -1;
            int frameRate = -1;
            int vsync = -1;

            baseline.Restore(
                value => quality = value,
                value => frameRate = value,
                value => vsync = value);

            Assert.AreEqual(1, quality);
            Assert.AreEqual(30, frameRate);
            Assert.AreEqual(2, vsync);

            bool invoked = false;
            RuntimeSessionBaseline invalid = default(RuntimeSessionBaseline);
            invalid.Restore(_ => { invoked = true; }, _ => { invoked = true; }, _ => { invoked = true; });
            Assert.IsFalse(invoked);
        }

        [Test]
        public void DisplayBackendRejectsResolutionBelowMinimum()
        {
            var backend = new DisplayBackend();
            Assert.IsFalse(backend.SetResolution(319, 320, FullScreenMode.Windowed).Accepted);
            Assert.IsFalse(backend.SetResolution(320, 319, FullScreenMode.Windowed).Accepted);
        }
    }
}

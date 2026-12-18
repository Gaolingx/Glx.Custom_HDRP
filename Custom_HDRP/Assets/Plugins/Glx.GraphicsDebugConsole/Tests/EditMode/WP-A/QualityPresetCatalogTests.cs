using System.Collections.Generic;
using NUnit.Framework;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_A
{
    public sealed class QualityPresetCatalogTests
    {
        [Test]
        public void MapsCanonicalNamesIgnoringSpacesAndCase()
        {
            IReadOnlyList<QualityPresetInfo> presets = QualityPresetCatalog.Build(
                new[] { "Very Low", "lOw", "MEDIUM", "High", "VeryHigh", "Ultra" },
                2,
                new[]
                {
                    new PresetAssetInfo("Performant", 10, false),
                    new PresetAssetInfo("Performant", 10, false),
                    new PresetAssetInfo("Balanced", 20, false),
                    new PresetAssetInfo("Balanced", 20, false),
                    new PresetAssetInfo("Default", 0, true),
                    new PresetAssetInfo("High", 30, false)
                });

            Assert.AreEqual(GraphicsType.VeryLow, presets[0].Type);
            Assert.AreEqual(GraphicsType.Low, presets[1].Type);
            Assert.AreEqual(GraphicsType.Medium, presets[2].Type);
            Assert.IsTrue(presets[2].IsActive);
            Assert.AreEqual(20, presets[2].RpAssetInstanceId);
            Assert.AreEqual(0, presets[4].RpAssetInstanceId);
            Assert.IsTrue(presets[4].UsesDefaultAsset);
        }

        [Test]
        public void UnknownAndAdditionalQualityNamesBecomeCustom()
        {
            IReadOnlyList<QualityPresetInfo> presets = QualityPresetCatalog.Build(new[] { "Cinema", "Ultra Plus", "" }, 0, null);

            Assert.AreEqual(GraphicsType.Custom, presets[0].Type);
            Assert.AreEqual(GraphicsType.Custom, presets[1].Type);
            Assert.AreEqual(GraphicsType.Custom, presets[2].Type);
            Assert.AreEqual("Default (GraphicsSettings)", presets[1].RpAssetName);
        }
    }
}

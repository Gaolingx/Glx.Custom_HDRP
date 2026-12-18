using NUnit.Framework;
using UnityEngine;
using Glx.GraphicsDebug.Editor;
using Glx.GraphicsDebug.Runtime.Catalog;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_B
{
    public sealed class FeatureCoverageEditorTests
    {
        [Test]
        public void ManagedLabelAddAndRemovePreserveOtherLabels()
        {
            string[] original = { "CustomLabel", "HDRP:IncludeInBuild" };

            string[] included = FeatureCoverageWindow.ApplyManagedLabel(original, true);
            string[] removed = FeatureCoverageWindow.ApplyManagedLabel(included, false);

            CollectionAssert.AreEquivalent(new[] { "CustomLabel", "HDRP:IncludeInBuild" }, included);
            CollectionAssert.AreEquivalent(new[] { "CustomLabel" }, removed);
        }

        [Test]
        public void CoverageGateAllowsDisableAndRejectsUncoveredEnable()
        {
            FeatureCoverageAsset coverage = ScriptableObject.CreateInstance<FeatureCoverageAsset>();
            try
            {
                coverage.SetGeneratedData(new[] { "Assets/Test.asset" }, new[] { "Decals" }, new string[0]);

                Assert.IsTrue(coverage.CanChange(true, false, "SSR"));
                Assert.IsFalse(coverage.CanChange(false, true, "SSR"));
                Assert.IsTrue(coverage.CanChange(false, true, "Decals"));
            }
            finally
            {
                Object.DestroyImmediate(coverage);
            }
        }
    }
}

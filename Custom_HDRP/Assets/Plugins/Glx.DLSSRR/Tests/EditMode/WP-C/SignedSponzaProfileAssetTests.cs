using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;

namespace Glx.DLSSRR.Tests.EditMode.WPC
{
    [Category("C5CoveragePreflight")]
    public sealed class SignedSponzaProfileAssetTests
    {
        [Test]
        public void LegacyProfileAssetAndCameraBindingTypesAreRemoved()
        {
            var assembly = typeof(DLSSRRRuntimeService).Assembly;
            Assert.IsNull(assembly.GetType("Glx.DLSSRR.Runtime.DlssRRContentProfile"));
            Assert.IsNull(assembly.GetType("Glx.DLSSRR.Runtime.DlssRRCameraBinding"));
            Assert.IsNull(assembly.GetType("Glx.DLSSRR.Runtime.DlssRRScale"));
            Assert.IsNotNull(typeof(DlssRRContentProfileSnapshot));
        }

        [Test]
        public void SignedSponzaProfileDeclarationFitsInlineSnapshot()
        {
            var profile = new DlssRRContentProfileSnapshot(1, 1, 1,
                DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss,
                DlssRRTransparencyPolicy.ColorBeforeTransparency, true, false, true);
            Assert.AreEqual(1UL, profile.ProfileId);
            Assert.AreEqual(1u, profile.Version);
            Assert.AreEqual(1u, profile.ProducerVersion);
            Assert.AreEqual(0xB1UL, (ulong)profile.SupportedClasses);
            Assert.AreEqual(DlssRRTransparencyPolicy.ColorBeforeTransparency, profile.TransparencyPolicy);
            Assert.IsTrue(profile.SssGuideExpected);
            Assert.IsFalse(profile.RtSssGuideExpected);
            Assert.IsTrue(profile.SpecularHitDistanceExpected);
            Assert.IsFalse(profile.StackLitGuideCertified);
        }
    }
}

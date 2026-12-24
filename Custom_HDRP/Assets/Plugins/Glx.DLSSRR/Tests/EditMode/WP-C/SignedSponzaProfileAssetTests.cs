using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;
using UnityEditor;

namespace Glx.DLSSRR.Tests.EditMode.WPC
{
    [Category("C5CoveragePreflight")]
    public sealed class SignedSponzaProfileAssetTests
    {
        const string AssetPath = "Assets/Plugins/Glx.DLSSRR/Config/SponzaCamera1SignedProfile.asset";

        [Test]
        public void SignedSponzaProfileAssetMatchesOwnerDeclaration()
        {
            var profile = AssetDatabase.LoadAssetAtPath<DlssRRContentProfile>(AssetPath);
            Assert.IsNotNull(profile);
            Assert.IsTrue(profile.certified);
            Assert.AreEqual(1UL, profile.profileId);
            Assert.AreEqual(1u, profile.version);
            Assert.AreEqual(1u, profile.producerVersion);
            Assert.AreEqual(
                DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss,
                profile.supportedClasses);
            Assert.AreEqual(0xB1UL, (ulong)profile.supportedClasses);
            Assert.AreEqual(DlssRRTransparencyPolicy.ColorBeforeTransparency, profile.transparencyPolicy);
            Assert.IsTrue(profile.sssGuideExpected);
            Assert.IsFalse(profile.rtSssGuideExpected);
            Assert.IsTrue(profile.specularHitDistanceExpected);
        }
    }
}

using NUnit.Framework;

namespace UnityEngine.Rendering.HighDefinition.Tests
{
    [Category("WPG")]
    public class RRGuideAssetsTests
    {
        [Test]
        public void RuntimeResourcesProvideGuideShaders()
        {
            var assets = Resources.Load<RRGuideAssets>("RRGuideAssets");
            Assert.IsNotNull(assets, "RRGuideAssets must ship in a Resources folder for Player builds.");
            Assert.IsNotNull(assets.captureShader, "RRGuideCapture shader reference is missing.");
            Assert.IsNotNull(assets.unpackShader, "RRGuideUnpack compute reference is missing.");
            Assert.AreEqual("Hidden/HDRP/RRGuideCapture", assets.captureShader.name);
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return;
            Assert.AreEqual(8, assets.captureShader.passCount);
            foreach (var kernel in new[] { "RRGuideUnpack", "RRDeferredInit", "RRDeferredUnpack", "RRDeferredResolve",
                "RROpaqueStencil", "RRDepthReference", "RRMergeForward", "RRCopyForward" })
                Assert.AreNotEqual(-1, assets.unpackShader.FindKernel(kernel), kernel);
        }
    }
}

using System.Linq;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Glx.DLSSRR.Tests.EditMode.WPC
{
    [Category("C5CoveragePreflight")]
    public sealed class SignedSponzaProfileAssetTests
    {
        const string AssetPath = "Assets/Plugins/Glx.DLSSRR/Config/SponzaCamera1SignedProfile.asset";
        const string ScenePath = "Assets/Art/ClassicSponza/Scenes/Sponza_2.unity";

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

        [Test]
        public void SponzaScenePersistsSingleSignedProfileBindingOnCameraOne()
        {
            var profile = AssetDatabase.LoadAssetAtPath<DlssRRContentProfile>(AssetPath);
            Assert.IsNotNull(profile);

            bool openedHere = false;
            var scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
                openedHere = true;
            }
            try
            {
                Assert.IsTrue(scene.IsValid() && scene.isLoaded);
                var roots = scene.GetRootGameObjects();
                var transforms = roots.SelectMany(go => go.GetComponentsInChildren<Transform>(true)).ToArray();
                Transform Find(string name)
                {
                    var matches = transforms.Where(t => t.name == name).ToArray();
                    Assert.AreEqual(1, matches.Length, $"Expected exactly one {name} in Sponza_2");
                    return matches[0];
                }

                var cameraOne = Find("Camera_1");
                Assert.IsNotNull(cameraOne.GetComponent<Camera>());
                var bindings = cameraOne.GetComponents<DlssRRCameraBinding>();
                Assert.AreEqual(1, bindings.Length);
                var binding = bindings[0];
                Assert.IsTrue(binding.enabled);
                Assert.AreSame(profile, binding.profile);
                Assert.IsTrue(binding.profile.certified);
                Assert.AreEqual(1UL, binding.profile.profileId);
                Assert.AreEqual(1u, binding.profile.version);
                Assert.AreEqual(1u, binding.profile.producerVersion);
                Assert.AreEqual(0xB1UL, (ulong)binding.profile.supportedClasses);
                Assert.AreEqual(DlssRRTransparencyPolicy.ColorBeforeTransparency, binding.profile.transparencyPolicy);
                Assert.IsTrue(binding.profile.sssGuideExpected);
                Assert.IsFalse(binding.profile.rtSssGuideExpected);
                Assert.IsTrue(binding.profile.specularHitDistanceExpected);

                var sceneBindings = roots.SelectMany(go => go.GetComponentsInChildren<DlssRRCameraBinding>(true)).ToArray();
                Assert.AreEqual(1, sceneBindings.Length);
                Assert.AreSame(binding, sceneBindings[0]);

                var cameraObjects = new[] { "Camera_1", "Camera_2", "Camera_3", "Camera_4", "Camera_5", "Camera_6" }
                    .Select(Find).ToArray();
                Assert.AreEqual(6, cameraObjects.Count(t => t.GetComponent<Camera>() != null));
                foreach (var camera in cameraObjects.Skip(1))
                {
                    Assert.IsNotNull(camera.GetComponent<Camera>(), camera.name);
                    Assert.AreEqual(0, camera.GetComponentsInChildren<DlssRRCameraBinding>(true).Length, camera.name);
                }

                var screenshotCameras = Find("ScreenshotCameras");
                Assert.AreEqual(0, screenshotCameras.GetComponents<DlssRRCameraBinding>().Length);
                var screenshotBindings = screenshotCameras.GetComponentsInChildren<DlssRRCameraBinding>(true);
                Assert.AreEqual(1, screenshotBindings.Length);
                Assert.AreSame(binding, screenshotBindings[0]);

                var otherCameraBindings = transforms.Where(t => t != cameraOne && t.GetComponent<Camera>() != null)
                    .SelectMany(t => t.GetComponents<DlssRRCameraBinding>()).ToArray();
                Assert.AreEqual(0, otherCameraBindings.Length);
            }
            finally
            {
                if (openedHere && scene.IsValid() && scene.isLoaded)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}

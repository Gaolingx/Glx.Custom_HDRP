using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Glx.GraphicsDebug.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_C
{
    public sealed class IdleLayoutTests
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
        private readonly List<GameObject> _instances = new List<GameObject>();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            DebugLocalization.SetLanguage(DebugUiLanguage.Chinese);
            for (int i = 0; i < _instances.Count; i++)
            {
                if (_instances[i] != null)
                    UnityEngine.Object.Destroy(_instances[i]);
            }
            _instances.Clear();
            yield return null;
        }

        [UnityTest]
        public IEnumerator SteadyStateDoesNotReapplyLayout()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;

            ResponsiveLayoutController controller = instance.GetComponentInChildren<ResponsiveLayoutController>(true);
            Assert.IsNotNull(controller);
            Assert.IsTrue(controller.HasPlan);
            int applies = controller.ApplyCount;
            Assert.Greater(applies, 0);

            for (int i = 0; i < 30; i++)
                yield return null;

            Assert.AreEqual(applies, controller.ApplyCount, "Viewport watcher must not reapply layout in steady state.");
        }

        private GameObject InstantiatePrefab()
        {
#if UNITY_EDITOR
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
                Assert.Fail("Prefab not found: " + PrefabPath);
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            _instances.Add(instance);
            return instance;
#else
            Assert.Ignore("PlayMode prefab loading requires the Unity Editor asset database.");
            return null;
#endif
        }
    }
}

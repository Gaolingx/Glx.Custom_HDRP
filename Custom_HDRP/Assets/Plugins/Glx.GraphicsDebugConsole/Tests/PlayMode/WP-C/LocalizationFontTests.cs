using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Glx.GraphicsDebug.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_C
{
    public sealed class LocalizationFontTests
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
        private readonly List<GameObject> _instances = new List<GameObject>();

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            DebugLocalization.SetLanguage(DebugUiLanguage.Chinese);
            yield return null;
        }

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
        public IEnumerator PrefabTextsUseThemeFontWithChineseGlyphs()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            TMP_Text[] texts = instance.GetComponentsInChildren<TMP_Text>(true);
            Assert.Greater(texts.Length, 0);
            TMP_FontAsset font = null;
            for (int i = 0; i < texts.Length; i++)
            {
                Assert.IsNotNull(texts[i].font, "TMP_Text missing font: " + texts[i].name);
                if (font == null)
                    font = texts[i].font;
                Assert.AreSame(font, texts[i].font, "All prefab texts should share the theme font: " + texts[i].name);
            }
            StringAssert.Contains("NotoSansSC", font.name);
            Assert.AreEqual(AtlasPopulationMode.Dynamic, font.atlasPopulationMode);
            uint[] missing;
            bool hasAll = font.HasCharacters("图形调试当前配置目标帧率全屏模式退出游戏显示管线工具", out missing, false, true);
            Assert.IsTrue(hasAll && (missing == null || missing.Length == 0),
                "Missing Chinese glyphs: " + (missing != null ? missing.Length : 0));
        }

        [UnityTest]
        public IEnumerator LanguageButtonSwitchesStaticAndDynamicTexts()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            Button languageButton = FindByName<Button>(instance.transform, "LanguageButton");
            Assert.IsNotNull(languageButton, "LanguageButton");
            Transform header = FindByName<Transform>(instance.transform, "Header");
            Assert.IsNotNull(header);
            TMP_Text title = FindByName<TMP_Text>(header, "Title");
            TMP_Text tab0 = FindByName<Button>(instance.transform, "TabButton0").GetComponentInChildren<TMP_Text>(true);
            TMP_Text currentPreset = FindByName<TMP_Text>(instance.transform, "CurrentPresetText");
            Assert.IsNotNull(title);
            Assert.IsNotNull(tab0);
            Assert.IsNotNull(currentPreset);

            Assert.AreEqual(DebugUiLanguage.Chinese, DebugLocalization.Language);
            Assert.AreEqual("图形调试", title.text);
            Assert.AreEqual("画质", tab0.text);
            StringAssert.Contains("当前预设", currentPreset.text);

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            yield return new WaitForSecondsRealtime(0.25f);
            Button pipelineTab = FindByName<Button>(instance.transform, "TabButton2");
            pipelineTab.onClick.Invoke();
            yield return null;
            TMP_Text pendingLabel = FindByName<TMP_Text>(instance.transform, "PendingLabel");
            Assert.IsNotNull(pendingLabel);
            Assert.AreEqual("无待应用修改", pendingLabel.text);

            languageButton.onClick.Invoke();
            yield return null;
            Assert.AreEqual(DebugUiLanguage.English, DebugLocalization.Language);
            Assert.AreEqual("Graphics Debug", title.text);
            Assert.AreEqual("Quality", tab0.text);
            Assert.AreEqual("No pending changes", pendingLabel.text);

            Button qualityTab = FindByName<Button>(instance.transform, "TabButton0");
            qualityTab.onClick.Invoke();
            yield return null;
            StringAssert.Contains("Current Preset", currentPreset.text);

            languageButton.onClick.Invoke();
            yield return null;
            Assert.AreEqual(DebugUiLanguage.Chinese, DebugLocalization.Language);
            Assert.AreEqual("图形调试", title.text);
            Assert.AreEqual("画质", tab0.text);
            StringAssert.Contains("当前预设", currentPreset.text);

            Button pipelineTabAgain = FindByName<Button>(instance.transform, "TabButton2");
            pipelineTabAgain.onClick.Invoke();
            yield return null;
            Assert.AreEqual("无待应用修改", pendingLabel.text);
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

        private static T FindByName<T>(Transform root, string name) where T : Component
        {
            if (root == null)
                return null;
            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                if (transforms[i] != root && transforms[i].name == name)
                {
                    T component = transforms[i].GetComponent<T>();
                    if (component != null)
                        return component;
                }
            }
            return null;
        }
    }
}

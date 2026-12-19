using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Bootstrap;
using Glx.GraphicsDebug.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_C
{
    public sealed class ResponsivePrefabTests
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
        private readonly List<GameObject> _instances = new List<GameObject>();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            for (int i = 0; i < _instances.Count; i++)
            {
                if (_instances[i] != null)
                    Object.Destroy(_instances[i]);
            }
            _instances.Clear();
            yield return null;
        }

        [UnityTest]
        public IEnumerator PrefabInstantiatesWithCoreViewsAndEventSystem()
        {
            GameObject instance = InstantiatePrefab();
            Assert.IsNotNull(instance);
            yield return null;
            yield return null;

            Assert.IsNotNull(DebugConsoleBootstrap.Instance);
            Assert.IsNotNull(EventSystem.current);
            Assert.IsNotNull(instance.GetComponentInChildren<DebugPanelView>(true), "DebugPanelView");
            Assert.IsNotNull(instance.GetComponentInChildren<FloatingBallView>(true), "FloatingBallView");
            Assert.IsNotNull(instance.GetComponentInChildren<QualityPageView>(true), "QualityPageView");
            Assert.IsNotNull(instance.GetComponentInChildren<DisplayPageView>(true), "DisplayPageView");
            Assert.IsNotNull(instance.GetComponentInChildren<PipelinePageView>(true), "PipelinePageView");
            Assert.IsNotNull(instance.GetComponentInChildren<ToolsPageView>(true), "ToolsPageView");
            Assert.IsNotNull(instance.GetComponentInChildren<PerfHudView>(true), "PerfHudView");
            Assert.IsNotNull(instance.GetComponentInChildren<StatusBarView>(true), "StatusBarView");
            Assert.IsNotNull(instance.GetComponentInChildren<InspectorTreeView>(true), "InspectorTreeView");
            Assert.IsNotNull(instance.GetComponentInChildren<ResponsiveLayoutController>(true), "ResponsiveLayoutController");
        }

        [UnityTest]
        public IEnumerator LayoutMetricsUseCanvasScaleFactor()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;

            ResponsiveLayoutController controller = instance.GetComponentInChildren<ResponsiveLayoutController>(true);
            Canvas canvas = instance.GetComponent<Canvas>();
            Assert.IsNotNull(controller);
            Assert.IsNotNull(canvas);
            ViewportMetrics metrics = controller.ReadMetrics();
            Assert.AreEqual(canvas.scaleFactor, metrics.ScaleFactor, 0.001f, "Layout metrics must use the canvas scale factor.");
            Assert.IsTrue(controller.HasPlan);
            LayoutPlan expected = ResponsiveLayoutSolver.Solve(metrics);
            Assert.AreEqual(expected.Mode, controller.CurrentPlan.Mode);
            Assert.AreEqual(expected.PanelSize.x, controller.CurrentPlan.PanelSize.x, 0.01f);
            Assert.AreEqual(expected.PanelSize.y, controller.CurrentPlan.PanelSize.y, 0.01f);
            RectTransform panelRect = instance.GetComponentInChildren<DebugPanelView>(true).transform as RectTransform;
            Assert.AreEqual(expected.PanelSize, panelRect.sizeDelta);
        }

        [UnityTest]
        public IEnumerator BallClickOpensPanelTabsSwitchAndCloseButtonCloses()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            FloatingBallView ball = instance.GetComponentInChildren<FloatingBallView>(true);
            Assert.IsNotNull(panel);
            Assert.IsNotNull(ball);
            Assert.IsFalse(panel.IsExpanded);

            ball.OnPointerClick(new PointerEventData(EventSystem.current));
            Assert.IsTrue(panel.IsExpanded);
            yield return new WaitForSecondsRealtime(0.25f);

            Button pipelineTab = FindByName<Button>(instance.transform, "TabButton2");
            Assert.IsNotNull(pipelineTab);
            pipelineTab.onClick.Invoke();
            yield return null;
            Assert.AreEqual(2, panel.ActiveTab);
            Assert.IsTrue(FindByName<Transform>(instance.transform, "PipelinePage").gameObject.activeSelf);
            Assert.IsFalse(FindByName<Transform>(instance.transform, "QualityPage").gameObject.activeSelf);

            Button closeButton = FindByName<Button>(instance.transform, "CloseButton");
            Assert.IsNotNull(closeButton);
            closeButton.onClick.Invoke();
            Assert.IsFalse(panel.IsExpanded);
        }

        [UnityTest]
        public IEnumerator QualityPageShowsPresetRowsForAllQualityLevels()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            Transform presetList = FindByName<Transform>(instance.transform, "PresetList");
            Assert.IsNotNull(presetList);
            Assert.AreEqual(QualitySettings.names.Length, presetList.childCount);

            TMP_Text currentPreset = FindByName<TMP_Text>(instance.transform, "CurrentPresetText");
            Assert.IsNotNull(currentPreset);
            StringAssert.Contains("当前预设", currentPreset.text);
            StringAssert.Contains(QualitySettings.names[QualitySettings.GetQualityLevel()], currentPreset.text);
        }

        [UnityTest]
        public IEnumerator ResponseReflowPreservesTabDraftAndNodeCount()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            yield return new WaitForSecondsRealtime(0.25f);
            Button pipelineTab = FindByName<Button>(instance.transform, "TabButton2");
            pipelineTab.onClick.Invoke();
            yield return null;

            GameObject toggleRow = FindByName<Transform>(instance.transform, "Field_features.supportSSR", true)?.gameObject;
            Assert.IsNotNull(toggleRow, "supportSSR row should exist in expanded Features group");
            Button toggleButton = FindByName<Button>(toggleRow.transform, "ToggleButton");
            Assert.IsNotNull(toggleButton);
            toggleButton.onClick.Invoke();
            yield return null;
            yield return null;

            Button applyButton = FindByName<Button>(instance.transform, "ApplyButton");
            Button resetButton = FindByName<Button>(instance.transform, "ResetButton");
            TMP_Text pendingLabel = FindByName<TMP_Text>(instance.transform, "PendingLabel");
            Assert.IsNotNull(applyButton);
            Assert.IsNotNull(resetButton);
            Assert.IsNotNull(pendingLabel);
            Assert.IsTrue(applyButton.interactable);
            StringAssert.Contains("待应用", pendingLabel.text);

            Transform content = FindByName<Transform>(instance.transform, "FieldScroll/Viewport/Content");
            Assert.IsNotNull(content);
            int childCount = content.childCount;
            ResponsiveLayoutController controller = instance.GetComponentInChildren<ResponsiveLayoutController>(true);
            Assert.IsNotNull(controller);

            ViewportMetrics unfolded = new ViewportMetrics(new Vector2(2208f, 1768f), new Rect(0f, 0f, 2208f, 1768f), 0f, 1f, 1f);
            ViewportMetrics folded = new ViewportMetrics(new Vector2(904f, 2208f), new Rect(0f, 0f, 904f, 2208f), 0f, 1f, 1f);
            for (int i = 0; i < 5; i++)
            {
                LayoutPlan landscape = ResponsiveLayoutSolver.Solve(unfolded);
                controller.Apply(landscape);
                RectTransform panelRect = panel.transform as RectTransform;
                Assert.AreEqual(landscape.PanelSize, panelRect.sizeDelta);
                Assert.AreEqual(landscape.PanelAnchoredPosition, panelRect.anchoredPosition);
                Assert.AreEqual(2, panel.ActiveTab);
                Assert.IsTrue(applyButton.interactable);
                Assert.AreEqual(childCount, content.childCount);

                LayoutPlan portrait = ResponsiveLayoutSolver.Solve(folded);
                controller.Apply(portrait);
                Assert.AreEqual(portrait.PanelSize, panelRect.sizeDelta);
                Assert.AreEqual(LayoutMode.PortraitSheet, portrait.Mode);
                Assert.AreEqual(2, panel.ActiveTab);
                Assert.IsTrue(applyButton.interactable);
                Assert.AreEqual(childCount, content.childCount);
            }

            resetButton.onClick.Invoke();
            yield return null;
            yield return null;
            Assert.IsFalse(applyButton.interactable);
            Assert.AreEqual("无待应用修改", pendingLabel.text);
        }

        [UnityTest]
        public IEnumerator ToolsPageTogglesHudAndCancelClosesExitDialog()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            yield return new WaitForSecondsRealtime(0.25f);
            Button toolsTab = FindByName<Button>(instance.transform, "TabButton4");
            Assert.IsNotNull(toolsTab);
            toolsTab.onClick.Invoke();
            yield return null;

            Button hudToggle = FindByName<Button>(instance.transform, "PerfHudToggle");
            Assert.IsNotNull(hudToggle);
            PerfHudView hud = instance.GetComponentInChildren<PerfHudView>(true);
            Assert.IsNotNull(hud);
            hudToggle.onClick.Invoke();
            Assert.IsTrue(hud.IsVisible);
            Assert.IsTrue(hud.gameObject.activeSelf);
            hudToggle.onClick.Invoke();
            Assert.IsFalse(hud.IsVisible);

            Button exitButton = FindByName<Button>(instance.transform, "ExitButton");
            ConfirmDialogView dialog = instance.GetComponentInChildren<ConfirmDialogView>(true);
            Assert.IsNotNull(exitButton);
            Assert.IsNotNull(dialog);
            exitButton.onClick.Invoke();
            Assert.IsTrue(dialog.IsOpen);
            Button cancelButton = FindByName<Button>(dialog.transform, "CancelButton");
            Assert.IsNotNull(cancelButton);
            cancelButton.onClick.Invoke();
            Assert.IsFalse(dialog.IsOpen);
        }

        private GameObject InstantiatePrefab()
        {
#if UNITY_EDITOR
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
                Assert.Fail("Prefab not found: " + PrefabPath);
            GameObject instance = Object.Instantiate(prefab);
            _instances.Add(instance);
            return instance;
#else
            Assert.Ignore("PlayMode prefab loading requires the Unity Editor asset database.");
            return null;
#endif
        }

        private static T FindByName<T>(Transform root, string name) where T : Component
        {
            return FindByName<T>(root, name, false);
        }

        private static T FindByName<T>(Transform root, string name, bool includeInactiveMatchesPath) where T : Component
        {
            if (root == null)
                return null;
            if (name.IndexOf('/') >= 0)
            {
                Transform current = root;
                string[] parts = name.Split('/');
                for (int i = 0; i < parts.Length; i++)
                {
                    current = FindByName<Transform>(current, parts[i], includeInactiveMatchesPath);
                    if (current == null)
                        return null;
                }
                return current.GetComponent<T>();
            }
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

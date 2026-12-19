using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_C
{
    public sealed class GroupHeaderAdaptiveTests
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
        private const string LongGroupId = "LongCustomGroupTitleX";
        private readonly List<GameObject> _instances = new List<GameObject>();

        private sealed class FakeStateSource : IStateSource
        {
            public DebugStateSnapshot Current { get; private set; }
            public event Action<DebugStateSnapshot> Changed;

            public void Raise(DebugStateSnapshot state)
            {
                Current = state;
                Changed?.Invoke(state);
            }
        }

        private sealed class RecordingCommandBus : ICommandBus
        {
            public readonly List<DebugCommand> Sent = new List<DebugCommand>();

            public void Send(in DebugCommand command)
            {
                Sent.Add(command);
            }
        }

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            PanelSizePreference.Clear();
            DebugLocalization.SetLanguage(DebugUiLanguage.Chinese);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            PanelSizePreference.Clear();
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
        public IEnumerator PipelineHeadersRemeasureWhenPageActivatesAndKeepColumnsAligned()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            PipelinePageView pipelinePage = instance.GetComponentInChildren<PipelinePageView>(true);
            ResponsiveLayoutController controller = instance.GetComponentInChildren<ResponsiveLayoutController>(true);
            Assert.IsNotNull(panel);
            Assert.IsNotNull(pipelinePage);
            Assert.IsNotNull(controller);
            panel.Open();
            yield return new WaitForSecondsRealtime(0.25f);

            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            pipelinePage.Bind(states, commands);
            states.Raise(BuildPipelineState(
                MakeField("test.shadows", "Shadows", "Shadows"),
                MakeField("test.lightloop", "LightLoop", "LightLoop"),
                MakeField("test.postprocess", "PostProcess", "PostProcess"),
                MakeField("test.decals", "Decals", "Decals"),
                MakeField("test.features", "Features", "Features")));
            yield return null;
            yield return null;

            panel.SetTab(2);
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            string[] groupIds = { "Shadows", "LightLoop", "PostProcess", "Decals", "Features" };
            float maxMeasured;
            AssertHeadersShowFullTitles(instance.transform, groupIds, out maxMeasured);

            Transform lightLoopHeader = FindByName<Transform>(instance.transform, "Group_LightLoop", true);
            Assert.IsNotNull(lightLoopHeader);
            GroupHeaderLayout layout = lightLoopHeader.GetComponent<GroupHeaderLayout>();
            Assert.IsNotNull(layout);
            Assert.GreaterOrEqual(layout.TitleColumnWidth, maxMeasured - 0.5f,
                "Title column width must be remeasured once the page is active");

            LayoutPlan widePlan = ResponsiveLayoutSolver.Solve(controller.ReadMetrics(), new Vector2(1000f, 800f));
            controller.SetPanelSize(new Vector2(1000f, 800f));
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;
            Assert.AreEqual(widePlan.PanelSize, ((RectTransform)panel.transform).sizeDelta);
            float wideMeasured;
            AssertHeadersShowFullTitles(instance.transform, groupIds, out wideMeasured);
            RectTransform wideHeaderRect = (RectTransform)lightLoopHeader;
            Assert.AreEqual(widePlan.PanelSize.x - 24f, wideHeaderRect.rect.width, 1.5f, "Group header width must follow the widened panel");
            float wideHeaderWidth = wideHeaderRect.rect.width;

            LayoutPlan narrowPlan = ResponsiveLayoutSolver.Solve(controller.ReadMetrics(), new Vector2(440f, 800f));
            controller.SetPanelSize(new Vector2(440f, 800f));
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;
            Assert.AreEqual(narrowPlan.PanelSize, ((RectTransform)panel.transform).sizeDelta);
            float narrowMeasured;
            AssertHeadersShowFullTitles(instance.transform, groupIds, out narrowMeasured);
            RectTransform narrowHeaderRect = (RectTransform)lightLoopHeader;
            Assert.AreEqual(narrowPlan.PanelSize.x - 24f, narrowHeaderRect.rect.width, 1.5f, "Group header width must follow the narrowed panel");
            Assert.Less(narrowHeaderRect.rect.width, wideHeaderWidth);
        }

        [UnityTest]
        public IEnumerator LongGroupHeaderClampsWhenNarrowAndReexpandsWhenWidened()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            PipelinePageView pipelinePage = instance.GetComponentInChildren<PipelinePageView>(true);
            ResponsiveLayoutController controller = instance.GetComponentInChildren<ResponsiveLayoutController>(true);
            panel.Open();
            panel.SetTab(2);
            yield return new WaitForSecondsRealtime(0.25f);

            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            pipelinePage.Bind(states, commands);
            states.Raise(BuildPipelineState(
                MakeField("test.shadows", "Shadows", "Shadows"),
                MakeField("test.long", LongGroupId, "Long"),
                MakeField("test.features", "Features", "Features")));
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Transform longHeader = FindByName<Transform>(instance.transform, "Group_" + LongGroupId, true);
            Assert.IsNotNull(longHeader, "Long group header missing");
            RectTransform longTitleRect = FindByName<Transform>(longHeader, "TitleText", true) as RectTransform;
            Assert.IsNotNull(longTitleRect);
            TMP_Text longTitle = longTitleRect.GetComponent<TMP_Text>();
            Assert.IsNotNull(longTitle);
            float measured = longTitle.GetPreferredValues(longTitle.text).x;
            Assert.Greater(measured, 320f, "Test title must be wide enough to be clamped by a narrow panel");

            controller.SetPanelSize(new Vector2(420f, 800f));
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;
            Assert.Less(longTitleRect.rect.width, measured - 1f, "Narrow panel must clamp the overlong title and ellipsize");
            Assert.AreEqual(TextOverflowModes.Ellipsis, longTitle.overflowMode);
            Assert.IsFalse(longTitle.enableWordWrapping);
            AssertCountsAligned(instance.transform, new[] { "Shadows", "Features", LongGroupId });

            LayoutPlan widePlan = ResponsiveLayoutSolver.Solve(controller.ReadMetrics(), new Vector2(1000f, 800f));
            controller.SetPanelSize(new Vector2(1000f, 800f));
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;
            Assert.AreEqual(widePlan.PanelSize, ((RectTransform)panel.transform).sizeDelta);
            Assert.GreaterOrEqual(longTitleRect.rect.width, measured - 0.5f,
                "Widening the panel must restore the full title column instead of staying truncated");
            AssertCountsAligned(instance.transform, new[] { "Shadows", "Features", LongGroupId });
        }

        private static void AssertHeadersShowFullTitles(Transform root, string[] groupIds, out float maxMeasured)
        {
            maxMeasured = 0f;
            float? countLeft = null;
            float? titleWidth = null;
            for (int i = 0; i < groupIds.Length; i++)
            {
                Transform header = FindByName<Transform>(root, "Group_" + groupIds[i], true);
                Assert.IsNotNull(header, "Group header missing: " + groupIds[i]);
                Transform titleTransform = FindByName<Transform>(header, "TitleText", true);
                Transform countTransform = FindByName<Transform>(header, "CountText", true);
                Assert.IsNotNull(titleTransform);
                Assert.IsNotNull(countTransform);
                RectTransform titleRect = (RectTransform)titleTransform;
                RectTransform countRect = (RectTransform)countTransform;
                TMP_Text titleText = titleTransform.GetComponent<TMP_Text>();
                float measured = titleText.GetPreferredValues(titleText.text).x;
                if (measured > maxMeasured)
                    maxMeasured = measured;
                Assert.GreaterOrEqual(titleRect.rect.width, measured - 0.5f,
                    "Title must show its full text without ellipsis: " + groupIds[i] + " width=" + titleRect.rect.width + " measured=" + measured);
                float countX = countRect.anchoredPosition.x;
                if (!countLeft.HasValue)
                    countLeft = countX;
                else
                    Assert.AreEqual(countLeft.Value, countX, 0.5f, "Count column must align: " + groupIds[i]);
                if (!titleWidth.HasValue)
                    titleWidth = titleRect.rect.width;
                else
                    Assert.AreEqual(titleWidth.Value, titleRect.rect.width, 0.5f, "Title column width must match: " + groupIds[i]);
            }
        }

        private static void AssertCountsAligned(Transform root, string[] groupIds)
        {
            float? countLeft = null;
            for (int i = 0; i < groupIds.Length; i++)
            {
                Transform header = FindByName<Transform>(root, "Group_" + groupIds[i], true);
                Assert.IsNotNull(header, "Group header missing: " + groupIds[i]);
                Transform countTransform = FindByName<Transform>(header, "CountText", true);
                Assert.IsNotNull(countTransform);
                float countX = ((RectTransform)countTransform).anchoredPosition.x;
                if (!countLeft.HasValue)
                    countLeft = countX;
                else
                    Assert.AreEqual(countLeft.Value, countX, 0.5f, "Count column must align: " + groupIds[i]);
            }
        }

        private static RpFieldViewState MakeField(string id, string groupId, string label)
        {
            return new RpFieldViewState
            {
                Descriptor = new RpFieldDescriptor
                {
                    Id = id,
                    GroupId = groupId,
                    Label = label,
                    Kind = RpValueKind.Bool,
                    Editable = true
                },
                Value = true,
                Availability = RpFieldAvailability.Available
            };
        }

        private static DebugStateSnapshot BuildPipelineState(params RpFieldViewState[] fields)
        {
            return new DebugStateSnapshot
            {
                State = SchedulerState.Idle,
                Pipeline = new PipelineSnapshot
                {
                    AssetName = "HDRP Performant",
                    AssetId = 1,
                    IsHdrp = true,
                    Groups = fields,
                    AnyDirty = false,
                    AnyRebuildPending = false
                }
            };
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

        private static T FindByName<T>(Transform root, string name, bool includeInactive) where T : Component
        {
            if (root == null)
                return null;
            Transform[] transforms = root.GetComponentsInChildren<Transform>(includeInactive);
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

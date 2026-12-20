using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Bootstrap;
using Glx.GraphicsDebug.UI;

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_C
{
    [Serializable]
    public enum PlayVolumeMode
    {
        Low = 0,
        High = 1
    }

    public sealed class PlayVolumeModeParameter : VolumeParameter<PlayVolumeMode>
    {
        public PlayVolumeModeParameter(PlayVolumeMode value, bool overrideState = false)
            : base(value, overrideState)
        {
        }
    }

    public sealed class PlayVector2Parameter : VolumeParameter<Vector2>
    {
        public PlayVector2Parameter(Vector2 value, bool overrideState = false)
            : base(value, overrideState)
        {
        }
    }

    public sealed class PlayVector3Parameter : VolumeParameter<Vector3>
    {
        public PlayVector3Parameter(Vector3 value, bool overrideState = false)
            : base(value, overrideState)
        {
        }
    }

    public sealed class PlayVector4Parameter : VolumeParameter<Vector4>
    {
        public PlayVector4Parameter(Vector4 value, bool overrideState = false)
            : base(value, overrideState)
        {
        }
    }

    [Serializable]
    public sealed class PlayVolumeComponent : VolumeComponent
    {
        public FloatParameter exposure = new FloatParameter(1f);
        public PlayVolumeModeParameter mode = new PlayVolumeModeParameter(PlayVolumeMode.Low);
        public BoolParameter enabled = new BoolParameter(false);
        public PlayVector2Parameter vector2 = new PlayVector2Parameter(new Vector2(0.1f, 0.2f));
        public PlayVector3Parameter vector3 = new PlayVector3Parameter(new Vector3(0.3f, 0.4f, 0.5f));
        public PlayVector4Parameter vector4 = new PlayVector4Parameter(new Vector4(0.6f, 0.7f, 0.8f, 0.9f));
        public ColorParameter color = new ColorParameter(new Color(0.2f, 0.4f, 0.6f, 0.8f));
    }

    public sealed class VolumePageTests
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
        private readonly List<GameObject> _instances = new List<GameObject>();
        private readonly List<VolumeProfile> _profiles = new List<VolumeProfile>();
        private readonly List<VolumeComponent> _components = new List<VolumeComponent>();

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
            for (int i = 0; i < _profiles.Count; i++)
            {
                if (_profiles[i] != null)
                    UnityEngine.Object.Destroy(_profiles[i]);
            }
            _profiles.Clear();
            for (int i = 0; i < _components.Count; i++)
            {
                if (_components[i] != null)
                    UnityEngine.Object.Destroy(_components[i]);
            }
            _components.Clear();
            yield return null;
        }

        [UnityTest]
        public IEnumerator PrefabExposesVolumeTabBetweenPipelineAndTools()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            Assert.IsNotNull(instance.GetComponentInChildren<VolumePageView>(true), "VolumePageView");
            Assert.IsNotNull(instance.GetComponentInChildren<VolumeTreeView>(true), "VolumeTreeView");
            Button volumeTab = FindByName<Button>(instance.transform, "TabButton3");
            Button toolsTab = FindByName<Button>(instance.transform, "TabButton4");
            Assert.IsNotNull(volumeTab, "TabButton3 must be the Volume tab");
            Assert.IsNotNull(toolsTab, "TabButton4 must be the Tools tab");
            TMP_Text volumeLabel = volumeTab.GetComponentInChildren<TMP_Text>(true);
            Assert.AreEqual("体积", volumeLabel.text);

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            yield return new WaitForSecondsRealtime(0.25f);
            volumeTab.onClick.Invoke();
            yield return null;
            Assert.AreEqual(3, panel.ActiveTab);
            Assert.IsTrue(FindByName<Transform>(instance.transform, "VolumePage").gameObject.activeSelf);
            Assert.IsFalse(FindByName<Transform>(instance.transform, "PipelinePage").gameObject.activeSelf);
            Assert.IsFalse(FindByName<Transform>(instance.transform, "ToolsPage").gameObject.activeSelf);

            toolsTab.onClick.Invoke();
            yield return null;
            Assert.AreEqual(4, panel.ActiveTab);
            Assert.IsTrue(FindByName<Transform>(instance.transform, "ToolsPage").gameObject.activeSelf);
            Assert.IsFalse(FindByName<Transform>(instance.transform, "VolumePage").gameObject.activeSelf);
        }

        [UnityTest]
        public IEnumerator VolumeTreeRendersAndSendsImmediateEditAndRestoreCommands()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.SetTab(3);
            yield return null;

            VolumePageView view = instance.GetComponentInChildren<VolumePageView>(true);
            VolumeTreeView tree = view.Tree;
            Assert.IsNotNull(tree);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            view.Bind(states, commands);
            states.Raise(BuildFakeVolumeState());
            yield return null;

            Assert.GreaterOrEqual(tree.FieldViewCount, 2, "Expanded volume should render property rows.");
            TMP_Text summary = FindByName<TMP_Text>(view.transform, "SummaryText");
            Assert.IsNotNull(summary);
            StringAssert.Contains("1 个 Volume", summary.text);
            StringAssert.Contains("1 个已修改", summary.text);

            Transform weightRow = FindByName<Transform>(view.transform, "VField_vol:12345:prop:weight");
            Assert.IsNotNull(weightRow, "Weight row must be rendered");
            TMP_InputField weightInput = weightRow.GetComponentInChildren<TMP_InputField>(true);
            Assert.IsNotNull(weightInput);
            weightInput.onEndEdit.Invoke("0.25");
            DebugCommand weightCommand = commands.Sent[commands.Sent.Count - 1];
            Assert.AreEqual(CommandKind.EditVolumeField, weightCommand.Kind);
            Assert.AreEqual(CommandPhase.Immediate, weightCommand.Phase);
            Assert.AreEqual("vol:12345:prop:weight", weightCommand.Key);
            Assert.AreEqual(0.25f, (float)weightCommand.Payload, 0.0001f);

            Transform featureHeader = FindByName<Transform>(view.transform, "Header_f:12345:PlayVolumeComponent");
            Assert.IsNotNull(featureHeader, "Feature header must be rendered");
            featureHeader.GetComponent<Button>().onClick.Invoke();
            yield return null;

            Transform exposureRow = FindByName<Transform>(view.transform, "VField_vol:12345:comp:PlayVolumeComponent:param:exposure");
            Assert.IsNotNull(exposureRow, "Expanded feature must render parameter rows");
            Assert.GreaterOrEqual(tree.FieldViewCount, 6);
            TMP_InputField exposureInput = exposureRow.GetComponentInChildren<TMP_InputField>(true);
            Assert.IsNotNull(exposureInput);
            exposureInput.onEndEdit.Invoke("2.5");
            DebugCommand exposureCommand = commands.Sent[commands.Sent.Count - 1];
            Assert.AreEqual(CommandKind.EditVolumeField, exposureCommand.Kind);
            Assert.AreEqual(CommandPhase.Immediate, exposureCommand.Phase);
            Assert.AreEqual("vol:12345:comp:PlayVolumeComponent:param:exposure", exposureCommand.Key);
            Assert.AreEqual(2.5f, (float)exposureCommand.Payload, 0.0001f);

            TMP_Text exposureLabel = FindByName<TMP_Text>(exposureRow, "LabelText");
            Assert.IsNotNull(exposureLabel);
            StringAssert.StartsWith("● ", exposureLabel.text);

            Transform modeRow = FindByName<Transform>(view.transform, "VField_vol:12345:comp:PlayVolumeComponent:param:mode");
            Assert.IsNotNull(modeRow, "Enum parameter must render as dropdown row");
            TMP_Dropdown modeDropdown = modeRow.GetComponentInChildren<TMP_Dropdown>(true);
            Assert.IsNotNull(modeDropdown);
            Assert.GreaterOrEqual(modeDropdown.options.Count, 2);
            modeDropdown.value = 1;
            DebugCommand modeCommand = commands.Sent[commands.Sent.Count - 1];
            Assert.AreEqual(CommandKind.EditVolumeField, modeCommand.Kind);
            Assert.AreEqual("vol:12345:comp:PlayVolumeComponent:param:mode", modeCommand.Key);
            Assert.AreEqual(1, (int)modeCommand.Payload);

            Button restore = FindByName<Button>(view.transform, "RestoreVolumeButton");
            Assert.IsNotNull(restore);
            Assert.IsTrue(restore.interactable);
            restore.onClick.Invoke();
            DebugCommand restoreCommand = commands.Sent[commands.Sent.Count - 1];
            Assert.AreEqual(CommandKind.RestoreVolumeEdits, restoreCommand.Kind);
            Assert.AreEqual(CommandPhase.Immediate, restoreCommand.Phase);
        }

        [UnityTest]
        public IEnumerator VolumeVectorAndColorRowsUseStandardInputAndDeduplicateSubmits()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.SetTab(3);
            yield return null;

            VolumePageView view = instance.GetComponentInChildren<VolumePageView>(true);
            VolumeTreeView tree = view.Tree;
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            view.Bind(states, commands);
            states.Raise(BuildFakeVolumeState());
            yield return null;

            Transform featureHeader = FindByName<Transform>(view.transform, "Header_f:12345:PlayVolumeComponent");
            Assert.IsNotNull(featureHeader, "Feature header must be rendered");
            featureHeader.GetComponent<Button>().onClick.Invoke();
            yield return null;

            Assert.GreaterOrEqual(tree.FieldViewCount, 8);
            AssertVectorRow(view.transform, commands, "vector2", RpValueKind.Vector2, "X, Y", "0, 0", "(1e-1, 2.25)", "0.1, 2.25", new RpVectorValue(0.1f, 2.25f));
            AssertVectorRow(view.transform, commands, "vector3", RpValueKind.Vector3, "X, Y, Z", "0, 0, 0", "1e-1, 2.25, -3", "0.1, 2.25, -3", new RpVectorValue(0.1f, 2.25f, -3f));
            AssertVectorRow(view.transform, commands, "vector4", RpValueKind.Vector4, "X, Y, Z, W", "0, 0, 0, 0", "(1e-1, 2.25, -3, 4e-1)", "0.1, 2.25, -3, 0.4", new RpVectorValue(0.1f, 2.25f, -3f, 0.4f));
            AssertVectorRow(view.transform, commands, "color", RpValueKind.Color, "R, G, B, A", "0, 0, 0, 0", "(1e-1, 2.25, -3, 4e-1)", "0.1, 2.25, -3, 0.4", new RpVectorValue(0.1f, 2.25f, -3f, 0.4f));

            int commandCount = commands.Sent.Count;
            Transform invalidRow = FindByName<Transform>(view.transform, "VField_vol:12345:comp:PlayVolumeComponent:param:vector3");
            TMP_InputField invalidInput = invalidRow.GetComponentInChildren<TMP_InputField>(true);
            invalidInput.onEndEdit.Invoke("1, 2");
            Assert.AreEqual(commandCount, commands.Sent.Count, "Invalid vector dimensions must not send a command");
            Assert.AreEqual("0, 0, 0", invalidInput.text);
            TMP_Text invalidValidation = FindByName<TMP_Text>(invalidRow, "ValidationText");
            Assert.IsNotNull(invalidValidation);
            Assert.IsTrue(invalidValidation.gameObject.activeSelf);

            Transform invalidColorRow = FindByName<Transform>(view.transform, "VField_vol:12345:comp:PlayVolumeComponent:param:color");
            TMP_InputField invalidColorInput = invalidColorRow.GetComponentInChildren<TMP_InputField>(true);
            invalidColorInput.onEndEdit.Invoke("1, 2, NaN, 4");
            Assert.AreEqual(commandCount, commands.Sent.Count, "NaN color input must not send a command");
            Assert.AreEqual("0, 0, 0, 0", invalidColorInput.text);

            states.Raise(BuildFakeVolumeState(true));
            yield return null;
            Assert.IsFalse(invalidInput.interactable);
            Assert.IsFalse(invalidColorInput.interactable);
        }

        [UnityTest]
        public IEnumerator VolumeVectorRefreshPreservesFocusedText()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.SetTab(3);
            yield return null;

            VolumePageView view = instance.GetComponentInChildren<VolumePageView>(true);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            view.Bind(states, commands);
            states.Raise(BuildFakeVolumeState());
            yield return null;
            FindByName<Transform>(view.transform, "Header_f:12345:PlayVolumeComponent").GetComponent<Button>().onClick.Invoke();
            yield return null;

            Transform vector2Row = FindByName<Transform>(view.transform, "VField_vol:12345:comp:PlayVolumeComponent:param:vector2");
            TMP_InputField input = vector2Row.GetComponentInChildren<TMP_InputField>(true);
            Assert.IsNotNull(input);
            input.Select();
            input.ActivateInputField();
            yield return null;
            if (input.isFocused)
            {
                input.text = "9, 8";
                states.Raise(BuildFakeVolumeState());
                yield return null;
                Assert.AreEqual("9, 8", input.text);
            }
        }

        [UnityTest]
        public IEnumerator HeaderCountsAlignInOneColumnAndLongTitlesDoNotOverlap()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            panel.SetTab(3);
            yield return new WaitForSecondsRealtime(0.25f);

            VolumePageView view = instance.GetComponentInChildren<VolumePageView>(true);
            Assert.IsNotNull(view);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            view.Bind(states, commands);

            string[] normalHeaders =
            {
                "Header_v:201",
                "Header_f:201:F0",
                "Header_f:201:F1",
                "Header_f:201:F2",
                "Header_v:202",
                "Header_f:202:F0"
            };
            states.Raise(BuildAlignmentVolumeState(false, 0));
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            float maxMeasured;
            AssertHeadersAligned(view.transform, normalHeaders, out maxMeasured);
            bool sawEllipsis;
            AssertNormalHeaderColumnWidths(view.transform, normalHeaders, maxMeasured, out sawEllipsis);

            states.Raise(BuildAlignmentVolumeState(true, 24));
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            float longMeasured;
            AssertHeadersAligned(view.transform, normalHeaders, out longMeasured);
            AssertLongHeaderClampedAndEllipsized(view.transform, normalHeaders[4], normalHeaders, longMeasured);
        }

        private static void AssertHeadersAligned(Transform root, string[] headerNames, out float maxMeasuredTitle)
        {
            Assert.Greater(headerNames.Length, 1);
            maxMeasuredTitle = 0f;
            float? countLeft = null;
            float? titleWidth = null;
            for (int i = 0; i < headerNames.Length; i++)
            {
                Transform header = FindByName<Transform>(root, headerNames[i]);
                Assert.IsNotNull(header, "Header missing: " + headerNames[i]);
                RectTransform titleRect = FindByName<Transform>(header, "TitleText") as RectTransform;
                RectTransform countRect = FindByName<Transform>(header, "CountText") as RectTransform;
                Assert.IsNotNull(titleRect, "TitleRect missing: " + headerNames[i]);
                Assert.IsNotNull(countRect, "CountRect missing: " + headerNames[i]);
                TMP_Text titleText = titleRect.GetComponent<TMP_Text>();
                float measured = titleText.GetPreferredValues(titleText.text).x;
                if (measured > maxMeasuredTitle)
                    maxMeasuredTitle = measured;

                float titleLeft = LeftEdge(titleRect);
                float countLeftEdge = LeftEdge(countRect);
                Assert.LessOrEqual(titleLeft + titleRect.rect.width, countLeftEdge + 0.5f,
                    "Title must not overlap count: " + headerNames[i]);
                Assert.LessOrEqual(countLeftEdge + countRect.rect.width + 4f + 24f + 8f,
                    ((RectTransform)header).rect.width + 0.5f,
                    "Count column must stay inside header: " + headerNames[i]);

                if (!countLeft.HasValue)
                    countLeft = countLeftEdge;
                else
                    Assert.AreEqual(countLeft.Value, countLeftEdge, 0.5f, "Count column must align: " + headerNames[i]);

                if (!titleWidth.HasValue)
                    titleWidth = titleRect.rect.width;
                else
                    Assert.AreEqual(titleWidth.Value, titleRect.rect.width, 0.5f, "Title column width must match: " + headerNames[i]);
            }
        }

        private static void AssertNormalHeaderColumnWidths(Transform root, string[] headerNames, float maxMeasuredTitle, out bool sawEllipsis)
        {
            sawEllipsis = false;
            for (int i = 0; i < headerNames.Length; i++)
            {
                Transform header = FindByName<Transform>(root, headerNames[i]);
                Assert.IsNotNull(header);
                RectTransform titleRect = FindByName<Transform>(header, "TitleText") as RectTransform;
                Assert.IsNotNull(titleRect);
                Assert.GreaterOrEqual(titleRect.rect.width, maxMeasuredTitle - 0.5f,
                    "Title column must fit the longest title: " + headerNames[i]);
                Assert.LessOrEqual(titleRect.rect.width, maxMeasuredTitle + 3f,
                    "Title column should track the longest title rather than fill the row: " + headerNames[i]);
            }
            Transform longestHeader = FindByName<Transform>(root, "Header_v:201");
            Assert.IsNotNull(longestHeader);
            TMP_Text longestTitle = FindByName<TMP_Text>(longestHeader, "TitleText");
            Assert.IsFalse(longestTitle.enableWordWrapping, "Header title must stay on one line");
            Assert.AreEqual(TextOverflowModes.Ellipsis, longestTitle.overflowMode, "Header title must ellipsize");
        }

        private static void AssertLongHeaderClampedAndEllipsized(Transform root, string longHeaderName, string[] headerNames, float longMeasuredTitle)
        {
            Transform longHeader = FindByName<Transform>(root, longHeaderName);
            Assert.IsNotNull(longHeader);
            RectTransform longTitleRect = FindByName<Transform>(longHeader, "TitleText") as RectTransform;
            Assert.IsNotNull(longTitleRect);
            Assert.Less(longTitleRect.rect.width, longMeasuredTitle, "Overlong title must be clamped to the available width");
            TMP_Text longTitle = longTitleRect.GetComponent<TMP_Text>();
            Assert.IsFalse(longTitle.enableWordWrapping, "Overlong title must stay on one line");
            Assert.AreEqual(TextOverflowModes.Ellipsis, longTitle.overflowMode, "Overlong title must use ellipsis");
            for (int i = 0; i < headerNames.Length; i++)
            {
                Transform header = FindByName<Transform>(root, headerNames[i]);
                Assert.IsNotNull(header);
                RectTransform titleRect = FindByName<Transform>(header, "TitleText") as RectTransform;
                RectTransform countRect = FindByName<Transform>(header, "CountText") as RectTransform;
                Assert.IsNotNull(titleRect);
                Assert.IsNotNull(countRect);
                Assert.LessOrEqual(LeftEdge(titleRect) + titleRect.rect.width, LeftEdge(countRect) + 0.5f,
                    "Clamped title must not overlap count: " + headerNames[i]);
            }
        }

        private static float LeftEdge(RectTransform rect)
        {
            return rect.anchoredPosition.x;
        }

        private static DebugStateSnapshot BuildAlignmentVolumeState(bool extreme, int extraNameChars)
        {
            string secondName = "Scene Settings";
            if (extreme)
                secondName += new string('W', extraNameChars) + " Scene Settings Profile Overflow";
            var volume1 = MakeVolume(201, "Post Processing", "Post Processing Profile - Day",
                new[] { "Exposure", "Shadows, Midtones, Highlights", "Bloom" });
            var volume2 = MakeVolume(202, secondName, "Scene Settings Profile - Day",
                new[] { "Exposure" });
            return new DebugStateSnapshot
            {
                Busy = false,
                State = SchedulerState.Idle,
                Presets = Array.Empty<QualityPresetInfo>(),
                ActiveQualityIndex = -1,
                Pipeline = new PipelineSnapshot { AssetName = "None", IsHdrp = false, Groups = Array.Empty<RpFieldViewState>() },
                Volumes = new VolumeSnapshot { Volumes = new List<VolumeItemViewState> { volume1, volume2 } },
                Display = new DisplaySnapshot { QuickResolutions = Array.Empty<ResolutionValue>() }
            };
        }

        private static VolumeItemViewState MakeVolume(int id, string name, string profileName, string[] featureNames)
        {
            var features = new List<VolumeFeatureViewState>();
            for (int i = 0; i < featureNames.Length; i++)
            {
                string prefix = "vol:" + id + ":comp:F" + i + ":";
                features.Add(new VolumeFeatureViewState
                {
                    TypeName = "F" + i,
                    DisplayName = featureNames[i],
                    Active = true,
                    Modified = false,
                    Fields = new List<RpFieldViewState>
                    {
                        MakeBool(prefix + "active", "Active", true, false),
                        MakeNumber(prefix + "value", "Value", 1f, 0, 10, false)
                    }
                });
            }
            return new VolumeItemViewState
            {
                InstanceId = id,
                Name = name,
                HierarchyPath = name,
                GameObjectActive = true,
                Enabled = true,
                IsGlobal = true,
                Weight = 1f,
                Priority = 0f,
                BlendDistance = 0f,
                ProfileName = profileName,
                UsesRuntimeProfile = false,
                Modified = false,
                PropertyFields = new List<RpFieldViewState>(),
                Features = features
            };
        }

        [UnityTest]
        public IEnumerator VolumeTabScansSceneAndAppliesEditsThroughScheduler()
        {
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "PlayMode Volume Profile";
            _profiles.Add(profile);
            PlayVolumeComponent component = ScriptableObject.CreateInstance<PlayVolumeComponent>();
            component.name = "Play Volume Component";
            _components.Add(component);
            profile.components.Add(component);

            var volumeObject = new GameObject("PlayMode Volume Page Volume");
            volumeObject.SetActive(false);
            Volume volume = volumeObject.AddComponent<Volume>();
            volume.sharedProfile = profile;
            _instances.Add(volumeObject);

            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            yield return new WaitForSecondsRealtime(0.25f);
            Button volumeTab = FindByName<Button>(instance.transform, "TabButton3");
            volumeTab.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.4f);
            yield return null;

            VolumeTreeView tree = instance.GetComponentInChildren<VolumeTreeView>(true);
            Assert.GreaterOrEqual(tree.FieldViewCount, 5, "Volume tab must scan scene volumes and render rows.");
            TMP_Text summary = FindByName<TMP_Text>(instance.transform, "SummaryText");
            Assert.IsNotNull(summary);
            StringAssert.Contains("个 Volume", summary.text);

            IDebugConsole console = DebugConsoleBootstrap.Instance.Console;
            int volumeId = volume.GetInstanceID();
            string componentType = typeof(PlayVolumeComponent).FullName;
            string componentPrefix = "vol:" + volumeId + ":comp:" + componentType + ":param:";
            Transform featureHeader = FindByName<Transform>(tree.transform, "Header_f:" + volumeId + ":" + componentType);
            Assert.IsNotNull(featureHeader, "Scanned component header must be rendered");
            featureHeader.GetComponent<Button>().onClick.Invoke();
            yield return null;

            TMP_InputField vector2Input = FindVolumeInput(tree.transform, componentPrefix + "vector2");
            Assert.IsNotNull(vector2Input, "Scanned Vector2 row must be interactive");
            vector2Input.onEndEdit.Invoke("(1e-1, 2.5)");
            yield return null;
            yield return null;
            Assert.IsTrue(volume.HasInstantiatedProfile());
            PlayVolumeComponent runtime = (PlayVolumeComponent)volume.profile.components[0];
            Assert.AreEqual(0.1f, runtime.vector2.value.x, 0.0001f);
            Assert.AreEqual(2.5f, runtime.vector2.value.y, 0.0001f);
            Assert.IsTrue(runtime.vector2.overrideState);
            Assert.AreEqual(0.1f, component.vector2.value.x, 0.0001f);
            Assert.AreEqual(0.2f, component.vector2.value.y, 0.0001f);

            TMP_InputField vector3Input = FindVolumeInput(tree.transform, componentPrefix + "vector3");
            Assert.IsNotNull(vector3Input, "Scanned Vector3 row must be interactive");
            vector3Input.onEndEdit.Invoke("0.3, -4e-1, 0.5");
            yield return null;
            yield return null;
            runtime = (PlayVolumeComponent)volume.profile.components[0];
            Assert.AreEqual(new Vector3(0.3f, -0.4f, 0.5f), runtime.vector3.value);
            Assert.IsTrue(runtime.vector3.overrideState);
            Assert.AreEqual(new Vector3(0.3f, 0.4f, 0.5f), component.vector3.value);

            TMP_InputField vector4Input = FindVolumeInput(tree.transform, componentPrefix + "vector4");
            Assert.IsNotNull(vector4Input, "Scanned Vector4 row must be interactive");
            vector4Input.onEndEdit.Invoke("(0.6, 0.7, 0.8, 1.1)");
            yield return null;
            yield return null;
            runtime = (PlayVolumeComponent)volume.profile.components[0];
            Assert.AreEqual(new Vector4(0.6f, 0.7f, 0.8f, 1.1f), runtime.vector4.value);
            Assert.IsTrue(runtime.vector4.overrideState);
            Assert.AreEqual(new Vector4(0.6f, 0.7f, 0.8f, 0.9f), component.vector4.value);

            TMP_InputField colorInput = FindVolumeInput(tree.transform, componentPrefix + "color");
            Assert.IsNotNull(colorInput, "Scanned Color row must be interactive");
            colorInput.onEndEdit.Invoke("0.2, 0.4, 0.6, 1e-1");
            yield return null;
            yield return null;
            runtime = (PlayVolumeComponent)volume.profile.components[0];
            Assert.AreEqual(new Color(0.2f, 0.4f, 0.6f, 0.1f), runtime.color.value);
            Assert.IsTrue(runtime.color.overrideState);
            Assert.AreEqual(new Color(0.2f, 0.4f, 0.6f, 0.8f), component.color.value);
            Assert.AreSame(profile, volume.sharedProfile);

            console.Commands.Send(new DebugCommand(CommandKind.EditVolumeField, CommandPhase.Immediate, "vol:" + volumeId + ":prop:weight", 0.4f));
            yield return null;
            yield return null;
            Assert.AreEqual(0.4f, volume.weight, 0.0001f);

            string exposureKey = "vol:" + volumeId + ":comp:" + componentType + ":param:exposure";
            console.Commands.Send(new DebugCommand(CommandKind.EditVolumeField, CommandPhase.Immediate, exposureKey, 3f));
            yield return null;
            yield return null;
            Assert.IsTrue(volume.HasInstantiatedProfile());
            Assert.AreEqual(3f, ((PlayVolumeComponent)volume.profile.components[0]).exposure.value, 0.0001f);
            Assert.AreEqual(1f, component.exposure.value, 0.0001f);

            console.Commands.Send(new DebugCommand(CommandKind.RestoreVolumeEdits, CommandPhase.Immediate, "vol-restore", null));
            yield return null;
            yield return null;
            Assert.AreEqual(1f, volume.weight, 0.0001f);
            Assert.IsFalse(volume.HasInstantiatedProfile());
            Assert.AreSame(profile, volume.sharedProfile);
            Assert.AreEqual(new Vector2(0.1f, 0.2f), component.vector2.value);
            Assert.AreEqual(new Vector3(0.3f, 0.4f, 0.5f), component.vector3.value);
            Assert.AreEqual(new Vector4(0.6f, 0.7f, 0.8f, 0.9f), component.vector4.value);
            Assert.AreEqual(new Color(0.2f, 0.4f, 0.6f, 0.8f), component.color.value);
        }

        private static DebugStateSnapshot BuildFakeVolumeState(bool busy = false)
        {
            int id = 12345;
            var properties = new List<RpFieldViewState>
            {
                MakeBool("vol:" + id + ":prop:enabled", "Enabled", true, false),
                MakeNumber("vol:" + id + ":prop:weight", "Weight", 0.5f, 0, 1, true)
            };
            var fields = new List<RpFieldViewState>
            {
                MakeBool("vol:" + id + ":comp:PlayVolumeComponent:active", "Active", true, false),
                MakeNumber("vol:" + id + ":comp:PlayVolumeComponent:param:exposure", "Exposure", 1f, 0, 10, true, true),
                MakeVector("vol:" + id + ":comp:PlayVolumeComponent:param:vector2", "Vector2", RpValueKind.Vector2, new RpVectorValue(0f, 0f), true),
                MakeVector("vol:" + id + ":comp:PlayVolumeComponent:param:vector3", "Vector3", RpValueKind.Vector3, new RpVectorValue(0f, 0f, 0f), true),
                MakeVector("vol:" + id + ":comp:PlayVolumeComponent:param:vector4", "Vector4", RpValueKind.Vector4, new RpVectorValue(0f, 0f, 0f, 0f), true),
                MakeVector("vol:" + id + ":comp:PlayVolumeComponent:param:color", "Color", RpValueKind.Color, new RpVectorValue(0f, 0f, 0f, 0f), true),
                MakeEnum("vol:" + id + ":comp:PlayVolumeComponent:param:mode", "Mode", 0, new[] { "Low", "High" }, true),
                MakeBool("vol:" + id + ":comp:PlayVolumeComponent:param:enabled", "Enabled", false, true, true)
            };
            var feature = new VolumeFeatureViewState
            {
                TypeName = "PlayVolumeComponent",
                DisplayName = "Play Volume Component",
                Active = true,
                Modified = true,
                Fields = fields
            };
            var volume = new VolumeItemViewState
            {
                InstanceId = id,
                Name = "Fake Volume",
                HierarchyPath = "Fake Volume",
                GameObjectActive = true,
                Enabled = true,
                IsGlobal = true,
                Weight = 0.5f,
                Priority = 0f,
                BlendDistance = 0f,
                ProfileName = "Fake Profile",
                UsesRuntimeProfile = true,
                Modified = true,
                PropertyFields = properties,
                Features = new List<VolumeFeatureViewState> { feature }
            };
            return new DebugStateSnapshot
            {
                Busy = busy,
                State = busy ? SchedulerState.Rebuilding : SchedulerState.Idle,
                Presets = Array.Empty<QualityPresetInfo>(),
                ActiveQualityIndex = -1,
                Pipeline = new PipelineSnapshot { AssetName = "None", IsHdrp = false, Groups = Array.Empty<RpFieldViewState>() },
                Volumes = new VolumeSnapshot { Volumes = new List<VolumeItemViewState> { volume } },
                Display = new DisplaySnapshot { QuickResolutions = Array.Empty<ResolutionValue>() }
            };
        }

        private static RpFieldDescriptor VolumeDescriptor(string id, string label, RpValueKind kind, float min, float max, string[] enumNames = null)
        {
            return new RpFieldDescriptor
            {
                Id = id,
                GroupId = "Volume",
                Label = label,
                Kind = kind,
                Min = min,
                Max = max,
                Step = kind == RpValueKind.Float ? 0.01 : 1,
                EnumNames = enumNames,
                EditCommand = CommandKind.EditVolumeField,
                EditPhase = CommandPhase.Immediate,
                CommandKeyPrefix = string.Empty
            };
        }

        private static RpFieldViewState MakeBool(string id, string label, bool value, bool dirty, bool overrideFlag = false)
        {
            return new RpFieldViewState
            {
                Descriptor = VolumeDescriptor(id, label, RpValueKind.Bool, 0, 1),
                Value = value,
                IsDirty = dirty,
                Availability = RpFieldAvailability.Available,
                OverrideState = overrideFlag,
                ShowOverrideState = overrideFlag
            };
        }

        private static RpFieldViewState MakeNumber(string id, string label, float value, float min, float max, bool dirty, bool showOverride = false)
        {
            return new RpFieldViewState
            {
                Descriptor = VolumeDescriptor(id, label, RpValueKind.Float, min, max),
                Value = value,
                IsDirty = dirty,
                Availability = RpFieldAvailability.Available,
                OverrideState = showOverride,
                ShowOverrideState = showOverride
            };
        }

        private static RpFieldViewState MakeEnum(string id, string label, int value, string[] names, bool dirty)
        {
            return new RpFieldViewState
            {
                Descriptor = VolumeDescriptor(id, label, RpValueKind.Enum, 0, 0, names),
                Value = value,
                IsDirty = dirty,
                Availability = RpFieldAvailability.Available,
                OverrideState = true,
                ShowOverrideState = true
            };
        }

        private static RpFieldViewState MakeVector(string id, string label, RpValueKind kind, RpVectorValue value, bool dirty)
        {
            return new RpFieldViewState
            {
                Descriptor = VolumeDescriptor(id, label, kind, 0, 0),
                Value = value,
                IsDirty = dirty,
                Availability = RpFieldAvailability.Available,
                OverrideState = true,
                ShowOverrideState = true
            };
        }

        private static void AssertVectorRow(Transform root, RecordingCommandBus commands, string fieldName,
            RpValueKind kind, string componentLabels, string initial, string raw, string formatted, RpVectorValue expected)
        {
            string key = "vol:12345:comp:PlayVolumeComponent:param:" + fieldName;
            Transform row = FindByName<Transform>(root, "VField_" + key);
            Assert.IsNotNull(row, "Vector row must be rendered: " + fieldName);
            Assert.AreEqual(RpVectorValue.ComponentCount(kind), expected.Dimensions, fieldName + " dimensions");
            TMP_InputField input = row.GetComponentInChildren<TMP_InputField>(true);
            Assert.IsNotNull(input, "Vector row must expose an input: " + fieldName);
            Assert.AreEqual(TMP_InputField.ContentType.Standard, input.contentType, fieldName + " content type");
            Assert.AreEqual(128, input.characterLimit, fieldName + " character limit");
            TMP_Text label = FindByName<TMP_Text>(row, "LabelText");
            Assert.IsNotNull(label);
            StringAssert.Contains("(" + componentLabels + ")", label.text, fieldName + " component label");
            Assert.AreEqual(initial, input.text, fieldName + " initial format");

            int before = commands.Sent.Count;
            input.onEndEdit.Invoke(raw);
            Assert.AreEqual(before + 1, commands.Sent.Count, fieldName + " must submit once");
            DebugCommand command = commands.Sent[commands.Sent.Count - 1];
            Assert.AreEqual(CommandKind.EditVolumeField, command.Kind);
            Assert.AreEqual(CommandPhase.Immediate, command.Phase);
            Assert.AreEqual(key, command.Key);
            Assert.IsInstanceOf<RpVectorValue>(command.Payload);
            Assert.AreEqual(expected, (RpVectorValue)command.Payload);
            Assert.AreEqual(formatted, input.text, fieldName + " normalized format");

            int afterFirstSubmit = commands.Sent.Count;
            input.onSubmit.Invoke(raw);
            input.onEndEdit.Invoke(formatted);
            input.onSubmit.Invoke(formatted);
            Assert.AreEqual(afterFirstSubmit, commands.Sent.Count,
                fieldName + " repeated raw and normalized submit events must be deduplicated");
        }

        private static TMP_InputField FindVolumeInput(Transform root, string key)
        {
            Transform row = FindByName<Transform>(root, "VField_" + key);
            return row == null ? null : row.GetComponentInChildren<TMP_InputField>(true);
        }

        private GameObject InstantiatePrefab()
        {
#if UNITY_EDITOR
            GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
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

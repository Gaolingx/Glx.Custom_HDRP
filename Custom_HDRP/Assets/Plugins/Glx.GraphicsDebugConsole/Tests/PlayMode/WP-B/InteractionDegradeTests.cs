using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Catalog;
using Glx.GraphicsDebug.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_B
{
    public sealed class InteractionDegradeTests
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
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
        public IEnumerator NonHdrpPipelinePageIsReadOnlyAndQualitySwitchStillSendsCommand()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            PipelinePageView pipelinePage = instance.GetComponentInChildren<PipelinePageView>(true);
            Assert.IsNotNull(pipelinePage);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            pipelinePage.Bind(states, commands);

            RpBinding ssr = RpTunableCatalog.Find("features.supportSSR");
            Assert.IsNotNull(ssr);
            states.Raise(BuildState("BuiltIn Test Pipeline", false, new List<RpFieldViewState>
            {
                new RpFieldViewState
                {
                    Descriptor = ssr.Descriptor,
                    Value = null,
                    Availability = RpFieldAvailability.NotSupportedOnPipeline,
                    AvailabilityReason = "The active render pipeline is not HDRP."
                }
            }));
            yield return null;

            TMP_Text assetName = FindByName<TMP_Text>(instance.transform, "AssetNameText");
            TMP_Text assetMeta = FindByName<TMP_Text>(instance.transform, "AssetMetaText");
            TMP_Text coverageHint = FindByName<TMP_Text>(instance.transform, "CoverageHintText");
            Assert.IsNotNull(assetName);
            Assert.IsNotNull(assetMeta);
            Assert.IsNotNull(coverageHint);
            StringAssert.Contains("BuiltIn Test Pipeline", assetName.text);
            StringAssert.Contains("非 HDRP 管线", assetMeta.text);
            StringAssert.Contains("当前管线不是 HDRP", coverageHint.text);
            StringAssert.Contains("只读", coverageHint.text);

            Button apply = FindByName<Button>(instance.transform, "ApplyButton");
            Button restore = FindByName<Button>(instance.transform, "RestoreButton");
            Assert.IsNotNull(apply);
            Assert.IsNotNull(restore);
            Assert.IsFalse(apply.interactable);
            Assert.IsFalse(restore.interactable);

            Transform fieldRow = FindByName<Transform>(instance.transform, "Field_" + ssr.Descriptor.Id, true);
            Assert.IsNotNull(fieldRow, "Non-HDRP feature row should be rendered");
            Transform[] all = instance.GetComponentsInChildren<Transform>(true);
            int matchingRows = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].name == "Field_" + ssr.Descriptor.Id)
                    matchingRows++;
            }
            Assert.AreEqual(1, matchingRows, "Expected a single feature row; tree field count=" + pipelinePage.Tree.FieldViewCount);
            Assert.IsNotNull(pipelinePage.Tree, "Tree reference");
            Assert.IsTrue(pipelinePage.Tree.IsGroupExpanded("Features"), "Features group expanded");
            Assert.AreEqual("Features", ssr.Descriptor.GroupId);
            Assert.AreEqual("features.supportSSR", ssr.Descriptor.Id);
            Assert.AreEqual("Field_features.supportSSR", fieldRow.name);
            Button toggle = FindByName<Button>(fieldRow, "ToggleButton");
            TMP_Text reason = FindByName<TMP_Text>(fieldRow, "ReasonText");
            Assert.IsNotNull(toggle);
            Assert.IsNotNull(reason);
            InspectorBoolFieldView boolView = fieldRow.GetComponent<InspectorBoolFieldView>();
            Assert.IsNotNull(boolView, "Bool row component");
            Assert.IsTrue(boolView.gameObject.activeSelf, "Bool row activeSelf");
            Assert.AreEqual("features.supportSSR", boolView.FieldId, "Bool row FieldId after Bind");
            Assert.AreEqual("当前管线不是 HDRP", reason.text);
            Assert.IsFalse(toggle.interactable, "Non-HDRP toggle must be disabled");

            QualityPageView qualityPage = instance.GetComponentInChildren<QualityPageView>(true);
            Assert.IsNotNull(qualityPage);
            FakeStateSource qualityStates = new FakeStateSource();
            RecordingCommandBus qualityCommands = new RecordingCommandBus();
            qualityPage.Bind(qualityStates, qualityCommands);
            DebugStateSnapshot nonHdrpState = BuildState("BuiltIn Test Pipeline", false, new List<RpFieldViewState>());
            nonHdrpState.Presets = new[]
            {
                new QualityPresetInfo { Type = GraphicsType.Low, QualityIndex = 0, QualityName = "Low", RpAssetName = "BuiltIn", IsActive = true },
                new QualityPresetInfo { Type = GraphicsType.Medium, QualityIndex = 1, QualityName = "Medium", RpAssetName = "BuiltIn", IsActive = false }
            };
            nonHdrpState.ActiveQualityIndex = 0;
            qualityStates.Raise(nonHdrpState);
            yield return null;

            Transform presetList = FindByName<Transform>(instance.transform, "PresetList");
            Assert.IsNotNull(presetList);
            Transform secondRow = presetList.Find("PresetRow1");
            Assert.IsNotNull(secondRow, "Quality rows should still render when pipeline is not HDRP");
            Button rowButton = secondRow.GetComponent<Button>();
            Assert.IsNotNull(rowButton);
            rowButton.onClick.Invoke();
            bool foundSwitch = false;
            for (int i = 0; i < qualityCommands.Sent.Count; i++)
            {
                if (qualityCommands.Sent[i].Kind == CommandKind.SwitchQualityPreset && Convert.ToInt32(qualityCommands.Sent[i].Payload) == 1)
                    foundSwitch = true;
            }
            Assert.IsTrue(foundSwitch, "Quality switch command should still be emitted without HDRP.");
        }

        [UnityTest]
        public IEnumerator UncoveredFeatureShowsDisabledRowAndCoverageHint()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            PipelinePageView pipelinePage = instance.GetComponentInChildren<PipelinePageView>(true);
            Assert.IsNotNull(pipelinePage);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            pipelinePage.Bind(states, commands);

            RpBinding ssr = RpTunableCatalog.Find("features.supportSSR");
            Assert.IsNotNull(ssr);
            states.Raise(BuildState("HDRP Test", true, new List<RpFieldViewState>
            {
                new RpFieldViewState
                {
                    Descriptor = ssr.Descriptor,
                    Value = false,
                    PendingValue = null,
                    IsDirty = false,
                    Availability = RpFieldAvailability.DisabledByBuildCoverage,
                    AvailabilityReason = "Feature is not covered by the build."
                }
            }));
            yield return null;

            TMP_Text coverageHint = FindByName<TMP_Text>(instance.transform, "CoverageHintText");
            Assert.IsNotNull(coverageHint);
            StringAssert.Contains("项特性未声明", coverageHint.text);

            Button apply = FindByName<Button>(instance.transform, "ApplyButton");
            Button restore = FindByName<Button>(instance.transform, "RestoreButton");
            Assert.IsNotNull(apply);
            Assert.IsNotNull(restore);
            Assert.IsFalse(apply.interactable);
            Assert.IsTrue(restore.interactable);

            Transform fieldRow = FindByName<Transform>(instance.transform, "Field_" + ssr.Descriptor.Id, true);
            Assert.IsNotNull(fieldRow, "Uncovered feature row should be rendered");
            Button toggle = FindByName<Button>(fieldRow, "ToggleButton");
            TMP_Text reason = FindByName<TMP_Text>(fieldRow, "ReasonText");
            Assert.IsNotNull(toggle);
            Assert.IsNotNull(reason);
            StringAssert.Contains("构建覆盖未声明", reason.text);
            Assert.IsFalse(toggle.interactable, "Uncovered feature toggle must be disabled");
            Assert.AreEqual(0, commands.Sent.Count);
        }

        [UnityTest]
        public IEnumerator NonHdrpStringsSwitchWithLanguageToggle()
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

            PipelinePageView pipelinePage = instance.GetComponentInChildren<PipelinePageView>(true);
            Assert.IsNotNull(pipelinePage);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            pipelinePage.Bind(states, commands);
            states.Raise(BuildState("BuiltIn Test Pipeline", false, new List<RpFieldViewState>()));
            yield return null;

            TMP_Text coverageHint = FindByName<TMP_Text>(instance.transform, "CoverageHintText");
            StringAssert.Contains("当前管线不是 HDRP", coverageHint.text);
            DebugLocalization.SetLanguage(DebugUiLanguage.English);
            yield return null;
            StringAssert.Contains("not HDRP", coverageHint.text);
            StringAssert.Contains("read-only", coverageHint.text);

            TMP_Text pending = FindByName<TMP_Text>(instance.transform, "PendingLabel");
            Assert.IsNotNull(pending);
            StringAssert.Contains("No pending changes", pending.text);
            DebugLocalization.SetLanguage(DebugUiLanguage.Chinese);
            yield return null;
            StringAssert.Contains("无待应用修改", pending.text);
        }

        private static DebugStateSnapshot BuildState(string assetName, bool isHdrp, List<RpFieldViewState> groups)
        {
            return new DebugStateSnapshot
            {
                State = SchedulerState.Idle,
                Busy = false,
                BusyReason = string.Empty,
                Presets = new[]
                {
                    new QualityPresetInfo { Type = GraphicsType.Low, QualityIndex = 0, QualityName = "Low", RpAssetName = assetName, IsActive = true }
                },
                ActiveQualityIndex = 0,
                Display = new DisplaySnapshot
                {
                    TargetFrameRate = -1,
                    VSyncCount = 0,
                    Width = 1280,
                    Height = 720,
                    FullScreenMode = FullScreenModeValue.Windowed,
                    RefreshRate = 60,
                    QuickResolutions = Array.Empty<ResolutionValue>()
                },
                Pipeline = new PipelineSnapshot
                {
                    AssetName = assetName,
                    AssetId = isHdrp ? 101 : 0,
                    IsHdrp = isHdrp,
                    Groups = groups,
                    AnyDirty = false,
                    AnyRebuildPending = false
                },
                Perf = null,
                SysInfo = new SystemInfoSnapshot
                {
                    DeviceName = "Test",
                    OperatingSystem = "OS",
                    Processor = "CPU",
                    GraphicsDevice = "GPU",
                    GraphicsApi = "API",
                    Pipeline = assetName,
                    UnityVersion = "2022.3",
                    SystemMemoryMb = 1024,
                    GraphicsMemoryMb = 512
                },
                ExportStatus = string.Empty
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

        private static T FindByName<T>(Transform root, string name, bool includeInactive) where T : Component
        {
            return FindByName<T>(root, name);
        }
    }
}

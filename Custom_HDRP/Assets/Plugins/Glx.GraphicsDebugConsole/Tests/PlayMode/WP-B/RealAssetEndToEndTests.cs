using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.TestTools;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime;
using Glx.GraphicsDebug.Runtime.Bootstrap;
using Glx.GraphicsDebug.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_B
{
    public sealed class RealAssetEndToEndTests
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
        private const string IntFieldId = "lightLoop.maxDirectionalLightsOnScreen";
        private readonly List<GameObject> _instances = new List<GameObject>();
        private int _initialQuality;
        private HDRenderPipelineAsset _activeAsset;
        private RenderPipelineSettings _originalSettings;
        private bool _capturedSettings;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _initialQuality = QualitySettings.GetQualityLevel();
            _activeAsset = GraphicsSettings.currentRenderPipeline as HDRenderPipelineAsset;
            if (_activeAsset != null)
            {
                _originalSettings = _activeAsset.currentPlatformRenderPipelineSettings;
                _capturedSettings = true;
            }
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            for (int i = 0; i < _instances.Count; i++)
            {
                if (_instances[i] != null)
                    UnityEngine.Object.Destroy(_instances[i]);
            }
            _instances.Clear();
            yield return null;
            yield return null;

            if (QualitySettings.GetQualityLevel() != _initialQuality)
                QualitySettings.SetQualityLevel(_initialQuality, true);
            if (_capturedSettings && _activeAsset != null)
            {
                _activeAsset.currentPlatformRenderPipelineSettings = _originalSettings;
                _capturedSettings = false;
            }
            yield return null;
            yield return null;
            yield return new WaitForSecondsRealtime(0.2f);
        }

        [UnityTest]
        public IEnumerator QualitySwitchBetweenDistinctAssetsUpdatesQualityAndClearsBusy()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugConsoleBootstrap bootstrap = DebugConsoleBootstrap.Instance;
            Assert.IsNotNull(bootstrap);
            IDebugConsole console = bootstrap.Console;
            Assert.IsNotNull(console);

            IReadOnlyList<QualityPresetInfo> presets = console.States.Current.Presets;
            int initial = QualitySettings.GetQualityLevel();
            int target = -1;
            int initialAssetId = presets[initial].RpAssetInstanceId;
            for (int i = 0; i < presets.Count; i++)
            {
                if (presets[i].QualityIndex != initial && presets[i].RpAssetInstanceId != initialAssetId)
                {
                    target = presets[i].QualityIndex;
                    break;
                }
            }
            if (target < 0)
                Assert.Ignore("No quality preset binds a different render pipeline asset.");

            console.Commands.Send(new DebugCommand(CommandKind.SwitchQualityPreset, CommandPhase.Pipeline, "preset", target));
            yield return null;
            bool sawBusy = false;
            bool reached = false;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 6f)
            {
                DebugStateSnapshot state = console.States.Current;
                if (state != null && state.Busy)
                    sawBusy = true;
                if (QualitySettings.GetQualityLevel() == target && state != null && state.State == SchedulerState.Idle && !state.Busy)
                {
                    reached = true;
                    break;
                }
                yield return null;
            }
            Assert.IsTrue(reached, "Quality switch did not settle to Idle.");
            Assert.AreEqual(target, QualitySettings.GetQualityLevel());
            DebugStateSnapshot switched = console.States.Current;
            Assert.AreEqual(target, switched.ActiveQualityIndex);
            for (int i = 0; i < switched.Presets.Count; i++)
            {
                Assert.AreEqual(switched.Presets[i].QualityIndex == target, switched.Presets[i].IsActive);
            }
            if (initialAssetId != presets[target].RpAssetInstanceId)
                Assert.IsTrue(sawBusy, "Busy state was expected while switching to a different pipeline asset.");

            console.Commands.Send(new DebugCommand(CommandKind.SwitchQualityPreset, CommandPhase.Pipeline, "preset", initial));
            yield return null;
            bool restored = false;
            start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 6f)
            {
                DebugStateSnapshot state = console.States.Current;
                if (QualitySettings.GetQualityLevel() == initial && state != null && state.State == SchedulerState.Idle && !state.Busy)
                {
                    restored = true;
                    break;
                }
                yield return null;
            }
            Assert.IsTrue(restored, "Quality switch back did not settle to Idle.");
            Assert.AreEqual(initial, QualitySettings.GetQualityLevel());
        }

        [UnityTest]
        public IEnumerator RpDraftApplyTriggersRebuildAndRestoreOriginalReturnsBaseline()
        {
            if (_activeAsset == null)
                Assert.Ignore("An HDRP asset must be active for the RP apply test.");
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugConsoleBootstrap bootstrap = DebugConsoleBootstrap.Instance;
            Assert.IsNotNull(bootstrap);
            IDebugConsole console = bootstrap.Console;
            DebugStateSnapshot initial = console.States.Current;
            RpFieldViewState field = FindField(initial, IntFieldId);
            Assert.IsNotNull(field);
            int original = Convert.ToInt32(field.Value);
            int target = original == 0 ? 1 : original - 1;
            Assert.AreNotEqual(original, target);
            int assetId = initial.Pipeline.AssetId;

            console.Commands.Send(new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:" + IntFieldId, target));
            yield return null;
            yield return null;
            DebugStateSnapshot drafted = console.States.Current;
            Assert.IsTrue(drafted.Pipeline.AnyDirty, "Draft edit should mark pipeline dirty.");
            Assert.IsTrue(FindField(drafted, IntFieldId).IsDirty);
            Assert.AreEqual(target, Convert.ToInt32(FindField(drafted, IntFieldId).PendingValue));

            console.Commands.Send(new DebugCommand(CommandKind.ApplyRpEdits, CommandPhase.Pipeline, "rp-apply", null));
            yield return null;
            bool sawBusy = false;
            bool applied = false;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 8f)
            {
                DebugStateSnapshot state = console.States.Current;
                if (state != null && state.Busy)
                    sawBusy = true;
                RpFieldViewState current = state != null ? FindField(state, IntFieldId) : null;
                if (state != null && state.State == SchedulerState.Idle && !state.Busy && current != null && !current.IsDirty && Convert.ToInt32(current.Value) == target)
                {
                    applied = true;
                    break;
                }
                yield return null;
            }
            Assert.IsTrue(applied, "RP draft apply did not settle with the target value.");
            Assert.IsTrue(sawBusy, "Busy state was expected during RP apply/rebuild.");
            Assert.AreEqual(target, Convert.ToInt32(FindField(console.States.Current, IntFieldId).Value));

            console.Commands.Send(new DebugCommand(CommandKind.RestoreRpOriginal, CommandPhase.Pipeline, "rp-restore", assetId));
            yield return null;
            bool restored = false;
            start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 8f)
            {
                DebugStateSnapshot state = console.States.Current;
                RpFieldViewState current = state != null ? FindField(state, IntFieldId) : null;
                if (state != null && state.State == SchedulerState.Idle && !state.Busy && current != null && Convert.ToInt32(current.Value) == original)
                {
                    restored = true;
                    break;
                }
                yield return null;
            }
            Assert.IsTrue(restored, "Restore original did not return to the session baseline value.");
            Assert.AreEqual(original, Convert.ToInt32(FindField(console.States.Current, IntFieldId).Value));
        }

        private static RpFieldViewState FindField(DebugStateSnapshot state, string fieldId)
        {
            if (state == null || state.Pipeline == null || state.Pipeline.Groups == null)
                return null;
            for (int i = 0; i < state.Pipeline.Groups.Count; i++)
            {
                RpFieldViewState field = state.Pipeline.Groups[i];
                if (field != null && field.Descriptor != null && field.Descriptor.Id == fieldId)
                    return field;
            }
            return null;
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

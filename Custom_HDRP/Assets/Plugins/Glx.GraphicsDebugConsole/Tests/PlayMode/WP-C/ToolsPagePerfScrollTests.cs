using System;
using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Backends;
using Glx.GraphicsDebug.Runtime.Bootstrap;
using Glx.GraphicsDebug.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_C
{
    public sealed class ToolsPagePerfScrollTests
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
        private readonly List<GameObject> _instances = new List<GameObject>();
        private bool _originalLodCrossFade;
        private int _originalMipmapLimit;
        private DebugUI.Panel _tempMaterialPanel;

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
        public System.Collections.IEnumerator SetUp()
        {
            _originalLodCrossFade = QualitySettings.enableLODCrossFade;
            _originalMipmapLimit = QualitySettings.globalTextureMipmapLimit;
            yield return null;
        }

        [UnityTearDown]
        public System.Collections.IEnumerator TearDown()
        {
            for (int i = 0; i < _instances.Count; i++)
            {
                if (_instances[i] != null)
                    UnityEngine.Object.Destroy(_instances[i]);
            }
            _instances.Clear();
            yield return null;
            yield return null;
            if (_tempMaterialPanel != null)
            {
                DebugManager.instance.RemovePanel(_tempMaterialPanel);
                _tempMaterialPanel = null;
            }
            QualitySettings.enableLODCrossFade = _originalLodCrossFade;
            QualitySettings.globalTextureMipmapLimit = _originalMipmapLimit;
        }

        [UnityTest]
        public System.Collections.IEnumerator PerfTextShowsResolutionMemoryShadowAndLoads()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            panel.SetTab(4);
            yield return new WaitForSecondsRealtime(0.25f);

            ToolsPageView page = instance.GetComponentInChildren<ToolsPageView>(true);
            Assert.IsNotNull(page);
            FakeStateSource states = new FakeStateSource();
            page.Bind(states, new RecordingCommandBus());
            states.Raise(BuildState(new PerfSnapshot
            {
                Fps = 60f,
                FrameMs = 16.7f,
                MainThreadMs = 8.2f,
                RenderThreadMs = 3.4f,
                DrawCalls = 100,
                Batches = 90,
                SavedByBatching = 7,
                SetPassCalls = 12,
                Triangles = 5000,
                Vertices = 7000,
                ShadowCasters = 42,
                VisibleSkinnedMeshes = 4,
                AnimationsPlaying = 2,
                AnimatorsPlaying = 1,
                ParticleCount = 120,
                ParticleEmitterCount = 3,
                ScreenWidth = 2560,
                ScreenHeight = 1440,
                RenderWidth = 1920,
                RenderHeight = 1080,
                UsedMemoryBytes = 1024L * 1024L * 1024L,
                ReservedMemoryBytes = 1536L * 1024L * 1024L,
                CpuLoadPercent = 12.5f,
                GpuLoadPercent = 48f
            }));
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            TMP_Text perfText = FindByName<TMP_Text>(page.transform, "PerfText");
            Assert.IsNotNull(perfText);
            StringAssert.Contains("Main Thread: 8.2 ms · Render Thread: 3.4 ms", perfText.text);
            StringAssert.Contains("Saved by Batching: 7", perfText.text);
            StringAssert.Contains("Shadow Casters: 42", perfText.text);
            StringAssert.Contains("Skinned Meshes: 4", perfText.text);
            StringAssert.Contains("Animations: 2", perfText.text);
            StringAssert.Contains("Animators: 1", perfText.text);
            StringAssert.Contains("Particles: 120", perfText.text);
            StringAssert.Contains("Emitters: 3", perfText.text);
            StringAssert.Contains("Screen: 2560x1440", perfText.text);
            StringAssert.Contains("Render: 1920x1080 (75%)", perfText.text);
            StringAssert.Contains("Used Mem: 1.00 GB", perfText.text);
            StringAssert.Contains("Reserved Mem: 1.50 GB", perfText.text);
            StringAssert.Contains("CPU: 12.5%", perfText.text);
            StringAssert.Contains("GPU: 48.0%", perfText.text);
            RectTransform perfSection = perfText.transform.parent as RectTransform;
            Assert.IsNotNull(perfSection, "PerfSection missing");
            Assert.GreaterOrEqual(perfSection.rect.height, perfText.rectTransform.rect.height + 60f,
                "PerfSection must grow to fit the multi-line perf text instead of clipping it");
        }

        [UnityTest]
        public System.Collections.IEnumerator SystemInfoSectionDragScrollsOverflowText()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            panel.SetTab(4);
            yield return new WaitForSecondsRealtime(0.25f);

            ToolsPageView page = instance.GetComponentInChildren<ToolsPageView>(true);
            Assert.IsNotNull(page);
            FakeStateSource states = new FakeStateSource();
            page.Bind(states, new RecordingCommandBus());
            DebugStateSnapshot state = BuildState(UnavailablePerf());
            state.SysInfo.DeviceName = new string('W', 220);
            state.SysInfo.OperatingSystem = new string('O', 180);
            state.SysInfo.Processor = new string('C', 140);
            states.Raise(state);
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            GraphicRaycaster raycaster = instance.GetComponent<GraphicRaycaster>();
            ScrollRect scroll = FindByName<ScrollRect>(instance.transform, "SysInfoScroll");
            Assert.IsNotNull(scroll, "SysInfoScroll missing");
            Assert.IsNotNull(raycaster);
            Assert.IsNotNull(scroll.viewport);
            Assert.IsNotNull(scroll.content);

            RectTransform content = scroll.content;
            RectTransform viewport = scroll.viewport;
            Debug.Log("[SysInfoScrollProbe] content=" + content.rect.height + " viewport=" + viewport.rect.height);
            Assert.Greater(content.rect.height, viewport.rect.height, "System info content must overflow its scroll viewport");

            Vector2 point = ScreenPointOf(viewport);
            GameObject top = RaycastAt(raycaster, point);
            GameObject scrollHandler = ExecuteEvents.GetEventHandler<IScrollHandler>(top);
            GameObject dragHandler = ExecuteEvents.GetEventHandler<IDragHandler>(top);
            Debug.Log("[SysInfoScrollProbe] top=" + PathOf(top) + " scroll=" + PathOf(scrollHandler) + " drag=" + PathOf(dragHandler));
            Assert.AreEqual(scroll.gameObject, scrollHandler, "System info raycast must reach SysInfoScroll ScrollRect; top=" + PathOf(top));
            Assert.AreEqual(scroll.gameObject, dragHandler, "System info drag must reach SysInfoScroll ScrollRect; top=" + PathOf(top));

            Vector2 beforeDrag = content.anchoredPosition;
            PointerEventData drag = new PointerEventData(EventSystem.current)
            {
                position = point,
                pressPosition = point,
                button = PointerEventData.InputButton.Left,
                pointerDrag = dragHandler
            };
            ExecuteEvents.Execute(dragHandler, drag, ExecuteEvents.beginDragHandler);
            drag.position = point + new Vector2(0f, 80f);
            ExecuteEvents.Execute(dragHandler, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(dragHandler, drag, ExecuteEvents.endDragHandler);
            Canvas.ForceUpdateCanvases();
            yield return null;
            Debug.Log("[SysInfoScrollProbe] drag before=" + beforeDrag + " after=" + content.anchoredPosition);
            Assert.AreNotEqual(beforeDrag.y, content.anchoredPosition.y, "Dragging system info must scroll SysInfoScroll");
        }

        [UnityTest]
        public System.Collections.IEnumerator ToolsPageLodTogglesSendCommandsAndReflectState()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            panel.SetTab(4);
            yield return new WaitForSecondsRealtime(0.25f);

            ToolsPageView page = instance.GetComponentInChildren<ToolsPageView>(true);
            Assert.IsNotNull(page);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            page.Bind(states, commands);
            DebugStateSnapshot state = BuildState(UnavailablePerf());
            state.RenderOptions = new RenderOptionsSnapshot
            {
                GlobalMaterialMipBiasOverride = false,
                LodCrossFade = false,
                TextureMipmapLimit = 1
            };
            states.Raise(state);
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Button lodBiasButton = FindByName<Button>(page.transform, "LodBiasToggleButton");
            Button lodCrossFadeButton = FindByName<Button>(page.transform, "LodCrossFadeToggleButton");
            TMP_Dropdown mipLevelLimitDropdown = FindByName<TMP_Dropdown>(page.transform, "MipLevelLimitRowDropdown");
            Assert.IsNotNull(lodBiasButton, "LodBiasToggleButton missing");
            Assert.IsNotNull(lodCrossFadeButton, "LodCrossFadeToggleButton missing");
            Assert.IsNotNull(mipLevelLimitDropdown, "MipLevelLimitRowDropdown missing");
            TMP_Text lodBiasLabel = lodBiasButton.GetComponentInChildren<TMP_Text>(true);
            TMP_Text lodCrossFadeLabel = lodCrossFadeButton.GetComponentInChildren<TMP_Text>(true);
            Assert.AreEqual("LOD Bias: 关", lodBiasLabel.text);
            Assert.AreEqual("LOD Crossfade: 关", lodCrossFadeLabel.text);
            Assert.AreEqual(RenderOptionsSnapshot.MaxTextureMipmapLimit + 1, mipLevelLimitDropdown.options.Count);
            Assert.AreEqual(1, mipLevelLimitDropdown.value);
            Assert.AreEqual("1 (1/2)", mipLevelLimitDropdown.options[1].text);

            lodBiasButton.onClick.Invoke();
            lodCrossFadeButton.onClick.Invoke();
            mipLevelLimitDropdown.value = 3;
            Assert.AreEqual(3, commands.Sent.Count);
            Assert.AreEqual(CommandKind.SetGlobalMaterialMipBiasOverride, commands.Sent[0].Kind);
            Assert.AreEqual(CommandPhase.Immediate, commands.Sent[0].Phase);
            Assert.AreEqual("mipbias", commands.Sent[0].Key);
            Assert.AreEqual(true, commands.Sent[0].Payload);
            Assert.AreEqual(CommandKind.SetLodCrossFade, commands.Sent[1].Kind);
            Assert.AreEqual(CommandPhase.Immediate, commands.Sent[1].Phase);
            Assert.AreEqual("crossfade", commands.Sent[1].Key);
            Assert.AreEqual(true, commands.Sent[1].Payload);
            Assert.AreEqual(CommandKind.SetTextureMipmapLimit, commands.Sent[2].Kind);
            Assert.AreEqual(CommandPhase.Immediate, commands.Sent[2].Phase);
            Assert.AreEqual("miplimit", commands.Sent[2].Key);
            Assert.AreEqual(3, commands.Sent[2].Payload);
            Assert.AreEqual("LOD Bias: 开", lodBiasLabel.text);
            Assert.AreEqual("LOD Crossfade: 开", lodCrossFadeLabel.text);

            DebugStateSnapshot refreshed = BuildState(UnavailablePerf());
            refreshed.RenderOptions = new RenderOptionsSnapshot
            {
                GlobalMaterialMipBiasOverride = false,
                LodCrossFade = true,
                TextureMipmapLimit = 2
            };
            states.Raise(refreshed);
            yield return null;
            Assert.AreEqual("LOD Bias: 关", lodBiasLabel.text);
            Assert.AreEqual("LOD Crossfade: 开", lodCrossFadeLabel.text);
            Assert.AreEqual(2, mipLevelLimitDropdown.value);
        }

        [UnityTest]
        public System.Collections.IEnumerator LodCrossFadeToggleAppliesQualitySettingAndPublishesState()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugConsoleBootstrap bootstrap = DebugConsoleBootstrap.Instance;
            Assert.IsNotNull(bootstrap);
            IDebugConsole console = bootstrap.Console;
            Assert.IsNotNull(console);

            bool target = !_originalLodCrossFade;
            console.Commands.Send(new DebugCommand(CommandKind.SetLodCrossFade, CommandPhase.Immediate, "crossfade", target));
            yield return null;
            yield return null;
            Assert.AreEqual(target, QualitySettings.enableLODCrossFade);
            DebugStateSnapshot state = console.States.Current;
            Assert.IsNotNull(state);
            Assert.IsNotNull(state.RenderOptions);
            Assert.AreEqual(target, state.RenderOptions.LodCrossFade);

            console.Commands.Send(new DebugCommand(CommandKind.SetLodCrossFade, CommandPhase.Immediate, "crossfade", _originalLodCrossFade));
            yield return null;
            yield return null;
            Assert.AreEqual(_originalLodCrossFade, QualitySettings.enableLODCrossFade);
            state = console.States.Current;
            Assert.AreEqual(_originalLodCrossFade, state.RenderOptions.LodCrossFade);
        }

        [UnityTest]
        public System.Collections.IEnumerator TextureMipmapLimitAppliesQualitySettingAndPublishesState()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugConsoleBootstrap bootstrap = DebugConsoleBootstrap.Instance;
            Assert.IsNotNull(bootstrap);
            IDebugConsole console = bootstrap.Console;
            Assert.IsNotNull(console);

            int target = _originalMipmapLimit == 2 ? 3 : 2;
            console.Commands.Send(new DebugCommand(CommandKind.SetTextureMipmapLimit, CommandPhase.Immediate, "miplimit", target));
            yield return null;
            yield return null;
            Assert.AreEqual(target, QualitySettings.globalTextureMipmapLimit);
            DebugStateSnapshot state = console.States.Current;
            Assert.IsNotNull(state);
            Assert.IsNotNull(state.RenderOptions);
            Assert.AreEqual(target, state.RenderOptions.TextureMipmapLimit);

            console.Commands.Send(new DebugCommand(CommandKind.SetTextureMipmapLimit, CommandPhase.Immediate, "miplimit", _originalMipmapLimit));
            yield return null;
            yield return null;
            Assert.AreEqual(_originalMipmapLimit, QualitySettings.globalTextureMipmapLimit);
            state = console.States.Current;
            Assert.AreEqual(_originalMipmapLimit, state.RenderOptions.TextureMipmapLimit);
        }

        [UnityTest]
        public System.Collections.IEnumerator GlobalMipBiasToggleUpdatesMaterialPanelWidgetAndPublishesState()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugConsoleBootstrap bootstrap = DebugConsoleBootstrap.Instance;
            Assert.IsNotNull(bootstrap);
            IDebugConsole console = bootstrap.Console;
            Assert.IsNotNull(console);

            DebugUI.BoolField toggle = FindMaterialWidget<DebugUI.BoolField>(RenderDebugBackend.MipBiasOverrideDisplayName);
            if (toggle == null)
            {
                DebugUI.Panel panel = DebugManager.instance.GetPanel(RenderDebugBackend.MaterialPanelName, true);
                bool overrideValue = false;
                float biasValue = 0f;
                DebugUI.BoolField boolField = new DebugUI.BoolField
                {
                    displayName = RenderDebugBackend.MipBiasOverrideDisplayName,
                    getter = () => overrideValue,
                    setter = value => overrideValue = value
                };
                DebugUI.FloatField floatField = new DebugUI.FloatField
                {
                    displayName = RenderDebugBackend.MipBiasValueDisplayName,
                    getter = () => biasValue,
                    setter = value => biasValue = value
                };
                panel.children.Add(new DebugUI.Container { children = { boolField, floatField } });
                _tempMaterialPanel = panel;
                toggle = boolField;
            }
            DebugUI.FloatField valueField = FindMaterialWidget<DebugUI.FloatField>(RenderDebugBackend.MipBiasValueDisplayName);
            bool originalToggle = toggle.GetValue();
            float originalValue = valueField != null ? valueField.GetValue() : 0f;

            console.Commands.Send(new DebugCommand(CommandKind.SetGlobalMaterialMipBiasOverride, CommandPhase.Immediate, "mipbias", true));
            yield return null;
            yield return null;
            Assert.IsTrue(toggle.GetValue());
            if (valueField != null)
            {
                float expectedBias = Mathf.Approximately(originalValue, 0f) ? RenderDebugBackend.DefaultMipBias : originalValue;
                Assert.AreEqual(expectedBias, valueField.GetValue(), 0.0001f);
            }
            DebugStateSnapshot state = console.States.Current;
            Assert.IsNotNull(state);
            Assert.IsNotNull(state.RenderOptions);
            Assert.IsTrue(state.RenderOptions.GlobalMaterialMipBiasOverride);

            toggle.SetValue(originalToggle);
            if (valueField != null)
                valueField.SetValue(originalValue);
        }

        private static T FindMaterialWidget<T>(string displayName) where T : DebugUI.Widget
        {
            var panels = DebugManager.instance.panels;
            for (int i = 0; i < panels.Count; i++)
            {
                DebugUI.Panel panel = panels[i];
                if (panel == null || panel.displayName != RenderDebugBackend.MaterialPanelName)
                    continue;
                return FindWidget<T>(panel, displayName);
            }
            return null;
        }

        private static T FindWidget<T>(DebugUI.IContainer container, string displayName) where T : DebugUI.Widget
        {
            if (container == null || container.children == null)
                return null;
            for (int i = 0; i < container.children.Count; i++)
            {
                DebugUI.Widget child = container.children[i];
                if (child == null)
                    continue;
                if (child is T match && child.displayName == displayName)
                    return match;
                if (child is DebugUI.IContainer nested)
                {
                    T found = FindWidget<T>(nested, displayName);
                    if (found != null)
                        return found;
                }
            }
            return null;
        }

        private static PerfSnapshot UnavailablePerf()
        {
            return new PerfSnapshot
            {
                Fps = float.NaN,
                FrameMs = float.NaN,
                MainThreadMs = float.NaN,
                RenderThreadMs = float.NaN,
                DrawCalls = -1,
                Batches = -1,
                SavedByBatching = -1,
                SetPassCalls = -1,
                Triangles = -1,
                Vertices = -1,
                ShadowCasters = -1,
                VisibleSkinnedMeshes = -1,
                AnimationsPlaying = -1,
                AnimatorsPlaying = -1,
                ParticleCount = -1,
                ParticleEmitterCount = -1,
                ScreenWidth = -1,
                ScreenHeight = -1,
                RenderWidth = -1,
                RenderHeight = -1,
                UsedMemoryBytes = -1,
                ReservedMemoryBytes = -1,
                CpuLoadPercent = float.NaN,
                GpuLoadPercent = float.NaN
            };
        }

        private static DebugStateSnapshot BuildState(PerfSnapshot perf)
        {
            return new DebugStateSnapshot
            {
                State = SchedulerState.Idle,
                Perf = perf,
                SysInfo = new SystemInfoSnapshot
                {
                    DeviceName = "Dev",
                    OperatingSystem = "OS",
                    Processor = "CPU",
                    GraphicsDevice = "GPU",
                    GraphicsApi = "DX12",
                    Pipeline = "HDRP",
                    UnityVersion = "2022.3",
                    SystemMemoryMb = 8192,
                    GraphicsMemoryMb = 4096
                },
                ExportStatus = string.Empty
            };
        }

        private static GameObject RaycastAt(GraphicRaycaster raycaster, Vector2 screenPoint)
        {
            PointerEventData data = new PointerEventData(EventSystem.current)
            {
                position = screenPoint,
                button = PointerEventData.InputButton.Left
            };
            List<RaycastResult> results = new List<RaycastResult>();
            raycaster.Raycast(data, results);
            if (results.Count == 0)
                Assert.Fail("Raycast returned no hits at " + screenPoint);
            return results[0].gameObject;
        }

        private static Vector2 ScreenPointOf(Transform target)
        {
            RectTransform rect = target as RectTransform;
            Assert.IsNotNull(rect, "Raycast target missing RectTransform");
            return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        }

        private static string PathOf(GameObject target)
        {
            if (target == null)
                return "<null>";
            string path = target.name;
            Transform parent = target.transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }
            return path;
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
            T[] found = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i].name == name)
                    return found[i];
            }
            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;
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
            StringAssert.Contains("Main Thread: 8.2 ms", perfText.text);
            StringAssert.Contains("Render Thread: 3.4 ms", perfText.text);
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

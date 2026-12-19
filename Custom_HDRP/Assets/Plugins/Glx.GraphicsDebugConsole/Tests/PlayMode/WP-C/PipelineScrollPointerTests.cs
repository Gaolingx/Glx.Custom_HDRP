using System;
using System.Collections.Generic;
using NUnit.Framework;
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
    public sealed class PipelineScrollPointerTests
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
        public System.Collections.IEnumerator FieldRowPointerReachesFieldScrollRect()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            panel.SetTab(2);
            yield return new WaitForSecondsRealtime(0.25f);

            PipelinePageView page = instance.GetComponentInChildren<PipelinePageView>(true);
            Assert.IsNotNull(page);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            page.Bind(states, commands);
            states.Raise(BuildPipelineState(BuildFields(24)));
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            GraphicRaycaster raycaster = instance.GetComponent<GraphicRaycaster>();
            ScrollRect scroll = FindByName<ScrollRect>(page.transform, "FieldScroll");
            Assert.IsNotNull(scroll);
            Assert.IsNotNull(raycaster);

            Transform row = FindChildByName(instance.transform, "Field_features.supportSSR", true);
            Assert.IsNotNull(row, "supportSSR row missing");
            Transform label = FindChildByName(row, "Label", true);
            Assert.IsNotNull(label);

            Vector2 labelScreen = ScreenPointOf(label);
            GameObject labelTop = RaycastAt(raycaster, labelScreen);
            GameObject labelScrollHandler = ExecuteEvents.GetEventHandler<IScrollHandler>(labelTop);
            GameObject labelDragHandler = ExecuteEvents.GetEventHandler<IDragHandler>(labelTop);
            Debug.Log("[ScrollPointerProbe] labelTop=" + PathOf(labelTop) +
                      " scrollHandler=" + PathOf(labelScrollHandler) +
                      " dragHandler=" + PathOf(labelDragHandler) +
                      " scrollGo=" + PathOf(scroll.gameObject));

            Transform header = FindChildByName(instance.transform, "Group_Features", true);
            Assert.IsNotNull(header, "Features group header missing");
            GameObject headerTop = RaycastAt(raycaster, ScreenPointOf(header));
            GameObject headerScrollHandler = ExecuteEvents.GetEventHandler<IScrollHandler>(headerTop);
            Debug.Log("[ScrollPointerProbe] headerTop=" + PathOf(headerTop) +
                      " scrollHandler=" + PathOf(headerScrollHandler));

            Assert.AreEqual(scroll.gameObject, headerScrollHandler, "Header raycast should bubble to FieldScroll ScrollRect");
            Assert.AreEqual(scroll.gameObject, labelScrollHandler,
                "Field row label raycast must reach FieldScroll ScrollRect; top hit=" + PathOf(labelTop));
            Assert.AreEqual(scroll.gameObject, labelDragHandler,
                "Field row drag must reach FieldScroll ScrollRect; top hit=" + PathOf(labelTop));

            RectTransform content = scroll.content;
            RectTransform viewport = scroll.viewport;
            Assert.Greater(content.rect.height, viewport.rect.height, "Content must overflow the viewport for scroll assertions");

            Vector2 beforeWheel = content.anchoredPosition;
            PointerEventData wheel = new PointerEventData(EventSystem.current)
            {
                position = labelScreen,
                scrollDelta = new Vector2(0f, -120f)
            };
            ExecuteEvents.Execute(labelScrollHandler, wheel, ExecuteEvents.scrollHandler);
            Canvas.ForceUpdateCanvases();
            yield return null;
            Debug.Log("[ScrollPointerProbe] wheel before=" + beforeWheel + " after=" + content.anchoredPosition);
            Assert.AreNotEqual(beforeWheel.y, content.anchoredPosition.y, "Wheel over field row must scroll FieldScroll");

            scroll.verticalNormalizedPosition = 1f;
            Canvas.ForceUpdateCanvases();
            yield return null;
            Vector2 beforeDrag = content.anchoredPosition;
            PointerEventData drag = new PointerEventData(EventSystem.current)
            {
                position = labelScreen,
                pressPosition = labelScreen,
                button = PointerEventData.InputButton.Left,
                pointerDrag = labelDragHandler
            };
            ExecuteEvents.Execute(labelDragHandler, drag, ExecuteEvents.beginDragHandler);
            drag.position = labelScreen + new Vector2(0f, 80f);
            ExecuteEvents.Execute(labelDragHandler, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(labelDragHandler, drag, ExecuteEvents.endDragHandler);
            Canvas.ForceUpdateCanvases();
            yield return null;
            Debug.Log("[ScrollPointerProbe] drag before=" + beforeDrag + " after=" + content.anchoredPosition);
            Assert.AreNotEqual(beforeDrag.y, content.anchoredPosition.y, "Drag over field row must scroll FieldScroll");

            scroll.verticalNormalizedPosition = 1f;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Transform toggle = FindChildByName(row, "ToggleButton", true);
            Assert.IsNotNull(toggle, "Toggle button missing");
            GameObject toggleTop = RaycastAt(raycaster, ScreenPointOf(toggle));
            GameObject toggleClickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(toggleTop);
            Assert.IsNotNull(toggleClickHandler, "Toggle raycast must hit a click handler; top=" + PathOf(toggleTop));
            ExecuteEvents.Execute(toggleClickHandler, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            Assert.Greater(commands.Sent.Count, 0, "Toggle raycast click must emit a command");
            DebugCommand last = commands.Sent[commands.Sent.Count - 1];
            Assert.AreEqual(CommandKind.EditRpField, last.Kind);
            Assert.AreEqual("rp:features.supportSSR", last.Key);
        }

        private static List<RpFieldViewState> BuildFields(int count)
        {
            List<RpFieldViewState> fields = new List<RpFieldViewState>();
            for (int i = 0; i < count; i++)
            {
                fields.Add(new RpFieldViewState
                {
                    Descriptor = new RpFieldDescriptor
                    {
                        Id = i == 0 ? "features.supportSSR" : "features.test" + i,
                        GroupId = "Features",
                        Label = i == 0 ? "Support SSR" : "Test Feature " + i,
                        Kind = RpValueKind.Bool,
                        Editable = true
                    },
                    Value = true,
                    Availability = RpFieldAvailability.Available
                });
            }
            return fields;
        }

        private static DebugStateSnapshot BuildPipelineState(List<RpFieldViewState> fields)
        {
            return new DebugStateSnapshot
            {
                State = SchedulerState.Idle,
                Pipeline = new PipelineSnapshot
                {
                    AssetName = "HDRP High Fidelity",
                    AssetId = 108,
                    IsHdrp = true,
                    Groups = fields
                }
            };
        }

        private static GameObject RaycastTop(GraphicRaycaster raycaster, Transform target)
        {
            return RaycastAt(raycaster, ScreenPointOf(target));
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

        private static Transform FindChildByName(Transform root, string name, bool includeInactive)
        {
            Transform[] found = root.GetComponentsInChildren<Transform>(includeInactive);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i].name == name && found[i] != root)
                    return found[i];
            }
            return null;
        }
    }
}

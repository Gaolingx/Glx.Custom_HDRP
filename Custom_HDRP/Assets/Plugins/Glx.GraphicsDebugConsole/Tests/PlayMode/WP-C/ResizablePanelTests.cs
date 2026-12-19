using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Glx.GraphicsDebug.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_C
{
    public sealed class ResizablePanelTests
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
        private readonly List<GameObject> _instances = new List<GameObject>();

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
        public IEnumerator ResizeHandlesDragResizePanelAndContentFollows()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            ResponsiveLayoutController controller = instance.GetComponentInChildren<ResponsiveLayoutController>(true);
            Canvas canvas = instance.GetComponent<Canvas>();
            Assert.IsNotNull(panel);
            Assert.IsNotNull(controller);
            Assert.IsNotNull(canvas);

            panel.Open();
            panel.SetTab(2);
            yield return new WaitForSecondsRealtime(0.25f);
            Canvas.ForceUpdateCanvases();
            yield return null;

            DebugPanelResizeHandle leftHandle = FindByName<DebugPanelResizeHandle>(instance.transform, "ResizeHandleLeft");
            DebugPanelResizeHandle bottomHandle = FindByName<DebugPanelResizeHandle>(instance.transform, "ResizeHandleBottom");
            DebugPanelResizeHandle cornerHandle = FindByName<DebugPanelResizeHandle>(instance.transform, "ResizeHandleCorner");
            Assert.IsNotNull(leftHandle, "Left resize handle missing");
            Assert.IsNotNull(bottomHandle, "Bottom resize handle missing");
            Assert.IsNotNull(cornerHandle, "Corner resize handle missing");

            RectTransform panelRect = (RectTransform)panel.transform;
            Vector2 initialSize = panelRect.sizeDelta;
            Assert.IsFalse(controller.HasCustomPanelSize);

            float scale = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;

            Vector2 rightEdgeBeforeWidth = PanelCornerWorld(panelRect, 1f, 1f);
            DragHandle(leftHandle, new Vector2(-120f * scale, 0f));
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Vector2 afterWidth = ResponsiveLayoutSolver.Solve(controller.ReadMetrics(), initialSize + new Vector2(120f, 0f)).PanelSize;
            Assert.IsTrue(controller.HasCustomPanelSize, "Dragging the left handle must set a custom panel size");
            Assert.AreEqual(afterWidth.x, panelRect.sizeDelta.x, 0.5f, "Left handle drag must widen the panel by the drag delta");
            Assert.AreEqual(afterWidth.y, panelRect.sizeDelta.y, 0.5f);
            Vector2 rightEdgeAfterWidth = PanelCornerWorld(panelRect, 1f, 1f);
            Assert.AreEqual(rightEdgeBeforeWidth.x, rightEdgeAfterWidth.x, 0.5f, "Left edge resize must keep the right edge fixed");
            Assert.IsTrue(PanelSizePreference.TryLoad(out Vector2 savedAfterWidth), "Drag end must persist the requested size");
            Assert.AreEqual(afterWidth.x, savedAfterWidth.x, 0.5f);
            Assert.AreEqual(afterWidth.y, savedAfterWidth.y, 0.5f);

            RectTransform contentRect = (RectTransform)FindByName<Transform>(instance.transform, "Content");
            Assert.IsNotNull(contentRect);
            Assert.AreEqual(panelRect.rect.width, contentRect.rect.width, 1f, "Content width must follow the resized panel");
            Assert.AreEqual(panelRect.rect.height - UiConstants.DefaultHeaderHeight - Mathf.Max(UiConstants.DefaultTabBarHeight, UiConstants.DefaultFieldHeight) - UiConstants.DefaultStatusBarHeight,
                contentRect.rect.height, 2f, "Content height must follow the resized panel");

            Vector2 beforeHeight = panelRect.sizeDelta;
            Vector2 topEdgeBeforeHeight = PanelCornerWorld(panelRect, 0f, 1f);
            DragHandle(bottomHandle, new Vector2(0f, 80f * scale));
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Vector2 afterHeight = ResponsiveLayoutSolver.Solve(controller.ReadMetrics(), beforeHeight + new Vector2(0f, -80f)).PanelSize;
            Assert.AreEqual(afterHeight.x, panelRect.sizeDelta.x, 0.5f);
            Assert.AreEqual(afterHeight.y, panelRect.sizeDelta.y, 0.5f, "Bottom handle drag must shrink the panel height");
            Vector2 topEdgeAfterHeight = PanelCornerWorld(panelRect, 0f, 1f);
            Assert.AreEqual(topEdgeBeforeHeight.y, topEdgeAfterHeight.y, 0.5f, "Bottom edge resize must keep the top edge (inspector header) fixed");
            Assert.AreEqual(afterHeight.y, contentRect.rect.height + UiConstants.DefaultHeaderHeight +
                Mathf.Max(UiConstants.DefaultTabBarHeight, UiConstants.DefaultFieldHeight) + UiConstants.DefaultStatusBarHeight, 2f,
                "Content height must follow the resized panel height");
            Assert.IsTrue(PanelSizePreference.TryLoad(out Vector2 savedAfterHeight));
            Assert.AreEqual(afterHeight.x, savedAfterHeight.x, 0.5f);
            Assert.AreEqual(afterHeight.y, savedAfterHeight.y, 0.5f);

            Vector2 beforeCorner = panelRect.sizeDelta;
            Vector2 topRightBeforeCorner = PanelCornerWorld(panelRect, 1f, 1f);
            DragHandle(cornerHandle, new Vector2(-60f * scale, 60f * scale));
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;
            Vector2 afterCorner = ResponsiveLayoutSolver.Solve(controller.ReadMetrics(), beforeCorner + new Vector2(60f, -60f)).PanelSize;
            Assert.AreEqual(afterCorner.x, panelRect.sizeDelta.x, 0.5f, "Corner handle must resize width");
            Assert.AreEqual(afterCorner.y, panelRect.sizeDelta.y, 0.5f, "Corner handle must resize height");
            Vector2 topRightAfterCorner = PanelCornerWorld(panelRect, 1f, 1f);
            Assert.AreEqual(topRightBeforeCorner.x, topRightAfterCorner.x, 0.5f, "Corner resize must keep the right edge fixed");
            Assert.AreEqual(topRightBeforeCorner.y, topRightAfterCorner.y, 0.5f, "Corner resize must keep the top edge fixed");
            Assert.IsTrue(PanelSizePreference.TryLoad(out Vector2 savedAfterCorner));
            Assert.AreEqual(afterCorner.x, savedAfterCorner.x, 0.5f);
            Assert.AreEqual(afterCorner.y, savedAfterCorner.y, 0.5f);

            Vector2 narrowRequest = new Vector2(440f, Mathf.Max(UiConstants.PanelMinHeight, afterCorner.y));
            controller.SetPanelSize(narrowRequest);
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;
            LayoutPlan narrowPlan = ResponsiveLayoutSolver.Solve(controller.ReadMetrics(), narrowRequest);
            Assert.IsTrue(narrowPlan.Compact, "Panel below the compact breakpoint must resolve to compact mode");
            Assert.AreEqual(narrowPlan.PanelSize, panelRect.sizeDelta);
            CompactRowLayout pipelineRow = FindByName<Transform>(instance.transform, "Field_features.supportSSR", true)?.GetComponent<CompactRowLayout>();
            CompactRowLayout displayRow = FindByName<Transform>(instance.transform, "FrameRateRow", true)?.GetComponent<CompactRowLayout>();
            Assert.IsNotNull(pipelineRow);
            Assert.IsNotNull(displayRow);
            Assert.AreEqual(narrowPlan.Compact, pipelineRow.IsCompact, "Pipeline rows must follow the resized panel compact state");
            Assert.AreEqual(narrowPlan.Compact, displayRow.IsCompact, "Display rows must follow the resized panel compact state");

            Vector2 wideRequest = new Vector2(920f, Mathf.Max(520f, afterCorner.y));
            controller.SetPanelSize(wideRequest);
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;
            LayoutPlan widePlan = ResponsiveLayoutSolver.Solve(controller.ReadMetrics(), wideRequest);
            Assert.AreEqual(widePlan.Compact, pipelineRow.IsCompact);
            Assert.AreEqual(widePlan.Compact, displayRow.IsCompact);
            Assert.AreEqual(widePlan.PanelSize, panelRect.sizeDelta);
        }

        [UnityTest]
        public IEnumerator ResizedPanelPersistsAcrossInstancesAndResetRestoresDefault()
        {
            GameObject first = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;

            DebugPanelView firstPanel = first.GetComponentInChildren<DebugPanelView>(true);
            ResponsiveLayoutController firstController = first.GetComponentInChildren<ResponsiveLayoutController>(true);
            Assert.IsNotNull(firstPanel);
            Assert.IsNotNull(firstController);
            firstPanel.Open();
            yield return new WaitForSecondsRealtime(0.25f);

            Vector2 custom = new Vector2(820f, 780f);
            firstController.SetPanelSize(custom, true);
            Vector2 expectedCustom = ResponsiveLayoutSolver.Solve(firstController.ReadMetrics(), custom).PanelSize;
            Assert.AreEqual(expectedCustom, ((RectTransform)firstPanel.transform).sizeDelta);
            Assert.IsTrue(PanelSizePreference.TryLoad(out Vector2 saved));
            Assert.AreEqual(custom.x, saved.x, 0.01f);
            Assert.AreEqual(custom.y, saved.y, 0.01f);

            UnityEngine.Object.Destroy(first);
            _instances.Remove(first);
            yield return null;

            GameObject second = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;

            DebugPanelView secondPanel = second.GetComponentInChildren<DebugPanelView>(true);
            ResponsiveLayoutController secondController = second.GetComponentInChildren<ResponsiveLayoutController>(true);
            Assert.IsNotNull(secondPanel);
            Assert.IsNotNull(secondController);
            Assert.IsTrue(secondController.HasCustomPanelSize, "Saved panel size must be restored on startup");
            Assert.AreEqual(custom.x, secondController.RequestedPanelSize.x, 0.01f);
            Assert.AreEqual(custom.y, secondController.RequestedPanelSize.y, 0.01f);

            Vector2 restoredExpected = ResponsiveLayoutSolver.Solve(secondController.ReadMetrics(), custom).PanelSize;
            Assert.AreEqual(restoredExpected, ((RectTransform)secondPanel.transform).sizeDelta);

            Button resetButton = FindByName<Button>(second.transform, "ResetPanelSizeButton");
            Assert.IsNotNull(resetButton, "Reset panel size button missing from Tools page");
            Canvas.ForceUpdateCanvases();
            yield return null;
            resetButton.onClick.Invoke();
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Assert.IsFalse(secondController.HasCustomPanelSize, "Reset must clear the custom panel size");
            Assert.IsFalse(PanelSizePreference.TryLoad(out _), "Reset must clear the saved panel size");
            Vector2 defaultExpected = ResponsiveLayoutSolver.Solve(secondController.ReadMetrics()).PanelSize;
            Assert.AreEqual(defaultExpected, ((RectTransform)secondPanel.transform).sizeDelta);
        }

        [UnityTest]
        public IEnumerator DoubleClickOnCornerHandleResetsPanelSize()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            ResponsiveLayoutController controller = instance.GetComponentInChildren<ResponsiveLayoutController>(true);
            panel.Open();
            yield return new WaitForSecondsRealtime(0.25f);

            controller.SetPanelSize(new Vector2(760f, 720f), true);
            controller.SetPanelOffset(new Vector2(-120f, 40f));
            Assert.IsTrue(controller.HasCustomPanelSize);
            Assert.IsTrue(PanelSizePreference.TryLoad(out _));
            Assert.AreNotEqual(Vector2.zero, controller.PanelPositionOffset);

            DebugPanelResizeHandle corner = FindByName<DebugPanelResizeHandle>(instance.transform, "ResizeHandleCorner");
            Assert.IsNotNull(corner);
            PointerEventData doubleClick = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                clickCount = 2
            };
            Canvas.ForceUpdateCanvases();
            GameObject cornerTop = RaycastTop(instance.GetComponent<GraphicRaycaster>(), corner.transform);
            GameObject cornerClickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(cornerTop);
            Assert.AreEqual(corner.gameObject, cornerClickHandler);
            RectTransform cornerRect = (RectTransform)corner.transform;
            doubleClick.position = RectTransformUtility.WorldToScreenPoint(null, cornerRect.TransformPoint(cornerRect.rect.center));
            ExecuteEvents.Execute(cornerClickHandler, doubleClick, ExecuteEvents.pointerClickHandler);
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Assert.IsFalse(controller.HasCustomPanelSize);
            Assert.AreEqual(Vector2.zero, controller.PanelPositionOffset, "Reset must also restore the docked position");
            Assert.IsFalse(PanelSizePreference.TryLoad(out _));
            Vector2 defaultExpected = ResponsiveLayoutSolver.Solve(controller.ReadMetrics()).PanelSize;
            Assert.AreEqual(defaultExpected, ((RectTransform)panel.transform).sizeDelta);
        }

        [UnityTest]
        public IEnumerator HeaderDragMovesPanelWithinSafeAreaAndKeepsSize()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            ResponsiveLayoutController controller = instance.GetComponentInChildren<ResponsiveLayoutController>(true);
            Canvas canvas = instance.GetComponent<Canvas>();
            panel.Open();
            yield return new WaitForSecondsRealtime(0.25f);
            Canvas.ForceUpdateCanvases();
            yield return null;

            DebugPanelDragHandle headerDrag = FindByName<DebugPanelDragHandle>(instance.transform, "Header");
            Assert.IsNotNull(headerDrag, "Header drag handle missing");

            RectTransform panelRect = (RectTransform)panel.transform;
            Vector2 sizeBefore = panelRect.sizeDelta;
            Vector2 anchoredBefore = panelRect.anchoredPosition;
            float scale = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
            DragHandle(headerDrag, new Vector2(-140f * scale, 30f * scale));
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Assert.AreNotEqual(Vector2.zero, controller.PanelPositionOffset, "Header drag must move the panel");
            Assert.AreNotEqual(anchoredBefore, panelRect.anchoredPosition);
            Assert.AreEqual(sizeBefore, panelRect.sizeDelta, "Moving the panel must not change its size");
            LayoutPlan expected = ResponsiveLayoutSolver.Solve(
                controller.ReadMetrics(),
                controller.HasCustomPanelSize ? controller.RequestedPanelSize : (Vector2?)null,
                controller.PanelPositionOffset);
            Assert.AreEqual(expected.PanelAnchoredPosition, panelRect.anchoredPosition, "Panel must follow the clamped layout position");

            RectTransform safeRoot = (RectTransform)FindByName<Transform>(instance.transform, "SafeRoot");
            Assert.IsTrue(IsInside(panelRect, safeRoot), "Dragged panel must stay inside the safe area");
        }

        [UnityTest]
        public IEnumerator ResizeHandlesReceiveRaycastsAbovePanelContent()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;

            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            yield return new WaitForSecondsRealtime(0.25f);
            Canvas.ForceUpdateCanvases();
            yield return null;

            GraphicRaycaster raycaster = instance.GetComponent<GraphicRaycaster>();
            Assert.IsNotNull(raycaster);

            DebugPanelResizeHandle leftHandle = FindByName<DebugPanelResizeHandle>(instance.transform, "ResizeHandleLeft");
            DebugPanelResizeHandle bottomHandle = FindByName<DebugPanelResizeHandle>(instance.transform, "ResizeHandleBottom");
            DebugPanelResizeHandle cornerHandle = FindByName<DebugPanelResizeHandle>(instance.transform, "ResizeHandleCorner");
            Assert.IsNotNull(leftHandle);
            Assert.IsNotNull(bottomHandle);
            Assert.IsNotNull(cornerHandle);

            AssertHandleRaycast(raycaster, leftHandle);
            AssertHandleRaycast(raycaster, bottomHandle);
            AssertHandleRaycast(raycaster, cornerHandle);

            Button closeButton = FindByName<Button>(instance.transform, "CloseButton");
            Assert.IsNotNull(closeButton);
            GameObject closeTop = RaycastTop(raycaster, closeButton.transform);
            Assert.AreEqual(closeButton.gameObject, ExecuteEvents.GetEventHandler<IPointerClickHandler>(closeTop),
                "Resize handles must not block header buttons; top=" + closeTop.name);
        }

        private static void AssertHandleRaycast(GraphicRaycaster raycaster, DebugPanelResizeHandle handle)
        {
            GameObject top = RaycastTop(raycaster, handle.transform);
            Assert.AreEqual(handle.gameObject, top, "Resize handle must be the top raycast hit for " + handle.name);
            Assert.AreEqual(handle.gameObject, ExecuteEvents.GetEventHandler<IDragHandler>(top),
                "Drag events must reach " + handle.name);
        }

        private static void DragHandle(Component handle, Vector2 screenDelta)
        {
            RectTransform rect = (RectTransform)handle.transform;
            Canvas.ForceUpdateCanvases();
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            GraphicRaycaster raycaster = handle.GetComponentInParent<GraphicRaycaster>();
            GameObject top = RaycastTop(raycaster, handle.transform);
            GameObject dragHandler = ExecuteEvents.GetEventHandler<IDragHandler>(top);
            Assert.AreEqual(handle.gameObject, dragHandler, "Raycast must resolve the drag handler: " + handle.name);
            PointerEventData begin = new PointerEventData(EventSystem.current)
            {
                position = start,
                pressPosition = start,
                button = PointerEventData.InputButton.Left
            };
            ExecuteEvents.Execute(dragHandler, begin, ExecuteEvents.beginDragHandler);
            Assert.IsTrue(IsDragging(handle), "Handle must enter dragging state: " + handle.name);
            PointerEventData drag = new PointerEventData(EventSystem.current)
            {
                position = start + screenDelta,
                pressPosition = start,
                button = PointerEventData.InputButton.Left
            };
            ExecuteEvents.Execute(dragHandler, drag, ExecuteEvents.dragHandler);
            PointerEventData end = new PointerEventData(EventSystem.current)
            {
                position = start + screenDelta,
                pressPosition = start,
                button = PointerEventData.InputButton.Left
            };
            ExecuteEvents.Execute(dragHandler, end, ExecuteEvents.endDragHandler);
            Assert.IsFalse(IsDragging(handle), "Handle must leave dragging state: " + handle.name);
        }

        private static bool IsDragging(Component handle)
        {
            DebugPanelResizeHandle resize = handle as DebugPanelResizeHandle;
            if (resize != null)
                return resize.IsDragging;
            DebugPanelDragHandle drag = handle as DebugPanelDragHandle;
            return drag != null && drag.IsDragging;
        }

        private static Vector2 PanelCornerWorld(RectTransform panelRect, float xNormalized, float yNormalized)
        {
            Vector2 local = new Vector2(
                Mathf.Lerp(panelRect.rect.xMin, panelRect.rect.xMax, xNormalized),
                Mathf.Lerp(panelRect.rect.yMin, panelRect.rect.yMax, yNormalized));
            return panelRect.TransformPoint(local);
        }

        private static bool IsInside(RectTransform inner, RectTransform outer)
        {
            Vector3[] innerCorners = new Vector3[4];
            Vector3[] outerCorners = new Vector3[4];
            inner.GetWorldCorners(innerCorners);
            outer.GetWorldCorners(outerCorners);
            float minX = outerCorners[0].x;
            float minY = outerCorners[0].y;
            float maxX = outerCorners[2].x;
            float maxY = outerCorners[2].y;
            const float tolerance = 0.75f;
            for (int i = 0; i < innerCorners.Length; i++)
            {
                if (innerCorners[i].x < minX - tolerance || innerCorners[i].x > maxX + tolerance ||
                    innerCorners[i].y < minY - tolerance || innerCorners[i].y > maxY + tolerance)
                    return false;
            }
            return true;
        }

        private static GameObject RaycastTop(GraphicRaycaster raycaster, Transform target)
        {
            RectTransform rect = target as RectTransform;
            Assert.IsNotNull(rect, "Raycast target missing RectTransform");
            Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            PointerEventData data = new PointerEventData(EventSystem.current)
            {
                position = screenPoint,
                button = PointerEventData.InputButton.Left
            };
            List<RaycastResult> results = new List<RaycastResult>();
            raycaster.Raycast(data, results);
            if (results.Count == 0)
                Assert.Fail("Raycast returned no hits at " + screenPoint + " for " + target.name);
            return results[0].gameObject;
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
            return FindByName<T>(root, name, true);
        }

        private static T FindByName<T>(Transform root, string name, bool includeInactive) where T : Component
        {
            if (root == null)
                return null;
            if (name.IndexOf('/') >= 0)
            {
                Transform current = root;
                string[] parts = name.Split('/');
                for (int i = 0; i < parts.Length; i++)
                {
                    current = FindByName<Transform>(current, parts[i], includeInactive);
                    if (current == null)
                        return null;
                }
                return current.GetComponent<T>();
            }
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

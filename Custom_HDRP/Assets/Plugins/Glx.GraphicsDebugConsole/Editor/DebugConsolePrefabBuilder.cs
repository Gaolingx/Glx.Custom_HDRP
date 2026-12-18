using System;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Glx.GraphicsDebug.Runtime.Bootstrap;
using Glx.GraphicsDebug.Runtime.Scheduling;
using Glx.GraphicsDebug.UI;

namespace Glx.GraphicsDebug.Editor
{
    public static class DebugConsolePrefabBuilder
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";

        [MenuItem("Tools/GraphicsDebugConsole/Build Prefab")]
        public static void BuildMenu()
        {
            BuildPrefab();
        }

        public static GameObject BuildPrefab()
        {
            EnsureFolder("Assets/Plugins/Glx.GraphicsDebugConsole", "Prefabs");

            GameObject root = CreateObject("GraphicsDebugConsole", null);
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30000;
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(UiConstants.CanvasReferenceWidth, UiConstants.CanvasReferenceHeight);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();
            DebugConsoleBootstrap bootstrap = root.AddComponent<DebugConsoleBootstrap>();
            root.AddComponent<DebugConsoleScheduler>();

            RectTransform safeRoot = CreateObject("SafeRoot", root.transform).GetComponent<RectTransform>();
            Stretch(safeRoot);
            SafeAreaFitter safeAreaFitter = safeRoot.gameObject.AddComponent<SafeAreaFitter>();

            GameObject backdropObject = CreateObject("Backdrop", root.transform);
            RectTransform backdropRect = backdropObject.GetComponent<RectTransform>();
            Stretch(backdropRect);
            Image backdropImage = backdropObject.AddComponent<Image>();
            backdropImage.color = new Color(0f, 0f, 0f, 0.35f);
            CanvasGroup backdropGroup = backdropObject.AddComponent<CanvasGroup>();

            GameObject panelObject = CreateObject("DebugPanel", safeRoot);
            RectTransform panelRect = panelObject.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(1f, 0.5f);
            panelRect.anchorMax = new Vector2(1f, 0.5f);
            panelRect.pivot = new Vector2(1f, 0.5f);
            panelRect.sizeDelta = new Vector2(UiConstants.LandscapePanelWidth, 720f);
            panelRect.anchoredPosition = new Vector2(-UiConstants.LandscapePanelMargin, 0f);
            Image panelImage = panelObject.AddComponent<Image>();
            panelImage.color = new Color(0.055f, 0.07f, 0.09f, 0.96f);
            CanvasGroup panelGroup = panelObject.AddComponent<CanvasGroup>();
            VerticalLayoutGroup panelLayout = panelObject.AddComponent<VerticalLayoutGroup>();
            panelLayout.childControlWidth = true;
            panelLayout.childControlHeight = true;
            panelLayout.childForceExpandWidth = true;
            panelLayout.childForceExpandHeight = false;
            panelLayout.spacing = 0f;
            DebugPanelView panelView = panelObject.AddComponent<DebugPanelView>();

            GameObject header = CreateObject("Header", panelObject.transform);
            RectTransform headerRect = header.GetComponent<RectTransform>();
            SetTopStretch(headerRect, UiConstants.DefaultHeaderHeight);
            SetPreferredHeight(header, UiConstants.DefaultHeaderHeight);
            CreateText("Title", header.transform, "Graphics Debug");
            CreateText("PresetChip", header.transform, "Quality");
            Button closeButton = CreateButton("CloseButton", header.transform, "×");
            SetRightAnchored(closeButton.GetComponent<RectTransform>(), 44f, 0f);
            closeButton.onClick.AddListener(panelView.Close);

            GameObject tabObject = CreateObject("TabBar", panelObject.transform);
            RectTransform tabRect = tabObject.GetComponent<RectTransform>();
            SetTopStretch(tabRect, UiConstants.DefaultTabBarHeight, UiConstants.DefaultHeaderHeight);
            SetPreferredHeight(tabObject, UiConstants.DefaultTabBarHeight);
            HorizontalLayoutGroup tabLayout = tabObject.AddComponent<HorizontalLayoutGroup>();
            tabLayout.childControlWidth = true;
            tabLayout.childControlHeight = true;
            tabLayout.childForceExpandWidth = true;
            tabLayout.childForceExpandHeight = true;
            tabLayout.spacing = 0f;
            TabBarView tabBar = tabObject.AddComponent<TabBarView>();
            Button[] tabButtons = new Button[4];
            GameObject[] selectedVisuals = new GameObject[4];
            string[] tabNames = { "Quality", "Display", "Pipeline", "Tools" };
            for (int i = 0; i < tabNames.Length; i++)
            {
                tabButtons[i] = CreateButton("TabButton" + i, tabObject.transform, tabNames[i]);
                LayoutElement tabElement = tabButtons[i].gameObject.AddComponent<LayoutElement>();
                tabElement.minWidth = 88f;
                tabElement.minHeight = UiConstants.MinTouchLowerBound;
                tabElement.flexibleWidth = 1f;
                selectedVisuals[i] = CreateObject("SelectedUnderline" + i, tabButtons[i].transform);
                RectTransform underline = selectedVisuals[i].GetComponent<RectTransform>();
                underline.anchorMin = new Vector2(0f, 0f);
                underline.anchorMax = new Vector2(1f, 0f);
                underline.pivot = new Vector2(0.5f, 0f);
                underline.sizeDelta = new Vector2(0f, 2f);
                selectedVisuals[i].AddComponent<Image>().color = new Color(0.2f, 0.65f, 1f, 1f);
            }
            SetObjectReference(tabBar, "tabButtons", tabButtons);
            SetObjectReference(tabBar, "tabSelectedVisuals", selectedVisuals);

            GameObject content = CreateObject("Content", panelObject.transform);
            RectTransform contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 0f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.offsetMin = new Vector2(0f, UiConstants.DefaultStatusBarHeight);
            contentRect.offsetMax = new Vector2(0f, -UiConstants.DefaultHeaderHeight - UiConstants.DefaultTabBarHeight);
            SetFlexibleHeight(content, 1f);
            content.AddComponent<RectMask2D>();

            GameObject[] pages = new GameObject[4];
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i] = CreatePage(tabNames[i], content.transform);
                pages[i].SetActive(i == 0);
            }

            GameObject status = CreateObject("StatusBar", panelObject.transform);
            RectTransform statusRect = status.GetComponent<RectTransform>();
            SetBottomStretch(statusRect, UiConstants.DefaultStatusBarHeight);
            SetPreferredHeight(status, UiConstants.DefaultStatusBarHeight);
            CreateText("StatusText", status.transform, "Idle · Ready");
            CreateText("BusyIndicator", status.transform, "");

            GameObject floatingObject = CreateObject("FloatingBall", safeRoot);
            RectTransform floatingRect = floatingObject.GetComponent<RectTransform>();
            floatingRect.sizeDelta = new Vector2(UiConstants.DefaultBallSize, UiConstants.DefaultBallSize);
            CanvasGroup floatingGroup = floatingObject.AddComponent<CanvasGroup>();
            Image floatingImage = floatingObject.AddComponent<Image>();
            floatingImage.color = new Color(0.1f, 0.55f, 0.95f, 0.88f);
            FloatingBallView floatingBall = floatingObject.AddComponent<FloatingBallView>();
            GameObject hitAreaObject = CreateObject("HitArea", floatingObject.transform);
            RectTransform hitArea = hitAreaObject.GetComponent<RectTransform>();
            hitArea.anchorMin = new Vector2(0.5f, 0.5f);
            hitArea.anchorMax = new Vector2(0.5f, 0.5f);
            hitArea.pivot = new Vector2(0.5f, 0.5f);
            hitArea.sizeDelta = new Vector2(UiConstants.MinTouchLowerBound, UiConstants.MinTouchLowerBound);
            hitAreaObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0f);
            SetObjectReference(floatingBall, "safeRoot", safeRoot);
            SetObjectReference(floatingBall, "hitArea", hitArea);
            SetObjectReference(floatingBall, "rootCanvas", canvas);
            SetObjectReference(floatingBall, "canvasGroup", floatingGroup);

            GameObject perfHud = CreateObject("PerfHud", safeRoot);
            perfHud.SetActive(false);
            perfHud.AddComponent<CanvasGroup>();
            CreateText("Items", perfHud.transform, "FPS · DC · Batches · Tris · Mem");

            GameObject toastLayer = CreateObject("ToastLayer", safeRoot);
            ToastItem[] toastItems =
            {
                CreateToastItem(toastLayer.transform, "ToastItem0"),
                CreateToastItem(toastLayer.transform, "ToastItem1")
            };
            ToastView toastView = toastLayer.AddComponent<ToastView>();
            SetObjectReference(toastView, "items", toastItems);

            GameObject transition = CreateObject("TransitionOverlay", root.transform);
            Stretch(transition.GetComponent<RectTransform>());
            CanvasGroup transitionGroup = transition.AddComponent<CanvasGroup>();
            transition.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f);
            TransitionOverlayView transitionView = transition.AddComponent<TransitionOverlayView>();
            SetObjectReference(transitionView, "group", transitionGroup);
            SetObjectReference(transitionView, "reasonText", CreateText("BusyCard", transition.transform, "Applying pipeline…"));
            transition.SetActive(false);

            GameObject confirm = CreateObject("ConfirmDialog", safeRoot);
            CanvasGroup confirmGroup = confirm.AddComponent<CanvasGroup>();
            confirm.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.55f);
            ConfirmDialogView confirmView = confirm.AddComponent<ConfirmDialogView>();
            TMP_Text confirmTitle = CreateText("Title", confirm.transform, "Confirm");
            TMP_Text confirmMessage = CreateText("Message", confirm.transform, "");
            Button cancel = CreateButton("CancelButton", confirm.transform, "Cancel");
            Button confirmButton = CreateButton("ConfirmButton", confirm.transform, "Confirm");
            SetObjectReference(confirmView, "group", confirmGroup);
            SetObjectReference(confirmView, "titleText", confirmTitle);
            SetObjectReference(confirmView, "messageText", confirmMessage);
            SetObjectReference(confirmView, "cancelButton", cancel);
            SetObjectReference(confirmView, "confirmButton", confirmButton);
            confirm.SetActive(false);

            GameObject eventSystemHolder = CreateObject("EventSystemHolder", root.transform);
            eventSystemHolder.SetActive(false);
            eventSystemHolder.AddComponent<EventSystem>();
            eventSystemHolder.AddComponent<StandaloneInputModule>();

            CreateObject("Services", root.transform);

            SetObjectReference(panelView, "panelGroup", panelGroup);
            SetObjectReference(panelView, "backdropGroup", backdropGroup);
            SetObjectReference(panelView, "panelRect", panelRect);
            SetObjectReference(panelView, "tabBar", tabBar);
            SetObjectReference(panelView, "pages", pages);
            SetObjectReference(panelView, "floatingBall", floatingBall);

            ResponsiveLayoutController controller = root.AddComponent<ResponsiveLayoutController>();
            UiViewportWatcher watcher = root.AddComponent<UiViewportWatcher>();
            SetObjectReference(controller, "safeRoot", safeRoot);
            SetObjectReference(controller, "debugPanel", panelRect);
            SetObjectReference(controller, "debugPanelView", panelView);
            SetObjectReference(controller, "floatingBall", floatingBall);
            SetObjectReference(controller, "canvasScaler", scaler);
            SetObjectReference(watcher, "controller", controller);

            SetObjectReference(bootstrap, "featureCoverage", (UnityEngine.Object)null);
            SetBool(bootstrap, "installOnAwake", true);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        }

        private static GameObject CreatePage(string name, Transform parent)
        {
            GameObject page = CreateObject(name + "Page", parent);
            RectTransform rect = page.GetComponent<RectTransform>();
            Stretch(rect);
            rect.offsetMin = new Vector2(16f, 16f);
            rect.offsetMax = new Vector2(-16f, -16f);
            CreateText("PageTitle", page.transform, name);
            return page;
        }

        private static ToastItem CreateToastItem(Transform parent, string name)
        {
            GameObject item = CreateObject(name, parent);
            CanvasGroup group = item.AddComponent<CanvasGroup>();
            ToastItem toastItem = item.AddComponent<ToastItem>();
            if (toastItem == null || MonoScript.FromMonoBehaviour(toastItem) == null)
            {
                if (toastItem != null)
                {
                    UnityEngine.Object.DestroyImmediate(toastItem);
                }
                UnityEngine.Object.DestroyImmediate(item);
                return null;
            }
            SetObjectReference(toastItem, "group", group);
            SetObjectReference(toastItem, "messageText", CreateText("Message", item.transform, ""));
            item.SetActive(false);
            return toastItem;
        }

        private static TMP_Text CreateText(string name, Transform parent, string text)
        {
            GameObject textObject = CreateObject(name, parent);
            TMP_Text textComponent = textObject.AddComponent<TextMeshProUGUI>();
            textComponent.text = text;
            textComponent.raycastTarget = false;
            return textComponent;
        }

        private static Button CreateButton(string name, Transform parent, string label)
        {
            GameObject buttonObject = CreateObject(name, parent);
            Image image = buttonObject.AddComponent<Image>();
            image.color = new Color(0.12f, 0.16f, 0.2f, 1f);
            Button button = buttonObject.AddComponent<Button>();
            CreateText("Label", buttonObject.transform, label);
            return button;
        }

        private static GameObject CreateObject(string name, Transform parent)
        {
            GameObject result = new GameObject(name, typeof(RectTransform));
            if (parent != null)
            {
                result.transform.SetParent(parent, false);
            }
            return result;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void SetTopStretch(RectTransform rect, float height, float topOffset = 0f)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(0f, height);
            rect.anchoredPosition = new Vector2(0f, -topOffset);
        }

        private static void SetBottomStretch(RectTransform rect, float height)
        {
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.sizeDelta = new Vector2(0f, height);
            rect.anchoredPosition = Vector2.zero;
        }

        private static void SetRightAnchored(RectTransform rect, float size, float y)
        {
            rect.anchorMin = new Vector2(1f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.sizeDelta = new Vector2(size, size);
            rect.anchoredPosition = new Vector2(-8f, y);
        }

        private static void SetPreferredHeight(GameObject target, float height)
        {
            LayoutElement layoutElement = target.AddComponent<LayoutElement>();
            layoutElement.preferredHeight = height;
        }

        private static void SetFlexibleHeight(GameObject target, float flexibleHeight)
        {
            LayoutElement layoutElement = target.AddComponent<LayoutElement>();
            layoutElement.flexibleHeight = flexibleHeight;
        }

        private static void SetObjectReference(UnityEngine.Object target, string propertyName, UnityEngine.Object value)
        {
            SerializedObject serializedObject = new SerializedObject(target);
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            if (property != null)
            {
                property.objectReferenceValue = value;
                serializedObject.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void SetBool(UnityEngine.Object target, string propertyName, bool value)
        {
            SerializedObject serializedObject = new SerializedObject(target);
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            if (property != null)
            {
                property.boolValue = value;
                serializedObject.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void SetObjectReference(UnityEngine.Object target, string propertyName, UnityEngine.Object[] values)
        {
            SerializedObject serializedObject = new SerializedObject(target);
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            if (property == null || !property.isArray)
            {
                return;
            }
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void EnsureFolder(string parent, string child)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + child))
            {
                AssetDatabase.CreateFolder(parent, child);
            }
        }
    }
}

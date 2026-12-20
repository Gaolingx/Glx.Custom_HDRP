using System;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Glx.GraphicsDebug.Runtime.Bootstrap;
using Glx.GraphicsDebug.Runtime.Catalog;
using Glx.GraphicsDebug.Runtime.Scheduling;
using Glx.GraphicsDebug.UI;

namespace Glx.GraphicsDebug.Editor
{
    public static class DebugConsolePrefabBuilder
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
        private const string CoverageAssetPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Config/DebugFeatureCoverage.asset";

        private enum TextStyle
        {
            Title,
            Body,
            Caption,
            Button,
            Hud
        }

        private static DebugUiTheme s_Theme;

        private static float Spacing
        {
            get { return s_Theme.spacing; }
        }

        private static float HalfSpacing
        {
            get { return s_Theme.spacing * 0.5f; }
        }

        private static float FieldHeight
        {
            get { return s_Theme.fieldHeight; }
        }

        private static float RowHeight
        {
            get { return s_Theme.rowHeight; }
        }

        private static int Round(float value)
        {
            return Mathf.RoundToInt(value);
        }

        private static RectOffset Padded(float horizontal, float vertical)
        {
            return new RectOffset(Round(horizontal), Round(horizontal), Round(vertical), Round(vertical));
        }

        private static void ApplyRounded(Image image, Sprite sprite)
        {
            if (image == null || sprite == null)
                return;
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
        }

        [MenuItem("Tools/GraphicsDebugConsole/Build Prefab")]
        public static void BuildMenu()
        {
            BuildPrefab();
        }

        public static GameObject BuildPrefab()
        {
            EnsureFolder("Assets/Plugins/Glx.GraphicsDebugConsole", "Prefabs");
            s_Theme = DebugUiThemeBuilder.EnsureTheme();
            if (s_Theme == null)
            {
                Debug.LogError("[GraphicsDebugConsole] DebugUiTheme or font asset is missing; run Rebuild Theme & Font first.");
                return null;
            }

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

            GameObject backdropObject = CreateObject("Backdrop", root.transform);
            RectTransform backdropRect = backdropObject.GetComponent<RectTransform>();
            Stretch(backdropRect);
            CanvasGroup backdropGroup = backdropObject.AddComponent<CanvasGroup>();
            Image backdropImage = backdropObject.AddComponent<Image>();
            backdropImage.color = s_Theme.backdropOverlay;
            backdropImage.raycastTarget = true;
            backdropGroup.alpha = 0f;
            backdropGroup.interactable = false;
            backdropGroup.blocksRaycasts = false;

            RectTransform safeRoot = CreateObject("SafeRoot", root.transform).GetComponent<RectTransform>();
            Stretch(safeRoot);
            safeRoot.gameObject.AddComponent<SafeAreaFitter>();

            GameObject panelObject = CreateObject("DebugPanel", safeRoot);
            RectTransform panelRect = panelObject.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(1f, 0.5f);
            panelRect.anchorMax = new Vector2(1f, 0.5f);
            panelRect.pivot = new Vector2(1f, 0.5f);
            panelRect.sizeDelta = new Vector2(UiConstants.LandscapePanelWidth, 720f);
            panelRect.anchoredPosition = new Vector2(-UiConstants.LandscapePanelMargin, 0f);
            Image panelImage = panelObject.AddComponent<Image>();
            panelImage.color = s_Theme.panelBackground;
            ApplyRounded(panelImage, s_Theme.panelSprite);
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
            SetTopStretch(headerRect, RowHeight);
            SetPreferredHeight(header, RowHeight);
            HorizontalLayoutGroup headerLayout = header.AddComponent<HorizontalLayoutGroup>();
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = false;
            headerLayout.childForceExpandHeight = true;
            headerLayout.spacing = Spacing;
            headerLayout.padding = new RectOffset(Round(Spacing * 2f), Round(Spacing), Round(Spacing), Round(Spacing));
            Image headerDragSurface = header.AddComponent<Image>();
            headerDragSurface.color = new Color(0f, 0f, 0f, 0f);
            headerDragSurface.raycastTarget = true;
            DebugPanelDragHandle headerDrag = header.AddComponent<DebugPanelDragHandle>();
            TMP_Text titleText = CreateLocalizedText("Title", header.transform, "图形调试", "Graphics Debug", TextStyle.Title);
            SetFlexibleWidth(titleText.gameObject, 1f);
            titleText.alignment = TextAlignmentOptions.MidlineLeft;
            titleText.enableWordWrapping = false;
            titleText.overflowMode = TextOverflowModes.Ellipsis;
            TMP_Text presetChip = CreateText("PresetChip", header.transform, "Quality", TextStyle.Body);
            SetPreferredWidth(presetChip.gameObject, 150f);
            Button languageButton = CreateButton("LanguageButton", header.transform, "中", TextStyle.Button);
            SetPreferredWidth(languageButton.gameObject, 60f);
            TMP_Text languageButtonLabel = languageButton.GetComponentInChildren<TMP_Text>(true);
            Button closeButton = CreateButton("CloseButton", header.transform, "×", TextStyle.Button);
            SetPreferredWidth(closeButton.gameObject, FieldHeight);

            float tabBarHeight = Mathf.Max(UiConstants.DefaultTabBarHeight, FieldHeight);
            GameObject tabObject = CreateObject("TabBar", panelObject.transform);
            RectTransform tabRect = tabObject.GetComponent<RectTransform>();
            SetTopStretch(tabRect, tabBarHeight, RowHeight);
            SetPreferredHeight(tabObject, tabBarHeight);
            HorizontalLayoutGroup tabLayout = tabObject.AddComponent<HorizontalLayoutGroup>();
            tabLayout.childControlWidth = true;
            tabLayout.childControlHeight = true;
            tabLayout.childForceExpandWidth = true;
            tabLayout.childForceExpandHeight = true;
            tabLayout.spacing = 0f;
            TabBarView tabBar = tabObject.AddComponent<TabBarView>();
            Button[] tabButtons = new Button[5];
            GameObject[] selectedVisuals = new GameObject[5];
            string[] tabZh = { "画质", "显示", "管线", "体积", "工具" };
            string[] tabEn = { "Quality", "Display", "Pipeline", "Volume", "Tools" };
            for (int i = 0; i < tabEn.Length; i++)
            {
                tabButtons[i] = CreateButtonLocalized("TabButton" + i, tabObject.transform, tabZh[i], tabEn[i], TextStyle.Button);
                LayoutElement tabElement = tabButtons[i].gameObject.AddComponent<LayoutElement>();
                tabElement.minWidth = 88f;
                tabElement.minHeight = FieldHeight;
                tabElement.flexibleWidth = 1f;
                selectedVisuals[i] = CreateObject("SelectedUnderline" + i, tabButtons[i].transform);
                RectTransform underline = selectedVisuals[i].GetComponent<RectTransform>();
                underline.anchorMin = new Vector2(0f, 0f);
                underline.anchorMax = new Vector2(1f, 0f);
                underline.pivot = new Vector2(0.5f, 0f);
                underline.sizeDelta = new Vector2(0f, 2f);
                selectedVisuals[i].AddComponent<Image>().color = s_Theme.accent;
            }
            SetObjectReference(tabBar, "tabButtons", tabButtons);
            SetObjectReference(tabBar, "tabSelectedVisuals", selectedVisuals);

            GameObject content = CreateObject("Content", panelObject.transform);
            RectTransform contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 0f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.offsetMin = new Vector2(0f, UiConstants.DefaultStatusBarHeight);
            contentRect.offsetMax = new Vector2(0f, -RowHeight - tabBarHeight);
            SetFlexibleHeight(content, 1f);
            content.AddComponent<RectMask2D>();

            GameObject[] pages = new GameObject[5];
            pages[0] = BuildQualityPage(content.transform);
            pages[1] = BuildDisplayPage(content.transform);
            pages[2] = BuildPipelinePage(content.transform);
            pages[3] = BuildVolumePage(content.transform);
            pages[4] = BuildToolsPage(content.transform);
            for (int i = 0; i < pages.Length; i++)
                pages[i].SetActive(i == 0);

            GameObject status = CreateObject("StatusBar", panelObject.transform);
            RectTransform statusRect = status.GetComponent<RectTransform>();
            SetBottomStretch(statusRect, UiConstants.DefaultStatusBarHeight);
            SetPreferredHeight(status, UiConstants.DefaultStatusBarHeight);
            HorizontalLayoutGroup statusLayout = status.AddComponent<HorizontalLayoutGroup>();
            statusLayout.childControlWidth = true;
            statusLayout.childControlHeight = true;
            statusLayout.childForceExpandWidth = false;
            statusLayout.childForceExpandHeight = true;
            statusLayout.padding = new RectOffset(Round(Spacing * 1.5f), Round(Spacing * 1.5f), Round(Spacing * 0.25f), Round(Spacing * 0.25f));
            statusLayout.spacing = Spacing;
            TMP_Text statusText = CreateText("StatusText", status.transform, "Idle · 就绪", TextStyle.Caption);
            SetFlexibleWidth(statusText.gameObject, 1f);
            TMP_Text busyIndicator = CreateText("BusyIndicator", status.transform, string.Empty, TextStyle.Caption);
            SetPreferredWidth(busyIndicator.gameObject, 110f);
            StatusBarView statusBarView = status.AddComponent<StatusBarView>();
            SetObjectReference(statusBarView, "statusText", statusText);
            SetObjectReference(statusBarView, "busyIndicatorText", busyIndicator);

            GameObject resizeRoot = CreateObject("ResizeHandles", panelObject.transform);
            Stretch(resizeRoot.GetComponent<RectTransform>());
            LayoutElement resizeRootElement = resizeRoot.AddComponent<LayoutElement>();
            resizeRootElement.ignoreLayout = true;
            DebugPanelResizeHandle resizeLeft = CreateResizeHandle(resizeRoot.transform, "ResizeHandleLeft", true, false, false);
            DebugPanelResizeHandle resizeBottom = CreateResizeHandle(resizeRoot.transform, "ResizeHandleBottom", false, true, false);
            DebugPanelResizeHandle resizeCorner = CreateResizeHandle(resizeRoot.transform, "ResizeHandleCorner", true, true, true);

            GameObject floatingObject = CreateObject("FloatingBall", safeRoot);
            RectTransform floatingRect = floatingObject.GetComponent<RectTransform>();
            floatingRect.sizeDelta = new Vector2(UiConstants.DefaultBallSize, UiConstants.DefaultBallSize);
            CanvasGroup floatingGroup = floatingObject.AddComponent<CanvasGroup>();
            Image floatingImage = floatingObject.AddComponent<Image>();
            floatingImage.color = s_Theme.ballBackground;
            FloatingBallView floatingBall = floatingObject.AddComponent<FloatingBallView>();
            GameObject hitAreaObject = CreateObject("HitArea", floatingObject.transform);
            RectTransform hitArea = hitAreaObject.GetComponent<RectTransform>();
            hitArea.anchorMin = new Vector2(0.5f, 0.5f);
            hitArea.anchorMax = new Vector2(0.5f, 0.5f);
            hitArea.pivot = new Vector2(0.5f, 0.5f);
            hitArea.sizeDelta = new Vector2(UiConstants.MinTouchLowerBound, UiConstants.MinTouchLowerBound);
            Image hitAreaImage = hitAreaObject.AddComponent<Image>();
            hitAreaImage.color = new Color(1f, 1f, 1f, 0f);
            hitAreaImage.raycastTarget = true;
            SetObjectReference(floatingBall, "safeRoot", safeRoot);
            SetObjectReference(floatingBall, "hitArea", hitArea);
            SetObjectReference(floatingBall, "rootCanvas", canvas);
            SetObjectReference(floatingBall, "canvasGroup", floatingGroup);

            GameObject perfHud = CreateObject("PerfHud", safeRoot);
            RectTransform hudRect = perfHud.GetComponent<RectTransform>();
            hudRect.anchorMin = new Vector2(0f, 1f);
            hudRect.anchorMax = new Vector2(0f, 1f);
            hudRect.pivot = new Vector2(0f, 1f);
            hudRect.anchoredPosition = new Vector2(12f, -12f);
            hudRect.sizeDelta = new Vector2(620f, 48f);
            CanvasGroup hudGroup = perfHud.AddComponent<CanvasGroup>();
            TMP_Text hudText = CreateText("Items", perfHud.transform, "FPS · DC · Batches · Tris · Mem", TextStyle.Hud);
            Stretch(hudText.rectTransform);
            PerfHudView perfHudView = perfHud.AddComponent<PerfHudView>();
            SetObjectReference(perfHudView, "group", hudGroup);
            SetObjectReference(perfHudView, "itemsText", hudText);
            perfHud.SetActive(false);

            GameObject toastLayer = CreateObject("ToastLayer", safeRoot);
            RectTransform toastLayerRect = toastLayer.GetComponent<RectTransform>();
            toastLayerRect.anchorMin = new Vector2(0.5f, 0f);
            toastLayerRect.anchorMax = new Vector2(0.5f, 0f);
            toastLayerRect.pivot = new Vector2(0.5f, 0f);
            toastLayerRect.anchoredPosition = new Vector2(0f, 24f);
            toastLayerRect.sizeDelta = new Vector2(UiConstants.DefaultToastWidth, UiConstants.DefaultToastHeight);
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
            Image transitionImage = transition.AddComponent<Image>();
            transitionImage.color = s_Theme.backdropOverlay;
            TransitionOverlayView transitionView = transition.AddComponent<TransitionOverlayView>();
            GameObject busyCard = CreateObject("BusyCard", transition.transform);
            RectTransform busyCardRect = busyCard.GetComponent<RectTransform>();
            busyCardRect.anchorMin = new Vector2(0.5f, 0.5f);
            busyCardRect.anchorMax = new Vector2(0.5f, 0.5f);
            busyCardRect.pivot = new Vector2(0.5f, 0.5f);
            busyCardRect.anchoredPosition = Vector2.zero;
            busyCardRect.sizeDelta = new Vector2(520f, 120f);
            Image busyCardImage = busyCard.AddComponent<Image>();
            busyCardImage.color = s_Theme.cardBackground;
            busyCardImage.raycastTarget = false;
            ApplyRounded(busyCardImage, s_Theme.cardSprite);
            TMP_Text busyCardText = CreateText("BusyCardText", busyCard.transform, "Applying pipeline…", TextStyle.Hud);
            Stretch(busyCardText.rectTransform);
            busyCardText.alignment = TextAlignmentOptions.Center;
            SetObjectReference(transitionView, "group", transitionGroup);
            SetObjectReference(transitionView, "reasonText", busyCardText);
            transition.SetActive(false);

            GameObject confirm = CreateObject("ConfirmDialog", safeRoot);
            Stretch(confirm.GetComponent<RectTransform>());
            CanvasGroup confirmGroup = confirm.AddComponent<CanvasGroup>();
            Image confirmDim = confirm.AddComponent<Image>();
            confirmDim.color = s_Theme.confirmOverlay;
            ConfirmDialogView confirmView = confirm.AddComponent<ConfirmDialogView>();

            GameObject cardObject = CreateObject("Card", confirm.transform);
            RectTransform cardRect = cardObject.GetComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0.5f, 0.5f);
            cardRect.anchorMax = new Vector2(0.5f, 0.5f);
            cardRect.pivot = new Vector2(0.5f, 0.5f);
            cardRect.anchoredPosition = Vector2.zero;
            cardRect.sizeDelta = new Vector2(UiConstants.DefaultConfirmWidth, UiConstants.DefaultConfirmHeight);
            Image cardImage = cardObject.AddComponent<Image>();
            cardImage.color = s_Theme.cardBackground;
            ApplyRounded(cardImage, s_Theme.cardSprite);
            VerticalLayoutGroup cardLayout = cardObject.AddComponent<VerticalLayoutGroup>();
            cardLayout.childControlWidth = true;
            cardLayout.childControlHeight = true;
            cardLayout.childForceExpandWidth = true;
            cardLayout.childForceExpandHeight = false;
            cardLayout.spacing = Spacing * 1.25f;
            cardLayout.padding = Padded(Spacing * 2f, Spacing * 1.75f);
            TMP_Text confirmTitle = CreateText("Title", cardObject.transform, "确认", TextStyle.Title);
            confirmTitle.alignment = TextAlignmentOptions.Center;
            SetPreferredHeight(confirmTitle.gameObject, RowHeight * 0.65f);
            TMP_Text confirmMessage = CreateText("Message", cardObject.transform, string.Empty, TextStyle.Body);
            confirmMessage.alignment = TextAlignmentOptions.Center;
            SetPreferredHeight(confirmMessage.gameObject, RowHeight);
            GameObject confirmButtons = CreateObject("Buttons", cardObject.transform);
            HorizontalLayoutGroup confirmButtonLayout = confirmButtons.AddComponent<HorizontalLayoutGroup>();
            confirmButtonLayout.childControlWidth = true;
            confirmButtonLayout.childControlHeight = true;
            confirmButtonLayout.childForceExpandWidth = true;
            confirmButtonLayout.childForceExpandHeight = true;
            confirmButtonLayout.spacing = Spacing * 1.5f;
            LayoutElement confirmButtonsElement = confirmButtons.AddComponent<LayoutElement>();
            confirmButtonsElement.minHeight = FieldHeight;
            confirmButtonsElement.preferredHeight = FieldHeight;
            confirmButtonsElement.flexibleHeight = 0f;
            Button cancel = CreateButtonLocalized("CancelButton", confirmButtons.transform, "取消", "Cancel", TextStyle.Button);
            Button confirmButton = CreateButtonLocalized("ConfirmButton", confirmButtons.transform, "确认", "Confirm", TextStyle.Button);
            SetObjectReference(confirmView, "group", confirmGroup);
            SetObjectReference(confirmView, "card", cardRect);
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
            SetObjectReference(panelView, "presetChipText", presetChip);
            SetObjectReference(panelView, "closeButton", closeButton);
            SetObjectReference(panelView, "languageButton", languageButton);
            SetObjectReference(panelView, "languageButtonLabel", languageButtonLabel);

            ResponsiveLayoutController controller = root.AddComponent<ResponsiveLayoutController>();
            UiViewportWatcher watcher = root.AddComponent<UiViewportWatcher>();
            SetObjectReference(controller, "safeRoot", safeRoot);
            SetObjectReference(controller, "debugPanel", panelRect);
            SetObjectReference(controller, "debugPanelView", panelView);
            SetObjectReference(controller, "floatingBall", floatingBall);
            SetObjectReference(controller, "canvasScaler", scaler);
            SetObjectReference(controller, "confirmDialog", confirmView);
            SetObjectReference(controller, "toastLayer", toastLayerRect);
            SetObjectReference(watcher, "controller", controller);
            resizeLeft.SetReferences(controller, canvas);
            resizeBottom.SetReferences(controller, canvas);
            resizeCorner.SetReferences(controller, canvas);
            headerDrag.SetReferences(controller, canvas);
            ToolsPageView toolsView = pages[4] != null ? pages[4].GetComponent<ToolsPageView>() : null;
            if (toolsView != null)
                toolsView.ConfigureLayoutController(controller);

            SetObjectReference(bootstrap, "featureCoverage", AssetDatabase.LoadAssetAtPath<FeatureCoverageAsset>(CoverageAssetPath));
            SetBool(bootstrap, "installOnAwake", true);
            SetObjectReference(pages[4], confirmView, perfHudView, toastView);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        }

        private static void SetObjectReference(GameObject pageObject, ConfirmDialogView confirm, PerfHudView hud, ToastView toast)
        {
            ToolsPageView tools = pageObject != null ? pageObject.GetComponent<ToolsPageView>() : null;
            if (tools == null)
                return;
            SetObjectReference(tools, "confirmDialog", confirm);
            SetObjectReference(tools, "perfHud", hud);
            SetObjectReference(tools, "toast", toast);
        }

        private static GameObject BuildQualityPage(Transform parent)
        {
            GameObject page = CreatePageRoot("QualityPage", parent);
            ScrollRect scroll = AddVerticalScroll(page, Spacing * 2f, Spacing);
            RectTransform content = scroll.content;
            QualityPageView view = page.AddComponent<QualityPageView>();

            GameObject card = CreateCard("CurrentCard", content, RowHeight * 2.35f);
            VerticalLayoutGroup cardLayout = card.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(cardLayout, Spacing, Padded(Spacing * 1.5f, Spacing));
            TMP_Text cardTitle = CreateLocalizedText("CardTitle", card.transform, "当前配置", "Current Configuration", TextStyle.Body);
            TMP_Text currentPreset = CreateText("CurrentPresetText", card.transform, "当前预设: N/A", TextStyle.Body);
            TMP_Text currentAsset = CreateText("CurrentAssetText", card.transform, "绑定资产: N/A", TextStyle.Body);
            TMP_Text activePipeline = CreateText("ActivePipelineText", card.transform, "生效管线: N/A", TextStyle.Body);
            TMP_Text profile = CreateText("ProfileText", card.transform, "Profile", TextStyle.Caption);

            GameObject presetList = CreateObject("PresetList", content);
            ConfigureVerticalLayout(presetList.AddComponent<VerticalLayoutGroup>(), HalfSpacing, new RectOffset(0, 0, 0, 0));
            LayoutElement presetListLayout = presetList.AddComponent<LayoutElement>();
            presetListLayout.flexibleWidth = 1f;

            GameObject templates = CreateTemplatesRoot(page.transform);
            GameObject rowTemplate = CreateObject("PresetRowTemplate", templates.transform);
            RectTransform rowRect = rowTemplate.GetComponent<RectTransform>();
            rowRect.sizeDelta = new Vector2(600f, RowHeight);
            LayoutElement rowTemplateElement = rowTemplate.AddComponent<LayoutElement>();
            rowTemplateElement.minHeight = RowHeight;
            rowTemplateElement.preferredHeight = RowHeight;
            rowTemplateElement.flexibleWidth = 1f;
            rowTemplateElement.flexibleHeight = 0f;
            Image rowBackground = rowTemplate.AddComponent<Image>();
            rowBackground.color = s_Theme.rowBackground;
            ApplyRounded(rowBackground, s_Theme.cardSprite);
            Button rowButton = rowTemplate.AddComponent<Button>();
            rowButton.targetGraphic = rowBackground;
            HorizontalLayoutGroup rowLayout = rowTemplate.AddComponent<HorizontalLayoutGroup>();
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = false;
            rowLayout.childForceExpandHeight = true;
            rowLayout.padding = Padded(Spacing * 1.5f, HalfSpacing);
            rowLayout.spacing = Spacing;
            TMP_Text nameText = CreateText("NameText", rowTemplate.transform, "Low", TextStyle.Body);
            SetFlexibleWidth(nameText.gameObject, 1f);
            TMP_Text assetText = CreateText("AssetText", rowTemplate.transform, "HDRP Performant", TextStyle.Body);
            SetFlexibleWidth(assetText.gameObject, 1.4f);
            TMP_Text badgeText = CreateText("BadgeText", rowTemplate.transform, "当前", TextStyle.Caption);
            SetPreferredWidth(badgeText.gameObject, RowHeight);
            PresetRowView rowView = rowTemplate.AddComponent<PresetRowView>();
            SetObjectReference(rowView, "button", rowButton);
            SetObjectReference(rowView, "background", rowBackground);
            SetObjectReference(rowView, "nameText", nameText);
            SetObjectReference(rowView, "assetText", assetText);
            SetObjectReference(rowView, "badgeText", badgeText);
            SetColor(rowView, "normalColor", s_Theme.rowBackground);
            SetColor(rowView, "activeColor", s_Theme.rowActiveBackground);
            rowTemplate.SetActive(false);

            SetObjectReference(view, "currentPresetText", currentPreset);
            SetObjectReference(view, "currentAssetText", currentAsset);
            SetObjectReference(view, "activePipelineText", activePipeline);
            SetObjectReference(view, "profileText", profile);
            SetObjectReference(view, "presetList", presetList.GetComponent<RectTransform>());
            SetObjectReference(view, "presetRowTemplate", rowView);
            return page;
        }

        private static GameObject BuildDisplayPage(Transform parent)
        {
            GameObject page = CreatePageRoot("DisplayPage", parent);
            ScrollRect scroll = AddVerticalScroll(page, Spacing * 2f, Spacing * 1.5f);
            RectTransform content = scroll.content;
            DisplayPageView view = page.AddComponent<DisplayPageView>();

            TMP_Dropdown frameRateDropdown = CreateDropdownRow(content, "FrameRateRow", "目标帧率", "Target FPS");
            TMP_Text frameRateHint = CreateLocalizedText("FrameRateHint", content,
                "vSyncCount > 0 时目标帧率可能被垂直同步覆盖",
                "Target FPS may be overridden by vSync when vSyncCount > 0",
                TextStyle.Caption);

            TMP_Dropdown vsyncDropdown = CreateDropdownRow(content, "VSyncRow", "VSync", "VSync");
            TMP_Dropdown fullScreenDropdown = CreateDropdownRow(content, "FullScreenModeRow", "全屏模式", "Fullscreen Mode");

            GameObject quickRow = CreateObject("ResolutionQuickRow", content);
            HorizontalLayoutGroup quickLayout = quickRow.AddComponent<HorizontalLayoutGroup>();
            quickLayout.childControlWidth = true;
            quickLayout.childControlHeight = true;
            quickLayout.childForceExpandWidth = true;
            quickLayout.childForceExpandHeight = true;
            quickLayout.spacing = Spacing;
            LayoutElement quickElement = quickRow.AddComponent<LayoutElement>();
            quickElement.minHeight = FieldHeight;
            quickElement.preferredHeight = FieldHeight;
            quickElement.flexibleHeight = 0f;
            Button nativeButton = CreateFlexibleButtonLocalized("NativeButton", quickRow.transform, "原生", "Native");
            Button res1920 = CreateFlexibleButton("Res1920Button", quickRow.transform, "1920×1080");
            Button res1600 = CreateFlexibleButton("Res1600Button", quickRow.transform, "1600×900");
            Button res1280 = CreateFlexibleButton("Res1280Button", quickRow.transform, "1280×720");

            GameObject customRow = CreateObject("CustomResolutionRow", content);
            Transform customLabelHost;
            Transform customControlsHost;
            SetupTwoLineRow(customRow, 140f, 140f, -1f, out customLabelHost, out customControlsHost);
            TMP_Text customLabel = CreateLocalizedText("CustomLabel", customLabelHost, "自定义宽高", "Custom Size", TextStyle.Body);
            Stretch(customLabel.rectTransform);
            customLabel.alignment = TextAlignmentOptions.MidlineLeft;
            TMP_InputField widthInput = CreateInputField("CustomWidthInput", customControlsHost, "1920");
            SetFlexibleWidth(widthInput.gameObject, 1f);
            TMP_InputField heightInput = CreateInputField("CustomHeightInput", customControlsHost, "1080");
            SetFlexibleWidth(heightInput.gameObject, 1f);

            TMP_Text validationText = CreateText("ValidationText", content, string.Empty, TextStyle.Caption);
            validationText.color = s_Theme.accent;
            validationText.gameObject.SetActive(false);

            TMP_Dropdown resolutionDropdown = CreateDropdownRow(content, "ResolutionListRow", "分辨率列表", "Resolution List");

            TMP_Text actualState = CreateText("ActualStateReadout", content, "当前: N/A", TextStyle.Body);
            TMP_Text hint = CreateLocalizedText("HintText", content,
                "Apply Display 将应用全屏模式与选定分辨率",
                "Apply Display applies the fullscreen mode and selected resolution",
                TextStyle.Caption);

            Button applyButton = CreateButtonLocalized("ApplyDisplayButton", content, "应用显示", "Apply Display", TextStyle.Button);
            SetPreferredHeight(applyButton.gameObject, FieldHeight);

            SetObjectReference(view, "frameRateDropdown", frameRateDropdown);
            SetObjectReference(view, "vsyncDropdown", vsyncDropdown);
            SetObjectReference(view, "fullScreenDropdown", fullScreenDropdown);
            SetObjectReference(view, "resolutionDropdown", resolutionDropdown);
            SetObjectReference(view, "nativeButton", nativeButton);
            SetObjectReference(view, "res1920Button", res1920);
            SetObjectReference(view, "res1600Button", res1600);
            SetObjectReference(view, "res1280Button", res1280);
            SetObjectReference(view, "customWidthInput", widthInput);
            SetObjectReference(view, "customHeightInput", heightInput);
            SetObjectReference(view, "validationText", validationText);
            SetObjectReference(view, "actualStateText", actualState);
            SetObjectReference(view, "applyDisplayButton", applyButton);
            return page;
        }

        private static GameObject BuildPipelinePage(Transform parent)
        {
            GameObject page = CreatePageRoot("PipelinePage", parent);
            VerticalLayoutGroup pageLayout = page.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(pageLayout, Spacing, Padded(Spacing * 1.5f, Spacing * 1.5f));
            pageLayout.childForceExpandHeight = false;
            PipelinePageView view = page.AddComponent<PipelinePageView>();

            GameObject card = CreateCard("AssetCard", page.transform, RowHeight * 1.7f);
            VerticalLayoutGroup cardLayout = card.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(cardLayout, HalfSpacing, Padded(Spacing * 1.5f, Spacing));
            TMP_Text assetName = CreateText("AssetNameText", card.transform, "HDRP Asset", TextStyle.Body);
            TMP_Text assetMeta = CreateText("AssetMetaText", card.transform, "ID: -", TextStyle.Caption);
            TMP_Text coverageHint = CreateText("CoverageHintText", card.transform, "Feature Coverage: -", TextStyle.Caption);

            GameObject scrollObject = CreateObject("FieldScroll", page.transform);
            LayoutElement scrollElement = scrollObject.AddComponent<LayoutElement>();
            scrollElement.flexibleHeight = 1f;
            scrollElement.flexibleWidth = 1f;
            ScrollRect scroll = ConfigureVerticalScroll(scrollObject, HalfSpacing, new RectOffset(0, 0, 0, 0));
            RectTransform treeContainer = scroll.content;
            InspectorTreeView tree = scrollObject.AddComponent<InspectorTreeView>();
            SetObjectReference(tree, "container", treeContainer);

            GameObject footer = CreateObject("PipelineFooter", page.transform);
            RectTransform footerRect = footer.GetComponent<RectTransform>();
            footerRect.sizeDelta = new Vector2(0f, UiConstants.DefaultFooterHeight);
            LayoutElement footerElement = footer.AddComponent<LayoutElement>();
            footerElement.minHeight = UiConstants.DefaultFooterHeight;
            footerElement.preferredHeight = UiConstants.DefaultFooterHeight;
            footerElement.flexibleHeight = 0f;
            HorizontalLayoutGroup footerLayout = footer.AddComponent<HorizontalLayoutGroup>();
            footerLayout.childControlWidth = true;
            footerLayout.childControlHeight = true;
            footerLayout.childForceExpandWidth = false;
            footerLayout.childForceExpandHeight = false;
            footerLayout.spacing = Spacing;
            TMP_Text pendingLabel = CreateText("PendingLabel", footer.transform, "无待应用修改", TextStyle.Body);
            SetFlexibleWidth(pendingLabel.gameObject, 1f);
            Button applyButton = CreateButton("ApplyButton", footer.transform, "应用 (0)", TextStyle.Button);
            SetPreferredWidth(applyButton.gameObject, 110f);
            SetPreferredHeight(applyButton.gameObject, FieldHeight);
            TMP_Text applyLabel = applyButton.GetComponentInChildren<TMP_Text>(true);
            Button resetButton = CreateButtonLocalized("ResetButton", footer.transform, "重置", "Reset", TextStyle.Button);
            SetPreferredWidth(resetButton.gameObject, 96f);
            SetPreferredHeight(resetButton.gameObject, FieldHeight);
            Button restoreButton = CreateButtonLocalized("RestoreButton", footer.transform, "恢复原始", "Restore", TextStyle.Button);
            SetPreferredWidth(restoreButton.gameObject, 96f);
            SetPreferredHeight(restoreButton.gameObject, FieldHeight);

            GameObject templates = CreateTemplatesRoot(page.transform);

            GameObject groupTemplate = CreateObject("GroupHeaderTemplate", templates.transform);
            Image groupBg = groupTemplate.AddComponent<Image>();
            groupBg.color = s_Theme.groupHeaderBackground;
            ApplyRounded(groupBg, s_Theme.cardSprite);
            Button groupButton = groupTemplate.AddComponent<Button>();
            groupButton.targetGraphic = groupBg;
            LayoutElement groupElement = groupTemplate.AddComponent<LayoutElement>();
            groupElement.minHeight = FieldHeight;
            groupElement.preferredHeight = FieldHeight;
            groupElement.flexibleHeight = 0f;
            TMP_Text arrowText = CreateText("ArrowText", groupTemplate.transform, "▶", TextStyle.Body);
            TMP_Text titleText = CreateText("TitleText", groupTemplate.transform, "Group", TextStyle.Body);
            TMP_Text countText = CreateText("CountText", groupTemplate.transform, "(0)", TextStyle.Caption);
            TMP_Text dirtyDot = CreateText("DirtyDot", groupTemplate.transform, "●", TextStyle.Body);
            SetupGroupHeaderLayout(groupTemplate, arrowText, titleText, countText, dirtyDot);
            InspectorGroupView groupView = groupTemplate.AddComponent<InspectorGroupView>();
            SetObjectReference(groupView, "headerButton", groupButton);
            SetObjectReference(groupView, "arrowText", arrowText);
            SetObjectReference(groupView, "titleText", titleText);
            SetObjectReference(groupView, "countText", countText);
            SetObjectReference(groupView, "dirtyDot", dirtyDot);
            groupTemplate.SetActive(false);

            GameObject boolTemplate = CreateObject("BoolRowTemplate", templates.transform);
            Transform boolLabelHost;
            Transform boolControlsHost;
            SetupTwoLineRow(boolTemplate, -1f, -1f, 1.2f, out boolLabelHost, out boolControlsHost);
            TMP_Text boolLabel = CreateText("LabelText", boolLabelHost, "Feature", TextStyle.Body);
            Stretch(boolLabel.rectTransform);
            boolLabel.alignment = TextAlignmentOptions.MidlineLeft;
            Button boolToggle = CreateButton("ToggleButton", boolControlsHost, "□", TextStyle.Button);
            SetPreferredWidth(boolToggle.gameObject, FieldHeight);
            TMP_Text boolValueText = boolToggle.GetComponentInChildren<TMP_Text>(true);
            TMP_Text boolDirtyDot = CreateText("DirtyDot", boolControlsHost, "●", TextStyle.Body);
            SetPreferredWidth(boolDirtyDot.gameObject, 20f);
            TMP_Text boolReason = CreateText("ReasonText", boolControlsHost, string.Empty, TextStyle.Caption);
            SetFlexibleWidth(boolReason.gameObject, 1f);
            InspectorBoolFieldView boolView = boolTemplate.AddComponent<InspectorBoolFieldView>();
            SetObjectReference(boolView, "labelText", boolLabel);
            SetObjectReference(boolView, "valueText", boolValueText);
            SetObjectReference(boolView, "toggleButton", boolToggle);
            SetObjectReference(boolView, "dirtyDot", boolDirtyDot);
            SetObjectReference(boolView, "reasonText", boolReason);
            boolTemplate.SetActive(false);

            GameObject enumTemplate = CreateObject("EnumRowTemplate", templates.transform);
            Transform enumLabelHost;
            Transform enumControlsHost;
            SetupTwoLineRow(enumTemplate, -1f, -1f, 1.2f, out enumLabelHost, out enumControlsHost);
            TMP_Text enumLabel = CreateText("LabelText", enumLabelHost, "Field", TextStyle.Body);
            Stretch(enumLabel.rectTransform);
            enumLabel.alignment = TextAlignmentOptions.MidlineLeft;
            TMP_Dropdown enumDropdown = CreateDropdown("Dropdown", enumControlsHost);
            SetFlexibleWidth(enumDropdown.gameObject, 1f);
            TMP_Text enumDirtyDot = CreateText("DirtyDot", enumControlsHost, "●", TextStyle.Body);
            SetPreferredWidth(enumDirtyDot.gameObject, 20f);
            TMP_Text enumReason = CreateText("ReasonText", enumControlsHost, string.Empty, TextStyle.Caption);
            SetFlexibleWidth(enumReason.gameObject, 1f);
            InspectorEnumFieldView enumView = enumTemplate.AddComponent<InspectorEnumFieldView>();
            SetObjectReference(enumView, "labelText", enumLabel);
            SetObjectReference(enumView, "dropdown", enumDropdown);
            SetObjectReference(enumView, "dirtyDot", enumDirtyDot);
            SetObjectReference(enumView, "reasonText", enumReason);
            enumTemplate.SetActive(false);

            GameObject numberTemplate = CreateObject("NumberRowTemplate", templates.transform);
            Transform numberLabelHost;
            Transform numberControlsHost;
            SetupTwoLineRow(numberTemplate, -1f, -1f, 1.2f, out numberLabelHost, out numberControlsHost);
            TMP_Text numberLabel = CreateText("LabelText", numberLabelHost, "Field", TextStyle.Body);
            Stretch(numberLabel.rectTransform);
            numberLabel.alignment = TextAlignmentOptions.MidlineLeft;
            TMP_InputField numberInput = CreateInputField("InputField", numberControlsHost, "0");
            SetFlexibleWidth(numberInput.gameObject, 1f);
            TMP_Text numberDirtyDot = CreateText("DirtyDot", numberControlsHost, "●", TextStyle.Body);
            SetPreferredWidth(numberDirtyDot.gameObject, 20f);
            TMP_Text numberReason = CreateText("ReasonText", numberControlsHost, string.Empty, TextStyle.Caption);
            SetFlexibleWidth(numberReason.gameObject, 1f);
            TMP_Text numberValidation = CreateText("ValidationText", numberControlsHost, string.Empty, TextStyle.Caption);
            numberValidation.color = s_Theme.accent;
            SetFlexibleWidth(numberValidation.gameObject, 1f);
            numberValidation.gameObject.SetActive(false);
            InspectorNumberFieldView numberView = numberTemplate.AddComponent<InspectorNumberFieldView>();
            SetObjectReference(numberView, "labelText", numberLabel);
            SetObjectReference(numberView, "inputField", numberInput);
            SetObjectReference(numberView, "dirtyDot", numberDirtyDot);
            SetObjectReference(numberView, "reasonText", numberReason);
            SetObjectReference(numberView, "validationText", numberValidation);
            numberTemplate.SetActive(false);

            GameObject readOnlyTemplate = CreateObject("ReadOnlyRowTemplate", templates.transform);
            Transform readOnlyLabelHost;
            Transform readOnlyControlsHost;
            SetupTwoLineRow(readOnlyTemplate, -1f, -1f, 1.2f, out readOnlyLabelHost, out readOnlyControlsHost);
            TMP_Text readOnlyLabel = CreateText("LabelText", readOnlyLabelHost, "Field", TextStyle.Body);
            Stretch(readOnlyLabel.rectTransform);
            readOnlyLabel.alignment = TextAlignmentOptions.MidlineLeft;
            TMP_Text readOnlyValue = CreateText("ValueText", readOnlyControlsHost, "N/A", TextStyle.Body);
            SetFlexibleWidth(readOnlyValue.gameObject, 1f);
            TMP_Text readOnlyReason = CreateText("ReasonText", readOnlyControlsHost, "只读", TextStyle.Caption);
            SetFlexibleWidth(readOnlyReason.gameObject, 1f);
            InspectorReadOnlyFieldView readOnlyView = readOnlyTemplate.AddComponent<InspectorReadOnlyFieldView>();
            SetObjectReference(readOnlyView, "labelText", readOnlyLabel);
            SetObjectReference(readOnlyView, "valueText", readOnlyValue);
            SetObjectReference(readOnlyView, "reasonText", readOnlyReason);
            readOnlyTemplate.SetActive(false);

            SetObjectReference(tree, "groupTemplate", groupView);
            SetObjectReference(tree, "boolTemplate", boolView);
            SetObjectReference(tree, "enumTemplate", enumView);
            SetObjectReference(tree, "numberTemplate", numberView);
            SetObjectReference(tree, "readOnlyTemplate", readOnlyView);

            SetObjectReference(view, "assetNameText", assetName);
            SetObjectReference(view, "assetMetaText", assetMeta);
            SetObjectReference(view, "coverageHintText", coverageHint);
            SetObjectReference(view, "tree", tree);
            SetObjectReference(view, "pendingLabelText", pendingLabel);
            SetObjectReference(view, "applyButton", applyButton);
            SetObjectReference(view, "applyButtonLabel", applyLabel);
            SetObjectReference(view, "resetButton", resetButton);
            SetObjectReference(view, "restoreButton", restoreButton);
            return page;
        }

        private static GameObject BuildVolumePage(Transform parent)
        {
            GameObject page = CreatePageRoot("VolumePage", parent);
            VerticalLayoutGroup pageLayout = page.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(pageLayout, Spacing, Padded(Spacing * 1.5f, Spacing * 1.5f));
            pageLayout.childForceExpandHeight = false;
            VolumePageView view = page.AddComponent<VolumePageView>();

            GameObject card = CreateCard("VolumeSummaryCard", page.transform, RowHeight * 1.45f);
            VerticalLayoutGroup cardLayout = card.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(cardLayout, HalfSpacing, Padded(Spacing * 1.5f, Spacing));
            TMP_Text summary = CreateText("SummaryText", card.transform, "0 个 Volume · 0 个已修改", TextStyle.Body);
            TMP_Text hint = CreateLocalizedText("HintText", card.transform,
                "扫描场景全部 Volume（含禁用）；修改即时生效，仅作用于运行时副本，不写回资产。",
                "Scans all scene Volumes (including disabled). Edits apply immediately to a runtime copy and never write assets.",
                TextStyle.Caption);

            GameObject scrollObject = CreateObject("VolumeScroll", page.transform);
            LayoutElement scrollElement = scrollObject.AddComponent<LayoutElement>();
            scrollElement.flexibleHeight = 1f;
            scrollElement.flexibleWidth = 1f;
            ScrollRect scroll = ConfigureVerticalScroll(scrollObject, HalfSpacing, new RectOffset(0, 0, 0, 0));
            RectTransform treeContainer = scroll.content;
            VolumeTreeView tree = scrollObject.AddComponent<VolumeTreeView>();
            SetObjectReference(tree, "container", treeContainer);

            GameObject footer = CreateObject("VolumeFooter", page.transform);
            RectTransform footerRect = footer.GetComponent<RectTransform>();
            footerRect.sizeDelta = new Vector2(0f, UiConstants.DefaultFooterHeight);
            LayoutElement footerElement = footer.AddComponent<LayoutElement>();
            footerElement.minHeight = UiConstants.DefaultFooterHeight;
            footerElement.preferredHeight = UiConstants.DefaultFooterHeight;
            footerElement.flexibleHeight = 0f;
            HorizontalLayoutGroup footerLayout = footer.AddComponent<HorizontalLayoutGroup>();
            footerLayout.childControlWidth = true;
            footerLayout.childControlHeight = true;
            footerLayout.childForceExpandWidth = false;
            footerLayout.childForceExpandHeight = false;
            footerLayout.spacing = Spacing;
            TMP_Text pendingLabel = CreateText("PendingLabel", footer.transform, "未修改", TextStyle.Body);
            SetFlexibleWidth(pendingLabel.gameObject, 1f);
            Button restoreButton = CreateButtonLocalized("RestoreVolumeButton", footer.transform, "恢复原始", "Restore", TextStyle.Button);
            SetPreferredWidth(restoreButton.gameObject, 110f);
            SetPreferredHeight(restoreButton.gameObject, FieldHeight);

            GameObject templates = CreateTemplatesRoot(page.transform);

            GameObject groupTemplate = CreateObject("GroupHeaderTemplate", templates.transform);
            Image groupBg = groupTemplate.AddComponent<Image>();
            groupBg.color = s_Theme.groupHeaderBackground;
            ApplyRounded(groupBg, s_Theme.cardSprite);
            Button groupButton = groupTemplate.AddComponent<Button>();
            groupButton.targetGraphic = groupBg;
            LayoutElement groupElement = groupTemplate.AddComponent<LayoutElement>();
            groupElement.minHeight = FieldHeight;
            groupElement.preferredHeight = FieldHeight;
            groupElement.flexibleHeight = 0f;
            TMP_Text arrowText = CreateText("ArrowText", groupTemplate.transform, "▶", TextStyle.Body);
            TMP_Text titleText = CreateText("TitleText", groupTemplate.transform, "Volume", TextStyle.Body);
            TMP_Text countText = CreateText("CountText", groupTemplate.transform, "(0)", TextStyle.Caption);
            TMP_Text dirtyDot = CreateText("DirtyDot", groupTemplate.transform, "●", TextStyle.Body);
            SetupGroupHeaderLayout(groupTemplate, arrowText, titleText, countText, dirtyDot);
            InspectorGroupView groupView = groupTemplate.AddComponent<InspectorGroupView>();
            SetObjectReference(groupView, "headerButton", groupButton);
            SetObjectReference(groupView, "arrowText", arrowText);
            SetObjectReference(groupView, "titleText", titleText);
            SetObjectReference(groupView, "countText", countText);
            SetObjectReference(groupView, "dirtyDot", dirtyDot);
            groupTemplate.SetActive(false);

            GameObject boolTemplate = CreateObject("BoolRowTemplate", templates.transform);
            Transform boolLabelHost;
            Transform boolControlsHost;
            SetupTwoLineRow(boolTemplate, -1f, -1f, 1.2f, out boolLabelHost, out boolControlsHost);
            TMP_Text boolLabel = CreateText("LabelText", boolLabelHost, "Feature", TextStyle.Body);
            Stretch(boolLabel.rectTransform);
            boolLabel.alignment = TextAlignmentOptions.MidlineLeft;
            Button boolToggle = CreateButton("ToggleButton", boolControlsHost, "□", TextStyle.Button);
            SetPreferredWidth(boolToggle.gameObject, FieldHeight);
            TMP_Text boolValueText = boolToggle.GetComponentInChildren<TMP_Text>(true);
            TMP_Text boolDirtyDot = CreateText("DirtyDot", boolControlsHost, "●", TextStyle.Body);
            SetPreferredWidth(boolDirtyDot.gameObject, 20f);
            TMP_Text boolReason = CreateText("ReasonText", boolControlsHost, string.Empty, TextStyle.Caption);
            SetFlexibleWidth(boolReason.gameObject, 1f);
            InspectorBoolFieldView boolView = boolTemplate.AddComponent<InspectorBoolFieldView>();
            SetObjectReference(boolView, "labelText", boolLabel);
            SetObjectReference(boolView, "valueText", boolValueText);
            SetObjectReference(boolView, "toggleButton", boolToggle);
            SetObjectReference(boolView, "dirtyDot", boolDirtyDot);
            SetObjectReference(boolView, "reasonText", boolReason);
            boolTemplate.SetActive(false);

            GameObject enumTemplate = CreateObject("EnumRowTemplate", templates.transform);
            Transform enumLabelHost;
            Transform enumControlsHost;
            SetupTwoLineRow(enumTemplate, -1f, -1f, 1.2f, out enumLabelHost, out enumControlsHost);
            TMP_Text enumLabel = CreateText("LabelText", enumLabelHost, "Field", TextStyle.Body);
            Stretch(enumLabel.rectTransform);
            enumLabel.alignment = TextAlignmentOptions.MidlineLeft;
            TMP_Dropdown enumDropdown = CreateDropdown("Dropdown", enumControlsHost);
            SetFlexibleWidth(enumDropdown.gameObject, 1f);
            TMP_Text enumDirtyDot = CreateText("DirtyDot", enumControlsHost, "●", TextStyle.Body);
            SetPreferredWidth(enumDirtyDot.gameObject, 20f);
            TMP_Text enumReason = CreateText("ReasonText", enumControlsHost, string.Empty, TextStyle.Caption);
            SetFlexibleWidth(enumReason.gameObject, 1f);
            InspectorEnumFieldView enumView = enumTemplate.AddComponent<InspectorEnumFieldView>();
            SetObjectReference(enumView, "labelText", enumLabel);
            SetObjectReference(enumView, "dropdown", enumDropdown);
            SetObjectReference(enumView, "dirtyDot", enumDirtyDot);
            SetObjectReference(enumView, "reasonText", enumReason);
            enumTemplate.SetActive(false);

            GameObject numberTemplate = CreateObject("NumberRowTemplate", templates.transform);
            Transform numberLabelHost;
            Transform numberControlsHost;
            SetupTwoLineRow(numberTemplate, -1f, -1f, 1.2f, out numberLabelHost, out numberControlsHost);
            TMP_Text numberLabel = CreateText("LabelText", numberLabelHost, "Field", TextStyle.Body);
            Stretch(numberLabel.rectTransform);
            numberLabel.alignment = TextAlignmentOptions.MidlineLeft;
            TMP_InputField numberInput = CreateInputField("InputField", numberControlsHost, "0");
            SetFlexibleWidth(numberInput.gameObject, 1f);
            TMP_Text numberDirtyDot = CreateText("DirtyDot", numberControlsHost, "●", TextStyle.Body);
            SetPreferredWidth(numberDirtyDot.gameObject, 20f);
            TMP_Text numberReason = CreateText("ReasonText", numberControlsHost, string.Empty, TextStyle.Caption);
            SetFlexibleWidth(numberReason.gameObject, 1f);
            TMP_Text numberValidation = CreateText("ValidationText", numberControlsHost, string.Empty, TextStyle.Caption);
            numberValidation.color = s_Theme.accent;
            SetFlexibleWidth(numberValidation.gameObject, 1f);
            numberValidation.gameObject.SetActive(false);
            InspectorNumberFieldView numberView = numberTemplate.AddComponent<InspectorNumberFieldView>();
            SetObjectReference(numberView, "labelText", numberLabel);
            SetObjectReference(numberView, "inputField", numberInput);
            SetObjectReference(numberView, "dirtyDot", numberDirtyDot);
            SetObjectReference(numberView, "reasonText", numberReason);
            SetObjectReference(numberView, "validationText", numberValidation);
            numberTemplate.SetActive(false);

            GameObject readOnlyTemplate = CreateObject("ReadOnlyRowTemplate", templates.transform);
            Transform readOnlyLabelHost;
            Transform readOnlyControlsHost;
            SetupTwoLineRow(readOnlyTemplate, -1f, -1f, 1.2f, out readOnlyLabelHost, out readOnlyControlsHost);
            TMP_Text readOnlyLabel = CreateText("LabelText", readOnlyLabelHost, "Field", TextStyle.Body);
            Stretch(readOnlyLabel.rectTransform);
            readOnlyLabel.alignment = TextAlignmentOptions.MidlineLeft;
            TMP_Text readOnlyValue = CreateText("ValueText", readOnlyControlsHost, "N/A", TextStyle.Body);
            SetFlexibleWidth(readOnlyValue.gameObject, 1f);
            TMP_Text readOnlyReason = CreateText("ReasonText", readOnlyControlsHost, "只读", TextStyle.Caption);
            SetFlexibleWidth(readOnlyReason.gameObject, 1f);
            InspectorReadOnlyFieldView readOnlyView = readOnlyTemplate.AddComponent<InspectorReadOnlyFieldView>();
            SetObjectReference(readOnlyView, "labelText", readOnlyLabel);
            SetObjectReference(readOnlyView, "valueText", readOnlyValue);
            SetObjectReference(readOnlyView, "reasonText", readOnlyReason);
            readOnlyTemplate.SetActive(false);

            SetObjectReference(tree, "groupTemplate", groupView);
            SetObjectReference(tree, "boolTemplate", boolView);
            SetObjectReference(tree, "enumTemplate", enumView);
            SetObjectReference(tree, "numberTemplate", numberView);
            SetObjectReference(tree, "readOnlyTemplate", readOnlyView);

            SetObjectReference(view, "summaryText", summary);
            SetObjectReference(view, "hintText", hint);
            SetObjectReference(view, "tree", tree);
            SetObjectReference(view, "pendingLabelText", pendingLabel);
            SetObjectReference(view, "restoreButton", restoreButton);
            return page;
        }

        private static GameObject BuildToolsPage(Transform parent)
        {
            GameObject page = CreatePageRoot("ToolsPage", parent);
            ScrollRect scroll = AddVerticalScroll(page, Spacing * 2f, Spacing * 1.5f);
            RectTransform content = scroll.content;
            ToolsPageView view = page.AddComponent<ToolsPageView>();

            GameObject cameraSection = CreateCard("CameraToolsSection", content, FieldHeight * 2.6f);
            VerticalLayoutGroup cameraLayout = cameraSection.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(cameraLayout, HalfSpacing, Padded(Spacing * 1.5f, Spacing));
            TMP_Dropdown cameraDropdown = CreateDropdownRow(cameraSection.transform, "CameraRow", "相机", "Camera");
            GameObject cameraActions = CreateObject("CameraActions", cameraSection.transform);
            HorizontalLayoutGroup cameraActionsLayout = cameraActions.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(cameraActionsLayout, Spacing, new RectOffset(0, 0, 0, 0), true, true);
            SetPreferredHeight(cameraActions, FieldHeight);
            Button holdCameraButton = CreateButtonLocalized("HoldCameraButton", cameraActions.transform, "Hold Camera: 关", "Hold Camera: Off", TextStyle.Button);
            SetFlexibleWidth(holdCameraButton.gameObject, 1f);
            TMP_Text holdCameraLabel = holdCameraButton.GetComponentInChildren<TMP_Text>(true);
            Button screenshotButton = CreateButtonLocalized("ScreenshotButton", cameraActions.transform, "截图", "Screenshot", TextStyle.Button);
            SetFlexibleWidth(screenshotButton.gameObject, 1f);

            GameObject renderSection = CreateCard("RenderTogglesSection", content, FieldHeight * 3.6f);
            VerticalLayoutGroup renderLayout = renderSection.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(renderLayout, HalfSpacing, Padded(Spacing * 1.5f, Spacing));
            GameObject renderHeader = CreateObject("RenderTogglesHeader", renderSection.transform);
            HorizontalLayoutGroup renderHeaderLayout = renderHeader.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(renderHeaderLayout, Spacing, new RectOffset(0, 0, 0, 0), true, true);
            SetPreferredHeight(renderHeader, FieldHeight);
            TMP_Text renderTitle = CreateLocalizedText("RenderTogglesTitle", renderHeader.transform, "渲染开关", "Render Toggles", TextStyle.Body);
            SetFlexibleWidth(renderTitle.gameObject, 1f);
            GameObject renderActions = CreateObject("RenderTogglesActions", renderSection.transform);
            HorizontalLayoutGroup renderActionsLayout = renderActions.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(renderActionsLayout, Spacing, new RectOffset(0, 0, 0, 0), true, true);
            SetPreferredHeight(renderActions, FieldHeight);
            Button lodBiasToggle = CreateButton("LodBiasToggleButton", renderActions.transform, "LOD Bias: 关", TextStyle.Button);
            SetFlexibleWidth(lodBiasToggle.gameObject, 1f);
            TMP_Text lodBiasLabel = lodBiasToggle.GetComponentInChildren<TMP_Text>(true);
            Button lodCrossFadeToggle = CreateButton("LodCrossFadeToggleButton", renderActions.transform, "LOD Crossfade: 关", TextStyle.Button);
            SetFlexibleWidth(lodCrossFadeToggle.gameObject, 1f);
            TMP_Text lodCrossFadeLabel = lodCrossFadeToggle.GetComponentInChildren<TMP_Text>(true);
            TMP_Dropdown mipLevelLimitDropdown = CreateDropdownRow(renderSection.transform, "MipLevelLimitRow", "Mip 层级限制", "Mip Level Limit");

            GameObject perfSection = CreateCard("PerfSection", content, 0f);
            VerticalLayoutGroup perfLayout = perfSection.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(perfLayout, HalfSpacing, Padded(Spacing * 1.5f, Spacing));
            GameObject perfHeader = CreateObject("PerfHeader", perfSection.transform);
            HorizontalLayoutGroup perfHeaderLayout = perfHeader.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(perfHeaderLayout, Spacing, new RectOffset(0, 0, 0, 0), true, true);
            SetPreferredHeight(perfHeader, FieldHeight);
            TMP_Text perfTitle = CreateLocalizedText("PerfTitle", perfHeader.transform, "性能", "Performance", TextStyle.Body);
            SetFlexibleWidth(perfTitle.gameObject, 1f);
            Button hudToggle = CreateButton("PerfHudToggle", perfHeader.transform, "性能 HUD: 关", TextStyle.Button);
            SetPreferredWidth(hudToggle.gameObject, 150f);
            TMP_Text hudToggleLabel = hudToggle.GetComponentInChildren<TMP_Text>(true);
            TMP_Text perfText = CreateText("PerfText", perfSection.transform, "FPS: N/A", TextStyle.Caption);

            GameObject sysSection = CreateCard("SysInfoSection", content, RowHeight * 3.9f);
            VerticalLayoutGroup sysLayout = sysSection.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(sysLayout, HalfSpacing, Padded(Spacing * 1.5f, Spacing));
            GameObject sysHeader = CreateObject("SysInfoHeader", sysSection.transform);
            HorizontalLayoutGroup sysHeaderLayout = sysHeader.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(sysHeaderLayout, Spacing, new RectOffset(0, 0, 0, 0), true, true);
            SetPreferredHeight(sysHeader, FieldHeight);
            TMP_Text sysTitle = CreateLocalizedText("SysTitle", sysHeader.transform, "系统信息", "System Info", TextStyle.Body);
            SetFlexibleWidth(sysTitle.gameObject, 1f);
            Button copyButton = CreateButtonLocalized("CopyButton", sysHeader.transform, "复制", "Copy", TextStyle.Button);
            SetPreferredWidth(copyButton.gameObject, 96f);
            GameObject sysScrollObject = CreateObject("SysInfoScroll", sysSection.transform);
            SetFlexibleHeight(sysScrollObject, 1f);
            ScrollRect sysScroll = ConfigureVerticalScroll(sysScrollObject, 0f, new RectOffset(0, 0, 0, 0));
            TMP_Text sysInfoText = CreateText("SysInfoText", sysScroll.content, "N/A", TextStyle.Caption);

            GameObject logSection = CreateCard("LogSection", content, RowHeight * 2f);
            VerticalLayoutGroup logLayout = logSection.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(logLayout, HalfSpacing, Padded(Spacing * 1.5f, Spacing));
            GameObject logHeader = CreateObject("LogHeader", logSection.transform);
            HorizontalLayoutGroup logHeaderLayout = logHeader.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(logHeaderLayout, Spacing, new RectOffset(0, 0, 0, 0), true, true);
            SetPreferredHeight(logHeader, FieldHeight);
            TMP_Text logTitle = CreateLocalizedText("LogTitle", logHeader.transform, "日志", "Logs", TextStyle.Body);
            SetFlexibleWidth(logTitle.gameObject, 1f);
            Button exportButton = CreateButtonLocalized("ExportButton", logHeader.transform, "导出日志", "Export Logs", TextStyle.Button);
            SetPreferredWidth(exportButton.gameObject, 130f);
            TMP_Text exportStatus = CreateText("ExportStatusText", logSection.transform, "未导出", TextStyle.Caption);

            GameObject exitSection = CreateCard("ExitSection", content, FieldHeight * 1.7f);
            HorizontalLayoutGroup exitLayout = exitSection.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(exitLayout, Spacing, Padded(Spacing * 1.5f, Spacing), true, true);
            TMP_Text exitHint = CreateLocalizedText("ExitHint", exitSection.transform,
                "退出前恢复初始质量档、RP 设置与帧率/VSync",
                "Restores initial quality, RP settings, FPS and VSync on exit",
                TextStyle.Caption);
            SetFlexibleWidth(exitHint.gameObject, 1f);
            Button exitButton = CreateButtonLocalized("ExitButton", exitSection.transform, "退出游戏", "Exit Game", TextStyle.Button);
            SetPreferredWidth(exitButton.gameObject, 140f);
            Image exitImage = exitButton.GetComponent<Image>();
            if (exitImage != null)
                exitImage.color = s_Theme.dangerButtonBackground;

            GameObject sizeSection = CreateCard("WindowSizeSection", content, FieldHeight * 1.7f);
            HorizontalLayoutGroup sizeLayout = sizeSection.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(sizeLayout, Spacing, Padded(Spacing * 1.5f, Spacing), true, true);
            TMP_Text sizeHint = CreateLocalizedText("WindowSizeHint", sizeSection.transform,
                "拖拽面板左缘 / 下缘 / 左下角调整窗口尺寸",
                "Drag the panel's left edge, bottom edge or corner to resize",
                TextStyle.Caption);
            SetFlexibleWidth(sizeHint.gameObject, 1f);
            Button resetPanelSizeButton = CreateButtonLocalized("ResetPanelSizeButton", sizeSection.transform, "恢复默认尺寸", "Reset Size", TextStyle.Button);
            SetPreferredWidth(resetPanelSizeButton.gameObject, 140f);
            SetPreferredHeight(resetPanelSizeButton.gameObject, FieldHeight);

            SetObjectReference(view, "perfHudToggleButton", hudToggle);
            SetObjectReference(view, "perfHudToggleLabel", hudToggleLabel);
            SetObjectReference(view, "perfText", perfText);
            SetObjectReference(view, "copyButton", copyButton);
            SetObjectReference(view, "sysInfoText", sysInfoText);
            SetObjectReference(view, "exportButton", exportButton);
            SetObjectReference(view, "exportStatusText", exportStatus);
            SetObjectReference(view, "exitButton", exitButton);
            SetObjectReference(view, "resetPanelSizeButton", resetPanelSizeButton);
            SetObjectReference(view, "cameraDropdown", cameraDropdown);
            SetObjectReference(view, "holdCameraButton", holdCameraButton);
            SetObjectReference(view, "holdCameraLabel", holdCameraLabel);
            SetObjectReference(view, "screenshotButton", screenshotButton);
            SetObjectReference(view, "lodBiasToggleButton", lodBiasToggle);
            SetObjectReference(view, "lodBiasToggleLabel", lodBiasLabel);
            SetObjectReference(view, "lodCrossFadeToggleButton", lodCrossFadeToggle);
            SetObjectReference(view, "lodCrossFadeToggleLabel", lodCrossFadeLabel);
            SetObjectReference(view, "mipLevelLimitDropdown", mipLevelLimitDropdown);
            return page;
        }

        private static DebugPanelResizeHandle CreateResizeHandle(Transform parent, string name, bool resizeWidth, bool resizeHeight, bool corner)
        {
            GameObject handle = CreateObject(name, parent);
            RectTransform rect = handle.GetComponent<RectTransform>();
            if (corner)
            {
                rect.anchorMin = new Vector2(0f, 0f);
                rect.anchorMax = new Vector2(0f, 0f);
                rect.pivot = new Vector2(0f, 0f);
                rect.sizeDelta = new Vector2(UiConstants.PanelResizeCornerSize, UiConstants.PanelResizeCornerSize);
                rect.anchoredPosition = Vector2.zero;
            }
            else if (resizeWidth)
            {
                rect.anchorMin = new Vector2(0f, 0f);
                rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.sizeDelta = new Vector2(UiConstants.PanelResizeEdgeThickness, 0f);
                rect.anchoredPosition = Vector2.zero;
            }
            else
            {
                rect.anchorMin = new Vector2(0f, 0f);
                rect.anchorMax = new Vector2(1f, 0f);
                rect.pivot = new Vector2(0.5f, 0f);
                rect.sizeDelta = new Vector2(0f, UiConstants.PanelResizeEdgeThickness);
                rect.anchoredPosition = Vector2.zero;
            }
            Image image = handle.AddComponent<Image>();
            image.color = new Color(1f, 1f, 1f, 0f);
            image.raycastTarget = true;
            if (corner)
            {
                GameObject grip = CreateObject("Grip", handle.transform);
                RectTransform gripRect = grip.GetComponent<RectTransform>();
                gripRect.anchorMin = new Vector2(0f, 0f);
                gripRect.anchorMax = new Vector2(0f, 0f);
                gripRect.pivot = new Vector2(0f, 0f);
                gripRect.sizeDelta = new Vector2(12f, 12f);
                gripRect.anchoredPosition = new Vector2(2f, 2f);
                Image gripImage = grip.AddComponent<Image>();
                gripImage.color = new Color(s_Theme.accent.r, s_Theme.accent.g, s_Theme.accent.b, 0.55f);
                gripImage.raycastTarget = false;
                ApplyRounded(gripImage, s_Theme.buttonSprite);
            }
            DebugPanelResizeHandle component = handle.AddComponent<DebugPanelResizeHandle>();
            SetBool(component, "resizeWidth", resizeWidth);
            SetBool(component, "resizeHeight", resizeHeight);
            return component;
        }

        private static GameObject CreatePageRoot(string name, Transform parent)
        {
            GameObject page = CreateObject(name, parent);
            RectTransform rect = page.GetComponent<RectTransform>();
            Stretch(rect);
            return page;
        }

        private static GameObject CreateTemplatesRoot(Transform parent)
        {
            GameObject templates = CreateObject("Templates", parent);
            Stretch(templates.GetComponent<RectTransform>());
            templates.SetActive(false);
            return templates;
        }

        private static ScrollRect AddVerticalScroll(GameObject page, float padding, float spacing)
        {
            ScrollRect scroll = page.AddComponent<ScrollRect>();
            return ConfigureVerticalScroll(page, spacing, Padded(padding, padding), scroll);
        }

        private static ScrollRect ConfigureVerticalScroll(GameObject target, float spacing, RectOffset padding, ScrollRect existing = null)
        {
            ScrollRect scroll = existing ?? target.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.scrollSensitivity = 20f;
            if (target.GetComponent<Image>() == null)
            {
                Image raycastCatcher = target.AddComponent<Image>();
                raycastCatcher.color = new Color(0f, 0f, 0f, 0f);
                raycastCatcher.raycastTarget = true;
            }

            GameObject viewport = CreateObject("Viewport", target.transform);
            RectTransform viewportRect = viewport.GetComponent<RectTransform>();
            Stretch(viewportRect);
            viewport.AddComponent<RectMask2D>();

            GameObject content = CreateObject("Content", viewport.transform);
            RectTransform contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = Vector2.zero;
            VerticalLayoutGroup layout = content.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(layout, spacing, padding);
            ContentSizeFitter fitter = content.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewportRect;
            scroll.content = contentRect;
            return scroll;
        }

        private static GameObject CreateCard(string name, Transform parent, float preferredHeight)
        {
            GameObject card = CreateObject(name, parent);
            Image image = card.AddComponent<Image>();
            image.color = s_Theme.cardBackground;
            ApplyRounded(image, s_Theme.cardSprite);
            LayoutElement element = card.AddComponent<LayoutElement>();
            if (preferredHeight > 0f)
            {
                element.minHeight = preferredHeight;
                element.preferredHeight = preferredHeight;
            }
            element.flexibleWidth = 1f;
            element.flexibleHeight = 0f;
            return card;
        }

        private static TMP_Dropdown CreateDropdownRow(Transform parent, string rowName, string zhLabel, string enLabel)
        {
            GameObject row = CreateObject(rowName, parent);
            Transform labelHost;
            Transform controlsHost;
            SetupTwoLineRow(row, 140f, 140f, -1f, out labelHost, out controlsHost);
            TMP_Text label = CreateLocalizedText(rowName + "Label", labelHost, zhLabel, enLabel, TextStyle.Body);
            Stretch(label.rectTransform);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            TMP_Dropdown dropdown = CreateDropdown(rowName + "Dropdown", controlsHost);
            SetFlexibleWidth(dropdown.gameObject, 1f);
            return dropdown;
        }

        private static CompactRowLayout SetupTwoLineRow(GameObject row, float labelMinWidth, float labelPreferredWidth, float labelFlexibleWidth, out Transform labelHost, out Transform controlsHost)
        {
            LayoutElement rowElement = row.GetComponent<LayoutElement>();
            if (rowElement == null)
                rowElement = row.AddComponent<LayoutElement>();
            rowElement.minHeight = FieldHeight;
            rowElement.preferredHeight = FieldHeight;
            rowElement.flexibleHeight = 0f;

            GameObject labelObject = CreateObject("Label", row.transform);
            RectTransform labelRect = labelObject.GetComponent<RectTransform>();
            labelRect.anchorMin = new Vector2(0f, 1f);
            labelRect.anchorMax = new Vector2(0f, 1f);
            labelRect.pivot = new Vector2(0f, 1f);
            LayoutElement labelElement = labelObject.AddComponent<LayoutElement>();
            if (labelMinWidth > 0f)
                labelElement.minWidth = labelMinWidth;
            if (labelPreferredWidth > 0f)
                labelElement.preferredWidth = labelPreferredWidth;
            if (labelFlexibleWidth > 0f)
                labelElement.flexibleWidth = labelFlexibleWidth;
            labelHost = labelObject.transform;

            GameObject controls = CreateObject("Controls", row.transform);
            RectTransform controlsRect = controls.GetComponent<RectTransform>();
            controlsRect.anchorMin = new Vector2(0f, 1f);
            controlsRect.anchorMax = new Vector2(0f, 1f);
            controlsRect.pivot = new Vector2(0f, 1f);
            ConfigureHorizontalLayout(controls.AddComponent<HorizontalLayoutGroup>(), HalfSpacing, new RectOffset(0, 0, 0, 0), true, true);
            controlsHost = controls.transform;

            CompactRowLayout compact = row.AddComponent<CompactRowLayout>();
            SetObjectReference(compact, "labelElement", labelElement);
            SetObjectReference(compact, "labelRect", labelRect);
            SetObjectReference(compact, "controlsRect", controlsRect);
            SetFloat(compact, "labelCompactHeight", Mathf.Ceil(s_Theme.bodyFontSize + HalfSpacing));
            SetFloat(compact, "rowSpacing", HalfSpacing);
            return compact;
        }

        private static void SetupGroupHeaderLayout(GameObject groupTemplate, TMP_Text arrowText, TMP_Text titleText, TMP_Text countText, TMP_Text dirtyDot)
        {
            titleText.enableWordWrapping = false;
            titleText.overflowMode = TextOverflowModes.Ellipsis;
            GroupHeaderLayout layout = groupTemplate.AddComponent<GroupHeaderLayout>();
            SetObjectReference(layout, "arrowRect", arrowText.rectTransform);
            SetObjectReference(layout, "titleRect", titleText.rectTransform);
            SetObjectReference(layout, "countRect", countText.rectTransform);
            SetObjectReference(layout, "dirtyRect", dirtyDot.rectTransform);
            SetFloat(layout, "paddingHorizontal", Spacing);
            SetFloat(layout, "paddingVertical", HalfSpacing);
            SetFloat(layout, "spacing", HalfSpacing);
            SetFloat(layout, "arrowWidth", 24f);
            SetFloat(layout, "countWidth", 60f);
            SetFloat(layout, "dirtyWidth", 24f);
        }

        private static Button CreateFlexibleButton(string name, Transform parent, string label)
        {
            Button button = CreateButton(name, parent, label, TextStyle.Button);
            LayoutElement element = button.gameObject.AddComponent<LayoutElement>();
            element.flexibleWidth = 1f;
            element.minHeight = FieldHeight;
            element.preferredHeight = FieldHeight;
            return button;
        }

        private static Button CreateFlexibleButtonLocalized(string name, Transform parent, string zh, string en)
        {
            Button button = CreateButtonLocalized(name, parent, zh, en, TextStyle.Button);
            LayoutElement element = button.gameObject.AddComponent<LayoutElement>();
            element.flexibleWidth = 1f;
            element.minHeight = FieldHeight;
            element.preferredHeight = FieldHeight;
            return button;
        }

        private static TMP_InputField CreateInputField(string name, Transform parent, string initialValue)
        {
            GameObject inputObject = CreateObject(name, parent);
            Image image = inputObject.AddComponent<Image>();
            image.color = s_Theme.inputBackground;
            ApplyRounded(image, s_Theme.buttonSprite);
            TMP_InputField input = inputObject.AddComponent<TMP_InputField>();
            input.targetGraphic = image;
            input.contentType = TMP_InputField.ContentType.IntegerNumber;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.characterLimit = 12;
            GameObject textArea = CreateObject("TextArea", inputObject.transform);
            RectTransform textAreaRect = textArea.GetComponent<RectTransform>();
            Stretch(textAreaRect);
            textAreaRect.offsetMin = new Vector2(Spacing, HalfSpacing);
            textAreaRect.offsetMax = new Vector2(-Spacing, -HalfSpacing);
            textArea.AddComponent<RectMask2D>();
            TMP_Text text = CreateText("Text", textArea.transform, initialValue, TextStyle.Body);
            Stretch(text.rectTransform);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            input.textViewport = textAreaRect;
            input.textComponent = text;
            input.text = initialValue;
            LayoutElement element = inputObject.AddComponent<LayoutElement>();
            element.minHeight = FieldHeight;
            element.preferredHeight = FieldHeight;
            return input;
        }

        private static TMP_Dropdown CreateDropdown(string name, Transform parent)
        {
            GameObject root = CreateObject(name, parent);
            RectTransform rootRect = root.GetComponent<RectTransform>();
            rootRect.sizeDelta = new Vector2(180f, FieldHeight);
            Image background = root.AddComponent<Image>();
            background.color = s_Theme.inputBackground;
            ApplyRounded(background, s_Theme.buttonSprite);
            LayoutElement element = root.AddComponent<LayoutElement>();
            element.minHeight = FieldHeight;
            element.preferredHeight = FieldHeight;

            TMP_Text label = CreateText("Label", root.transform, string.Empty, TextStyle.Body);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(Spacing, 0f);
            label.rectTransform.offsetMax = new Vector2(-Spacing * 3f, 0f);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Ellipsis;

            TMP_Text arrow = CreateText("Arrow", root.transform, "▼", TextStyle.Caption);
            RectTransform arrowRect = arrow.rectTransform;
            arrowRect.anchorMin = new Vector2(1f, 0.5f);
            arrowRect.anchorMax = new Vector2(1f, 0.5f);
            arrowRect.pivot = new Vector2(0.5f, 0.5f);
            arrowRect.sizeDelta = new Vector2(Spacing * 2f, Spacing * 2f);
            arrowRect.anchoredPosition = new Vector2(-Spacing * 1.5f, 0f);
            arrow.alignment = TextAlignmentOptions.Center;

            GameObject template = CreateObject("Template", root.transform);
            RectTransform templateRect = template.GetComponent<RectTransform>();
            templateRect.anchorMin = new Vector2(0f, 0f);
            templateRect.anchorMax = new Vector2(1f, 0f);
            templateRect.pivot = new Vector2(0.5f, 1f);
            templateRect.anchoredPosition = new Vector2(0f, -Spacing * 0.25f);
            templateRect.sizeDelta = new Vector2(0f, FieldHeight * 4f);
            Image templateImage = template.AddComponent<Image>();
            templateImage.color = s_Theme.cardBackground;
            ApplyRounded(templateImage, s_Theme.cardSprite);
            ScrollRect scroll = template.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.scrollSensitivity = 20f;

            GameObject viewport = CreateObject("Viewport", template.transform);
            RectTransform viewportRect = viewport.GetComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            viewportRect.pivot = new Vector2(0f, 1f);
            viewport.AddComponent<RectMask2D>();

            GameObject content = CreateObject("Content", viewport.transform);
            RectTransform contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = new Vector2(0f, FieldHeight);

            GameObject item = CreateObject("Item", content.transform);
            RectTransform itemRect = item.GetComponent<RectTransform>();
            itemRect.anchorMin = new Vector2(0f, 0.5f);
            itemRect.anchorMax = new Vector2(1f, 0.5f);
            itemRect.pivot = new Vector2(0.5f, 0.5f);
            itemRect.sizeDelta = new Vector2(0f, FieldHeight);
            Image itemBackground = item.AddComponent<Image>();
            itemBackground.color = s_Theme.rowBackground;
            ApplyRounded(itemBackground, s_Theme.buttonSprite);
            Toggle toggle = item.AddComponent<Toggle>();
            toggle.targetGraphic = itemBackground;
            toggle.isOn = true;

            GameObject checkmark = CreateObject("Item Checkmark", item.transform);
            RectTransform checkRect = checkmark.GetComponent<RectTransform>();
            checkRect.anchorMin = new Vector2(0f, 0.5f);
            checkRect.anchorMax = new Vector2(0f, 0.5f);
            checkRect.pivot = new Vector2(0.5f, 0.5f);
            checkRect.sizeDelta = new Vector2(Spacing * 1.5f, Spacing * 1.5f);
            checkRect.anchoredPosition = new Vector2(Spacing * 1.5f, 0f);
            Image checkImage = checkmark.AddComponent<Image>();
            checkImage.color = s_Theme.accent;
            toggle.graphic = checkImage;

            TMP_Text itemLabelText = CreateText("Item Label", item.transform, "Option", TextStyle.Body);
            itemLabelText.rectTransform.anchorMin = Vector2.zero;
            itemLabelText.rectTransform.anchorMax = Vector2.one;
            itemLabelText.rectTransform.offsetMin = new Vector2(Spacing * 3f, 0f);
            itemLabelText.rectTransform.offsetMax = new Vector2(-Spacing, 0f);
            itemLabelText.alignment = TextAlignmentOptions.MidlineLeft;
            itemLabelText.enableWordWrapping = false;
            itemLabelText.overflowMode = TextOverflowModes.Ellipsis;

            scroll.viewport = viewportRect;
            scroll.content = contentRect;
            TMP_Dropdown dropdown = root.AddComponent<DebugDropdown>();
            dropdown.targetGraphic = background;
            dropdown.template = templateRect;
            dropdown.captionText = label;
            dropdown.itemText = itemLabelText;
            template.SetActive(false);
            return dropdown;
        }

        private static void ConfigureVerticalLayout(VerticalLayoutGroup layout, float spacing, RectOffset padding)
        {
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.spacing = spacing;
            layout.padding = padding;
        }

        private static void ConfigureHorizontalLayout(HorizontalLayoutGroup layout, float spacing, RectOffset padding, bool expandWidth, bool expandHeight)
        {
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = expandWidth;
            layout.childForceExpandHeight = expandHeight;
            layout.spacing = spacing;
            layout.padding = padding;
        }

        private static ToastItem CreateToastItem(Transform parent, string name)
        {
            GameObject item = CreateObject(name, parent);
            RectTransform itemRect = item.GetComponent<RectTransform>();
            Stretch(itemRect);
            Image background = item.AddComponent<Image>();
            background.color = s_Theme.toastBackground;
            background.raycastTarget = false;
            ApplyRounded(background, s_Theme.cardSprite);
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
            TMP_Text message = CreateText("Message", item.transform, string.Empty, TextStyle.Hud);
            Stretch(message.rectTransform);
            messageRectPadding(message);
            message.alignment = TextAlignmentOptions.Center;
            SetObjectReference(toastItem, "messageText", message);
            item.SetActive(false);
            return toastItem;
        }

        private static void messageRectPadding(TMP_Text text)
        {
            text.rectTransform.offsetMin = new Vector2(Spacing * 1.5f, HalfSpacing);
            text.rectTransform.offsetMax = new Vector2(-Spacing * 1.5f, -HalfSpacing);
        }

        private static TMP_Text CreateText(string name, Transform parent, string text, TextStyle style = TextStyle.Body)
        {
            GameObject textObject = CreateObject(name, parent);
            TMP_Text textComponent = textObject.AddComponent<TextMeshProUGUI>();
            textComponent.text = text;
            textComponent.raycastTarget = false;
            if (s_Theme != null)
            {
                textComponent.font = s_Theme.font;
                textComponent.fontSize = FontSizeFor(style);
                textComponent.color = style == TextStyle.Caption ? s_Theme.secondaryText : s_Theme.primaryText;
            }
            else
            {
                textComponent.fontSize = 16f;
            }
            return textComponent;
        }

        private static float FontSizeFor(TextStyle style)
        {
            switch (style)
            {
                case TextStyle.Title: return s_Theme.titleFontSize;
                case TextStyle.Caption: return s_Theme.captionFontSize;
                case TextStyle.Button: return s_Theme.buttonFontSize;
                case TextStyle.Hud: return s_Theme.hudFontSize;
                default: return s_Theme.bodyFontSize;
            }
        }

        private static TMP_Text CreateLocalizedText(string name, Transform parent, string zh, string en, TextStyle style = TextStyle.Body)
        {
            TMP_Text text = CreateText(name, parent, zh, style);
            LocalizedText localized = text.gameObject.AddComponent<LocalizedText>();
            localized.Configure(text, zh, en);
            return text;
        }

        private static Button CreateButton(string name, Transform parent, string label, TextStyle style = TextStyle.Button)
        {
            GameObject buttonObject = CreateObject(name, parent);
            Image image = buttonObject.AddComponent<Image>();
            image.color = s_Theme != null ? s_Theme.buttonBackground : Color.gray;
            ApplyRounded(image, s_Theme != null ? s_Theme.buttonSprite : null);
            Button button = buttonObject.AddComponent<Button>();
            button.targetGraphic = image;
            TMP_Text text = CreateText("Label", buttonObject.transform, label, style);
            Stretch(text.rectTransform);
            text.alignment = TextAlignmentOptions.Center;
            return button;
        }

        private static Button CreateButtonLocalized(string name, Transform parent, string zh, string en, TextStyle style = TextStyle.Button)
        {
            Button button = CreateButton(name, parent, zh, style);
            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                LocalizedText localized = label.gameObject.AddComponent<LocalizedText>();
                localized.Configure(label, zh, en);
            }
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

        private static void SetPreferredHeight(GameObject target, float height)
        {
            LayoutElement layoutElement = target.GetComponent<LayoutElement>();
            if (layoutElement == null)
                layoutElement = target.AddComponent<LayoutElement>();
            layoutElement.minHeight = height;
            layoutElement.preferredHeight = height;
            layoutElement.flexibleHeight = 0f;
        }

        private static void SetPreferredWidth(GameObject target, float width)
        {
            LayoutElement layoutElement = target.GetComponent<LayoutElement>();
            if (layoutElement == null)
                layoutElement = target.AddComponent<LayoutElement>();
            layoutElement.minWidth = width;
            layoutElement.preferredWidth = width;
        }

        private static void SetFlexibleWidth(GameObject target, float flexibleWidth)
        {
            LayoutElement layoutElement = target.GetComponent<LayoutElement>();
            if (layoutElement == null)
                layoutElement = target.AddComponent<LayoutElement>();
            layoutElement.flexibleWidth = flexibleWidth;
        }

        private static void SetFlexibleHeight(GameObject target, float flexibleHeight)
        {
            LayoutElement layoutElement = target.GetComponent<LayoutElement>();
            if (layoutElement == null)
                layoutElement = target.AddComponent<LayoutElement>();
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

        private static void SetColor(UnityEngine.Object target, string propertyName, Color value)
        {
            SerializedObject serializedObject = new SerializedObject(target);
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            if (property != null)
            {
                property.colorValue = value;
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

        private static void SetFloat(UnityEngine.Object target, string propertyName, float value)
        {
            SerializedObject serializedObject = new SerializedObject(target);
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            if (property != null)
            {
                property.floatValue = value;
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

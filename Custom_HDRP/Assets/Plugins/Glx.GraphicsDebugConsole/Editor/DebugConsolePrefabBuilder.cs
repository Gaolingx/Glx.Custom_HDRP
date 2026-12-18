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
            safeRoot.gameObject.AddComponent<SafeAreaFitter>();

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
            HorizontalLayoutGroup headerLayout = header.AddComponent<HorizontalLayoutGroup>();
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = false;
            headerLayout.childForceExpandHeight = true;
            headerLayout.spacing = 8f;
            headerLayout.padding = new RectOffset(16, 8, 8, 8);
            TMP_Text titleText = CreateText("Title", header.transform, "Graphics Debug");
            SetFlexibleWidth(titleText.gameObject, 1f);
            TMP_Text presetChip = CreateText("PresetChip", header.transform, "Quality");
            SetPreferredWidth(presetChip.gameObject, 150f);
            Button closeButton = CreateButton("CloseButton", header.transform, "×");
            SetPreferredWidth(closeButton.gameObject, 44f);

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
            pages[0] = BuildQualityPage(content.transform);
            pages[1] = BuildDisplayPage(content.transform);
            pages[2] = BuildPipelinePage(content.transform);
            pages[3] = BuildToolsPage(content.transform);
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
            statusLayout.padding = new RectOffset(12, 12, 2, 2);
            statusLayout.spacing = 8f;
            TMP_Text statusText = CreateText("StatusText", status.transform, "Idle · 就绪");
            SetFlexibleWidth(statusText.gameObject, 1f);
            TMP_Text busyIndicator = CreateText("BusyIndicator", status.transform, "");
            SetPreferredWidth(busyIndicator.gameObject, 110f);
            StatusBarView statusBarView = status.AddComponent<StatusBarView>();
            SetObjectReference(statusBarView, "statusText", statusText);
            SetObjectReference(statusBarView, "busyIndicatorText", busyIndicator);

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
            RectTransform hudRect = perfHud.GetComponent<RectTransform>();
            hudRect.anchorMin = new Vector2(0f, 1f);
            hudRect.anchorMax = new Vector2(0f, 1f);
            hudRect.pivot = new Vector2(0f, 1f);
            hudRect.anchoredPosition = new Vector2(12f, -12f);
            hudRect.sizeDelta = new Vector2(620f, 48f);
            CanvasGroup hudGroup = perfHud.AddComponent<CanvasGroup>();
            TMP_Text hudText = CreateText("Items", perfHud.transform, "FPS · DC · Batches · Tris · Mem");
            Stretch(hudText.rectTransform);
            PerfHudView perfHudView = perfHud.AddComponent<PerfHudView>();
            SetObjectReference(perfHudView, "group", hudGroup);
            SetObjectReference(perfHudView, "itemsText", hudText);
            perfHud.SetActive(false);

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
            Stretch(confirm.GetComponent<RectTransform>());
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
            SetObjectReference(panelView, "presetChipText", presetChip);
            SetObjectReference(panelView, "closeButton", closeButton);

            ResponsiveLayoutController controller = root.AddComponent<ResponsiveLayoutController>();
            UiViewportWatcher watcher = root.AddComponent<UiViewportWatcher>();
            SetObjectReference(controller, "safeRoot", safeRoot);
            SetObjectReference(controller, "debugPanel", panelRect);
            SetObjectReference(controller, "debugPanelView", panelView);
            SetObjectReference(controller, "floatingBall", floatingBall);
            SetObjectReference(controller, "canvasScaler", scaler);
            SetObjectReference(watcher, "controller", controller);

            SetObjectReference(bootstrap, "featureCoverage", AssetDatabase.LoadAssetAtPath<FeatureCoverageAsset>(CoverageAssetPath));
            SetBool(bootstrap, "installOnAwake", true);
            SetObjectReference(pages[3], confirmView, perfHudView, toastView);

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
            ScrollRect scroll = AddVerticalScroll(page, 16f, 8f);
            RectTransform content = scroll.content;
            QualityPageView view = page.AddComponent<QualityPageView>();

            GameObject card = CreateCard("CurrentCard", content, 132f);
            VerticalLayoutGroup cardLayout = card.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(cardLayout, 8f, new RectOffset(12, 12, 8, 8));
            TMP_Text cardTitle = CreateText("CardTitle", card.transform, "当前配置");
            TMP_Text currentPreset = CreateText("CurrentPresetText", card.transform, "当前预设: N/A");
            TMP_Text currentAsset = CreateText("CurrentAssetText", card.transform, "绑定资产: N/A");
            TMP_Text activePipeline = CreateText("ActivePipelineText", card.transform, "生效管线: N/A");
            TMP_Text profile = CreateText("ProfileText", card.transform, "Profile");

            GameObject presetList = CreateObject("PresetList", content);
            ConfigureVerticalLayout(presetList.AddComponent<VerticalLayoutGroup>(), 4f, new RectOffset(0, 0, 0, 0));
            LayoutElement presetListLayout = presetList.AddComponent<LayoutElement>();
            presetListLayout.flexibleWidth = 1f;

            GameObject templates = CreateTemplatesRoot(page.transform);
            GameObject rowTemplate = CreateObject("PresetRowTemplate", templates.transform);
            RectTransform rowRect = rowTemplate.GetComponent<RectTransform>();
            rowRect.sizeDelta = new Vector2(600f, 56f);
            Image rowBackground = rowTemplate.AddComponent<Image>();
            rowBackground.color = new Color(0.09f, 0.12f, 0.16f, 1f);
            Button rowButton = rowTemplate.AddComponent<Button>();
            rowButton.targetGraphic = rowBackground;
            HorizontalLayoutGroup rowLayout = rowTemplate.AddComponent<HorizontalLayoutGroup>();
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = false;
            rowLayout.childForceExpandHeight = true;
            rowLayout.padding = new RectOffset(12, 12, 4, 4);
            rowLayout.spacing = 8f;
            TMP_Text nameText = CreateText("NameText", rowTemplate.transform, "Low");
            SetFlexibleWidth(nameText.gameObject, 1f);
            TMP_Text assetText = CreateText("AssetText", rowTemplate.transform, "HDRP Performant");
            SetFlexibleWidth(assetText.gameObject, 1.4f);
            TMP_Text badgeText = CreateText("BadgeText", rowTemplate.transform, "当前");
            SetPreferredWidth(badgeText.gameObject, 56f);
            PresetRowView rowView = rowTemplate.AddComponent<PresetRowView>();
            SetObjectReference(rowView, "button", rowButton);
            SetObjectReference(rowView, "background", rowBackground);
            SetObjectReference(rowView, "nameText", nameText);
            SetObjectReference(rowView, "assetText", assetText);
            SetObjectReference(rowView, "badgeText", badgeText);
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
            ScrollRect scroll = AddVerticalScroll(page, 16f, 12f);
            RectTransform content = scroll.content;
            DisplayPageView view = page.AddComponent<DisplayPageView>();

            TMP_Text frameRateValue;
            Button frameRatePrev;
            Button frameRateNext;
            GameObject frameRateRow = CreateStepperRow(content, "FrameRateRow", "目标帧率", out frameRateValue, out frameRatePrev, out frameRateNext);
            CreateText("FrameRateHint", content, "vSyncCount > 0 时目标帧率可能被垂直同步覆盖");

            TMP_Text vsyncValue;
            Button vsyncPrev;
            Button vsyncNext;
            CreateStepperRow(content, "VSyncRow", "VSync", out vsyncValue, out vsyncPrev, out vsyncNext);

            TMP_Text fullScreenValue;
            Button fullScreenPrev;
            Button fullScreenNext;
            CreateStepperRow(content, "FullScreenModeRow", "全屏模式", out fullScreenValue, out fullScreenPrev, out fullScreenNext);

            GameObject quickRow = CreateObject("ResolutionQuickRow", content);
            HorizontalLayoutGroup quickLayout = quickRow.AddComponent<HorizontalLayoutGroup>();
            quickLayout.childControlWidth = true;
            quickLayout.childControlHeight = true;
            quickLayout.childForceExpandWidth = true;
            quickLayout.childForceExpandHeight = true;
            quickLayout.spacing = 8f;
            LayoutElement quickElement = quickRow.AddComponent<LayoutElement>();
            quickElement.minHeight = 44f;
            quickElement.preferredHeight = 44f;
            Button nativeButton = CreateFlexibleButton("NativeButton", quickRow.transform, "原生");
            Button res1920 = CreateFlexibleButton("Res1920Button", quickRow.transform, "1920×1080");
            Button res1600 = CreateFlexibleButton("Res1600Button", quickRow.transform, "1600×900");
            Button res1280 = CreateFlexibleButton("Res1280Button", quickRow.transform, "1280×720");

            GameObject customRow = CreateObject("CustomResolutionRow", content);
            HorizontalLayoutGroup customLayout = customRow.AddComponent<HorizontalLayoutGroup>();
            customLayout.childControlWidth = true;
            customLayout.childControlHeight = true;
            customLayout.childForceExpandWidth = false;
            customLayout.childForceExpandHeight = true;
            customLayout.spacing = 8f;
            LayoutElement customElement = customRow.AddComponent<LayoutElement>();
            customElement.minHeight = 44f;
            customElement.preferredHeight = 44f;
            TMP_Text customLabel = CreateText("CustomLabel", customRow.transform, "自定义宽高");
            SetPreferredWidth(customLabel.gameObject, 140f);
            TMP_InputField widthInput = CreateInputField("CustomWidthInput", customRow.transform, "1920");
            SetFlexibleWidth(widthInput.gameObject, 1f);
            TMP_InputField heightInput = CreateInputField("CustomHeightInput", customRow.transform, "1080");
            SetFlexibleWidth(heightInput.gameObject, 1f);

            TMP_Text resolutionListText;
            Button resolutionPrev;
            Button resolutionNext;
            CreateStepperRow(content, "ResolutionListRow", "分辨率列表", out resolutionListText, out resolutionPrev, out resolutionNext);

            TMP_Text actualState = CreateText("ActualStateReadout", content, "当前: N/A");
            TMP_Text hint = CreateText("HintText", content, "Apply Display 将应用全屏模式与选定分辨率");

            Button applyButton = CreateButton("ApplyDisplayButton", content, "Apply Display");
            LayoutElement applyElement = applyButton.gameObject.AddComponent<LayoutElement>();
            applyElement.minHeight = 48f;
            applyElement.preferredHeight = 48f;

            SetObjectReference(view, "frameRateValueText", frameRateValue);
            SetObjectReference(view, "frameRatePrevButton", frameRatePrev);
            SetObjectReference(view, "frameRateNextButton", frameRateNext);
            SetObjectReference(view, "vsyncValueText", vsyncValue);
            SetObjectReference(view, "vsyncPrevButton", vsyncPrev);
            SetObjectReference(view, "vsyncNextButton", vsyncNext);
            SetObjectReference(view, "fullScreenValueText", fullScreenValue);
            SetObjectReference(view, "fullScreenPrevButton", fullScreenPrev);
            SetObjectReference(view, "fullScreenNextButton", fullScreenNext);
            SetObjectReference(view, "nativeButton", nativeButton);
            SetObjectReference(view, "res1920Button", res1920);
            SetObjectReference(view, "res1600Button", res1600);
            SetObjectReference(view, "res1280Button", res1280);
            SetObjectReference(view, "customWidthInput", widthInput);
            SetObjectReference(view, "customHeightInput", heightInput);
            SetObjectReference(view, "resolutionListText", resolutionListText);
            SetObjectReference(view, "resolutionPrevButton", resolutionPrev);
            SetObjectReference(view, "resolutionNextButton", resolutionNext);
            SetObjectReference(view, "actualStateText", actualState);
            SetObjectReference(view, "applyDisplayButton", applyButton);
            return page;
        }

        private static GameObject BuildPipelinePage(Transform parent)
        {
            GameObject page = CreatePageRoot("PipelinePage", parent);
            VerticalLayoutGroup pageLayout = page.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(pageLayout, 8f, new RectOffset(12, 12, 12, 12));
            pageLayout.childForceExpandHeight = false;
            PipelinePageView view = page.AddComponent<PipelinePageView>();

            GameObject card = CreateCard("AssetCard", page.transform, 96f);
            VerticalLayoutGroup cardLayout = card.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(cardLayout, 2f, new RectOffset(12, 12, 8, 8));
            TMP_Text assetName = CreateText("AssetNameText", card.transform, "HDRP Asset");
            TMP_Text assetMeta = CreateText("AssetMetaText", card.transform, "ID: -");
            TMP_Text coverageHint = CreateText("CoverageHintText", card.transform, "Feature Coverage: -");

            GameObject scrollObject = CreateObject("FieldScroll", page.transform);
            LayoutElement scrollElement = scrollObject.AddComponent<LayoutElement>();
            scrollElement.flexibleHeight = 1f;
            scrollElement.flexibleWidth = 1f;
            ScrollRect scroll = ConfigureVerticalScroll(scrollObject, 4f, new RectOffset(0, 0, 0, 0));
            RectTransform treeContainer = scroll.content;
            InspectorTreeView tree = scrollObject.AddComponent<InspectorTreeView>();
            SetObjectReference(tree, "container", treeContainer);

            GameObject footer = CreateObject("PipelineFooter", page.transform);
            RectTransform footerRect = footer.GetComponent<RectTransform>();
            footerRect.sizeDelta = new Vector2(0f, UiConstants.DefaultFooterHeight);
            LayoutElement footerElement = footer.AddComponent<LayoutElement>();
            footerElement.minHeight = UiConstants.DefaultFooterHeight;
            footerElement.preferredHeight = UiConstants.DefaultFooterHeight;
            HorizontalLayoutGroup footerLayout = footer.AddComponent<HorizontalLayoutGroup>();
            footerLayout.childControlWidth = true;
            footerLayout.childControlHeight = true;
            footerLayout.childForceExpandWidth = false;
            footerLayout.childForceExpandHeight = false;
            footerLayout.spacing = 8f;
            TMP_Text pendingLabel = CreateText("PendingLabel", footer.transform, "无待应用修改");
            SetFlexibleWidth(pendingLabel.gameObject, 1f);
            Button applyButton = CreateButton("ApplyButton", footer.transform, "Apply (0)");
            SetPreferredWidth(applyButton.gameObject, 110f);
            SetPreferredHeight(applyButton.gameObject, 44f);
            TMP_Text applyLabel = applyButton.GetComponentInChildren<TMP_Text>(true);
            Button resetButton = CreateButton("ResetButton", footer.transform, "Reset");
            SetPreferredWidth(resetButton.gameObject, 96f);
            SetPreferredHeight(resetButton.gameObject, 44f);
            Button restoreButton = CreateButton("RestoreButton", footer.transform, "Restore");
            SetPreferredWidth(restoreButton.gameObject, 96f);
            SetPreferredHeight(restoreButton.gameObject, 44f);

            GameObject templates = CreateTemplatesRoot(page.transform);

            GameObject groupTemplate = CreateObject("GroupHeaderTemplate", templates.transform);
            Image groupBg = groupTemplate.AddComponent<Image>();
            groupBg.color = new Color(0.1f, 0.14f, 0.19f, 1f);
            Button groupButton = groupTemplate.AddComponent<Button>();
            groupButton.targetGraphic = groupBg;
            HorizontalLayoutGroup groupLayout = groupTemplate.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(groupLayout, 4f, new RectOffset(8, 8, 4, 4), true, true);
            TMP_Text arrowText = CreateText("ArrowText", groupTemplate.transform, "▸");
            SetPreferredWidth(arrowText.gameObject, 24f);
            TMP_Text titleText = CreateText("TitleText", groupTemplate.transform, "Group");
            SetFlexibleWidth(titleText.gameObject, 1f);
            TMP_Text countText = CreateText("CountText", groupTemplate.transform, "(0)");
            SetPreferredWidth(countText.gameObject, 60f);
            TMP_Text dirtyDot = CreateText("DirtyDot", groupTemplate.transform, "●");
            SetPreferredWidth(dirtyDot.gameObject, 24f);
            InspectorGroupView groupView = groupTemplate.AddComponent<InspectorGroupView>();
            SetObjectReference(groupView, "headerButton", groupButton);
            SetObjectReference(groupView, "arrowText", arrowText);
            SetObjectReference(groupView, "titleText", titleText);
            SetObjectReference(groupView, "countText", countText);
            SetObjectReference(groupView, "dirtyDot", dirtyDot);
            groupTemplate.SetActive(false);

            GameObject boolTemplate = CreateObject("BoolRowTemplate", templates.transform);
            HorizontalLayoutGroup boolLayout = boolTemplate.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(boolLayout, 4f, new RectOffset(8, 8, 2, 2), true, true);
            TMP_Text boolLabel = CreateText("LabelText", boolTemplate.transform, "Feature");
            SetFlexibleWidth(boolLabel.gameObject, 1.4f);
            Button boolToggle = CreateButton("ToggleButton", boolTemplate.transform, "☐");
            SetPreferredWidth(boolToggle.gameObject, 44f);
            TMP_Text boolValueText = boolToggle.GetComponentInChildren<TMP_Text>(true);
            TMP_Text boolDirtyDot = CreateText("DirtyDot", boolTemplate.transform, "●");
            SetPreferredWidth(boolDirtyDot.gameObject, 20f);
            TMP_Text boolReason = CreateText("ReasonText", boolTemplate.transform, "");
            SetFlexibleWidth(boolReason.gameObject, 1f);
            InspectorBoolFieldView boolView = boolTemplate.AddComponent<InspectorBoolFieldView>();
            SetObjectReference(boolView, "labelText", boolLabel);
            SetObjectReference(boolView, "valueText", boolValueText);
            SetObjectReference(boolView, "toggleButton", boolToggle);
            SetObjectReference(boolView, "dirtyDot", boolDirtyDot);
            SetObjectReference(boolView, "reasonText", boolReason);
            boolTemplate.SetActive(false);

            GameObject numberTemplate = CreateObject("NumberRowTemplate", templates.transform);
            HorizontalLayoutGroup numberLayout = numberTemplate.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(numberLayout, 4f, new RectOffset(8, 8, 2, 2), true, true);
            TMP_Text numberLabel = CreateText("LabelText", numberTemplate.transform, "Field");
            SetFlexibleWidth(numberLabel.gameObject, 1.4f);
            Button minusButton = CreateButton("MinusButton", numberTemplate.transform, "-");
            SetPreferredWidth(minusButton.gameObject, 44f);
            TMP_Text numberValueText = CreateText("ValueText", numberTemplate.transform, "0");
            SetPreferredWidth(numberValueText.gameObject, 96f);
            Button plusButton = CreateButton("PlusButton", numberTemplate.transform, "+");
            SetPreferredWidth(plusButton.gameObject, 44f);
            TMP_Text numberDirtyDot = CreateText("DirtyDot", numberTemplate.transform, "●");
            SetPreferredWidth(numberDirtyDot.gameObject, 20f);
            TMP_Text numberReason = CreateText("ReasonText", numberTemplate.transform, "");
            SetFlexibleWidth(numberReason.gameObject, 1f);
            InspectorNumberFieldView numberView = numberTemplate.AddComponent<InspectorNumberFieldView>();
            SetObjectReference(numberView, "labelText", numberLabel);
            SetObjectReference(numberView, "valueText", numberValueText);
            SetObjectReference(numberView, "minusButton", minusButton);
            SetObjectReference(numberView, "plusButton", plusButton);
            SetObjectReference(numberView, "dirtyDot", numberDirtyDot);
            SetObjectReference(numberView, "reasonText", numberReason);
            numberTemplate.SetActive(false);

            GameObject readOnlyTemplate = CreateObject("ReadOnlyRowTemplate", templates.transform);
            HorizontalLayoutGroup readOnlyLayout = readOnlyTemplate.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(readOnlyLayout, 4f, new RectOffset(8, 8, 2, 2), true, true);
            TMP_Text readOnlyLabel = CreateText("LabelText", readOnlyTemplate.transform, "Field");
            SetFlexibleWidth(readOnlyLabel.gameObject, 1.2f);
            TMP_Text readOnlyValue = CreateText("ValueText", readOnlyTemplate.transform, "N/A");
            SetFlexibleWidth(readOnlyValue.gameObject, 1f);
            TMP_Text readOnlyReason = CreateText("ReasonText", readOnlyTemplate.transform, "只读");
            SetFlexibleWidth(readOnlyReason.gameObject, 1f);
            InspectorReadOnlyFieldView readOnlyView = readOnlyTemplate.AddComponent<InspectorReadOnlyFieldView>();
            SetObjectReference(readOnlyView, "labelText", readOnlyLabel);
            SetObjectReference(readOnlyView, "valueText", readOnlyValue);
            SetObjectReference(readOnlyView, "reasonText", readOnlyReason);
            readOnlyTemplate.SetActive(false);

            SetObjectReference(tree, "groupTemplate", groupView);
            SetObjectReference(tree, "boolTemplate", boolView);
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

        private static GameObject BuildToolsPage(Transform parent)
        {
            GameObject page = CreatePageRoot("ToolsPage", parent);
            ScrollRect scroll = AddVerticalScroll(page, 16f, 12f);
            RectTransform content = scroll.content;
            ToolsPageView view = page.AddComponent<ToolsPageView>();

            GameObject perfSection = CreateCard("PerfSection", content, 150f);
            VerticalLayoutGroup perfLayout = perfSection.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(perfLayout, 4f, new RectOffset(12, 12, 8, 8));
            GameObject perfHeader = CreateObject("PerfHeader", perfSection.transform);
            HorizontalLayoutGroup perfHeaderLayout = perfHeader.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(perfHeaderLayout, 8f, new RectOffset(0, 0, 0, 0), true, true);
            SetPreferredHeight(perfHeader, 44f);
            TMP_Text perfTitle = CreateText("PerfTitle", perfHeader.transform, "性能");
            SetFlexibleWidth(perfTitle.gameObject, 1f);
            Button hudToggle = CreateButton("PerfHudToggle", perfHeader.transform, "Perf HUD: Off");
            SetPreferredWidth(hudToggle.gameObject, 150f);
            TMP_Text hudToggleLabel = hudToggle.GetComponentInChildren<TMP_Text>(true);
            TMP_Text perfText = CreateText("PerfText", perfSection.transform, "FPS: N/A");

            GameObject sysSection = CreateCard("SysInfoSection", content, 220f);
            VerticalLayoutGroup sysLayout = sysSection.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(sysLayout, 4f, new RectOffset(12, 12, 8, 8));
            GameObject sysHeader = CreateObject("SysInfoHeader", sysSection.transform);
            HorizontalLayoutGroup sysHeaderLayout = sysHeader.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(sysHeaderLayout, 8f, new RectOffset(0, 0, 0, 0), true, true);
            SetPreferredHeight(sysHeader, 44f);
            TMP_Text sysTitle = CreateText("SysTitle", sysHeader.transform, "系统信息");
            SetFlexibleWidth(sysTitle.gameObject, 1f);
            Button copyButton = CreateButton("CopyButton", sysHeader.transform, "复制");
            SetPreferredWidth(copyButton.gameObject, 96f);
            TMP_Text sysInfoText = CreateText("SysInfoText", sysSection.transform, "N/A");
            SetFlexibleHeight(sysInfoText.gameObject, 1f);

            GameObject logSection = CreateCard("LogSection", content, 110f);
            VerticalLayoutGroup logLayout = logSection.AddComponent<VerticalLayoutGroup>();
            ConfigureVerticalLayout(logLayout, 4f, new RectOffset(12, 12, 8, 8));
            GameObject logHeader = CreateObject("LogHeader", logSection.transform);
            HorizontalLayoutGroup logHeaderLayout = logHeader.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(logHeaderLayout, 8f, new RectOffset(0, 0, 0, 0), true, true);
            SetPreferredHeight(logHeader, 44f);
            TMP_Text logTitle = CreateText("LogTitle", logHeader.transform, "日志");
            SetFlexibleWidth(logTitle.gameObject, 1f);
            Button exportButton = CreateButton("ExportButton", logHeader.transform, "Export Logs");
            SetPreferredWidth(exportButton.gameObject, 130f);
            TMP_Text exportStatus = CreateText("ExportStatusText", logSection.transform, "未导出");

            GameObject exitSection = CreateCard("ExitSection", content, 76f);
            HorizontalLayoutGroup exitLayout = exitSection.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(exitLayout, 8f, new RectOffset(12, 12, 8, 8), true, true);
            TMP_Text exitHint = CreateText("ExitHint", exitSection.transform, "退出前恢复初始质量档、RP 设置与帧率/VSync");
            SetFlexibleWidth(exitHint.gameObject, 1f);
            Button exitButton = CreateButton("ExitButton", exitSection.transform, "Exit Game");
            SetPreferredWidth(exitButton.gameObject, 140f);
            Image exitImage = exitButton.GetComponent<Image>();
            if (exitImage != null)
                exitImage.color = new Color(0.45f, 0.12f, 0.12f, 1f);

            SetObjectReference(view, "perfHudToggleButton", hudToggle);
            SetObjectReference(view, "perfHudToggleLabel", hudToggleLabel);
            SetObjectReference(view, "perfText", perfText);
            SetObjectReference(view, "copyButton", copyButton);
            SetObjectReference(view, "sysInfoText", sysInfoText);
            SetObjectReference(view, "exportButton", exportButton);
            SetObjectReference(view, "exportStatusText", exportStatus);
            SetObjectReference(view, "exitButton", exitButton);
            return page;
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
            return ConfigureVerticalScroll(page, spacing, new RectOffset((int)padding, (int)padding, (int)padding, (int)padding), scroll);
        }

        private static ScrollRect ConfigureVerticalScroll(GameObject target, float spacing, RectOffset padding, ScrollRect existing = null)
        {
            ScrollRect scroll = existing ?? target.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.scrollSensitivity = 20f;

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
            image.color = new Color(0.085f, 0.11f, 0.145f, 1f);
            LayoutElement element = card.AddComponent<LayoutElement>();
            element.minHeight = preferredHeight;
            element.preferredHeight = preferredHeight;
            element.flexibleWidth = 1f;
            return card;
        }

        private static GameObject CreateStepperRow(Transform parent, string name, string label, out TMP_Text valueText, out Button prevButton, out Button nextButton)
        {
            GameObject row = CreateObject(name, parent);
            HorizontalLayoutGroup layout = row.AddComponent<HorizontalLayoutGroup>();
            ConfigureHorizontalLayout(layout, 8f, new RectOffset(0, 0, 0, 0), true, true);
            LayoutElement element = row.AddComponent<LayoutElement>();
            element.minHeight = 44f;
            element.preferredHeight = 44f;
            TMP_Text labelText = CreateText(name + "Label", row.transform, label);
            SetPreferredWidth(labelText.gameObject, 140f);
            TMP_Text value = CreateText(name + "Value", row.transform, "N/A");
            SetFlexibleWidth(value.gameObject, 1f);
            value.alignment = TextAlignmentOptions.Center;
            Button prev = CreateButton(name + "PrevButton", row.transform, "◀");
            SetPreferredWidth(prev.gameObject, 44f);
            Button next = CreateButton(name + "NextButton", row.transform, "▶");
            SetPreferredWidth(next.gameObject, 44f);
            valueText = value;
            prevButton = prev;
            nextButton = next;
            return row;
        }

        private static Button CreateFlexibleButton(string name, Transform parent, string label)
        {
            Button button = CreateButton(name, parent, label);
            LayoutElement element = button.gameObject.AddComponent<LayoutElement>();
            element.flexibleWidth = 1f;
            element.minHeight = 44f;
            element.preferredHeight = 44f;
            return button;
        }

        private static TMP_InputField CreateInputField(string name, Transform parent, string initialValue)
        {
            GameObject inputObject = CreateObject(name, parent);
            Image image = inputObject.AddComponent<Image>();
            image.color = new Color(0.12f, 0.15f, 0.2f, 1f);
            TMP_InputField input = inputObject.AddComponent<TMP_InputField>();
            input.contentType = TMP_InputField.ContentType.IntegerNumber;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.characterLimit = 5;
            GameObject textArea = CreateObject("TextArea", inputObject.transform);
            RectTransform textAreaRect = textArea.GetComponent<RectTransform>();
            Stretch(textAreaRect);
            textAreaRect.offsetMin = new Vector2(8f, 4f);
            textAreaRect.offsetMax = new Vector2(-8f, -4f);
            textArea.AddComponent<RectMask2D>();
            TMP_Text text = CreateText("Text", textArea.transform, initialValue);
            Stretch(text.rectTransform);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            input.textViewport = textAreaRect;
            input.textComponent = text;
            input.text = initialValue;
            LayoutElement element = inputObject.AddComponent<LayoutElement>();
            element.minHeight = 44f;
            element.preferredHeight = 44f;
            return input;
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
            textComponent.fontSize = 16f;
            return textComponent;
        }

        private static Button CreateButton(string name, Transform parent, string label)
        {
            GameObject buttonObject = CreateObject(name, parent);
            Image image = buttonObject.AddComponent<Image>();
            image.color = new Color(0.12f, 0.16f, 0.2f, 1f);
            Button button = buttonObject.AddComponent<Button>();
            button.targetGraphic = image;
            TMP_Text text = CreateText("Label", buttonObject.transform, label);
            Stretch(text.rectTransform);
            text.alignment = TextAlignmentOptions.Center;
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

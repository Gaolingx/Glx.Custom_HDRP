using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Bootstrap;
using Glx.GraphicsDebug.Runtime.Catalog;
using Glx.GraphicsDebug.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_C
{
    public sealed class W4ControlsAndThemeTests
    {
        private const string PrefabPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Prefabs/GraphicsDebugConsole.prefab";
        private const string ThemePath = "Assets/Plugins/Glx.GraphicsDebugConsole/Theme/DebugUiTheme.asset";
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
        public IEnumerator PrefabUsesThemeSpritesAndLayoutTokens()
        {
#if UNITY_EDITOR
            DebugUiTheme theme = AssetDatabase.LoadAssetAtPath<DebugUiTheme>(ThemePath);
            Assert.IsNotNull(theme, "Theme asset missing: " + ThemePath);
            AssertSprites(theme);

            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;

            Image panelImage = FindByName<Image>(instance.transform, "DebugPanel");
            Assert.IsNotNull(panelImage, "DebugPanel image");
            Assert.AreSame(theme.panelSprite, panelImage.sprite, "Panel must reference theme panel sprite");
            Assert.AreEqual(Image.Type.Sliced, panelImage.type);

            Image cardImage = FindByName<Image>(instance.transform, "Card");
            Assert.IsNotNull(cardImage, "Confirm card image");
            Assert.AreSame(theme.cardSprite, cardImage.sprite, "Card must reference theme card sprite");
            Assert.AreEqual(Image.Type.Sliced, cardImage.type);

            Image buttonImage = FindByName<Image>(instance.transform, "CloseButton");
            Assert.IsNotNull(buttonImage, "Close button image");
            Assert.AreSame(theme.buttonSprite, buttonImage.sprite, "Button must reference theme button sprite");
            Assert.AreEqual(Image.Type.Sliced, buttonImage.type);

            HorizontalLayoutGroup header = FindByName<Transform>(instance.transform, "Header").GetComponent<HorizontalLayoutGroup>();
            Assert.IsNotNull(header);
            Assert.AreEqual(theme.spacing, header.spacing, 0.001f, "Header spacing must use theme spacing token");

            Transform presetList = FindByName<Transform>(instance.transform, "PresetList");
            Assert.Greater(presetList.childCount, 0);
            LayoutElement presetRowElement = presetList.GetChild(0).GetComponent<LayoutElement>();
            Assert.IsNotNull(presetRowElement);
            Assert.AreEqual(theme.rowHeight, presetRowElement.preferredHeight, 0.001f, "Preset row must use theme rowHeight token");

            LayoutElement applyElement = FindByName<Transform>(instance.transform, "ApplyDisplayButton").GetComponent<LayoutElement>();
            Assert.IsNotNull(applyElement);
            Assert.AreEqual(theme.fieldHeight, applyElement.preferredHeight, 0.001f, "Field controls must use theme fieldHeight token");
#else
            yield return null;
#endif
        }

        [UnityTest]
        public IEnumerator DisplayDropdownsInputsAndBusyStateWork()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.SetTab(1);
            yield return null;

            DisplayPageView view = instance.GetComponentInChildren<DisplayPageView>(true);
            Assert.IsNotNull(view);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            view.Bind(states, commands);
            states.Raise(BuildDisplayState(false));
            yield return null;

            TMP_Dropdown frameRate = FindByName<TMP_Dropdown>(view.transform, "FrameRateRowDropdown");
            TMP_Dropdown vsync = FindByName<TMP_Dropdown>(view.transform, "VSyncRowDropdown");
            TMP_Dropdown fullScreen = FindByName<TMP_Dropdown>(view.transform, "FullScreenModeRowDropdown");
            TMP_Dropdown resolution = FindByName<TMP_Dropdown>(view.transform, "ResolutionListRowDropdown");
            TMP_InputField widthInput = FindByName<TMP_InputField>(view.transform, "CustomWidthInput");
            TMP_InputField heightInput = FindByName<TMP_InputField>(view.transform, "CustomHeightInput");
            TMP_Text validation = FindByName<TMP_Text>(view.transform, "ValidationText");
            Button apply = FindByName<Button>(view.transform, "ApplyDisplayButton");
            Assert.IsNotNull(frameRate);
            Assert.IsNotNull(vsync);
            Assert.IsNotNull(fullScreen);
            Assert.IsNotNull(resolution);
            Assert.IsNotNull(widthInput);
            Assert.IsNotNull(heightInput);
            Assert.IsNotNull(validation);
            Assert.IsNotNull(apply);

            int fpsIndex = FindOptionIndex(frameRate, "60");
            Assert.GreaterOrEqual(fpsIndex, 0, "Frame rate dropdown must contain 60");
            frameRate.value = fpsIndex;
            AssertLastCommand(commands, CommandKind.SetTargetFrameRate, 60);

            vsync.value = 1;
            AssertLastCommand(commands, CommandKind.SetVSync, 1);

            fullScreen.value = 1;
            Assert.AreEqual(FullScreenModeValue.FullScreenWindow, view.PendingMode);

            int resolutionIndex = FindOptionIndexContaining(resolution, "1920x1080");
            Assert.GreaterOrEqual(resolutionIndex, 0, "Resolution dropdown must contain 1920x1080");
            resolution.value = resolutionIndex;
            Assert.AreEqual(1920, view.PendingWidth);
            Assert.AreEqual(1080, view.PendingHeight);

            int countBeforeInvalid = commands.Sent.Count;
            widthInput.onEndEdit.Invoke("100");
            Assert.IsTrue(view.HasValidationError, "Out-of-range width must show validation");
            Assert.IsTrue(validation.gameObject.activeSelf);
            Assert.AreEqual(1920, view.PendingWidth, "Invalid width must not change pending value");
            Assert.AreEqual("1920", widthInput.text, "Invalid width must revert to the pending value");
            Assert.AreEqual(countBeforeInvalid, commands.Sent.Count);

            heightInput.onSubmit.Invoke("900");
            Assert.IsFalse(view.HasValidationError, "Valid input must clear validation");
            Assert.AreEqual(900, view.PendingHeight);

            apply.onClick.Invoke();
            bool sawResolution = false;
            for (int i = 0; i < commands.Sent.Count; i++)
            {
                if (commands.Sent[i].Kind == CommandKind.SetResolution &&
                    commands.Sent[i].Payload is ResolutionValue value &&
                    value.Width == 1920 && value.Height == 900)
                    sawResolution = true;
            }
            Assert.IsTrue(sawResolution, "Apply Display must send the pending resolution");

            states.Raise(BuildDisplayState(true));
            yield return null;
            Assert.IsFalse(frameRate.interactable, "Busy must disable frame rate dropdown");
            Assert.IsFalse(widthInput.interactable, "Busy must disable custom input");
            Assert.IsFalse(apply.interactable, "Busy must disable Apply Display");
        }

        [UnityTest]
        public IEnumerator PipelineEnumDropdownAndNumberInputUpdateDraftsWithValidation()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.SetTab(2);
            yield return null;

            PipelinePageView pipelinePage = instance.GetComponentInChildren<PipelinePageView>(true);
            Assert.IsNotNull(pipelinePage);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            pipelinePage.Bind(states, commands);

            RpBinding enumBinding = RpTunableCatalog.Find("shadows.shadowFilteringQuality");
            RpBinding intBinding = RpTunableCatalog.Find("lightLoop.maxDirectionalLightsOnScreen");
            Assert.IsNotNull(enumBinding);
            Assert.IsNotNull(intBinding);
            states.Raise(BuildPipelineState(new List<RpFieldViewState>
            {
                new RpFieldViewState
                {
                    Descriptor = enumBinding.Descriptor,
                    Value = 0,
                    Availability = RpFieldAvailability.Available
                },
                new RpFieldViewState
                {
                    Descriptor = intBinding.Descriptor,
                    Value = 16,
                    Availability = RpFieldAvailability.Available
                }
            }));
            yield return null;
            pipelinePage.Tree.ToggleGroup("Shadows");
            yield return null;

            Transform enumRow = FindByName<Transform>(instance.transform, "Field_shadows.shadowFilteringQuality", true);
            Transform numberRow = FindByName<Transform>(instance.transform, "Field_lightLoop.maxDirectionalLightsOnScreen", true);
            Assert.IsNotNull(enumRow, "Enum row missing");
            Assert.IsNotNull(numberRow, "Number row missing");

            TMP_Dropdown enumDropdown = FindByName<TMP_Dropdown>(enumRow, "Dropdown");
            TMP_InputField numberInput = FindByName<TMP_InputField>(numberRow, "InputField");
            TMP_Text numberValidation = FindByName<TMP_Text>(numberRow, "ValidationText");
            Assert.IsNotNull(enumDropdown);
            Assert.IsNotNull(numberInput);
            Assert.IsNotNull(numberValidation);
            Assert.AreEqual(enumBinding.Descriptor.EnumNames.Length, enumDropdown.options.Count);

            int beforeEnum = commands.Sent.Count;
            enumDropdown.value = 1;
            Assert.AreEqual(beforeEnum + 1, commands.Sent.Count);
            DebugCommand enumCommand = commands.Sent[commands.Sent.Count - 1];
            Assert.AreEqual(CommandKind.EditRpField, enumCommand.Kind);
            Assert.AreEqual("rp:shadows.shadowFilteringQuality", enumCommand.Key);
            Assert.AreEqual(1, Convert.ToInt32(enumCommand.Payload));

            Assert.AreEqual("16", numberInput.text);
            int beforeInvalid = commands.Sent.Count;
            numberInput.onEndEdit.Invoke("999999");
            Assert.AreEqual(beforeInvalid, commands.Sent.Count, "Out-of-range number must not emit a draft command");
            Assert.IsTrue(numberValidation.gameObject.activeSelf, "Validation text should be visible");
            StringAssert.Contains("范围", numberValidation.text);
            Assert.AreEqual("16", numberInput.text, "Invalid number must revert to the current value");

            numberInput.onSubmit.Invoke("32");
            DebugCommand numberCommand = commands.Sent[commands.Sent.Count - 1];
            Assert.AreEqual(CommandKind.EditRpField, numberCommand.Kind);
            Assert.AreEqual("rp:lightLoop.maxDirectionalLightsOnScreen", numberCommand.Key);
            Assert.AreEqual(32, Convert.ToInt32(numberCommand.Payload));
            Assert.IsFalse(numberValidation.gameObject.activeSelf);

            states.Raise(BuildPipelineState(new List<RpFieldViewState>
            {
                new RpFieldViewState
                {
                    Descriptor = enumBinding.Descriptor,
                    Value = 0,
                    PendingValue = 2,
                    IsDirty = true,
                    Availability = RpFieldAvailability.DisabledByBuildCoverage,
                    AvailabilityReason = "Feature is not covered by the build."
                },
                new RpFieldViewState
                {
                    Descriptor = intBinding.Descriptor,
                    Value = 32,
                    Availability = RpFieldAvailability.Available
                }
            }, true));
            yield return null;

            enumDropdown = FindByName<TMP_Dropdown>(FindByName<Transform>(instance.transform, "Field_shadows.shadowFilteringQuality", true), "Dropdown");
            TMP_Text enumReason = FindByName<TMP_Text>(FindByName<Transform>(instance.transform, "Field_shadows.shadowFilteringQuality", true), "ReasonText");
            Assert.IsNotNull(enumDropdown);
            Assert.IsNotNull(enumReason);
            Assert.IsFalse(enumDropdown.interactable, "Unavailable enum field must disable the dropdown");
            StringAssert.Contains("构建覆盖未声明", enumReason.text);
            Assert.AreEqual(2, enumDropdown.value, "Dropdown should display the pending draft value");
            numberInput = FindByName<TMP_InputField>(FindByName<Transform>(instance.transform, "Field_lightLoop.maxDirectionalLightsOnScreen", true), "InputField");
            Assert.IsNotNull(numberInput);
            Assert.IsFalse(numberInput.interactable, "Busy must disable numeric input");
        }

        [UnityTest]
        public IEnumerator PipelineGroupHeaderCountsAlignInOneColumn()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.SetTab(2);
            yield return null;

            PipelinePageView pipelinePage = instance.GetComponentInChildren<PipelinePageView>(true);
            Assert.IsNotNull(pipelinePage);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            pipelinePage.Bind(states, commands);
            states.Raise(BuildPipelineState(new List<RpFieldViewState>
            {
                MakeGroupBoolField("test.shadows", "Shadows"),
                MakeGroupBoolField("test.lightloop", "LightLoop"),
                MakeGroupBoolField("test.decals", "Decals"),
                MakeGroupBoolField("test.postprocess", "PostProcess"),
                MakeGroupBoolField("test.features", "Features")
            }));
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            string[] names = { "Group_Shadows", "Group_LightLoop", "Group_Decals", "Group_PostProcess", "Group_Features" };
            float? countLeft = null;
            float? titleWidth = null;
            for (int i = 0; i < names.Length; i++)
            {
                Transform header = FindByName<Transform>(instance.transform, names[i], true);
                Assert.IsNotNull(header, "Group header missing: " + names[i]);
                Transform titleTransform = FindByName<Transform>(header, "TitleText", true);
                Transform countTransform = FindByName<Transform>(header, "CountText", true);
                Assert.IsNotNull(titleTransform, "Title missing: " + names[i]);
                Assert.IsNotNull(countTransform, "Count missing: " + names[i]);
                RectTransform titleRect = (RectTransform)titleTransform;
                RectTransform countRect = (RectTransform)countTransform;
                float titleRight = titleRect.anchoredPosition.x + titleRect.rect.width;
                float countX = countRect.anchoredPosition.x;
                Assert.LessOrEqual(titleRight, countX + 0.5f, "Title must not overlap count: " + names[i]);
                if (!countLeft.HasValue)
                    countLeft = countX;
                else
                    Assert.AreEqual(countLeft.Value, countX, 0.5f, "Count column must align: " + names[i]);
                if (!titleWidth.HasValue)
                    titleWidth = titleRect.rect.width;
                else
                    Assert.AreEqual(titleWidth.Value, titleRect.rect.width, 0.5f, "Title column width must match: " + names[i]);
            }
        }

        private static RpFieldViewState MakeGroupBoolField(string id, string groupId)
        {
            return new RpFieldViewState
            {
                Descriptor = new RpFieldDescriptor
                {
                    Id = id,
                    GroupId = groupId,
                    Label = id,
                    Kind = RpValueKind.Bool,
                    Editable = true
                },
                Value = true,
                Availability = RpFieldAvailability.Available
            };
        }

        [UnityTest]
        public IEnumerator CompactLayoutTurnsDisplayAndPipelineRowsIntoTwoLines()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.SetTab(2);
            yield return null;

            ResponsiveLayoutController controller = instance.GetComponentInChildren<ResponsiveLayoutController>(true);
            Assert.IsNotNull(controller);
            Transform boolRow = FindByName<Transform>(instance.transform, "Field_features.supportSSR", true);
            Transform displayRow = FindByName<Transform>(instance.transform, "FrameRateRow", true);
            Assert.IsNotNull(boolRow, "Features field row missing");
            Assert.IsNotNull(displayRow, "Display row missing");
            CompactRowLayout pipelineCompact = boolRow.GetComponent<CompactRowLayout>();
            CompactRowLayout displayCompact = displayRow.GetComponent<CompactRowLayout>();
            Assert.IsNotNull(pipelineCompact);
            Assert.IsNotNull(displayCompact);
            Assert.IsFalse(pipelineCompact.IsCompact);
            Assert.IsFalse(displayCompact.IsCompact);

            ViewportMetrics compactMetrics = new ViewportMetrics(
                new Vector2(600f, 800f),
                new Rect(0f, 0f, 600f, 800f),
                0f,
                1f,
                1f);
            LayoutPlan compactPlan = ResponsiveLayoutSolver.Solve(compactMetrics);
            Assert.IsTrue(compactPlan.Compact, "Expected compact plan for 600x800");
            controller.Apply(compactPlan);
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Assert.IsTrue(pipelineCompact.IsCompact);
            Assert.IsTrue(displayCompact.IsCompact);
            LayoutElement pipelineRowElement = boolRow.GetComponent<LayoutElement>();
            Assert.Greater(pipelineRowElement.preferredHeight, compactPlan.MinTouch, "Compact row must reserve a second line");
            RectTransform labelRect = FindByName<Transform>(boolRow, "Label") as RectTransform;
            RectTransform controlsRect = FindByName<Transform>(boolRow, "Controls") as RectTransform;
            Assert.IsNotNull(labelRect);
            Assert.IsNotNull(controlsRect);
            Assert.Greater(labelRect.anchoredPosition.y, controlsRect.anchoredPosition.y, "Compact label must sit above controls");
            Assert.Greater(labelRect.rect.width, 0f);

            ViewportMetrics landscapeMetrics = new ViewportMetrics(
                new Vector2(1920f, 1080f),
                new Rect(0f, 0f, 1920f, 1080f),
                0f,
                1f,
                1f);
            LayoutPlan landscapePlan = ResponsiveLayoutSolver.Solve(landscapeMetrics);
            Assert.IsFalse(landscapePlan.Compact);
            controller.Apply(landscapePlan);
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            Assert.IsFalse(pipelineCompact.IsCompact);
            Assert.IsFalse(displayCompact.IsCompact);
            Assert.AreEqual(landscapePlan.MinTouch, pipelineRowElement.preferredHeight, 0.5f);
            Assert.AreEqual(labelRect.anchoredPosition.y, controlsRect.anchoredPosition.y, 0.5f, "Landscape row must be single-line");
        }

        [UnityTest]
        public IEnumerator ExpandedPipelinePageSteadyStateDoesNotRepublishUnchangedState()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            Assert.IsNotNull(DebugConsoleBootstrap.Instance);
            IDebugConsole console = DebugConsoleBootstrap.Instance.Console;
            Assert.IsNotNull(console);
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            yield return new WaitForSecondsRealtime(0.25f);
            Button pipelineTab = FindByName<Button>(instance.transform, "TabButton2");
            Assert.IsNotNull(pipelineTab);
            pipelineTab.onClick.Invoke();
            yield return null;
            yield return null;
            yield return null;

            int changes = 0;
            Action<DebugStateSnapshot> handler = _ => changes++;
            console.States.Changed += handler;
            yield return new WaitForSecondsRealtime(0.65f);
            console.States.Changed -= handler;
            Assert.AreEqual(0, changes, "Expanded steady state must not republish identical snapshots on the 4Hz refresh tick.");
        }

        [UnityTest]
        public IEnumerator RealPointerClicksReachBallTabsAndCloseButton()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            Assert.IsNotNull(panel);
            yield return new WaitForSecondsRealtime(0.05f);
            Assert.IsFalse(panel.IsExpanded, "Panel should start collapsed");

            Transform hitArea = FindByName<Transform>(instance.transform, "HitArea");
            Assert.IsNotNull(hitArea);
            GraphicRaycaster raycaster = instance.GetComponent<GraphicRaycaster>();
            Assert.IsNotNull(raycaster);
            Assert.IsNotNull(EventSystem.current, "Bootstrap must provide an EventSystem");

            GameObject ballTop = RaycastTop(raycaster, hitArea);
            GameObject ballHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(ballTop);
            Assert.IsNotNull(ballHandler, "Ball raycast did not hit a click handler; top=" + NameOf(ballTop));
            Assert.IsNotNull(ballHandler.GetComponentInParent<FloatingBallView>(), "Ball top hit should belong to FloatingBallView; top=" + NameOf(ballTop));
            ExecuteEvents.Execute(ballHandler, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            yield return new WaitForSecondsRealtime(0.25f);
            Assert.IsTrue(panel.IsExpanded, "Clicking the ball through raycast must expand the panel");

            Button tabButton = FindByName<Button>(instance.transform, "TabButton2");
            Assert.IsNotNull(tabButton);
            Canvas.ForceUpdateCanvases();
            yield return null;
            GameObject tabTop = RaycastTop(raycaster, tabButton.transform);
            GameObject tabHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(tabTop);
            Assert.AreEqual(tabButton.gameObject, tabHandler, "Panel click was blocked; top hit=" + NameOf(tabTop));
            ExecuteEvents.Execute(tabHandler, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            yield return null;
            Assert.AreEqual(2, panel.ActiveTab, "Raycast click on tab must switch pages");

            Button closeButton = FindByName<Button>(instance.transform, "CloseButton");
            Assert.IsNotNull(closeButton);
            Canvas.ForceUpdateCanvases();
            yield return null;
            GameObject closeTop = RaycastTop(raycaster, closeButton.transform);
            GameObject closeHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(closeTop);
            Assert.AreEqual(closeButton.gameObject, closeHandler, "Close click was blocked; top hit=" + NameOf(closeTop));
            ExecuteEvents.Execute(closeHandler, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            yield return new WaitForSecondsRealtime(0.25f);
            Assert.IsFalse(panel.IsExpanded, "Raycast click on close button must collapse the panel");
        }

        [UnityTest]
        public IEnumerator HeaderTabsAndStatusKeepCompactHeightForContent()
        {
#if UNITY_EDITOR
            DebugUiTheme theme = AssetDatabase.LoadAssetAtPath<DebugUiTheme>(ThemePath);
            Assert.IsNotNull(theme);
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            panel.SetTab(2);
            yield return new WaitForSecondsRealtime(0.25f);
            Canvas.ForceUpdateCanvases();
            yield return null;

            RectTransform panelRect = (RectTransform)panel.transform;
            RectTransform header = (RectTransform)FindByName<Transform>(instance.transform, "Header");
            RectTransform tabBar = (RectTransform)FindByName<Transform>(instance.transform, "TabBar");
            RectTransform statusBar = (RectTransform)FindByName<Transform>(instance.transform, "StatusBar");
            RectTransform content = (RectTransform)FindByName<Transform>(panel.transform, "Content");
            Assert.IsNotNull(header);
            Assert.IsNotNull(tabBar);
            Assert.IsNotNull(statusBar);
            Assert.IsNotNull(content);

            float expectedTabBar = Mathf.Max(UiConstants.DefaultTabBarHeight, theme.fieldHeight);
            Assert.AreEqual(theme.rowHeight, header.rect.height, 1f, "Header must keep the theme rowHeight token");
            Assert.AreEqual(expectedTabBar, tabBar.rect.height, 1f, "TabBar must keep the tab height token");
            Assert.AreEqual(UiConstants.DefaultStatusBarHeight, statusBar.rect.height, 1f, "StatusBar must keep the status height token");
            Assert.AreEqual(0f, header.GetComponent<LayoutElement>().flexibleHeight, 0.001f, "Header must not take flexible height");
            Assert.AreEqual(0f, tabBar.GetComponent<LayoutElement>().flexibleHeight, 0.001f, "TabBar must not take flexible height");
            Assert.AreEqual(0f, statusBar.GetComponent<LayoutElement>().flexibleHeight, 0.001f, "StatusBar must not take flexible height");

            float expectedContent = panelRect.rect.height - theme.rowHeight - expectedTabBar - UiConstants.DefaultStatusBarHeight;
            Assert.AreEqual(expectedContent, content.rect.height, 2f, "Content must receive the remaining panel height");
            Assert.Greater(content.rect.height, panelRect.rect.height * 0.75f, "Inspector/content area must keep the majority of panel height");
#else
            yield return null;
#endif
        }

        [UnityTest]
        public IEnumerator DropdownPopupRendersAbovePanelAndReceivesClicks()
        {
            GameObject instance = InstantiatePrefab();
            yield return null;
            yield return null;
            yield return null;
            DebugPanelView panel = instance.GetComponentInChildren<DebugPanelView>(true);
            panel.Open();
            panel.SetTab(1);
            yield return new WaitForSecondsRealtime(0.25f);
            DisplayPageView view = instance.GetComponentInChildren<DisplayPageView>(true);
            Assert.IsNotNull(view);
            FakeStateSource states = new FakeStateSource();
            RecordingCommandBus commands = new RecordingCommandBus();
            view.Bind(states, commands);
            states.Raise(BuildDisplayState(false));
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return null;

            TMP_Dropdown frameRate = FindByName<TMP_Dropdown>(view.transform, "FrameRateRowDropdown");
            Assert.IsNotNull(frameRate);
            Canvas rootCanvas = instance.GetComponent<Canvas>();
            GraphicRaycaster raycaster = instance.GetComponent<GraphicRaycaster>();
            Assert.IsNotNull(rootCanvas);
            Assert.IsNotNull(raycaster);

            GameObject dropdownTop = RaycastTop(raycaster, frameRate.transform);
            GameObject dropdownHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(dropdownTop);
            Assert.IsNotNull(dropdownHandler, "Dropdown header raycast missed; top=" + NameOf(dropdownTop));
            ExecuteEvents.Execute(dropdownHandler, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            yield return new WaitForSecondsRealtime(0.2f);

            Transform list = frameRate.transform.Find("Dropdown List");
            Assert.IsNotNull(list, "Dropdown list was not created after click");
            Canvas listCanvas = list.GetComponent<Canvas>();
            Assert.IsNotNull(listCanvas);
            Assert.IsTrue(listCanvas.overrideSorting, "Dropdown list must use override sorting");
            Assert.Greater(listCanvas.sortingOrder, rootCanvas.sortingOrder, "Dropdown list canvas must sort above the root panel canvas");

            Toggle targetItem = null;
            Toggle[] toggles = list.GetComponentsInChildren<Toggle>(false);
            for (int i = 0; i < toggles.Length; i++)
            {
                TMP_Text label = toggles[i].GetComponentInChildren<TMP_Text>(true);
                if (label != null && label.text == "90")
                {
                    targetItem = toggles[i];
                    break;
                }
            }
            Assert.IsNotNull(targetItem, "Dropdown list must contain the 90 fps option");
            RectTransform itemRect = (RectTransform)targetItem.transform;
            Vector2 itemScreen = RectTransformUtility.WorldToScreenPoint(null, itemRect.TransformPoint(itemRect.rect.center));
            PointerEventData click = new PointerEventData(EventSystem.current)
            {
                position = itemScreen,
                button = PointerEventData.InputButton.Left
            };
            List<RaycastResult> results = new List<RaycastResult>();
            EventSystem.current.RaycastAll(click, results);
            Assert.Greater(results.Count, 0, "No raycast hits over dropdown option");
            Assert.IsTrue(results[0].gameObject.transform.IsChildOf(list), "Dropdown option must receive the top raycast hit; top=" + NameOf(results[0].gameObject));
            GameObject itemHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(results[0].gameObject);
            Assert.IsNotNull(itemHandler, "Dropdown option has no click handler; top=" + NameOf(results[0].gameObject));
            ExecuteEvents.Execute(itemHandler, click, ExecuteEvents.pointerClickHandler);
            yield return null;
            AssertLastCommand(commands, CommandKind.SetTargetFrameRate, 90);
            yield return new WaitForSecondsRealtime(0.2f);
            Transform listAfterClose = frameRate.transform.Find("Dropdown List");
            Assert.IsTrue(listAfterClose == null || !listAfterClose.gameObject.activeSelf, "Dropdown list should close after selecting an option");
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

        private static string NameOf(GameObject target)
        {
            if (target == null)
                return "<null>";
            Transform parent = target.transform.parent;
            return parent != null ? parent.name + "/" + target.name : target.name;
        }

        private static void AssertSprites(DebugUiTheme theme)
        {
            Assert.IsNotNull(theme.panelSprite, "Theme panel sprite missing");
            Assert.IsNotNull(theme.cardSprite, "Theme card sprite missing");
            Assert.IsNotNull(theme.buttonSprite, "Theme button sprite missing");
            Assert.Greater(theme.panelSprite.border.x, 0f);
            Assert.Greater(theme.cardSprite.border.x, 0f);
            Assert.Greater(theme.buttonSprite.border.x, 0f);
        }

        private static void AssertLastCommand(RecordingCommandBus commands, CommandKind kind, int expectedPayload)
        {
            Assert.Greater(commands.Sent.Count, 0, "Expected command " + kind);
            DebugCommand command = commands.Sent[commands.Sent.Count - 1];
            Assert.AreEqual(kind, command.Kind);
            Assert.AreEqual(expectedPayload, Convert.ToInt32(command.Payload));
        }

        private static int FindOptionIndex(TMP_Dropdown dropdown, string text)
        {
            for (int i = 0; i < dropdown.options.Count; i++)
            {
                if (dropdown.options[i].text == text)
                    return i;
            }
            return -1;
        }

        private static int FindOptionIndexContaining(TMP_Dropdown dropdown, string fragment)
        {
            for (int i = 0; i < dropdown.options.Count; i++)
            {
                if (dropdown.options[i].text != null && dropdown.options[i].text.Contains(fragment))
                    return i;
            }
            return -1;
        }

        private static DebugStateSnapshot BuildDisplayState(bool busy)
        {
            return new DebugStateSnapshot
            {
                State = busy ? SchedulerState.PendingPipeline : SchedulerState.Idle,
                Busy = busy,
                BusyReason = busy ? "Applying pipeline..." : string.Empty,
                Presets = new[]
                {
                    new QualityPresetInfo { Type = GraphicsType.Low, QualityIndex = 0, QualityName = "Low", RpAssetName = "HDRP Performant", IsActive = true }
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
                    QuickResolutions = new[]
                    {
                        new ResolutionValue(1280, 720, 60),
                        new ResolutionValue(1920, 1080, 60)
                    }
                },
                Pipeline = new PipelineSnapshot
                {
                    AssetName = "HDRP Performant",
                    AssetId = 1,
                    IsHdrp = true,
                    Groups = new RpFieldViewState[0],
                    AnyDirty = false,
                    AnyRebuildPending = false
                },
                Perf = new PerfSnapshot
                {
                    Fps = float.NaN,
                    FrameMs = float.NaN,
                    MainThreadMs = float.NaN,
                    DrawCalls = -1,
                    Batches = -1,
                    SetPassCalls = -1,
                    Triangles = -1,
                    Vertices = -1
                },
                SysInfo = new SystemInfoSnapshot
                {
                    DeviceName = "Test",
                    OperatingSystem = "OS",
                    Processor = "CPU",
                    GraphicsDevice = "GPU",
                    GraphicsApi = "API",
                    Pipeline = "HDRP",
                    UnityVersion = "2022.3",
                    SystemMemoryMb = 1024,
                    GraphicsMemoryMb = 512
                },
                ExportStatus = string.Empty
            };
        }

        private static DebugStateSnapshot BuildPipelineState(List<RpFieldViewState> fields, bool busy = false)
        {
            DebugStateSnapshot state = BuildDisplayState(busy);
            state.Pipeline = new PipelineSnapshot
            {
                AssetName = "HDRP Performant",
                AssetId = 1,
                IsHdrp = true,
                Groups = fields,
                AnyDirty = false,
                AnyRebuildPending = false
            };
            bool anyDirty = false;
            for (int i = 0; i < fields.Count; i++)
                anyDirty |= fields[i] != null && fields[i].IsDirty;
            state.Pipeline.AnyDirty = anyDirty;
            return state;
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

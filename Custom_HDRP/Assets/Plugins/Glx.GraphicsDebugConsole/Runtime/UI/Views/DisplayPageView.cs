using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class DisplayPageView : MonoBehaviour
    {
        private static readonly int[] FrameRateOptions = { -1, 30, 60, 90, 120, 144, 165, 240 };
        private static readonly FullScreenModeValue[] FullScreenModes =
        {
            FullScreenModeValue.Windowed,
            FullScreenModeValue.FullScreenWindow,
            FullScreenModeValue.ExclusiveFullScreen,
            FullScreenModeValue.MaximizedWindow
        };

        [SerializeField] private TMP_Text frameRateValueText;
        [SerializeField] private Button frameRatePrevButton;
        [SerializeField] private Button frameRateNextButton;
        [SerializeField] private TMP_Text vsyncValueText;
        [SerializeField] private Button vsyncPrevButton;
        [SerializeField] private Button vsyncNextButton;
        [SerializeField] private TMP_Text fullScreenValueText;
        [SerializeField] private Button fullScreenPrevButton;
        [SerializeField] private Button fullScreenNextButton;
        [SerializeField] private Button nativeButton;
        [SerializeField] private Button res1920Button;
        [SerializeField] private Button res1600Button;
        [SerializeField] private Button res1280Button;
        [SerializeField] private TMP_InputField customWidthInput;
        [SerializeField] private TMP_InputField customHeightInput;
        [SerializeField] private TMP_Text resolutionListText;
        [SerializeField] private Button resolutionPrevButton;
        [SerializeField] private Button resolutionNextButton;
        [SerializeField] private TMP_Text actualStateText;
        [SerializeField] private Button applyDisplayButton;
        private IStateSource _states;
        private ICommandBus _commands;
        private DisplaySnapshot _display;
        private FullScreenModeValue _pendingMode = FullScreenModeValue.FullScreenWindow;
        private int _pendingWidth = 1920;
        private int _pendingHeight = 1080;
        private int _resolutionIndex = -1;
        private bool _wired;

        public FullScreenModeValue PendingMode
        {
            get { return _pendingMode; }
        }

        public int PendingWidth
        {
            get { return _pendingWidth; }
        }

        public int PendingHeight
        {
            get { return _pendingHeight; }
        }

        public void Bind(IStateSource states, ICommandBus commands)
        {
            Wire();
            if (_states != null)
                _states.Changed -= HandleStateChanged;
            _states = states;
            _commands = commands;
            if (_states != null)
            {
                _states.Changed += HandleStateChanged;
                if (_states.Current != null)
                    HandleStateChanged(_states.Current);
            }
        }

        private void Awake()
        {
            Wire();
        }

        private void OnEnable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
            DebugLocalization.LanguageChanged += HandleLanguageChanged;
            if (_states != null && _states.Current != null)
                HandleStateChanged(_states.Current);
        }

        private void OnDisable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
        }

        private void OnDestroy()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
            if (_states != null)
                _states.Changed -= HandleStateChanged;
        }

        private void HandleLanguageChanged()
        {
            if (_display != null)
                RenderDisplayTexts();
        }

        private void Wire()
        {
            if (_wired)
                return;
            if (frameRatePrevButton != null)
                frameRatePrevButton.onClick.AddListener(() => StepFrameRate(-1));
            if (frameRateNextButton != null)
                frameRateNextButton.onClick.AddListener(() => StepFrameRate(1));
            if (vsyncPrevButton != null)
                vsyncPrevButton.onClick.AddListener(() => StepVSync(-1));
            if (vsyncNextButton != null)
                vsyncNextButton.onClick.AddListener(() => StepVSync(1));
            if (fullScreenPrevButton != null)
                fullScreenPrevButton.onClick.AddListener(() => StepFullScreenMode(-1));
            if (fullScreenNextButton != null)
                fullScreenNextButton.onClick.AddListener(() => StepFullScreenMode(1));
            if (nativeButton != null)
                nativeButton.onClick.AddListener(() => SelectResolution(Screen.currentResolution.width, Screen.currentResolution.height));
            if (res1920Button != null)
                res1920Button.onClick.AddListener(() => SelectResolution(1920, 1080));
            if (res1600Button != null)
                res1600Button.onClick.AddListener(() => SelectResolution(1600, 900));
            if (res1280Button != null)
                res1280Button.onClick.AddListener(() => SelectResolution(1280, 720));
            if (resolutionPrevButton != null)
                resolutionPrevButton.onClick.AddListener(() => StepResolution(-1));
            if (resolutionNextButton != null)
                resolutionNextButton.onClick.AddListener(() => StepResolution(1));
            if (customWidthInput != null)
                customWidthInput.onEndEdit.AddListener(value => ApplyCustomInput(value, true));
            if (customHeightInput != null)
                customHeightInput.onEndEdit.AddListener(value => ApplyCustomInput(value, false));
            if (applyDisplayButton != null)
                applyDisplayButton.onClick.AddListener(ApplyDisplay);
            _wired = true;
        }

        private void HandleStateChanged(DebugStateSnapshot state)
        {
            if (state == null || state.Display == null)
                return;
            _display = state.Display;
            _pendingMode = _display.FullScreenMode;
            _pendingWidth = _display.Width;
            _pendingHeight = _display.Height;
            _resolutionIndex = -1;
            RenderDisplayTexts();
        }

        private void RenderDisplayTexts()
        {
            if (_display == null)
                return;
            if (frameRateValueText != null)
                frameRateValueText.text = FormatFrameRate(_display.TargetFrameRate);
            if (vsyncValueText != null)
                vsyncValueText.text = FormatVSync(_display.VSyncCount);
            if (fullScreenValueText != null)
                fullScreenValueText.text = _pendingMode.ToString();
            if (customWidthInput != null && !customWidthInput.isFocused)
                customWidthInput.text = _pendingWidth.ToString(CultureInfo.InvariantCulture);
            if (customHeightInput != null && !customHeightInput.isFocused)
                customHeightInput.text = _pendingHeight.ToString(CultureInfo.InvariantCulture);
            if (resolutionListText != null)
                resolutionListText.text = FormatResolution(_pendingWidth, _pendingHeight);
            if (actualStateText != null)
            {
                actualStateText.text = DebugLocalization.T("当前: ", "Current: ") + _display.Width + "x" + _display.Height + "@" + _display.RefreshRate +
                                       " · " + _display.FullScreenMode + " · " +
                                       DebugLocalization.T("目标帧率 ", "Target FPS ") + FormatFrameRate(_display.TargetFrameRate) +
                                       " · VSync " + FormatVSync(_display.VSyncCount);
            }
        }

        private void StepFrameRate(int direction)
        {
            int current = _display != null ? _display.TargetFrameRate : -1;
            int index = FindIndex(FrameRateOptions, current);
            if (index < 0)
                index = direction > 0 ? 0 : FrameRateOptions.Length - 1;
            else
                index = (index + direction + FrameRateOptions.Length) % FrameRateOptions.Length;
            int next = FrameRateOptions[index];
            if (frameRateValueText != null)
                frameRateValueText.text = FormatFrameRate(next);
            Send(CommandKind.SetTargetFrameRate, CommandPhase.Immediate, "fps", next);
        }

        private void StepVSync(int direction)
        {
            int current = _display != null ? _display.VSyncCount : 0;
            int next = ((current + direction) % 3 + 3) % 3;
            if (vsyncValueText != null)
                vsyncValueText.text = FormatVSync(next);
            Send(CommandKind.SetVSync, CommandPhase.Immediate, "vsync", next);
        }

        private void StepFullScreenMode(int direction)
        {
            int index = Array.IndexOf(FullScreenModes, _pendingMode);
            if (index < 0)
                index = 0;
            index = (index + direction + FullScreenModes.Length) % FullScreenModes.Length;
            _pendingMode = FullScreenModes[index];
            if (fullScreenValueText != null)
                fullScreenValueText.text = _pendingMode.ToString();
        }

        private void SelectResolution(int width, int height)
        {
            _pendingWidth = width;
            _pendingHeight = height;
            _resolutionIndex = -1;
            if (customWidthInput != null && !customWidthInput.isFocused)
                customWidthInput.text = width.ToString(CultureInfo.InvariantCulture);
            if (customHeightInput != null && !customHeightInput.isFocused)
                customHeightInput.text = height.ToString(CultureInfo.InvariantCulture);
            if (resolutionListText != null)
                resolutionListText.text = FormatResolution(width, height);
        }

        private void StepResolution(int direction)
        {
            if (_display == null || _display.QuickResolutions == null || _display.QuickResolutions.Count == 0)
                return;
            int count = _display.QuickResolutions.Count;
            if (_resolutionIndex < 0)
                _resolutionIndex = FindResolutionIndex(_display.QuickResolutions, _pendingWidth, _pendingHeight);
            _resolutionIndex = (_resolutionIndex + direction + count) % count;
            ResolutionValue value = _display.QuickResolutions[_resolutionIndex];
            SelectResolution(value.Width, value.Height);
            if (resolutionListText != null)
                resolutionListText.text = FormatResolution(value.Width, value.Height, value.RefreshRate);
        }

        private void ApplyCustomInput(string value, bool width)
        {
            int parsed;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                return;
            if (width)
                _pendingWidth = Mathf.Max(320, parsed);
            else
                _pendingHeight = Mathf.Max(320, parsed);
        }

        private void ApplyDisplay()
        {
            Send(CommandKind.SetFullScreenMode, CommandPhase.Display, "mode", _pendingMode);
            Send(CommandKind.SetResolution, CommandPhase.Display, "res", new ResolutionValue(_pendingWidth, _pendingHeight));
        }

        private void Send(CommandKind kind, CommandPhase phase, string key, object payload)
        {
            if (_commands == null)
                return;
            _commands.Send(new DebugCommand(kind, phase, key, payload));
        }

        private static int FindIndex(int[] options, int value)
        {
            for (int i = 0; i < options.Length; i++)
            {
                if (options[i] == value)
                    return i;
            }
            return -1;
        }

        private static int FindResolutionIndex(System.Collections.Generic.IReadOnlyList<ResolutionValue> resolutions, int width, int height)
        {
            for (int i = 0; i < resolutions.Count; i++)
            {
                if (resolutions[i].Width == width && resolutions[i].Height == height)
                    return i;
            }
            return 0;
        }

        private static string FormatFrameRate(int value)
        {
            return value < 0 ? "Unlimited (-1)" : value.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatVSync(int value)
        {
            switch (value)
            {
                case 0: return "Off";
                case 1: return "Every VBlank";
                case 2: return "Second VBlank";
                default: return value.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static string FormatResolution(int width, int height, int refreshRate = 0)
        {
            return refreshRate > 0
                ? width + "x" + height + " @" + refreshRate + "Hz"
                : width + "x" + height;
        }
    }
}

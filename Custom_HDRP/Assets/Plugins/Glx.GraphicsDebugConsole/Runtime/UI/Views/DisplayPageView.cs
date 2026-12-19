using System;
using System.Collections.Generic;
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
        private const int MinCustomSize = 320;
        private const int MaxCustomSize = 16384;

        [SerializeField] private TMP_Dropdown frameRateDropdown;
        [SerializeField] private TMP_Dropdown vsyncDropdown;
        [SerializeField] private TMP_Dropdown fullScreenDropdown;
        [SerializeField] private TMP_Dropdown resolutionDropdown;
        [SerializeField] private Button nativeButton;
        [SerializeField] private Button res1920Button;
        [SerializeField] private Button res1600Button;
        [SerializeField] private Button res1280Button;
        [SerializeField] private TMP_InputField customWidthInput;
        [SerializeField] private TMP_InputField customHeightInput;
        [SerializeField] private TMP_Text validationText;
        [SerializeField] private TMP_Text actualStateText;
        [SerializeField] private Button applyDisplayButton;
        private readonly List<int> _frameRateValues = new List<int>();
        private readonly List<ResolutionValue> _resolutionValues = new List<ResolutionValue>();
        private IStateSource _states;
        private ICommandBus _commands;
        private DisplaySnapshot _display;
        private FullScreenModeValue _pendingMode = FullScreenModeValue.FullScreenWindow;
        private int _pendingWidth = 1920;
        private int _pendingHeight = 1080;
        private int _frameRateExtra = int.MinValue;
        private int _vsyncOptionCount = -1;
        private bool _busy;
        private float _minTouch = UiConstants.DefaultFieldHeight;
        private bool _compact;
        private bool _updating;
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

        public bool HasValidationError
        {
            get { return validationText != null && validationText.gameObject.activeSelf; }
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

        public void SetMinTouch(float minTouch)
        {
            float value = Mathf.Max(UiConstants.DefaultFieldHeight, minTouch);
            if (Mathf.Approximately(value, _minTouch) && _minTouchInitialized)
                return;
            _minTouch = value;
            _minTouchInitialized = true;
            ApplyCompactRows();
        }

        private bool _minTouchInitialized;

        public void SetCompact(bool compact)
        {
            if (_compact == compact)
                return;
            _compact = compact;
            ApplyCompactRows();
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
            RebuildFixedOptions();
            if (_display != null)
                RenderDisplayTexts();
        }

        private void Wire()
        {
            if (_wired)
                return;
            if (frameRateDropdown != null)
                frameRateDropdown.onValueChanged.AddListener(HandleFrameRateChanged);
            if (vsyncDropdown != null)
                vsyncDropdown.onValueChanged.AddListener(HandleVSyncChanged);
            if (fullScreenDropdown != null)
                fullScreenDropdown.onValueChanged.AddListener(HandleFullScreenChanged);
            if (resolutionDropdown != null)
                resolutionDropdown.onValueChanged.AddListener(HandleResolutionChanged);
            if (nativeButton != null)
                nativeButton.onClick.AddListener(() => SelectResolution(Screen.currentResolution.width, Screen.currentResolution.height, 0));
            if (res1920Button != null)
                res1920Button.onClick.AddListener(() => SelectResolution(1920, 1080, 0));
            if (res1600Button != null)
                res1600Button.onClick.AddListener(() => SelectResolution(1600, 900, 0));
            if (res1280Button != null)
                res1280Button.onClick.AddListener(() => SelectResolution(1280, 720, 0));
            if (customWidthInput != null)
            {
                customWidthInput.onEndEdit.AddListener(value => ApplyCustomInput(value, true));
                customWidthInput.onSubmit.AddListener(value => ApplyCustomInput(value, true));
            }
            if (customHeightInput != null)
            {
                customHeightInput.onEndEdit.AddListener(value => ApplyCustomInput(value, false));
                customHeightInput.onSubmit.AddListener(value => ApplyCustomInput(value, false));
            }
            if (applyDisplayButton != null)
                applyDisplayButton.onClick.AddListener(ApplyDisplay);
            _wired = true;
        }

        private void HandleStateChanged(DebugStateSnapshot state)
        {
            if (state == null || state.Display == null)
                return;
            _display = state.Display;
            _busy = state.Busy;
            _pendingMode = _display.FullScreenMode;
            _pendingWidth = _display.Width;
            _pendingHeight = _display.Height;
            SetValidation(null);
            RebuildFrameRateOptions(_display.TargetFrameRate);
            RebuildResolutionOptions();
            RebuildFullScreenOptions();
            if (_vsyncOptionCount != 3)
                RebuildVSyncOptions();
            RenderDisplayTexts();
        }

        private void RebuildFixedOptions()
        {
            RebuildVSyncOptions();
            RebuildFrameRateOptions(_display != null ? _display.TargetFrameRate : -1);
            RebuildFullScreenOptions();
            RebuildResolutionOptions();
        }

        private void RebuildVSyncOptions()
        {
            if (vsyncDropdown == null)
                return;
            string[] labels =
            {
                DebugLocalization.T("Off (0)", "Off (0)"),
                DebugLocalization.T("Every VBlank (1)", "Every VBlank (1)"),
                DebugLocalization.T("Second VBlank (2)", "Second VBlank (2)")
            };
            _updating = true;
            vsyncDropdown.ClearOptions();
            vsyncDropdown.AddOptions(new List<string>(labels));
            _vsyncOptionCount = labels.Length;
            _updating = false;
        }

        private void RebuildFrameRateOptions(int current)
        {
            if (frameRateDropdown == null)
                return;
            int extra = Contains(FrameRateOptions, current) ? int.MinValue : current;
            if (_frameRateValues.Count == FrameRateOptions.Length + (extra == int.MinValue ? 0 : 1) && extra == _frameRateExtra)
                return;
            _frameRateExtra = extra;
            _frameRateValues.Clear();
            var labels = new List<string>(FrameRateOptions.Length + 1);
            for (int i = 0; i < FrameRateOptions.Length; i++)
            {
                int value = FrameRateOptions[i];
                _frameRateValues.Add(value);
                labels.Add(FormatFrameRateLabel(value));
            }
            if (extra != int.MinValue)
            {
                _frameRateValues.Add(extra);
                labels.Add(extra.ToString(CultureInfo.InvariantCulture));
            }
            _updating = true;
            frameRateDropdown.ClearOptions();
            frameRateDropdown.AddOptions(labels);
            _updating = false;
        }

        private void RebuildFullScreenOptions()
        {
            if (fullScreenDropdown == null)
                return;
            var labels = new List<string>(FullScreenModes.Length);
            for (int i = 0; i < FullScreenModes.Length; i++)
                labels.Add(FormatFullScreenMode(FullScreenModes[i]));
            _updating = true;
            fullScreenDropdown.ClearOptions();
            fullScreenDropdown.AddOptions(labels);
            _updating = false;
        }

        private void RebuildResolutionOptions()
        {
            if (resolutionDropdown == null)
                return;
            _resolutionValues.Clear();
            var labels = new List<string>();
            IReadOnlyList<ResolutionValue> quick = _display != null ? _display.QuickResolutions : null;
            if (quick != null)
            {
                for (int i = 0; i < quick.Count; i++)
                {
                    ResolutionValue value = quick[i];
                    int existing = FindResolutionIndex(_resolutionValues, value.Width, value.Height);
                    if (existing >= 0)
                    {
                        if (value.RefreshRate > _resolutionValues[existing].RefreshRate)
                            _resolutionValues[existing] = value;
                        continue;
                    }
                    _resolutionValues.Add(value);
                    labels.Add(FormatResolution(value.Width, value.Height, value.RefreshRate));
                }
            }
            if (FindResolutionIndex(_resolutionValues, _pendingWidth, _pendingHeight) < 0)
            {
                ResolutionValue current = new ResolutionValue(_pendingWidth, _pendingHeight);
                _resolutionValues.Add(current);
                labels.Add(FormatResolution(current.Width, current.Height));
            }
            _updating = true;
            resolutionDropdown.ClearOptions();
            resolutionDropdown.AddOptions(labels);
            _updating = false;
        }

        private void RenderDisplayTexts()
        {
            if (_display == null)
                return;
            RebuildFrameRateOptions(_display.TargetFrameRate);
            _updating = true;
            if (frameRateDropdown != null)
            {
                int index = IndexOf(_frameRateValues, _display.TargetFrameRate);
                frameRateDropdown.SetValueWithoutNotify(index >= 0 ? index : 0);
                frameRateDropdown.RefreshShownValue();
            }
            if (vsyncDropdown != null)
            {
                vsyncDropdown.SetValueWithoutNotify(Mathf.Clamp(_display.VSyncCount, 0, 2));
                vsyncDropdown.RefreshShownValue();
            }
            if (fullScreenDropdown != null)
            {
                int index = Array.IndexOf(FullScreenModes, _pendingMode);
                fullScreenDropdown.SetValueWithoutNotify(index >= 0 ? index : 0);
                fullScreenDropdown.RefreshShownValue();
            }
            if (resolutionDropdown != null)
            {
                int index = FindResolutionIndex(_resolutionValues, _pendingWidth, _pendingHeight);
                resolutionDropdown.SetValueWithoutNotify(index >= 0 ? index : 0);
                resolutionDropdown.RefreshShownValue();
            }
            if (customWidthInput != null && !customWidthInput.isFocused)
                customWidthInput.text = _pendingWidth.ToString(CultureInfo.InvariantCulture);
            if (customHeightInput != null && !customHeightInput.isFocused)
                customHeightInput.text = _pendingHeight.ToString(CultureInfo.InvariantCulture);
            _updating = false;
            if (actualStateText != null)
            {
                actualStateText.text = DebugLocalization.T("当前: ", "Current: ") + _display.Width + "x" + _display.Height + "@" + _display.RefreshRate +
                                       " · " + FormatFullScreenMode(_display.FullScreenMode) + " · " +
                                       DebugLocalization.T("目标帧率 ", "Target FPS ") + FormatFrameRateLabel(_display.TargetFrameRate) +
                                       " · VSync " + FormatVSync(_display.VSyncCount);
            }
            bool enabled = !_busy;
            if (frameRateDropdown != null)
                frameRateDropdown.interactable = enabled;
            if (vsyncDropdown != null)
                vsyncDropdown.interactable = enabled;
            if (fullScreenDropdown != null)
                fullScreenDropdown.interactable = enabled;
            if (resolutionDropdown != null)
                resolutionDropdown.interactable = enabled;
            if (nativeButton != null)
                nativeButton.interactable = enabled;
            if (res1920Button != null)
                res1920Button.interactable = enabled;
            if (res1600Button != null)
                res1600Button.interactable = enabled;
            if (res1280Button != null)
                res1280Button.interactable = enabled;
            if (customWidthInput != null)
                customWidthInput.interactable = enabled;
            if (customHeightInput != null)
                customHeightInput.interactable = enabled;
            if (applyDisplayButton != null)
                applyDisplayButton.interactable = enabled;
        }

        private void HandleFrameRateChanged(int index)
        {
            if (_updating || index < 0 || index >= _frameRateValues.Count)
                return;
            int next = _frameRateValues[index];
            Send(CommandKind.SetTargetFrameRate, CommandPhase.Immediate, "fps", next);
        }

        private void HandleVSyncChanged(int index)
        {
            if (_updating || index < 0 || index > 2)
                return;
            Send(CommandKind.SetVSync, CommandPhase.Immediate, "vsync", index);
        }

        private void HandleFullScreenChanged(int index)
        {
            if (_updating || index < 0 || index >= FullScreenModes.Length)
                return;
            _pendingMode = FullScreenModes[index];
        }

        private void HandleResolutionChanged(int index)
        {
            if (_updating || index < 0 || index >= _resolutionValues.Count)
                return;
            ResolutionValue value = _resolutionValues[index];
            SelectResolution(value.Width, value.Height, value.RefreshRate);
        }

        private void SelectResolution(int width, int height, int refreshRate)
        {
            _pendingWidth = width;
            _pendingHeight = height;
            SetValidation(null);
            if (customWidthInput != null && !customWidthInput.isFocused)
                customWidthInput.text = width.ToString(CultureInfo.InvariantCulture);
            if (customHeightInput != null && !customHeightInput.isFocused)
                customHeightInput.text = height.ToString(CultureInfo.InvariantCulture);
            if (resolutionDropdown == null)
                return;
            int index = FindResolutionIndex(_resolutionValues, width, height);
            if (index < 0)
            {
                ResolutionValue value = new ResolutionValue(width, height, refreshRate);
                _resolutionValues.Add(value);
                resolutionDropdown.AddOptions(new List<string> { FormatResolution(width, height, refreshRate) });
                index = _resolutionValues.Count - 1;
            }
            _updating = true;
            resolutionDropdown.SetValueWithoutNotify(index);
            resolutionDropdown.RefreshShownValue();
            _updating = false;
        }

        private void ApplyCustomInput(string value, bool width)
        {
            string text = value != null ? value.Trim() : string.Empty;
            int parsed;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ||
                parsed < MinCustomSize || parsed > MaxCustomSize)
            {
                string message = width
                    ? DebugLocalization.T("宽度需为 " + MinCustomSize + "–" + MaxCustomSize + " 的整数", "Width must be an integer between " + MinCustomSize + " and " + MaxCustomSize)
                    : DebugLocalization.T("高度需为 " + MinCustomSize + "–" + MaxCustomSize + " 的整数", "Height must be an integer between " + MinCustomSize + " and " + MaxCustomSize);
                SetValidation(message);
                TMP_InputField target = width ? customWidthInput : customHeightInput;
                if (target != null)
                    target.text = (width ? _pendingWidth : _pendingHeight).ToString(CultureInfo.InvariantCulture);
                return;
            }
            SetValidation(null);
            int nextWidth = width ? parsed : _pendingWidth;
            int nextHeight = width ? _pendingHeight : parsed;
            SelectResolution(nextWidth, nextHeight, 0);
        }

        private void SetValidation(string message)
        {
            if (validationText == null)
                return;
            bool visible = !string.IsNullOrEmpty(message);
            validationText.text = visible ? message : string.Empty;
            validationText.gameObject.SetActive(visible);
        }

        private void ApplyCompactRows()
        {
            CompactRowLayout[] rows = GetComponentsInChildren<CompactRowLayout>(true);
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i] != null)
                    rows[i].SetLayout(_compact, _minTouch);
            }
        }

        private void ApplyDisplay()
        {
            if (_busy)
                return;
            Send(CommandKind.SetFullScreenMode, CommandPhase.Display, "mode", _pendingMode);
            Send(CommandKind.SetResolution, CommandPhase.Display, "res", new ResolutionValue(_pendingWidth, _pendingHeight));
        }

        private void Send(CommandKind kind, CommandPhase phase, string key, object payload)
        {
            if (_commands == null)
                return;
            _commands.Send(new DebugCommand(kind, phase, key, payload));
        }

        private static int FindResolutionIndex(IReadOnlyList<ResolutionValue> resolutions, int width, int height)
        {
            for (int i = 0; i < resolutions.Count; i++)
            {
                if (resolutions[i].Width == width && resolutions[i].Height == height)
                    return i;
            }
            return -1;
        }

        private static bool Contains(int[] options, int value)
        {
            for (int i = 0; i < options.Length; i++)
            {
                if (options[i] == value)
                    return true;
            }
            return false;
        }

        private static int IndexOf(List<int> options, int value)
        {
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i] == value)
                    return i;
            }
            return -1;
        }

        private static string FormatFrameRateLabel(int value)
        {
            return value < 0
                ? DebugLocalization.T("无限制 (-1)", "Unlimited (-1)")
                : value.ToString(CultureInfo.InvariantCulture);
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

        private static string FormatFullScreenMode(FullScreenModeValue mode)
        {
            switch (mode)
            {
                case FullScreenModeValue.Windowed: return DebugLocalization.T("窗口", "Windowed");
                case FullScreenModeValue.FullScreenWindow: return DebugLocalization.T("全屏窗口", "FullScreenWindow");
                case FullScreenModeValue.ExclusiveFullScreen: return DebugLocalization.T("独占全屏", "ExclusiveFullScreen");
                case FullScreenModeValue.MaximizedWindow: return DebugLocalization.T("最大化窗口", "MaximizedWindow");
                default: return mode.ToString();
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

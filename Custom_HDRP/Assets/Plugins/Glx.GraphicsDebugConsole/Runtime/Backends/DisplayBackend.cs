using System;
using System.Collections.Generic;
using Glx.GraphicsDebug.Core;
using UnityEngine;

namespace Glx.GraphicsDebug.Runtime.Backends
{
    public readonly struct DisplayApplyResult
    {
        public readonly bool Accepted;
        public readonly bool Settling;
        public readonly DisplaySnapshot Snapshot;
        public readonly string Error;

        public DisplayApplyResult(bool accepted, bool settling, DisplaySnapshot snapshot, string error)
        {
            Accepted = accepted;
            Settling = settling;
            Snapshot = snapshot;
            Error = error;
        }
    }

    public sealed class DisplayBackend : IDisplayBackend
    {
        public const int SettleFrames = 2;

        private readonly Func<int> _frame;
        private readonly Action<string> _log;
        private int _settleUntilFrame = -1;
        private int _requestedWidth;
        private int _requestedHeight;
        private FullScreenMode _requestedMode;

        public DisplayBackend(Func<int> frame = null, Action<string> log = null)
        {
            _frame = frame ?? (() => Time.frameCount);
            _log = log;
        }

        public DisplaySnapshot ReadCurrent()
        {
            var quick = new List<ResolutionValue>();
            try
            {
                Resolution[] resolutions = Screen.resolutions;
                if (resolutions != null)
                {
                    for (int i = 0; i < resolutions.Length; i++)
                        quick.Add(new ResolutionValue(resolutions[i].width, resolutions[i].height, ReadRefreshRate(resolutions[i])));
                }
            }
            catch
            {
            }

            int refreshRate = 0;
            try
            {
                refreshRate = ReadRefreshRate(Screen.currentResolution);
            }
            catch
            {
            }

            return new DisplaySnapshot
            {
                TargetFrameRate = Application.targetFrameRate,
                VSyncCount = QualitySettings.vSyncCount,
                FullScreenMode = ToCoreMode(Screen.fullScreenMode),
                Width = Screen.width,
                Height = Screen.height,
                RefreshRate = refreshRate,
                QuickResolutions = quick
            };
        }

        public void Apply(IReadOnlyList<DebugCommand> commands)
        {
            if (commands == null || commands.Count == 0)
                return;

            int width = Screen.width;
            int height = Screen.height;
            FullScreenMode mode = Screen.fullScreenMode;
            bool resolutionRequested = false;
            for (int i = 0; i < commands.Count; i++)
            {
                DebugCommand command = commands[i];
                switch (command.Kind)
                {
                    case CommandKind.SetTargetFrameRate:
                        if (command.Payload != null)
                            SetTargetFrameRate(Convert.ToInt32(command.Payload));
                        break;
                    case CommandKind.SetVSync:
                        if (command.Payload != null)
                            SetVSync(Convert.ToInt32(command.Payload));
                        break;
                    case CommandKind.SetFullScreenMode:
                        if (command.Payload != null)
                        {
                            mode = ToUnityMode(command.Payload);
                            resolutionRequested = true;
                        }
                        break;
                    case CommandKind.SetResolution:
                        if (TryReadResolution(command.Payload, out ResolutionValue resolution))
                        {
                            width = resolution.Width;
                            height = resolution.Height;
                            resolutionRequested = true;
                        }
                        break;
                }
            }
            if (resolutionRequested)
            {
                DisplayApplyResult result = SetResolution(width, height, mode);
                if (!result.Accepted && !string.IsNullOrEmpty(result.Error))
                    _log?.Invoke("[GraphicsDebugConsole] Display resolution rejected: " + result.Error);
            }
        }

        public DisplayApplyResult SetResolution(int width, int height, FullScreenMode mode)
        {
            if (!IsValidResolution(width, height))
                return new DisplayApplyResult(false, false, ReadCurrent(), "Resolution is outside the supported display range.");
            try
            {
                Screen.SetResolution(width, height, mode);
                _requestedWidth = width;
                _requestedHeight = height;
                _requestedMode = mode;
                _settleUntilFrame = _frame() + SettleFrames;
                return new DisplayApplyResult(true, true, ReadCurrent(), null);
            }
            catch (Exception exception)
            {
                _log?.Invoke("[GraphicsDebugConsole] Display resolution failed: " + exception.Message);
                return new DisplayApplyResult(false, false, ReadCurrent(), exception.Message);
            }
        }

        public DisplayApplyResult SetTargetFrameRate(int value)
        {
            if (value != -1 && (value < 1 || value > 1000))
                return new DisplayApplyResult(false, false, ReadCurrent(), "Target frame rate must be -1 or between 1 and 1000.");
            Application.targetFrameRate = value;
            return new DisplayApplyResult(true, false, ReadCurrent(), null);
        }

        public DisplayApplyResult SetVSync(int value)
        {
            int clamped = Mathf.Clamp(value, 0, 2);
            if (clamped != value)
                _log?.Invoke("[GraphicsDebugConsole] VSync value was clamped to " + clamped + ".");
            QualitySettings.vSyncCount = clamped;
            return new DisplayApplyResult(true, false, ReadCurrent(), null);
        }

        public DisplayApplyResult PollResolutionSettle()
        {
            if (!IsSettling)
                return new DisplayApplyResult(true, false, ReadCurrent(), null);
            if (_frame() < _settleUntilFrame)
                return new DisplayApplyResult(true, true, ReadCurrent(), null);

            DisplaySnapshot snapshot = ReadCurrent();
            _settleUntilFrame = -1;
            bool matched = snapshot.Width == _requestedWidth && snapshot.Height == _requestedHeight && snapshot.FullScreenMode == ToCoreMode(_requestedMode);
            if (!matched)
                _log?.Invoke("[GraphicsDebugConsole] Display settle readback differs from request.");
            return new DisplayApplyResult(true, false, snapshot, matched ? null : "Display readback differs from the requested resolution.");
        }

        public bool IsSettling => _settleUntilFrame >= 0;

        private static bool IsValidResolution(int width, int height)
        {
            if (width < 320 || height < 320)
                return false;
            Resolution[] resolutions;
            try
            {
                resolutions = Screen.resolutions;
            }
            catch
            {
                return true;
            }
            if (resolutions == null || resolutions.Length == 0)
                return true;
            int maxWidth = 0;
            int maxHeight = 0;
            for (int i = 0; i < resolutions.Length; i++)
            {
                maxWidth = Mathf.Max(maxWidth, resolutions[i].width);
                maxHeight = Mathf.Max(maxHeight, resolutions[i].height);
            }
            return width <= maxWidth && height <= maxHeight;
        }

        private static bool TryReadResolution(object payload, out ResolutionValue resolution)
        {
            if (payload is ResolutionValue value)
            {
                resolution = value;
                return true;
            }
            resolution = default(ResolutionValue);
            return false;
        }

        private static FullScreenMode ToUnityMode(object value)
        {
            if (value is FullScreenMode)
                return (FullScreenMode)value;
            if (value is FullScreenModeValue)
            {
                switch ((FullScreenModeValue)value)
                {
                    case FullScreenModeValue.ExclusiveFullScreen: return FullScreenMode.ExclusiveFullScreen;
                    case FullScreenModeValue.MaximizedWindow: return FullScreenMode.MaximizedWindow;
                    case FullScreenModeValue.Windowed: return FullScreenMode.Windowed;
                    default: return FullScreenMode.FullScreenWindow;
                }
            }
            return (FullScreenMode)Convert.ToInt32(value);
        }

        private static FullScreenModeValue ToCoreMode(FullScreenMode value)
        {
            switch (value)
            {
                case FullScreenMode.ExclusiveFullScreen: return FullScreenModeValue.ExclusiveFullScreen;
                case FullScreenMode.MaximizedWindow: return FullScreenModeValue.MaximizedWindow;
                case FullScreenMode.Windowed: return FullScreenModeValue.Windowed;
                default: return FullScreenModeValue.FullScreenWindow;
            }
        }

        private static int ReadRefreshRate(Resolution resolution)
        {
            try
            {
                double value = resolution.refreshRateRatio.value;
                if (double.IsNaN(value) || double.IsInfinity(value))
                    return 0;
                return Mathf.RoundToInt((float)value);
            }
            catch
            {
                return 0;
            }
        }
    }
}

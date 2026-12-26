using System;
using System.Collections.Generic;
using Glx.DLSSRR.Contracts;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Glx.DLSSRR.PlayModeTests")]

namespace Glx.DLSSRR.Runtime
{
    // Optional W1 capability input. C0 optimal settings has no preset or range arguments.
    public readonly struct DlssRRRequirements
    {
        public readonly uint MinWidth, MinHeight, MaxWidth, MaxHeight, PresetMask, ModeMask;
        public DlssRRRequirements(uint minWidth, uint minHeight, uint maxWidth, uint maxHeight,
            uint presetMask = 1, uint modeMask = 0x3e)
        {
            MinWidth = minWidth;
            MinHeight = minHeight;
            MaxWidth = maxWidth;
            MaxHeight = maxHeight;
            PresetMask = presetMask;
            ModeMask = modeMask;
        }
    }

    public readonly struct DlssRRSupport
    {
        public readonly DlssRRAvailability Availability;
        public readonly int Code;
        public readonly string Reason;
        public readonly DlssRRRequirements Requirements;
        internal DlssRRSupport(DlssRRAvailability availability, int code, string reason, DlssRRRequirements requirements)
        {
            Availability = availability;
            Code = code;
            Reason = reason;
            Requirements = requirements;
        }
    }

    // Main thread only. No backend is installed by default in W1.
    public sealed partial class DLSSRRRuntimeService : IDlssRRRuntimeService, IDisposable
    {
        sealed class State
        {
            public DlssRRActiveMode Active;
            public DlssRRAvailability Availability = DlssRRAvailability.Initializing;
            public DlssRRExecutionOutcome Outcome;
            public uint Completed, Revision, Epoch;
            public ulong ResetRequested, ResetRecorded, ResetInFlight;
            public int ResetTicket;
            public int Code, Submission;
            public string Reason;
            public ulong Vram;
            public bool Latched, Reported;
        }

        IDlssRRBackend backend;
        string backendUnavailableReason;
        readonly Action<string> log;
        readonly Dictionary<int, State> cameras = new Dictionary<int, State>();
        DlssRRRequestedMode requested;
        DlssRRQualityMode quality = DlssRRQualityMode.Quality;
        DlssRRPreset preset;
        bool checkedSupport, initialized, disposed, deviceInvalidated;
        uint revision;
        public DlssRRSupport Support { get; private set; }
        public uint Revision => revision;
#if UNITY_EDITOR_WIN
        public DlssRREditorRegistrationBackend EditorRegistration => backend as DlssRREditorRegistrationBackend;
#endif

        public DLSSRRRuntimeService(IDlssRRBackend backend = null, DlssRRRequirements? requirements = null,
            Action<string> log = null, string backendUnavailableReason = null)
        {
            this.backend = backend;
            this.log = log ?? Debug.LogError;
            this.backendUnavailableReason = backend != null ? null :
                backendUnavailableReason ?? "RR plugin backend unavailable (W1); Classic fallback.";
            Support = new DlssRRSupport(DlssRRAvailability.Initializing, 0, string.Empty,
                requirements ?? new DlssRRRequirements(1, 1, 16384, 16384));
        }

        public DlssRRRequestedMode RequestedMode
        {
            get => requested;
            set { if (!lockMode && requested != value && value >= 0 && value <= DlssRRRequestedMode.RayReconstruction) { requested = value; Changed(); } }
        }

        public bool TrySetUserMode(DlssRRRequestedMode mode, out string reason)
        {
            if (disposed) { reason = "Service stopped"; return false; }
            if (mode != DlssRRRequestedMode.Off && mode != DlssRRRequestedMode.RayReconstruction)
            {
                reason = "User option only supports Off or RayReconstruction";
                return false;
            }
            if (lockMode) { reason = "Mode is locked by command-line configuration"; return false; }
            reason = string.Empty;
            RequestedMode = mode;
            return true;
        }

        public bool TryInstallBackend(IDlssRRBackend replacement, out string reason)
        {
            if (disposed) { reason = "Service stopped"; return false; }
            if (replacement == null) { reason = "Backend is null"; return false; }
            if (ReferenceEquals(backend, replacement)) { reason = string.Empty; return true; }
            if (backend != null && initialized &&
                !(backend is DlssRREditorRegistrationBackend editor && !editor.HasActiveRegistration))
            {
                reason = "An initialized backend is already installed";
                return false;
            }
            backend = replacement;
            backendUnavailableReason = string.Empty;
            initialized = checkedSupport = hasSettings = deviceInvalidated = false;
            settingsCode = 0;
            settingsReason = null;
            ++revision;
            foreach (var state in cameras.Values) Invalidate(state);
            reason = string.Empty;
            return true;
        }
        public DlssRRQualityMode RequestedQuality
        {
            get => quality;
            set { if (!lockQuality && quality != value) { quality = value; Changed(); } }
        }
        public DlssRRPreset RequestedPreset
        {
            get => preset;
            set { if (!lockPreset && preset != value) { preset = value; Changed(); } }
        }

        State Camera(int id)
        {
            if (!cameras.TryGetValue(id, out var state)) cameras[id] = state = new State { Revision = revision };
            return state;
        }

        void Invalidate(State state)
        {
            if (state.Latched) checkedSupport = false;
            state.Revision = ++revision;
            state.Epoch++;
            state.Latched = state.Reported = false;
            state.Code = state.Submission = 0;
            state.Reason = string.Empty;
            state.Outcome = DlssRRExecutionOutcome.NotSubmitted;
            state.Vram = 0;
            state.Availability = DlssRRAvailability.Initializing;
        }

        void Changed()
        {
            hasSettings = false;
            settingsCode = 0;
            ++revision;
            foreach (var state in cameras.Values) Invalidate(state);
        }

        public void RequestResetHistory(int cameraId)
        {
            Camera(cameraId).Revision = ++revision;
            StageFrameReset(cameraId);
        }

        public void StageFrameReset(int cameraId)
        {
#if UNITY_EDITOR_WIN
            EditorRegistration?.StageExecutionReset(unchecked((uint)cameraId));
#endif
            var state = Camera(cameraId);
            if (state.ResetRequested == state.ResetRecorded ||
                (state.ResetTicket != 0 && state.ResetRequested == state.ResetInFlight))
                ++state.ResetRequested;
        }

        internal bool HasPendingFrameReset(int cameraId) =>
            cameras.TryGetValue(cameraId, out var state) && state.ResetRequested != state.ResetRecorded;

        public void RequestRetry(int cameraId)
        {
            checkedSupport = hasSettings = false;
            settingsCode = 0;
            Invalidate(Camera(cameraId));
        }

        public void DeviceChanged()
        {
            deviceInvalidated |= initialized;
            initialized = checkedSupport = false;
            Changed();
        }

        static void Error(ref int code, ref string reason, RRResult fallback, string message)
        {
            if (code == 0) code = (int)fallback;
            if (string.IsNullOrWhiteSpace(reason)) reason = message;
        }

        internal static DlssRRAvailability SupportStatus(int code) => code == 0 ? DlssRRAvailability.Ready :
            code == (int)RRResult.Unavailable || code == (int)RRResult.Unsupported ? DlssRRAvailability.Unsupported : DlssRRAvailability.Faulted;

        internal static int ExceptionCode(Exception ex) => ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is BadImageFormatException
            ? (int)RRResult.Unavailable : (int)RRResult.Internal;

        public bool QuerySupport(out int failureCode, out string reason)
        {
            if (!checkedSupport)
            {
                int code = 0;
                string detail = null;
                try
                {
                    if (backend == null || disposed)
                        Error(ref code, ref detail, RRResult.Unavailable, disposed ? "Service stopped" : backendUnavailableReason);
                    else if (deviceInvalidated)
                        Error(ref code, ref detail, RRResult.Device, "Previous RR device session is isolated");
                    else if (!initialized && !(initialized = backend.TryInitialize(out code, out detail)))
                        Error(ref code, ref detail, RRResult.NotInitialized, "Initialization failed");
                    else if (!backend.QuerySupport(out code, out detail))
                        Error(ref code, ref detail, RRResult.Unsupported, "RR unsupported");
                }
                catch (Exception ex) { code = ExceptionCode(ex); detail = ex.Message; }
                Support = new DlssRRSupport(SupportStatus(code), code, detail, Support.Requirements);
                checkedSupport = true;
                if (code != 0) log($"[Glx.DLSSRR] support {code}: {detail}");
            }
            failureCode = Support.Code;
            reason = Support.Reason;
            return failureCode == 0;
        }

        bool hasSettings;
        uint outputW, outputH, inputW, inputH;
        DlssRRQualityMode settingsMode;
        int settingsCode;
        string settingsReason;

        public bool TryGetOptimalSettings(uint outputWidth, uint outputHeight, DlssRRQualityMode mode,
            out uint renderWidth, out uint renderHeight, out int failureCode, out string reason)
        {
            renderWidth = renderHeight = 0;
            if (hasSettings && (outputWidth != outputW || outputHeight != outputH || mode != settingsMode)) Changed();
            if (!QuerySupport(out failureCode, out reason)) return false;
            if (!hasSettings)
            {
                outputW = outputWidth;
                outputH = outputHeight;
                settingsMode = mode;
                inputW = inputH = 0;
                settingsCode = 0;
                settingsReason = null;
                var limits = Support.Requirements;
                if (!NativeRRConvert.OptionsValid(mode, preset) || (limits.PresetMask & (1u << (int)preset)) == 0 ||
                    (limits.ModeMask & (1u << (int)mode)) == 0)
                    Error(ref settingsCode, ref settingsReason, RRResult.Unsupported, "Unsupported quality or preset");
                else if (outputW == 0 || outputH == 0 || outputW > 16384 || outputH > 16384)
                    Error(ref settingsCode, ref settingsReason, RRResult.InvalidArg, "Invalid output size");
                else try
                {
                    if (!backend.TryGetOptimalSettings(outputW, outputH, mode, out inputW, out inputH, out settingsCode, out settingsReason) ||
                        inputW == 0 || inputH == 0 || inputW < limits.MinWidth || inputW > limits.MaxWidth ||
                        inputH < limits.MinHeight || inputH > limits.MaxHeight || inputW > outputW || inputH > outputH ||
                        (mode == DlssRRQualityMode.DLAA && (inputW != outputW || inputH != outputH)))
                        Error(ref settingsCode, ref settingsReason, RRResult.InvalidArg, "Invalid optimal size");
                }
                catch (Exception ex) { settingsCode = ExceptionCode(ex); settingsReason = ex.Message; }
                hasSettings = true;
                if (settingsCode != 0)
                {
                    settingsReason += $"; output={outputW}x{outputH} input={inputW}x{inputH} min={limits.MinWidth}x{limits.MinHeight} max={limits.MaxWidth}x{limits.MaxHeight}";
                    log($"[Glx.DLSSRR] settings {settingsCode}: {settingsReason}");
                }
            }
            failureCode = settingsCode;
            reason = settingsReason;
            if (failureCode != 0) return false;
            renderWidth = inputW;
            renderHeight = inputH;
            return true;
        }

        public bool TryGetVram(int cameraId, out ulong estimatedVramBytes, out int failureCode, out string reason)
        {
            var state = Camera(cameraId);
            estimatedVramBytes = state.Vram = 0;
            if (!QuerySupport(out failureCode, out reason)) return false;
            try
            {
                if (backend.TryGetVram(cameraId, out var bytes, out failureCode, out reason))
                {
                    estimatedVramBytes = state.Vram = bytes;
                    return true;
                }
                Error(ref failureCode, ref reason, RRResult.Internal, "VRAM query failed");
            }
            catch (Exception ex) { failureCode = ExceptionCode(ex); reason = ex.Message; }
            return false;
        }

        public DlssRRServiceSnapshot GetCameraSnapshot(int cameraId)
        {
            var s = Camera(cameraId);
            var status = s.Availability;
            int code = s.Code;
            string reason = s.Reason;
            if (!s.Latched && (!s.Reported || Support.Code != 0 || settingsCode != 0))
            {
                status = !checkedSupport ? DlssRRAvailability.Initializing : settingsCode != 0 ? DlssRRAvailability.Unsupported : Support.Availability;
                code = settingsCode != 0 ? settingsCode : checkedSupport ? Support.Code : 0;
                reason = settingsCode != 0 ? settingsReason : checkedSupport ? Support.Reason : string.Empty;
            }
            return new DlssRRServiceSnapshot(requested, s.Active, status, s.Outcome, s.Completed, code, reason ?? string.Empty, s.Revision, s.Vram);
        }

        public void ReportCameraState(int cameraId, DlssRRActiveMode activeMode, DlssRRAvailability availability,
            DlssRRExecutionOutcome outcome, int failureCode, string reason)
        {
            var s = Camera(cameraId);
            s.Active = activeMode;
            if (s.Latched) return;
            if (outcome == DlssRRExecutionOutcome.QueueFailed || outcome == DlssRRExecutionOutcome.SpatialFallback)
            {
                Fault(s, outcome, ref failureCode, ref reason);
                return;
            }
            if (failureCode != 0 && (s.Code != failureCode || s.Reason != reason))
                log($"[Glx.DLSSRR] camera={cameraId} {failureCode}: {reason}");
            s.Reported = true;
            s.Availability = availability;
            s.Outcome = outcome;
            s.Code = failureCode;
            s.Reason = reason;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InvalidateAllContent();
        void OnSceneUnloaded(Scene scene) => InvalidateAllContent();
        void OnActiveSceneChanged(Scene previous, Scene next) => InvalidateAllContent();

        public void InvalidateAllContent()
        {
            foreach (var pair in profiles)
                if (pair.Value.ContentCertified || pair.Value.Dynamic.Count != 0)
                    InvalidateContent(pair.Key);
        }

        public void Register()
        {
            if (disposed || DlssRRServiceRegistry.Service != null) return;
            DlssRRServiceRegistry.Register(this);
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            DlssRRServiceRegistry.Unregister(this);
            Application.quitting -= Dispose;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            profiles.Clear();
            DeviceChanged();
            cameras.Clear();
        }
    }
}

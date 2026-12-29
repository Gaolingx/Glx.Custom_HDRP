using System;
using System.Collections.Generic;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Catalog;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Glx.GraphicsDebug.Runtime.Backends
{
    public readonly struct PipelineReadResult
    {
        public readonly bool IsHdrp;
        public readonly HDRenderPipelineAsset Asset;
        public readonly int AssetId;
        public readonly string AssetName;
        public readonly RenderPipelineAsset ActivePipeline;

        public PipelineReadResult(bool isHdrp, HDRenderPipelineAsset asset, RenderPipelineAsset activePipeline)
        {
            IsHdrp = isHdrp;
            Asset = asset;
            AssetId = asset != null ? asset.GetInstanceID() : 0;
            AssetName = asset != null ? asset.name : (activePipeline != null ? activePipeline.name : string.Empty);
            ActivePipeline = activePipeline;
        }
    }

    public readonly struct RebuildCheckResult
    {
        public readonly bool Confirmed;
        public readonly bool TimedOut;
        public readonly int Frame;
        public readonly string Reason;

        public RebuildCheckResult(bool confirmed, bool timedOut, int frame, string reason)
        {
            Confirmed = confirmed;
            TimedOut = timedOut;
            Frame = frame;
            Reason = reason;
        }
    }

    public sealed class HdrpPipelineBackend : IPipelineBackend
    {
        public const int DefaultTimeoutFrames = 15;
        public const int ControlledRefreshAfterFrames = 2;

        private readonly Dictionary<int, RenderPipelineSettings> _originals = new Dictionary<int, RenderPipelineSettings>();
        private readonly Dictionary<int, HDRenderPipelineAsset> _assets = new Dictionary<int, HDRenderPipelineAsset>();
        private readonly HashSet<int> _modifiedAssets = new HashSet<int>();
        private readonly Dictionary<int, Dictionary<string, object>> _drafts = new Dictionary<int, Dictionary<string, object>>();
        private readonly IFeatureCoverage _coverage;
        private readonly IQualityBackend _quality;
        private readonly Action<string> _log;
        private readonly Func<RenderPipelineAsset> _activePipelineProvider;
        private RenderPipeline _pipelineBeforeApply;
        private int _expectedAssetId;
        private int _applyFrame;
        private int _currentFrame;
        private bool _hasCurrentFrame;
        private bool _refreshAttempted;

        private sealed class CameraDrPermissions
        {
            public Camera Camera;
            public HDAdditionalCameraData HdCam;
            public bool AllowDynamicResolution;
            public bool CameraAllowDynamicResolution;
            public bool AllowDeepLearningSuperSampling;
            public bool UseCustomDlssQualitySettings;
        }

        private sealed class DrLiveBaseline
        {
            public HDRenderPipelineAsset Asset;
            public GlobalDynamicResolutionSettings Settings;
            public bool AllowRayReconstruction;
            public bool AllowRayReconstructionPresent;
            public DlssRRPreset RRPreset;
            public DlssResolutionMode ResolutionMode;
            public DlssResolutionPreset ResolutionPreset;
            public float ResolutionCustomScale;
            public bool UseCustomContentProfile;
            public ulong ContentProfileId;
            public uint ContentProfileVersion;
            public uint ContentProfileProducerVersion;
            public DlssRRRenderableClass ContentSupportedClasses;
            public DlssRRTransparencyPolicy ContentTransparencyPolicy;
            public bool ContentSssGuideExpected;
            public bool ContentRtSssGuideExpected;
            public bool ContentSpecularHitDistanceExpected;
            public bool HasFollowPrefOriginal;
            public bool FollowPrefOriginal;
            public readonly Dictionary<int, CameraDrPermissions> Cameras = new Dictionary<int, CameraDrPermissions>();
        }

        private readonly Dictionary<int, DrLiveBaseline> _drBaselines = new Dictionary<int, DrLiveBaseline>();

        public HdrpPipelineBackend(IFeatureCoverage coverage = null, Action<string> log = null, IQualityBackend quality = null, Func<RenderPipelineAsset> activePipelineProvider = null)
        {
            _coverage = coverage;
            _log = log;
            _quality = quality;
            _activePipelineProvider = activePipelineProvider ?? (() => GraphicsSettings.currentRenderPipeline);
        }

        public IReadOnlyDictionary<int, RenderPipelineSettings> Originals => _originals;

        public bool TryGetDraft(string fieldId, out object value)
        {
            value = null;
            if (string.IsNullOrEmpty(fieldId))
                return false;
            Dictionary<string, object> assetDrafts;
            if (!_drafts.TryGetValue(ActiveAssetId(), out assetDrafts) || assetDrafts == null)
                return false;
            return assetDrafts.TryGetValue(fieldId, out value);
        }

        public void ClearDrafts(int assetId)
        {
            _drafts.Remove(assetId);
        }

        public void SetCurrentFrame(int frame)
        {
            _currentFrame = frame;
            _hasCurrentFrame = true;
        }

        public PipelineReadResult ReadCurrent()
        {
            RenderPipelineAsset active = ActivePipelineAsset();
            HDRenderPipelineAsset asset = active as HDRenderPipelineAsset;
            return new PipelineReadResult(asset != null, asset, active);
        }

        public bool CaptureSessionBaseline()
        {
            PipelineReadResult current = ReadCurrent();
            if (!current.IsHdrp)
                return false;
            CaptureBaseline(current.Asset);
            return true;
        }

        public bool CaptureBaseline(HDRenderPipelineAsset asset)
        {
            if (asset == null)
                return false;
            int id = asset.GetInstanceID();
            if (_originals.ContainsKey(id))
                return false;
            _originals.Add(id, asset.currentPlatformRenderPipelineSettings);
            _assets[id] = asset;
            return true;
        }

        public ApplyResult ApplyBatch(IReadOnlyList<DebugCommand> commands)
        {
            if (commands == null || commands.Count == 0)
                return ApplyResult.NoOp;

            int frame = CurrentFrame();
            int switchIndex;
            if (TryFindQualitySwitch(commands, out switchIndex))
                return ApplyQualitySwitch(switchIndex, frame);

            int restoreAssetId;
            if (TryFindRestore(commands, out restoreAssetId))
            {
                int targetId = restoreAssetId > 0 ? restoreAssetId : ActiveAssetId();
                if (RestoreOriginal(targetId, frame))
                    return ApplyResult.RebuildTriggered(targetId);
                return ApplyResult.NoOp;
            }

            var edits = new List<RpFieldEdit>();
            bool applyRequested = false;
            for (int i = 0; i < commands.Count; i++)
            {
                DebugCommand command = commands[i];
                switch (command.Kind)
                {
                    case CommandKind.EditRpField:
                    {
                        string fieldId = ExtractFieldId(command.Key);
                        RpBinding binding = string.IsNullOrEmpty(fieldId) ? null : RpTunableCatalog.Find(fieldId);
                        if (binding != null && binding.Descriptor.Editable && !binding.Descriptor.RebuildRequired)
                            TryApplyLiveField(command.Key, command.Payload);
                        else
                            HandleEditRpField(command);
                        break;
                    }
                    case CommandKind.ResetRpDrafts:
                        ClearDrafts(ActiveAssetId());
                        break;
                    case CommandKind.ApplyRpEdits:
                        applyRequested = true;
                        CollectEdits(command.Payload, edits);
                        break;
                }
            }

            if (applyRequested && edits.Count == 0)
                CollectDraftEdits(edits);

            if (edits.Count == 0)
                return ApplyResult.NoOp;

            return ApplyEdits(edits, frame);
        }

        private void HandleEditRpField(DebugCommand command)
        {
            string fieldId = command.Key != null && command.Key.StartsWith("rp:", StringComparison.Ordinal)
                ? command.Key.Substring(3)
                : command.Key;
            if (string.IsNullOrEmpty(fieldId) || command.Payload == null)
                return;
            RpBinding binding = RpTunableCatalog.Find(fieldId);
            if (binding == null || !binding.Descriptor.Editable || binding.Set == null)
            {
                Reject("Field is read-only or unknown: " + fieldId);
                return;
            }
            PipelineReadResult current = ReadCurrent();
            if (!current.IsHdrp)
            {
                Reject("HDRP settings edit rejected: active render pipeline is not HDRP.");
                return;
            }
            RenderPipelineSettings settings = current.Asset.currentPlatformRenderPipelineSettings;
            object currentValue = binding.Read(ref settings);
            object requested = NormalizeValue(binding.Descriptor, command.Payload);
            if (!CanApplyCoverage(_coverage, binding.Descriptor, currentValue, requested))
            {
                Reject("Feature is not covered by the build: " + binding.Descriptor.FeatureGate);
                return;
            }
            int assetId = current.AssetId;
            Dictionary<string, object> assetDrafts;
            if (!_drafts.TryGetValue(assetId, out assetDrafts))
            {
                assetDrafts = new Dictionary<string, object>(StringComparer.Ordinal);
                _drafts.Add(assetId, assetDrafts);
            }
            assetDrafts[fieldId] = requested;
        }

        private void CollectDraftEdits(List<RpFieldEdit> edits)
        {
            int assetId = ActiveAssetId();
            Dictionary<string, object> assetDrafts;
            if (!_drafts.TryGetValue(assetId, out assetDrafts) || assetDrafts == null)
                return;
            PipelineReadResult current = ReadCurrent();
            if (!current.IsHdrp)
                return;
            RenderPipelineSettings settings = current.Asset.currentPlatformRenderPipelineSettings;
            foreach (KeyValuePair<string, object> pair in assetDrafts)
            {
                RpBinding binding = RpTunableCatalog.Find(pair.Key);
                if (binding == null)
                    continue;
                object currentValue = binding.Read(ref settings);
                if (Equals(currentValue, pair.Value))
                    continue;
                var edit = new RpFieldEdit(pair.Key, pair.Value);
                if (!binding.Descriptor.Editable)
                    edit.Availability = RpFieldAvailability.ReadOnly;
                else if (!CanApplyCoverage(_coverage, binding.Descriptor, currentValue, pair.Value))
                    edit.Availability = RpFieldAvailability.DisabledByBuildCoverage;
                edits.Add(edit);
            }
        }

        private static object NormalizeValue(RpFieldDescriptor descriptor, object payload)
        {
            if (descriptor == null || payload == null)
                return payload;
            switch (descriptor.Kind)
            {
                case RpValueKind.Int:
                case RpValueKind.Enum:
                case RpValueKind.IntScalable:
                {
                    int value;
                    if (TryConvertInt(payload, out value))
                    {
                        if (descriptor.Max > descriptor.Min)
                            value = (int)Math.Max(descriptor.Min, Math.Min(descriptor.Max, value));
                        return value;
                    }
                    return payload;
                }
                case RpValueKind.Float:
                case RpValueKind.FloatScalable:
                {
                    double value;
                    try
                    {
                        value = Convert.ToDouble(payload);
                    }
                    catch
                    {
                        return payload;
                    }
                    if (descriptor.Max > descriptor.Min)
                        value = Math.Max(descriptor.Min, Math.Min(descriptor.Max, value));
                    return (float)value;
                }
                case RpValueKind.Bool:
                case RpValueKind.BoolScalable:
                    return payload is bool ? payload : Convert.ToBoolean(payload);
                default:
                    return payload;
            }
        }

        public bool VerifyRebuild(int expectedAssetId, int frame, float now)
        {
            RenderPipelineAsset activeAsset = ActivePipelineAsset();
            RenderPipeline currentPipeline = RenderPipelineManager.currentPipeline;
            bool pipelineChanged = currentPipeline != null && !ReferenceEquals(currentPipeline, _pipelineBeforeApply);
            bool assetReady = activeAsset != null && activeAsset.GetInstanceID() == expectedAssetId && currentPipeline != null;
            if (pipelineChanged || assetReady)
                return true;

            int elapsed = frame - _applyFrame;
            if (elapsed >= ControlledRefreshAfterFrames && !_refreshAttempted)
            {
                _refreshAttempted = true;
                TryControlledRefresh();
            }

            return false;
        }

        public RebuildCheckResult CheckRebuild(int frame, int timeoutFrames = DefaultTimeoutFrames)
        {
            if (VerifyRebuild(_expectedAssetId, frame, 0f))
                return new RebuildCheckResult(true, false, frame, "Pipeline rebuild confirmed.");

            int elapsed = frame - _applyFrame;
            if (elapsed >= timeoutFrames)
                return new RebuildCheckResult(false, true, frame, "Pipeline rebuild not confirmed within " + timeoutFrames + " frames.");
            return new RebuildCheckResult(false, false, frame, "Pipeline rebuild is still pending.");
        }

        public ApplyResult ApplyLiveField(string keyOrFieldId, object payload)
        {
            TryApplyLiveField(keyOrFieldId, payload);
            return ApplyResult.NoOp;
        }

        private bool TryApplyLiveField(string keyOrFieldId, object payload)
        {
            string fieldId = ExtractFieldId(keyOrFieldId);
            if (string.IsNullOrEmpty(fieldId) || payload == null)
                return false;
            RpBinding binding = RpTunableCatalog.Find(fieldId);
            if (binding == null || !binding.Descriptor.Editable || binding.Set == null || binding.Descriptor.RebuildRequired)
            {
                Reject("Not a live DRS field: " + fieldId);
                return false;
            }

            PipelineReadResult current = ReadCurrent();
            if (!current.IsHdrp || current.Asset == null)
            {
                Reject("HDRP live DRS edit rejected: active render pipeline is not HDRP.");
                return false;
            }

            object requested = NormalizeValue(binding.Descriptor, payload);
            if (!IsNormalizedPayloadValid(binding.Descriptor.Kind, requested))
            {
                Reject("Invalid payload for live DRS field: " + fieldId);
                return false;
            }

            DrLiveBaseline baseline = CaptureDrBaseline(current.Asset);
            RenderPipelineSettings settings = current.Asset.currentPlatformRenderPipelineSettings;
            binding.Write(ref settings, requested);

            int mode = RpTunableCatalog.GetUpscalerMode(settings);
            var rrService = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            if (mode == 4)
            {
                if (!DlssRRUserSettings.FollowPipelineAsset && !baseline.HasFollowPrefOriginal)
                {
                    baseline.FollowPrefOriginal = false;
                    baseline.HasFollowPrefOriginal = true;
                }
                if (!DlssRRUserSettings.FollowPipelineAsset)
                    DlssRRUserSettings.SetFollowPipelineAsset(true);
                rrService?.TryClearUserOverride(out _);
                rrService?.SetPipelineAllowsRayReconstruction(true);
            }
            else
            {
                if (baseline.HasFollowPrefOriginal)
                {
                    DlssRRUserSettings.SetFollowPipelineAsset(baseline.FollowPrefOriginal);
                    baseline.HasFollowPrefOriginal = false;
                }
                rrService?.TryClearUserOverride(out _);
                rrService?.SetPipelineAllowsRayReconstruction(settings.allowDLSSRayReconstruction);
            }

            bool srResolutionField = string.Equals(fieldId, "dynamicRes.dlssResolutionMode", StringComparison.Ordinal) ||
                string.Equals(fieldId, "dynamicRes.dlssResolutionPreset", StringComparison.Ordinal) ||
                string.Equals(fieldId, "dynamicRes.dlssResolutionCustomScale", StringComparison.Ordinal);
            if (settings.dynamicResolutionSettings.enabled || mode == 4)
                EnsureCameraDrPermissions(baseline, mode == 3 && srResolutionField);

            current.Asset.ApplyRuntimeDynamicResolutionSettings(
                settings.dynamicResolutionSettings,
                settings.allowDLSSRayReconstruction,
                settings.allowDLSSRRPresent,
                settings.dlssRRPreset,
                settings.dlssResolutionMode,
                settings.dlssResolutionPreset,
                settings.dlssResolutionCustomScale,
                settings.dlssRRUseCustomContentProfile,
                settings.dlssRRContentProfileId,
                settings.dlssRRContentProfileVersion,
                settings.dlssRRContentProfileProducerVersion,
                settings.dlssRRContentSupportedClasses,
                settings.dlssRRContentTransparencyPolicy,
                settings.dlssRRContentSssGuideExpected,
                settings.dlssRRContentRtSssGuideExpected,
                settings.dlssRRContentSpecularHitDistanceExpected);

            if (_drafts.TryGetValue(current.AssetId, out var drafts))
                drafts.Remove(fieldId);
            return true;
        }

        private DrLiveBaseline CaptureDrBaseline(HDRenderPipelineAsset asset)
        {
            int id = asset.GetInstanceID();
            if (_drBaselines.TryGetValue(id, out DrLiveBaseline existing) && existing != null)
                return existing;

            RenderPipelineSettings settings = asset.currentPlatformRenderPipelineSettings;
            var baseline = new DrLiveBaseline
            {
                Asset = asset,
                Settings = settings.dynamicResolutionSettings,
                AllowRayReconstruction = settings.allowDLSSRayReconstruction,
                AllowRayReconstructionPresent = settings.allowDLSSRRPresent,
                RRPreset = settings.dlssRRPreset,
                ResolutionMode = settings.dlssResolutionMode,
                ResolutionPreset = settings.dlssResolutionPreset,
                ResolutionCustomScale = settings.dlssResolutionCustomScale,
                UseCustomContentProfile = settings.dlssRRUseCustomContentProfile,
                ContentProfileId = settings.dlssRRContentProfileId,
                ContentProfileVersion = settings.dlssRRContentProfileVersion,
                ContentProfileProducerVersion = settings.dlssRRContentProfileProducerVersion,
                ContentSupportedClasses = settings.dlssRRContentSupportedClasses,
                ContentTransparencyPolicy = settings.dlssRRContentTransparencyPolicy,
                ContentSssGuideExpected = settings.dlssRRContentSssGuideExpected,
                ContentRtSssGuideExpected = settings.dlssRRContentRtSssGuideExpected,
                ContentSpecularHitDistanceExpected = settings.dlssRRContentSpecularHitDistanceExpected
            };
            _drBaselines[id] = baseline;
            return baseline;
        }

        private static void EnsureCameraDrPermissions(DrLiveBaseline baseline, bool useGlobalSrQuality)
        {
            Camera[] cameras = Camera.allCameras;
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera camera = cameras[i];
                if (camera == null || camera.cameraType != CameraType.Game)
                    continue;
                if (!camera.TryGetComponent<HDAdditionalCameraData>(out HDAdditionalCameraData hdCam) || hdCam == null)
                    continue;

                int id = camera.GetInstanceID();
                if (!baseline.Cameras.TryGetValue(id, out CameraDrPermissions record))
                {
                    record = new CameraDrPermissions
                    {
                        Camera = camera,
                        HdCam = hdCam,
                        AllowDynamicResolution = hdCam.allowDynamicResolution,
                        CameraAllowDynamicResolution = camera.allowDynamicResolution,
                        AllowDeepLearningSuperSampling = hdCam.allowDeepLearningSuperSampling,
                        UseCustomDlssQualitySettings = hdCam.deepLearningSuperSamplingUseCustomQualitySettings
                    };
                    baseline.Cameras.Add(id, record);
                }

                hdCam.allowDynamicResolution = true;
                camera.allowDynamicResolution = true;
                hdCam.allowDeepLearningSuperSampling = true;
                if (useGlobalSrQuality)
                    hdCam.deepLearningSuperSamplingUseCustomQualitySettings = false;
            }
        }

        private bool RestoreDrLive(int assetId)
        {
            if (!_drBaselines.TryGetValue(assetId, out DrLiveBaseline baseline) || baseline == null || baseline.Asset == null)
            {
                _drBaselines.Remove(assetId);
                return false;
            }

            baseline.Asset.ApplyRuntimeDynamicResolutionSettings(
                baseline.Settings,
                baseline.AllowRayReconstruction,
                baseline.AllowRayReconstructionPresent,
                baseline.RRPreset,
                baseline.ResolutionMode,
                baseline.ResolutionPreset,
                baseline.ResolutionCustomScale,
                baseline.UseCustomContentProfile,
                baseline.ContentProfileId,
                baseline.ContentProfileVersion,
                baseline.ContentProfileProducerVersion,
                baseline.ContentSupportedClasses,
                baseline.ContentTransparencyPolicy,
                baseline.ContentSssGuideExpected,
                baseline.ContentRtSssGuideExpected,
                baseline.ContentSpecularHitDistanceExpected);

            if (baseline.HasFollowPrefOriginal)
            {
                DlssRRUserSettings.SetFollowPipelineAsset(baseline.FollowPrefOriginal);
                baseline.HasFollowPrefOriginal = false;
            }
            if (DlssRRServiceRegistry.Service is DLSSRRRuntimeService rrService)
            {
                rrService.TryClearUserOverride(out _);
                rrService.SetPipelineAllowsRayReconstruction(baseline.AllowRayReconstruction);
            }

            foreach (KeyValuePair<int, CameraDrPermissions> pair in baseline.Cameras)
            {
                CameraDrPermissions record = pair.Value;
                if (record == null)
                    continue;
                if (record.HdCam != null)
                {
                    record.HdCam.allowDynamicResolution = record.AllowDynamicResolution;
                    record.HdCam.allowDeepLearningSuperSampling = record.AllowDeepLearningSuperSampling;
                    record.HdCam.deepLearningSuperSamplingUseCustomQualitySettings = record.UseCustomDlssQualitySettings;
                }
                if (record.Camera != null)
                    record.Camera.allowDynamicResolution = record.CameraAllowDynamicResolution;
            }

            _drBaselines.Remove(assetId);
            return true;
        }

        private static bool IsNormalizedPayloadValid(RpValueKind kind, object value)
        {
            if (value == null)
                return false;
            switch (kind)
            {
                case RpValueKind.Bool:
                case RpValueKind.BoolScalable:
                    return value is bool;
                case RpValueKind.Float:
                case RpValueKind.FloatScalable:
                    return value is float;
                case RpValueKind.Enum:
                case RpValueKind.Int:
                case RpValueKind.IntScalable:
                    return value is int;
                default:
                    return false;
            }
        }

        private static string ExtractFieldId(string key)
        {
            if (string.IsNullOrEmpty(key))
                return null;
            return key.StartsWith("rp:", StringComparison.Ordinal) ? key.Substring(3) : key;
        }

        public bool RestoreOriginal(int assetId, int frame)
        {
            RestoreDrLive(assetId);
            HDRenderPipelineAsset asset;
            RenderPipelineSettings original;
            if (!_originals.TryGetValue(assetId, out original) || !_assets.TryGetValue(assetId, out asset) || asset == null)
                return false;
            if (!_modifiedAssets.Contains(assetId))
                return false;

            bool active = ActivePipelineAsset() == asset;
            if (active)
                PrepareRebuild(assetId, frame);
            try
            {
                asset.currentPlatformRenderPipelineSettings = original;
                _modifiedAssets.Remove(assetId);
                ClearDrafts(assetId);
                return active;
            }
            catch (Exception exception)
            {
                _log?.Invoke("[GraphicsDebugConsole] HDRP settings restore failed: " + exception.Message);
                return false;
            }
        }

        public void RestoreAll(int frame)
        {
            var drIds = new List<int>(_drBaselines.Keys);
            for (int i = 0; i < drIds.Count; i++)
                RestoreDrLive(drIds[i]);

            if (_modifiedAssets.Count == 0)
            {
                _drafts.Clear();
                return;
            }

            var ids = new List<int>(_modifiedAssets);
            for (int i = 0; i < ids.Count; i++)
            {
                int assetId = ids[i];
                HDRenderPipelineAsset asset;
                RenderPipelineSettings original;
                if (!_originals.TryGetValue(assetId, out original) || !_assets.TryGetValue(assetId, out asset) || asset == null)
                {
                    _modifiedAssets.Remove(assetId);
                    continue;
                }
                bool active = ActivePipelineAsset() == asset;
                if (active)
                    PrepareRebuild(assetId, frame);
                try
                {
                    asset.currentPlatformRenderPipelineSettings = original;
                }
                catch (Exception exception)
                {
                    _log?.Invoke("[GraphicsDebugConsole] HDRP settings restore failed: " + exception.Message);
                }
                _modifiedAssets.Remove(assetId);
            }
            _drafts.Clear();
        }

        public static bool CanApplyCoverage(IFeatureCoverage coverage, RpFieldDescriptor descriptor, object currentValue, object requestedValue)
        {
            if (descriptor == null)
                return false;
            if (!(currentValue is bool) || !(requestedValue is bool))
                return true;
            bool currentBool = (bool)currentValue;
            bool requestedBool = (bool)requestedValue;
            if (currentBool || !requestedBool)
                return true;

            bool isFeature = string.Equals(descriptor.GroupId, "Features", StringComparison.Ordinal);
            if (isFeature || !string.IsNullOrEmpty(descriptor.FeatureGate))
            {
                if (string.IsNullOrEmpty(descriptor.FeatureGate))
                    return false;
                return coverage != null && coverage.IsCovered(descriptor.FeatureGate);
            }
            return true;
        }

        private ApplyResult ApplyQualitySwitch(int qualityIndex, int frame)
        {
            int previousAssetId = ActiveAssetId();
            if (_quality != null)
            {
                _quality.SwitchTo(qualityIndex);
            }
            else
            {
                try
                {
                    QualitySettings.SetQualityLevel(qualityIndex, true);
                }
                catch (Exception exception)
                {
                    _log?.Invoke("[GraphicsDebugConsole] Quality switch failed: " + exception.Message);
                    return ApplyResult.NoOp;
                }
            }

            int currentAssetId = ActiveAssetId();
            if (currentAssetId == previousAssetId)
                return ApplyResult.NoOp;

            PipelineReadResult current = ReadCurrent();
            if (current.IsHdrp)
                CaptureBaseline(current.Asset);
            PrepareRebuild(currentAssetId, frame);
            return ApplyResult.NeedsRebuild(currentAssetId);
        }

        private ApplyResult ApplyEdits(IReadOnlyList<RpFieldEdit> edits, int frame)
        {
            PipelineReadResult current = ReadCurrent();
            if (!current.IsHdrp)
            {
                _log?.Invoke("[GraphicsDebugConsole] HDRP settings apply rejected: active render pipeline is not HDRP.");
                return ApplyResult.NoOp;
            }

            if (!CaptureBaseline(current.Asset) && !_originals.ContainsKey(current.AssetId))
                return ApplyResult.NoOp;

            RenderPipelineSettings copy = current.Asset.currentPlatformRenderPipelineSettings;
            bool changed = false;
            for (int i = 0; i < edits.Count; i++)
            {
                RpFieldEdit edit = edits[i];
                if (edit == null || string.IsNullOrEmpty(edit.FieldId))
                    continue;
                if (edit.Availability != RpFieldAvailability.Available)
                    return Reject("Field is unavailable: " + edit.FieldId);
                RpBinding binding = RpTunableCatalog.Find(edit.FieldId);
                if (binding == null || !binding.Descriptor.Editable || binding.Set == null)
                    return Reject("Field is read-only or unknown: " + edit.FieldId);

                object before = binding.Read(ref copy);
                if (!CanApplyCoverage(_coverage, binding.Descriptor, before, edit.Value))
                    return Reject("Feature is not covered by the build: " + binding.Descriptor.FeatureGate);

                binding.Write(ref copy, edit.Value);
                changed |= !Equals(before, binding.Read(ref copy));
            }

            if (!changed)
                return ApplyResult.NoOp;

            PrepareRebuild(current.AssetId, frame);
            try
            {
                current.Asset.currentPlatformRenderPipelineSettings = copy;
                _modifiedAssets.Add(current.AssetId);
                ClearDrafts(current.AssetId);
            }
            catch (Exception exception)
            {
                _log?.Invoke("[GraphicsDebugConsole] HDRP settings apply failed: " + exception.Message);
                return ApplyResult.NoOp;
            }
            return ApplyResult.RebuildTriggered(current.AssetId);
        }

        private ApplyResult Reject(string message)
        {
            _log?.Invoke("[GraphicsDebugConsole] HDRP settings apply rejected: " + message);
            return ApplyResult.NoOp;
        }

        private void PrepareRebuild(int expectedAssetId, int frame)
        {
            _pipelineBeforeApply = RenderPipelineManager.currentPipeline;
            _expectedAssetId = expectedAssetId;
            _applyFrame = frame;
            _refreshAttempted = false;
        }

        private void TryControlledRefresh()
        {
            PipelineReadResult current = ReadCurrent();
            if (!current.IsHdrp)
                return;
            try
            {
                current.Asset.currentPlatformRenderPipelineSettings = current.Asset.currentPlatformRenderPipelineSettings;
            }
            catch (Exception exception)
            {
                _log?.Invoke("[GraphicsDebugConsole] Controlled HDRP refresh failed: " + exception.Message);
            }
        }

        private int CurrentFrame()
        {
            return _hasCurrentFrame ? _currentFrame : Time.frameCount;
        }

        private int ActiveAssetId()
        {
            RenderPipelineAsset active = ActivePipelineAsset();
            return active != null ? active.GetInstanceID() : 0;
        }

        private RenderPipelineAsset ActivePipelineAsset()
        {
            return _activePipelineProvider != null ? _activePipelineProvider() : GraphicsSettings.currentRenderPipeline;
        }

        private static bool TryFindQualitySwitch(IReadOnlyList<DebugCommand> commands, out int qualityIndex)
        {
            qualityIndex = -1;
            bool found = false;
            for (int i = 0; i < commands.Count; i++)
            {
                if (commands[i].Kind != CommandKind.SwitchQualityPreset)
                    continue;
                int value;
                if (TryConvertInt(commands[i].Payload, out value))
                {
                    qualityIndex = value;
                    found = true;
                }
            }
            return found;
        }

        private static bool TryFindRestore(IReadOnlyList<DebugCommand> commands, out int assetId)
        {
            assetId = 0;
            bool found = false;
            for (int i = 0; i < commands.Count; i++)
            {
                if (commands[i].Kind != CommandKind.RestoreRpOriginal)
                    continue;
                found = true;
                int value;
                if (TryConvertInt(commands[i].Payload, out value))
                    assetId = value;
            }
            return found;
        }

        private static bool TryConvertInt(object value, out int result)
        {
            result = 0;
            if (value == null)
                return false;
            try
            {
                result = Convert.ToInt32(value);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void CollectEdits(object payload, List<RpFieldEdit> edits)
        {
            if (payload == null)
                return;
            if (payload is RpFieldEdit single)
            {
                edits.Add(single);
                return;
            }
            if (payload is IEnumerable<RpFieldEdit> list)
            {
                foreach (RpFieldEdit edit in list)
                {
                    if (edit != null)
                        edits.Add(edit);
                }
                return;
            }
            if (payload is IDictionary<string, object> dictionary)
            {
                foreach (KeyValuePair<string, object> pair in dictionary)
                    edits.Add(new RpFieldEdit(pair.Key, pair.Value));
                return;
            }
            if (payload is object[] array)
            {
                for (int i = 0; i < array.Length; i++)
                {
                    if (array[i] is RpFieldEdit edit)
                        edits.Add(edit);
                }
            }
        }
    }
}

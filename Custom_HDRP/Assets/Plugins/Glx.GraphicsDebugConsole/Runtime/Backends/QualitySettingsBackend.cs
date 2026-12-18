using System;
using System.Collections.Generic;
using Glx.GraphicsDebug.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Glx.GraphicsDebug.Runtime.Backends
{
    public sealed class QualitySettingsBackend : IQualityBackend
    {
        private readonly Action<string> _log;

        public QualitySettingsBackend(Action<string> log = null)
        {
            _log = log;
        }

        public IReadOnlyList<QualityPresetInfo> ReadPresets()
        {
            string[] names = QualitySettings.names ?? Array.Empty<string>();
            int activeIndex = QualitySettings.GetQualityLevel();
            var assets = new List<PresetAssetInfo>(names.Length);
            for (int i = 0; i < names.Length; i++)
            {
                RenderPipelineAsset asset = ReadAssetAt(i, activeIndex);
                assets.Add(new PresetAssetInfo(
                    asset != null ? asset.name : string.Empty,
                    asset != null ? asset.GetInstanceID() : 0,
                    asset == null));
            }
            return QualityPresetCatalog.Build(names, activeIndex, assets);
        }

        public int GetCurrentIndex()
        {
            return QualitySettings.GetQualityLevel();
        }

        public QualityApplyResult SwitchTo(int qualityIndex)
        {
            string[] names = QualitySettings.names ?? Array.Empty<string>();
            if (qualityIndex < 0 || qualityIndex >= names.Length)
                return QualityApplyResult.NoOp;

            int previousAssetId = CurrentAssetId();
            try
            {
                QualitySettings.SetQualityLevel(qualityIndex, true);
            }
            catch (Exception exception)
            {
                _log?.Invoke("[GraphicsDebugConsole] Quality switch failed: " + exception.Message);
                return QualityApplyResult.NoOp;
            }

            return previousAssetId == CurrentAssetId()
                ? QualityApplyResult.NoOp
                : QualityApplyResult.NeedsRebuild;
        }

        public void ApplyProfile(PresetProfile profile)
        {
            if (profile == null)
                return;
            if (profile.TargetFrameRate.HasValue)
                Application.targetFrameRate = Mathf.Clamp(profile.TargetFrameRate.Value, -1, 1000);
            if (profile.VSyncCount.HasValue)
                QualitySettings.vSyncCount = Mathf.Clamp(profile.VSyncCount.Value, 0, 2);
            if (profile.PreferFullScreen.HasValue)
            {
                FullScreenMode mode = profile.PreferFullScreen.Value ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
                Screen.SetResolution(Screen.width, Screen.height, mode);
            }
            if (profile.DefaultWidth.HasValue && profile.DefaultHeight.HasValue)
                Screen.SetResolution(Mathf.Max(320, profile.DefaultWidth.Value), Mathf.Max(320, profile.DefaultHeight.Value), Screen.fullScreenMode);
        }

        private RenderPipelineAsset ReadAssetAt(int index, int activeIndex)
        {
            try
            {
                return QualitySettings.GetRenderPipelineAssetAt(index);
            }
            catch (Exception exception)
            {
                _log?.Invoke("[GraphicsDebugConsole] Quality RP lookup failed: " + exception.Message);
                return index == activeIndex ? GraphicsSettings.currentRenderPipeline : null;
            }
        }

        private static int CurrentAssetId()
        {
            RenderPipelineAsset asset = GraphicsSettings.currentRenderPipeline;
            return asset != null ? asset.GetInstanceID() : 0;
        }
    }
}

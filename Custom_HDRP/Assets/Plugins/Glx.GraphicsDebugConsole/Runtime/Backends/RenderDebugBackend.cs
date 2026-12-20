using System;
using Glx.GraphicsDebug.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Glx.GraphicsDebug.Runtime.Backends
{
    public sealed class RenderDebugBackend
    {
        public const float DefaultMipBias = -1f;
        public const string MaterialPanelName = "Material";
        public const string MipBiasOverrideDisplayName = "Override Global Material Texture Mip Bias";
        public const string MipBiasValueDisplayName = "Debug Global Material Texture Mip Bias Value";

        private readonly Action<string> _log;
        private readonly Func<bool> _getLodCrossFade;
        private readonly Action<bool> _setLodCrossFade;
        private readonly Func<int> _getMipmapLimit;
        private readonly Action<int> _setMipmapLimit;
        private readonly Func<DebugUI.BoolField> _findMipBiasToggle;
        private readonly Func<DebugUI.FloatField> _findMipBiasValue;
        private bool _hasBaseline;
        private bool _baselineLodCrossFade;
        private int _baselineMipmapLimit;
        private bool _hasMipBaseline;
        private bool _baselineMipBiasOverride;
        private float _baselineMipBiasValue;

        public RenderDebugBackend(Action<string> log = null)
            : this(log, null, null, null, null, null, null)
        {
        }

        public RenderDebugBackend(
            Action<string> log,
            Func<bool> lodCrossFadeGetter,
            Action<bool> lodCrossFadeSetter,
            Func<DebugUI.BoolField> mipBiasToggleProvider,
            Func<DebugUI.FloatField> mipBiasValueProvider,
            Func<int> mipmapLimitGetter = null,
            Action<int> mipmapLimitSetter = null)
        {
            _log = log;
            _getLodCrossFade = lodCrossFadeGetter ?? (() => QualitySettings.enableLODCrossFade);
            _setLodCrossFade = lodCrossFadeSetter ?? (value => QualitySettings.enableLODCrossFade = value);
            _getMipmapLimit = mipmapLimitGetter ?? (() => QualitySettings.globalTextureMipmapLimit);
            _setMipmapLimit = mipmapLimitSetter ?? (value => QualitySettings.globalTextureMipmapLimit = ClampMipmapLimit(value));
            _findMipBiasToggle = mipBiasToggleProvider ?? (() => FindWidget<DebugUI.BoolField>(MipBiasOverrideDisplayName));
            _findMipBiasValue = mipBiasValueProvider ?? (() => FindWidget<DebugUI.FloatField>(MipBiasValueDisplayName));
        }

        public static int ClampMipmapLimit(int value)
        {
            return Mathf.Clamp(value, 0, RenderOptionsSnapshot.MaxTextureMipmapLimit);
        }

        public void CaptureBaseline()
        {
            if (!_hasBaseline)
            {
                _baselineLodCrossFade = ReadLodCrossFade();
                _baselineMipmapLimit = ReadMipmapLimit();
                _hasBaseline = true;
            }
            CaptureMipBiasBaseline();
        }

        public void RestoreBaseline()
        {
            if (_hasBaseline)
            {
                try
                {
                    _setLodCrossFade(_baselineLodCrossFade);
                }
                catch (Exception exception)
                {
                    _log?.Invoke("LOD Cross Fade restore failed: " + exception.Message);
                }
                try
                {
                    _setMipmapLimit(_baselineMipmapLimit);
                }
                catch (Exception exception)
                {
                    _log?.Invoke("Mipmap limit restore failed: " + exception.Message);
                }
                _hasBaseline = false;
            }
            if (!_hasMipBaseline)
                return;
            _hasMipBaseline = false;
            try
            {
                DebugUI.FloatField value = FindMipBiasValue();
                if (value != null)
                    value.SetValue(_baselineMipBiasValue);
                DebugUI.BoolField toggle = FindMipBiasToggle();
                if (toggle != null)
                    toggle.SetValue(_baselineMipBiasOverride);
            }
            catch (Exception exception)
            {
                _log?.Invoke("Global material mip bias restore failed: " + exception.Message);
            }
        }

        public RenderOptionsSnapshot BuildSnapshot()
        {
            return new RenderOptionsSnapshot
            {
                LodCrossFade = ReadLodCrossFade(),
                GlobalMaterialMipBiasOverride = ReadMipBiasOverride(),
                TextureMipmapLimit = ReadMipmapLimit()
            };
        }

        public bool SetLodCrossFade(bool enabled)
        {
            try
            {
                _setLodCrossFade(enabled);
                return true;
            }
            catch (Exception exception)
            {
                _log?.Invoke("LOD Cross Fade toggle failed: " + exception.Message);
                return false;
            }
        }

        public bool SetTextureMipmapLimit(int limit)
        {
            int clamped = ClampMipmapLimit(limit);
            if (clamped != limit)
                _log?.Invoke("Texture mipmap limit was clamped to " + clamped + ".");
            try
            {
                _setMipmapLimit(clamped);
                return true;
            }
            catch (Exception exception)
            {
                _log?.Invoke("Texture mipmap limit failed: " + exception.Message);
                return false;
            }
        }

        public bool SetGlobalMaterialMipBiasOverride(bool enabled)
        {
            try
            {
                DebugUI.BoolField toggle = FindMipBiasToggle();
                if (toggle == null)
                {
                    _log?.Invoke("Global material mip bias override is only available with HDRP.");
                    return false;
                }
                DebugUI.FloatField value = FindMipBiasValue();
                CaptureMipBiasBaseline(toggle, value);
                if (enabled && value != null && Mathf.Approximately(value.GetValue(), 0f))
                    value.SetValue(DefaultMipBias);
                toggle.SetValue(enabled);
                return true;
            }
            catch (Exception exception)
            {
                _log?.Invoke("Global material mip bias override failed: " + exception.Message);
                return false;
            }
        }

        private void CaptureMipBiasBaseline()
        {
            if (_hasMipBaseline)
                return;
            CaptureMipBiasBaseline(FindMipBiasToggle(), FindMipBiasValue());
        }

        private void CaptureMipBiasBaseline(DebugUI.BoolField toggle, DebugUI.FloatField value)
        {
            if (_hasMipBaseline || toggle == null)
                return;
            _baselineMipBiasOverride = toggle.GetValue();
            _baselineMipBiasValue = value != null ? value.GetValue() : 0f;
            _hasMipBaseline = true;
        }

        private bool ReadLodCrossFade()
        {
            try
            {
                return _getLodCrossFade();
            }
            catch
            {
                return false;
            }
        }

        private int ReadMipmapLimit()
        {
            try
            {
                return Mathf.Max(0, _getMipmapLimit());
            }
            catch
            {
                return 0;
            }
        }

        private bool ReadMipBiasOverride()
        {
            try
            {
                DebugUI.BoolField toggle = FindMipBiasToggle();
                return toggle != null && toggle.GetValue();
            }
            catch
            {
                return false;
            }
        }

        private DebugUI.BoolField FindMipBiasToggle()
        {
            try
            {
                return _findMipBiasToggle();
            }
            catch
            {
                return null;
            }
        }

        private DebugUI.FloatField FindMipBiasValue()
        {
            try
            {
                return _findMipBiasValue();
            }
            catch
            {
                return null;
            }
        }

        private static T FindWidget<T>(string displayName) where T : DebugUI.Widget
        {
            try
            {
                var panels = DebugManager.instance.panels;
                for (int i = 0; i < panels.Count; i++)
                {
                    DebugUI.Panel panel = panels[i];
                    if (panel == null || !string.Equals(panel.displayName, MaterialPanelName, StringComparison.Ordinal))
                        continue;
                    T found = FindWidget<T>(panel, displayName);
                    if (found != null)
                        return found;
                }
            }
            catch
            {
            }
            return null;
        }

        private static T FindWidget<T>(DebugUI.IContainer container, string displayName) where T : DebugUI.Widget
        {
            if (container == null || container.children == null)
                return null;
            for (int i = 0; i < container.children.Count; i++)
            {
                DebugUI.Widget child = container.children[i];
                if (child == null)
                    continue;
                if (child is T match && string.Equals(child.displayName, displayName, StringComparison.Ordinal))
                    return match;
                if (child is DebugUI.IContainer nested)
                {
                    T found = FindWidget<T>(nested, displayName);
                    if (found != null)
                        return found;
                }
            }
            return null;
        }
    }
}

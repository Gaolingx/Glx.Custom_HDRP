using System;
using System.Collections.Generic;

namespace Glx.GraphicsDebug.Core
{
    public enum GraphicsType
    {
        VeryLow,
        Low,
        Medium,
        High,
        VeryHigh,
        Ultra,
        Custom = 99
    }

    public sealed class QualityPresetInfo
    {
        public GraphicsType Type;
        public int QualityIndex;
        public string QualityName;
        public string RpAssetName;
        public int RpAssetInstanceId;
        public bool IsActive;
        public bool UsesDefaultAsset;
    }

    public sealed class PresetProfile
    {
        public GraphicsType Type;
        public int? TargetFrameRate;
        public int? VSyncCount;
        public bool? PreferFullScreen;
        public int? DefaultWidth;
        public int? DefaultHeight;
    }

    public sealed class PresetProfileTable
    {
        public PresetProfile[] profiles;
    }

    public readonly struct PresetAssetInfo
    {
        public string Name { get; }
        public int InstanceId { get; }
        public bool UsesDefaultAsset { get; }

        public PresetAssetInfo(string name, int instanceId, bool usesDefaultAsset)
        {
            Name = name;
            InstanceId = instanceId;
            UsesDefaultAsset = usesDefaultAsset;
        }
    }

    public static class PresetCatalog
    {
        public static IReadOnlyList<QualityPresetInfo> Build(IReadOnlyList<string> qualityNames, int activeIndex, IReadOnlyList<PresetAssetInfo> assets)
        {
            return QualityPresetCatalog.Build(qualityNames, activeIndex, assets);
        }

        public static GraphicsType ResolveType(string qualityName)
        {
            return QualityPresetCatalog.ResolveType(qualityName);
        }
    }

    public static class QualityPresetCatalog
    {
        private static readonly string[] CanonicalNames = { "VeryLow", "Low", "Medium", "High", "VeryHigh", "Ultra" };

        public static IReadOnlyList<QualityPresetInfo> Build(IReadOnlyList<string> qualityNames, int activeIndex, IReadOnlyList<PresetAssetInfo> assets)
        {
            List<QualityPresetInfo> result = new List<QualityPresetInfo>();
            if (qualityNames == null)
            {
                return result;
            }
            for (int i = 0; i < qualityNames.Count; ++i)
            {
                PresetAssetInfo asset = default(PresetAssetInfo);
                if (assets != null && i < assets.Count)
                {
                    asset = assets[i];
                }
                result.Add(new QualityPresetInfo
                {
                    Type = ResolveType(qualityNames[i]),
                    QualityIndex = i,
                    QualityName = qualityNames[i],
                    RpAssetName = string.IsNullOrEmpty(asset.Name) ? "Default (GraphicsSettings)" : asset.Name,
                    RpAssetInstanceId = asset.UsesDefaultAsset ? 0 : asset.InstanceId,
                    IsActive = i == activeIndex,
                    UsesDefaultAsset = asset.UsesDefaultAsset || asset.InstanceId == 0
                });
            }
            return result;
        }

        public static GraphicsType ResolveType(string qualityName)
        {
            string normalized = Normalize(qualityName);
            for (int i = 0; i < CanonicalNames.Length; ++i)
            {
                if (string.Equals(normalized, Normalize(CanonicalNames[i]), StringComparison.OrdinalIgnoreCase))
                {
                    return (GraphicsType)i;
                }
            }
            return GraphicsType.Custom;
        }

        public static string Normalize(string value)
        {
            if (value == null)
            {
                return string.Empty;
            }
            char[] chars = new char[value.Length];
            int count = 0;
            for (int i = 0; i < value.Length; ++i)
            {
                if (!char.IsWhiteSpace(value[i]))
                {
                    chars[count++] = value[i];
                }
            }
            return new string(chars, 0, count);
        }
    }
}

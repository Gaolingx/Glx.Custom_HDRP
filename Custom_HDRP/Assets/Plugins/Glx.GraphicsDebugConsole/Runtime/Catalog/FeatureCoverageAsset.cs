using System;
using System.Collections.Generic;
using Glx.GraphicsDebug.Core;
using UnityEngine;

namespace Glx.GraphicsDebug.Runtime.Catalog
{
    [CreateAssetMenu(fileName = "DebugFeatureCoverage", menuName = "Graphics Debug Console/Feature Coverage")]
    public sealed class FeatureCoverageAsset : ScriptableObject, IFeatureCoverage
    {
        [SerializeField] private string[] includedAssetPaths = Array.Empty<string>();
        [SerializeField] private string[] anySupportedFeatures = Array.Empty<string>();
        [SerializeField] private string[] notes = Array.Empty<string>();

        public IReadOnlyList<string> IncludedAssetPaths => includedAssetPaths ?? Array.Empty<string>();
        public IReadOnlyList<string> AnySupportedFeatures => anySupportedFeatures ?? Array.Empty<string>();
        public IReadOnlyList<string> Notes => notes ?? Array.Empty<string>();

        public bool IsFeatureCovered(string feature)
        {
            if (string.IsNullOrEmpty(feature) || anySupportedFeatures == null)
                return false;
            for (int i = 0; i < anySupportedFeatures.Length; i++)
            {
                if (string.Equals(anySupportedFeatures[i], feature, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool IsCovered(string feature)
        {
            return IsFeatureCovered(feature);
        }

        public bool IsCovered(CoverageFlags feature)
        {
            if (feature == CoverageFlags.None)
                return true;
            string[] names = feature.ToString().Split(',');
            for (int i = 0; i < names.Length; i++)
            {
                if (!IsFeatureCovered(names[i].Trim()))
                    return false;
            }
            return true;
        }

        public bool CanChange(bool currentValue, bool requestedValue, string featureGate)
        {
            if (!requestedValue || currentValue)
                return true;
            if (string.IsNullOrEmpty(featureGate))
                return false;
            return IsFeatureCovered(featureGate);
        }

        public void SetGeneratedData(string[] assetPaths, string[] features, string[] generationNotes)
        {
            includedAssetPaths = assetPaths ?? Array.Empty<string>();
            anySupportedFeatures = features ?? Array.Empty<string>();
            notes = generationNotes ?? Array.Empty<string>();
        }
    }

    public sealed class FeatureCoverageView
    {
        public string[] IncludedAssetPaths;
        public string[] AnySupportedFeatures;
        public string[] Notes;
    }
}

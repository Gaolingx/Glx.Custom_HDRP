using System;
using System.Collections.Generic;

namespace Glx.GraphicsDebug.Core
{
    [Flags]
    public enum CoverageFlags
    {
        None = 0,
        SSR = 1 << 0,
        SSGI = 1 << 1,
        RT = 1 << 2,
        Volumetrics = 1 << 3,
        Decals = 1 << 4,
        ShadowMask = 1 << 5,
        SSAO = 1 << 6,
        MotionVectors = 1 << 7,
        All = int.MaxValue
    }

    public interface IFeatureCoverage
    {
        bool IsCovered(string feature);
        bool IsCovered(CoverageFlags feature);
    }

    public sealed class DebugFeatureCoverage : IFeatureCoverage
    {
        public string[] IncludedAssetPaths;
        public string[] AnySupportedFeatures;
        public string[] Notes;

        public bool IsCovered(string feature)
        {
            if (string.IsNullOrEmpty(feature) || AnySupportedFeatures == null)
            {
                return false;
            }
            for (int i = 0; i < AnySupportedFeatures.Length; ++i)
            {
                if (string.Equals(AnySupportedFeatures[i], feature, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public bool IsCovered(CoverageFlags feature)
        {
            if (feature == CoverageFlags.None)
            {
                return true;
            }
            string[] names = feature.ToString().Split(',');
            for (int i = 0; i < names.Length; ++i)
            {
                if (!IsCovered(names[i].Trim()))
                {
                    return false;
                }
            }
            return true;
        }

        public RpFieldAvailability GetAvailability(RpFieldDescriptor descriptor, object currentValue, object requestedValue)
        {
            if (descriptor == null)
            {
                return RpFieldAvailability.NotSupportedOnPipeline;
            }
            if (string.IsNullOrEmpty(descriptor.FeatureGate) || !IsFalseToTrue(currentValue, requestedValue))
            {
                return RpFieldAvailability.Available;
            }
            return IsCovered(descriptor.FeatureGate) ? RpFieldAvailability.Available : RpFieldAvailability.DisabledByBuildCoverage;
        }

        private static bool IsFalseToTrue(object currentValue, object requestedValue)
        {
            return currentValue is bool && requestedValue is bool && !(bool)currentValue && (bool)requestedValue;
        }
    }
}

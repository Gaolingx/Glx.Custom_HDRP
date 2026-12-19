using System;
using System.Globalization;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public static class RpValueFormatter
    {
        public static string Format(RpFieldDescriptor descriptor, object value)
        {
            if (value == null)
                return "N/A";
            if (descriptor != null && descriptor.Kind == RpValueKind.Enum)
            {
                int index = ToInt(value);
                if (descriptor.EnumNames != null && index >= 0 && index < descriptor.EnumNames.Length)
                    return descriptor.EnumNames[index];
                return index.ToString(CultureInfo.InvariantCulture);
            }
            if (value is bool)
                return (bool)value ? "true" : "false";
            if (value is int)
                return ((int)value).ToString(CultureInfo.InvariantCulture);
            if (value is float)
                return FormatFloat((float)value);
            if (value is double)
                return FormatFloat((float)(double)value);
            return value.ToString();
        }

        public static int ToInt(object value)
        {
            if (value == null)
                return 0;
            if (value is int)
                return (int)value;
            try
            {
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return 0;
            }
        }

        public static float ToFloat(object value)
        {
            if (value == null)
                return 0f;
            if (value is float)
                return (float)value;
            try
            {
                return Convert.ToSingle(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return 0f;
            }
        }

        public static string FormatFloat(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        public static string LocalizeAvailability(RpFieldAvailability availability)
        {
            switch (availability)
            {
                case RpFieldAvailability.DisabledByBuildCoverage:
                    return DebugLocalization.T("构建覆盖未声明（请重建 Feature Coverage）", "Feature not declared in build coverage (rebuild Feature Coverage)");
                case RpFieldAvailability.NotSupportedOnPipeline:
                    return DebugLocalization.T("当前管线不是 HDRP", "Active pipeline is not HDRP");
                case RpFieldAvailability.ReadOnly:
                    return DebugLocalization.T("只读", "Read-only");
                default:
                    return string.Empty;
            }
        }
    }
}

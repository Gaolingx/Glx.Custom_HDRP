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
                int index = descriptor.GetOptionForValue(value);
                if (descriptor.EnumNames != null && index >= 0 && index < descriptor.EnumNames.Length)
                    return descriptor.EnumNames[index];
                return index.ToString(CultureInfo.InvariantCulture);
            }
            if (value is RpVectorValue)
            {
                RpVectorValue vector = (RpVectorValue)value;
                string text = vector.X.ToString("R", CultureInfo.InvariantCulture) + ", " + vector.Y.ToString("R", CultureInfo.InvariantCulture);
                if (vector.Dimensions >= 3)
                    text += ", " + vector.Z.ToString("R", CultureInfo.InvariantCulture);
                if (vector.Dimensions == 4)
                    text += ", " + vector.W.ToString("R", CultureInfo.InvariantCulture);
                return text;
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

        public static bool TryParseVector(RpValueKind kind, string text, out RpVectorValue value)
        {
            value = default(RpVectorValue);
            int count = RpVectorValue.ComponentCount(kind);
            if (count == 0 || string.IsNullOrWhiteSpace(text))
                return false;
            text = text.Trim();
            if (text.StartsWith("(", StringComparison.Ordinal) && text.EndsWith(")", StringComparison.Ordinal))
                text = text.Substring(1, text.Length - 2);
            string[] parts = text.Split(',');
            if (parts.Length != count)
                return false;
            var components = new float[count];
            for (int i = 0; i < count; i++)
            {
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out components[i]) ||
                    float.IsNaN(components[i]) || float.IsInfinity(components[i]))
                    return false;
            }
            value = count == 2 ? new RpVectorValue(components[0], components[1]) :
                count == 3 ? new RpVectorValue(components[0], components[1], components[2]) :
                new RpVectorValue(components[0], components[1], components[2], components[3]);
            return true;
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

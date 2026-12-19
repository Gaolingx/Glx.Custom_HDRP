using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public static class PanelSizePreference
    {
        public const string WidthKey = "Glx.GraphicsDebugConsole.PanelSize.Width";
        public const string HeightKey = "Glx.GraphicsDebugConsole.PanelSize.Height";

        public static bool TryLoad(out Vector2 size)
        {
            size = default;
            if (!PlayerPrefs.HasKey(WidthKey) || !PlayerPrefs.HasKey(HeightKey))
                return false;
            float width = PlayerPrefs.GetFloat(WidthKey, 0f);
            float height = PlayerPrefs.GetFloat(HeightKey, 0f);
            if (!IsValid(width) || !IsValid(height))
                return false;
            size = new Vector2(width, height);
            return true;
        }

        public static void Save(Vector2 size)
        {
            if (!IsValid(size.x) || !IsValid(size.y))
                return;
            PlayerPrefs.SetFloat(WidthKey, size.x);
            PlayerPrefs.SetFloat(HeightKey, size.y);
            PlayerPrefs.Save();
        }

        public static void Clear()
        {
            if (PlayerPrefs.HasKey(WidthKey))
                PlayerPrefs.DeleteKey(WidthKey);
            if (PlayerPrefs.HasKey(HeightKey))
                PlayerPrefs.DeleteKey(HeightKey);
            PlayerPrefs.Save();
        }

        private static bool IsValid(float value)
        {
            return value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}

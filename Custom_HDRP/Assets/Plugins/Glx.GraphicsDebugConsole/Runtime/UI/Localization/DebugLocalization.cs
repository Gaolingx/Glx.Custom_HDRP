using System;

namespace Glx.GraphicsDebug.UI
{
    public enum DebugUiLanguage
    {
        Chinese = 0,
        English = 1
    }

    public static class DebugLocalization
    {
        public static DebugUiLanguage Language { get; private set; } = DebugUiLanguage.Chinese;
        public static event Action LanguageChanged;

        public static bool IsChinese
        {
            get { return Language == DebugUiLanguage.Chinese; }
        }

        public static void SetLanguage(DebugUiLanguage language)
        {
            if (Language == language)
                return;
            Language = language;
            Action handler = LanguageChanged;
            if (handler != null)
                handler.Invoke();
        }

        public static void Toggle()
        {
            SetLanguage(IsChinese ? DebugUiLanguage.English : DebugUiLanguage.Chinese);
        }

        public static string T(string chinese, string english)
        {
            return IsChinese ? chinese : english;
        }
    }
}

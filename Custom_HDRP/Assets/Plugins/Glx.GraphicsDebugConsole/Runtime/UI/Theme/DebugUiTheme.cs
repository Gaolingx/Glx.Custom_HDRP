using TMPro;
using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    [CreateAssetMenu(fileName = "DebugUiTheme", menuName = "Graphics Debug Console/UI Theme")]
    public sealed class DebugUiTheme : ScriptableObject
    {
        [Header("Colors")]
        public Color panelBackground = new Color(0.055f, 0.07f, 0.09f, 0.96f);
        public Color cardBackground = new Color(0.085f, 0.11f, 0.145f, 1f);
        public Color rowBackground = new Color(0.09f, 0.12f, 0.16f, 1f);
        public Color rowActiveBackground = new Color(0.14f, 0.28f, 0.42f, 1f);
        public Color groupHeaderBackground = new Color(0.1f, 0.14f, 0.19f, 1f);
        public Color buttonBackground = new Color(0.12f, 0.16f, 0.2f, 1f);
        public Color inputBackground = new Color(0.12f, 0.15f, 0.2f, 1f);
        public Color dangerButtonBackground = new Color(0.45f, 0.12f, 0.12f, 1f);
        public Color accent = new Color(0.2f, 0.65f, 1f, 1f);
        public Color ballBackground = new Color(0.1f, 0.55f, 0.95f, 0.88f);
        public Color backdropOverlay = new Color(0f, 0f, 0f, 0.35f);
        public Color confirmOverlay = new Color(0f, 0f, 0f, 0.55f);
        public Color primaryText = new Color(0.93f, 0.95f, 0.98f, 1f);
        public Color secondaryText = new Color(0.65f, 0.72f, 0.8f, 1f);
        public Color toastBackground = new Color(0.08f, 0.1f, 0.14f, 0.92f);

        [Header("Typography")]
        public TMP_FontAsset font;
        public float titleFontSize = 24f;
        public float bodyFontSize = 18f;
        public float captionFontSize = 14f;
        public float buttonFontSize = 16f;
        public float hudFontSize = 16f;

        [Header("Shape")]
        public float panelCornerRadius = 12f;
        public float cardCornerRadius = 8f;
        public float buttonCornerRadius = 6f;
        public Sprite panelSprite;
        public Sprite cardSprite;
        public Sprite buttonSprite;

        [Header("Layout")]
        public float rowHeight = 56f;
        public float fieldHeight = 44f;
        public float spacing = 8f;
    }
}

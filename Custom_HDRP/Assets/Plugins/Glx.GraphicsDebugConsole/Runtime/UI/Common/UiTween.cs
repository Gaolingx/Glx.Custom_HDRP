using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public static class UiTween
    {
        public static float EaseOutCubic(float t)
        {
            t = Mathf.Clamp01(t);
            float inverse = 1f - t;
            return 1f - inverse * inverse * inverse;
        }

        public static float EaseInOutCubic(float t)
        {
            t = Mathf.Clamp01(t);
            return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) / 2f;
        }

        public static Vector2 Move(Vector2 from, Vector2 to, float t)
        {
            return Vector2.LerpUnclamped(from, to, EaseOutCubic(t));
        }

        public static float Fade(float from, float to, float t)
        {
            return Mathf.LerpUnclamped(from, to, EaseOutCubic(t));
        }
    }
}

using System;
using System.Collections.Generic;

namespace Glx.GraphicsDebug.Core
{
    public static class FpsMath
    {
        public static float FrameMilliseconds(float deltaTime)
        {
            return deltaTime <= 0f ? 0f : deltaTime * 1000f;
        }

        public static float FpsFromDelta(float deltaTime)
        {
            return deltaTime <= 0f ? 0f : 1f / deltaTime;
        }

        public static float AverageFps(IReadOnlyList<float> deltaTimes)
        {
            if (deltaTimes == null || deltaTimes.Count == 0)
            {
                return 0f;
            }
            float total = 0f;
            int count = 0;
            for (int i = 0; i < deltaTimes.Count; ++i)
            {
                if (deltaTimes[i] > 0f)
                {
                    total += deltaTimes[i];
                    count++;
                }
            }
            return count == 0 || total <= 0f ? 0f : count / total;
        }

        public static float WorstFps(IReadOnlyList<float> deltaTimes)
        {
            if (deltaTimes == null || deltaTimes.Count == 0)
            {
                return 0f;
            }
            float worstDelta = 0f;
            for (int i = 0; i < deltaTimes.Count; ++i)
            {
                if (deltaTimes[i] > worstDelta)
                {
                    worstDelta = deltaTimes[i];
                }
            }
            return FpsFromDelta(worstDelta);
        }

        public static float AverageFrameMilliseconds(IReadOnlyList<float> deltaTimes)
        {
            if (deltaTimes == null || deltaTimes.Count == 0)
            {
                return 0f;
            }
            float total = 0f;
            int count = 0;
            for (int i = 0; i < deltaTimes.Count; ++i)
            {
                if (deltaTimes[i] >= 0f)
                {
                    total += deltaTimes[i];
                    count++;
                }
            }
            return count == 0 ? 0f : total * 1000f / count;
        }

        public static float WorstFrameMilliseconds(IReadOnlyList<float> deltaTimes)
        {
            float worst = 0f;
            if (deltaTimes == null)
            {
                return worst;
            }
            for (int i = 0; i < deltaTimes.Count; ++i)
            {
                worst = Math.Max(worst, FrameMilliseconds(deltaTimes[i]));
            }
            return worst;
        }
    }
}

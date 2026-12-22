namespace Glx.DLSSRR.Runtime
{
    // R5a reference inputs, not an HDRP dependency. Values are linear multipliers, not EV.
    public static class DlssRRExposure
    {
        internal static bool Valid(float multiplier) => multiplier > 0 && !float.IsInfinity(multiplier);

        // null means not proven at preflight (including stale GPU readback). For automatic
        // reset the source is normally neutral and ApplyExposure multiplies it by next.
        public static bool TryResolve(bool exposureControl, bool fixedExposure, bool resetPostProcessingHistory,
            float? sourceMultiplier, float? nextMultiplier, out float preExposure, out float exposureScale, out bool reset,
            bool transformKnown = true)
        {
            reset = resetPostProcessingHistory;
            preExposure = exposureScale = 0;
            bool apply = exposureControl && !fixedExposure && resetPostProcessingHistory;
            float source = sourceMultiplier.GetValueOrDefault();
            float factor = apply ? nextMultiplier.GetValueOrDefault() : 1;
            if (!transformKnown || !Valid(source) || !Valid(factor) || !Valid(source * factor))
            {
                reset = true;
                return false;
            }
            preExposure = source * factor;
            exposureScale = 1;
            return true;
        }
    }
}

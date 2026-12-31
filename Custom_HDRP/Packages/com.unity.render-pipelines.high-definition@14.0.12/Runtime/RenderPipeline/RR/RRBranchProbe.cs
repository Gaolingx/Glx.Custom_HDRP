#if UNITY_EDITOR
namespace UnityEngine.Rendering.HighDefinition
{
    internal sealed class RRBranchProbe
    {
        internal static RRBranchProbe current;
        internal Camera camera;
        internal string branch;
        internal bool noisy;
        internal int dispatches, readbacks, denoiseCalls, upscaleCalls, areaResolves, areaHistoryWrites;
        internal int rtrAdjustWeightDispatches, rtrTemporalDispatches, rtrHistoryCopyDispatches, rtrUpscaleDispatches;
        internal System.Action<AsyncGPUReadbackRequest> rtrAdjustedColor;
        internal int temporalDispatches, historyCopyDispatches, diffuseDispatches;
        internal float maxTemporalValidity;
        internal int rtaoComposeDispatches;
        internal System.Action<AsyncGPUReadbackRequest> rtaoComposed;
        internal int rtsssTraceDispatches, rtsssCombineDispatches, rtsssCompositeDraws;
        internal System.Action<AsyncGPUReadbackRequest> rtsssComposeInput;
        internal int rtgiMarchDispatches, rtgiTraceDispatches, rtgiLightDispatches, rtgiUpscaleDispatches;
        internal int qualityDirectionSampleIndexBase, qualityDirectionSampleDimBase;
        internal System.Action<AsyncGPUReadbackRequest> rtgiMarchDistance, rtgiRawLight, rtgiResolvedLight;
        internal bool areaInvalid, areaPreviousSlotValid;
        internal int areaSlot, areaHistoryImports;
        internal float areaTemporalValidity;
        internal int shadowFrameIndex, shadowSamples, directionSampleIndexBase, directionSampleDimBase;
        internal int shadowWrites, shadowSlot;
        internal System.Action<AsyncGPUReadbackRequest> shadowRaw, shadowPacked;
        internal System.Action<AsyncGPUReadbackRequest> sample, areaIntegration, areaAnalytic;
        internal Vector2Int groups, expected;

        internal RRBranchProbe paired;
        internal bool countersOnly;
        internal int indirectDiffuseSelections;
        internal string indirectDiffuseRoute, predictedIndirectDiffuseRoute, antialiasing;

        internal static RRBranchProbe For(HDCamera hd, string effect)
        {
            if (current == null || current.camera != hd.camera) return null;
            for (var probe = current; probe != null; probe = probe.paired)
                if (probe.branch == effect) return probe;
            return null;
        }

        internal void Dispatch(CommandBuffer cmd, Texture output, int x, int y, int tile)
        {
            dispatches++;
            groups = new Vector2Int(x, y);
            var hd = HDCamera.GetOrCreate(camera);
            expected = new Vector2Int((hd.actualWidth + tile - 1) / tile, (hd.actualHeight + tile - 1) / tile);
            if (countersOnly) return;
            cmd.RequestAsyncReadback(output, 0, r =>
            {
                if (r.hasError || r.GetData<byte>().Length == 0) return;
                readbacks++;
                sample?.Invoke(r);
                shadowRaw?.Invoke(r);
                if (branch != "AreaShadow") return;
                var pixels = r.GetData<ushort>();
                for (int row = 0; row < y; row++)
                for (int col = 0; col < x; col++)
                {
                    int offset = (row * r.width + col) * 4;
                    if ((pixels[offset] & 0x7c00) == 0x7c00 || (pixels[offset + 1] & 0x7c00) == 0x7c00)
                        areaInvalid = true;
                }
            });
        }
    }
}
#endif

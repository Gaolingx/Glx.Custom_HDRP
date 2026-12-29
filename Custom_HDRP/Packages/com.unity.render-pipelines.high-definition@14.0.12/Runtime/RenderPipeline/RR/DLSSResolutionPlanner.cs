using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;

namespace UnityEngine.Rendering.HighDefinition
{
    internal readonly struct DlssResolutionPlan
    {
        internal readonly DlssResolutionSelection Selection;
        internal readonly DlssResolutionRange Range;
        internal readonly uint InputWidth, InputHeight;
        internal readonly float ForcedPercentage;
        internal readonly DlssResolutionRejection Rejection;

        internal bool IsValid => Rejection.Code == DlssResolutionRejectionCode.None;

        internal DlssResolutionPlan(in DlssResolutionSelection selection, in DlssResolutionRange range,
            uint inputWidth, uint inputHeight, float forcedPercentage, DlssResolutionRejection rejection)
        {
            Selection = selection;
            Range = range;
            InputWidth = inputWidth;
            InputHeight = inputHeight;
            ForcedPercentage = forcedPercentage;
            Rejection = rejection;
        }
    }

    // Stages A-D of the unified resolution pipeline (UR-PLAN-01). Shared by DLSS-SR and DLSS-RR.
    internal static class DLSSResolutionPlanner
    {
        internal static DlssResolutionSelection ResolveSelection(in RenderPipelineSettings pipeline) =>
            new DlssResolutionSelection(pipeline.dlssResolutionMode, pipeline.dlssResolutionPreset,
                pipeline.dlssResolutionCustomScale);

        internal static DlssResolutionPlan Reject(in DlssResolutionSelection selection,
            DlssResolutionRejectionCode code, string detail) =>
            new DlssResolutionPlan(selection, default, 0, 0, 0f, new DlssResolutionRejection(code, detail));

        const string SupportedRrPresets = "Performance,Balanced,Quality,UltraPerformance,DLAA";

        internal static bool TryPlanRR(DLSSRRRuntimeService service, uint outputWidth, uint outputHeight,
            in DlssResolutionSelection selection, out DlssResolutionPlan plan)
        {
            if (outputWidth == 0 || outputHeight == 0 ||
                outputWidth > DlssResolutionRules.MaxOutputExtent || outputHeight > DlssResolutionRules.MaxOutputExtent)
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.SizeNotRepresentable,
                    $"output={outputWidth}x{outputHeight}");
                return false;
            }
            if (service == null)
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.OptimalRejected,
                    $"SDK service unavailable; output={outputWidth}x{outputHeight}");
                return false;
            }
            if (!DlssResolutionRules.TryMapRrMode(selection.Preset, out var mode))
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.UnsupportedPreset,
                    $"preset={(int)selection.Preset} kind=RR supported={SupportedRrPresets}");
                return false;
            }
            var effective = selection;
            if (DlssResolutionRules.TryMapPreset(service.RequestedQuality, out var lockedPreset) &&
                lockedPreset != selection.Preset)
            {
                effective = new DlssResolutionSelection(selection.Source, lockedPreset, selection.Scale);
                mode = service.RequestedQuality;
            }
            if (!service.TryGetInputSizeRange(outputWidth, outputHeight, mode,
                    out var optimalW, out var optimalH, out var minW, out var minH,
                    out var maxW, out var maxH, out var failureCode, out var reason))
            {
                if (!string.IsNullOrEmpty(reason) && reason.Contains("Unsupported quality or preset"))
                    plan = Reject(in selection, DlssResolutionRejectionCode.UnsupportedPreset,
                        $"preset={selection.Preset} kind=RR supported={SupportedRrPresets}");
                else
                    plan = Reject(in selection, DlssResolutionRejectionCode.OptimalRejected,
                        $"SDK code={failureCode} reason={reason} output={outputWidth}x{outputHeight} preset={selection.Preset}");
                return false;
            }
            var range = new DlssResolutionRange(optimalW, optimalH, minW, minH, maxW, maxH);
            uint inW, inH;
            if (selection.Source == DlssResolutionMode.CustomScale)
            {
                if (!DlssResolutionRules.IsValidScale(selection.Scale))
                {
                    plan = Reject(in selection, DlssResolutionRejectionCode.InvalidScale,
                        $"scale={selection.Scale} output={outputWidth}x{outputHeight}");
                    return false;
                }
                if (!DlssResolutionRules.EvenRoundInput(outputWidth, selection.Scale, out inW) ||
                    !DlssResolutionRules.EvenRoundInput(outputHeight, selection.Scale, out inH))
                {
                    plan = Reject(in selection, DlssResolutionRejectionCode.InputOutOfRange,
                        $"output={outputWidth}x{outputHeight} scale={selection.Scale} input=0x0 {DlssResolutionRules.DescribeRange(in range)}");
                    return false;
                }
                if (!DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, inW, inH, in range,
                        effective.Preset, out var rangeRejection, selection.Scale))
                {
                    plan = new DlssResolutionPlan(effective, range, inW, inH, 0f, rangeRejection);
                    return false;
                }
            }
            else if (selection.Source == DlssResolutionMode.Preset)
            {
                if (!DlssResolutionRules.TryNormalizeEven(range.OptimalWidth, range.MinWidth, range.MaxWidth, out inW) ||
                    !DlssResolutionRules.TryNormalizeEven(range.OptimalHeight, range.MinHeight, range.MaxHeight, out inH))
                {
                    plan = Reject(in selection, DlssResolutionRejectionCode.InputOutOfRange,
                        $"output={outputWidth}x{outputHeight} input={range.OptimalWidth}x{range.OptimalHeight} {DlssResolutionRules.DescribeRange(in range)}");
                    return false;
                }
                if (!DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, inW, inH, in range,
                        effective.Preset, out var rangeRejection))
                {
                    plan = new DlssResolutionPlan(effective, range, inW, inH, 0f, rangeRejection);
                    return false;
                }
            }
            else
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.UnsupportedPreset,
                    $"mode={(int)selection.Source} kind=RR supported=Preset,CustomScale");
                return false;
            }
            if (!DlssResolutionRules.TrySoftwareDrsPin(outputWidth, outputHeight, inW, inH, out var percentage))
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.NotPinnable,
                    $"output={outputWidth}x{outputHeight} input={inW}x{inH}");
                return false;
            }
            plan = new DlssResolutionPlan(effective, range, inW, inH, percentage, DlssResolutionRejection.None);
            return true;
        }

        // Stages C-D for Streamline SR. Preset plans the optimal candidate; CustomScale pins it with software DRS.
        internal static bool TryPlanSR(in DlssResolutionSelection selection, uint outputWidth, uint outputHeight,
            in DlssResolutionRange range, out DlssResolutionPlan plan)
        {
            if (outputWidth == 0 || outputHeight == 0 ||
                outputWidth > DlssResolutionRules.MaxOutputExtent || outputHeight > DlssResolutionRules.MaxOutputExtent)
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.SizeNotRepresentable,
                    $"output={outputWidth}x{outputHeight}");
                return false;
            }
            if (!DlssResolutionRules.TryMapSrQuality(selection.Preset, out _))
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.UnsupportedPreset,
                    $"preset={(int)selection.Preset} kind=SR supported={SupportedRrPresets}");
                return false;
            }
            if (!range.IsValid)
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.OptimalRejected,
                    $"SDK range invalid; output={outputWidth}x{outputHeight} {DlssResolutionRules.DescribeRange(in range)}");
                return false;
            }
            uint inW, inH;
            if (selection.Source == DlssResolutionMode.CustomScale)
            {
                if (!DlssResolutionRules.IsValidScale(selection.Scale))
                {
                    plan = Reject(in selection, DlssResolutionRejectionCode.InvalidScale,
                        $"scale={selection.Scale} output={outputWidth}x{outputHeight}");
                    return false;
                }
                if (!DlssResolutionRules.EvenRoundInput(outputWidth, selection.Scale, out inW) ||
                    !DlssResolutionRules.EvenRoundInput(outputHeight, selection.Scale, out inH))
                {
                    plan = Reject(in selection, DlssResolutionRejectionCode.InputOutOfRange,
                        $"output={outputWidth}x{outputHeight} scale={selection.Scale} input=0x0 {DlssResolutionRules.DescribeRange(in range)}");
                    return false;
                }
                if (!DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, inW, inH, in range,
                        selection.Preset, out var rangeRejection, selection.Scale))
                {
                    plan = new DlssResolutionPlan(selection, range, inW, inH, 0f, rangeRejection);
                    return false;
                }
                if (!DlssResolutionRules.TrySoftwareDrsPin(outputWidth, outputHeight, inW, inH, out var percentage))
                {
                    plan = Reject(in selection, DlssResolutionRejectionCode.NotPinnable,
                        $"output={outputWidth}x{outputHeight} input={inW}x{inH}");
                    return false;
                }
                plan = new DlssResolutionPlan(selection, range, inW, inH, percentage, DlssResolutionRejection.None);
                return true;
            }
            if (!DlssResolutionRules.TryNormalizeEven(range.OptimalWidth, range.MinWidth, range.MaxWidth, out inW) ||
                !DlssResolutionRules.TryNormalizeEven(range.OptimalHeight, range.MinHeight, range.MaxHeight, out inH))
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.InputOutOfRange,
                    $"output={outputWidth}x{outputHeight} input={range.OptimalWidth}x{range.OptimalHeight} {DlssResolutionRules.DescribeRange(in range)}");
                return false;
            }
            if (!DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, inW, inH, in range, selection.Preset,
                    out var presetRejection))
            {
                plan = new DlssResolutionPlan(selection, range, inW, inH, 0f, presetRejection);
                return false;
            }
            plan = new DlssResolutionPlan(selection, range, inW, inH, 0f, DlssResolutionRejection.None);
            return true;
        }

        internal static HDRenderPipeline.StreamlineSRRejection MapStreamlineSRRejection(DlssResolutionRejectionCode code)
        {
            switch (code)
            {
                case DlssResolutionRejectionCode.None:
                    return HDRenderPipeline.StreamlineSRRejection.None;
                case DlssResolutionRejectionCode.OptimalRejected:
                    return HDRenderPipeline.StreamlineSRRejection.OptimalSettingsRejected;
                case DlssResolutionRejectionCode.SizeNotRepresentable:
                    return HDRenderPipeline.StreamlineSRRejection.InvalidOutputExtent;
                default:
                    return HDRenderPipeline.StreamlineSRRejection.InputExtentOutOfRange;
            }
        }

        internal static DlssResolutionRange ToRange(in SrOptimalSize optimal) =>
            new DlssResolutionRange(optimal.Width, optimal.Height, optimal.MinWidth, optimal.MinHeight,
                optimal.MaxWidth, optimal.MaxHeight);
    }
}

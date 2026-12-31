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

        const string SupportedPresets = "Performance,Balanced,Quality,UltraPerformance,DLAA";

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
                    $"preset={(int)selection.Preset} kind=RR supported={SupportedPresets}");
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
                        $"preset={selection.Preset} kind=RR supported={SupportedPresets}");
                else
                    plan = Reject(in selection, DlssResolutionRejectionCode.OptimalRejected,
                        $"SDK code={failureCode} reason={reason} output={outputWidth}x{outputHeight} preset={selection.Preset}");
                return false;
            }
            var range = new DlssResolutionRange(optimalW, optimalH, minW, minH, maxW, maxH);
            return TryPlanPinnedInput(in effective, outputWidth, outputHeight, in range, "RR", out plan);
        }

        // Stages C-D for Streamline SR: the SR optimal query supplies the SDK range; the plan pins the input
        // through software DRS exactly like RR.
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
                    $"preset={(int)selection.Preset} kind=SR supported={SupportedPresets}");
                return false;
            }
            if (!range.IsValid)
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.OptimalRejected,
                    $"SDK range invalid; output={outputWidth}x{outputHeight} {DlssResolutionRules.DescribeRange(in range)}");
                return false;
            }
            return TryPlanPinnedInput(in selection, outputWidth, outputHeight, in range, "SR", out plan);
        }

        // Stage C shared by SR, RR and the editor panel: resolve the candidate input from the selection
        // and validate it against the SDK allowed range.
        internal static bool TryResolveInput(in DlssResolutionSelection selection, uint outputWidth, uint outputHeight,
            in DlssResolutionRange range, string kind, out uint inputWidth, out uint inputHeight,
            out DlssResolutionRejection rejection)
        {
            inputWidth = inputHeight = 0;
            if (selection.Source == DlssResolutionMode.CustomScale)
            {
                if (!DlssResolutionRules.IsValidScale(selection.Scale))
                {
                    rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.InvalidScale,
                        $"scale={selection.Scale} output={outputWidth}x{outputHeight}");
                    return false;
                }
                if (!DlssResolutionRules.EvenRoundInput(outputWidth, selection.Scale, out inputWidth) ||
                    !DlssResolutionRules.EvenRoundInput(outputHeight, selection.Scale, out inputHeight))
                {
                    inputWidth = inputHeight = 0;
                    rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.InputOutOfRange,
                        $"output={outputWidth}x{outputHeight} scale={selection.Scale} input=0x0 {DlssResolutionRules.DescribeRange(in range)}");
                    return false;
                }
                return DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, inputWidth, inputHeight,
                    in range, selection.Preset, out rejection, selection.Scale);
            }
            if (selection.Source == DlssResolutionMode.Preset)
            {
                if (!DlssResolutionRules.TryResolveOptimalAxisEven(range.OptimalWidth, range.MinWidth, range.MaxWidth,
                        outputWidth, out inputWidth, out var maxW) ||
                    !DlssResolutionRules.TryResolveOptimalAxisEven(range.OptimalHeight, range.MinHeight, range.MaxHeight,
                        outputHeight, out inputHeight, out var maxH))
                {
                    inputWidth = inputHeight = 0;
                    rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.InputOutOfRange,
                        $"output={outputWidth}x{outputHeight} input={range.OptimalWidth}x{range.OptimalHeight} {DlssResolutionRules.DescribeRange(in range)}");
                    return false;
                }
                var effectiveRange = new DlssResolutionRange(inputWidth, inputHeight,
                    range.MinWidth, range.MinHeight, maxW, maxH);
                return DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, inputWidth, inputHeight,
                    in effectiveRange, selection.Preset, out rejection);
            }
            rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.UnsupportedPreset,
                $"mode={(int)selection.Source} kind={kind} supported=Preset,CustomScale");
            return false;
        }

        static bool TryPlanPinnedInput(in DlssResolutionSelection effective, uint outputWidth, uint outputHeight,
            in DlssResolutionRange range, string kind, out DlssResolutionPlan plan)
        {
            if (!TryResolveInput(in effective, outputWidth, outputHeight, in range, kind,
                    out var inW, out var inH, out var rejection))
            {
                bool resolved = inW != 0 && inH != 0;
                plan = new DlssResolutionPlan(effective, resolved ? range : default, inW, inH, 0f, rejection);
                return false;
            }
            if (!DlssResolutionRules.TrySoftwareDrsPin(outputWidth, outputHeight, inW, inH, out var percentage))
            {
                plan = Reject(in effective, DlssResolutionRejectionCode.NotPinnable,
                    $"output={outputWidth}x{outputHeight} input={inW}x{inH}");
                return false;
            }
            plan = new DlssResolutionPlan(effective, range, inW, inH, percentage, DlssResolutionRejection.None);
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

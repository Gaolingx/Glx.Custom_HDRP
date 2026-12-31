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
            var rawRange = new DlssResolutionRange(optimalW, optimalH, minW, minH, maxW, maxH);
            return TryPlanCore(in effective, outputWidth, outputHeight, in rawRange, "RR", out plan);
        }

        internal static bool TryPlanSR(in DlssResolutionSelection selection, uint outputWidth, uint outputHeight,
            in DlssResolutionRange rawRange, out DlssResolutionPlan plan) =>
            TryPlanCore(in selection, outputWidth, outputHeight, in rawRange, "SR", out plan);

        static bool TryPlanCore(in DlssResolutionSelection selection, uint outputWidth, uint outputHeight,
            in DlssResolutionRange rawRange, string kind, out DlssResolutionPlan plan)
        {
            if (outputWidth == 0 || outputHeight == 0 ||
                outputWidth > DlssResolutionRules.MaxOutputExtent || outputHeight > DlssResolutionRules.MaxOutputExtent)
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.SizeNotRepresentable,
                    $"output={outputWidth}x{outputHeight}");
                return false;
            }
            bool presetSupported = kind == "RR"
                ? DlssResolutionRules.TryMapRrMode(selection.Preset, out _)
                : DlssResolutionRules.TryMapSrQuality(selection.Preset, out _);
            if (!presetSupported)
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.UnsupportedPreset,
                    $"preset={(int)selection.Preset} kind={kind} supported={SupportedPresets}");
                return false;
            }
            if (!TryResolveInput(in selection, outputWidth, outputHeight, in rawRange, kind,
                    out var inW, out var inH, out var effectiveRange, out var rejection))
            {
                bool resolved = inW != 0 && inH != 0;
                plan = new DlssResolutionPlan(selection, resolved ? effectiveRange : default, inW, inH, 0f, rejection);
                return false;
            }
            if (!DlssResolutionRules.TrySoftwareDrsPin(outputWidth, outputHeight, inW, inH, out var percentage))
            {
                plan = Reject(in selection, DlssResolutionRejectionCode.NotPinnable,
                    $"output={outputWidth}x{outputHeight} input={inW}x{inH}");
                return false;
            }
            plan = new DlssResolutionPlan(selection, effectiveRange, inW, inH, percentage, DlssResolutionRejection.None);
            return true;
        }

        internal static bool TryResolveInput(in DlssResolutionSelection selection, uint outputWidth, uint outputHeight,
            in DlssResolutionRange rawRange, string kind, out uint inputWidth, out uint inputHeight,
            out DlssResolutionRejection rejection) =>
            TryResolveInput(in selection, outputWidth, outputHeight, in rawRange, kind,
                out inputWidth, out inputHeight, out _, out rejection);

        static bool TryResolveInput(in DlssResolutionSelection selection, uint outputWidth, uint outputHeight,
            in DlssResolutionRange rawRange, string kind, out uint inputWidth, out uint inputHeight,
            out DlssResolutionRange effectiveRange, out DlssResolutionRejection rejection)
        {
            inputWidth = inputHeight = 0;
            if (!DlssResolutionRules.TryNormalizeSoftwareDrsRange(in rawRange, outputWidth, outputHeight, out effectiveRange))
            {
                bool rangeValid = rawRange.IsValid;
                rejection = new DlssResolutionRejection(
                    rangeValid ? DlssResolutionRejectionCode.InputOutOfRange : DlssResolutionRejectionCode.OptimalRejected,
                    rangeValid
                        ? $"output={outputWidth}x{outputHeight} input={rawRange.OptimalWidth}x{rawRange.OptimalHeight} {DlssResolutionRules.DescribeRange(in rawRange)}"
                        : $"SDK range invalid; output={outputWidth}x{outputHeight} {DlssResolutionRules.DescribeRange(in rawRange)}");
                return false;
            }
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
                        $"output={outputWidth}x{outputHeight} scale={selection.Scale} input=0x0 {DlssResolutionRules.DescribeRange(in effectiveRange)}");
                    return false;
                }
                return DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, inputWidth, inputHeight,
                    in effectiveRange, selection.Preset, out rejection, selection.Scale);
            }
            if (selection.Source == DlssResolutionMode.Preset)
            {
                inputWidth = effectiveRange.OptimalWidth;
                inputHeight = effectiveRange.OptimalHeight;
                return DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, inputWidth, inputHeight,
                    in effectiveRange, selection.Preset, out rejection);
            }
            rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.UnsupportedPreset,
                $"mode={(int)selection.Source} kind={kind} supported=Preset,CustomScale");
            return false;
        }

        internal static bool TryVerifyPinnedInput(in DlssResolutionPlan plan, uint outputWidth, uint outputHeight,
            uint resolvedWidth, uint resolvedHeight, out DlssResolutionRejection rejection)
        {
            if (!plan.IsValid)
            {
                rejection = plan.Rejection;
                return false;
            }
            if (resolvedWidth != plan.InputWidth || resolvedHeight != plan.InputHeight)
            {
                rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.InputOutOfRange,
                    $"output={outputWidth}x{outputHeight} input={resolvedWidth}x{resolvedHeight} {DlssResolutionRules.DescribeRange(plan.Range)}");
                return false;
            }
            return DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, resolvedWidth, resolvedHeight,
                in plan.Range, plan.Selection.Preset, out rejection);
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

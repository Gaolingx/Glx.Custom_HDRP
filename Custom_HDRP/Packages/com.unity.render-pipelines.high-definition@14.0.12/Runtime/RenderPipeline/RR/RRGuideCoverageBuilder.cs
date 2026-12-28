using System;
using Glx.DLSSRR.Contracts;
using Class = Glx.DLSSRR.Contracts.DlssRRRenderableClass;

namespace UnityEngine.Rendering.HighDefinition
{
    [Flags]
    internal enum RRProducer : uint
    {
        DepthMotion = 1, Deferred = 2, HitDistance = 4, BeforeTransparency = 8,
        Sss = 16, RtSss = 32, Input = 64, Forward = 128
    }

    internal static class RRGuideCoverageBuilder
    {
        internal const uint ProducerVersion = 1;
        // Projector culling is broader than draw eligibility; even one candidate invalidates coverage.
        internal static bool HasDecalProjectorCandidate(bool decalsEnabled, DecalSystem.CullResult decals)
            => decalsEnabled && decals.numResults > 0;

        // Public CullingResults exposes lights/probes, not a complete renderer/material list.
        // Use the certified superset, never an empty visible set inferred from culling.
        // C0 carries no exact rejected counts: uint.MaxValue denotes unknown, not zero.
        internal static DlssRRGuideCoverageReport Build(IDlssRRRuntimeService service, int cameraId,
            uint frame, bool motionVectors, bool sss, bool rtSss, RRProducer ready, bool customPass = false,
            bool decalProjector = false, LitShaderMode litMode = LitShaderMode.Deferred)
        {
            string reason = "Missing RR service";
            int code = -1;
            if (service == null || !service.TryGetCoverageProfile(cameraId, out var p, out code, out reason))
                return new DlssRRGuideCoverageReport(0, 0, frame, 0, 0, uint.MaxValue, uint.MaxValue,
                    (uint)Required(sss, rtSss, litMode), 0, code == 0 ? -1 : code,
                    string.IsNullOrEmpty(reason) ? "Missing RR content profile" : reason);

            if (p.ProfileId == Glx.DLSSRR.Runtime.DLSSRRRuntimeService.DefaultProfileId)
            {
                bool deferred = litMode == LitShaderMode.Deferred;
                var classes = deferred
                    ? Class.DeferredLit | Class.StackLit | Class.AlphaTest | Class.Transparent | Class.Particle |
                        (sss ? Class.Sss : (Class)0) | (rtSss ? Class.RtSss : (Class)0)
                    : Class.ForwardLit | Class.AlphaTest;
                p = new DlssRRContentProfileSnapshot(p.ProfileId, p.Version, p.ProducerVersion, classes,
                    DlssRRTransparencyPolicy.ColorBeforeTransparency, sss, rtSss, true,
                    stackLitGuideCertified: deferred);
            }
            if (litMode == LitShaderMode.Deferred && p.StackLitGuideCertified &&
                (p.SupportedClasses & Class.StackLit) != 0 && (ready & RRProducer.Deferred) != 0)
                ready |= RRProducer.Forward;
            return Evaluate(p, frame, motionVectors, sss, rtSss, ready, customPass, decalProjector, litMode);
        }

        static RRProducer Required(bool sss, bool rtSss, LitShaderMode litMode) => RRProducer.DepthMotion |
            (litMode == LitShaderMode.Forward ? RRProducer.Forward : RRProducer.Deferred) |
            RRProducer.HitDistance | RRProducer.BeforeTransparency | RRProducer.Input |
            (sss ? (rtSss ? RRProducer.RtSss : RRProducer.Sss) : 0);

        internal static DlssRRGuideCoverageReport Evaluate(in DlssRRContentProfileSnapshot p, uint frame,
            bool motionVectors, bool sss, bool rtSss, RRProducer ready, bool customPass = false,
            bool decalProjector = false, LitShaderMode litMode = LitShaderMode.Deferred)
        {
            var required = Required(sss, rtSss, litMode);
            if (!motionVectors) ready &= ~RRProducer.DepthMotion;
            var classes = p.SupportedClasses | (customPass ? Class.Custom : 0) | (decalProjector ? Class.Decal : 0);
            var supported = litMode == LitShaderMode.Forward
                ? Class.ForwardLit | ((classes & Class.ForwardLit) != 0 ? Class.AlphaTest : 0)
                : Class.DeferredLit | Class.AlphaTest | Class.Sss | Class.RtSss | Class.Transparent | Class.Particle;
            if (litMode == LitShaderMode.Deferred && p.StackLitGuideCertified) supported |= Class.StackLit;
            var unsupported = classes & ~supported;
            if (litMode == LitShaderMode.Deferred && (classes & (Class.ForwardLit | Class.Unlit | Class.StackLit | Class.Custom)) != 0)
                required |= RRProducer.Forward;
            if (p.TransparencyPolicy != DlssRRTransparencyPolicy.ColorBeforeTransparency || (classes & Class.Transparent) == 0)
                unsupported |= classes & (Class.Transparent | Class.Particle);
            if (!sss) unsupported |= classes & Class.Sss;
            if (!rtSss) unsupported |= classes & Class.RtSss;
            string failure = null;
            bool unknown = p.ProfileId == 0 || p.Version == 0 || p.SupportedClasses == 0;
            if (unknown) failure = "Missing RR content identity or classes";
            else if (p.ProducerVersion != ProducerVersion) failure = "RR producer version mismatch";
            else if (unsupported != 0) failure = "Unsupported RR renderable classes: " + unsupported;
            else if (!motionVectors) failure = "Motion vectors disabled";
            else if (!p.SpecularHitDistanceExpected || (sss && !p.SssGuideExpected) ||
                (rtSss && (!sss || !p.RtSssGuideExpected))) failure = "Missing RR guide declaration";
            else if ((ready & required) != required) failure = "Missing RR producers: " + (required & ~ready);
            return new DlssRRGuideCoverageReport(p.ProfileId, p.Version, frame, (ulong)classes, (ulong)unsupported,
                unknown || customPass || decalProjector ? uint.MaxValue : 0, unsupported != 0 || unknown ? uint.MaxValue : 0,
                (uint)required, (uint)ready, failure == null ? 0 : -1, failure ?? string.Empty);
        }
    }
}

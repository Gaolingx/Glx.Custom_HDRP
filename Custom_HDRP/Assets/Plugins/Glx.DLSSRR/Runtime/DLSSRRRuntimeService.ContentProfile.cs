using System.Collections.Generic;
using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    public sealed partial class DLSSRRRuntimeService
    {
        public const ulong DefaultProfileId = ulong.MaxValue;

        sealed class CameraContent
        {
            public bool ContentCertified;
            public readonly Dictionary<ulong, DynamicSlot> Dynamic = new Dictionary<ulong, DynamicSlot>();
        }

        struct DynamicSlot
        {
            public Renderer Renderer;
            public Material Material;
            public int Index, SlotCount, Layer;
            public uint MaterialCrc;
            public DlssRRRenderableClass Classes;
            public bool Ready;
        }

        // Single global content profile pushed from the active HDRP pipeline asset.
        DlssRRContentProfileSnapshot globalProfile;
        bool globalProfileCustom;
        readonly Dictionary<int, CameraContent> content = new Dictionary<int, CameraContent>();
        readonly List<Material> dynamicMaterials = new List<Material>();

        static DlssRRContentProfileSnapshot SyntheticProfile => new DlssRRContentProfileSnapshot(DefaultProfileId, 1, 1,
            DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.StackLit | DlssRRRenderableClass.ForwardLit |
            DlssRRRenderableClass.AlphaTest | DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Particle |
            DlssRRRenderableClass.Sss | DlssRRRenderableClass.RtSss,
            DlssRRTransparencyPolicy.ColorBeforeTransparency, true, true, true, stackLitGuideCertified: true);

        static bool SameProfile(in DlssRRContentProfileSnapshot a, in DlssRRContentProfileSnapshot b) =>
            a.ProfileId == b.ProfileId && a.Version == b.Version && a.ProducerVersion == b.ProducerVersion &&
            a.SupportedClasses == b.SupportedClasses && a.TransparencyPolicy == b.TransparencyPolicy &&
            a.SssGuideExpected == b.SssGuideExpected && a.RtSssGuideExpected == b.RtSssGuideExpected &&
            a.SpecularHitDistanceExpected == b.SpecularHitDistanceExpected &&
            a.StackLitGuideCertified == b.StackLitGuideCertified;

        public void SetPipelineContentProfile(DlssRRContentProfileSnapshot profile, bool custom)
        {
            if (disposed) return;
            if (!custom && !globalProfileCustom) return;
            if (custom && globalProfileCustom && SameProfile(globalProfile, profile)) return;
            globalProfile = profile;
            globalProfileCustom = custom;
            foreach (var entry in content)
            {
                entry.Value.Dynamic.Clear();
                entry.Value.ContentCertified = false;
            }
            ++revision;
            foreach (var state in cameras.Values) Invalidate(state);
        }

        public bool HasCustomContentProfile => globalProfileCustom;

        public DlssRRContentProfileSnapshot PipelineContentProfile => globalProfileCustom ? globalProfile : SyntheticProfile;

        CameraContent Content(int cameraId, bool create)
        {
            if (content.TryGetValue(cameraId, out var existing)) return existing;
            if (!create) return null;
            var created = new CameraContent();
            content[cameraId] = created;
            return created;
        }

        public bool RegisterDynamic(int cameraId, ulong key, Renderer renderer, int slot,
            DlssRRRenderableClass classes, bool guidesReady)
        {
            if (!DeclareDynamic(cameraId, key)) return false;
            var cameraContent = content[cameraId];
            if (!CanTrack(renderer)) return false;
            foreach (var entry in cameraContent.Dynamic)
                if (entry.Key != key && entry.Value.Renderer == renderer && entry.Value.Index == slot) return false;

            renderer.GetSharedMaterials(dynamicMaterials);
            Material material = (uint)slot < (uint)dynamicMaterials.Count ? dynamicMaterials[slot] : null;
            int slotCount = dynamicMaterials.Count;
            dynamicMaterials.Clear();
            if (!material || !material.shader || !material.shader.isSupported) return false;
            cameraContent.Dynamic[key] = new DynamicSlot
            {
                Renderer = renderer, Material = material, Index = slot, SlotCount = slotCount,
                Layer = renderer.gameObject.layer, MaterialCrc = unchecked((uint)material.ComputeCRC()), Classes = classes, Ready = guidesReady
            };
            return true;
        }

        public bool DeclareDynamic(int cameraId, ulong key)
        {
            if (!globalProfileCustom) return false;
            var cameraContent = Content(cameraId, true);
            cameraContent.ContentCertified = false;
            Invalidate(Camera(cameraId));
            if (key == 0) return false;
            cameraContent.Dynamic[key] = default;
            return true;
        }

        static bool CanTrack(Renderer renderer) => renderer && renderer.enabled && renderer.gameObject.activeInHierarchy &&
            !renderer.forceRenderingOff && !renderer.HasPropertyBlock();

        public void RemoveDynamic(int cameraId, ulong key)
        {
            if (!content.TryGetValue(cameraId, out var cameraContent)) return;
            cameraContent.Dynamic.Remove(key);
            cameraContent.ContentCertified = false;
            Invalidate(Camera(cameraId));
        }

        // Owners must still invalidate before untracked mutations; scene notifications arrive after the change.
        public void InvalidateContent(int cameraId)
        {
            if (!content.TryGetValue(cameraId, out var cameraContent)) return;
            cameraContent.Dynamic.Clear();
            cameraContent.ContentCertified = false;
            Invalidate(Camera(cameraId));
        }

        // Explicit owner attestation for all static content and an independently inventoried
        // set of renderer/material keys. Only an explicit empty array certifies static-only content.
        public bool CertifyContent(int cameraId, ulong profileId, uint version, uint producerVersion,
            ulong[] expectedDynamicKeys)
        {
            if (!globalProfileCustom) return false;
            var cameraContent = Content(cameraId, true);
            cameraContent.ContentCertified = false;
            Invalidate(Camera(cameraId));
            var p = globalProfile;
            if (!ValidateGlobalProfile(cameraContent, out _, out _) || profileId != p.ProfileId || version != p.Version ||
                producerVersion != p.ProducerVersion || expectedDynamicKeys == null ||
                expectedDynamicKeys.Length != cameraContent.Dynamic.Count) return false;
            if (expectedDynamicKeys.Length != 0)
            {
                var seen = new HashSet<ulong>();
                var slotCounts = new Dictionary<Renderer, int>();
                foreach (ulong key in expectedDynamicKeys)
                {
                    if (!seen.Add(key) || !cameraContent.Dynamic.TryGetValue(key, out var slot)) return false;
                    slotCounts.TryGetValue(slot.Renderer, out int count);
                    slotCounts[slot.Renderer] = count + 1;
                }
                foreach (var slot in cameraContent.Dynamic.Values)
                    if (slotCounts[slot.Renderer] != slot.SlotCount) return false;
            }
            cameraContent.ContentCertified = true;
            return true;
        }

        public bool TryGetCoverageProfile(int cameraId, out DlssRRContentProfileSnapshot profile, out int failureCode, out string reason)
        {
            profile = default;
            failureCode = 0;
            reason = string.Empty;
            if (!globalProfileCustom)
            {
                profile = SyntheticProfile;
                return true;
            }
            var cameraContent = Content(cameraId, false);
            if (!ValidateGlobalProfile(cameraContent, out reason, out var stackLitGuideCertified))
            {
                if (cameraContent != null && cameraContent.ContentCertified)
                {
                    cameraContent.ContentCertified = false;
                    Invalidate(Camera(cameraId));
                }
                failureCode = (int)RRResult.Unsupported;
                return false;
            }
            if (cameraContent != null) cameraContent.ContentCertified = true;
            var certified = globalProfile;
            profile = stackLitGuideCertified ? new DlssRRContentProfileSnapshot(certified.ProfileId, certified.Version, certified.ProducerVersion,
                certified.SupportedClasses, certified.TransparencyPolicy, certified.SssGuideExpected, certified.RtSssGuideExpected,
                certified.SpecularHitDistanceExpected, stackLitGuideCertified: true) : certified;
            return true;
        }

        static bool SupportsStandardForwardGuide(Material material, bool alphaTest)
        {
            if (material.shader.name != "HDRP/Lit" ||
                material.renderQueue < (int)UnityEngine.Rendering.RenderQueue.Background ||
                material.renderQueue > (int)UnityEngine.Rendering.RenderQueue.GeometryLast ||
                material.GetFloat("_SurfaceType") != 0 || material.GetFloat("_MaterialID") != 1 || material.GetFloat("_DisplacementMode") != 0 ||
                material.GetFloat("_CoatMask") != 0 || material.GetFloat("_DoubleSidedEnable") != 0 ||
                material.IsKeywordEnabled("_MATERIAL_FEATURE_CLEAR_COAT") || material.IsKeywordEnabled("_DOUBLESIDED_ON") ||
                material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") || material.FindPass("RRForwardGuide") < 0 ||
                !material.GetShaderPassEnabled("RRForwardGuide")) return false;

            if (material.GetFloat("_AlphaCutoffEnable") != (alphaTest ? 1f : 0f) || material.IsKeywordEnabled("_ALPHATEST_ON") != alphaTest)
                return false;
            if (!alphaTest) return true;
            float cutoff = material.GetFloat("_AlphaCutoff");
            return cutoff >= 0f && cutoff <= 1f && material.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        }

        static bool SupportsStackLitGuide(Material material)
        {
            const string pass = "RRStackLitGuide";
            if (material.renderQueue < (int)UnityEngine.Rendering.RenderQueue.Background ||
                material.renderQueue > (int)UnityEngine.Rendering.RenderQueue.GeometryLast ||
                material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") || material.IsKeywordEnabled("_ALPHATEST_ON") ||
                (material.HasProperty("_SurfaceType") && material.GetFloat("_SurfaceType") != 0) ||
                material.FindPass("GBuffer") >= 0) return false;
            foreach (var name in new[] { "DepthForwardOnly", "ForwardOnly", pass })
            {
                int index = material.FindPass(name);
                if (index < 0 || !material.GetShaderPassEnabled(name) ||
                    material.shader.FindPassTagValue(index, new UnityEngine.Rendering.ShaderTagId("LightMode")).name != name) return false;
            }
            return true;
        }

        bool ValidateGlobalProfile(CameraContent cameraContent, out string reason, out bool stackLitGuideCertified)
        {
            stackLitGuideCertified = false;
            var p = globalProfile;
            reason = "Invalid RR profile identity";
            if (p.ProfileId == 0 || p.Version == 0 || p.ProducerVersion == 0) return false;
            reason = "Invalid RR class or missing guide declaration";
            const ulong known = ((ulong)DlssRRRenderableClass.Custom << 1) - 1;
            if (p.SupportedClasses == 0 || ((ulong)p.SupportedClasses & ~known) != 0 || !p.SpecularHitDistanceExpected ||
                (p.TransparencyPolicy != DlssRRTransparencyPolicy.ColorBeforeTransparency &&
                 (p.TransparencyPolicy != DlssRRTransparencyPolicy.Unsupported || (p.SupportedClasses & DlssRRRenderableClass.Transparent) != 0)) ||
                ((p.SupportedClasses & DlssRRRenderableClass.Sss) != 0 && !p.SssGuideExpected) ||
                ((p.SupportedClasses & DlssRRRenderableClass.RtSss) != 0 && !p.RtSssGuideExpected)) return false;
            if (cameraContent == null)
            {
                reason = string.Empty;
                return true;
            }
            reason = "Dynamic renderer/material unregistered, unsupported or missing guides";
            foreach (var pair in cameraContent.Dynamic)
            {
                var item = pair.Value;
                if (item.Classes == 0 || (item.Classes & ~p.SupportedClasses) != 0 || !item.Ready) return false;
                if (!CanTrack(item.Renderer) || item.Renderer.gameObject.layer != item.Layer) return false;
                item.Renderer.GetSharedMaterials(dynamicMaterials);
                bool unchanged = dynamicMaterials.Count == item.SlotCount && dynamicMaterials[item.Index] == item.Material;
                dynamicMaterials.Clear();
                if (!unchanged || !item.Material || !item.Material.shader || !item.Material.shader.isSupported ||
                    unchecked((uint)item.Material.ComputeCRC()) != item.MaterialCrc) return false;
                if (item.Material.IsKeywordEnabled("_REFRACTION_PLANE") || item.Material.IsKeywordEnabled("_REFRACTION_SPHERE") ||
                    item.Material.IsKeywordEnabled("_REFRACTION_THIN"))
                {
                    reason = "Dynamic HDRP refraction lacks a supported RR guide contract";
                    return false;
                }
                bool stackLit = item.Material.GetTag("ShaderGraphTargetId", false, string.Empty) == "StackLitSubTarget";
                if (stackLit || (item.Classes & DlssRRRenderableClass.StackLit) != 0)
                {
                    if (!stackLit || item.Classes != DlssRRRenderableClass.StackLit || !SupportsStackLitGuide(item.Material))
                    {
                        reason = "Dynamic StackLit slot lacks a supported opaque ForwardOnly RRStackLitGuide";
                        return false;
                    }
                    stackLitGuideCertified = true;
                }
                bool forward = (item.Classes & DlssRRRenderableClass.ForwardLit) != 0;
                bool alphaTest = (item.Classes & DlssRRRenderableClass.AlphaTest) != 0;
                if ((forward && !SupportsStandardForwardGuide(item.Material, alphaTest)) ||
                    (alphaTest && !forward && (p.SupportedClasses & (DlssRRRenderableClass.ForwardLit | DlssRRRenderableClass.DeferredLit)) == DlssRRRenderableClass.ForwardLit))
                {
                    reason = "Dynamic ForwardLit slot lacks a supported standard opaque Lit RRForwardGuide";
                    return false;
                }
            }
            reason = string.Empty;
            return true;
        }
    }
}

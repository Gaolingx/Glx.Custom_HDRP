using System.Collections.Generic;
using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    [CreateAssetMenu(menuName = "GLX/DLSS RR Content Profile")]
    public sealed class DlssRRContentProfile : ScriptableObject
    {
        public bool certified;
        public ulong profileId;
        public uint version, producerVersion;
        // Unity's enum serializer only supports up to 32 bits; C0 uses ulong.
        [SerializeField] ulong supportedClassMask;
        public DlssRRRenderableClass supportedClasses
        {
            get => (DlssRRRenderableClass)supportedClassMask;
            set => supportedClassMask = (ulong)value;
        }
        public DlssRRTransparencyPolicy transparencyPolicy;
        public bool sssGuideExpected, rtSssGuideExpected, specularHitDistanceExpected;

        internal DlssRRContentProfileSnapshot Snapshot => new DlssRRContentProfileSnapshot(profileId, version,
            producerVersion, supportedClasses, transparencyPolicy, sssGuideExpected, rtSssGuideExpected, specularHitDistanceExpected);
    }

    public sealed partial class DLSSRRRuntimeService
    {
        sealed class Binding
        {
            public DlssRRContentProfile Asset;
            public DlssRRContentProfileSnapshot Profile;
            public bool Certified;
            // Keys identify renderer/material pairs, not just renderers. A declared key
            // without a capability registration is unknown, never an empty visible set.
            public readonly Dictionary<ulong, (DlssRRRenderableClass classes, bool ready)> Dynamic =
                new Dictionary<ulong, (DlssRRRenderableClass, bool)>();
        }

        readonly Dictionary<int, Binding> profiles = new Dictionary<int, Binding>();

        public void BindProfile(int cameraId, DlssRRContentProfile asset)
        {
            if (!asset) { UnbindProfile(cameraId); return; }
            if (!profiles.TryGetValue(cameraId, out var binding)) profiles[cameraId] = binding = new Binding();
            binding.Asset = asset;
            binding.Profile = asset.Snapshot;
            binding.Certified = asset.certified;
            Invalidate(Camera(cameraId));
        }

        public void UnbindProfile(int cameraId)
        {
            if (profiles.Remove(cameraId)) Invalidate(Camera(cameraId));
        }

        public bool RegisterDynamic(int cameraId, ulong key, DlssRRRenderableClass classes, bool guidesReady)
        {
            if (!profiles.TryGetValue(cameraId, out var binding)) return false;
            binding.Dynamic[key] = (classes, guidesReady);
            Invalidate(Camera(cameraId));
            return true;
        }

        public bool DeclareDynamic(int cameraId, ulong key) => RegisterDynamic(cameraId, key, 0, false);

        public void RemoveDynamic(int cameraId, ulong key)
        {
            if (profiles.TryGetValue(cameraId, out var binding) && binding.Dynamic.Remove(key)) Invalidate(Camera(cameraId));
        }

        public bool TryGetCoverageProfile(int cameraId, out DlssRRContentProfileSnapshot profile, out int failureCode, out string reason)
        {
            profile = default;
            failureCode = (int)RRResult.Unsupported;
            reason = "Missing RR content profile";
            if (!profiles.TryGetValue(cameraId, out var binding) || !binding.Asset) return false;
            var p = binding.Asset.Snapshot;
            var old = binding.Profile;
            reason = "Uncertified or changed RR profile; rebind after certification";
            if (!binding.Certified || !binding.Asset.certified || p.ProfileId == 0 || p.Version == 0 || p.ProducerVersion == 0 ||
                p.ProfileId != old.ProfileId || p.Version != old.Version || p.ProducerVersion != old.ProducerVersion ||
                p.SupportedClasses != old.SupportedClasses || p.TransparencyPolicy != old.TransparencyPolicy ||
                p.SssGuideExpected != old.SssGuideExpected || p.RtSssGuideExpected != old.RtSssGuideExpected ||
                p.SpecularHitDistanceExpected != old.SpecularHitDistanceExpected) return false;
            reason = "Invalid RR class or missing guide declaration";
            const ulong known = ((ulong)DlssRRRenderableClass.Custom << 1) - 1;
            if (p.SupportedClasses == 0 || ((ulong)p.SupportedClasses & ~known) != 0 || !p.SpecularHitDistanceExpected ||
                (p.TransparencyPolicy != DlssRRTransparencyPolicy.ColorBeforeTransparency &&
                 (p.TransparencyPolicy != DlssRRTransparencyPolicy.Unsupported || (p.SupportedClasses & DlssRRRenderableClass.Transparent) != 0)) ||
                ((p.SupportedClasses & DlssRRRenderableClass.Sss) != 0 && !p.SssGuideExpected) ||
                ((p.SupportedClasses & DlssRRRenderableClass.RtSss) != 0 && !p.RtSssGuideExpected)) return false;
            reason = "Dynamic renderer/material unregistered, unsupported or missing guides";
            foreach (var item in binding.Dynamic.Values)
                if (item.classes == 0 || (item.classes & ~p.SupportedClasses) != 0 || !item.ready) return false;
            profile = p;
            failureCode = 0;
            reason = string.Empty;
            return true;
        }
    }
}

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
            public DlssRRCameraBinding Source;
            public bool Certified, ContentCertified;
            // Keys identify renderer/material pairs, not just renderers. A declared key
            // without a capability registration is unknown, never an empty visible set.
            public readonly Dictionary<ulong, (DlssRRRenderableClass classes, bool ready)> Dynamic =
                new Dictionary<ulong, (DlssRRRenderableClass, bool)>();
        }

        readonly Dictionary<int, Binding> profiles = new Dictionary<int, Binding>();

        public void BindProfile(int cameraId, DlssRRContentProfile asset) => BindProfile(cameraId, asset, null);

        internal void BindProfile(int cameraId, DlssRRContentProfile asset, DlssRRCameraBinding source)
        {
            if (disposed || cameraId == 0) return;
            if (!asset) { UnbindProfile(cameraId); return; }
            // A new binding never inherits registrations or proof from an earlier camera/profile epoch.
            profiles[cameraId] = new Binding
            {
                Source = source, Asset = asset, Profile = asset.Snapshot, Certified = asset.certified
            };
            Invalidate(Camera(cameraId));
        }

        internal void UnbindProfile(int cameraId, DlssRRCameraBinding source)
        {
            if (profiles.TryGetValue(cameraId, out var binding) && ReferenceEquals(binding.Source, source))
                UnbindProfile(cameraId);
        }

        public void UnbindProfile(int cameraId)
        {
            if (profiles.Remove(cameraId)) Invalidate(Camera(cameraId));
        }

        public bool RegisterDynamic(int cameraId, ulong key, DlssRRRenderableClass classes, bool guidesReady)
        {
            if (!profiles.TryGetValue(cameraId, out var binding)) return false;
            binding.ContentCertified = false;
            Invalidate(Camera(cameraId));
            if (key == 0) return false;
            binding.Dynamic[key] = (classes, guidesReady);
            return true;
        }

        public bool DeclareDynamic(int cameraId, ulong key) => RegisterDynamic(cameraId, key, 0, false);

        public void RemoveDynamic(int cameraId, ulong key)
        {
            if (!profiles.TryGetValue(cameraId, out var binding)) return;
            binding.Dynamic.Remove(key);
            binding.ContentCertified = false;
            Invalidate(Camera(cameraId));
        }

        // The project owner must call this BEFORE an untracked scene/material change.
        // No renderer enumeration or scene completeness inference is available here.
        public void InvalidateContent(int cameraId)
        {
            if (!profiles.TryGetValue(cameraId, out var binding)) return;
            binding.Dynamic.Clear();
            binding.ContentCertified = false;
            Invalidate(Camera(cameraId));
        }

        // Explicit owner attestation for all static content and an independently inventoried
        // set of renderer/material keys. Only an explicit empty array certifies static-only content.
        public bool CertifyContent(int cameraId, ulong profileId, uint version, uint producerVersion,
            ulong[] expectedDynamicKeys)
        {
            if (!profiles.TryGetValue(cameraId, out var binding)) return false;
            binding.ContentCertified = false;
            Invalidate(Camera(cameraId));
            var p = binding.Profile;
            if (!ValidateBinding(binding, out _) || profileId != p.ProfileId || version != p.Version ||
                producerVersion != p.ProducerVersion || expectedDynamicKeys == null ||
                expectedDynamicKeys.Length != binding.Dynamic.Count) return false;
            if (expectedDynamicKeys.Length != 0)
            {
                var seen = new HashSet<ulong>();
                foreach (ulong key in expectedDynamicKeys)
                    if (!seen.Add(key) || !binding.Dynamic.ContainsKey(key)) return false;
            }
            binding.ContentCertified = true;
            return true;
        }

        public bool TryGetCoverageProfile(int cameraId, out DlssRRContentProfileSnapshot profile, out int failureCode, out string reason)
        {
            profile = default;
            failureCode = (int)RRResult.Unsupported;
            reason = "Missing RR content profile";
            if (!profiles.TryGetValue(cameraId, out var binding)) return false;
            if (!ValidateBinding(binding, out reason))
            {
                if (binding.ContentCertified) InvalidateContent(cameraId);
                return false;
            }
            reason = "RR camera content inventory missing or stale; owner certification required";
            if (!binding.ContentCertified) return false;
            profile = binding.Profile;
            failureCode = 0;
            reason = string.Empty;
            return true;
        }

        static bool ValidateBinding(Binding binding, out string reason)
        {
            reason = "Missing or changed RR camera binding";
            var source = binding.Source;
            if (!binding.Asset || (!ReferenceEquals(source, null) &&
                (!source || !source.isActiveAndEnabled || source.profile != binding.Asset)))
            {
                binding.Certified = false;
                return false;
            }
            var p = binding.Asset.Snapshot;
            var old = binding.Profile;
            reason = "Uncertified or changed RR profile; rebind after certification";
            if (!binding.Certified || !binding.Asset.certified || p.ProfileId == 0 || p.Version == 0 || p.ProducerVersion == 0 ||
                p.ProfileId != old.ProfileId || p.Version != old.Version || p.ProducerVersion != old.ProducerVersion ||
                p.SupportedClasses != old.SupportedClasses || p.TransparencyPolicy != old.TransparencyPolicy ||
                p.SssGuideExpected != old.SssGuideExpected || p.RtSssGuideExpected != old.RtSssGuideExpected ||
                p.SpecularHitDistanceExpected != old.SpecularHitDistanceExpected)
            {
                binding.Certified = false;
                return false;
            }
            reason = "Invalid RR class or missing guide declaration";
            const ulong known = ((ulong)DlssRRRenderableClass.Custom << 1) - 1;
            if (p.SupportedClasses == 0 || ((ulong)p.SupportedClasses & ~known) != 0 || !p.SpecularHitDistanceExpected ||
                (p.TransparencyPolicy != DlssRRTransparencyPolicy.ColorBeforeTransparency &&
                 (p.TransparencyPolicy != DlssRRTransparencyPolicy.Unsupported || (p.SupportedClasses & DlssRRRenderableClass.Transparent) != 0)) ||
                ((p.SupportedClasses & DlssRRRenderableClass.Sss) != 0 && !p.SssGuideExpected) ||
                ((p.SupportedClasses & DlssRRRenderableClass.RtSss) != 0 && !p.RtSssGuideExpected)) return false;
            reason = "Dynamic renderer/material unregistered, unsupported or missing guides";
            foreach (var pair in binding.Dynamic)
            {
                var item = pair.Value;
                if (item.classes == 0 || (item.classes & ~p.SupportedClasses) != 0 || !item.ready) return false;
            }
            reason = string.Empty;
            return true;
        }
    }
}

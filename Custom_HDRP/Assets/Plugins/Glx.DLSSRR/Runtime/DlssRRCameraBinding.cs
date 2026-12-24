using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    [RequireComponent(typeof(Camera)), DisallowMultipleComponent]
    public sealed class DlssRRCameraBinding : MonoBehaviour
    {
        public DlssRRContentProfile profile;
        DLSSRRRuntimeService owner;
        int cameraId;

        void OnEnable() => Rebind();

        public void Rebind()
        {
            OnDisable();
            if (!isActiveAndEnabled) return;
            cameraId = GetComponent<Camera>().GetInstanceID();
            owner = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            owner?.BindProfile(cameraId, profile, this);
        }

        // Explicit owner entry. Binding or enabling content never certifies it on its own.
        public bool CertifyContent(ulong[] expectedDynamicKeys)
        {
            if (!isActiveAndEnabled || !profile) return false;
            if (owner == null || !ReferenceEquals(owner, DlssRRServiceRegistry.Service as DLSSRRRuntimeService))
                Rebind();
            return owner != null && cameraId != 0 && owner.CertifyContent(cameraId, profile.profileId,
                profile.version, profile.producerVersion, expectedDynamicKeys);
        }

        // Explicit owner entry to revoke content inventory and certification before mutations.
        public void InvalidateContent()
        {
            if (!isActiveAndEnabled) return;
            if (owner == null || !ReferenceEquals(owner, DlssRRServiceRegistry.Service as DLSSRRRuntimeService))
                Rebind();
            if (owner != null && cameraId != 0) owner.InvalidateContent(cameraId);
        }

        void OnDisable()
        {
            owner?.UnbindProfile(cameraId, this);
            owner = null;
        }
    }
}

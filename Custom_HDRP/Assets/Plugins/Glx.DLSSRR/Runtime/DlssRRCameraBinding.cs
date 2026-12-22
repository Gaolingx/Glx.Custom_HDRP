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

        void OnDisable()
        {
            owner?.UnbindProfile(cameraId, this);
            owner = null;
        }
    }
}

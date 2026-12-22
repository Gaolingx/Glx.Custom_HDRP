using System;
using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    [Flags]
    public enum DlssRRResetReason
    {
        None = 0, FirstFrame = 1, Mode = 2, Resize = 4, Display = 8, CameraCut = 16,
        HistoryInvalid = 32, Preset = 64, Quality = 128, GuideFormat = 256,
        Resources = 512, DeviceOrSession = 1024, Explicit = 2048, FieldOfView = 4096
    }

    public struct DlssRRResetInputs
    {
        public DlssRRActiveMode Mode;
        public DlssRRQualityMode Quality;
        public DlssRRPreset Preset;
        public uint InputWidth, InputHeight, OutputWidth, OutputHeight;
        public uint DisplayMode, GuideFormatRevision;
        public ulong ResourceGeneration, DeviceSessionGeneration;
        public bool PackedNormalRoughness;
        public float FieldOfView;
    }

    // One coordinator per camera lifetime. Collect before consuming; late requests remain pending.
    // Only signals history work. The HDRP owner handles classic history on RR exit.
    public sealed class DlssRRResetCoordinator
    {
        DlssRRResetInputs previous;
        DlssRRResetReason pending;
        bool observed, consumed;
        uint lastFrame;

        public void Request(DlssRRResetReason reason = DlssRRResetReason.Explicit) => pending |= reason;

        public void Observe(in DlssRRResetInputs current)
        {
            const DlssRRActiveMode rr = DlssRRActiveMode.RayReconstruction;
            if (observed && previous.Mode != current.Mode && (previous.Mode == rr || current.Mode == rr))
                Request(DlssRRResetReason.Mode);
            if (current.Mode == rr)
            {
                if (!observed) Request(DlssRRResetReason.FirstFrame);
                else if (previous.Mode == rr)
                {
                    if (previous.InputWidth != current.InputWidth || previous.InputHeight != current.InputHeight ||
                        previous.OutputWidth != current.OutputWidth || previous.OutputHeight != current.OutputHeight)
                        Request(DlssRRResetReason.Resize);
                    if (previous.DisplayMode != current.DisplayMode) Request(DlssRRResetReason.Display);
                    if (previous.FieldOfView != current.FieldOfView) Request(DlssRRResetReason.FieldOfView);
                    if (previous.Preset != current.Preset) Request(DlssRRResetReason.Preset);
                    if (previous.Quality != current.Quality) Request(DlssRRResetReason.Quality);
                    if (previous.PackedNormalRoughness != current.PackedNormalRoughness ||
                        previous.GuideFormatRevision != current.GuideFormatRevision) Request(DlssRRResetReason.GuideFormat);
                    if (previous.ResourceGeneration != current.ResourceGeneration) Request(DlssRRResetReason.Resources);
                    if (previous.DeviceSessionGeneration != current.DeviceSessionGeneration) Request(DlssRRResetReason.DeviceOrSession);
                }
            }
            observed = true;
            previous = current;
        }

        public DlssRRResetReason Consume(uint frameIndex)
        {
            if (consumed && lastFrame == frameIndex) return DlssRRResetReason.None;
            var result = pending;
            pending = DlssRRResetReason.None;
            consumed = true;
            lastFrame = frameIndex;
            return result;
        }
    }

    public enum DlssRRViewFallback { None, NotGame, Secondary, UnsupportedCamera, XR, PathTracing, ViewportBusy }

    // Shared by all cameras of one pipeline. IDs are signed Camera.GetInstanceID() values.
    // Bookkeeping only: neither creates nor releases native resources.
    public sealed class DlssRRViewPolicy
    {
        int owner;
        uint handle;

        public DlssRRViewFallback Check(int cameraId, int mainCameraId, CameraType type,
            bool cameraSupported, bool xr, bool pathTracing)
        {
            if (type != CameraType.Game) return DlssRRViewFallback.NotGame;
            if (cameraId == 0 || cameraId != mainCameraId) return DlssRRViewFallback.Secondary;
            if (!cameraSupported) return DlssRRViewFallback.UnsupportedCamera;
            if (xr) return DlssRRViewFallback.XR;
            if (pathTracing) return DlssRRViewFallback.PathTracing;
            return handle != 0 && owner != cameraId ? DlssRRViewFallback.ViewportBusy : DlssRRViewFallback.None;
        }

        public bool TryMap(int cameraId, int mainCameraId, CameraType type, bool cameraSupported,
            bool xr, bool pathTracing, uint viewportHandle)
        {
            if (viewportHandle == 0 || (handle != 0 && handle != viewportHandle) ||
                Check(cameraId, mainCameraId, type, cameraSupported, xr, pathTracing) != DlssRRViewFallback.None) return false;
            owner = cameraId;
            handle = viewportHandle;
            return true;
        }

        // Ownership lookup for cleanup, not permission to render. Check eligibility every frame.
        public bool TryGetHandle(int cameraId, out uint viewportHandle)
        {
            viewportHandle = cameraId == owner ? handle : 0;
            return viewportHandle != 0;
        }

        public bool Unmap(int cameraId, uint viewportHandle)
        {
            if (handle == 0 || owner != cameraId || handle != viewportHandle) return false;
            owner = 0;
            handle = 0;
            return true;
        }
    }
}

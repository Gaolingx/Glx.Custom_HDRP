using System;
using Glx.DLSSRR.Contracts;
using UnityEngine.Experimental.Rendering;
using Slot = Glx.DLSSRR.Contracts.DlssRRResourceSemantic;

namespace UnityEngine.Rendering.HighDefinition
{
    // C-RT-01..10. W1 describes resolved inputs; no copies or producer readiness implied.
    internal readonly struct RRInputCapture
    {
        internal readonly Vector2Int input, output;
        internal readonly GraphicsFormat color;
        internal readonly bool sss;
        internal const bool DepthInverted = true, DepthJittered = true, MotionVectorsJittered = false;
        internal static Vector2 MotionVectorScale => Vector2.one;

        // Current-minus-previous UV delta, already Y corrected. Only remove forceNoMotion.
        internal static Vector2 DecodeMotion(Vector2 stored) => stored.x > 1f ? Vector2.zero : stored;

        internal RRInputCapture(Vector2Int input, Vector2Int output, GraphicsFormat color, bool sss)
        {
            this.input = input;
            this.output = output;
            this.color = color;
            this.sss = sss;
        }

        internal bool valid => input.x > 0 && input.y > 0 && output.x > 0 && output.y > 0 &&
            (color == GraphicsFormat.B10G11R11_UFloatPack32 || color == GraphicsFormat.R16G16B16A16_SFloat);

        internal bool Matches(in RRInputCapture other) => input == other.input && output == other.output &&
            color == other.color && sss == other.sss;

        internal bool Includes(Slot slot) => slot >= Slot.InputColor && slot <= Slot.FallbackColor &&
            (slot != Slot.SubsurfaceScattering || sss);

        internal Vector2Int Size(Slot slot) => slot == Slot.OutputColor || slot == Slot.FallbackColor ? output : input;

        internal GraphicsFormat Format(Slot slot)
        {
            switch (slot)
            {
                case Slot.InputColor:
                case Slot.OutputColor:
                case Slot.FallbackColor:
                case Slot.ColorBeforeTransparency: return color;
                case Slot.Depth: return GraphicsFormat.D32_SFloat;
                case Slot.MotionVectors: return GraphicsFormat.R16G16_SFloat;
                case Slot.Albedo:
                case Slot.SpecularAlbedo:
                case Slot.NormalRoughness: return GraphicsFormat.R16G16B16A16_SFloat;
                case Slot.SpecularHitDistance: return GraphicsFormat.R32_SFloat;
                case Slot.SubsurfaceScattering: return GraphicsFormat.R16_SFloat;
                default: throw new ArgumentOutOfRangeException(nameof(slot));
            }
        }

        internal static uint Dxgi(GraphicsFormat format)
        {
            switch (format)
            {
                case GraphicsFormat.B10G11R11_UFloatPack32: return 26;
                case GraphicsFormat.R16G16B16A16_SFloat: return 10;
                case GraphicsFormat.D32_SFloat: return 40;
                case GraphicsFormat.R32_SFloat: return 41;
                case GraphicsFormat.R16G16_SFloat: return 34;
                case GraphicsFormat.R16_SFloat: return 54;
                default: throw new ArgumentOutOfRangeException(nameof(format));
            }
        }

        internal static Color ClearValue(Slot slot)
        {
            switch (slot)
            {
                case Slot.Albedo: return new Color(.5f, .5f, .5f, 1f);
                case Slot.SpecularAlbedo: return Color.black;
                case Slot.SpecularHitDistance: return new Color(float.MaxValue, 0, 0, 0);
                default: return Color.clear; // Includes reversed-Z far depth.
            }
        }

        internal DlssRRResourceDesc Describe(Slot slot, IntPtr pointer, ulong generation, int state)
        {
            if (!valid || !Includes(slot) || generation == 0 || state < 0)
                throw new ArgumentException("Invalid RR resource description");
            var size = Size(slot);
            return new DlssRRResourceDesc(pointer, generation, (uint)size.x, (uint)size.y, Dxgi(Format(slot)),
                slot, state, DlssRRResourceLifetime.ValidUntilPresent, false);
        }

        // Null pointers deliberately prevent mock metadata from passing native preflight.
        internal bool TryMock(Slot slot, bool motionVectorsEnabled, out DlssRRResourceDesc desc)
        {
            desc = default;
            if (!valid || !motionVectorsEnabled || !Includes(slot))
                return false;
            // Example states only: UAV, COPY_SOURCE and NON_PIXEL_SHADER_RESOURCE.
            int state = slot == Slot.OutputColor ? 0x8 : slot == Slot.FallbackColor ? 0x800 : 0x40;
            desc = Describe(slot, IntPtr.Zero, 1, state);
            return true;
        }
    }
}

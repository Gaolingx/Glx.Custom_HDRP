using System;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using Slot = Glx.DLSSRR.Contracts.DlssRRResourceSemantic;

namespace UnityEngine.Rendering.HighDefinition
{
    public partial class HDRenderPipeline
    {
        RRGuideCapture m_RRGuideCapture;
    }

    // One recording only. The caller owns the lease and material through GPU completion and
    // present. This diagnostic tap never changes the camera route or requests native work.
    internal sealed class RRGuideCapture
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal static Func<HDCamera, GraphicsFormat, RRGuideCapture> Request;
#endif
        readonly RRGuideResources m_Resources;
        readonly ulong m_Lease;
        readonly Material m_Material;
        readonly Action<Slot, AsyncGPUReadbackRequest> m_Readback;
        RRGuideResourceHandles m_Targets;
        Vector2Int m_Size;
        bool m_Used;
        internal RRProducer scheduled { get; private set; }
        internal GraphicsFormat sourceDepthFormat { get; private set; }
        internal GraphicsFormat sourceMotionFormat { get; private set; }

        internal RRGuideCapture(RRGuideResources resources, ulong lease, Material material,
            Action<Slot, AsyncGPUReadbackRequest> readback = null)
        {
            m_Resources = resources;
            m_Lease = lease;
            m_Material = material;
            m_Readback = readback;
        }

        internal static RRGuideCapture Begin(RenderGraph graph, HDCamera camera, GraphicsFormat format)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Request == null || camera.msaaEnabled || camera.viewCount != 1 || camera.xr.enabled ||
                !SystemInfo.usesReversedZBuffer || !camera.frameSettings.IsEnabled(FrameSettingsField.MotionVectors)) return null;
            var c = Request(camera, format);
            if (c == null || c.m_Used || !c.m_Material || !c.m_Material.shader.isSupported ||
                c.m_Material.shader.name != "Hidden/HDRP/RRGuideCapture" || c.m_Material.passCount != 5 ||
                (c.m_Readback != null && !SystemInfo.supportsAsyncGPUReadback)) return null;
            var layout = c.m_Resources.Layout(c.m_Lease);
            if (layout.input != new Vector2Int(camera.actualWidth, camera.actualHeight) || layout.color != format ||
                layout.sss != camera.frameSettings.IsEnabled(FrameSettingsField.SubsurfaceScattering)) return null;
            c.m_Used = true;
            c.m_Size = layout.input;
            c.m_Targets = c.m_Resources.Import(graph, c.m_Lease);
            return c;
#else
            return null;
#endif
        }

        enum Pass { Snapshot, DepthMotion, Difference, DistanceGuide, ReadDepth }
        sealed class Data
        {
            internal RRGuideCapture owner;
            internal TextureHandle src, aux, target;
            internal Pass pass;
            internal Slot slot;
        }

        TextureHandle Temporary(RenderGraph graph, GraphicsFormat format, string name) =>
            graph.CreateTexture(new TextureDesc(m_Size.x, m_Size.y) { colorFormat = format, name = name });

        internal TextureHandle BeforeSss(RenderGraph graph, TextureHandle color)
        {
            var before = Temporary(graph, m_Resources.Layout(m_Lease).color, "RR Before SSS");
            Draw(graph, Pass.Snapshot, color, default, before, default);
            return before;
        }

        internal void AfterSss(RenderGraph graph, TextureHandle color, TextureHandle before, bool rayTraced)
        {
            Draw(graph, Pass.Difference, color, before, m_Targets.sss, Slot.SubsurfaceScattering);
            scheduled |= rayTraced ? RRProducer.RtSss : RRProducer.Sss;
        }

        internal void BeforeTransparency(RenderGraph graph, TextureHandle color)
        {
            Draw(graph, Pass.Snapshot, color, default, m_Targets.beforeTransparency, Slot.ColorBeforeTransparency);
            scheduled |= RRProducer.BeforeTransparency;
        }

        internal void DepthMotion(RenderGraph graph, TextureHandle depth, TextureHandle motion)
        {
            if (!depth.IsValid() || !motion.IsValid()) return;
            Draw(graph, Pass.DepthMotion, depth, motion, m_Targets.motion, Slot.MotionVectors);
            if (m_Readback != null)
                Draw(graph, Pass.ReadDepth, m_Targets.depth, default,
                    Temporary(graph, GraphicsFormat.R32_SFloat, "RR D32 readback"), Slot.Depth);
            scheduled |= RRProducer.DepthMotion;
        }

        internal void Distance(RenderGraph graph, TextureHandle distance, TextureHandle direction)
        {
            Draw(graph, Pass.DistanceGuide, distance, direction, m_Targets.hitDistance, Slot.SpecularHitDistance);
            scheduled |= RRProducer.HitDistance;
        }

        void Draw(RenderGraph graph, Pass pass, TextureHandle source, TextureHandle aux, TextureHandle target, Slot slot)
        {
            using (var builder = graph.AddRenderPass<Data>("RR " + pass + " " + slot, out var data))
            {
                data.owner = this;
                data.pass = pass;
                data.slot = slot;
                data.src = builder.ReadTexture(source);
                data.aux = aux.IsValid() ? builder.ReadTexture(aux) : default;
                data.target = builder.UseColorBuffer(target, 0);
                if (pass == Pass.DepthMotion) builder.UseDepthBuffer(m_Targets.depth, DepthAccess.Write);
                if (pass == Pass.ReadDepth) builder.AllowPassCulling(false);
                builder.SetRenderFunc((Data d, RenderGraphContext ctx) => d.owner.Execute(d, ctx));
            }
        }

        void Execute(Data d, RenderGraphContext ctx)
        {
            var props = ctx.renderGraphPool.GetTempMaterialPropertyBlock();
            props.SetTexture(d.pass == Pass.ReadDepth ? "_RRFixed" : "_RRSource", (Texture)d.src);
            if (d.aux.IsValid()) props.SetTexture(d.pass == Pass.Difference ? "_RRFixed" : "_RRAux", (Texture)d.aux);
            if (d.pass == Pass.DepthMotion)
            {
                sourceDepthFormat = ((RenderTexture)d.src).depthStencilFormat;
                sourceMotionFormat = ((RenderTexture)d.aux).graphicsFormat;
            }
            ctx.cmd.SetViewport(new Rect(0, 0, m_Size.x, m_Size.y));
            ctx.cmd.DrawProcedural(Matrix4x4.identity, m_Material, (int)d.pass, MeshTopology.Triangles, 3, 1, props);
            // Copy slot by value: RenderGraph recycles pass data before the callback fires.
            var slot = d.slot;
            if (m_Readback != null && slot != 0)
                ctx.cmd.RequestAsyncReadback((Texture)d.target, 0, result => m_Readback(slot, result));
        }
    }
}

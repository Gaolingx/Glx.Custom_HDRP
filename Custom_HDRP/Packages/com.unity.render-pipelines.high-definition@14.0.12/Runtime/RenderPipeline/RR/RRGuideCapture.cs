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
        internal Action<RenderGraph, RRGuideCapture> preview;

        sealed class PreviewData
        {
            internal TextureHandle source, output;
            internal Material material;
            internal RRGuideDebug.Channel channel;
            internal Vector4 jitter;
            internal Action<AsyncGPUReadbackRequest> callback;
        }

        internal bool Preview(RenderGraph graph, RRGuideDebug.Channel channel, Vector4 jitter, Action<AsyncGPUReadbackRequest> callback)
        {
            TextureHandle src;
            RRProducer required;
            switch (channel)
            {
                case RRGuideDebug.Channel.Diffuse: src = m_Targets.albedo; required = RRProducer.Deferred | RRProducer.Forward; break;
                case RRGuideDebug.Channel.Specular: src = m_Targets.specular; required = RRProducer.Deferred | RRProducer.Forward; break;
                case RRGuideDebug.Channel.Normal:
                case RRGuideDebug.Channel.Roughness: src = m_Targets.normalRoughness; required = RRProducer.Deferred | RRProducer.Forward; break;
                case RRGuideDebug.Channel.Distance: src = m_Targets.hitDistance; required = RRProducer.HitDistance; break;
                case RRGuideDebug.Channel.BeforeTransparency: src = m_Targets.beforeTransparency; required = RRProducer.BeforeTransparency; break;
                case RRGuideDebug.Channel.Scattering: src = m_Targets.sss; required = RRProducer.Sss | RRProducer.RtSss; break;
                case RRGuideDebug.Channel.Motion: src = m_Targets.motion; required = RRProducer.DepthMotion; break;
                case RRGuideDebug.Channel.Depth:
                case RRGuideDebug.Channel.Jitter: src = m_Targets.depth; required = RRProducer.DepthMotion; break;
                default: return false;
            }
            if ((scheduled & required) == 0 || !src.IsValid()) return false;
            using (var builder = graph.AddRenderPass<PreviewData>("RR Preview " + channel, out var data))
            {
                data.source = builder.ReadTexture(src);
                data.output = builder.UseColorBuffer(Temporary(graph, GraphicsFormat.R8G8B8A8_UNorm, "RR Preview"), 0);
                data.material = m_Material;
                data.channel = channel;
                data.jitter = jitter;
                data.callback = callback;
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((PreviewData d, RenderGraphContext ctx) =>
                {
                    var props = ctx.renderGraphPool.GetTempMaterialPropertyBlock();
                    props.SetTexture("_RRFixed", (Texture)d.source);
                    props.SetInt("_RRChannel", (int)d.channel);
                    props.SetVector("_RRJitter", d.jitter);
                    var target = (Texture)d.output;
                    ctx.cmd.SetViewport(new Rect(0, 0, target.width, target.height));
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, 7, MeshTopology.Triangles, 3, 1, props);
                    ctx.cmd.RequestAsyncReadback(target, 0, d.callback);
                });
            }
            return true;
        }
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

        readonly RRGuideUnpackPass m_Unpack;
        readonly Action<Slot, AsyncGPUReadbackRequest> m_Coverage;

        class SurfaceData
        {
            internal RRGuideCapture owner;
            internal TextureHandle coverage, albedo, specular, normal;
        }

        sealed class DeferredData : SurfaceData
        {
            internal Matrix4x4 view;
            internal TextureHandle depth, g0, g1, g2;
#if UNITY_EDITOR
            internal TextureHandle stencil;
#endif
        }

#if UNITY_EDITOR
        internal Action<AsyncGPUReadbackRequest> opaqueStencil;
        internal Action<AsyncGPUReadbackRequest> compositedColor;
        internal Action<AsyncGPUReadbackRequest> resolvedMotion;

        internal void ReadCompositedColor(RenderGraph graph, TextureHandle color)
        {
            if (compositedColor == null) return;
            using (var builder = graph.AddRenderPass<PreviewData>("RR diagnostic composited color", out var data))
            {
                data.source = builder.ReadTexture(color);
                data.output = builder.UseColorBuffer(Temporary(graph, m_Resources.Layout(m_Lease).color, "RR diagnostic color"), 0);
                data.material = m_Material;
                data.callback = compositedColor;
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((PreviewData d, RenderGraphContext ctx) =>
                {
                    var props = ctx.renderGraphPool.GetTempMaterialPropertyBlock();
                    props.SetTexture("_RRSource", (Texture)d.source);
                    var output = (Texture)d.output;
                    ctx.cmd.SetViewport(new Rect(0, 0, output.width, output.height));
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, (int)Pass.Snapshot, MeshTopology.Triangles, 3, 1, props);
                    ctx.cmd.RequestAsyncReadback(output, 0, d.callback);
                });
            }
        }
#endif

        internal void Deferred(RenderGraph graph, Matrix4x4 view, TextureHandle depth, TextureHandle[] mrt)
        {
            if (m_Unpack == null) return;
            using (var builder = graph.AddRenderPass<DeferredData>("RR Deferred Guides", out var data))
            {
                data.owner = this;
                data.view = view;
                data.depth = builder.ReadTexture(depth);
                data.g0 = builder.ReadTexture(mrt[0]);
                data.g1 = builder.ReadTexture(mrt[1]);
                data.g2 = builder.ReadTexture(mrt[2]);
                m_DeferredCoverage = graph.CreateTexture(new TextureDesc(m_Size.x, m_Size.y)
                {
                    name = "RR Deferred Coverage", colorFormat = GraphicsFormat.R32_UInt, enableRandomWrite = true
                });
                data.coverage = builder.WriteTexture(m_DeferredCoverage);
                data.albedo = builder.WriteTexture(m_Targets.albedo);
                data.specular = builder.WriteTexture(m_Targets.specular);
                data.normal = builder.WriteTexture(m_Targets.normalRoughness);
                builder.SetRenderFunc((DeferredData d, RenderGraphContext ctx) => d.owner.ExecuteDeferred(d, ctx.cmd));
            }
            scheduled |= RRProducer.Deferred;
        }

        void ExecuteDeferred(DeferredData d, CommandBuffer cmd)
        {
            m_Unpack.RecordDeferred(cmd, m_Size, d.view, d.g0, d.g1, d.g2, d.depth, d.coverage, d.albedo, d.specular, d.normal);
        }

        TextureHandle m_DeferredCoverage;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal void ResolveDeferred(RenderGraph graph, TextureHandle depth)
        {
            if (!m_DeferredCoverage.IsValid()) return;
            // ForwardOnly can replace a GBuffer surface after the initial stencil read.
            using (var builder = graph.AddRenderPass<DeferredData>("RR Resolve Deferred Visibility", out var data))
            {
                data.owner = this;
                data.depth = builder.ReadTexture(depth);
                data.coverage = builder.ReadWriteTexture(m_DeferredCoverage);
                data.albedo = builder.ReadWriteTexture(m_Targets.albedo);
                data.specular = builder.ReadWriteTexture(m_Targets.specular);
                data.normal = builder.ReadWriteTexture(m_Targets.normalRoughness);
#if UNITY_EDITOR
                if (opaqueStencil != null)
                    data.stencil = builder.CreateTransientTexture(new TextureDesc(m_Size.x, m_Size.y)
                    {
                        name = "RR Final Opaque Stencil", colorFormat = GraphicsFormat.R32_UInt, enableRandomWrite = true
                    });
#endif
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((DeferredData d, RenderGraphContext ctx) =>
                {
                    d.owner.m_Unpack.ResolveDeferred(ctx.cmd, d.owner.m_Size, d.depth, d.coverage, d.albedo, d.specular, d.normal);
#if UNITY_EDITOR
                    if (d.owner.opaqueStencil != null)
                    {
                        d.owner.m_Unpack.CaptureOpaqueStencil(ctx.cmd, d.owner.m_Size, d.depth, d.stencil);
                        ctx.cmd.RequestAsyncReadback((Texture)d.stencil, 0, d.owner.opaqueStencil);
                    }
#endif
                    if (!d.owner.stackLitGuide) d.owner.ReadSurface(d, ctx.cmd);
                });
            }
        }

        internal bool stackLitGuide;

        sealed class ForwardData : SurfaceData
        {
            internal RendererListHandle list;
        }

        sealed class ForwardResolveData : SurfaceData
        {
            internal TextureHandle sourceAlbedo, sourceSpecular, sourceNormal, sourceCoverage;
            internal bool mergeDeferred;
        }

        internal void Forward(RenderGraph graph, TextureHandle depth, RendererUtils.RendererListDesc list, bool mergeDeferred = false)
        {
            if (m_Unpack == null || (mergeDeferred && !m_DeferredCoverage.IsValid())) return;
            ForwardData data;
            using (var builder = graph.AddRenderPass<ForwardData>(mergeDeferred ? "RR StackLit Guides" : "RR Forward Lit Guides", out data))
            {
                data.owner = this;
                data.list = builder.UseRendererList(graph.CreateRendererList(list));
                builder.UseDepthBuffer(depth, DepthAccess.Read);
                data.albedo = builder.UseColorBuffer(Stage(GraphicsFormat.R16G16B16A16_SFloat, "Albedo"), 0);
                data.specular = builder.UseColorBuffer(Stage(GraphicsFormat.R16G16B16A16_SFloat, "Specular"), 1);
                data.normal = builder.UseColorBuffer(Stage(GraphicsFormat.R16G16B16A16_SFloat, "Normal"), 2);
                data.coverage = builder.UseColorBuffer(Stage(GraphicsFormat.R32_UInt, "Coverage"), 3);
                builder.AllowRendererListCulling(false);
                builder.SetRenderFunc((ForwardData d, RenderGraphContext ctx) =>
                {
                    ctx.cmd.SetViewport(new Rect(0, 0, d.owner.m_Size.x, d.owner.m_Size.y));
                    CoreUtils.DrawFullScreen(ctx.cmd, d.owner.m_Material, shaderPassId: (int)Pass.ForwardDefaults);
                    ctx.cmd.DrawRendererList(d.list);
                });
            }
            ResolveForward(graph, data, mergeDeferred);
            scheduled |= RRProducer.Forward;

            TextureHandle Stage(GraphicsFormat format, string name)
            {
                // HDRP camera depth can retain a larger physical extent than the current viewport.
                var desc = graph.GetTextureDesc(depth);
                desc.depthBufferBits = DepthBits.None;
                desc.colorFormat = format;
                desc.clearBuffer = false;
                desc.name = "RR Forward Stage " + name;
                return graph.CreateTexture(desc);
            }
        }

        void ResolveForward(RenderGraph graph, ForwardData source, bool mergeDeferred)
        {
            using (var builder = graph.AddRenderPass<ForwardResolveData>(mergeDeferred ? "RR Merge StackLit Guides" : "RR Copy Forward Guides", out var data))
            {
                data.owner = this;
                data.mergeDeferred = mergeDeferred;
                data.sourceAlbedo = builder.ReadTexture(source.albedo);
                data.sourceSpecular = builder.ReadTexture(source.specular);
                data.sourceNormal = builder.ReadTexture(source.normal);
                data.sourceCoverage = builder.ReadTexture(source.coverage);
                if (mergeDeferred)
                {
                    data.albedo = builder.ReadWriteTexture(m_Targets.albedo);
                    data.specular = builder.ReadWriteTexture(m_Targets.specular);
                    data.normal = builder.ReadWriteTexture(m_Targets.normalRoughness);
                    data.coverage = builder.ReadWriteTexture(m_DeferredCoverage);
                }
                else
                {
                    data.albedo = builder.WriteTexture(m_Targets.albedo);
                    data.specular = builder.WriteTexture(m_Targets.specular);
                    data.normal = builder.WriteTexture(m_Targets.normalRoughness);
                    data.coverage = builder.WriteTexture(graph.CreateTexture(new TextureDesc(m_Size.x, m_Size.y)
                    {
                        colorFormat = GraphicsFormat.R32_UInt, enableRandomWrite = true, name = "RR Forward Coverage"
                    }));
                }
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((ForwardResolveData d, RenderGraphContext ctx) =>
                {
                    d.owner.m_Unpack.ResolveForward(ctx.cmd, d.owner.m_Size, d.mergeDeferred, d.sourceAlbedo, d.sourceSpecular,
                        d.sourceNormal, d.sourceCoverage, d.albedo, d.specular, d.normal, d.coverage);
                    d.owner.ReadSurface(d, ctx.cmd);
                });
            }
        }
#endif

        void ReadSurface(SurfaceData d, CommandBuffer cmd)
        {
            if (m_Coverage != null) cmd.RequestAsyncReadback((Texture)d.coverage, 0, r => m_Coverage(Slot.Albedo, r));
            if (m_Readback == null) return;
            cmd.RequestAsyncReadback((Texture)d.albedo, 0, r => m_Readback(Slot.Albedo, r));
            cmd.RequestAsyncReadback((Texture)d.specular, 0, r => m_Readback(Slot.SpecularAlbedo, r));
            cmd.RequestAsyncReadback((Texture)d.normal, 0, r => m_Readback(Slot.NormalRoughness, r));
        }

        internal RRGuideCapture(RRGuideResources resources, ulong lease, Material material,
            Action<Slot, AsyncGPUReadbackRequest> readback = null, RRGuideUnpackPass unpack = null,
            Action<Slot, AsyncGPUReadbackRequest> coverage = null)
        {
            m_Unpack = unpack;
            m_Coverage = coverage;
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
                c.m_Material.shader.name != "Hidden/HDRP/RRGuideCapture" || c.m_Material.passCount != 8 ||
                ((c.m_Readback != null || c.m_Coverage != null) && !SystemInfo.supportsAsyncGPUReadback)) return null;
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

        enum Pass { Snapshot, DepthMotion, Difference, DistanceGuide, ReadDepth, SssGuide, ForwardDefaults }
        sealed class Data
        {
            internal RRGuideCapture owner;
            internal TextureHandle src, aux, target, stencil, mask;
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

        internal void AfterSss(RenderGraph graph, TextureHandle color, TextureHandle before, TextureHandle depth, bool rayTraced)
        {
            Draw(graph, Pass.SssGuide, color, before, m_Targets.sss, Slot.SubsurfaceScattering, depth);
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
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            preview?.Invoke(graph, this);
#endif
        }

        internal void Distance(RenderGraph graph, TextureHandle distance, TextureHandle direction)
        {
            Draw(graph, Pass.DistanceGuide, distance, direction, m_Targets.hitDistance, Slot.SpecularHitDistance);
            scheduled |= RRProducer.HitDistance;
        }

        void Draw(RenderGraph graph, Pass pass, TextureHandle source, TextureHandle aux, TextureHandle target, Slot slot, TextureHandle stencil = default)
        {
            using (var builder = graph.AddRenderPass<Data>("RR " + pass + " " + slot, out var data))
            {
                data.owner = this;
                data.pass = pass;
                data.slot = slot;
                data.src = builder.ReadTexture(source);
                data.aux = aux.IsValid() ? builder.ReadTexture(aux) : default;
                data.target = builder.UseColorBuffer(target, 0);
                data.stencil = stencil.IsValid() ? builder.ReadTexture(stencil) : default;
                data.mask = default;
                if (m_Coverage != null && slot != 0 && pass != Pass.ReadDepth)
                {
                    data.mask = builder.UseColorBuffer(graph.CreateTexture(new TextureDesc(m_Size.x, m_Size.y)
                    {
                        colorFormat = GraphicsFormat.R32_UInt, clearBuffer = true, clearColor = Color.clear, name = "RR " + slot + " coverage"
                    }), 1);
                    // Core 14 requires a depth attachment for MRT even with ZWrite Off.
                    if (pass != Pass.DepthMotion)
                        builder.UseDepthBuffer(graph.CreateTexture(new TextureDesc(m_Size.x, m_Size.y)
                        {
                            depthBufferBits = DepthBits.Depth16, name = "RR Coverage Depth"
                        }), DepthAccess.Write);
                }
                if (pass == Pass.DepthMotion) builder.UseDepthBuffer(m_Targets.depth, DepthAccess.Write);
                // Core 14 tracks the last MRT write, not the readback side effect.
                if (data.mask.IsValid() || pass == Pass.ReadDepth) builder.AllowPassCulling(false);
                builder.SetRenderFunc((Data d, RenderGraphContext ctx) => d.owner.Execute(d, ctx));
            }
        }

        void Execute(Data d, RenderGraphContext ctx)
        {
            var props = ctx.renderGraphPool.GetTempMaterialPropertyBlock();
            props.SetTexture(d.pass == Pass.ReadDepth ? "_RRFixed" : "_RRSource", (Texture)d.src);
            if (d.aux.IsValid()) props.SetTexture(d.pass == Pass.SssGuide ? "_RRFixed" : "_RRAux", (Texture)d.aux);
            if (d.stencil.IsValid()) props.SetTexture("_RRStencil", (RenderTexture)d.stencil, RenderTextureSubElement.Stencil);
            if (d.pass == Pass.DepthMotion)
            {
                sourceDepthFormat = ((RenderTexture)d.src).depthStencilFormat;
                sourceMotionFormat = ((RenderTexture)d.aux).graphicsFormat;
#if UNITY_EDITOR
                if (resolvedMotion != null)
                    ctx.cmd.RequestAsyncReadback((Texture)d.aux, 0, 0, m_Size.x, 0, m_Size.y, 0, 1, resolvedMotion);
#endif
            }
            ctx.cmd.SetViewport(new Rect(0, 0, m_Size.x, m_Size.y));
            ctx.cmd.DrawProcedural(Matrix4x4.identity, m_Material, (int)d.pass, MeshTopology.Triangles, 3, 1, props);
            // Copy slot by value: RenderGraph recycles pass data before the callback fires.
            var slot = d.slot;
            if (d.mask.IsValid()) ctx.cmd.RequestAsyncReadback((Texture)d.mask, 0, result => m_Coverage(slot, result));
            if (m_Readback != null && slot != 0)
                ctx.cmd.RequestAsyncReadback((Texture)d.target, 0, result => m_Readback(slot, result));
        }
    }
}

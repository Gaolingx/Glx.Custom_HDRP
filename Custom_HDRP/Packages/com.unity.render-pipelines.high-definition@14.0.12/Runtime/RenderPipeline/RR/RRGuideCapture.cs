using System;
using Glx.DLSSRR.Contracts;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using Slot = Glx.DLSSRR.Contracts.DlssRRResourceSemantic;

namespace UnityEngine.Rendering.HighDefinition
{
    public partial class HDRenderPipeline
    {
        RRGuideCapture m_RRGuideCapture;
        RRGuideResources m_RRGuideResources;
        Material m_RRGuideProductionMaterial;
        RRGuideUnpackPass m_RRGuideProductionUnpack;
        ulong m_RRGuideProductionLease;
        int m_RRGuideProductionCamera;
        int m_RRGuideProductionFrame;
        bool m_RRGuideProductionStackLit;

        bool EnsureRRGuideProductionResources()
        {
            if (!m_RRGuideProductionMaterial || m_RRGuideProductionUnpack == null)
            {
                var assets = Resources.Load<RRGuideAssets>(RRGuideAssets.ResourceName);
                var shader = assets ? assets.captureShader : null;
                var compute = assets ? assets.unpackShader : null;
#if UNITY_EDITOR
                if (!shader || !compute)
                {
                    const string root = "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RR/";
                    if (!shader) shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(root + "RRGuideCapture.shader");
                    if (!compute) compute = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(root + "RRGuideUnpack.compute");
                }
#endif
                if (!m_RRGuideProductionMaterial && shader)
                    m_RRGuideProductionMaterial = CoreUtils.CreateEngineMaterial(shader);
                if (m_RRGuideProductionUnpack == null && compute)
                    m_RRGuideProductionUnpack = new RRGuideUnpackPass(compute);
            }
            if (m_RRGuideResources == null) m_RRGuideResources = new RRGuideResources();
            return m_RRGuideProductionMaterial && m_RRGuideProductionUnpack != null;
        }

        void RetireRRGuideProductionLease()
        {
            if (m_RRGuideProductionLease != 0)
            {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
                if (m_RREditorAllocationLease != m_RRGuideProductionLease)
#endif
                    m_RRGuideResources?.Retire(m_RRGuideProductionLease);
                m_RRGuideProductionLease = 0;
            }
            m_RRGuideProductionCamera = 0;
            m_RRGuideProductionFrame = 0;
            m_RRGuideProductionStackLit = false;
        }

        void CleanupRRGuideProduction()
        {
            RetireRRGuideProductionLease();
            m_RRGuideResources?.Dispose();
            m_RRGuideResources = null;
            CoreUtils.Destroy(m_RRGuideProductionMaterial);
            m_RRGuideProductionMaterial = null;
            m_RRGuideProductionUnpack = null;
        }

        RRProducer RRProductionProducerMask(HDCamera hdCamera, bool postProcess, bool rayTracedReflection,
            bool sss, bool rayTracedSss)
        {
            if (!EnsureRRGuideProductionResources()) return 0;
            if (hdCamera.msaaEnabled || hdCamera.viewCount != 1 || hdCamera.xr.enabled ||
                !SystemInfo.usesReversedZBuffer || !hdCamera.frameSettings.IsEnabled(FrameSettingsField.MotionVectors)) return 0;
            if (m_CurrentDebugDisplaySettings.IsFullScreenDebugPassEnabled() ||
                m_CurrentDebugDisplaySettings.IsDebugMaterialDisplayEnabled() ||
                m_CurrentDebugDisplaySettings.IsMaterialValidationEnabled() ||
                CoreUtils.IsSceneLightingDisabled(hdCamera.camera)) return 0;
            var layout = new RRInputCapture(hdCamera.RRTargetSize,
                new Vector2Int(hdCamera.camera.pixelWidth, hdCamera.camera.pixelHeight),
                GetColorBufferFormat(), sss);
            if (!layout.valid) return 0;
            var shader = m_RRGuideProductionMaterial.shader;
            if (!shader.isSupported || shader.name != "Hidden/HDRP/RRGuideCapture" ||
                m_RRGuideProductionMaterial.passCount != 8) return 0;
            var ready = RRProducer.DepthMotion | RRProducer.BeforeTransparency;
            if (sss) ready |= rayTracedSss ? RRProducer.RtSss : RRProducer.Sss;
            if (hdCamera.frameSettings.litShaderMode == LitShaderMode.Deferred &&
                hdCamera.frameSettings.IsEnabled(FrameSettingsField.OpaqueObjects))
                ready |= RRProducer.Deferred;
            else if (hdCamera.frameSettings.litShaderMode == LitShaderMode.Forward &&
                hdCamera.frameSettings.IsEnabled(FrameSettingsField.OpaqueObjects))
                ready |= RRProducer.Forward;
            if (postProcess) ready |= RRProducer.Input;
            if (rayTracedReflection) ready |= RRProducer.HitDistance;
            return ready;
        }

        bool ValidateRRProductionDescriptors(ulong lease, in RRInputCapture layout)
        {
            try
            {
                for (int i = (int)Slot.InputColor; i <= (int)Slot.FallbackColor; ++i)
                {
                    var slot = (Slot)i;
                    if (!layout.Includes(slot)) continue;
                    var desc = m_RRGuideResources.Describe(lease, slot, 0);
                    var size = layout.Size(slot);
                    if (desc.NativeResource == IntPtr.Zero || desc.ResourceGeneration == 0 ||
                        desc.Width != (uint)size.x || desc.Height != (uint)size.y ||
                        desc.DxgiFormat != RRInputCapture.Dxgi(layout.Format(slot))) return false;
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        bool PrepareRRProductionCapture(HDCamera hdCamera, GraphicsFormat format, bool stackLitGuide)
        {
            RetireRRGuideProductionLease();
            if (hdCamera.actualWidth != hdCamera.RRTargetSize.x || hdCamera.actualHeight != hdCamera.RRTargetSize.y) return false;
            if (!EnsureRRGuideProductionResources()) return false;
            bool sss = hdCamera.frameSettings.IsEnabled(FrameSettingsField.SubsurfaceScattering);
            var layout = new RRInputCapture(hdCamera.RRTargetSize,
                new Vector2Int(hdCamera.camera.pixelWidth, hdCamera.camera.pixelHeight), format, sss);
            ulong lease;
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            if (m_RREditorAllocationLease != 0 &&
                DlssRRServiceRegistry.Service is Glx.DLSSRR.Runtime.DLSSRRRuntimeService runtime &&
                runtime.EditorRegistration?.MatchesAllocation(unchecked((uint)hdCamera.camera.GetInstanceID()),
                    m_RREditorAllocationGeneration, unchecked((uint)Time.frameCount)) == true)
            {
                lease = m_RREditorAllocationLease;
                if (!m_RRGuideResources.Layout(lease).Matches(layout)) return false;
            }
            else
#endif
            if (!layout.valid || !m_RRGuideResources.TryAcquire(layout, out lease)) return false;
            if (!ValidateRRProductionDescriptors(lease, layout))
            {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
                if (lease != m_RREditorAllocationLease)
#endif
                    m_RRGuideResources.Retire(lease);
                return false;
            }
            m_RRGuideProductionLease = lease;
            m_RRGuideProductionCamera = hdCamera.camera.GetInstanceID();
            m_RRGuideProductionFrame = Time.frameCount;
            m_RRGuideProductionStackLit = stackLitGuide;
            return true;
        }

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        static readonly Glx.DLSSRR.Runtime.DlssLogGate s_RRBeforePostLogs = new Glx.DLSSRR.Runtime.DlssLogGate();
        DlssRRViewportDesc m_RREditorRegistrationViewport;
        RREditorStageRequest m_RREditorStageRequest;
        ulong m_RREditorAllocationLease, m_RREditorAllocationGeneration;
        internal struct RREditorStageRequest
        {
            internal Func<ScriptableRenderContext, CommandBuffer, bool> beforePost;
            internal Action<string, byte[]> allocationReadback;
            internal Action<uint, string, int, Vector2Int, byte[]> executionReadback;
            internal RRProducer requiredProducers;
            internal HDCamera.RRExposureInputProof exposureProof;
        }

        static int RREditorAllocationState(Slot slot, bool sdkExecution) =>
            slot == Slot.OutputColor ? 0x8 : slot == Slot.FallbackColor ? 0x800 : sdkExecution && slot == Slot.InputColor ? 0xC0 : 0x40;

        bool StageRREditorBeforePost(HDCamera camera, in RRPreflightInputs input, RRProducer required,
            Glx.DLSSRR.Runtime.DlssRREditorRegistrationBackend editor, HDCamera.RRExposureInputProof exposureProof,
            out RREditorStageRequest stage)
        {
            stage = default;
            var lease = m_RRGuideProductionLease;
            var executionReadback = editor.ExecutionReadback;
            if (lease == 0 ||
                (editor.LiveExecution && !editor.UsesPipelineScheduling &&
                    (executionReadback == null || RRGuideCapture.ReplayFreshInputVerified == null))) return false;
            var resources = m_RRGuideResources;
            var layout = resources.Layout(lease);
            var bindings = new System.Collections.Generic.List<DlssRRResourceDesc>(layout.sss ? 9 : 8);
            var sdkExecution = editor.LiveExecution;
            for (var slot = Slot.InputColor; slot < Slot.FallbackColor; ++slot)
                if (slot != Slot.OutputColor && layout.Includes(slot))
                    bindings.Add(resources.Describe(lease, slot, RREditorAllocationState(slot, sdkExecution)));
            bool reset = !sdkExecution || editor.RequiresExecutionReset || input.exposureReset;
            var frame = new DlssRRFrameSubmission(input.viewport.ViewportId, input.frameIndex, input.preExposure,
                input.exposureScale, CreateRRFrameConstants(camera, reset), bindings.ToArray(),
                resources.Describe(lease, Slot.FallbackColor, RREditorAllocationState(Slot.FallbackColor, sdkExecution)),
                resources.Describe(lease, Slot.OutputColor, RREditorAllocationState(Slot.OutputColor, sdkExecution)));
            stage.requiredProducers = required;
            stage.exposureProof = exposureProof;
            stage.executionReadback = editor.LiveExecution ? executionReadback : null;
            stage.allocationReadback = editor.LiveExecution ? null : editor.AllocationReadback;
            uint warnViewportId = input.viewport.ViewportId;
            string warnScope = $"rr-before-post:{warnViewportId}";
            stage.beforePost = (context, commands) =>
            {
                if (exposureProof != null)
                {
                    var witness = m_RRExposureInputWitness;
                    if (witness == null ||
                        !exposureProof.AuthorizesSubmission(camera, frame.FrameIndex, editor.DeviceGeneration,
                            frame.PreExposure, frame.ExposureScale, witness.beforePostBound, witness.copiedSource,
                            witness.copiedDestination))
                    {
                        string signature = witness == null ? "no-witness" : "proof-mismatch";
                        s_RRBeforePostLogs.WarnScoped(false, warnScope, signature,
                            $"Classic fallback (viewport={warnViewportId}): RR BeforePost exposure proof did not match; frame submission skipped.");
                        return false;
                    }
                }
                bool submitted = editor.LiveExecution ? editor.TrySubmitExecution(context, commands, frame) :
                    editor.TrySubmitAllocation(context, commands, frame);
                if (submitted)
                    s_RRBeforePostLogs.Clear(warnScope);
                return submitted;
            };
            return true;
        }

        void RegisterRREditorResources(HDCamera camera, ScriptableRenderContext context)
        {
            var viewport = m_RREditorRegistrationViewport;
            m_RREditorRegistrationViewport = default;
            if (viewport.ViewportId != unchecked((uint)camera.camera.GetInstanceID()) ||
                !(DlssRRServiceRegistry.Service is Glx.DLSSRR.Runtime.DLSSRRRuntimeService runtime) ||
                runtime.EditorRegistration?.WantsRegistrationFor(viewport.ViewportId, unchecked((uint)Time.frameCount)) != true || m_RRGuideProductionLease == 0 ||
                m_RRGuideProductionFrame != Time.frameCount) return;

            var resources = m_RRGuideResources;
            var editor = runtime.EditorRegistration;
            var lease = m_RRGuideProductionLease;
            var generation = resources.HoldNativeLease(lease);
            m_RRGuideProductionLease = 0;
            m_RRGuideProductionCamera = m_RRGuideProductionFrame = 0;
            void ClearAllocationLease()
            {
                if (m_RRGuideProductionLease == lease) RetireRRGuideProductionLease();
                m_RREditorAllocationLease = m_RREditorAllocationGeneration = 0;
            }
            void ReturnUnpublished()
            {
                resources.ReturnUnpublishedNativeLease(lease, generation);
                if (editor.HoldsExecutionLease) ClearAllocationLease();
            }
            DlssRRResourceDesc[] descriptors;
            IntPtr[] buffers;
            try
            {
                var sdkExecution = editor.LiveExecution;
                Func<Slot, int> state = editor.HoldsExecutionLease ? slot => RREditorAllocationState(slot, sdkExecution) : _ => 0;
                if (!resources.TrySnapshotUnityRenderBuffers(lease, generation, state, out descriptors, out buffers))
                    throw new InvalidOperationException("RR registration requires every Unity RenderBuffer.");
            }
            catch
            {
                ReturnUnpublished();
                throw;
            }
            if (!editor.HoldsExecutionLease)
            {
                editor.Register(context, viewport, generation, descriptors, buffers, ReturnUnpublished);
                return;
            }
            m_RREditorAllocationLease = lease;
            m_RREditorAllocationGeneration = generation;
            editor.Register(context, viewport, generation, descriptors, buffers, ReturnUnpublished,
                ticket =>
                {
                    resources.Invalidate();
                    if (!resources.RecordNativeRelease(lease, generation, ticket))
                        throw new InvalidOperationException("RR release ticket does not match the retained lease.");
                }, ticket =>
                {
                    if (!resources.TryReleaseNativeLease(lease, generation, ticket, (g, t) => g == generation && t == ticket))
                        throw new InvalidOperationException("RR release receipt does not match the retained lease.");
                }, (ticket, acknowledge) =>
                {
                    if (!resources.TryAcknowledgeNativeLease(lease, generation, ticket, (g, t) =>
                        g == generation && t == ticket && acknowledge())) return false;
                    ClearAllocationLease();
                    return true;
                });
        }
#endif

#if UNITY_EDITOR
        void ObserveRRBatchCandidate(HDCamera camera, in RRPreflightInputs input,
            Action<HDCamera, DlssRRViewportDesc, DlssRRFrameSubmission> witness)
        {
            ulong lease = m_RRGuideProductionLease;
            var layout = m_RRGuideResources.Layout(lease);
            var resources = new System.Collections.Generic.List<DlssRRResourceDesc>(layout.sss ? 9 : 8);
            for (var slot = Slot.InputColor; slot < Slot.FallbackColor; ++slot)
                if (slot != Slot.OutputColor && layout.Includes(slot)) resources.Add(m_RRGuideResources.Describe(lease, slot, 0));
            // Actual camera constants do not establish the Native recording state of these resources.
            var frame = new DlssRRFrameSubmission(input.viewport.ViewportId, input.frameIndex, input.preExposure,
                input.exposureScale, CreateRRFrameConstants(camera, input.exposureReset), resources.ToArray(), m_RRGuideResources.Describe(lease, Slot.FallbackColor, 0),
                m_RRGuideResources.Describe(lease, Slot.OutputColor, 0));
            witness(camera, input.viewport, frame);
        }
#endif

        RRGuideCapture BeginRRProductionCapture(HDCamera hdCamera, GraphicsFormat format)
        {
            if (m_RRGuideProductionLease == 0 || m_RRGuideResources == null || !m_RRGuideProductionMaterial ||
                m_RRGuideProductionUnpack == null || m_RRGuideProductionCamera != hdCamera.camera.GetInstanceID() ||
                m_RRGuideProductionFrame != Time.frameCount) return null;
            var capture = new RRGuideCapture(m_RRGuideResources, m_RRGuideProductionLease, m_RRGuideProductionMaterial,
                RRGuideCapture.ProductionReadback, m_RRGuideProductionUnpack, RRGuideCapture.ProductionCoverage)
            {
                stackLitGuide = m_RRGuideProductionStackLit
            };
#if UNITY_EDITOR
            capture.fallbackWitness = RRGuideCapture.ProductionFallbackWitnessCamera == hdCamera.camera;
            if (RRGuideCapture.ProductionReference != null)
            {
                capture.opaqueStencil = result => RRGuideCapture.ProductionReference?.Invoke("stencil", result);
                capture.resolvedMotion = result => RRGuideCapture.ProductionReference?.Invoke("resolvedMotion", result);
            }
#endif
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            capture.beforePostAllocation = m_RREditorStageRequest.beforePost;
            capture.allocationReadback = m_RREditorStageRequest.allocationReadback;
            capture.executionReadback = m_RREditorStageRequest.executionReadback;
            capture.executionFrame = unchecked((uint)Time.frameCount);
            capture.allocationRequiredProducers = m_RREditorStageRequest.requiredProducers;
#endif
            if (capture.BeginRecording(m_RenderGraph, hdCamera, format)) return capture;
            RetireRRGuideProductionLease();
            return null;
        }
    }

    // One recording only. The caller owns the lease and material through GPU completion and
    // present. This diagnostic tap never changes the camera route or requests native work.
    internal sealed class RRGuideCapture
    {
        internal static Func<HDCamera, GraphicsFormat, RRGuideCapture> Request;
        internal static Action<Slot, AsyncGPUReadbackRequest> ProductionReadback;
        internal static Action<Slot, AsyncGPUReadbackRequest> ProductionCoverage;
        internal bool fallbackWitness;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal static Action<HDCamera, RRGuideCapture> ProductionObserved;
#if UNITY_EDITOR
        internal static Action<string, AsyncGPUReadbackRequest> ProductionReference;
        internal static Action<string, AsyncGPUReadbackRequest> ProductionTransparencyMask;
        internal static Action<string, AsyncGPUReadbackRequest> ProductionSssMask;
        internal static Camera ProductionFallbackWitnessCamera, ProductionBatchWitnessCamera;
        internal static Action<HDCamera, DlssRRViewportDesc, DlssRRFrameSubmission> ProductionBatchWitness;
        internal static Action<Texture, Texture, Texture, Texture> BeforePostOperands;
        internal static Action<int, Texture, Vector2Int, CommandBuffer> UberInput;
#endif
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
        internal RRInputCapture Layout => m_Resources.Layout(m_Lease);
        internal GraphicsFormat sourceDepthFormat { get; private set; }
        internal GraphicsFormat sourceMotionFormat { get; private set; }
#if UNITY_EDITOR
        internal GraphicsFormat referenceG0Format { get; private set; }
        internal GraphicsFormat referenceG1Format { get; private set; }
        internal GraphicsFormat referenceG2Format { get; private set; }
        internal GraphicsFormat referenceHitFormat { get; private set; }
        internal GraphicsFormat referenceDirectionFormat { get; private set; }
        internal float[] referencePixelToViewDirWS { get; private set; }
#endif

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
        internal static Action<HDCamera, RenderGraph, RRGuideCapture, TextureHandle> ProductionOpaqueWitness;
        internal static Action<HDCamera, RenderGraph, RRGuideCapture, TextureHandle> ProductionTransparencyWitness;
        internal static Camera ProductionTransparencyGeometryCamera;
        internal static Camera ProductionTransparencyMaskCamera, ProductionSssMaskCamera;

        sealed class TransparencyMaskData
        {
            internal TextureHandle source;
            internal string stage;
            internal Vector2Int size;
            internal Action<string, AsyncGPUReadbackRequest> callback;
        }

        internal static void ReadTransparencyMaskReference(RenderGraph graph, TextureHandle color, string stage, Vector2Int size) =>
            ReadMaskReference(graph, color, stage, size, ProductionTransparencyMaskCamera, ProductionTransparencyMask, "RR transparency mask ");

        internal static void ReadSssMaskReference(RenderGraph graph, TextureHandle color, string stage, Vector2Int size) =>
            ReadMaskReference(graph, color, stage, size, ProductionSssMaskCamera, ProductionSssMask, "RR sss mask ");

        static void ReadMaskReference(RenderGraph graph, TextureHandle color, string stage, Vector2Int size,
            Camera camera, Action<string, AsyncGPUReadbackRequest> callback, string passName)
        {
            if (camera == null || callback == null || !color.IsValid() || size.x <= 0 || size.y <= 0) return;
            using (var builder = graph.AddRenderPass<TransparencyMaskData>(passName + stage, out var data))
            {
                data.source = builder.ReadTexture(color);
                data.stage = stage;
                data.size = size;
                data.callback = callback;
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((TransparencyMaskData d, RenderGraphContext ctx) =>
                {
                    var cb = d.callback;
                    string name = d.stage;
                    ctx.cmd.RequestAsyncReadback((Texture)d.source, 0, 0, d.size.x, 0, d.size.y, 0, 1, r => cb(name, r));
                });
            }
        }

        internal void ReadCompositedColor(RenderGraph graph, TextureHandle color) =>
            ReadColorReference(graph, color, "RR diagnostic composited color", compositedColor);

        internal void ReadColorReference(RenderGraph graph, TextureHandle color, string name, Action<AsyncGPUReadbackRequest> readback)
        {
            if (readback == null) return;
            using (var builder = graph.AddRenderPass<PreviewData>(name, out var data))
            {
                data.source = builder.ReadTexture(color);
                data.output = builder.UseColorBuffer(Temporary(graph, m_Resources.Layout(m_Lease).color, "RR diagnostic color"), 0);
                data.material = m_Material;
                data.callback = readback;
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

        sealed class CutoutWitnessData
        {
            internal Renderer[] renderers;
            internal TextureHandle mask;
            internal Vector2Int size;
            internal Material defaults, material;
            internal int pass;
            internal Action<AsyncGPUReadbackRequest> readback;
        }

        internal void ReadCutoutSurfaceReference(RenderGraph graph, TextureHandle depth, Renderer[] renderers,
            Material material, int pass, Action<AsyncGPUReadbackRequest> readback)
        {
            var desc = graph.GetTextureDesc(depth);
            desc.depthBufferBits = DepthBits.None;
            desc.clearBuffer = false;
            using (var builder = graph.AddRenderPass<CutoutWitnessData>("RR opaque cutout surface reference", out var data))
            {
                builder.UseDepthBuffer(depth, DepthAccess.Read);
                desc.colorFormat = GraphicsFormat.R16G16B16A16_SFloat;
                desc.name = "RR cutout reference color";
                for (int i = 0; i < 3; ++i)
                    builder.UseColorBuffer(graph.CreateTexture(desc), i);
                desc.colorFormat = GraphicsFormat.R32_UInt;
                desc.name = "RR cutout reference mask";
                data.mask = builder.UseColorBuffer(graph.CreateTexture(desc), 3);
                data.size = m_Size;
                data.defaults = m_Material;
                data.material = material;
                data.pass = pass;
                data.renderers = renderers;
                data.readback = readback;
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((CutoutWitnessData d, RenderGraphContext ctx) =>
                {
                    ctx.cmd.SetViewport(new Rect(0, 0, d.size.x, d.size.y));
                    CoreUtils.DrawFullScreen(ctx.cmd, d.defaults, shaderPassId: (int)Pass.ForwardDefaults);
                    foreach (var renderer in d.renderers)
                        ctx.cmd.DrawRenderer(renderer, d.material, 0, d.pass);
                    ctx.cmd.RequestAsyncReadback((Texture)d.mask, 0, 0, d.size.x, 0, d.size.y, 0, 1, d.readback);
                });
            }
        }

        sealed class ReferenceData
        {
            internal RRGuideCapture owner;
            internal TextureHandle source, target;
            internal Action<AsyncGPUReadbackRequest> callback;
        }

        internal void CaptureExposure(RenderGraph graph, TextureHandle exposure)
        {
            if (!m_Used || !exposure.IsValid() || ProductionReference == null) return;
            var production = ProductionReference;
            using (var builder = graph.AddRenderPass<ReferenceData>("RR exposure reference", out var data))
            {
                data.source = builder.ReadTexture(exposure);
                data.callback = result => production("exposureTexture", result);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((ReferenceData d, RenderGraphContext ctx) =>
                {
                    var callback = d.callback;
                    ctx.cmd.RequestAsyncReadback((Texture)d.source, 0, callback);
                });
            }
        }

        sealed class TransparencyReferenceData
        {
            internal TextureHandle motion, color;
            internal Vector2Int size;
            internal string stage;
            internal Action<string, AsyncGPUReadbackRequest> readback;
        }

        internal void ReadTransparencyReference(RenderGraph graph, TextureHandle depth, TextureHandle motion, TextureHandle color, bool before)
        {
            if (!m_Used || !motion.IsValid() || !color.IsValid() || ProductionReference == null) return;
            string stage = before ? "beforeTransparency" : "afterTransparency";
            ReferenceDepth(graph, depth, stage + "Depth");
            using (var builder = graph.AddRenderPass<TransparencyReferenceData>("RR " + stage + " geometry reference", out var data))
            {
                data.motion = builder.ReadTexture(motion);
                data.color = builder.ReadTexture(color);
                data.size = m_Size;
                data.stage = stage;
                data.readback = ProductionReference;
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((TransparencyReferenceData d, RenderGraphContext ctx) =>
                {
                    var callback = d.readback;
                    string motionName = d.stage + "Motion", colorName = d.stage + "Color";
                    ctx.cmd.RequestAsyncReadback((Texture)d.motion, 0, 0, d.size.x, 0, d.size.y, 0, 1, r => callback(motionName, r));
                    ctx.cmd.RequestAsyncReadback((Texture)d.color, 0, 0, d.size.x, 0, d.size.y, 0, 1, r => callback(colorName, r));
                });
            }
        }

        internal void ReferenceDepth(RenderGraph graph, TextureHandle depth, string name = "sourceDepthRaw")
        {
            if (!m_Used || !depth.IsValid() || ProductionReference == null) return;
            var production = ProductionReference;
            using (var builder = graph.AddRenderPass<ReferenceData>("RR raw depth reference", out var data))
            {
                data.owner = this;
                data.source = builder.ReadTexture(depth);
                data.target = builder.WriteTexture(graph.CreateTexture(new TextureDesc(m_Size.x, m_Size.y)
                {
                    colorFormat = GraphicsFormat.R32_SFloat, enableRandomWrite = true, name = "RR Reference Depth"
                }));
                data.callback = result => production(name, result);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((ReferenceData d, RenderGraphContext ctx) =>
                {
                    d.owner.m_Unpack.CaptureDepthReference(ctx.cmd, d.owner.m_Size, (Texture)d.source, (Texture)d.target);
                    ctx.cmd.RequestAsyncReadback((Texture)d.target, 0, d.callback);
                });
            }
        }
#endif

        internal void Deferred(RenderGraph graph, Matrix4x4 view, TextureHandle depth, TextureHandle[] mrt)
        {
            if (m_Unpack == null) return;
#if UNITY_EDITOR
            referencePixelToViewDirWS = new float[16];
            for (int row = 0; row < 4; ++row)
                for (int column = 0; column < 4; ++column)
                    referencePixelToViewDirWS[row * 4 + column] = view[row, column];
#endif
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
#if UNITY_EDITOR
            if (ProductionReference != null && d.g0.IsValid() && d.g1.IsValid() && d.g2.IsValid())
            {
                referenceG0Format = ((RenderTexture)d.g0).graphicsFormat;
                referenceG1Format = ((RenderTexture)d.g1).graphicsFormat;
                referenceG2Format = ((RenderTexture)d.g2).graphicsFormat;
                cmd.RequestAsyncReadback((Texture)d.g0, 0, r => ProductionReference?.Invoke("gbuffer0", r));
                cmd.RequestAsyncReadback((Texture)d.g1, 0, r => ProductionReference?.Invoke("gbuffer1", r));
                cmd.RequestAsyncReadback((Texture)d.g2, 0, r => ProductionReference?.Invoke("gbuffer2", r));
            }
#endif
        }

        TextureHandle m_DeferredCoverage;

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

        internal bool BeginRecording(RenderGraph graph, HDCamera camera, GraphicsFormat format)
        {
            if (m_Used || camera.msaaEnabled || camera.viewCount != 1 || camera.xr.enabled ||
                !SystemInfo.usesReversedZBuffer || !camera.frameSettings.IsEnabled(FrameSettingsField.MotionVectors)) return false;
            if (!m_Material || !m_Material.shader.isSupported ||
                m_Material.shader.name != "Hidden/HDRP/RRGuideCapture" || m_Material.passCount != 8 ||
                ((m_Readback != null || m_Coverage != null) && !SystemInfo.supportsAsyncGPUReadback)) return false;
            var layout = m_Resources.Layout(m_Lease);
            if (layout.input != new Vector2Int(camera.actualWidth, camera.actualHeight) || layout.color != format ||
                layout.sss != camera.frameSettings.IsEnabled(FrameSettingsField.SubsurfaceScattering)) return false;
            m_Used = true;
            m_Size = layout.input;
            m_Targets = m_Resources.Import(graph, m_Lease);
            return true;
        }

        internal static RRGuideCapture Begin(RenderGraph graph, HDCamera camera, GraphicsFormat format)
        {
            if (Request == null) return null;
            var c = Request(camera, format);
            return c != null && c.BeginRecording(graph, camera, format) ? c : null;
        }

        enum Pass { Snapshot, DepthMotion, Difference, DistanceGuide, ReadDepth, SssGuide, ForwardDefaults }
        sealed class Data
        {
            internal RRGuideCapture owner;
            internal TextureHandle src, aux, target, stencil, mask;
            internal Pass pass;
            internal Slot slot;
            internal string reference;
        }

        TextureHandle Temporary(RenderGraph graph, GraphicsFormat format, string name) =>
            graph.CreateTexture(new TextureDesc(m_Size.x, m_Size.y) { colorFormat = format, name = name });

        internal TextureHandle BeforeSss(RenderGraph graph, TextureHandle color)
        {
            var before = Temporary(graph, m_Resources.Layout(m_Lease).color, "RR Before SSS");
            Draw(graph, Pass.Snapshot, color, default, before, default, default, "beforeSssSource");
            return before;
        }

        internal void AfterSss(RenderGraph graph, TextureHandle color, TextureHandle before, TextureHandle depth, bool rayTraced)
        {
            Draw(graph, Pass.SssGuide, color, before, m_Targets.sss, Slot.SubsurfaceScattering, depth, "sssAfterSource");
            scheduled |= rayTraced ? RRProducer.RtSss : RRProducer.Sss;
        }

        internal void BeforeTransparency(RenderGraph graph, TextureHandle color)
        {
            Draw(graph, Pass.Snapshot, color, default, m_Targets.beforeTransparency, Slot.ColorBeforeTransparency,
                default, "beforeTransparencySource");
            scheduled |= RRProducer.BeforeTransparency;
        }

        internal bool CaptureInput(RenderGraph graph, TextureHandle color)
        {
            if (!m_Used || !color.IsValid() || !m_Targets.input.IsValid()) return false;
            Draw(graph, Pass.Snapshot, color, default, m_Targets.input, Slot.InputColor, default, "inputSource");
            scheduled |= RRProducer.Input;
            return true;
        }

        internal Func<ScriptableRenderContext, CommandBuffer, bool> beforePostAllocation;
        internal Action<string, byte[]> allocationReadback;
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        internal Action<uint, string, int, Vector2Int, byte[]> executionReadback;
        internal uint executionFrame;
        bool executionOutputRecorded;

        sealed class ExecutionPostChainProof
        {
            internal RRGuideCapture capture;
            internal TextureHandle source;
            internal Vector2Int size;
        }

        internal void ReadExecutionPostChainInput(RenderGraph graph, TextureHandle source, Vector2Int size)
        {
            if (executionReadback == null || SuppressExecutionReadbacks) return;
            using var builder = graph.AddRenderPass<ExecutionPostChainProof>("RR post chain input proof", out var data);
            data.capture = this;
            data.source = builder.ReadTexture(source);
            data.size = size;
            builder.AllowPassCulling(false);
            builder.SetRenderFunc((ExecutionPostChainProof pass, RenderGraphContext ctx) =>
            {
                if (pass.capture.executionOutputRecorded)
                    pass.capture.ReadExecutionPixels(ctx.cmd, pass.source, pass.size, "PostChainInput");
            });
        }

        internal void ReadExecutionPixels(CommandBuffer commands, Texture texture, Vector2Int size, string name)
        {
            var read = executionReadback;
            if (read == null || SuppressExecutionReadbacks) return;
            var frame = executionFrame;
            var id = texture.GetInstanceID();
            if (texture.graphicsFormat != GraphicsFormat.R16G16B16A16_SFloat &&
                texture.graphicsFormat != GraphicsFormat.B10G11R11_UFloatPack32)
            {
                read(frame, name, id, size, null);
                return;
            }
            commands.RequestAsyncReadback(texture, 0, 0, size.x, 0, size.y, 0, 1, result =>
            {
                var actual = new Vector2Int(result.width, result.height);
                read(frame, name, id, actual, result.hasError || actual != size ? null : result.GetData<byte>().ToArray());
            });
        }
#endif
        internal RRProducer allocationRequiredProducers;
        internal static Action<Texture, Texture, Vector2Int> AllocationInputObserved;
        internal static Func<bool> ReplayFreshInputVerified;
        internal static bool SuppressExecutionReadbacks;

        static void ReadAllocationPixels(CommandBuffer commands, Texture texture, Rect viewport, string name, Action<string, byte[]> read)
        {
            if (read != null)
                commands.RequestAsyncReadback(texture, 0, 0, (int)viewport.width, 0, (int)viewport.height, 0, 1,
                    result => read(name, result.hasError ? null : result.GetData<byte>().ToArray()));
        }

        sealed class BeforePostData
        {
            internal TextureHandle source, input, fallback, output, postSource;
            internal Rect inputViewport, outputViewport;
            internal Material material;
            internal Action<Slot, AsyncGPUReadbackRequest> readback;
            internal Func<ScriptableRenderContext, CommandBuffer, bool> allocate;
            internal Func<bool> replayFreshInputVerified;
            internal Action<string, byte[]> allocationReadback;
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            internal RRGuideCapture executionCapture;
#endif
        }

        internal TextureHandle RRBeforePostPass(RenderGraph graph, TextureHandle source, Vector2Int outputSize)
        {
            bool allocate = beforePostAllocation != null &&
                ((scheduled | RRProducer.Input) & allocationRequiredProducers) == allocationRequiredProducers;
            if ((!fallbackWitness && !allocate) || !m_Used || !source.IsValid() || !m_Targets.input.IsValid() ||
                !m_Targets.fallback.IsValid() || !m_Targets.output.IsValid() || Layout.output != outputSize)
                return default;

            // RR uses a 2D output; HDRP post binds TEXTURE2D_X even for a non-XR camera.
            var postSource = graph.CreateTexture(new TextureDesc(Vector2.one, false, true)
            {
                colorFormat = Layout.color, name = "RR HDRP Post Source"
            });
            using (var builder = graph.AddRenderPass<BeforePostData>("RR BeforePost Fallback Output", out var data))
            {
                data.source = builder.ReadTexture(source);
                data.input = builder.WriteTexture(m_Targets.input);
                data.fallback = builder.WriteTexture(m_Targets.fallback);
                data.output = builder.WriteTexture(m_Targets.output);
                data.postSource = builder.WriteTexture(postSource);
                data.allocate = allocate ? beforePostAllocation : null;
                data.replayFreshInputVerified = allocate ? ReplayFreshInputVerified : null;
                data.allocationReadback = allocate ? allocationReadback : null;
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
                data.executionCapture = allocate && executionReadback != null ? this : null;
#endif
                if (allocate)
                {
                    builder.ReadTexture(m_Targets.depth);
                    builder.ReadTexture(m_Targets.motion);
                    builder.ReadTexture(m_Targets.albedo);
                    builder.ReadTexture(m_Targets.specular);
                    builder.ReadTexture(m_Targets.normalRoughness);
                    builder.ReadTexture(m_Targets.hitDistance);
                    builder.ReadTexture(m_Targets.beforeTransparency);
                    if (Layout.sss) builder.ReadTexture(m_Targets.sss);
                }
                data.inputViewport = new Rect(0, 0, m_Size.x, m_Size.y);
                data.outputViewport = new Rect(0, 0, outputSize.x, outputSize.y);
                data.material = m_Material;
                data.readback = m_Readback;
                builder.SetRenderFunc((BeforePostData d, RenderGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var props = ctx.renderGraphPool.GetTempMaterialPropertyBlock();
                    props.SetTexture("_RRSource", (Texture)d.source);
                    var observeInput = d.allocate != null ? AllocationInputObserved : null;
                    if (observeInput != null)
                    {
                        observeInput(d.source, d.input, new Vector2Int((int)d.inputViewport.width, (int)d.inputViewport.height));
                        ReadAllocationPixels(cmd, d.source, d.inputViewport, "HdrCompositeSource", d.allocationReadback);
                    }
                    CoreUtils.SetRenderTarget(cmd, (RTHandle)d.input);
                    cmd.SetViewport(d.inputViewport);
                    cmd.DrawProcedural(Matrix4x4.identity, d.material, (int)Pass.Snapshot, MeshTopology.Triangles, 3, 1, props);
                    if (observeInput != null)
                        ReadAllocationPixels(cmd, d.input, d.inputViewport, "InputColor", d.allocationReadback);
                    CoreUtils.SetRenderTarget(cmd, (RTHandle)d.fallback);
                    cmd.SetViewport(d.outputViewport);
                    Blitter.BlitTexture2D(cmd, d.input, new Vector4(1, 1, 0, 0), 0, false);
                    if (d.allocate != null)
                    {
                        CoreUtils.SetRenderTarget(cmd, (RTHandle)d.output, ClearFlag.Color, Color.clear);
                        ReadAllocationPixels(cmd, d.output, d.outputViewport, "BeforeNative", d.allocationReadback);
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
                        d.executionCapture?.ReadExecutionPixels(cmd, d.output, Vector2Int.RoundToInt(d.outputViewport.size), "BeforeNative");
#endif
                    }
                    bool nativeSubmitted = d.allocate != null && (d.replayFreshInputVerified?.Invoke() ?? true) &&
                        d.allocate(ctx.renderContext, cmd);
                    if (!nativeSubmitted) cmd.CopyTexture((Texture)d.fallback, (Texture)d.output);
                    CoreUtils.SetRenderTarget(cmd, (RTHandle)d.postSource, depthSlice: 0);
                    cmd.SetViewport(d.outputViewport);
                    Blitter.BlitTexture2D(cmd, d.output, new Vector4(1, 1, 0, 0), 0, false);
                    if (d.allocate != null)
                    {
                        ReadAllocationPixels(cmd, d.fallback, d.outputViewport, "Fallback", d.allocationReadback);
                        ReadAllocationPixels(cmd, d.output, d.outputViewport, nativeSubmitted ? "NativeOutput" : "ManagedOutput", d.allocationReadback);
                        ReadAllocationPixels(cmd, d.postSource, d.outputViewport, "BeforePost", d.allocationReadback);
                    }
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
                    if (d.executionCapture != null)
                    {
                        var size = Vector2Int.RoundToInt(d.outputViewport.size);
                        d.executionCapture.ReadExecutionPixels(cmd, d.fallback, size, "Fallback");
                        d.executionCapture.ReadExecutionPixels(cmd, d.output, size, nativeSubmitted ? "NativeOutput" : "ManagedOutput");
                        d.executionCapture.ReadExecutionPixels(cmd, d.postSource, size, "BeforePost");
                        d.executionCapture.executionOutputRecorded = true;
                    }
#endif
#if UNITY_EDITOR
                    BeforePostOperands?.Invoke(d.input, d.fallback, d.output, d.postSource);
#endif
                    var readback = d.readback;
                    if (readback == null) return;
                    cmd.RequestAsyncReadback((Texture)d.input, 0, result => readback(Slot.InputColor, result));
                    cmd.RequestAsyncReadback((Texture)d.fallback, 0, result => readback(Slot.FallbackColor, result));
                    cmd.RequestAsyncReadback((Texture)d.output, 0, result => readback(Slot.OutputColor, result));
                });
            }
            scheduled |= RRProducer.Input;
            return postSource;
        }

        internal void DepthMotion(RenderGraph graph, TextureHandle depth, TextureHandle motion)
        {
            if (!depth.IsValid() || !motion.IsValid()) return;
            Draw(graph, Pass.DepthMotion, depth, motion, m_Targets.motion, Slot.MotionVectors);
            if (m_Readback != null)
                Draw(graph, Pass.ReadDepth, m_Targets.depth, default,
                    Temporary(graph, GraphicsFormat.R32_SFloat, "RR D32 readback"), Slot.Depth);
#if UNITY_EDITOR
            ReferenceDepth(graph, depth);
#endif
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

        void Draw(RenderGraph graph, Pass pass, TextureHandle source, TextureHandle aux, TextureHandle target, Slot slot,
            TextureHandle stencil = default, string reference = null)
        {
            using (var builder = graph.AddRenderPass<Data>("RR " + pass + " " + slot, out var data))
            {
                data.owner = this;
                data.pass = pass;
                data.slot = slot;
                data.reference = reference;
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
                if (data.mask.IsValid() || pass == Pass.ReadDepth || !string.IsNullOrEmpty(reference)) builder.AllowPassCulling(false);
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
#if UNITY_EDITOR
            if (ProductionReference != null)
            {
                if (!string.IsNullOrEmpty(d.reference))
                {
                    var reference = d.reference;
                    var referenceSource = d.pass == Pass.ReadDepth ? (Texture)d.target : (Texture)d.src;
                    ctx.cmd.RequestAsyncReadback(referenceSource, 0, result => ProductionReference?.Invoke(reference, result));
                }
                if (d.pass == Pass.DistanceGuide && d.aux.IsValid())
                {
                    referenceHitFormat = ((RenderTexture)d.src).graphicsFormat;
                    referenceDirectionFormat = ((RenderTexture)d.aux).graphicsFormat;
                    ctx.cmd.RequestAsyncReadback((Texture)d.src, 0, result => ProductionReference?.Invoke("hitDistanceRaw", result));
                    ctx.cmd.RequestAsyncReadback((Texture)d.aux, 0, result => ProductionReference?.Invoke("hitDirectionRaw", result));
                }
            }
#endif
            // Copy slot by value: RenderGraph recycles pass data before the callback fires.
            var slot = d.slot;
            if (d.mask.IsValid()) ctx.cmd.RequestAsyncReadback((Texture)d.mask, 0, result => m_Coverage(slot, result));
            if (m_Readback != null && slot != 0)
                ctx.cmd.RequestAsyncReadback((Texture)d.target, 0, result => m_Readback(slot, result));
        }
    }
}

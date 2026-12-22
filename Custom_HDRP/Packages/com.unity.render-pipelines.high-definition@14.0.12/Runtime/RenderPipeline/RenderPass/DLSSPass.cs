using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.HighDefinition
{
    internal partial class DLSSPass
    {
        #region Render Graph Helper

        public struct ViewResourceHandles
        {
            public TextureHandle source;
            public TextureHandle output;
            public TextureHandle depth;
            public TextureHandle motionVectors;
            public TextureHandle biasColorMask;
            public void WriteResources(RenderGraphBuilder builder)
            {
                source = builder.WriteTexture(source);
                output = builder.WriteTexture(output);
                depth = builder.WriteTexture(depth);
                motionVectors = builder.WriteTexture(motionVectors);

                if (biasColorMask.IsValid())
                    biasColorMask = builder.WriteTexture(biasColorMask);
            }
        }

        public struct CameraResourcesHandles
        {
            internal ViewResourceHandles resources;
            internal bool copyToViews;
            internal ViewResourceHandles tmpView0;
            internal ViewResourceHandles tmpView1;
        }

        public static ViewResources GetViewResources(in ViewResourceHandles handles)
        {
            var resources = new ViewResources
            {
                source = (Texture)handles.source,
                output = (Texture)handles.output,
                depth = (Texture)handles.depth,
                motionVectors = (Texture)handles.motionVectors
            };

            resources.biasColorMask = (handles.biasColorMask.IsValid()) ? (Texture)handles.biasColorMask : (Texture)null;

            return resources;
        }

        public static CameraResourcesHandles CreateCameraResources(HDCamera camera, RenderGraph renderGraph, RenderGraphBuilder builder, in ViewResourceHandles resources)
        {
            var camResources = new CameraResourcesHandles();
            camResources.resources = resources;
            camResources.copyToViews = camera.xr.enabled && camera.xr.singlePassEnabled && camera.xr.viewCount > 1;

            if (camResources.copyToViews)
            {
                TextureHandle GetTmpViewXrTex(in TextureHandle handle)
                {
                    if (!handle.IsValid())
                        return TextureHandle.nullHandle;

                    var newTexDesc = renderGraph.GetTextureDesc(handle);
                    newTexDesc.slices = 1;
                    newTexDesc.dimension = TextureDimension.Tex2D;
                    return renderGraph.CreateTexture(newTexDesc);
                }

                void CreateCopyNoXR(in ViewResourceHandles input, out ViewResourceHandles newResources)
                {
                    newResources.source = GetTmpViewXrTex(input.source);
                    newResources.output = GetTmpViewXrTex(input.output);
                    newResources.depth = GetTmpViewXrTex(input.depth);
                    newResources.motionVectors = GetTmpViewXrTex(input.motionVectors);
                    newResources.biasColorMask = GetTmpViewXrTex(input.biasColorMask);
                    newResources.WriteResources(builder);
                }

                CreateCopyNoXR(resources, out camResources.tmpView0);
                CreateCopyNoXR(resources, out camResources.tmpView1);
            }

            return camResources;
        }

        public static CameraResources GetCameraResources(in CameraResourcesHandles handles)
        {
            var camResources = new CameraResources
            {
                resources = GetViewResources(handles.resources),
                copyToViews = handles.copyToViews
            };

            if (camResources.copyToViews)
            {
                camResources.tmpView0 = GetViewResources(handles.tmpView0);
                camResources.tmpView1 = GetViewResources(handles.tmpView1);
            }

            return camResources;
        }

        #endregion

        #region public members, general engine code
        public struct Parameters
        {
            public bool resetHistory;
            public float preExposure;
            public HDCamera hdCamera;
            public GlobalDynamicResolutionSettings drsSettings;
        }

        public struct ViewResources
        {
            public Texture source;
            public Texture output;
            public Texture depth;
            public Texture motionVectors;
            public Texture biasColorMask;
        }

        public struct CameraResources
        {
            internal ViewResources resources;
            internal bool copyToViews;
            internal ViewResources tmpView0;
            internal ViewResources tmpView1;
        }

        internal readonly struct Features
        {
            public readonly bool superResolution;
            public readonly bool rayReconstruction;

            internal Features(bool sr, bool rr)
            {
                superResolution = sr;
                rayReconstruction = rr;
            }
        }

        internal Features features { get; }

        // Existing platform detection must advertise SR only, never RR support.
        public static bool SetupFeature(HDRenderPipelineGlobalSettings pipelineSettings = null)
            => SetupSuperResolution(pipelineSettings);

        internal static Features SetupFeatures(HDRenderPipelineGlobalSettings pipelineSettings = null)
            => new Features(SetupSuperResolution(pipelineSettings), SetupRayReconstruction());

        public static DLSSPass Create(HDRenderPipelineGlobalSettings pipelineSettings = null)
            => new DLSSPass(SetupFeatures(pipelineSettings));

        internal DLSSPass(Features features)
        {
            this.features = features;
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
            if (features.superResolution)
            {
                m_Device = NVIDIA.GraphicsDevice.device;
                m_CommandBuffer = new CommandBuffer();
            }
#endif
        }

        public void BeginFrame(HDCamera hdCamera)
        {
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
            InternalNVIDIABeginFrame(hdCamera);
#endif
        }

        public void SetupDRSScaling(bool enableAutomaticSettings, Camera camera, XRPass xrPass, ref GlobalDynamicResolutionSettings dynamicResolutionSettings)
        {
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
            InternalNVIDIASetupDRSScaling(enableAutomaticSettings, camera, xrPass, ref dynamicResolutionSettings);
#endif
        }

        public void Render(
            DLSSPass.Parameters parameters,
            DLSSPass.CameraResources resources,
            CommandBuffer cmdBuffer)
        {
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
            InternalNVIDIARender(parameters, resources, cmdBuffer);
#endif
        }

        #endregion

        internal abstract class ViewStateBase
        {
            public abstract void Cleanup(CommandBuffer cmdBuffer);
        }

        internal class CameraState<TView> where TView : ViewStateBase, new()
        {
            readonly WeakReference<Camera> m_CamReference = new WeakReference<Camera>(null);
            protected List<TView> m_Views;
            public List<TView> ViewStates => m_Views;
            public ulong LastFrameId { get; set; }

            public void Init(Camera camera) => m_CamReference.SetTarget(camera);
            public bool IsAlive() => m_CamReference.TryGetTarget(out _);

            // Only initialize fresh views. Reinitializing a retained SR view loses its context.
            public bool EnsureViews(int count, CommandBuffer cmdBuffer)
            {
                if (m_Views != null && m_Views.Count == count)
                    return false;

                ReleaseViews(cmdBuffer);
                m_Views = ListPool<TView>.Get();
                for (int i = 0; i < count; ++i)
                    m_Views.Add(GenericPool<TView>.Get());
                return true;
            }

            void ReleaseViews(CommandBuffer cmdBuffer)
            {
                if (m_Views == null)
                    return;

                foreach (var view in m_Views)
                {
                    view.Cleanup(cmdBuffer);
                    GenericPool<TView>.Release(view);
                }
                ListPool<TView>.Release(m_Views);
                m_Views = null;
            }

            public void Cleanup(CommandBuffer cmdBuffer)
            {
                ReleaseViews(cmdBuffer);
                m_CamReference.SetTarget(null);
            }
        }
    }
}

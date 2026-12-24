using System;

namespace UnityEngine.Rendering.HighDefinition
{
    // Standalone recording helper. Shader ownership and graph scheduling stay with the caller.
    internal sealed class RRGuideUnpackPass
    {
        readonly ComputeShader m_Shader;
        readonly int m_Kernel;
        static readonly int s_G0 = Shader.PropertyToID("_GBufferTexture0");
        static readonly int s_G1 = Shader.PropertyToID("_GBufferTexture1");
        static readonly int s_G2 = Shader.PropertyToID("_GBufferTexture2");
        static readonly int s_Valid = Shader.PropertyToID("_RRDeferredValid");
        static readonly int s_View = Shader.PropertyToID("_RRPixelToViewDirWS");
        static readonly int s_Albedo = Shader.PropertyToID("_RRAlbedo");
        static readonly int s_Specular = Shader.PropertyToID("_RRSpecular");
        static readonly int s_Normal = Shader.PropertyToID("_RRNormalRoughness");

        internal RRGuideUnpackPass(ComputeShader shader)
        {
            m_Shader = shader ? shader : throw new ArgumentNullException(nameof(shader));
            m_Kernel = shader.FindKernel("RRGuideUnpack");
        }

        internal void ResolveDeferred(CommandBuffer cmd, Vector2Int size, RenderTargetIdentifier depth,
            RenderTargetIdentifier coverage, RenderTargetIdentifier albedo, RenderTargetIdentifier specular, RenderTargetIdentifier normal)
        {
            int kernel = m_Shader.FindKernel("RRDeferredResolve");
            cmd.SetComputeTextureParam(m_Shader, kernel, Shader.PropertyToID("_RRStencil"), depth, 0, RenderTextureSubElement.Stencil);
            cmd.SetComputeTextureParam(m_Shader, kernel, "_RRCoverage", coverage);
            cmd.SetComputeTextureParam(m_Shader, kernel, s_Albedo, albedo);
            cmd.SetComputeTextureParam(m_Shader, kernel, s_Specular, specular);
            cmd.SetComputeTextureParam(m_Shader, kernel, s_Normal, normal);
            cmd.DispatchCompute(m_Shader, kernel, (size.x + 7) / 8, (size.y + 7) / 8, 1);
        }

#if UNITY_EDITOR
        internal void CaptureOpaqueStencil(CommandBuffer cmd, Vector2Int size, RenderTargetIdentifier depth, RenderTargetIdentifier output)
        {
            int kernel = m_Shader.FindKernel("RROpaqueStencil");
            cmd.SetComputeTextureParam(m_Shader, kernel, Shader.PropertyToID("_RRStencil"), depth, 0, RenderTextureSubElement.Stencil);
            cmd.SetComputeTextureParam(m_Shader, kernel, "_RROpaqueStencil", output);
            cmd.DispatchCompute(m_Shader, kernel, (size.x + 7) / 8, (size.y + 7) / 8, 1);
        }

        internal void CaptureDepthReference(CommandBuffer cmd, Vector2Int size, RenderTargetIdentifier depth, RenderTargetIdentifier output)
        {
            int kernel = m_Shader.FindKernel("RRDepthReference");
            cmd.SetComputeTextureParam(m_Shader, kernel, "_RRDepthReferenceSource", depth);
            cmd.SetComputeTextureParam(m_Shader, kernel, "_RRDepthReference", output);
            cmd.DispatchCompute(m_Shader, kernel, (size.x + 7) / 8, (size.y + 7) / 8, 1);
        }
#endif

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal void ResolveForward(CommandBuffer cmd, Vector2Int size, bool mergeDeferred,
            RenderTargetIdentifier sourceAlbedo, RenderTargetIdentifier sourceSpecular, RenderTargetIdentifier sourceNormal, RenderTargetIdentifier sourceCoverage,
            RenderTargetIdentifier albedo, RenderTargetIdentifier specular, RenderTargetIdentifier normal, RenderTargetIdentifier coverage)
        {
            int kernel = m_Shader.FindKernel(mergeDeferred ? "RRMergeForward" : "RRCopyForward");
            cmd.SetComputeTextureParam(m_Shader, kernel, "_RRForwardAlbedo", sourceAlbedo);
            cmd.SetComputeTextureParam(m_Shader, kernel, "_RRForwardSpecular", sourceSpecular);
            cmd.SetComputeTextureParam(m_Shader, kernel, "_RRForwardNormal", sourceNormal);
            cmd.SetComputeTextureParam(m_Shader, kernel, "_RRForwardCoverage", sourceCoverage);
            cmd.SetComputeTextureParam(m_Shader, kernel, s_Albedo, albedo);
            cmd.SetComputeTextureParam(m_Shader, kernel, s_Specular, specular);
            cmd.SetComputeTextureParam(m_Shader, kernel, s_Normal, normal);
            cmd.SetComputeTextureParam(m_Shader, kernel, "_RRCoverage", coverage);
            cmd.DispatchCompute(m_Shader, kernel, (size.x + 7) / 8, (size.y + 7) / 8, 1);
        }
#endif

        internal void RecordDeferred(CommandBuffer cmd, Vector2Int size, Matrix4x4 view,
            RenderTargetIdentifier g0, RenderTargetIdentifier g1, RenderTargetIdentifier g2,
            RenderTargetIdentifier depth, RenderTargetIdentifier coverage, RenderTargetIdentifier albedo,
            RenderTargetIdentifier specular, RenderTargetIdentifier normal)
        {
            int init = m_Shader.FindKernel("RRDeferredInit");
            int unpack = m_Shader.FindKernel("RRDeferredUnpack");
            void Dispatch(int kernel)
            {
                cmd.SetComputeTextureParam(m_Shader, kernel, "_RRCoverage", coverage);
                cmd.SetComputeTextureParam(m_Shader, kernel, s_Albedo, albedo);
                cmd.SetComputeTextureParam(m_Shader, kernel, s_Specular, specular);
                cmd.SetComputeTextureParam(m_Shader, kernel, s_Normal, normal);
                cmd.DispatchCompute(m_Shader, kernel, (size.x + 7) / 8, (size.y + 7) / 8, 1);
            }
            cmd.SetComputeTextureParam(m_Shader, init, Shader.PropertyToID("_RRStencil"), depth, 0, RenderTextureSubElement.Stencil);
            Dispatch(init);
            cmd.SetComputeMatrixParam(m_Shader, s_View, view);
            cmd.SetComputeTextureParam(m_Shader, unpack, s_G0, g0);
            cmd.SetComputeTextureParam(m_Shader, unpack, s_G1, g1);
            cmd.SetComputeTextureParam(m_Shader, unpack, s_G2, g2);
            Dispatch(unpack);
        }

        // HDRP TextureXR inputs at slice zero; fixed-size G0 UAVs. Requires current camera's
        // ShaderVariablesGlobal (SSS profile) and pixelCoordToViewDirWS at input resolution.
        internal void Record(CommandBuffer cmd, Vector2Int size, Matrix4x4 pixelCoordToViewDirWS,
            RenderTargetIdentifier g0, RenderTargetIdentifier g1, RenderTargetIdentifier g2,
            RenderTargetIdentifier deferredValid, RenderTargetIdentifier albedo,
            RenderTargetIdentifier specular, RenderTargetIdentifier normalRoughness)
        {
            if (size.x <= 0 || size.y <= 0)
                throw new ArgumentOutOfRangeException(nameof(size));
            cmd.SetComputeMatrixParam(m_Shader, s_View, pixelCoordToViewDirWS);
            cmd.SetComputeTextureParam(m_Shader, m_Kernel, s_G0, g0);
            cmd.SetComputeTextureParam(m_Shader, m_Kernel, s_G1, g1);
            cmd.SetComputeTextureParam(m_Shader, m_Kernel, s_G2, g2);
            cmd.SetComputeTextureParam(m_Shader, m_Kernel, s_Valid, deferredValid);
            cmd.SetComputeTextureParam(m_Shader, m_Kernel, s_Albedo, albedo);
            cmd.SetComputeTextureParam(m_Shader, m_Kernel, s_Specular, specular);
            cmd.SetComputeTextureParam(m_Shader, m_Kernel, s_Normal, normalRoughness);
            cmd.DispatchCompute(m_Shader, m_Kernel, (size.x + 7) / 8, (size.y + 7) / 8, 1);
        }
    }
}

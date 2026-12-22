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

Shader "Hidden/HDRP/RRGuideCapture"
{
    SubShader
    {
        Cull Off ZTest Always ZWrite Off
        HLSLINCLUDE
        #pragma target 4.5
        #pragma only_renderers d3d11
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
        #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/HDStencilUsage.cs.hlsl"

        TEXTURE2D_X(_RRSource);
        TEXTURE2D_X(_RRAux);
        TEXTURE2D_X_UINT2(_RRStencil);
        Texture2D<float4> _RRFixed;
        float4 Vert(uint id : SV_VertexID) : SV_POSITION { return GetFullScreenTriangleVertexPosition(id); }

        float4 Snapshot(float4 p : SV_POSITION, out uint mask : SV_Target1) : SV_Target0
        {
            mask = 3u;
            return LOAD_TEXTURE2D_X(_RRSource, uint2(p.xy));
        }
        float2 DepthMotion(float4 p : SV_POSITION, out float depth : SV_Depth, out uint mask : SV_Target1) : SV_Target0
        {
            depth = LOAD_TEXTURE2D_X(_RRSource, uint2(p.xy)).r;
            float2 mv = LOAD_TEXTURE2D_X(_RRAux, uint2(p.xy)).xy;
            mask = mv.x > 1.0 ? 7u : 3u;
            return mv.x > 1.0 ? float2(0, 0) : mv;
        }
        float Difference(float4 p : SV_POSITION) : SV_Target
        {
            return Luminance(LOAD_TEXTURE2D_X(_RRSource, uint2(p.xy)).rgb - _RRFixed.Load(int3(p.xy, 0)).rgb);
        }
        float SssGuide(float4 p : SV_POSITION, out uint mask : SV_Target1) : SV_Target0
        {
            uint stencil = GetStencilValue(LOAD_TEXTURE2D_X(_RRStencil, uint2(p.xy)));
            mask = (stencil & STENCILUSAGE_SUBSURFACE_SCATTERING) != 0 ? 3u : 2u;
            return Difference(p);
        }
        float DistanceGuide(float4 p : SV_POSITION, out uint mask : SV_Target1) : SV_Target0
        {
            float t = LOAD_TEXTURE2D_X(_RRSource, uint2(p.xy)).r;
            // Mixed tracing keeps positive screen hits at w=0; negative w can hold max ray length.
            float w = LOAD_TEXTURE2D_X(_RRAux, uint2(p.xy)).w;
            bool hit = w >= 0 && t > 0 && t < FLT_MAX;
            mask = hit ? 3u : 2u;
            return hit ? t : FLT_MAX;
        }
        float ReadDepth(float4 p : SV_POSITION) : SV_Target { return _RRFixed.Load(int3(p.xy, 0)).r; }
        ENDHLSL
        Pass
        {
            Name "Snapshot"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Snapshot
            ENDHLSL
        }
        Pass
        {
            Name "DepthMotion"
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment DepthMotion
            ENDHLSL
        }
        Pass
        {
            Name "Difference"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Difference
            ENDHLSL
        }
        Pass
        {
            Name "DistanceGuide"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment DistanceGuide
            ENDHLSL
        }
        Pass
        {
            Name "ReadDepth"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment ReadDepth
            ENDHLSL
        }
        Pass
        {
            Name "SssGuide"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment SssGuide
            ENDHLSL
        }
        Pass
        {
            Name "ForwardDefaults"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment ForwardDefaults
            void ForwardDefaults(out float4 albedo : SV_Target0, out float4 specular : SV_Target1,
                                 out float4 normal : SV_Target2, out uint mask : SV_Target3)
            {
                albedo = float4(.5, .5, .5, 1);
                specular = float4(0, 0, 0, 1);
                normal = 0;
                mask = 2u;
            }
            ENDHLSL
        }
        Pass
        {
            Name "GuidePreview"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment GuidePreview
            int _RRChannel;
            float4 _RRJitter;
            float4 GuidePreview(float4 p : SV_POSITION) : SV_Target
            {
                float4 s = _RRFixed.Load(int3(p.xy, 0));
                float3 c = s.rgb;
                if (_RRChannel == 3) c = s.xyz * .5 + .5;
                if (_RRChannel == 4) c = s.aaa;
                if (_RRChannel == 5) c = s.r == FLT_MAX ? float3(1, 0, 1) : log2(1 + s.rrr) / 7;
                if (_RRChannel == 6) c = s.rgb / (1 + s.rgb);
                if (_RRChannel == 7) c = float3(max(-s.r, 0), max(s.r, 0), 0) * 8;
                if (_RRChannel == 8) c = float3(.5 + 8 * s.xy, 0);
                if (_RRChannel == 9) c = sqrt(s.rrr);
                if (_RRChannel == 10) c = float3(.5 + _RRJitter.xy, 0);
                return float4(saturate(c), 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

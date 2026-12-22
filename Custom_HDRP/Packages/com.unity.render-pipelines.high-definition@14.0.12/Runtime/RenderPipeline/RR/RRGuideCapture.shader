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

        TEXTURE2D_X(_RRSource);
        TEXTURE2D_X(_RRAux);
        Texture2D<float4> _RRFixed;
        float4 Vert(uint id : SV_VertexID) : SV_POSITION { return GetFullScreenTriangleVertexPosition(id); }

        float4 Snapshot(float4 p : SV_POSITION) : SV_Target
        {
            return LOAD_TEXTURE2D_X(_RRSource, uint2(p.xy));
        }
        float2 DepthMotion(float4 p : SV_POSITION, out float depth : SV_Depth) : SV_Target
        {
            depth = LOAD_TEXTURE2D_X(_RRSource, uint2(p.xy)).r;
            float2 mv = LOAD_TEXTURE2D_X(_RRAux, uint2(p.xy)).xy;
            return mv.x > 1.0 ? float2(0, 0) : mv;
        }
        float Difference(float4 p : SV_POSITION) : SV_Target
        {
            return Luminance(Snapshot(p).rgb - _RRFixed.Load(int3(p.xy, 0)).rgb);
        }
        float DistanceGuide(float4 p : SV_POSITION) : SV_Target
        {
            float t = Snapshot(p).r;
            // Negative w may carry a positive max-ray-length placeholder. Mixed tracing
            // sets w=0 for a valid screen hit, so keep zero-w positive distances there.
            float w = LOAD_TEXTURE2D_X(_RRAux, uint2(p.xy)).w;
            return w >= 0 && t > 0 && t < FLT_MAX ? t : FLT_MAX;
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
    }
    Fallback Off
}

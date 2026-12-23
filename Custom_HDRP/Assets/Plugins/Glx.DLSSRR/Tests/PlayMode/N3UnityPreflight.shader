Shader "Hidden/Glx/N3UnityPreflight"
{
    SubShader
    {
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            float4 _N3ProbeColor;
            Texture2D<float4> _N3ProbeGlobal;

            float4 Vert(uint id : SV_VertexID) : SV_POSITION
            {
                float2 position = float2((id << 1) & 2, id & 2);
                return float4(position * 2 - 1, 0, 1);
            }

            float4 Frag() : SV_Target
            {
                return _N3ProbeColor * _N3ProbeGlobal.Load(int3(0, 0, 0));
            }
            ENDHLSL
        }
    }
}

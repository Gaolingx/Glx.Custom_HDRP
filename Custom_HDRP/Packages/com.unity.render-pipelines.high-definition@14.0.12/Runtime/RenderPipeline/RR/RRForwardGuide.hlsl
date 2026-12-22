#define SHADERPASS SHADERPASS_FORWARD
#define DECALS_OFF
#define SHADOW_LOW
#define AREA_SHADOW_MEDIUM
#define USE_FPTL_LIGHTLIST
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoopDef.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/ShaderPass/LitSharePass.hlsl"
#if defined(RR_LAYERED_LIT)
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/LayeredLit/LayeredLitData.hlsl"
#else
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/LitData.hlsl"
#endif
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/VertMesh.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RR/RRGuideBRDF.hlsl"

PackedVaryingsType Vert(AttributesMesh mesh)
{
    VaryingsType v;
    v.vmesh = VertMesh(mesh);
    return PackVaryingsType(v);
}

void RRFrag(PackedVaryingsToPS packedInput, out float4 albedo : SV_Target0,
            out float4 specular : SV_Target1, out float4 normal : SV_Target2, out uint mask : SV_Target3
#ifdef _DEPTHOFFSET_ON
            , out float depth : DEPTH_OFFSET_SEMANTIC
#endif
)
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(packedInput);
    FragInputs input = UnpackVaryingsToFragInputs(packedInput);
    PositionInputs pos = GetPositionInput(input.positionSS.xy, _ScreenSize.zw, input.positionSS.z, input.positionSS.w, input.positionRWS.xyz);
    float3 v = GetWorldSpaceNormalizeViewDir(input.positionRWS);
    SurfaceData surface;
    BuiltinData builtin;
    GetSurfaceAndBuiltinData(input, v, pos, surface, builtin);
    BSDFData data = ConvertSurfaceDataToBSDFData(input.positionSS.xy, surface);
    float3 n = normalize(data.normalWS);
    GetPreLightData(v, pos, data);
    float roughness = PerceptualRoughnessToRoughness(data.perceptualRoughness);
    albedo = float4(data.diffuseColor, 1);
    specular = float4(EnvBRDFApprox2(data.fresnel0, roughness * roughness, dot(n, v)), 1);
    normal = float4(n, roughness);
    mask = 3u;
#ifdef _DEPTHOFFSET_ON
    depth = pos.deviceDepth;
#endif
}

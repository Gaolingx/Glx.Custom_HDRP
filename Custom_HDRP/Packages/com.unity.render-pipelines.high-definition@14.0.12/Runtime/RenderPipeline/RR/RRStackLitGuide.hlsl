#include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/VertMesh.hlsl"
#include "RRGuideBRDF.hlsl"

PackedVaryingsType Vert(AttributesMesh mesh)
{
    VaryingsType v;
    v.vmesh = VertMesh(mesh);
    return PackVaryingsType(v);
}

void Frag(PackedVaryingsToPS packedInput, out float4 albedo : SV_Target0,
          out float4 specular : SV_Target1, out float4 normal : SV_Target2,
          out uint mask : SV_Target3)
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(packedInput);
    FragInputs input = UnpackVaryingsToFragInputs(packedInput);
    PositionInputs pos = GetPositionInput(input.positionSS.xy, _ScreenSize.zw, input.positionSS.z, input.positionSS.w, input.positionRWS);
    float3 v = GetWorldSpaceNormalizeViewDir(input.positionRWS);
    SurfaceData surface;
    BuiltinData builtin;
    GetSurfaceAndBuiltinData(input, v, pos, surface, builtin);
    BSDFData data = ConvertSurfaceDataToBSDFData(input.positionSS.xy, surface);
    float3 n = normalize(data.normalWS);
    float roughness = PerceptualRoughnessToRoughness(data.perceptualRoughnessA);
    albedo = float4(data.diffuseColor, 1);
    specular = float4(EnvBRDFApprox2(data.fresnel0, roughness * roughness, dot(n, v)), 1);
    normal = float4(n, roughness);
    mask = 3u;
}

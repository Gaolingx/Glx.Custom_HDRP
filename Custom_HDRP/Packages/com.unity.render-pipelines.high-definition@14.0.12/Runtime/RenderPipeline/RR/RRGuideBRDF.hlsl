// DLSS-RR Integration Guide 4.2.1, Ray Tracing Gems ch. 32 rational fit.
float3 EnvBRDFApprox2(float3 f0, float alpha, float NoV)
{
    float v = abs(NoV);
    float3 x = float3(1, v, v*v*v);
    float3 y = float3(1, alpha, alpha*alpha*alpha);
    const float2x2 b = float2x2(0.99044, -1.28514, 1.29678, -0.755907);
    const float3x3 bd = float3x3(1, 2.92338, 59.4188, 20.3225, -27.0302, 222.592, 121.563, 626.13, 316.627);
    const float2x2 s = float2x2(0.0365463, 3.32707, 9.0632, -9.04756);
    const float3x3 sd = float3x3(1, 3.59685, -1.36772, 9.04401, -16.3174, 9.22949, 5.56589, 19.7886, -20.2123);
    float bias = dot(mul(b, x.xy), y.xy) / dot(mul(bd, x), y);
    float scale = dot(mul(s, x.xy), y.xy) / dot(mul(sd, float3(1, v*v, x.z)), y);
    return f0 * max(0, scale) + max(0, bias * saturate(f0.g * 50));
}

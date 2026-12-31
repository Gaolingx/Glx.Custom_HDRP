#ifndef UNITY_RAYTRACING_SAMPLING_INCLUDED
#define UNITY_RAYTRACING_SAMPLING_INCLUDED

Texture2D<float>  _OwenScrambledTexture;
Texture2D<float>  _ScramblingTileXSPP;
Texture2D<float>  _RankingTileXSPP;
Texture2D<float2> _ScramblingTexture;

// Reserve high stream ranges beyond the shadow light-index lanes.
static const uint RR_SAMPLE_STREAM_AO = 0x4000u;
static const uint RR_SAMPLE_STREAM_SSS = 0x8000u;

// PCG3D keeps retries and extra effect streams separate from the viewport coordinates.
float2 RRDirectionSample(uint2 pixel, uint frame, uint effect, uint attempt, uint stream = 0u)
{
    uint3 v = uint3(pixel.x | (attempt << 16u), pixel.y | (stream << 16u), frame ^ effect) * 1664525u + 1013904223u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    return (float2(v.xy >> 16u) + 0.5) * (1.0 / 65536.0);
}

float ScramblingValueFloat(uint2 pixelCoord)
{
    pixelCoord = pixelCoord & 255;
    return _ScramblingTexture[uint2(pixelCoord.x, pixelCoord.y)].x;
}

float2 ScramblingValueFloat2(uint2 pixelCoord)
{
    pixelCoord = pixelCoord & 255;
    return _ScramblingTexture[uint2(pixelCoord.x, pixelCoord.y)].xy;
}

uint ScramblingValueUInt(uint2 pixelCoord)
{
    pixelCoord = pixelCoord & 255;
    return clamp((uint)(_ScramblingTexture[uint2(pixelCoord.x, pixelCoord.y)].x * 256.0), 0, 255);
}

uint2 ScramblingValueUInt2(uint2 pixelCoord)
{
    pixelCoord = pixelCoord & 255;
    return clamp((uint2)(_ScramblingTexture[uint2(pixelCoord.x, pixelCoord.y)] * 256.0), uint2(0,0), uint2(255, 255));
}

// Wrapper to sample the scrambled low Low-Discrepancy sequence (returns a float)
float GetLDSequenceSampleFloat(uint sampleIndex, uint sampleDimension)
{
    // Make sure arguments are in the right range
    sampleIndex = sampleIndex & 255;
    // sampleDimension = sampleDimension & 255;

    // Fetch the sequence value and return it
    return _OwenScrambledTexture[uint2(sampleDimension, sampleIndex)];
}

// Wrapper to sample the scrambled low Low-Discrepancy sequence (returns an unsigned int)
uint GetLDSequenceSampleUInt(uint sampleIndex, uint sampleDimension)
{
    // Make sure arguments are in the right range
    sampleIndex = sampleIndex & 255;
    // sampleDimension = sampleDimension & 255;

    // Fetch the sequence value and return it
    return clamp((uint)(_OwenScrambledTexture[uint2(sampleDimension, sampleIndex)] * 256.0), 0, 255);
}

// This is an implementation of the method from the paper
// "A Low-Discrepancy Sampler that Distributes Monte Carlo Errors as a Blue Noise in Screen Space" by Heitz et al.
float GetBNDSequenceSample(uint2 pixelCoord, uint sampleIndex, uint sampleDimension)
{
    // wrap arguments
    pixelCoord = pixelCoord & 127;
    sampleIndex = sampleIndex & 255;
    sampleDimension = sampleDimension & 255;

    // xor index based on optimized ranking
    uint rankingIndex = (pixelCoord.x + pixelCoord.y * 128) * 8 + (sampleDimension & 7);
    uint rankedSampleIndex = sampleIndex ^ clamp((uint)(_RankingTileXSPP[uint2(rankingIndex & 127, rankingIndex / 128)] * 256.0), 0, 255);

    // fetch value in sequence
    uint value = clamp((uint)(_OwenScrambledTexture[uint2(sampleDimension, rankedSampleIndex.x)] * 256.0), 0, 255);

    // If the dimension is optimized, xor sequence value based on optimized scrambling
    uint scramblingIndex = (pixelCoord.x + pixelCoord.y * 128) * 8 + (sampleDimension & 7);
    float scramblingValue = min(_ScramblingTileXSPP[uint2(scramblingIndex & 127, scramblingIndex / 128)], 0.999);
    value = value ^ uint(scramblingValue * 256.0);

    // Convert to float (to avoid the same 1/256th quantization everywhere, we jitter by the pixel scramblingValue)
    return (scramblingValue + value) / 256.0;
}

static const uint RR_QUALITY_GI_SAMPLE_BIT = 0x80000000u;
static const uint RR_QUALITY_GI_FRAME_MASK = 0x03ffffffu;

// Preserve the shared ray payload layout: bit 31 tags RR, with 26 frame bits and five sample-ordinal bits (Quality GI supports up to 32 samples).
uint PackRRQualityGISample(uint frame, uint ordinal)
{
    return RR_QUALITY_GI_SAMPLE_BIT | ((frame & RR_QUALITY_GI_FRAME_MASK) << 5u) | (ordinal & 31u);
}

float2 IndirectRayDirectionSample(uint2 pixel, uint index, uint depth)
{
    float2 result;
    [branch] if ((index & RR_QUALITY_GI_SAMPLE_BIT) != 0u)
        result = RRDirectionSample(pixel, (index >> 5u) & RR_QUALITY_GI_FRAME_MASK, 0x47495152u, index & 31u, depth);
    else
        result = float2(GetBNDSequenceSample(pixel, index, depth * 2u), GetBNDSequenceSample(pixel, index, depth * 2u + 1u));
    return result;
}

#endif // UNITY_RAYTRACING_SAMPLING_INCLUDED

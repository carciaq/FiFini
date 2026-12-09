// Material inputs of Fifini/Shaded, shared by every pass (same UnityPerMaterial layout → SRP Batcher compatible).
// Property names match URP Lit, so a Lit material can switch to Fifini/Shaded and keep its values.
#ifndef FIFINI_SHADED_INPUT_INCLUDED
#define FIFINI_SHADED_INPUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    half4 _BaseColor;
    half4 _EmissionColor;
    half _BumpScale;
    half _Smoothness;
    half _Metallic;
    half _Cutoff;
CBUFFER_END

TEXTURE2D(_BaseMap);        SAMPLER(sampler_BaseMap);
TEXTURE2D(_BumpMap);        SAMPLER(sampler_BumpMap);
TEXTURE2D(_EmissionMap);    SAMPLER(sampler_EmissionMap);

half4 FifiniShadedAlbedoAlpha(float2 uv)
{
    return SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv) * _BaseColor;
}

void FifiniShadedAlphaClip(half alpha)
{
#if defined(_ALPHATEST_ON)
    clip(alpha - _Cutoff);
#endif
}

// Tangent-space normal from the normal map. The default "bump" texture decodes to (0, 0, 1), so meshes without a
// normal map (or without tangents) keep their vertex normal.
half3 FifiniShadedNormalTS(float2 uv)
{
    return UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv), _BumpScale);
}

half3 FifiniShadedEmission(float2 uv)
{
    return SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, uv).rgb * _EmissionColor.rgb;
}

#endif

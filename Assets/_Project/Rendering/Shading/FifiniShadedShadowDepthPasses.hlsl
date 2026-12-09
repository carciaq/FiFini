// ShadowCaster, DepthOnly and DepthNormals passes of Fifini/Shaded (DepthNormals feeds URP's SSAO).
// Include after FifiniShadedInput.hlsl. The ShadowCaster pass defines FIFINI_SHADOW_CASTER_PASS first.
#ifndef FIFINI_SHADED_SHADOW_DEPTH_PASSES_INCLUDED
#define FIFINI_SHADED_SHADOW_DEPTH_PASSES_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

struct FifiniDepthAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 uv         : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct FifiniDepthVaryings
{
    float4 positionCS : SV_POSITION;
    float2 uv         : TEXCOORD0;
    half3  normalWS   : TEXCOORD1;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

#if defined(FIFINI_SHADOW_CASTER_PASS)
// Set by URP for the light being rendered into the shadow map.
float3 _LightDirection;
float3 _LightPosition;
#endif

FifiniDepthVaryings FifiniDepthVert(FifiniDepthAttributes v)
{
    FifiniDepthVaryings o = (FifiniDepthVaryings)0;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_TRANSFER_INSTANCE_ID(v, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
    o.normalWS = TransformObjectToWorldNormal(v.normalOS);

#if defined(FIFINI_SHADOW_CASTER_PASS)
    float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
  #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
  #else
    float3 lightDirectionWS = _LightDirection;
  #endif
    float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, o.normalWS, lightDirectionWS));
  #if UNITY_REVERSED_Z
    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
  #else
    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
  #endif
    o.positionCS = positionCS;
#else
    o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
#endif
    return o;
}

half4 FifiniShadowFrag(FifiniDepthVaryings i) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);
    FifiniShadedAlphaClip(FifiniShadedAlbedoAlpha(i.uv).a);
    return 0;
}

half FifiniDepthFrag(FifiniDepthVaryings i) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    FifiniShadedAlphaClip(FifiniShadedAlbedoAlpha(i.uv).a);
    return i.positionCS.z;
}

half4 FifiniDepthNormalsFrag(FifiniDepthVaryings i, FRONT_FACE_TYPE isFrontFace : FRONT_FACE_SEMANTIC) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    FifiniShadedAlphaClip(FifiniShadedAlbedoAlpha(i.uv).a);
    half3 n = NormalizeNormalPerPixel(i.normalWS) * IS_FRONT_VFACE(isFrontFace, 1.0h, -1.0h);
#if defined(_GBUFFER_NORMALS_OCT)
    float2 octNormalWS = PackNormalOctQuadEncode(n);
    float2 remapped = saturate(octNormalWS * 0.5 + 0.5);
    return half4(PackFloat2To888(remapped), 0.0);
#else
    return half4(n, 0.0);
#endif
}

#endif

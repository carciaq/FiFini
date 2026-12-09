// Shared lighting + passes for B4's procedural scene shaders (pitch ground, stands).
// Lighting goes through B5's FifiniShadeSurface() (CONTRACTS § 6): PBR (UniversalFragmentPBR, identical to URP Lit)
// when no shading keyword is set, Blinn-Phong for FIFINI_SHADING_FLAT / GOURAUD / PHONG. Flat mode uses the face
// normal; Gouraud uses the per-pixel model here (no per-vertex varyings in these passes), which looks the same on
// these large, flat, low-curvature surfaces. Forward passes must declare
//   #pragma multi_compile _ FIFINI_SHADING_FLAT FIFINI_SHADING_GOURAUD FIFINI_SHADING_PHONG
//
// Usage in a .shader pass:
//   1. #include this file's dependencies via the shader's own Input file, which must
//      - #include "FifiniSceneLit.hlsl" first,
//      - declare CBUFFER_START(UnityPerMaterial) ... CBUFFER_END,
//      - define  FifiniSurface FifiniGetSurface(FifiniSceneVaryings i)
//   2. #include "FifiniScenePasses.hlsl" and use the vertex/fragment functions it provides.
#ifndef FIFINI_SCENE_LIT_INCLUDED
#define FIFINI_SCENE_LIT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/_Project/Rendering/Shading/ShadingLighting.hlsl"

struct FifiniSceneAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 uv         : TEXCOORD0;
    half4  color      : COLOR;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct FifiniSceneVaryings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    float2 uv         : TEXCOORD2;
    half4  color      : TEXCOORD3;
    half   fogFactor  : TEXCOORD4;
    UNITY_VERTEX_OUTPUT_STEREO
};

struct FifiniSurface
{
    half3 albedo;
    half  metallic;
    half  smoothness;
    half  occlusion;
    half3 emission;
};

FifiniSurface FifiniDefaultSurface()
{
    FifiniSurface s;
    s.albedo = half3(0.5, 0.5, 0.5);
    s.metallic = 0;
    s.smoothness = 0.3;
    s.occlusion = 1;
    s.emission = half3(0, 0, 0);
    return s;
}

half4 FifiniShadeScene(FifiniSceneVaryings i, FifiniSurface s, half3 normalWS)
{
    InputData inputData = (InputData)0;
    inputData.positionWS = i.positionWS;
    inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
    normalWS = FifiniShadingNormal(i.positionWS, inputData.viewDirectionWS, normalWS);   // face normal in Flat mode
    inputData.normalWS = normalWS;
#if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
    inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
#else
    inputData.shadowCoord = float4(0, 0, 0, 0);
#endif
    inputData.fogCoord = i.fogFactor;
    inputData.vertexLighting = half3(0, 0, 0);
    inputData.bakedGI = SampleSH(normalWS);
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
    inputData.shadowMask = half4(1, 1, 1, 1);

    SurfaceData surface = (SurfaceData)0;
    surface.albedo = s.albedo;
    surface.metallic = s.metallic;
    surface.specular = half3(0, 0, 0);
    surface.smoothness = s.smoothness;
    surface.occlusion = s.occlusion;
    surface.emission = s.emission;
    surface.alpha = 1;
    surface.normalTS = half3(0, 0, 1);

    half4 color = FifiniShadeSurface(inputData, surface);
    color.rgb = MixFog(color.rgb, inputData.fogCoord);
    color.a = 1;
    return color;
}

// Signed distance helpers (2D)
float FifiniSdSegment(float2 p, float2 a, float2 b)
{
    float2 pa = p - a, ba = b - a;
    float t = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
    return length(pa - ba * t);
}

#endif

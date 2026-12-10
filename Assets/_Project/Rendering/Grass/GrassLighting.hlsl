// Grass lighting shared by the blade and shell shaders. Requires URP's Lighting.hlsl.
// Shading modes (CONTRACTS § 6): global keywords FIFINI_SHADING_FLAT / _GOURAUD / _PHONG; none = PBR-like
// (this file's full model: wrapped diffuse + translucency + sheen + root AO).
// Additional lights (spot/point, e.g. the floodlights) come from global arrays uploaded by
// Fifini.Runtime.Grass.GrassAdditionalLights: the grass is a procedural draw, which gets no per-object light list
// from URP's Forward renderer. Same attenuation formulas as URP; no shadows from these lights.
#ifndef FIFINI_GRASS_LIGHTING_INCLUDED
#define FIFINI_GRASS_LIGHTING_INCLUDED

#include "Assets/_Project/Rendering/Shared/FifiniPitchLines.hlsl"

CBUFFER_START(UnityPerMaterial)
    half4 _BaseColor;           // root colour
    half4 _TipColor;
    half4 _DryColor;            // colour variation target
    half4 _TranslucencyColor;
    half _ColorVariation;
    half _RootAO;               // AO at the root (0 = black, 1 = none)
    half _Translucency;
    half _SheenStrength;
    half _SheenPower;
    half _Wrap;                 // diffuse wrap for thin, two-sided blades
CBUFFER_END

half3 FifiniGrassAlbedo(float h, float colorVariation)
{
    half3 c = lerp(_BaseColor.rgb, _TipColor.rgb, saturate(h));
    return lerp(c, _DryColor.rgb, saturate(colorVariation) * _ColorVariation);
}

// Painted pitch lines: blades growing on a marking carry the paint (same field as the pitch ground, via the globals
// uploaded by Fifini.Runtime.Shared.PitchLineGlobals). Tips keep a little of their own colour.
half3 FifiniGrassAlbedoAt(float h, float colorVariation, float3 positionWS)
{
    half3 c = FifiniGrassAlbedo(h, colorVariation);
    float lineMask = FifiniPitchLineMaskGlobal(positionWS.xz, 0.03);
    if (lineMask <= 0.0) return c;
    half3 paint = (half3)(_FifiniPitchLineColor.rgb * _FifiniPitchLineParams3.z) * (0.8h + 0.2h * (half)saturate(h));
    return lerp(c, paint, (half)(lineMask * (0.95 - 0.25 * saturate(h))));
}

half FifiniGrassAO(float h)
{
    return lerp(_RootAO, 1.0h, saturate(pow(saturate(h), 0.7)));
}

// Direct (unshadowed) part and ambient part, separated so Gouraud can light per vertex and still
// receive per-pixel shadows.
void FifiniGrassLightTerms(half3 albedo, half3 N, half3 V, float h, half3 lightDir, half3 lightColor,
                           bool full, out half3 direct, out half3 ambient)
{
    half NdotL = dot(N, lightDir);
    half diffuse = full ? saturate((NdotL + _Wrap) / (1.0h + _Wrap)) : saturate(NdotL);
    direct = albedo * diffuse * lightColor;

    half3 H = normalize(lightDir + V);
    half spec = pow(saturate(dot(N, H)), full ? _SheenPower : 32.0h);
    direct += spec * (full ? _SheenStrength : 0.15h) * lightColor * (full ? saturate(h * 1.5h) : 1.0h);

    if (full)
    {
        // Light passing through the thin blade when looking toward the sun, stronger toward the tip.
        half backLit = pow(saturate(dot(V, -lightDir)), 4.0h);
        half through = saturate(-NdotL * 0.5h + 0.5h);
        direct += _TranslucencyColor.rgb * albedo * lightColor * backLit * through * _Translucency * saturate(h);
    }

    ambient = albedo * SampleSH(N);
}

#define FIFINI_GRASS_MAX_LIGHTS 8   // keep in sync with GrassAdditionalLights.MaxLights
float  _FifiniGrassLightCount;
float4 _FifiniGrassLightPosition[FIFINI_GRASS_MAX_LIGHTS];   // xyz position, w = 1 / range²
float4 _FifiniGrassLightColor[FIFINI_GRASS_MAX_LIGHTS];      // rgb linear colour × intensity
float4 _FifiniGrassLightDirection[FIFINI_GRASS_MAX_LIGHTS];  // xyz spot direction (toward the light)
float4 _FifiniGrassLightSpot[FIFINI_GRASS_MAX_LIGHTS];       // x, y: spot attenuation scale and offset

// Direct light from the uploaded spot/point lights, with URP's smooth distance and spot attenuation.
half3 FifiniGrassAdditionalLights(half3 albedo, half3 N, half3 V, float3 positionWS, float h, bool full)
{
    half3 sum = half3(0.0h, 0.0h, 0.0h);
    int count = (int)min(_FifiniGrassLightCount, (float)FIFINI_GRASS_MAX_LIGHTS);
    [loop] for (int k = 0; k < count; k++)
    {
        float3 toLight = _FifiniGrassLightPosition[k].xyz - positionWS;
        float distSqr = max(dot(toLight, toLight), 1e-4);
        half3 L = (half3)(toLight * rsqrt(distSqr));

        float factor = distSqr * _FifiniGrassLightPosition[k].w;
        float smoothFalloff = saturate(1.0 - factor * factor);
        float atten = smoothFalloff * smoothFalloff / distSqr;

        float spot = saturate(dot(_FifiniGrassLightDirection[k].xyz, (float3)L) * _FifiniGrassLightSpot[k].x
                              + _FifiniGrassLightSpot[k].y);
        atten *= spot * spot;
        if (atten <= 0.0) continue;

        half3 direct, ambientUnused;
        FifiniGrassLightTerms(albedo, N, V, h, L, (half3)(_FifiniGrassLightColor[k].rgb * atten), full,
                              direct, ambientUnused);
        sum += direct;
    }
    return sum;
}

half3 FifiniGrassShade(half3 albedo, half3 N, half3 V, float3 positionWS, float h)
{
    Light light = GetMainLight(TransformWorldToShadowCoord(positionWS));
    half shadow = light.shadowAttenuation * light.distanceAttenuation;
    half3 direct, ambient;
#if defined(FIFINI_SHADING_FLAT) || defined(FIFINI_SHADING_PHONG) || defined(FIFINI_SHADING_GOURAUD)
    const bool full = false;
#else
    const bool full = true;
#endif
    FifiniGrassLightTerms(albedo, N, V, h, light.direction, light.color, full, direct, ambient);
    half3 other = FifiniGrassAdditionalLights(albedo, N, V, positionWS, h, full);
    return (direct * shadow + other + ambient) * FifiniGrassAO(h);
}

half4 FifiniPackDepthNormal(half3 normalWS)
{
#if defined(_GBUFFER_NORMALS_OCT)
    float2 octNormalWS = PackNormalOctQuadEncode(normalWS);
    float2 remapped = saturate(octNormalWS * 0.5 + 0.5);
    return half4(PackFloat2To888(remapped), 0.0);
#else
    return half4(NormalizeNormalPerPixel(normalWS), 0.0);
#endif
}

#endif

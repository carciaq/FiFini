// Grass lighting shared by the blade and shell shaders. Requires URP's Lighting.hlsl.
// Shading modes (CONTRACTS § 6): global keywords FIFINI_SHADING_FLAT / _GOURAUD / _PHONG; none = PBR-like
// (this file's full model: wrapped diffuse + translucency + sheen + root AO). B5 can replace
// FifiniGrassShade with its own lighting functions without touching the geometry code.
#ifndef FIFINI_GRASS_LIGHTING_INCLUDED
#define FIFINI_GRASS_LIGHTING_INCLUDED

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

half3 FifiniGrassShade(half3 albedo, half3 N, half3 V, float3 positionWS, float h)
{
    Light light = GetMainLight(TransformWorldToShadowCoord(positionWS));
    half shadow = light.shadowAttenuation * light.distanceAttenuation;
    half3 direct, ambient;
#if defined(FIFINI_SHADING_FLAT) || defined(FIFINI_SHADING_PHONG) || defined(FIFINI_SHADING_GOURAUD)
    FifiniGrassLightTerms(albedo, N, V, h, light.direction, light.color, false, direct, ambient);
#else
    FifiniGrassLightTerms(albedo, N, V, h, light.direction, light.color, true, direct, ambient);
#endif
    return (direct * shadow + ambient) * FifiniGrassAO(h);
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

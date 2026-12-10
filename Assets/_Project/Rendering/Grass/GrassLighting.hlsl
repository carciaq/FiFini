// Material inputs and lighting of the shell grass (Fifini/GrassShell). Requires URP's Core.hlsl and Lighting.hlsl.
// One lighting model: wrapped diffuse + translucency + sheen + root AO, main light with shadows, URP's additional
// lights (Forward renderer: the per-object light list of the grass MeshRenderer) and spherical-harmonics ambient.
// The grass carries the pitch ground's mowing stripes (same formula as PitchGroundInput.hlsl; the stripe values are
// copied from the pitch material by Fifini.Runtime.Grass.GrassSystem) and the painted lines (shared distance field).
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
    float _ShellHeight;         // height of the top shell, m
    float _ShellCount;          // number of layers (decorrelates the far dither)
    float _StrandsPerMetre;
    float _ShellFadeDistance;   // camera distance where the strands have faded out, m
    float _StripeWidth;
    float _StripeContrast;
    float _StripeViewDependence;
    float _CrossStripes;
CBUFFER_END

half3 FifiniGrassAlbedo(float h, float colorVariation)
{
    half3 c = lerp(_BaseColor.rgb, _TipColor.rgb, saturate(h));
    return lerp(c, _DryColor.rgb, saturate(colorVariation) * _ColorVariation);
}

// Mowing stripes, as on the pitch ground (bands parallel to the goal line, view dependent).
half FifiniGrassStripeFactor(float3 positionWS)
{
    float2 p = positionWS.xz;
    float stripeW = max(_StripeWidth, 0.1);
    float band = floor(p.y / stripeW);
    float sz = frac(band * 0.5) < 0.25 ? 1.0 : -1.0;
    float bandX = floor(p.x / stripeW + 0.5);
    float sx = frac(bandX * 0.5) < 0.25 ? 1.0 : -1.0;
    float sgn = lerp(sz, sz * sx, _CrossStripes);
    float3 toCam = _WorldSpaceCameraPos - positionWS;
    float2 toCamXZ = toCam.xz / max(length(toCam), 1e-3);
    float leanSign = -sgn * toCamXZ.y;
    float stripe = lerp(sgn, leanSign * 1.6, _StripeViewDependence);
    float onPitch = 1.0 - smoothstep(0.0, 0.25, -p.y - 0.06);     // no stripes behind the goal line
    return (half)(1.0 + _StripeContrast * stripe * onPitch);
}

// Albedo of a strand: root → tip gradient, colour variation, mowing stripes, and the paint of the pitch lines
// (same field as the pitch ground, via the globals uploaded by Fifini.Runtime.Shared.PitchLineGlobals).
half3 FifiniGrassAlbedoAt(float h, float colorVariation, float3 positionWS)
{
    half3 c = FifiniGrassAlbedo(h, colorVariation) * FifiniGrassStripeFactor(positionWS);
    float lineMask = FifiniPitchLineMaskGlobal(positionWS.xz, 0.03);
    if (lineMask <= 0.0) return c;
    half3 paint = (half3)(_FifiniPitchLineColor.rgb * _FifiniPitchLineParams3.z) * (0.8h + 0.2h * (half)saturate(h));
    return lerp(c, paint, (half)(lineMask * (0.95 - 0.25 * saturate(h))));
}

half FifiniGrassAO(float h)
{
    return lerp(_RootAO, 1.0h, saturate(pow(saturate(h), 0.7)));
}

// Direct light of one light (lightColor includes attenuation and shadow).
half3 FifiniGrassDirect(half3 albedo, half3 N, half3 V, float h, half3 lightDir, half3 lightColor)
{
    half NdotL = dot(N, lightDir);
    half diffuse = saturate((NdotL + _Wrap) / (1.0h + _Wrap));
    half3 color = albedo * diffuse * lightColor;

    half3 H = (half3)normalize(float3(lightDir) + float3(V));
    half sheen = pow(saturate(dot(N, H)), _SheenPower);
    color += sheen * _SheenStrength * lightColor * saturate(h * 1.5h);

    // Light passing through the thin blades when looking toward the light, stronger toward the tip.
    half backLit = pow(saturate(dot(V, -lightDir)), 4.0h);
    half transmitted = saturate(-NdotL * 0.5h + 0.5h);
    color += _TranslucencyColor.rgb * albedo * lightColor * backLit * transmitted * _Translucency * saturate(h);
    return color;
}

half3 FifiniGrassShade(half3 albedo, half3 N, half3 V, float3 positionWS, float h)
{
    Light mainLight = GetMainLight(TransformWorldToShadowCoord(positionWS));
    half3 color = FifiniGrassDirect(albedo, N, V, h, mainLight.direction,
                                    mainLight.color * (mainLight.distanceAttenuation * mainLight.shadowAttenuation));
#if defined(_ADDITIONAL_LIGHTS)
    // Forward renderer: per-object light list (limited by the URP asset's per-object limit). No shadows.
    uint additionalCount = GetAdditionalLightsCount();
    for (uint lightIndex = 0u; lightIndex < additionalCount; ++lightIndex)
    {
        Light other = GetAdditionalLight(lightIndex, positionWS);
        color += FifiniGrassDirect(albedo, N, V, h, other.direction, other.color * other.distanceAttenuation);
    }
#endif
    color += albedo * SampleSH(N);
    return color * FifiniGrassAO(h);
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

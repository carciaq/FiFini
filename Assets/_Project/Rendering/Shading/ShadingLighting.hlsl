// FiFini shading evolution (CONTRACTS.md § 6): Flat → Gouraud → Phong → PBR, selected by the global keywords
//   FIFINI_SHADING_FLAT     face normal from screen-space derivatives, Blinn-Phong per pixel
//   FIFINI_SHADING_GOURAUD  Blinn-Phong evaluated per vertex and interpolated (shadows still sampled per pixel)
//   FIFINI_SHADING_PHONG    Blinn-Phong per pixel with the interpolated (normal-mapped) normal
//   (none)                  PBR: URP's UniversalFragmentPBR, identical to URP Lit
// Set from SimSettings.Shading by Fifini.Runtime.Shading.ShadingModeSwitcher.
//
// Reusable by any URP shader (grass, net, cloth, pitch). Include Core.hlsl and Lighting.hlsl first, and add to the
// forward pass:
//     #pragma multi_compile _ FIFINI_SHADING_FLAT FIFINI_SHADING_GOURAUD FIFINI_SHADING_PHONG
//
// Typical use in a fragment shader that only has per-pixel data:
//     half3 n = FifiniShadingNormal(positionWS, viewDirWS, smoothNormalWS);   // face normal in Flat mode
//     InputData inputData = ...;  inputData.normalWS = n;
//     half4 color = FifiniShadeSurface(inputData, surfaceData);             // PBR or Blinn-Phong
// True Gouraud needs two varyings: compute FifiniComputeVertexLight() in the vertex shader and combine it with
// FifiniShadeGouraud() in the fragment shader (see FifiniShaded.shader). Shaders that can't add varyings get the
// per-pixel Blinn-Phong model in Gouraud mode from FifiniShadeSurface().
#ifndef FIFINI_SHADING_LIGHTING_INCLUDED
#define FIFINI_SHADING_LIGHTING_INCLUDED

#if defined(FIFINI_SHADING_FLAT) || defined(FIFINI_SHADING_GOURAUD) || defined(FIFINI_SHADING_PHONG)
    #define FIFINI_SHADING_CLASSIC 1
#endif

// ---------------------------------------------------------------------------------------------------------------
// Material for the classic (Blinn-Phong) models, derived from the metallic workflow so one material looks
// consistent in every mode: dielectrics get a 4 % white highlight, metals tint the highlight with their colour.
struct FifiniShadingSurface
{
    half3 diffuse;      // diffuse reflectance (albedo × (1 − metallic))
    half3 specular;     // specular colour k_s
    half  shininess;    // Blinn-Phong exponent n
    half  occlusion;    // ambient occlusion (material)
    half3 emission;
    half  alpha;
};

// Smoothness 0..1 → Blinn-Phong exponent 2..2048 (same mapping as URP's Simple Lit).
half FifiniShininess(half smoothness)
{
    return exp2(10.0h * saturate(smoothness) + 1.0h);
}

FifiniShadingSurface FifiniShadingSurfaceFromMetallic(half3 baseColor, half metallic, half smoothness, half occlusion,
                                                      half3 emission, half alpha)
{
    FifiniShadingSurface s;
    metallic = saturate(metallic);
    s.diffuse = baseColor * (1.0h - metallic);
    s.specular = lerp(half3(0.04h, 0.04h, 0.04h), baseColor, metallic);
    s.shininess = FifiniShininess(smoothness);
    s.occlusion = occlusion;
    s.emission = emission;
    s.alpha = alpha;
    return s;
}

FifiniShadingSurface FifiniShadingSurfaceFromSurfaceData(SurfaceData d)
{
    return FifiniShadingSurfaceFromMetallic(d.albedo, d.metallic, d.smoothness, d.occlusion, d.emission, d.alpha);
}

// ---------------------------------------------------------------------------------------------------------------
// Normals

// Face normal of the triangle being rasterised, from the screen-space derivatives of the world position (fragment
// shaders only). Oriented toward the viewer, so it also works on double-sided geometry.
half3 FifiniFlatNormal(float3 positionWS, half3 viewDirWS)
{
    float3 n = normalize(cross(ddx(positionWS), ddy(positionWS)));
    return dot(n, viewDirWS) < 0.0 ? (half3)(-n) : (half3)n;
}

// The normal to light with in the current mode: the face normal in Flat mode, the smooth one otherwise.
half3 FifiniShadingNormal(float3 positionWS, half3 viewDirWS, half3 smoothNormalWS)
{
#if defined(FIFINI_SHADING_FLAT)
    return FifiniFlatNormal(positionWS, viewDirWS);
#else
    return smoothNormalWS;
#endif
}

// ---------------------------------------------------------------------------------------------------------------
// Blinn-Phong for one light. lightColor already includes attenuation. Accumulates diffuse (N·L) and specular
// ((N·H)^n, only on the lit side) separately so they can be multiplied by the diffuse and specular colours.
void FifiniBlinnPhong(half3 lightDir, half3 lightColor, half3 N, half3 V, half shininess,
                      inout half3 diffuse, inout half3 specular)
{
    half NdotL = saturate(dot(N, lightDir));
    diffuse += lightColor * NdotL;
    half3 H = SafeNormalize(float3(lightDir) + float3(V));
    half NdotH = saturate(dot(N, H));
    half lit = NdotL > 0.0h ? 1.0h : 0.0h;
    specular += lightColor * (pow(NdotH, shininess) * lit);
}

// Screen-space ambient occlusion (URP SSAO renderer feature), split like URP does: indirect AO darkens the
// ambient term, direct AO (DirectLightingStrength) the lights.
void FifiniAmbientOcclusion(float2 normalizedScreenSpaceUV, half materialOcclusion, out half indirectAO, out half directAO)
{
    indirectAO = materialOcclusion;
    directAO = 1.0h;
#if defined(_SCREEN_SPACE_OCCLUSION)
    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(normalizedScreenSpaceUV);
    indirectAO *= ao.indirectAmbientOcclusion;
    directAO = ao.directAmbientOcclusion;
#endif
}

// ---------------------------------------------------------------------------------------------------------------
// Per-pixel Blinn-Phong (Flat and Phong modes): main light with shadows, additional lights (Forward and Forward+),
// per-vertex additional lights when the URP asset uses them, spherical-harmonics ambient, SSAO, emission.
// The parameter must be named inputData: URP's Forward+ light loop macro reads it.
half3 FifiniShadeClassic(InputData inputData, FifiniShadingSurface s)
{
    half3 N = inputData.normalWS;
    half3 V = inputData.viewDirectionWS;
    half indirectAO, directAO;
    FifiniAmbientOcclusion(inputData.normalizedScreenSpaceUV, s.occlusion, indirectAO, directAO);

    half3 diffuse = half3(0.0h, 0.0h, 0.0h);
    half3 specular = half3(0.0h, 0.0h, 0.0h);

    Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, inputData.shadowMask);
    half3 mainColor = mainLight.color * (mainLight.distanceAttenuation * mainLight.shadowAttenuation * directAO);
    FifiniBlinnPhong(mainLight.direction, mainColor, N, V, s.shininess, diffuse, specular);

#if defined(_ADDITIONAL_LIGHTS)
    uint lightCount = GetAdditionalLightsCount();
  #if defined(_FORWARD_PLUS)
    // Forward+ keeps directional additional lights outside the clusters.
    [loop] for (uint dirIndex = 0; dirIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); dirIndex++)
    {
        Light dirLight = GetAdditionalLight(dirIndex, inputData.positionWS, inputData.shadowMask);
        half3 c = dirLight.color * (dirLight.distanceAttenuation * dirLight.shadowAttenuation * directAO);
        FifiniBlinnPhong(dirLight.direction, c, N, V, s.shininess, diffuse, specular);
    }
  #endif
    LIGHT_LOOP_BEGIN(lightCount)
        Light light = GetAdditionalLight(lightIndex, inputData.positionWS, inputData.shadowMask);
        half3 c = light.color * (light.distanceAttenuation * light.shadowAttenuation * directAO);
        FifiniBlinnPhong(light.direction, c, N, V, s.shininess, diffuse, specular);
    LIGHT_LOOP_END
#endif

#if defined(_ADDITIONAL_LIGHTS_VERTEX)
    diffuse += inputData.vertexLighting;
#endif

    half3 ambient = inputData.bakedGI * indirectAO;
    return s.diffuse * (diffuse + ambient) + s.specular * specular + s.emission;
}

// ---------------------------------------------------------------------------------------------------------------
// Gouraud: lighting evaluated at the vertices and interpolated across the triangle (the highlight is only as
// detailed as the mesh). The main light's terms are kept apart so the fragment shader can still apply its
// shadow map per pixel; everything else is per vertex. In Forward+ URP has no per-object light list in the
// vertex stage, so additional lights are skipped in Gouraud mode there (the project's renderer is Forward).
struct FifiniVertexLight
{
    half3 mainDiffuse;
    half3 mainSpecular;
    half3 otherDiffuse;
    half3 otherSpecular;
    half3 ambient;
};

FifiniVertexLight FifiniComputeVertexLight(float3 positionWS, half3 normalWS, half shininess)
{
    FifiniVertexLight o = (FifiniVertexLight)0;
    half3 N = normalize(normalWS);
    half3 V = GetWorldSpaceNormalizeViewDir(positionWS);

    Light mainLight = GetMainLight();
    FifiniBlinnPhong(mainLight.direction, mainLight.color * mainLight.distanceAttenuation, N, V, shininess,
                     o.mainDiffuse, o.mainSpecular);

#if (defined(_ADDITIONAL_LIGHTS) || defined(_ADDITIONAL_LIGHTS_VERTEX)) && !defined(_FORWARD_PLUS)
    uint lightCount = GetAdditionalLightsCount();
    for (uint i = 0u; i < lightCount; ++i)
    {
        Light light = GetAdditionalLight(i, positionWS);
        FifiniBlinnPhong(light.direction, light.color * light.distanceAttenuation, N, V, shininess,
                         o.otherDiffuse, o.otherSpecular);
    }
#endif

    o.ambient = SampleSH(N);
    return o;
}

half3 FifiniShadeGouraud(FifiniVertexLight l, FifiniShadingSurface s, InputData inputData)
{
    half indirectAO, directAO;
    FifiniAmbientOcclusion(inputData.normalizedScreenSpaceUV, s.occlusion, indirectAO, directAO);
    Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, inputData.shadowMask);
    half shadow = mainLight.shadowAttenuation * directAO;

    half3 diffuse = l.mainDiffuse * shadow + l.otherDiffuse * directAO + l.ambient * indirectAO;
    half3 specular = l.mainSpecular * shadow + l.otherSpecular * directAO;
    return s.diffuse * diffuse + s.specular * specular + s.emission;
}

// ---------------------------------------------------------------------------------------------------------------
// One call for shaders that only have per-pixel data. PBR when no shading keyword is set; Blinn-Phong otherwise
// (set inputData.normalWS with FifiniShadingNormal() for Flat). Fog is left to the caller (MixFog).
half4 FifiniShadeSurface(InputData inputData, SurfaceData surfaceData)
{
#if defined(FIFINI_SHADING_CLASSIC)
    FifiniShadingSurface s = FifiniShadingSurfaceFromSurfaceData(surfaceData);
    return half4(FifiniShadeClassic(inputData, s), surfaceData.alpha);
#else
    return UniversalFragmentPBR(inputData, surfaceData);
#endif
}

#endif // FIFINI_SHADING_LIGHTING_INCLUDED

// Forward pass of Fifini/Shaded: one vertex/fragment pair for the four shading modes.
#ifndef FIFINI_SHADED_FORWARD_PASS_INCLUDED
#define FIFINI_SHADED_FORWARD_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/_Project/Rendering/Shading/ShadingLighting.hlsl"

struct FifiniShadedAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float4 tangentOS  : TANGENT;
    float2 uv         : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct FifiniShadedVaryings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    half3  normalWS   : TEXCOORD1;
    half4  tangentWS  : TEXCOORD2;   // xyz tangent, w bitangent sign
    float2 uv         : TEXCOORD3;
    half   fogFactor  : TEXCOORD4;
#if defined(_ADDITIONAL_LIGHTS_VERTEX)
    half3  vertexLight : TEXCOORD5;
#endif
#if defined(FIFINI_SHADING_GOURAUD)
    half3  gMainDiffuse   : TEXCOORD6;
    half3  gMainSpecular  : TEXCOORD7;
    half3  gOtherDiffuse  : TEXCOORD8;
    half3  gOtherSpecular : TEXCOORD9;
    half3  gAmbient       : TEXCOORD10;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

FifiniShadedVaryings FifiniShadedVert(FifiniShadedAttributes v)
{
    FifiniShadedVaryings o = (FifiniShadedVaryings)0;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_TRANSFER_INSTANCE_ID(v, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

    VertexPositionInputs pos = GetVertexPositionInputs(v.positionOS.xyz);
    VertexNormalInputs nrm = GetVertexNormalInputs(v.normalOS, v.tangentOS);
    o.positionCS = pos.positionCS;
    o.positionWS = pos.positionWS;
    o.normalWS = nrm.normalWS;
    o.tangentWS = half4(nrm.tangentWS, v.tangentOS.w * GetOddNegativeScale());
    o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
    o.fogFactor = ComputeFogFactor(pos.positionCS.z);
#if defined(_ADDITIONAL_LIGHTS_VERTEX)
    o.vertexLight = VertexLighting(pos.positionWS, nrm.normalWS);
#endif
#if defined(FIFINI_SHADING_GOURAUD)
    FifiniVertexLight l = FifiniComputeVertexLight(pos.positionWS, nrm.normalWS, FifiniShininess(_Smoothness));
    o.gMainDiffuse = l.mainDiffuse;
    o.gMainSpecular = l.mainSpecular;
    o.gOtherDiffuse = l.otherDiffuse;
    o.gOtherSpecular = l.otherSpecular;
    o.gAmbient = l.ambient;
#endif
    return o;
}

InputData FifiniShadedInputData(FifiniShadedVaryings i, half3 normalWS, half3 viewDirWS)
{
    InputData inputData = (InputData)0;
    inputData.positionWS = i.positionWS;
    inputData.positionCS = i.positionCS;
    inputData.normalWS = normalWS;
    inputData.viewDirectionWS = viewDirWS;
#if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
    inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
#else
    inputData.shadowCoord = float4(0, 0, 0, 0);
#endif
    inputData.fogCoord = i.fogFactor;
#if defined(_ADDITIONAL_LIGHTS_VERTEX)
    inputData.vertexLighting = i.vertexLight;
#else
    inputData.vertexLighting = half3(0, 0, 0);
#endif
    inputData.bakedGI = SampleSH(normalWS);
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
    inputData.shadowMask = half4(1, 1, 1, 1);
    return inputData;
}

half4 FifiniShadedFrag(FifiniShadedVaryings i, FRONT_FACE_TYPE isFrontFace : FRONT_FACE_SEMANTIC) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

    half4 albedoAlpha = FifiniShadedAlbedoAlpha(i.uv);
    FifiniShadedAlphaClip(albedoAlpha.a);
    half3 emission = FifiniShadedEmission(i.uv);
    half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
    half faceSign = IS_FRONT_VFACE(isFrontFace, 1.0h, -1.0h);   // back faces of double-sided materials

    half3 N;
#if defined(FIFINI_SHADING_FLAT)
    N = FifiniFlatNormal(i.positionWS, V);
#elif defined(FIFINI_SHADING_GOURAUD)
    N = normalize(i.normalWS) * faceSign;   // only used for the shadow lookup; lighting came from the vertices
#else
    half3 normalTS = FifiniShadedNormalTS(i.uv);
    half3 bitangent = i.tangentWS.w * cross(i.normalWS, i.tangentWS.xyz);
    N = TransformTangentToWorld(normalTS, half3x3(i.tangentWS.xyz, bitangent, i.normalWS));
    N = NormalizeNormalPerPixel(N) * faceSign;
#endif

    InputData inputData = FifiniShadedInputData(i, N, V);
    half3 color;

#if defined(FIFINI_SHADING_GOURAUD)
    FifiniShadingSurface s = FifiniShadingSurfaceFromMetallic(albedoAlpha.rgb, _Metallic, _Smoothness, 1.0h, emission,
                                                              albedoAlpha.a);
    FifiniVertexLight l;
    l.mainDiffuse = i.gMainDiffuse;
    l.mainSpecular = i.gMainSpecular;
    l.otherDiffuse = i.gOtherDiffuse;
    l.otherSpecular = i.gOtherSpecular;
    l.ambient = i.gAmbient;
    color = FifiniShadeGouraud(l, s, inputData);
#elif defined(FIFINI_SHADING_CLASSIC)
    FifiniShadingSurface s = FifiniShadingSurfaceFromMetallic(albedoAlpha.rgb, _Metallic, _Smoothness, 1.0h, emission,
                                                              albedoAlpha.a);
    color = FifiniShadeClassic(inputData, s);
#else
    SurfaceData surface = (SurfaceData)0;
    surface.albedo = albedoAlpha.rgb;
    surface.alpha = albedoAlpha.a;
    surface.metallic = _Metallic;
    surface.specular = half3(0, 0, 0);
    surface.smoothness = _Smoothness;
    surface.occlusion = 1.0h;
    surface.emission = emission;
    surface.normalTS = half3(0, 0, 1);
    color = UniversalFragmentPBR(inputData, surface).rgb;
#endif

    color = MixFog(color, inputData.fogCoord);
    return half4(color, 1.0h);
}

#endif

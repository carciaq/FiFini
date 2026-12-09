// Vertex/fragment entry points for B4's scene shaders. Include after the shader's Input file
// (which defines the UnityPerMaterial CBUFFER and FifiniGetSurface).
#ifndef FIFINI_SCENE_PASSES_INCLUDED
#define FIFINI_SCENE_PASSES_INCLUDED

FifiniSceneVaryings FifiniSceneVert(FifiniSceneAttributes v)
{
    FifiniSceneVaryings o = (FifiniSceneVaryings)0;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    VertexPositionInputs pos = GetVertexPositionInputs(v.positionOS.xyz);
    o.positionCS = pos.positionCS;
    o.positionWS = pos.positionWS;
    o.normalWS = TransformObjectToWorldNormal(v.normalOS);
    o.uv = v.uv;
    o.color = v.color;
    o.fogFactor = ComputeFogFactor(pos.positionCS.z);
    return o;
}

half4 FifiniSceneFragLit(FifiniSceneVaryings i) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    FifiniSurface s = FifiniGetSurface(i);
    return FifiniShadeScene(i, s, normalize(i.normalWS));
}

// ---- DepthOnly -------------------------------------------------------------------------------------
half FifiniSceneFragDepth(FifiniSceneVaryings i) : SV_Target
{
    return i.positionCS.z;
}

// ---- DepthNormals (needed by SSAO) -----------------------------------------------------------------
half4 FifiniSceneFragDepthNormals(FifiniSceneVaryings i) : SV_Target
{
    float3 n = normalize(i.normalWS);
#if defined(_GBUFFER_NORMALS_OCT)
    float2 octNormalWS = PackNormalOctQuadEncode(n);
    float2 remapped = saturate(octNormalWS * 0.5 + 0.5);
    return half4(PackFloat2To888(remapped), 0.0);
#else
    return half4(n, 0.0);
#endif
}

// ---- ShadowCaster (define FIFINI_SHADOW_CASTER_PASS in that pass only) ------------------------------
#if defined(FIFINI_SHADOW_CASTER_PASS)
float3 _LightDirection;
float3 _LightPosition;

FifiniSceneVaryings FifiniSceneVertShadow(FifiniSceneAttributes v)
{
    FifiniSceneVaryings o = (FifiniSceneVaryings)0;
    UNITY_SETUP_INSTANCE_ID(v);
    float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
    float3 normalWS = TransformObjectToWorldNormal(v.normalOS);
#if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
#else
    float3 lightDirectionWS = _LightDirection;
#endif
    float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
#if UNITY_REVERSED_Z
    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
#else
    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
#endif
    o.positionCS = positionCS;
    return o;
}

half4 FifiniSceneFragShadow(FifiniSceneVaryings i) : SV_Target
{
    return 0;
}
#endif // FIFINI_SHADOW_CASTER_PASS

#endif

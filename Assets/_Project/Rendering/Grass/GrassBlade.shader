// Procedural grass blades drawn with Graphics.RenderPrimitivesIndirect (no mesh).
// Instance data comes from GrassGenerate.compute (_Blades); the vertex id selects a vertex of a
// 3–4 segment curved strip (quadratic Bezier from root to the bent tip).
Shader "Fifini/GrassBlade"
{
    Properties
    {
        _BaseColor ("Root colour", Color) = (0.10, 0.25, 0.07, 1)
        _TipColor ("Tip colour", Color) = (0.36, 0.58, 0.20, 1)
        _DryColor ("Variation colour", Color) = (0.50, 0.55, 0.22, 1)
        _TranslucencyColor ("Translucency colour", Color) = (0.75, 1.0, 0.35, 1)
        _ColorVariation ("Colour variation", Range(0, 1)) = 0.35
        _RootAO ("Root AO (1 = none)", Range(0, 1)) = 0.3
        _Translucency ("Translucency", Range(0, 2)) = 0.8
        _SheenStrength ("Specular sheen", Range(0, 1)) = 0.25
        _SheenPower ("Sheen power", Range(2, 128)) = 24
        _Wrap ("Diffuse wrap", Range(0, 1)) = 0.4
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off

        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/_Project/Rendering/Shared/FifiniNoise.hlsl"
        #include "GrassCommon.hlsl"
        #include "GrassLighting.hlsl"

        StructuredBuffer<FifiniGrassBlade> _Blades;
        float _BladeSegments;   // 3 or 4 (set as float: material ints are floats)

        // Builds vertex `vertexId` of blade `instanceId`. h = 0 at the root, 1 at the tip; side = -1 / +1 / 0 (tip).
        void FifiniBladeVertex(uint vertexId, uint instanceId, out float3 positionWS, out float3 normalWS,
                               out float h, out float side, out float colorVariation)
        {
            FifiniGrassBlade b = _Blades[instanceId];
            uint segments = (uint)max(1.0, _BladeSegments + 0.5);
            uint stripIndex = vertexId / 3u + vertexId % 3u;      // triangle list → strip vertex
            bool tip = stripIndex >= 2u * segments;
            h = tip ? 1.0 : (float)(stripIndex / 2u) / (float)segments;
            side = tip ? 0.0 : ((stripIndex & 1u) ? 1.0 : -1.0);
            colorVariation = b.shape.w;

            float height = b.positionHeight.w;
            float3 root = b.positionHeight.xyz;
            float2 facing = float2(sin(b.shape.y), cos(b.shape.y));
            float3 sideDir = float3(facing.y, 0.0, -facing.x);

            float2 offset = b.bend.xy + facing * b.shape.z;      // wind + trample bend, plus natural lean
            float len = length(offset);
            if (len > FIFINI_GRASS_MAX_TOTAL_BEND) offset *= FIFINI_GRASS_MAX_TOTAL_BEND / len;
            float tipY = FifiniGrassTipHeight(offset);

            float3 p0 = root;
            float3 p1 = root + float3(offset.x * 0.3, 0.6 * tipY, offset.y * 0.3) * height;
            float3 p2 = root + float3(offset.x, tipY, offset.y) * height;
            float u = 1.0 - h;
            float3 center = u * u * p0 + 2.0 * h * u * p1 + h * h * p2;
            float3 tangent = 2.0 * u * (p1 - p0) + 2.0 * h * (p2 - p1);

            float width = b.shape.x * (1.0 - pow(h, 1.5));
            positionWS = center + sideDir * (side * 0.5 * width);

            float3 n = normalize(cross(tangent, sideDir));
            normalWS = normalize(n + sideDir * (side * 0.35));   // rounded cross-section
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile _ FIFINI_SHADING_FLAT FIFINI_SHADING_GOURAUD FIFINI_SHADING_PHONG

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 data : TEXCOORD2;       // x side, y h, z colour variation, w fog factor
            #if defined(FIFINI_SHADING_GOURAUD)
                half3 direct : TEXCOORD3;
                half3 ambient : TEXCOORD4;
            #endif
            };

            Varyings Vert(uint vertexId : SV_VertexID, uint instanceId : SV_InstanceID)
            {
                Varyings o;
                float3 positionWS, normalWS;
                float h, side, colorVariation;
                FifiniBladeVertex(vertexId, instanceId, positionWS, normalWS, h, side, colorVariation);
                o.positionWS = positionWS;
                o.normalWS = normalWS;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.data = float4(side, h, colorVariation, ComputeFogFactor(o.positionCS.z));
            #if defined(FIFINI_SHADING_GOURAUD)
                half3 V = GetWorldSpaceNormalizeViewDir(positionWS);
                half3 N = dot(normalWS, V) < 0 ? -normalWS : normalWS;
                Light light = GetMainLight();
                FifiniGrassLightTerms(FifiniGrassAlbedoAt(h, colorVariation, positionWS), N, V, h, light.direction, light.color,
                                      false, o.direct, o.ambient);
            #endif
                return o;
            }

            half4 Frag(Varyings i, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                float h = i.data.y;
                half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 albedo = FifiniGrassAlbedoAt(h, i.data.z, i.positionWS);
                half3 color;
            #if defined(FIFINI_SHADING_GOURAUD)
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                color = (i.direct * light.shadowAttenuation + i.ambient) * FifiniGrassAO(h);
            #else
                #if defined(FIFINI_SHADING_FLAT)
                    half3 N = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                    N = dot(N, V) < 0 ? -N : N;
                #else
                    half3 N = normalize(isFrontFace ? i.normalWS : -i.normalWS);
                #endif
                color = FifiniGrassShade(albedo, N, V, i.positionWS, h);
            #endif
                color = MixFog(color, i.data.w);
                return half4(color, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Vert(uint vertexId : SV_VertexID, uint instanceId : SV_InstanceID) : SV_POSITION
            {
                float3 positionWS, normalWS;
                float h, side, colorVariation;
                FifiniBladeVertex(vertexId, instanceId, positionWS, normalWS, h, side, colorVariation);
                return TransformWorldToHClip(positionWS);
            }

            half Frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            Varyings Vert(uint vertexId : SV_VertexID, uint instanceId : SV_InstanceID)
            {
                Varyings o;
                float3 positionWS, normalWS;
                float h, side, colorVariation;
                FifiniBladeVertex(vertexId, instanceId, positionWS, normalWS, h, side, colorVariation);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.normalWS = normalWS;
                return o;
            }

            half4 Frag(Varyings i, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                half3 n = normalize(isFrontFace ? i.normalWS : -i.normalWS);
                return FifiniPackDepthNormal(n);
            }
            ENDHLSL
        }
    }

    FallBack Off
}

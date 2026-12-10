// Player shirt (C1): URP lit (PBR, main light + shadows, additional lights, fog) on a plain skinned mesh, with a cheap
// vertex ripple instead of a cloth simulation. The ripple is driven by the shared wind field (FifiniWind from
// FifiniNoise.hlsl, same gusts as grass, flag and ball) and by the player's ground speed (_ShirtSpeed, set per
// renderer by PlayerShirt through a MaterialPropertyBlock), weighted by the mask in UV2.x (0 collar/shoulders,
// 1 hem/cuffs; written by PlayerKitBuilder from ShirtMeshData.Stiffness). The vertex shader runs after skinning, so
// positions and normals are already posed. Time = _FifiniSimTime (simulated seconds: pause/slow motion apply).
Shader "Fifini/Shirt"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Knit normal map", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 0.6
        _Smoothness ("Smoothness", Range(0, 1)) = 0.28
        _Metallic ("Metallic", Range(0, 1)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0

        [Header(Ripple)]
        _RippleFrequency ("Wave number (rad per m)", Float) = 18
        _RippleRate ("Base flutter rate (rad per s)", Float) = 6
        _WindRipple ("Amplitude per m/s of wind (m)", Float) = 0.0012
        _SpeedRipple ("Amplitude per m/s of running (m)", Float) = 0.002
        _WindPush ("Downwind push per m/s of wind (m)", Float) = 0.0015
        _RippleMax ("Max displacement (m)", Float) = 0.025
        [HideInInspector] _ShirtSpeed ("Player speed (m/s, set by PlayerShirt)", Float) = 0
        [HideInInspector] _ShirtRippleScale ("Ripple on/off (set by PlayerShirt)", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        LOD 300

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/_Project/Rendering/Shared/FifiniNoise.hlsl"

        TEXTURE2D(_BaseMap);  SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap);  SAMPLER(sampler_BumpMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _BumpScale;
            half _Smoothness;
            half _Metallic;
            half _Cull;
            float _RippleFrequency;
            float _RippleRate;
            float _WindRipple;
            float _SpeedRipple;
            float _WindPush;
            float _RippleMax;
            float _ShirtSpeed;
            float _ShirtRippleScale;
        CBUFFER_END

        struct ShirtAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float4 tangentOS  : TANGENT;
            float2 uv         : TEXCOORD0;
            float2 uv2        : TEXCOORD1;   // x = ripple mask, y = part (0 torso, 1 left, 2 right sleeve)
        };

        struct ShirtVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS   : TEXCOORD1;
            float4 tangentWS  : TEXCOORD2;   // w = bitangent sign
            float2 uv         : TEXCOORD3;
            half   fogFactor  : TEXCOORD4;
        };

        // World-space displacement of a shirt vertex (positions/normals already skinned).
        float3 ShirtRipple(float3 positionWS, float3 normalWS, float mask)
        {
            float w = saturate(mask);
            w *= w * _ShirtRippleScale;
            if (w <= 0.0) return float3(0, 0, 0);

            float t = _FifiniSimTime;
            float3 wind = FifiniWind(positionWS, t);
            float windSpeed = length(wind);
            float speed = max(0.0, _ShirtSpeed);

            // Two travelling waves over the fabric; they flutter faster with stronger wind and faster running.
            float rate = _RippleRate + 0.6 * windSpeed + 1.2 * speed;
            float phase = dot(positionWS, float3(0.7, 1.0, 0.7)) * _RippleFrequency;
            float wave = 0.65 * sin(phase - t * rate) + 0.35 * sin(2.3 * phase + 1.7 - 1.6 * t * rate);
            float amplitude = min(windSpeed * _WindRipple + speed * _SpeedRipple, _RippleMax) * w;
            float3 offset = normalWS * (amplitude * wave);

            // Loose parts lean downwind a little (horizontal only).
            float3 windFlat = float3(wind.x, 0.0, wind.z);
            float flatSpeed = length(windFlat);
            if (flatSpeed > 1e-3)
                offset += windFlat * (min(flatSpeed * _WindPush, _RippleMax) * w * (0.8 + 0.2 * wave) / flatSpeed);
            return offset;
        }

        ShirtVaryings ShirtVert(ShirtAttributes v)
        {
            ShirtVaryings o = (ShirtVaryings)0;
            VertexNormalInputs n = GetVertexNormalInputs(v.normalOS, v.tangentOS);
            float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
            positionWS += ShirtRipple(positionWS, n.normalWS, v.uv2.x);
            o.positionWS = positionWS;
            o.positionCS = TransformWorldToHClip(positionWS);
            o.normalWS = n.normalWS;
            o.tangentWS = float4(n.tangentWS, v.tangentOS.w * GetOddNegativeScale());
            o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
            o.fogFactor = ComputeFogFactor(o.positionCS.z);
            return o;
        }

        float3 ShirtNormalWS(ShirtVaryings i, bool front)
        {
            float3 normalWS = normalize(i.normalWS);
            float3 tangentWS = i.tangentWS.xyz;
            float3 bitangentWS = i.tangentWS.w * cross(normalWS, tangentWS);
            if (!front)
            {
                // Inside of the shirt (seen at the collar and hem): flip the frame.
                normalWS = -normalWS;
                bitangentWS = -bitangentWS;
            }
            half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv), _BumpScale);
            float3 n = TransformTangentToWorld(normalTS, half3x3(tangentWS, bitangentWS, normalWS));
            return dot(n, n) > 1e-8 ? normalize(n) : normalWS;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShirtVert
            #pragma fragment ShirtFrag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog

            half4 ShirtFrag(ShirtVaryings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                bool front = IS_FRONT_VFACE(face, true, false);
                half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                float3 normalWS = ShirtNormalWS(i, front);

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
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
                surface.albedo = albedo.rgb;
                surface.metallic = _Metallic;
                surface.specular = half3(0, 0, 0);
                surface.smoothness = _Smoothness;
                surface.occlusion = 1;
                surface.emission = half3(0, 0, 0);
                surface.alpha = 1;
                surface.normalTS = half3(0, 0, 1);

                half4 color = UniversalFragmentPBR(inputData, surface);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                color.a = 1;
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShirtShadowVert
            #pragma fragment ShirtShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            float3 _LightDirection;
            float3 _LightPosition;

            float4 ShirtShadowVert(ShirtAttributes v) : SV_POSITION
            {
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(v.normalOS);
                positionWS += ShirtRipple(positionWS, normalWS, v.uv2.x);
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
                return positionCS;
            }

            half4 ShirtShadowFrag() : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShirtVert
            #pragma fragment ShirtDepthFrag

            half ShirtDepthFrag(ShirtVaryings i) : SV_Target
            {
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShirtVert
            #pragma fragment ShirtDepthNormalsFrag

            half4 ShirtDepthNormalsFrag(ShirtVaryings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                if (!IS_FRONT_VFACE(face, true, false)) n = -n;
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 octNormalWS = PackNormalOctQuadEncode(n);
                float2 remapped = saturate(octNormalWS * 0.5 + 0.5);
                return half4(PackFloat2To888(remapped), 0.0);
            #else
                return half4(n, 0.0);
            #endif
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}

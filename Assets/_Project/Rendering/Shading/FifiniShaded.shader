// Fifini/Shaded (B5): generic lit shader with the four shading modes of CONTRACTS.md § 6.
//   global keyword FIFINI_SHADING_FLAT / FIFINI_SHADING_GOURAUD / FIFINI_SHADING_PHONG, none = PBR (URP Lit lighting)
// Main light + additional lights (Forward and Forward+), cascaded soft shadows, SSAO, fog, base map, colour,
// normal map, smoothness, metallic, emission, optional alpha clip and double-sided rendering.
// Property names match URP Lit, so Lit materials keep their values when switched to this shader.
Shader "Fifini/Shaded"
{
    Properties
    {
        [MainTexture] _BaseMap ("Base map", 2D) = "white" {}
        [MainColor] _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        [Normal][NoScaleOffset] _BumpMap ("Normal map", 2D) = "bump" {}
        _BumpScale ("Normal scale", Float) = 1
        _Smoothness ("Smoothness", Range(0, 1)) = 0.5
        [Gamma] _Metallic ("Metallic", Range(0, 1)) = 0
        [HDR] _EmissionColor ("Emission colour", Color) = (0, 0, 0, 1)
        [NoScaleOffset] _EmissionMap ("Emission map", 2D) = "white" {}

        [Header(Surface)]
        [Toggle(_ALPHATEST_ON)] _AlphaClip ("Alpha clip", Float) = 0
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" "UniversalMaterialType" = "Lit" }
        LOD 300

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FifiniShadedVert
            #pragma fragment FifiniShadedFrag

            // FiFini shading modes (global keywords, set by ShadingModeSwitcher).
            #pragma multi_compile _ FIFINI_SHADING_FLAT FIFINI_SHADING_GOURAUD FIFINI_SHADING_PHONG

            // Material
            #pragma shader_feature_local _ALPHATEST_ON

            // URP lighting
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Assets/_Project/Rendering/Shading/FifiniShadedInput.hlsl"
            #include "Assets/_Project/Rendering/Shading/FifiniShadedForwardPass.hlsl"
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
            #pragma vertex FifiniDepthVert
            #pragma fragment FifiniShadowFrag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            #define FIFINI_SHADOW_CASTER_PASS
            #include "Assets/_Project/Rendering/Shading/FifiniShadedInput.hlsl"
            #include "Assets/_Project/Rendering/Shading/FifiniShadedShadowDepthPasses.hlsl"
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
            #pragma vertex FifiniDepthVert
            #pragma fragment FifiniDepthFrag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing

            #include "Assets/_Project/Rendering/Shading/FifiniShadedInput.hlsl"
            #include "Assets/_Project/Rendering/Shading/FifiniShadedShadowDepthPasses.hlsl"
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
            #pragma vertex FifiniDepthVert
            #pragma fragment FifiniDepthNormalsFrag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_instancing

            #include "Assets/_Project/Rendering/Shading/FifiniShadedInput.hlsl"
            #include "Assets/_Project/Rendering/Shading/FifiniShadedShadowDepthPasses.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}

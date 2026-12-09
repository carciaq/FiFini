// Stadium stands with a procedural crowd (B4). PBR (URP lighting), casts and receives shadows.
Shader "Fifini/StadiumStand"
{
    Properties
    {
        _BaseColor ("Tint (x vertex colour)", Color) = (1, 1, 1, 1)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.2
        _Metallic ("Metallic (non-seating parts)", Range(0, 1)) = 0
        [Header(Crowd)]
        _SeatColor ("Seat colour", Color) = (0.12, 0.2, 0.42, 1)
        _TeamColorA ("Home colour", Color) = (0.08, 0.32, 0.72, 1)
        _TeamColorB ("Second colour", Color) = (0.85, 0.86, 0.88, 1)
        _TeamColorC ("Away colour", Color) = (0.72, 0.12, 0.1, 1)
        _CrowdDensity ("Crowd density", Range(0, 1)) = 0.82
        _SeatWidth ("Seat width (m)", Float) = 0.55
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        LOD 300

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FifiniSceneVert
            #pragma fragment FifiniSceneFragLit
            #pragma multi_compile _ FIFINI_SHADING_FLAT FIFINI_SHADING_GOURAUD FIFINI_SHADING_PHONG
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Assets/_Project/Rendering/Environment/StadiumStandInput.hlsl"
            #include "Assets/_Project/Rendering/Environment/FifiniScenePasses.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FifiniSceneVertShadow
            #pragma fragment FifiniSceneFragShadow
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            #define FIFINI_SHADOW_CASTER_PASS
            #include "Assets/_Project/Rendering/Environment/StadiumStandInput.hlsl"
            #include "Assets/_Project/Rendering/Environment/FifiniScenePasses.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FifiniSceneVert
            #pragma fragment FifiniSceneFragDepth
            #pragma multi_compile_instancing
            #include "Assets/_Project/Rendering/Environment/StadiumStandInput.hlsl"
            #include "Assets/_Project/Rendering/Environment/FifiniScenePasses.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FifiniSceneVert
            #pragma fragment FifiniSceneFragDepthNormals
            #pragma multi_compile_instancing
            #include "Assets/_Project/Rendering/Environment/StadiumStandInput.hlsl"
            #include "Assets/_Project/Rendering/Environment/FifiniScenePasses.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}

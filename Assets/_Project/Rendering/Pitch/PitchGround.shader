// Football pitch ground (B4): procedural grass, mowing stripes and regulation markings. PBR (URP lighting).
Shader "Fifini/PitchGround"
{
    Properties
    {
        [Header(Grass)]
        _GrassColorA ("Grass (light)", Color) = (0.21, 0.43, 0.13, 1)
        _GrassColorB ("Grass (dark)", Color) = (0.14, 0.33, 0.10, 1)
        _RunOffColor ("Run-off grass", Color) = (0.17, 0.36, 0.12, 1)
        _NoiseScale ("Patch noise scale (1/m)", Float) = 0.12
        _NoiseStrength ("Patch noise strength", Range(0, 1)) = 0.45
        _DetailStrength ("Blade detail strength", Range(0, 0.5)) = 0.12
        _Smoothness ("Grass smoothness", Range(0, 1)) = 0.25

        [Header(Mowing stripes)]
        _StripeWidth ("Stripe width (m)", Float) = 5.5
        _StripeContrast ("Stripe contrast", Range(0, 0.5)) = 0.14
        _StripeViewDependence ("View dependence", Range(0, 1)) = 0.6
        _CrossStripes ("Cross (checkerboard) stripes", Range(0, 1)) = 0

        [Header(Lines and wear)]
        _LineColor ("Line colour", Color) = (0.93, 0.94, 0.91, 1)
        _LineBrightness ("Line brightness", Range(0.5, 1.5)) = 1
        _LineSmoothness ("Line smoothness", Range(0, 1)) = 0.3
        _LineWear ("Line wear", Range(0, 1)) = 0.18
        _WearColor ("Worn turf", Color) = (0.30, 0.26, 0.16, 1)
        _WearAmount ("Goalmouth wear", Range(0, 1)) = 0.3

        [Header(Geometry set by Build Scene from PitchGeometry)]
        _PitchHalfWidth ("Pitch half width", Float) = 34
        _PitchLength ("Pitch length", Float) = 105
        _LineWidth ("Line width", Float) = 0.12
        _GoalHalfWidth ("Goal half width", Float) = 3.66
        _GoalAreaDepth ("Goal area depth", Float) = 5.5
        _GoalAreaHalfWidth ("Goal area half width", Float) = 9.16
        _PenaltyAreaDepth ("Penalty area depth", Float) = 16.5
        _PenaltyAreaHalfWidth ("Penalty area half width", Float) = 20.16
        _PenaltySpotDistance ("Penalty spot distance", Float) = 11
        _PenaltyArcRadius ("Penalty arc radius", Float) = 9.15
        _CornerArcRadius ("Corner arc radius", Float) = 1
        _CentreCircleRadius ("Centre circle radius", Float) = 9.15
        _SpotRadius ("Spot radius", Float) = 0.11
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
            #include "Assets/_Project/Rendering/Pitch/PitchGroundInput.hlsl"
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
            #include "Assets/_Project/Rendering/Pitch/PitchGroundInput.hlsl"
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
            #include "Assets/_Project/Rendering/Pitch/PitchGroundInput.hlsl"
            #include "Assets/_Project/Rendering/Environment/FifiniScenePasses.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}

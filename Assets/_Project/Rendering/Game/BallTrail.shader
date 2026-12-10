// G3b: faint additive trail behind the ball (TrailRenderer). Unlit, no depth write, soft edges across the strip.
// Colour = vertex colour (the trail's gradient) x _Color x _Intensity; alpha fades with the gradient.
Shader "Fifini/BallTrail"
{
    Properties
    {
        [HDR] _Color ("Tint", Color) = (1, 1, 1, 1)
        _Intensity ("Intensity", Float) = 1.2
        _EdgeSoftness ("Edge softness", Range(0.05, 1)) = 0.6
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "BallTrail"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity;
                half _EdgeSoftness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // uv.y runs across the strip (0 .. 1): fade both edges.
                half across = 1.0h - abs(input.uv.y * 2.0h - 1.0h);
                half edge = smoothstep(0.0h, _EdgeSoftness, across);
                half4 c = input.color * _Color;
                c.rgb *= _Intensity;
                c.a = saturate(c.a * edge);
                return c;
            }
            ENDHLSL
        }
    }

    Fallback Off
}

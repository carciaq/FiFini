// G3c: glowing target-zone panel in the goal mouth (GoalZoneVisual, Runtime/Game/Zones).
// URP unlit, transparent, additive (SrcAlpha One: it only brightens, so it reads as light), both faces, no depth write,
// no shadow caster pass. UV = 0..1 over the panel; _ZoneSize = panel size in metres so the edge glow has a constant
// width. _Intensity (pulse + fade) and _Flash (goal inside the zone) come from a MaterialPropertyBlock.
Shader "Fifini/GoalZone"
{
    Properties
    {
        [HDR] _ZoneColor ("Colour", Color) = (1.6, 1.25, 0.35, 1)
        _FillAlpha ("Fill alpha", Range(0, 1)) = 0.16
        _EdgeAlpha ("Edge alpha", Range(0, 1)) = 0.9
        _EdgeWidth ("Edge width (m)", Float) = 0.07
        _BandScale ("Shimmer bands per metre", Float) = 2.5
        _BandSpeed ("Shimmer speed", Float) = 1.5
        _ZoneSize ("Panel size (m)", Vector) = (1, 1, 0, 0)
        _Intensity ("Intensity", Float) = 1
        _Flash ("Flash", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "GoalZone"
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex GoalZoneVert
            #pragma fragment GoalZoneFrag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZoneColor;
                half _FillAlpha;
                half _EdgeAlpha;
                float _EdgeWidth;
                float _BandScale;
                float _BandSpeed;
                float4 _ZoneSize;
                half _Intensity;
                half _Flash;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings GoalZoneVert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }

            half4 GoalZoneFrag(Varyings i) : SV_Target
            {
                float2 sizeM = max(_ZoneSize.xy, float2(0.001, 0.001));
                float2 metres = i.uv * sizeM;
                float2 toEdge = min(i.uv, 1.0 - i.uv) * sizeM;      // distance to the nearest edges, m
                float edgeDist = min(toEdge.x, toEdge.y);
                float w = max(_EdgeWidth, 0.001);

                half rim = saturate(1.0 - edgeDist / w);
                rim *= rim;
                half glowIn = saturate(edgeDist / (4.0 * w));         // fill fades in away from the rim
                half bands = 0.5 + 0.5 * sin((metres.x + metres.y) * _BandScale * 6.2831853 - _Time.y * _BandSpeed);
                half fillA = _FillAlpha * glowIn * (0.75 + 0.25 * bands);

                half a = saturate((fillA + _EdgeAlpha * rim) * _Intensity + 0.35 * _Flash);
                half3 col = _ZoneColor.rgb * (1.0 + 1.5 * _Flash);
                return half4(col, a);
            }
            ENDHLSL
        }
    }

    FallBack Off
}

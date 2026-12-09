// Fifini/Wireframe (B5): barycentric wireframe overlay (DebugOverlay.Wireframe), no geometry shader.
// Drawn by Fifini.Runtime.Shading.WireframeOverlay on a copy of each mesh whose triangles don't share vertices:
// every corner carries a one-hot barycentric coordinate in TEXCOORD2, so inside the triangle min(b) is the
// distance to the nearest edge. fwidth() turns it into a line of constant width in pixels.
Shader "Fifini/Wireframe"
{
    Properties
    {
        _WireColor ("Wire colour", Color) = (0.2, 1, 0.6, 0.9)
        _WireWidth ("Wire width (pixels)", Range(0.5, 4)) = 1.2
        _FillColor ("Fill colour", Color) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+50" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Wireframe"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _WireColor;
                half4 _FillColor;
                half _WireWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 barycentric : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 barycentric : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.barycentric = v.barycentric;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 b = i.barycentric;
                float3 w = max(fwidth(b), 1e-5) * _WireWidth;
                float3 edge = smoothstep(w * 0.5, w * 1.5, b);      // 0 on an edge, 1 inside
                half wire = 1.0h - (half)min(edge.x, min(edge.y, edge.z));
                return lerp(_FillColor, _WireColor, wire);
            }
            ENDHLSL
        }
    }

    FallBack Off
}

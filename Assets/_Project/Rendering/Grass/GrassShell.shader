// Shell grass (G1d): a few alpha-tested layers above the pitch ground around the goal and penalty area, drawn as
// one MeshRenderer (mesh built by Fifini.Runtime.Grass.GrassSystem from Fifini.Core.Grass.GrassLayout).
// Vertex data: position = root on the ground, uv.x = layer height h (0..1], uv.y = edge fade (0..1).
// Strands are a hashed cell pattern in world XZ; each layer keeps the strands taller than its height. Wind
// (FifiniWind from Rendering/Shared/FifiniNoise.hlsl, sampled per vertex) shears the upper layers; strands fade into
// the pitch ground at the area's edges and far from the camera. No compute shaders, no trample map.
Shader "Fifini/GrassShell"
{
    Properties
    {
        _BaseColor ("Root colour", Color) = (0.10, 0.25, 0.07, 1)
        _TipColor ("Tip colour", Color) = (0.36, 0.58, 0.20, 1)
        _DryColor ("Variation colour", Color) = (0.50, 0.55, 0.22, 1)
        _TranslucencyColor ("Translucency colour", Color) = (0.75, 1.0, 0.35, 1)
        _ColorVariation ("Colour variation", Range(0, 1)) = 0.35
        _RootAO ("Root AO (1 = none)", Range(0, 1)) = 0.3
        _Translucency ("Translucency", Range(0, 2)) = 0.5
        _SheenStrength ("Specular sheen", Range(0, 1)) = 0.15
        _SheenPower ("Sheen power", Range(2, 128)) = 16
        _Wrap ("Diffuse wrap", Range(0, 1)) = 0.4
        [Header(Shells set by GrassSystem)]
        _ShellHeight ("Grass height (m)", Float) = 0.05
        _ShellCount ("Layer count", Float) = 8
        _StrandsPerMetre ("Strands per metre", Float) = 40
        _ShellFadeDistance ("Fade distance (m)", Float) = 70
        [Header(Mowing stripes copied from the pitch material)]
        _StripeWidth ("Stripe width (m)", Float) = 5.5
        _StripeContrast ("Stripe contrast", Range(0, 0.5)) = 0.14
        _StripeViewDependence ("View dependence", Range(0, 1)) = 0.6
        _CrossStripes ("Cross stripes", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" }
        Cull Off

        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/_Project/Rendering/Shared/FifiniNoise.hlsl"
        #include "Assets/_Project/Rendering/Grass/GrassCommon.hlsl"
        #include "Assets/_Project/Rendering/Grass/GrassLighting.hlsl"

        struct ShellAttributes
        {
            float4 positionOS : POSITION;
            float2 uv         : TEXCOORD0;     // x layer height h, y edge fade
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct ShellVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float4 data       : TEXCOORD1;     // xy wind offset of the tips (m), z h (0..1), w edge fade
            float  fogFactor  : TEXCOORD2;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        ShellVaryings ShellVert(ShellAttributes v)
        {
            ShellVaryings o = (ShellVaryings)0;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

            float h = v.uv.x;
            float3 rootWS = TransformObjectToWorld(v.positionOS.xyz);
            float3 positionWS = rootWS + float3(0.0, 0.003 + h * _ShellHeight, 0.0);

            // Same wind sample for every layer of a column, so the strands stay continuous.
            float3 samplePos = float3(rootWS.x, _ShellHeight, rootWS.z);
            float3 windNow = FifiniWind(samplePos, _FifiniSimTime);
            float3 windLag = FifiniWind(samplePos, _FifiniSimTime - FIFINI_GRASS_SWAY_LAG);
            float2 bend = FifiniGrassBend(windNow, windLag, 1.0) * _ShellHeight;

            o.positionWS = positionWS;
            o.positionCS = TransformWorldToHClip(positionWS);
            o.data = float4(bend, h, v.uv.y);
            o.fogFactor = ComputeFogFactor(o.positionCS.z);
            return o;
        }

        float FifiniStrandUnit(uint h) { return FifiniHashToUnit(FifiniHash(h)); }

        // Alpha test shared by every pass. Returns false when the pixel is not covered by a strand.
        bool ShellCoverage(ShellVaryings i, out float3 normalWS, out float colorVariation)
        {
            normalWS = float3(0, 1, 0);
            colorVariation = 0;
            // Derivatives first, outside any branch: strand cells per pixel.
            float footprint = max(fwidth(i.positionWS.x), fwidth(i.positionWS.z)) * _StrandsPerMetre;
            float h = i.data.z;
            float camDistance = distance(_WorldSpaceCameraPos, i.positionWS);
            float visible = FifiniGrassShellFade(camDistance, _ShellFadeDistance) * saturate(i.data.w);
            if (visible <= 0.0) return false;

            // Tips are sheared by the wind (quadratic in h, GrassBending.ShellOffset).
            float2 p = i.positionWS.xz - i.data.xy * (h * h);
            float2 g = p * _StrandsPerMetre;
            float2 cell = floor(g);
            float2 f = g - cell;
            uint seed = FifiniHash3((int)cell.x, (int)cell.y, 1013);
            float2 center = 0.2 + 0.6 * float2(FifiniStrandUnit(seed), FifiniStrandUnit(seed ^ 0x68E31DA4u));
            float strandHeight = (0.55 + 0.45 * FifiniStrandUnit(seed + 0xB5297A4Du)) * visible;
            colorVariation = FifiniStrandUnit(seed ^ 0x1B56C4E9u);

            float2 toCenter = f - center;
            float radius = 0.5 * (1.0 - h / max(strandHeight, 1e-3));
            bool strand = h <= strandHeight && length(toCenter) <= radius;

            // Far away a cell is smaller than a pixel: switch to dithered expected coverage to avoid shimmer.
            float farBlend = saturate(footprint * 2.0 - 0.5);
            if (farBlend > 0.0)
            {
                float coverage = saturate((0.8 * visible - h) * 1.6) * 0.8;
                float2 pixel = i.positionCS.xy + h * _ShellCount * 5.588238;
                float ditherNoise = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
                bool dithered = ditherNoise < coverage;
                strand = farBlend >= 1.0 ? dithered : (FifiniStrandUnit(asuint(farBlend) ^ seed) < farBlend ? dithered : strand);
            }

            normalWS = normalize(float3(toCenter.x * 1.5, 1.0, toCenter.y * 1.5));
            return strand;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex ShellVert
            #pragma fragment ShellFrag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            half4 ShellFrag(ShellVaryings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 normalWS;
                float colorVariation;
                if (!ShellCoverage(i, normalWS, colorVariation)) discard;
                float h = i.data.z;
                half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 albedo = FifiniGrassAlbedoAt(h, colorVariation, i.positionWS);
                half3 color = FifiniGrassShade(albedo, (half3)normalWS, V, i.positionWS, h);
                return half4(MixFog(color, i.fogFactor), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R

            HLSLPROGRAM
            #pragma vertex ShellVert
            #pragma fragment ShellDepthFrag
            #pragma multi_compile_instancing

            half ShellDepthFrag(ShellVaryings i) : SV_Target
            {
                float3 n; float c;
                if (!ShellCoverage(i, n, c)) discard;
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            HLSLPROGRAM
            #pragma vertex ShellVert
            #pragma fragment ShellDepthNormalsFrag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_instancing

            half4 ShellDepthNormalsFrag(ShellVaryings i) : SV_Target
            {
                float3 n; float c;
                if (!ShellCoverage(i, n, c)) discard;
                return FifiniPackDepthNormal((half3)n);
            }
            ENDHLSL
        }
    }

    FallBack Off
}

// Mid-distance grass: alpha-tested shell layers above the pitch ground (B4's), drawn with
// Graphics.RenderPrimitives (procedural grid; SV_InstanceID = shell index). Strands are a hashed cell
// pattern in world XZ; each shell keeps the strands taller than its height. Wind (FifiniWind, per
// vertex) shears the upper shells, the trample map flattens and pushes strands.
// Shells fade in past the blade band and fade out far away, leaving only the ground.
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
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" }
        Cull Off

        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/_Project/Rendering/Shared/FifiniNoise.hlsl"
        #include "GrassCommon.hlsl"
        #include "GrassLighting.hlsl"

        SamplerState fifini_linear_clamp_sampler;

        float4 _ShellGrid;        // x cells along X, y cells along Z, z shell count, w total shell height (m)
        float4 _ShellLod;         // x start distance, y end distance, z strands per metre, w trample enabled

        struct ShellVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float4 data : TEXCOORD1;     // xy wind offset (m), z h (0..1), w fog factor
            float shell : TEXCOORD2;
        };

        static const float2 kCorners[6] = { float2(0, 0), float2(0, 1), float2(1, 1), float2(0, 0), float2(1, 1), float2(1, 0) };

        ShellVaryings ShellVert(uint vertexId : SV_VertexID, uint instanceId : SV_InstanceID)
        {
            ShellVaryings o = (ShellVaryings)0;
            uint cellsX = max(1u, (uint)_ShellGrid.x);
            uint cell = vertexId / 6u;
            float2 cellXZ = float2(cell % cellsX, cell / cellsX);
            float2 cellSize = _FifiniGrassArea.zw / max(_ShellGrid.xy, 1.0);
            float2 xz = _FifiniGrassArea.xy + (cellXZ + kCorners[vertexId % 6u]) * cellSize;

            float shellCount = max(1.0, _ShellGrid.z);
            float h = (instanceId + 1.0) / shellCount;
            float3 positionWS = float3(xz.x, 0.003 + h * _ShellGrid.w, xz.y);

            // Collapse cells that are entirely outside the shell band (cheap vertex-level culling).
            float2 cellCenter = _FifiniGrassArea.xy + (cellXZ + 0.5) * cellSize;
            float d = distance(_WorldSpaceCameraPos, float3(cellCenter.x, 0, cellCenter.y));
            float halfDiag = 0.5 * length(cellSize) + 0.5;
            if (d - halfDiag > _ShellLod.y || d + halfDiag < _ShellLod.x)
            {
                o.positionCS = float4(0, 0, -2, 1);     // outside the clip volume, triangle is dropped
                return o;
            }

            float3 windNow = FifiniWind(positionWS, _FifiniSimTime);
            float3 windLag = FifiniWind(positionWS, _FifiniSimTime - FIFINI_GRASS_SWAY_LAG);
            float2 bend = FifiniGrassBend(windNow, windLag, 1.0) * _ShellGrid.w;

            o.positionWS = positionWS;
            o.positionCS = TransformWorldToHClip(positionWS);
            o.data = float4(bend, h, ComputeFogFactor(o.positionCS.z));
            o.shell = instanceId;
            return o;
        }

        float FifiniUnit(uint h) { return FifiniHashToUnit(FifiniHash(h)); }

        // Alpha test shared by every pass. Returns false when the pixel is not covered by a strand.
        bool ShellCoverage(ShellVaryings i, out float3 normalWS, out float colorVariation)
        {
            normalWS = float3(0, 1, 0);
            colorVariation = 0;
            // Derivatives first, outside any branch: strand cells per pixel.
            float footprint = max(fwidth(i.positionWS.x), fwidth(i.positionWS.z)) * _ShellLod.z;
            float h = i.data.z;
            float d = distance(_WorldSpaceCameraPos, i.positionWS);
            float fadeWidth = max(1.0, _ShellLod.x * 0.5);
            float visible = smoothstep(_ShellLod.x, _ShellLod.x + fadeWidth, d) * (1.0 - smoothstep(_ShellLod.y * 0.7, _ShellLod.y, d));
            if (visible <= 0.0) return false;

            float flatten = 0;
            float2 push = 0;
            if (_ShellLod.w > 0.5)
            {
                float4 t = _FifiniTrampleMap.SampleLevel(fifini_linear_clamp_sampler, FifiniGrassAreaUv(i.positionWS), 0);
                flatten = saturate(t.z);
                push = t.xy;
            }

            float2 p = i.positionWS.xz - (i.data.xy * (1.0 - 0.8 * flatten) + push * _ShellGrid.w) * h * h;
            float2 g = p * _ShellLod.z;
            float2 cell = floor(g);
            float2 f = g - cell;
            uint seed = FifiniHash3((int)cell.x, (int)cell.y, 1013);
            float2 center = 0.2 + 0.6 * float2(FifiniUnit(seed), FifiniUnit(seed ^ 0x68E31DA4u));
            float strandHeight = (0.55 + 0.45 * FifiniUnit(seed + 0xB5297A4Du)) * visible * (1.0 - 0.75 * flatten);
            colorVariation = FifiniUnit(seed ^ 0x1B56C4E9u);

            float2 toCenter = f - center;
            float radius = 0.5 * (1.0 - h / max(strandHeight, 1e-3));
            bool strand = h <= strandHeight && length(toCenter) <= radius;

            // Far away a cell is smaller than a pixel: switch to dithered expected coverage to avoid shimmer.
            float blend = saturate(footprint * 2.0 - 0.5);
            if (blend > 0.0)
            {
                float coverage = saturate((0.8 * visible * (1.0 - 0.75 * flatten) - h) * 1.6) * 0.8;
                float2 pixel = i.positionCS.xy + i.shell * 5.588238;
                float noise = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
                bool dithered = noise < coverage;
                strand = blend >= 1.0 ? dithered : (FifiniUnit(asuint(blend) ^ seed) < blend ? dithered : strand);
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
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile _ FIFINI_SHADING_FLAT FIFINI_SHADING_GOURAUD FIFINI_SHADING_PHONG

            half4 Frag(ShellVaryings i) : SV_Target
            {
                float3 normalWS;
                float colorVariation;
                if (!ShellCoverage(i, normalWS, colorVariation)) discard;
                float h = i.data.z;
            #if defined(FIFINI_SHADING_FLAT) || defined(FIFINI_SHADING_GOURAUD)
                normalWS = float3(0, 1, 0);     // shells have no per-vertex normal variation to interpolate
            #endif
                half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 color = FifiniGrassShade(FifiniGrassAlbedoAt(h, colorVariation, i.positionWS), normalWS, V, i.positionWS, h);
                return half4(MixFog(color, i.data.w), 1.0);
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
            #pragma fragment Frag

            half Frag(ShellVaryings i) : SV_Target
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
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            half4 Frag(ShellVaryings i) : SV_Target
            {
                float3 n; float c;
                if (!ShellCoverage(i, n, c)) discard;
                return FifiniPackDepthNormal(n);
            }
            ENDHLSL
        }
    }

    FallBack Off
}

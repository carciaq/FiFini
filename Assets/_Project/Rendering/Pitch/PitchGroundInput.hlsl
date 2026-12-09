// Pitch ground: grass colour variation, mowing stripes, goalmouth wear and every regulation marking,
// computed per pixel from world-space XZ (origin = centre of the goal line, +Z into the pitch).
// Geometry values are material properties written by the B4 build step from Fifini.Core.SetPieces.PitchGeometry.
#ifndef FIFINI_PITCH_GROUND_INPUT_INCLUDED
#define FIFINI_PITCH_GROUND_INPUT_INCLUDED

#include "Assets/_Project/Rendering/Environment/FifiniSceneLit.hlsl"
#include "Assets/_Project/Rendering/Shared/FifiniNoise.hlsl"
#include "Assets/_Project/Rendering/Shared/FifiniPitchLines.hlsl"

CBUFFER_START(UnityPerMaterial)
    half4 _GrassColorA;
    half4 _GrassColorB;
    half4 _RunOffColor;
    half4 _LineColor;
    half4 _WearColor;
    float _StripeWidth;
    float _StripeContrast;
    float _StripeViewDependence;
    float _CrossStripes;
    float _NoiseScale;
    float _NoiseStrength;
    float _DetailStrength;
    float _Smoothness;
    float _LineSmoothness;
    float _WearAmount;
    float _LineWear;
    float _LineBrightness;
    // Geometry (metres)
    float _PitchHalfWidth;
    float _PitchLength;
    float _LineWidth;
    float _GoalHalfWidth;
    float _GoalAreaDepth;
    float _GoalAreaHalfWidth;
    float _PenaltyAreaDepth;
    float _PenaltyAreaHalfWidth;
    float _PenaltySpotDistance;
    float _PenaltyArcRadius;
    float _CornerArcRadius;
    float _CentreCircleRadius;
    float _SpotRadius;
CBUFFER_END

float PitchSq(float x) { return x * x; }

// The marking distance field lives in Rendering/Shared/FifiniPitchLines.hlsl (shared with the grass blades).
FifiniPitchLineGeometry PitchLineGeometry()
{
    FifiniPitchLineGeometry g;
    g.pitchHalfWidth = _PitchHalfWidth;
    g.pitchLength = _PitchLength;
    g.lineWidth = _LineWidth;
    g.goalAreaDepth = _GoalAreaDepth;
    g.goalAreaHalfWidth = _GoalAreaHalfWidth;
    g.penaltyAreaDepth = _PenaltyAreaDepth;
    g.penaltyAreaHalfWidth = _PenaltyAreaHalfWidth;
    g.penaltySpotDistance = _PenaltySpotDistance;
    g.penaltyArcRadius = _PenaltyArcRadius;
    g.cornerArcRadius = _CornerArcRadius;
    g.centreCircleRadius = _CentreCircleRadius;
    g.spotRadius = _SpotRadius;
    return g;
}

FifiniSurface FifiniGetSurface(FifiniSceneVaryings i)
{
    FifiniSurface s = FifiniDefaultSurface();
    float2 p = i.positionWS.xz;
    float halfLength = _PitchLength * 0.5;
    float zz = p.y <= halfLength ? p.y : _PitchLength - p.y;    // distance from the nearest goal line
    float2 q = float2(abs(p.x), zz);
    float h = _LineWidth * 0.5;

    // 1 inside the playing area (incl. lines), fading to 0 over the run-off.
    float outside = max(abs(p.x) - _PitchHalfWidth - h, -zz - h);
    float onPitch = 1.0 - smoothstep(0.0, 0.25, outside);

    // Grass colour: large patches + fine detail.
    float macro = FifiniFbm(float3(p * _NoiseScale, 3.1), 3);
    float detail = FifiniGradientNoise(float3(p * 6.0, 7.7)) * 0.6 + FifiniGradientNoise(float3(p * 23.0, 1.3)) * 0.4;
    half3 grass = lerp(_GrassColorB.rgb, _GrassColorA.rgb, saturate(0.5 + macro * _NoiseStrength * 1.5));
    grass *= 1.0 + detail * _DetailStrength;

    // Mowing stripes: bands parallel to the goal line (alternating mowing direction). Blades lean along the
    // mowing direction, so a band looks lighter when its blades lean away from the viewer: view dependent.
    float band = floor(p.y / max(_StripeWidth, 0.1));
    float sz = frac(band * 0.5) < 0.25 ? 1.0 : -1.0;
    float bandX = floor(p.x / max(_StripeWidth, 0.1) + 0.5);
    float sx = frac(bandX * 0.5) < 0.25 ? 1.0 : -1.0;
    float sgn = lerp(sz, sz * sx, _CrossStripes);
    float3 toCam = _WorldSpaceCameraPos - i.positionWS;
    float2 toCamXZ = toCam.xz / max(length(toCam), 1e-3);
    float lean = -sgn * toCamXZ.y;                                // lean = sgn·(+Z); lighter when leaning away
    float stripe = lerp(sgn, lean * 1.6, _StripeViewDependence);
    grass *= 1.0 + _StripeContrast * stripe * onPitch;

    grass = lerp(_RunOffColor.rgb * (1.0 + detail * _DetailStrength), grass, onPitch);

    // Wear in the goalmouth and on the penalty mark (both ends).
    float mouth = exp(-(PitchSq(p.x / (_GoalHalfWidth * 0.8)) + PitchSq((zz - 1.4) / 1.8)));
    float spot = exp(-PitchSq(length(q - float2(0, _PenaltySpotDistance)) / 1.1)) * 0.7;
    float wear = saturate((mouth + spot) * _WearAmount * (0.65 + 0.7 * saturate(0.5 + detail)));
    grass = lerp(grass, _WearColor.rgb, wear);

    // Markings with analytic anti-aliasing; worn slightly by noise.
    float d = FifiniPitchMarkingDistance(q, PitchLineGeometry());
    float aa = max(fwidth(d), 1e-4);
    float lineMask = 1.0 - smoothstep(h - aa, h + aa, d);
    // Lines thinner than a pixel: keep their average brightness instead of flickering.
    lineMask *= saturate(h * 2.0 / max(aa, 1e-4) + 0.25);
    lineMask *= FifiniPitchLineWear(p, _LineWear);

    half3 lineCol = _LineColor.rgb * _LineBrightness * (0.94 + 0.06 * detail);
    s.albedo = lerp(grass, lineCol, lineMask);
    s.smoothness = lerp(_Smoothness * (0.85 + 0.3 * saturate(0.5 + macro)), _LineSmoothness, lineMask);
    s.occlusion = lerp(0.82 + 0.18 * saturate(0.6 + detail), 1.0, lineMask);
    s.metallic = 0;
    return s;
}

#endif

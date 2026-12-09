// Pitch ground: grass colour variation, mowing stripes, goalmouth wear and every regulation marking,
// computed per pixel from world-space XZ (origin = centre of the goal line, +Z into the pitch).
// Geometry values are material properties written by the B4 build step from Fifini.Core.SetPieces.PitchGeometry.
#ifndef FIFINI_PITCH_GROUND_INPUT_INCLUDED
#define FIFINI_PITCH_GROUND_INPUT_INCLUDED

#include "Assets/_Project/Rendering/Environment/FifiniSceneLit.hlsl"
#include "Assets/_Project/Rendering/Shared/FifiniNoise.hlsl"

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

// Distance (m) from p = (|x|, distance to the nearest goal line) to the centre line of the nearest marking.
// Convention: boundary lines (goal line, touchline, halfway line) are centred on the boundary (the project
// origin is the centre of the goal line); box lines, arcs and circles lie inside the measured size.
float PitchMarkingDistance(float2 q, float halfLength)
{
    float h = _LineWidth * 0.5;
    float W = _PitchHalfWidth;
    float d = 1e4;

    d = min(d, FifiniSdSegment(q, float2(0, 0), float2(W, 0)));                    // goal line
    d = min(d, FifiniSdSegment(q, float2(W, 0), float2(W, halfLength)));           // touchline
    d = min(d, FifiniSdSegment(q, float2(0, halfLength), float2(W, halfLength)));  // halfway line

    float gaZ = _GoalAreaDepth - h, gaX = _GoalAreaHalfWidth - h;                  // goal area (6-yard box)
    d = min(d, FifiniSdSegment(q, float2(0, gaZ), float2(gaX, gaZ)));
    d = min(d, FifiniSdSegment(q, float2(gaX, 0), float2(gaX, gaZ)));

    float paZ = _PenaltyAreaDepth - h, paX = _PenaltyAreaHalfWidth - h;            // penalty area (18-yard box)
    d = min(d, FifiniSdSegment(q, float2(0, paZ), float2(paX, paZ)));
    d = min(d, FifiniSdSegment(q, float2(paX, 0), float2(paX, paZ)));

    float rSpot = length(q - float2(0, _PenaltySpotDistance));
    d = min(d, rSpot - _SpotRadius + h);                                           // penalty mark (disc)
    float arc = abs(rSpot - (_PenaltyArcRadius - h));                              // penalty arc, outside the area
    d = min(d, q.y > paZ ? arc : 1e4);

    float rCorner = length(q - float2(W, 0));                                      // corner arc (inside the pitch)
    float corner = abs(rCorner - (_CornerArcRadius - h));
    d = min(d, (q.x <= W && q.y >= 0) ? corner : 1e4);

    float rCentre = length(q - float2(0, halfLength));                             // centre circle + mark
    d = min(d, abs(rCentre - (_CentreCircleRadius - h)));
    d = min(d, rCentre - _SpotRadius + h);
    return d;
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
    float d = PitchMarkingDistance(q, halfLength);
    float aa = max(fwidth(d), 1e-4);
    float line = 1.0 - smoothstep(h - aa, h + aa, d);
    // Lines thinner than a pixel: keep their average brightness instead of flickering.
    line *= saturate(h * 2.0 / max(aa, 1e-4) + 0.25);
    float lineNoise = FifiniGradientNoise(float3(p * 3.0, 11.0));
    line *= 1.0 - _LineWear * saturate(0.4 + lineNoise);

    half3 lineCol = _LineColor.rgb * _LineBrightness * (0.94 + 0.06 * detail);
    s.albedo = lerp(grass, lineCol, line);
    s.smoothness = lerp(_Smoothness * (0.85 + 0.3 * saturate(0.5 + macro)), _LineSmoothness, line);
    s.occlusion = lerp(0.82 + 0.18 * saturate(0.6 + detail), 1.0, line);
    s.metallic = 0;
    return s;
}

#endif

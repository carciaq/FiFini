// Regulation pitch markings as a 2D distance field, shared by the pitch ground (B4) and the grass (B3) so painted
// lines look the same on the ground and on the blades growing over them.
//
// World space: origin = centre of the goal line, +Z into the pitch, X across. Both halves are mirrored, so a point
// is folded to q = (|x|, distance to the nearest goal line) before measuring.
//
// The pitch shader fills FifiniPitchLineGeometry from its material; everything else uses the globals uploaded by
// Fifini.Runtime.Shared.PitchLineGlobals (copied from the pitch material at runtime): FifiniPitchLineMaskGlobal().
#ifndef FIFINI_PITCH_LINES_INCLUDED
#define FIFINI_PITCH_LINES_INCLUDED

#include "Assets/_Project/Rendering/Shared/FifiniNoise.hlsl"

struct FifiniPitchLineGeometry
{
    float pitchHalfWidth;
    float pitchLength;
    float lineWidth;
    float goalAreaDepth;
    float goalAreaHalfWidth;
    float penaltyAreaDepth;
    float penaltyAreaHalfWidth;
    float penaltySpotDistance;
    float penaltyArcRadius;
    float cornerArcRadius;
    float centreCircleRadius;
    float spotRadius;
};

float FifiniLineSdSegment(float2 p, float2 a, float2 b)
{
    float2 pa = p - a, ba = b - a;
    float t = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
    return length(pa - ba * t);
}

// Folds a world XZ point onto one quarter: (|x|, distance to the nearest goal line).
float2 FifiniPitchFold(float2 xz, float pitchLength)
{
    float halfLength = pitchLength * 0.5;
    float zz = xz.y <= halfLength ? xz.y : pitchLength - xz.y;
    return float2(abs(xz.x), zz);
}

// Distance (m) from the folded point q to the centre line of the nearest marking.
// Boundary lines (goal line, touchline, halfway line) are centred on the boundary; box lines, arcs and circles lie
// inside the measured size.
float FifiniPitchMarkingDistance(float2 q, FifiniPitchLineGeometry g)
{
    float h = g.lineWidth * 0.5;
    float W = g.pitchHalfWidth;
    float halfLength = g.pitchLength * 0.5;
    float d = 1e4;

    d = min(d, FifiniLineSdSegment(q, float2(0, 0), float2(W, 0)));                    // goal line
    d = min(d, FifiniLineSdSegment(q, float2(W, 0), float2(W, halfLength)));           // touchline
    d = min(d, FifiniLineSdSegment(q, float2(0, halfLength), float2(W, halfLength)));  // halfway line

    float gaZ = g.goalAreaDepth - h, gaX = g.goalAreaHalfWidth - h;                    // goal area (6-yard box)
    d = min(d, FifiniLineSdSegment(q, float2(0, gaZ), float2(gaX, gaZ)));
    d = min(d, FifiniLineSdSegment(q, float2(gaX, 0), float2(gaX, gaZ)));

    float paZ = g.penaltyAreaDepth - h, paX = g.penaltyAreaHalfWidth - h;              // penalty area (18-yard box)
    d = min(d, FifiniLineSdSegment(q, float2(0, paZ), float2(paX, paZ)));
    d = min(d, FifiniLineSdSegment(q, float2(paX, 0), float2(paX, paZ)));

    float rSpot = length(q - float2(0, g.penaltySpotDistance));
    d = min(d, rSpot - g.spotRadius + h);                                              // penalty mark (disc)
    float arc = abs(rSpot - (g.penaltyArcRadius - h));                                 // penalty arc, outside the area
    d = min(d, q.y > paZ ? arc : 1e4);

    float rCorner = length(q - float2(W, 0));                                          // corner arc (inside the pitch)
    float corner = abs(rCorner - (g.cornerArcRadius - h));
    d = min(d, (q.x <= W && q.y >= 0) ? corner : 1e4);

    float rCentre = length(q - float2(0, halfLength));                                 // centre circle + mark
    d = min(d, abs(rCentre - (g.centreCircleRadius - h)));
    d = min(d, rCentre - g.spotRadius + h);
    return d;
}

// Paint wear factor (0..1 multiplier on the line coverage) at world XZ; same noise as the pitch shader.
float FifiniPitchLineWear(float2 xz, float wear)
{
    float n = FifiniGradientNoise(float3(xz * 3.0, 11.0));
    return 1.0 - wear * saturate(0.4 + n);
}

// ---------------------------------------------------------------------------------------------------------------
// Globals (PitchLineGlobals). _FifiniPitchLineParams0.w = 0 means "not uploaded": the mask is then 0 everywhere.
float4 _FifiniPitchLineParams0;   // pitchHalfWidth, pitchLength, lineWidth, enabled
float4 _FifiniPitchLineParams1;   // goalAreaDepth, goalAreaHalfWidth, penaltyAreaDepth, penaltyAreaHalfWidth
float4 _FifiniPitchLineParams2;   // penaltySpotDistance, penaltyArcRadius, cornerArcRadius, centreCircleRadius
float4 _FifiniPitchLineParams3;   // spotRadius, lineWear, lineBrightness, unused
float4 _FifiniPitchLineColor;     // rgb linear line colour

FifiniPitchLineGeometry FifiniPitchLineGeometryGlobal()
{
    FifiniPitchLineGeometry g;
    g.pitchHalfWidth = _FifiniPitchLineParams0.x;
    g.pitchLength = _FifiniPitchLineParams0.y;
    g.lineWidth = _FifiniPitchLineParams0.z;
    g.goalAreaDepth = _FifiniPitchLineParams1.x;
    g.goalAreaHalfWidth = _FifiniPitchLineParams1.y;
    g.penaltyAreaDepth = _FifiniPitchLineParams1.z;
    g.penaltyAreaHalfWidth = _FifiniPitchLineParams1.w;
    g.penaltySpotDistance = _FifiniPitchLineParams2.x;
    g.penaltyArcRadius = _FifiniPitchLineParams2.y;
    g.cornerArcRadius = _FifiniPitchLineParams2.z;
    g.centreCircleRadius = _FifiniPitchLineParams2.w;
    g.spotRadius = _FifiniPitchLineParams3.x;
    return g;
}

// Line coverage 0..1 at world XZ from the globals (with paint wear). `soften` widens the edge (m), e.g. for blades
// whose tips lean across the line edge.
float FifiniPitchLineMaskGlobal(float2 xz, float soften)
{
    if (_FifiniPitchLineParams0.w < 0.5) return 0.0;
    FifiniPitchLineGeometry g = FifiniPitchLineGeometryGlobal();
    float d = FifiniPitchMarkingDistance(FifiniPitchFold(xz, g.pitchLength), g);
    float h = g.lineWidth * 0.5;
    float s = max(soften, 1e-4);
    float lineMask = 1.0 - smoothstep(h - s, h + s, d);
    return lineMask * FifiniPitchLineWear(xz, _FifiniPitchLineParams3.y);
}

#endif

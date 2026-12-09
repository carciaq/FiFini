// Shared grass math. HLSL copies of Fifini.Core.Grass (GrassLod, GrassBending, TrampleModel):
// keep the constants and formulas in sync (Core.Tests/WindGrassHlslSyncTests.cs checks the constants).
#ifndef FIFINI_GRASS_COMMON_INCLUDED
#define FIFINI_GRASS_COMMON_INCLUDED

#define FIFINI_GRASS_FAR_FADE_FRACTION 0.25
#define FIFINI_GRASS_MAX_WIDTH_COMPENSATION 2.5
#define FIFINI_GRASS_MAX_BEND 0.85
#define FIFINI_GRASS_DRAG_RESPONSE 0.02
#define FIFINI_GRASS_OVERSHOOT 0.6
#define FIFINI_GRASS_SWAY_LAG 0.35
#define FIFINI_GRASS_MAX_TOTAL_BEND 0.95

// One blade instance, written by GrassGenerate.compute, read by GrassBlade.shader. 48 bytes.
struct FifiniGrassBlade
{
    float4 positionHeight;  // xyz root (world), w height (m)
    float4 shape;           // x width (m), y facing (rad), z lean (fraction of height), w color variation 0..1
    float4 bend;            // xy horizontal tip offset / height (x, z), z flatten amount 0..1, w unused
};

// Grass area & trample map (globals so other shaders, e.g. the pitch, can read the trample map too).
float4 _FifiniGrassArea;            // minX, minZ, sizeX, sizeZ
Texture2D<float4> _FifiniTrampleMap;

float2 FifiniGrassAreaUv(float3 positionWS)
{
    return (positionWS.xz - _FifiniGrassArea.xy) / max(_FifiniGrassArea.zw, 1e-3);
}

float FifiniGrassDensityFactor(float distance, float nearDist, float farDist)
{
    if (farDist <= 0.0 || distance >= farDist) return 0.0;
    nearDist = max(1e-3, min(nearDist, farDist));
    float f = distance <= nearDist ? 1.0 : (nearDist / distance) * (nearDist / distance);
    float fadeStart = farDist * (1.0 - FIFINI_GRASS_FAR_FADE_FRACTION);
    float t = saturate((distance - fadeStart) / (farDist - fadeStart));
    return f * (1.0 - t * t * (3.0 - 2.0 * t));
}

float FifiniGrassWidthCompensation(float densityFactor)
{
    if (densityFactor <= 0.0) return FIFINI_GRASS_MAX_WIDTH_COMPENSATION;
    return min(FIFINI_GRASS_MAX_WIDTH_COMPENSATION, 1.0 / sqrt(min(1.0, densityFactor)));
}

// Horizontal tip offset / height from the wind now and FIFINI_GRASS_SWAY_LAG seconds ago.
float2 FifiniGrassBend(float3 windNow, float3 windLagged, float stiffness)
{
    float2 v = windNow.xz + FIFINI_GRASS_OVERSHOOT * (windNow.xz - windLagged.xz);
    float speed2 = dot(v, v);
    if (speed2 < 1e-8) return float2(0, 0);
    float b = FIFINI_GRASS_MAX_BEND * (1.0 - exp(-FIFINI_GRASS_DRAG_RESPONSE * speed2 / max(0.05, stiffness)));
    return v * rsqrt(speed2) * b;
}

float2 FifiniTrampleCombine(float2 windOffset, float2 trampleDirTimesAmount, float trampleAmount)
{
    float2 b = windOffset * (1.0 - 0.8 * saturate(trampleAmount)) + trampleDirTimesAmount * FIFINI_GRASS_MAX_TOTAL_BEND;
    float len = length(b);
    return len > FIFINI_GRASS_MAX_TOTAL_BEND ? b * (FIFINI_GRASS_MAX_TOTAL_BEND / len) : b;
}

float FifiniGrassTipHeight(float2 offset)
{
    return sqrt(max(0.0025, 1.0 - dot(offset, offset)));
}

// Stamp of a sphere on the trample map (TrampleModel.Stamp). Returns (dir.x, dir.z, amount).
float3 FifiniTrampleStamp(float2 texel, float3 center, float radius, float2 velocity, float grassHeight)
{
    float bottom = center.y - radius;
    float contact = saturate(1.0 - bottom / max(1e-3, grassHeight));
    if (contact <= 0.0 || radius <= 0.0) return float3(0, 0, 0);
    float footprint = radius * (0.5 + 0.75 * contact);
    float2 d = texel - center.xz;
    float dist = length(d);
    if (dist >= footprint) return float3(0, 0, 0);
    float q = dist / footprint;
    float amount = contact * (1.0 - q * q);
    float2 radial = dist > 1e-4 ? d / dist : float2(0, 0);
    float speed = length(velocity);
    float2 forward = speed > 0.2 ? velocity / speed : float2(0, 0);
    float2 dir = radial * 0.6 + forward * 0.8;
    float len = length(dir);
    dir = len > 1e-4 ? dir / len : float2(0, 0);
    return float3(dir, amount);
}

// Small hash helpers (deterministic per blade / strand), built on FifiniHash.
float FifiniHashToUnit(uint h) { return (h & 0x00FFFFFFu) / 16777216.0; }

#endif

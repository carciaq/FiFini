// Shared grass math. HLSL copies of Fifini.Core.Grass (GrassBending, GrassLod): keep the constants and formulas
// in sync (Core.Tests/WindGrassHlslSyncTests.cs checks the constants).
#ifndef FIFINI_GRASS_COMMON_INCLUDED
#define FIFINI_GRASS_COMMON_INCLUDED

#define FIFINI_GRASS_MAX_BEND 0.85
#define FIFINI_GRASS_DRAG_RESPONSE 0.02
#define FIFINI_GRASS_OVERSHOOT 0.6
#define FIFINI_GRASS_SWAY_LAG 0.35
#define FIFINI_GRASS_FADE_START_FRACTION 0.6

// Horizontal tip offset / height from the wind now and FIFINI_GRASS_SWAY_LAG seconds ago (GrassBending.TipOffset).
float2 FifiniGrassBend(float3 windNow, float3 windLagged, float stiffness)
{
    float2 v = windNow.xz + FIFINI_GRASS_OVERSHOOT * (windNow.xz - windLagged.xz);
    float speed2 = dot(v, v);
    if (speed2 < 1e-8) return float2(0, 0);
    float b = FIFINI_GRASS_MAX_BEND * (1.0 - exp(-FIFINI_GRASS_DRAG_RESPONSE * speed2 / max(0.05, stiffness)));
    return v * rsqrt(speed2) * b;
}

// Strand height multiplier at a camera distance (GrassLod.DistanceFade): 1 near, smoothly 0 at fadeDistance.
float FifiniGrassShellFade(float camDistance, float fadeDistance)
{
    if (fadeDistance <= 0.0 || camDistance >= fadeDistance) return 0.0;
    float fadeStart = fadeDistance * FIFINI_GRASS_FADE_START_FRACTION;
    float t = saturate((camDistance - fadeStart) / (fadeDistance - fadeStart));
    return 1.0 - t * t * (3.0 - 2.0 * t);
}

// Small hash helper (deterministic per strand), built on FifiniHash.
float FifiniHashToUnit(uint h) { return (h & 0x00FFFFFFu) / 16777216.0; }

#endif

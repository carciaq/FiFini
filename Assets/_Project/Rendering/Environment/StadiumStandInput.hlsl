// Stadium stands (B4): concrete/steel tinted by vertex colour; where vertex alpha = 1 the surface is seating
// and gets a procedural crowd (one cell per seat: occupied seats show a spectator, empty ones the seat colour).
// UV convention on seating: u = metres along the row, v = row index (+0..0.5 riser, +0.5..1 tread).
#ifndef FIFINI_STADIUM_STAND_INPUT_INCLUDED
#define FIFINI_STADIUM_STAND_INPUT_INCLUDED

#include "Assets/_Project/Rendering/Environment/FifiniSceneLit.hlsl"
#include "Assets/_Project/Rendering/Shared/FifiniNoise.hlsl"

CBUFFER_START(UnityPerMaterial)
    half4 _BaseColor;
    half4 _SeatColor;
    half4 _TeamColorA;
    half4 _TeamColorB;
    half4 _TeamColorC;
    float _CrowdDensity;
    float _SeatWidth;
    float _Smoothness;
    float _Metallic;
CBUFFER_END

float StandRand(uint h, uint shift) { return ((h >> shift) & 1023u) / 1023.0; }

half3 CrowdAlbedo(float2 uv, out half crowdOcclusion)
{
    float row = floor(uv.y);
    float xSeat = uv.x / max(_SeatWidth, 0.1) + row * 0.37;     // stagger rows
    float seat = floor(xSeat);
    uint h = FifiniHash3((int)seat, (int)row, 17);
    float fx = frac(xSeat), fy = frac(uv.y);

    float occupied = step(StandRand(h, 0u), _CrowdDensity);
    float pick = StandRand(h, 10u);
    float shade = 0.55 + 0.6 * StandRand(h, 20u);

    half3 shirt = pick < 0.45 ? _TeamColorA.rgb : (pick < 0.68 ? _TeamColorB.rgb : (pick < 0.8 ? _TeamColorC.rgb
                : half3(0.12, 0.12, 0.13) + StandRand(h, 5u) * 0.35));
    shirt *= shade;
    half3 skin = lerp(half3(0.25, 0.15, 0.1), half3(0.75, 0.55, 0.42), StandRand(h, 15u));
    half3 legs = half3(0.05, 0.05, 0.06);

    // Spectator silhouette inside the seat cell.
    float body = step(0.14, fx) * step(fx, 0.86);
    float head = step(0.36, fx) * step(fx, 0.64) * step(0.8, fy);
    half3 person = fy < 0.3 ? legs : (fy < 0.8 ? shirt : lerp(shirt * 0.6, skin, head));
    person = lerp(_SeatColor.rgb * 0.35, person, body);

    half3 seatCol = _SeatColor.rgb * (fy < 0.5 ? 0.55 : 1.0);
    half3 detailed = lerp(seatCol, person, occupied);

    // Far away the seat grid is smaller than a pixel: fade to the average crowd colour to avoid shimmering.
    half3 average = lerp(_SeatColor.rgb * 0.8,
        (_TeamColorA.rgb * 0.45 + _TeamColorB.rgb * 0.23 + _TeamColorC.rgb * 0.12 + 0.25 * 0.2) * 0.75,
        _CrowdDensity);
    float footprint = max(fwidth(xSeat), fwidth(uv.y));
    float far = saturate(footprint * 1.5 - 0.35);
    crowdOcclusion = lerp(fx < 0.1 || fx > 0.9 ? 0.6 : 1.0, 0.85, far);
    return lerp(detailed, average, far);
}

FifiniSurface FifiniGetSurface(FifiniSceneVaryings i)
{
    FifiniSurface s = FifiniDefaultSurface();
    half3 baseCol = i.color.rgb * _BaseColor.rgb;
    float grime = FifiniGradientNoise(i.positionWS * 0.35) * 0.5 + 0.5;
    baseCol *= 0.85 + 0.25 * grime;
    s.albedo = baseCol;
    s.smoothness = _Smoothness;
    s.metallic = _Metallic * (1.0 - i.color.a);
    s.occlusion = 1;
    // Evaluated unconditionally (it uses screen-space derivatives), then selected by the seating mask.
    half occ;
    half3 crowd = CrowdAlbedo(i.uv, occ);
    half seating = step(0.5, i.color.a);
    s.albedo = lerp(s.albedo, crowd, seating);
    s.occlusion = lerp(1.0, occ, seating);
    s.smoothness = lerp(s.smoothness, 0.12, seating);
    s.metallic = lerp(s.metallic, 0.0, seating);
    return s;
}

#endif

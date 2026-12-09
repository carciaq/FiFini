// 1:1 HLSL port of Fifini.Core.Math.Noise and Fifini.Core.Wind.NoiseWindField.
// Keep in sync with Assets/_Project/Core/Math/Noise.cs and Core/Wind/NoiseWindField.cs:
// grass (GPU) and cloth/ball (CPU) must feel the same gust at the same place and time.
#ifndef FIFINI_NOISE_INCLUDED
#define FIFINI_NOISE_INCLUDED

uint FifiniHash(uint x)
{
    x = x * 747796405u + 2891336453u;
    uint word = ((x >> ((x >> 28u) + 4u)) ^ x) * 277803737u;
    return (word >> 22u) ^ word;
}

uint FifiniHash3(int x, int y, int z)
{
    return FifiniHash(asuint(x) ^ FifiniHash(asuint(y) ^ FifiniHash(asuint(z))));
}

float FifiniGrad(uint h, float x, float y, float z)
{
    switch (h % 12u)
    {
        case 0u: return  x + y;
        case 1u: return -x + y;
        case 2u: return  x - y;
        case 3u: return -x - y;
        case 4u: return  x + z;
        case 5u: return -x + z;
        case 6u: return  x - z;
        case 7u: return -x - z;
        case 8u: return  y + z;
        case 9u: return -y + z;
        case 10u: return y - z;
        default: return -y - z;
    }
}

float FifiniFade(float t) { return t * t * t * (t * (t * 6.0 - 15.0) + 10.0); }

float FifiniGradientNoise(float3 p)
{
    int3 i = (int3)floor(p);
    float3 f = p - (float3)i;
    float3 u = float3(FifiniFade(f.x), FifiniFade(f.y), FifiniFade(f.z));

    float n000 = FifiniGrad(FifiniHash3(i.x,     i.y,     i.z    ), f.x,     f.y,     f.z    );
    float n100 = FifiniGrad(FifiniHash3(i.x + 1, i.y,     i.z    ), f.x - 1, f.y,     f.z    );
    float n010 = FifiniGrad(FifiniHash3(i.x,     i.y + 1, i.z    ), f.x,     f.y - 1, f.z    );
    float n110 = FifiniGrad(FifiniHash3(i.x + 1, i.y + 1, i.z    ), f.x - 1, f.y - 1, f.z    );
    float n001 = FifiniGrad(FifiniHash3(i.x,     i.y,     i.z + 1), f.x,     f.y,     f.z - 1);
    float n101 = FifiniGrad(FifiniHash3(i.x + 1, i.y,     i.z + 1), f.x - 1, f.y,     f.z - 1);
    float n011 = FifiniGrad(FifiniHash3(i.x,     i.y + 1, i.z + 1), f.x,     f.y - 1, f.z - 1);
    float n111 = FifiniGrad(FifiniHash3(i.x + 1, i.y + 1, i.z + 1), f.x - 1, f.y - 1, f.z - 1);

    float x00 = lerp(n000, n100, u.x), x10 = lerp(n010, n110, u.x);
    float x01 = lerp(n001, n101, u.x), x11 = lerp(n011, n111, u.x);
    return lerp(lerp(x00, x10, u.y), lerp(x01, x11, u.y), u.z);
}

float FifiniFbm(float3 p, int octaves)
{
    float sum = 0.0, amp = 1.0, norm = 0.0;
    for (int k = 0; k < octaves; k++)
    {
        sum += amp * FifiniGradientNoise(p);
        norm += amp;
        p *= 2.0;
        amp *= 0.5;
    }
    return sum / norm;
}

// Wind parameters, uploaded every frame by the Runtime (names are the contract with WindShaderGlobals).
float _FifiniWindSpeed;
float _FifiniWindDirection;   // degrees, 0 = +Z, 90 = +X
float _FifiniWindTurbulence;
float _FifiniWindNoiseScale;
float _FifiniWindAdvection;
float _FifiniWindEvolution;
float _FifiniWindJitter;      // degrees
float _FifiniSimTime;         // simulated seconds (respects slow motion)

float3 FifiniWind(float3 position, float time)
{
    if (_FifiniWindSpeed <= 0.0) return 0;
    float r = radians(_FifiniWindDirection);
    float3 dir = float3(sin(r), 0, cos(r));
    float3 advected = (position - dir * (_FifiniWindSpeed * _FifiniWindAdvection * time)) * _FifiniWindNoiseScale;
    float tEvo = time * _FifiniWindEvolution;

    float gust  = FifiniFbm(float3(advected.x, advected.y + tEvo, advected.z), 3);
    float swirl = FifiniFbm(float3(advected.z + 31.7, advected.y - tEvo, advected.x + 17.3), 2);
    float lift  = FifiniGradientNoise(float3(advected.x * 2.0 + 5.1, tEvo * 1.7, advected.z * 2.0 - 9.4));

    float magnitude = _FifiniWindSpeed * max(0.0, 1.0 + _FifiniWindTurbulence * 1.6 * gust);
    float angle = swirl * _FifiniWindTurbulence * radians(_FifiniWindJitter);
    float c = cos(angle), s = sin(angle);
    float3 local = float3(dir.x * c + dir.z * s, 0, -dir.x * s + dir.z * c);
    return local * magnitude + float3(0, lift * _FifiniWindTurbulence * 0.25 * _FifiniWindSpeed, 0);
}

#endif

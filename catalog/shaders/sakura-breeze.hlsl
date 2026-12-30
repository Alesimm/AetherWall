// Sakura Breeze — pétalos de cerezo ante el monte Fuji; el viento sigue al ratón.
// Etiquetas: anime, nature, japan, sakura, minimal

cbuffer AetherParams : register(b0)
{
    float2 uResolution;
    float  uTime;
    float  uDelta;
    float2 uMouse;
    float2 uPadding;
};

float Hash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float Noise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
}

float Petal(float2 q, float angle)
{
    float s, c;
    sincos(angle, s, c);
    q = float2(q.x * c - q.y * s, q.x * s + q.y * c);
    q.y *= 1.75;
    q.x += q.y * q.y * 2.0;
    return length(q);
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float aspect = uResolution.x / max(uResolution.y, 1.0);
    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 m = (uMouse - 0.5) * float2(aspect, 1.0);

    // Atardecer rosado
    float3 col = lerp(float3(0.36, 0.30, 0.55), float3(0.98, 0.68, 0.66), smoothstep(-0.5, 0.22, p.y));
    float2 sun = p - float2(-0.28 - m.x * 0.02, -0.06);
    col = lerp(col, float3(1.0, 0.90, 0.80), smoothstep(0.128, 0.124, length(sun)) * 0.92);
    col += float3(1.0, 0.65, 0.55) * exp(-length(sun) * 4.5) * 0.35;

    // Nubes alargadas
    float cloud = Noise(float2(p.x * 2.2 + uTime * 0.015, p.y * 13.0)) * Noise(float2(p.x * 5.0 - uTime * 0.02, p.y * 22.0 + 4.0));
    col = lerp(col, float3(1.0, 0.86, 0.87), smoothstep(0.28, 0.62, cloud) * 0.5 * smoothstep(0.25, -0.1, p.y));

    // Monte Fuji con nieve
    float2 f = p - float2(0.27 - m.x * 0.03, 0.0);
    float slope = 0.24 - 0.33 * exp(-abs(f.x) * 3.1) + 0.012 * Noise(float2(f.x * 26.0, 2.0));
    slope = max(slope, -0.055 + 0.008 * Noise(float2(f.x * 40.0, 7.0)));
    float mountain = smoothstep(slope - 0.003, slope + 0.003, p.y);
    float3 rock = lerp(float3(0.42, 0.35, 0.58), float3(0.86, 0.60, 0.68), smoothstep(-0.05, 0.25, p.y));
    float snow = smoothstep(0.012, -0.012, p.y - 0.030 - 0.035 * abs(frac(f.x * 13.0) - 0.5) - 0.022 * Noise(float2(f.x * 45.0, 1.0)));
    col = lerp(col, lerp(rock, float3(1.0, 0.95, 0.96), snow), mountain);

    // Colinas y lago
    float hill = 0.215 + 0.028 * sin(p.x * 3.1 + 1.0) + 0.018 * Noise(float2(p.x * 9.0, 3.0));
    col = lerp(col, float3(0.48, 0.33, 0.50), smoothstep(hill - 0.002, hill + 0.002, p.y));
    if (p.y > 0.29)
    {
        float ripple = Noise(float2(p.x * 7.0, p.y * 70.0 - uTime * 0.7));
        col = lerp(float3(0.86, 0.56, 0.63), float3(0.40, 0.29, 0.50), saturate((p.y - 0.29) * 4.5)) + (ripple - 0.5) * 0.09;
        col += float3(1.0, 0.75, 0.62) * exp(-abs(sun.x) * 9.0) * step(0.55, ripple) * 0.30;
    }

    // Pétalos en cuatro capas
    for (int i = 0; i < 4; i++)
    {
        float size = 3.4 + i * 1.9;
        float fall = uTime * (0.20 - i * 0.028);
        float2 q = p * size + float2(-uTime * (0.24 + m.x * 0.0) + m.x * (1.2 - i * 0.2), -fall * size * 0.35) + i * 9.7;
        q.x += sin(uTime * 0.6 + q.y * 1.4 + i) * 0.22;
        float2 cell = floor(q);
        float h = Hash(cell + i * 3.7);
        float2 local = frac(q) - 0.5 - (float2(Hash(cell + 1.3), Hash(cell + 5.1)) - 0.5) * 0.55;
        float d = Petal(local, uTime * (0.7 + h) + h * 6.28);
        float soft = 0.012 + (i == 0 ? 0.05 : 0.0);
        float shape = smoothstep(0.115 + soft, 0.115 - soft, d) * step(0.45, h);
        col = lerp(col, lerp(float3(1.0, 0.74, 0.82), float3(1.0, 0.92, 0.94), h), shape * (0.92 - i * 0.13));
    }

    return float4(saturate(col), 1.0);
}

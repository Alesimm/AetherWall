// Neon Rain — lluvia sobre una ciudad de neón con reflejos en el suelo.
// Etiquetas: cyberpunk, rain, city, scifi, anime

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

float3 City(float2 p, float shift)
{
    float3 col = lerp(float3(0.03, 0.03, 0.09), float3(0.20, 0.07, 0.24), saturate(p.y * 1.5 + 0.8));
    for (int i = 0; i < 4; i++)
    {
        float scale = 9.0 - i * 1.7;
        float x = (p.x - shift * (0.25 + i * 0.3)) * scale + i * 31.7;
        float id = floor(x);
        float h = Hash(float2(id, i * 5.0 + 1.0));
        float top = -0.10 - h * (0.42 - i * 0.07);
        float inside = smoothstep(top - 0.002, top + 0.002, p.y) * step(0.03 + h * 0.12, frac(x));
        float3 wall = lerp(float3(0.10, 0.06, 0.18), float3(0.022, 0.022, 0.05), i / 3.0);

        float2 grid = float2(frac(x) * 7.0, p.y * 60.0);
        float lit = step(0.80, Hash(floor(grid) + id * 3.3 + i * 11.0)) * step(0.2, frac(grid.x)) * step(0.4, frac(grid.y));
        float3 b = wall + lerp(float3(1.0, 0.70, 0.45), float3(0.45, 0.75, 1.0), step(0.5, frac(h * 7.0))) * lit * (0.30 + i * 0.12);

        // Letrero vertical de neón
        float3 neon = h > 0.66 ? float3(1.0, 0.18, 0.55) : (h > 0.33 ? float3(0.10, 0.90, 1.0) : float3(1.0, 0.45, 0.25));
        float on = step(0.42, Hash(float2(id, i + 20.0))) * (0.86 + 0.14 * step(0.06, frac(uTime * 0.31 + h * 5.0)));
        float2 s = float2(frac(x) - 0.72, p.y - top - 0.13);
        float frame = max(abs(s.x) - 0.075, abs(s.y) - 0.075);
        b += neon * on * (smoothstep(0.012, 0.0, abs(frame)) * 0.9
            + step(frame, -0.02) * step(0.45, Hash(floor(float2(s.x * 45.0, s.y * 90.0)) + id)) * 0.65
            + exp(-max(frame, 0.0) * 22.0) * 0.16);
        col = lerp(col, b, inside);
    }

    return col;
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float aspect = uResolution.x / max(uResolution.y, 1.0);
    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 m = (uMouse - 0.5) * float2(aspect, 1.0);

    float shift = m.x * 0.12;
    float ground = 0.20;
    float3 col;
    if (p.y < ground)
    {
        col = City(p, shift);
        col += float3(0.45, 0.12, 0.40) * smoothstep(0.30, 0.0, ground - p.y) * 0.28;
    }
    else
    {
        // Suelo mojado: la ciudad reflejada y deformada
        float depth = p.y - ground;
        float wobble = (Noise(float2(p.x * 9.0, depth * 60.0 - uTime * 1.3)) - 0.5) * (0.02 + depth * 0.16);
        col = City(float2(p.x + wobble, ground - depth * 1.55 + wobble), shift) * lerp(0.75, 0.38, saturate(depth * 3.3));
        float2 cell = floor(float2(p.x * 13.0 / (0.35 + depth * 2.4), depth * 30.0));
        float2 f = frac(float2(p.x * 13.0 / (0.35 + depth * 2.4), depth * 30.0)) - 0.5;
        float age = frac(uTime * 0.9 + Hash(cell));
        col += float3(0.55, 0.65, 0.85) * smoothstep(0.07, 0.0, abs(length(f) - age * 0.45)) * (1.0 - age) * 0.22;
    }

    // Lluvia en tres capas
    for (int i = 0; i < 3; i++)
    {
        float size = 26.0 + i * 20.0;
        float2 q = float2((p.x + p.y * 0.10) * size, p.y * (2.2 + i * 0.9) - uTime * (3.6 - i * 0.6));
        float column = floor(q.x);
        q.y += Hash(float2(column, i)) * 19.0;
        float drop = step(0.55, Hash(float2(column, floor(q.y)))) * smoothstep(0.16, 0.0, abs(frac(q.x) - 0.5)) * smoothstep(0.55, 1.0, frac(q.y));
        col += float3(0.60, 0.72, 0.95) * drop * (0.30 - i * 0.07);
    }

    col *= 1.0 - 0.35 * dot(p, p);
    return float4(saturate(col), 1.0);
}

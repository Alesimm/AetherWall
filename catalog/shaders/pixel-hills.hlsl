// Pixel Hills — noche pixelada con colinas y luciérnagas, al estilo de los juegos de 16 bits.
// Etiquetas: games, retro, pixel, nature, fantasy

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

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float aspect = uResolution.x / max(uResolution.y, 1.0);
    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 m = (uMouse - 0.5) * float2(aspect, 1.0);

    // Todo se calcula sobre una rejilla baja para conservar el aspecto de píxel
    float rows = 150.0;
    p = (floor(p * rows) + 0.5) / rows;
    float scroll = uTime * 0.018 + m.x * 0.10;

    float bands = floor(saturate(p.y + 0.55) * 11.0) / 11.0;
    float3 col = lerp(float3(0.05, 0.05, 0.16), float3(0.36, 0.22, 0.47), bands);

    float2 star = floor(p * rows);
    float h = Hash(star);
    col += float3(0.9, 0.9, 1.0) * step(0.9972, h) * step(0.25, frac(h * 91.0 + uTime * 0.23)) * step(p.y, 0.08);

    float2 moon = p - float2(-0.40, -0.23);
    float disc = step(length(moon), 0.088);
    col = lerp(col, float3(0.98, 0.93, 0.78), disc);
    col = lerp(col, float3(0.88, 0.80, 0.66), disc * step(0.62, Noise(floor(moon * rows / 3.0) * 0.55)));
    col += float3(0.45, 0.35, 0.50) * step(length(moon), 0.125) * (1.0 - disc) * 0.45;

    for (int i = 0; i < 4; i++)
    {
        float x = p.x + scroll * (1.0 + i * 1.7) + i * 5.3;
        float top = 0.02 + i * 0.105 - 0.055 * sin(x * (2.1 + i * 0.7)) - 0.075 * Noise(float2(x * (3.0 + i), i));
        float3 tone = lerp(float3(0.27, 0.21, 0.42), float3(0.045, 0.10, 0.13), i / 3.0);

        // Pinos sobre cada colina
        float width = 0.040 + i * 0.013;
        float id = floor(x / width);
        float size = (0.045 + 0.050 * Hash(float2(id, i))) * step(0.34, Hash(float2(id, i + 8.0)));
        float side = abs(frac(x / width) - 0.5) * 2.0;
        float steps = floor(side * 5.0) / 5.0;
        float tree = top - size * (1.0 - steps) + 0.012;
        float edge = floor(min(top, tree) * rows) / rows;
        col = lerp(col, tone, step(edge, p.y));
        col = lerp(col, tone * 1.45, step(edge, p.y) * step(p.y, edge + 1.6 / rows));
    }

    // Luciérnagas
    for (int k = 0; k < 14; k++)
    {
        float s = Hash(float2(k, 3.0));
        float2 fly = float2((frac(s * 7.3 + uTime * 0.006 * (1.0 + s)) - 0.5) * aspect, 0.18 + 0.24 * Hash(float2(k, 5.0)));
        fly += float2(sin(uTime * (0.5 + s) + k), cos(uTime * (0.7 + s) + k * 2.0)) * 0.028;
        float glow = saturate(sin(uTime * (1.2 + s) + k * 1.9));
        float dist = length(p - (floor(fly * rows) + 0.5) / rows);
        col += float3(1.0, 0.88, 0.40) * (step(dist, 0.0075) + step(dist, 0.022) * 0.18) * glow;
    }

    return float4(saturate(col), 1.0);
}

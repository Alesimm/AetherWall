// Sunset Ocean — atardecer sobre el mar en calma; el sol sigue despacio al ratón.
// Etiquetas: nature, ocean, landscape, minimal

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

    float horizon = 0.04;
    float2 sun = p - float2(m.x * 0.35, horizon - 0.075);
    float d = length(sun);
    float3 col;
    if (p.y < horizon)
    {
        float t = saturate((horizon - p.y) * 1.85);
        col = lerp(float3(1.0, 0.56, 0.32), float3(0.50, 0.24, 0.44), smoothstep(0.0, 0.5, t));
        col = lerp(col, float3(0.09, 0.09, 0.24), smoothstep(0.4, 1.0, t));
        float cloud = Noise(float2(p.x * 2.6 + uTime * 0.02, p.y * 17.0)) * 0.65 + Noise(float2(p.x * 7.0 - uTime * 0.015, p.y * 38.0)) * 0.35;
        float band = smoothstep(0.52, 0.80, cloud) * smoothstep(0.02, 0.12, horizon - p.y);
        col = lerp(col, lerp(float3(1.0, 0.62, 0.45), float3(0.42, 0.20, 0.40), t), band * 0.75);
        col += float3(1.0, 0.70, 0.40) * exp(-d * 5.5) * 0.55;
        col = lerp(col, float3(1.0, 0.93, 0.74), smoothstep(0.079, 0.075, d));

        // Islas lejanas
        float island = horizon - 0.050 * exp(-pow((p.x + 0.58) * 4.2, 2.0)) - 0.030 * exp(-pow((p.x + 0.36) * 6.0, 2.0)) - 0.036 * exp(-pow((p.x - 0.70) * 4.5, 2.0));
        island -= 0.007 * Noise(float2(p.x * 34.0, 1.0)) * step(island, horizon - 0.004);
        col = lerp(col, float3(0.25, 0.12, 0.26), smoothstep(island - 0.001, island + 0.002, p.y));
    }
    else
    {
        float depth = p.y - horizon;
        float z = 1.0 / (depth + 0.035);
        float2 w = float2(p.x * z * 1.5, z * 2.6 + uTime * 0.55);
        float wave = Noise(w) * 0.6 + Noise(w * 2.3 + uTime * 0.25) * 0.4;
        col = lerp(float3(0.78, 0.38, 0.32), float3(0.06, 0.08, 0.20), saturate(depth * 2.7));
        col += (wave - 0.5) * lerp(float3(0.30, 0.16, 0.14), float3(0.10, 0.11, 0.20), saturate(depth * 3.0));

        // Camino de luz
        float path = exp(-abs(sun.x) / (0.045 + depth * 0.42));
        col += float3(1.0, 0.66, 0.36) * path * smoothstep(0.42, 0.78, wave) * (1.0 - depth * 1.1) * 1.15;
    }

    return float4(saturate(col), 1.0);
}

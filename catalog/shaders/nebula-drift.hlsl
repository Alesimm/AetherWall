// Nebula Drift — nebulosa con estrellas y un planeta anillado.
// Etiquetas: space, scifi, minimal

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

float Fbm(float2 p)
{
    float v = 0.0;
    float a = 0.5;
    for (int i = 0; i < 5; i++)
    {
        v += a * Noise(p);
        p = float2(p.x * 1.6 - p.y * 1.2, p.x * 1.2 + p.y * 1.6) + 3.1;
        a *= 0.5;
    }

    return v;
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float aspect = uResolution.x / max(uResolution.y, 1.0);
    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 m = (uMouse - 0.5) * float2(aspect, 1.0);

    float2 q = p + m * 0.05;
    float t = uTime * 0.02;
    float warp = Fbm(q * 2.1 + t);
    float gas = Fbm(q * 2.6 + warp * 1.9 - t * 0.7);
    float dust = Fbm(q * 4.3 - warp * 1.2 + 8.0);

    float3 col = float3(0.012, 0.014, 0.038);
    col += float3(0.42, 0.13, 0.52) * smoothstep(0.38, 0.85, gas);
    col += float3(0.10, 0.42, 0.62) * smoothstep(0.45, 0.90, warp) * 0.95;
    col += float3(1.0, 0.48, 0.38) * pow(saturate(gas * warp * 2.1), 4.0) * 0.55;
    col *= 0.55 + 0.75 * smoothstep(0.25, 0.65, dust);

    for (int i = 0; i < 3; i++)
    {
        float2 s = (p + m * (0.03 + i * 0.03)) * (17.0 + i * 13.0) + i * 7.7;
        float2 cell = floor(s);
        float h = Hash(cell);
        float2 local = frac(s) - 0.2 - 0.6 * float2(Hash(cell + 2.1), Hash(cell + 4.7));
        float glow = 0.75 + 0.25 * sin(uTime * (0.8 + h * 2.0) + h * 40.0);
        col += lerp(float3(1.0, 0.82, 0.72), float3(0.72, 0.85, 1.0), h) * smoothstep(0.075 * h, 0.0, length(local)) * step(0.62, h) * glow;
    }

    // Planeta con anillo
    float2 c = p - float2(0.44, -0.13) + m * 0.10;
    float r = 0.135;
    float d = length(c);
    float2 tilt = float2(c.x * 0.94 + c.y * 0.34, -c.x * 0.34 + c.y * 0.94);
    float ring = length(tilt * float2(1.0, 4.4));
    float band = smoothstep(0.180, 0.188, ring) * smoothstep(0.292, 0.280, ring) * (0.55 + 0.45 * Noise(float2(ring * 95.0, 1.0)));
    float3 ringColor = float3(0.95, 0.74, 0.66) * band * 0.75;
    float behind = step(tilt.y, 0.0);
    col = lerp(col, ringColor + col * 0.3, band * behind * step(r, d));
    if (d < r)
    {
        float3 n = float3(c / r, sqrt(saturate(1.0 - dot(c, c) / (r * r))));
        float light = saturate(dot(n, normalize(float3(-0.65, -0.45, 0.55))));
        float stripes = Noise(float2(tilt.y * 55.0 + Noise(tilt * 14.0 + uTime * 0.03) * 1.6, 2.0));
        float3 planet = lerp(float3(0.88, 0.48, 0.40), float3(0.52, 0.28, 0.48), stripes) * (0.035 + light);
        col = lerp(col, planet, smoothstep(r, r - 0.003, d));
    }

    col += float3(0.95, 0.55, 0.48) * exp(-abs(d - r) * 48.0) * 0.16 * step(r, d);
    col = lerp(col, ringColor + col * 0.25, band * (1.0 - behind));
    return float4(saturate(col), 1.0);
}

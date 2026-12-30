// Starfield — estrellas en capas que se desplazan con el ratón.
// Etiquetas: space, minimal

cbuffer AetherParams : register(b0)
{
    float2 uResolution;
    float  uTime;
    float  uDelta;
    float2 uMouse;
    float2 uPadding;
};

float Hash(float2 c)
{
    return frac(sin(dot(c, float2(127.1, 311.7))) * 43758.5453);
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float aspect = uResolution.x / max(uResolution.y, 1.0);
    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 m = (uMouse - 0.5) * float2(aspect, 1.0);

    float3 col = lerp(float3(0.02, 0.025, 0.045), float3(0.07, 0.05, 0.11), uv.y);
    for (int i = 0; i < 3; i++)
    {
        float depth = 1.0 + i;
        float2 q = (p + m * (0.09 / depth) + float2(uTime * 0.012 / depth, 0.0)) * (14.0 + i * 10.0);
        float2 cell = floor(q);
        float2 offset = float2(Hash(cell), Hash(cell + 7.3)) * 0.6 + 0.2;
        float d = length(frac(q) - offset);
        float twinkle = 0.65 + 0.35 * sin(uTime * 1.7 + Hash(cell) * 30.0);
        float star = smoothstep(0.09, 0.0, d) * step(0.72, Hash(cell + 3.1)) * twinkle;
        col += star * lerp(float3(1.0, 0.86, 0.8), float3(0.7, 0.82, 1.0), Hash(cell + 1.7)) / depth * 1.4;
    }

    col += float3(0.94, 0.49, 0.39) * exp(-length(p - m) * 5.0) * 0.12;
    return float4(saturate(col), 1.0);
}

// Neon Grid — rejilla en perspectiva estilo retro; el ratón mueve el horizonte.
// Etiquetas: retro, cyberpunk, cars, games

cbuffer AetherParams : register(b0)
{
    float2 uResolution;
    float  uTime;
    float  uDelta;
    float2 uMouse;
    float2 uPadding;
};

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float aspect = uResolution.x / max(uResolution.y, 1.0);
    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 m = (uMouse - 0.5) * float2(aspect, 1.0);

    float horizon = m.y * 0.15;
    float depth = p.y - horizon;
    float3 col = lerp(float3(0.03, 0.03, 0.06), float3(0.16, 0.07, 0.14), saturate(depth + 0.6));

    // Sol en el horizonte
    float sun = smoothstep(0.205, 0.2, length(p - float2(m.x * 0.12, horizon - 0.06)));
    sun *= step(0.35, frac((p.y - uTime * 0.02) * 28.0) + saturate((horizon - 0.06 - p.y) * 8.0));
    col = lerp(col, float3(0.96, 0.56, 0.42), sun * step(depth, 0.0));

    if (depth > 0.0)
    {
        float z = 0.28 / (depth + 0.02);
        float2 g = float2((p.x - m.x * 0.12) * z * 3.0, z * 2.0 + uTime * 0.7);
        float2 lines = abs(frac(g) - 0.5);
        float glow = max(smoothstep(0.44, 0.5, lines.x), smoothstep(0.42, 0.5, lines.y));
        col = float3(0.035, 0.03, 0.065) + float3(0.94, 0.49, 0.39) * glow * saturate(depth * 4.0);
    }

    return float4(saturate(col), 1.0);
}

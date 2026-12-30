// Coral Ripples — ondas que salen del cursor sobre agua oscura.
// Etiquetas: nature, ocean, minimal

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

    float d = length(p - m);
    float wave = sin(d * 34.0 - uTime * 2.6) * exp(-d * 2.4);
    float swell = sin(p.x * 5.0 + uTime * 0.5) * sin(p.y * 6.0 - uTime * 0.4);

    float3 col = lerp(float3(0.035, 0.045, 0.07), float3(0.08, 0.13, 0.19), swell * 0.5 + 0.5);
    col += float3(0.94, 0.49, 0.39) * max(wave, 0.0) * 0.55;
    col += float3(0.35, 0.55, 0.75) * max(-wave, 0.0) * 0.25;

    return float4(saturate(col), 1.0);
}

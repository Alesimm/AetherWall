// Obsidian Flow — shader HLSL minimalista con la paleta obsidiana/coral de AetherWall.
// Etiquetas: minimal
// Interactúa con el ratón con muy bajo consumo de GPU y RAM.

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

    float t = uTime * 0.35;
    float2 q = p;
    q.x += sin(q.y * 3.0 + t) * 0.18;
    q.y += cos(q.x * 2.6 - t * 0.8) * 0.16;

    float wave = sin(q.x * 4.2 + t) * cos(q.y * 3.8 - t * 0.7);
    wave = wave * 0.5 + 0.5;

    float3 obsidian = float3(0.045, 0.048, 0.058);
    float3 slate    = float3(0.11, 0.125, 0.165);
    float3 coral    = float3(0.94, 0.49, 0.39);
    float3 peach    = float3(0.96, 0.73, 0.63);

    float3 col = lerp(obsidian, slate, smoothstep(0.15, 0.92, wave));

    // Líneas de luz suaves
    float ridge = smoothstep(0.86, 1.0, sin(q.x * 6.0 + q.y * 4.5 + t * 1.4) * 0.5 + 0.5);
    col += coral * ridge * 0.28;

    // Resplandor interactivo en el cursor
    float dm = length(p - m);
    col += lerp(coral, peach, exp(-dm * 6.0)) * exp(-dm * 3.2) * 0.32;

    // Viñeta limpia
    col *= 1.0 - dot(p * 0.75, p * 0.75) * 0.42;

    return float4(saturate(col), 1.0);
}

// Aurora Waves — shader HLSL nativo para AetherWall (M7)
// Etiquetas: nature, space, minimal
// Responde suavemente a la posición del ratón usando cbuffer AetherParams.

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
    float2 p = uv;
    p.x *= aspect;

    // Cielo nocturno profundo
    float3 bgTop = float3(0.035, 0.043, 0.075);
    float3 bgBot = float3(0.055, 0.047, 0.068);
    float3 col = lerp(bgTop, bgBot, uv.y);

    float mouseOffset = (uMouse.x - 0.5) * 0.9;
    float mouseLift   = (uMouse.y - 0.5) * 0.25;

    // Tres cintas de aurora superpuestas
    float t = uTime * 0.45;
    float y1 = 0.42 + mouseLift + sin(p.x * 2.1 + t + mouseOffset) * 0.09 + sin(p.x * 4.3 - t * 0.7) * 0.03;
    float y2 = 0.50 + mouseLift * 0.7 + sin(p.x * 1.7 - t * 0.8 + 1.4 + mouseOffset) * 0.11;
    float y3 = 0.58 + mouseLift * 0.4 + cos(p.x * 2.6 + t * 0.6 + 2.2) * 0.08;

    float g1 = exp(-abs(uv.y - y1) * 14.0);
    float g2 = exp(-abs(uv.y - y2) * 11.0);
    float g3 = exp(-abs(uv.y - y3) * 15.0);

    float3 teal  = float3(0.16, 0.82, 0.72);
    float3 coral = float3(0.94, 0.49, 0.39);
    float3 violet = float3(0.45, 0.35, 0.88);

    col += teal * g1 * 0.58;
    col += violet * g2 * 0.42;
    col += coral * g3 * 0.36;

    // Halo sutil cerca del cursor
    float2 mPos = float2(uMouse.x * aspect, uMouse.y);
    float dMouse = length(p - mPos);
    col += coral * exp(-dMouse * 4.5) * 0.14;

    // Viñeta suave
    float2 vc = uv - 0.5;
    col *= 1.0 - dot(vc, vc) * 0.55;

    return float4(saturate(col), 1.0);
}

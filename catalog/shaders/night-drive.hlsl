// Night Drive — un deportivo recorre la autopista de noche; el ratón mueve la cámara.
// Etiquetas: cars, autos, cyberpunk, retro, city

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

float Box(float2 p, float2 size, float radius)
{
    float2 d = abs(p) - size + radius;
    return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0) - radius;
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float aspect = uResolution.x / max(uResolution.y, 1.0);
    float2 p = (uv - 0.5) * float2(aspect, 1.0);
    float2 m = (uMouse - 0.5) * float2(aspect, 1.0);

    float horizon = -0.02 + m.y * 0.03;
    float shift = m.x * 0.05;
    float y = p.y - horizon;

    // Cielo y luna
    float3 col = lerp(float3(0.02, 0.02, 0.07), float3(0.42, 0.13, 0.32), saturate(1.0 + y * 1.9));
    float2 moon = p - float2(0.42 - shift * 0.4, -0.29);
    col += float3(0.95, 0.75, 0.7) * smoothstep(0.062, 0.058, length(moon));
    col += float3(0.8, 0.4, 0.5) * exp(-length(moon) * 9.0) * 0.35;

    // Ciudad en tres capas con ventanas encendidas
    for (int i = 0; i < 3; i++)
    {
        float scale = 13.0 - i * 3.0;
        float x = (p.x - shift * (0.4 + i * 0.4)) * scale + i * 17.3 + uTime * 0.02 * (i + 1);
        float id = floor(x);
        float top = -(0.06 + Hash(float2(id, i + 3.0)) * (0.23 - i * 0.045));
        float inside = step(top, y) * step(y, 0.0) * step(0.05, frac(x));
        float3 wall = lerp(float3(0.11, 0.06, 0.16), float3(0.03, 0.025, 0.06), i / 2.0);
        float2 cell = float2(floor(frac(x) * 6.0), floor(y * 85.0));
        float lit = step(0.72, Hash(cell + id * 7.1 + i)) * step(0.18, frac(frac(x) * 6.0)) * step(0.35, frac(y * 85.0));
        float3 lamp = lerp(float3(1.0, 0.62, 0.35), float3(0.35, 0.8, 1.0), step(0.6, Hash(float2(id, 9.0))));
        col = lerp(col, wall + lamp * lit * 0.75, inside);
    }

    if (y > 0.0)
    {
        // Carretera en perspectiva
        float z = 1.0 / (y + 0.015);
        float road = (p.x - shift) * z;
        float travel = z * 0.55 + uTime * 5.0;
        col = lerp(float3(0.05, 0.03, 0.08), float3(0.02, 0.02, 0.035), saturate(y * 3.0));
        col += 0.012 * step(0.5, frac(travel * 0.5));

        float dash = smoothstep(0.05, 0.03, abs(abs(road) - 0.78)) * step(0.45, frac(travel * 0.35));
        float edge = smoothstep(0.06, 0.02, abs(abs(road) - 1.5));
        col += float3(0.9, 0.85, 0.8) * dash * saturate(y * 5.0);
        col += float3(1.0, 0.35, 0.4) * edge * saturate(y * 4.0 + 0.25);

        // Farolas que pasan a los lados
        float lampZ = frac(travel * 0.12);
        col += float3(1.0, 0.6, 0.35) * smoothstep(0.35, 0.0, abs(abs(road) - 1.9)) * smoothstep(0.2, 0.0, abs(lampZ - 0.5)) * 0.5;
        col += float3(0.6, 0.2, 0.4) * exp(-y * 16.0) * 0.5;
    }

    // Coche visto desde atrás
    float2 c = p - float2(shift * 0.5 + sin(uTime * 0.6) * 0.012, 0.235 + sin(uTime * 9.0) * 0.0008);
    float shadow = length(c * float2(1.0, 4.2) - float2(0.0, 0.40));
    col *= 1.0 - 0.75 * smoothstep(0.24, 0.10, shadow);

    float2 roof = c - float2(0.0, -0.062);
    roof.x /= 1.0 + roof.y * 3.2;
    float cabin = Box(roof, float2(0.112, 0.042), 0.022);
    float body = min(Box(c, float2(0.182, 0.040), 0.024), Box(c - float2(0.0, 0.032), float2(0.170, 0.026), 0.012));
    float wing = min(Box(c - float2(0.0, -0.066), float2(0.178, 0.0055), 0.004),
                     Box(float2(abs(c.x) - 0.118, c.y + 0.052), float2(0.005, 0.014), 0.002));
    float tires = Box(float2(abs(c.x) - 0.142, c.y - 0.062), float2(0.026, 0.026), 0.008);

    float px = 1.5 / uResolution.y;
    col = lerp(col, float3(0.012, 0.012, 0.016), smoothstep(px, -px, tires));
    col = lerp(col, float3(0.16, 0.18, 0.24) - c.y * 1.4, smoothstep(px, -px, cabin));
    float glass = Box(roof - float2(0.0, 0.004), float2(0.094, 0.029), 0.016);
    col = lerp(col, float3(0.03, 0.035, 0.06) + float3(0.5, 0.2, 0.35) * saturate(-roof.y * 9.0), smoothstep(px, -px, glass));
    float3 paint = float3(0.17, 0.19, 0.26) * (1.15 - c.y * 9.0) + float3(0.5, 0.2, 0.35) * smoothstep(0.012, 0.0, abs(c.y + 0.034)) * 0.7;
    col = lerp(col, paint, smoothstep(px, -px, body));
    col = lerp(col, float3(0.02, 0.02, 0.028), smoothstep(px, -px, Box(c - float2(0.0, 0.045), float2(0.13, 0.010), 0.004)));
    col = lerp(col, float3(0.75, 0.75, 0.7), smoothstep(px, -px, Box(c - float2(0.0, 0.018), float2(0.030, 0.008), 0.002)));
    col = lerp(col, float3(0.09, 0.10, 0.15), smoothstep(px, -px, wing));

    // Pilotos redondos y su resplandor
    float2 light = float2(abs(c.x), c.y + 0.006);
    float lamps = min(length(light - float2(0.146, 0.0)), length(light - float2(0.106, 0.0)));
    col = lerp(col, float3(1.0, 0.12, 0.10), smoothstep(0.0155 + px, 0.0155 - px, lamps));
    col += float3(1.0, 0.45, 0.35) * smoothstep(0.009, 0.0, lamps) * 0.7;
    col += float3(1.0, 0.10, 0.12) * exp(-lamps * 26.0) * 0.55;
    col += float3(1.0, 0.10, 0.12) * exp(-abs(light.x - 0.126) * 16.0) * exp(-abs(c.y - 0.15) * 15.0) * 0.22;

    return float4(saturate(col), 1.0);
}

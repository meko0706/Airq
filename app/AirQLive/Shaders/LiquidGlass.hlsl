// AirQ original glass material. Input is a separate app-owned backdrop visual,
// never the Window or card content. ps_2_0 keeps the material portable in WPF.
sampler2D Backdrop : register(s0);
float2 PixelSize : register(c0);
float Strength : register(c1);
float4 Tint : register(c2);
float CornerRadius : register(c3);
// Precomputed once per card resize, keeping the PS2 arithmetic budget small.
float2 Dimensions : register(c4);
float2 HalfDimensions : register(c5);
float2 InnerDimensions : register(c6);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = uv * Dimensions - HalfDimensions;
    float2 q = abs(p) - InnerDimensions;
    float2 outside = max(q, 0.0);
    float distanceInside = CornerRadius - length(outside) - min(max(q.x, q.y), 0.0);
    // Rounded-corner normal blends into the nearest straight edge normal.
    float2 normal = normalize(max(q, 0.01) + step(q.yx, q.xy)) * sign(p);
    float rim = saturate(1.0 - distanceInside / 13.0);
    float2 refracted = uv - normal * PixelSize * (rim * rim * 9.0 * Strength);
    float2 radius = PixelSize * (2.5 + 2.5 * Strength);
    float3 color = tex2D(Backdrop, refracted).rgb * 0.20;
    color += tex2D(Backdrop, refracted + float2(radius.x, 0)).rgb * 0.12;
    color += tex2D(Backdrop, refracted - float2(radius.x, 0)).rgb * 0.12;
    color += tex2D(Backdrop, refracted + float2(0, radius.y)).rgb * 0.12;
    color += tex2D(Backdrop, refracted - float2(0, radius.y)).rgb * 0.12;
    color += tex2D(Backdrop, refracted + radius).rgb * 0.08;
    color += tex2D(Backdrop, refracted - radius).rgb * 0.08;
    color += tex2D(Backdrop, refracted + float2(radius.x, -radius.y)).rgb * 0.08;
    color += tex2D(Backdrop, refracted + float2(-radius.x, radius.y)).rgb * 0.08;
    color = lerp(color, Tint.rgb, Tint.a);
    // Top lighting, and a subtle darker lower reflective seam.
    float light = 0.5 - normal.y * 0.5;
    color += rim * rim * Strength * (light * 0.175 - 0.025);
    return float4(saturate(color), 1.0);
}

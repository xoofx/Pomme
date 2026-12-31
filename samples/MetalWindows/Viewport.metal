// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#include <metal_stdlib>
using namespace metal;

struct Uniforms
{
    float time;
    float aspect;
    float param;
    float pulse;
    float2 focus;
    uint scene;
    uint palette;
};

struct VertexOut
{
    float4 position [[position]];
    float2 uv;
};

// Full-screen triangle covering clip space without a vertex buffer.
vertex VertexOut fullscreenVertex(uint vid [[vertex_id]])
{
    float2 pos = float2((vid == 1) ? 3.0 : -1.0, (vid == 2) ? 3.0 : -1.0);
    VertexOut out;
    out.position = float4(pos, 0.0, 1.0);
    out.uv = pos * 0.5 + 0.5;
    return out;
}

static float3 paletteColor(float t, uint palette)
{
    float3 a, b, c, d;
    if (palette == 0u)
    {
        // Aurora / Warm twilight
        a = float3(0.14, 0.16, 0.24);
        b = float3(0.42, 0.35, 0.32);
        c = float3(1.0, 0.9, 0.75);
        d = float3(0.05, 0.25, 0.45);
    }
    else if (palette == 1u)
    {
        // Ocean / Bioluminescence
        a = float3(0.06, 0.14, 0.22);
        b = float3(0.22, 0.44, 0.48);
        c = float3(0.95, 1.0, 0.9);
        d = float3(0.48, 0.20, 0.08);
    }
    else
    {
        // Prism / Infrared
        a = float3(0.16, 0.08, 0.18);
        b = float3(0.46, 0.26, 0.38);
        c = float3(1.0, 0.85, 1.0);
        d = float3(0.00, 0.33, 0.67);
    }
    return saturate(a + b * cos(6.2831853 * (c * t + d)));
}

fragment float4 viewportFragment(VertexOut in [[stage_in]],
                                 constant Uniforms& u [[buffer(0)]])
{
    float2 uv = in.uv;
    float2 centered = (uv - 0.5) * float2(max(u.aspect, 0.1), 1.0);
    float2 focusDelta = (uv - u.focus) * float2(max(u.aspect, 0.1), 1.0);
    float distFocus = length(focusDelta);
    float ripple = sin(distFocus * 22.0 - u.time * 4.5) * exp(-distFocus * 2.8) * u.pulse;

    float3 color;
    if (u.scene == 0u)
    {
        // Window 1: Flowing aurora ribbons over deep twilight.
        float freq = mix(1.4, 4.2, u.param);
        float wave1 = sin(centered.x * freq + u.time * 0.9 + sin(centered.y * 2.2 - u.time * 0.5));
        float wave2 = cos(centered.x * (freq * 1.65) - u.time * 0.65 + centered.y * 3.1);
        float ribbon = exp(-abs(centered.y - 0.22 * wave1 - 0.10 * wave2) * 5.2);
        float glow = exp(-abs(centered.y + 0.18 * wave2) * 2.4) * 0.55;
        float shade = 0.22 + 0.45 * uv.y + 0.32 * ribbon + 0.18 * ripple;
        float3 base = paletteColor(shade + u.time * 0.04, u.palette);
        color = mix(float3(0.04, 0.05, 0.09), base, saturate(0.28 + ribbon * 0.85 + glow));
        color += float3(0.95, 0.92, 0.85) * pow(ribbon, 4.0) * 0.28;
    }
    else
    {
        // Window 2: Dual-source interference lattice.
        float density = mix(6.0, 18.0, u.param);
        float2 p1 = centered - float2(0.32 * cos(u.time * 0.7), 0.22 * sin(u.time * 0.9));
        float2 p2 = centered + float2(0.28 * sin(u.time * 0.6), 0.24 * cos(u.time * 0.8));
        float r1 = length(p1);
        float r2 = length(p2);
        float field = 0.5 + 0.25 * sin(r1 * density - u.time * 2.4)
                          + 0.25 * sin(r2 * (density * 0.88) + u.time * 2.0);
        float contour = smoothstep(0.62, 0.98, field);
        float core = exp(-r1 * 4.5) + exp(-r2 * 4.5);
        color = paletteColor(field * 0.75 + 0.12 * ripple + u.time * 0.03, u.palette);
        color = mix(color * 0.32, color, saturate(0.35 + contour * 0.75));
        color += float3(0.85, 0.94, 1.0) * core * 0.26;
    }

    // Subtle interactive click ring + edge vignette.
    float ring = exp(-abs(distFocus - (1.0 - u.pulse) * 0.45) * 28.0) * u.pulse;
    color += float3(1.0, 0.97, 0.92) * ring * 0.42;
    float vignette = 1.0 - 0.28 * dot(centered, centered);
    return float4(saturate(color * vignette), 1.0);
}

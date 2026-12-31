// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#include <metal_stdlib>
using namespace metal;

// A layered landscape in normalized image coordinates. The output is opaque RGBA8.
float hash(float2 p)
{
    float3 t = fract(p.xyx * float3(0.1031, 0.1030, 0.0973));
    t += dot(t, t.yzx + 33.33);
    return fract((t.x + t.y) * t.z);
}

float ridge(float x, float seed)
{
    float sum = 0.0, amplitude = 0.19;
    for (int i = 0; i < 7; ++i) {
        float a = hash(float2(floor(x), seed));
        float b = hash(float2(floor(x) + 1, seed));
        sum += amplitude * (mix(a, b, fract(x)) - 0.5);
        x = x * 2.07 + 13.0;
        amplitude *= 0.52;
    }
    return sum;
}

kernel void landscape(device uchar4* pixels [[buffer(0)]],
                      constant float2& settings [[buffer(1)]],
                      uint2 gid [[thread_position_in_grid]],
                      uint2 extent [[threads_per_grid]])
{
    float2 uv = (float2(gid) + 0.5) / float2(extent);
    float x = uv.x, y = uv.y;
    float sunX = settings.x;
    float night = settings.y;
    float3 horizon = mix(float3(1.0, 0.73, 0.46), float3(0.99, 0.54, 0.52), night);
    float3 zenith = mix(float3(0.95, 0.33, 0.34), float3(0.08, 0.09, 0.30), night);
    float3 ink = mix(float3(0.07, 0.12, 0.23), float3(0.035, 0.06, 0.17), night);
    float3 light = mix(float3(1.0, 0.95, 0.76), float3(0.98, 0.89, 0.97), night);
    float3 color = mix(zenith, horizon, smoothstep(0.0, 0.63, y));

    float2 p = (uv - float2(sunX, 0.32)) * float2(2, 1);
    color += exp(-4.5 * length(p)) * 0.16;
    color = mix(color, light, 1.0 - smoothstep(0.137, 0.139, length(p)));
    if (night > 0.5 && hash(float2(gid)) > 0.9993 && y < 0.35) color = light;

    // Distant peaks and layered headlands.
    for (int i = 0; i < 5; i++) {
        float z = float(i) / 4;
        float height = 0.31 + z * 0.29 + ridge(x * 7.0, float(i) + 19.0);
        height += 0.11 * sin(4.0 * x + 0.75 * i) + 0.12 * (1.0 - abs(x - sunX));
        float3 rock = mix(horizon, ink, 0.19 + z * 0.69);
        if (y > height) color = rock;
    }

    // Broken reflections across the lake.
    if (y > 0.68) {
        float t = (y - 0.68) / 0.32;
        float ripple = hash(float2(floor(x * 58), floor(y * 360)));
        color = mix(horizon, ink, 0.27 + t * 0.44) + 0.08 * (ripple - 0.5);
        if (abs(x - sunX + (ripple - 0.5) * 0.13) < 0.035 + t * 0.06 && ripple > 0.43)
            color = mix(light, horizon, t * 0.6);
    }
    float shore = 0.79 + ridge(x * 4.0, 67.0) + 0.22 * sin(x * 3.5);
    if (y > shore) color = ink;
    // Small pine silhouettes on the near shore.
    float tree = floor(x * 92);
    float tx = (tree + 0.5) / 92;
    float base = 0.79 + ridge(tx * 4.0, 67.0) + 0.22 * sin(tx * 3.5);
    float scale = 0.03 + 0.115 * hash(float2(tree, 21));
    float v = (base + 0.02 - y) / scale;
    if (v > 0 && v < 1 && abs(x - tx) < (1.0 - v) * scale * 0.085 * (1.0 - 0.4 * fract(v * 5)))
        color = ink;
    color += (hash(float2(gid) + 3.0) - 0.5) * 0.055;
    pixels[gid.y * extent.x + gid.x] = uchar4(uchar3(saturate(color) * 255.0), 255);
}

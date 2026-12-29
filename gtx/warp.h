// Shared verbatim by the D3D12 add-on and the standalone GPU test.
static constexpr char kWarpShader[] = R"HLSL(
Texture2D<float4> scene : register(t0);
Texture2D<float4> composite : register(t1);
Texture2D<float4> overlay : register(t2);
Texture2D<float> fixedPixels : register(t3);
SamplerState linearClamp : register(s0);
RWTexture2D<float4> result : register(u0);
cbuffer Cameras : register(b0) { row_major float4x4 toDrawn; };
cbuffer Settings : register(b1) {
    uint2 size;
    uint2 maskSize;
    float farDepth;
    uint flags; // bit 0 = HUD, bit 1 = protect screen edges during large turns
};

uint2 maskAt(uint2 p) {
    // Exact centre classification at fractional scale ratios. Avoid floating
    // roundoff when a pixel centre falls exactly on a mask boundary.
    if (all(maskSize == size)) return p;
    if (all(maskSize * 3 == size * 2)) return (p * 2 + 1) / 3;
    return ((p * 2 + 1) * maskSize) / (size * 2);
}

// Bilinear scene lookup that never lets a masked weapon texel contribute.
// A source footprint that touches no mask texel keeps the exact hardware
// filter. A footprint straddling the silhouette uses only its clean texels.
// Clear valid if there is no usable weight outside the mask.
float4 CleanBilinear(float2 q, float4 fallback, out bool valid)
{
    float4 color = fallback;
    valid = true;
    // Anchor the gather to the first actual scene tap. Sampling the low-res
    // mask at q itself can miss a masked tap on a fractional footprint.
    int2 first = clamp(int2(floor(q * size - 0.5)), 0, int2(size) - 1);
    uint aw, ah;
    fixedPixels.GetDimensions(aw, ah);
    // The tagged active rectangle can be smaller than the backing resource.
    float2 gatherUV = (float2(maskAt(first)) + 1.0) / float2(aw, ah);
    if (all(maskSize <= size) && !any(fixedPixels.GatherRed(linearClamp, gatherUV) > 0))
        color = scene.SampleLevel(linearClamp, q, 0);
    else {
        float2 fp = q * float2(size) - 0.5;
        int2 base = int2(floor(fp));
        float2 f = fp - float2(base);
        int2 p00 = clamp(base, int2(0, 0), int2(size) - 1);
        int2 p10 = clamp(base + int2(1, 0), int2(0, 0), int2(size) - 1);
        int2 p01 = clamp(base + int2(0, 1), int2(0, 0), int2(size) - 1);
        int2 p11 = clamp(base + int2(1, 1), int2(0, 0), int2(size) - 1);
        uint2 m00 = maskAt(p00);
        uint2 m10 = maskAt(p10);
        uint2 m01 = maskAt(p01);
        uint2 m11 = maskAt(p11);
        float k00 = fixedPixels[m00] > 0 ? 0.0 : 1.0;
        float k10 = fixedPixels[m10] > 0 ? 0.0 : 1.0;
        float k01 = fixedPixels[m01] > 0 ? 0.0 : 1.0;
        float k11 = fixedPixels[m11] > 0 ? 0.0 : 1.0;
        float w00 = (1.0 - f.x) * (1.0 - f.y) * k00;
        float w10 = f.x * (1.0 - f.y) * k10;
        float w01 = (1.0 - f.x) * f.y * k01;
        float w11 = f.x * f.y * k11;
        float wsum = w00 + w10 + w01 + w11;
        valid = wsum > 1e-5;
        color = valid
            ? (scene[p00] * w00 + scene[p10] * w10 + scene[p01] * w01 + scene[p11] * w11) / wsum
            : fallback;
        if (k00+k10+k01+k11 == 4) color = scene.SampleLevel(linearClamp,q,0);
    }
    return color;
}

// A change in orientation maps rays exactly, independent of scene depth.
// Project at the far plane so camera translation contributes as little as possible.
[numthreads(8,8,1)]
void main(uint3 id : SV_DispatchThreadID)
{
    uint2 p = id.xy;
    if (any(p >= size)) return;
    float2 uv = (float2(p) + 0.5) / float2(size);
    float2 ndc = uv * float2(2,-2) + float2(-1,1);
    float4 src = mul(float4(ndc, farDepth, 1), toDrawn);
    float2 sampleUV = uv;
    if (src.w > 1e-6) {
        sampleUV = (src.xy / src.w) * float2(0.5,-0.5) + 0.5;
        if ((flags & 2u) != 0) {
            // Preserve full 1.0x crosshair correction across normal turns
            // (up to ~20 deg at 90 deg HFOV). Only ease extreme backlog spikes.
            float4 centre = mul(float4(0,0,farDepth,1), toDrawn);
            float2 shift = abs(centre.xy) / max(centre.w, 1e-5) * 0.5;
            float travel = max(shift.x, shift.y);
            float excess = max(travel - 0.18, 0.0);
            float gain = 1.0 - (excess / (0.08 + excess)) * (excess / max(travel,1e-5));
            float2 delta = (sampleUV - uv) * gain;
            // Each border only eases its own axis. Coupling the axes bends
            // pillars near the top/bottom and floors near the left/right.
            // Interior rays retain the exact projective mapping and centre gain.
            // Linear 1.5x support gives a minimum slope of 1/3 for
            // uniform translation. Narrower bands repeated 4+ texels.
            float2 room = float2(delta.x > 0 ? 1-uv.x : uv.x, delta.y > 0 ? 1-uv.y : uv.y);
            float2 edge = saturate(room / max(1.5 * abs(delta), 1e-6));
            sampleUV = uv + delta * edge;
        }
        sampleUV = saturate(sampleUV);
    }

    float4 warped;
    if (maskSize.x != 0) {
        // Keep the weapon and hands fixed at their rendered position.
        uint2 a = maskAt(p);
        if (fixedPixels[a] > 0) {
            result[p] = composite[p];
            return;
        }
        float4 fallback = scene[p];
        bool valid;
        warped = CleanBilinear(sampleUV, fallback, valid);
        [branch] if (!valid) {
            // Follow the actual displacement across the hole. Normalizing by
            // its largest component keeps the ray continuous across diagonals.
            float2 fp = sampleUV * size - 0.5;
            int2 origin = clamp(int2(floor(fp + 0.5)), 0, int2(size) - 1);
            float2 travel = fp - float2(p);
            float2 axis = travel / max(0.5, max(abs(travel.x), abs(travel.y)));
            int2 extent = int2(size) - 1;
            int2 left = origin, right = origin;
            bool clearL = false, clearR = false;
            // Coarse probes only select candidates. Confirm the final taps
            // with exact integer classification before any color fetch.
            float2 scale = float2(maskSize) / float2(size);
            // Independent probes, then refine just the bracket that matters.
            // Probe every adjacent texel through eight for disconnected pieces.
            [unroll] for (int j = 1; j <= 14; ++j) {
                int d = j <= 8 ? j : 8 << (j - 8);
                int2 offset = int2(round(axis * d));
                int2 l = clamp(origin - offset, 0, extent);
                int2 r = clamp(origin + offset, 0, extent);
                left = clearL ? left : l;
                right = clearR ? right : r;
                clearL = clearL || fixedPixels[uint2((l + 0.5) * scale + 0.0005)] == 0;
                clearR = clearR || fixedPixels[uint2((r + 0.5) * scale + 0.0005)] == 0;
            }
            int2 blockedL = (origin + left) >> 1, blockedR = (origin + right) >> 1;
            [unroll] for (int k = 0; k < 2; ++k) {
                int2 l = (left + blockedL) >> 1;
                int2 r = (right + blockedR) >> 1;
                bool hasL = fixedPixels[uint2((l + 0.5) * scale + 0.0005)] > 0;
                bool hasR = fixedPixels[uint2((r + 0.5) * scale + 0.0005)] > 0;
                blockedL = hasL ? l : blockedL;
                blockedR = hasR ? r : blockedR;
                left = hasL ? left : l;
                right = hasR ? right : r;
                clearL = clearL || !hasL;
                clearR = clearR || !hasR;
            }
            clearL = clearL && fixedPixels[maskAt(left)] == 0;
            clearR = clearR && fixedPixels[maskAt(right)] == 0;
            if (clearL && clearR) {
                float t = saturate(dot(fp - left, axis) / max(1.0, dot(right - left, axis)));
                warped = lerp(scene[left], scene[right], t);
            } else if (clearL || clearR) {
                // A hand or nearby surface may extend to the frame edge.
                // Continue the visible gradient, limiting high-contrast
                // extrapolation. Never jump back to the unwarped destination.
                int2 edge = clearL ? left : right;
                int2 outer = clamp(edge + int2(round((clearL ? -4 : 4) * axis)), 0, extent);
                float4 anchor = scene[edge];
                float span = max(1.0, abs(dot(edge - outer, axis)));
                float dist = abs(dot(fp - edge, axis));
                float3 slope = (anchor.rgb - scene[outer].rgb) / span;
                if (fixedPixels[maskAt(outer)] > 0 || any(abs(slope) > 0.01 * max(1.0, abs(anchor.rgb))))
                    slope = 0;
                float3 limit = 0.125 * max(1.0, abs(anchor.rgb));
                float3 delta = clamp(slope * min(dist, 32.0), -limit, limit);
                warped = float4(anchor.rgb + delta, anchor.a);
            }
        }
    } else {
        warped = scene.SampleLevel(linearClamp, sampleUV, 0);
    }
    if ((flags & 1u) != 0) {
        float4 base = composite[p];
        warped = float4(base.rgb + (warped.rgb - scene[p].rgb) * (1 - saturate(overlay[p].a)), base.a);
    }
    result[p] = warped;
}
)HLSL";

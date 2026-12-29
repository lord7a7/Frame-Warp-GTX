// Test-only adapter. Record the production C++ backend on the hardware test's
// command list, without requiring ReShade, NGX, input or a running game.
#include <DirectXMath.h>
#include "../src/latewarp.h"
#include <cstdio>
#include <cstdarg>
#include <memory>

static std::unique_ptr<Latewarp> backend;
void logf(const char* fmt, ...) {
    va_list args;
    va_start(args, fmt);
    std::vprintf(fmt, args);
    va_end(args);
    std::putchar('\n');
}
extern "C" __declspec(dllexport) int PrepareWarp(ID3D12Device* device) {
    backend = std::make_unique<Latewarp>();
    return backend->init(device, L"", L"") ? 1 : 0;
}
extern "C" __declspec(dllexport) int RecordWarp(ID3D12GraphicsCommandList* list, ID3D12Resource** textures,
                                               ID3D12Resource* output, ID3D12Resource* camera) {
    WarpInputs in{};
    in.colour = textures[0];
    in.backbuffer = textures[1];
    in.uiColorAlpha = textures[2];
    in.noWarpMask = textures[3];
    in.output = output;
    in.matrixBuffer = camera;
    const auto scene = in.colour->GetDesc(), mask = in.noWarpMask->GetDesc();
    in.width = static_cast<uint32_t>(scene.Width);
    in.height = scene.Height;
    in.maskWidth = static_cast<uint32_t>(mask.Width);
    in.maskHeight = mask.Height;
    in.depthInverted = true;
    return backend->evaluate(list, in) ? 1 : 0;
}
extern "C" __declspec(dllexport) void Aim(float* result, float angle) {
    // Reverse-Z projection, 90 degrees horizontal FOV, 16:9 aspect ratio.
    using namespace DirectX;
    XMFLOAT4X4 eye, target, proj;
    XMStoreFloat4x4(&eye, XMMatrixIdentity());
    XMStoreFloat4x4(&target, XMMatrixRotationY(-angle));
    XMStoreFloat4x4(&proj, XMMatrixPerspectiveLH(2000.f,1125.f,1000.f,0.1f));
    Latewarp::buildMatrixBuffer(&result[0], &target._11, &proj._11, &eye._11, &proj._11);
}
extern "C" __declspec(dllexport) void FinishWarp() {
    backend->releaseFeature();
    backend.reset();
}

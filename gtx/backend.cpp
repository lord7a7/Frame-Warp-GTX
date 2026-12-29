// Alternative implementation for build.bat --gtx. No NGX imports.
#include "../src/latewarp.h"
#include "warp.h"
#include <d3dcompiler.h>
#include <cstdio>

using Microsoft::WRL::ComPtr;

bool Latewarp::check(HRESULT hr, const char* what) {
    lastResult_ = static_cast<uint32_t>(hr);
    if (SUCCEEDED(hr)) return true;
    char text[160];
    std::snprintf(text, sizeof(text), "%s failed (0x%08X)", what, lastResult_);
    status_ = text;
    logf("Frame Warp GTX: %s", text);
    return false;
}

bool Latewarp::init(ID3D12Device* device, const std::wstring&, const std::wstring&) {
    if (tried_) return supported_;
    tried_ = true;
    device_ = device;
    if (!device) return check(E_POINTER, "device");

    ComPtr<ID3DBlob> code, errors, blob;
    if (!check(D3DCompile(kWarpShader, sizeof(kWarpShader)-1, "warp.h", nullptr, nullptr,
                          "main", "cs_5_0", 0, 0, &code, &errors), "shader compilation")) {
        if (errors) logf("Frame Warp GTX: %s", static_cast<const char*>(errors->GetBufferPointer()));
        return false;
    }
    D3D12_DESCRIPTOR_RANGE ranges[] = {
        {D3D12_DESCRIPTOR_RANGE_TYPE_SRV, 4, 0, 0, 0},
        {D3D12_DESCRIPTOR_RANGE_TYPE_UAV, 1, 0, 0, 4}
    };
    D3D12_ROOT_PARAMETER parameters[3] = {};
    parameters[0].ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE;
    parameters[0].DescriptorTable = {2, ranges};
    parameters[1].ParameterType = D3D12_ROOT_PARAMETER_TYPE_CBV;
    parameters[1].Descriptor = {0, 0};
    parameters[2].ParameterType = D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS;
    parameters[2].Constants = {1, 0, 6};
    D3D12_STATIC_SAMPLER_DESC sampler = {};
    sampler.Filter = D3D12_FILTER_MIN_MAG_LINEAR_MIP_POINT;
    sampler.AddressU = sampler.AddressV = sampler.AddressW = D3D12_TEXTURE_ADDRESS_MODE_CLAMP;
    sampler.ComparisonFunc = D3D12_COMPARISON_FUNC_NEVER;
    sampler.MaxAnisotropy = 1;
    D3D12_ROOT_SIGNATURE_DESC root = {};
    root.NumParameters = 3;
    root.pParameters = parameters;
    root.NumStaticSamplers = 1;
    root.pStaticSamplers = &sampler;
    if (!check(D3D12SerializeRootSignature(&root, D3D_ROOT_SIGNATURE_VERSION_1, &blob, &errors),
               "root signature serialization")) {
        if (errors) logf("Frame Warp GTX: %s", static_cast<const char*>(errors->GetBufferPointer()));
        return false;
    }
    if (!check(device->CreateRootSignature(0, blob->GetBufferPointer(), blob->GetBufferSize(),
                                          IID_PPV_ARGS(&signature_)), "root signature")) return false;
    D3D12_COMPUTE_PIPELINE_STATE_DESC pso = {};
    pso.pRootSignature = signature_.Get();
    pso.CS = {code->GetBufferPointer(), code->GetBufferSize()};
    if (!check(device->CreateComputePipelineState(&pso, IID_PPV_ARGS(&pipeline_)), "compute PSO")) return false;

    D3D12_DESCRIPTOR_HEAP_DESC desc = {};
    desc.Type = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV;
    desc.NumDescriptors = 5;
    desc.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE;
    for (auto& slot : slots_) {
        if (!check(device->CreateDescriptorHeap(&desc, IID_PPV_ARGS(&slot.views)), "warp views")) return false;
    }
    supported_ = true;
    status_ = "GTX shader ready";
    logf("Frame Warp GTX: D3D12 rotation shader ready (no NGX)");
    return true;
}

void Latewarp::releaseFeature() {
    // Called after the queues drain on resize. No size-dependent PSO or textures.
    for (auto& slot : slots_) slot.camera = nullptr;
}

bool Latewarp::evaluate(ID3D12GraphicsCommandList* list, const WarpInputs& in) {
    if (!supported_ || !list || !in.colour || !in.output || !in.matrixBuffer || !in.width || !in.height) {
        status_ = "missing warp inputs";
        return false;
    }
    ID3D12DescriptorHeap* heap = nullptr;
    for (auto& slot : slots_) {
        if (slot.camera && slot.camera != in.matrixBuffer) continue;
        slot.camera = in.matrixBuffer;
        heap = slot.views.Get();
        break;
    }
    if (!heap) {
        status_ = "all warp descriptor tables in use";
        return false;
    }

    const bool hud = in.backbuffer && in.uiColorAlpha;
    const bool mask = in.noWarpMask && in.maskWidth && in.maskHeight;
    ID3D12Resource* inputs[] = {in.colour, hud ? in.backbuffer : in.colour,
                               hud ? in.uiColorAlpha : in.colour, mask ? in.noWarpMask : in.colour};
    auto at = heap->GetCPUDescriptorHandleForHeapStart();
    const UINT step = device_->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV);
    for (auto* input : inputs) {
        device_->CreateShaderResourceView(input, nullptr, at);
        at.ptr += step;
    }
    device_->CreateUnorderedAccessView(in.output, nullptr, nullptr, at);
    struct Settings {
        UINT width, height, maskWidth, maskHeight;
        float farDepth;
        UINT hasHud;
    } settings = {in.width, in.height, mask ? in.maskWidth : 0u, mask ? in.maskHeight : 0u,
                  in.depthInverted ? 0.0f : 1.0f, 2u | (hud ? 1u : 0u)};
    static_assert(sizeof(Settings) == 6 * sizeof(UINT));
    list->SetDescriptorHeaps(1, &heap);
    list->SetComputeRootSignature(signature_.Get());
    list->SetPipelineState(pipeline_.Get());
    list->SetComputeRootDescriptorTable(0, heap->GetGPUDescriptorHandleForHeapStart());
    list->SetComputeRootConstantBufferView(1, in.matrixBuffer->GetGPUVirtualAddress());
    list->SetComputeRoot32BitConstants(2, 6, &settings, 0);
    list->Dispatch((in.width + 7) / 8, (in.height + 7) / 8, 1);
    status_ = "ok";
    return true;
}

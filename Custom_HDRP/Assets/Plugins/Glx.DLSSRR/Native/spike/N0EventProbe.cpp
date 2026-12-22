#include <Windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <atomic>
#include <cstdint>
#include <cstring>
#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D12.h"

#if !defined(_WIN32)
#error N0EventProbe is Windows-only
#endif

namespace
{
    constexpr int64_t kCopyMarker = 0x52524E30;
    constexpr UINT64 kCopyBytes = sizeof(kCopyMarker);
    IUnityGraphics* g_graphics = nullptr;
    IUnityGraphicsD3D12v7* g_d3d12 = nullptr;
    int g_probeEventId = -1;
    int g_copyEventId = -1;
    std::atomic<uint32_t> g_eventCount{0};
    std::atomic<uintptr_t> g_lastData{0};
    std::atomic<int32_t> g_renderer{-1};
    std::atomic<uint32_t> g_deviceAvailable{0};
    std::atomic<uint32_t> g_queueAvailable{0};
    std::atomic<uint32_t> g_commandListAvailable{0};
    std::atomic<int32_t> g_copyResult{0};
    std::atomic<uint32_t> g_copyRestoreRecorded{0};
    ID3D12Resource* g_upload = nullptr;
    ID3D12Resource* g_source = nullptr;
    ID3D12Resource* g_readback = nullptr;
    ID3D12Fence* g_copyFence = nullptr;
    UINT64 g_copyFenceValue = 0;

    void ReleaseCopyResources() noexcept
    {
        if (g_readback) g_readback->Release();
        if (g_source) g_source->Release();
        if (g_upload) g_upload->Release();
        g_readback = nullptr;
        g_source = nullptr;
        g_upload = nullptr;
        g_copyFence = nullptr;
        g_copyFenceValue = 0;
    }

    bool CreateBuffer(ID3D12Device* device, D3D12_HEAP_TYPE heapType, D3D12_RESOURCE_STATES initialState, ID3D12Resource** resource) noexcept
    {
        D3D12_HEAP_PROPERTIES heap{};
        heap.Type = heapType;
        heap.CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN;
        heap.MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN;
        heap.CreationNodeMask = 1;
        heap.VisibleNodeMask = 1;

        D3D12_RESOURCE_DESC desc{};
        desc.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
        desc.Width = kCopyBytes;
        desc.Height = 1;
        desc.DepthOrArraySize = 1;
        desc.MipLevels = 1;
        desc.Format = DXGI_FORMAT_UNKNOWN;
        desc.SampleDesc.Count = 1;
        desc.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;

        return SUCCEEDED(device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, initialState, nullptr, IID_PPV_ARGS(resource)));
    }

    bool EnsureCopyResources(ID3D12Device* device) noexcept
    {
        if (g_upload && g_source && g_readback)
            return true;

        ReleaseCopyResources();
        if (!CreateBuffer(device, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, &g_upload) ||
            !CreateBuffer(device, D3D12_HEAP_TYPE_DEFAULT, D3D12_RESOURCE_STATE_COPY_DEST, &g_source) ||
            !CreateBuffer(device, D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST, &g_readback))
        {
            ReleaseCopyResources();
            return false;
        }

        D3D12_RANGE noRead{0, 0};
        void* mapped = nullptr;
        if (FAILED(g_upload->Map(0, &noRead, &mapped)))
        {
            ReleaseCopyResources();
            return false;
        }
        std::memcpy(mapped, &kCopyMarker, sizeof(kCopyMarker));
        D3D12_RANGE written{0, sizeof(kCopyMarker)};
        g_upload->Unmap(0, &written);
        return true;
    }

    void PollCopyResult() noexcept
    {
        if (!g_copyFence || g_copyFenceValue == 0)
            return;

        const UINT64 completed = g_copyFence->GetCompletedValue();
        if (completed == UINT64_MAX)
            return;
        if (completed < g_copyFenceValue)
            return;

        D3D12_RANGE readRange{0, sizeof(kCopyMarker)};
        void* mapped = nullptr;
        if (FAILED(g_readback->Map(0, &readRange, &mapped)))
        {
            g_copyResult.store(-1, std::memory_order_release);
            return;
        }
        int64_t copied = 0;
        std::memcpy(&copied, mapped, sizeof(copied));
        D3D12_RANGE noWrite{0, 0};
        g_readback->Unmap(0, &noWrite);
        ReleaseCopyResources();
        g_copyResult.store(copied == kCopyMarker ? 2 : -1, std::memory_order_release);
    }

    void RecordOrPollCopy() noexcept
    {
        const int32_t result = g_copyResult.load(std::memory_order_relaxed);
        if (result == 1)
        {
            PollCopyResult();
            return;
        }
        if (result != 0 || !g_d3d12)
        {
            if (result == 0)
                g_copyResult.store(-1, std::memory_order_release);
            return;
        }

        UnityGraphicsD3D12RecordingState state{};
        ID3D12Device* device = g_d3d12->GetDevice();
        if (!device || !g_d3d12->CommandRecordingState(&state) || !state.commandList || !EnsureCopyResources(device))
        {
            g_copyResult.store(-1, std::memory_order_release);
            return;
        }

        ID3D12Fence* frameFence = g_d3d12->GetFrameFence();
        const UINT64 frameFenceValue = g_d3d12->GetNextFrameFenceValue();
        if (!frameFence || frameFenceValue == 0)
        {
            g_copyResult.store(-1, std::memory_order_release);
            return;
        }

        state.commandList->CopyBufferRegion(g_source, 0, g_upload, 0, kCopyBytes);
        D3D12_RESOURCE_BARRIER toCopySource{};
        toCopySource.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        toCopySource.Transition.pResource = g_source;
        toCopySource.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_DEST;
        toCopySource.Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE;
        toCopySource.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
        state.commandList->ResourceBarrier(1, &toCopySource);
        state.commandList->CopyBufferRegion(g_readback, 0, g_source, 0, kCopyBytes);
        D3D12_RESOURCE_BARRIER restoreSource{};
        restoreSource.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        restoreSource.Transition.pResource = g_source;
        restoreSource.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_SOURCE;
        restoreSource.Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_DEST;
        restoreSource.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
        state.commandList->ResourceBarrier(1, &restoreSource);
        g_copyRestoreRecorded.store(1, std::memory_order_relaxed);
        g_copyFence = frameFence;
        g_copyFenceValue = frameFenceValue;
        g_copyResult.store(1, std::memory_order_release);
    }

    void UNITY_INTERFACE_API RenderEvent(int eventId, void* data) noexcept
    {
        if (eventId != g_probeEventId)
            return;

        g_lastData.store(reinterpret_cast<uintptr_t>(data), std::memory_order_relaxed);
        g_renderer.store(g_graphics ? static_cast<int32_t>(g_graphics->GetRenderer()) : -1, std::memory_order_relaxed);
        if (g_d3d12)
        {
            g_deviceAvailable.store(g_d3d12->GetDevice() != nullptr, std::memory_order_relaxed);
            g_queueAvailable.store(g_d3d12->GetCommandQueue() != nullptr, std::memory_order_relaxed);
            UnityGraphicsD3D12RecordingState state{};
            const bool recording = g_d3d12->CommandRecordingState(&state);
            g_commandListAvailable.store(recording && state.commandList != nullptr, std::memory_order_relaxed);
        }
        g_eventCount.fetch_add(1, std::memory_order_release);
    }

    void UNITY_INTERFACE_API CopyEvent(int eventId, void*) noexcept
    {
        if (eventId == g_copyEventId)
            RecordOrPollCopy();
    }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* unityInterfaces)
{
    g_graphics = unityInterfaces->Get<IUnityGraphics>();
    g_d3d12 = unityInterfaces->Get<IUnityGraphicsD3D12v7>();
    g_probeEventId = g_graphics ? g_graphics->ReserveEventIDRange(2) : -1;
    g_copyEventId = g_probeEventId >= 0 ? g_probeEventId + 1 : -1;
    if (g_d3d12 && g_probeEventId >= 0)
    {
        UnityD3D12PluginEventConfig config{};
        config.graphicsQueueAccess = kUnityD3D12GraphicsQueueAccess_DontCare;
        config.flags = 0;
        config.ensureActiveRenderTextureIsBound = false;
        g_d3d12->ConfigureEvent(g_probeEventId, &config);
        g_d3d12->ConfigureEvent(g_copyEventId, &config);
    }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
{
    const int32_t result = g_copyResult.load(std::memory_order_acquire);
    const UINT64 completed = g_copyFence ? g_copyFence->GetCompletedValue() : 0;
    const bool copyComplete = completed != UINT64_MAX && g_copyFenceValue != 0 && completed >= g_copyFenceValue;
    if (result != 1 || copyComplete)
        ReleaseCopyResources();
    g_copyEventId = -1;
    g_probeEventId = -1;
    g_d3d12 = nullptr;
    g_graphics = nullptr;
}

extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_get_render_event_id() noexcept
{
    return g_probeEventId;
}

extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_get_copy_event_id() noexcept
{
    return g_copyEventId;
}

extern "C" __declspec(dllexport) UnityRenderingEventAndData __stdcall glx_n0_get_render_event_and_data_func() noexcept
{
    return &RenderEvent;
}

extern "C" __declspec(dllexport) UnityRenderingEventAndData __stdcall glx_n0_get_copy_event_func() noexcept
{
    return &CopyEvent;
}

extern "C" __declspec(dllexport) void __stdcall glx_n0_reset_probe() noexcept
{
    g_lastData.store(0, std::memory_order_relaxed);
    g_renderer.store(-1, std::memory_order_relaxed);
    g_deviceAvailable.store(0, std::memory_order_relaxed);
    g_queueAvailable.store(0, std::memory_order_relaxed);
    g_commandListAvailable.store(0, std::memory_order_relaxed);
    g_eventCount.store(0, std::memory_order_release);
}

extern "C" __declspec(dllexport) uint32_t __stdcall glx_n0_get_event_count() noexcept
{
    return g_eventCount.load(std::memory_order_acquire);
}

extern "C" __declspec(dllexport) uintptr_t __stdcall glx_n0_get_last_data() noexcept
{
    return g_lastData.load(std::memory_order_relaxed);
}

extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_get_renderer() noexcept
{
    return g_renderer.load(std::memory_order_relaxed);
}

extern "C" __declspec(dllexport) uint32_t __stdcall glx_n0_get_device_available() noexcept
{
    return g_deviceAvailable.load(std::memory_order_relaxed);
}

extern "C" __declspec(dllexport) uint32_t __stdcall glx_n0_get_queue_available() noexcept
{
    return g_queueAvailable.load(std::memory_order_relaxed);
}

extern "C" __declspec(dllexport) uint32_t __stdcall glx_n0_get_command_list_available() noexcept
{
    return g_commandListAvailable.load(std::memory_order_relaxed);
}

extern "C" __declspec(dllexport) uint32_t __stdcall glx_n0_reset_copy_probe() noexcept
{
    if (g_copyResult.load(std::memory_order_acquire) == 1)
        return 0;
    g_copyRestoreRecorded.store(0, std::memory_order_relaxed);
    g_copyResult.store(0, std::memory_order_release);
    return 1;
}

extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_get_copy_result() noexcept
{
    return g_copyResult.load(std::memory_order_acquire);
}

extern "C" __declspec(dllexport) uint32_t __stdcall glx_n0_get_copy_restore_recorded() noexcept
{
    return g_copyRestoreRecorded.load(std::memory_order_relaxed);
}

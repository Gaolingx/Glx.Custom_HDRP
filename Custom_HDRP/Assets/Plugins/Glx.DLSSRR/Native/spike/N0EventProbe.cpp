#include <atomic>
#include <cstdint>

#if !defined(_WIN32)
#error N0EventProbe is Windows-only
#endif

using UnityRenderingEventAndData = void(__stdcall*)(int, void*);

namespace
{
    constexpr int kProbeEventId = 0x47584E30;
    std::atomic<uint32_t> g_eventCount{0};
    std::atomic<uintptr_t> g_lastData{0};

    void __stdcall RenderEvent(int eventId, void* data) noexcept
    {
        if (eventId != kProbeEventId)
            return;

        g_lastData.store(reinterpret_cast<uintptr_t>(data), std::memory_order_relaxed);
        g_eventCount.fetch_add(1, std::memory_order_release);
    }
}

extern "C" __declspec(dllexport) UnityRenderingEventAndData __stdcall glx_n0_get_render_event_and_data_func() noexcept
{
    return &RenderEvent;
}

extern "C" __declspec(dllexport) void __stdcall glx_n0_reset_probe() noexcept
{
    g_lastData.store(0, std::memory_order_relaxed);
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

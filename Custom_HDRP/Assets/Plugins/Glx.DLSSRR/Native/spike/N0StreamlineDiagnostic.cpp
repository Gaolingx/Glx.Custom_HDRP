#include <Windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <atomic>
#include <cstdint>
#include <cwchar>
#include <string>
#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D12.h"
#include "sl.h"

namespace
{
    using SlInit = sl::Result(__cdecl*)(const sl::Preferences&, uint64_t);
    using SlShutdown = sl::Result(__cdecl*)();
    using SlSetD3DDevice = sl::Result(__cdecl*)(void*);
    using SlGetFeatureRequirements = sl::Result(__cdecl*)(sl::Feature, sl::FeatureRequirements&);
    using SlIsFeatureSupported = sl::Result(__cdecl*)(sl::Feature, const sl::AdapterInfo&);
    using SlGetFeatureVersion = sl::Result(__cdecl*)(sl::Feature, sl::FeatureVersion&);

    IUnityGraphics* g_graphics = nullptr;
    IUnityGraphicsD3D12v7* g_d3d12 = nullptr;
    HMODULE g_interposer = nullptr;
    int g_eventId = -1;
    std::atomic<int32_t> g_state{0};
    std::atomic<int32_t> g_initResult{-1};
    std::atomic<int32_t> g_deviceResult{-1};
    std::atomic<int32_t> g_requirementsResult{-1};
    std::atomic<int32_t> g_supportResult{-1};
    std::atomic<int32_t> g_versionResult{-1};
    std::atomic<int32_t> g_shutdownResult{-1};
    std::atomic<uint32_t> g_d3d12Supported{0};
    wchar_t g_pluginDirectory[MAX_PATH]{};
    wchar_t g_loadedPaths[5][MAX_PATH]{};

    int32_t ResultCode(sl::Result result) noexcept
    {
        return static_cast<int32_t>(result);
    }

    bool GetModuleDirectory(wchar_t* output, DWORD capacity) noexcept
    {
        HMODULE module = nullptr;
        if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS |
                                GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                                reinterpret_cast<LPCWSTR>(&GetModuleDirectory), &module))
            return false;
        DWORD length = GetModuleFileNameW(module, output, capacity);
        if (length == 0 || length >= capacity)
            return false;
        wchar_t* slash = wcsrchr(output, L'\\');
        if (!slash)
            return false;
        *slash = L'\0';
        return true;
    }

    void CaptureModulePath(const wchar_t* name, wchar_t* output) noexcept
    {
        HMODULE module = GetModuleHandleW(name);
        if (!module)
        {
            output[0] = L'\0';
            return;
        }
        GetModuleFileNameW(module, output, MAX_PATH);
    }

    void CaptureLoadedPaths() noexcept
    {
        CaptureModulePath(L"sl.interposer.dll", g_loadedPaths[0]);
        CaptureModulePath(L"sl.common.dll", g_loadedPaths[1]);
        CaptureModulePath(L"sl.dlss_d.dll", g_loadedPaths[2]);
        CaptureModulePath(L"nvngx_dlssd.dll", g_loadedPaths[3]);
        CaptureModulePath(L"NvLowLatencyVk.dll", g_loadedPaths[4]);
    }

    void Fail(int32_t result) noexcept
    {
        g_initResult.store(result, std::memory_order_release);
        g_state.store(-1, std::memory_order_release);
    }

    void RunDiagnostic() noexcept
    {
        if (!g_d3d12 || g_state.load(std::memory_order_acquire) != 0)
            return;

        ID3D12Device* device = g_d3d12->GetDevice();
        if (!device)
        {
            Fail(-2);
            return;
        }

        if (!GetModuleDirectory(g_pluginDirectory, MAX_PATH))
        {
            Fail(-3);
            return;
        }

        g_interposer = LoadLibraryW((std::wstring(g_pluginDirectory) + L"\\sl.interposer.dll").c_str());
        if (!g_interposer)
        {
            Fail(-4);
            return;
        }

        auto slInit = reinterpret_cast<SlInit>(GetProcAddress(g_interposer, "slInit"));
        auto slShutdown = reinterpret_cast<SlShutdown>(GetProcAddress(g_interposer, "slShutdown"));
        auto slSetD3DDevice = reinterpret_cast<SlSetD3DDevice>(GetProcAddress(g_interposer, "slSetD3DDevice"));
        auto slGetFeatureRequirements = reinterpret_cast<SlGetFeatureRequirements>(GetProcAddress(g_interposer, "slGetFeatureRequirements"));
        auto slIsFeatureSupported = reinterpret_cast<SlIsFeatureSupported>(GetProcAddress(g_interposer, "slIsFeatureSupported"));
        auto slGetFeatureVersion = reinterpret_cast<SlGetFeatureVersion>(GetProcAddress(g_interposer, "slGetFeatureVersion"));
        if (!slInit || !slShutdown || !slSetD3DDevice || !slGetFeatureRequirements ||
            !slIsFeatureSupported || !slGetFeatureVersion)
        {
            Fail(-5);
            return;
        }

        const sl::Feature feature = sl::kFeatureDLSS_RR;
        const wchar_t* pluginPath = g_pluginDirectory;
        sl::Preferences preferences{};
        preferences.pathsToPlugins = &pluginPath;
        preferences.numPathsToPlugins = 1;
        preferences.featuresToLoad = &feature;
        preferences.numFeaturesToLoad = 1;
        preferences.applicationId = 0;
        preferences.engine = sl::EngineType::eUnity;
        preferences.engineVersion = "2022.3.62f1";
        preferences.renderAPI = sl::RenderAPI::eD3D12;
        preferences.flags = sl::PreferenceFlags::eDisableCLStateTracking |
                            sl::PreferenceFlags::eUseManualHooking;
        preferences.pathToLogsAndData = g_pluginDirectory;

        const sl::Result init = slInit(preferences, sl::kSDKVersion);
        g_initResult.store(ResultCode(init), std::memory_order_release);
        if (init != sl::Result::eOk)
        {
            CaptureLoadedPaths();
            g_state.store(-1, std::memory_order_release);
            FreeLibrary(g_interposer);
            g_interposer = nullptr;
            return;
        }

        const sl::Result deviceResult = slSetD3DDevice(device);
        g_deviceResult.store(ResultCode(deviceResult), std::memory_order_release);
        if (deviceResult == sl::Result::eOk)
        {
            sl::FeatureRequirements requirements{};
            const sl::Result requirementsResult = slGetFeatureRequirements(feature, requirements);
            g_requirementsResult.store(ResultCode(requirementsResult), std::memory_order_release);
            if (requirementsResult == sl::Result::eOk)
                g_d3d12Supported.store((static_cast<uint32_t>(requirements.flags) &
                                        static_cast<uint32_t>(sl::FeatureRequirementFlags::eD3D12Supported)) != 0,
                                       std::memory_order_release);

            LUID luid = device->GetAdapterLuid();
            sl::AdapterInfo adapter{};
            adapter.deviceLUID = reinterpret_cast<uint8_t*>(&luid);
            adapter.deviceLUIDSizeInBytes = sizeof(luid);
            const sl::Result supportResult = slIsFeatureSupported(feature, adapter);
            g_supportResult.store(ResultCode(supportResult), std::memory_order_release);

            sl::FeatureVersion version{};
            const sl::Result versionResult = slGetFeatureVersion(feature, version);
            g_versionResult.store(ResultCode(versionResult), std::memory_order_release);
        }

        CaptureLoadedPaths();
        const sl::Result shutdown = slShutdown();
        g_shutdownResult.store(ResultCode(shutdown), std::memory_order_release);
        FreeLibrary(g_interposer);
        g_interposer = nullptr;
        g_state.store(2, std::memory_order_release);
    }

    void UNITY_INTERFACE_API RenderEvent(int eventId) noexcept
    {
        if (eventId == g_eventId)
            RunDiagnostic();
    }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* unityInterfaces)
{
    g_graphics = unityInterfaces->Get<IUnityGraphics>();
    g_d3d12 = unityInterfaces->Get<IUnityGraphicsD3D12v7>();
    g_eventId = g_graphics ? g_graphics->ReserveEventIDRange(1) : -1;
    if (g_d3d12 && g_eventId >= 0)
    {
        UnityD3D12PluginEventConfig config{};
        config.graphicsQueueAccess = kUnityD3D12GraphicsQueueAccess_DontCare;
        g_d3d12->ConfigureEvent(g_eventId, &config);
    }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
{
    if (g_interposer)
    {
        auto shutdown = reinterpret_cast<SlShutdown>(GetProcAddress(g_interposer, "slShutdown"));
        if (shutdown)
            shutdown();
        FreeLibrary(g_interposer);
        g_interposer = nullptr;
    }
    g_d3d12 = nullptr;
    g_graphics = nullptr;
    g_eventId = -1;
}

extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_sl_get_event_id() noexcept { return g_eventId; }
extern "C" __declspec(dllexport) UnityRenderingEvent __stdcall glx_n0_sl_get_event_func() noexcept { return &RenderEvent; }
extern "C" __declspec(dllexport) void __stdcall glx_n0_sl_reset() noexcept
{
    g_state.store(0, std::memory_order_release);
    g_initResult.store(-1, std::memory_order_relaxed);
    g_deviceResult.store(-1, std::memory_order_relaxed);
    g_requirementsResult.store(-1, std::memory_order_relaxed);
    g_supportResult.store(-1, std::memory_order_relaxed);
    g_versionResult.store(-1, std::memory_order_relaxed);
    g_shutdownResult.store(-1, std::memory_order_relaxed);
    g_d3d12Supported.store(0, std::memory_order_relaxed);
    for (auto& path : g_loadedPaths)
        path[0] = L'\0';
}
extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_sl_get_state() noexcept { return g_state.load(std::memory_order_acquire); }
extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_sl_get_init_result() noexcept { return g_initResult.load(std::memory_order_acquire); }
extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_sl_get_device_result() noexcept { return g_deviceResult.load(std::memory_order_acquire); }
extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_sl_get_requirements_result() noexcept { return g_requirementsResult.load(std::memory_order_acquire); }
extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_sl_get_support_result() noexcept { return g_supportResult.load(std::memory_order_acquire); }
extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_sl_get_version_result() noexcept { return g_versionResult.load(std::memory_order_acquire); }
extern "C" __declspec(dllexport) int32_t __stdcall glx_n0_sl_get_shutdown_result() noexcept { return g_shutdownResult.load(std::memory_order_acquire); }
extern "C" __declspec(dllexport) uint32_t __stdcall glx_n0_sl_get_d3d12_supported() noexcept { return g_d3d12Supported.load(std::memory_order_acquire); }
extern "C" __declspec(dllexport) const wchar_t* __stdcall glx_n0_sl_get_loaded_path(uint32_t index) noexcept
{
    return index < 5 ? g_loadedPaths[index] : L"";
}

#include "GlxDLSSRR.h"
#include <Windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <cwctype>
#include <charconv>
#include <cstddef>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <string>
#include <cmath>
#include <array>
#include <atomic>
#include <bitset>
#include <optional>
#include <utility>
#include <variant>
#include <wrl/client.h>
#include <sl.h>
#include <sl_dlss_d.h>
#if defined(GLX_RR_EDITOR_DEV_HOST) || defined(GLX_RR_PLAYER_DEV_HOST)
#define GLX_RR_DEV_HOST 1
#endif
#ifdef GLX_RR_UNITY_HOST
#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D12.h"
#include "IUnityLog.h"
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
void srWitnessDevice(IUnityGraphicsD3D12v8*, int, uint64_t) noexcept;
static int srWitnessEventBase = -1;
#endif
#ifdef GLX_SR_HOST
extern "C" bool glx_sr_host_unity_snapshot(IUnityGraphicsD3D12v8** d3d, uint64_t* generation, int* eventBase);
extern "C" void srHostBridgeDevice(IUnityGraphicsD3D12v8* api, int base, uint64_t generation) noexcept;
static int srHostEventBase = -1;
#endif
#endif
#if defined(GLX_RR_DEV_HOST) || defined(GLX_RR_N3_WARP_TESTS)
#include <d3d12sdklayers.h>
#endif
#ifdef GLX_RR_DEV_HOST
#include <shellapi.h>
#include <memory>
#include <new>
#include <tuple>
#include <vector>
namespace editorPresent {
int arm(IUnityInterfaces*, const wchar_t*, HWND);
int state();
int openSdkCommon();
int closeSdkCommon();
int stop();
}
#endif

static_assert(sizeof(GlxRRViewportDesc) == 172 && offsetof(GlxRRViewportDesc, viewportId) == 4 &&
    offsetof(GlxRRViewportDesc, dlssMode) == 24 && offsetof(GlxRRViewportDesc, colorBuffersHDR) == 36 &&
    offsetof(GlxRRViewportDesc, worldToCameraView) == 44 && offsetof(GlxRRViewportDesc, cameraViewToWorld) == 108);

#if !defined(_M_X64)
#error C-ABI-01 requires Windows x64
#endif
static_assert(SL_VERSION_MAJOR == 2 && SL_VERSION_MINOR == 14 && SL_VERSION_PATCH == 16);
static_assert(sizeof(GlxRRResult) == 4 && sizeof(LUID) == 8);
static_assert(sizeof(GlxRRHostDiagnosticsV1) == 304 && offsetof(GlxRRHostDiagnosticsV1, flags) == 4 &&
    offsetof(GlxRRHostDiagnosticsV1, deviceGeneration) == 8 && offsetof(GlxRRHostDiagnosticsV1, deviceRemovedReason) == 16 &&
    offsetof(GlxRRHostDiagnosticsV1, registeredResourceCount) == 36 && offsetof(GlxRRHostDiagnosticsV1, summary) == 48);
static_assert(sizeof(GlxRRInitDesc) == 48 && offsetof(GlxRRInitDesc, pluginDir) == 8 &&
    offsetof(GlxRRInitDesc, logDir) == 16 && offsetof(GlxRRInitDesc, appId) == 24 &&
    offsetof(GlxRRInitDesc, engineVersion) == 32 && offsetof(GlxRRInitDesc, logLevel) == 40 &&
    offsetof(GlxRRInitDesc, flags) == 44);
static_assert(sizeof(GlxRRAdapterInfo) == 16 && offsetof(GlxRRAdapterInfo, deviceLuid) == 4 &&
    offsetof(GlxRRAdapterInfo, luidSize) == 12);
static_assert(sizeof(GlxRRSupport) == 280 && offsetof(GlxRRSupport, supported) == 4 &&
    offsetof(GlxRRSupport, result) == 8 && offsetof(GlxRRSupport, maxViewports) == 12 &&
    offsetof(GlxRRSupport, driverVersion) == 16 && offsetof(GlxRRSupport, reason) == 24);

namespace {
struct Binary { const wchar_t* name; };
constexpr Binary binaries[] = {
    {L"sl.interposer.dll"},
    {L"sl.common.dll"},
    {L"sl.dlss_d.dll"},
    {L"nvngx_dlssd.dll"},
    {L"NvLowLatencyVk.dll"}
};
// SDK modules such as nvngx_dlssd.dll may stay resident after a clean shutdown.
HMODULE priorResident[_countof(binaries)]{};
constexpr auto feature = sl::kFeatureDLSS_RR;
#if defined(GLX_RR_DEV_HOST) || defined(GLX_RR_N3_WARP_TESTS)
struct BarrierMismatchEvidence {
    uint64_t index{};
    bool captured{}, truncated{};
    char description[1024]{};

    void observe(D3D12_MESSAGE_ID id, uint64_t messageIndex, const char* text) noexcept
    {
        if (id != D3D12_MESSAGE_ID_RESOURCE_BARRIER_BEFORE_AFTER_MISMATCH || captured || !text || !*text) return;
        index = messageIndex;
        size_t length = 0;
        for (; length + 1 < _countof(description) && text[length]; ++length) {
            const auto c = static_cast<unsigned char>(text[length]);
            description[length] = c < 32 || c == 127 ? ' ' : text[length];
        }
        description[length] = '\0';
        truncated = text[length] != '\0';
        captured = true;
    }
};
#endif
SRWLOCK gate = SRWLOCK_INIT;
struct Guard {
    Guard() { AcquireSRWLockExclusive(&gate); }
    ~Guard() { ReleaseSRWLockExclusive(&gate); }
};
struct Status { GlxRRResult code; const char* reason; int slCode = -1; };
constexpr Status cold{GLX_RR_E_NOT_INITIALIZED, "not initialized"};
Status last = cold;
Status lifecycle = cold; // N2 argument failures must not replace N1 init/device diagnostics.
struct Viewport {
    uint32_t handle{};
    GlxRRViewportDesc desc{};
    bool allocated{};
    bool requiresRelease{};
};
struct Session {
    PFun_slGetFeatureFunction* resolve{};
    bool supported{};
    Viewport active{}; // Published only by a successful render event, never by preparation.
    HMODULE module{};
    HANDLE files[_countof(binaries)]{};
    PFun_slInit* init{};
    PFun_slShutdown* shutdown{};
    PFun_slSetD3DDevice* bind{};
    PFun_slGetFeatureRequirements* requirements{};
    PFun_slIsFeatureSupported* support{};
    PFun_slGetFeatureVersion* version{};
    wchar_t directory[MAX_PATH]{}, logs[MAX_PATH]{};
    const wchar_t* path{};
    char engine[128]{};
    LUID luid{};
    bool initialized{}, bound{};
};
Session session;

#if defined(GLX_RR_UNITY_HOST) || defined(GLX_RR_N3_WARP_TESTS)
HRESULT enableDredForFutureDevices(decltype(&D3D12GetDebugInterface) getDebugInterface) noexcept
{
    Microsoft::WRL::ComPtr<ID3D12DeviceRemovedExtendedDataSettings> settings;
    const auto hr = getDebugInterface(IID_PPV_ARGS(settings.GetAddressOf()));
    if (FAILED(hr)) return hr;
    settings->SetAutoBreadcrumbsEnablement(D3D12_DRED_ENABLEMENT_FORCED_ON);
    settings->SetPageFaultEnablement(D3D12_DRED_ENABLEMENT_FORCED_ON);
    return hr;
}
#endif

GlxRRHostDiagnosticsV1 sampleDeviceDiagnostics(ID3D12Device* device, uint64_t generation,
    bool dredOptedIn, HRESULT dredSettingsHr) noexcept
{
    GlxRRHostDiagnosticsV1 result{};
    result.structSize = sizeof(result);
    result.deviceGeneration = generation;
    result.deviceRemovedReason = result.dredInterfaceHr = result.breadcrumbHr = result.pageFaultHr = E_PENDING;
    result.dredSettingsHr = dredSettingsHr;
    if (dredOptedIn) result.flags |= GLX_RR_DIAG_DRED_OPTED_IN;
    if (!device) return result;
    result.flags |= GLX_RR_DIAG_DEVICE_SAMPLED;
    result.deviceRemovedReason = device->GetDeviceRemovedReason();
    if (SUCCEEDED(result.deviceRemovedReason)) return result;
    result.flags |= GLX_RR_DIAG_DEVICE_REMOVED;
    if (!dredOptedIn) return result;

    Microsoft::WRL::ComPtr<ID3D12DeviceRemovedExtendedData> dred;
    result.dredInterfaceHr = device->QueryInterface(IID_PPV_ARGS(dred.GetAddressOf()));
    if (FAILED(result.dredInterfaceHr)) return result;
    // DRED owns its lists. Only test the top-level output fields on success;
    // never follow, copy out, or retain any node, object or string pointer.
    D3D12_DRED_AUTO_BREADCRUMBS_OUTPUT breadcrumbs{};
    result.breadcrumbHr = dred->GetAutoBreadcrumbsOutput(&breadcrumbs);
    if (SUCCEEDED(result.breadcrumbHr) && breadcrumbs.pHeadAutoBreadcrumbNode)
        result.flags |= GLX_RR_DIAG_BREADCRUMB_PAYLOAD;
    D3D12_DRED_PAGE_FAULT_OUTPUT fault{};
    result.pageFaultHr = dred->GetPageFaultAllocationOutput(&fault);
    if (SUCCEEDED(result.pageFaultHr) && (fault.PageFaultVA || fault.pHeadExistingAllocationNode || fault.pHeadRecentFreedAllocationNode))
        result.flags |= GLX_RR_DIAG_PAGE_FAULT_PAYLOAD;
    return result;
}

void formatDeviceDiagnostics(GlxRRHostDiagnosticsV1& s) noexcept
{
    const auto payloadState = [](int32_t hr, bool present) {
        if (hr == E_PENDING) return "not-queried";
        return FAILED(hr) ? "query-failed" : present ? "present" : "empty";
    };
    const char* device = !(s.flags & GLX_RR_DIAG_DEVICE_SAMPLED) ? "unavailable" :
        (s.flags & GLX_RR_DIAG_DEVICE_REMOVED) ? "removed" : "healthy";
    const char* dred = !(s.flags & GLX_RR_DIAG_DRED_OPTED_IN) ? "off" :
        s.dredSettingsHr == E_PENDING ? "not-configured" : FAILED(s.dredSettingsHr) ? "settings-failed" : "future-devices-only";
    const char* dredInterface = s.dredInterfaceHr == E_PENDING ? "not-queried" :
        FAILED(s.dredInterfaceHr) ? "unavailable" : "available";
    sprintf_s(s.summary, "device=%s; cached=%u; dred=%s; interface=%s; breadcrumbs=%s; pageFault=%s",
        device, unsigned(bool(s.flags & GLX_RR_DIAG_CACHED_REMOVAL)), dred, dredInterface,
        payloadState(s.breadcrumbHr, s.flags & GLX_RR_DIAG_BREADCRUMB_PAYLOAD),
        payloadState(s.pageFaultHr, s.flags & GLX_RR_DIAG_PAGE_FAULT_PAYLOAD));
}

#ifdef GLX_RR_UNITY_HOST
struct UnityDeviceHost {
    IUnityInterfaces* interfaces{};
    IUnityGraphics* graphics{};
    IUnityGraphicsD3D12v8* d3d{};
    uint64_t generation{};
    bool stopped{true};
    int eventId{-1};
    Microsoft::WRL::ComPtr<ID3D12Device> device;
    Microsoft::WRL::ComPtr<ID3D12Fence> fence;
#ifdef GLX_RR_DEV_HOST
    Microsoft::WRL::ComPtr<ID3D12CommandQueue> queue;
#endif
    uint64_t target{}, adapterLuid{};
    uint32_t thread{}, accepted{}, rejected{};
    Microsoft::WRL::ComPtr<ID3D12Device> diagnosticDevice; // Pinned only for the attached Unity device epoch.
    GlxRRHostDiagnosticsV1 removedSnapshot{};
    HMODULE dredRuntime{};
    HRESULT dredSettingsHr{E_PENDING};
    bool dredOptedIn{};

    void configureDiagnostics() noexcept
    {
        wchar_t optIn[2]{};
        dredOptedIn = GetEnvironmentVariableW(L"GLX_RR_DRED", optIn, _countof(optIn)) == 1 && optIn[0] == L'1';
        dredSettingsHr = E_PENDING;
        if (!dredOptedIn) return;
        dredRuntime = LoadLibraryExW(L"d3d12.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!dredRuntime) {
            dredSettingsHr = HRESULT_FROM_WIN32(GetLastError());
            return;
        }
        const auto proc = reinterpret_cast<decltype(&D3D12GetDebugInterface)>(GetProcAddress(dredRuntime, "D3D12GetDebugInterface"));
        dredSettingsHr = proc ? enableDredForFutureDevices(proc) : HRESULT_FROM_WIN32(GetLastError());
    }

    GlxRRHostDiagnosticsV1 diagnostics() const noexcept
    {
        if (removedSnapshot.flags & GLX_RR_DIAG_CACHED_REMOVAL) return removedSnapshot;
        auto* actual = device ? device.Get() : diagnosticDevice.Get();
        return sampleDeviceDiagnostics(actual, actual ? generation : 0, dredOptedIn, dredSettingsHr);
    }

    void stop() noexcept
    {
        if (!stopped) {
            auto snapshot = diagnostics();
            if (snapshot.flags & GLX_RR_DIAG_DEVICE_REMOVED) {
                snapshot.flags |= GLX_RR_DIAG_CACHED_REMOVAL;
                removedSnapshot = snapshot;
            }
        }
        stopped = true;
#ifdef GLX_RR_DEV_HOST
        if (editorPresent::stop()) OutputDebugStringA("GlxRR Editor host: Present adapter restore failed\n");
        queue.Reset();
#endif
        d3d = nullptr;
        device.Reset();
        diagnosticDevice.Reset();
        fence.Reset();
        target = adapterLuid = thread = 0;
    }

    Status activationGate() const noexcept
    {
        if (!graphics) return {GLX_RR_E_UNAVAILABLE, "Unity host not loaded"};
        if (graphics->GetRenderer() != kUnityGfxRendererD3D12)
            return {GLX_RR_E_UNSUPPORTED, "Unity host requires D3D12"};
        if (stopped || !d3d) return {GLX_RR_E_DEVICE, "Unity device generation unavailable"};
        if (device && FAILED(device->GetDeviceRemovedReason()))
            return {GLX_RR_E_DEVICE, "Unity device removed"};
#ifdef GLX_RR_DEV_HOST
        return {GLX_RR_E_UNAVAILABLE, "Editor SDK lifecycle requires dedicated render events"};
#else
        return {GLX_RR_E_UNAVAILABLE, "Unity host ABI and Present gates not approved"};
#endif
    }

    bool observe(int id, uint64_t requestedGeneration) noexcept
    {
        if (stopped || !d3d || id != eventId || !requestedGeneration || requestedGeneration != generation || accepted)
            return false;
        UnityGraphicsD3D12RecordingState state{};
        auto* actual = d3d->GetDevice();
        // GetDevice is a render-thread Unity API. Pin even a removed device here so
        // diagnostics can sample it without later calling Unity from a managed thread.
        if (actual) diagnosticDevice = actual;
        auto* actualFence = d3d->GetFrameFence();
        auto* queue = d3d->GetCommandQueue();
        const auto next = d3d->GetNextFrameFenceValue();
        if (!actual || !actualFence || !queue || !next || FAILED(actual->GetDeviceRemovedReason()) ||
            actualFence->GetCompletedValue() == UINT64_MAX || !d3d->CommandRecordingState(&state) ||
            !state.commandList || state.commandList->GetType() != D3D12_COMMAND_LIST_TYPE_DIRECT) return false;
        Microsoft::WRL::ComPtr<IUnknown> identity, listOwner, queueOwner, fenceOwner;
        if (FAILED(actual->QueryInterface(IID_PPV_ARGS(identity.GetAddressOf()))) ||
            FAILED(state.commandList->GetDevice(IID_PPV_ARGS(listOwner.GetAddressOf()))) ||
            FAILED(queue->GetDevice(IID_PPV_ARGS(queueOwner.GetAddressOf()))) ||
            FAILED(actualFence->GetDevice(IID_PPV_ARGS(fenceOwner.GetAddressOf()))) ||
            identity.Get() != listOwner.Get() || identity.Get() != queueOwner.Get() || identity.Get() != fenceOwner.Get()) return false;
        device = actual;
        fence = actualFence;
#ifdef GLX_RR_DEV_HOST
        this->queue = queue;
#endif
        target = next;
        const auto luid = actual->GetAdapterLuid();
        std::memcpy(&adapterLuid, &luid, sizeof(luid));
        thread = GetCurrentThreadId();
        return true;
    }
};
UnityDeviceHost unityHost;
#ifdef GLX_RR_DEV_HOST
constexpr int editorAllocationEvent = 4, editorPostBoundaryEvent = 5, editorReleaseEvent = 6, editorExposureFenceEvent = 7;
struct EditorReleaseInfoQueueWindow {
    GlxRRGenerationKey key{};
    uint64_t adapterLuid{};
    uint32_t sdkViewport{};
    int32_t registrationTicket{}, releaseTicket{};
    GlxRRReleaseReceipt fences{};

    bool matches(const GlxRRGenerationKey& other, int32_t registration, int32_t release) const noexcept
    {
        return releaseTicket && releaseTicket == release && registrationTicket == registration &&
            key.deviceGeneration == other.deviceGeneration && key.resourceGeneration == other.resourceGeneration &&
            key.viewportId == other.viewportId;
    }
};
enum class EditorReleaseInfoQueueEnd { Unavailable, Acknowledged, Interrupted };
struct EditorInfoQueueReport {
    IUnityLog* logger{};
    int32_t ticket{};
    uint32_t sdkViewport{}, bootstrapNullTags{}, stateRoundTripSlots{};
    bool sdkReset{};
    uint64_t generation{}, target{}, boundary{}, completed{};
    EditorReleaseInfoQueueWindow retirement{};
    EditorReleaseInfoQueueEnd retirementEnd{};
    const char* issue{};
    bool countsKnown{};
    uint64_t total{}, corruption{}, error{}, id708{};
    struct Message { uint64_t index; int severity, id; };
    size_t recorded{};
    Message messages[256]{};
    BarrierMismatchEvidence barrierMismatch;
    const char* barrierObservedPhase{"outside_recording"};
    GlxRRResourceDesc taggedSlots[GLX_RR_SEMANTIC_FALLBACK_COLOR + 1]{};

    // Declare before the host lock; Unity logging can call back into user code.
    ~EditorInfoQueueReport() noexcept;
};
void stopEditorAllocationInfoQueue(EditorInfoQueueReport& retirementReport) noexcept;

bool editorDevHostOptedIn(const wchar_t* flag = L"-glxRRLocalEditorHost") noexcept
{
#ifdef GLX_RR_PLAYER_DEV_HOST
    // Local Development Player host: process name is the built player; keep flag opt-in for probes.
    int count = 0;
    auto args = CommandLineToArgvW(GetCommandLineW(), &count);
    if (!args) return false;
    bool optedIn = false;
    for (int i = 1; i < count; ++i)
        if (!std::wcscmp(args[i], flag)) { optedIn = true; break; }
    LocalFree(args);
    return optedIn;
#else
    wchar_t executable[MAX_PATH]{};
    const auto length = GetModuleFileNameW(nullptr, executable, _countof(executable));
    if (!length || length >= _countof(executable)) return false;
    const auto* filename = std::wcsrchr(executable, L'\\');
    if (!filename || _wcsicmp(filename + 1, L"Unity.exe")) return false;
    int count = 0;
    auto args = CommandLineToArgvW(GetCommandLineW(), &count);
    if (!args) return false;
    bool optedIn = false;
    for (int i = 1; i < count; ++i)
        if (!std::wcscmp(args[i], flag)) { optedIn = true; break; }
    LocalFree(args);
    return optedIn;
#endif
}
#endif
#ifdef GLX_RR_UNITY_HOST_WITNESS
constexpr int registerLeaseEvent = GLX_RR_EVENT_EVALUATE + 1;
constexpr int shutdownWitnessEvent = registerLeaseEvent + 1;
int stopGenerationWitness() noexcept;
#endif

void UNITY_INTERFACE_API unityHostEvent(UnityGfxDeviceEventType event) noexcept
{
    IUnityLog* logger{};
    char message[192]{};
    int generationExit = 0;
#ifdef GLX_RR_DEV_HOST
    EditorInfoQueueReport retirementReport;
#endif
    {
        Guard lock;
        auto& h = unityHost;
        if (!h.graphics) return;
        if (event == kUnityGfxDeviceEventShutdown || event == kUnityGfxDeviceEventBeforeReset) {
#ifdef GLX_RR_UNITY_HOST_WITNESS
            generationExit = stopGenerationWitness();
#endif
#ifdef GLX_RR_DEV_HOST
            stopEditorAllocationInfoQueue(retirementReport);
#endif
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
            srWitnessDevice(nullptr, -1, 0);
#endif
#ifdef GLX_SR_HOST
            srHostBridgeDevice(nullptr, -1, 0);
#endif
            h.stop();
            lifecycle = {GLX_RR_E_DEVICE, "Unity device generation stopped"};
        } else if (event == kUnityGfxDeviceEventInitialize || event == kUnityGfxDeviceEventAfterReset) {
            if (!h.stopped) return;
            if (h.graphics->GetRenderer() == kUnityGfxRendererD3D12 && h.eventId >= 0) {
                h.d3d = h.interfaces->Get<IUnityGraphicsD3D12v8>();
                if (h.d3d) {
                    const UnityD3D12PluginEventConfig config{kUnityD3D12GraphicsQueueAccess_DontCare, 0, false};
                    h.d3d->ConfigureEvent(h.eventId, &config);
#ifdef GLX_RR_DEV_HOST
                    h.d3d->ConfigureEvent(h.eventId + 1, &config);
                    h.d3d->ConfigureEvent(h.eventId + 2, &config);
                    h.d3d->ConfigureEvent(h.eventId + 3, &config);
                    const UnityD3D12PluginEventConfig modifies{kUnityD3D12GraphicsQueueAccess_DontCare,
                        kUnityD3D12EventConfigFlag_ModifiesCommandBuffersState, false};
                    const UnityD3D12PluginEventConfig boundary{kUnityD3D12GraphicsQueueAccess_DontCare,
                        kUnityD3D12EventConfigFlag_FlushCommandBuffers, false};
                    h.d3d->ConfigureEvent(h.eventId + editorAllocationEvent, &modifies);
                    h.d3d->ConfigureEvent(h.eventId + editorPostBoundaryEvent, &boundary);
                    h.d3d->ConfigureEvent(h.eventId + editorReleaseEvent, &config);
                    h.d3d->ConfigureEvent(h.eventId + editorExposureFenceEvent, &config);
#endif
#ifdef GLX_RR_UNITY_HOST_WITNESS
                    const UnityD3D12PluginEventConfig modifies{kUnityD3D12GraphicsQueueAccess_DontCare,
                        kUnityD3D12EventConfigFlag_ModifiesCommandBuffersState, false};
                    for (int i = 1; i <= GLX_RR_EVENT_EVALUATE; ++i)
                        h.d3d->ConfigureEvent(h.eventId + i, i == GLX_RR_EVENT_VIEWPORT_ALLOCATE ? &modifies : &config);
                    h.d3d->ConfigureEvent(h.eventId + registerLeaseEvent, &config);
                    h.d3d->ConfigureEvent(h.eventId + shutdownWitnessEvent, &config);
#endif
                    h.stopped = false;
                    ++h.generation;
                    h.removedSnapshot = {};
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
                    srWitnessDevice(h.d3d, srWitnessEventBase, h.generation);
#endif
#ifdef GLX_SR_HOST
                    if (srHostEventBase >= 0) {
                        const UnityD3D12PluginEventConfig srConfig{kUnityD3D12GraphicsQueueAccess_DontCare, 0, false};
                        const UnityD3D12PluginEventConfig srModifies{kUnityD3D12GraphicsQueueAccess_DontCare,
                            kUnityD3D12EventConfigFlag_ModifiesCommandBuffersState, false};
                        h.d3d->ConfigureEvent(srHostEventBase + 1, &srModifies);
                        h.d3d->ConfigureEvent(srHostEventBase + 2, &srConfig);
                        h.d3d->ConfigureEvent(srHostEventBase + 3, &srConfig);
                        srHostBridgeDevice(h.d3d, srHostEventBase, h.generation);
                    } else {
                        srHostBridgeDevice(nullptr, -1, 0);
                    }
#endif
                    h.accepted = h.rejected = 0;
                }
            }
        }
        logger = h.interfaces->Get<IUnityLog>();
        sprintf_s(message, "[GlxRR Unity host] deviceEvent=%d generation=%llu stopped=%d SDK=%d generationExit=%d",
            int(event), h.generation, int(h.stopped), int(session.module != nullptr), generationExit);
    }
    if (logger) UNITY_LOG(logger, message);
}

#if defined(GLX_RR_UNITY_HOST_WITNESS) || defined(GLX_RR_DEV_HOST)
void UNITY_INTERFACE_API observeUnityDevice(int id, void* data) noexcept
{
    Guard lock;
    auto& h = unityHost;
    if (h.observe(id, reinterpret_cast<uintptr_t>(data))) ++h.accepted;
    else ++h.rejected;
}
#endif
#endif

void release()
{
    if (session.module) FreeLibrary(session.module);
    for (HANDLE h : session.files) if (h && h != INVALID_HANDLE_VALUE) CloseHandle(h);
    for (size_t i = 0; i < _countof(binaries); ++i) priorResident[i] = GetModuleHandleW(binaries[i].name);
    session = {};
}

Status classify(sl::Result r)
{
    using R = sl::Result;
    const int n = static_cast<int>(r);
    switch (r) {
    case R::eOk: return {GLX_RR_OK, "supported", n};
    case R::eErrorOSOutOfDate: return {GLX_RR_E_UNSUPPORTED, "OS: version too old", n};
    case R::eErrorOSDisabledHWS: return {GLX_RR_E_UNSUPPORTED, "OS: hardware scheduling disabled", n};
    case R::eErrorDriverOutOfDate: return {GLX_RR_E_UNSUPPORTED, "driver: update required", n};
    case R::eErrorNoSupportedAdapterFound:
    case R::eErrorAdapterNotSupported: return {GLX_RR_E_UNSUPPORTED, "GPU: unsupported adapter", n};
    case R::eErrorFeatureNotSupported: return {GLX_RR_E_UNSUPPORTED, "RR: feature unsupported", n};
    case R::eErrorMissingOrInvalidAPI: return {GLX_RR_E_UNSUPPORTED, "D3D12: unsupported", n};
    case R::eErrorFeatureMissingDependency:
    case R::eErrorFeatureMissing:
    case R::eErrorFeatureFailedToLoad:
    case R::eErrorNoPlugins: return {GLX_RR_E_UNAVAILABLE, "plugin: missing or failed to load", n};
    case R::eErrorDeviceNotCreated:
    case R::eErrorDXGIAPI:
    case R::eErrorD3DAPI: return {GLX_RR_E_DEVICE, "device: D3D12 failure", n};
    default: return {GLX_RR_E_STREAMLINE, "Streamline failure", n};
    }
}

GlxRRResult record(Status s)
{
    last = s;
    if (s.code != GLX_RR_OK) {
        char text[320];
        sprintf_s(text, "GlxDLSSRR: %s (result=%d, sl=%d)\n", s.reason, int(s.code), s.slCode);
        OutputDebugStringA(text);
    }
    return s.code;
}

GlxRRResult recordLifecycle(Status s)
{
    lifecycle = s;
    return record(s);
}

bool directory(const char* utf8, wchar_t (&out)[MAX_PATH])
{
    wchar_t wide[MAX_PATH];
    if (!utf8 || !MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, utf8, -1, wide, MAX_PATH) ||
        !iswalpha(wide[0]) || wide[1] != L':' || (wide[2] != L'\\' && wide[2] != L'/')) return false;
    DWORD n = GetFullPathNameW(wide, MAX_PATH, out, nullptr);
    if (!n || n >= MAX_PATH - 32) return false;
    if (n > 3 && out[n-1] == L'\\') out[n-1] = 0;
    return true;
}

#ifdef GLX_RR_EDITOR_DEV_HOST
constexpr size_t editorNgxIndex = 3;
HMODULE editorRetiredNgx{};
BY_HANDLE_FILE_INFORMATION editorRetiredNgxFile{};
bool editorNgxRestartVerified{};

bool sameFile(HANDLE file, const BY_HANDLE_FILE_INFORMATION& expected)
{
    BY_HANDLE_FILE_INFORMATION actual{};
    return GetFileInformationByHandle(file, &actual) && actual.dwVolumeSerialNumber == expected.dwVolumeSerialNumber &&
        actual.nFileIndexHigh == expected.nFileIndexHigh && actual.nFileIndexLow == expected.nFileIndexLow;
}

bool matchesRetiredNgx(HMODULE module)
{
    wchar_t path[MAX_PATH];
    const auto length = GetModuleFileNameW(module, path, MAX_PATH);
    if (!length || length == MAX_PATH) return false;
    const auto file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    const bool matches = sameFile(file, editorRetiredNgxFile);
    CloseHandle(file);
    return matches;
}
#endif

Status start(const GlxRRInitDesc& d, bool joint = false)
{
    auto& s = session;
    uint32_t appId{};
    if (d.appId && *d.appId) {
        const char* end = d.appId + strlen(d.appId);
        auto parsed = std::from_chars(d.appId, end, appId);
        if (parsed.ec != std::errc{} || parsed.ptr != end)
            return {GLX_RR_E_INVALID_ARG, "invalid Streamline App ID"};
    }
    if (d.logLevel > uint32_t(sl::LogLevel::eVerbose) ||
        !d.engineVersion || !*d.engineVersion || strlen(d.engineVersion) >= sizeof(s.engine) ||
        !MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, d.engineVersion, -1, nullptr, 0) ||
        !directory(d.pluginDir, s.directory) || (d.logDir && *d.logDir && !directory(d.logDir, s.logs)))
        return {GLX_RR_E_INVALID_ARG, "invalid Streamline configuration"};
    strcpy_s(s.engine, d.engineVersion);
    wchar_t path[MAX_PATH];
    for (size_t i = 0; i < _countof(binaries); ++i) {
        const auto& binary = binaries[i];
        swprintf_s(path, L"%ls\\%ls", s.directory, binary.name);
        if (const auto loaded = GetModuleHandleW(binary.name); loaded && loaded != priorResident[i])
            return {GLX_RR_E_UNAVAILABLE, "plugin: already loaded outside session"};
        // Deny replacement and writes through shutdown, including delay-loaded dependencies.
        s.files[i] = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (s.files[i] == INVALID_HANDLE_VALUE) {
            OutputDebugStringW(path);
            return {GLX_RR_E_UNAVAILABLE, "plugin: missing or unreadable"};
        }
#ifdef GLX_RR_EDITOR_DEV_HOST
        if (const auto loaded = GetModuleHandleW(binary.name); loaded &&
            (i != editorNgxIndex || !editorNgxRestartVerified || loaded != editorRetiredNgx ||
             !sameFile(s.files[i], editorRetiredNgxFile) || !matchesRetiredNgx(loaded)))
            return {GLX_RR_E_UNAVAILABLE, "Editor RR restart: unverified resident SDK module"};
#endif
    }
    swprintf_s(path, L"%ls\\%ls", s.directory, binaries[0].name);
    s.module = LoadLibraryExW(path, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!s.module) return {GLX_RR_E_UNAVAILABLE, "plugin: cannot load interposer"};
#define RESOLVE(member, name) s.member = reinterpret_cast<decltype(s.member)>(GetProcAddress(s.module, #name))
    RESOLVE(init, slInit);
    RESOLVE(shutdown, slShutdown);
    RESOLVE(bind, slSetD3DDevice);
    RESOLVE(requirements, slGetFeatureRequirements);
    RESOLVE(support, slIsFeatureSupported);
    RESOLVE(version, slGetFeatureVersion);
    RESOLVE(resolve, slGetFeatureFunction);
#undef RESOLVE
    if (!s.init || !s.shutdown || !s.bind || !s.requirements || !s.support || !s.version)
        return {GLX_RR_E_UNAVAILABLE, "plugin: missing Streamline export"};
    s.path = s.directory;
    sl::Preferences p{};
    p.pathsToPlugins = &s.path;
    p.numPathsToPlugins = 1;
    p.pathToLogsAndData = *s.logs ? s.logs : s.directory;
    p.logLevel = static_cast<sl::LogLevel>(d.logLevel);
    static const sl::Feature jointFeatures[] = { sl::kFeatureDLSS, sl::kFeatureDLSS_RR };
    if (joint) {
        p.featuresToLoad = jointFeatures;
        p.numFeaturesToLoad = _countof(jointFeatures);
    } else {
        p.featuresToLoad = &feature;
        p.numFeaturesToLoad = 1;
    }
    p.applicationId = appId;
    p.engine = sl::EngineType::eUnity;
    p.engineVersion = s.engine;
    p.renderAPI = sl::RenderAPI::eD3D12;
    p.flags = sl::PreferenceFlags::eDisableCLStateTracking | sl::PreferenceFlags::eUseManualHooking;
#if defined(GLX_RR_N3_UNITY_LIVE) || defined(GLX_RR_DEV_HOST)
    p.flags = p.flags | sl::PreferenceFlags::eUseFrameBasedResourceTagging;
#endif
    auto result = classify(s.init(p, sl::kSDKVersion));
    s.initialized = result.code == GLX_RR_OK;
    return result;
}

Status query(const GlxRRAdapterInfo& adapter, GlxRRSupport& out)
{
    if (!session.initialized) return lifecycle;
    if (!session.bound) return lifecycle.code == GLX_RR_OK ? Status{GLX_RR_E_DEVICE, "device: not bound"} : lifecycle;
    if (memcmp(adapter.deviceLuid, &session.luid, sizeof(LUID)))
        return {GLX_RR_E_DEVICE, "GPU: LUID mismatch"};
    sl::FeatureRequirements req{};
    auto r = session.requirements(feature, req);
    if (r != sl::Result::eOk) return classify(r);
    if (!(uint32_t(req.flags) & uint32_t(sl::FeatureRequirementFlags::eD3D12Supported)))
        return {GLX_RR_E_UNSUPPORTED, "D3D12: not supported by RR"};
    sl::AdapterInfo info{};
    LUID luid = session.luid;
    info.deviceLUID = reinterpret_cast<uint8_t*>(&luid);
    info.deviceLUIDSizeInBytes = sizeof(luid);
    r = session.support(feature, info);
    if (r != sl::Result::eOk) return classify(r);
    if (req.osVersionDetected && req.osVersionDetected < req.osVersionRequired)
        return {GLX_RR_E_UNSUPPORTED, "OS: below required version"};
    if (req.driverVersionDetected && (req.driverVersionDetected < req.driverVersionRequired ||
        req.driverVersionDetected < sl::Version(580, 0, 0))) // N0 RR2 floor even when support returns eOk
        return {GLX_RR_E_UNSUPPORTED, "driver: below RR2 minimum"};
    sl::FeatureVersion version{};
    r = session.version(feature, version);
    if (r != sl::Result::eOk) return classify(r);
    out.maxViewports = req.maxNumViewports;
    // driverVersion is optional; no numeric packing is frozen in C-ABI-01.
    return classify(r);
}
} // namespace

#ifdef GLX_RR_UNITY_HOST
#ifdef GLX_SR_HOST
extern "C" bool glx_sr_host_unity_snapshot(IUnityGraphicsD3D12v8** outD3d, uint64_t* outGeneration, int* outEventBase)
{
    if (!outD3d || !outGeneration || !outEventBase) return false;
    *outD3d = nullptr;
    *outGeneration = 0;
    *outEventBase = -1;
    Guard lock;
    const auto& h = unityHost;
    if (!h.graphics || h.stopped || !h.d3d || !h.accepted || !h.device || !h.fence || !h.target) return false;
    const auto completed = h.fence->GetCompletedValue();
    if (completed == UINT64_MAX || FAILED(h.device->GetDeviceRemovedReason()) || completed < h.target ||
        h.d3d->GetDevice() != h.device.Get() || h.d3d->GetFrameFence() != h.fence.Get()) return false;
    if (srHostEventBase < 0) return false;
    *outD3d = h.d3d;
    *outGeneration = h.generation;
    *outEventBase = srHostEventBase;
    return true;
}
#endif

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* interfaces)
{
    if (!interfaces) return;
    IUnityGraphics* graphics{};
    {
        Guard lock;
        auto& h = unityHost;
        if (h.graphics) return;
        h.interfaces = interfaces;
        h.graphics = graphics = interfaces->Get<IUnityGraphics>();
        if (!graphics) return;
        h.configureDiagnostics(); // Best effort: a Unity device may already exist at plugin load.
#ifdef GLX_RR_UNITY_HOST_WITNESS
        h.eventId = graphics->ReserveEventIDRange(1 + shutdownWitnessEvent);
#elif defined(GLX_RR_DEV_HOST)
        h.eventId = graphics->ReserveEventIDRange(editorExposureFenceEvent + 1);
#else
        h.eventId = graphics->ReserveEventIDRange(1);
#endif
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
        srWitnessEventBase = graphics->ReserveEventIDRange(4);
#endif
#ifdef GLX_SR_HOST
        srHostEventBase = graphics->ReserveEventIDRange(4);
#endif
    }
    graphics->RegisterDeviceEventCallback(unityHostEvent);
    unityHostEvent(kUnityGfxDeviceEventInitialize);
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
{
    IUnityGraphics* graphics{};
    HMODULE dredRuntime{};
#ifdef GLX_RR_DEV_HOST
    EditorInfoQueueReport retirementReport;
#endif
    {
        Guard lock;
        auto& h = unityHost;
        graphics = h.graphics;
#ifdef GLX_RR_UNITY_HOST_WITNESS
        stopGenerationWitness();
#endif
#ifdef GLX_RR_DEV_HOST
        stopEditorAllocationInfoQueue(retirementReport);
#endif
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
        srWitnessDevice(nullptr, -1, 0);
#endif
#ifdef GLX_SR_HOST
        srHostBridgeDevice(nullptr, -1, 0);
#endif
        h.stop();
        h.graphics = nullptr;
        h.interfaces = nullptr;
        h.eventId = -1;
        dredRuntime = std::exchange(h.dredRuntime, nullptr);
    }
    if (graphics) graphics->UnregisterDeviceEventCallback(unityHostEvent);
    if (dredRuntime) FreeLibrary(dredRuntime);
}

#ifdef GLX_RR_DEV_HOST
extern "C" GLX_RR_API GlxRRRenderEventFunc GLX_RR_CALL glx_rr_editor_host_observation_event(int32_t* id, uint64_t* generation)
{
    Guard lock;
    if (!id || !generation) return nullptr;
    const auto& h = unityHost;
    const bool available = !h.stopped && h.d3d && !h.accepted;
    *id = available ? h.eventId : -1;
    *generation = available ? h.generation : 0;
    return available ? observeUnityDevice : nullptr;
}

static GlxRRResult editorPresentDevice(uint64_t generation)
{
    const auto& h = unityHost;
    if (!h.graphics) return GLX_RR_E_NOT_INITIALIZED;
    if (h.stopped || !h.d3d || generation != h.generation) return GLX_RR_E_DEVICE;
    if (!h.accepted || !h.device || !h.fence || !h.target) return GLX_RR_E_PENDING;
    const auto completed = h.fence->GetCompletedValue();
    if (completed == UINT64_MAX || FAILED(h.device->GetDeviceRemovedReason()) ||
        h.d3d->GetDevice() != h.device.Get() || h.d3d->GetFrameFence() != h.fence.Get()) return GLX_RR_E_DEVICE;
    return completed >= h.target ? GLX_RR_OK : GLX_RR_E_PENDING;
}

namespace {
struct EditorSdkEvent {
    int id{-1};
    int32_t ticket{};
    uint64_t fenceTarget{};
    GlxRRResult result{GLX_RR_E_PENDING};
};
constexpr uint64_t editorUnloadObservationMs = 2000;
struct EditorSdkSession {
    uint64_t generation{}, unloadObservationStart{};
    GlxRRResult unloadResult{GLX_RR_E_PENDING};
    EditorSdkEvent begin, end;
    std::string plugins, logs, app, engine;
    uint32_t logLevel{};
    bool joint{};
} editorSdk;
#ifdef GLX_RR_EDITOR_DEV_HOST
bool g_JointSdkStarted{};
uint64_t g_JointSdkDeviceGen{};
#endif
// Protected by Guard. Reserve both tickets at start so exhaustion cannot strand a live SDK.
// The start ticket also names the session; neither ticket is recycled by host reset.
int32_t lastEditorSdkTicket{};

bool editorLeaseBusy();

Status editorSdkModuleResidency()
{
    static char residual[256];
    strcpy_s(residual, "Editor SDK modules still loaded after shutdown:");
    const size_t prefix = strlen(residual);
    for (const auto& binary : binaries) {
        if (!GetModuleHandleW(binary.name)) continue;
        const size_t used = strlen(residual);
        sprintf_s(residual + used, sizeof(residual) - used, " %ls", binary.name);
    }
    return strlen(residual) == prefix ? Status{GLX_RR_OK, "Editor SDK unloaded"} : Status{GLX_RR_E_UNAVAILABLE, residual};
}

Status closeEditorSdk()
{
#ifdef GLX_RR_EDITOR_DEV_HOST
    editorRetiredNgx = nullptr;
    editorNgxRestartVerified = false;
    bool ngxFileRecorded = false;
#endif
    if (session.initialized) {
        session.bound = false;
        session.bind = nullptr;
        auto result = classify(session.shutdown());
        if (result.code != GLX_RR_OK) return result;
#ifdef GLX_RR_EDITOR_DEV_HOST
        ngxFileRecorded = GetFileInformationByHandle(session.files[editorNgxIndex], &editorRetiredNgxFile) != FALSE;
#endif
    }
    release();
#ifdef GLX_RR_EDITOR_DEV_HOST
    if (ngxFileRecorded) editorRetiredNgx = priorResident[editorNgxIndex];
#endif
    return {GLX_RR_OK, "Editor SDK shutdown returned"};
}

Status openEditorSdk(ID3D12Device& device)
{
    GlxRRInitDesc desc{sizeof(GlxRRInitDesc), editorSdk.plugins.c_str(), editorSdk.logs.c_str(),
        editorSdk.app.c_str(), editorSdk.engine.c_str(), editorSdk.logLevel, 0};
    if (editorPresent::state() != 1) return {GLX_RR_E_UNAVAILABLE, "Editor Present candidate lost before SDK initialization"};
    auto result = start(desc, editorSdk.joint);
    if (result.code == GLX_RR_OK) {
        session.luid = device.GetAdapterLuid();
        result = classify(session.bind(&device));
        if (result.code == GLX_RR_OK) {
            const auto common = editorPresent::openSdkCommon();
            if (common == 0) {
                session.bound = true;
                return result;
            }
            result = {GLX_RR_E_UNAVAILABLE, "Editor Streamline common attachment failed", common};
        }
    }
    const bool hadSdkModule = session.module != nullptr;
    const auto cleanup = closeEditorSdk();
    if (cleanup.code != GLX_RR_OK) return cleanup;
    if (hadSdkModule) {
        const auto residency = editorSdkModuleResidency();
        if (residency.code != GLX_RR_OK) return residency;
    }
    return result;
}

void UNITY_INTERFACE_API editorSdkRenderEvent(int id, void* data) noexcept
{
    Guard lock;
    const auto ticket = reinterpret_cast<uintptr_t>(data);
    const auto generation = editorSdk.generation;
    const auto& h = unityHost;
    if (!ticket || !generation || generation != h.generation) return;
    const bool isStart = id == editorSdk.begin.id;
    auto& operation = isStart ? editorSdk.begin : editorSdk.end;
    if (id < 0 || id != operation.id || ticket != static_cast<uintptr_t>(operation.ticket) ||
        operation.result != GLX_RR_E_PENDING) return;
    Status result{GLX_RR_E_DEVICE, "Editor SDK render event has no matching Unity recording context"};
    if (editorPresentDevice(generation) == GLX_RR_OK && GetCurrentThreadId() == h.thread) {
        UnityGraphicsD3D12RecordingState state{};
        const auto next = h.d3d->GetNextFrameFenceValue();
        Microsoft::WRL::ComPtr<ID3D12Device> owner;
        if (next && next != UINT64_MAX && next > h.fence->GetCompletedValue() &&
            (isStart || next > editorSdk.begin.fenceTarget) && h.d3d->CommandRecordingState(&state) &&
            state.commandList && state.commandList->GetType() == D3D12_COMMAND_LIST_TYPE_DIRECT &&
            SUCCEEDED(state.commandList->GetDevice(IID_PPV_ARGS(owner.GetAddressOf()))) && owner.Get() == h.device.Get()) {
            operation.fenceTarget = next;
            try {
                if (isStart) {
                    result = openEditorSdk(*h.device.Get());
#ifdef GLX_RR_EDITOR_DEV_HOST
                    if (result.code == GLX_RR_OK && editorSdk.joint) {
                        g_JointSdkStarted = true;
                        g_JointSdkDeviceGen = generation;
                    }
#endif
                } else {
                    const auto common = editorPresent::closeSdkCommon();
                    if (common > 2) result = {GLX_RR_E_INTERNAL, "Streamline callbacks did not drain; SDK retained", common};
                    else {
                        result = closeEditorSdk();
                        if (result.code == GLX_RR_OK && common) result = {GLX_RR_E_UNAVAILABLE, "Editor shutdown lacks valid common Present evidence", common};
                    }
                }
            } catch (...) { result = {GLX_RR_E_INTERNAL, "Editor SDK lifecycle exception"}; }
        }
    }
    operation.result = recordLifecycle(result);
}
}

// The event ID selects Unity's event configuration; the payload and polling use the operation ticket.
extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_stage_sdk_start_v2(uint64_t generation,
    const GlxRRInitDesc* desc, int32_t* id, int32_t* ticket, GlxRRRenderEventFunc* callback)
{
    Guard lock;
    if (id) *id = -1;
    if (ticket) *ticket = -1;
    if (callback) *callback = nullptr;
    if (!generation || !desc || desc->structSize != sizeof(*desc) || !id || !ticket || !callback) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(generation);
    if (device != GLX_RR_OK) return device;
    if (editorSdk.generation || session.module || editorPresent::state() != 1 ||
        lastEditorSdkTicket > INT32_MAX - 2) return GLX_RR_E_UNAVAILABLE;
    if (!desc->pluginDir || !*desc->pluginDir || !desc->appId || !desc->engineVersion || !*desc->engineVersion ||
        desc->logLevel > uint32_t(sl::LogLevel::eVerbose)) return GLX_RR_E_INVALID_ARG;
    try {
        editorSdk.plugins = desc->pluginDir;
        editorSdk.logs = desc->logDir ? desc->logDir : "";
        editorSdk.app = desc->appId;
        editorSdk.engine = desc->engineVersion;
    } catch (...) { return GLX_RR_E_INTERNAL; }
    editorSdk.logLevel = desc->logLevel;
    editorSdk.joint = (desc->flags & 1u) != 0;
    editorSdk.generation = generation;
    *id = editorSdk.begin.id = unityHost.eventId + 1;
    *ticket = editorSdk.begin.ticket = lastEditorSdkTicket + 1;
    lastEditorSdkTicket += 2;
    *callback = editorSdkRenderEvent;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_stage_sdk_stop_v2(uint64_t generation,
    int32_t startTicket, int32_t* id, int32_t* ticket, GlxRRRenderEventFunc* callback)
{
    Guard lock;
    if (id) *id = -1;
    if (ticket) *ticket = -1;
    if (callback) *callback = nullptr;
    if (!generation || startTicket <= 0 || !id || !ticket || !callback ||
        generation != editorSdk.generation || startTicket != editorSdk.begin.ticket) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(generation);
    if (device != GLX_RR_OK) return device;
    if (editorSdk.end.id >= 0 || !session.initialized) return GLX_RR_E_UNAVAILABLE;
    if (editorLeaseBusy() || !editorSdk.begin.fenceTarget || unityHost.fence->GetCompletedValue() < editorSdk.begin.fenceTarget)
        return GLX_RR_E_PENDING;
    *id = editorSdk.end.id = unityHost.eventId + 2;
    *ticket = editorSdk.end.ticket = startTicket + 1;
    *callback = editorSdkRenderEvent;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_sdk_result_v2(uint64_t generation, int32_t ticket,
    uint64_t* fenceTarget, uint64_t* completed)
{
    Guard lock;
    if (!fenceTarget || !completed) return GLX_RR_E_INVALID_ARG;
    *fenceTarget = *completed = 0;
    const auto& operation = ticket == editorSdk.begin.ticket ? editorSdk.begin : editorSdk.end;
    if (!generation || generation != editorSdk.generation || ticket <= 0 || ticket != operation.ticket)
        return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(generation);
    if (device != GLX_RR_OK) return device;
    *fenceTarget = operation.fenceTarget;
    *completed = unityHost.fence->GetCompletedValue();
    if (*completed == UINT64_MAX) return GLX_RR_E_DEVICE;
    if (*fenceTarget && *completed < *fenceTarget) return GLX_RR_E_PENDING;
    if (operation.result != GLX_RR_OK) return operation.result;
    return *fenceTarget ? GLX_RR_OK : GLX_RR_E_PENDING;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_sdk_unload_result_v2(uint64_t generation, int32_t ticket)
{
    Guard lock;
    const auto& stop = editorSdk.end;
    if (!generation || generation != editorSdk.generation || ticket <= 0 || ticket != stop.ticket) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(generation);
    if (device != GLX_RR_OK) return device;
    if (stop.result != GLX_RR_OK) return stop.result;
    const auto completed = unityHost.fence->GetCompletedValue();
    if (completed == UINT64_MAX) return GLX_RR_E_DEVICE;
    if (!stop.fenceTarget || completed < stop.fenceTarget) return GLX_RR_E_PENDING;
    if (session.module) return GLX_RR_E_INTERNAL;
    if (editorSdk.unloadResult != GLX_RR_E_PENDING) return editorSdk.unloadResult;

    const auto now = GetTickCount64();
    if (!editorSdk.unloadObservationStart) editorSdk.unloadObservationStart = now;
    const auto residency = editorSdkModuleResidency();
    if (residency.code != GLX_RR_OK && now - editorSdk.unloadObservationStart < editorUnloadObservationMs) return GLX_RR_E_PENDING;
    return editorSdk.unloadResult = recordLifecycle(residency);
}

#ifdef GLX_RR_EDITOR_DEV_HOST
extern "C" GLX_RR_API uint32_t GLX_RR_CALL glx_rr_editor_host_rr_restart_with_resident_ngx_v2(uint64_t generation, int32_t ticket)
{
    Guard lock;
    if (!generation || generation != editorSdk.generation || ticket <= 0 || ticket != editorSdk.end.ticket ||
        editorSdk.unloadResult != GLX_RR_E_UNAVAILABLE || editorSdk.end.result != GLX_RR_OK ||
        editorPresentDevice(generation) != GLX_RR_OK || session.module || !editorRetiredNgx) return 0;
    for (size_t i = 0; i < _countof(binaries); ++i)
    {
        const auto loaded = GetModuleHandleW(binaries[i].name);
        if (i == editorNgxIndex)
        {
            if (loaded != editorRetiredNgx || !matchesRetiredNgx(loaded)) return 0;
        }
        else if (loaded) return 0;
    }
    editorNgxRestartVerified = true;
    return 1;
}
#endif

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_present_observe(uint64_t generation,
    HWND window, const wchar_t* logPath)
{
    Guard lock;
    if (!generation || !logPath || !*logPath) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(generation);
    if (device != GLX_RR_OK) return device;
    const int result = editorPresent::arm(unityHost.interfaces, logPath, window);
    return result ? record({GLX_RR_E_UNAVAILABLE, "Editor Present observation could not be armed", result}) : GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_present_candidate(uint64_t generation)
{
    Guard lock;
    if (!generation) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(generation);
    // Only a query for the current generation may restore its Present bridge.
    if (generation != unityHost.generation) return device;
    if (device != GLX_RR_OK && device != GLX_RR_E_DEVICE) return device;
    const int state = device == GLX_RR_OK ? editorPresent::state() : -1;
    if (state >= 0) return state ? GLX_RR_OK : GLX_RR_E_PENDING;
    if (editorPresent::stop()) return record({GLX_RR_E_INTERNAL, "Editor Present adapter restore failed"});
    return device == GLX_RR_E_DEVICE ? device : GLX_RR_E_UNAVAILABLE;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_present_stop()
{
    Guard lock;
    if (!unityHost.graphics) return GLX_RR_E_NOT_INITIALIZED;
    if (session.module || (editorSdk.begin.id >= 0 && editorSdk.begin.result == GLX_RR_E_PENDING)) return GLX_RR_E_PENDING;
    return editorPresent::stop() ? record({GLX_RR_E_INTERNAL, "Editor Present adapter restore failed"}) : GLX_RR_OK;
}

#ifdef GLX_RR_EDITOR_DEV_HOST
extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_joint_status(uint64_t* outDeviceGeneration,
    uint64_t* outBeginFenceTarget)
{
    Guard lock;
    if (!outDeviceGeneration || !outBeginFenceTarget) return GLX_RR_E_INVALID_ARG;
    *outDeviceGeneration = g_JointSdkStarted ? unityHost.generation : 0;
    *outBeginFenceTarget = editorSdk.begin.fenceTarget;
    if (!g_JointSdkStarted || !session.module || !session.initialized || !session.bound ||
        editorPresent::state() != 1 || editorSdk.end.id >= 0) return GLX_RR_E_UNAVAILABLE;
    return editorPresentDevice(unityHost.generation);
}

extern "C" bool glx_editor_joint_sdk_table(void** outTable)
{
    if (!outTable) return false;
    Guard lock;
    if (!g_JointSdkStarted || !session.module || !session.initialized || !session.bound) return false;
    outTable[0] = reinterpret_cast<void*>(GetProcAddress(session.module, "slGetNewFrameToken"));
    outTable[1] = reinterpret_cast<void*>(GetProcAddress(session.module, "slSetConstants"));
    outTable[2] = reinterpret_cast<void*>(GetProcAddress(session.module, "slSetTagForFrame"));
    outTable[3] = reinterpret_cast<void*>(GetProcAddress(session.module, "slEvaluateFeature"));
    outTable[4] = reinterpret_cast<void*>(GetProcAddress(session.module, "slFreeResources"));
    outTable[5] = reinterpret_cast<void*>(session.requirements);
    outTable[6] = reinterpret_cast<void*>(session.support);
    outTable[7] = reinterpret_cast<void*>(session.version);
    void* optimal{};
    void* options{};
    if (session.resolve) {
        session.resolve(sl::kFeatureDLSS, "slDLSSGetOptimalSettings", optimal);
        session.resolve(sl::kFeatureDLSS, "slDLSSSetOptions", options);
    }
    outTable[8] = optimal;
    outTable[9] = options;
    return outTable[0] && outTable[1] && outTable[2] && outTable[3] && outTable[4] && outTable[5] && outTable[6] &&
        outTable[7] && outTable[8] && outTable[9];
}
#endif
#endif

#ifdef GLX_RR_UNITY_HOST_WITNESS
extern "C" GLX_RR_API GlxRRRenderEventFunc GLX_RR_CALL glx_rr_test_host_event(int32_t* id, uint64_t* generation)
{
    Guard lock;
    if (!id || !generation) return nullptr;
    auto& h = unityHost;
    *id = h.stopped ? -1 : h.eventId;
    *generation = h.generation;
    return h.stopped ? nullptr : observeUnityDevice;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_test_host_snapshot(uint64_t* values, uint32_t count)
{
    Guard lock;
    if (!values || count != 9) return GLX_RR_E_INVALID_ARG;
    auto& h = unityHost;
    const auto completed = h.fence ? h.fence->GetCompletedValue() : 0;
    const uint64_t snapshot[]{h.generation, h.accepted, h.rejected, h.target, completed, h.adapterLuid, h.thread,
        uint64_t(h.stopped), uint64_t(session.module != nullptr)};
    std::memcpy(values, snapshot, sizeof(snapshot));
    if (h.stopped || completed == UINT64_MAX || (h.device && FAILED(h.device->GetDeviceRemovedReason()))) return GLX_RR_E_DEVICE;
    return h.accepted && h.target && completed >= h.target ? GLX_RR_OK : GLX_RR_E_PENDING;
}
#endif
#endif

extern "C" GlxRRResult GLX_RR_CALL glx_rr_init(const GlxRRInitDesc* desc)
{
    Guard lock;
    if (!desc || desc->structSize != sizeof(*desc) || session.initialized) return GLX_RR_E_INVALID_ARG;
#ifdef GLX_RR_UNITY_HOST
    return recordLifecycle(unityHost.activationGate());
#else
    Status result;
    try { result = start(*desc); }
    catch (...) { result = {GLX_RR_E_INTERNAL, "initialization exception"}; }
    if (!session.initialized) release();
    return recordLifecycle(result);
#endif
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_shutdown(void)
{
    Guard lock;
#ifdef GLX_RR_DEV_HOST
    if (editorSdk.generation) return GLX_RR_E_UNAVAILABLE;
#endif
    if (session.initialized) {
        // Keep the module pinned on failure; only a shutdown retry is safe.
        session.bound = false;
        session.bind = nullptr;
        try {
            auto r = session.shutdown();
            if (r != sl::Result::eOk) return recordLifecycle(classify(r));
        } catch (...) { return recordLifecycle({GLX_RR_E_INTERNAL, "shutdown exception"}); }
    }
    release();
    last = lifecycle = cold;
    return GLX_RR_OK;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_set_d3d12_device(void* d3d12Device)
{
    Guard lock;
    if (!d3d12Device) return GLX_RR_E_INVALID_ARG;
#ifdef GLX_RR_DEV_HOST
    return GLX_RR_E_UNAVAILABLE;
#endif
    if (!session.initialized || !session.bind) return GLX_RR_E_NOT_INITIALIZED;
    if (session.bound) return GLX_RR_E_DEVICE;
    try {
        auto* device = static_cast<ID3D12Device*>(d3d12Device);
        if (FAILED(device->GetDeviceRemovedReason())) return recordLifecycle({GLX_RR_E_DEVICE, "device: removed"});
        session.luid = device->GetAdapterLuid();
        auto r = session.bind(device);
        session.bound = r == sl::Result::eOk;
        return recordLifecycle(classify(r));
    } catch (...) { return recordLifecycle({GLX_RR_E_INTERNAL, "device binding exception"}); }
}

namespace {
GlxRRResult querySupport(const GlxRRAdapterInfo* adapter, GlxRRSupport* out)
{
    if (!out || out->structSize != sizeof(*out)) return GLX_RR_E_INVALID_ARG;
    *out = {};
    out->structSize = sizeof(*out);
    Status result{GLX_RR_E_INVALID_ARG, "invalid adapter or LUID size"};
    if (adapter && adapter->structSize == sizeof(*adapter) && adapter->luidSize == sizeof(LUID)) {
        try { result = query(*adapter, *out); }
        catch (...) { result = {GLX_RR_E_INTERNAL, "support query exception"}; }
    }
    session.supported = result.code == GLX_RR_OK;
    out->supported = session.supported;
    out->result = result.code;
    if (result.slCode >= 0) sprintf_s(out->reason, "%s (sl=%d)", result.reason, result.slCode);
    else strcpy_s(out->reason, result.reason);
    return result.code;
}
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_query_support(const GlxRRAdapterInfo* adapter, GlxRRSupport* out)
{
    Guard lock;
    return querySupport(adapter, out);
}

#ifdef GLX_RR_DEV_HOST
extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_query_support(uint64_t generation, GlxRRSupport* out)
{
    Guard lock;
    const auto device = editorPresentDevice(generation);
    if (device != GLX_RR_OK) return device;
    if (!session.bound || editorSdk.end.id >= 0 || editorPresent::state() != 1) return GLX_RR_E_UNAVAILABLE;
    const auto luid = unityHost.device->GetAdapterLuid();
    GlxRRAdapterInfo adapter{};
    adapter.structSize = sizeof(adapter);
    adapter.luidSize = sizeof(luid);
    std::memcpy(adapter.deviceLuid, &luid, sizeof(luid));
    return querySupport(&adapter, out);
}
#endif

namespace {
constexpr Status ok{GLX_RR_OK, "ok"};
constexpr Status invalid{GLX_RR_E_INVALID_ARG, "invalid viewport arguments"};
constexpr Status disconnected{GLX_RR_E_UNAVAILABLE, "render event queue not connected"};

Status ready()
{
    if (!session.initialized) return cold;
    if (!session.bound) return {GLX_RR_E_DEVICE, "device: not bound"};
    if (!session.supported) return {GLX_RR_E_UNSUPPORTED, "RR support not confirmed"};
    return ok;
}

// Resolve under gate for this session only. SDK inline helpers cache pointers across unload.
template<class F> Status lookup(const char* name, F*& fn)
{
    auto status = ready();
    if (status.code != GLX_RR_OK) return status;
    if (!session.resolve) return {GLX_RR_E_UNAVAILABLE, "missing slGetFeatureFunction"};
    void* address{};
    auto r = session.resolve(feature, name, address);
    if (r != sl::Result::eOk) return classify(r);
    if (!address) return {GLX_RR_E_UNAVAILABLE, name};
    fn = reinterpret_cast<F*>(address);
    return ok;
}

bool matrix(const float (&src)[16], sl::float4x4& dst)
{
    for (float value : src) if (!std::isfinite(value)) return false;
    for (unsigned i = 0; i < 4; ++i) {
        const auto* row = src + 4*i;
        dst.setRow(i, {row[0], row[1], row[2], row[3]});
    }
    return true;
}

bool options(const GlxRRViewportDesc& d, sl::DLSSDOptions& o, float preExposure = 1, float exposureScale = 1)
{
    constexpr unsigned limit = D3D12_REQ_TEXTURE2D_U_OR_V_DIMENSION;
    if (d.structSize != sizeof(d) || !d.outputWidth || !d.outputHeight ||
        d.outputWidth > limit || d.outputHeight > limit || d.colorBuffersHDR != 1 || d.alphaUpscaling ||
        (d.normalRoughnessMode != 0 && d.normalRoughnessMode != 1) ||
        !std::isfinite(preExposure) || preExposure <= 0 || !std::isfinite(exposureScale) || exposureScale <= 0)
        return false;
    using P = sl::DLSSDPreset;
    constexpr P presets[] = {P::eDefault, P::ePresetD, P::ePresetE, P::ePresetF};
    if (d.preset < GLX_RR_PRESET_DEFAULT || d.preset > GLX_RR_PRESET_F) return false;
    o = {};
    const auto preset = presets[d.preset];
    using M = sl::DLSSMode;
    switch (d.dlssMode) {
    case GLX_RR_MODE_QUALITY: o.mode = M::eMaxQuality; o.qualityPreset = preset; break;
    case GLX_RR_MODE_BALANCED: o.mode = M::eBalanced; o.balancedPreset = preset; break;
    case GLX_RR_MODE_PERFORMANCE: o.mode = M::eMaxPerformance; o.performancePreset = preset; break;
    case GLX_RR_MODE_ULTRA_PERFORMANCE: o.mode = M::eUltraPerformance; o.ultraPerformancePreset = preset; break;
    case GLX_RR_MODE_DLAA: o.mode = M::eDLAA; o.dlaaPreset = preset; break;
    default: return false;
    }
    o.outputWidth = d.outputWidth;
    o.outputHeight = d.outputHeight;
    o.preExposure = preExposure;
    o.exposureScale = exposureScale;
    o.colorBuffersHDR = sl::Boolean::eTrue;
    // HDRP presents this output with Y inverted relative to NGX's indicator coordinates.
    o.indicatorInvertAxisY = sl::Boolean::eTrue;
    o.alphaUpscalingEnabled = sl::Boolean::eFalse;
    o.normalRoughnessMode = d.normalRoughnessMode ? sl::DLSSDNormalRoughnessMode::ePacked : sl::DLSSDNormalRoughnessMode::eUnpacked;
    return matrix(d.worldToCameraView, o.worldToCameraView) && matrix(d.cameraViewToWorld, o.cameraViewToWorld);
}

bool validAxis(uint32_t size, uint32_t low, uint32_t high, uint32_t output)
{
    return low && low <= size && size <= high && size <= output && high <= D3D12_REQ_TEXTURE2D_U_OR_V_DIMENSION;
}

struct ViewportCommand {
    GlxRRRenderEventId event;
    Viewport viewport;
    sl::DLSSDOptions initial;
};

// Input is the projected viewport for this batch, not necessarily the live GPU state.
// The future queue owns handle assignment and publication. Never mutate active here.
Status prepare(const Viewport& current, GlxRRRenderEventId event, uint32_t handle,
    const GlxRRViewportDesc* d, ViewportCommand& cmd)
{
    cmd = {event, current, {}};
    if (event == GLX_RR_EVENT_VIEWPORT_CREATE) {
        if (!d || d->structSize != sizeof(*d) || !d->viewportId || !d->inputWidth || !d->inputHeight ||
            d->inputWidth > d->outputWidth || d->inputHeight > d->outputHeight ||
            !options(*d, cmd.initial)) return invalid;
        if (current.handle) return {GLX_RR_E_INVALID_ARG, "release required before create"};
        cmd.viewport = {0, *d, false};
        return ok;
    }
    if (!handle || handle != current.handle) return invalid;
    if (event == GLX_RR_EVENT_VIEWPORT_RELEASE) return ok;
    if (event == GLX_RR_EVENT_VIEWPORT_ALLOCATE && !current.allocated && !current.requiresRelease &&
        options(current.desc, cmd.initial)) return ok;
    return invalid;
}

// Dry-run for the synthetic command stream. External revisions require an explicit
// rebuild; per-frame matrices and exposure are not allocation keys.
struct ViewportPlan {
    ViewportCommand commands[3]{};
    unsigned count{};
};

[[maybe_unused]] Status planViewport(const Viewport& current, const GlxRRViewportDesc& next,
    uint32_t newHandle, bool revisionChanged, ViewportPlan& plan)
{
    plan.count = 0;
    ViewportCommand create{};
    auto s = prepare({}, GLX_RR_EVENT_VIEWPORT_CREATE, 0, &next, create);
    if (s.code != GLX_RR_OK) return s;
    const auto& old = current.desc;
    if (current.handle && current.allocated && !revisionChanged && old.viewportId == next.viewportId &&
        old.inputWidth == next.inputWidth && old.inputHeight == next.inputHeight &&
        old.outputWidth == next.outputWidth && old.outputHeight == next.outputHeight &&
        old.dlssMode == next.dlssMode && old.preset == next.preset &&
        old.normalRoughnessMode == next.normalRoughnessMode) return ok;
    if (!newHandle || newHandle == current.handle) return invalid;
    create.viewport.handle = newHandle;
    unsigned n = 0;
    if (current.handle) {
        s = prepare(current, GLX_RR_EVENT_VIEWPORT_RELEASE, current.handle, nullptr, plan.commands[n++]);
        if (s.code != GLX_RR_OK) return s;
    }
    plan.commands[n++] = create;
    s = prepare(create.viewport, GLX_RR_EVENT_VIEWPORT_ALLOCATE, newHandle, nullptr, plan.commands[n++]);
    if (s.code == GLX_RR_OK) plan.count = n;
    return s;
}

static_assert(sizeof(GlxRRConstants) == 412 && offsetof(GlxRRConstants, jitterOffsetX) == 320 &&
    offsetof(GlxRRConstants, reset) == 408);
static_assert(sizeof(GlxRRResourceDesc) == 48 && offsetof(GlxRRResourceDesc, resourceState) == 32);
static_assert(sizeof(GlxRRFrameDesc) == 544 && offsetof(GlxRRFrameDesc, constants) == 20 &&
    offsetof(GlxRRFrameDesc, resources) == 432 && offsetof(GlxRRFrameDesc, fallbackColor) == 448 &&
    offsetof(GlxRRFrameDesc, rrOutput) == 496);

namespace n3 {
constexpr Status badFrame{GLX_RR_E_INVALID_ARG, "invalid frame or constants"};
constexpr Status badResource{GLX_RR_E_INVALID_ARG, "invalid resource binding, format, extent, generation or state"};
constexpr unsigned output = GLX_RR_SEMANTIC_OUTPUT_COLOR, fallback = GLX_RR_SEMANTIC_FALLBACK_COLOR;
// Indexed by ABI semantic. Fallback is copy-only and has no SDK tag.
constexpr sl::BufferType types[] = {0, sl::kBufferTypeScalingInputColor, sl::kBufferTypeScalingOutputColor,
    sl::kBufferTypeDepth, sl::kBufferTypeMotionVectors, sl::kBufferTypeAlbedo, sl::kBufferTypeSpecularAlbedo,
    sl::kBufferTypeNormalRoughness, sl::kBufferTypeSpecularHitDistance, sl::kBufferTypeColorBeforeTransparency,
    sl::kBufferTypeScreenSpaceSubsurfaceScatteringGuide};
static_assert(_countof(types) == fallback);

struct Frame {
    uint32_t handle{}, viewport{}, index{}, tagCount{};
    sl::Constants constants{};
    sl::DLSSDOptions perFrame{};
    GlxRRResourceDesc slots[fallback + 1]{}; // No borrowed array or self-referential tags.
};

bool constants(const GlxRRConstants& c, sl::Constants& dst)
{
    for (float v : c.cameraViewToClipPrev) if (v != 0) return false;
    if (!matrix(c.cameraViewToClip, dst.cameraViewToClip) || !matrix(c.clipToCameraView, dst.clipToCameraView) ||
        !matrix(c.prevClipToClip, dst.prevClipToClip) || !matrix(c.clipToPrevClip, dst.clipToPrevClip) ||
        !std::isfinite(c.jitterOffsetX) || !std::isfinite(c.jitterOffsetY) || c.mvecScaleX != 1 || c.mvecScaleY != 1 ||
        c.depthInverted != 1 || c.motionVectorsJittered || (c.reset != 0 && c.reset != 1) ||
        !(c.cameraNear > 0 && c.cameraNear < c.cameraFar && std::isfinite(c.cameraFar) &&
          c.cameraFOV > 0 && c.cameraFOV < 3.1415927f && c.aspectRatio > 0 && std::isfinite(c.aspectRatio))) return false;
    for (int i = 0; i < 3; ++i)
        if (!std::isfinite(c.cameraPos[i]) || !std::isfinite(c.cameraUp[i]) ||
            !std::isfinite(c.cameraRight[i]) || !std::isfinite(c.cameraForward[i])) return false;
    dst.cameraPos = {c.cameraPos[0], c.cameraPos[1], c.cameraPos[2]};
    dst.cameraUp = {c.cameraUp[0], c.cameraUp[1], c.cameraUp[2]};
    dst.cameraRight = {c.cameraRight[0], c.cameraRight[1], c.cameraRight[2]};
    dst.cameraFwd = {c.cameraForward[0], c.cameraForward[1], c.cameraForward[2]};
    dst.cameraNear = c.cameraNear; dst.cameraFar = c.cameraFar;
    dst.cameraFOV = c.cameraFOV; dst.cameraAspectRatio = c.aspectRatio;
    dst.jitterOffset = {c.jitterOffsetX, c.jitterOffsetY}; dst.mvecScale = {1, 1};
    dst.depthInverted = dst.cameraMotionIncluded = sl::Boolean::eTrue;
    dst.motionVectorsJittered = dst.motionVectors3D = sl::Boolean::eFalse;
    dst.reset = c.reset ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    return true;
}

enum class ResourceSlotStates { Execution, EditorSdkExecution, NotDeclared };

bool validResourceSlots(const GlxRRViewportDesc& v, unsigned tagCount, uint64_t generation,
    const GlxRRResourceDesc (&slots)[fallback + 1], ResourceSlotStates states = ResourceSlotStates::Execution)
{
    const auto hdr = slots[output].dxgiFormat;
    if (!generation || (hdr != DXGI_FORMAT_R11G11B10_FLOAT && hdr != DXGI_FORMAT_R16G16B16A16_FLOAT)) return false;
    const uint32_t formats[] = {0, hdr, hdr, DXGI_FORMAT_D32_FLOAT, DXGI_FORMAT_R16G16_FLOAT,
        DXGI_FORMAT_R16G16B16A16_FLOAT, DXGI_FORMAT_R16G16B16A16_FLOAT, DXGI_FORMAT_R16G16B16A16_FLOAT,
        DXGI_FORMAT_R32_FLOAT, hdr, DXGI_FORMAT_R16_FLOAT, hdr};
    for (unsigned i = 1; i <= fallback; ++i) {
        if (i > tagCount && i != fallback) {
            if (slots[i].semantic || slots[i].nativeResource) return false;
            continue;
        }
        const auto& r = slots[i];
        const bool full = i == output || i == fallback;
        const auto state = states == ResourceSlotStates::NotDeclared ? 0 :
            i == output ? D3D12_RESOURCE_STATE_UNORDERED_ACCESS :
            i == fallback ? D3D12_RESOURCE_STATE_COPY_SOURCE :
            i == GLX_RR_SEMANTIC_INPUT_COLOR && states == ResourceSlotStates::EditorSdkExecution ?
                D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE :
                D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
        if (r.semantic != i || !r.nativeResource || r.resourceGeneration != generation || r.dxgiFormat != formats[i] ||
            r.width != (full ? v.outputWidth : v.inputWidth) || r.height != (full ? v.outputHeight : v.inputHeight) ||
            r.optional || r.lifecycle != GLX_RR_LIFETIME_VALID_UNTIL_PRESENT || r.resourceState != state) return false;
        for (unsigned j = 1; j < i; ++j) if (r.nativeResource == slots[j].nativeResource) return false;
    }
    return true;
}

Status snapshot(const Viewport& projected, const GlxRRFrameDesc& f, bool sss, uint64_t generation, Frame& out,
    ResourceSlotStates states = ResourceSlotStates::Execution)
{
    const auto& v = projected.desc;
    if (!projected.handle) return badFrame;
    Frame a{};
    a.handle = projected.handle;
    if (f.structSize != sizeof(f) || !f.viewportId || f.viewportId != v.viewportId || !f.frameIndex ||
        !v.inputWidth || !v.inputHeight || v.inputWidth > v.outputWidth || v.inputHeight > v.outputHeight ||
        v.normalRoughnessMode != 1 || f.exposureScale != 1 || !options(v, a.perFrame, f.preExposure, f.exposureScale) ||
        !constants(f.constants, a.constants)) return badFrame;
    a.viewport = f.viewportId; a.index = f.frameIndex; a.tagCount = sss ? 10 : 9;
    if (!generation || !f.resources || f.resourceCount != a.tagCount - 1 ||
        f.rrOutput.semantic != output || f.fallbackColor.semantic != fallback) return badResource;
    a.slots[output] = f.rrOutput; a.slots[fallback] = f.fallbackColor;
    for (unsigned i = 0; i < f.resourceCount; ++i) {
        const auto& r = f.resources[i];
        if (!r.semantic || r.semantic > a.tagCount || a.slots[r.semantic].semantic) return badResource;
        a.slots[r.semantic] = r;
    }
    if (!validResourceSlots(v, a.tagCount, generation, a.slots, states)) return badResource;
    out = a;
    return ok;
}

bool sameUnityStorageFamily(DXGI_FORMAT actual, uint32_t declared)
{
    switch (declared) {
    case DXGI_FORMAT_R16G16B16A16_FLOAT: return actual == DXGI_FORMAT_R16G16B16A16_TYPELESS;
    case DXGI_FORMAT_D32_FLOAT:
    case DXGI_FORMAT_R32_FLOAT: return actual == DXGI_FORMAT_R32_TYPELESS;
    case DXGI_FORMAT_R16G16_FLOAT: return actual == DXGI_FORMAT_R16G16_TYPELESS;
    case DXGI_FORMAT_R16_FLOAT: return actual == DXGI_FORMAT_R16_TYPELESS;
    default: return false;
    }
}

[[maybe_unused]] bool matchesSyntheticTexture(ID3D12Resource& retained, const GlxRRResourceDesc& declared,
    bool allowTypelessOutput = false, bool unityStorageDiagnostic = false)
{
    // The retained resource is authoritative; never dereference the submitted pointer.
    if (declared.nativeResource != reinterpret_cast<uintptr_t>(&retained)) return false;
    const auto actual = retained.GetDesc();
    const bool formatMatches = actual.Format == declared.dxgiFormat || (allowTypelessOutput && declared.semantic == output &&
        actual.Format == DXGI_FORMAT_R16G16B16A16_TYPELESS && declared.dxgiFormat == DXGI_FORMAT_R16G16B16A16_FLOAT) ||
        (unityStorageDiagnostic && sameUnityStorageFamily(actual.Format, declared.dxgiFormat));
    return actual.Dimension == D3D12_RESOURCE_DIMENSION_TEXTURE2D && formatMatches &&
        actual.Width == declared.width && actual.Height == declared.height && actual.DepthOrArraySize == 1 &&
        actual.MipLevels == 1 && actual.SampleDesc.Count == 1 && actual.SampleDesc.Quality == 0 &&
        (declared.semantic != output || (actual.Flags & D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS)) &&
        (declared.semantic == fallback || !(actual.Flags & D3D12_RESOURCE_FLAG_DENY_SHADER_RESOURCE));
}

// Synchronous offline seam only. The DLL has no command sink, device path or ticket producer.
struct Result {
    GlxRRResult code;
    GlxRRExecutionOutcome outcome;
};

enum class Binding { Pipeline, RootSignature, DescriptorHeaps, Viewport, Scissor, UnityGlobals };

template<class Sink>
bool restore(Sink& cmd)
{
    bool restored = cmd.clearTemporaryState();
    for (auto binding : {Binding::Pipeline, Binding::RootSignature, Binding::DescriptorHeaps,
                         Binding::Viewport, Binding::Scissor, Binding::UnityGlobals})
        restored &= cmd.rebind(binding); // Attempt all bindings even after a failure.
    return restored;
}

// Input is the ALLOCATE command prepared by N2. No publication to session.active.
template<class Sink>
GlxRRResult allocate(const ViewportCommand& c, Viewport& active, Sink& cmd)
{
    const auto id = c.viewport.desc.viewportId;
    if (c.event != GLX_RR_EVENT_VIEWPORT_ALLOCATE || !c.viewport.handle || !id || c.viewport.allocated ||
        c.viewport.requiresRelease || active.allocated || active.requiresRelease ||
        active.handle != c.viewport.handle || active.desc.viewportId != id)
        return GLX_RR_E_INVALID_ARG;
    const bool success = cmd.setOptions(id, c.initial) && cmd.allocate(sl::kFeatureDLSS_RR, id);
    if (!restore(cmd)) {
        active.requiresRelease = success;
        return GLX_RR_E_DEVICE;
    }
    active.allocated = success;
    return success ? GLX_RR_OK : GLX_RR_E_STREAMLINE;
}

template<class Sink>
Result execute(const Frame& f, Viewport& active, Sink& cmd)
{
    sl::Resource resources[fallback - 1]{};
    sl::ResourceTag tags[fallback - 1]{};
    const bool ownsViewport = active.allocated && active.handle && active.handle == f.handle &&
        active.desc.viewportId == f.viewport;
    auto run = [&]() -> GlxRRResult {
        if (!ownsViewport) return GLX_RR_E_DEVICE;
        if ((f.tagCount != 9 && f.tagCount != 10) || !cmd.matches(f.slots[fallback])) return GLX_RR_E_INVALID_ARG;
        for (unsigned i = 0; i < f.tagCount; ++i) {
            const auto& r = f.slots[i + 1];
            if (!cmd.matches(r)) return GLX_RR_E_INVALID_ARG;
            auto& resource = resources[i];
            resource.native = reinterpret_cast<void*>(r.nativeResource);
            resource.state = r.resourceState;
            resource.width = r.width; resource.height = r.height; resource.nativeFormat = r.dxgiFormat;
            tags[i] = sl::ResourceTag(&resource, types[i + 1], sl::ResourceLifecycle::eValidUntilPresent);
        }
        const auto token = cmd.token(f.index);
        if (!token || !cmd.setConstants(f.viewport, token, f.constants) || !cmd.setOptions(f.viewport, f.perFrame) ||
            !cmd.tag(f.viewport, token, tags, f.tagCount) || !cmd.evaluate(sl::kFeatureDLSS_RR, f.viewport, token))
            return GLX_RR_E_STREAMLINE;
        return GLX_RR_OK;
    };
    const auto status = run();
    constexpr Result unsafe{GLX_RR_E_DEVICE, GLX_RR_OUTCOME_NOT_SUBMITTED};
    if (!restore(cmd)) {
        if (ownsViewport) {
            active.allocated = false;
            active.requiresRelease = true;
        }
        return unsafe;
    }
    if (status == GLX_RR_OK) return {status, GLX_RR_OUTCOME_SUCCESS};
    const auto& dst = f.slots[output];
    const auto& src = f.slots[fallback];
    if (!cmd.matches(src) || !cmd.matches(dst) ||
        !cmd.transition(dst, dst.resourceState, D3D12_RESOURCE_STATE_COPY_DEST)) return unsafe;
    const bool copied = cmd.copy(src, dst);
    if (!cmd.transition(dst, D3D12_RESOURCE_STATE_COPY_DEST, dst.resourceState) || !copied) return unsafe;
    return {status, GLX_RR_OUTCOME_SPATIAL_FALLBACK};
}
} // namespace n3

namespace n4 {
using Microsoft::WRL::ComPtr;

enum class RegistrationStorage { Typed, UnityLifetimeDiagnostic, UnityAllocationOnly, UnityRegistrationOnly, UnityExecution, UnitySdkExecution };

n3::ResourceSlotStates resourceSlotStates(RegistrationStorage storage)
{
    if (storage == RegistrationStorage::UnitySdkExecution) return n3::ResourceSlotStates::EditorSdkExecution;
    if (storage == RegistrationStorage::UnityRegistrationOnly) return n3::ResourceSlotStates::NotDeclared;
    return n3::ResourceSlotStates::Execution;
}

bool usesUnityBacking(RegistrationStorage storage)
{
    return storage == RegistrationStorage::UnityAllocationOnly || storage == RegistrationStorage::UnityRegistrationOnly ||
        storage == RegistrationStorage::UnityExecution || storage == RegistrationStorage::UnitySdkExecution;
}

struct TextureSet {
    uint64_t generation{};
    bool sss{};
    std::array<ComPtr<ID3D12Resource>, n3::fallback + 1> slots;
};

using TextureSlots = std::bitset<n3::fallback + 1>;
TextureSlots ownedTextureSlots(const TextureSet& textures) noexcept
{
    TextureSlots owned;
    for (unsigned i = 1; i <= n3::fallback; ++i) owned[i] = bool(textures.slots[i]);
    return owned;
}

struct EvaluationIdentity {
    uint64_t generation{};
    uint32_t viewport{}, handle{}, frame{};

    bool operator==(const EvaluationIdentity& other) const noexcept
    {
        return generation == other.generation && viewport == other.viewport && handle == other.handle && frame == other.frame;
    }
};

struct FrameWork {
    n3::Frame frame;
    TextureSet textures;
    EvaluationIdentity identity() const { return {textures.generation, frame.viewport, frame.handle, frame.index}; }
};

struct EvaluationReceipt {
    EvaluationIdentity identity;
    uint64_t target{}, completed{};
    n3::Result result{};
    std::optional<int32_t> sdkResult;
};

bool matchesUnityBackingTexture(ID3D12Resource& texture, const GlxRRResourceDesc& desc)
{
    const auto actual = texture.GetDesc();
    const bool depth = desc.semantic == GLX_RR_SEMANTIC_DEPTH;
    return n3::matchesSyntheticTexture(texture, desc, false, true) &&
        depth == ((actual.Flags & D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL) != 0) &&
        (!depth || actual.Format == DXGI_FORMAT_R32_TYPELESS);
}

[[maybe_unused]] Status captureFrame(const Viewport& projected, const GlxRRFrameDesc& submitted,
    const TextureSet& registered, FrameWork& captured, bool allowTypelessOutput = false,
    RegistrationStorage storage = RegistrationStorage::Typed)
{
    n3::Frame frame{};
    auto status = n3::snapshot(projected, submitted, registered.sss, registered.generation, frame, resourceSlotStates(storage));
    if (status.code != GLX_RR_OK) return status;
    for (unsigned i = 1; i <= n3::fallback; ++i) {
        const auto& owned = registered.slots[i];
        const auto& declared = frame.slots[i];
        if (static_cast<bool>(owned) != (declared.nativeResource != 0)) return n3::badResource;
        if (owned && !(usesUnityBacking(storage) ? matchesUnityBackingTexture(*owned.Get(), declared) :
            n3::matchesSyntheticTexture(*owned.Get(), declared, allowTypelessOutput))) return n3::badResource;
    }
    captured = {frame, registered};
    return ok;
}

struct BootstrapWork {
    ViewportCommand allocate;
    FrameWork firstFrame;
};

struct BootstrapIds { int32_t allocate{}, evaluate{}, create{}; };

using Work = std::variant<ViewportCommand, FrameWork, BootstrapWork>;

struct FencePoint {
    ComPtr<ID3D12Fence> fence;
    uint64_t value{};

    bool valid() const { return fence ? value != 0 && value != UINT64_MAX : value == 0; }
    GlxRRResult poll() const
    {
        const auto completed = fence->GetCompletedValue();
        if (completed == UINT64_MAX) return GLX_RR_E_DEVICE;
        return completed >= value ? GLX_RR_OK : GLX_RR_E_PENDING;
    }
};

class EditorRunBudget {
public:
    enum class Stage { DryRun, R5b, B2, BeforeEvaluate, User = 4 };

    EditorRunBudget() = default;
    EditorRunBudget(const EditorRunBudget&) = delete;
    EditorRunBudget& operator=(const EditorRunBudget&) = delete;

    bool begin(Stage stage) noexcept
    {
        if (started) return false;
        switch (stage) {
        case Stage::DryRun: frameLimit = 96; evaluateLimit = 0; break;
        case Stage::R5b: frameLimit = 128; evaluateLimit = 16; break;
        case Stage::B2: frameLimit = 2100; evaluateLimit = 700; break;
        case Stage::BeforeEvaluate: frameLimit = 128; evaluateLimit = 0; beforeEvaluate = true; break;
        case Stage::User: userStage = true; break;
        default: return false;
        }
        started = accepting = true;
        return true;
    }

    bool admitFrame(uint32_t ordinal, uint32_t unityFrame, uint32_t rrViewport) noexcept
    {
        if (!accepting || ordinal != frames + 1) return false;
        if (rrViewport && !unityFrame) return false;
        if (userStage) {
            if (!rrViewport || unityFrame <= lastUserAdmittedUnityFrame) return false;
            auto& slot = userAdmissions[(ordinal - 1) % userAdmissions.size()];
            if (slot.ordinal && !slot.consumed && slot.unityFrame >= unityFrame) return false;
            slot = {ordinal, unityFrame, rrViewport, false};
            lastUserAdmittedUnityFrame = unityFrame;
            ++frames;
            return true;
        }
        if (frames == frameLimit) { stop(); return false; }
        if (frames) {
            const auto& previous = admitted[frames - 1];
            if (unityFrame < previous.unityFrame || (unityFrame == previous.unityFrame && (rrViewport || previous.rrViewport)))
                return false;
        }
        admitted[frames++] = {unityFrame, rrViewport};
        return true;
    }

    bool permitsFrame(uint32_t ordinal, uint32_t unityFrame, uint32_t rrViewport) noexcept
    {
        if (!accepting || !ordinal || ordinal > frames || !unityFrame || !rrViewport) return false;
        if (userStage) {
            const auto* slot = findUserAdmission(ordinal);
            return slot && slot->unityFrame == unityFrame && slot->rrViewport == rrViewport;
        }
        const auto& entry = admitted[ordinal - 1];
        if (entry.consumed || entry.unityFrame != unityFrame || entry.rrViewport != rrViewport) return false;
        if (!beforeEvaluate && calls == evaluateLimit) { stop(); return false; }
        return true;
    }

    bool permitsEvaluate(uint32_t ordinal, int32_t ticket, const EvaluationIdentity& identity) noexcept
    {
        return !beforeEvaluate && ticket > lastEvaluateTicket && identity.generation && identity.handle &&
            permitsFrame(ordinal, identity.frame, identity.viewport);
    }

    bool beforeEvaluateOnly() const noexcept { return beforeEvaluate; }
    bool userOptIn() const noexcept { return userStage; }

    template<class Call>
    std::optional<sl::Result> evaluate(uint32_t ordinal, int32_t ticket, const EvaluationIdentity& identity, Call&& invoke)
    {
        if (!permitsEvaluate(ordinal, ticket, identity)) return {};
        if (userStage) {
            if (auto* slot = findUserAdmission(ordinal)) slot->consumed = true;
        } else admitted[ordinal - 1].consumed = true;
        lastEvaluateTicket = ticket;
        ++calls;
        return invoke();
    }

    void stop() noexcept { accepting = false; }
    void reset() noexcept
    {
        admitted.fill({});
        userAdmissions.fill({});
        lastUserAdmittedUnityFrame = 0;
        frames = calls = frameLimit = evaluateLimit = lastEvaluateTicket = 0;
        started = accepting = beforeEvaluate = userStage = false;
    }
    uint32_t renderedFrames() const noexcept { return frames; }
    uint32_t evaluateCalls() const noexcept { return calls; }

private:
    struct Admission { uint32_t unityFrame{}, rrViewport{}; bool consumed{}; };
    struct UserAdmission { uint32_t ordinal{}, unityFrame{}, rrViewport{}; bool consumed{}; };
    UserAdmission* findUserAdmission(uint32_t ordinal) noexcept
    {
        auto& slot = userAdmissions[(ordinal - 1) % userAdmissions.size()];
        return slot.ordinal == ordinal && !slot.consumed ? &slot : nullptr;
    }
    std::array<Admission, 2100> admitted{};
    std::array<UserAdmission, 4> userAdmissions{};
    uint32_t lastUserAdmittedUnityFrame{};
    uint32_t frames{}, calls{}, frameLimit{}, evaluateLimit{};
    int32_t lastEvaluateTicket{};
    bool started{}, accepting{}, beforeEvaluate{}, userStage{};
};

struct EditorEvaluationApi {
    PFun_slGetNewFrameToken* token{};
    PFun_slSetConstants* constants{};
    PFun_slDLSSDSetOptions* options{};
    PFun_slSetTagForFrame* tag{};
    PFun_slEvaluateFeature* evaluate{};

    explicit operator bool() const { return token && constants && options && tag && evaluate; }
};

Status clearEditorFrameTags(PFun_slSetTagForFrame& setTags, const sl::FrameToken& token, uint32_t frame,
    const sl::ViewportHandle& viewport, sl::ResourceTag* tags, uint32_t count)
{
    if (uint32_t(token) != frame) return {GLX_RR_E_STREAMLINE, "Editor tag cleanup lost its original SDK frame token"};
    for (uint32_t i = 0; i < count; ++i)
        tags[i] = sl::ResourceTag(nullptr, tags[i].type, sl::ResourceLifecycle::eValidUntilPresent);
    const auto result = setTags(token, viewport, tags, count, nullptr);
    if (result != sl::Result::eOk) return {GLX_RR_E_STREAMLINE, "Editor SDK tag cleanup failed", static_cast<int>(result)};
    return ok;
}

struct EditorEvaluationResult {
    Status status;
    GlxRRExecutionOutcome outcome;
    std::optional<int32_t> sdkResult;
};

template<class States, class Fallback>
EditorEvaluationResult recordEditorEvaluation(const FrameWork& work, sl::CommandBuffer* commands, bool allocated,
    const EditorEvaluationApi& api, EditorRunBudget* budget, uint32_t ordinal, int32_t ticket,
    States&& tagStates, Fallback&& fallback)
{
    const auto identity = work.identity();
    const auto& frame = work.frame;
    std::optional<int32_t> sdkResult;
    Status status{GLX_RR_E_UNAVAILABLE, "Editor evaluate not admitted"};
    if (allocated && commands && api && budget && budget->permitsEvaluate(ordinal, ticket, identity)) {
        const sl::ViewportHandle viewport(identity.handle);
        sl::FrameToken* token{};
        auto prepared = api.token(token, &identity.frame);
        if (prepared == sl::Result::eOk && (!token || uint32_t(*token) != identity.frame))
            status = {GLX_RR_E_STREAMLINE, "Editor evaluate token does not match the frame"};
        else if (prepared == sl::Result::eOk &&
            (prepared = api.constants(frame.constants, *token, viewport)) == sl::Result::eOk &&
            (prepared = api.options(viewport, frame.perFrame)) == sl::Result::eOk) {
            status = tagStates(true);
            if (status.code != GLX_RR_OK) return {status, GLX_RR_OUTCOME_NOT_SUBMITTED, sdkResult};
            sl::Resource resources[n3::fallback - 1]{};
            sl::ResourceTag tags[n3::fallback - 1]{};
            for (unsigned i = 1; i <= frame.tagCount; ++i) {
                auto& resource = resources[i - 1];
                auto* texture = work.textures.slots[i].Get();
                resource.native = texture;
                resource.state = frame.slots[i].resourceState;
                resource.nativeFormat = texture->GetDesc().Format;
                resource.width = frame.slots[i].width;
                resource.height = frame.slots[i].height;
                tags[i - 1] = sl::ResourceTag(&resource, n3::types[i], sl::ResourceLifecycle::eValidUntilPresent);
            }
            prepared = api.tag(*token, viewport, tags, frame.tagCount, commands);
            if (prepared == sl::Result::eOk) {
                const sl::BaseStructure* inputs[]{&viewport};
                const auto result = budget->evaluate(ordinal, ticket, identity, [&] {
                    return api.evaluate(feature, *token, inputs, _countof(inputs), commands);
                });
                if (result) {
                    sdkResult = static_cast<int32_t>(*result);
                    status = classify(*result);
                } else status = {GLX_RR_E_UNAVAILABLE, "Editor evaluate budget closed before invocation"};
            } else status = classify(prepared);
            // RR is the sole feature and has no later tag consumer; Unity still owns the textures through the real fence.
            const auto cleared = clearEditorFrameTags(*api.tag, *token, identity.frame, viewport, tags, frame.tagCount);
            const auto restored = tagStates(false);
            if (restored.code != GLX_RR_OK) return {restored, GLX_RR_OUTCOME_NOT_SUBMITTED, sdkResult};
            if (cleared.code != GLX_RR_OK) return {cleared, GLX_RR_OUTCOME_NOT_SUBMITTED, sdkResult};
            if (status.code == GLX_RR_OK) return {status, GLX_RR_OUTCOME_SUCCESS, sdkResult};
        } else status = classify(prepared);
    }
    const auto copied = fallback();
    if (copied.code != GLX_RR_OK) return {copied, GLX_RR_OUTCOME_NOT_SUBMITTED, sdkResult};
    return {status, GLX_RR_OUTCOME_SPATIAL_FALLBACK, sdkResult};
}

// The caller serializes ring operations. A claimed payload remains pinned until its one finish call.
class SubmissionRing {
public:
    static constexpr unsigned capacity = 16, resultCapacity = 32;
    SubmissionRing() = default;
    explicit SubmissionRing(int32_t& ticketHighWater) : lastIssued(ticketHighWater), reservedReleaseTickets(1) {}
    SubmissionRing(const SubmissionRing&) = delete;
    SubmissionRing& operator=(const SubmissionRing&) = delete;

    GlxRRResult enqueue(uint64_t frameEpoch, const Work& work, int32_t& outId)
    {
        outId = 0;
        const auto* command = std::get_if<ViewportCommand>(&work);
        if (frameEpoch <= closedThrough || std::holds_alternative<BootstrapWork>(work) ||
            (command && command->event != GLX_RR_EVENT_VIEWPORT_CREATE))
            return GLX_RR_E_INVALID_ARG;
        if (!accepting || lastIssued >= INT32_MAX - reservedReleaseTickets) return GLX_RR_E_UNAVAILABLE;
        for (auto& slot : slots) {
            if (slot.ticket) continue;
            outId = ++lastIssued;
            slot.ticket.emplace(Ticket{outId, frameEpoch, work});
            return GLX_RR_OK;
        }
        return GLX_RR_E_UNAVAILABLE;
    }

    GlxRRResult enqueueBootstrap(uint64_t frameEpoch, const ViewportCommand& allocate, const FrameWork& first,
        BootstrapIds& ids, const ViewportCommand* create = nullptr, bool allocationOnly = false)
    {
        ids = {};
        const auto& v = allocate.viewport;
        const auto& f = first.frame;
        const auto& input = f.slots[GLX_RR_SEMANTIC_INPUT_COLOR];
        const auto& output = f.slots[n3::output];
        if (frameEpoch <= closedThrough || allocate.event != GLX_RR_EVENT_VIEWPORT_ALLOCATE ||
            !v.handle || v.allocated || v.requiresRelease || !v.desc.viewportId ||
            v.handle != f.handle || v.desc.viewportId != f.viewport || !f.index || !first.textures.generation ||
            f.constants.reset != sl::Boolean::eTrue ||
            input.resourceGeneration != first.textures.generation || output.resourceGeneration != first.textures.generation ||
            input.width != v.desc.inputWidth || input.height != v.desc.inputHeight ||
            output.width != v.desc.outputWidth || output.height != v.desc.outputHeight)
            return GLX_RR_E_INVALID_ARG;
        if (create && (create->event != GLX_RR_EVENT_VIEWPORT_CREATE || create->viewport.handle != v.handle ||
            create->viewport.desc.viewportId != v.desc.viewportId)) return GLX_RR_E_INVALID_ARG;
        if (allocationOnly && !create) return GLX_RR_E_INVALID_ARG;
        const int count = (create ? 2 : 1) + (allocationOnly ? 0 : 1);
        if (!accepting || lastIssued > INT32_MAX - count - reservedReleaseTickets) return GLX_RR_E_UNAVAILABLE;
        std::array<Slot*, 3> free{};
        int found = 0;
        for (auto& slot : slots) {
            if (slot.ticket) continue;
            free[found++] = &slot;
            if (found != count) continue;
            int index = 0;
            if (create) {
                ids.create = ++lastIssued;
                free[index++]->ticket.emplace(Ticket{ids.create, frameEpoch, *create});
            }
            ids.allocate = ++lastIssued;
            free[index++]->ticket.emplace(Ticket{ids.allocate, frameEpoch, BootstrapWork{allocate, first}, ids.create});
            if (!allocationOnly) {
                ids.evaluate = ++lastIssued;
                free[index]->ticket.emplace(Ticket{ids.evaluate, frameEpoch, first, ids.allocate});
            }
            return GLX_RR_OK;
        }
        return GLX_RR_E_UNAVAILABLE;
    }

    // Commit before handing the command stream to Unity; cancellation must no longer race the callback.
    bool commitEmissionBatch(const int32_t* ids, unsigned count)
    {
        if (!accepting || !count || count > capacity) return false;
        std::array<Slot*, capacity> batch{};
        for (unsigned i = 0; i < count; ++i) {
            auto* slot = find(ids[i]);
            if (!slot || slot->state != State::Reserved ||
                (i && (slot->ticket->frameEpoch != batch[0]->ticket->frameEpoch || ids[i] <= ids[i - 1]))) return false;
            if (slot->ticket->blockedBy && (!i || slot->ticket->blockedBy != ids[i - 1])) return false;
            for (const auto& dependent : slots) {
                if (dependent.ticket && dependent.ticket->blockedBy == ids[i] &&
                    (i + 1 == count || dependent.ticket->id != ids[i + 1])) return false;
            }
            batch[i] = slot;
        }
        for (unsigned i = 0; i < count; ++i) {
            batch[i]->state = State::Emitted;
            batch[i]->batch = ids[0];
            batch[i]->batchSize = count;
        }
        return true;
    }

    // The private command buffer owner must prove the Unity handoff was never entered.
    bool cancelProvenUnhandedBatch(const int32_t* ids, unsigned count)
    {
        if (!count || count > capacity) return false;
        std::array<Slot*, capacity> batch{};
        for (unsigned i = 0; i < count; ++i) {
            auto* slot = find(ids[i]);
            if (!slot || slot->state != State::Emitted || slot->batch != ids[0] || slot->batchSize != count ||
                (i && ids[i] <= ids[i - 1])) return false;
            batch[i] = slot;
        }
        for (unsigned i = 0; i < count; ++i) {
            publish(ids[i], {GLX_RR_E_UNAVAILABLE, GLX_RR_OUTCOME_QUEUE_FAILED});
            *batch[i] = {};
        }
        return true;
    }

    bool commitEmission(int32_t id, int32_t paired = 0)
    {
        const int32_t ids[]{id, paired};
        return commitEmissionBatch(ids, paired ? 2 : 1);
    }

    const Work* claimInOrder(GlxRRRenderEventId event, int32_t id)
    {
        for (const auto& slot : slots)
            if (slot.ticket && slot.ticket->id < id && slot.state != State::Retired) return nullptr;
        return claim(event, id);
    }

    const Work* claim(GlxRRRenderEventId event, int32_t id)
    {
        if (deviceLost) return nullptr;
        auto* slot = find(id);
        if (!slot || slot->state != State::Emitted || slot->ticket->blockedBy || eventOf(slot->ticket->work) != event)
            return nullptr;
        slot->state = State::Recording;
        return &slot->ticket->work;
    }

    bool finish(int32_t id, n3::Result result, FencePoint recorded = {}, std::optional<int32_t> sdkResult = {})
    {
        auto* slot = find(id);
        if (!slot || slot->state != State::Recording || !recorded.valid() || result.code == GLX_RR_E_PENDING ||
            result.outcome == GLX_RR_OUTCOME_QUEUED) return false;
        const auto event = eventOf(slot->ticket->work);
        const bool release = id == releaseId;
        const auto* evaluation = std::get_if<FrameWork>(&slot->ticket->work);
        if (sdkResult && (!evaluation || !recorded.fence)) return false;
        if (!recorded.fence && (release || event == GLX_RR_EVENT_VIEWPORT_ALLOCATE || event == GLX_RR_EVENT_EVALUATE) &&
            (result.outcome == GLX_RR_OUTCOME_SUCCESS || result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK)) return false;
        if (release) releaseResult = result;
        publish(id, result, evaluation && recorded.fence ?
            EvaluationReceipt{evaluation->identity(), recorded.value, 0, result, sdkResult} : EvaluationReceipt{});
        if (event == GLX_RR_EVENT_VIEWPORT_CREATE || event == GLX_RR_EVENT_VIEWPORT_ALLOCATE) {
            for (auto& next : slots)
                if (next.ticket && next.ticket->blockedBy == id) next.ticket->blockedBy = 0;
        }
        if (!recorded.fence) *slot = {};
        else {
            slot->state = State::Retired;
            slot->recorded = std::move(recorded);
            slot->result = result;
        }
        return true;
    }

    GlxRRResult query(int32_t id, GlxRRExecutionOutcome& outcome, int32_t& failure) const
    {
        outcome = GLX_RR_OUTCOME_NOT_SUBMITTED;
        if (id <= 0) return GLX_RR_E_INVALID_ARG;
        for (const auto& slot : slots) {
            if (!slot.ticket || slot.ticket->id != id) continue;
            if (deviceLost) {
                failure = GLX_RR_E_DEVICE;
                return GLX_RR_E_DEVICE;
            }
            if (slot.state != State::Retired) {
                outcome = GLX_RR_OUTCOME_QUEUED;
                return GLX_RR_E_PENDING;
            }
            outcome = slot.result.outcome;
            failure = slot.result.code;
            return GLX_RR_OK;
        }
        for (const auto& result : results) {
            if (result.id != id) continue;
            outcome = result.value.outcome;
            failure = result.value.code;
            return GLX_RR_OK;
        }
        return GLX_RR_E_INVALID_ARG;
    }

    GlxRRResult evaluationReceipt(int32_t id, const EvaluationIdentity& identity, uint64_t completed, EvaluationReceipt& receipt)
    {
        receipt = {};
        if (deviceLost || completed == UINT64_MAX) return GLX_RR_E_DEVICE;
        if (id <= 0) return GLX_RR_E_INVALID_ARG;
        for (const auto& result : results) {
            if (result.id != id) continue;
            const auto& evaluation = result.evaluation;
            if (!evaluation.target || !(evaluation.identity == identity)) return GLX_RR_E_INVALID_ARG;
            if (completed < evaluation.target) return GLX_RR_E_PENDING;
            receipt = evaluation;
            receipt.completed = completed;
            return GLX_RR_OK;
        }
        const auto* slot = find(id);
        const auto* pending = slot && slot->state != State::Retired ? std::get_if<FrameWork>(&slot->ticket->work) : nullptr;
        return pending && pending->identity() == identity ? GLX_RR_E_PENDING : GLX_RR_E_INVALID_ARG;
    }

    // The cutoff must be confirmed by the host; committed render events may still be waiting in Unity.
    void discardUnemittedThrough(uint64_t confirmedFrameEpoch)
    {
        if (confirmedFrameEpoch > closedThrough) closedThrough = confirmedFrameEpoch;
        for (auto& slot : slots) {
            if (!slot.ticket || slot.state != State::Reserved || slot.ticket->frameEpoch > confirmedFrameEpoch) continue;
            publish(slot.ticket->id, {GLX_RR_E_UNAVAILABLE, GLX_RR_OUTCOME_QUEUE_FAILED});
            slot = {};
        }
    }

    GlxRRResult reclaim()
    {
        if (deviceLost) return GLX_RR_E_DEVICE;
        for (auto& slot : slots) {
            if (slot.state != State::Retired) continue;
            const auto result = slot.recorded.poll();
            if (result == GLX_RR_E_DEVICE) {
                markDeviceLost();
                return result;
            }
            if (result == GLX_RR_OK) slot = {};
        }
        return GLX_RR_OK;
    }

    void stop() { accepting = false; }

    bool beginRetirement(uint64_t generation, const Viewport& owner)
    {
        if (deviceLost || retiringGeneration || generation <= retiredGeneration || !owner.handle || !owner.desc.viewportId)
            return false;
        stop();
        retiringGeneration = generation;
        retiringHandle = owner.handle;
        retiringViewport = owner.desc.viewportId;
        return true;
    }

    GlxRRResult commitRelease(const ViewportCommand& command, int32_t& id)
    {
        id = 0;
        if (deviceLost) return GLX_RR_E_DEVICE;
        if (!retiringGeneration || releaseId || command.event != GLX_RR_EVENT_VIEWPORT_RELEASE ||
            command.viewport.handle != retiringHandle || command.viewport.desc.viewportId != retiringViewport)
            return GLX_RR_E_INVALID_ARG;
        if (!drained()) return GLX_RR_E_PENDING;
        if (lastIssued == INT32_MAX) return GLX_RR_E_UNAVAILABLE;
        auto& slot = slots.front();
        id = releaseId = ++lastIssued;
        slot.ticket.emplace(Ticket{id, 0, command});
        slot.state = State::Emitted;
        return GLX_RR_OK;
    }

    GlxRRResult releaseReceipt(uint64_t generation, int32_t id) const
    {
        if (deviceLost) return GLX_RR_E_DEVICE;
        if (!retiringGeneration || generation != retiringGeneration || !releaseId || id != releaseId)
            return GLX_RR_E_INVALID_ARG;
        if (!drained()) return GLX_RR_E_PENDING;
        return releaseResult.code != GLX_RR_OK ? releaseResult.code :
            releaseResult.outcome == GLX_RR_OUTCOME_SUCCESS ? GLX_RR_OK : GLX_RR_E_INTERNAL;
    }

    bool acknowledgeHostRetirement(uint64_t generation, int32_t id)
    {
        if (releaseReceipt(generation, id) != GLX_RR_OK) return false;
        retiredGeneration = retiringGeneration;
        retiringGeneration = 0;
        retiringHandle = retiringViewport = 0;
        releaseId = 0;
        releaseResult = {};
        return true;
    }

    bool canShutdown() const { return !accepting && !deviceLost && !retiringGeneration && drained(); }

    int32_t reserveShutdownId()
    {
        return canShutdown() && lastIssued < INT32_MAX ? ++lastIssued : 0;
    }

    void markDeviceLost()
    {
        // An invalidated queue cannot prove completion of its committed tickets.
        deviceLost = true;
        stop();
    }

    TextureSlots retainedTextureSlots() const noexcept
    {
        TextureSlots retained;
        for (const auto& slot : slots) {
            if (!slot.ticket) continue;
            const auto& work = slot.ticket->work;
            if (const auto* frame = std::get_if<FrameWork>(&work)) retained |= ownedTextureSlots(frame->textures);
            else if (const auto* bootstrap = std::get_if<BootstrapWork>(&work))
                retained |= ownedTextureSlots(bootstrap->firstFrame.textures);
        }
        return retained;
    }

    bool drained() const
    {
        for (const auto& slot : slots)
            if (slot.ticket) return false;
        return true;
    }

    bool resume()
    {
        if (deviceLost || retiringGeneration || !drained()) return false;
        accepting = true;
        return true;
    }

private:
    enum class State { Reserved, Emitted, Recording, Retired };
    struct Ticket { int32_t id; uint64_t frameEpoch; Work work; int32_t blockedBy{}; };
    struct Slot {
        std::optional<Ticket> ticket;
        State state{};
        FencePoint recorded;
        n3::Result result{};
        int32_t batch{};
        unsigned batchSize{};
    };
    struct Completed { int32_t id{}; n3::Result value{}; EvaluationReceipt evaluation{}; };
    std::array<Slot, capacity> slots;
    std::array<Completed, resultCapacity> results;
    uint64_t closedThrough{};
    unsigned nextResult{};
    int32_t localLastIssued{}, releaseId{};
    int32_t& lastIssued = localLastIssued;
    const int32_t reservedReleaseTickets{};
    uint64_t retiringGeneration{}, retiredGeneration{};
    uint32_t retiringHandle{}, retiringViewport{};
    n3::Result releaseResult{};
    bool accepting{true}, deviceLost{};

    static GlxRRRenderEventId eventOf(const Work& work)
    {
        if (const auto* command = std::get_if<ViewportCommand>(&work)) return command->event;
        return std::holds_alternative<BootstrapWork>(work) ? GLX_RR_EVENT_VIEWPORT_ALLOCATE : GLX_RR_EVENT_EVALUATE;
    }

    Slot* find(int32_t id)
    {
        if (id > 0)
            for (auto& slot : slots)
                if (slot.ticket && slot.ticket->id == id) return &slot;
        return nullptr;
    }

    void publish(int32_t id, n3::Result value, EvaluationReceipt evaluation = {})
    {
        results[nextResult] = {id, value, evaluation};
        nextResult = (nextResult + 1) % resultCapacity;
    }
};

class RegisteredTextureGeneration {
public:
    Status install(ID3D12Device& sourceDevice, const Viewport& viewport, uint64_t generation, bool sss,
        const GlxRRResourceDesc (&descs)[n3::fallback + 1], ID3D12Resource* const (&trusted)[n3::fallback + 1],
        RegistrationStorage storage = RegistrationStorage::Typed)
    {
        if (textures.generation || generation <= retiredGeneration)
            return {GLX_RR_E_UNAVAILABLE, "resource generation is still owned or stale"};
        ViewportCommand check{};
        if (!viewport.handle || prepare({}, GLX_RR_EVENT_VIEWPORT_CREATE, 0, &viewport.desc, check).code != GLX_RR_OK ||
            viewport.desc.normalRoughnessMode != 1 ||
            ((usesUnityBacking(storage) && storage != RegistrationStorage::UnityRegistrationOnly) &&
                descs[n3::output].dxgiFormat != DXGI_FORMAT_R16G16B16A16_FLOAT &&
                descs[n3::output].dxgiFormat != DXGI_FORMAT_R11G11B10_FLOAT) ||
            !n3::validResourceSlots(viewport.desc, sss ? 10 : 9, generation, descs, resourceSlotStates(storage)) || trusted[0] || descs[0].nativeResource)
            return n3::badResource;
        ComPtr<IUnknown> deviceIdentity;
        if (FAILED(sourceDevice.GetDeviceRemovedReason()) || FAILED(sourceDevice.QueryInterface(IID_PPV_ARGS(deviceIdentity.GetAddressOf()))))
            return {GLX_RR_E_DEVICE, "registration device unavailable"};
        TextureSet candidate{};
        candidate.generation = generation;
        candidate.sss = sss;
        // Only the lease owner supplies live COM objects. Descriptor addresses are compared, never dereferenced.
        for (unsigned i = 1; i <= n3::fallback; ++i) {
            auto* resource = trusted[i];
            if (bool(resource) != (descs[i].nativeResource != 0)) return n3::badResource;
            if (!resource) continue;
            ComPtr<IUnknown> owner;
            if (FAILED(resource->GetDevice(IID_PPV_ARGS(owner.GetAddressOf()))) || owner.Get() != deviceIdentity.Get())
                return {GLX_RR_E_DEVICE, "resource belongs to a different D3D12 device"};
            if (!(usesUnityBacking(storage) ? matchesUnityBackingTexture(*resource, descs[i]) :
                n3::matchesSyntheticTexture(*resource, descs[i], false, storage == RegistrationStorage::UnityLifetimeDiagnostic)))
                return n3::badResource;
            candidate.slots[i] = resource;
        }
        textures = std::move(candidate);
        device = &sourceDevice;
        active = viewport;
        storageKind = storage;
        return ok;
    }

    Status capture(const GlxRRFrameDesc& desc, FrameWork& frame, bool allocationOnly = false) const
    {
        if (device && FAILED(device->GetDeviceRemovedReason())) return {GLX_RR_E_DEVICE, "generation device removed"};
        const bool unityMode = allocationOnly ? storageKind == RegistrationStorage::UnityAllocationOnly :
            storageKind == RegistrationStorage::UnityExecution || storageKind == RegistrationStorage::UnitySdkExecution;
        if (!textures.generation || stopping || (storageKind != RegistrationStorage::Typed && !unityMode))
            return {GLX_RR_E_UNAVAILABLE, "resource generation not accepting frames"};
        return captureFrame(active, desc, textures, frame, false, storageKind);
    }

    bool beginRetirement(SubmissionRing& ring)
    {
        if (!textures.generation || stopping || !ring.beginRetirement(textures.generation, active)) return false;
        stopping = true;
        return true;
    }

    TextureSlots retainedTextureSlots() const noexcept { return ownedTextureSlots(textures); }

    void releaseUnityBackingReferences()
    {
        // Unity must be the last owner when it destroys the backing textures; generation ownership survives until ack.
        if (storageKind != RegistrationStorage::Typed) textures.slots = {};
    }

    bool acknowledgeRetirement(SubmissionRing& ring, uint64_t generation, int32_t ticket)
    {
        if (!stopping || generation != textures.generation) return false;
        if (FAILED(device->GetDeviceRemovedReason())) ring.markDeviceLost();
        if (!ring.acknowledgeHostRetirement(generation, ticket)) return false;
        clearGeneration();
        return true;
    }

#ifdef GLX_RR_DEV_HOST
    void discardUnpublished() { clearGeneration(); }
#endif

private:
    void clearGeneration()
    {
        retiredGeneration = textures.generation;
        active = {};
        textures = {};
        device.Reset();
        stopping = false;
    }

    TextureSet textures;
    ComPtr<ID3D12Device> device;
    Viewport active;
    uint64_t retiredGeneration{};
    RegistrationStorage storageKind{};
    bool stopping{};
};

using ReleaseFenceEvidence = GlxRRReleaseReceipt;
static_assert(sizeof(GlxRRGenerationKey) == 24 && offsetof(GlxRRGenerationKey, viewportId) == 16);
static_assert(sizeof(GlxRRReleaseReceipt) == 24 && offsetof(GlxRRReleaseReceipt, completed) == 16);

// Callers serialize this host through the Native gate.
class GenerationHost {
public:
    GenerationHost() = default;
    explicit GenerationHost(int32_t& ticketHighWater) : ring(ticketHighWater) {}

    GlxRRResult bind(uint64_t deviceGeneration, ID3D12Device& source, ID3D12Fence& frameFence)
    {
        if (device || !deviceGeneration) return GLX_RR_E_INVALID_ARG;
        ComPtr<IUnknown> identity, owner;
        if (FAILED(source.QueryInterface(IID_PPV_ARGS(identity.GetAddressOf()))) ||
            FAILED(frameFence.GetDevice(IID_PPV_ARGS(owner.GetAddressOf()))) || identity.Get() != owner.Get() ||
            FAILED(source.GetDeviceRemovedReason()) || frameFence.GetCompletedValue() == UINT64_MAX) return GLX_RR_E_DEVICE;
        device = &source;
        fence = &frameFence;
        deviceEpoch = deviceGeneration;
        ring.stop();
        return GLX_RR_OK;
    }

    GlxRRResult registerGeneration(uint64_t deviceGeneration, uint64_t generation, const GlxRRViewportDesc& desc,
        bool sss, const GlxRRResourceDesc (&descs)[n3::fallback + 1], ID3D12Resource* const (&trusted)[n3::fallback + 1],
        RegistrationStorage storage = RegistrationStorage::Typed)
    {
        auto status = poll(deviceGeneration);
        if (status != GLX_RR_OK) return status;
        if (shutdownId || releaseRequired || candidate.handle || lastHandle == UINT32_MAX || !ring.canShutdown()) return GLX_RR_E_UNAVAILABLE;
        Viewport next{lastHandle + 1, desc};
        status = registry.install(*device.Get(), next, generation, sss, descs, trusted, storage).code;
        if (status != GLX_RR_OK) return status;
        candidate = next;
        lastHandle = next.handle;
        resourceGeneration = generation;
        intake = ring.resume();
        return intake ? GLX_RR_OK : GLX_RR_E_INTERNAL;
    }

    GlxRRResult prepareFirst(uint64_t deviceGeneration, uint64_t generation, const GlxRRViewportDesc& desc,
        const GlxRRFrameDesc& submitted, uint32_t& handle, BootstrapIds& ids)
    {
        return prepareBootstrap(deviceGeneration, generation, desc, submitted, handle, ids, false);
    }

    GlxRRResult prepareAllocationOnly(uint64_t deviceGeneration, uint64_t generation, const GlxRRViewportDesc& desc,
        const GlxRRFrameDesc& submitted, uint32_t& handle, BootstrapIds& ids)
    {
        return prepareBootstrap(deviceGeneration, generation, desc, submitted, handle, ids, true);
    }

    GlxRRResult prepareAllocationOnly(const GlxRRGenerationKey& key, const GlxRRFrameDesc& submitted,
        uint32_t& handle, BootstrapIds& ids)
    {
        if (!matchesViewport(key.viewportId)) return GLX_RR_E_INVALID_ARG;
        return prepareAllocationOnly(key.deviceGeneration, key.resourceGeneration, candidate.desc, submitted, handle, ids);
    }

private:
    GlxRRResult prepareBootstrap(uint64_t deviceGeneration, uint64_t generation, const GlxRRViewportDesc& desc,
        const GlxRRFrameDesc& submitted, uint32_t& handle, BootstrapIds& ids, bool allocationOnly)
    {
        handle = 0;
        ids = {};
        const auto status = poll(deviceGeneration);
        if (status != GLX_RR_OK) return status;
        if (!intake || !candidate.handle || published || generation != resourceGeneration ||
            std::memcmp(&desc, &candidate.desc, sizeof(desc))) return GLX_RR_E_INVALID_ARG;
        FrameWork frame{};
        auto checked = registry.capture(submitted, frame, allocationOnly).code;
        if (checked != GLX_RR_OK) return checked;
        ViewportCommand create{}, allocate{};
        checked = prepare({}, GLX_RR_EVENT_VIEWPORT_CREATE, 0, &desc, create).code;
        if (checked != GLX_RR_OK) return checked;
        create.viewport.handle = candidate.handle;
        checked = prepare(create.viewport, GLX_RR_EVENT_VIEWPORT_ALLOCATE, candidate.handle, nullptr, allocate).code;
        if (checked != GLX_RR_OK) return checked;
        if (epoch == UINT64_MAX) return GLX_RR_E_UNAVAILABLE;
        BootstrapIds batch{};
        checked = ring.enqueueBootstrap(epoch + 1, allocate, frame, batch, &create, allocationOnly);
        if (checked != GLX_RR_OK) return checked;
        const int32_t tickets[]{batch.create, batch.allocate, batch.evaluate};
        if (!ring.commitEmissionBatch(tickets, allocationOnly ? 2 : 3)) {
            ring.discardUnemittedThrough(++epoch);
            stopIntake();
            return GLX_RR_E_INTERNAL;
        }
        ++epoch;
        published = handle = candidate.handle;
        lastFrame = submitted.frameIndex;
        firstEvaluation = batch.evaluate;
        ids = batch;
        return GLX_RR_OK;
    }

public:
    GlxRRResult submit(uint64_t deviceGeneration, uint32_t handle, uint64_t generation,
        const GlxRRFrameDesc& submitted, int32_t& id)
    {
        id = 0;
        const auto status = poll(deviceGeneration);
        if (status != GLX_RR_OK) return status;
        if (!matches(handle, generation) || !intake || !firstRecorded || submitted.frameIndex <= lastFrame)
            return GLX_RR_E_INVALID_ARG;
        FrameWork frame{};
        auto checked = registry.capture(submitted, frame).code;
        if (checked != GLX_RR_OK) return checked;
        if (epoch == UINT64_MAX) return GLX_RR_E_UNAVAILABLE;
        int32_t ticket{};
        checked = ring.enqueue(epoch + 1, frame, ticket);
        if (checked != GLX_RR_OK) return checked;
        if (!ring.commitEmission(ticket)) {
            ring.discardUnemittedThrough(++epoch);
            stopIntake();
            return GLX_RR_E_INTERNAL;
        }
        ++epoch;
        lastFrame = submitted.frameIndex;
        id = ticket;
        return GLX_RR_OK;
    }

    bool cancel(uint64_t deviceGeneration, const int32_t* ids, unsigned count)
    {
        if (!ids || poll(deviceGeneration) != GLX_RR_OK || !ring.cancelProvenUnhandedBatch(ids, count)) return false;
        stopIntake();
        return true;
    }

    GlxRRResult cancelGenerationBatch(const GlxRRGenerationKey& key, const int32_t* ids, uint32_t count)
    {
        if (!matchesViewport(key.viewportId) || key.resourceGeneration != resourceGeneration || !published)
            return GLX_RR_E_INVALID_ARG;
        const auto status = poll(key.deviceGeneration);
        if (status != GLX_RR_OK) return status;
        if (!ring.cancelProvenUnhandedBatch(ids, count)) return GLX_RR_E_INVALID_ARG;
        stopIntake();
        return GLX_RR_OK;
    }

    const Work* claim(uint64_t deviceGeneration, GlxRRRenderEventId event, int32_t id)
    {
        if (recording || poll(deviceGeneration) != GLX_RR_OK) return nullptr;
        const auto* work = ring.claimInOrder(event, id);
        if (work) { recording = id; recordingEvent = event; }
        return work;
    }

    bool noteAllocationAttempt(uint64_t deviceGeneration, int32_t id)
    {
        if (poll(deviceGeneration) != GLX_RR_OK || !id || id != recording ||
            recordingEvent != GLX_RR_EVENT_VIEWPORT_ALLOCATE || releaseRequired) return false;
        releaseRequired = true;
        return true;
    }

    bool needsSdkFree(uint64_t deviceGeneration, int32_t id)
    {
        return poll(deviceGeneration) == GLX_RR_OK && id && id == recording &&
            recordingEvent == GLX_RR_EVENT_VIEWPORT_RELEASE && releaseRequired;
    }

    bool noteSdkFreed(uint64_t deviceGeneration, int32_t id)
    {
        if (!needsSdkFree(deviceGeneration, id)) return false;
        releaseRequired = false;
        return true;
    }

    bool finish(uint64_t deviceGeneration, int32_t id, n3::Result result, const FencePoint& point,
        std::optional<int32_t> sdkResult = {}, bool editorDryReuse = false)
    {
        if (!id || id != recording || poll(deviceGeneration) != GLX_RR_OK) return false;
        const bool dryRecorded = editorDryReuse && !releaseRequired && !sdkResult && result.code == GLX_RR_E_UNAVAILABLE &&
            ((recordingEvent == GLX_RR_EVENT_VIEWPORT_ALLOCATE && result.outcome == GLX_RR_OUTCOME_NOT_SUBMITTED) ||
             (recordingEvent == GLX_RR_EVENT_EVALUATE && result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK));
        if (recordingEvent == GLX_RR_EVENT_VIEWPORT_RELEASE && releaseRequired && result.code == GLX_RR_OK)
            result = {GLX_RR_E_INTERNAL, GLX_RR_OUTCOME_NOT_SUBMITTED};
        if (point.fence.Get() != fence.Get() || !point.value || point.value == UINT64_MAX || point.value < lastFence ||
            !ring.finish(id, result, point, sdkResult)) {
            markDeviceLost();
            return false;
        }
        if (recordingEvent == GLX_RR_EVENT_VIEWPORT_RELEASE) releaseTarget = point.value;
        else lastWorkTarget = point.value;
        recording = 0;
        lastFence = point.value;
        if (!dryRecorded && (result.code != GLX_RR_OK || result.outcome != GLX_RR_OUTCOME_SUCCESS)) stopIntake();
        else if (id == firstEvaluation) firstRecorded = true;
        return true;
    }

    GlxRRResult result(uint64_t deviceGeneration, int32_t id, GlxRRExecutionOutcome& outcome, int32_t& failure)
    {
        outcome = GLX_RR_OUTCOME_NOT_SUBMITTED;
        failure = 0;
        const auto status = poll(deviceGeneration);
        if (status != GLX_RR_OK) { failure = status; return status; }
        if (id && id == shutdownId) {
            if (!shutdownFinished) { outcome = GLX_RR_OUTCOME_QUEUED; return GLX_RR_E_PENDING; }
            failure = shutdownCode;
            outcome = shutdownCode == GLX_RR_OK ? GLX_RR_OUTCOME_SUCCESS : GLX_RR_OUTCOME_NOT_SUBMITTED;
            return GLX_RR_OK;
        }
        return ring.query(id, outcome, failure);
    }

    GlxRRResult evaluationReceipt(const GlxRRGenerationKey& key, uint32_t handle, uint32_t frame, int32_t id,
        EvaluationReceipt& receipt)
    {
        receipt = {};
        const auto status = poll(key.deviceGeneration);
        if (status != GLX_RR_OK) return status;
        if (!handle || !matches(handle, key.resourceGeneration) || !matchesViewport(key.viewportId)) return GLX_RR_E_INVALID_ARG;
        return ring.evaluationReceipt(id, {key.resourceGeneration, key.viewportId, handle, frame}, fence->GetCompletedValue(), receipt);
    }

    GlxRRResult beginRetirement(uint64_t deviceGeneration, uint32_t handle, uint64_t generation)
    {
        const auto status = poll(deviceGeneration);
        if (status != GLX_RR_OK) return status;
        if (!matches(handle, generation) || !registry.beginRetirement(ring)) return GLX_RR_E_INVALID_ARG;
        intake = false;
        retiring = true;
        return GLX_RR_OK;
    }

    GlxRRResult destroy(uint64_t deviceGeneration, uint32_t handle, uint64_t generation, int32_t& id)
    {
        id = 0;
        const auto status = poll(deviceGeneration);
        if (status != GLX_RR_OK) return status;
        if (!retiring || !matches(handle, generation)) return GLX_RR_E_INVALID_ARG;
        ViewportCommand release{};
        const auto prepared = prepare(candidate, GLX_RR_EVENT_VIEWPORT_RELEASE, candidate.handle, nullptr, release).code;
        return prepared == GLX_RR_OK ? ring.commitRelease(release, id) : prepared;
    }

    GlxRRResult receipt(uint64_t deviceGeneration, uint32_t handle, uint64_t generation, int32_t id,
        ReleaseFenceEvidence* evidence = nullptr)
    {
        if (evidence) *evidence = {};
        const auto status = poll(deviceGeneration);
        if (status != GLX_RR_OK) return status;
        if (!retiring || !matches(handle, generation)) return GLX_RR_E_INVALID_ARG;
        const auto released = ring.releaseReceipt(generation, id);
        if (released != GLX_RR_OK) return released;
        const auto completed = fence->GetCompletedValue();
        if (completed == UINT64_MAX) {
            markDeviceLost();
            return GLX_RR_E_DEVICE;
        }
        if (!releaseTarget || completed < releaseTarget) return GLX_RR_E_INTERNAL;
        if (!observedReceipt) {
            registry.releaseUnityBackingReferences();
            observedReceipt = id;
        }
        if (evidence) *evidence = {lastWorkTarget, releaseTarget, completed};
        return GLX_RR_OK;
    }

    bool acknowledge(uint64_t deviceGeneration, uint32_t handle, uint64_t generation, int32_t id)
    {
        if (poll(deviceGeneration) != GLX_RR_OK || !retiring || !matches(handle, generation) ||
            !id || observedReceipt != id || !registry.acknowledgeRetirement(ring, generation, id)) return false;
        candidate = {};
        resourceGeneration = published = lastFrame = 0;
        observedReceipt = firstEvaluation = 0;
        lastWorkTarget = releaseTarget = 0;
        retiring = firstRecorded = false;
        return true;
    }

    bool matchesViewport(uint32_t viewportId) const { return candidate.handle && candidate.desc.viewportId == viewportId; }
    bool firstEvaluationRecorded() const noexcept { return firstRecorded; }

#if defined(GLX_RR_DEV_HOST)
    GlxRRResult cancelUnhandedInitial(const GlxRRGenerationKey& key, const int32_t* ids, uint32_t count)
    {
        const auto status = cancelGenerationBatch(key, ids, count);
        if (status == GLX_RR_OK) published = 0;
        return status;
    }

    GlxRRResult cancelUnhandedAllocation(const GlxRRGenerationKey& key, const GlxRRAllocationTickets& tickets)
    {
        const int32_t ids[]{tickets.create, tickets.allocate};
        return cancelUnhandedInitial(key, ids, 2);
    }

    GlxRRResult discardUnpublished(const GlxRRGenerationKey& key)
    {
        const auto state = poll(key.deviceGeneration);
        if (state != GLX_RR_OK) return state;
        if (!matchesViewport(key.viewportId) || key.resourceGeneration != resourceGeneration || published || recording || releaseRequired)
            return GLX_RR_E_INVALID_ARG;
        stopIntake();
        if (!ring.canShutdown()) return GLX_RR_E_PENDING;
        registry.discardUnpublished();
        candidate = {};
        resourceGeneration = 0;
        return GLX_RR_OK;
    }
#endif

    bool canShutdown(uint64_t deviceGeneration)
    {
        return poll(deviceGeneration) == GLX_RR_OK && !shutdownId && !releaseRequired && !candidate.handle && ring.canShutdown();
    }

    GlxRRResult prepareShutdown(uint64_t deviceGeneration, int32_t& id)
    {
        id = 0;
        const auto status = poll(deviceGeneration);
        if (status != GLX_RR_OK) return status;
        if (shutdownId) return GLX_RR_E_INVALID_ARG;
        if (!canShutdown(deviceGeneration)) return GLX_RR_E_PENDING;
        shutdownId = ring.reserveShutdownId();
        id = shutdownId;
        return id ? GLX_RR_OK : GLX_RR_E_UNAVAILABLE;
    }

    bool claimShutdown(uint64_t deviceGeneration, int32_t id)
    {
        if (poll(deviceGeneration) != GLX_RR_OK || !id || id != shutdownId || shutdownClaimed) return false;
        shutdownClaimed = true;
        return true;
    }

    bool finishShutdown(uint64_t deviceGeneration, int32_t id, GlxRRResult result)
    {
        if (poll(deviceGeneration) != GLX_RR_OK || !id || id != shutdownId || !shutdownClaimed || shutdownFinished ||
            result == GLX_RR_E_PENDING) return false;
        shutdownFinished = true;
        shutdownCode = result;
        return true;
    }

    void writeOwnershipDiagnostics(GlxRRHostDiagnosticsV1& snapshot) const noexcept
    {
        snapshot.flags |= GLX_RR_DIAG_OWNERSHIP_AVAILABLE;
        const auto registered = registry.retainedTextureSlots();
        const bool current = (snapshot.flags & GLX_RR_DIAG_DEVICE_SAMPLED) &&
            !(snapshot.flags & GLX_RR_DIAG_DEVICE_REMOVED) && snapshot.deviceGeneration == deviceEpoch;
        const bool active = current && published && intake && !retiring && !lost &&
            fence && fence->GetCompletedValue() != UINT64_MAX;
        // A GenerationHost cannot install a new registry until its single generation's ring
        // drains. Union by semantic counts one texture even if several tickets still retain it.
        auto pending = ring.retainedTextureSlots();
        if (!active) pending |= registered;
        snapshot.registeredResourceCount = static_cast<uint32_t>(registered.count());
        snapshot.activeResourceCount = active ? snapshot.registeredResourceCount : 0;
        snapshot.pendingResourceCount = static_cast<uint32_t>(pending.count());
    }

    void markDeviceLost()
    {
        lost = true;
        stopIntake();
        ring.markDeviceLost();
    }

private:
    RegisteredTextureGeneration registry;
    SubmissionRing ring;
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12Fence> fence;
    Viewport candidate;
    uint64_t deviceEpoch{}, resourceGeneration{}, epoch{}, lastFence{}, lastWorkTarget{}, releaseTarget{};
    uint32_t published{}, lastHandle{}, lastFrame{};
    int32_t recording{}, firstEvaluation{}, observedReceipt{}, shutdownId{};
    GlxRRRenderEventId recordingEvent{};
    GlxRRResult shutdownCode{GLX_RR_E_PENDING};
    bool intake{}, retiring{}, firstRecorded{}, lost{}, releaseRequired{}, shutdownClaimed{}, shutdownFinished{};

    bool matches(uint32_t handle, uint64_t generation) const
    {
        return candidate.handle && handle == published && generation == resourceGeneration;
    }

    void stopIntake() { intake = false; ring.stop(); }

    GlxRRResult poll(uint64_t deviceGeneration)
    {
        if (!device) return GLX_RR_E_NOT_INITIALIZED;
        if (deviceGeneration != deviceEpoch) return GLX_RR_E_INVALID_ARG;
        if (lost || FAILED(device->GetDeviceRemovedReason()) || fence->GetCompletedValue() == UINT64_MAX) {
            markDeviceLost();
            return GLX_RR_E_DEVICE;
        }
        const auto result = ring.reclaim();
        if (result == GLX_RR_E_DEVICE) markDeviceLost();
        return result;
    }
};
} // namespace n4

#ifdef GLX_RR_UNITY_HOST_WITNESS
struct GenerationWitness {
    std::optional<n4::GenerationHost> host;
    uint64_t generation{}, frameFence{}, releaseFence{};
    uint32_t handle{}, callbacks[6]{}, rejected{};
    uintptr_t list{};
    bool sameList{true}, fault{}, receiptSeen{}, unityAllocation{};
    int32_t foreignFenceTicket{}, shutdownTicket{};
    uint32_t shutdownCallbacks{};
    n4::ComPtr<ID3D12Fence> foreignFence;
    std::array<n4::ComPtr<ID3D12Resource>, n3::fallback + 1> owners;
} witness;

struct RegistrationWitness {
    GlxRRGenerationKey key{};
    GlxRRViewportDesc viewport{};
    GlxRRResourceDesc slots[n3::fallback + 1]{};
    UnityRenderBuffer buffers[n3::fallback + 1]{};
    int32_t token{};
    bool allocationOnly{};
    GlxRRResult result{GLX_RR_E_PENDING};
} registrationWitness;
int32_t lastRegistrationWitnessToken{};

int stopGenerationWitness() noexcept
{
    if (registrationWitness.token) registrationWitness.result = GLX_RR_E_DEVICE;
    if (!witness.host) return 0;
    if (witness.host->canShutdown(unityHost.generation)) {
        witness.host.reset();
        return 1;
    }
    witness.host->markDeviceLost();
    return 2;
}

GlxRRResult prepareWitness(uint64_t generation, n4::BootstrapIds& ids, bool allocationOnly)
{
    auto& w = witness;
    auto& h = unityHost;
    if (h.stopped || !h.device || !h.fence || !generation) return GLX_RR_E_DEVICE;
    if (!w.host) {
        w.host.emplace();
        auto result = w.host->bind(h.generation, *h.device.Get(), *h.fence.Get());
        if (result != GLX_RR_OK) return result;
    }
    if (!w.host->canShutdown(h.generation)) return GLX_RR_E_UNAVAILABLE;
    const bool second = generation > 1;
    GlxRRViewportDesc v{sizeof(v), 42, second ? 48u : 16u, second ? 32u : 16u, second ? 48u : 32u, 32,
        second ? GLX_RR_MODE_DLAA : GLX_RR_MODE_QUALITY, GLX_RR_PRESET_F, 1, 1};
    GlxRRFrameDesc f{};
    f.structSize = sizeof(f); f.viewportId = v.viewportId; f.frameIndex = 1;
    f.preExposure = f.exposureScale = 1;
    auto& c = f.constants;
    for (unsigned i = 0; i < 16; i += 5) {
        v.worldToCameraView[i] = v.cameraViewToWorld[i] = 1;
        c.cameraViewToClip[i] = c.clipToCameraView[i] = c.prevClipToClip[i] = c.clipToPrevClip[i] = 1;
    }
    c.cameraNear = .1f; c.cameraFar = 100; c.cameraFOV = c.aspectRatio = 1;
    c.cameraRight[0] = c.cameraUp[1] = c.cameraForward[2] = 1;
    c.mvecScaleX = c.mvecScaleY = 1; c.depthInverted = c.reset = 1;
    GlxRRResourceDesc all[n3::fallback + 1]{}, inputs[8]{};
    ID3D12Resource* trusted[n3::fallback + 1]{};
    const unsigned formats[]{0, 10, 10, 40, 34, 10, 10, 10, 41, 10, 54, 10};
    D3D12_HEAP_PROPERTIES heap{D3D12_HEAP_TYPE_DEFAULT, D3D12_CPU_PAGE_PROPERTY_UNKNOWN, D3D12_MEMORY_POOL_UNKNOWN, 1, 1};
    decltype(w.owners) owners;
    for (unsigned i = 1; i <= n3::fallback; ++i) {
        if (i == GLX_RR_SEMANTIC_SSS) continue;
        const bool full = i == n3::output || i == n3::fallback;
        const auto state = i == n3::output ? D3D12_RESOURCE_STATE_UNORDERED_ACCESS :
            i == n3::fallback ? D3D12_RESOURCE_STATE_COPY_SOURCE : D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
        const auto flags = i == n3::output ? D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS :
            i == GLX_RR_SEMANTIC_DEPTH ? D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL : D3D12_RESOURCE_FLAG_NONE;
        D3D12_RESOURCE_DESC desc{D3D12_RESOURCE_DIMENSION_TEXTURE2D, 0, full ? v.outputWidth : v.inputWidth,
            full ? v.outputHeight : v.inputHeight, 1, 1, static_cast<DXGI_FORMAT>(formats[i]), {1, 0}, D3D12_TEXTURE_LAYOUT_UNKNOWN, flags};
        if (FAILED(h.device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, state, nullptr,
            IID_PPV_ARGS(owners[i].GetAddressOf())))) return GLX_RR_E_DEVICE;
        trusted[i] = owners[i].Get();
        all[i] = {reinterpret_cast<uintptr_t>(trusted[i]), generation, static_cast<uint32_t>(desc.Width), desc.Height,
            formats[i], i, state, GLX_RR_LIFETIME_VALID_UNTIL_PRESENT, 0};
        if (i == n3::output) f.rrOutput = all[i];
        else if (i == n3::fallback) f.fallbackColor = all[i];
        else inputs[f.resourceCount++] = all[i];
    }
    f.resources = inputs;
    auto result = w.host->registerGeneration(h.generation, generation, v, false, all, trusted);
    if (result != GLX_RR_OK) return result;
    w.owners = std::move(owners);
    w.unityAllocation = false;
    w.generation = generation;
    w.frameFence = w.releaseFence = w.list = 0;
    std::memset(w.callbacks, 0, sizeof(w.callbacks));
    w.rejected = 0; w.sameList = true; w.fault = w.receiptSeen = false;
    return allocationOnly ? w.host->prepareAllocationOnly(h.generation, generation, v, f, w.handle, ids) :
        w.host->prepareFirst(h.generation, generation, v, f, w.handle, ids);
}

void UNITY_INTERFACE_API generationWitnessEvent(int eventId, void* data) noexcept
{
    Guard lock;
    auto& w = witness;
    auto& h = unityHost;
    const int event = eventId - h.eventId;
    const auto ticket = reinterpret_cast<intptr_t>(data);
    if (!w.host || h.stopped || !h.d3d || ticket <= 0 || ticket > INT32_MAX) return;
    if (event == shutdownWitnessEvent) {
        if (session.module || h.d3d->GetDevice() != h.device.Get() || h.d3d->GetFrameFence() != h.fence.Get() ||
            !w.host->claimShutdown(h.generation, static_cast<int32_t>(ticket))) return;
        if (w.host->finishShutdown(h.generation, static_cast<int32_t>(ticket), GLX_RR_OK)) ++w.shutdownCallbacks;
        return;
    }
    if (event < 1 || event > GLX_RR_EVENT_EVALUATE) return;
    const auto* work = w.host->claim(h.generation, static_cast<GlxRRRenderEventId>(event), static_cast<int32_t>(ticket));
    if (!work) { ++w.rejected; return; }
    UnityGraphicsD3D12RecordingState state{};
    auto* fence = h.d3d->GetFrameFence();
    const auto target = h.d3d->GetNextFrameFenceValue();
    if (!h.d3d->CommandRecordingState(&state) || !state.commandList || state.commandList->GetType() != D3D12_COMMAND_LIST_TYPE_DIRECT ||
        h.d3d->GetDevice() != h.device.Get() || fence != h.fence.Get() || !target) {
        w.host->markDeviceLost(); w.fault = true; return;
    }
    if (event == GLX_RR_EVENT_VIEWPORT_RELEASE) w.releaseFence = target;
    else {
        const auto list = reinterpret_cast<uintptr_t>(state.commandList);
        if (w.list && (w.list != list || w.frameFence != target)) w.sameList = false;
        w.list = list; w.frameFence = target;
    }
    if (w.unityAllocation && event == GLX_RR_EVENT_VIEWPORT_ALLOCATE) {
        const auto& textures = std::get<n4::BootstrapWork>(*work).firstFrame.textures;
        auto* src = textures.slots[n3::fallback].Get();
        auto* dst = textures.slots[n3::output].Get();
        h.d3d->RequestResourceState(src, D3D12_RESOURCE_STATE_COPY_SOURCE);
        h.d3d->RequestResourceState(dst, D3D12_RESOURCE_STATE_COPY_DEST);
        state.commandList->CopyResource(dst, src);
        h.d3d->NotifyResourceState(src, D3D12_RESOURCE_STATE_COPY_SOURCE, false);
        h.d3d->NotifyResourceState(dst, D3D12_RESOURCE_STATE_COPY_DEST, false);
    }
    ++w.callbacks[event];
    const auto& recordedFence = event == GLX_RR_EVENT_VIEWPORT_RELEASE && ticket == w.foreignFenceTicket ? w.foreignFence : h.fence;
    if (!w.host->finish(h.generation, static_cast<int32_t>(ticket), {GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS}, {recordedFence, target})) w.fault = true;
}
#endif

GlxRRResult request(GlxRRRenderEventId event, uint32_t handle, const GlxRRViewportDesc* d, int32_t* id)
{
    Guard lock;
    if (!id) return record(invalid);
    *id = 0;
    ViewportCommand cmd{};
    auto s = prepare(session.active, event, handle, d, cmd);
    if (s.code != GLX_RR_OK) return record(s);
    s = ready();
    return record(s.code == GLX_RR_OK ? disconnected : s);
}
bool validGenerationKey(const GlxRRGenerationKey* key) noexcept
{
    return key && key->deviceGeneration && key->resourceGeneration && key->viewportId && !key->reserved;
}
GlxRRResult validateResourceRegistration(const GlxRRGenerationKey* key, const GlxRRViewportDesc* viewport,
    const GlxRRResourceDesc* resources, uint32_t count, GlxRRResourceDesc (&slots)[n3::fallback + 1],
    n3::ResourceSlotStates states = n3::ResourceSlotStates::Execution)
{
    if (!validGenerationKey(key) || !viewport || !resources ||
        (count != n3::fallback - 1 && count != n3::fallback)) return GLX_RR_E_INVALID_ARG;
    ViewportCommand check{};
    if (prepare({}, GLX_RR_EVENT_VIEWPORT_CREATE, 0, viewport, check).code != GLX_RR_OK ||
        viewport->viewportId != key->viewportId || viewport->normalRoughnessMode != 1) return GLX_RR_E_INVALID_ARG;
    uint32_t mask{};
    for (uint32_t i = 0; i < count; ++i) {
        const auto& resource = resources[i];
        if (!resource.semantic || resource.semantic > n3::fallback) return GLX_RR_E_INVALID_ARG;
        const uint32_t bit = 1u << resource.semantic;
        if (mask & bit) return GLX_RR_E_INVALID_ARG;
        mask |= bit;
        slots[resource.semantic] = resource;
    }
    const bool sss = count == n3::fallback;
    return n3::validResourceSlots(*viewport, sss ? GLX_RR_SEMANTIC_SSS : GLX_RR_SEMANTIC_COLOR_BEFORE_TRANSPARENCY,
        key->resourceGeneration, slots, states) ? GLX_RR_OK : GLX_RR_E_INVALID_ARG;
}
} // namespace

extern "C" GlxRRResult GLX_RR_CALL glx_rr_register_resource_generation(const GlxRRGenerationKey* key,
    const GlxRRViewportDesc* viewport, const GlxRRResourceDesc* resources, uint32_t count)
{
    GlxRRResourceDesc slots[n3::fallback + 1]{};
    const auto status = validateResourceRegistration(key, viewport, resources, count, slots);
    if (status != GLX_RR_OK) return status;
    // Ordinary host has no trusted lease provider; ABI descriptor addresses cannot establish COM ownership.
    return GLX_RR_E_NOT_INITIALIZED;
}

#ifdef GLX_RR_DEV_HOST
namespace {
struct EditorRegistration {
    GlxRRGenerationKey key{};
    GlxRRViewportDesc viewport{};
    GlxRRResourceDesc slots[n3::fallback + 1]{};
    UnityRenderBuffer buffers[n3::fallback + 1]{};
    uint64_t target{};
    int32_t ticket{};
    GlxRRResult result{GLX_RR_E_PENDING};
    n4::RegistrationStorage storage{n4::RegistrationStorage::UnityRegistrationOnly};
    uint32_t motionFrameLimit{};

    bool allocationOnly() const { return storage == n4::RegistrationStorage::UnityAllocationOnly; }
    bool liveExecution() const { return storage == n4::RegistrationStorage::UnitySdkExecution; }
    bool frameExecution() const { return frameControl() || liveExecution(); }
    bool frameControl() const { return storage == n4::RegistrationStorage::UnityExecution; }
} editorRegistration;

std::atomic<bool> editorInfoQueueLogging{false};

bool editorInfoQueueLoggingEnabled() noexcept
{
    static const bool forced = editorDevHostOptedIn(L"-glxRRReleaseInfoQueueProbe") ||
        editorDevHostOptedIn(L"-glxRRLocalEditorHost");
    return forced || editorInfoQueueLogging.load(std::memory_order_relaxed);
}

EditorInfoQueueReport::~EditorInfoQueueReport() noexcept
{
    if (!ticket && !retirement.releaseTicket) return;
    if (!editorInfoQueueLoggingEnabled() || (!countsKnown && !issue)) return;
    const auto log = [this](const char* line) noexcept {
        if (logger && logger->Log) {
            try { UNITY_LOG(logger, line); return; }
            catch (...) {} // Logging must not affect the allocation or release receipt.
        }
        OutputDebugStringA(line);
    };
    char line[1280], counts[192] = "observedTotal=na observedCorruption=na observedError=na observed708=na";
    const auto logBarrierMismatch = [&](int32_t windowTicket) noexcept {
        if (!barrierMismatch.captured) return;
        sprintf_s(line, "[GlxRR D3D12 barrier mismatch] ticket=%d index=%llu truncated=%u callbackPhase=%s description=%s",
            windowTicket, barrierMismatch.index, unsigned(barrierMismatch.truncated), barrierObservedPhase, barrierMismatch.description);
        log(line);
        for (const auto& slot : taggedSlots) {
            if (!slot.nativeResource) continue;
            sprintf_s(line, "[GlxRR D3D12 registered slot] ticket=%d generation=%llu semantic=%u resource=0x%016llx declared=0x%08x",
                windowTicket, slot.resourceGeneration, slot.semantic, static_cast<unsigned long long>(slot.nativeResource),
                static_cast<unsigned>(slot.resourceState));
            log(line);
        }
    };
    if (countsKnown) sprintf_s(counts, "observedTotal=%llu observedCorruption=%llu observedError=%llu observed708=%llu", total, corruption, error, id708);
    if (retirement.releaseTicket) {
        const auto& r = retirement;
        const auto& f = r.fences;
        char identity[224], fences[128] = "lastWorkTarget=na releaseTarget=na releaseCompleted=na";
        sprintf_s(identity, "deviceGeneration=%llu adapterLuid=0x%016llx resourceGeneration=%llu viewportId=%u sdkViewport=%u registrationTicket=%d releaseTicket=%d",
            r.key.deviceGeneration, r.adapterLuid, r.key.resourceGeneration, r.key.viewportId, r.sdkViewport,
            r.registrationTicket, r.releaseTicket);
        if (f.completed) sprintf_s(fences, "lastWorkTarget=%llu releaseTarget=%llu releaseCompleted=%llu", f.lastWorkTarget, f.releaseTarget, f.completed);
        else if (f.releaseTarget) sprintf_s(fences, "lastWorkTarget=na releaseTarget=%llu releaseCompleted=na", f.releaseTarget);
        const char* end = retirementEnd == EditorReleaseInfoQueueEnd::Unavailable ? "prepare" :
            retirementEnd == EditorReleaseInfoQueueEnd::Interrupted ? "interrupted" : "acknowledged";
        const char* status = retirementEnd == EditorReleaseInfoQueueEnd::Unavailable ? "unavailable" : issue ? "incomplete" : "complete";
        sprintf_s(line, "[GlxRR retirement InfoQueue] %s %s source=callback_ignore_filters windowEnd=%s status=%s reason=%s %s",
            identity, fences, end, status, issue ? issue : "none", counts);
        log(line);
        if (countsKnown) for (size_t i = 0; i < recorded; ++i) {
            const auto& message = messages[i];
            sprintf_s(line, "[GlxRR retirement InfoQueue message] %s index=%llu severity=%d id=%d",
                identity, message.index, message.severity, message.id);
            log(line);
        }
        logBarrierMismatch(r.releaseTicket);
        return;
    }
    sprintf_s(line, "[GlxRR allocation InfoQueue] generation=%llu ticket=%d target=%llu boundary=%llu completed=%llu sdkViewport=%u sdkReset=%d source=callback_ignore_filters status=%s reason=%s %s",
        generation, ticket, target, boundary, completed, sdkViewport, int(sdkReset), issue ? "incomplete" : "complete", issue ? issue : "none", counts);
    log(line);
    if (bootstrapNullTags) {
        sprintf_s(line, "[GlxRR bootstrap tag clear] generation=%llu ticket=%d sdkViewport=%u sdkFrame=0 nullTags=%u sdkResult=0",
            generation, ticket, sdkViewport, bootstrapNullTags);
        log(line);
    }
    if (stateRoundTripSlots) {
        sprintf_s(line, "[GlxRR zero-evaluate tag-state round trip] generation=%llu ticket=%d slots=%u",
            generation, ticket, stateRoundTripSlots);
        log(line);
    }
    if (countsKnown) for (size_t i = 0; i < recorded; ++i) {
        const auto& message = messages[i];
        sprintf_s(line, "[GlxRR allocation InfoQueue message] generation=%llu ticket=%d index=%llu severity=%d id=%d",
            generation, ticket, message.index, message.severity, message.id);
        log(line);
    }
    logBarrierMismatch(ticket);
}

thread_local const char* editorBarrierPhase = "outside_recording";
struct EditorBarrierPhase {
    const char* previous;
    explicit EditorBarrierPhase(const char* phase) noexcept : previous(std::exchange(editorBarrierPhase, phase)) {}
    ~EditorBarrierPhase() { editorBarrierPhase = previous; }
    void set(const char* phase) const noexcept { editorBarrierPhase = phase; }
};

// The callback lock is never held across a D3D12 call and the callback never enters Unity.
struct EditorInfoQueue {
    SRWLOCK messagesLock = SRWLOCK_INIT;
    n4::ComPtr<ID3D12InfoQueue1> queue;
    DWORD cookie{};
    bool capturing{};
    const char* issue{"not_started"};
    uint64_t total{}, corruption{}, error{}, id708{};
    size_t recorded{};
    EditorInfoQueueReport::Message messages[256]{};
    BarrierMismatchEvidence barrierMismatch;
    const char* barrierObservedPhase{"outside_recording"};

    static void CALLBACK message(D3D12_MESSAGE_CATEGORY, D3D12_MESSAGE_SEVERITY severity,
        D3D12_MESSAGE_ID id, LPCSTR description, void* context) noexcept
    {
        auto& self = *static_cast<EditorInfoQueue*>(context);
        const bool corruption = severity == D3D12_MESSAGE_SEVERITY_CORRUPTION;
        const bool error = severity == D3D12_MESSAGE_SEVERITY_ERROR;
        const bool id708 = id == D3D12_MESSAGE_ID_SET_DESCRIPTOR_TABLE_INVALID;
        AcquireSRWLockExclusive(&self.messagesLock);
        const auto index = self.total++;
        self.corruption += corruption;
        self.error += error;
        self.id708 += id708;
        if (!self.barrierMismatch.captured) {
            self.barrierMismatch.observe(id, index, description);
            if (self.barrierMismatch.captured) self.barrierObservedPhase = editorBarrierPhase;
        }
        if ((corruption || error || id708) && self.recorded < _countof(self.messages))
            self.messages[self.recorded++] = {index, int(severity), int(id)};
        ReleaseSRWLockExclusive(&self.messagesLock);
    }

    bool stop() noexcept
    {
        if (!queue) { capturing = false; return true; }
        if (FAILED(queue->UnregisterMessageCallback(cookie))) return false;
        queue.Reset();
        capturing = false;
        return true;
    }

    void begin(ID3D12Device& device) noexcept
    {
        if (!stop()) { issue = "previous_callback_active"; return; }
        issue = nullptr;
        capturing = false;
        const bool enabled = editorInfoQueueLoggingEnabled();
        n4::ComPtr<ID3D12InfoQueue1> candidate;
        if (enabled && FAILED(device.QueryInterface(IID_PPV_ARGS(candidate.GetAddressOf())))) {
            issue = "callback_queue_unavailable";
            return;
        }
        AcquireSRWLockExclusive(&messagesLock);
        total = corruption = error = id708 = recorded = 0;
        barrierMismatch = {};
        ReleaseSRWLockExclusive(&messagesLock);
        if (!enabled) return;
        if (FAILED(candidate->RegisterMessageCallback(message, D3D12_MESSAGE_CALLBACK_IGNORE_FILTERS, this, &cookie))) {
            issue = "callback_registration_failed";
            return;
        }
        queue = std::move(candidate);
        capturing = true;
    }

    const char* finish(EditorInfoQueueReport& report) noexcept
    {
        if (issue) return issue;
        if (!capturing) return nullptr;
        if (!queue || !stop()) return "callback_unregistration_failed";
        AcquireSRWLockExclusive(&messagesLock);
        report.total = total;
        report.corruption = corruption;
        report.error = error;
        report.id708 = id708;
        report.recorded = recorded;
        std::copy_n(messages, recorded, report.messages);
        report.barrierMismatch = barrierMismatch;
        report.barrierObservedPhase = barrierMismatch.captured ? barrierObservedPhase : "outside_recording";
        ReleaseSRWLockExclusive(&messagesLock);
        report.countsKnown = true;
        return nullptr;
    }
} editorAllocationInfoQueue, editorReleaseInfoQueue;
EditorReleaseInfoQueueWindow editorReleaseInfoQueueWindow;

void setEditorReleaseInfoQueueLogger(EditorInfoQueueReport& report) noexcept
{
    try { report.logger = unityHost.interfaces->Get<IUnityLog>(); }
    catch (...) {} // Fall back to debugger output without affecting the release.
}

void beginEditorReleaseInfoQueue(const GlxRRGenerationKey& key, int32_t registrationTicket, int32_t releaseTicket,
    uint32_t sdkViewport, EditorInfoQueueReport& report) noexcept
{
    if (!editorInfoQueueLoggingEnabled()) return;
    const EditorReleaseInfoQueueWindow window{key, unityHost.adapterLuid, sdkViewport, registrationTicket, releaseTicket};
    // Do not overlap or disturb an earlier callback that failed to unregister.
    if (editorAllocationInfoQueue.queue) report.issue = "allocation_callback_active";
    else if (editorReleaseInfoQueue.queue) report.issue = "previous_callback_active";
    else {
        editorReleaseInfoQueue.begin(*unityHost.device.Get());
        report.issue = editorReleaseInfoQueue.issue;
    }
    if (!report.issue) {
        editorReleaseInfoQueueWindow = window;
        return;
    }
    report.retirement = window;
    report.retirementEnd = EditorReleaseInfoQueueEnd::Unavailable;
    setEditorReleaseInfoQueueLogger(report);
}

void finishEditorReleaseInfoQueue(EditorInfoQueueReport& report, EditorReleaseInfoQueueEnd end) noexcept
{
    report.retirement = editorReleaseInfoQueueWindow;
    report.retirementEnd = end;
    editorReleaseInfoQueueWindow = {};
    report.issue = editorReleaseInfoQueue.finish(report);
    if (!report.issue && end == EditorReleaseInfoQueueEnd::Interrupted) report.issue = "device_window_interrupted";
}

void stopEditorAllocationInfoQueue(EditorInfoQueueReport& retirementReport) noexcept
{
    editorAllocationInfoQueue.issue = "device_window_interrupted";
    if (!editorAllocationInfoQueue.stop()) OutputDebugStringA("[GlxRR] allocation InfoQueue callback unregistration failed");
    if (editorReleaseInfoQueueWindow.releaseTicket) {
        // Emit to the debugger after dropping the lock; Unity may be tearing down its logger.
        finishEditorReleaseInfoQueue(retirementReport, EditorReleaseInfoQueueEnd::Interrupted);
    } else if (!editorReleaseInfoQueue.stop()) {
        OutputDebugStringA("[GlxRR retirement InfoQueue] callback unregistration failed during cleanup");
    }
}

struct EditorAllocation {
    n4::ComPtr<ID3D12GraphicsCommandList> list;
    bool infoQueueReported{};
    uint64_t target{}, boundary{};
    uint32_t handle{}, sdkViewport{}, bootstrapNullTags{}, stateRoundTripSlots{};
    GlxRRAllocationTickets tickets{};
    int32_t evaluate{}, release{};
    uint32_t frameIndex{}, ordinal{}, motionFrames{};
    uint64_t previousBoundary{};
    bool sdkReset{}, frameReceiptRead{};
    GlxRRExecutionOutcome frameOutcome{GLX_RR_OUTCOME_NOT_SUBMITTED};
    Status sdk{GLX_RR_E_PENDING, "allocation pending"};
    bool started{}, cancelled{}, retiring{}, releaseStarted{}, unsafe{};
} editorAllocation;

struct EditorExecutionSlot {
    bool inUse{}, started{}, frameReceiptRead{}, infoQueueReported{}, sdkReset{}, unsafe{}, cancelled{};
    uint32_t handle{}, sdkViewport{}, ordinal{}, frameIndex{}, bootstrapNullTags{}, stateRoundTripSlots{};
    uint64_t target{}, boundary{};
    GlxRRAllocationTickets tickets{};
    int32_t evaluate{};
    Status sdk{GLX_RR_E_PENDING, "execution pending"};
    GlxRRExecutionOutcome frameOutcome{GLX_RR_OUTCOME_NOT_SUBMITTED};
    n4::ComPtr<ID3D12GraphicsCommandList> list;
};
std::array<EditorExecutionSlot, 4> editorExecSlots;
uint64_t editorLastBatchTarget{}, editorLastExecutionBoundary{};

EditorExecutionSlot* findEditorExecSlot(int32_t evaluateTicket) noexcept
{
    if (evaluateTicket == 0) return nullptr;
    for (auto& slot : editorExecSlots)
        if (slot.inUse && slot.evaluate == evaluateTicket) return &slot;
    return nullptr;
}

bool editorExecSlotsPending() noexcept
{
    for (const auto& slot : editorExecSlots)
        if (slot.inUse && !slot.frameReceiptRead) return true;
    return false;
}

void clearEditorExecutionSlots() noexcept
{
    editorExecSlots = {};
    editorLastBatchTarget = editorLastExecutionBoundary = 0;
}
// Dispatch payloads must remain unique when a retired generation host is recreated.
int32_t lastEditorDispatchTicket{};
std::optional<n4::GenerationHost> editorGenerations;
int32_t lastEditorRegistration{};
n4::EditorRunBudget editorExecutionBudget;
uint64_t editorExecutionDevice{};

struct EditorExposureFence {
    uint64_t generation{}, target{};
    int32_t ticket{};
    GlxRRResult result{GLX_RR_E_PENDING};
};
std::array<EditorExposureFence, 32> editorExposureFences;
int32_t lastEditorExposureTicket{};

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_set_info_queue_logging(uint32_t enabled)
{
    editorInfoQueueLogging.store(enabled != 0, std::memory_order_relaxed);
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_reset()
{
    Guard lock;
    auto& h = unityHost;
    if (!h.graphics) return GLX_RR_E_NOT_INITIALIZED;
    if (session.module || (editorSdk.begin.id >= 0 && editorSdk.begin.result == GLX_RR_E_PENDING))
        return GLX_RR_E_PENDING;
    if (editorLeaseBusy() || editorAllocation.handle || editorAllocation.started || editorExecSlotsPending()) return GLX_RR_E_PENDING;
    if (editorGenerations && !editorGenerations->canShutdown(h.generation)) return GLX_RR_E_PENDING;
    clearEditorExecutionSlots();
    editorGenerations.reset();
    editorExposureFences = {};
    h.accepted = h.rejected = 0;
    h.device.Reset();
    h.fence.Reset();
    h.queue.Reset();
    h.target = h.adapterLuid = h.thread = 0;
    editorSdk = {};
    editorExecutionBudget.reset();
    editorExecutionDevice = 0;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_force_reset()
{
    // Keep the legacy symbol, but never bypass render-thread shutdown and retirement.
    return GLX_RR_E_UNAVAILABLE;
}

bool editorLeaseBusy() { return editorRegistration.ticket != 0; }

bool editorRegistrationMatches(const GlxRRGenerationKey* key, int32_t ticket)
{
    const auto& staged = editorRegistration;
    return ticket > 0 && ticket == staged.ticket && validGenerationKey(key) &&
        key->deviceGeneration == staged.key.deviceGeneration && key->resourceGeneration == staged.key.resourceGeneration &&
        key->viewportId == staged.key.viewportId;
}

ID3D12GraphicsCommandList* editorRecording(uint64_t generation, uint64_t& target) noexcept
{
    const auto& h = unityHost;
    if (editorPresentDevice(generation) != GLX_RR_OK || GetCurrentThreadId() != h.thread || !h.d3d || !h.fence) return nullptr;
    UnityGraphicsD3D12RecordingState state{};
    const auto next = h.d3d->GetNextFrameFenceValue();
    if (!next || next == UINT64_MAX || next <= h.fence->GetCompletedValue() ||
        !h.d3d->CommandRecordingState(&state) || !state.commandList || state.commandList->GetType() != D3D12_COMMAND_LIST_TYPE_DIRECT)
        return nullptr;
    target = next;
    return state.commandList;
}

EditorExposureFence& editorExposureSlot(int32_t ticket) noexcept
{
    return editorExposureFences[static_cast<unsigned>(ticket) % editorExposureFences.size()];
}

void UNITY_INTERFACE_API recordEditorExposureFence(int id, void* data) noexcept
{
    Guard lock;
    const auto ticket = reinterpret_cast<intptr_t>(data);
    if (id != unityHost.eventId + editorExposureFenceEvent || ticket <= 0 || ticket > INT32_MAX) return;
    auto& sample = editorExposureSlot(static_cast<int32_t>(ticket));
    if (sample.ticket != ticket || sample.result != GLX_RR_E_PENDING) return;
    sample.result = editorRecording(sample.generation, sample.target) ? GLX_RR_OK : GLX_RR_E_DEVICE;
}

void UNITY_INTERFACE_API registerEditorRenderBuffers(int id, void* data) noexcept
{
    Guard lock;
    auto& r = editorRegistration;
    const auto& h = unityHost;
    if (!r.ticket || reinterpret_cast<intptr_t>(data) != r.ticket || id != h.eventId + 3 || r.result != GLX_RR_E_PENDING) return;
    r.result = GLX_RR_E_DEVICE;
    if (!session.bound || editorSdk.end.id >= 0 || editorPresent::state() != 1 ||
        !editorRecording(r.key.deviceGeneration, r.target)) return;
    ID3D12Resource* trusted[n3::fallback + 1]{};
    r.result = GLX_RR_E_INVALID_ARG;
    for (unsigned i = 1; i <= n3::fallback; ++i) {
        if (!r.buffers[i]) continue;
        trusted[i] = h.d3d->TextureFromRenderBuffer(r.buffers[i]);
        if (!trusted[i] || reinterpret_cast<uintptr_t>(trusted[i]) != r.slots[i].nativeResource) return;
    }
    if (!editorGenerations) {
        editorGenerations.emplace(lastEditorDispatchTicket);
        r.result = editorGenerations->bind(h.generation, *h.device.Get(), *h.fence.Get());
        if (r.result != GLX_RR_OK) { editorGenerations.reset(); return; }
    }
    r.result = editorGenerations->registerGeneration(h.generation, r.key.resourceGeneration, r.viewport,
        r.buffers[GLX_RR_SEMANTIC_SSS] != nullptr, r.slots, trusted, r.storage);
}

Status recordEditorFallback(ID3D12GraphicsCommandList& list, ID3D12DebugCommandList* debug, const n4::FrameWork& work)
{
    const EditorBarrierPhase phase("fallback_copy");
    auto& graphics = *unityHost.d3d;
    auto* src = work.textures.slots[n3::fallback].Get();
    auto* dst = work.textures.slots[n3::output].Get();
    const auto sourceFormat = src->GetDesc().Format;
    if (sourceFormat != dst->GetDesc().Format &&
        !((sourceFormat == DXGI_FORMAT_R16G16B16A16_TYPELESS || sourceFormat == DXGI_FORMAT_R16G16B16A16_FLOAT) &&
          (dst->GetDesc().Format == DXGI_FORMAT_R16G16B16A16_TYPELESS || dst->GetDesc().Format == DXGI_FORMAT_R16G16B16A16_FLOAT)))
        return {GLX_RR_E_INVALID_ARG, "Editor fallback backing formats are not copy-compatible"};
    graphics.RequestResourceState(src, D3D12_RESOURCE_STATE_COPY_SOURCE);
    graphics.RequestResourceState(dst, D3D12_RESOURCE_STATE_COPY_DEST);
    if (debug && (!debug->AssertResourceState(src, 0, D3D12_RESOURCE_STATE_COPY_SOURCE) ||
        !debug->AssertResourceState(dst, 0, D3D12_RESOURCE_STATE_COPY_DEST)))
        return {GLX_RR_E_DEVICE, "Editor fallback copy states not established"};
    list.CopyResource(dst, src);
    graphics.NotifyResourceState(src, D3D12_RESOURCE_STATE_COPY_SOURCE, false);
    graphics.NotifyResourceState(dst, D3D12_RESOURCE_STATE_COPY_DEST, false);
    return ok;
}

Status editorTagStates(ID3D12DebugCommandList* debug, const n4::FrameWork& work, bool enter)
{
    const EditorBarrierPhase phase(enter ? "tag_state_request" : "tag_state_notify");
    auto& graphics = *unityHost.d3d;
    for (unsigned semantic = 1; semantic <= work.frame.tagCount; ++semantic) {
        auto* texture = work.textures.slots[semantic].Get();
        const auto state = static_cast<D3D12_RESOURCE_STATES>(work.frame.slots[semantic].resourceState);
        if (enter) graphics.RequestResourceState(texture, state);
        if (debug && !debug->AssertResourceState(texture, 0, state))
            return {GLX_RR_E_DEVICE, enter ? "Editor tag entry state not established" : "SDK did not restore Editor tag state"};
        if (!enter) graphics.NotifyResourceState(texture, state, semantic == n3::output);
    }
    return ok;
}

Status recordEditorTagStateRoundTrip(ID3D12GraphicsCommandList& list, ID3D12DebugCommandList* debug,
    const n4::FrameWork& work, uint32_t& observedSlots)
{
    if (!debug) return {GLX_RR_E_UNAVAILABLE, "Editor tag-state round-trip proof requires the D3D12 debug layer"};
    auto entry = editorTagStates(debug, work, true);
    if (entry.code != GLX_RR_OK) return entry;
    D3D12_RESOURCE_BARRIER barriers[n3::fallback - 1]{};
    UINT count = 0;
    for (unsigned semantic = 1; semantic <= work.frame.tagCount; ++semantic) {
        if (semantic == n3::output || semantic == GLX_RR_SEMANTIC_SSS) continue;
        const auto state = static_cast<D3D12_RESOURCE_STATES>(work.frame.slots[semantic].resourceState);
        if (state & D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE) continue;
        auto& barrier = barriers[count++];
        barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        barrier.Transition = {work.textures.slots[semantic].Get(), D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
            state, D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE};
    }
    bool readStates = true;
    {
        const EditorBarrierPhase phase("proof_transition");
        list.ResourceBarrier(count, barriers);
        for (UINT i = 0; i < count; ++i) {
            auto& tr = barriers[i].Transition;
            readStates &= debug->AssertResourceState(tr.pResource, 0, tr.StateAfter) != FALSE;
            std::swap(tr.StateBefore, tr.StateAfter);
        }
        list.ResourceBarrier(count, barriers);
    }
    auto restored = editorTagStates(debug, work, false);
    if (restored.code != GLX_RR_OK) return restored;
    if (!readStates) return {GLX_RR_E_DEVICE, "Editor tag-state round-trip read state not established"};
    observedSlots = count;
    return ok;
}

n4::EditorEvaluationApi editorEvaluationApi()
{
    n4::EditorEvaluationApi api{};
    api.token = reinterpret_cast<PFun_slGetNewFrameToken*>(GetProcAddress(session.module, "slGetNewFrameToken"));
    api.constants = reinterpret_cast<PFun_slSetConstants*>(GetProcAddress(session.module, "slSetConstants"));
    api.tag = reinterpret_cast<PFun_slSetTagForFrame*>(GetProcAddress(session.module, "slSetTagForFrame"));
    api.evaluate = reinterpret_cast<PFun_slEvaluateFeature*>(GetProcAddress(session.module, "slEvaluateFeature"));
    if (lookup("slDLSSDSetOptions", api.options).code != GLX_RR_OK) api.options = nullptr;
    return api;
}

template<class Slot>
Status allocateEditorFrame(ID3D12GraphicsCommandList& list, const n4::BootstrapWork& batch, bool& safe, Slot& a)
{
    const EditorBarrierPhase phase("bootstrap_setup");
    auto& graphics = *unityHost.d3d;
    const auto& work = batch.firstFrame;
    const auto& frame = work.frame;
    n4::ComPtr<ID3D12DebugCommandList> debugHolder;
    ID3D12DebugCommandList* debug = nullptr;
    if (SUCCEEDED(list.QueryInterface(IID_PPV_ARGS(debugHolder.GetAddressOf()))))
        debug = debugHolder.Get();
    if (!editorRegistration.liveExecution()) {
        const auto fallback = recordEditorFallback(list, debug, work);
        if (fallback.code != GLX_RR_OK) return fallback;
    }
    safe = true;

    const auto tokenForFrame = reinterpret_cast<PFun_slGetNewFrameToken*>(GetProcAddress(session.module, "slGetNewFrameToken"));
    const auto constantsForFrame = reinterpret_cast<PFun_slSetConstants*>(GetProcAddress(session.module, "slSetConstants"));
    const auto tagFrame = reinterpret_cast<PFun_slSetTagForFrame*>(GetProcAddress(session.module, "slSetTagForFrame"));
    const auto allocate = reinterpret_cast<PFun_slAllocateResources*>(GetProcAddress(session.module, "slAllocateResources"));
    PFun_slDLSSDSetOptions* setOptions{};
    const auto lookupResult = lookup("slDLSSDSetOptions", setOptions);
    if (lookupResult.code != GLX_RR_OK) return lookupResult;
    if (!tokenForFrame || !constantsForFrame || !tagFrame || !allocate)
        return {GLX_RR_E_UNAVAILABLE, "allocation SDK exports unavailable"};

    // Bootstrap uses frame zero per SDK viewport; the camera ID survives resource rebuilds.
    const sl::ViewportHandle viewport(a.handle);
    const uint32_t zero = 0;
    sl::FrameToken* token{};
    auto result = tokenForFrame(token, &zero);
    if (result != sl::Result::eOk) return classify(result);
    if (!token || uint32_t(*token) != zero) return {GLX_RR_E_STREAMLINE, "allocation requires SDK frame zero"};
    if ((result = constantsForFrame(frame.constants, *token, viewport)) != sl::Result::eOk) return classify(result);
    a.sdkViewport = a.handle;
    a.sdkReset = frame.constants.reset == sl::Boolean::eTrue;
    if ((result = setOptions(viewport, frame.perFrame)) != sl::Result::eOk) return classify(result);

    sl::Resource resources[n3::fallback - 1]{};
    sl::ResourceTag tags[n3::fallback - 1]{};
    safe = false;
    phase.set("bootstrap_state_request");
    for (unsigned semantic = 1; semantic <= frame.tagCount; ++semantic) {
        auto* texture = work.textures.slots[semantic].Get();
        const auto state = static_cast<D3D12_RESOURCE_STATES>(frame.slots[semantic].resourceState);
        graphics.RequestResourceState(texture, state);
        if (debug && !debug->AssertResourceState(texture, 0, state))
            return {GLX_RR_E_DEVICE, "allocation tag state not established"};
        auto& resource = resources[semantic - 1];
        resource.native = texture;
        resource.state = state;
        resource.nativeFormat = texture->GetDesc().Format;
        resource.width = frame.slots[semantic].width;
        resource.height = frame.slots[semantic].height;
        tags[semantic - 1] = sl::ResourceTag(&resource, n3::types[semantic], sl::ResourceLifecycle::eValidUntilPresent);
    }
    phase.set("bootstrap_sdk");
    result = tagFrame(*token, viewport, tags, frame.tagCount, &list);
    if (result == sl::Result::eOk) {
        if (!editorGenerations->noteAllocationAttempt(editorRegistration.key.deviceGeneration, a.tickets.allocate))
            return {GLX_RR_E_INTERNAL, "allocation ticket could not retain SDK free obligation"};
        result = allocate(&list, feature, viewport);
    }
    editorAllocation.sdkViewport = a.sdkViewport;
    auto cleared = ok;
    if (editorRegistration.liveExecution() ||
        (editorRegistration.allocationOnly() && editorDevHostOptedIn(L"-glxRRAllocationTagClearProbe"))) {
        // Bootstrap frame zero is distinct from the later evaluate token.
        cleared = n4::clearEditorFrameTags(*tagFrame, *token, zero, viewport, tags, frame.tagCount);
        if (cleared.code == GLX_RR_OK) a.bootstrapNullTags = frame.tagCount;
    }
    phase.set("bootstrap_state_notify");
    for (unsigned semantic = 1; semantic <= frame.tagCount; ++semantic) {
        auto* texture = work.textures.slots[semantic].Get();
        const auto state = static_cast<D3D12_RESOURCE_STATES>(frame.slots[semantic].resourceState);
        if (debug && !debug->AssertResourceState(texture, 0, state))
            return {GLX_RR_E_DEVICE, "allocation did not restore tag resource state"};
        graphics.NotifyResourceState(texture, state, semantic == n3::output);
    }
    if (cleared.code != GLX_RR_OK) return cleared;
    safe = true;
    return classify(result);
}

template<class Slot>
bool recordEditorFrame(ID3D12GraphicsCommandList& list, const n4::FencePoint& point, Slot& a)
{
    const auto& r = editorRegistration;
    const auto generation = r.key.deviceGeneration;
    auto& host = *editorGenerations;
    n4::ComPtr<ID3D12DebugCommandList> debugHolder;
    ID3D12DebugCommandList* debug = nullptr;
    if (SUCCEEDED(list.QueryInterface(IID_PPV_ARGS(debugHolder.GetAddressOf()))))
        debug = debugHolder.Get();
    const auto api = r.liveExecution() && !editorExecutionBudget.beforeEvaluateOnly() ?
        editorEvaluationApi() : n4::EditorEvaluationApi{};
    const bool beforeEvaluate = r.liveExecution() && editorExecutionBudget.beforeEvaluateOnly();
    const bool roundTrip = beforeEvaluate && editorDevHostOptedIn(L"-glxRRTagStateRoundTripProof");
    if (a.tickets.allocate) {
        const auto* item = host.claim(generation, GLX_RR_EVENT_VIEWPORT_ALLOCATE, a.tickets.allocate);
        const auto* bootstrap = item ? std::get_if<n4::BootstrapWork>(item) : nullptr;
        if (!bootstrap) return false;
        bool safe = true;
        a.sdk = api ? allocateEditorFrame(list, *bootstrap, safe, a) : Status{GLX_RR_E_UNAVAILABLE, "Editor allocation skipped"};
        record(a.sdk);
        if (!host.finish(generation, a.tickets.allocate, {a.sdk.code,
            a.sdk.code == GLX_RR_OK ? GLX_RR_OUTCOME_SUCCESS : GLX_RR_OUTCOME_NOT_SUBMITTED}, point, {}, r.motionFrameLimit) || !safe) return false;
    }
    const auto* item = host.claim(generation, GLX_RR_EVENT_EVALUATE, a.evaluate);
    const auto* frame = item ? std::get_if<n4::FrameWork>(item) : nullptr;
    if (!frame || frame->frame.index != a.frameIndex) return false;
    if (r.liveExecution()) a.sdkReset = frame->frame.constants.reset == sl::Boolean::eTrue;
    if (roundTrip) {
        const auto stages = recordEditorTagStateRoundTrip(list, debug, *frame, a.stateRoundTripSlots);
        if (stages.code != GLX_RR_OK) { record(stages); return false; }
    }
    const EditorBarrierPhase phase("record_evaluation");
    auto result = n4::recordEditorEvaluation(*frame, &list, r.liveExecution() && a.sdk.code == GLX_RR_OK,
        api, r.liveExecution() && !beforeEvaluate ? &editorExecutionBudget : nullptr, a.ordinal, a.evaluate,
        [&](bool enter) { return editorTagStates(debug, *frame, enter); },
        [&] { return recordEditorFallback(list, debug, *frame); });
    if (r.liveExecution() && a.tickets.allocate && a.sdk.code != GLX_RR_OK && result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK)
        result.status = a.sdk;
    record(result.status);
    a.frameOutcome = result.outcome;
    editorAllocation.sdkReset = a.sdkReset;
    return host.finish(generation, a.evaluate, {result.status.code, result.outcome}, point, result.sdkResult, r.motionFrameLimit) &&
        (r.liveExecution() ? result.outcome != GLX_RR_OUTCOME_NOT_SUBMITTED :
            result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK && !result.sdkResult);
}

void UNITY_INTERFACE_API editorAllocationRenderEvent(int eventId, void* data) noexcept
{
    Guard lock;
    auto& a = editorAllocation;
    const auto& r = editorRegistration;
    if ((!r.allocationOnly() && !r.frameExecution()) || !a.handle || a.unsafe) return;
    const auto id = reinterpret_cast<intptr_t>(data);
    const int event = eventId - unityHost.eventId;
    const auto batchTicket = r.frameExecution() ? a.evaluate : a.tickets.allocate;
    if (event != editorReleaseEvent && !batchTicket) return;
    if (a.cancelled && event != editorReleaseEvent) {
        if (event != editorPostBoundaryEvent || id != -static_cast<intptr_t>(batchTicket) || a.boundary) return;
        uint64_t target{};
        if (!editorRecording(r.key.deviceGeneration, target) || target <= r.target) { a.unsafe = true; return; }
        a.boundary = target;
        return;
    }
    if (event == editorReleaseEvent) {
        if (!a.release || id != a.release || a.releaseStarted) return;
        a.releaseStarted = true;
        uint64_t target{};
        if (!editorRecording(r.key.deviceGeneration, target) ||
            target <= (std::max)(a.boundary, editorLastExecutionBoundary) || !session.bound ||
            !editorGenerations->claim(r.key.deviceGeneration, GLX_RR_EVENT_VIEWPORT_RELEASE, a.release)) { a.unsafe = true; return; }
        auto result = ok;
        try {
            if (editorGenerations->needsSdkFree(r.key.deviceGeneration, a.release)) {
                const auto free = reinterpret_cast<PFun_slFreeResources*>(GetProcAddress(session.module, "slFreeResources"));
                result = free ? classify(free(feature, sl::ViewportHandle(a.sdkViewport))) :
                    Status{GLX_RR_E_UNAVAILABLE, "SDK free export unavailable"};
                if (result.code == GLX_RR_OK && !editorGenerations->noteSdkFreed(r.key.deviceGeneration, a.release))
                    result = {GLX_RR_E_INTERNAL, "SDK free receipt rejected"};
            }
        } catch (...) { result = {GLX_RR_E_INTERNAL, "SDK free exception"}; }
        record(result);
        if (editorGenerations->finish(r.key.deviceGeneration, a.release, {result.code,
            result.code == GLX_RR_OK ? GLX_RR_OUTCOME_SUCCESS : GLX_RR_OUTCOME_NOT_SUBMITTED}, {unityHost.fence, target}) &&
            editorReleaseInfoQueueWindow.matches(r.key, r.ticket, a.release))
            editorReleaseInfoQueueWindow.fences.releaseTarget = target;
        return;
    }
    if (editorExecutionBudget.userOptIn() && r.frameExecution()) {
        if (event != editorAllocationEvent && event != editorPostBoundaryEvent) return;
        auto* slot = findEditorExecSlot(static_cast<int32_t>(id));
        if (!slot || slot->cancelled || slot->unsafe) return;
        auto& s = *slot;
        if (event == editorPostBoundaryEvent) {
            if (s.boundary) return;
            uint64_t target{};
            auto* list = editorRecording(r.key.deviceGeneration, target);
            if (!s.started || !list || target < s.target) { s.unsafe = true; return; }
            s.boundary = target;
            editorLastExecutionBoundary = (std::max)(editorLastExecutionBoundary, target);
            s.list.Reset();
            return;
        }
        if (s.started) return;
        uint64_t target{};
        auto* list = editorRecording(r.key.deviceGeneration, target);
        if (!list || target < (std::max)(r.target, editorLastBatchTarget) || !session.bound ||
            editorPresent::state() != 1) { s.unsafe = true; return; }
        s.started = true;
        s.target = target;
        editorLastBatchTarget = target;
        s.list = list;
        const n4::FencePoint point{unityHost.fence, s.target};
        auto& host = *editorGenerations;
        if (s.tickets.create && (!host.claim(r.key.deviceGeneration, GLX_RR_EVENT_VIEWPORT_CREATE, s.tickets.create) ||
            !host.finish(r.key.deviceGeneration, s.tickets.create, {GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS}, point))) { s.unsafe = true; return; }
        try { s.unsafe = !recordEditorFrame(*list, point, s); }
        catch (...) { s.unsafe = true; }
        a.sdk = s.sdk;
        return;
    }
    if (id != batchTicket) return;
    if (event == editorPostBoundaryEvent) {
        if (a.boundary) return;
        uint64_t target{};
        auto* list = editorRecording(r.key.deviceGeneration, target);
        if (!a.started || !a.list || !list || list == a.list.Get() || target < a.target) { a.unsafe = true; return; }
        a.boundary = target;
        a.list.Reset();
        return;
    }
    if (event != editorAllocationEvent || a.started) return;
    a.started = true;
    auto* list = editorRecording(r.key.deviceGeneration, a.target);
    if (!list || a.target <= (std::max)(r.target, a.previousBoundary) || !session.bound || editorPresent::state() != 1) { a.unsafe = true; return; }
    a.list = list;
    const n4::FencePoint point{unityHost.fence, a.target};
    auto& host = *editorGenerations;
    if (a.tickets.create && (!host.claim(r.key.deviceGeneration, GLX_RR_EVENT_VIEWPORT_CREATE, a.tickets.create) ||
        !host.finish(r.key.deviceGeneration, a.tickets.create, {GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS}, point))) { a.unsafe = true; return; }
    editorAllocationInfoQueue.begin(*unityHost.device.Get());
    if (r.frameExecution()) {
        try { a.unsafe = !recordEditorFrame(*list, point, a); }
        catch (...) { a.unsafe = true; }
        return;
    }
    const auto* item = host.claim(r.key.deviceGeneration, GLX_RR_EVENT_VIEWPORT_ALLOCATE, a.tickets.allocate);
    const auto* batch = item ? std::get_if<n4::BootstrapWork>(item) : nullptr;
    if (!batch) { a.unsafe = true; return; }
    bool safe = false;
    try { a.sdk = allocateEditorFrame(*list, *batch, safe, a); }
    catch (...) { a.sdk = {GLX_RR_E_INTERNAL, "SDK allocation exception"}; safe = false; }
    record(a.sdk);
    if (!host.finish(r.key.deviceGeneration, a.tickets.allocate, {a.sdk.code, a.sdk.code == GLX_RR_OK ? GLX_RR_OUTCOME_SUCCESS :
        safe ? GLX_RR_OUTCOME_SPATIAL_FALLBACK : GLX_RR_OUTCOME_NOT_SUBMITTED}, point) || !safe) a.unsafe = true;
}

#pragma pack(push, 8)
struct GlxRREditorHostRetirementSnapshotV1 {
    uint64_t structSize{};
    uint64_t completedFence{};
    uint64_t hostGeneration{};
    uint64_t sdkGeneration{};
    uint64_t keyDeviceGeneration{};
    uint64_t keyResourceGeneration{};
    uint64_t regTarget{};
    uint64_t allocTarget{};
    uint64_t allocBoundary{};
    uint64_t sdkStartFenceTarget{};
    uint64_t sdkEndFenceTarget{};
    void* registerCallback{};
    void* allocCallback{};
    void* sdkStartCallback{};
    void* sdkEndCallback{};
    int32_t presentState{};
    int32_t hostStopped{};
    int32_t hostEventId{-1};
    int32_t sessionModule{};
    int32_t sessionBound{};
    int32_t sessionInitialized{};
    int32_t sdkStartId{-1};
    int32_t sdkStartTicket{};
    int32_t sdkStartResult{};
    int32_t sdkEndId{-1};
    int32_t sdkEndTicket{};
    int32_t sdkEndResult{};
    int32_t regTicket{};
    int32_t regResult{};
    int32_t regStorage{};
    uint32_t keyViewportId{};
    uint32_t allocHandle{};
    int32_t allocCreate{};
    int32_t allocAllocate{};
    int32_t allocEvaluate{};
    int32_t allocRelease{};
    int32_t allocFlags{};
    int32_t sdkUnloadResult{};
    int32_t issueKind{};
    int32_t issueEventId{-1};
    int32_t issueSecondaryEventId{-1};
    int32_t issueReserved{};
    void* issueCallback{};
    intptr_t issuePayload{};
};
#pragma pack(pop)

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_retirement_snapshot_v1(
    GlxRREditorHostRetirementSnapshotV1* snapshot)
{
    Guard lock;
    if (!snapshot || snapshot->structSize != sizeof(*snapshot)) return GLX_RR_E_INVALID_ARG;
    const auto size = snapshot->structSize;
    *snapshot = {};
    snapshot->structSize = size;
    snapshot->issueEventId = -1;
    snapshot->issueSecondaryEventId = -1;

    const auto& h = unityHost;
    const auto& r = editorRegistration;
    const auto& a = editorAllocation;
    snapshot->completedFence = h.fence ? h.fence->GetCompletedValue() : 0;
    snapshot->hostGeneration = h.generation;
    snapshot->sdkGeneration = editorSdk.generation;
    snapshot->keyDeviceGeneration = r.key.deviceGeneration;
    snapshot->keyResourceGeneration = r.key.resourceGeneration;
    snapshot->regTarget = r.target;
    snapshot->allocTarget = a.target;
    snapshot->allocBoundary = a.boundary;
    snapshot->sdkStartFenceTarget = editorSdk.begin.fenceTarget;
    snapshot->sdkEndFenceTarget = editorSdk.end.fenceTarget;
    snapshot->registerCallback = reinterpret_cast<void*>(&registerEditorRenderBuffers);
    snapshot->allocCallback = reinterpret_cast<void*>(&editorAllocationRenderEvent);
    snapshot->sdkStartCallback = reinterpret_cast<void*>(&editorSdkRenderEvent);
    snapshot->sdkEndCallback = reinterpret_cast<void*>(&editorSdkRenderEvent);

    snapshot->presentState = editorPresent::state();
    snapshot->hostStopped = h.stopped ? 1 : 0;
    snapshot->hostEventId = h.eventId;
    snapshot->sessionModule = session.module ? 1 : 0;
    snapshot->sessionBound = session.bound ? 1 : 0;
    snapshot->sessionInitialized = session.initialized ? 1 : 0;
    snapshot->sdkStartId = editorSdk.begin.id;
    snapshot->sdkStartTicket = editorSdk.begin.ticket;
    snapshot->sdkStartResult = static_cast<int32_t>(editorSdk.begin.result);
    snapshot->sdkEndId = editorSdk.end.id;
    snapshot->sdkEndTicket = editorSdk.end.ticket;
    snapshot->sdkEndResult = static_cast<int32_t>(editorSdk.end.result);
    snapshot->regTicket = r.ticket;
    snapshot->regResult = static_cast<int32_t>(r.result);
    snapshot->regStorage = static_cast<int32_t>(r.storage);
    snapshot->keyViewportId = r.key.viewportId;
    snapshot->allocHandle = a.handle;
    snapshot->allocCreate = a.tickets.create;
    snapshot->allocAllocate = a.tickets.allocate;
    snapshot->allocEvaluate = a.evaluate;
    snapshot->allocRelease = a.release;
    snapshot->allocFlags = (a.started ? 1 : 0) | (a.cancelled ? 2 : 0) | (a.retiring ? 4 : 0) |
        (a.releaseStarted ? 8 : 0) | (a.unsafe ? 16 : 0);
    snapshot->sdkUnloadResult = static_cast<int32_t>(editorSdk.unloadResult);

    const bool frameExec = r.frameExecution();
    const int batchTicket = frameExec ? a.evaluate : a.tickets.allocate;
    if (r.ticket != 0 && r.result == GLX_RR_E_PENDING) {
        snapshot->issueKind = 1;
        snapshot->issueEventId = h.eventId + 3;
        snapshot->issueCallback = snapshot->registerCallback;
        snapshot->issuePayload = r.ticket;
    } else if (a.handle != 0) {
        if (a.cancelled && !a.boundary && batchTicket != 0) {
            snapshot->issueKind = 3;
            snapshot->issueEventId = h.eventId + editorPostBoundaryEvent;
            snapshot->issueCallback = snapshot->allocCallback;
            snapshot->issuePayload = -static_cast<intptr_t>(batchTicket);
        } else if (!a.cancelled && a.started && !a.boundary && batchTicket != 0) {
            snapshot->issueKind = 6;
            snapshot->issueEventId = h.eventId + editorAllocationEvent;
            snapshot->issueSecondaryEventId = h.eventId + editorPostBoundaryEvent;
            snapshot->issueCallback = snapshot->allocCallback;
            snapshot->issuePayload = batchTicket;
        } else if (a.release != 0 && !a.releaseStarted) {
            snapshot->issueKind = 2;
            snapshot->issueEventId = h.eventId + editorReleaseEvent;
            snapshot->issueCallback = snapshot->allocCallback;
            snapshot->issuePayload = a.release;
        }
    }
    if (snapshot->issueKind == 0 && editorExecutionBudget.userOptIn()) {
        for (const auto& s : editorExecSlots) {
            if (!s.inUse || s.boundary || s.cancelled || !s.evaluate) continue;
            snapshot->issueKind = 6;
            snapshot->issueEventId = h.eventId + editorAllocationEvent;
            snapshot->issueSecondaryEventId = h.eventId + editorPostBoundaryEvent;
            snapshot->issueCallback = snapshot->allocCallback;
            snapshot->issuePayload = s.evaluate;
            snapshot->allocEvaluate = s.evaluate;
            snapshot->allocFlags = (snapshot->allocFlags & ~1) | (s.started ? 1 : 0);
            break;
        }
    }
    if (snapshot->issueKind == 0) {
        if (editorSdk.begin.id >= 0 && editorSdk.begin.result == GLX_RR_E_PENDING) {
            snapshot->issueKind = 4;
            snapshot->issueEventId = editorSdk.begin.id;
            snapshot->issueCallback = snapshot->sdkStartCallback;
            snapshot->issuePayload = editorSdk.begin.ticket;
        } else if (editorSdk.end.id >= 0 && editorSdk.end.result == GLX_RR_E_PENDING) {
            snapshot->issueKind = 5;
            snapshot->issueEventId = editorSdk.end.id;
            snapshot->issueCallback = snapshot->sdkEndCallback;
            snapshot->issuePayload = editorSdk.end.ticket;
        }
    }
    return GLX_RR_OK;
}

GlxRRResult stageEditorRegistration(const GlxRRGenerationKey* key,
    const GlxRRViewportDesc* viewport, const GlxRRResourceDesc* resources, const UnityRenderBuffer* buffers, uint32_t count,
    int32_t* eventId, int32_t* ticket, GlxRRRenderEventFunc* callback, n4::RegistrationStorage storage)
{
    Guard lock;
    if (eventId) *eventId = -1;
    if (ticket) *ticket = 0;
    if (callback) *callback = nullptr;
    if (!eventId || !ticket || !callback || !buffers || !validGenerationKey(key)) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(key->deviceGeneration);
    if (device != GLX_RR_OK) return device;
    if (!session.bound || editorSdk.end.id >= 0 || !unityHost.d3d->TextureFromRenderBuffer || editorPresent::state() != 1)
        return GLX_RR_E_UNAVAILABLE;
    if (editorLeaseBusy() || (editorGenerations && !editorGenerations->canShutdown(key->deviceGeneration)) ||
        unityHost.fence->GetCompletedValue() < editorSdk.begin.fenceTarget) return GLX_RR_E_PENDING;
    if (lastEditorRegistration == INT32_MAX) return GLX_RR_E_UNAVAILABLE;
    EditorRegistration staged{};
    staged.storage = storage;
    const bool executionStates = storage != n4::RegistrationStorage::UnityRegistrationOnly;
    if (staged.liveExecution() && editorExecutionDevice != key->deviceGeneration) return GLX_RR_E_UNAVAILABLE;
    const bool userExecution = staged.liveExecution() && editorExecutionBudget.userOptIn() &&
        editorExecutionDevice == key->deviceGeneration;
    const auto flag = staged.liveExecution() ? (editorExecutionBudget.beforeEvaluateOnly() ? L"-glxRRBeforeEvaluateProof" : L"-glxRRLiveEvaluation") :
        staged.frameControl() ? L"-glxRRFrameHandoffDryRun" : L"-glxRRAllocateProductionResources";
    if (executionStates && ((!userExecution && !editorDevHostOptedIn(flag)) ||
        !unityHost.d3d->RequestResourceState || !unityHost.d3d->NotifyResourceState)) return GLX_RR_E_UNAVAILABLE;
    const auto status = validateResourceRegistration(key, viewport, resources, count, staged.slots, n4::resourceSlotStates(storage));
    if (status != GLX_RR_OK) return status;
    if (executionStates && staged.slots[n3::output].dxgiFormat != DXGI_FORMAT_R16G16B16A16_FLOAT &&
        staged.slots[n3::output].dxgiFormat != DXGI_FORMAT_R11G11B10_FLOAT) return GLX_RR_E_UNSUPPORTED;
    if (staged.frameControl() && editorDevHostOptedIn(L"-glxRRScenarioMotionDryRun") &&
        !editorDevHostOptedIn(L"-glxRRLiveEvaluation")) {
        const bool fullRigid = editorDevHostOptedIn(L"-glxRRScenarioFullRigidDryRun") &&
            editorDevHostOptedIn(L"-glxRRScenarioRigidDryRun") && editorDevHostOptedIn(L"-glxRRScenarioDryRun");
        staged.motionFrameLimit = fullRigid ? 150 : 10;
    }
    for (unsigned i = 0; i < count; ++i) {
        if (!buffers[i]) return GLX_RR_E_INVALID_ARG;
        staged.buffers[resources[i].semantic] = buffers[i];
    }
    staged.key = *key;
    staged.viewport = *viewport;
    staged.ticket = ++lastEditorRegistration;
    editorRegistration = staged;
    *eventId = unityHost.eventId + 3;
    *ticket = staged.ticket;
    *callback = registerEditorRenderBuffers;
    return GLX_RR_OK;
}

GlxRRResult editorAllocationIdentity(const GlxRRGenerationKey* key, int32_t ticket, uint32_t handle)
{
    if (!editorRegistrationMatches(key, ticket) || (!editorRegistration.allocationOnly() && !editorRegistration.frameExecution()) ||
        !handle || handle != editorAllocation.handle) return GLX_RR_E_INVALID_ARG;
    return editorPresentDevice(key->deviceGeneration);
}

GlxRRResult editorAllocationFence(EditorInfoQueueReport& report, uint64_t* completedOut = nullptr)
{
    auto& a = editorAllocation;
    if (a.cancelled) return GLX_RR_E_INVALID_ARG;
    if (a.unsafe) return record({GLX_RR_E_DEVICE, "allocation did not establish safe state and command-list isolation"});
    if (!a.boundary) return GLX_RR_E_PENDING;
    const auto completed = unityHost.fence->GetCompletedValue();
    if (completedOut) *completedOut = completed;
    if (completed == UINT64_MAX) return GLX_RR_E_DEVICE;
    if (completed < a.boundary) return GLX_RR_E_PENDING;

    // Close once, before release work. The diagnostic never gates the fence receipt or retirement.
    if (!a.infoQueueReported) {
        a.infoQueueReported = true;
        report.generation = unityHost.generation;
        report.ticket = editorRegistration.liveExecution() || editorRegistration.motionFrameLimit ? a.evaluate : a.tickets.allocate;
        report.sdkViewport = a.sdkViewport;
        report.sdkReset = a.sdkReset;
        report.bootstrapNullTags = a.tickets.allocate ? a.bootstrapNullTags : 0;
        report.stateRoundTripSlots = a.stateRoundTripSlots;
        report.target = a.target;
        report.boundary = a.boundary;
        report.completed = completed;
        try {
            report.logger = unityHost.interfaces->Get<IUnityLog>();
            report.issue = editorAllocationInfoQueue.finish(report);
            if (report.barrierMismatch.captured)
                std::copy_n(editorRegistration.slots, _countof(report.taggedSlots), report.taggedSlots);
        } catch (...) { report.issue = "diagnostic_exception"; }
    }
    return GLX_RR_OK;
}
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_stage_exposure_fence(uint64_t* generation,
    int32_t* ticket, int32_t* eventId, GlxRRRenderEventFunc* callback)
{
    Guard lock;
    if (!generation || !ticket || !eventId || !callback) return GLX_RR_E_INVALID_ARG;
    *generation = 0;
    *ticket = 0;
    *eventId = -1;
    *callback = nullptr;
    static const bool dryOptIn = editorDevHostOptedIn(L"-glxRRExposureFenceDryRun");
    static const bool liveOptIn = (editorDevHostOptedIn(L"-glxRRLiveEvaluation") || editorDevHostOptedIn(L"-glxRRBeforeEvaluateProof")) &&
        editorDevHostOptedIn(L"-glxRRLiveExposureFence");
    const auto current = unityHost.generation;
    const bool boundLiveSession = (liveOptIn || editorExecutionBudget.userOptIn()) &&
        current != 0 && editorExecutionDevice == current &&
        session.bound && editorSdk.end.id < 0;
    if (!(dryOptIn || boundLiveSession) || lastEditorExposureTicket == INT32_MAX) return GLX_RR_E_UNAVAILABLE;
    const auto status = editorPresentDevice(current);
    if (status != GLX_RR_OK) return status;
    *generation = current;
    *ticket = ++lastEditorExposureTicket;
    editorExposureSlot(*ticket) = {current, 0, *ticket};
    *eventId = unityHost.eventId + editorExposureFenceEvent;
    *callback = recordEditorExposureFence;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_exposure_fence_result(uint64_t generation, int32_t ticket,
    uint64_t* target, uint64_t* completed)
{
    Guard lock;
    if (!target || !completed) return GLX_RR_E_INVALID_ARG;
    *target = *completed = 0;
    if (!generation || ticket <= 0) return GLX_RR_E_INVALID_ARG;
    const auto& sample = editorExposureSlot(ticket);
    if (sample.generation != generation || sample.ticket != ticket) return GLX_RR_E_INVALID_ARG;
    const auto status = editorPresentDevice(generation);
    if (status != GLX_RR_OK) return status;
    if (sample.result != GLX_RR_OK) return sample.result;
    const auto done = unityHost.fence->GetCompletedValue();
    if (done == UINT64_MAX) return GLX_RR_E_DEVICE;
    if (done < sample.target) return GLX_RR_E_PENDING;
    *target = sample.target;
    *completed = done;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_stage_registration(const GlxRRGenerationKey* key,
    const GlxRRViewportDesc* viewport, const GlxRRResourceDesc* resources, const UnityRenderBuffer* buffers, uint32_t count,
    int32_t* eventId, int32_t* ticket, GlxRRRenderEventFunc* callback)
{
    return stageEditorRegistration(key, viewport, resources, buffers, count, eventId, ticket, callback,
        n4::RegistrationStorage::UnityRegistrationOnly);
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_stage_allocation_registration(const GlxRRGenerationKey* key,
    const GlxRRViewportDesc* viewport, const GlxRRResourceDesc* resources, const UnityRenderBuffer* buffers, uint32_t count,
    int32_t* eventId, int32_t* ticket, GlxRRRenderEventFunc* callback)
{
    return stageEditorRegistration(key, viewport, resources, buffers, count, eventId, ticket, callback,
        n4::RegistrationStorage::UnityAllocationOnly);
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_stage_frame_control_registration(const GlxRRGenerationKey* key,
    const GlxRRViewportDesc* viewport, const GlxRRResourceDesc* resources, const UnityRenderBuffer* buffers, uint32_t count,
    int32_t* eventId, int32_t* ticket, GlxRRRenderEventFunc* callback)
{
    return stageEditorRegistration(key, viewport, resources, buffers, count, eventId, ticket, callback,
        n4::RegistrationStorage::UnityExecution);
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_cancel_unhanded_registration(const GlxRRGenerationKey* key,
    int32_t ticket)
{
    Guard lock;
    if (!editorRegistrationMatches(key, ticket)) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(key->deviceGeneration);
    if (device != GLX_RR_OK) return device;
    if (editorRegistration.result != GLX_RR_E_PENDING || editorRegistration.target) return GLX_RR_E_UNAVAILABLE;
    editorRegistration = {};
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_registration_result(const GlxRRGenerationKey* key,
    int32_t ticket, uint64_t* target, uint64_t* completed)
{
    Guard lock;
    if (!target || !completed) return GLX_RR_E_INVALID_ARG;
    *target = *completed = 0;
    if (!editorRegistrationMatches(key, ticket)) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(key->deviceGeneration);
    if (device != GLX_RR_OK) return device;
    *target = editorRegistration.target;
    *completed = unityHost.fence->GetCompletedValue();
    if (*completed == UINT64_MAX) return GLX_RR_E_DEVICE;
    return *target && *completed < *target ? GLX_RR_E_PENDING : editorRegistration.result;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_discard_unpublished_registration(const GlxRRGenerationKey* key,
    int32_t ticket)
{
    Guard lock;
    if (!editorRegistrationMatches(key, ticket)) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(key->deviceGeneration);
    if (device != GLX_RR_OK) return device;
    const auto completed = unityHost.fence->GetCompletedValue();
    if (completed == UINT64_MAX) return GLX_RR_E_DEVICE;
    if (editorRegistration.result == GLX_RR_E_PENDING || completed < editorRegistration.target) return GLX_RR_E_PENDING;
    const auto& a = editorAllocation;
    if (a.cancelled) {
        if (a.unsafe) return GLX_RR_E_DEVICE;
        if (!a.boundary || completed < a.boundary) return GLX_RR_E_PENDING;
    }
    if (editorRegistration.result == GLX_RR_OK) {
        const auto discarded = editorGenerations->discardUnpublished(*key);
        if (discarded != GLX_RR_OK) return discarded;
    }
    editorRegistration = {};
    editorAllocation = {};
    clearEditorExecutionSlots();
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_prepare_allocation(const GlxRRGenerationKey* key,
    int32_t registrationTicket, const GlxRRFrameDesc* frame, uint32_t* handle, GlxRRAllocationTickets* tickets,
    int32_t* allocationEvent, int32_t* boundaryEvent, GlxRRRenderEventFunc* callback)
{
    Guard lock;
    if (handle) *handle = 0;
    if (tickets) *tickets = {};
    if (allocationEvent) *allocationEvent = -1;
    if (boundaryEvent) *boundaryEvent = -1;
    if (callback) *callback = nullptr;
    if (!handle || !tickets || !allocationEvent || !boundaryEvent || !callback || !frame ||
        !editorRegistrationMatches(key, registrationTicket) || !editorRegistration.allocationOnly()) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(key->deviceGeneration);
    if (device != GLX_RR_OK) return device;
    auto& a = editorAllocation;
    const auto& r = editorRegistration;
    if (a.handle || a.cancelled || !session.bound || editorSdk.end.id >= 0 || editorPresent::state() != 1) return GLX_RR_E_UNAVAILABLE;
    if (r.result != GLX_RR_OK) return r.result;
    if (!r.target || unityHost.fence->GetCompletedValue() < r.target) return GLX_RR_E_PENDING;
    n4::BootstrapIds ids{};
    const auto status = editorGenerations->prepareAllocationOnly(*key, *frame, a.handle, ids);
    if (status != GLX_RR_OK) return status;
    *handle = a.handle;
    *tickets = a.tickets = {ids.create, ids.allocate};
    *allocationEvent = unityHost.eventId + editorAllocationEvent;
    *boundaryEvent = unityHost.eventId + editorPostBoundaryEvent;
    *callback = editorAllocationRenderEvent;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_begin_execution(uint64_t generation, uint32_t stage)
{
    using Stage = n4::EditorRunBudget::Stage;
    Guard lock;
    const bool userStage = stage == uint32_t(Stage::User);
    const bool beforeEvaluate = stage == uint32_t(Stage::BeforeEvaluate);
    if (!userStage && !beforeEvaluate && stage != uint32_t(Stage::R5b) && stage != uint32_t(Stage::B2)) return GLX_RR_E_INVALID_ARG;
    if (!userStage && (beforeEvaluate != editorDevHostOptedIn(L"-glxRRBeforeEvaluateProof") ||
        beforeEvaluate == editorDevHostOptedIn(L"-glxRRLiveEvaluation") ||
        editorDevHostOptedIn(L"-glxRRFrameHandoffDryRun") || editorDevHostOptedIn(L"-glxRRAllocateProductionResources")))
        return GLX_RR_E_UNAVAILABLE;
    const auto device = editorPresentDevice(generation);
    if (device != GLX_RR_OK) return device;
    if (editorExecutionDevice || editorLeaseBusy() || !session.bound || editorSdk.end.id >= 0 || editorPresent::state() != 1)
        return GLX_RR_E_UNAVAILABLE;
    if (!editorSdk.begin.fenceTarget || unityHost.fence->GetCompletedValue() < editorSdk.begin.fenceTarget) return GLX_RR_E_PENDING;
    if (!editorExecutionBudget.begin(static_cast<Stage>(stage))) return GLX_RR_E_UNAVAILABLE;
    editorExecutionDevice = generation;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_end_user_execution(uint64_t generation)
{
    Guard lock;
    const auto device = editorPresentDevice(generation);
    if (device != GLX_RR_OK) return device;
    if (generation != editorExecutionDevice || !editorExecutionBudget.userOptIn()) return GLX_RR_E_UNAVAILABLE;
    if (editorLeaseBusy() || editorAllocation.handle || editorAllocation.started || editorExecSlotsPending() ||
        (editorGenerations && !editorGenerations->canShutdown(generation))) return GLX_RR_E_PENDING;
    editorExecutionBudget.reset();
    editorExecutionDevice = 0;
    return GLX_RR_OK;
}

#ifdef GLX_RR_EDITOR_DEV_HOST
extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_joint_stop_feature(uint64_t generation)
{
    Guard lock;
    if (!g_JointSdkStarted || !session.module || !session.bound || !session.initialized ||
        editorPresent::state() != 1) return GLX_RR_E_NOT_INITIALIZED;
    const auto device = editorPresentDevice(generation);
    if (device != GLX_RR_OK) return device;
    if (editorLeaseBusy() || editorAllocation.handle || editorAllocation.started || editorExecSlotsPending() ||
        (editorGenerations && !editorGenerations->canShutdown(generation))) return GLX_RR_E_PENDING;
    editorExecutionBudget.reset();
    editorExecutionDevice = 0;
    clearEditorExecutionSlots();
    editorGenerations.reset();
    editorExposureFences = {};
    editorRegistration = {};
    editorAllocation = {};
    editorSdk.end = {};
    return GLX_RR_OK;
}
#endif

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_admit_execution_render(uint64_t generation,
    uint32_t ordinal, uint32_t unityFrame, uint32_t rrViewport)
{
    Guard lock;
    if (!generation || generation != editorExecutionDevice || !session.bound || editorSdk.end.id >= 0)
        return GLX_RR_E_UNAVAILABLE;
    const auto device = editorPresentDevice(generation);
    if (device != GLX_RR_OK) return device;
    return editorExecutionBudget.admitFrame(ordinal, unityFrame, rrViewport) ? GLX_RR_OK : GLX_RR_E_UNAVAILABLE;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_execution_counts(uint64_t generation,
    uint32_t* frames, uint32_t* evaluates)
{
    Guard lock;
    if (!frames || !evaluates) return GLX_RR_E_INVALID_ARG;
    *frames = *evaluates = 0;
    if (!generation || generation != editorExecutionDevice) return GLX_RR_E_UNAVAILABLE;
    *frames = editorExecutionBudget.renderedFrames();
    *evaluates = editorExecutionBudget.evaluateCalls();
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_stage_execution_registration(const GlxRRGenerationKey* key,
    const GlxRRViewportDesc* viewport, const GlxRRResourceDesc* resources, const UnityRenderBuffer* buffers, uint32_t count,
    int32_t* eventId, int32_t* ticket, GlxRRRenderEventFunc* callback)
{
    return stageEditorRegistration(key, viewport, resources, buffers, count, eventId, ticket, callback,
        n4::RegistrationStorage::UnitySdkExecution);
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_prepare_execution(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t ordinal, const GlxRRFrameDesc* frame, uint32_t* handle,
    int32_t* create, int32_t* allocate, int32_t* evaluate, int32_t* batchEvent, int32_t* boundaryEvent, GlxRRRenderEventFunc* callback)
{
    Guard lock;
    if (handle) *handle = 0;
    if (create) *create = 0;
    if (allocate) *allocate = 0;
    if (evaluate) *evaluate = 0;
    if (batchEvent) *batchEvent = -1;
    if (boundaryEvent) *boundaryEvent = -1;
    if (callback) *callback = nullptr;
    const auto& r = editorRegistration;
    auto& a = editorAllocation;
    if (!handle || !create || !allocate || !evaluate || !batchEvent || !boundaryEvent || !callback || !frame ||
        !editorRegistrationMatches(key, registrationTicket) || !r.liveExecution()) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(key->deviceGeneration);
    if (device != GLX_RR_OK) return device;
    if (a.unsafe || a.cancelled || a.retiring || a.release || !session.bound || editorSdk.end.id >= 0 ||
        editorPresent::state() != 1 || !editorExecutionBudget.permitsFrame(ordinal, frame->frameIndex, key->viewportId))
        return GLX_RR_E_UNAVAILABLE;
    if (r.result != GLX_RR_OK) return r.result;
    if (!r.target || unityHost.fence->GetCompletedValue() < r.target) return GLX_RR_E_PENDING;

    if (editorExecutionBudget.userOptIn()) {
        auto& host = *editorGenerations;
        EditorExecutionSlot* slot = nullptr;
        for (auto& candidateSlot : editorExecSlots)
            if (!candidateSlot.inUse) { slot = &candidateSlot; break; }
        if (!slot) {
            for (auto& candidateSlot : editorExecSlots)
                if (candidateSlot.frameReceiptRead && !candidateSlot.unsafe) { slot = &candidateSlot; break; }
        }
        if (!slot) return GLX_RR_E_PENDING;
        n4::BootstrapIds ids{};
        GlxRRResult status;
        if (!a.handle) {
            status = host.prepareFirst(key->deviceGeneration, key->resourceGeneration, r.viewport, *frame, a.handle, ids);
        } else {
            // Bootstrap allocation and its first evaluate must reach the command stream before later submits.
            if (!host.firstEvaluationRecorded()) return GLX_RR_E_PENDING;
            status = host.submit(key->deviceGeneration, a.handle, key->resourceGeneration, *frame, ids.evaluate);
        }
        if (status != GLX_RR_OK) return status;
        *slot = EditorExecutionSlot{};
        slot->inUse = true;
        slot->sdk = a.sdk;
        slot->handle = a.handle;
        slot->sdkViewport = a.handle;
        slot->ordinal = ordinal;
        slot->frameIndex = frame->frameIndex;
        slot->tickets = {ids.create, ids.allocate};
        slot->evaluate = ids.evaluate;
        a.tickets = {ids.create, ids.allocate};
        a.evaluate = ids.evaluate;
        *handle = a.handle;
        *create = ids.create;
        *allocate = ids.allocate;
        *evaluate = ids.evaluate;
        *batchEvent = unityHost.eventId + editorAllocationEvent;
        *boundaryEvent = unityHost.eventId + editorPostBoundaryEvent;
        *callback = editorAllocationRenderEvent;
        return GLX_RR_OK;
    }

    n4::BootstrapIds ids{};
    auto& host = *editorGenerations;
    if (!a.handle) {
        const auto status = host.prepareFirst(key->deviceGeneration, key->resourceGeneration, r.viewport, *frame, a.handle, ids);
        if (status != GLX_RR_OK) return status;
    } else {
        if (!a.frameReceiptRead) return GLX_RR_E_PENDING;
        if (a.frameOutcome != GLX_RR_OUTCOME_SUCCESS) return GLX_RR_E_UNAVAILABLE;
        const auto status = host.submit(key->deviceGeneration, a.handle, key->resourceGeneration, *frame, ids.evaluate);
        if (status != GLX_RR_OK) return status;
        a.started = a.frameReceiptRead = a.infoQueueReported = false;
        a.target = a.boundary = 0;
        a.frameOutcome = GLX_RR_OUTCOME_NOT_SUBMITTED;
    }
    *handle = a.handle;
    *create = a.tickets.create = ids.create;
    *allocate = a.tickets.allocate = ids.allocate;
    *evaluate = a.evaluate = ids.evaluate;
    a.ordinal = ordinal;
    a.frameIndex = frame->frameIndex;
    *batchEvent = unityHost.eventId + editorAllocationEvent;
    *boundaryEvent = unityHost.eventId + editorPostBoundaryEvent;
    *callback = editorAllocationRenderEvent;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_prepare_frame_control(const GlxRRGenerationKey* key,
    int32_t registrationTicket, const GlxRRFrameDesc* frame, uint32_t* handle, int32_t* create, int32_t* allocate, int32_t* evaluate,
    int32_t* batchEvent, int32_t* boundaryEvent, GlxRRRenderEventFunc* callback)
{
    Guard lock;
    if (handle) *handle = 0;
    if (create) *create = 0;
    if (allocate) *allocate = 0;
    if (evaluate) *evaluate = 0;
    if (batchEvent) *batchEvent = -1;
    if (boundaryEvent) *boundaryEvent = -1;
    if (callback) *callback = nullptr;
    const auto& r = editorRegistration;
    auto& a = editorAllocation;
    if (!handle || !create || !allocate || !evaluate || !batchEvent || !boundaryEvent || !callback || !frame ||
        !editorRegistrationMatches(key, registrationTicket) || !r.frameControl()) return GLX_RR_E_INVALID_ARG;
    const auto device = editorPresentDevice(key->deviceGeneration);
    if (device != GLX_RR_OK) return device;
    if (a.unsafe || a.cancelled || a.retiring || a.release || !session.bound || editorSdk.end.id >= 0 ||
        editorPresent::state() != 1 || (a.handle && a.motionFrames >= r.motionFrameLimit)) return GLX_RR_E_UNAVAILABLE;
    if (r.result != GLX_RR_OK) return r.result;
    const auto complete = unityHost.fence->GetCompletedValue();
    if (complete == UINT64_MAX) return GLX_RR_E_DEVICE;
    if (!r.target || complete < r.target) return GLX_RR_E_PENDING;
    n4::BootstrapIds ids{};
    auto& host = *editorGenerations;
    if (!a.handle) {
        const auto status = host.prepareFirst(key->deviceGeneration, key->resourceGeneration, r.viewport, *frame, a.handle, ids);
        if (status != GLX_RR_OK) return status;
    } else {
        if (!a.frameReceiptRead || complete < a.boundary) return GLX_RR_E_PENDING;
        if (a.frameOutcome != GLX_RR_OUTCOME_SPATIAL_FALLBACK || frame->frameIndex <= a.frameIndex)
            return GLX_RR_E_INVALID_ARG;
        const auto status = host.submit(key->deviceGeneration, a.handle, key->resourceGeneration, *frame, ids.evaluate);
        if (status != GLX_RR_OK) return status;
        a.previousBoundary = a.boundary;
        a.target = a.boundary = 0;
        a.started = a.frameReceiptRead = a.infoQueueReported = false;
        a.frameOutcome = GLX_RR_OUTCOME_NOT_SUBMITTED;
    }
    if (r.motionFrameLimit) ++a.motionFrames;
    *handle = a.handle;
    *create = a.tickets.create = ids.create;
    *allocate = a.tickets.allocate = ids.allocate;
    *evaluate = a.evaluate = ids.evaluate;
    a.frameIndex = frame->frameIndex;
    *batchEvent = unityHost.eventId + editorAllocationEvent;
    *boundaryEvent = unityHost.eventId + editorPostBoundaryEvent;
    *callback = editorAllocationRenderEvent;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_cancel_unhanded_execution(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, int32_t create, int32_t allocate, int32_t evaluate)
{
    Guard lock;
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    auto& a = editorAllocation;
    if (editorExecutionBudget.userOptIn()) {
        auto* slot = findEditorExecSlot(evaluate);
        if (!slot) return GLX_RR_E_INVALID_ARG;
        if (slot->started || slot->cancelled || slot->unsafe) return GLX_RR_E_UNAVAILABLE;
        const int32_t slotCreate = slot->tickets.create, slotAllocate = slot->tickets.allocate;
        const int32_t ids[]{slotCreate, slotAllocate, evaluate};
        GlxRRResult result;
        if (slotCreate) result = editorGenerations->cancelUnhandedInitial(*key, ids, _countof(ids));
        else result = editorGenerations->cancelGenerationBatch(*key, &evaluate, 1);
        if (result != GLX_RR_OK) return result;
        *slot = EditorExecutionSlot{};
        return GLX_RR_OK;
    }
    if (!editorRegistration.liveExecution() || !evaluate || create != a.tickets.create || allocate != a.tickets.allocate || evaluate != a.evaluate)
        return GLX_RR_E_INVALID_ARG;
    if (a.started || a.cancelled || a.unsafe || a.retiring) return GLX_RR_E_UNAVAILABLE;
    GlxRRResult result;
    if (create) {
        const int32_t ids[]{create, allocate, evaluate};
        result = editorGenerations->cancelUnhandedInitial(*key, ids, _countof(ids));
    } else result = editorGenerations->cancelGenerationBatch(*key, &evaluate, 1);
    if (result == GLX_RR_OK) a.cancelled = true;
    return result;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_stop_execution_intake(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, uint32_t ordinal, int32_t evaluate)
{
    Guard lock;
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    auto& a = editorAllocation;
    if (editorExecutionBudget.userOptIn()) {
        auto* slot = findEditorExecSlot(evaluate);
        if (!slot || slot->cancelled) return GLX_RR_E_INVALID_ARG;
        if (a.retiring) return GLX_RR_OK;
        const auto stopped = editorGenerations->beginRetirement(key->deviceGeneration, handle, key->resourceGeneration);
        if (stopped == GLX_RR_OK) a.retiring = true;
        return stopped;
    }
    if (!editorRegistration.liveExecution() || a.cancelled || !evaluate || evaluate != a.evaluate || ordinal != a.ordinal)
        return GLX_RR_E_INVALID_ARG;
    if (a.retiring) return GLX_RR_OK;
    const auto stopped = editorGenerations->beginRetirement(key->deviceGeneration, handle, key->resourceGeneration);
    if (stopped == GLX_RR_OK) a.retiring = true;
    return stopped;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_execution_result(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, uint32_t ordinal, uint32_t frame, int32_t evaluate,
    uint64_t* target, uint64_t* boundary, uint64_t* completed, GlxRRExecutionOutcome* outcome,
    int32_t* failure, uint32_t* sdkCalled, int32_t* sdkResult)
{
    EditorInfoQueueReport report;
    Guard lock;
    if (!target || !boundary || !completed || !outcome || !failure || !sdkCalled || !sdkResult) return GLX_RR_E_INVALID_ARG;
    *target = *boundary = *completed = 0;
    *outcome = GLX_RR_OUTCOME_NOT_SUBMITTED;
    *failure = 0;
    *sdkCalled = 0;
    *sdkResult = -1;
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    auto& a = editorAllocation;
    if (editorExecutionBudget.userOptIn()) {
        auto* slot = findEditorExecSlot(evaluate);
        if (!slot || slot->cancelled) return GLX_RR_E_INVALID_ARG;
        auto& s = *slot;
        if (s.unsafe) return record({GLX_RR_E_DEVICE, "execution slot did not establish safe state"});
        if (!s.boundary) return GLX_RR_E_PENDING;
        const auto done = unityHost.fence->GetCompletedValue();
        if (done == UINT64_MAX) return GLX_RR_E_DEVICE;
        if (done < s.boundary) return GLX_RR_E_PENDING;
        n4::EvaluationReceipt receipt{};
        const auto receiptResult = editorGenerations->evaluationReceipt(*key, handle, s.frameIndex, s.evaluate, receipt);
        if (receiptResult != GLX_RR_OK) return receiptResult;
        if (receipt.target != s.target || receipt.completed < s.boundary || receipt.result.outcome != s.frameOutcome ||
            (s.frameOutcome == GLX_RR_OUTCOME_SUCCESS && receipt.sdkResult != int32_t(sl::Result::eOk))) return GLX_RR_E_INTERNAL;
        *target = receipt.target;
        *boundary = s.boundary;
        *completed = receipt.completed;
        *outcome = receipt.result.outcome;
        *failure = receipt.result.code;
        *sdkCalled = receipt.sdkResult.has_value() ? 1u : 0u;
        *sdkResult = receipt.sdkResult.value_or(-1);
        s.frameReceiptRead = true;
        return GLX_RR_OK;
    }
    if (!editorRegistration.liveExecution() || !evaluate || evaluate != a.evaluate || ordinal != a.ordinal || frame != a.frameIndex)
        return GLX_RR_E_INVALID_ARG;
    if (a.cancelled) {
        const auto done = unityHost.fence->GetCompletedValue();
        if (a.unsafe || done == UINT64_MAX) return GLX_RR_E_DEVICE;
        if (!a.boundary || done < a.boundary) return GLX_RR_E_PENDING;
        *target = *boundary = a.boundary;
        *completed = done;
        *outcome = GLX_RR_OUTCOME_QUEUE_FAILED;
        *failure = GLX_RR_E_UNAVAILABLE;
        return GLX_RR_OK;
    }
    const auto fence = editorAllocationFence(report);
    if (fence != GLX_RR_OK) return fence;
    n4::EvaluationReceipt receipt{};
    const auto result = editorGenerations->evaluationReceipt(*key, handle, frame, evaluate, receipt);
    if (result != GLX_RR_OK) return result;
    if (receipt.target != a.target || receipt.completed < a.boundary || receipt.result.outcome != a.frameOutcome ||
        (a.frameOutcome == GLX_RR_OUTCOME_SUCCESS && receipt.sdkResult != int32_t(sl::Result::eOk))) return GLX_RR_E_INTERNAL;
    *target = receipt.target;
    *boundary = a.boundary;
    *completed = receipt.completed;
    *outcome = receipt.result.outcome;
    *failure = receipt.result.code;
    *sdkCalled = receipt.sdkResult.has_value() ? 1 : 0;
    *sdkResult = receipt.sdkResult.value_or(-1);
    a.frameReceiptRead = true;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_cancel_unhanded_frame_control(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, int32_t create, int32_t allocate, int32_t evaluate)
{
    Guard lock;
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    auto& a = editorAllocation;
    if (!editorRegistration.frameControl() || !create || !allocate || !evaluate || create != a.tickets.create ||
        allocate != a.tickets.allocate || evaluate != a.evaluate) return GLX_RR_E_INVALID_ARG;
    if (a.started || a.cancelled || a.unsafe) return GLX_RR_E_UNAVAILABLE;
    const int32_t ids[]{create, allocate, evaluate};
    const auto result = editorGenerations->cancelUnhandedInitial(*key, ids, _countof(ids));
    if (result == GLX_RR_OK) a.cancelled = true;
    return result;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_frame_control_result(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, uint32_t frame, int32_t evaluate, uint64_t* target, uint64_t* boundary,
    uint64_t* completed, GlxRRExecutionOutcome* outcome, int32_t* failure, uint32_t* sdkCalled)
{
    EditorInfoQueueReport report;
    Guard lock;
    if (!target || !boundary || !completed || !outcome || !failure || !sdkCalled) return GLX_RR_E_INVALID_ARG;
    *target = *boundary = *completed = 0;
    *outcome = GLX_RR_OUTCOME_NOT_SUBMITTED;
    *failure = 0;
    *sdkCalled = 0;
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    auto& a = editorAllocation;
    if (!editorRegistration.frameControl() || frame != a.frameIndex || evaluate != a.evaluate) return GLX_RR_E_INVALID_ARG;
    if (a.cancelled) {
        const auto done = unityHost.fence->GetCompletedValue();
        if (a.unsafe || done == UINT64_MAX) return GLX_RR_E_DEVICE;
        if (!a.boundary || done < a.boundary) return GLX_RR_E_PENDING;
        *target = *boundary = a.boundary;
        *completed = done;
        *outcome = GLX_RR_OUTCOME_QUEUE_FAILED;
        *failure = GLX_RR_E_UNAVAILABLE;
        return GLX_RR_OK;
    }
    const auto fence = editorAllocationFence(report);
    if (fence != GLX_RR_OK) return fence;
    n4::EvaluationReceipt receipt{};
    const auto result = editorGenerations->evaluationReceipt(*key, handle, frame, evaluate, receipt);
    if (result != GLX_RR_OK) return result;
    if (receipt.target != a.target || receipt.completed < a.boundary || receipt.sdkResult) return GLX_RR_E_INTERNAL;
    *target = receipt.target;
    *boundary = a.boundary;
    *completed = receipt.completed;
    *outcome = receipt.result.outcome;
    *failure = receipt.result.code;
    a.frameReceiptRead = true;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_cancel_unhanded_allocation(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, const GlxRRAllocationTickets* tickets)
{
    Guard lock;
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    auto& a = editorAllocation;
    if (!editorRegistration.allocationOnly() || !tickets || tickets->create != a.tickets.create || tickets->allocate != a.tickets.allocate)
        return GLX_RR_E_INVALID_ARG;
    if (a.started || a.cancelled || a.unsafe) return GLX_RR_E_UNAVAILABLE;
    const auto cancelled = editorGenerations->cancelUnhandedAllocation(*key, *tickets);
    if (cancelled == GLX_RR_OK) a.cancelled = true;
    return cancelled;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_cancelled_allocation_result(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, const GlxRRAllocationTickets* tickets, uint64_t* target, uint64_t* completed)
{
    Guard lock;
    if (!target || !completed) return GLX_RR_E_INVALID_ARG;
    *target = *completed = 0;
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    const auto& a = editorAllocation;
    if (!editorRegistration.allocationOnly() || !tickets || !a.cancelled || a.started || a.release || tickets->create != a.tickets.create ||
        tickets->allocate != a.tickets.allocate) return GLX_RR_E_INVALID_ARG;
    *target = a.boundary;
    *completed = unityHost.fence->GetCompletedValue();
    if (a.unsafe || *completed == UINT64_MAX) return GLX_RR_E_DEVICE;
    return *target && *completed >= *target ? GLX_RR_OK : GLX_RR_E_PENDING;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_allocation_result(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, int32_t allocationTicket, uint64_t* target, uint64_t* boundary,
    uint64_t* completed, int32_t* sdkResult, int32_t* sdkCode)
{
    EditorInfoQueueReport report;
    Guard lock;
    if (!target || !boundary || !completed || !sdkResult || !sdkCode) return GLX_RR_E_INVALID_ARG;
    *target = *boundary = *completed = 0;
    *sdkResult = GLX_RR_E_PENDING;
    *sdkCode = -1;
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    const auto& a = editorAllocation;
    if (!editorRegistration.allocationOnly() || allocationTicket != a.tickets.allocate) return GLX_RR_E_INVALID_ARG;
    *target = a.target;
    *boundary = a.boundary;
    *completed = unityHost.fence->GetCompletedValue();
    const auto fence = editorAllocationFence(report, completed);
    if (fence == GLX_RR_OK) { *sdkResult = a.sdk.code; *sdkCode = a.sdk.slCode; }
    return fence;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_prepare_allocation_release(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, int32_t* releaseTicket, int32_t* releaseEvent, GlxRRRenderEventFunc* callback)
{
    EditorInfoQueueReport retirementReport;
    EditorInfoQueueReport report;
    Guard lock;
    if (releaseTicket) *releaseTicket = 0;
    if (releaseEvent) *releaseEvent = -1;
    if (callback) *callback = nullptr;
    if (!releaseTicket || !releaseEvent || !callback) return GLX_RR_E_INVALID_ARG;
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    auto& a = editorAllocation;
    if (a.release) return GLX_RR_E_UNAVAILABLE;
    if (editorExecutionBudget.userOptIn()) {
        if (editorExecSlotsPending()) return GLX_RR_E_PENDING;
        const auto done = unityHost.fence->GetCompletedValue();
        if (done == UINT64_MAX) return GLX_RR_E_DEVICE;
        const auto needed = (std::max)(editorLastExecutionBoundary, a.boundary);
        if (needed && done < needed) return GLX_RR_E_PENDING;
    } else if (editorRegistration.liveExecution() && a.cancelled && !a.tickets.create) {
        const auto done = unityHost.fence->GetCompletedValue();
        if (a.unsafe || done == UINT64_MAX) return GLX_RR_E_DEVICE;
        if (!a.boundary || done < a.boundary) return GLX_RR_E_PENDING;
    } else {
        const auto fence = editorAllocationFence(report);
        if (fence != GLX_RR_OK) return fence;
    }
    auto& host = *editorGenerations;
    if (!a.retiring) {
        const auto retirement = host.beginRetirement(key->deviceGeneration, handle, key->resourceGeneration);
        if (retirement != GLX_RR_OK) return retirement;
        a.retiring = true;
    }
    const auto released = host.destroy(key->deviceGeneration, handle, key->resourceGeneration, a.release);
    if (released != GLX_RR_OK) return released;
    *releaseTicket = a.release;
    *releaseEvent = unityHost.eventId + editorReleaseEvent;
    *callback = editorAllocationRenderEvent;
    beginEditorReleaseInfoQueue(editorRegistration.key, registrationTicket, a.release, a.sdkViewport, retirementReport);
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_allocation_release_receipt(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, int32_t releaseTicket, GlxRRReleaseReceipt* receipt)
{
    Guard lock;
    if (!receipt) return GLX_RR_E_INVALID_ARG;
    *receipt = {};
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    if (!releaseTicket || releaseTicket != editorAllocation.release) return GLX_RR_E_INVALID_ARG;
    if (editorAllocation.unsafe) return GLX_RR_E_DEVICE;
    const auto result = editorGenerations->receipt(key->deviceGeneration, handle, key->resourceGeneration, releaseTicket, receipt);
    if (result == GLX_RR_OK && editorReleaseInfoQueueWindow.matches(*key, registrationTicket, releaseTicket))
        editorReleaseInfoQueueWindow.fences = *receipt;
    return result;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_editor_host_ack_allocation_retired(const GlxRRGenerationKey* key,
    int32_t registrationTicket, uint32_t handle, int32_t releaseTicket)
{
    EditorInfoQueueReport retirementReport;
    Guard lock;
    const auto status = editorAllocationIdentity(key, registrationTicket, handle);
    if (status != GLX_RR_OK) return status;
    if (!releaseTicket || releaseTicket != editorAllocation.release ||
        !editorGenerations->acknowledge(key->deviceGeneration, handle, key->resourceGeneration, releaseTicket)) return GLX_RR_E_INVALID_ARG;
    editorRegistration = {};
    editorAllocation = {};
    clearEditorExecutionSlots();
    if (editorReleaseInfoQueueWindow.matches(*key, registrationTicket, releaseTicket)) {
        finishEditorReleaseInfoQueue(retirementReport, EditorReleaseInfoQueueEnd::Acknowledged);
        setEditorReleaseInfoQueueLogger(retirementReport);
    }
    return GLX_RR_OK;
}
#endif

#ifdef GLX_RR_UNITY_HOST_WITNESS
static void UNITY_INTERFACE_API registerRenderBuffersOnUnityThread(int eventId, void* data) noexcept
{
    Guard lock;
    auto& r = registrationWitness;
    auto& h = unityHost;
    auto& w = witness;
    if (eventId != h.eventId + registerLeaseEvent || !r.token || r.result != GLX_RR_E_PENDING ||
        reinterpret_cast<intptr_t>(data) != r.token) return;
    r.result = GLX_RR_E_DEVICE;
    UnityGraphicsD3D12RecordingState state{};
    n4::ComPtr<IUnknown> deviceId, listId, queueId;
    auto* queue = h.d3d ? h.d3d->GetCommandQueue() : nullptr;
    if (h.stopped || h.generation != r.key.deviceGeneration || !h.device || !h.fence || !queue ||
        h.d3d->GetDevice() != h.device.Get() || h.d3d->GetFrameFence() != h.fence.Get() ||
        !h.d3d->GetNextFrameFenceValue() || h.fence->GetCompletedValue() == UINT64_MAX ||
        FAILED(h.device->GetDeviceRemovedReason()) || !h.d3d->CommandRecordingState(&state) ||
        !state.commandList || state.commandList->GetType() != D3D12_COMMAND_LIST_TYPE_DIRECT ||
        FAILED(h.device->QueryInterface(IID_PPV_ARGS(deviceId.GetAddressOf()))) ||
        FAILED(queue->GetDevice(IID_PPV_ARGS(queueId.GetAddressOf()))) ||
        FAILED(state.commandList->GetDevice(IID_PPV_ARGS(listId.GetAddressOf()))) ||
        deviceId.Get() != queueId.Get() || deviceId.Get() != listId.Get()) return;
    ID3D12Resource* trusted[n3::fallback + 1]{};
    r.result = GLX_RR_E_INVALID_ARG;
    for (unsigned i = 1; i <= n3::fallback; ++i) {
        if (!r.buffers[i]) continue;
        trusted[i] = h.d3d->TextureFromRenderBuffer(r.buffers[i]);
        if (!trusted[i] || reinterpret_cast<uintptr_t>(trusted[i]) != r.slots[i].nativeResource) return;
    }
    if (!w.host) {
        w.host.emplace();
        r.result = w.host->bind(h.generation, *h.device.Get(), *h.fence.Get());
        if (r.result != GLX_RR_OK) { w.host.reset(); return; }
    }
    r.result = w.host->registerGeneration(h.generation, r.key.resourceGeneration, r.viewport,
        r.buffers[GLX_RR_SEMANTIC_SSS] != nullptr, r.slots, trusted, r.allocationOnly ?
            n4::RegistrationStorage::UnityAllocationOnly : n4::RegistrationStorage::UnityLifetimeDiagnostic);
    if (r.result != GLX_RR_OK) return;
    w.unityAllocation = r.allocationOnly;
    w.generation = r.key.resourceGeneration;
    w.handle = 0;
    w.frameFence = w.releaseFence = w.list = 0;
    w.rejected = 0; w.sameList = true; w.fault = w.receiptSeen = false;
    std::memset(w.callbacks, 0, sizeof(w.callbacks));
}

extern "C" GLX_RR_API GlxRRRenderEventFunc GLX_RR_CALL glx_rr_test_stage_render_buffer_lease(const GlxRRGenerationKey* key,
    const GlxRRViewportDesc* viewport, const GlxRRResourceDesc* resources, const UnityRenderBuffer* buffers, uint32_t count,
    int32_t allocationOnly, int32_t* eventBase, int32_t* eventId, int32_t* token, GlxRRRenderEventFunc* releaseCallback)
{
    Guard lock;
    if (!eventBase || !eventId || !token || !releaseCallback) return nullptr;
    *eventBase = *eventId = *token = 0;
    *releaseCallback = nullptr;
    auto& h = unityHost;
    if (!buffers || registrationWitness.token || lastRegistrationWitnessToken == INT32_MAX || h.stopped || !h.d3d ||
        !h.d3d->TextureFromRenderBuffer || !h.device || !h.fence || !validGenerationKey(key) ||
        h.generation != key->deviceGeneration || (witness.host && !witness.host->canShutdown(h.generation))) return nullptr;
    RegistrationWitness next{};
    if (validateResourceRegistration(key, viewport, resources, count, next.slots) != GLX_RR_OK) return nullptr;
    for (unsigned i = 0; i < count; ++i) {
        if (!buffers[i]) return nullptr;
        next.buffers[resources[i].semantic] = buffers[i];
    }
    next.key = *key;
    next.viewport = *viewport;
    next.allocationOnly = allocationOnly == 1;
    next.token = ++lastRegistrationWitnessToken;
    registrationWitness = next;
    *eventBase = h.eventId;
    *eventId = h.eventId + registerLeaseEvent;
    *token = next.token;
    *releaseCallback = generationWitnessEvent;
    return registerRenderBuffersOnUnityThread;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_test_shutdown_result(uint64_t deviceGeneration, int32_t ticket, uint32_t* calls)
{
    Guard lock;
    if (!calls) return GLX_RR_E_INVALID_ARG;
    *calls = 0;
    if (!witness.host || deviceGeneration != unityHost.generation || ticket <= 0 || ticket != witness.shutdownTicket)
        return GLX_RR_E_INVALID_ARG;
    if (unityHost.stopped) return GLX_RR_E_DEVICE;
    *calls = witness.shutdownCallbacks;
    return *calls ? GLX_RR_OK : GLX_RR_E_PENDING;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_test_render_buffer_lease_result(const GlxRRGenerationKey* key, int32_t token)
{
    Guard lock;
    auto& r = registrationWitness;
    if (!validGenerationKey(key) || !token || token != r.token || key->deviceGeneration != r.key.deviceGeneration ||
        key->resourceGeneration != r.key.resourceGeneration || key->viewportId != r.key.viewportId) return GLX_RR_E_INVALID_ARG;
    const auto result = r.result;
    if (result != GLX_RR_E_PENDING) r = {};
    return result;
}

static GlxRRRenderEventFunc registerUnityLeaseWitness(uint64_t generation,
    const GlxRRResourceDesc* input, uint32_t count, int32_t* eventBase, int32_t* results,
    uint32_t* handle = nullptr, int32_t* tickets = nullptr)
{
    Guard lock;
    auto& h = unityHost;
    auto& w = witness;
    GlxRRResourceDesc descs[n3::fallback + 1]{};
    ID3D12Resource* trusted[n3::fallback + 1]{};
    if (!input || !eventBase || !results || count != _countof(descs) || h.stopped || !h.device || !h.fence) return nullptr;
    *eventBase = 0;
    if (!w.host) {
        w.host.emplace();
        if (w.host->bind(h.generation, *h.device.Get(), *h.fence.Get()) != GLX_RR_OK) return nullptr;
    }
    if (!w.host->canShutdown(h.generation)) return nullptr;
    std::memcpy(descs, input, sizeof(descs));
    for (unsigned i = 1; i < count; ++i)
        trusted[i] = reinterpret_cast<ID3D12Resource*>(descs[i].nativeResource);
    auto& source = descs[GLX_RR_SEMANTIC_INPUT_COLOR];
    auto& output = descs[n3::output];
    GlxRRViewportDesc v{sizeof(v), 42, source.width, source.height, output.width, output.height,
        GLX_RR_MODE_QUALITY, GLX_RR_PRESET_F, 1, 1};
    for (unsigned i = 0; i < 16; i += 5) v.worldToCameraView[i] = v.cameraViewToWorld[i] = 1;
    results[0] = w.host->registerGeneration(h.generation, generation, v, false, descs, trusted);
    if (results[0] != GLX_RR_E_INVALID_ARG) return nullptr;
    const bool allocationOnly = handle && tickets;
    if (allocationOnly) {
        *handle = 0;
        tickets[0] = tickets[1] = tickets[2] = 0;
    }
    results[1] = w.host->registerGeneration(h.generation, generation, v, false, descs, trusted, allocationOnly ?
        n4::RegistrationStorage::UnityAllocationOnly : n4::RegistrationStorage::UnityLifetimeDiagnostic);
    if (results[1] != GLX_RR_OK) return nullptr;
    GlxRRResourceDesc inputs[8]{};
    unsigned inputCount{};
    for (unsigned i = 1; i < GLX_RR_SEMANTIC_SSS; ++i)
        if (i != n3::output) inputs[inputCount++] = descs[i];
    GlxRRFrameDesc f{sizeof(f), v.viewportId, 1, 1, 1, {}, inputs, inputCount, descs[n3::fallback], output};
    auto& c = f.constants;
    for (unsigned i = 0; i < 16; i += 5)
        c.cameraViewToClip[i] = c.clipToCameraView[i] = c.prevClipToClip[i] = c.clipToPrevClip[i] = 1;
    c.cameraNear = .1f; c.cameraFar = 100; c.cameraFOV = c.aspectRatio = 1;
    c.cameraRight[0] = c.cameraUp[1] = c.cameraForward[2] = 1;
    c.mvecScaleX = c.mvecScaleY = 1; c.depthInverted = c.reset = 1;
    n4::BootstrapIds ids{};
    w.handle = 0;
    results[2] = w.host->prepareFirst(h.generation, generation, v, f, w.handle, ids);
    if (results[2] != GLX_RR_E_UNAVAILABLE || w.handle || ids.create || ids.allocate || ids.evaluate) return nullptr;
    if (allocationOnly) {
        const auto status = w.host->prepareAllocationOnly(h.generation, generation, v, f, w.handle, ids);
        if (status != GLX_RR_OK) return nullptr;
        *handle = w.handle;
        tickets[0] = ids.create;
        tickets[1] = ids.allocate;
        tickets[2] = ids.evaluate;
    }
    w.unityAllocation = allocationOnly;
    w.generation = generation;
    w.frameFence = w.releaseFence = w.list = 0;
    w.rejected = 0; w.sameList = true; w.fault = w.receiptSeen = false;
    std::memset(w.callbacks, 0, sizeof(w.callbacks));
    *eventBase = h.eventId;
    return generationWitnessEvent;
}

extern "C" GLX_RR_API GlxRRRenderEventFunc GLX_RR_CALL glx_rr_test_generation_register_lifetime(uint64_t generation,
    const GlxRRResourceDesc* input, uint32_t count, int32_t* eventBase, int32_t* results)
{
    return registerUnityLeaseWitness(generation, input, count, eventBase, results);
}

extern "C" GLX_RR_API GlxRRRenderEventFunc GLX_RR_CALL glx_rr_test_generation_register_allocation_lease(uint64_t generation,
    const GlxRRResourceDesc* input, uint32_t count, int32_t* eventBase, int32_t* results, uint32_t* handle, int32_t* tickets)
{
    if (!handle || !tickets) return nullptr;
    return registerUnityLeaseWitness(generation, input, count, eventBase, results, handle, tickets);
}

static GlxRRRenderEventFunc prepareGenerationWitness(uint64_t generation, int32_t* eventBase, uint32_t* handle,
    int32_t* tickets, bool allocationOnly)
{
    Guard lock;
    if (!eventBase || !handle || !tickets) return nullptr;
    *eventBase = 0; *handle = 0;
    tickets[0] = tickets[1] = tickets[2] = 0;
    n4::BootstrapIds ids{};
    if (prepareWitness(generation, ids, allocationOnly) != GLX_RR_OK) return nullptr;
    *eventBase = unityHost.eventId; *handle = witness.handle;
    tickets[0] = ids.create; tickets[1] = ids.allocate; tickets[2] = ids.evaluate;
    return generationWitnessEvent;
}

extern "C" GLX_RR_API GlxRRRenderEventFunc GLX_RR_CALL glx_rr_test_generation_prepare(uint64_t generation,
    int32_t* eventBase, uint32_t* handle, int32_t* tickets)
{
    return prepareGenerationWitness(generation, eventBase, handle, tickets, false);
}

extern "C" GLX_RR_API GlxRRRenderEventFunc GLX_RR_CALL glx_rr_test_generation_prepare_allocation_only(uint64_t generation,
    int32_t* eventBase, uint32_t* handle, int32_t* tickets)
{
    return prepareGenerationWitness(generation, eventBase, handle, tickets, true);
}

extern "C" GLX_RR_API int32_t GLX_RR_CALL glx_rr_test_generation_cancel(const int32_t* ids, uint32_t count)
{
    Guard lock;
    return witness.host && witness.host->cancel(unityHost.generation, ids, count);
}

extern "C" GLX_RR_API int32_t GLX_RR_CALL glx_rr_test_generation_stop(uint32_t handle, uint64_t generation)
{
    Guard lock;
    return witness.host && witness.host->beginRetirement(unityHost.generation, handle, generation) == GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_test_generation_release(uint32_t handle, uint64_t generation, int32_t* id)
{
    Guard lock;
    if (!id || !witness.host) return GLX_RR_E_INVALID_ARG;
    return witness.host->destroy(unityHost.generation, handle, generation, *id);
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_test_generation_arm_foreign_fence(int32_t ticket, uint64_t* completed)
{
    Guard lock;
    auto& w = witness;
    auto& h = unityHost;
    if (!completed) return GLX_RR_E_INVALID_ARG;
    *completed = 0;
    if (!w.host || h.stopped || !h.device || w.foreignFence || ticket <= 0) return GLX_RR_E_INVALID_ARG;
    if (FAILED(h.device->CreateFence(UINT64_MAX - 1, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(w.foreignFence.GetAddressOf()))))
        return GLX_RR_E_DEVICE;
    *completed = w.foreignFence->GetCompletedValue();
    w.foreignFenceTicket = ticket;
    return GLX_RR_OK;
}

extern "C" GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_test_generation_receipt(uint32_t handle, uint64_t generation,
    int32_t id, uint64_t* values, uint32_t count)
{
    Guard lock;
    auto& w = witness;
    if (!w.host || !values || count != 11) return GLX_RR_E_INVALID_ARG;
    const uint64_t current[]{w.frameFence, w.releaseFence, unityHost.fence ? unityHost.fence->GetCompletedValue() : 0,
        w.callbacks[1], w.callbacks[3], w.callbacks[5], w.callbacks[4], w.rejected, uint64_t(w.sameList),
        uint64_t(w.fault), uint64_t(session.module != nullptr)};
    std::memcpy(values, current, sizeof(current));
    const auto result = w.host->receipt(unityHost.generation, handle, generation, id);
    if (result == GLX_RR_OK) w.receiptSeen = true;
    return result;
}

extern "C" GLX_RR_API int32_t GLX_RR_CALL glx_rr_test_generation_ack(uint32_t handle, uint64_t generation, int32_t id)
{
    Guard lock;
    auto& w = witness;
    if (!w.host || !w.receiptSeen || w.host->receipt(unityHost.generation, handle, generation, id) != GLX_RR_OK) return 0;
    w.owners = {};
    return w.host->acknowledge(unityHost.generation, handle, generation, id) && w.host->canShutdown(unityHost.generation);
}
#endif

extern "C" GlxRRResult __cdecl glx_rr_host_diagnostics_v1(GlxRRHostDiagnosticsV1* out)
{
    if (!out || out->structSize != sizeof(*out)) return GLX_RR_E_INVALID_ARG;
    Guard lock;
#ifdef GLX_RR_UNITY_HOST
    auto snapshot = unityHost.diagnostics();
#else
    auto snapshot = sampleDeviceDiagnostics(nullptr, 0, false, E_PENDING);
#endif
    // Report actual texture owners even if they belong to an interrupted/older device epoch.
    // Unlike normal host queries, diagnostics never poll/reclaim or advance a lease.
#if defined(GLX_RR_DEV_HOST)
    snapshot.flags |= GLX_RR_DIAG_OWNERSHIP_AVAILABLE;
    if (editorGenerations) editorGenerations->writeOwnershipDiagnostics(snapshot);
#elif defined(GLX_RR_UNITY_HOST_WITNESS)
    snapshot.flags |= GLX_RR_DIAG_OWNERSHIP_AVAILABLE;
    if (witness.host) witness.host->writeOwnershipDiagnostics(snapshot);
#endif
    formatDeviceDiagnostics(snapshot);
    *out = snapshot;
    return GLX_RR_OK;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_get_host_device_generation(uint64_t* outGeneration)
{
    Guard lock;
    if (!outGeneration) return GLX_RR_E_INVALID_ARG;
    *outGeneration = 0;
#ifdef GLX_RR_UNITY_HOST
    const auto& h = unityHost;
    if (h.graphics) {
        if (h.graphics->GetRenderer() != kUnityGfxRendererD3D12) return GLX_RR_E_UNSUPPORTED;
        if (h.stopped || !h.d3d) return GLX_RR_E_DEVICE;
        if (!h.device || !h.fence) return GLX_RR_E_NOT_INITIALIZED;
        const auto completed = h.fence->GetCompletedValue();
        if (FAILED(h.device->GetDeviceRemovedReason()) || completed == UINT64_MAX)
            return GLX_RR_E_DEVICE;
#ifdef GLX_RR_DEV_HOST
        if (h.d3d->GetDevice() != h.device.Get() || h.d3d->GetFrameFence() != h.fence.Get()) return GLX_RR_E_DEVICE;
        if (!h.target || completed < h.target) return GLX_RR_E_PENDING;
#endif
        *outGeneration = h.generation;
        return GLX_RR_OK;
    }
#endif
    return GLX_RR_E_NOT_INITIALIZED;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_prepare_allocation_only(const GlxRRGenerationKey* key,
    const GlxRRFrameDesc* frame, uint32_t* outHandle, GlxRRAllocationTickets* outTickets)
{
    Guard lock;
    if (outHandle) *outHandle = 0;
    if (outTickets) *outTickets = {};
    if (!outHandle || !outTickets || !validGenerationKey(key) || !frame || frame->structSize != sizeof(*frame) ||
        frame->viewportId != key->viewportId || !frame->frameIndex) return GLX_RR_E_INVALID_ARG;
#ifdef GLX_RR_UNITY_HOST_WITNESS
    if (witness.host && witness.unityAllocation) {
        if (registrationWitness.token) return GLX_RR_E_PENDING;
        uint32_t handle{};
        n4::BootstrapIds ids{};
        const auto status = witness.host->prepareAllocationOnly(*key, *frame, handle, ids);
        if (status == GLX_RR_OK) {
            *outHandle = witness.handle = handle;
            *outTickets = {ids.create, ids.allocate};
        }
        return status;
    }
#endif
    return GLX_RR_E_NOT_INITIALIZED;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_prepare_shutdown(uint64_t deviceGeneration, int32_t* outTicket)
{
    Guard lock;
    if (!outTicket) return GLX_RR_E_INVALID_ARG;
    *outTicket = 0;
    if (!deviceGeneration) return GLX_RR_E_INVALID_ARG;
#ifdef GLX_RR_UNITY_HOST_WITNESS
    if (witness.host) {
        if (deviceGeneration != unityHost.generation) return GLX_RR_E_INVALID_ARG;
        if (registrationWitness.token) return GLX_RR_E_PENDING;
        const auto status = witness.host->prepareShutdown(deviceGeneration, *outTicket);
        if (status == GLX_RR_OK) witness.shutdownTicket = *outTicket;
        return status;
    }
#endif
    return GLX_RR_E_NOT_INITIALIZED;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_cancel_unhanded_batch(const GlxRRGenerationKey* key, const int32_t* ids, uint32_t count)
{
    Guard lock;
    if (!validGenerationKey(key) || !ids || !count || count > n4::SubmissionRing::capacity)
        return GLX_RR_E_INVALID_ARG;
#ifdef GLX_RR_UNITY_HOST_WITNESS
    if (witness.host) return witness.host->cancelGenerationBatch(*key, ids, count);
#endif
    return GLX_RR_E_NOT_INITIALIZED;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_begin_retirement(const GlxRRGenerationKey* key, uint32_t handle)
{
    Guard lock;
    if (!validGenerationKey(key)) return GLX_RR_E_INVALID_ARG;
#ifdef GLX_RR_UNITY_HOST_WITNESS
    if (witness.host) {
        if (!witness.host->matchesViewport(key->viewportId)) return GLX_RR_E_INVALID_ARG;
        return witness.host->beginRetirement(key->deviceGeneration, handle, key->resourceGeneration);
    }
#else
    (void)handle;
#endif
    return GLX_RR_E_NOT_INITIALIZED;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_prepare_release(const GlxRRGenerationKey* key, uint32_t handle, int32_t* outReleaseTicket)
{
    Guard lock;
    if (outReleaseTicket) *outReleaseTicket = 0;
    if (!outReleaseTicket || !validGenerationKey(key)) return GLX_RR_E_INVALID_ARG;
#ifdef GLX_RR_UNITY_HOST_WITNESS
    if (witness.host) {
        if (!witness.host->matchesViewport(key->viewportId)) return GLX_RR_E_INVALID_ARG;
        return witness.host->destroy(key->deviceGeneration, handle, key->resourceGeneration, *outReleaseTicket);
    }
#else
    (void)handle;
#endif
    return GLX_RR_E_NOT_INITIALIZED;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_get_release_receipt(const GlxRRGenerationKey* key, uint32_t handle,
    int32_t ticket, GlxRRReleaseReceipt* outReceipt)
{
    Guard lock;
    if (outReceipt) *outReceipt = {};
    if (!outReceipt || !validGenerationKey(key) || ticket <= 0)
        return GLX_RR_E_INVALID_ARG;
#ifdef GLX_RR_UNITY_HOST_WITNESS
    if (witness.host) {
        if (!witness.host->matchesViewport(key->viewportId)) return GLX_RR_E_INVALID_ARG;
        return witness.host->receipt(key->deviceGeneration, handle, key->resourceGeneration, ticket, outReceipt);
    }
#else
    (void)handle;
#endif
    return GLX_RR_E_NOT_INITIALIZED;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_ack_host_retired(const GlxRRGenerationKey* key, uint32_t handle, int32_t ticket)
{
    Guard lock;
    if (!validGenerationKey(key) || ticket <= 0) return GLX_RR_E_INVALID_ARG;
#ifdef GLX_RR_UNITY_HOST_WITNESS
    if (witness.host) {
        if (!witness.host->matchesViewport(key->viewportId) ||
            !witness.host->acknowledge(key->deviceGeneration, handle, key->resourceGeneration, ticket)) return GLX_RR_E_INVALID_ARG;
        witness.owners = {};
        return GLX_RR_OK;
    }
#else
    (void)handle;
#endif
    return GLX_RR_E_NOT_INITIALIZED;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_create_viewport(const GlxRRViewportDesc* d, uint32_t* handle, int32_t* id)
{
    if (handle) *handle = 0;
    return request(GLX_RR_EVENT_VIEWPORT_CREATE, 0, handle ? d : nullptr, id);
}
extern "C" GlxRRResult GLX_RR_CALL glx_rr_allocate_viewport(uint32_t handle, int32_t* id)
{
    return request(GLX_RR_EVENT_VIEWPORT_ALLOCATE, handle, nullptr, id);
}
extern "C" GlxRRResult GLX_RR_CALL glx_rr_destroy_viewport(uint32_t handle, int32_t* id)
{
    return request(GLX_RR_EVENT_VIEWPORT_RELEASE, handle, nullptr, id);
}
extern "C" GlxRRResult GLX_RR_CALL glx_rr_update_viewport(uint32_t handle, const GlxRRViewportDesc* d, int32_t* id)
{
    Guard lock;
    if (id) *id = 0;
    sl::DLSSDOptions o{};
    if (!id || !handle || !d || !options(*d, o)) return record(invalid);
    return record({GLX_RR_E_UNSUPPORTED, "UPDATE reserved; release/create/allocate required"});
}
extern "C" GlxRRRenderEventFunc GLX_RR_CALL glx_rr_get_render_event_func(void) { return nullptr; }

extern "C" GlxRRResult GLX_RR_CALL glx_rr_submit_frame(const GlxRRFrameDesc* frame, int32_t* id)
{
    Guard lock;
    if (id) *id = 0;
    if (!id || !frame || frame->structSize != sizeof(*frame) || !frame->viewportId || !frame->frameIndex ||
        !frame->resources || !frame->resourceCount) return record(n3::badFrame);
    // No queue or authoritative resource registry yet. Never infer generation from caller data.
    const auto s = ready();
    return record(s.code == GLX_RR_OK ? disconnected : s);
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_get_submission_result(int32_t id, GlxRRExecutionOutcome* outcome, int32_t* failure)
{
    Guard lock;
    if (outcome) *outcome = GLX_RR_OUTCOME_NOT_SUBMITTED;
    if (id <= 0 || !outcome || !failure) return record({GLX_RR_E_INVALID_ARG, "invalid submission query"});
    return record(disconnected); // No issued IDs; no pending or completed result.
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_get_last_error(char* buffer, uint32_t size)
{
    Guard lock;
    if (!buffer || !size) return GLX_RR_E_INVALID_ARG;
    const int n = last.slCode < 0 ? std::snprintf(buffer, size, "%s", last.reason) :
        std::snprintf(buffer, size, "%s (sl=%d)", last.reason, last.slCode);
    return n >= 0 && static_cast<uint32_t>(n) < size ? GLX_RR_OK : GLX_RR_E_INVALID_ARG;
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_get_optimal_settings(const GlxRRViewportDesc* d, uint32_t* w, uint32_t* h)
{
    Guard lock;
    sl::DLSSDOptions o{};
    if (!w || !h || w == h || !d || !options(*d, o)) return record(invalid);
    try {
        PFun_slDLSSDGetOptimalSettings* fn{};
        auto s = lookup("slDLSSDGetOptimalSettings", fn);
        if (s.code != GLX_RR_OK) return record(s);
        sl::DLSSDOptimalSettings result{};
        auto r = fn(o, result);
        if (r != sl::Result::eOk) return record(classify(r));
        if (!validAxis(result.optimalRenderWidth, result.renderWidthMin, result.renderWidthMax, o.outputWidth) ||
            !validAxis(result.optimalRenderHeight, result.renderHeightMin, result.renderHeightMax, o.outputHeight))
            return record({GLX_RR_E_STREAMLINE, "invalid optimal settings range"});
        *w = result.optimalRenderWidth;
        *h = result.optimalRenderHeight;
        return GLX_RR_OK;
    } catch (...) { return record({GLX_RR_E_INTERNAL, "optimal settings exception"}); }
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_get_optimal_settings_range(const GlxRRViewportDesc* d,
    uint32_t* w, uint32_t* h, uint32_t* minW, uint32_t* minH, uint32_t* maxW, uint32_t* maxH)
{
    Guard lock;
    sl::DLSSDOptions o{};
    if (!w || !h || !minW || !minH || !maxW || !maxH || !d || !options(*d, o)) return record(invalid);
    try {
        PFun_slDLSSDGetOptimalSettings* fn{};
        auto s = lookup("slDLSSDGetOptimalSettings", fn);
        if (s.code != GLX_RR_OK) return record(s);
        sl::DLSSDOptimalSettings result{};
        auto r = fn(o, result);
        if (r != sl::Result::eOk) return record(classify(r));
        if (!validAxis(result.optimalRenderWidth, result.renderWidthMin, result.renderWidthMax, o.outputWidth) ||
            !validAxis(result.optimalRenderHeight, result.renderHeightMin, result.renderHeightMax, o.outputHeight))
            return record({GLX_RR_E_STREAMLINE, "invalid optimal settings range"});
        *w = result.optimalRenderWidth;
        *h = result.optimalRenderHeight;
        *minW = result.renderWidthMin;
        *minH = result.renderHeightMin;
        *maxW = result.renderWidthMax;
        *maxH = result.renderHeightMax;
        return GLX_RR_OK;
    } catch (...) { return record({GLX_RR_E_INTERNAL, "optimal settings exception"}); }
}

extern "C" GlxRRResult GLX_RR_CALL glx_rr_get_state(uint32_t handle, uint64_t* bytes)
{
    Guard lock;
    if (!handle || !bytes) return record(invalid);
    auto s = ready();
    if (s.code != GLX_RR_OK) return record(s);
    const auto& v = session.active;
    if (v.handle != handle || !v.allocated) return record(invalid);
    try {
        PFun_slDLSSDGetState* fn{};
        s = lookup("slDLSSDGetState", fn);
        if (s.code != GLX_RR_OK) return record(s);
        sl::DLSSDState state{};
        auto r = fn(sl::ViewportHandle(v.desc.viewportId), state);
        if (r != sl::Result::eOk) return record(classify(r));
        *bytes = state.estimatedVRAMUsageInBytes;
        return GLX_RR_OK;
    } catch (...) { return record({GLX_RR_E_INTERNAL, "state query exception"}); }
}

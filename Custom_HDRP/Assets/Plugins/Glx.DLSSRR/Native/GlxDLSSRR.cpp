#include "GlxDLSSRR.h"
#include <Windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <cwctype>
#include <charconv>
#include <dxgi1_4.h>
#include <cwctype>
#include <wincrypt.h>
#include <wintrust.h>
#include <Softpub.h>
#include <bcrypt.h>
#include <cstddef>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <string>
#include <cmath>
#include <array>
#include <optional>
#include <utility>
#include <variant>
#include <wrl/client.h>
#include <sl.h>
#include <sl_dlss_d.h>
#ifdef GLX_RR_UNITY_HOST
#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D12.h"
#include "IUnityLog.h"
#endif

static_assert(sizeof(GlxRRViewportDesc) == 172 && offsetof(GlxRRViewportDesc, viewportId) == 4 &&
    offsetof(GlxRRViewportDesc, dlssMode) == 24 && offsetof(GlxRRViewportDesc, colorBuffersHDR) == 36 &&
    offsetof(GlxRRViewportDesc, worldToCameraView) == 44 && offsetof(GlxRRViewportDesc, cameraViewToWorld) == 108);

#if !defined(_M_X64)
#error C-ABI-01 requires Windows x64
#endif
static_assert(SL_VERSION_MAJOR == 2 && SL_VERSION_MINOR == 14 && SL_VERSION_PATCH == 16);
static_assert(sizeof(GlxRRResult) == 4 && sizeof(LUID) == 8);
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
// validation/B1/N0/Report.md: signed development set only. Check both trust
// and exact file identity; an arbitrary trusted publisher is not sufficient.
struct Binary { const wchar_t* name; const char* sha256; };
constexpr Binary binaries[] = {
    {L"sl.interposer.dll", "809fd5a595b52daa57288f7ac94843b28f06a7e8e99f3f5dea20cfd5fcec94d5"},
    {L"sl.common.dll", "0ebd09bd8fe3ed12b08a40d38554ea7a63ae51d5fdecc4a60b9daf785d9bba4f"},
    {L"sl.dlss_d.dll", "4097d001b6e4cc653d7ad95d82a62700b0ccd82e9ff7c0f4e55ee299a8fc2283"},
    {L"nvngx_dlssd.dll", "c81bbf920c5cc710ca07b304ba1994ab5f8b003892c8f1d07e411850480f2120"},
    {L"NvLowLatencyVk.dll", "2a77dc3e1c724b7eea5755be0ae7423752e79a2459fae72181a9f00e3507e5d6"}
};
constexpr auto feature = sl::kFeatureDLSS_RR;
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
    uint64_t target{}, adapterLuid{};
    uint32_t thread{}, accepted{}, rejected{};

    void stop() noexcept
    {
        stopped = true;
        d3d = nullptr;
        // No SDK or submitted resource work is allowed in this host build.
        device.Reset();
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
        return {GLX_RR_E_UNAVAILABLE, "Unity host ABI and Present gates not approved"};
    }

    bool observe(int id, uint64_t requestedGeneration) noexcept
    {
        if (stopped || !d3d || id != eventId || !requestedGeneration || requestedGeneration != generation || accepted)
            return false;
        UnityGraphicsD3D12RecordingState state{};
        auto* actual = d3d->GetDevice();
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
        target = next;
        const auto luid = actual->GetAdapterLuid();
        std::memcpy(&adapterLuid, &luid, sizeof(luid));
        thread = GetCurrentThreadId();
        return true;
    }
};
UnityDeviceHost unityHost;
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
    {
        Guard lock;
        auto& h = unityHost;
        if (!h.graphics) return;
        if (event == kUnityGfxDeviceEventShutdown || event == kUnityGfxDeviceEventBeforeReset) {
#ifdef GLX_RR_UNITY_HOST_WITNESS
            generationExit = stopGenerationWitness();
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

#ifdef GLX_RR_UNITY_HOST_WITNESS
void UNITY_INTERFACE_API unityHostWitness(int id, void* data) noexcept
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

bool trusted(HANDLE file, const wchar_t* path, const char* expected)
{
    LARGE_INTEGER size{};
    if (!GetFileSizeEx(file, &size) || size.QuadPart <= 0 || size.HighPart) return false;
    HANDLE mapping = CreateFileMappingW(file, nullptr, PAGE_READONLY, 0, 0, nullptr);
    if (!mapping) return false;
    auto bytes = static_cast<const BYTE*>(MapViewOfFile(mapping, FILE_MAP_READ, 0, 0, 0));
    BYTE hash[32];
    DWORD length = sizeof(hash);
    bool valid = bytes && CryptHashCertificate2(BCRYPT_SHA256_ALGORITHM, 0, nullptr,
        bytes, size.LowPart, hash, &length) && length == sizeof(hash);
    if (bytes) UnmapViewOfFile(bytes);
    CloseHandle(mapping);
    if (!valid) return false;
    constexpr char hex[] = "0123456789abcdef";
    for (BYTE b : hash)
        if (*expected++ != hex[b >> 4] || *expected++ != hex[b & 15]) return false;

    WINTRUST_FILE_INFO info{};
    info.cbStruct = sizeof(info);
    info.pcwszFilePath = path;
    info.hFile = file;
    WINTRUST_DATA data{};
    data.cbStruct = sizeof(data);
    data.dwUIChoice = WTD_UI_NONE;
    data.fdwRevocationChecks = WTD_REVOKE_WHOLECHAIN;
    data.dwUnionChoice = WTD_CHOICE_FILE;
    data.pFile = &info;
    data.dwStateAction = WTD_STATEACTION_VERIFY;
    GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    LONG result = WinVerifyTrust(nullptr, &action, &data);
    data.dwStateAction = WTD_STATEACTION_CLOSE;
    WinVerifyTrust(nullptr, &action, &data);
    return result == ERROR_SUCCESS;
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

Status start(const GlxRRInitDesc& d)
{
    auto& s = session;
    // Only the explicitly supplied local development ID is approved. Never default a missing ID to zero.
    if (!d.appId) return {GLX_RR_E_INVALID_ARG, "missing external App ID"};
    uint32_t appId{};
    const char* end = d.appId + strlen(d.appId);
    auto parsed = std::from_chars(d.appId, end, appId);
    if (parsed.ec != std::errc{} || parsed.ptr != end || appId != 0 || end - d.appId != 1 ||
        d.flags || d.logLevel > uint32_t(sl::LogLevel::eVerbose) ||
        !d.engineVersion || !*d.engineVersion || strlen(d.engineVersion) >= sizeof(s.engine) ||
        !MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, d.engineVersion, -1, nullptr, 0) ||
        !directory(d.pluginDir, s.directory) || (d.logDir && *d.logDir && !directory(d.logDir, s.logs)))
        return {GLX_RR_E_INVALID_ARG, "invalid local development configuration"};
    strcpy_s(s.engine, d.engineVersion);
    wchar_t path[MAX_PATH];
    for (size_t i = 0; i < _countof(binaries); ++i) {
        const auto& binary = binaries[i];
        swprintf_s(path, L"%ls\\%ls", s.directory, binary.name);
        if (GetModuleHandleW(binary.name)) return {GLX_RR_E_UNAVAILABLE, "plugin: already loaded outside session"};
        // Deny replacement and writes through shutdown, including delay-loaded dependencies.
        s.files[i] = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (s.files[i] == INVALID_HANDLE_VALUE || !trusted(s.files[i], path, binary.sha256)) {
            OutputDebugStringW(path);
            return {GLX_RR_E_UNAVAILABLE, s.files[i] == INVALID_HANDLE_VALUE ?
                "plugin: missing or unreadable" : "plugin: signature or SHA256 rejected"};
        }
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
    p.featuresToLoad = &feature;
    p.numFeaturesToLoad = 1;
    p.applicationId = appId;
    p.engine = sl::EngineType::eUnity;
    p.engineVersion = s.engine;
    p.renderAPI = sl::RenderAPI::eD3D12;
    p.flags = sl::PreferenceFlags::eDisableCLStateTracking | sl::PreferenceFlags::eUseManualHooking;
#if defined(GLX_RR_N3_UNITY_LIVE)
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
#ifdef GLX_RR_UNITY_HOST_WITNESS
        h.eventId = graphics->ReserveEventIDRange(1 + shutdownWitnessEvent);
#else
        h.eventId = graphics->ReserveEventIDRange(1);
#endif
    }
    graphics->RegisterDeviceEventCallback(unityHostEvent);
    unityHostEvent(kUnityGfxDeviceEventInitialize);
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
{
    IUnityGraphics* graphics{};
    {
        Guard lock;
        auto& h = unityHost;
        graphics = h.graphics;
#ifdef GLX_RR_UNITY_HOST_WITNESS
        stopGenerationWitness();
#endif
        h.stop();
        h.graphics = nullptr;
        h.interfaces = nullptr;
        h.eventId = -1;
    }
    if (graphics) graphics->UnregisterDeviceEventCallback(unityHostEvent);
}

#ifdef GLX_RR_UNITY_HOST_WITNESS
extern "C" GLX_RR_API GlxRRRenderEventFunc GLX_RR_CALL glx_rr_test_host_event(int32_t* id, uint64_t* generation)
{
    Guard lock;
    if (!id || !generation) return nullptr;
    auto& h = unityHost;
    *id = h.stopped ? -1 : h.eventId;
    *generation = h.generation;
    return h.stopped ? nullptr : unityHostWitness;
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

extern "C" GlxRRResult GLX_RR_CALL glx_rr_query_support(const GlxRRAdapterInfo* adapter, GlxRRSupport* out)
{
    Guard lock;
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

bool validResourceSlots(const GlxRRViewportDesc& v, unsigned tagCount, uint64_t generation,
    const GlxRRResourceDesc (&slots)[fallback + 1])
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
        const auto state = i == output ? D3D12_RESOURCE_STATE_UNORDERED_ACCESS :
            i == fallback ? D3D12_RESOURCE_STATE_COPY_SOURCE : D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
        if (r.semantic != i || !r.nativeResource || r.resourceGeneration != generation || r.dxgiFormat != formats[i] ||
            r.width != (full ? v.outputWidth : v.inputWidth) || r.height != (full ? v.outputHeight : v.inputHeight) ||
            r.optional || r.lifecycle != GLX_RR_LIFETIME_VALID_UNTIL_PRESENT || r.resourceState != state) return false;
        for (unsigned j = 1; j < i; ++j) if (r.nativeResource == slots[j].nativeResource) return false;
    }
    return true;
}

// Synthetic profile: exact entry states, one persistent set generation, SSS known externally.
Status snapshot(const Viewport& projected, const GlxRRFrameDesc& f, bool sss, uint64_t generation, Frame& out)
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
    if (!validResourceSlots(v, a.tagCount, generation, a.slots)) return badResource;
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

enum class RegistrationStorage { Typed, UnityLifetimeDiagnostic, UnityAllocationOnly };

struct TextureSet {
    uint64_t generation{};
    bool sss{};
    std::array<ComPtr<ID3D12Resource>, n3::fallback + 1> slots;
};

struct FrameWork {
    n3::Frame frame;
    TextureSet textures;
};

bool matchesUnityAllocationTexture(ID3D12Resource& texture, const GlxRRResourceDesc& desc)
{
    const auto actual = texture.GetDesc();
    const bool depth = desc.semantic == GLX_RR_SEMANTIC_DEPTH;
    return n3::matchesSyntheticTexture(texture, desc, false, true) &&
        depth == ((actual.Flags & D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL) != 0) &&
        (!depth || actual.Format == DXGI_FORMAT_R32_TYPELESS);
}

[[maybe_unused]] Status captureFrame(const Viewport& projected, const GlxRRFrameDesc& submitted,
    const TextureSet& registered, FrameWork& captured, bool allowTypelessOutput = false, bool unityAllocation = false)
{
    n3::Frame frame{};
    auto status = n3::snapshot(projected, submitted, registered.sss, registered.generation, frame);
    if (status.code != GLX_RR_OK) return status;
    for (unsigned i = 1; i <= n3::fallback; ++i) {
        const auto& owned = registered.slots[i];
        const auto& declared = frame.slots[i];
        if (static_cast<bool>(owned) != (declared.nativeResource != 0)) return n3::badResource;
        if (owned && !(unityAllocation ? matchesUnityAllocationTexture(*owned.Get(), declared) :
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

// The caller serializes ring operations. A claimed payload remains pinned until its one finish call.
class SubmissionRing {
public:
    static constexpr unsigned capacity = 16, resultCapacity = 32;
    SubmissionRing() = default;
    SubmissionRing(const SubmissionRing&) = delete;
    SubmissionRing& operator=(const SubmissionRing&) = delete;

    GlxRRResult enqueue(uint64_t frameEpoch, const Work& work, int32_t& outId)
    {
        outId = 0;
        const auto* command = std::get_if<ViewportCommand>(&work);
        if (frameEpoch <= closedThrough || std::holds_alternative<BootstrapWork>(work) ||
            (command && command->event != GLX_RR_EVENT_VIEWPORT_CREATE))
            return GLX_RR_E_INVALID_ARG;
        if (!accepting || lastIssued == INT32_MAX) return GLX_RR_E_UNAVAILABLE;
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
        if (!accepting || lastIssued > INT32_MAX - count) return GLX_RR_E_UNAVAILABLE;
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

    bool finish(int32_t id, n3::Result result, FencePoint recorded = {})
    {
        auto* slot = find(id);
        if (!slot || slot->state != State::Recording || !recorded.valid() || result.code == GLX_RR_E_PENDING ||
            result.outcome == GLX_RR_OUTCOME_QUEUED) return false;
        const auto event = eventOf(slot->ticket->work);
        const bool release = id == releaseId;
        if (!recorded.fence && (release || event == GLX_RR_EVENT_VIEWPORT_ALLOCATE || event == GLX_RR_EVENT_EVALUATE) &&
            (result.outcome == GLX_RR_OUTCOME_SUCCESS || result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK)) return false;
        if (release) releaseResult = result;
        publish(id, result);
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
    struct Completed { int32_t id{}; n3::Result value{}; };
    std::array<Slot, capacity> slots;
    std::array<Completed, resultCapacity> results;
    uint64_t closedThrough{};
    unsigned nextResult{};
    int32_t lastIssued{}, releaseId{};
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

    void publish(int32_t id, n3::Result value)
    {
        results[nextResult] = {id, value};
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
            (storage == RegistrationStorage::UnityAllocationOnly && descs[n3::output].dxgiFormat != DXGI_FORMAT_R16G16B16A16_FLOAT) ||
            !n3::validResourceSlots(viewport.desc, sss ? 10 : 9, generation, descs) || trusted[0] || descs[0].nativeResource)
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
            if (!(storage == RegistrationStorage::UnityAllocationOnly ? matchesUnityAllocationTexture(*resource, descs[i]) :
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
        const bool unityAllocation = storageKind == RegistrationStorage::UnityAllocationOnly;
        if (!textures.generation || stopping || !(storageKind == RegistrationStorage::Typed || (unityAllocation && allocationOnly)))
            return {GLX_RR_E_UNAVAILABLE, "resource generation not accepting frames"};
        return captureFrame(active, desc, textures, frame, false, unityAllocation);
    }

    bool beginRetirement(SubmissionRing& ring)
    {
        if (!textures.generation || stopping || !ring.beginRetirement(textures.generation, active)) return false;
        stopping = true;
        return true;
    }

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
        retiredGeneration = generation;
        active = {};
        textures = {};
        device.Reset();
        stopping = false;
        return true;
    }

private:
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

// Serialized by the Native host gate; public ABI and SDK execution are not connected yet.
class GenerationHost {
public:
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

    bool finish(uint64_t deviceGeneration, int32_t id, n3::Result result, const FencePoint& point)
    {
        if (!id || id != recording || poll(deviceGeneration) != GLX_RR_OK) return false;
        if (recordingEvent == GLX_RR_EVENT_VIEWPORT_RELEASE && releaseRequired && result.code == GLX_RR_OK)
            result = {GLX_RR_E_INTERNAL, GLX_RR_OUTCOME_NOT_SUBMITTED};
        if (point.fence.Get() != fence.Get() || !point.value || point.value == UINT64_MAX || point.value < lastFence ||
            !ring.finish(id, result, point)) {
            markDeviceLost();
            return false;
        }
        if (recordingEvent == GLX_RR_EVENT_VIEWPORT_RELEASE) releaseTarget = point.value;
        else lastWorkTarget = point.value;
        recording = 0;
        lastFence = point.value;
        if (result.code != GLX_RR_OK || result.outcome != GLX_RR_OUTCOME_SUCCESS) stopIntake();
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
    const GlxRRResourceDesc* resources, uint32_t count, GlxRRResourceDesc (&slots)[n3::fallback + 1])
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
        key->resourceGeneration, slots) ? GLX_RR_OK : GLX_RR_E_INVALID_ARG;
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
        if (FAILED(h.device->GetDeviceRemovedReason()) || h.fence->GetCompletedValue() == UINT64_MAX)
            return GLX_RR_E_DEVICE;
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

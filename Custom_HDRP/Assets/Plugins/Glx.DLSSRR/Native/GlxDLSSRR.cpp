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
#include <sl.h>
#include <sl_dlss_d.h>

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

extern "C" GlxRRResult GLX_RR_CALL glx_rr_init(const GlxRRInitDesc* desc)
{
    Guard lock;
    if (!desc || desc->structSize != sizeof(*desc) || session.initialized) return GLX_RR_E_INVALID_ARG;
    Status result;
    try { result = start(*desc); }
    catch (...) { result = {GLX_RR_E_INTERNAL, "initialization exception"}; }
    if (!session.initialized) release();
    return recordLifecycle(result);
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
    if (event == GLX_RR_EVENT_VIEWPORT_ALLOCATE && !current.allocated && options(current.desc, cmd.initial)) return ok;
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
} // namespace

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

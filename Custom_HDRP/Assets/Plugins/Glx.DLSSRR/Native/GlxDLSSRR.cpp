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
#include <sl.h>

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
struct Session {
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
    if (!session.initialized) return last;
    if (!session.bound) return last.code == GLX_RR_OK ? Status{GLX_RR_E_DEVICE, "device: not bound"} : last;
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
    return record(result);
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
            if (r != sl::Result::eOk) return record(classify(r));
        } catch (...) { return record({GLX_RR_E_INTERNAL, "shutdown exception"}); }
    }
    release();
    last = cold;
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
        if (FAILED(device->GetDeviceRemovedReason())) return record({GLX_RR_E_DEVICE, "device: removed"});
        session.luid = device->GetAdapterLuid();
        auto r = session.bind(device);
        session.bound = r == sl::Result::eOk;
        return record(classify(r));
    } catch (...) { return record({GLX_RR_E_INTERNAL, "device binding exception"}); }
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
    out->supported = result.code == GLX_RR_OK;
    out->result = result.code;
    if (result.slCode >= 0) sprintf_s(out->reason, "%s (sl=%d)", result.reason, result.slCode);
    else strcpy_s(out->reason, result.reason);
    return result.code;
}

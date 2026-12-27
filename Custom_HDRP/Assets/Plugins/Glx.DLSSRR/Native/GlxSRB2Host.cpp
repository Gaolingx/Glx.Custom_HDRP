// Standalone offline host preflight, or separately built B2 manual-hook SDK probe.
// DXGI proxy telemetry is not direct evidence of presentCommon().
#include <windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <wrl/client.h>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>

#ifndef GLX_SR_B2_SDK_PROBE
#include <d3dcompiler.h>
#endif

#ifdef GLX_SR_B2_SDK_PROBE
#include <array>
#include <bcrypt.h>
#include <cstdarg>
#include <cwchar>
#include <fcntl.h>
#include <io.h>
#include <string>
#include <sl.h>
#include <sl_security.h>
#ifdef GLX_SR_B2_PRESET_QUERY
#include <sl_dlss.h>
#endif
#endif

#if !defined(_M_X64) && !defined(__x86_64__)
#error GlxSRB2Host requires Windows x64
#endif

namespace {
using Microsoft::WRL::ComPtr;
constexpr DXGI_FORMAT kFormat = DXGI_FORMAT_R8G8B8A8_UNORM;
constexpr UINT kBuffers = 2;
constexpr DWORD kFenceTimeoutMs = 5000;

#ifdef GLX_SR_B2_SDK_PROBE
FILE* probeLog{};
PFun_slShutdown* shutdownProbe{};
bool gpuInFlight{};
#ifdef GLX_SR_B2_EVALUATE_CANDIDATE
bool srCleanupOutstanding{};
#endif

bool CanShutdownProbe()
{
#ifdef GLX_SR_B2_EVALUATE_CANDIDATE
    if (srCleanupOutstanding) return false;
#endif
    return !gpuInFlight;
}

void Report(FILE* stream, const char* format, ...)
{
    va_list args;
    va_start(args, format);
    std::vfprintf(stream, format, args);
    va_end(args);
    if (probeLog) {
        va_start(args, format);
        const int written = std::vfprintf(probeLog, format, args);
        va_end(args);
        if (written < 0 || std::fflush(probeLog) != 0) {
            std::fputs("probe log write failed\n", stderr);
            if (shutdownProbe && CanShutdownProbe()) shutdownProbe();
            std::exit(1);
        }
    }
}
#else
#define Report std::fprintf
#endif

// Do not unwind into destructors while GPU completion is unknown.
[[noreturn]] void ExitFailure()
{
#ifdef GLX_SR_B2_SDK_PROBE
    if (shutdownProbe && CanShutdownProbe()) {
        auto shutdown = shutdownProbe;
        shutdownProbe = nullptr;
        Report(stderr, "slShutdown after failure: result=%d\n", static_cast<int>(shutdown()));
    } else if (shutdownProbe) {
        Report(stderr, "slShutdown skipped: GPU completion or SR retirement unproven; terminating process\n");
    }
#endif
    std::exit(1);
}

[[noreturn]] void Fail(const char* detail)
{
    Report(stderr, "%s\n", detail);
    ExitFailure();
}

void Check(HRESULT hr, const char* operation)
{
    if (hr == S_OK) return; // In particular, a Present status is not a successful Present.
    Report(stderr, "%s: %s HRESULT=0x%08lX\n", operation,
           FAILED(hr) ? "failed" : "unexpected status", static_cast<unsigned long>(hr));
    ExitFailure();
}
#define HR(expr) Check((expr), #expr)

[[noreturn]] void Win32Fail(const char* operation)
{
    const DWORD error = GetLastError();
    Report(stderr, "%s: Win32 error=%lu\n", operation, error);
    ExitFailure();
}

#ifdef GLX_SR_B2_SDK_PROBE
static_assert(SL_VERSION_MAJOR == 2 && SL_VERSION_MINOR == 14 && SL_VERSION_PATCH == 16);
constexpr sl::Feature kFeature = sl::kFeatureDLSS;
// The startup build admits SDK-internal initialization, not viewport feature creation or evaluate.

struct PinnedFile { const wchar_t* name; const char* sha256; };
// SR-B2/Preflight-01/manifest.json: development candidate ONLY, not production or OTA.
constexpr PinnedFile kFiles[] = {
    {L"sl.interposer.dll", "809fd5a595b52daa57288f7ac94843b28f06a7e8e99f3f5dea20cfd5fcec94d5"},
    {L"sl.common.dll", "0ebd09bd8fe3ed12b08a40d38554ea7a63ae51d5fdecc4a60b9daf785d9bba4f"},
    {L"sl.dlss.dll", "5217b86377b60a805c7ecc6e7fa31870c4458fdb5b499aa36eb93c0aaa75a4c6"},
    {L"nvngx_dlss.dll", "90f2f70d4d48978e0314900e85ef2e74dc79113c0a4e6b9841a1e50a1bf2b940"},
    {L"WinPixEventRuntime.dll", "0b71e83dbe737c51ab7345541a4914790962e9a9466b74c4c076fc4920a66a65"},
    {L"NvLowLatencyVk.dll", "2a77dc3e1c724b7eea5755be0ae7423752e79a2459fae72181a9f00e3507e5d6"},
};

struct FileHandle {
    HANDLE value = INVALID_HANDLE_VALUE;
    ~FileHandle() { if (value != INVALID_HANDLE_VALUE) CloseHandle(value); }
    FileHandle() = default;
    FileHandle(const FileHandle&) = delete;
    FileHandle& operator=(const FileHandle&) = delete;
};

bool SamePath(const wchar_t* a, const wchar_t* b)
{
    return CompareStringOrdinal(a, -1, b, -1, TRUE) == CSTR_EQUAL;
}

std::wstring LocalPath(const wchar_t* argument)
{
    std::wstring path(argument);
    for (auto& c : path) if (c == L'/') c = L'\\';
    if (path.size() <= 3 || path.size() >= MAX_PATH || path[1] != L':' || path[2] != L'\\'
        || !((path[0] >= L'A' && path[0] <= L'Z') || (path[0] >= L'a' && path[0] <= L'z'))
        || GetDriveTypeW(path.substr(0, 3).c_str()) != DRIVE_FIXED)
        Fail("probe paths must be absolute paths on fixed local drives");
    for (size_t start = 3;;) {
        const auto end = path.find(L'\\', start);
        const auto component = path.substr(start, end == std::wstring::npos ? end : end - start);
        if (component.empty() || component.back() == L'.' || component.back() == L' '
            || component.find_first_of(L"<>:\"|?*") != std::wstring::npos)
            Fail("invalid probe path component");
        for (const auto c : component) if (c < 32) Fail("invalid probe path character");
        if (end == std::wstring::npos) break;
        start = end + 1;
    }
    return path;
}

std::wstring Child(const std::wstring& dir, const wchar_t* name)
{
    auto path = dir + L'\\' + name;
    if (path.size() >= MAX_PATH) Fail("probe child path too long");
    return path;
}

void OpenInput(FileHandle& handle, const std::wstring& path, bool directory, const char* detail)
{
    handle.value = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING,
                               FILE_FLAG_OPEN_REPARSE_POINT | (directory ? FILE_FLAG_BACKUP_SEMANTICS : 0), nullptr);
    BY_HANDLE_FILE_INFORMATION info{};
    wchar_t resolved[MAX_PATH + 4]{};
    if (handle.value == INVALID_HANDLE_VALUE || GetFileType(handle.value) != FILE_TYPE_DISK
        || !GetFileInformationByHandle(handle.value, &info)
        || (info.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT)
        || (!!(info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != directory)
        || (!directory && info.nNumberOfLinks != 1)) Fail(detail);
    const DWORD length = GetFinalPathNameByHandleW(handle.value, resolved, ARRAYSIZE(resolved), FILE_NAME_NORMALIZED);
    if (length <= 4 || length >= ARRAYSIZE(resolved) || std::wcsncmp(resolved, L"\\\\?\\", 4) != 0
        || !SamePath(resolved + 4, path.c_str())) Fail(detail);
}

uint32_t ReadAppId(const std::wstring& path)
{
    constexpr auto invalid = "AppID file must contain one approved positive decimal ID (no BOM; optional LF or CRLF)";
    FileHandle file;
    OpenInput(file, path, false, "cannot open the local AppID file safely");
    // Bound to INT32_MAX: pinned commonEntry.cpp reads this value back into a signed int.
    unsigned char bytes[13]{};
    DWORD size{};
    if (!ReadFile(file.value, bytes, sizeof(bytes), &size, nullptr) || size == sizeof(bytes)) Fail(invalid);
    if (size && bytes[size - 1] == '\n') {
        --size;
        if (size && bytes[size - 1] == '\r') --size;
    }
    uint64_t id{};
    if (!size || size > 10) Fail(invalid);
    for (DWORD i = 0; i < size; ++i) {
        if (bytes[i] < '0' || bytes[i] > '9') Fail(invalid);
        id = id * 10 + (bytes[i] - '0');
    }
    SecureZeroMemory(bytes, sizeof(bytes));
#ifdef GLX_SR_B2_DEV_APPID_ZERO
    // Development-phase deviation approved by the project owner: exactly "0" is accepted.
    if (size == 1 && id == 0) return 0;
#endif
    // Reject the pinned SDK's internal temporary/fallback ID (sl.api/internal.h).
    constexpr uint32_t kDisallowedTemporaryId = 100721531;
    if (!id || id > INT32_MAX || id == kDisallowedTemporaryId) Fail(invalid);
    return static_cast<uint32_t>(id);
}

void VerifyDirectory(const std::wstring& dir, bool sdkRoot)
{
    WIN32_FIND_DATAW data{};
    HANDLE scan = FindFirstFileW(Child(dir, L"*").c_str(), &data);
    if (scan == INVALID_HANDLE_VALUE) {
        if (!sdkRoot && GetLastError() == ERROR_FILE_NOT_FOUND) return;
        Win32Fail("enumerate probe directory");
    }
    unsigned seen{};
    do {
        if (!std::wcscmp(data.cFileName, L".") || !std::wcscmp(data.cFileName, L"..")) continue;
        unsigned i = 0;
        if (sdkRoot) {
            // The pinned SDK recognizes plugin filename prefixes and extensions case-sensitively.
            while (i < ARRAYSIZE(kFiles) && std::wcscmp(data.cFileName, kFiles[i].name) != 0) ++i;
        }
        if (!sdkRoot || i == ARRAYSIZE(kFiles) || (seen & (1u << i))
            || (data.dwFileAttributes & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_REPARSE_POINT)))
            Fail(sdkRoot ? "SDK root must contain exactly the six pinned files" : "logs directory must be empty");
        seen |= 1u << i;
    } while (FindNextFileW(scan, &data));
    if (GetLastError() != ERROR_NO_MORE_FILES) Win32Fail("enumerate probe directory");
    FindClose(scan);
    if (sdkRoot && seen != (1u << ARRAYSIZE(kFiles)) - 1) Fail("missing pinned SDK file");
}

void VerifyHash(HANDLE file, const char* expected)
{
    // BCrypt owns the hash object buffer on supported Windows versions.
    BCRYPT_ALG_HANDLE algorithm{};
    BCRYPT_HASH_HANDLE hash{};
    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, nullptr, 0) < 0
        || BCryptCreateHash(algorithm, &hash, nullptr, 0, nullptr, 0, 0) < 0)
        Fail("cannot initialize pinned SHA256 check");
    unsigned char buffer[64 * 1024];
    for (;;) {
        DWORD size{};
        if (!ReadFile(file, buffer, sizeof(buffer), &size, nullptr)) Win32Fail("read pinned SDK file");
        if (!size) break;
        if (BCryptHashData(hash, buffer, size, 0) < 0) Fail("cannot hash pinned SDK file");
    }
    unsigned char digest[32]{};
    if (BCryptFinishHash(hash, digest, sizeof(digest), 0) < 0) Fail("cannot finish pinned SHA256 check");
    BCryptDestroyHash(hash);
    BCryptCloseAlgorithmProvider(algorithm, 0);
    constexpr char hex[] = "0123456789abcdef";
    for (unsigned i = 0; i < sizeof(digest); ++i)
        if (hex[digest[i] >> 4] != expected[2 * i] || hex[digest[i] & 15] != expected[2 * i + 1])
            Fail("pinned SDK SHA256 mismatch");
    LARGE_INTEGER start{};
    if (!SetFilePointerEx(file, start, nullptr, FILE_BEGIN)) Win32Fail("rewind pinned SDK file");
}

void VerifyTrust(const std::wstring& path, HANDLE file)
{
    WINTRUST_FILE_INFO info{};
    info.cbStruct = sizeof(info);
    info.pcwszFilePath = path.c_str();
    info.hFile = file;
    WINTRUST_DATA trust{};
    trust.cbStruct = sizeof(trust);
    trust.dwUIChoice = WTD_UI_NONE;
    trust.fdwRevocationChecks = WTD_REVOKE_NONE;
    trust.dwUnionChoice = WTD_CHOICE_FILE;
    trust.pFile = &info;
    trust.dwStateAction = WTD_STATEACTION_VERIFY;
    trust.dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL;
    GUID policy = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    const LONG result = WinVerifyTrust(nullptr, &policy, &trust);
    trust.dwStateAction = WTD_STATEACTION_CLOSE;
    WinVerifyTrust(nullptr, &policy, &trust);
    if (result != ERROR_SUCCESS) Fail("pinned file Authenticode validation failed");
}

std::wstring ModulePath(HMODULE module)
{
    wchar_t path[MAX_PATH]{};
    const DWORD size = GetModuleFileNameW(module, path, ARRAYSIZE(path));
    if (!size || size >= ARRAYSIZE(path)) Fail("cannot verify module path");
    return LocalPath(path);
}

void RequireAbsent(const std::wstring& path)
{
    if (GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES || GetLastError() != ERROR_FILE_NOT_FOUND)
        Fail("override or redirection present, or its absence could not be confirmed");
}

void RejectOverrides()
{
    const auto executable = ModulePath(nullptr);
    RequireAbsent(executable + L".local");
    const auto bin = executable.substr(0, executable.find_last_of(L'\\'));
    RequireAbsent(Child(bin, L"sl.interposer.json"));
    // Pinned SDK supports these overrides even without a plugin configuration file.
    for (const auto name : {L"SL_ENABLE_CONSOLE_LOGGING", L"SL_LOG_LEVEL", L"SL_LOG_PATH", L"SL_LOG_NAME"}) {
        SetLastError(ERROR_SUCCESS);
        if (GetEnvironmentVariableW(name, nullptr, 0) || GetLastError() != ERROR_ENVVAR_NOT_FOUND)
            Fail("Streamline logging environment override present or unreadable");
    }
    HKEY key{};
    const auto result = RegOpenKeyExW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\NVIDIA Corporation\\Global\\Streamline",
                                      0, KEY_QUERY_VALUE | KEY_WOW64_64KEY, &key);
    if (result == ERROR_FILE_NOT_FOUND) return;
    if (result != ERROR_SUCCESS) Fail("cannot rule out Streamline logging registry overrides");
    for (const auto name : {L"EnableConsoleLogging", L"LogLevel", L"LogPath", L"LogName", L"DisableOTADenylist"}) {
        DWORD size{};
        if (RegQueryValueExW(key, name, nullptr, nullptr, nullptr, &size) != ERROR_FILE_NOT_FOUND)
            Fail("Streamline logging or OTA registry override present or unreadable");
    }
    RegCloseKey(key);
}

void StartProbeLog(const std::wstring& logs, bool evaluate)
{
    const auto path = Child(logs, L"GlxSRB2SdkProbe.log");
    const HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, FILE_SHARE_READ, nullptr, CREATE_NEW,
                                    FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) Win32Fail("create new probe log");
    const int fd = _open_osfhandle(reinterpret_cast<intptr_t>(file), _O_WRONLY | _O_TEXT);
    if (fd == -1 || !(probeLog = _fdopen(fd, "w"))) Fail("cannot attach probe log stream");
    Report(stdout, "GlxSRB2SdkProbe: evaluate_budget=%u; approval is external; SDK raw logs disabled\n", unsigned(evaluate));
    Report(stdout, "common_observed=unverified; requires matching signed-candidate symbols and separate per-Present evidence\n");
}

void SLCheck(const char* operation, sl::Result result)
{
    Report(result == sl::Result::eOk ? stdout : stderr, "%s: result=%d\n", operation, static_cast<int>(result));
    if (result != sl::Result::eOk) ExitFailure();
}

struct SdkProbe {
    std::wstring root;
    FileHandle sdkDir, logDir;
    std::array<FileHandle, ARRAYSIZE(kFiles)> files;
    DLL_DIRECTORY_COOKIE cookie{};
    HMODULE interposer{};
    PFun_slSetD3DDevice* setDevice{};
    PFun_slGetFeatureRequirements* requirements{};
    PFun_slIsFeatureSupported* support{};
    PFun_slGetFeatureVersion* version{};
    PFun_slUpgradeInterface* upgrade{};
    PFun_slGetNativeInterface* native{};

    ~SdkProbe()
    {
        if (interposer) FreeLibrary(interposer);
        if (cookie) RemoveDllDirectory(cookie);
    }

    template<class Fn> Fn* Resolve(const char* name)
    {
        const auto entry = GetProcAddress(interposer, name);
        if (!entry) Win32Fail(name);
        return reinterpret_cast<Fn*>(entry);
    }

    void CheckLoadedFiles(bool requireCore) const
    {
        for (const auto& pin : kFiles) {
            const auto mod = GetModuleHandleW(pin.name);
            if (mod && !SamePath(ModulePath(mod).c_str(), Child(root, pin.name).c_str()))
                Fail("unexpected SDK module location");
            if (requireCore && !mod && (&pin - kFiles) < 3) Fail("required core SDK module not loaded");
        }
    }

    void Start(wchar_t** argv, bool evaluate)
    {
        root = LocalPath(argv[2]);
        const auto appPath = LocalPath(argv[3]);
        const auto logs = LocalPath(argv[4]);
        const auto appId = ReadAppId(appPath);
        OpenInput(sdkDir, root, true, "cannot open SDK root safely");
        OpenInput(logDir, logs, true, "cannot open logs directory safely");
        VerifyDirectory(root, true);
        VerifyDirectory(logs, false);
        RejectOverrides();
        if (!SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32 | LOAD_LIBRARY_SEARCH_USER_DIRS))
            Win32Fail("SetDefaultDllDirectories");
        if (!SetCurrentDirectoryW(logs.c_str())) Win32Fail("isolate current directory");
        for (unsigned i = 0; i < ARRAYSIZE(kFiles); ++i) {
            if (GetModuleHandleW(kFiles[i].name)) Fail("SDK file already mapped in process");
            const auto path = Child(root, kFiles[i].name);
            OpenInput(files[i], path, false, "cannot open pinned SDK file safely");
            VerifyHash(files[i].value, kFiles[i].sha256);
            VerifyTrust(path, files[i].value);
        }
#ifndef GLX_SR_B2_SDK_STARTUP
        Fail("SDK load refused: startup was not compiled into this probe");
#endif
        const auto path = Child(root, kFiles[0].name);
        if (!sl::security::verifyEmbeddedSignature(path.c_str())) Fail("NVIDIA interposer signature rejected");
        VerifyDirectory(root, true);
        VerifyDirectory(logs, false);
        StartProbeLog(logs, evaluate);
        cookie = AddDllDirectory(root.c_str());
        if (!cookie) Win32Fail("AddDllDirectory");
        interposer = LoadLibraryExW(path.c_str(), nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!interposer) Win32Fail("load pinned interposer");
        if (!SamePath(ModulePath(interposer).c_str(), path.c_str())) Fail("unexpected interposer path");
        const auto init = Resolve<PFun_slInit>("slInit");
        const auto shutdown = Resolve<PFun_slShutdown>("slShutdown");
        setDevice = Resolve<PFun_slSetD3DDevice>("slSetD3DDevice");
        requirements = Resolve<PFun_slGetFeatureRequirements>("slGetFeatureRequirements");
        support = Resolve<PFun_slIsFeatureSupported>("slIsFeatureSupported");
        version = Resolve<PFun_slGetFeatureVersion>("slGetFeatureVersion");
        upgrade = Resolve<PFun_slUpgradeInterface>("slUpgradeInterface");
        native = Resolve<PFun_slGetNativeInterface>("slGetNativeInterface");

        const wchar_t* pluginPath = root.c_str();
        sl::Preferences prefs{};
        prefs.pathsToPlugins = &pluginPath;
        prefs.numPathsToPlugins = 1;
        prefs.featuresToLoad = &kFeature;
        prefs.numFeaturesToLoad = 1;
        prefs.renderAPI = sl::RenderAPI::eD3D12;
        prefs.flags = sl::PreferenceFlags::eUseManualHooking | sl::PreferenceFlags::eUseDXGIFactoryProxy
                    | sl::PreferenceFlags::eDisableCLStateTracking | sl::PreferenceFlags::eDisableDebugText;
        if (evaluate) prefs.flags = prefs.flags | sl::PreferenceFlags::eUseFrameBasedResourceTagging;
        prefs.applicationId = appId;
        prefs.logLevel = sl::LogLevel::eOff;
        prefs.pathToLogsAndData = nullptr;
        prefs.logMessageCallback = +[](sl::LogType, const char*) {}; // Never emit raw messages (can contain AppID).
        const auto result = init(prefs, sl::kSDKVersion);
        if (result == sl::Result::eOk) shutdownProbe = shutdown;
        SLCheck("slInit", result);
        CheckLoadedFiles(true);
    }

    void Bind(ID3D12Device* device, LUID luid) const
    {
        SLCheck("slSetD3DDevice", setDevice(device));
        sl::AdapterInfo adapter{};
        adapter.deviceLUID = reinterpret_cast<uint8_t*>(&luid);
        adapter.deviceLUIDSizeInBytes = sizeof(luid);
        sl::FeatureRequirements req{};
        sl::FeatureVersion ver{};
        SLCheck("slGetFeatureRequirements(DLSS)", requirements(kFeature, req));
        SLCheck("slIsFeatureSupported(DLSS)", support(kFeature, adapter));
        SLCheck("slGetFeatureVersion(DLSS)", version(kFeature, ver));
        Report(stdout, "sr requirements_flags=0x%X sl_version=%u.%u.%u ngx_version=%u.%u.%u\n",
               static_cast<unsigned>(req.flags), ver.versionSL.major, ver.versionSL.minor, ver.versionSL.build,
               ver.versionNGX.major, ver.versionNGX.minor, ver.versionNGX.build);
        if (!(req.flags & sl::FeatureRequirementFlags::eD3D12Supported)) Fail("SR does not report D3D12 support");
        CheckLoadedFiles(true);
    }

#ifdef GLX_SR_B2_PRESET_QUERY
    template<class Fn> Fn* ResolveDlss(const char* name)
    {
        const auto lookup = Resolve<PFun_slGetFeatureFunction>("slGetFeatureFunction");
        void* address{};
        SLCheck(name, lookup(kFeature, name, address));
        if (!address) Fail("DLSS feature function has no entry point");
        return reinterpret_cast<Fn*>(address);
    }

    bool QueryPresets1080p()
    {
        const auto query = ResolveDlss<PFun_slDLSSGetOptimalSettings>("slDLSSGetOptimalSettings");
        using Mode = sl::DLSSMode;
        using Preset = sl::DLSSPreset;
        struct ModeCase { const char* name; Mode mode; Preset sl::DLSSOptions::*field; };
        constexpr ModeCase modes[] = {
            {"Quality", Mode::eMaxQuality, &sl::DLSSOptions::qualityPreset},
            {"Balanced", Mode::eBalanced, &sl::DLSSOptions::balancedPreset},
            {"Performance", Mode::eMaxPerformance, &sl::DLSSOptions::performancePreset},
            {"UltraPerformance", Mode::eUltraPerformance, &sl::DLSSOptions::ultraPerformancePreset},
            {"UltraQuality", Mode::eUltraQuality, &sl::DLSSOptions::ultraQualityPreset},
            {"DLAA", Mode::eDLAA, &sl::DLSSOptions::dlaaPreset}
        };
        constexpr Preset presets[] = {Preset::ePresetK, Preset::ePresetL, Preset::ePresetM};
        bool allRangesValid = true;
        for (const auto& mode : modes) {
            for (unsigned i = 0; i < ARRAYSIZE(presets); ++i) {
                sl::DLSSOptions options{};
                options.mode = mode.mode;
                options.outputWidth = 1920;
                options.outputHeight = 1080;
                options.colorBuffersHDR = sl::Boolean::eTrue;
                options.useAutoExposure = sl::Boolean::eTrue;
                options.*(mode.field) = presets[i];
                sl::DLSSOptimalSettings bounds{};
                const auto result = query(options, bounds);
                const bool valid = result == sl::Result::eOk && bounds.renderWidthMin && bounds.renderHeightMin &&
                    bounds.renderWidthMin <= bounds.optimalRenderWidth && bounds.optimalRenderWidth <= bounds.renderWidthMax &&
                    bounds.renderHeightMin <= bounds.optimalRenderHeight && bounds.optimalRenderHeight <= bounds.renderHeightMax &&
                    bounds.renderWidthMax <= options.outputWidth && bounds.renderHeightMax <= options.outputHeight;
                const auto inRange = [&](uint32_t width, uint32_t height) {
                    return valid && bounds.renderWidthMin <= width && width <= bounds.renderWidthMax &&
                        bounds.renderHeightMin <= height && height <= bounds.renderHeightMax;
                };
                Report(stdout, "sr_optimal requested_preset=%c mode=%s result=%d range_valid=%u optimal=%ux%u min=%ux%u max=%ux%u in_range_2x=%u in_range_3x=%u in_range_4x=%u\n",
                       "KLM"[i], mode.name, static_cast<int>(result), unsigned(valid),
                       bounds.optimalRenderWidth, bounds.optimalRenderHeight, bounds.renderWidthMin, bounds.renderHeightMin,
                       bounds.renderWidthMax, bounds.renderHeightMax, unsigned(inRange(960, 540)),
                       unsigned(inRange(640, 360)), unsigned(inRange(480, 270)));
                allRangesValid &= valid;
            }
        }
        return allRangesValid;
    }
#endif

    template<class T> ComPtr<T> Native(T* proxy) const
    {
        void* base{};
        SLCheck("slGetNativeInterface", native(proxy, &base));
        if (!base || base == proxy) Fail("Streamline proxy required; no native fallback");
        ComPtr<IUnknown> returned;
        returned.Attach(static_cast<IUnknown*>(base)); // The pinned SDK returns an owned reference.
        ComPtr<T> result;
        HR(returned.As(&result));
        return result;
    }

    template<class T> ComPtr<T> Upgrade(T* base) const
    {
        void* proxy = base;
        SLCheck("slUpgradeInterface", upgrade(&proxy));
        if (!proxy || proxy == base) Fail("Streamline interface upgrade did not return a proxy");
        ComPtr<IUnknown> returned;
        returned.Attach(static_cast<IUnknown*>(proxy)); // The pinned proxy constructor retains its own base reference.
        ComPtr<T> result;
        HR(returned.As(&result));
        if (result.Get() == base) Fail("Streamline proxy does not expose the required interface");
        return result;
    }

    void Shutdown() const
    {
        CheckLoadedFiles(true);
        auto shutdown = shutdownProbe;
        shutdownProbe = nullptr;
        SLCheck("slShutdown", shutdown());
    }
};
#endif

void Transition(ID3D12GraphicsCommandList* list, ID3D12Resource* resource,
                D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after)
{
    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Transition = {resource, D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, before, after};
    list->ResourceBarrier(1, &barrier);
}

#ifndef GLX_SR_B2_SDK_PROBE
constexpr unsigned char kSpatialInput[2][2][4] = {
    {{255, 0, 0, 255}, {0, 255, 0, 192}},
    {{0, 0, 255, 128}, {255, 255, 0, 64}}
};

struct SpatialFixture {
    ComPtr<ID3D12Resource> input, upload;
    ComPtr<ID3D12DescriptorHeap> shaderHeap;
    ComPtr<ID3D12RootSignature> root;
    ComPtr<ID3D12PipelineState> pipeline;
    D3D12_PLACED_SUBRESOURCE_FOOTPRINT layout{};

    void Create(ID3D12Device* device)
    {
        D3D12_RESOURCE_DESC texture{};
        texture.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
        texture.Width = texture.Height = 2;
        texture.DepthOrArraySize = texture.MipLevels = texture.SampleDesc.Count = 1;
        texture.Format = kFormat;
        constexpr D3D12_HEAP_PROPERTIES gpu = {D3D12_HEAP_TYPE_DEFAULT, D3D12_CPU_PAGE_PROPERTY_UNKNOWN,
                                                D3D12_MEMORY_POOL_UNKNOWN, 1, 1};
        HR(device->CreateCommittedResource(&gpu, D3D12_HEAP_FLAG_NONE, &texture, D3D12_RESOURCE_STATE_COPY_DEST,
                                          nullptr, IID_PPV_ARGS(input.GetAddressOf())));
        UINT64 uploadSize{};
        device->GetCopyableFootprints(&texture, 0, 1, 0, &layout, nullptr, nullptr, &uploadSize);
        D3D12_RESOURCE_DESC buffer{};
        buffer.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
        buffer.Width = uploadSize;
        buffer.Height = buffer.DepthOrArraySize = buffer.MipLevels = buffer.SampleDesc.Count = 1;
        buffer.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
        constexpr D3D12_HEAP_PROPERTIES cpu = {D3D12_HEAP_TYPE_UPLOAD, D3D12_CPU_PAGE_PROPERTY_UNKNOWN,
                                                D3D12_MEMORY_POOL_UNKNOWN, 1, 1};
        HR(device->CreateCommittedResource(&cpu, D3D12_HEAP_FLAG_NONE, &buffer, D3D12_RESOURCE_STATE_GENERIC_READ,
                                          nullptr, IID_PPV_ARGS(upload.GetAddressOf())));
        const D3D12_RANGE noReads{}, writes{static_cast<SIZE_T>(layout.Offset), static_cast<SIZE_T>(uploadSize)};
        void* mapped{};
        HR(upload->Map(0, &noReads, &mapped));
        auto* first = static_cast<unsigned char*>(mapped) + layout.Offset;
        for (UINT y = 0; y < 2; ++y)
            std::memcpy(first + y * layout.Footprint.RowPitch, kSpatialInput[y], sizeof(kSpatialInput[y]));
        upload->Unmap(0, &writes);

        constexpr D3D12_DESCRIPTOR_HEAP_DESC heap = {D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV, 1,
                                                     D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE};
        HR(device->CreateDescriptorHeap(&heap, IID_PPV_ARGS(shaderHeap.GetAddressOf())));
        device->CreateShaderResourceView(input.Get(), nullptr, shaderHeap->GetCPUDescriptorHandleForHeapStart());
        constexpr D3D12_DESCRIPTOR_RANGE range = {D3D12_DESCRIPTOR_RANGE_TYPE_SRV, 1, 0, 0, 0};
        D3D12_ROOT_PARAMETER params[2]{};
        params[0].ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE;
        params[0].DescriptorTable = {1, &range};
        params[0].ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;
        params[1].ParameterType = D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS;
        params[1].Constants = {0, 0, 2};
        params[1].ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;
        const D3D12_ROOT_SIGNATURE_DESC signature = {2, params};
        ComPtr<ID3DBlob> serialized, vs, ps;
        HR(D3D12SerializeRootSignature(&signature, D3D_ROOT_SIGNATURE_VERSION_1, serialized.GetAddressOf(), nullptr));
        HR(device->CreateRootSignature(0, serialized->GetBufferPointer(), serialized->GetBufferSize(),
                                       IID_PPV_ARGS(root.GetAddressOf())));

        constexpr char shader[] = R"(
Texture2D<float4> Input : register(t0);
cbuffer Extent : register(b0) { uint2 OutputSize; }
float4 Vertex(uint id : SV_VertexID) : SV_Position {
    return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1);
}
float4 Pixel(float4 position : SV_Position) : SV_Target {
    return Input.Load(int3(uint2(position.xy) * 2 / OutputSize, 0));
}
)";
        HR(D3DCompile(shader, sizeof(shader) - 1, nullptr, nullptr, nullptr, "Vertex", "vs_5_0",
                      D3DCOMPILE_ENABLE_STRICTNESS, 0, vs.GetAddressOf(), nullptr));
        HR(D3DCompile(shader, sizeof(shader) - 1, nullptr, nullptr, nullptr, "Pixel", "ps_5_0",
                      D3DCOMPILE_ENABLE_STRICTNESS, 0, ps.GetAddressOf(), nullptr));
        D3D12_GRAPHICS_PIPELINE_STATE_DESC pso{};
        pso.pRootSignature = root.Get();
        pso.VS = {vs->GetBufferPointer(), vs->GetBufferSize()};
        pso.PS = {ps->GetBufferPointer(), ps->GetBufferSize()};
        pso.BlendState.RenderTarget[0] = {FALSE, FALSE, D3D12_BLEND_ONE, D3D12_BLEND_ZERO, D3D12_BLEND_OP_ADD,
                                           D3D12_BLEND_ONE, D3D12_BLEND_ZERO, D3D12_BLEND_OP_ADD,
                                           D3D12_LOGIC_OP_NOOP, D3D12_COLOR_WRITE_ENABLE_ALL};
        pso.SampleMask = UINT_MAX;
        pso.RasterizerState = {D3D12_FILL_MODE_SOLID, D3D12_CULL_MODE_NONE, FALSE, 0, 0, 0, TRUE};
        pso.DepthStencilState.DepthWriteMask = D3D12_DEPTH_WRITE_MASK_ZERO;
        pso.DepthStencilState.DepthFunc = D3D12_COMPARISON_FUNC_ALWAYS;
        pso.DepthStencilState.FrontFace = pso.DepthStencilState.BackFace = {
            D3D12_STENCIL_OP_KEEP, D3D12_STENCIL_OP_KEEP, D3D12_STENCIL_OP_KEEP, D3D12_COMPARISON_FUNC_ALWAYS};
        pso.PrimitiveTopologyType = D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE;
        pso.NumRenderTargets = pso.SampleDesc.Count = 1;
        pso.RTVFormats[0] = kFormat;
        HR(device->CreateGraphicsPipelineState(&pso, IID_PPV_ARGS(pipeline.GetAddressOf())));
    }

    void Record(ID3D12GraphicsCommandList* list, D3D12_CPU_DESCRIPTOR_HANDLE rtv, UINT width, UINT height) const
    {
        D3D12_TEXTURE_COPY_LOCATION from{upload.Get(), D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT};
        from.PlacedFootprint = layout;
        D3D12_TEXTURE_COPY_LOCATION to{input.Get(), D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX};
        list->CopyTextureRegion(&to, 0, 0, 0, &from, nullptr);
        Transition(list, input.Get(), D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        ID3D12DescriptorHeap* heaps[] = {shaderHeap.Get()};
        list->SetDescriptorHeaps(1, heaps);
        list->SetPipelineState(pipeline.Get());
        list->SetGraphicsRootSignature(root.Get());
        list->SetGraphicsRootDescriptorTable(0, shaderHeap->GetGPUDescriptorHandleForHeapStart());
        const UINT size[] = {width, height};
        list->SetGraphicsRoot32BitConstants(1, 2, size, 0);
        const D3D12_VIEWPORT viewport{0, 0, static_cast<float>(width), static_cast<float>(height), 0, 1};
        const D3D12_RECT scissors{0, 0, static_cast<LONG>(width), static_cast<LONG>(height)};
        list->RSSetViewports(1, &viewport);
        list->RSSetScissorRects(1, &scissors);
        list->OMSetRenderTargets(1, &rtv, FALSE, nullptr);
        list->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        list->DrawInstanced(3, 1, 0, 0);
    }
};
#endif

struct Host {
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12CommandQueue> queue;
    ComPtr<ID3D12Fence> fence;
    ComPtr<IDXGISwapChain3> swap; // Proxy for the documented hooks in the SDK build.
#ifdef GLX_SR_B2_SDK_PROBE
    ComPtr<IDXGISwapChain3> nativeSwap;
#endif
    HANDLE event{};
    UINT64 target{};
    UINT presents{};
#ifndef GLX_SR_B2_SDK_PROBE
    bool spatial{};
#endif

    void Drain(const char* phase)
    {
        HR(queue->Signal(fence.Get(), ++target));
        HR(fence->SetEventOnCompletion(target, event));
        const DWORD wait = WaitForSingleObject(event, kFenceTimeoutMs);
        const DWORD error = wait == WAIT_FAILED ? GetLastError() : 0;
        const UINT64 completed = fence->GetCompletedValue();
        const bool passed = wait == WAIT_OBJECT_0 && completed == target;
        const char* status = passed ? "complete" : wait == WAIT_TIMEOUT ? "timeout"
                           : wait == WAIT_FAILED ? "failed" : "unknown";
#ifdef GLX_SR_B2_SDK_PROBE
        if (passed) gpuInFlight = false;
#endif
        Report(passed ? stdout : stderr,
               "phase=%s fence_target=%llu fence_completed=%llu wait=%s(0x%08lX) limit_ms=%lu\n",
               phase, target, completed, status, wait, kFenceTimeoutMs);
        if (wait == WAIT_FAILED) Report(stderr, "fence wait Win32 error=%lu\n", error);
        if (completed == UINT64_MAX) HR(device->GetDeviceRemovedReason());
        if (!passed) ExitFailure();
    }

#ifdef GLX_SR_B2_EVALUATE_CANDIDATE
    void EvaluateOne(SdkProbe& sdk, HWND window, UINT windowWidth, UINT windowHeight)
    {
        const auto query = sdk.ResolveDlss<PFun_slDLSSGetOptimalSettings>("slDLSSGetOptimalSettings");
        const auto setOptions = sdk.ResolveDlss<PFun_slDLSSSetOptions>("slDLSSSetOptions");
        const auto getToken = sdk.Resolve<PFun_slGetNewFrameToken>("slGetNewFrameToken");
        const auto setConstants = sdk.Resolve<PFun_slSetConstants>("slSetConstants");
        const auto setTags = sdk.Resolve<PFun_slSetTagForFrame>("slSetTagForFrame");
        const auto evaluate = sdk.Resolve<PFun_slEvaluateFeature>("slEvaluateFeature");
        const auto release = sdk.Resolve<PFun_slFreeResources>("slFreeResources");
        sl::DLSSOptions options{};
        options.mode = sl::DLSSMode::eMaxPerformance;
        options.performancePreset = sl::DLSSPreset::ePresetM;
        options.outputWidth = 1920;
        options.outputHeight = 1080;
        options.colorBuffersHDR = sl::Boolean::eTrue;
        options.useAutoExposure = sl::Boolean::eTrue;
        sl::DLSSOptimalSettings optimal{};
        SLCheck("slDLSSGetOptimalSettings(M, Performance)", query(options, optimal));
        if (optimal.optimalRenderWidth != 960 || optimal.optimalRenderHeight != 540 ||
            !optimal.renderWidthMin || !optimal.renderHeightMin || optimal.renderWidthMin > 960 ||
            optimal.renderHeightMin > 540 || optimal.renderWidthMax < 960 || optimal.renderHeightMax < 540 ||
            optimal.renderWidthMax > options.outputWidth || optimal.renderHeightMax > options.outputHeight)
            Fail("unexpected SDK bounds for the isolated 2x candidate");

        ComPtr<ID3D12CommandAllocator> allocator;
        ComPtr<ID3D12GraphicsCommandList> list;
        HR(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(allocator.GetAddressOf())));
        HR(device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, allocator.Get(), nullptr,
                                     IID_PPV_ARGS(list.GetAddressOf())));
        ComPtr<ID3D12DescriptorHeap> descriptors;
        const D3D12_DESCRIPTOR_HEAP_DESC rtvHeap = {D3D12_DESCRIPTOR_HEAP_TYPE_RTV, 4};
        HR(device->CreateDescriptorHeap(&rtvHeap, IID_PPV_ARGS(descriptors.GetAddressOf())));
        auto rtv = descriptors->GetCPUDescriptorHandleForHeapStart();
        const auto stride = device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV);
        constexpr D3D12_HEAP_PROPERTIES gpu = {D3D12_HEAP_TYPE_DEFAULT, D3D12_CPU_PAGE_PROPERTY_UNKNOWN,
                                                D3D12_MEMORY_POOL_UNKNOWN, 1, 1};
        constexpr DXGI_FORMAT formats[] = {DXGI_FORMAT_R16G16B16A16_FLOAT, DXGI_FORMAT_R16G16B16A16_FLOAT,
                                          DXGI_FORMAT_R32_FLOAT, DXGI_FORMAT_R16G16_FLOAT};
        constexpr sl::BufferType semantics[] = {sl::kBufferTypeScalingInputColor, sl::kBufferTypeScalingOutputColor,
                                               sl::kBufferTypeDepth, sl::kBufferTypeMotionVectors};
        constexpr float clear[][4] = {{0.25f, 0.5f, 0.75f, 1}, {-16, -16, -16, 1}, {0.5f, 0, 0, 0}, {0, 0, 0, 0}};
        std::array<ComPtr<ID3D12Resource>, 4> textures;
        sl::Resource resources[4]{};
        sl::ResourceTag tags[4]{};
        for (unsigned i = 0; i < textures.size(); ++i) {
            const bool output = i == 1;
            D3D12_RESOURCE_DESC desc{};
            desc.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
            desc.Width = output ? options.outputWidth : optimal.optimalRenderWidth;
            desc.Height = output ? options.outputHeight : optimal.optimalRenderHeight;
            desc.DepthOrArraySize = desc.MipLevels = desc.SampleDesc.Count = 1;
            desc.Format = formats[i];
            desc.Flags = output ? D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET | D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS
                                : D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET;
            HR(device->CreateCommittedResource(&gpu, D3D12_HEAP_FLAG_NONE, &desc, D3D12_RESOURCE_STATE_RENDER_TARGET,
                                               nullptr, IID_PPV_ARGS(textures[i].GetAddressOf())));
            device->CreateRenderTargetView(textures[i].Get(), nullptr, rtv);
            list->ClearRenderTargetView(rtv, clear[i], 0, nullptr);
            rtv.ptr += stride;
            const auto state = output ? D3D12_RESOURCE_STATE_UNORDERED_ACCESS : D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
            Transition(list.Get(), textures[i].Get(), D3D12_RESOURCE_STATE_RENDER_TARGET, state);
            resources[i] = sl::Resource(sl::ResourceType::eTex2d, textures[i].Get(), state);
            resources[i].width = static_cast<uint32_t>(desc.Width);
            resources[i].height = desc.Height;
            resources[i].nativeFormat = desc.Format;
            const sl::Extent extent{0, 0, resources[i].width, resources[i].height};
            tags[i] = sl::ResourceTag(&resources[i], semantics[i], sl::eValidUntilPresent, &extent);
        }

        sl::Constants constants{};
        for (unsigned i = 0; i < 4; ++i) {
            const sl::float4 row{i == 0 ? 1.f : 0.f, i == 1 ? 1.f : 0.f, i == 2 ? 1.f : 0.f, i == 3 ? 1.f : 0.f};
            constants.cameraViewToClip[i] = constants.clipToCameraView[i] = row;
            constants.clipToPrevClip[i] = constants.prevClipToClip[i] = row;
        }
        constants.jitterOffset = {0, 0};
        constants.mvecScale = {1, 1};
        constants.cameraPinholeOffset = {0, 0};
        constants.cameraPos = {0, 0, 0};
        constants.cameraUp = {0, 1, 0};
        constants.cameraRight = {1, 0, 0};
        constants.cameraFwd = {0, 0, 1};
        constants.cameraNear = 0.1f;
        constants.cameraFar = 100.f;
        constants.cameraFOV = 1.f;
        constants.cameraAspectRatio = 16.f / 9.f;
        constants.depthInverted = constants.motionVectors3D = sl::Boolean::eFalse;
        constants.reset = constants.cameraMotionIncluded = sl::Boolean::eTrue;

        const sl::ViewportHandle view(1);
        const uint32_t index = 1;
        sl::FrameToken* token{};
        SLCheck("slGetNewFrameToken", getToken(token, &index));
        if (!token || static_cast<uint32_t>(*token) != index) Fail("unexpected frame token");
        SLCheck("slDLSSSetOptions", setOptions(view, options));
        SLCheck("slSetConstants", setConstants(constants, *token, view));
        srCleanupOutstanding = true;
        gpuInFlight = true;
        SLCheck("slSetTagForFrame", setTags(*token, view, tags, ARRAYSIZE(tags), list.Get()));
        const sl::BaseStructure* args[] = {&view};
        const auto observation = evaluate(kFeature, *token, args, ARRAYSIZE(args), list.Get());
        Report(stdout, "sr_evaluate frame=%u viewport=1 result=%d observation=outer-only output_consumed=no\n",
               index, static_cast<int>(observation));
        HR(list->Close());
        ID3D12CommandList* lists[] = {list.Get()};
        queue->ExecuteCommandLists(1, lists);
        Drain("sr-evaluate-submit");
        Phase(window, "sr-bookkeeping-present", windowWidth, windowHeight, false);
        const auto lastWorkTarget = target;
        SLCheck("slFreeResources", release(kFeature, view));
        gpuInFlight = true;
        Drain("sr-release");
        for (auto& texture : textures) texture.Reset();
        srCleanupOutstanding = false;
        Report(stdout, "sr_retired frame=%u viewport=1 last_work_target=%llu release_target=%llu host_textures_released=yes\n",
               index, lastWorkTarget, target);
        SLCheck("slEvaluateFeature outer result", observation);
    }
#endif

    void Phase(HWND window, const char* phase, UINT width, UINT height, bool green)
    {
        MSG message{};
        while (PeekMessageW(&message, window, 0, 0, PM_REMOVE)) {
            if (message.message == WM_QUIT) Fail("window message pump received WM_QUIT");
            DispatchMessageW(&message);
        }
        RECT client{};
        if (!GetClientRect(window, &client)) Win32Fail("GetClientRect");
        ComPtr<ID3D12Resource> backBuffer, readback;
        HR(swap->GetBuffer(swap->GetCurrentBackBufferIndex(), IID_PPV_ARGS(backBuffer.GetAddressOf())));
        const auto texture = backBuffer->GetDesc();
        Report(stdout, "phase=%s client=%ldx%ld output=%llux%u\n",
               phase, client.right, client.bottom, texture.Width, texture.Height);
        if (client.right != static_cast<LONG>(width) || client.bottom != static_cast<LONG>(height)
            || texture.Width != width || texture.Height != height || texture.Format != kFormat)
            Fail("unexpected client or swapchain output extent/format");

        D3D12_PLACED_SUBRESOURCE_FOOTPRINT footprint{};
        UINT64 size{};
        device->GetCopyableFootprints(&texture, 0, 1, 0, &footprint, nullptr, nullptr, &size);
        const D3D12_HEAP_PROPERTIES heap = {D3D12_HEAP_TYPE_READBACK, D3D12_CPU_PAGE_PROPERTY_UNKNOWN,
                                           D3D12_MEMORY_POOL_UNKNOWN, 1, 1};
        D3D12_RESOURCE_DESC buffer{};
        buffer.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
        buffer.Width = size;
        buffer.Height = buffer.SampleDesc.Count = 1;
        buffer.DepthOrArraySize = buffer.MipLevels = 1;
        buffer.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
        HR(device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &buffer, D3D12_RESOURCE_STATE_COPY_DEST,
                                           nullptr, IID_PPV_ARGS(readback.GetAddressOf())));
        ComPtr<ID3D12DescriptorHeap> descriptors;
        const D3D12_DESCRIPTOR_HEAP_DESC rtvHeap = {D3D12_DESCRIPTOR_HEAP_TYPE_RTV, 1};
        HR(device->CreateDescriptorHeap(&rtvHeap, IID_PPV_ARGS(descriptors.GetAddressOf())));
        const auto rtv = descriptors->GetCPUDescriptorHandleForHeapStart();
        device->CreateRenderTargetView(backBuffer.Get(), nullptr, rtv);

        ComPtr<ID3D12CommandAllocator> allocator;
        ComPtr<ID3D12GraphicsCommandList> list;
        HR(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(allocator.GetAddressOf())));
        HR(device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, allocator.Get(), nullptr,
                                     IID_PPV_ARGS(list.GetAddressOf())));
        const float color[4] = {green ? 0.f : 1.f, green ? 1.f : 0.f, 0.f, 1.f};
        constexpr unsigned char off = 0, on = 255;
        const unsigned char expected[4] = {green ? off : on, green ? on : off, off, on};
        Transition(list.Get(), backBuffer.Get(), D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_RENDER_TARGET);
#ifndef GLX_SR_B2_SDK_PROBE
        SpatialFixture fallback;
        if (spatial) {
            fallback.Create(device.Get());
            fallback.Record(list.Get(), rtv, width, height);
        } else
#endif
            list->ClearRenderTargetView(rtv, color, 0, nullptr);
        Transition(list.Get(), backBuffer.Get(), D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_COPY_SOURCE);
        D3D12_TEXTURE_COPY_LOCATION source{backBuffer.Get(), D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX};
        source.SubresourceIndex = 0;
        D3D12_TEXTURE_COPY_LOCATION dest{readback.Get(), D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT};
        dest.PlacedFootprint = footprint;
        list->CopyTextureRegion(&dest, 0, 0, 0, &source, nullptr);
        Transition(list.Get(), backBuffer.Get(), D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_PRESENT);
        HR(list->Close());

        UINT before{}, after{};
        auto* countSource = swap.Get();
#ifdef GLX_SR_B2_SDK_PROBE
        countSource = nativeSwap.Get(); // DXGI telemetry only, not a Streamline hook.
#endif
        HR(countSource->GetLastPresentCount(&before));
        ID3D12CommandList* lists[] = {list.Get()};
#ifdef GLX_SR_B2_SDK_PROBE
        gpuInFlight = true;
#endif
        queue->ExecuteCommandLists(1, lists);
#ifdef GLX_SR_B2_SDK_PROBE
        const HRESULT presentResult = swap->Present(1, 0);
        Drain(phase); // Even a failed Present does not cancel the submitted command list.
        Check(presentResult, "proxy Present");
        ++presents;
#else
        HR(swap->Present(1, 0));
        ++presents;
        Drain(phase);
#endif
        HR(countSource->GetLastPresentCount(&after));
#ifdef GLX_SR_B2_SDK_PROBE
        Report(stdout, "phase=%s present_count=%u dxgi_present_count=%u->%u evidence=proxy-path-only\n",
               phase, presents, before, after);
#else
        Report(stdout, "phase=%s present_count=%u dxgi_present_count=%u->%u\n", phase, presents, before, after);
#endif
        if (after != before + 1) Fail("unexpected DXGI Present count advance");

        const D3D12_RANGE readRange = {0, static_cast<SIZE_T>(size)}, noWrites{};
        void* mapped{};
        HR(readback->Map(0, &readRange, &mapped));
        for (UINT y = 0; y < height; ++y) {
            const auto* row = static_cast<const unsigned char*>(mapped) + footprint.Offset
                            + static_cast<SIZE_T>(y) * footprint.Footprint.RowPitch;
            for (UINT x = 0; x < width; ++x) {
                const auto* pixel = row + x * sizeof(expected);
                const unsigned char* targetPixel = expected;
#ifndef GLX_SR_B2_SDK_PROBE
                if (spatial) targetPixel = kSpatialInput[y >= height / 2][x >= width / 2];
#endif
                if (std::memcmp(pixel, targetPixel, sizeof(expected)) != 0) {
                    Report(stderr, "phase=%s readback mismatch at %u,%u: actual=%02X%02X%02X%02X\n",
                           phase, x, y, UINT(pixel[0]), UINT(pixel[1]), UINT(pixel[2]), UINT(pixel[3]));
                    ExitFailure();
                }
            }
        }
        readback->Unmap(0, &noWrites);
#ifndef GLX_SR_B2_SDK_PROBE
        if (spatial) {
            std::printf("phase=%s readback_pixels=%u writer=nearest-neighbor source=2x2 draws=1\n", phase, width * height);
            return;
        }
#endif
        std::printf("phase=%s readback_pixels=%u rgba=%02X%02X%02X%02X\n", phase, width * height,
                    UINT(expected[0]), UINT(expected[1]), UINT(expected[2]), UINT(expected[3]));
    } // Release the old buffer and command resources before ResizeBuffers.
};
} // namespace

#ifdef GLX_SR_B2_SDK_PROBE
int wmain(int argc, wchar_t** argv)
{
#ifdef GLX_SR_B2_PRESET_QUERY
    const bool presetQuery = argc == 5 && std::wcscmp(argv[1], L"--preset-query") == 0;
#else
    constexpr bool presetQuery = false;
#endif
#ifdef GLX_SR_B2_EVALUATE_CANDIDATE
    const bool evaluateOne = argc == 5 && std::wcscmp(argv[1], L"--evaluate-one") == 0;
#else
    constexpr bool evaluateOne = false;
#endif
    if (argc != 5 || (!presetQuery && !evaluateOne && std::wcscmp(argv[1], L"--sdk-probe") != 0)) {
        std::fprintf(stderr, "Usage: GlxSRB2SdkProbe (--sdk-probe"
#ifdef GLX_SR_B2_PRESET_QUERY
                             " | --preset-query"
#endif
#ifdef GLX_SR_B2_EVALUATE_CANDIDATE
                             " | --evaluate-one"
#endif
                             ") <absolute-sdk-root> <absolute-local-approved-AppID-file> <absolute-logs-dir>\n");
        return 2;
    }
    // Declared before all COM objects so the interposer stays mapped through their release.
    SdkProbe sdk;
    sdk.Start(argv, evaluateOne);
#else
int main(int argc, char** argv)
{
    const bool spatial = argc == 2 && std::strcmp(argv[1], "--spatial-preflight") == 0;
    if (!spatial && (argc != 2 || std::strcmp(argv[1], "--preflight") != 0)) {
        std::fprintf(stderr, "Usage: GlxSRB2Host --preflight | --spatial-preflight\n");
        return 2;
    }
    std::puts(spatial ? "GlxSRB2Host: offline spatial writer; sdk_used=no" : "GlxSRB2Host: offline host preflight; sdk_used=no");
#endif
    Host host;
#ifndef GLX_SR_B2_SDK_PROBE
    host.spatial = spatial;
#endif
    ComPtr<IDXGIFactory4> factory;
    HR(CreateDXGIFactory1(IID_PPV_ARGS(factory.GetAddressOf())));
    ComPtr<IDXGIAdapter1> adapter;
    DXGI_ADAPTER_DESC1 adapterDesc{};
    for (UINT index = 0;; ++index) {
        const HRESULT hr = factory->EnumAdapters1(index, adapter.ReleaseAndGetAddressOf());
        if (hr == DXGI_ERROR_NOT_FOUND) Fail("no NVIDIA hardware adapter found");
        Check(hr, "EnumAdapters1");
        HR(adapter->GetDesc1(&adapterDesc));
        if (adapterDesc.VendorId == 0x10DE && !(adapterDesc.Flags & (DXGI_ADAPTER_FLAG_SOFTWARE | DXGI_ADAPTER_FLAG_REMOTE)))
            break;
    }
    Report(stdout, "adapter vendor=0x%04X device=0x%04X subsys=0x%08X revision=%u luid=%08lX:%08lX\n",
                adapterDesc.VendorId, adapterDesc.DeviceId, adapterDesc.SubSysId, adapterDesc.Revision,
                static_cast<unsigned long>(adapterDesc.AdapterLuid.HighPart), adapterDesc.AdapterLuid.LowPart);
    HR(D3D12CreateDevice(adapter.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(host.device.GetAddressOf())));
    const D3D12_COMMAND_QUEUE_DESC queueDesc = {D3D12_COMMAND_LIST_TYPE_DIRECT};
#ifdef GLX_SR_B2_SDK_PROBE
    sdk.Bind(host.device.Get(), adapterDesc.AdapterLuid);
#ifdef GLX_SR_B2_PRESET_QUERY
    if (presetQuery) {
        const bool valid = sdk.QueryPresets1080p();
        sdk.Shutdown();
        Report(stdout, "sr_preset_query=%s presents=0 evaluate=not-requested applied_preset=unverified\n",
               valid ? "complete" : "incomplete");
        const int logResult = std::fclose(probeLog);
        probeLog = nullptr;
        if (logResult != 0) Fail("probe log close failed");
        return valid ? 0 : 1;
    }
#endif
    auto proxyFactory = sdk.Upgrade(factory.Get());
    auto proxyDevice = sdk.Upgrade(host.device.Get());
    ComPtr<ID3D12CommandQueue> proxyQueue;
    HR(proxyDevice->CreateCommandQueue(&queueDesc, IID_PPV_ARGS(proxyQueue.GetAddressOf())));
    host.queue = sdk.Native(proxyQueue.Get());
    auto* createFactory = proxyFactory.Get();
    auto* swapQueue = proxyQueue.Get();
#else
    HR(host.device->CreateCommandQueue(&queueDesc, IID_PPV_ARGS(host.queue.GetAddressOf())));
    auto* createFactory = factory.Get();
    auto* swapQueue = host.queue.Get();
#endif
    HR(host.device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(host.fence.GetAddressOf())));
    host.event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    if (!host.event) Win32Fail("CreateEventW");

    constexpr UINT width = 320, height = 240, resizedWidth = 640, resizedHeight = 360;
    WNDCLASSW wc{};
    wc.lpfnWndProc = DefWindowProcW;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpszClassName = L"GlxSRB2Host";
    if (!RegisterClassW(&wc)) Win32Fail("RegisterClassW");
    const HWND window = CreateWindowExW(0, wc.lpszClassName, wc.lpszClassName, WS_POPUP,
                                        64, 64, width, height, nullptr, nullptr, wc.hInstance, nullptr);
    if (!window) Win32Fail("CreateWindowExW");
    DXGI_SWAP_CHAIN_DESC1 desc{};
    desc.Width = width;
    desc.Height = height;
    desc.Format = kFormat;
    desc.SampleDesc.Count = 1;
    desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    desc.BufferCount = kBuffers;
    desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    {
        ComPtr<IDXGISwapChain1> chain;
        HR(createFactory->CreateSwapChainForHwnd(swapQueue, window, &desc, nullptr, nullptr, chain.GetAddressOf()));
        HR(chain.As(&host.swap));
    }
    auto* querySwap = host.swap.Get();
#ifdef GLX_SR_B2_SDK_PROBE
    host.nativeSwap = sdk.Native(host.swap.Get());
    querySwap = host.nativeSwap.Get();
    Report(stdout, "swapchain=Streamline-proxy path; native interface verified distinct\n");
#endif
    HWND swapWindow{};
    HR(querySwap->GetHwnd(&swapWindow));
    HR(querySwap->GetDesc1(&desc));
    if (swapWindow != window || desc.SwapEffect != DXGI_SWAP_EFFECT_FLIP_DISCARD || desc.BufferCount != kBuffers)
        Fail("unexpected swapchain HWND, swap effect or buffer count");
    Report(stdout, "swapchain=flip-discard buffers=%u owned_hwnd=%p\n", desc.BufferCount, static_cast<void*>(window));
    HR(factory->MakeWindowAssociation(window, DXGI_MWA_NO_WINDOW_CHANGES | DXGI_MWA_NO_ALT_ENTER));
    ShowWindow(window, SW_SHOW);

#ifdef GLX_SR_B2_EVALUATE_CANDIDATE
    if (evaluateOne) {
        host.EvaluateOne(sdk, window, width, height);
    } else
#endif
    {
        host.Phase(window, "initial", width, height, false);
        if (!SetWindowPos(window, nullptr, 0, 0, resizedWidth, resizedHeight,
                          SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE)) Win32Fail("SetWindowPos");
        HR(host.swap->ResizeBuffers(kBuffers, resizedWidth, resizedHeight, kFormat, 0));
        Report(stdout, "ResizeBuffers: S_OK\n");
        host.Phase(window, "resized", resizedWidth, resizedHeight, true);
    }
#ifdef GLX_SR_B2_SDK_PROBE
    gpuInFlight = true;
#endif
    host.Drain("retirement");

#ifdef GLX_SR_B2_SDK_PROBE
    sdk.Shutdown(); // While the proxy and native device, queue and swapchain are still alive.
#endif
    host.swap.Reset();
#ifdef GLX_SR_B2_SDK_PROBE
    host.nativeSwap.Reset();
#endif
    if (!CloseHandle(host.event)) Win32Fail("CloseHandle");
    if (!DestroyWindow(window)) Win32Fail("DestroyWindow");
#ifdef GLX_SR_B2_SDK_PROBE
    Report(stdout, "sdk_probe=proxy-path-pass dxgi_presents=%u common_observed=unverified evaluate=%s\n",
           host.presents, evaluateOne ? "outer-only-no-image-proof" : "not-requested");
    const int logResult = std::fclose(probeLog);
    probeLog = nullptr;
    if (logResult != 0) Fail("probe log close failed");
#else
    std::printf("preflight=pass present_count=%u sdk_used=no\n", host.presents);
#endif
    return 0;
}

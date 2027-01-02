#include <windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <wrl/client.h>
#include <array>
#include <cerrno>
#include <cstdio>
#include <exception>
#include <limits>
#include <memory>
#include <mutex>
#include <utility>
#include <fcntl.h>
#include <io.h>
#include <share.h>
#include <sys/stat.h>
#include "IUnityInterface.h"
#include "IUnityGraphicsD3D12.h"
#include "PresentTargetSelector.h"

// Local development Player only: route Unity's own swapchain Present1/ResizeBuffers
// through the pinned Streamline common callbacks. No extra Present, no proxy handoff.
namespace {
using Microsoft::WRL::ComPtr;
using Epoch = unsigned long long;
using Present = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain*, UINT, UINT);
using Present1 = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain1*, UINT, UINT, const DXGI_PRESENT_PARAMETERS*);
using Resize = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain*, UINT, UINT, UINT, DXGI_FORMAT, UINT);
using Resize1 = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain3*, UINT, UINT, UINT, DXGI_FORMAT, UINT, const UINT*, IUnknown* const*);

enum class Api { Present, Present1, ResizeBuffers, ResizeBuffers1, Count };
constexpr const char* apiNames[] = {"Present", "Present1", "ResizeBuffers", "ResizeBuffers1"};
constexpr unsigned apiSlots[] = {8, 22, 13, 39};
constexpr size_t thunkCount = 256;
constexpr int closeDeferred = 3; // Retry before shutting down or unloading the SDK.

constexpr size_t index(Api api) { return static_cast<size_t>(api); }
constexpr size_t apiCount = index(Api::Count);

// Once published, a thunk keeps its original and arm epoch for the process lifetime.
// Even a hook read out of a vtable just before restore must never be recycled.
struct Dispatch { void* original{}; void** slot{}; Epoch epoch{}; };
struct ThunkBank { std::array<Dispatch, thunkCount> entries{}; size_t used{}; };
struct Patch { void** slot{}; void* original{}; Api api{}; void* hook{}; bool installed{}; };
struct PatchSet { std::array<Patch, 9> entries{}; size_t count{}; };

struct Common {
    using Before = HRESULT (*)(IDXGISwapChain*, UINT, UINT, DXGI_PRESENT_PARAMETERS*, bool&);
    using After = HRESULT (*)(UINT);
    using BeforeResize = HRESULT (*)(IDXGISwapChain*, UINT, UINT, UINT, DXGI_FORMAT, UINT, bool&);
    Before present1{};
    After after{};
    BeforeResize resize{};
};

struct Bridge {
    Common callbacks{};
    Epoch epoch{};
    void* identity{};
    HWND hwnd{};
    DWORD thread{};
    bool fault{}, busy{}, closing{};
    UINT frames{};
    unsigned long long lastCommonBefore{}, lastTargetPresent{};
};

// Never held across Unity/DXGI calls or Streamline code. A reservation, rather
// than a held lock, protects an admitted before/DXGI/after transaction.
std::mutex gate;
std::array<ThunkBank, apiCount> banks{};
PatchSet patches;
Bridge bridge;
FILE* logFile{};
HWND target{};
Epoch lastArm{}, activeArm{}, sequence{};
bool preparing{}, cancelPrepare{};
thread_local unsigned depth{};
thread_local Epoch parentArm{};

struct Snapshot {
    void* table{};
    void* identity{};
    HWND hwnd{}, root{};
    UINT width{}, height{}, presentCount{};
    HRESULT desc = E_FAIL, count = E_FAIL;
};

unsigned long long qpc()
{
    LARGE_INTEGER now{};
    QueryPerformanceCounter(&now);
    return static_cast<unsigned long long>(now.QuadPart);
}

void** table(void* object) { return *reinterpret_cast<void***>(object); }

Snapshot snapshot(IDXGISwapChain* chain)
{
    Snapshot s{};
    s.table = table(chain);
    ComPtr<IUnknown> identity;
    if (SUCCEEDED(chain->QueryInterface(IID_PPV_ARGS(identity.GetAddressOf())))) s.identity = identity.Get();
    DXGI_SWAP_CHAIN_DESC desc{};
    s.desc = chain->GetDesc(&desc);
    if (SUCCEEDED(s.desc)) {
        s.hwnd = desc.OutputWindow;
        s.width = desc.BufferDesc.Width;
        s.height = desc.BufferDesc.Height;
    }
    ComPtr<IDXGISwapChain1> modern;
    HWND window{};
    if (SUCCEEDED(chain->QueryInterface(IID_PPV_ARGS(modern.GetAddressOf()))) && SUCCEEDED(modern->GetHwnd(&window)) && window)
        s.hwnd = window;
    if (s.hwnd) s.root = GetAncestor(s.hwnd, GA_ROOT);
    s.count = chain->GetLastPresentCount(&s.presentCount);
    return s;
}

// Caller holds gate; log lifetime and epoch validation are part of the same critical section.
void writeEvent(Epoch id, unsigned level, const char* api, const char* phase, void* chain,
    const Snapshot& s, UINT a, UINT b, UINT flags, HRESULT result)
{
    const auto time = qpc();
    if (!logFile) return;
    std::fprintf(logFile, "%llu,%lu,%lu,%llu,%u,%s,%s,0x%p,0x%p,0x%p,0x%p,0x%p,%u,%u,%u,%u,%u,%u,%u,%08lx,%08lx,%08lx\n",
        time, GetCurrentProcessId(), GetCurrentThreadId(), id, level, api, phase, chain, s.identity, s.table,
        static_cast<void*>(s.hwnd), static_cast<void*>(s.root), s.root && s.root == target ? 1u : 0u,
        s.width, s.height, s.presentCount, a, b, flags, static_cast<unsigned long>(s.desc),
        static_cast<unsigned long>(s.count), static_cast<unsigned long>(result));
}

struct ScopedDepth {
    const unsigned value = ++depth;
    const Epoch parent = std::exchange(parentArm, 0);
    ~ScopedDepth() { parentArm = parent; --depth; }
};

struct CommonUse {
    Common callbacks{};
    ~CommonUse() {
        if (!callbacks.present1) return;
        std::lock_guard<std::mutex> lock(gate);
        bridge.busy = false;
    }
};

void* readSlot(void** slot) { return *reinterpret_cast<void* volatile*>(slot); }

bool intact()
{
    for (size_t i = 0; i < patches.count; ++i) {
        const auto& p = patches.entries[i];
        if (!p.installed || readSlot(p.slot) != p.hook) return false;
    }
    return true;
}

bool localWindow(HWND root)
{
    DWORD pid{};
    return root && GetAncestor(root, GA_ROOT) == root &&
        GetWindowThreadProcessId(root, &pid) && pid == GetCurrentProcessId();
}

int openPresentLog(FILE** file, const wchar_t* path)
{
    int fd = -1;
    const auto error = _wsopen_s(&fd, path, _O_CREAT | _O_EXCL | _O_WRONLY | _O_TEXT,
        _SH_DENYWR, _S_IREAD | _S_IWRITE);
    if (error) return error;
    *file = _fdopen(fd, "w");
    if (*file) return 0;
    _close(fd);
    return EIO;
}

int resolveCommon(Common& callbacks)
{
    const auto module = GetModuleHandleW(L"sl.common.dll");
    if (!module) return 2;
    using Lookup = void* (*)(const char*);
    const auto lookup = reinterpret_cast<Lookup>(GetProcAddress(module, "slGetPluginFunction"));
    if (!lookup) return 3;
    auto inside = [&](const char* name) -> void* {
        auto* addr = lookup(name);
        MEMORY_BASIC_INFORMATION mem{};
        return addr && VirtualQuery(addr, &mem, sizeof(mem)) && mem.AllocationBase == module ? addr : nullptr;
    };
    callbacks = {reinterpret_cast<Common::Before>(inside("slHookPresent1")),
        reinterpret_cast<Common::After>(inside("slHookAfterPresent")),
        reinterpret_cast<Common::BeforeResize>(inside("slHookResizeSwapChainPre"))};
    return callbacks.present1 && callbacks.after && callbacks.resize ? 0 : 4;
}

int openCommon()
{
    {
        std::lock_guard<std::mutex> lock(gate);
        if (!activeArm || !bridge.identity || !bridge.thread || bridge.fault || !intact() ||
            bridge.busy || bridge.closing || bridge.callbacks.present1 ||
            bridge.epoch == (std::numeric_limits<Epoch>::max)()) return 1;
        bridge.busy = true;
    }
    Common callbacks;
    int status = 4;
    try { status = resolveCommon(callbacks); } catch (...) {}
    std::lock_guard<std::mutex> lock(gate);
    bridge.busy = false;
    if (!activeArm || bridge.closing || bridge.fault || !intact()) return 1;
    if (status) return status;
    ++bridge.epoch;
    bridge.frames = 0;
    bridge.lastCommonBefore = 0;
    bridge.callbacks = callbacks;
    writeEvent(0, 0, "Streamline", "sdk-open", nullptr, {}, 0, 0, 0, S_OK);
    return 0;
}

// Caller holds gate. Stop admitting pairs immediately, but don't wait for a
// reserved pair: Present can be waiting for the thread requesting shutdown.
int closeCommonLocked()
{
    if (bridge.busy) {
        bridge.closing = true;
        return closeDeferred;
    }
    bridge.closing = false;
    if (!bridge.callbacks.present1) return 1;
    bridge.callbacks = {};
    writeEvent(0, 0, "Streamline", "sdk-close", nullptr, {}, bridge.frames, 0, 0, bridge.fault ? E_FAIL : S_OK);
    return bridge.fault || !bridge.frames ? 2 : 0;
}

struct DxgiCall {
    IDXGISwapChain* chain;
    UINT a, b, flags;
    const DXGI_PRESENT_PARAMETERS* params{};
    UINT count{};
    DXGI_FORMAT format = DXGI_FORMAT_UNKNOWN;
    const UINT* masks{};
    IUnknown* const* queues{};

    HRESULT invoke(Api api, void* fn) const {
        switch (api) {
        case Api::Present: return reinterpret_cast<Present>(fn)(chain, a, flags);
        case Api::Present1: return reinterpret_cast<Present1>(fn)(static_cast<IDXGISwapChain1*>(chain), a, flags, params);
        case Api::ResizeBuffers: return reinterpret_cast<Resize>(fn)(chain, count, a, b, format, flags);
        case Api::ResizeBuffers1:
            return reinterpret_cast<Resize1>(fn)(static_cast<IDXGISwapChain3*>(chain), count, a, b, format, flags, masks, queues);
        default: std::terminate();
        }
    }
};

HRESULT witness(Api api, size_t thunk, const DxgiCall& call)
{
    auto* chain = call.chain;
    const auto a = call.a, b = call.b, flags = call.flags;
    ScopedDepth level;
    Dispatch dispatch;
    Epoch sdkEpoch{}, id{};
    bool sdkOpen{};
    {
        std::lock_guard<std::mutex> lock(gate);
        dispatch = banks[index(api)].entries[thunk];
        if (dispatch.epoch && activeArm == dispatch.epoch && (level.value == 1 || level.parent == dispatch.epoch)) {
            parentArm = dispatch.epoch;
            sdkEpoch = bridge.epoch;
            sdkOpen = bridge.callbacks.present1 != nullptr;
            id = ++sequence;
        }
    }
    // Unpublished thunks cannot be read from a slot. Retired thunks still dispatch,
    // but also suppress observation by any newer hook reached by their original.
    if (!dispatch.original) return E_UNEXPECTED;
    if (!parentArm) return call.invoke(api, dispatch.original);

    const auto* name = apiNames[index(api)];
    const auto before = snapshot(chain);
    const bool windowValid = localWindow(before.root);
    const bool present1 = api == Api::Present1;
    const bool resize = api == Api::ResizeBuffers || api == Api::ResizeBuffers1;
    const bool test = present1 && (flags & DXGI_PRESENT_TEST);
    CommonUse use;
    {
        std::lock_guard<std::mutex> lock(gate);
        if (activeArm == dispatch.epoch) {
            writeEvent(id, level.value, name, "begin", chain, before, a, b, flags, S_OK);
            if (level.value == 1 && (before.root == target || before.identity == bridge.identity) &&
                sdkEpoch == bridge.epoch && sdkOpen == (bridge.callbacks.present1 != nullptr) &&
                !bridge.closing && !bridge.fault) {
                const auto thread = GetCurrentThreadId();
                if ((!present1 && !resize) || before.root != target || before.identity != bridge.identity ||
                    before.hwnd != bridge.hwnd || FAILED(before.desc) || !windowValid ||
                    static_cast<void**>(before.table) + apiSlots[index(api)] != dispatch.slot || !intact() ||
                    !presentSelect::IsCallbackThreadCompatible(present1, bridge.thread, thread) ||
                    (present1 && !test && FAILED(before.count))) {
                    bridge.fault = true;
                } else {
                    if (present1) bridge.thread = thread;
                    if (present1 && !test) bridge.lastTargetPresent = qpc();
                    if (sdkOpen && !test && !bridge.busy) {
                        use.callbacks = bridge.callbacks;
                        bridge.busy = true;
                    }
                }
            }
        }
    }

    bool callAfter{};
    if (use.callbacks.present1) {
        bool skip = false;
        HRESULT hr = E_FAIL;
        try {
            hr = present1 ? use.callbacks.present1(chain, a, flags, const_cast<DXGI_PRESENT_PARAMETERS*>(call.params), skip) :
                use.callbacks.resize(chain, call.count, a, b, call.format, flags, skip);
        } catch (...) {}
        callAfter = present1 && SUCCEEDED(hr) && !skip;
        std::lock_guard<std::mutex> lock(gate);
        if (FAILED(hr) || skip) bridge.fault = true;
        if (callAfter) bridge.lastCommonBefore = qpc();
        writeEvent(id, level.value, name, present1 ? "common-before" : "common-resize", chain, before, a, b, flags, hr);
    }

    const auto result = call.invoke(api, dispatch.original);
    if (!use.callbacks.present1) {
        std::lock_guard<std::mutex> lock(gate);
        if (activeArm != dispatch.epoch) return result;
    }
    const auto after = snapshot(chain);
    HRESULT afterHr = E_FAIL;
    if (callAfter) {
        try { afterHr = use.callbacks.after(flags); } catch (...) {}
    }
    {
        std::lock_guard<std::mutex> lock(gate);
        if (callAfter) {
            ++bridge.frames;
            if (FAILED(afterHr) || result != S_OK || FAILED(after.desc) || FAILED(after.count) ||
                after.identity != before.identity || after.hwnd != before.hwnd || after.root != before.root ||
                after.presentCount != before.presentCount + 1u) bridge.fault = true;
            writeEvent(id, level.value, name, "common-after", chain, after, a, b, flags, afterHr);
        }
        if (use.callbacks.present1 || activeArm == dispatch.epoch)
            writeEvent(id, level.value, name, "end", chain, after, a, b, flags, result);
    }
    return result;
}

template<size_t I> HRESULT STDMETHODCALLTYPE onPresent(IDXGISwapChain* chain, UINT interval, UINT flags)
{
    return witness(Api::Present, I, {chain, interval, 0, flags});
}

template<size_t I> HRESULT STDMETHODCALLTYPE onPresent1(IDXGISwapChain1* chain, UINT interval, UINT flags,
    const DXGI_PRESENT_PARAMETERS* params)
{
    return witness(Api::Present1, I, {chain, interval, 0, flags, params});
}

template<size_t I> HRESULT STDMETHODCALLTYPE onResize(IDXGISwapChain* chain, UINT count, UINT width, UINT height,
    DXGI_FORMAT format, UINT flags)
{
    return witness(Api::ResizeBuffers, I, {chain, width, height, flags, nullptr, count, format});
}

template<size_t I> HRESULT STDMETHODCALLTYPE onResize1(IDXGISwapChain3* chain, UINT count, UINT width, UINT height,
    DXGI_FORMAT format, UINT flags, const UINT* masks, IUnknown* const* queues)
{
    return witness(Api::ResizeBuffers1, I, {chain, width, height, flags, nullptr, count, format, masks, queues});
}

template<size_t... I> void* hookAddress(Api api, size_t thunk, std::index_sequence<I...>)
{
    static constexpr Present present[] = {&onPresent<I>...};
    static constexpr Present1 present1[] = {&onPresent1<I>...};
    static constexpr Resize resize[] = {&onResize<I>...};
    static constexpr Resize1 resize1[] = {&onResize1<I>...};
    switch (api) {
    case Api::Present: return reinterpret_cast<void*>(present[thunk]);
    case Api::Present1: return reinterpret_cast<void*>(present1[thunk]);
    case Api::ResizeBuffers: return reinterpret_cast<void*>(resize[thunk]);
    case Api::ResizeBuffers1: return reinterpret_cast<void*>(resize1[thunk]);
    default: std::terminate();
    }
}

bool exchange(void** slot, void* expected, void* replacement, bool restoring = false)
{
    DWORD previous{};
    if (!VirtualProtect(slot, sizeof(*slot), PAGE_READWRITE, &previous)) return false;
    const auto actual = InterlockedCompareExchangePointer(slot, replacement, expected);
    DWORD ignored{};
    if (!VirtualProtect(slot, sizeof(*slot), previous, &ignored)) std::terminate();
    return actual == expected || (restoring && actual == replacement);
}

bool add(PatchSet& set, HMODULE dxgi, void* probe, Api api)
{
    auto** slot = table(probe) + apiSlots[index(api)];
    for (size_t i = 0; i < set.count; ++i)
        if (set.entries[i].slot == slot) return set.entries[i].api == api;
    if (set.count == set.entries.size()) return false;
    const auto fn = readSlot(slot);
    MEMORY_BASIC_INFORMATION mem{};
    if (!fn || !VirtualQuery(fn, &mem, sizeof(mem)) || mem.AllocationBase != dxgi) return false;
    set.entries[set.count++] = {slot, fn, api};
    return true;
}

bool collect(IDXGISwapChain* chain, PatchSet& set)
{
    const auto dxgi = GetModuleHandleW(L"dxgi.dll");
    ComPtr<IDXGISwapChain1> modern;
    ComPtr<IDXGISwapChain3> latest;
    if (!dxgi || FAILED(chain->QueryInterface(IID_PPV_ARGS(modern.GetAddressOf()))) ||
        FAILED(chain->QueryInterface(IID_PPV_ARGS(latest.GetAddressOf())))) return false;
    for (void* face : {static_cast<void*>(chain), static_cast<void*>(modern.Get()), static_cast<void*>(latest.Get())})
        if (!add(set, dxgi, face, Api::Present) || !add(set, dxgi, face, Api::ResizeBuffers)) return false;
    for (void* face : {static_cast<void*>(modern.Get()), static_cast<void*>(latest.Get())})
        if (!add(set, dxgi, face, Api::Present1)) return false;
    return add(set, dxgi, latest.Get(), Api::ResizeBuffers1);
}

bool haveFreshThunks(const PatchSet& set)
{
    std::array<size_t, apiCount> needed{};
    for (size_t i = 0; i < set.count; ++i) ++needed[index(set.entries[i].api)];
    for (size_t i = 0; i < banks.size(); ++i)
        if (needed[i] > thunkCount - banks[i].used) return false;
    return true;
}

// Caller holds gate. Only restore slots we still own (or that already hold the
// original). Keep failed restores for retry, independent of dispatch records.
int unpatch()
{
    int status = 0;
    for (size_t i = patches.count; i > 0; --i) {
        auto& p = patches.entries[i - 1];
        if (!p.installed) continue;
        if (exchange(p.slot, p.hook, p.original, true)) p.installed = false;
        else status = 22;
    }
    if (!status) patches = {};
    return status;
}

struct ArmPreparation {
    bool pending = true;
    void finishLocked() {
        preparing = false;
        pending = false;
    }
    ~ArmPreparation() {
        if (!pending) return;
        std::lock_guard<std::mutex> lock(gate);
        finishLocked();
    }
};
}

namespace editorPresent {
int arm(IUnityInterfaces* interfaces, const wchar_t* path, HWND window)
{
    if (!path || !*path) return 10;
    {
        std::lock_guard<std::mutex> lock(gate);
        if (preparing || activeArm || patches.count || logFile) return 16;
        preparing = true;
        cancelPrepare = false;
    }
    ArmPreparation preparation;
    if (GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES) return 16;
    auto* v8 = interfaces ? interfaces->Get<IUnityGraphicsD3D12v8>() : nullptr;
    auto* chain = v8 ? v8->GetSwapChain() : nullptr;
    if (!chain) return 11;
    const auto before = snapshot(chain);
    if (!before.identity || !before.hwnd || !before.root || FAILED(before.desc)) return 12;
    if (!localWindow(before.root)) return 14;
    if (window && GetAncestor(window, GA_ROOT) != before.root) return 10;
    PatchSet proposed;
    if (!collect(chain, proposed)) return 15;

    // A caller can still hold a thunk pointer after any restore or rollback.
    HMODULE self{};
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<const wchar_t*>(&banks), &self)) return 23;
    FILE* file{};
    if (openPresentLog(&file, path)) return 16;
    std::unique_ptr<FILE, decltype(&std::fclose)> pendingLog(file, &std::fclose);
    std::fputs("qpc,pid,tid,sequence,depth,api,phase,self,identity,vtable,hwnd,root,target,width,height,presentCount,a,b,flags,descHr,countHr,callHr\n", file);

    std::lock_guard<std::mutex> lock(gate);
    if (cancelPrepare) return 16;
    if (!haveFreshThunks(proposed)) return 24; // Never alias a cached old thunk to a new arm.
    const auto epoch = ++lastArm;
    patches = proposed;
    for (size_t i = 0; i < patches.count; ++i) {
        auto& p = patches.entries[i];
        auto& bank = banks[index(p.api)];
        const auto thunk = bank.used++;
        bank.entries[thunk] = {p.original, p.slot, epoch};
        p.hook = hookAddress(p.api, thunk, std::make_index_sequence<thunkCount>{});
        if (!exchange(p.slot, p.original, p.hook)) {
            const auto rollback = unpatch();
            return rollback ? rollback : 21;
        }
        p.installed = true;
    }
    target = before.root;
    bridge = {};
    bridge.identity = before.identity;
    bridge.hwnd = before.hwnd;
    sequence = 0;
    logFile = pendingLog.release();
    activeArm = epoch;
    preparation.finishLocked();
    return 0;
}

int state()
{
    std::lock_guard<std::mutex> lock(gate);
    if (!activeArm || bridge.fault || !localWindow(target) || !intact()) return -1;
    return bridge.identity && bridge.thread ? 1 : 0;
}

int health(uint32_t* outFrames, uint64_t* outLastCommonQpc, uint32_t* outHealthy)
{
    if (!outFrames || !outLastCommonQpc || !outHealthy) return 1;
    std::lock_guard<std::mutex> lock(gate);
    *outFrames = bridge.frames;
    *outLastCommonQpc = bridge.lastCommonBefore;
    static const unsigned long long freq = [] { LARGE_INTEGER v{}; QueryPerformanceFrequency(&v); return static_cast<unsigned long long>(v.QuadPart); }();
    const auto now = qpc();
    const bool active = presentSelect::IsHealthyActivity(bridge.lastTargetPresent, bridge.lastCommonBefore, now, freq);
    *outHealthy = bridge.callbacks.present1 && !bridge.fault && !bridge.closing && bridge.identity && bridge.thread && active ? 1u : 0u;
    return 0;
}

int openSdkCommon() { return openCommon(); }
int closeSdkCommon()
{
    std::lock_guard<std::mutex> lock(gate);
    return closeCommonLocked();
}

int stop()
{
    std::lock_guard<std::mutex> lock(gate);
    if (preparing) cancelPrepare = true;
    activeArm = 0;
    const auto common = closeCommonLocked();
    // A reserved callback can finish (and log) with its original session. The
    // stopped arm admits no more work, and rearm is blocked until teardown retries.
    if (common == closeDeferred) return closeDeferred;
    const auto result = unpatch();
    if (logFile) {
        std::fclose(logFile);
        logFile = nullptr;
    }
    target = nullptr;
    bridge = {};
    return result ? result : preparing ? closeDeferred : 0;
}
}

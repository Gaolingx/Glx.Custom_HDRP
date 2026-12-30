#include <windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <wrl/client.h>
#include <array>
#include <atomic>
#include <condition_variable>
#include <cstdio>
#include <cstring>
#include <exception>
#include <mutex>
#include <utility>
#include <fcntl.h>
#include <io.h>
#include <share.h>
#include <sys/stat.h>
#include "IUnityInterface.h"
#include "IUnityGraphicsD3D12.h"
#include "PresentTargetSelector.h"

// Routes the Unity Editor main-window swapchain Present1/ResizeBuffers through
// Streamline's common callbacks. The vtable is discovered through a hidden
// swapchain so the Editor does not depend on GetSwapChain().
namespace {
using Microsoft::WRL::ComPtr;
// Lifecycle writers take lifecycleGate, then gate. Hook code never takes lifecycleGate.
std::mutex lifecycleGate;
std::mutex gate;
FILE* logFile{};
HWND target{};
unsigned long long sequence{};
thread_local unsigned depth{};

// A caller may already have loaded an old hook address without entering it yet.
// Never reuse an address for a later session, or discard its original dispatch.
constexpr size_t BankCount = 256;
constexpr size_t NoBank = BankCount;
constexpr size_t MaxPatches = 9;
std::atomic<size_t> activeBank{NoBank};
size_t stateBank = NoBank; // Under gate; retained after SDK close for reopening.
size_t nextBank{}; // Under lifecycleGate; never wraps.
thread_local size_t outerBank = NoBank;

struct Dispatch { void** slot; void* original; void* hook; unsigned index; };
struct DispatchBank {
    std::array<Dispatch, MaxPatches> entries{};
    std::atomic<size_t> count{0};
};
std::array<DispatchBank, BankCount> dispatch{};
struct Patch { void** slot; void* original; unsigned index; void* installedHook; };
std::array<Patch, MaxPatches> patches{};
size_t patchCount{};

using Present = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain*, UINT, UINT);
using Present1 = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain1*, UINT, UINT, const DXGI_PRESENT_PARAMETERS*);
using Resize = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain*, UINT, UINT, UINT, DXGI_FORMAT, UINT);
using Resize1 = HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain3*, UINT, UINT, UINT, DXGI_FORMAT, UINT, const UINT*, IUnknown* const*);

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

unsigned long long qpcFrequency()
{
    static const unsigned long long frequency = [] {
        LARGE_INTEGER value{};
        QueryPerformanceFrequency(&value);
        return static_cast<unsigned long long>(value.QuadPart);
    }();
    return frequency;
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

void writeEvent(unsigned long long id, unsigned level, const char* api, const char* phase, void* chain,
    const Snapshot& s, UINT a, UINT b, UINT flags, HRESULT result)
{
    // Caller holds gate so a retired callback cannot write to a new log.
    const auto time = qpc();
    if (!logFile) return;
    std::fprintf(logFile, "%llu,%lu,%lu,%llu,%u,%s,%s,0x%p,0x%p,0x%p,0x%p,0x%p,%u,%u,%u,%u,%u,%u,%u,%08lx,%08lx,%08lx\n",
        time, GetCurrentProcessId(), GetCurrentThreadId(), id, level, api, phase, chain, s.identity, s.table,
        static_cast<void*>(s.hwnd), static_cast<void*>(s.root), s.root && s.root == target ? 1u : 0u,
        s.width, s.height, s.presentCount, a, b, flags, static_cast<unsigned long>(s.desc),
        static_cast<unsigned long>(s.count), static_cast<unsigned long>(result));
}

void* original(size_t bankIndex, void* object, unsigned index)
{
    auto** slot = table(object) + index;
    const auto& bank = dispatch[bankIndex];
    const auto count = bank.count.load(std::memory_order_acquire);
    for (size_t i = 0; i < count; ++i) {
        const auto& entry = bank.entries[i];
        if (entry.slot == slot && entry.index == index) return entry.original;
    }
    return nullptr;
}

struct ScopedDepth {
    unsigned value = ++depth;
    explicit ScopedDepth(size_t bank) { if (value == 1) outerBank = bank; }
    ~ScopedDepth() { if (!--depth) outerBank = NoBank; }
};

struct Bridge {
    using Before = HRESULT (*)(IDXGISwapChain*, UINT, UINT, DXGI_PRESENT_PARAMETERS*, bool&);
    using After = HRESULT (*)(UINT);
    using BeforeResize = HRESULT (*)(IDXGISwapChain*, UINT, UINT, UINT, DXGI_FORMAT, UINT, bool&);
    Before present1{};
    After after{};
    BeforeResize resize{};
    void* identity{};
    HWND hwnd{};
    DWORD thread{};
    bool fault{}, pending{}, closing{};
    unsigned frames{};
    unsigned long long lastCommonBefore{}, lastTargetPresent{}, boundSince{};
};
Bridge bridge;
presentSelect::Candidate candidate;
bool sdkInFlight{}; // Under gate; only the qualified outermost render-thread hook may enter SDK code.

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

int resolveCommon(Bridge& callbacks)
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
    const auto present = reinterpret_cast<Bridge::Before>(inside("slHookPresent1"));
    const auto after = reinterpret_cast<Bridge::After>(inside("slHookAfterPresent"));
    const auto resize = reinterpret_cast<Bridge::BeforeResize>(inside("slHookResizeSwapChainPre"));
    if (!present || !after || !resize) return 4;
    callbacks.present1 = present;
    callbacks.after = after;
    callbacks.resize = resize;
    return 0;
}

int closeCommon()
{
    if (!bridge.present1) return 1;
    if (sdkInFlight || bridge.pending) {
        bridge.closing = true;
        return 3;
    }
    activeBank.store(NoBank, std::memory_order_release);
    bridge.present1 = nullptr;
    bridge.after = nullptr;
    bridge.resize = nullptr;
    const bool invalid = bridge.fault || bridge.pending || !bridge.frames;
    bridge.closing = false;
    writeEvent(0, 0, "Streamline", "sdk-close", nullptr, {}, bridge.frames, 0, 0, invalid ? E_FAIL : S_OK);
    return invalid ? 2 : 0;
}

template<class F> HRESULT callCommon(std::unique_lock<std::mutex>& lock, F&& call)
{
    sdkInFlight = true;
    lock.unlock();
    HRESULT result = E_FAIL;
    try { result = call(); } catch (...) {}
    lock.lock();
    sdkInFlight = false;
    return result;
}

template<class F> HRESULT witness(size_t bank, IDXGISwapChain* chain, const char* api, UINT a, UINT b, UINT flags, F&& invoke,
    const DXGI_PRESENT_PARAMETERS* params = nullptr, UINT count = 0, DXGI_FORMAT format = DXGI_FORMAT_UNKNOWN)
{
    ScopedDepth level(bank);
    if (outerBank != bank || activeBank.load(std::memory_order_acquire) != bank) return invoke();
    const auto before = snapshot(chain);
    std::unique_lock<std::mutex> guard(gate);
    if (activeBank.load(std::memory_order_relaxed) != bank) {
        guard.unlock();
        return invoke();
    }
    const auto id = ++sequence;
    writeEvent(id, level.value, api, "begin", chain, before, a, b, flags, S_OK);
    bool forwarded = false;
    bool present = false;
    if (level.value == 1 && before.root == target) {
        const bool present1 = std::strcmp(api, "Present1") == 0;
        const bool resize = std::strcmp(api, "ResizeBuffers") == 0 || std::strcmp(api, "ResizeBuffers1") == 0;
        if (present1 && before.identity && !(flags & DXGI_PRESENT_TEST)) {
            const auto now = qpc();
            candidate = presentSelect::ObserveCandidate(candidate, reinterpret_cast<unsigned long long>(before.identity),
                reinterpret_cast<unsigned long long>(before.hwnd), GetCurrentThreadId(), now, qpcFrequency());
            const auto lastActivity = bridge.lastTargetPresent ? bridge.lastTargetPresent : bridge.boundSince;
            if (presentSelect::ShouldSwitch(reinterpret_cast<unsigned long long>(bridge.identity),
                reinterpret_cast<unsigned long long>(bridge.hwnd), lastActivity, candidate, now, qpcFrequency())) {
                bridge.identity = reinterpret_cast<void*>(candidate.identity);
                bridge.hwnd = reinterpret_cast<HWND>(candidate.hwnd);
                bridge.thread = candidate.thread;
                bridge.boundSince = now;
                bridge.lastTargetPresent = candidate.identity == reinterpret_cast<unsigned long long>(before.identity) ? now : 0;
            }
        }
        const bool ours = bridge.identity && before.identity == bridge.identity && before.hwnd == bridge.hwnd;
        if (ours && present1 && !(flags & DXGI_PRESENT_TEST))
            bridge.lastTargetPresent = qpc();
        if (ours) {
            if ((!present1 && !resize) || GetCurrentThreadId() != bridge.thread) bridge.fault = true;
            if (bridge.present1 && !bridge.fault && !bridge.closing && !sdkInFlight && !bridge.pending &&
                (!(flags & DXGI_PRESENT_TEST) || resize)) {
                bool skip = false;
                const auto prePresent = bridge.present1;
                const auto preResize = bridge.resize;
                const auto hr = callCommon(guard, [&] {
                    return present1 ? prePresent(chain, a, flags, const_cast<DXGI_PRESENT_PARAMETERS*>(params), skip) :
                        preResize(chain, count, a, b, format, flags, skip);
                });
                writeEvent(id, level.value, api, present1 ? "common-before" : "common-resize", chain, before, a, b, flags, hr);
                if (FAILED(hr) || skip) bridge.fault = true;
                else {
                    bridge.pending = forwarded = true;
                    present = present1;
                    if (present1) bridge.lastCommonBefore = qpc();
                }
            }
        }
    }
    guard.unlock();
    const auto result = invoke();
    if (activeBank.load(std::memory_order_acquire) != bank) return result;
    const auto after = snapshot(chain);
    guard.lock();
    if (activeBank.load(std::memory_order_relaxed) != bank) return result;
    if (present) {
        const auto postPresent = bridge.after;
        const auto hr = callCommon(guard, [&] { return postPresent(flags); });
        ++bridge.frames;
        if (FAILED(hr) || result != S_OK || after.presentCount != before.presentCount + 1) bridge.fault = true;
        writeEvent(id, level.value, api, "common-after", chain, after, a, b, flags, hr);
    }
    if (forwarded) bridge.pending = false;
    writeEvent(id, level.value, api, "end", chain, after, a, b, flags, result);
    return result;
}

HRESULT dispatchPresent(size_t bank, IDXGISwapChain* chain, UINT interval, UINT flags)
{
    const auto fn = reinterpret_cast<Present>(original(bank, chain, 8));
    if (!fn) return E_UNEXPECTED;
    return witness(bank, chain, "Present", interval, 0, flags, [&] { return fn(chain, interval, flags); });
}

HRESULT dispatchPresent1(size_t bank, IDXGISwapChain1* chain, UINT interval, UINT flags, const DXGI_PRESENT_PARAMETERS* params)
{
    const auto fn = reinterpret_cast<Present1>(original(bank, chain, 22));
    if (!fn) return E_UNEXPECTED;
    return witness(bank, chain, "Present1", interval, 0, flags, [&] { return fn(chain, interval, flags, params); }, params);
}

HRESULT dispatchResize(size_t bank, IDXGISwapChain* chain, UINT count, UINT width, UINT height, DXGI_FORMAT format, UINT flags)
{
    const auto fn = reinterpret_cast<Resize>(original(bank, chain, 13));
    if (!fn) return E_UNEXPECTED;
    return witness(bank, chain, "ResizeBuffers", width, height, flags, [&] { return fn(chain, count, width, height, format, flags); }, nullptr, count, format);
}

HRESULT dispatchResize1(size_t bank, IDXGISwapChain3* chain, UINT count, UINT width, UINT height, DXGI_FORMAT format, UINT flags,
    const UINT* masks, IUnknown* const* queues)
{
    const auto fn = reinterpret_cast<Resize1>(original(bank, chain, 39));
    if (!fn) return E_UNEXPECTED;
    return witness(bank, chain, "ResizeBuffers1", width, height, flags,
        [&] { return fn(chain, count, width, height, format, flags, masks, queues); }, nullptr, count, format);
}

template<size_t Bank> HRESULT STDMETHODCALLTYPE onPresent(IDXGISwapChain* chain, UINT interval, UINT flags)
{
    return dispatchPresent(Bank, chain, interval, flags);
}

template<size_t Bank> HRESULT STDMETHODCALLTYPE onPresent1(IDXGISwapChain1* chain, UINT interval, UINT flags, const DXGI_PRESENT_PARAMETERS* params)
{
    return dispatchPresent1(Bank, chain, interval, flags, params);
}

template<size_t Bank> HRESULT STDMETHODCALLTYPE onResize(IDXGISwapChain* chain, UINT count, UINT width, UINT height, DXGI_FORMAT format, UINT flags)
{
    return dispatchResize(Bank, chain, count, width, height, format, flags);
}

template<size_t Bank> HRESULT STDMETHODCALLTYPE onResize1(IDXGISwapChain3* chain, UINT count, UINT width, UINT height, DXGI_FORMAT format, UINT flags,
    const UINT* masks, IUnknown* const* queues)
{
    return dispatchResize1(Bank, chain, count, width, height, format, flags, masks, queues);
}

struct Hooks { Present present; Present1 present1; Resize resize; Resize1 resize1; };
template<size_t... Bank> constexpr auto makeHooks(std::index_sequence<Bank...>)
{
    return std::array<Hooks, sizeof...(Bank)>{{
        Hooks{&onPresent<Bank>, &onPresent1<Bank>, &onResize<Bank>, &onResize1<Bank>}...
    }};
}
constexpr auto hooks = makeHooks(std::make_index_sequence<BankCount>{});

void* hookFor(size_t bank, unsigned index)
{
    const auto& h = hooks[bank];
    switch (index) {
    case 8: return reinterpret_cast<void*>(h.present);
    case 13: return reinterpret_cast<void*>(h.resize);
    case 22: return reinterpret_cast<void*>(h.present1);
    case 39: return reinterpret_cast<void*>(h.resize1);
    default: std::terminate();
    }
}

void* readSlot(void** slot)
{
    // An aligned pointer load is atomic on Windows; an Interlocked RMW would
    // require write access to the normally read-only DXGI vtable page.
    return *static_cast<void* volatile*>(slot);
}

bool exchange(void** slot, void* expected, void* replacement)
{
    DWORD previous{};
    if (!VirtualProtect(slot, sizeof(*slot), PAGE_READWRITE, &previous)) return false;
    const bool changed = InterlockedCompareExchangePointer(slot, replacement, expected) == expected;
    DWORD ignored{};
    if (!VirtualProtect(slot, sizeof(*slot), previous, &ignored)) std::terminate();
    return changed;
}

bool add(void* probe, unsigned index)
{
    auto** slot = table(probe) + index;
    for (size_t i = 0; i < patchCount; ++i) if (patches[i].slot == slot) return patches[i].index == index;
    if (patchCount == patches.size()) return false;
    const auto fn = readSlot(slot);
    MEMORY_BASIC_INFORMATION mem{};
    if (!VirtualQuery(fn, &mem, sizeof(mem)) || mem.AllocationBase != GetModuleHandleW(L"dxgi.dll")) return false;
    patches[patchCount++] = {slot, fn, index, nullptr};
    return true;
}

bool collect(IDXGISwapChain* chain)
{
    ComPtr<IDXGISwapChain1> modern;
    ComPtr<IDXGISwapChain3> latest;
    if (FAILED(chain->QueryInterface(IID_PPV_ARGS(modern.GetAddressOf()))) ||
        FAILED(chain->QueryInterface(IID_PPV_ARGS(latest.GetAddressOf())))) return false;
    for (void* face : {static_cast<void*>(chain), static_cast<void*>(modern.Get()), static_cast<void*>(latest.Get())})
        if (!add(face, 8) || !add(face, 13)) return false;
    for (void* face : {static_cast<void*>(modern.Get()), static_cast<void*>(latest.Get())})
        if (!add(face, 22)) return false;
    return add(latest.Get(), 39);
}

int prepare(IUnityInterfaces* interfaces)
{
    const auto v8 = interfaces ? interfaces->Get<IUnityGraphicsD3D12v8>() : nullptr;
    auto* device = v8 ? v8->GetDevice() : nullptr;
    if (!device) return 11;
    ComPtr<ID3D12CommandQueue> queue;
    D3D12_COMMAND_QUEUE_DESC queueDesc{};
    if (FAILED(device->CreateCommandQueue(&queueDesc, IID_PPV_ARGS(queue.GetAddressOf())))) return 12;
    ComPtr<IDXGIFactory2> factory;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(factory.GetAddressOf())))) return 13;
    const HWND hidden = CreateWindowExW(0, L"STATIC", L"GLX hidden DXGI ABI witness", WS_POPUP, 0, 0, 32, 32, nullptr, nullptr, GetModuleHandleW(nullptr), nullptr);
    if (!hidden) return 14;
    DXGI_SWAP_CHAIN_DESC1 desc{};
    desc.Width = desc.Height = 32;
    desc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    desc.SampleDesc.Count = 1;
    desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    desc.BufferCount = 2;
    desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    ComPtr<IDXGISwapChain1> chain;
    const auto result = factory->CreateSwapChainForHwnd(queue.Get(), hidden, &desc, nullptr, nullptr, chain.GetAddressOf());
    const bool ok = SUCCEEDED(result) && collect(chain.Get());
    chain.Reset();
    DestroyWindow(hidden);
    return ok ? 0 : 15;
}

int unpatch()
{
    int status = 0;
    for (size_t i = patchCount; i > 0; --i) {
        auto& p = patches[i - 1];
        if (!p.installedHook) continue;
        if (exchange(p.slot, p.installedHook, p.original) || readSlot(p.slot) == p.original)
            p.installedHook = nullptr;
        else status = 22;
    }
    if (!status) patchCount = 0;
    return status;
}

int installBank(size_t bank)
{
    auto& saved = dispatch[bank];
    for (size_t i = 0; i < patchCount; ++i) {
        const auto& p = patches[i];
        saved.entries[i] = {p.slot, p.original, hookFor(bank, p.index), p.index};
    }
    // Publish before the first CAS, including on an installation that later rolls back.
    saved.count.store(patchCount, std::memory_order_release);
    for (size_t i = 0; i < patchCount; ++i) {
        auto& p = patches[i];
        const auto hook = saved.entries[i].hook;
        if (!exchange(p.slot, p.installedHook ? p.installedHook : p.original, hook))
            return unpatch() ? 22 : 21;
        p.installedHook = hook;
    }
    return 0;
}

void resetWitness()
{
    if (logFile) std::fclose(logFile);
    logFile = nullptr;
    target = nullptr;
    bridge = {};
    candidate = {};
    sequence = 0;
}

int stateLocked()
{
    DWORD pid{};
    if (stateBank == NoBank || bridge.fault || !target || GetAncestor(target, GA_ROOT) != target ||
        !GetWindowThreadProcessId(target, &pid) || pid != GetCurrentProcessId()) return -1;
    const auto& saved = dispatch[stateBank];
    const auto count = saved.count.load(std::memory_order_acquire);
    for (size_t i = 0; i < count; ++i) {
        const auto& entry = saved.entries[i];
        if (readSlot(entry.slot) != entry.hook) return -1;
    }
    return bridge.identity && bridge.thread ? 1 : 0;
}
}

namespace editorPresent {
int arm(IUnityInterfaces* interfaces, const wchar_t* path, HWND window)
{
    if (!path || !*path || !window) return 10;
    window = GetAncestor(window, GA_ROOT);
    DWORD pid{};
    if (!window || !GetWindowThreadProcessId(window, &pid) || pid != GetCurrentProcessId()) return 10;
    std::lock_guard<std::mutex> lifecycle(lifecycleGate);
    if (patchCount || GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES) return 16;
    if (nextBank == BankCount) return 24;
    HMODULE self{};
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<const wchar_t*>(&activeBank), &self)) return 23;
    const int prepared = prepare(interfaces);
    if (prepared) {
        patchCount = 0;
        return prepared;
    }
    FILE* file{};
    if (openPresentLog(&file, path)) {
        patchCount = 0;
        return 16;
    }
    std::fputs("qpc,pid,tid,sequence,depth,api,phase,self,identity,vtable,hwnd,root,target,width,height,presentCount,a,b,flags,descHr,countHr,callHr\n", file);
    const auto bank = nextBank++;
    if (const int result = installBank(bank)) {
        std::fclose(file);
        return result;
    }
    std::lock_guard<std::mutex> lock(gate);
    logFile = file;
    target = window;
    stateBank = bank;
    activeBank.store(bank, std::memory_order_release);
    return 0;
}

int state()
{
    std::lock_guard<std::mutex> lock(gate);
    return stateLocked();
}

int health(uint32_t* outFrames, uint64_t* outLastCommonQpc, uint32_t* outHealthy)
{
    if (!outFrames || !outLastCommonQpc || !outHealthy) return 1;
    std::lock_guard<std::mutex> lock(gate);
    *outFrames = bridge.frames;
    *outLastCommonQpc = bridge.lastCommonBefore;
    const bool active = presentSelect::IsHealthyActivity(bridge.lastTargetPresent, bridge.lastCommonBefore,
        qpc(), qpcFrequency());
    *outHealthy = bridge.present1 && !bridge.fault && !bridge.closing && bridge.identity && bridge.thread && active ? 1u : 0u;
    return 0;
}

int openSdkCommon()
{
    std::lock_guard<std::mutex> lifecycle(lifecycleGate);
    {
        std::lock_guard<std::mutex> lock(gate);
        if (stateLocked() != 1 || bridge.present1) return 1;
    }
    if (nextBank == BankCount) return 24;
    Bridge callbacks;
    if (const int result = resolveCommon(callbacks)) return result;
    {
        std::lock_guard<std::mutex> lock(gate);
        if (stateLocked() != 1) return 1;
        stateBank = NoBank;
        activeBank.store(NoBank, std::memory_order_release);
    }
    // A delayed discovery or previous-SDK callback must not join this session.
    const auto bank = nextBank++;
    const int result = installBank(bank);
    std::lock_guard<std::mutex> lock(gate);
    if (result) {
        resetWitness();
        return result;
    }
    bridge.present1 = callbacks.present1;
    bridge.after = callbacks.after;
    bridge.resize = callbacks.resize;
    bridge.frames = 0;
    bridge.lastCommonBefore = 0;
    stateBank = bank;
    writeEvent(0, 0, "Streamline", "sdk-open", nullptr, {}, 0, 0, 0, S_OK);
    activeBank.store(bank, std::memory_order_release);
    return 0;
}

int closeSdkCommon()
{
    std::lock_guard<std::mutex> lifecycle(lifecycleGate);
    std::lock_guard<std::mutex> lock(gate);
    return closeCommon();
}

int stop()
{
    std::lock_guard<std::mutex> lifecycle(lifecycleGate);
    {
        std::lock_guard<std::mutex> lock(gate);
        if (const auto status = closeCommon(); status > 2) return status;
        stateBank = NoBank;
        activeBank.store(NoBank, std::memory_order_release);
        resetWitness();
    }
    return unpatch();
}
}

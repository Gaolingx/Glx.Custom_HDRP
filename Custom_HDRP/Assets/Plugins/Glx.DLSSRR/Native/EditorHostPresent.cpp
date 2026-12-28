#include <windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <wrl/client.h>
#include <array>
#include <atomic>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <fcntl.h>
#include <io.h>
#include <share.h>
#include <sys/stat.h>
#include "IUnityInterface.h"
#include "IUnityGraphicsD3D12.h"

// Routes the Unity Editor main-window swapchain Present1/ResizeBuffers through
// Streamline's common callbacks. The vtable is discovered through a hidden
// swapchain so the Editor does not depend on GetSwapChain().
namespace {
using Microsoft::WRL::ComPtr;
IUnityInterfaces* unity{};
std::mutex gate;
FILE* logFile{};
HWND target{};
std::atomic<bool> armed{};
std::atomic<unsigned long long> sequence{};
thread_local unsigned depth{};

struct Patch { void** slot; void* original; void* hook; bool installed; };
std::array<Patch, 24> patches{};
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
    const auto time = qpc();
    std::lock_guard<std::mutex> lock(gate);
    if (!logFile) return;
    std::fprintf(logFile, "%llu,%lu,%lu,%llu,%u,%s,%s,0x%p,0x%p,0x%p,0x%p,0x%p,%u,%u,%u,%u,%u,%u,%u,%08lx,%08lx,%08lx\n",
        time, GetCurrentProcessId(), GetCurrentThreadId(), id, level, api, phase, chain, s.identity, s.table,
        static_cast<void*>(s.hwnd), static_cast<void*>(s.root), s.root && s.root == target ? 1u : 0u,
        s.width, s.height, s.presentCount, a, b, flags, static_cast<unsigned long>(s.desc),
        static_cast<unsigned long>(s.count), static_cast<unsigned long>(result));
}

void* original(void* object, unsigned index)
{
    auto** slot = table(object) + index;
    std::lock_guard<std::mutex> lock(gate);
    for (size_t i = 0; i < patchCount; ++i) if (patches[i].slot == slot) return patches[i].original;
    return nullptr;
}

struct ScopedDepth {
    unsigned value = ++depth;
    ~ScopedDepth() { --depth; }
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
    bool fault{};
    unsigned frames{};
};
Bridge bridge;
struct Candidate
{
    void* identity{};
    HWND hwnd{};
    DWORD thread{};
    unsigned long long last{};
    unsigned presents{};
};
Candidate candidate;
std::mutex commonGate;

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

int openCommon()
{
    std::lock_guard<std::mutex> lock(commonGate);
    if (!armed.load() || !bridge.identity || bridge.fault || bridge.present1) return 1;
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
    bridge.present1 = present;
    bridge.after = after;
    bridge.resize = resize;
    writeEvent(0, 0, "Streamline", "sdk-open", nullptr, {}, 0, 0, 0, S_OK);
    return 0;
}

int closeCommon()
{
    std::lock_guard<std::mutex> lock(commonGate);
    if (!bridge.present1) return 1;
    bridge.present1 = nullptr;
    bridge.after = nullptr;
    bridge.resize = nullptr;
    writeEvent(0, 0, "Streamline", "sdk-close", nullptr, {}, bridge.frames, 0, 0, bridge.fault ? E_FAIL : S_OK);
    return bridge.fault || !bridge.frames ? 2 : 0;
}

template<class F> HRESULT witness(IDXGISwapChain* chain, const char* api, UINT a, UINT b, UINT flags, F&& invoke,
    const DXGI_PRESENT_PARAMETERS* params = nullptr, UINT count = 0, DXGI_FORMAT format = DXGI_FORMAT_UNKNOWN)
{
    if (!armed.load(std::memory_order_acquire)) return invoke();
    ScopedDepth level;
    const auto id = ++sequence;
    const auto before = snapshot(chain);
    writeEvent(id, level.value, api, "begin", chain, before, a, b, flags, S_OK);
    std::unique_lock<std::mutex> guard(commonGate, std::defer_lock);
    bool present = false;
    if (level.value == 1 && before.root == target) {
        guard.lock();
        const bool present1 = std::strcmp(api, "Present1") == 0;
        const bool resize = std::strcmp(api, "ResizeBuffers") == 0 || std::strcmp(api, "ResizeBuffers1") == 0;
        if (!bridge.identity && present1 && before.identity) {
            const auto now = qpc();
            const auto window = qpcFrequency() * 150 / 1000;
            if (before.identity == candidate.identity && before.hwnd == candidate.hwnd &&
                GetCurrentThreadId() == candidate.thread && now - candidate.last <= window) {
                candidate.last = now;
                if (++candidate.presents >= 32) {
                    bridge.identity = candidate.identity;
                    bridge.hwnd = candidate.hwnd;
                    bridge.thread = candidate.thread;
                }
            } else {
                candidate = {before.identity, before.hwnd, GetCurrentThreadId(), now, 1};
            }
        }
        const bool ours = bridge.identity && before.identity == bridge.identity && before.hwnd == bridge.hwnd;
        if (ours) {
            if ((!present1 && !resize) || GetCurrentThreadId() != bridge.thread) bridge.fault = true;
            if (bridge.present1 && !bridge.fault && (!(flags & DXGI_PRESENT_TEST) || resize)) {
                bool skip = false;
                const auto hr = present1 ? bridge.present1(chain, a, flags, const_cast<DXGI_PRESENT_PARAMETERS*>(params), skip) :
                    bridge.resize(chain, count, a, b, format, flags, skip);
                writeEvent(id, level.value, api, present1 ? "common-before" : "common-resize", chain, before, a, b, flags, hr);
                if (FAILED(hr) || skip) bridge.fault = true;
                else present = present1;
            }
        }
    }
    const auto result = invoke();
    const auto after = snapshot(chain);
    if (present) {
        const auto hr = bridge.after(flags);
        ++bridge.frames;
        if (FAILED(hr) || result != S_OK || after.presentCount != before.presentCount + 1) bridge.fault = true;
        writeEvent(id, level.value, api, "common-after", chain, after, a, b, flags, hr);
    }
    writeEvent(id, level.value, api, "end", chain, after, a, b, flags, result);
    return result;
}

HRESULT STDMETHODCALLTYPE onPresent(IDXGISwapChain* chain, UINT interval, UINT flags)
{
    auto fn = reinterpret_cast<Present>(original(chain, 8));
    if (!fn) return E_UNEXPECTED;
    return witness(chain, "Present", interval, 0, flags, [&] { return fn(chain, interval, flags); });
}

HRESULT STDMETHODCALLTYPE onPresent1(IDXGISwapChain1* chain, UINT interval, UINT flags, const DXGI_PRESENT_PARAMETERS* params)
{
    auto fn = reinterpret_cast<Present1>(original(chain, 22));
    if (!fn) return E_UNEXPECTED;
    return witness(chain, "Present1", interval, 0, flags, [&] { return fn(chain, interval, flags, params); }, params);
}

HRESULT STDMETHODCALLTYPE onResize(IDXGISwapChain* chain, UINT count, UINT width, UINT height, DXGI_FORMAT format, UINT flags)
{
    auto fn = reinterpret_cast<Resize>(original(chain, 13));
    if (!fn) return E_UNEXPECTED;
    return witness(chain, "ResizeBuffers", width, height, flags, [&] { return fn(chain, count, width, height, format, flags); }, nullptr, count, format);
}

HRESULT STDMETHODCALLTYPE onResize1(IDXGISwapChain3* chain, UINT count, UINT width, UINT height, DXGI_FORMAT format, UINT flags,
    const UINT* masks, IUnknown* const* queues)
{
    auto fn = reinterpret_cast<Resize1>(original(chain, 39));
    if (!fn) return E_UNEXPECTED;
    return witness(chain, "ResizeBuffers1", width, height, flags,
        [&] { return fn(chain, count, width, height, format, flags, masks, queues); }, nullptr, count, format);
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

bool add(void* probe, unsigned index, void* hook)
{
    auto** slot = table(probe) + index;
    for (size_t i = 0; i < patchCount; ++i) if (patches[i].slot == slot) return patches[i].hook == hook;
    if (patchCount == patches.size()) return false;
    const auto fn = *slot;
    MEMORY_BASIC_INFORMATION mem{};
    if (!VirtualQuery(fn, &mem, sizeof(mem)) || mem.AllocationBase != GetModuleHandleW(L"dxgi.dll")) return false;
    patches[patchCount++] = {slot, fn, hook, false};
    return true;
}

bool collect(IDXGISwapChain* chain)
{
    ComPtr<IDXGISwapChain1> modern;
    ComPtr<IDXGISwapChain3> latest;
    if (FAILED(chain->QueryInterface(IID_PPV_ARGS(modern.GetAddressOf()))) ||
        FAILED(chain->QueryInterface(IID_PPV_ARGS(latest.GetAddressOf())))) return false;
    for (void* face : {static_cast<void*>(chain), static_cast<void*>(modern.Get()), static_cast<void*>(latest.Get())})
        if (!add(face, 8, reinterpret_cast<void*>(&onPresent)) || !add(face, 13, reinterpret_cast<void*>(&onResize))) return false;
    for (void* face : {static_cast<void*>(modern.Get()), static_cast<void*>(latest.Get())})
        if (!add(face, 22, reinterpret_cast<void*>(&onPresent1))) return false;
    return add(latest.Get(), 39, reinterpret_cast<void*>(&onResize1));
}

int prepare()
{
    const auto v8 = unity ? unity->Get<IUnityGraphicsD3D12v8>() : nullptr;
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
        if (!p.installed) continue;
        if (exchange(p.slot, p.hook, p.original)) p.installed = false;
        else status = 22;
    }
    return status;
}

int chainPresentReady()
{
    if (!armed.load(std::memory_order_acquire) || bridge.fault) return -1;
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
    if (armed.load() || patchCount || logFile) return 16;
    if (GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES) return 16;
    HMODULE self{};
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<const wchar_t*>(&armed), &self)) return 23;
    unity = interfaces;
    const int prepared = prepare();
    if (prepared) {
        patchCount = 0;
        return prepared;
    }
    if (openPresentLog(&logFile, path)) {
        patchCount = 0;
        return 16;
    }
    std::fputs("qpc,pid,tid,sequence,depth,api,phase,self,identity,vtable,hwnd,root,target,width,height,presentCount,a,b,flags,descHr,countHr,callHr\n", logFile);
    for (size_t i = 0; i < patchCount; ++i) {
        auto& p = patches[i];
        if (!exchange(p.slot, p.original, p.hook)) {
            unpatch();
            std::fclose(logFile);
            logFile = nullptr;
            patchCount = 0;
            return 21;
        }
        p.installed = true;
    }
    target = window;
    bridge = {};
    candidate = {};
    sequence.store(0, std::memory_order_relaxed);
    armed.store(true, std::memory_order_release);
    return 0;
}

int state()
{
    DWORD pid{};
    if (!armed.load(std::memory_order_acquire) || !target || GetAncestor(target, GA_ROOT) != target ||
        !GetWindowThreadProcessId(target, &pid) || pid != GetCurrentProcessId()) return -1;
    {
        std::lock_guard<std::mutex> lock(gate);
        for (size_t i = 0; i < patchCount; ++i)
            if (!patches[i].installed || *patches[i].slot != patches[i].hook) return -1;
    }
    return chainPresentReady();
}

int openSdkCommon() { return openCommon(); }
int closeSdkCommon() { return closeCommon(); }

int stop()
{
    if (!armed.load() && !patchCount && !logFile) return 0;
    armed.store(false, std::memory_order_release);
    closeCommon();
    const int result = unpatch();
    {
        std::lock_guard<std::mutex> lock(gate);
        if (logFile) {
            std::fclose(logFile);
            logFile = nullptr;
        }
    }
    if (result == 0) {
        unity = nullptr;
        target = nullptr;
        patchCount = 0;
        bridge = {};
        candidate = {};
        sequence.store(0, std::memory_order_relaxed);
    }
    return result;
}
}

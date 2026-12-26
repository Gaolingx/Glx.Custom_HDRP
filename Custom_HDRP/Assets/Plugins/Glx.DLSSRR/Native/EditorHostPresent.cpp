#include <windows.h>
#include <cstdio>
#include <fcntl.h>
#include <io.h>
#include <share.h>
#include <sys/stat.h>
#include "IUnityInterface.h"

static int openPresentLog(FILE** file, const wchar_t* path, const wchar_t*)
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

// Reuse the pinned DXGI implementation without giving it Unity lifecycle or public exports.
#undef UNITY_INTERFACE_EXPORT
#define UNITY_INTERFACE_EXPORT
#define GLX_PRESENT_LIVE
#define UnityPluginLoad pinnedPresentLoad
#define UnityPluginUnload pinnedPresentUnload
#define _wfopen_s openPresentLog
#include "EditorHostPresentPinned.inc"
#undef _wfopen_s
#undef UnityPluginUnload
#undef UnityPluginLoad

void UNITY_INTERFACE_API GlxFixtureLoad(IUnityInterfaces*) {}
void UNITY_INTERFACE_API GlxFixtureUnload() {}

namespace editorPresent {
DWORD windowThread{};

int arm(IUnityInterfaces* interfaces, const wchar_t* path, HWND window)
{
    DWORD pid{};
    if (!path || !*path || !window || GetAncestor(window, GA_ROOT) != window ||
        !GetWindowThreadProcessId(window, &pid) || pid != GetCurrentProcessId()) return 10;
    if (windowThread || GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES) return 16;
    // A thread may already have fetched the vtable entry when it is restored.
    HMODULE self{};
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<const wchar_t*>(&windowThread), &self)) return 23;
    windowThread = GetWindowThreadProcessId(window, &pid);
    pinnedPresentLoad(interfaces);
    return glx_present_observe(path, window);
}

int state()
{
    DWORD pid{};
    if (!armed.load(std::memory_order_acquire) || !target || GetAncestor(target, GA_ROOT) != target ||
        GetWindowThreadProcessId(target, &pid) != windowThread || pid != GetCurrentProcessId()) return -1;
    {
        std::lock_guard<std::mutex> lock(gate);
        for (size_t i = 0; i < patchCount; ++i)
            if (!patches[i].installed || *patches[i].slot != patches[i].hook) return -1;
    }
    return glx_chain_present_ready();
}

int openSdkCommon() { return glx_witness_open_common(); }
int closeSdkCommon() { return glx_witness_close_common(); }

int stop()
{
    if (!windowThread) return 0;
    armed.store(false, std::memory_order_release);
    closeSdkCommon();
    const int result = glx_present_stop();
    if (result == 0)
    {
        target = nullptr;
        patchCount = 0;
        bridge = {};
        sequence.store(0, std::memory_order_relaxed);
        windowThread = 0;
    }
    return result;
}
}

#pragma once
#include <cstdint>

namespace presentSelect {

constexpr uint64_t kWindowMs = 150;
constexpr uint32_t kQualifyPresents = 32;
constexpr uint64_t kSwitchIdleMs = 100;
constexpr uint64_t kHealthWindowMs = 200;

struct Candidate {
    uint64_t identity{}, hwnd{}, lastSeen{};
    uint32_t thread{}, presents{};
};

inline Candidate ObserveCandidate(const Candidate& prev, uint64_t identity, uint64_t hwnd, uint32_t thread,
    uint64_t now, uint64_t qpcFrequency)
{
    const uint64_t window = (qpcFrequency * kWindowMs) / 1000;
    Candidate next{};
    next.identity = identity;
    next.hwnd = hwnd;
    next.thread = thread;
    next.lastSeen = now;
    if (identity && prev.identity == identity && prev.hwnd == hwnd && prev.thread == thread &&
        now >= prev.lastSeen && now - prev.lastSeen <= window)
        next.presents = prev.presents + 1;
    else
        next.presents = 1;
    return next;
}

inline bool ShouldSwitch(uint64_t boundIdentity, uint64_t boundHwnd, uint64_t boundLastActivity,
    const Candidate& cand, uint64_t now, uint64_t qpcFrequency)
{
    if (!cand.identity || !cand.thread || cand.presents < kQualifyPresents) return false;
    if (!boundIdentity) return true;
    if (cand.identity == boundIdentity && cand.hwnd == boundHwnd) return false;
    const uint64_t idle = (qpcFrequency * kSwitchIdleMs) / 1000;
    return now >= boundLastActivity && (now - boundLastActivity) >= idle;
}

// Present1 must stay on the bound render thread; ResizeBuffers is driven by Unity's main thread
// and must neither fault nor overwrite that Present thread binding.
inline bool IsCallbackThreadCompatible(bool present1, uint32_t boundThread, uint32_t currentThread)
{
    if (!present1) return true;
    return !boundThread || boundThread == currentThread;
}

inline bool IsHealthyActivity(uint64_t lastTargetPresent, uint64_t lastCommonBefore, uint64_t now, uint64_t qpcFrequency)
{
    const uint64_t window = (qpcFrequency * kHealthWindowMs) / 1000;
    if (lastTargetPresent && now >= lastTargetPresent && now - lastTargetPresent <= window) return true;
    if (lastCommonBefore && now >= lastCommonBefore && now - lastCommonBefore <= window) return true;
    return false;
}

} // namespace presentSelect

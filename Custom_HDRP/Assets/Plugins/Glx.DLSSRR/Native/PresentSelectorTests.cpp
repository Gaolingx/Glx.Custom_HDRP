#include "PresentTargetSelector.h"
#include <cstdio>
#include <cstdlib>

#define CHECK(expr) do { if (!(expr)) { std::fprintf(stderr, "%d: %s\n", __LINE__, #expr); std::exit(1); } } while (false)

int main()
{
    const uint64_t freq = 10000000;
    const uint64_t ms = freq / 1000;
    presentSelect::Candidate c{};
    for (int i = 1; i <= 32; ++i) {
        c = presentSelect::ObserveCandidate(c, 0x7B90, 0xC10074, 10, ms * (1000 + i), freq);
        CHECK(c.presents == static_cast<uint32_t>(i));
        if (i < 32) CHECK(!presentSelect::ShouldSwitch(0, 0, 0, c, ms * (1000 + i), freq));
    }
    // Initial bind succeeds once qualified.
    CHECK(presentSelect::ShouldSwitch(0, 0, 0, c, ms * 1033, freq));
    // Same target never switches to itself while idle.
    CHECK(!presentSelect::ShouldSwitch(0x7B90, 0xC10074, ms * 1033, c, ms * 5000, freq));

    // A second candidate accumulates while the bound target is still presenting: no switch yet.
    presentSelect::Candidate next{};
    for (int i = 1; i <= 40; ++i)
        next = presentSelect::ObserveCandidate(next, 0x2C80, 0xEE1120, 10, ms * (2000 + i * 4), freq);
    CHECK(next.presents >= presentSelect::kQualifyPresents);
    CHECK(!presentSelect::ShouldSwitch(0x7B90, 0xC10074, ms * 2150, next, ms * 2160, freq));

    // Bound target goes idle >= SwitchIdleMs: active candidate takes over (the fullscreen HWND switch).
    CHECK(presentSelect::ShouldSwitch(0x7B90, 0xC10074, ms * 2000, next, ms * 2000 + ms * 100, freq));

    // Candidate window expires if presents arrive too far apart.
    const auto stale = presentSelect::ObserveCandidate(c, 0x7B90, 0xC10074, 10, c.lastSeen + ms * 151, freq);
    CHECK(stale.presents == 1);
    // Thread change on the same identity resets the streak.
    const auto otherThread = presentSelect::ObserveCandidate(c, 0x7B90, 0xC10074, 11, c.lastSeen + ms * 10, freq);
    CHECK(otherThread.presents == 1);
    // Child HWND change on the same swapchain resets the streak.
    const auto otherHwnd = presentSelect::ObserveCandidate(c, 0x7B90, 0x0830E80, 10, c.lastSeen + ms * 10, freq);
    CHECK(otherHwnd.presents == 1);

    // Health activity window tracks either target Present1 or successful common-before.
    CHECK(presentSelect::IsHealthyActivity(ms * 1000, 0, ms * 1199, freq));
    CHECK(!presentSelect::IsHealthyActivity(ms * 1000, 0, ms * 1201, freq));
    CHECK(presentSelect::IsHealthyActivity(0, ms * 1100, ms * 1200, freq));
    CHECK(!presentSelect::IsHealthyActivity(0, 0, ms * 100, freq));

    // Unity Player calls ResizeBuffers on the main thread while Present1 runs on the render thread.
    CHECK(presentSelect::IsCallbackThreadCompatible(true, 13240, 13240));
    CHECK(!presentSelect::IsCallbackThreadCompatible(true, 13240, 39424));
    CHECK(presentSelect::IsCallbackThreadCompatible(true, 0, 13240));
    CHECK(presentSelect::IsCallbackThreadCompatible(false, 13240, 39424));
    CHECK(presentSelect::IsCallbackThreadCompatible(false, 0, 39424));
    std::puts("PresentSelectorTests PASS");
    return 0;
}

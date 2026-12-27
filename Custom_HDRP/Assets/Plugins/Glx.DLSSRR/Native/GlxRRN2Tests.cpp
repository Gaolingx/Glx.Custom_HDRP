// White-box executable only: access private preparation and mock the session
// without adding test exports or a runtime injection path to the DLL.
#include "GlxDLSSRR.cpp"
#include <cstdlib>

#define CHECK(expr) do { if (!(expr)) { std::fprintf(stderr, "%d: %s\n", __LINE__, #expr); std::exit(1); } } while (false)

namespace {
GlxRRViewportDesc descriptor()
{
    GlxRRViewportDesc d{};
    d.structSize = sizeof(d);
    d.viewportId = 42;
    d.inputWidth = 1280; d.inputHeight = 720;
    d.outputWidth = 1920; d.outputHeight = 1080;
    d.dlssMode = GLX_RR_MODE_QUALITY;
    d.preset = GLX_RR_PRESET_F;
    d.normalRoughnessMode = d.colorBuffersHDR = 1;
    for (int i = 0; i < 16; i += 5) d.worldToCameraView[i] = d.cameraViewToWorld[i] = 1;
    d.worldToCameraView[12] = 7;
    d.cameraViewToWorld[12] = -7;
    return d;
}

void mapping()
{
    auto d = descriptor();
    sl::DLSSDOptions o{};
    using M = sl::DLSSMode;
    using P = sl::DLSSDPreset;
    const M modes[] = {M::eMaxQuality, M::eBalanced, M::eMaxPerformance, M::eUltraPerformance, M::eDLAA};
    const P presets[] = {P::eDefault, P::ePresetD, P::ePresetE, P::ePresetF};
    for (int i = 0; i < 5; ++i) for (int j = 0; j < 4; ++j) {
        d.dlssMode = i + 1; d.preset = j;
        CHECK(options(d, o, 2.5f, 0.75f));
        const P fields[] = {o.qualityPreset, o.balancedPreset, o.performancePreset, o.ultraPerformancePreset, o.dlaaPreset};
        CHECK(o.mode == modes[i] && fields[i] == presets[j]);
        CHECK(o.preExposure == 2.5f && o.exposureScale == 0.75f);
        CHECK(o.worldToCameraView[3].x == 7 && o.cameraViewToWorld[3].x == -7 && o.worldToCameraView[0].w == 0);
        CHECK(o.normalRoughnessMode == sl::DLSSDNormalRoughnessMode::ePacked);
        CHECK(o.colorBuffersHDR == sl::Boolean::eTrue && o.alphaUpscalingEnabled == sl::Boolean::eFalse);
        CHECK(o.indicatorInvertAxisX == sl::Boolean::eFalse && o.indicatorInvertAxisY == sl::Boolean::eTrue);
    }
    d.normalRoughnessMode = 0;
    CHECK(options(d, o) && o.normalRoughnessMode == sl::DLSSDNormalRoughnessMode::eUnpacked);
    CHECK(!options(d, o, NAN, 1) && !options(d, o, 1, 0));
}

unsigned resolutions{};
sl::Result resultCode = sl::Result::eOk;
uint32_t minWidth = 640;
sl::Result fakeOptimal(const sl::DLSSDOptions& o, sl::DLSSDOptimalSettings& s)
{
    CHECK(o.outputWidth == 1920 && o.outputHeight == 1080 && o.qualityPreset == sl::DLSSDPreset::ePresetF);
    s.optimalRenderWidth = 1279; s.optimalRenderHeight = 719;
    s.renderWidthMin = minWidth; s.renderWidthMax = 1920;
    s.renderHeightMin = 360; s.renderHeightMax = 1080;
    return resultCode;
}
sl::Result fakeState(const sl::ViewportHandle& v, sl::DLSSDState& s)
{
    CHECK(uint32_t(v) == 42);
    s.estimatedVRAMUsageInBytes = 0x123456789ULL;
    return resultCode;
}
sl::Result fakeResolve(sl::Feature f, const char* name, void*& fn)
{
    ++resolutions;
    CHECK(f == sl::kFeatureDLSS_RR);
    if (!strcmp(name, "slDLSSDGetOptimalSettings")) fn = reinterpret_cast<void*>(&fakeOptimal);
    else if (!strcmp(name, "slDLSSDGetState")) fn = reinterpret_cast<void*>(&fakeState);
    else CHECK(false);
    return sl::Result::eOk;
}

void queries()
{
    auto d = descriptor();
    d.inputWidth = d.inputHeight = 0; // Query precedes input selection.
    uint32_t w = 11, h = 12;
    auto querySize = [&] { return glx_rr_get_optimal_settings(&d, &w, &h); };
    CHECK(querySize() == GLX_RR_E_NOT_INITIALIZED);
    session.initialized = session.bound = true;
    CHECK(querySize() == GLX_RR_E_UNSUPPORTED);
    session.supported = true;
    CHECK(querySize() == GLX_RR_E_UNAVAILABLE);
    session.resolve = fakeResolve;
    auto reject = [&] { CHECK(querySize() == GLX_RR_E_INVALID_ARG); d = descriptor(); };
    d.structSize--; reject();
    d.colorBuffersHDR = 0; reject();
    d.alphaUpscaling = 1; reject();
    d.normalRoughnessMode = 2; reject();
    d.preset = 4; reject();
    d.dlssMode = 0; reject();
    d.dlssMode = 6; reject();
    d.outputWidth = 0; reject();
    d.outputHeight = 16385; reject();
    d.cameraViewToWorld[7] = NAN; reject();
    CHECK(resolutions == 0);
    minWidth = 1280;
    CHECK(querySize() == GLX_RR_E_STREAMLINE);
    minWidth = 640;
    resultCode = sl::Result::eErrorFeatureNotSupported;
    CHECK(querySize() == GLX_RR_E_UNSUPPORTED && w == 11 && h == 12);
    resultCode = sl::Result::eOk;
    d.inputWidth = d.inputHeight = 0;
    CHECK(querySize() == GLX_RR_OK && w == 1279 && h == 719);
    uint64_t bytes = 5;
    CHECK(glx_rr_get_state(9, &bytes) != GLX_RR_OK);
    session.active = {9, descriptor(), false};
    CHECK(glx_rr_get_state(9, &bytes) != GLX_RR_OK);
    session.active.allocated = true;
    CHECK(glx_rr_get_state(42, &bytes) != GLX_RR_OK && bytes == 5);
    resultCode = sl::Result::eErrorD3DAPI;
    CHECK(glx_rr_get_state(9, &bytes) == GLX_RR_E_DEVICE && bytes == 5);
    resultCode = sl::Result::eOk;
    CHECK(glx_rr_get_state(9, &bytes) == GLX_RR_OK && bytes == 0x123456789ULL);
    session.active = {};
}

void commands()
{
    const auto before = resolutions;
    auto d = descriptor();
    uint32_t handle = 7;
    int32_t id = 99;
    CHECK(glx_rr_create_viewport(&d, &handle, &id) == GLX_RR_E_UNAVAILABLE && !id && !handle);
    CHECK(!glx_rr_get_render_event_func() && !session.active.handle);
    ViewportPlan plan{};
    CHECK(planViewport({}, d, 9, false, plan).code == GLX_RR_OK && plan.count == 2);
    CHECK(plan.commands[0].event == GLX_RR_EVENT_VIEWPORT_CREATE && plan.commands[1].event == GLX_RR_EVENT_VIEWPORT_ALLOCATE);
    CHECK(plan.commands[1].initial.preExposure == 1 && plan.commands[1].initial.exposureScale == 1);
    session.active = plan.commands[0].viewport;
    id = 99;
    CHECK(glx_rr_allocate_viewport(9, &id) == GLX_RR_E_UNAVAILABLE && !id && !session.active.allocated);
    session.active.allocated = true;
    id = 99;
    CHECK(glx_rr_destroy_viewport(9, &id) == GLX_RR_E_UNAVAILABLE && !id && session.active.allocated);
    CHECK(glx_rr_update_viewport(9, &d, &id) == GLX_RR_E_UNSUPPORTED && !id);
    d.worldToCameraView[12] = 8;
    CHECK(session.active.desc.worldToCameraView[12] == 7);
    CHECK(planViewport(session.active, d, 10, false, plan).code == GLX_RR_OK && !plan.count);
    for (int change = 0; change < 5; ++change) {
        auto next = d;
        if (change == 0) next.dlssMode = GLX_RR_MODE_BALANCED;
        if (change == 1) next.preset = GLX_RR_PRESET_D;
        if (change == 2) next.outputWidth += 2;
        if (change == 3) next.inputHeight -= 2;
        CHECK(planViewport(session.active, next, 10, change == 4, plan).code == GLX_RR_OK && plan.count == 3);
        CHECK(plan.commands[0].event == GLX_RR_EVENT_VIEWPORT_RELEASE && plan.commands[0].viewport.handle == 9);
        CHECK(plan.commands[1].event == GLX_RR_EVENT_VIEWPORT_CREATE && plan.commands[1].viewport.handle == 10);
        CHECK(plan.commands[2].event == GLX_RR_EVENT_VIEWPORT_ALLOCATE && plan.commands[2].viewport.handle == 10);
        Viewport rebuilt{10, next, true};
        CHECK(planViewport(rebuilt, next, 11, false, plan).code == GLX_RR_OK && !plan.count);
    }
    d.inputWidth = 0;
    CHECK(planViewport(session.active, d, 10, false, plan).code == GLX_RR_E_INVALID_ARG && !plan.count);
    CHECK(resolutions == before);
}
}

int main()
{
    mapping();
    queries();
    commands();
    std::puts("PASS: N2 mapping, mock queries, dry-run rebuilds and disconnected events");
}

// White-box only: no SL calls, no GPU pointers or runtime injection path.
#include "GlxDLSSRR.cpp"
#include <cstdlib>
#include <utility>
#define CHECK(expr) do { if (!(expr)) { std::fprintf(stderr, "%d: %s\n", __LINE__, #expr); std::exit(1); } } while (false)

namespace {
struct Fixture {
    ViewportPlan plan{};
    Viewport active{};
    GlxRRResourceDesc inputs[9]{};
    GlxRRFrameDesc f{};
    n3::Frame frame{};
    bool sss;
    explicit Fixture(bool enabled = false, unsigned hdr = 26) : sss(enabled)
    {
        GlxRRViewportDesc d{sizeof(d), 42, 1280, 720, 1920, 1080, GLX_RR_MODE_QUALITY, GLX_RR_PRESET_F, 1, 1};
        f.structSize = sizeof(f); f.viewportId = 42; f.frameIndex = 17;
        f.preExposure = 2; f.exposureScale = 1;
        auto& c = f.constants;
        for (int i = 0; i < 16; i += 5) {
            d.worldToCameraView[i] = d.cameraViewToWorld[i] = 1;
            c.cameraViewToClip[i] = c.clipToCameraView[i] = c.prevClipToClip[i] = c.clipToPrevClip[i] = 1;
        }
        c.prevClipToClip[12] = 3; c.clipToPrevClip[12] = -3;
        c.cameraNear = .1f; c.cameraFar = 100; c.cameraFOV = 1; c.aspectRatio = 16.f/9;
        c.cameraRight[0] = c.cameraUp[1] = c.cameraForward[2] = 1;
        c.depthInverted = c.reset = 1; c.mvecScaleX = c.mvecScaleY = 1; c.jitterOffsetX = -.25f;
        CHECK(planViewport({}, d, 7, false, plan).code == GLX_RR_OK && plan.count == 2);
        CHECK(plan.commands[0].event == GLX_RR_EVENT_VIEWPORT_CREATE);
        active = plan.commands[0].viewport;
        const unsigned formats[] = {0, hdr, hdr, 40, 34, 10, 10, 10, 41, hdr, 54, hdr};
        f.resources = inputs;
        for (unsigned i = 1; i <= 11; ++i) {
            const bool full = i == 2 || i == 11;
            GlxRRResourceDesc r{100 + i, 5, full ? 1920u : 1280u, full ? 1080u : 720u,
                formats[i], i, i == 2 ? 8 : i == 11 ? 0x800 : 0x40, 2, 0};
            if (i == 2) f.rrOutput = r;
            else if (i == 11) f.fallbackColor = r;
            else if (i != 10 || sss) inputs[f.resourceCount++] = r;
        }
        std::swap(inputs[0], inputs[1]);
        CHECK(snapshot() == GLX_RR_OK);
    }
    GlxRRResult snapshot() { return n3::snapshot(active, f, sss, 5, frame).code; }
};

// Initial options/allocate, token/constants/options/tags/evaluate, clear + six rebinds,
// then (failure only) transition/copy/transition back.
const std::string restored = "!012345", fallbackCopy = restored + "<X>", stages = "TCOGE";
struct Sink {
    const n3::Frame& expected;
    std::string log, fail;
    unsigned stale{};
    int state = 8;
    bool step(char op) { log += op; return fail.find(op) == std::string::npos; }
    bool matches(const GlxRRResourceDesc& r) {
        return r.semantic != stale && r.nativeResource == 100 + r.semantic && r.resourceGeneration == 5 &&
            r.resourceState == (r.semantic == 2 ? state : r.semantic == 11 ? 0x800 : 0x40);
    }
    bool setOptions(unsigned id, const sl::DLSSDOptions& o) {
        CHECK(id == 42 && o.outputWidth == 1920 && o.outputHeight == 1080 && o.exposureScale == 1);
        CHECK(o.mode == sl::DLSSMode::eMaxQuality && o.qualityPreset == sl::DLSSDPreset::ePresetF);
        CHECK(o.normalRoughnessMode == sl::DLSSDNormalRoughnessMode::ePacked && o.colorBuffersHDR == sl::Boolean::eTrue);
        CHECK(o.preExposure == 1 || o.preExposure == 2);
        return step(o.preExposure == 1 ? 'I' : 'O');
    }
    bool allocate(sl::Feature featureId, unsigned id) { CHECK(featureId == sl::kFeatureDLSS_RR && id == 42); return step('A'); }
    unsigned token(unsigned index) { CHECK(index == 17); return step('T') ? 93 : 0; }
    bool setConstants(unsigned id, unsigned t, const sl::Constants& c) {
        CHECK(id == 42 && t == 93 && c.reset == sl::Boolean::eTrue && c.depthInverted == sl::Boolean::eTrue);
        CHECK(c.prevClipToClip[3].x == 3 && c.clipToPrevClip[3].x == -3 && c.jitterOffset.x == -.25f);
        CHECK(c.motionVectorsJittered == sl::Boolean::eFalse && c.mvecScale.x == 1 && c.mvecScale.y == 1);
        return step('C');
    }
    bool tag(unsigned id, unsigned t, const sl::ResourceTag* tags, unsigned count) {
        CHECK(id == 42 && t == 93 && count == expected.tagCount);
        const unsigned types[] = {3, 4, 0, 1, 7, 8, 14, 42, 40, 58};
        for (unsigned i = 0; i < count; ++i) {
            const auto& r = expected.slots[i+1]; const auto& tag = tags[i];
            CHECK(tag.type == types[i] && tag.lifecycle == sl::ResourceLifecycle::eValidUntilPresent && tag.resource);
            const auto& tex = *tag.resource;
            CHECK(tex.type == sl::ResourceType::eTex2d && reinterpret_cast<uintptr_t>(tex.native) == 101 + i);
            CHECK(tex.width == r.width && tex.height == r.height && tex.nativeFormat == r.dxgiFormat && tex.state == r.resourceState);
        }
        return step('G');
    }
    bool evaluate(sl::Feature featureId, unsigned id, unsigned t) {
        CHECK(featureId == sl::kFeatureDLSS_RR && id == 42 && t == 93); return step('E');
    }
    bool clearTemporaryState() { return step('!'); }
    bool rebind(n3::Binding b) { return step('0' + static_cast<int>(b)); }
    bool transition(const GlxRRResourceDesc& r, int before, int after) {
        CHECK(r.semantic == 2 && before == state && after == (before == 8 ? 0x400 : 8));
        if (!step(before == 8 ? '<' : '>')) return false;
        state = after; return true;
    }
    bool copy(const GlxRRResourceDesc& src, const GlxRRResourceDesc& dst) {
        CHECK(state == 0x400 && src.nativeResource == 111 && dst.nativeResource == 102);
        CHECK(src.width == dst.width && src.height == dst.height && src.dxgiFormat == dst.dxgiFormat);
        return step('X');
    }
};

void success() {
    for (bool sss : {false, true}) for (auto hdr : {10u, 26u}) {
        Fixture x(sss, hdr); Sink cmd{x.frame};
        x.f = {}; for (auto& r : x.inputs) r = {};
        CHECK(x.frame.tagCount == (sss ? 10 : 9));
        CHECK(n3::allocate(x.plan.commands[1], x.active, cmd) == GLX_RR_OK);
        CHECK(n3::execute(x.frame, x.active, cmd).outcome == GLX_RR_OUTCOME_SUCCESS);
        CHECK(cmd.log == "IA" + restored + stages + restored && !session.active.handle);
        ViewportPlan reuse{};
        CHECK(planViewport(x.active, x.active.desc, 0, false, reuse).code == GLX_RR_OK && !reuse.count);
        CHECK(n3::allocate(x.plan.commands[1], x.active, cmd) == GLX_RR_E_INVALID_ARG);
        cmd.log.clear();
        CHECK(n3::execute(x.frame, x.active, cmd).code == GLX_RR_OK && cmd.log == stages + restored);
    }
}

void failures() {
    for (const char* op : {"I", "A", "!"}) {
        Fixture x; Sink cmd{x.frame, {}, op};
        CHECK(n3::allocate(x.plan.commands[1], x.active, cmd) != GLX_RR_OK && !x.active.allocated);
        CHECK(cmd.log == (*op == 'I' ? "I" : "IA") + restored);
        cmd.log.clear(); cmd.fail.clear();
        CHECK(n3::execute(x.frame, x.active, cmd).outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK && cmd.log == fallbackCopy);
    }
    Fixture x; x.active.allocated = true;
    for (unsigned i = 0; i < stages.size(); ++i) {
        Sink cmd{x.frame, {}, stages.substr(i, 1)};
        auto result = n3::execute(x.frame, x.active, cmd);
        CHECK(result.code == GLX_RR_E_STREAMLINE && result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK);
        CHECK(cmd.log == stages.substr(0, i+1) + fallbackCopy && cmd.state == 8);
    }
    for (auto op : restored) {
        Sink cmd{x.frame, {}, std::string(1, op)};
        CHECK(n3::execute(x.frame, x.active, cmd).outcome == GLX_RR_OUTCOME_NOT_SUBMITTED && cmd.log == stages + restored);
    }
    for (const char* op : {"E<", "EX", "E>", "E2"}) {
        Sink cmd{x.frame, {}, op};
        CHECK(n3::execute(x.frame, x.active, cmd).outcome == GLX_RR_OUTCOME_NOT_SUBMITTED);
        CHECK(cmd.log == stages + restored + (op[1] == '<' ? "<" : op[1] == '2' ? "" : "<X>"));
    }
    for (unsigned stale : {1, 2, 11}) {
        Sink cmd{x.frame, {}, {}, stale};
        auto result = n3::execute(x.frame, x.active, cmd);
        CHECK(result.outcome == (stale == 1 ? GLX_RR_OUTCOME_SPATIAL_FALLBACK : GLX_RR_OUTCOME_NOT_SUBMITTED));
        CHECK(cmd.log == (stale == 1 ? fallbackCopy : restored));
    }
    for (unsigned h : {0, 8}) {
        x.active.handle = h; Sink cmd{x.frame};
        CHECK(n3::execute(x.frame, x.active, cmd).code == GLX_RR_E_DEVICE && cmd.log == fallbackCopy);
    }
}

void invalidInputs() {
    auto reject = [](auto change) {
        Fixture x; change(x);
        CHECK(x.snapshot() == GLX_RR_E_INVALID_ARG && x.frame.index == 17 && x.frame.slots[3].nativeResource == 103);
    };
    reject([](Fixture& x){ x.f.structSize--; });
    reject([](Fixture& x){ x.f.viewportId++; });
    reject([](Fixture& x){ x.f.frameIndex = 0; });
    reject([](Fixture& x){ x.f.constants.clipToPrevClip[6] = NAN; });
    reject([](Fixture& x){ x.f.constants.cameraViewToClipPrev[0] = 1; });
    reject([](Fixture& x){ x.f.constants.mvecScaleY = -1; });
    reject([](Fixture& x){ x.f.constants.motionVectorsJittered = 1; });
    reject([](Fixture& x){ x.f.preExposure = 0; });
    reject([](Fixture& x){ x.f.exposureScale = 2; });
    reject([](Fixture& x){ x.f.resources = nullptr; });
    reject([](Fixture& x){ x.sss = true; });
    reject([](Fixture& x){ x.f.resourceCount++; });
    reject([](Fixture& x){ x.inputs[0].semantic = 1; });
    reject([](Fixture& x){ x.inputs[0].semantic = 11; });
    reject([](Fixture& x){ x.inputs[0].nativeResource = 0; });
    reject([](Fixture& x){ x.inputs[0].resourceGeneration--; });
    reject([](Fixture& x){ x.inputs[0].width--; });
    reject([](Fixture& x){ x.inputs[0].lifecycle = 1; });
    reject([](Fixture& x){ x.inputs[0].optional = 1; });
    reject([](Fixture& x){ x.inputs[0].resourceState = 0; });
    reject([](Fixture& x){ x.f.rrOutput.resourceState = 0x40; });
    reject([](Fixture& x){ x.f.fallbackColor.nativeResource = 102; });
    reject([](Fixture& x){ x.f.fallbackColor.dxgiFormat = 10; });
    reject([](Fixture& x){ x.f.fallbackColor.height--; });
    for (unsigned i = 0; i < 9; ++i) {
        Fixture x(true); x.inputs[i].dxgiFormat = 0; CHECK(x.snapshot() == GLX_RR_E_INVALID_ARG);
    }
}

void disconnectedABI() {
    Fixture x; int32_t id = 99, failure = 77; GlxRRExecutionOutcome outcome = GLX_RR_OUTCOME_SUCCESS;
    CHECK(glx_rr_submit_frame(nullptr, &id) == GLX_RR_E_INVALID_ARG && !id);
    CHECK(glx_rr_submit_frame(&x.f, &id) == GLX_RR_E_NOT_INITIALIZED && !id);
    session.initialized = session.bound = session.supported = true;
    CHECK(glx_rr_submit_frame(&x.f, &id) == GLX_RR_E_UNAVAILABLE && !id && !glx_rr_get_render_event_func());
    CHECK(glx_rr_get_submission_result(1, &outcome, &failure) == GLX_RR_E_UNAVAILABLE);
    CHECK(outcome == GLX_RR_OUTCOME_NOT_SUBMITTED && failure == 77);
    char text[100]{};
    CHECK(glx_rr_get_last_error(text, sizeof(text)) == GLX_RR_OK && std::strstr(text, "not connected"));
    CHECK(glx_rr_get_last_error(text, 1) == GLX_RR_E_INVALID_ARG && !text[0]);
}
}
int main() {
    success(); failures(); invalidInputs(); disconnectedABI();
    std::puts("N3 offline mock only: binding, order, restore, fallback and disconnected ABI passed");
}

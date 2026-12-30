// White-box only: no Streamline calls or runtime injection path.
#include "GlxDLSSRR.cpp"
#ifdef GLX_RR_N3_WARP_TESTS
#include <wrl/client.h>
#endif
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
        auto active = x.active;
        Sink cmd{x.frame, {}, std::string(1, op)};
        CHECK(n3::execute(x.frame, active, cmd).outcome == GLX_RR_OUTCOME_NOT_SUBMITTED && cmd.log == stages + restored);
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

void allocationRestoreFailureRequiresRelease() {
    for (char op : restored) {
        Fixture x;
        Sink cmd{x.frame, {}, std::string(1, op)};
        const auto& allocate = x.plan.commands[1];
        CHECK(n3::allocate(allocate, x.active, cmd) == GLX_RR_E_DEVICE && !x.active.allocated);
        CHECK(cmd.log == "IA" + restored);
        cmd.log.clear(); cmd.fail.clear();
        ViewportCommand retry{};
        CHECK(prepare(x.active, GLX_RR_EVENT_VIEWPORT_ALLOCATE, x.active.handle, nullptr, retry).code == GLX_RR_E_INVALID_ARG);
        CHECK(n3::allocate(allocate, x.active, cmd) == GLX_RR_E_INVALID_ARG && cmd.log.empty());
        const auto result = n3::execute(x.frame, x.active, cmd);
        CHECK(result.code == GLX_RR_E_DEVICE && result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK && cmd.log == fallbackCopy);
        ViewportPlan next{};
        CHECK(planViewport(x.active, x.active.desc, 8, false, next).code == GLX_RR_OK && next.count == 3);
        CHECK(next.commands[0].event == GLX_RR_EVENT_VIEWPORT_RELEASE && next.commands[0].viewport.handle == 7);
        CHECK(next.commands[1].event == GLX_RR_EVENT_VIEWPORT_CREATE && next.commands[1].viewport.handle == 8);
        CHECK(next.commands[2].event == GLX_RR_EVENT_VIEWPORT_ALLOCATE && next.commands[2].viewport.handle == 8);
        CHECK(!session.active.handle && !glx_rr_get_render_event_func());
    }
}

void executionFailureRequiresRelease() {
    for (const char* op : {"!", "0", "1", "2", "3", "4", "5"}) {
        Fixture x; Sink cmd{x.frame};
        CHECK(n3::allocate(x.plan.commands[1], x.active, cmd) == GLX_RR_OK);
        cmd.log.clear(); cmd.fail = op;
        auto result = n3::execute(x.frame, x.active, cmd);
        CHECK(result.code == GLX_RR_E_DEVICE && result.outcome == GLX_RR_OUTCOME_NOT_SUBMITTED);
        CHECK(cmd.log == stages + restored);
        Sink retry{x.frame};
        result = n3::execute(x.frame, x.active, retry);
        CHECK(result.code == GLX_RR_E_DEVICE && result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK);
        CHECK(retry.log == fallbackCopy);
        CHECK(!x.active.allocated && x.active.requiresRelease);
        retry.log.clear();
        CHECK(n3::allocate(x.plan.commands[1], x.active, retry) == GLX_RR_E_INVALID_ARG && retry.log.empty());
        ViewportPlan next{};
        CHECK(planViewport(x.active, x.active.desc, 8, false, next).code == GLX_RR_OK && next.count == 3);
        CHECK(next.commands[0].event == GLX_RR_EVENT_VIEWPORT_RELEASE && next.commands[0].viewport.handle == 7);
        CHECK(next.commands[1].event == GLX_RR_EVENT_VIEWPORT_CREATE && next.commands[1].viewport.handle == 8);
        CHECK(next.commands[2].event == GLX_RR_EVENT_VIEWPORT_ALLOCATE && next.commands[2].viewport.handle == 8);
    }

    Fixture x; Sink cmd{x.frame};
    CHECK(n3::allocate(x.plan.commands[1], x.active, cmd) == GLX_RR_OK);
    auto stale = x.frame;
    stale.handle = 8;
    cmd.log.clear();
    const auto result = n3::execute(stale, x.active, cmd);
    CHECK(result.code == GLX_RR_E_DEVICE && result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK);
    CHECK(cmd.log == fallbackCopy && x.active.allocated && !x.active.requiresRelease);
    cmd.log.clear();
    CHECK(n3::execute(x.frame, x.active, cmd).code == GLX_RR_OK && cmd.log == stages + restored);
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
void submissionRing()
{
    constexpr n3::Result success{GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS};
    constexpr n3::Result rejected{GLX_RR_E_DEVICE, GLX_RR_OUTCOME_NOT_SUBMITTED};
    n4::SubmissionRing ring;
    Fixture x;
    int32_t frameId{}, createId{}, futureId{}, unused = 80;
    auto work = n4::FrameWork{x.frame, {}};
    auto create = x.plan.commands[0];
    CHECK(ring.enqueue(0, work, unused) == GLX_RR_E_INVALID_ARG && unused == 0);
    auto forged = create;
    forged.event = GLX_RR_EVENT_EVALUATE;
    CHECK(ring.enqueue(1, forged, unused) == GLX_RR_E_INVALID_ARG && unused == 0);
    CHECK(ring.enqueue(100, work, frameId) == GLX_RR_OK && frameId == 1);
    CHECK(ring.enqueue(100, create, createId) == GLX_RR_OK && createId > frameId);
    CHECK(ring.enqueue(101, create, futureId) == GLX_RR_OK && futureId > createId);
    CHECK(!ring.claim(GLX_RR_EVENT_EVALUATE, frameId));
    CHECK(ring.commitEmission(frameId) && !ring.commitEmission(frameId));
    CHECK(ring.commitEmission(futureId));
    CHECK(!ring.claim(GLX_RR_EVENT_EVALUATE, futureId));
    CHECK(!ring.claim(GLX_RR_EVENT_EVALUATE, -1));
    auto pending = GLX_RR_OUTCOME_SUCCESS;
    int32_t failure = 963;
    CHECK(ring.query(frameId, pending, failure) == GLX_RR_E_PENDING);
    CHECK(pending == GLX_RR_OUTCOME_QUEUED && failure == 963);
    work.frame = {};
    const auto* claimed = ring.claim(GLX_RR_EVENT_EVALUATE, frameId);
    CHECK(claimed && std::get<n4::FrameWork>(*claimed).frame.index == 17);
    CHECK(std::get<n4::FrameWork>(*claimed).frame.slots[GLX_RR_SEMANTIC_DEPTH].nativeResource == 103);
    CHECK(!ring.claim(GLX_RR_EVENT_EVALUATE, frameId));
    CHECK(!ring.finish(frameId, success));
    CHECK(ring.query(frameId, pending, failure) == GLX_RR_E_PENDING && failure == 963);
    ring.stop();
    CHECK(ring.enqueue(101, create, unused) == GLX_RR_E_UNAVAILABLE && unused == 0);
    CHECK(!ring.commitEmission(createId));
    ring.discardUnemittedThrough(101);
    CHECK(!ring.drained() && !ring.resume());
    CHECK(ring.query(createId, pending, failure) == GLX_RR_OK &&
        pending == GLX_RR_OUTCOME_QUEUE_FAILED && failure == GLX_RR_E_UNAVAILABLE);
    CHECK(!ring.claim(GLX_RR_EVENT_VIEWPORT_CREATE, createId));
    CHECK(ring.query(futureId, pending, failure) == GLX_RR_E_PENDING && pending == GLX_RR_OUTCOME_QUEUED);
    CHECK(ring.finish(frameId, rejected));
    CHECK(!ring.finish(frameId, rejected));
    CHECK(ring.query(frameId, pending, failure) == GLX_RR_OK &&
        pending == GLX_RR_OUTCOME_NOT_SUBMITTED && failure == GLX_RR_E_DEVICE);
    CHECK(ring.claim(GLX_RR_EVENT_VIEWPORT_CREATE, futureId));
    CHECK(ring.finish(futureId, success) && ring.drained() && ring.resume());
    ring.discardUnemittedThrough(99);
    CHECK(ring.enqueue(100, create, unused) == GLX_RR_E_INVALID_ARG && unused == 0);

    int32_t prior = futureId;
    for (unsigned i = 0; i < n4::SubmissionRing::capacity; ++i) {
        int32_t id{};
        CHECK(ring.enqueue(102, create, id) == GLX_RR_OK && id == prior + 1);
        prior = id;
    }
    CHECK(ring.enqueue(102, create, unused) == GLX_RR_E_UNAVAILABLE && unused == 0);
    ring.discardUnemittedThrough(102);
    CHECK(ring.drained());
    for (unsigned i = 0; i < n4::SubmissionRing::resultCapacity; ++i) {
        int32_t id{};
        CHECK(ring.enqueue(103, create, id) == GLX_RR_OK && id == prior + 1);
        CHECK(ring.commitEmission(id));
        CHECK(ring.claim(GLX_RR_EVENT_VIEWPORT_CREATE, id) && ring.finish(id, success));
        prior = id;
    }
    CHECK(ring.query(futureId, pending, failure) == GLX_RR_E_INVALID_ARG && pending == GLX_RR_OUTCOME_NOT_SUBMITTED);
    CHECK(ring.query(prior, pending, failure) == GLX_RR_OK && pending == GLX_RR_OUTCOME_SUCCESS && failure == GLX_RR_OK);
    CHECK(ring.drained());
    std::puts("N4 submission ring: immutable payload, exhaustion, expiry, result rollover, and stop/resume passed (offline)");
}

void bootstrapPair()
{
    Fixture x;
    n4::SubmissionRing ring;
    const auto allocate = x.plan.commands[1];
    n4::FrameWork frame{x.frame, {5}};
    n4::BootstrapIds ids{91, 92};
    int32_t id = 99;
    CHECK(ring.enqueue(1, allocate, id) == GLX_RR_E_INVALID_ARG && !id);
    auto mismatched = frame;
    mismatched.frame.handle++;
    CHECK(ring.enqueueBootstrap(1, allocate, mismatched, ids) == GLX_RR_E_INVALID_ARG && !ids.allocate && !ids.evaluate);
    mismatched = frame;
    mismatched.frame.slots[n3::output].width--;
    CHECK(ring.enqueueBootstrap(1, allocate, mismatched, ids) == GLX_RR_E_INVALID_ARG);
    mismatched = frame;
    mismatched.frame.constants.reset = sl::Boolean::eFalse;
    CHECK(ring.enqueueBootstrap(1, allocate, mismatched, ids) == GLX_RR_E_INVALID_ARG);
    for (unsigned i = 1; i < n4::SubmissionRing::capacity; ++i)
        CHECK(ring.enqueue(1, x.plan.commands[0], id) == GLX_RR_OK && id == static_cast<int32_t>(i));
    CHECK(ring.enqueueBootstrap(1, allocate, frame, ids) == GLX_RR_E_UNAVAILABLE && !ids.allocate && !ids.evaluate);
    CHECK(ring.enqueue(1, x.plan.commands[0], id) == GLX_RR_OK && id == n4::SubmissionRing::capacity);
    ring.discardUnemittedThrough(1);
    CHECK(ring.drained());
    CHECK(ring.enqueueBootstrap(1, allocate, frame, ids) == GLX_RR_E_INVALID_ARG);
    CHECK(ring.enqueueBootstrap(2, allocate, frame, ids) == GLX_RR_OK && ids.allocate == id + 1 && ids.evaluate == id + 2);
    frame = {};
    CHECK(!ring.commitEmission(ids.evaluate));
    CHECK(!ring.commitEmission(ids.allocate));
    CHECK(!ring.commitEmission(ids.allocate, ids.allocate));
    CHECK(!ring.claim(GLX_RR_EVENT_VIEWPORT_ALLOCATE, ids.allocate));
    CHECK(ring.commitEmission(ids.allocate, ids.evaluate));
    ring.discardUnemittedThrough(2);
    CHECK(!ring.claim(GLX_RR_EVENT_EVALUATE, ids.evaluate));
    CHECK(!ring.claim(GLX_RR_EVENT_EVALUATE, ids.allocate));
    const auto* work = ring.claim(GLX_RR_EVENT_VIEWPORT_ALLOCATE, ids.allocate);
    CHECK(work);
    const auto& initial = std::get<n4::BootstrapWork>(*work);
    CHECK(initial.allocate.viewport.handle == 7 && initial.firstFrame.frame.index == 17 && initial.firstFrame.textures.generation == 5);
    CHECK(!ring.claim(GLX_RR_EVENT_EVALUATE, ids.evaluate));
    CHECK(!ring.finish(ids.allocate, {GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS}));
    CHECK(!ring.claim(GLX_RR_EVENT_EVALUATE, ids.evaluate));
    CHECK(ring.finish(ids.allocate, {GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_NOT_SUBMITTED}));
    const auto* evaluated = ring.claim(GLX_RR_EVENT_EVALUATE, ids.evaluate);
    CHECK(evaluated);
    const auto& snapshot = std::get<n4::FrameWork>(*evaluated);
    CHECK(snapshot.frame.index == 17 && snapshot.textures.generation == 5 && snapshot.frame.slots[n3::output].nativeResource == 102);
    CHECK(ring.finish(ids.evaluate, {GLX_RR_E_DEVICE, GLX_RR_OUTCOME_NOT_SUBMITTED}) && ring.drained());
    frame = {x.frame, {6}};
    CHECK(ring.enqueueBootstrap(3, allocate, frame, ids) == GLX_RR_E_INVALID_ARG);
    frame.textures.generation = 5;
    CHECK(ring.enqueueBootstrap(3, allocate, frame, ids) == GLX_RR_OK);
    ring.discardUnemittedThrough(3);
    CHECK(ring.drained() && !ring.claim(GLX_RR_EVENT_VIEWPORT_ALLOCATE, ids.allocate) && !ring.claim(GLX_RR_EVENT_EVALUATE, ids.evaluate));
    int32_t create{}, foreign{};
    CHECK(ring.enqueue(4, x.plan.commands[0], create) == GLX_RR_OK);
    CHECK(ring.enqueueBootstrap(4, allocate, frame, ids) == GLX_RR_OK);
    CHECK(ring.enqueue(5, frame, foreign) == GLX_RR_OK);
    const int32_t partial[]{create, ids.allocate};
    const int32_t reversed[]{create, ids.evaluate, ids.allocate};
    const int32_t mixed[]{create, ids.allocate, ids.evaluate, foreign};
    CHECK(!ring.commitEmissionBatch(partial, _countof(partial)));
    CHECK(!ring.commitEmissionBatch(reversed, _countof(reversed)));
    CHECK(!ring.commitEmissionBatch(mixed, _countof(mixed)));
    CHECK(!ring.claim(GLX_RR_EVENT_VIEWPORT_CREATE, create));
    CHECK(!ring.claim(GLX_RR_EVENT_VIEWPORT_ALLOCATE, ids.allocate));
    const int32_t batch[]{create, ids.allocate, ids.evaluate};
    CHECK(ring.commitEmissionBatch(batch, _countof(batch)));
    CHECK(!ring.commitEmissionBatch(batch, _countof(batch)));
    ring.stop();
    ring.discardUnemittedThrough(5);
    CHECK(!ring.claim(GLX_RR_EVENT_EVALUATE, foreign));
    CHECK(ring.claim(GLX_RR_EVENT_VIEWPORT_CREATE, create));
    CHECK(ring.finish(create, {GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS}));
    CHECK(ring.claim(GLX_RR_EVENT_VIEWPORT_ALLOCATE, ids.allocate));
    CHECK(ring.finish(ids.allocate, {GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_NOT_SUBMITTED}));
    CHECK(ring.claim(GLX_RR_EVENT_EVALUATE, ids.evaluate));
    CHECK(ring.finish(ids.evaluate, {GLX_RR_E_DEVICE, GLX_RR_OUTCOME_NOT_SUBMITTED}) && ring.drained());
    CHECK(ring.resume());
    for (unsigned i = 0; i < n4::SubmissionRing::capacity - 2; ++i)
        CHECK(ring.enqueue(6, x.plan.commands[0], id) == GLX_RR_OK);
    CHECK(ring.enqueueBootstrap(6, allocate, frame, ids, &x.plan.commands[0]) == GLX_RR_E_UNAVAILABLE &&
        !ids.create && !ids.allocate && !ids.evaluate);
    ring.discardUnemittedThrough(6);
    CHECK(ring.enqueueBootstrap(7, allocate, frame, ids, &x.plan.commands[0]) == GLX_RR_OK &&
        ids.create == id + 1 && ids.allocate == id + 2 && ids.evaluate == id + 3);
    const int32_t unhanded[]{ids.create, ids.allocate, ids.evaluate};
    CHECK(!ring.commitEmission(ids.create));
    CHECK(!ring.commitEmission(ids.allocate, ids.evaluate));
    CHECK(ring.commitEmissionBatch(unhanded, _countof(unhanded)));
    CHECK(!ring.cancelProvenUnhandedBatch(unhanded, 2));
    const int32_t duplicate[]{ids.create, ids.allocate, ids.allocate};
    CHECK(!ring.cancelProvenUnhandedBatch(duplicate, _countof(duplicate)));
    CHECK(ring.cancelProvenUnhandedBatch(unhanded, _countof(unhanded)) && ring.drained());
    CHECK(!ring.cancelProvenUnhandedBatch(unhanded, _countof(unhanded)));
    GlxRRExecutionOutcome outcome{};
    int32_t failure{};
    for (const auto ticket : unhanded) {
        CHECK(ring.query(ticket, outcome, failure) == GLX_RR_OK);
        CHECK(outcome == GLX_RR_OUTCOME_QUEUE_FAILED && failure == GLX_RR_E_UNAVAILABLE);
    }
    CHECK(!ring.claim(GLX_RR_EVENT_VIEWPORT_CREATE, ids.create));
    CHECK(!ring.claim(GLX_RR_EVENT_VIEWPORT_ALLOCATE, ids.allocate));
    CHECK(!ring.claim(GLX_RR_EVENT_EVALUATE, ids.evaluate));
    CHECK(ring.enqueueBootstrap(8, allocate, frame, ids, &x.plan.commands[0]) == GLX_RR_OK);
    const int32_t recording[]{ids.create, ids.allocate, ids.evaluate};
    CHECK(ring.commitEmissionBatch(recording, _countof(recording)));
    CHECK(!ring.claim(GLX_RR_EVENT_VIEWPORT_ALLOCATE, ids.allocate));
    CHECK(ring.claim(GLX_RR_EVENT_VIEWPORT_CREATE, ids.create));
    CHECK(!ring.cancelProvenUnhandedBatch(recording, _countof(recording)));
    CHECK(ring.finish(ids.create, {GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS}));
    CHECK(!ring.cancelProvenUnhandedBatch(recording, _countof(recording)));
    CHECK(ring.claim(GLX_RR_EVENT_VIEWPORT_ALLOCATE, ids.allocate));
    CHECK(ring.finish(ids.allocate, {GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_NOT_SUBMITTED}));
    CHECK(ring.claim(GLX_RR_EVENT_EVALUATE, ids.evaluate));
    CHECK(ring.finish(ids.evaluate, {GLX_RR_E_DEVICE, GLX_RR_OUTCOME_NOT_SUBMITTED}) && ring.drained());
    std::puts("N4 bootstrap: immutable pairing, atomic whole-frame reservation/commit, exact unhanded cancellation and ordered recording passed (offline)");
}

void editorRunBudget()
{
    using Budget = n4::EditorRunBudget;
    unsigned invocations = 0;
    const auto sdk = [&] { ++invocations; return sl::Result::eErrorInvalidParameter; };
    constexpr uint32_t viewport = 123;
    const auto evaluate = [&](Budget& budget, uint32_t ordinal, uint32_t ticket) {
        return budget.evaluate(ordinal, int32_t(ticket), {1, viewport, 3, ordinal}, sdk);
    };
    Budget dry;
    CHECK(!dry.admitFrame(1, 1, viewport) && !evaluate(dry, 1, 1));
    CHECK(dry.begin(Budget::Stage::DryRun) && dry.admitFrame(1, 1, viewport));
    CHECK(!evaluate(dry, 1, 1) && invocations == 0);
    CHECK(!dry.begin(Budget::Stage::R5b) && !dry.admitFrame(2, 2, viewport));

    Budget beforeEvaluate;
    CHECK(beforeEvaluate.begin(Budget::Stage::BeforeEvaluate) && beforeEvaluate.beforeEvaluateOnly());
    for (uint32_t i = 1; i <= 128; ++i) {
        CHECK(beforeEvaluate.admitFrame(i, i, viewport));
        CHECK(beforeEvaluate.permitsFrame(i, i, viewport) && !evaluate(beforeEvaluate, i, i));
    }
    CHECK(invocations == 0 && beforeEvaluate.evaluateCalls() == 0 && !beforeEvaluate.admitFrame(129, 129, viewport));

    const auto exactLimits = [&](Budget::Stage stage, uint32_t frames, uint32_t evaluations) {
        Budget budget;
        invocations = 0;
        CHECK(budget.begin(stage));
        CHECK(!budget.admitFrame(2, 2, viewport) && !evaluate(budget, 1, 1));
        CHECK(budget.admitFrame(1, 1, 0) && !evaluate(budget, 1, 1));
        CHECK(!budget.admitFrame(2, 1, viewport));
        for (uint32_t ordinal = 2; ordinal <= frames; ++ordinal)
            CHECK(budget.admitFrame(ordinal, ordinal, viewport));
        CHECK(!budget.evaluate(2, 2, {1, viewport + 1, 3, 2}, sdk));
        CHECK(!budget.evaluate(2, 2, {1, viewport, 3, 3}, sdk));
        CHECK(!budget.evaluate(2, 2, {1, viewport, 0, 2}, sdk));
        CHECK(!budget.evaluate(2, 2, {0, viewport, 3, 2}, sdk));
        for (uint32_t ordinal = 2; ordinal <= evaluations + 1; ++ordinal) {
            CHECK(evaluate(budget, ordinal, ordinal) == sl::Result::eErrorInvalidParameter);
            CHECK(!evaluate(budget, ordinal, ordinal + 1));
            CHECK(!evaluate(budget, ordinal + 1, ordinal));
        }
        CHECK(!evaluate(budget, evaluations + 2, evaluations + 2));
        CHECK(invocations == evaluations && budget.evaluateCalls() == evaluations && budget.renderedFrames() == frames);
        CHECK(!budget.begin(stage) && !evaluate(budget, evaluations + 3, evaluations + 3));
        Budget frameBudget;
        CHECK(frameBudget.begin(stage));
        for (uint32_t ordinal = 1; ordinal <= frames; ++ordinal)
            CHECK(frameBudget.admitFrame(ordinal, ordinal, viewport));
        CHECK(!frameBudget.admitFrame(frames + 1, frames + 1, viewport) && frameBudget.renderedFrames() == frames);
        CHECK(!frameBudget.admitFrame(frames + 1, frames + 1, viewport) && !frameBudget.begin(stage));
    };
    exactLimits(Budget::Stage::R5b, 128, 16);
    exactLimits(Budget::Stage::B2, 2100, 700);

    Budget user;
    CHECK(!user.admitFrame(1, 1, viewport));
    CHECK(user.begin(Budget::Stage::User) && user.userOptIn());
    CHECK(!user.admitFrame(2, 2, viewport));
    CHECK(user.admitFrame(1, 100, viewport) && user.admitFrame(2, 101, viewport));
    CHECK(!user.admitFrame(2, 102, viewport) && !user.admitFrame(3, 101, viewport));
    CHECK(user.permitsFrame(1, 100, viewport) && user.permitsFrame(2, 101, viewport));
    CHECK(!user.permitsFrame(1, 101, viewport) && !user.permitsFrame(3, 102, viewport));
    invocations = 0;
    CHECK(user.evaluate(2, 102, {1, viewport, 3, 101}, sdk) == sl::Result::eErrorInvalidParameter);
    CHECK(invocations == 1 && user.evaluateCalls() == 1);
    CHECK(user.permitsFrame(1, 100, viewport) && !user.permitsFrame(2, 101, viewport));
    CHECK(!user.evaluate(1, 101, {1, viewport, 3, 100}, sdk));
    CHECK(user.evaluate(1, 103, {1, viewport, 3, 100}, sdk) == sl::Result::eErrorInvalidParameter);
    CHECK(invocations == 2 && user.evaluateCalls() == 2);
    CHECK(!user.evaluate(1, 103, {1, viewport, 3, 100}, sdk) && invocations == 2);
    CHECK(user.admitFrame(3, 102, viewport) && user.permitsFrame(3, 102, viewport));
    std::puts("Editor budget: exact limits, failing callbacks counted, no dry/duplicate/replayed/out-of-lane SDK invocation");
}

#ifdef GLX_RR_N3_WARP_TESTS
using Microsoft::WRL::ComPtr;

ComPtr<ID3D12Resource> makeResource(ID3D12Device& device, const D3D12_RESOURCE_DESC& desc,
    D3D12_RESOURCE_STATES initialState = D3D12_RESOURCE_STATE_COMMON,
    D3D12_HEAP_TYPE heapType = D3D12_HEAP_TYPE_DEFAULT)
{
    D3D12_HEAP_PROPERTIES heap{heapType, D3D12_CPU_PAGE_PROPERTY_UNKNOWN,
        D3D12_MEMORY_POOL_UNKNOWN, 1, 1};
    ComPtr<ID3D12Resource> result;
    const auto hr = device.CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, initialState, nullptr,
        IID_PPV_ARGS(result.GetAddressOf()));
    if (FAILED(hr)) std::fprintf(stderr, "CreateCommittedResource format=%u dimension=%u flags=%u HRESULT=%08lX\n",
        desc.Format, desc.Dimension, desc.Flags, static_cast<unsigned long>(hr));
    CHECK(SUCCEEDED(hr));
    return result;
}

D3D12_RESOURCE_DESC textureDesc(const GlxRRResourceDesc& r)
{
    return {D3D12_RESOURCE_DIMENSION_TEXTURE2D, 0, r.width, r.height, 1, 1,
        static_cast<DXGI_FORMAT>(r.dxgiFormat), {1, 0}, D3D12_TEXTURE_LAYOUT_UNKNOWN,
        r.semantic == n3::output ? D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS :
        r.semantic == GLX_RR_SEMANTIC_DEPTH ? D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL : D3D12_RESOURCE_FLAG_NONE};
}

ComPtr<ID3D12Device> warpDevice()
{
    ComPtr<IDXGIFactory4> factory;
    CHECK(SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(factory.GetAddressOf()))));
    ComPtr<IDXGIAdapter1> adapter;
    CHECK(SUCCEEDED(factory->EnumWarpAdapter(IID_PPV_ARGS(adapter.GetAddressOf()))));
    DXGI_ADAPTER_DESC1 adapterInfo{};
    CHECK(SUCCEEDED(adapter->GetDesc1(&adapterInfo)) && (adapterInfo.Flags & DXGI_ADAPTER_FLAG_SOFTWARE));
    std::printf("D3D12 WARP adapter: %ls\n", adapterInfo.Description);
    ComPtr<ID3D12Device> device;
    CHECK(SUCCEEDED(D3D12CreateDevice(adapter.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(device.GetAddressOf()))));
    return device;
}

void warpBarrierMismatchEvidence()
{
    ComPtr<ID3D12Debug> debug;
    CHECK(SUCCEEDED(D3D12GetDebugInterface(IID_PPV_ARGS(debug.GetAddressOf()))));
    debug->EnableDebugLayer();
    auto device = warpDevice();
    ComPtr<ID3D12InfoQueue1> info;
    CHECK(SUCCEEDED(device.As(&info)));
    CHECK(SUCCEEDED(info->SetBreakOnSeverity(D3D12_MESSAGE_SEVERITY_ERROR, FALSE)));
    CHECK(SUCCEEDED(info->SetBreakOnSeverity(D3D12_MESSAGE_SEVERITY_CORRUPTION, FALSE)));
    struct Window {
        BarrierMismatchEvidence evidence;
        uint64_t messages{};
        unsigned errors{}, mismatches{};
        static void CALLBACK record(D3D12_MESSAGE_CATEGORY, D3D12_MESSAGE_SEVERITY severity,
            D3D12_MESSAGE_ID id, LPCSTR description, void* context) noexcept
        {
            auto& window = *static_cast<Window*>(context);
            window.evidence.observe(id, window.messages++, description);
            window.errors += severity == D3D12_MESSAGE_SEVERITY_ERROR || severity == D3D12_MESSAGE_SEVERITY_CORRUPTION;
            window.mismatches += id == D3D12_MESSAGE_ID_RESOURCE_BARRIER_BEFORE_AFTER_MISMATCH;
        }
    };
    const auto run = [&](bool wrongBefore) {
        const D3D12_RESOURCE_DESC desc{D3D12_RESOURCE_DIMENSION_TEXTURE2D, 0, 64, 36, 1, 1, DXGI_FORMAT_R16_FLOAT,
            {1, 0}, D3D12_TEXTURE_LAYOUT_UNKNOWN, D3D12_RESOURCE_FLAG_NONE};
        auto texture = makeResource(*device.Get(), desc, D3D12_RESOURCE_STATE_COPY_DEST);
        CHECK(SUCCEEDED(texture->SetName(L"RR WARP guide")));
        ComPtr<ID3D12CommandAllocator> allocator;
        CHECK(SUCCEEDED(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(allocator.GetAddressOf()))));
        ComPtr<ID3D12GraphicsCommandList> list;
        CHECK(SUCCEEDED(device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, allocator.Get(), nullptr,
            IID_PPV_ARGS(list.GetAddressOf()))));
        Window window;
        DWORD cookie{};
        CHECK(SUCCEEDED(info->RegisterMessageCallback(Window::record, D3D12_MESSAGE_CALLBACK_IGNORE_FILTERS, &window, &cookie)));
        const auto transition = [&](D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after) {
            D3D12_RESOURCE_BARRIER barrier{};
            barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
            barrier.Transition = {texture.Get(), 0, before, after};
            list->ResourceBarrier(1, &barrier);
        };
        transition(D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        transition(wrongBefore ? D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE : D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,
            D3D12_RESOURCE_STATE_COPY_SOURCE);
        CHECK(SUCCEEDED(info->UnregisterMessageCallback(cookie)));
        if (wrongBefore) {
            std::printf("WARP negative: %s\n", window.evidence.description);
            CHECK(window.errors == 1 && window.mismatches == 1 && window.evidence.captured && !window.evidence.truncated);
            CHECK(std::strstr(window.evidence.description, "RR WARP guide"));
            CHECK(std::strstr(window.evidence.description, "PIXEL_SHADER_RESOURCE") &&
                std::strstr(window.evidence.description, "NON_PIXEL_SHADER_RESOURCE"));
        } else {
            CHECK(!window.errors && !window.mismatches && !window.evidence.captured);
            CHECK(SUCCEEDED(list->Close()));
            std::puts("WARP positive: no state mismatch for matched transition");
        }
    };
    run(true);
    run(false);
    BarrierMismatchEvidence bounded;
    const std::string longText(1100, '\n');
    bounded.observe(D3D12_MESSAGE_ID_RESOURCE_BARRIER_BEFORE_AFTER_MISMATCH, 7, longText.c_str());
    bounded.observe(D3D12_MESSAGE_ID_RESOURCE_BARRIER_BEFORE_AFTER_MISMATCH, 8, "later message");
    CHECK(bounded.truncated && bounded.index == 7 && std::strlen(bounded.description) == 1023 && bounded.description[0] == ' ');
}

void warpQueueLifetimes()
{
    auto device = warpDevice();
    n4::SubmissionRing ring;
    ComPtr<ID3D12Fence> fences[2];
    int32_t ids[2]{};
    constexpr n3::Result success{GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS};
    constexpr n3::Result fallback{GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_SPATIAL_FALLBACK};
    for (unsigned pass = 0; pass < 2; ++pass) {
        Fixture x;
        auto& viewport = x.active.desc;
        viewport.inputWidth = 64; viewport.inputHeight = 36;
        viewport.outputWidth = 96; viewport.outputHeight = 54;
        x.f.frameIndex += pass;
        n4::TextureSet owners{};
        owners.generation = 5 + pass;
        const auto bind = [&](GlxRRResourceDesc& r, bool full) {
            r.width = full ? viewport.outputWidth : viewport.inputWidth;
            r.height = full ? viewport.outputHeight : viewport.inputHeight;
            auto& slot = owners.slots[r.semantic];
            slot = makeResource(*device.Get(), textureDesc(r), static_cast<D3D12_RESOURCE_STATES>(r.resourceState));
            r.nativeResource = reinterpret_cast<uintptr_t>(slot.Get());
            r.resourceGeneration = owners.generation;
        };
        for (unsigned i = 0; i < x.f.resourceCount; ++i) bind(x.inputs[i], false);
        bind(x.f.rrOutput, true);
        bind(x.f.fallbackColor, true);
        n4::FrameWork captured{};
        ++x.f.rrOutput.resourceGeneration;
        CHECK(n4::captureFrame(x.active, x.f, owners, captured).code == GLX_RR_E_INVALID_ARG);
        --x.f.rrOutput.resourceGeneration;
        const auto pointer = x.f.rrOutput.nativeResource;
        x.f.rrOutput.nativeResource = 1;
        CHECK(n4::captureFrame(x.active, x.f, owners, captured).code == GLX_RR_E_INVALID_ARG);
        x.f.rrOutput.nativeResource = pointer;
        CHECK(n4::captureFrame(x.active, x.f, owners, captured).code == GLX_RR_OK);
        CHECK(ring.enqueue(301 + pass, captured, ids[pass]) == GLX_RR_OK);
        owners = {};
        captured = {};
        x.f = {};
        CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(fences[pass].GetAddressOf()))));
        CHECK(ring.commitEmission(ids[pass]));
        const auto* work = ring.claim(GLX_RR_EVENT_EVALUATE, ids[pass]);
        CHECK(work);
        const auto& packet = std::get<n4::FrameWork>(*work);
        CHECK(packet.frame.index == 17 + pass && packet.textures.generation == 5 + pass);
        CHECK(reinterpret_cast<uintptr_t>(packet.textures.slots[n3::output].Get()) == pointer);
        CHECK(packet.textures.slots[n3::output]->GetDesc().Width == 96);
        const auto result = pass == 0 ? success : fallback;
        CHECK(!ring.finish(ids[pass], result, {fences[pass], UINT64_MAX}));
        CHECK(ring.finish(ids[pass], result, {fences[pass], 3 + pass}));
    }
    CHECK(ids[1] > ids[0]);
    auto outcome = GLX_RR_OUTCOME_NOT_SUBMITTED;
    int32_t failure{};
    CHECK(ring.query(ids[0], outcome, failure) == GLX_RR_OK && outcome == GLX_RR_OUTCOME_SUCCESS && failure == GLX_RR_OK);
    CHECK(ring.query(ids[1], outcome, failure) == GLX_RR_OK && outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK && failure == GLX_RR_E_STREAMLINE);
    ring.stop();
    ring.discardUnemittedThrough(UINT64_MAX);
    ring.reclaim();
    CHECK(!ring.drained() && !ring.resume());
    CHECK(SUCCEEDED(fences[0]->Signal(20)));
    ring.reclaim();
    CHECK(!ring.drained() && !ring.resume());
    CHECK(SUCCEEDED(fences[1]->Signal(3)));
    ring.reclaim();
    CHECK(!ring.drained());
    CHECK(SUCCEEDED(fences[1]->Signal(4)));
    ring.reclaim();
    CHECK(ring.drained() && ring.resume());
    CHECK(ring.query(ids[1], outcome, failure) == GLX_RR_OK && outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK);
    std::puts("N4 two resource generations retained through independent D3D12 fence points (WARP, CPU fence signals)");
}

void warpRegisteredGeneration()
{
    auto device = warpDevice();
    Fixture x(true);
    x.active.desc.inputWidth = 64; x.active.desc.inputHeight = 36;
    x.active.desc.outputWidth = 96; x.active.desc.outputHeight = 54;
    GlxRRResourceDesc descs[n3::fallback + 1]{};
    ID3D12Resource* trusted[n3::fallback + 1]{};
    std::array<ComPtr<ID3D12Resource>, n3::fallback + 1> owners;
    const auto bind = [&](GlxRRResourceDesc& desc) {
        const bool full = desc.semantic == n3::output || desc.semantic == n3::fallback;
        desc.width = full ? 96 : 64; desc.height = full ? 54 : 36;
        auto& owner = owners[desc.semantic];
        owner = makeResource(*device.Get(), textureDesc(desc), static_cast<D3D12_RESOURCE_STATES>(desc.resourceState));
        trusted[desc.semantic] = owner.Get();
        desc.nativeResource = reinterpret_cast<uintptr_t>(owner.Get());
        descs[desc.semantic] = desc;
    };
    for (unsigned i = 0; i < x.f.resourceCount; ++i) bind(x.inputs[i]);
    bind(x.f.rrOutput);
    bind(x.f.fallbackColor);

    n4::RegisteredTextureGeneration generation;
    auto install = [&] (uint64_t id = 5, bool sss = true) {
        return generation.install(*device.Get(), x.active, id, sss, descs, trusted).code;
    };
    n4::FrameWork frame{};
    CHECK(generation.capture(x.f, frame).code == GLX_RR_E_UNAVAILABLE);
    ComPtr<IDXGIFactory4> factory;
    ComPtr<ID3D12Device> other;
    CHECK(SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(factory.GetAddressOf()))));
    for (UINT i = 0;; ++i) {
        ComPtr<IDXGIAdapter1> adapter;
        const auto result = factory->EnumAdapters1(i, adapter.GetAddressOf());
        if (result == DXGI_ERROR_NOT_FOUND) break;
        CHECK(SUCCEEDED(result));
        DXGI_ADAPTER_DESC1 info{};
        CHECK(SUCCEEDED(adapter->GetDesc1(&info)));
        if (!(info.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) && SUCCEEDED(D3D12CreateDevice(adapter.Get(),
            D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(other.GetAddressOf())))) break;
    }
    if (other) {
        CHECK(generation.install(*other.Get(), x.active, 5, true, descs, trusted).code == GLX_RR_E_DEVICE);
        std::puts("Foreign device control: WARP textures rejected by a distinct hardware device");
    } else std::puts("Foreign device control not run: no hardware D3D12 device");
    CHECK(install(5, false) == GLX_RR_E_INVALID_ARG);
    auto good = descs[n3::output];
    descs[n3::output].resourceGeneration = 4;
    CHECK(install() == GLX_RR_E_INVALID_ARG);
    descs[n3::output] = good;
    descs[n3::output].nativeResource = 1;
    CHECK(install() == GLX_RR_E_INVALID_ARG);
    descs[n3::output] = good;
    const auto output = trusted[n3::output];
    trusted[n3::output] = trusted[n3::fallback];
    CHECK(install() == GLX_RR_E_INVALID_ARG);
    trusted[n3::output] = output;
    CHECK(generation.capture(x.f, frame).code == GLX_RR_E_UNAVAILABLE);
    CHECK(install() == GLX_RR_OK && install() == GLX_RR_E_UNAVAILABLE);
    const auto viewportId = x.f.viewportId;
    ++x.f.viewportId;
    CHECK(generation.capture(x.f, frame).code == GLX_RR_E_INVALID_ARG);
    x.f.viewportId = viewportId;
    owners = {};
    CHECK(generation.capture(x.f, frame).code == GLX_RR_OK && frame.textures.slots[n3::output].Get() == output);

    n4::SubmissionRing ring;
    ViewportCommand release{};
    CHECK(prepare(x.active, GLX_RR_EVENT_VIEWPORT_RELEASE, x.active.handle, nullptr, release).code == GLX_RR_OK);
    CHECK(generation.beginRetirement(ring));
    CHECK(!generation.beginRetirement(ring) && generation.capture(x.f, frame).code == GLX_RR_E_UNAVAILABLE);
    CHECK(install(6) == GLX_RR_E_UNAVAILABLE);
    int32_t id{};
    CHECK(ring.commitRelease(release, id) == GLX_RR_OK);
    CHECK(!generation.acknowledgeRetirement(ring, 5, id));
    CHECK(ring.claim(GLX_RR_EVENT_VIEWPORT_RELEASE, id));
    ComPtr<ID3D12Fence> fence;
    CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(fence.GetAddressOf()))));
    CHECK(ring.finish(id, {GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS}, {fence, 1}));
    CHECK(!generation.acknowledgeRetirement(ring, 5, id));
    CHECK(SUCCEEDED(fence->Signal(1)) && ring.reclaim() == GLX_RR_OK);
    CHECK(!generation.acknowledgeRetirement(ring, 6, id) && !generation.acknowledgeRetirement(ring, 5, id + 1));
    CHECK(!ring.canShutdown());
    CHECK(generation.acknowledgeRetirement(ring, 5, id) && ring.canShutdown());
    CHECK(generation.capture(x.f, frame).code == GLX_RR_E_UNAVAILABLE && install() == GLX_RR_E_UNAVAILABLE);
    CHECK(frame.textures.slots[n3::output]->GetDesc().Width == 96);
    for (auto& desc : descs) if (desc.semantic) desc.resourceGeneration = 6;
    CHECK(install(6) == GLX_RR_OK && ring.resume());
    CHECK(generation.capture(x.f, frame).code == GLX_RR_E_INVALID_ARG);
    for (unsigned i = 0; i < x.f.resourceCount; ++i) x.inputs[i].resourceGeneration = 6;
    x.f.rrOutput.resourceGeneration = x.f.fallbackColor.resourceGeneration = 6;
    CHECK(generation.capture(x.f, frame).code == GLX_RR_OK);
    n4::RegisteredTextureGeneration diagnostic;
    CHECK(diagnostic.install(*device.Get(), x.active, 6, true, descs, trusted,
        n4::RegistrationStorage::UnityLifetimeDiagnostic).code == GLX_RR_OK);
    CHECK(diagnostic.capture(x.f, frame).code == GLX_RR_E_UNAVAILABLE);
    std::puts("WARP resource registry: atomic validation, matching retirement, stale frame rejected and diagnostic registration cannot capture");
}

void warpResourceRegistrationAbi()
{
    auto device = warpDevice();
    ComPtr<ID3D12Fence> fence;
    CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(fence.GetAddressOf()))));
    Fixture x(true, DXGI_FORMAT_R16G16B16A16_FLOAT);
    auto& v = x.active.desc;
    v.inputWidth = 64; v.inputHeight = 36;
    v.outputWidth = 96; v.outputHeight = 54;
    const GlxRRGenerationKey key{11, 5, v.viewportId, 0};
    GlxRRResourceDesc unordered[n3::fallback]{};
    ID3D12Resource* trusted[n3::fallback + 1]{};
    std::array<ComPtr<ID3D12Resource>, n3::fallback + 1> owners;
    unsigned count{};
    const auto bind = [&](GlxRRResourceDesc r) {
        const bool full = r.semantic == n3::output || r.semantic == n3::fallback;
        r.width = full ? v.outputWidth : v.inputWidth;
        r.height = full ? v.outputHeight : v.inputHeight;
        auto& owner = owners[r.semantic];
        owner = makeResource(*device.Get(), textureDesc(r), static_cast<D3D12_RESOURCE_STATES>(r.resourceState));
        trusted[r.semantic] = owner.Get();
        r.nativeResource = reinterpret_cast<uintptr_t>(owner.Get());
        unordered[count++] = r;
    };
    bind(x.f.fallbackColor);
    for (unsigned i = 0; i < x.f.resourceCount; ++i) bind(x.inputs[i]);
    bind(x.f.rrOutput);
    CHECK(count == n3::fallback);
    CHECK(glx_rr_register_resource_generation(&key, &v, unordered, count) == GLX_RR_E_NOT_INITIALIZED);

    n4::GenerationHost host;
    CHECK(host.bind(key.deviceGeneration, *device.Get(), *fence.Get()) == GLX_RR_OK);
    const auto install = [&](const GlxRRGenerationKey& k) {
        GlxRRResourceDesc slots[n3::fallback + 1]{};
        const auto status = validateResourceRegistration(&k, &v, unordered, count, slots);
        if (status != GLX_RR_OK) return status;
        return host.registerGeneration(k.deviceGeneration, k.resourceGeneration, v, true, slots, trusted);
    };
    const auto original = unordered[0];
    unordered[0].nativeResource = 1;
    CHECK(install(key) == GLX_RR_E_INVALID_ARG && host.canShutdown(key.deviceGeneration));
    unordered[0] = original;
    auto foreign = key;
    ++foreign.deviceGeneration;
    CHECK(install(foreign) == GLX_RR_E_INVALID_ARG && host.canShutdown(key.deviceGeneration));
    CHECK(install(key) == GLX_RR_OK && !host.canShutdown(key.deviceGeneration));
    CHECK(install(key) == GLX_RR_E_UNAVAILABLE);
    CHECK(host.beginRetirement(key.deviceGeneration, 1, key.resourceGeneration) == GLX_RR_E_INVALID_ARG);
    CHECK(host.beginRetirement(key.deviceGeneration, 0, key.resourceGeneration) == GLX_RR_OK);
    CHECK(!session.module);
    std::puts("Resource ABI: independently owned WARP textures; unordered registration, foreign key/address rejection, atomic install and unpublished zero handle; no frame tickets or SDK.");
}

void warpGenerationHost()
{
    auto device = warpDevice();
    ComPtr<ID3D12CommandQueue> queue;
    const D3D12_COMMAND_QUEUE_DESC queueDesc{};
    CHECK(SUCCEEDED(device->CreateCommandQueue(&queueDesc, IID_PPV_ARGS(queue.GetAddressOf()))));
    ComPtr<ID3D12Fence> gate, completion, foreign;
    for (auto* f : {std::addressof(gate), std::addressof(completion), std::addressof(foreign)})
        CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(f->GetAddressOf()))));
    const auto signal = [&](uint64_t target) {
        CHECK(SUCCEEDED(queue->Wait(gate.Get(), target)) && SUCCEEDED(queue->Signal(completion.Get(), target)));
    };
    const auto drain = [&](uint64_t target) {
        CHECK(SUCCEEDED(gate->Signal(target)));
        const auto event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        CHECK(event && SUCCEEDED(completion->SetEventOnCompletion(target, event)));
        const auto wait = WaitForSingleObject(event, 5000);
        CloseHandle(event);
        CHECK(wait == WAIT_OBJECT_0 && completion->GetCompletedValue() == target);
    };
    constexpr uint64_t dg = 11;
    constexpr n3::Result success{GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS};
    n4::GenerationHost host;
    CHECK(host.bind(dg, *device.Get(), *completion.Get()) == GLX_RR_OK && host.canShutdown(dg));
    CHECK(host.bind(dg + 1, *device.Get(), *completion.Get()) == GLX_RR_E_INVALID_ARG);
    Fixture x;
    GlxRRResourceDesc descs[n3::fallback + 1]{};
    ID3D12Resource* trusted[n3::fallback + 1]{};
    std::array<ComPtr<ID3D12Resource>, n3::fallback + 1> owners;
    auto& view = x.active.desc;
    const auto registerSet = [&](uint64_t generation, uint32_t iw, uint32_t ih, uint32_t w, uint32_t h, int mode,
        n4::RegistrationStorage storage = n4::RegistrationStorage::Typed, n4::GenerationHost* destination = nullptr) {
        view.inputWidth = iw; view.inputHeight = ih; view.outputWidth = w; view.outputHeight = h;
        view.dlssMode = mode;
        const auto bind = [&](GlxRRResourceDesc& r) {
            const bool full = r.semantic == n3::output || r.semantic == n3::fallback;
            r.width = full ? w : iw; r.height = full ? h : ih;
            r.resourceGeneration = generation;
            auto& owned = owners[r.semantic];
            auto backing = textureDesc(r);
            if (storage == n4::RegistrationStorage::UnityExecution || storage == n4::RegistrationStorage::UnitySdkExecution) {
                if (r.semantic == GLX_RR_SEMANTIC_DEPTH) backing.Format = DXGI_FORMAT_R32_TYPELESS;
                if (full) backing.Format = DXGI_FORMAT_R16G16B16A16_TYPELESS;
            }
            if (storage == n4::RegistrationStorage::UnitySdkExecution && r.semantic == GLX_RR_SEMANTIC_INPUT_COLOR)
                r.resourceState = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
            owned = makeResource(*device.Get(), backing, static_cast<D3D12_RESOURCE_STATES>(r.resourceState));
            r.nativeResource = reinterpret_cast<uintptr_t>(owned.Get());
            trusted[r.semantic] = owned.Get();
            descs[r.semantic] = r;
        };
        for (unsigned i = 0; i < x.f.resourceCount; ++i) bind(x.inputs[i]);
        bind(x.f.rrOutput); bind(x.f.fallbackColor);
        auto& target = destination ? *destination : host;
        if (storage == n4::RegistrationStorage::UnitySdkExecution) {
            auto& input = descs[GLX_RR_SEMANTIC_INPUT_COLOR];
            const auto combined = input.resourceState;
            CHECK(combined == 0xC0);
            CHECK(target.registerGeneration(dg, generation, view, false, descs, trusted,
                n4::RegistrationStorage::UnityExecution) == GLX_RR_E_INVALID_ARG && target.canShutdown(dg));
            input.resourceState = 0x40;
            CHECK(target.registerGeneration(dg, generation, view, false, descs, trusted, storage) == GLX_RR_E_INVALID_ARG && target.canShutdown(dg));
            input.resourceState = combined;
            auto& depth = descs[GLX_RR_SEMANTIC_DEPTH];
            const auto depthState = depth.resourceState;
            depth.resourceState = combined;
            CHECK(target.registerGeneration(dg, generation, view, false, descs, trusted, storage) == GLX_RR_E_INVALID_ARG && target.canShutdown(dg));
            depth.resourceState = depthState;
        }
        CHECK(target.registerGeneration(dg, generation, view, false, descs, trusted, storage) == GLX_RR_OK);
    };
    registerSet(5, 64, 36, 96, 54, GLX_RR_MODE_QUALITY);
    uint32_t handle = 99;
    n4::BootstrapIds first{1, 2, 3};
    auto rejectedFirst = [&](uint64_t deviceEpoch, uint64_t resourceEpoch, const GlxRRViewportDesc& v) {
        CHECK(host.prepareFirst(deviceEpoch, resourceEpoch, v, x.f, handle, first) != GLX_RR_OK);
        CHECK(!handle && !first.create && !first.allocate && !first.evaluate);
    };
    rejectedFirst(dg + 1, 5, view);
    rejectedFirst(dg, 4, view);
    auto wrongView = view;
    ++wrongView.outputWidth;
    rejectedFirst(dg, 5, wrongView);
    x.f.constants.reset = 0;
    rejectedFirst(dg, 5, view);
    x.f.constants.reset = 1;
    CHECK(host.prepareFirst(dg, 5, view, x.f, handle, first) == GLX_RR_OK);
    CHECK(handle && first.create == 1 && first.allocate == 2 && first.evaluate == 3);
    const auto firstHandle = handle;
    int32_t firstIds[]{first.create, first.allocate, first.evaluate};
    int32_t next{};
    CHECK(!host.cancel(dg, firstIds, 2) && !host.claim(dg, GLX_RR_EVENT_VIEWPORT_ALLOCATE, first.allocate));
    CHECK(!host.claim(dg + 1, GLX_RR_EVENT_VIEWPORT_CREATE, first.create));
    CHECK(host.submit(dg, handle, 5, x.f, next) == GLX_RR_E_INVALID_ARG && !next);
    owners = {};
    auto outcome = GLX_RR_OUTCOME_NOT_SUBMITTED;
    int32_t failure = 99;
    CHECK(host.result(dg, first.evaluate, outcome, failure) == GLX_RR_E_PENDING && outcome == GLX_RR_OUTCOME_QUEUED && !failure);
    signal(1);
    CHECK(host.claim(dg, GLX_RR_EVENT_VIEWPORT_CREATE, first.create));
    CHECK(!host.cancel(dg, firstIds, 3));
    CHECK(host.finish(dg, first.create, success, {completion, 1}));
    const auto* bootstrap = host.claim(dg, GLX_RR_EVENT_VIEWPORT_ALLOCATE, first.allocate);
    CHECK(bootstrap && std::get<n4::BootstrapWork>(*bootstrap).firstFrame.textures.slots[n3::output]->GetDesc().Width == 96);
    CHECK(host.noteAllocationAttempt(dg, first.allocate) && !host.noteAllocationAttempt(dg, first.allocate));
    CHECK(!host.noteSdkFreed(dg, first.allocate));
    CHECK(host.finish(dg, first.allocate, success, {completion, 1}));
    CHECK(host.claim(dg, GLX_RR_EVENT_EVALUATE, first.evaluate));
    CHECK(host.finish(dg, first.evaluate, success, {completion, 1}));
    CHECK(host.result(dg, first.evaluate, outcome, failure) == GLX_RR_OK && outcome == GLX_RR_OUTCOME_SUCCESS);
    CHECK(completion->GetCompletedValue() == 0);
    ++x.f.frameIndex; x.f.constants.reset = 0;
    CHECK(host.submit(dg, handle, 5, x.f, next) == GLX_RR_OK && next == 4);
    const auto reuse = next;
    CHECK(host.submit(dg, handle, 5, x.f, next) == GLX_RR_E_INVALID_ARG && !next);
    CHECK(host.claim(dg, GLX_RR_EVENT_EVALUATE, reuse));
    signal(2);
    CHECK(host.finish(dg, reuse, success, {completion, 2}));
    CHECK(host.beginRetirement(dg, handle + 1, 5) == GLX_RR_E_INVALID_ARG);
    CHECK(host.beginRetirement(dg, handle, 5) == GLX_RR_OK);
    CHECK(host.destroy(dg, handle, 5, next) == GLX_RR_E_PENDING && !next);
    drain(1);
    CHECK(host.destroy(dg, handle, 5, next) == GLX_RR_E_PENDING && !next);
    drain(2);
    CHECK(host.destroy(dg, handle, 5, next) == GLX_RR_OK && next == 5);
    const auto release = next;
    CHECK(host.destroy(dg, handle, 5, next) == GLX_RR_E_INVALID_ARG && !next);
    CHECK(host.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, release));
    CHECK(host.needsSdkFree(dg, release) && host.noteSdkFreed(dg, release) && !host.noteSdkFreed(dg, release));
    signal(3);
    CHECK(host.finish(dg, release, success, {completion, 3}));
    CHECK(host.receipt(dg, handle, 5, release) == GLX_RR_E_PENDING);
    CHECK(!host.acknowledge(dg, handle, 5, release) && !host.canShutdown(dg));
    drain(3);
    CHECK(!host.acknowledge(dg, handle, 5, release));
    CHECK(host.receipt(dg, handle, 6, release) == GLX_RR_E_INVALID_ARG);
    CHECK(host.receipt(dg, handle, 5, reuse) == GLX_RR_E_INVALID_ARG);
    CHECK(host.receipt(dg, handle, 5, release) == GLX_RR_OK);
    CHECK(host.registerGeneration(dg, 6, view, false, descs, trusted) == GLX_RR_E_UNAVAILABLE);
    CHECK(host.acknowledge(dg, handle, 5, release) && host.canShutdown(dg));
    std::printf("generation=5 handle=%u tickets=1,2,3,4; frames fence=1,2; RELEASE=%d fence=3; receipt then ack\n", firstHandle, release);

    registerSet(6, 80, 60, 80, 60, GLX_RR_MODE_DLAA);
    x.f.constants.reset = 1;
    CHECK(host.prepareFirst(dg, 6, view, x.f, handle, first) == GLX_RR_OK && handle != firstHandle && first.create == 6);
    CHECK(!host.claim(dg, GLX_RR_EVENT_EVALUATE, reuse));
    CHECK(host.beginRetirement(dg, firstHandle, 6) == GLX_RR_E_INVALID_ARG);
    int32_t cancelled[]{first.create, first.allocate, first.evaluate};
    CHECK(host.cancel(dg, cancelled, 3) && !host.cancel(dg, cancelled, 3));
    CHECK(host.result(dg, first.evaluate, outcome, failure) == GLX_RR_OK && outcome == GLX_RR_OUTCOME_QUEUE_FAILED);
    n4::EvaluationReceipt neverHanded{};
    CHECK(host.evaluationReceipt({dg, 6, view.viewportId}, handle, x.f.frameIndex, first.evaluate, neverHanded) == GLX_RR_E_INVALID_ARG);
    CHECK(!neverHanded.target && !neverHanded.sdkResult);
    CHECK(host.beginRetirement(dg, handle, 6) == GLX_RR_OK);
    CHECK(host.destroy(dg, handle, 6, next) == GLX_RR_OK && next == 9);
    CHECK(host.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, next));
    signal(4);
    CHECK(host.finish(dg, next, success, {completion, 4}));
    drain(4);
    CHECK(host.receipt(dg, handle, 6, next) == GLX_RR_OK && host.acknowledge(dg, handle, 6, next));
    CHECK(host.canShutdown(dg));
    std::printf("generation=6 handle=%u DLAA resized; exact never-handed cancellation=6,7,8; logical RELEASE=9 fence=4\n", handle);

    registerSet(7, 40, 30, 80, 60, GLX_RR_MODE_PERFORMANCE);
    CHECK(host.beginRetirement(dg, 0, 7) == GLX_RR_OK);
    CHECK(host.destroy(dg, 0, 7, next) == GLX_RR_OK && next == 10);
    CHECK(host.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, next));
    CHECK(!host.finish(dg, next, success, {foreign, 5}));
    CHECK(host.receipt(dg, 0, 7, next) == GLX_RR_E_DEVICE && !host.acknowledge(dg, 0, 7, next));
    CHECK(!host.canShutdown(dg) && !host.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, next));
    CHECK(host.registerGeneration(dg, 8, view, false, descs, trusted) == GLX_RR_E_DEVICE);
    std::puts("generation=7 pre-first-frame retirement; foreign fence rejected, isolated without receipt or reuse; all results simulated, no SDK calls");

    n4::GenerationHost noFree;
    CHECK(noFree.bind(dg, *device.Get(), *completion.Get()) == GLX_RR_OK);
    CHECK(noFree.registerGeneration(dg, 7, view, false, descs, trusted) == GLX_RR_OK);
    CHECK(noFree.prepareFirst(dg, 7, view, x.f, handle, first) == GLX_RR_OK);
    CHECK(noFree.prepareShutdown(dg, next) == GLX_RR_E_PENDING && !next);
    signal(5);
    CHECK(noFree.claim(dg, GLX_RR_EVENT_VIEWPORT_CREATE, first.create));
    CHECK(noFree.finish(dg, first.create, success, {completion, 5}));
    CHECK(noFree.claim(dg, GLX_RR_EVENT_VIEWPORT_ALLOCATE, first.allocate));
    CHECK(noFree.noteAllocationAttempt(dg, first.allocate));
    CHECK(noFree.finish(dg, first.allocate, {GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_NOT_SUBMITTED}, {completion, 5}));
    CHECK(noFree.claim(dg, GLX_RR_EVENT_EVALUATE, first.evaluate));
    CHECK(noFree.finish(dg, first.evaluate, {GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_SPATIAL_FALLBACK}, {completion, 5}));
    CHECK(noFree.beginRetirement(dg, handle, 7) == GLX_RR_OK);
    drain(5);
    n4::EvaluationReceipt skipped{};
    CHECK(noFree.evaluationReceipt({dg, 7, view.viewportId}, handle, x.f.frameIndex, first.evaluate, skipped) == GLX_RR_OK);
    CHECK(skipped.target == 5 && skipped.result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK && !skipped.sdkResult);
    CHECK(noFree.destroy(dg, handle, 7, next) == GLX_RR_OK);
    CHECK(noFree.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, next) && noFree.needsSdkFree(dg, next));
    signal(6);
    CHECK(noFree.finish(dg, next, success, {completion, 6}));
    drain(6);
    CHECK(noFree.receipt(dg, handle, 7, next) == GLX_RR_E_INTERNAL);
    CHECK(!noFree.acknowledge(dg, handle, 7, next) && !noFree.canShutdown(dg));
    CHECK(noFree.prepareShutdown(dg, next) == GLX_RR_E_PENDING && !next);

    n4::GenerationHost closing;
    CHECK(closing.bind(dg, *device.Get(), *completion.Get()) == GLX_RR_OK);
    CHECK(closing.prepareShutdown(dg, next) == GLX_RR_OK && next > 0);
    const auto stopTicket = next;
    CHECK(closing.prepareShutdown(dg, next) == GLX_RR_E_INVALID_ARG && !next);
    CHECK(closing.result(dg, stopTicket, outcome, failure) == GLX_RR_E_PENDING);
    CHECK(!closing.claimShutdown(dg + 1, stopTicket) && closing.claimShutdown(dg, stopTicket));
    CHECK(!closing.claimShutdown(dg, stopTicket));
    CHECK(closing.finishShutdown(dg, stopTicket, GLX_RR_E_STREAMLINE));
    CHECK(closing.result(dg, stopTicket, outcome, failure) == GLX_RR_OK &&
        outcome == GLX_RR_OUTCOME_NOT_SUBMITTED && failure == GLX_RR_E_STREAMLINE);
    CHECK(closing.registerGeneration(dg, 8, view, false, descs, trusted) == GLX_RR_E_UNAVAILABLE);
    std::puts("Simulated allocation failure without confirmed free: no receipt/ack/shutdown; failed shutdown ticket no replay or reuse");

    n4::GenerationHost allocationOnly;
    CHECK(allocationOnly.bind(dg, *device.Get(), *completion.Get()) == GLX_RR_OK);
    CHECK(allocationOnly.registerGeneration(dg, 7, view, false, descs, trusted) == GLX_RR_OK);
    CHECK(allocationOnly.prepareAllocationOnly(dg, 6, view, x.f, handle, first) == GLX_RR_E_INVALID_ARG);
    CHECK(!handle && !first.create && !first.allocate && !first.evaluate);
    CHECK(allocationOnly.prepareAllocationOnly(dg, 7, view, x.f, handle, first) == GLX_RR_OK);
    CHECK(handle && first.create == 1 && first.allocate == 2 && !first.evaluate);
    const int32_t pair[]{first.create, first.allocate};
    CHECK(!allocationOnly.cancel(dg, pair, 1));
    CHECK(!allocationOnly.claim(dg, GLX_RR_EVENT_VIEWPORT_ALLOCATE, first.allocate));
    CHECK(!allocationOnly.claim(dg, GLX_RR_EVENT_EVALUATE, first.allocate + 1));
    signal(7);
    CHECK(allocationOnly.claim(dg, GLX_RR_EVENT_VIEWPORT_CREATE, first.create));
    CHECK(allocationOnly.finish(dg, first.create, success, {completion, 7}));
    CHECK(!allocationOnly.cancel(dg, pair, 2));
    CHECK(allocationOnly.claim(dg, GLX_RR_EVENT_VIEWPORT_ALLOCATE, first.allocate));
    CHECK(allocationOnly.noteAllocationAttempt(dg, first.allocate));
    CHECK(allocationOnly.finish(dg, first.allocate, success, {completion, 7}));
    CHECK(allocationOnly.result(dg, first.allocate + 1, outcome, failure) == GLX_RR_E_INVALID_ARG);
    uint32_t upgradeHandle{};
    n4::BootstrapIds upgrade{};
    CHECK(allocationOnly.prepareFirst(dg, 7, view, x.f, upgradeHandle, upgrade) == GLX_RR_E_INVALID_ARG);
    CHECK(!upgradeHandle && !upgrade.create && !upgrade.allocate && !upgrade.evaluate);
    ++x.f.frameIndex;
    CHECK(allocationOnly.submit(dg, handle, 7, x.f, next) == GLX_RR_E_INVALID_ARG && !next);
    CHECK(allocationOnly.beginRetirement(dg, handle, 7) == GLX_RR_OK);
    CHECK(allocationOnly.destroy(dg, handle, 7, next) == GLX_RR_E_PENDING && !next);
    drain(7);
    CHECK(allocationOnly.destroy(dg, handle, 7, next) == GLX_RR_OK && next == 3);
    CHECK(allocationOnly.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, next));
    CHECK(allocationOnly.needsSdkFree(dg, next) && allocationOnly.noteSdkFreed(dg, next));
    signal(8);
    CHECK(allocationOnly.finish(dg, next, success, {completion, 8}));
    n4::ReleaseFenceEvidence receipt{1, 1, 1};
    CHECK(allocationOnly.receipt(dg, handle, 7, next, &receipt) == GLX_RR_E_PENDING);
    CHECK(!receipt.lastWorkTarget && !receipt.releaseTarget && !receipt.completed);
    drain(8);
    CHECK(allocationOnly.receipt(dg, handle, 8, next, &receipt) == GLX_RR_E_INVALID_ARG);
    CHECK(!receipt.lastWorkTarget && !receipt.releaseTarget && !receipt.completed);
    CHECK(allocationOnly.receipt(dg, handle, 7, next, &receipt) == GLX_RR_OK);
    CHECK(receipt.lastWorkTarget == 7 && receipt.releaseTarget == 8 && receipt.completed == 8);
    CHECK(allocationOnly.acknowledge(dg, handle, 7, next));
    CHECK(allocationOnly.receipt(dg, handle, 7, next, &receipt) == GLX_RR_E_INVALID_ARG);
    CHECK(!receipt.lastWorkTarget && !receipt.releaseTarget && !receipt.completed);
    CHECK(allocationOnly.prepareShutdown(dg, next) == GLX_RR_OK && next == 4);
    CHECK(allocationOnly.claimShutdown(dg, next) && allocationOnly.finishShutdown(dg, next, GLX_RR_OK));

    n4::GenerationHost unhanded;
    CHECK(unhanded.bind(dg, *device.Get(), *completion.Get()) == GLX_RR_OK);
    CHECK(unhanded.registerGeneration(dg, 7, view, false, descs, trusted) == GLX_RR_OK);
    CHECK(unhanded.prepareAllocationOnly(dg, 7, view, x.f, handle, first) == GLX_RR_OK);
    CHECK(first.create == pair[0] && first.allocate == pair[1] && !first.evaluate);
    CHECK(unhanded.cancel(dg, pair, 2) && !unhanded.cancel(dg, pair, 2));
    CHECK(!unhanded.claim(dg, GLX_RR_EVENT_VIEWPORT_CREATE, first.create));
    CHECK(unhanded.beginRetirement(dg, handle, 7) == GLX_RR_OK);
    CHECK(unhanded.destroy(dg, handle, 7, next) == GLX_RR_OK && next == 3);
    CHECK(unhanded.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, next) && !unhanded.needsSdkFree(dg, next));
    signal(9);
    CHECK(unhanded.finish(dg, next, success, {completion, 9}));
    drain(9);
    CHECK(unhanded.receipt(dg, handle, 7, next) == GLX_RR_OK && unhanded.acknowledge(dg, handle, 7, next));
    std::puts("Allocation-only CREATE/ALLOCATE=1,2; no EVALUATE ID or upgrade; RELEASE=3 waits on WARP fence; exact pair cancellation has no SDK free obligation");

    n4::GenerationHost unityWork;
    CHECK(unityWork.bind(dg, *device.Get(), *completion.Get()) == GLX_RR_OK);
    for (auto& input : x.inputs)
        if (input.semantic == GLX_RR_SEMANTIC_INPUT_COLOR || input.semantic == GLX_RR_SEMANTIC_COLOR_BEFORE_TRANSPARENCY)
            input.dxgiFormat = DXGI_FORMAT_R16G16B16A16_FLOAT;
    x.f.rrOutput.dxgiFormat = x.f.fallbackColor.dxgiFormat = DXGI_FORMAT_R16G16B16A16_FLOAT;
    registerSet(8, 40, 30, 80, 60, GLX_RR_MODE_PERFORMANCE, n4::RegistrationStorage::UnitySdkExecution, &unityWork);
    const GlxRRGenerationKey key{dg, 8, view.viewportId};
    x.f.constants.reset = 1;
    const auto bootstrapFrame = x.f.frameIndex;
    CHECK(unityWork.prepareAllocationOnly(dg, 8, view, x.f, handle, first) == GLX_RR_E_UNAVAILABLE);
    CHECK(!handle && !first.create && !first.allocate && !first.evaluate);
    auto* const sdkInput = std::find_if(x.inputs, x.inputs + x.f.resourceCount,
        [](const auto& r) { return r.semantic == GLX_RR_SEMANTIC_INPUT_COLOR; });
    CHECK(sdkInput != x.inputs + x.f.resourceCount);
    sdkInput->resourceState = 0x40;
    CHECK(unityWork.prepareFirst(dg, 8, view, x.f, handle, first) == GLX_RR_E_INVALID_ARG);
    CHECK(!handle && !first.create && !first.allocate && !first.evaluate);
    sdkInput->resourceState = 0xC0;
    CHECK(unityWork.prepareFirst(dg, 8, view, x.f, handle, first) == GLX_RR_OK);
    CHECK(handle && first.create == 1 && first.allocate == 2 && first.evaluate == 3);
    n4::EvaluationReceipt evidence{};
    CHECK(unityWork.evaluationReceipt(key, handle, bootstrapFrame, first.evaluate, evidence) == GLX_RR_E_PENDING);
    CHECK(unityWork.evaluationReceipt(key, handle, bootstrapFrame, first.allocate, evidence) == GLX_RR_E_INVALID_ARG);
    signal(10);
    CHECK(unityWork.claim(dg, GLX_RR_EVENT_VIEWPORT_CREATE, first.create));
    CHECK(unityWork.finish(dg, first.create, success, {completion, 10}));
    CHECK(unityWork.claim(dg, GLX_RR_EVENT_VIEWPORT_ALLOCATE, first.allocate));
    CHECK(unityWork.noteAllocationAttempt(dg, first.allocate));
    CHECK(unityWork.finish(dg, first.allocate, success, {completion, 10}));
    struct SdkWitness {
        struct Token final : sl::FrameToken {
            uint32_t index{};
            operator uint32_t() const override { return index; }
        } token;
        const n4::FrameWork* work{};
        n4::EditorRunBudget budget;
        unsigned expectedCount{};
        sl::Result evaluateResult{}, tagResult{}, clearResult{};
        std::string order;
    } witness;
    static SdkWitness* current;
    current = &witness;
    const n4::EditorEvaluationApi sdk{
        [](sl::FrameToken*& token, const uint32_t* index) {
            CHECK(index && *index == current->work->frame.index);
            current->order += 'T';
            current->token.index = *index;
            token = &current->token;
            return sl::Result::eOk;
        },
        [](const sl::Constants& constants, const sl::FrameToken& token, const sl::ViewportHandle& viewport) {
            CHECK(&constants == &current->work->frame.constants && &token == &current->token &&
                uint32_t(viewport) == current->work->frame.handle);
            current->order += 'C';
            return sl::Result::eOk;
        },
        [](const sl::ViewportHandle& viewport, const sl::DLSSDOptions& options) {
            CHECK(&options == &current->work->frame.perFrame && uint32_t(viewport) == current->work->frame.handle);
            current->order += 'O';
            return sl::Result::eOk;
        },
        [](const sl::FrameToken& token, const sl::ViewportHandle& viewport, const sl::ResourceTag* tags,
            uint32_t count, sl::CommandBuffer* cmd) {
            CHECK(&token == &current->token && uint32_t(token) == current->work->frame.index &&
                uint32_t(viewport) == current->work->frame.handle);
            CHECK(count == current->work->frame.tagCount && count == 9);
            if (!cmd) {
                for (uint32_t i = 1; i <= count; ++i)
                    CHECK(tags[i - 1].type == n3::types[i] && !tags[i - 1].resource &&
                        tags[i - 1].lifecycle == sl::ResourceLifecycle::eValidUntilPresent);
                current->order += 'N';
                return current->clearResult;
            }
            CHECK(cmd == current);
            for (uint32_t i = 1; i <= count; ++i) {
                const auto& desc = current->work->frame.slots[i];
                const auto& tag = tags[i - 1];
                const auto* texture = current->work->textures.slots[i].Get();
                CHECK(tag.type == n3::types[i] && tag.lifecycle == sl::ResourceLifecycle::eValidUntilPresent);
                CHECK(tag.resource->native == texture && tag.resource->state == desc.resourceState &&
                    tag.resource->width == desc.width && tag.resource->height == desc.height);
            }
            current->order += 'G';
            return current->tagResult;
        },
        [](sl::Feature kind, const sl::FrameToken& token, const sl::BaseStructure** inputs, uint32_t count,
            sl::CommandBuffer* cmd) {
            CHECK(kind == sl::kFeatureDLSS_RR && &token == &current->token && cmd == current && count == 1);
            CHECK(uint32_t(*static_cast<const sl::ViewportHandle*>(inputs[0])) == current->work->frame.handle);
            CHECK(current->budget.evaluateCalls() == current->expectedCount);
            current->order += 'E';
            return current->evaluateResult;
        }
    };
    const auto recordFrame = [&](uint32_t ordinal, int32_t ticket, bool allocated = true, bool restore = true) {
        witness.order.clear();
        return n4::recordEditorEvaluation(*witness.work, &witness, allocated, sdk, &witness.budget, ordinal, ticket,
            [&](bool enter) {
                witness.order += enter ? 'I' : 'R';
                return enter || restore ? ok : Status{GLX_RR_E_DEVICE, "simulated unsafe restore"};
            }, [&] { witness.order += 'F'; return ok; });
    };
    const auto claimFrame = [&](int32_t ticket) {
        const auto* item = unityWork.claim(dg, GLX_RR_EVENT_EVALUATE, ticket);
        CHECK(item && std::holds_alternative<n4::FrameWork>(*item));
        witness.work = &std::get<n4::FrameWork>(*item);
    };
    CHECK(witness.budget.begin(n4::EditorRunBudget::Stage::R5b));
    CHECK(witness.budget.admitFrame(1, bootstrapFrame, view.viewportId));
    claimFrame(first.evaluate);
    const auto wrongFrame = recordFrame(2, first.evaluate);
    CHECK(wrongFrame.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK && !wrongFrame.sdkResult && witness.order == "F");
    const auto unallocated = recordFrame(1, first.evaluate, false);
    CHECK(unallocated.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK && !unallocated.sdkResult && witness.order == "F");
    witness.tagResult = sl::Result::eErrorInvalidParameter;
    const auto notRestored = recordFrame(1, first.evaluate, true, false);
    CHECK(notRestored.status.code == GLX_RR_E_DEVICE && notRestored.outcome == GLX_RR_OUTCOME_NOT_SUBMITTED &&
        !notRestored.sdkResult && witness.budget.evaluateCalls() == 0 && witness.order == "TCOIGNR");
    witness.clearResult = sl::Result::eErrorInvalidParameter;
    const auto notCleared = recordFrame(1, first.evaluate);
    CHECK(notCleared.status.code == GLX_RR_E_STREAMLINE && notCleared.outcome == GLX_RR_OUTCOME_NOT_SUBMITTED &&
        notCleared.status.slCode == static_cast<int>(witness.clearResult) && !notCleared.sdkResult &&
        witness.budget.evaluateCalls() == 0 && witness.order == "TCOIGNR");
    witness.clearResult = sl::Result::eOk;
    witness.tagResult = sl::Result::eOk;
    witness.expectedCount = 1;
    const auto firstRecorded = recordFrame(1, first.evaluate);
    CHECK(firstRecorded.status.code == GLX_RR_OK && firstRecorded.outcome == GLX_RR_OUTCOME_SUCCESS &&
        firstRecorded.sdkResult == 0 && witness.order == "TCOIGENR");
    CHECK(unityWork.finish(dg, first.evaluate, {firstRecorded.status.code, firstRecorded.outcome}, {completion, 10}, firstRecorded.sdkResult));
    CHECK(unityWork.result(dg, first.evaluate, outcome, failure) == GLX_RR_OK && outcome == GLX_RR_OUTCOME_SUCCESS);
    CHECK(unityWork.evaluationReceipt(key, handle, bootstrapFrame, first.evaluate, evidence) == GLX_RR_E_PENDING);
    CHECK(!evidence.target && !evidence.completed && !evidence.sdkResult);

    const auto laterFrame = ++x.f.frameIndex;
    x.f.constants.reset = 0;
    sdkInput->resourceState = 0x40;
    CHECK(unityWork.submit(dg, handle, 8, x.f, next) == GLX_RR_E_INVALID_ARG && !next);
    sdkInput->resourceState = 0xC0;
    CHECK(unityWork.submit(dg, handle, 8, x.f, next) == GLX_RR_OK && next == 4);
    const auto laterTicket = next;
    CHECK(witness.budget.admitFrame(2, laterFrame, view.viewportId));
    claimFrame(laterTicket);
    signal(11);
    witness.evaluateResult = sl::Result::eErrorInvalidParameter;
    witness.expectedCount = 2;
    const auto failed = recordFrame(2, laterTicket);
    CHECK(failed.status.code == GLX_RR_E_STREAMLINE && failed.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK &&
        failed.sdkResult == static_cast<int32_t>(witness.evaluateResult) && witness.order == "TCOIGENRF");
    const n3::Result fallbackResult{failed.status.code, failed.outcome};
    CHECK(unityWork.finish(dg, laterTicket, fallbackResult, {completion, 11}, failed.sdkResult));
    ++x.f.frameIndex;
    CHECK(unityWork.submit(dg, handle, 8, x.f, next) == GLX_RR_E_INVALID_ARG && !next);
    drain(10);
    CHECK(unityWork.evaluationReceipt(key, handle, bootstrapFrame, first.evaluate, evidence) == GLX_RR_OK);
    CHECK(evidence.identity.frame == bootstrapFrame && evidence.target == 10 && evidence.completed == 10 &&
        evidence.result.outcome == GLX_RR_OUTCOME_SUCCESS && evidence.sdkResult == 0);
    CHECK(unityWork.evaluationReceipt(key, handle, laterFrame, first.evaluate, evidence) == GLX_RR_E_INVALID_ARG);
    CHECK(!evidence.target && !evidence.sdkResult);
    CHECK(unityWork.evaluationReceipt(key, handle, laterFrame, laterTicket, evidence) == GLX_RR_E_PENDING);
    auto wrongKey = key;
    ++wrongKey.deviceGeneration;
    CHECK(unityWork.evaluationReceipt(wrongKey, handle, bootstrapFrame, first.evaluate, evidence) == GLX_RR_E_INVALID_ARG);
    wrongKey = key;
    ++wrongKey.resourceGeneration;
    CHECK(unityWork.evaluationReceipt(wrongKey, handle, bootstrapFrame, first.evaluate, evidence) == GLX_RR_E_INVALID_ARG);
    CHECK(unityWork.beginRetirement(dg, handle, 8) == GLX_RR_OK);
    CHECK(unityWork.destroy(dg, handle, 8, next) == GLX_RR_E_PENDING);
    drain(11);
    CHECK(unityWork.evaluationReceipt(key, handle, laterFrame, laterTicket, evidence) == GLX_RR_OK);
    CHECK(evidence.identity.frame == laterFrame && evidence.target == 11 && evidence.completed == 11 &&
        evidence.result.code == fallbackResult.code && evidence.result.outcome == fallbackResult.outcome &&
        evidence.sdkResult == failed.sdkResult && witness.budget.evaluateCalls() == 2);
    CHECK(unityWork.destroy(dg, handle, 8, next) == GLX_RR_OK && next == 5);
    CHECK(unityWork.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, next) && unityWork.noteSdkFreed(dg, next));
    signal(12);
    CHECK(unityWork.finish(dg, next, success, {completion, 12}));
    drain(12);
    CHECK(unityWork.receipt(dg, handle, 8, next) == GLX_RR_OK && unityWork.acknowledge(dg, handle, 8, next));
    CHECK(unityWork.evaluationReceipt(key, handle, laterFrame, laterTicket, evidence) == GLX_RR_E_INVALID_ARG);
    CHECK(!evidence.target && !evidence.sdkResult && unityWork.canShutdown(dg) && !session.module);
    std::puts("Unity typeless resources: three-ticket bootstrap, later evaluate/fallback, matched WARP receipts and release; SDK codes simulated, zero SDK calls");

    int32_t ticketHighWater{};
    n4::GenerationHost motion(ticketHighWater);
    CHECK(motion.bind(dg, *device.Get(), *completion.Get()) == GLX_RR_OK);
    const auto checkOwnership = [&](uint32_t registered, uint32_t active, uint32_t pending, uint64_t deviceEpoch = 0) {
        auto snapshot = sampleDeviceDiagnostics(device.Get(), deviceEpoch ? deviceEpoch : dg, false, E_PENDING);
        motion.writeOwnershipDiagnostics(snapshot);
        CHECK(snapshot.flags == (GLX_RR_DIAG_DEVICE_SAMPLED | GLX_RR_DIAG_OWNERSHIP_AVAILABLE));
        CHECK(snapshot.registeredResourceCount == registered && snapshot.activeResourceCount == active &&
            snapshot.pendingResourceCount == pending);
    };
    constexpr uint32_t textureCount = 10; // Nine SDK slots plus fallback, no optional SSS.
    checkOwnership(0, 0, 0);
    sdkInput->resourceState = 0x40;
    registerSet(9, 64, 36, 96, 54, GLX_RR_MODE_QUALITY, n4::RegistrationStorage::UnityExecution, &motion);
    checkOwnership(textureCount, 0, textureCount);
    x.f.constants.reset = 1;
    const auto motionFirst = ++x.f.frameIndex;
    const GlxRRGenerationKey motionKey{dg, 9, view.viewportId};
    CHECK(motion.prepareFirst(dg, 9, view, x.f, handle, first) == GLX_RR_OK);
    checkOwnership(textureCount, textureCount, textureCount); // Multiple tickets share these textures.
    checkOwnership(textureCount, 0, textureCount, dg + 1);    // Stale owners are not hidden.
    CHECK(motion.claim(dg, GLX_RR_EVENT_VIEWPORT_CREATE, first.create));
    CHECK(motion.finish(dg, first.create, success, {completion, 13}));
    CHECK(motion.claim(dg, GLX_RR_EVENT_VIEWPORT_ALLOCATE, first.allocate));
    CHECK(motion.finish(dg, first.allocate, {GLX_RR_E_UNAVAILABLE, GLX_RR_OUTCOME_NOT_SUBMITTED}, {completion, 13}, {}, true));
    CHECK(motion.claim(dg, GLX_RR_EVENT_EVALUATE, first.evaluate));
    constexpr n3::Result dry{GLX_RR_E_UNAVAILABLE, GLX_RR_OUTCOME_SPATIAL_FALLBACK};
    CHECK(motion.finish(dg, first.evaluate, dry, {completion, 13}, {}, true));
    signal(13);
    CHECK(motion.evaluationReceipt(motionKey, handle, motionFirst, first.evaluate, evidence) == GLX_RR_E_PENDING);
    drain(13);
    checkOwnership(textureCount, textureCount, textureCount); // Completed but not yet reclaimed.
    CHECK(motion.evaluationReceipt(motionKey, handle, motionFirst, first.evaluate, evidence) == GLX_RR_OK &&
        evidence.result.outcome == GLX_RR_OUTCOME_SPATIAL_FALLBACK && !evidence.sdkResult);
    checkOwnership(textureCount, textureCount, 0);
    CHECK(motion.submit(dg, handle, 9, x.f, next) == GLX_RR_E_INVALID_ARG && !next);
    x.f.constants.reset = 0;
    const auto motionSecond = ++x.f.frameIndex;
    CHECK(motion.submit(dg, handle, 9, x.f, next) == GLX_RR_OK && next == first.evaluate + 1);
    CHECK(!motion.claim(dg, GLX_RR_EVENT_EVALUATE, first.evaluate));
    CHECK(motion.claim(dg, GLX_RR_EVENT_EVALUATE, next));
    const auto motionTicket = next;
    CHECK(motion.finish(dg, motionTicket, dry, {completion, 14}, {}, true));
    CHECK(motion.evaluationReceipt(motionKey, handle, motionSecond, first.evaluate, evidence) == GLX_RR_E_INVALID_ARG);
    CHECK(motion.beginRetirement(dg, handle, 9) == GLX_RR_OK);
    checkOwnership(textureCount, 0, textureCount);
    CHECK(motion.destroy(dg, handle, 9, next) == GLX_RR_E_PENDING && !next);
    signal(14);
    drain(14);
    CHECK(motion.evaluationReceipt(motionKey, handle, motionSecond, motionTicket, evidence) == GLX_RR_OK &&
        evidence.target == 14 && evidence.completed == 14 && !evidence.sdkResult);
    CHECK(motion.destroy(dg, handle, 9, next) == GLX_RR_OK && next == motionTicket + 1);
    CHECK(motion.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, next) && !motion.needsSdkFree(dg, next));
    signal(15);
    CHECK(motion.finish(dg, next, success, {completion, 15}));
    drain(15);
    checkOwnership(textureCount, 0, textureCount);
    CHECK(motion.receipt(dg, handle, 9, next) == GLX_RR_OK);
    checkOwnership(0, 0, 0); // Unity backing refs are dropped by the fenced receipt, not the ack.
    CHECK(motion.acknowledge(dg, handle, 9, next) && motion.canShutdown(dg));
    checkOwnership(0, 0, 0);
    std::puts("Motion dry reuse: ticket-only fallback, stale frame/ticket rejection, fenced retirement without SDK free");

    // Resize twice on the same host, including a return to the original extent.
    auto previousHandle = handle;
    auto previousRelease = next;
    uint64_t frameTarget = 16;
    for (const uint64_t generation : {10u, 11u}) {
        const bool larger = generation == 10;
        const uint32_t width = larger ? 120 : 96;
        registerSet(generation, larger ? 80 : 64, larger ? 48 : 36, width, larger ? 72 : 54,
            GLX_RR_MODE_QUALITY, n4::RegistrationStorage::UnityExecution, &motion);
        ++x.f.frameIndex;
        x.f.constants.reset = 1;
        CHECK(motion.prepareFirst(dg, generation, view, x.f, handle, first) == GLX_RR_OK);
        CHECK(handle > previousHandle && first.create > previousRelease);
        CHECK(!motion.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, previousRelease));
        CHECK(motion.claim(dg, GLX_RR_EVENT_VIEWPORT_CREATE, first.create));
        CHECK(motion.finish(dg, first.create, success, {completion, frameTarget}));
        const auto* work = motion.claim(dg, GLX_RR_EVENT_VIEWPORT_ALLOCATE, first.allocate);
        CHECK(work && std::get<n4::BootstrapWork>(*work).firstFrame.textures.slots[n3::output]->GetDesc().Width == width);
        CHECK(motion.finish(dg, first.allocate, {GLX_RR_E_UNAVAILABLE, GLX_RR_OUTCOME_NOT_SUBMITTED},
            {completion, frameTarget}, {}, true));
        CHECK(motion.claim(dg, GLX_RR_EVENT_EVALUATE, first.evaluate));
        CHECK(motion.finish(dg, first.evaluate, dry, {completion, frameTarget}, {}, true));
        signal(frameTarget);
        CHECK(motion.beginRetirement(dg, handle, generation) == GLX_RR_OK);
        CHECK(motion.destroy(dg, handle, generation, next) == GLX_RR_E_PENDING && !next);
        drain(frameTarget);
        CHECK(motion.destroy(dg, handle, generation, next) == GLX_RR_OK && next > first.evaluate);
        CHECK(motion.claim(dg, GLX_RR_EVENT_VIEWPORT_RELEASE, next) && !motion.needsSdkFree(dg, next));
        signal(frameTarget + 1);
        CHECK(motion.finish(dg, next, success, {completion, frameTarget + 1}));
        CHECK(motion.receipt(dg, handle, generation, next) == GLX_RR_E_PENDING);
        drain(frameTarget + 1);
        CHECK(motion.receipt(dg, previousHandle, generation - 1, previousRelease) == GLX_RR_E_INVALID_ARG);
        CHECK(!motion.acknowledge(dg, handle, generation, previousRelease));
        n4::ReleaseFenceEvidence receipt{};
        CHECK(motion.receipt(dg, handle, generation, next, &receipt) == GLX_RR_OK);
        CHECK(receipt.lastWorkTarget == frameTarget && receipt.releaseTarget == frameTarget + 1 &&
            receipt.completed == frameTarget + 1);
        CHECK(motion.acknowledge(dg, handle, generation, next) && motion.canShutdown(dg));
        previousHandle = handle;
        previousRelease = next;
        frameTarget += 2;
    }
    std::puts("Successive WARP resize generations retired in order; stale release tickets rejected; no SDK calls");

    // Simulate a device epoch change without removing the physical WARP device.
    int32_t oldStop{}, newStop{};
    CHECK(motion.prepareShutdown(dg, oldStop) == GLX_RR_OK && motion.claimShutdown(dg, oldStop));
    motion.markDeviceLost();
    CHECK(!motion.finishShutdown(dg, oldStop, GLX_RR_OK) && !motion.canShutdown(dg));
    CHECK(motion.result(dg, oldStop, outcome, failure) == GLX_RR_E_DEVICE && failure == GLX_RR_E_DEVICE);
    n4::GenerationHost replacement(ticketHighWater);
    CHECK(replacement.bind(dg + 1, *device.Get(), *completion.Get()) == GLX_RR_OK);
    CHECK(replacement.prepareShutdown(dg + 1, newStop) == GLX_RR_OK && newStop > oldStop);
    CHECK(!replacement.claimShutdown(dg, newStop) && !replacement.claimShutdown(dg + 1, oldStop));
    CHECK(replacement.result(dg + 1, newStop, outcome, failure) == GLX_RR_E_PENDING);
    CHECK(replacement.claimShutdown(dg + 1, newStop) && replacement.finishShutdown(dg + 1, newStop, GLX_RR_OK));
    CHECK(replacement.result(dg + 1, newStop, outcome, failure) == GLX_RR_OK && !failure);
    std::puts("Simulated device epoch invalidation rejects a late shutdown and stale callback tickets; no SDK calls");
}

void warpOrderedRelease()
{
    auto device = warpDevice();
    ComPtr<ID3D12CommandQueue> queue;
    const D3D12_COMMAND_QUEUE_DESC desc{};
    CHECK(SUCCEEDED(device->CreateCommandQueue(&desc, IID_PPV_ARGS(queue.GetAddressOf()))));
    ComPtr<ID3D12Fence> gate, completion;
    CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(gate.GetAddressOf()))));
    CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(completion.GetAddressOf()))));
    const auto waitUntil = [&](uint64_t value) {
        CHECK(SUCCEEDED(gate->Signal(value)));
        const auto event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        CHECK(event && SUCCEEDED(completion->SetEventOnCompletion(value, event)));
        const auto waited = WaitForSingleObject(event, 5000);
        CloseHandle(event);
        CHECK(waited == WAIT_OBJECT_0 && completion->GetCompletedValue() == value);
    };

    n4::SubmissionRing ring;
    Fixture x;
    constexpr n3::Result success{GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS};
    ViewportCommand release{};
    CHECK(prepare(x.active, GLX_RR_EVENT_VIEWPORT_RELEASE, x.active.handle, nullptr, release).code == GLX_RR_OK);
    int32_t old{}, id{}, rejected{};
    CHECK(ring.enqueue(1, release, rejected) == GLX_RR_E_INVALID_ARG && rejected == 0);
    CHECK(ring.enqueue(1, x.plan.commands[0], old) == GLX_RR_OK && ring.commitEmission(old));
    CHECK(ring.claim(GLX_RR_EVENT_VIEWPORT_CREATE, old));
    CHECK(SUCCEEDED(queue->Wait(gate.Get(), 1)) && SUCCEEDED(queue->Signal(completion.Get(), 1)));
    CHECK(ring.finish(old, success, {completion, 1}));
    CHECK(ring.beginRetirement(7, x.active) && !ring.beginRetirement(8, x.active));
    CHECK(completion->GetCompletedValue() == 0 && ring.reclaim() == GLX_RR_OK);
    CHECK(ring.commitRelease(release, id) == GLX_RR_E_PENDING && id == 0 && !ring.resume() && !ring.canShutdown());
    CHECK(ring.enqueue(2, x.plan.commands[0], rejected) == GLX_RR_E_UNAVAILABLE && rejected == 0);
    waitUntil(1);
    CHECK(ring.reclaim() == GLX_RR_OK && ring.drained() && !ring.resume() && !ring.canShutdown());
    auto foreignRelease = release;
    ++foreignRelease.viewport.handle;
    CHECK(ring.commitRelease(foreignRelease, rejected) == GLX_RR_E_INVALID_ARG && rejected == 0);
    CHECK(ring.commitRelease(release, id) == GLX_RR_OK && id > old);
    CHECK(ring.commitRelease(release, rejected) == GLX_RR_E_INVALID_ARG && rejected == 0);
    CHECK(!ring.cancelProvenUnhandedBatch(&id, 1));
    CHECK(!ring.claim(GLX_RR_EVENT_VIEWPORT_CREATE, id));
    CHECK(ring.releaseReceipt(7, id) == GLX_RR_E_PENDING && !ring.acknowledgeHostRetirement(7, id));
    const auto* work = ring.claim(GLX_RR_EVENT_VIEWPORT_RELEASE, id);
    CHECK(work && std::get<ViewportCommand>(*work).viewport.handle == x.active.handle);
    CHECK(!ring.claim(GLX_RR_EVENT_VIEWPORT_RELEASE, id) && !ring.finish(id, success));
    CHECK(SUCCEEDED(queue->Wait(gate.Get(), 2)) && SUCCEEDED(queue->Signal(completion.Get(), 2)));
    CHECK(ring.finish(id, success, {completion, 2}));
    CHECK(completion->GetCompletedValue() == 1 && ring.reclaim() == GLX_RR_OK);
    CHECK(ring.releaseReceipt(7, id) == GLX_RR_E_PENDING && !ring.acknowledgeHostRetirement(7, id));
    waitUntil(2);
    CHECK(ring.reclaim() == GLX_RR_OK && ring.releaseReceipt(7, id) == GLX_RR_OK);
    CHECK(ring.releaseReceipt(8, id) == GLX_RR_E_INVALID_ARG && ring.releaseReceipt(7, old) == GLX_RR_E_INVALID_ARG);
    CHECK(!ring.acknowledgeHostRetirement(8, id) && !ring.acknowledgeHostRetirement(7, old));
    CHECK(!ring.canShutdown() && !ring.resume());
    CHECK(ring.acknowledgeHostRetirement(7, id) && !ring.acknowledgeHostRetirement(7, id));
    CHECK(ring.canShutdown() && ring.resume() && !ring.beginRetirement(7, x.active));
    std::printf("WARP old fence=1; RELEASE fence=2; matched generation=7 ticket=%d; ack then reuse\n", id);

    n4::SubmissionRing failed;
    CHECK(failed.beginRetirement(7, x.active) && failed.commitRelease(release, id) == GLX_RR_OK);
    CHECK(failed.claim(GLX_RR_EVENT_VIEWPORT_RELEASE, id));
    CHECK(failed.finish(id, {GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_NOT_SUBMITTED}));
    CHECK(failed.releaseReceipt(7, id) == GLX_RR_E_STREAMLINE && !failed.acknowledgeHostRetirement(7, id));
    CHECK(!failed.canShutdown() && !failed.resume());

    CHECK(ring.beginRetirement(8, x.active) && ring.commitRelease(release, id) == GLX_RR_OK);
    CHECK(ring.claim(GLX_RR_EVENT_VIEWPORT_RELEASE, id));
    CHECK(SUCCEEDED(queue->Wait(gate.Get(), 3)) && SUCCEEDED(queue->Signal(completion.Get(), 3)));
    CHECK(ring.finish(id, success, {completion, 3}));
    ComPtr<ID3D12Device5> removable;
    CHECK(SUCCEEDED(device.As(&removable)));
    removable->RemoveDevice();
    CHECK(completion->GetCompletedValue() == UINT64_MAX && ring.reclaim() == GLX_RR_E_DEVICE);
    CHECK(ring.releaseReceipt(8, id) == GLX_RR_E_DEVICE && !ring.acknowledgeHostRetirement(8, id));
    CHECK(!ring.canShutdown() && !ring.resume());
    std::puts("WARP RELEASE failure or removal at fence=3: no host ack, no shutdown, no reuse; no SDK invoked");
}

void warpDeviceRemoval()
{
    GlxRRHostDiagnosticsV1 cold{};
    CHECK(glx_rr_host_diagnostics_v1(nullptr) == GLX_RR_E_INVALID_ARG);
    CHECK(glx_rr_host_diagnostics_v1(&cold) == GLX_RR_E_INVALID_ARG);
    cold.structSize = sizeof(cold);
    CHECK(glx_rr_host_diagnostics_v1(&cold) == GLX_RR_OK && !cold.flags && !cold.deviceGeneration &&
        cold.deviceRemovedReason == E_PENDING && cold.dredSettingsHr == E_PENDING &&
        std::strstr(cold.summary, "device=unavailable"));

    // This process has not created any D3D12 device; settings never touch the machine registry.
    const auto settingsHr = enableDredForFutureDevices(D3D12GetDebugInterface);
    auto device = warpDevice();
    constexpr uint64_t epoch = 1;
    auto healthy = sampleDeviceDiagnostics(device.Get(), epoch, true, settingsHr);
    formatDeviceDiagnostics(healthy);
    CHECK(healthy.flags == (GLX_RR_DIAG_DRED_OPTED_IN | GLX_RR_DIAG_DEVICE_SAMPLED) &&
        healthy.deviceGeneration == epoch && healthy.deviceRemovedReason == S_OK &&
        healthy.dredSettingsHr == settingsHr && healthy.dredInterfaceHr == E_PENDING &&
        healthy.breadcrumbHr == E_PENDING && healthy.pageFaultHr == E_PENDING &&
        std::strstr(healthy.summary, "device=healthy"));
    std::printf("WARP healthy: settings=0x%08lx; %s\n", static_cast<unsigned long>(settingsHr), healthy.summary);
    ComPtr<ID3D12Device5> removable;
    const auto removalInterfaceHr = device.As(&removable);
    if (removalInterfaceHr == E_NOINTERFACE) {
        std::puts("WARP soft removal unavailable: ID3D12Device5 absent; no DRED payload evidence");
        return;
    }
    CHECK(SUCCEEDED(removalInterfaceHr));
    ComPtr<ID3D12Fence> gate, completion;
    CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(gate.GetAddressOf()))));
    CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(completion.GetAddressOf()))));
    ComPtr<ID3D12CommandQueue> queue;
    const D3D12_COMMAND_QUEUE_DESC desc{};
    CHECK(SUCCEEDED(device->CreateCommandQueue(&desc, IID_PPV_ARGS(queue.GetAddressOf()))));

    // Send one valid copy to this test-local WARP device before queuing the gate. A queue
    // that never got past its wait might not have submitted any breadcrumb-producing work.
    constexpr uint64_t bytes = 256;
    const D3D12_RESOURCE_DESC buffer{D3D12_RESOURCE_DIMENSION_BUFFER, 0, bytes, 1, 1, 1,
        DXGI_FORMAT_UNKNOWN, {1, 0}, D3D12_TEXTURE_LAYOUT_ROW_MAJOR, D3D12_RESOURCE_FLAG_NONE};
    auto src = makeResource(*device.Get(), buffer, D3D12_RESOURCE_STATE_GENERIC_READ, D3D12_HEAP_TYPE_UPLOAD);
    auto dst = makeResource(*device.Get(), buffer, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_HEAP_TYPE_READBACK);
    ComPtr<ID3D12CommandAllocator> allocator;
    CHECK(SUCCEEDED(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(allocator.GetAddressOf()))));
    ComPtr<ID3D12GraphicsCommandList> list;
    CHECK(SUCCEEDED(device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, allocator.Get(), nullptr,
        IID_PPV_ARGS(list.GetAddressOf()))));
    CHECK(SUCCEEDED(list->SetName(L"GlxRR test-local WARP soft removal copy")));
    list->CopyBufferRegion(dst.Get(), 0, src.Get(), 0, bytes);
    CHECK(SUCCEEDED(list->Close()));
    ID3D12CommandList* commands[]{list.Get()};
    queue->ExecuteCommandLists(_countof(commands), commands);
    CHECK(SUCCEEDED(queue->Signal(completion.Get(), 1)));
    const auto copyDone = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    CHECK(copyDone && SUCCEEDED(completion->SetEventOnCompletion(1, copyDone)));
    const auto waited = WaitForSingleObject(copyDone, 5000);
    CloseHandle(copyDone);
    CHECK(waited == WAIT_OBJECT_0 && completion->GetCompletedValue() == 1);
    CHECK(SUCCEEDED(queue->Wait(gate.Get(), 1)));
    CHECK(SUCCEEDED(queue->Signal(completion.Get(), 2)));

    n4::FrameWork work{};
    constexpr n3::Result success{GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS};
    n4::SubmissionRing ring;
    int32_t recorded{}, emitted{}, reserved{}, rejected{};
    CHECK(ring.enqueue(1, work, recorded) == GLX_RR_OK && ring.commitEmission(recorded));
    CHECK(ring.claim(GLX_RR_EVENT_EVALUATE, recorded) && ring.finish(recorded, success, {completion, 2}));
    CHECK(ring.enqueue(2, work, emitted) == GLX_RR_OK && ring.commitEmission(emitted));
    CHECK(ring.enqueue(2, work, reserved) == GLX_RR_OK);
    CHECK(completion->GetCompletedValue() == 1 && ring.reclaim() == GLX_RR_OK && !ring.drained());
    GlxRRExecutionOutcome outcome{};
    int32_t failure{};
    CHECK(ring.query(recorded, outcome, failure) == GLX_RR_OK && outcome == GLX_RR_OUTCOME_SUCCESS);
    CHECK(ring.query(emitted, outcome, failure) == GLX_RR_E_PENDING && outcome == GLX_RR_OUTCOME_QUEUED);

    CHECK(device->GetDeviceRemovedReason() == S_OK);
    removable->RemoveDevice();
    auto removed = sampleDeviceDiagnostics(device.Get(), epoch, true, settingsHr);
    formatDeviceDiagnostics(removed);
    const auto completed = completion->GetCompletedValue();
    std::printf("WARP removed: reason=0x%08lx fence=%llu settings=0x%08lx interface=0x%08lx breadcrumbs=0x%08lx pageFault=0x%08lx; %s\n",
        static_cast<unsigned long>(removed.deviceRemovedReason), static_cast<unsigned long long>(completed),
        static_cast<unsigned long>(removed.dredSettingsHr), static_cast<unsigned long>(removed.dredInterfaceHr),
        static_cast<unsigned long>(removed.breadcrumbHr), static_cast<unsigned long>(removed.pageFaultHr), removed.summary);
    CHECK(FAILED(removed.deviceRemovedReason) && removed.deviceRemovedReason == device->GetDeviceRemovedReason() &&
        completed == UINT64_MAX && removed.deviceGeneration == epoch &&
        (removed.flags & healthy.flags) == healthy.flags && (removed.flags & GLX_RR_DIAG_DEVICE_REMOVED));
    CHECK(!(removed.flags & GLX_RR_DIAG_PAGE_FAULT_PAYLOAD) || SUCCEEDED(removed.pageFaultHr));
    if (removed.flags & GLX_RR_DIAG_BREADCRUMB_PAYLOAD) {
        CHECK(SUCCEEDED(removed.dredInterfaceHr) && SUCCEEDED(removed.breadcrumbHr) &&
            std::strstr(removed.summary, "breadcrumbs=present"));
        std::puts("WARP DRED evidence: nonempty auto-breadcrumb output from the only submitted test-local command list");
    } else if (FAILED(removed.dredInterfaceHr)) {
        CHECK(removed.breadcrumbHr == E_PENDING && removed.pageFaultHr == E_PENDING);
        std::puts("WARP DRED not evidenced: removal interface unavailable");
    } else if (FAILED(removed.breadcrumbHr)) {
        std::puts("WARP DRED breadcrumbs not evidenced: query rejected by the runtime");
    } else {
        CHECK(std::strstr(removed.summary, "breadcrumbs=empty"));
        std::puts("WARP DRED breadcrumbs not evidenced: successful query returned an empty list");
    }
    const auto notOptedIn = sampleDeviceDiagnostics(device.Get(), epoch, false, E_PENDING);
    CHECK(notOptedIn.flags == (GLX_RR_DIAG_DEVICE_SAMPLED | GLX_RR_DIAG_DEVICE_REMOVED) &&
        notOptedIn.deviceRemovedReason == removed.deviceRemovedReason && notOptedIn.dredInterfaceHr == E_PENDING &&
        notOptedIn.breadcrumbHr == E_PENDING && notOptedIn.pageFaultHr == E_PENDING);
    CHECK(ring.reclaim() == GLX_RR_E_DEVICE);
    CHECK(ring.enqueue(3, work, rejected) == GLX_RR_E_UNAVAILABLE && rejected == 0);
    CHECK(!ring.commitEmission(reserved) && !ring.claim(GLX_RR_EVENT_EVALUATE, emitted));
    CHECK(ring.query(recorded, outcome, failure) == GLX_RR_E_DEVICE && failure == GLX_RR_E_DEVICE);
    CHECK(ring.query(emitted, outcome, failure) == GLX_RR_E_DEVICE && failure == GLX_RR_E_DEVICE);
    ring.discardUnemittedThrough(2);
    CHECK(ring.query(reserved, outcome, failure) == GLX_RR_OK && outcome == GLX_RR_OUTCOME_QUEUE_FAILED);
    CHECK(ring.reclaim() == GLX_RR_E_DEVICE && !ring.drained() && !ring.resume());
    std::puts("Device loss latches the ring, preserves recorded and emitted tickets, expires only the confirmed reservation, and blocks reuse");
}

void warpResources()
{
    auto device = warpDevice();
    for (bool sss : {false, true}) for (auto hdr : {10u, 26u}) {
        Fixture x(sss, hdr);
        auto& v = x.active.desc;
        v.inputWidth = 64; v.inputHeight = 36; v.outputWidth = 96; v.outputHeight = 54;
        ComPtr<ID3D12Resource> retained[n3::fallback + 1];
        auto bind = [&](GlxRRResourceDesc& r, bool full) {
            r.width = full ? v.outputWidth : v.inputWidth;
            r.height = full ? v.outputHeight : v.inputHeight;
            retained[r.semantic] = makeResource(*device.Get(), textureDesc(r), static_cast<D3D12_RESOURCE_STATES>(r.resourceState));
            r.nativeResource = reinterpret_cast<uintptr_t>(retained[r.semantic].Get());
        };
        for (unsigned i = 0; i < x.f.resourceCount; ++i) bind(x.inputs[i], false);
        bind(x.f.rrOutput, true); bind(x.f.fallbackColor, true);
        CHECK(x.snapshot() == GLX_RR_OK);
        for (unsigned i = 1; i <= n3::fallback; ++i) {
            if (!retained[i]) {
                CHECK(!sss && i == GLX_RR_SEMANTIC_SSS && !x.frame.slots[i].nativeResource);
                continue;
            }
            CHECK(n3::matchesSyntheticTexture(*retained[i].Get(), x.frame.slots[i]));
        }
        CHECK(!n3::matchesSyntheticTexture(*retained[n3::fallback].Get(), x.frame.slots[n3::output]));
        std::printf("Matched %u bindings, HDR DXGI=%u, SSS=%u\n", x.frame.tagCount + 1, hdr, unsigned(sss));
    }

    Fixture x;
    auto reject = [&](const char* label, GlxRRResourceDesc r, D3D12_RESOURCE_DESC actual) {
        auto resource = makeResource(*device.Get(), actual);
        r.nativeResource = reinterpret_cast<uintptr_t>(resource.Get());
        std::printf("Checking actual resource: %s\n", label);
        CHECK(!n3::matchesSyntheticTexture(*resource.Get(), r));
    };
    const auto output = x.f.rrOutput;
    auto actual = textureDesc(output);
    actual.Format = DXGI_FORMAT_R16G16B16A16_FLOAT;
    reject("wrong format", output, actual);
    actual = textureDesc(output); actual.Width /= 2;
    reject("wrong width", output, actual);
    actual = textureDesc(output); actual.Height /= 2;
    reject("wrong height", output, actual);
    actual = textureDesc(output); actual.DepthOrArraySize = 2;
    reject("texture array", output, actual);
    actual = textureDesc(output); actual.MipLevels = 2;
    reject("mip chain", output, actual);
    actual = textureDesc(output); actual.Flags = D3D12_RESOURCE_FLAG_NONE;
    reject("output without UAV flag", output, actual);
    const auto input = x.inputs[1];
    actual = textureDesc(input); actual.Flags = D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET; actual.SampleDesc.Count = 4;
    reject("multisampled input", input, actual);
    const auto depth = x.inputs[0];
    CHECK(depth.semantic == GLX_RR_SEMANTIC_DEPTH);
    actual = textureDesc(depth); actual.Flags |= D3D12_RESOURCE_FLAG_DENY_SHADER_RESOURCE;
    reject("depth denied as shader input", depth, actual);
    actual = {D3D12_RESOURCE_DIMENSION_BUFFER, 0, 1024, 1, 1, 1, DXGI_FORMAT_UNKNOWN, {1, 0},
        D3D12_TEXTURE_LAYOUT_ROW_MAJOR, D3D12_RESOURCE_FLAG_NONE};
    reject("buffer instead of texture", input, actual);
    std::puts("N3 WARP resource description only; no command list, queue, fence or Streamline invocation");
}

void recordBarrier(ID3D12GraphicsCommandList& list, ID3D12Resource& resource,
    D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after)
{
    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Transition = {&resource, D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, before, after};
    list.ResourceBarrier(1, &barrier);
}

struct WarpCopySink : Sink {
    ID3D12GraphicsCommandList& list;
    const ComPtr<ID3D12Resource>* retained;
    D3D12_RESOURCE_STATES outputState = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;

    WarpCopySink(const n3::Frame& f, ID3D12GraphicsCommandList& l, const ComPtr<ID3D12Resource>* r, const char* fault)
        : Sink{f, {}, fault}, list(l), retained(r) {}

    bool matches(const GlxRRResourceDesc& r) {
        return r.semantic > 0 && r.semantic <= n3::fallback && retained[r.semantic] &&
            n3::matchesSyntheticTexture(*retained[r.semantic].Get(), r) &&
            (r.semantic != n3::output || r.resourceState == outputState);
    }
    bool setOptions(unsigned id, const sl::DLSSDOptions& o) {
        CHECK(id == expected.viewport && o.outputWidth == expected.slots[n3::output].width &&
            o.outputHeight == expected.slots[n3::output].height);
        return step('O');
    }
    bool tag(unsigned id, unsigned t, const sl::ResourceTag*, unsigned count) {
        CHECK(id == expected.viewport && t == 93 && count == expected.tagCount);
        return step('G');
    }
    bool transition(const GlxRRResourceDesc& r, int before, int after) {
        CHECK(r.semantic == n3::output && outputState == before);
        if (!step(before == D3D12_RESOURCE_STATE_UNORDERED_ACCESS ? '<' : '>')) return false;
        outputState = static_cast<D3D12_RESOURCE_STATES>(after);
        recordBarrier(list, *retained[n3::output].Get(), static_cast<D3D12_RESOURCE_STATES>(before), outputState);
        return true;
    }
    bool copy(const GlxRRResourceDesc& src, const GlxRRResourceDesc& dst) {
        CHECK(src.semantic == n3::fallback && dst.semantic == n3::output && outputState == D3D12_RESOURCE_STATE_COPY_DEST);
        if (!step('X')) return false;
        list.CopyResource(retained[n3::output].Get(), retained[n3::fallback].Get());
        return true;
    }
};

void warpFallback()
{
    auto device = warpDevice();
    for (unsigned format : {10u, 26u}) for (unsigned phase = 0; phase < 3; ++phase) {
        Fixture x(false, format);
        auto& v = x.active.desc;
        v.inputWidth = 43; v.inputHeight = 25; v.outputWidth = 67; v.outputHeight = 39;
        ComPtr<ID3D12Resource> retained[n3::fallback + 1];
        auto bind = [&](GlxRRResourceDesc& r, bool full) {
            r.width = full ? v.outputWidth : v.inputWidth;
            r.height = full ? v.outputHeight : v.inputHeight;
            retained[r.semantic] = makeResource(*device.Get(), textureDesc(r), full ? D3D12_RESOURCE_STATE_COPY_DEST :
                static_cast<D3D12_RESOURCE_STATES>(r.resourceState));
            r.nativeResource = reinterpret_cast<uintptr_t>(retained[r.semantic].Get());
        };
        for (unsigned i = 0; i < x.f.resourceCount; ++i) bind(x.inputs[i], false);
        bind(x.f.rrOutput, true); bind(x.f.fallbackColor, true);
        CHECK(x.snapshot() == GLX_RR_OK);

        auto desc = textureDesc(x.f.rrOutput);
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT footprint{};
        UINT rows{};
        UINT64 rowBytes{}, total{};
        device->GetCopyableFootprints(&desc, 0, 1, 0, &footprint, &rows, &rowBytes, &total);
        const unsigned words = format == 10 ? 2 : 1;
        CHECK(rows == v.outputHeight && rowBytes == v.outputWidth * words * sizeof(uint32_t));
        D3D12_RESOURCE_DESC buffer{D3D12_RESOURCE_DIMENSION_BUFFER, 0, total, 1, 1, 1, DXGI_FORMAT_UNKNOWN,
            {1, 0}, D3D12_TEXTURE_LAYOUT_ROW_MAJOR, D3D12_RESOURCE_FLAG_NONE};
        auto fallbackUpload = makeResource(*device.Get(), buffer, D3D12_RESOURCE_STATE_GENERIC_READ, D3D12_HEAP_TYPE_UPLOAD);
        auto dirtyUpload = makeResource(*device.Get(), buffer, D3D12_RESOURCE_STATE_GENERIC_READ, D3D12_HEAP_TYPE_UPLOAD);
        auto readback = makeResource(*device.Get(), buffer, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_HEAP_TYPE_READBACK);
        auto pixelWord = [format](unsigned x, unsigned y, unsigned word) -> uint32_t {
            const unsigned m = (x * 13 + y * 29 + word * 97) & 511;
            return format == 10 ? (0x38003c00u | (m << 16) | m) : (0x781e03c0u | (m & 63));
        };
        constexpr uint32_t sentinel = 0;
        for (const auto& upload : {fallbackUpload, dirtyUpload}) {
            void* mapped{};
            D3D12_RANGE noReads{0, 0};
            CHECK(SUCCEEDED(upload->Map(0, &noReads, &mapped)));
            for (unsigned y = 0; y < rows; ++y) {
                auto row = reinterpret_cast<uint32_t*>(static_cast<unsigned char*>(mapped) + footprint.Offset + y * footprint.Footprint.RowPitch);
                for (unsigned i = 0; i < v.outputWidth * words; ++i)
                    row[i] = upload.Get() == fallbackUpload.Get() ? pixelWord(i / words, y, i % words) : sentinel;
            }
            upload->Unmap(0, nullptr);
        }

        D3D12_COMMAND_QUEUE_DESC queueDesc{};
        ComPtr<ID3D12CommandQueue> queue;
        ComPtr<ID3D12CommandAllocator> allocator;
        ComPtr<ID3D12GraphicsCommandList> list;
        ComPtr<ID3D12Fence> fence;
        CHECK(SUCCEEDED(device->CreateCommandQueue(&queueDesc, IID_PPV_ARGS(queue.GetAddressOf()))));
        CHECK(SUCCEEDED(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(allocator.GetAddressOf()))));
        CHECK(SUCCEEDED(device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, allocator.Get(), nullptr,
            IID_PPV_ARGS(list.GetAddressOf()))));
        CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(fence.GetAddressOf()))));
        D3D12_TEXTURE_COPY_LOCATION placed{}, texture{};
        placed.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
        placed.PlacedFootprint = footprint;
        texture.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
        for (unsigned slot : {n3::fallback, n3::output}) {
            placed.pResource = slot == n3::fallback ? fallbackUpload.Get() : dirtyUpload.Get();
            texture.pResource = retained[slot].Get();
            list->CopyTextureRegion(&texture, 0, 0, 0, &placed, nullptr);
            recordBarrier(*list.Get(), *texture.pResource, D3D12_RESOURCE_STATE_COPY_DEST,
                slot == n3::output ? D3D12_RESOURCE_STATE_UNORDERED_ACCESS : D3D12_RESOURCE_STATE_COPY_SOURCE);
        }
        x.active.allocated = phase != 0;
        WarpCopySink sink{x.frame, *list.Get(), retained, phase == 2 ? "E!" : "E"};
        const auto outcome = n3::execute(x.frame, x.active, sink);
        CHECK(outcome.outcome == (phase == 2 ? GLX_RR_OUTCOME_NOT_SUBMITTED : GLX_RR_OUTCOME_SPATIAL_FALLBACK));
        CHECK(outcome.code == (phase == 1 ? GLX_RR_E_STREAMLINE : GLX_RR_E_DEVICE));
        CHECK(sink.log == (phase == 0 ? fallbackCopy : phase == 1 ? stages + fallbackCopy : stages + restored));
        CHECK(sink.outputState == D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        recordBarrier(*list.Get(), *retained[n3::output].Get(), sink.outputState, D3D12_RESOURCE_STATE_COPY_SOURCE);
        placed.pResource = readback.Get();
        texture.pResource = retained[n3::output].Get();
        list->CopyTextureRegion(&placed, 0, 0, 0, &texture, nullptr);
        CHECK(SUCCEEDED(list->Close()));
        ID3D12CommandList* lists[] = {list.Get()};
        queue->ExecuteCommandLists(1, lists);
        CHECK(SUCCEEDED(queue->Signal(fence.Get(), 1)));
        const auto event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        CHECK(event);
        CHECK(SUCCEEDED(fence->SetEventOnCompletion(1, event)));
        const auto waited = WaitForSingleObject(event, 5000);
        CloseHandle(event);
        CHECK(waited == WAIT_OBJECT_0 && fence->GetCompletedValue() == 1 && SUCCEEDED(device->GetDeviceRemovedReason()));
        const D3D12_RANGE readRange{0, static_cast<SIZE_T>(total)}, noWrites{0, 0};
        void* mapped{};
        CHECK(SUCCEEDED(readback->Map(0, &readRange, &mapped)));
        for (unsigned y = 0; y < rows; ++y) {
            const auto row = reinterpret_cast<const uint32_t*>(static_cast<const unsigned char*>(mapped) + footprint.Offset + y * footprint.Footprint.RowPitch);
            for (unsigned i = 0; i < v.outputWidth * words; ++i)
                CHECK(row[i] == (phase == 2 ? sentinel : pixelWord(i / words, y, i % words)));
        }
        readback->Unmap(0, &noWrites);
        std::printf("WARP format=%u phase=%u pixels=%u rowBytes=%llu pitch=%u fence=1 trace=%s\n", format, phase,
            v.outputWidth * v.outputHeight, static_cast<unsigned long long>(rowBytes), footprint.Footprint.RowPitch, sink.log.c_str());
    }
}
#endif
}
int main(int argc, char** argv) {
    if (argc == 2 && !std::strcmp(argv[1], "--editor-budget")) {
        editorRunBudget();
        return 0;
    }
    if (argc == 2 && !std::strcmp(argv[1], "--queue")) {
        submissionRing();
        bootstrapPair();
        return 0;
    }
#ifdef GLX_RR_N3_WARP_TESTS
    if (argc == 2 && !std::strcmp(argv[1], "--warp-barrier-evidence")) {
        warpBarrierMismatchEvidence();
        return 0;
    }
    if (argc == 2 && !std::strcmp(argv[1], "--warp-queue")) {
        warpQueueLifetimes();
        return 0;
    }
    if (argc == 2 && !std::strcmp(argv[1], "--warp-registered-generation")) {
        warpRegisteredGeneration();
        return 0;
    }
    if (argc == 2 && !std::strcmp(argv[1], "--warp-resource-registration-abi")) {
        warpResourceRegistrationAbi();
        return 0;
    }
    if (argc == 2 && !std::strcmp(argv[1], "--warp-generation-host")) {
        warpGenerationHost();
        return 0;
    }
    if (argc == 2 && !std::strcmp(argv[1], "--warp-ordered-release")) {
        warpOrderedRelease();
        return 0;
    }
    if (argc == 2 && !std::strcmp(argv[1], "--warp-device-removal")) {
        warpDeviceRemoval();
        return 0;
    }
    if (argc == 2 && !std::strcmp(argv[1], "--warp-resources")) {
        warpResources();
        return 0;
    }
    if (argc == 2 && !std::strcmp(argv[1], "--warp-fallback")) {
        warpFallback();
        return 0;
    }
#endif
    CHECK(argc == 1);
    success(); failures(); allocationRestoreFailureRequiresRelease(); executionFailureRequiresRelease(); invalidInputs(); disconnectedABI();
    std::puts("N3 offline mock only: binding, order, restore, fallback and disconnected ABI passed");
}

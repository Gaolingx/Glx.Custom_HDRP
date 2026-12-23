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

void warpDeviceRemoval()
{
    auto device = warpDevice();
    ComPtr<ID3D12Device5> removable;
    CHECK(SUCCEEDED(device.As(&removable)));
    ComPtr<ID3D12Fence> gate, completion;
    CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(gate.GetAddressOf()))));
    CHECK(SUCCEEDED(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(completion.GetAddressOf()))));
    ComPtr<ID3D12CommandQueue> queue;
    const D3D12_COMMAND_QUEUE_DESC desc{};
    CHECK(SUCCEEDED(device->CreateCommandQueue(&desc, IID_PPV_ARGS(queue.GetAddressOf()))));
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
    CHECK(completion->GetCompletedValue() == 0 && ring.reclaim() == GLX_RR_OK && !ring.drained());
    GlxRRExecutionOutcome outcome{};
    int32_t failure{};
    CHECK(ring.query(recorded, outcome, failure) == GLX_RR_OK && outcome == GLX_RR_OUTCOME_SUCCESS);
    CHECK(ring.query(emitted, outcome, failure) == GLX_RR_E_PENDING && outcome == GLX_RR_OUTCOME_QUEUED);

    removable->RemoveDevice();
    const auto reason = device->GetDeviceRemovedReason();
    const auto completed = completion->GetCompletedValue();
    std::printf("WARP removed device HRESULT=0x%08lx, fence target=2 completed=%llu\n",
        static_cast<unsigned long>(reason), static_cast<unsigned long long>(completed));
    CHECK(FAILED(reason) && completed == UINT64_MAX);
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
    if (argc == 2 && !std::strcmp(argv[1], "--queue")) {
        submissionRing();
        bootstrapPair();
        return 0;
    }
#ifdef GLX_RR_N3_WARP_TESTS
    if (argc == 2 && !std::strcmp(argv[1], "--warp-queue")) {
        warpQueueLifetimes();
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

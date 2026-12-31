// Check the closed DLL exports separately from the CPU-only helpers included
// here. Mock replies, logical viewport IDs and prepared tickets live only in this executable.
#define GLX_SR_TEST_MAPPINGS_ONLY
#include "GlxDLSSSR.cpp"
#undef GLX_SR_TEST_MAPPINGS_ONLY

#include <cstddef>
#include <cstdio>
#include <cstdlib>
#include <type_traits>

#define LAYOUT(T, S) static_assert(sizeof(T) == S && std::is_standard_layout_v<T> && std::is_trivial_v<T>)
#define OFFSET(T, M, O) static_assert(offsetof(T, M) == O)

// DESIGN §12.2, checked against the shipping header, not redeclared fixtures.
LAYOUT(SrHeaderV1, 8);
OFFSET(SrHeaderV1, structSize, 0); OFFSET(SrHeaderV1, abiVersion, 4);
LAYOUT(SrSessionOpenV1, 96);
OFFSET(SrSessionOpenV1, header, 0); OFFSET(SrSessionOpenV1, profileMask, 8); OFFSET(SrSessionOpenV1, hostScope, 12);
OFFSET(SrSessionOpenV1, adapterLuid, 16); OFFSET(SrSessionOpenV1, deviceGeneration, 24); OFFSET(SrSessionOpenV1, runtimeRoot, 32);
OFFSET(SrSessionOpenV1, runtimeRootBytes, 40); OFFSET(SrSessionOpenV1, authorizationRefBytes, 44); OFFSET(SrSessionOpenV1, authorizationRef, 48);
OFFSET(SrSessionOpenV1, runtimeSetDigest, 56); OFFSET(SrSessionOpenV1, appId, 88); OFFSET(SrSessionOpenV1, reserved, 92);
LAYOUT(SrSessionStateV1, 32);
OFFSET(SrSessionStateV1, header, 0); OFFSET(SrSessionStateV1, sessionGeneration, 8); OFFSET(SrSessionStateV1, deviceGeneration, 16);
OFFSET(SrSessionStateV1, enabledMask, 24); OFFSET(SrSessionStateV1, hostScope, 28);
LAYOUT(SrSupportV1, 40);
OFFSET(SrSupportV1, header, 0); OFFSET(SrSupportV1, sessionGeneration, 8); OFFSET(SrSupportV1, featureKind, 16);
OFFSET(SrSupportV1, availability, 20); OFFSET(SrSupportV1, reasonCode, 24); OFFSET(SrSupportV1, sdkMajor, 28);
OFFSET(SrSupportV1, sdkMinor, 32); OFFSET(SrSupportV1, sdkPatch, 36);
LAYOUT(SrOptionsV1, 48);
OFFSET(SrOptionsV1, header, 0); OFFSET(SrOptionsV1, optionsRevision, 8); OFFSET(SrOptionsV1, quality, 16); OFFSET(SrOptionsV1, preset, 20);
OFFSET(SrOptionsV1, outputWidth, 24); OFFSET(SrOptionsV1, outputHeight, 28); OFFSET(SrOptionsV1, colorHdr, 32);
OFFSET(SrOptionsV1, alphaUpscaling, 36); OFFSET(SrOptionsV1, exposurePolicy, 40); OFFSET(SrOptionsV1, reserved, 44);
LAYOUT(SrOptimalV1, 32);
OFFSET(SrOptimalV1, header, 0); OFFSET(SrOptimalV1, optimalWidth, 8); OFFSET(SrOptimalV1, optimalHeight, 12);
OFFSET(SrOptimalV1, minWidth, 16); OFFSET(SrOptimalV1, minHeight, 20); OFFSET(SrOptimalV1, maxWidth, 24); OFFSET(SrOptimalV1, maxHeight, 28);
LAYOUT(SrKeyV1, 48);
OFFSET(SrKeyV1, header, 0); OFFSET(SrKeyV1, sessionGeneration, 8); OFFSET(SrKeyV1, deviceGeneration, 16);
OFFSET(SrKeyV1, resourceGeneration, 24); OFFSET(SrKeyV1, cameraId, 32); OFFSET(SrKeyV1, viewId, 36);
OFFSET(SrKeyV1, viewportId, 40); OFFSET(SrKeyV1, featureKind, 44);
LAYOUT(SrConstantsV1, 352);
OFFSET(SrConstantsV1, cameraViewToClip, 0); OFFSET(SrConstantsV1, clipToCameraView, 64);
OFFSET(SrConstantsV1, clipToPrevClip, 128); OFFSET(SrConstantsV1, prevClipToClip, 192);
OFFSET(SrConstantsV1, jitterOffset, 256); OFFSET(SrConstantsV1, mvecScale, 264); OFFSET(SrConstantsV1, cameraPos, 272);
OFFSET(SrConstantsV1, cameraUp, 284); OFFSET(SrConstantsV1, cameraRight, 296); OFFSET(SrConstantsV1, cameraForward, 308);
OFFSET(SrConstantsV1, cameraNear, 320); OFFSET(SrConstantsV1, cameraFar, 324); OFFSET(SrConstantsV1, cameraFov, 328);
OFFSET(SrConstantsV1, cameraAspect, 332); OFFSET(SrConstantsV1, cameraPinholeOffset, 336);
OFFSET(SrConstantsV1, flags, 344); OFFSET(SrConstantsV1, motionVectorsInvalidValue, 348);
LAYOUT(SrResourceV1, 72);
OFFSET(SrResourceV1, nativeResource, 0); OFFSET(SrResourceV1, resourceGeneration, 8);
OFFSET(SrResourceV1, semantic, 16); OFFSET(SrResourceV1, present, 20);
OFFSET(SrResourceV1, allocationWidth, 24); OFFSET(SrResourceV1, allocationHeight, 28);
OFFSET(SrResourceV1, x, 32); OFFSET(SrResourceV1, y, 36); OFFSET(SrResourceV1, width, 40); OFFSET(SrResourceV1, height, 44);
OFFSET(SrResourceV1, logicalDxgi, 48); OFFSET(SrResourceV1, backingDxgi, 52); OFFSET(SrResourceV1, subresource, 56);
OFFSET(SrResourceV1, entryState, 60); OFFSET(SrResourceV1, lifecycle, 64); OFFSET(SrResourceV1, viewProofId, 68);
LAYOUT(SrFrameV1, 920);
OFFSET(SrFrameV1, header, 0); OFFSET(SrFrameV1, key, 8); OFFSET(SrFrameV1, hostFrameId, 56);
OFFSET(SrFrameV1, requestRevision, 64); OFFSET(SrFrameV1, sdkFrameIndex, 72); OFFSET(SrFrameV1, fallbackPolicy, 76);
OFFSET(SrFrameV1, options, 80); OFFSET(SrFrameV1, constants, 128); OFFSET(SrFrameV1, preExposure, 480);
OFFSET(SrFrameV1, exposureScale, 484); OFFSET(SrFrameV1, resources, 488);
OFFSET(SrFrameV1, resources[0], 488); OFFSET(SrFrameV1, resources[1], 560); OFFSET(SrFrameV1, resources[2], 632);
OFFSET(SrFrameV1, resources[3], 704); OFFSET(SrFrameV1, resources[4], 776); OFFSET(SrFrameV1, resources[5], 848);
static_assert(std::is_same_v<decltype(SrFrameV1::resources), SrResourceV1[6]>);
LAYOUT(SrBatchV1, 80);
OFFSET(SrBatchV1, header, 0); OFFSET(SrBatchV1, key, 8); OFFSET(SrBatchV1, hostFrameId, 56);
OFFSET(SrBatchV1, batchId, 64); OFFSET(SrBatchV1, dispatchTicket, 72); OFFSET(SrBatchV1, opMask, 76);
LAYOUT(SrDispatchV1, 32);
OFFSET(SrDispatchV1, header, 0); OFFSET(SrDispatchV1, sessionGeneration, 8); OFFSET(SrDispatchV1, deviceGeneration, 16);
OFFSET(SrDispatchV1, dispatchTicket, 24); OFFSET(SrDispatchV1, eventKind, 28);
LAYOUT(SrResultV1, 72);
OFFSET(SrResultV1, header, 0); OFFSET(SrResultV1, batchId, 8); OFFSET(SrResultV1, hostFrameId, 16);
OFFSET(SrResultV1, dispatchTicket, 24); OFFSET(SrResultV1, outcome, 28); OFFSET(SrResultV1, handoff, 32);
OFFSET(SrResultV1, disposition, 36); OFFSET(SrResultV1, sdkResult, 40); OFFSET(SrResultV1, sdkObservation, 44);
OFFSET(SrResultV1, failureCode, 48); OFFSET(SrResultV1, reserved, 52);
OFFSET(SrResultV1, fenceTarget, 56); OFFSET(SrResultV1, fenceObserved, 64);
LAYOUT(SrReceiptV1, 88);
OFFSET(SrReceiptV1, header, 0); OFFSET(SrReceiptV1, key, 8); OFFSET(SrReceiptV1, releaseTicket, 56);
OFFSET(SrReceiptV1, reserved, 60); OFFSET(SrReceiptV1, lastWorkTarget, 64);
OFFSET(SrReceiptV1, releaseTarget, 72); OFFSET(SrReceiptV1, completed, 80);
LAYOUT(SrCloseV1, 48);
OFFSET(SrCloseV1, header, 0); OFFSET(SrCloseV1, sessionGeneration, 8); OFFSET(SrCloseV1, deviceGeneration, 16);
OFFSET(SrCloseV1, closeTicket, 24); OFFSET(SrCloseV1, stopStatus, 28); OFFSET(SrCloseV1, fenceTarget, 32);
OFFSET(SrCloseV1, fenceObserved, 40);
#undef OFFSET
#undef LAYOUT

namespace {
unsigned checks = 0;
#define CHECK(expr) do { ++checks; if (!(expr)) { std::fprintf(stderr, "%d: %s\n", __LINE__, #expr); std::exit(1); } } while (false)

template<class T>
T pod()
{
    T value;
    std::memset(&value, 0, sizeof(value));
    value.header = {sizeof(T), 1};
    return value;
}

template<class T, class Call>
void expectUnchanged(T& output, uint32_t expected, Call call)
{
    unsigned char before[sizeof(T)];
    std::memcpy(before, &output, sizeof(output));
    CHECK(call() == expected);
    CHECK(std::memcmp(before, &output, sizeof(output)) == 0);
}

SrOptionsV1 options()
{
    auto value = pod<SrOptionsV1>();
    value.optionsRevision = 1;
    value.outputWidth = 1920;
    value.outputHeight = 1080;
    return value;
}

SrKeyV1 key()
{
    auto value = pod<SrKeyV1>();
    value.sessionGeneration = 1;
    value.deviceGeneration = 2;
    value.resourceGeneration = 3;
    value.cameraId = -17;
    value.viewportId = 4;
    value.featureKind = GLX_SR_FEATURE_SR;
    return value;
}

void sessionAndKeys()
{
    auto open = pod<SrSessionOpenV1>();
    open.profileMask = GLX_SR_PROFILE_SR_ONLY;
    open.hostScope = GLX_SR_SCOPE_SYNTHETIC;
    open.deviceGeneration = 2;
    open.adapterLuid = 17;
    open.appId = 18;
    std::memset(open.runtimeSetDigest, 0x55, sizeof(open.runtimeSetDigest));
    constexpr char root[] = {'E', ':', '/', '\xC3', '\xA9'};
    constexpr char auth[] = {'r', 'e', 'f'};
    open.runtimeRoot = root;
    open.runtimeRootBytes = sizeof(root);
    open.authorizationRef = auth;
    open.authorizationRefBytes = sizeof(auth);
    auto state = pod<SrSessionStateV1>();
    const auto openCall = [&] { return glx_sr_session_open_v1(&open, &state); };
    expectUnchanged(state, GLX_SR_UNAVAILABLE, openCall);
    open.profileMask = GLX_SR_PROFILE_JOINT;
    open.hostScope = GLX_SR_SCOPE_ADMITTED_PLAYER;
    expectUnchanged(state, GLX_SR_UNAVAILABLE, openCall);
    open.profileMask = GLX_SR_FEATURE_RR;
    expectUnchanged(state, GLX_SR_INVALID_ARGUMENT, openCall);
    open.profileMask = GLX_SR_PROFILE_SR_ONLY;
    open.hostScope = 5;
    expectUnchanged(state, GLX_SR_INVALID_ARGUMENT, openCall);
    open.hostScope = GLX_SR_SCOPE_SYNTHETIC;
    open.reserved = 1;
    expectUnchanged(state, GLX_SR_INVALID_ARGUMENT, openCall);
    open.reserved = 0;
    constexpr char nul[] = {'x', 0, 'y'};
    open.authorizationRef = nul;
    expectUnchanged(state, GLX_SR_INVALID_ARGUMENT, openCall);
    open.authorizationRef = auth;
    open.runtimeRootBytes = sizeof(root) - 1; // Truncated UTF-8 sequence.
    expectUnchanged(state, GLX_SR_INVALID_ARGUMENT, openCall);
    open.runtimeRootBytes = UINT32_MAX;
    expectUnchanged(state, GLX_SR_INVALID_ARGUMENT, openCall);
    open.runtimeRootBytes = sizeof(root);
    --open.header.structSize;
    expectUnchanged(state, GLX_SR_INVALID_ARGUMENT, openCall);
    ++open.header.structSize;
    ++state.header.abiVersion;
    expectUnchanged(state, GLX_SR_INVALID_ARGUMENT, openCall);

    auto support = pod<SrSupportV1>();
    expectUnchanged(support, GLX_SR_INVALID_ARGUMENT, [&] { return glx_sr_query_support_v1(1, GLX_SR_FEATURE_RR, &support); });
    expectUnchanged(support, GLX_SR_INVALID_ARGUMENT, [&] { return glx_sr_query_support_v1(0, GLX_SR_FEATURE_SR, &support); });
    expectUnchanged(support, GLX_SR_NOT_INITIALIZED, [&] { return glx_sr_query_support_v1(1, GLX_SR_FEATURE_SR, &support); });

    auto input = key();
    auto result = pod<SrKeyV1>();
    const auto reserve = [&] { return glx_sr_reserve_viewport_v1(&input, &result); };
    expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, reserve);
    input.viewportId = 0;
    expectUnchanged(result, GLX_SR_NOT_INITIALIZED, reserve);
    CHECK(glx_sr_begin_retirement_v1(&input) == GLX_SR_INVALID_ARGUMENT);
    input.featureKind = GLX_SR_FEATURE_RR;
    expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, reserve);
    input.featureKind = GLX_SR_FEATURE_SR;
    for (auto field : {&SrKeyV1::sessionGeneration, &SrKeyV1::deviceGeneration, &SrKeyV1::resourceGeneration}) {
        const auto saved = input.*field;
        input.*field = 0;
        expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, reserve);
        input.*field = saved;
    }
    ++input.header.abiVersion;
    expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, reserve);
}

SrFrameV1 frame()
{
    auto f = pod<SrFrameV1>();
    f.key = key();
    f.options = options();
    f.hostFrameId = 17;
    f.requestRevision = 1;
    f.fallbackPolicy = GLX_SR_FALLBACK_FULL_OUTPUT_SPATIAL_IF_SAFE;
    f.preExposure = f.exposureScale = 1.f;
    for (uint32_t i = 0; i < 6; ++i) {
        auto& r = f.resources[i];
        r.semantic = i + 1;
        if (i >= 4) continue;
        // Opaque integer tokens, deliberately not valid resource pointers.
        r.nativeResource = i + 1;
        r.resourceGeneration = f.key.resourceGeneration;
        r.present = 1;
        r.width = i == 1 ? 1920 : 1280;
        r.height = i == 1 ? 1080 : 720;
        r.x = 3;
        r.y = 2;
        r.allocationWidth = r.width + r.x;
        r.allocationHeight = r.height + r.y;
        r.logicalDxgi = r.backingDxgi = DXGI_FORMAT_R16G16B16A16_FLOAT;
        r.viewProofId = 42;
        r.lifecycle = GLX_SR_LIFETIME_UNTIL_EVALUATE;
    }
    return f;
}

void frameValidation()
{
    auto f = frame();
    auto b = pod<SrBatchV1>();
    const auto prepare = [&] { return glx_sr_prepare_frame_v1(&f, &b); };
    expectUnchanged(b, GLX_SR_NOT_INITIALIZED, prepare);
    const auto reject = [&](auto mutate, uint32_t expected = GLX_SR_INVALID_ARGUMENT) {
        f = frame();
        mutate(f);
        expectUnchanged(b, expected, prepare);
    };
    reject([](auto& f) { ++f.header.structSize; });
    reject([](auto& f) { ++f.key.header.abiVersion; });
    reject([](auto& f) { --f.options.header.structSize; });
    reject([](auto& f) { f.key.featureKind = GLX_SR_FEATURE_RR; });
    reject([](auto& f) { f.key.viewportId = 0; });
    reject([](auto& f) { f.fallbackPolicy = 0; });
    reject([](auto& f) { f.constants.flags = 1 << 6; });
    reject([](auto& f) { f.constants.cameraViewToClip[15] = std::numeric_limits<float>::infinity(); });
    reject([](auto& f) { f.exposureScale = 0.f; });
    reject([](auto& f) { f.resources[2].semantic = GLX_SR_RESOURCE_OUTPUT_COLOR; });
    reject([](auto& f) { f.resources[2].present = 0; });
    reject([](auto& f) { f.resources[2].present = 2; });
    reject([](auto& f) { f.resources[3].nativeResource = 0; });
    reject([](auto& f) { ++f.resources[3].resourceGeneration; }, GLX_SR_STALE_IDENTITY);
    reject([](auto& f) { f.resources[3].width = 0; });
    reject([](auto& f) { f.resources[0].x = UINT32_MAX - 3; f.resources[0].allocationWidth = UINT32_MAX; });
    reject([](auto& f) { f.resources[0].y = UINT32_MAX - 3; f.resources[0].allocationHeight = UINT32_MAX; });
    reject([](auto& f) { --f.resources[2].height; });
    reject([](auto& f) { --f.resources[1].width; });
    reject([](auto& f) { f.resources[0].logicalDxgi = DXGI_FORMAT_UNKNOWN; });
    reject([](auto& f) { f.resources[0].backingDxgi = 116; });
    reject([](auto& f) { f.resources[0].entryState = UINT32_MAX; });
    reject([](auto& f) { f.resources[0].entryState = 0x80000000u; });
    reject([](auto& f) { f.resources[0].entryState = D3D12_RESOURCE_STATE_COPY_SOURCE | D3D12_RESOURCE_STATE_COPY_DEST; });
    reject([](auto& f) { f.resources[0].subresource = UINT32_MAX; });
    reject([](auto& f) { f.resources[0].lifecycle = 3; });
    reject([](auto& f) { f.resources[0].viewProofId = 0; });
    reject([](auto& f) { f.resources[5].nativeResource = 0x1234; });
    reject([](auto& f) { f.resources[1].nativeResource = f.resources[0].nativeResource; });
    reject([](auto& f) { f.options.quality = GLX_SR_QUALITY_DLAA; });
    reject([](auto& f) { f.options.exposurePolicy = GLX_SR_EXPOSURE_EXTERNAL_TEXTURE; });
    f = frame();
    auto& exposure = f.resources[4];
    exposure = f.resources[0];
    exposure.semantic = GLX_SR_RESOURCE_EXPOSURE;
    exposure.nativeResource = 5;
    exposure.width = exposure.height = 1;
    expectUnchanged(b, GLX_SR_INVALID_ARGUMENT, prepare);
    f.options.exposurePolicy = GLX_SR_EXPOSURE_EXTERNAL_TEXTURE;
    expectUnchanged(b, GLX_SR_NOT_INITIALIZED, prepare);
    ++exposure.width;
    expectUnchanged(b, GLX_SR_INVALID_ARGUMENT, prepare);
}

void optimalValidation()
{
    auto input = options();
    auto result = pod<SrOptimalV1>();
    const auto get = [&] { return glx_sr_get_optimal_settings_v1(1, &input, &result); };
    expectUnchanged(result, GLX_SR_NOT_INITIALIZED, get);
    for (auto field : {&SrOptionsV1::quality, &SrOptionsV1::preset, &SrOptionsV1::colorHdr,
            &SrOptionsV1::alphaUpscaling, &SrOptionsV1::exposurePolicy, &SrOptionsV1::reserved,
            &SrOptionsV1::outputWidth, &SrOptionsV1::outputHeight}) {
        input = options();
        input.*field = UINT32_MAX;
        expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, get);
    }
    input = options();
    input.outputWidth = 0;
    expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, get);
    input.outputWidth = 1920;
    using Mode = sl::DLSSMode;
    using Preset = sl::DLSSPreset;
    const Mode modes[] = {Mode::eMaxPerformance, Mode::eBalanced, Mode::eMaxQuality, Mode::eUltraPerformance, Mode::eDLAA};
    const Preset presets[] = {Preset::eDefault, Preset::ePresetJ, Preset::ePresetK, Preset::ePresetL, Preset::ePresetM};
    const auto slots = {&sl::DLSSOptions::performancePreset, &sl::DLSSOptions::balancedPreset,
        &sl::DLSSOptions::qualityPreset, &sl::DLSSOptions::ultraPerformancePreset,
        &sl::DLSSOptions::dlaaPreset, &sl::DLSSOptions::ultraQualityPreset};
    for (uint32_t quality = 0; quality < 5; ++quality) {
        for (uint32_t preset = 0; preset < 5; ++preset) {
            input.quality = quality;
            input.preset = preset;
            input.colorHdr = input.alphaUpscaling = preset & 1;
            input.exposurePolicy = preset & 1;
            sl::DLSSOptions sdk{};
            CHECK(mapOptimalOptions(input, sdk));
            CHECK(sdk.mode == modes[quality] && sdk.outputWidth == 1920 && sdk.outputHeight == 1080);
            CHECK(sdk.colorBuffersHDR == (input.colorHdr ? sl::Boolean::eTrue : sl::Boolean::eFalse));
            CHECK(sdk.alphaUpscalingEnabled == (input.alphaUpscaling ? sl::Boolean::eTrue : sl::Boolean::eFalse));
            CHECK(sdk.useAutoExposure == (input.exposurePolicy ? sl::Boolean::eFalse : sl::Boolean::eTrue));
            uint32_t i = 0;
            for (const auto slot : slots) CHECK(sdk.*slot == (i++ == quality ? presets[preset] : Preset::eDefault));
            expectUnchanged(result, GLX_SR_NOT_INITIALIZED, get); // A mapped preset never admits a host.
        }
    }
    input.preset = 10; // Raw SDK J is not a valid ABI preset.
    expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, get);
    sl::DLSSOptions sdk{};
    CHECK(!mapOptimalOptions(input, sdk) && sdk.mode == Mode::eOff);
    input = options();
    sl::DLSSOptimalSettings fixture{}; // Illustrative numbers, not reported SDK capabilities.
    fixture.optimalRenderWidth = 1280;
    fixture.optimalRenderHeight = 720;
    fixture.renderWidthMin = 800;
    fixture.renderHeightMin = 450;
    fixture.renderWidthMax = 1440;
    fixture.renderHeightMax = 810;
    CHECK(mapOptimalResult(fixture, input, result));
    CHECK(result.optimalWidth == 1280 && result.optimalHeight == 720 && result.minWidth == 800 &&
        result.minHeight == 450 && result.maxWidth == 1440 && result.maxHeight == 810);
    const auto rejectResult = [&] { return mapOptimalResult(fixture, input, result) ? GLX_SR_OK : GLX_SR_INVALID_ARGUMENT; };
    fixture.renderWidthMin = 0;
    expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, rejectResult);
    fixture.renderWidthMin = 1281;
    expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, rejectResult);
    fixture.renderWidthMin = 800;
    fixture.renderHeightMax = 1081;
    expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, rejectResult);
    fixture.renderHeightMax = 810;
    input.quality = GLX_SR_QUALITY_DLAA;
    fixture.optimalRenderWidth = fixture.renderWidthMax = input.outputWidth;
    fixture.optimalRenderHeight = fixture.renderHeightMax = input.outputHeight;
    CHECK(mapOptimalResult(fixture, input, result));
    fixture.optimalRenderWidth = fixture.renderWidthMax + 1;
    expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, rejectResult);
}

void mockPreparation()
{
    // Only local PODs and fabricated replies; not a host, session or dispatch queue.
    using Result = sl::Result;
    const auto expectedKey = key();
    const auto session = expectedKey.sessionGeneration;
    const sl::Version version{2, 14, 16};
    auto support = pod<SrSupportV1>();
    const auto query = [&](uint64_t generation, uint32_t feature, Result reply) {
        return mapSupportReply(generation, feature, &support, session, reply, version);
    };
    CHECK(query(session, GLX_SR_FEATURE_SR, Result::eErrorFeatureNotSupported) == GLX_SR_OK);
    CHECK(support.availability == GLX_SR_AVAILABILITY_UNSUPPORTED &&
        support.reasonCode == static_cast<uint32_t>(Result::eErrorFeatureNotSupported));
    expectUnchanged(support, GLX_SR_SDK_ERROR, [&] { return query(session, GLX_SR_FEATURE_SR, Result::eErrorIO); });
    expectUnchanged(support, GLX_SR_STALE_IDENTITY, [&] { return query(session + 1, GLX_SR_FEATURE_SR, Result::eOk); });
    expectUnchanged(support, GLX_SR_INVALID_ARGUMENT, [&] { return query(session, GLX_SR_FEATURE_RR, Result::eOk); });
    CHECK(query(session, GLX_SR_FEATURE_SR, Result::eOk) == GLX_SR_OK);
    CHECK(hasHeader(&support) && support.sessionGeneration == session && support.featureKind == GLX_SR_FEATURE_SR &&
        support.availability == GLX_SR_AVAILABILITY_AVAILABLE && support.reasonCode == 0 &&
        support.sdkMajor == 2 && support.sdkMinor == 14 && support.sdkPatch == 16);

    auto input = options();
    input.quality = GLX_SR_QUALITY_QUALITY;
    auto optimal = pod<SrOptimalV1>();
    sl::DLSSOptimalSettings reply{};
    reply.optimalRenderWidth = 1280;
    reply.optimalRenderHeight = 720;
    reply.renderWidthMin = 960;
    reply.renderHeightMin = 540;
    reply.renderWidthMax = 1440;
    reply.renderHeightMax = 810;
    const auto getOptimal = [&](uint64_t generation, Result status) {
        if (!validOptimalQuery(generation, &input, &optimal)) return GLX_SR_INVALID_ARGUMENT;
        if (generation != session) return GLX_SR_STALE_IDENTITY;
        sl::DLSSOptions mapped{};
        CHECK(mapOptimalOptions(input, mapped));
        CHECK(mapped.mode == sl::DLSSMode::eMaxQuality && mapped.outputWidth == 1920 && mapped.outputHeight == 1080);
        return mapOptimalReply(status, reply, input, optimal);
    };
    expectUnchanged(optimal, GLX_SR_STALE_IDENTITY, [&] { return getOptimal(session + 1, Result::eOk); });
    expectUnchanged(optimal, GLX_SR_SDK_ERROR, [&] { return getOptimal(session, Result::eErrorIO); });
    reply.renderWidthMax = 1921;
    expectUnchanged(optimal, GLX_SR_SDK_ERROR, [&] { return getOptimal(session, Result::eOk); });
    reply.renderWidthMax = 1440;
    CHECK(getOptimal(support.sessionGeneration, Result::eOk) == GLX_SR_OK);
    CHECK(hasHeader(&optimal) && optimal.optimalWidth == 1280 && optimal.optimalHeight == 720 &&
        optimal.minWidth == 960 && optimal.minHeight == 540 && optimal.maxWidth == 1440 && optimal.maxHeight == 810);

    auto request = expectedKey;
    request.sessionGeneration = support.sessionGeneration;
    request.viewportId = 0;
    auto reserved = pod<SrKeyV1>();
    const auto reserve = [&](uint32_t id) {
        return composeReservation(&request, &reserved, session, expectedKey.deviceGeneration, id);
    };
    ++request.deviceGeneration;
    expectUnchanged(reserved, GLX_SR_STALE_IDENTITY, [&] { return reserve(expectedKey.viewportId); });
    --request.deviceGeneration;
    expectUnchanged(reserved, GLX_SR_INTERNAL, [&] { return reserve(0); });
    CHECK(reserve(expectedKey.viewportId) == GLX_SR_OK);
    CHECK(hasHeader(&reserved) && sameKey(reserved, expectedKey));
    expectUnchanged(reserved, GLX_SR_NOT_INITIALIZED, [&] { return glx_sr_reserve_viewport_v1(&request, &reserved); });

    auto f = frame();
    f.key = reserved;
    f.options = input;
    for (uint32_t slot : {0u, 2u, 3u}) {
        auto& resource = f.resources[slot];
        resource.width = optimal.optimalWidth;
        resource.height = optimal.optimalHeight;
        resource.allocationWidth = resource.x + resource.width;
        resource.allocationHeight = resource.y + resource.height;
    }
    f.sdkFrameIndex = 42;
    auto batch = pod<SrBatchV1>();
    CHECK(composeFirstFrameBatch(&f, &batch, reserved, nullptr, 9, 5) == GLX_SR_OK);
    CHECK(validBatch(&batch) && sameKey(batch.key, reserved) && batch.hostFrameId == f.hostFrameId &&
        batch.batchId == 9 && batch.dispatchTicket == 5 && batch.opMask == 7);
    // The exact same descriptor still cannot prepare work in the shipping DLL.
    auto next = pod<SrBatchV1>();
    expectUnchanged(next, GLX_SR_NOT_INITIALIZED, [&] { return glx_sr_prepare_frame_v1(&f, &next); });

    const auto prepareNext = [&] { return composeFirstFrameBatch(&f, &next, reserved, &batch, 10, 6); };
    expectUnchanged(next, GLX_SR_BUSY, prepareNext);
    ++f.sdkFrameIndex;
    ++f.requestRevision;
    ++f.options.optionsRevision;
    expectUnchanged(next, GLX_SR_BUSY, prepareNext);

    // Cross-field-coherent descriptors for the wrong reservation are still stale.
    for (auto field : {&SrKeyV1::sessionGeneration, &SrKeyV1::deviceGeneration}) {
        ++(f.key.*field);
        expectUnchanged(next, GLX_SR_STALE_IDENTITY, prepareNext);
        --(f.key.*field);
    }
    ++f.key.resourceGeneration;
    for (auto& r : f.resources) if (r.present) r.resourceGeneration = f.key.resourceGeneration;
    expectUnchanged(next, GLX_SR_STALE_IDENTITY, prepareNext);
    f.key = reserved;
    expectUnchanged(next, GLX_SR_STALE_IDENTITY, prepareNext); // Only the resource descriptors are now stale.
    for (auto& r : f.resources) if (r.present) r.resourceGeneration = f.key.resourceGeneration;
    for (auto field : {&SrKeyV1::viewportId, &SrKeyV1::viewId}) {
        ++(f.key.*field);
        expectUnchanged(next, GLX_SR_STALE_IDENTITY, prepareNext);
        --(f.key.*field);
    }
    ++f.key.cameraId;
    expectUnchanged(next, GLX_SR_STALE_IDENTITY, prepareNext);
    f.key.featureKind = GLX_SR_FEATURE_RR;
    expectUnchanged(next, GLX_SR_INVALID_ARGUMENT, prepareNext);

    // A different camera can prepare its own first frame at the same presentation index.
    ++request.cameraId;
    CHECK(reserve(expectedKey.viewportId + 1) == GLX_SR_OK);
    f.key = reserved;
    --f.sdkFrameIndex;
    expectUnchanged(next, GLX_SR_INTERNAL, [&] { return composeFirstFrameBatch(&f, &next, reserved, &batch, 10, 0); });
    CHECK(prepareNext() == GLX_SR_OK);
    CHECK(validBatch(&next) && sameKey(next.key, reserved) && next.hostFrameId == batch.hostFrameId &&
        next.batchId == 10 && next.dispatchTicket == 6 && next.opMask == 7);
}

void noDispatchOrRetirement()
{
    void* callback = nullptr;
    int32_t scalar = -55;
    for (uint32_t kind = 1; kind <= 3; ++kind) {
        expectUnchanged(scalar, GLX_SR_UNAVAILABLE, [&] { return glx_sr_get_render_event_v1(kind, &callback, &scalar); });
        CHECK(callback == nullptr);
    }
    CHECK(glx_sr_get_render_event_v1(0, &callback, &scalar) == GLX_SR_INVALID_ARGUMENT);
    CHECK(glx_sr_get_render_event_v1(1, nullptr, &scalar) == GLX_SR_INVALID_ARGUMENT);
    auto d = pod<SrDispatchV1>();
    d.sessionGeneration = 1;
    d.deviceGeneration = 2;
    d.dispatchTicket = 5;
    d.eventKind = GLX_SR_EVENT_FRAME;
    CHECK(glx_sr_begin_handoff_v1(&d) == GLX_SR_NOT_INITIALIZED);
    CHECK(glx_sr_complete_handoff_v1(&d, GLX_SR_HANDOFF_HANDED) == GLX_SR_NOT_INITIALIZED);
    CHECK(glx_sr_complete_handoff_v1(&d, 3) == GLX_SR_INVALID_ARGUMENT);
    d.dispatchTicket = 0;
    CHECK(glx_sr_begin_handoff_v1(&d) == GLX_SR_INVALID_ARGUMENT);
    d.dispatchTicket = 5;
    d.eventKind = 4;
    CHECK(glx_sr_begin_handoff_v1(&d) == GLX_SR_INVALID_ARGUMENT);

    auto b = pod<SrBatchV1>();
    b.key = key();
    b.batchId = 9;
    b.dispatchTicket = 5;
    b.opMask = 7;
    auto result = pod<SrResultV1>();
    const auto poll = [&] { return glx_sr_get_frame_result_v1(&b, &result); };
    expectUnchanged(result, GLX_SR_NOT_INITIALIZED, poll);
    CHECK(glx_sr_cancel_unhanded_batch_v1(&b) == GLX_SR_NOT_INITIALIZED);
    b.opMask = 4;
    expectUnchanged(result, GLX_SR_NOT_INITIALIZED, poll);
    b.opMask = 3;
    expectUnchanged(result, GLX_SR_INVALID_ARGUMENT, poll);
    b.opMask = 7;
    b.key.featureKind = GLX_SR_FEATURE_RR;
    CHECK(glx_sr_cancel_unhanded_batch_v1(&b) == GLX_SR_INVALID_ARGUMENT);

    auto k = key();
    CHECK(glx_sr_begin_retirement_v1(&k) == GLX_SR_NOT_INITIALIZED);
    expectUnchanged(scalar, GLX_SR_NOT_INITIALIZED, [&] { return glx_sr_prepare_release_v1(&k, &scalar); });
    auto receipt = pod<SrReceiptV1>();
    expectUnchanged(receipt, GLX_SR_NOT_INITIALIZED, [&] { return glx_sr_get_release_receipt_v1(&k, 5, &receipt); });
    expectUnchanged(receipt, GLX_SR_INVALID_ARGUMENT, [&] { return glx_sr_get_release_receipt_v1(&k, 0, &receipt); });
    receipt.key = k;
    receipt.releaseTicket = 5;
    receipt.lastWorkTarget = 6;
    receipt.releaseTarget = receipt.completed = 7;
    CHECK(glx_sr_ack_host_retired_v1(&receipt) == GLX_SR_NOT_INITIALIZED);
    receipt.completed = UINT64_MAX;
    CHECK(glx_sr_ack_host_retired_v1(&receipt) == GLX_SR_INVALID_ARGUMENT);
    receipt.completed = 6;
    CHECK(glx_sr_ack_host_retired_v1(&receipt) == GLX_SR_INVALID_ARGUMENT);
    expectUnchanged(scalar, GLX_SR_NOT_INITIALIZED, [&] { return glx_sr_prepare_close_v1(1, 2, &scalar); });
    expectUnchanged(scalar, GLX_SR_INVALID_ARGUMENT, [&] { return glx_sr_prepare_close_v1(1, 0, &scalar); });
    auto close = pod<SrCloseV1>();
    expectUnchanged(close, GLX_SR_NOT_INITIALIZED, [&] { return glx_sr_get_close_result_v1(1, 2, 5, &close); });
    expectUnchanged(close, GLX_SR_INVALID_ARGUMENT, [&] { return glx_sr_get_close_result_v1(1, 2, -1, &close); });
}
} // namespace

int main()
{
    sessionAndKeys();
    frameValidation();
    optimalValidation();
    mockPreparation();
    noDispatchOrRetirement();
    std::printf("SR B1: 15 POD sizes, 140 offsets and 6 resource slots checked at compile time; %u runtime checks passed.\n", checks);
}

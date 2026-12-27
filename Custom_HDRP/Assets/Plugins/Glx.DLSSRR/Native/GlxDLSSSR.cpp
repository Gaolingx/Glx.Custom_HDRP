#include "GlxDLSSSR.h"

#include <Windows.h>
#include <d3d12.h>
#include <cmath>
#include <cstring>
#include <limits>
#include <sl.h>
#include <sl_dlss.h>
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
#include <dxgi1_4.h>
#include "IUnityGraphicsD3D12.h"
#include <mutex>
#include <wrl/client.h>
#endif

#if !defined(_M_X64)
#error SR-ABI-01 requires Windows x64
#endif
static_assert(sizeof(void*) == 8 && sizeof(float) == 4 && std::numeric_limits<float>::is_iec559);
static_assert(SL_VERSION_MAJOR == 2 && SL_VERSION_MINOR == 14 && SL_VERSION_PATCH == 16);

namespace {
template<class T>
bool hasHeader(const T* value) noexcept
{
    return value && value->header.structSize == sizeof(T) && value->header.abiVersion == GLX_SR_ABI_VERSION;
}

bool validOptionsFields(const SrOptionsV1& options) noexcept
{
    return options.quality <= GLX_SR_QUALITY_DLAA && options.preset <= GLX_SR_PRESET_M &&
        options.outputWidth && options.outputWidth != sl::INVALID_UINT &&
        options.outputHeight && options.outputHeight != sl::INVALID_UINT &&
        options.colorHdr <= 1 && options.alphaUpscaling <= 1 &&
        options.exposurePolicy <= GLX_SR_EXPOSURE_EXTERNAL_TEXTURE && options.reserved == 0;
}

// Type translation only. In particular a recognized diagnostic preset does not
// authorize use. Do not touch the locked header's deprecated sharpness field.
[[maybe_unused]] bool mapOptimalOptions(const SrOptionsV1& src, sl::DLSSOptions& dst) noexcept
{
    if (!hasHeader(&src) || !validOptionsFields(src)) return false;

    using Mode = sl::DLSSMode;
    using Preset = sl::DLSSPreset;
    Preset preset;
    switch (src.preset) {
    case GLX_SR_PRESET_DEFAULT: preset = Preset::eDefault; break;
    case GLX_SR_PRESET_J: preset = Preset::ePresetJ; break;
    case GLX_SR_PRESET_K: preset = Preset::ePresetK; break;
    case GLX_SR_PRESET_L: preset = Preset::ePresetL; break;
    case GLX_SR_PRESET_M: preset = Preset::ePresetM; break;
    default: return false;
    }

    sl::DLSSOptions mapped{};
    switch (src.quality) {
    case GLX_SR_QUALITY_PERFORMANCE: mapped.mode = Mode::eMaxPerformance; mapped.performancePreset = preset; break;
    case GLX_SR_QUALITY_BALANCED: mapped.mode = Mode::eBalanced; mapped.balancedPreset = preset; break;
    case GLX_SR_QUALITY_QUALITY: mapped.mode = Mode::eMaxQuality; mapped.qualityPreset = preset; break;
    case GLX_SR_QUALITY_ULTRA_PERFORMANCE: mapped.mode = Mode::eUltraPerformance; mapped.ultraPerformancePreset = preset; break;
    case GLX_SR_QUALITY_DLAA: mapped.mode = Mode::eDLAA; mapped.dlaaPreset = preset; break;
    default: return false;
    }
    mapped.outputWidth = src.outputWidth;
    mapped.outputHeight = src.outputHeight;
    mapped.colorBuffersHDR = src.colorHdr ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    mapped.alphaUpscalingEnabled = src.alphaUpscaling ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    mapped.useAutoExposure = src.exposurePolicy == GLX_SR_EXPOSURE_SDK_AUTO ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    dst = mapped;
    return true;
}

[[maybe_unused]] bool mapOptimalResult(const sl::DLSSOptimalSettings& src, const SrOptionsV1& options, SrOptimalV1& dst) noexcept
{
    if (!hasHeader(&options) || !hasHeader(&dst) || !validOptionsFields(options)) return false;
    if (!src.renderWidthMin || src.renderWidthMin > src.optimalRenderWidth ||
        src.optimalRenderWidth > src.renderWidthMax || src.renderWidthMax > options.outputWidth ||
        !src.renderHeightMin || src.renderHeightMin > src.optimalRenderHeight ||
        src.optimalRenderHeight > src.renderHeightMax || src.renderHeightMax > options.outputHeight)
        return false;
    if (options.quality == GLX_SR_QUALITY_DLAA &&
        (src.renderWidthMin != options.outputWidth || src.renderHeightMin != options.outputHeight))
        return false;

    dst = {dst.header, src.optimalRenderWidth, src.optimalRenderHeight, src.renderWidthMin,
        src.renderHeightMin, src.renderWidthMax, src.renderHeightMax};
    return true;
}

bool validSupportQuery(uint64_t sessionGeneration, uint32_t featureKind, const SrSupportV1* support) noexcept
{
    return hasHeader(support) && sessionGeneration && featureKind == GLX_SR_FEATURE_SR;
}

bool validOptimalQuery(uint64_t sessionGeneration, const SrOptionsV1* options, const SrOptimalV1* optimal) noexcept
{
    return hasHeader(options) && hasHeader(optimal) && sessionGeneration && validOptionsFields(*options);
}

bool validKeyFields(const SrKeyV1& key, bool reserving = false) noexcept
{
    return key.featureKind == GLX_SR_FEATURE_SR && key.sessionGeneration && key.deviceGeneration &&
        key.resourceGeneration && (reserving ? key.viewportId == 0 : key.viewportId != 0);
}

bool validKey(const SrKeyV1* key, bool reserving = false) noexcept
{
    return hasHeader(key) && validKeyFields(*key, reserving);
}

bool validReservation(const SrKeyV1* request, const SrKeyV1* key) noexcept
{
    return hasHeader(key) && validKey(request, true);
}

constexpr uint32_t firstFrameOps = GLX_SR_OP_CREATE | GLX_SR_OP_ALLOCATE | GLX_SR_OP_EVALUATE;

bool validBatch(const SrBatchV1* batch) noexcept
{
    return hasHeader(batch) && validKey(&batch->key) && batch->dispatchTicket > 0 &&
        (batch->opMask == firstFrameOps || batch->opMask == GLX_SR_OP_EVALUATE);
}

template<size_t N>
bool finite(const float (&values)[N]) noexcept
{
    for (const auto value : values) if (!std::isfinite(value)) return false;
    return true;
}

bool validConstants(const SrConstantsV1& c) noexcept
{
    constexpr uint32_t flags = GLX_SR_DEPTH_INVERTED | GLX_SR_MV_JITTERED | GLX_SR_RESET |
        GLX_SR_CAMERA_MOTION_INCLUDED | GLX_SR_ORTHOGRAPHIC | GLX_SR_MV_3D;
    return !(c.flags & ~flags) && finite(c.cameraViewToClip) && finite(c.clipToCameraView) &&
        finite(c.clipToPrevClip) && finite(c.prevClipToClip) && finite(c.jitterOffset) &&
        finite(c.mvecScale) && finite(c.cameraPos) && finite(c.cameraUp) && finite(c.cameraRight) &&
        finite(c.cameraForward) && std::isfinite(c.cameraNear) && std::isfinite(c.cameraFar) &&
        std::isfinite(c.cameraFov) && std::isfinite(c.cameraAspect) && finite(c.cameraPinholeOffset) &&
        std::isfinite(c.motionVectorsInvalidValue);
}

bool knownDxgi(uint32_t format) noexcept
{
    // Only enum membership; this is not a typed/backing compatibility whitelist.
    constexpr uint32_t a4b4g4r4Unorm = 191; // Enum constant absent from older Windows SDKs.
    return (format >= DXGI_FORMAT_R32G32B32A32_TYPELESS && format <= DXGI_FORMAT_B4G4R4A4_UNORM) ||
        (format >= DXGI_FORMAT_P208 && format <= DXGI_FORMAT_V408) ||
        (format >= DXGI_FORMAT_SAMPLER_FEEDBACK_MIN_MIP_OPAQUE && format <= a4b4g4r4Unorm);
}

bool validEntryState(uint32_t state) noexcept
{
    constexpr uint32_t read = D3D12_RESOURCE_STATE_GENERIC_READ | D3D12_RESOURCE_STATE_DEPTH_READ |
        D3D12_RESOURCE_STATE_RESOLVE_SOURCE | D3D12_RESOURCE_STATE_VIDEO_DECODE_READ |
        D3D12_RESOURCE_STATE_VIDEO_PROCESS_READ | D3D12_RESOURCE_STATE_VIDEO_ENCODE_READ |
        D3D12_RESOURCE_STATE_SHADING_RATE_SOURCE;
    constexpr uint32_t exclusive = D3D12_RESOURCE_STATE_RENDER_TARGET | D3D12_RESOURCE_STATE_UNORDERED_ACCESS |
        D3D12_RESOURCE_STATE_DEPTH_WRITE | D3D12_RESOURCE_STATE_STREAM_OUT | D3D12_RESOURCE_STATE_COPY_DEST |
        D3D12_RESOURCE_STATE_RESOLVE_DEST | D3D12_RESOURCE_STATE_RAYTRACING_ACCELERATION_STRUCTURE |
        D3D12_RESOURCE_STATE_VIDEO_DECODE_WRITE | D3D12_RESOURCE_STATE_VIDEO_PROCESS_WRITE |
        D3D12_RESOURCE_STATE_VIDEO_ENCODE_WRITE;
    // COMMON is zero; a write state cannot be combined with another state.
    return !(state & ~(read | exclusive)) && (!(state & exclusive) || !(state & (state - 1)));
}

SrApiResult validateResource(const SrResourceV1& r, uint32_t semantic, uint64_t generation) noexcept
{
    if (r.semantic != semantic || r.present > 1) return GLX_SR_INVALID_ARGUMENT;
    if (!r.present) {
        if (semantic <= GLX_SR_RESOURCE_MOTION_VECTORS || r.nativeResource || r.resourceGeneration ||
            r.allocationWidth || r.allocationHeight || r.x || r.y || r.width || r.height ||
            r.logicalDxgi || r.backingDxgi || r.subresource || r.entryState || r.lifecycle || r.viewProofId)
            return GLX_SR_INVALID_ARGUMENT;
        return GLX_SR_OK;
    }
    if (!r.nativeResource || !r.resourceGeneration) return GLX_SR_INVALID_ARGUMENT;
    if (r.resourceGeneration != generation) return GLX_SR_STALE_IDENTITY;
    if (!r.width || !r.height || r.x >= r.allocationWidth || r.y >= r.allocationHeight ||
        r.width > r.allocationWidth - r.x || r.height > r.allocationHeight - r.y ||
        !knownDxgi(r.logicalDxgi) || !knownDxgi(r.backingDxgi) || r.subresource == UINT32_MAX ||
        !validEntryState(r.entryState) || r.lifecycle > GLX_SR_LIFETIME_UNTIL_PRESENT || !r.viewProofId)
        return GLX_SR_INVALID_ARGUMENT;
    return GLX_SR_OK;
}

SrApiResult validateFrame(const SrFrameV1& f) noexcept
{
    if (!validKey(&f.key) || !hasHeader(&f.options) || !validOptionsFields(f.options) ||
        f.fallbackPolicy != GLX_SR_FALLBACK_FULL_OUTPUT_SPATIAL_IF_SAFE || !validConstants(f.constants) ||
        !std::isfinite(f.preExposure) || f.preExposure <= 0 || !std::isfinite(f.exposureScale) || f.exposureScale <= 0)
        return GLX_SR_INVALID_ARGUMENT;

    for (uint32_t i = 0; i < 6; ++i) {
        const auto result = validateResource(f.resources[i], i + 1, f.key.resourceGeneration);
        if (result != GLX_SR_OK) return result;
    }
    const auto& input = f.resources[0];
    const auto& output = f.resources[1];
    const auto& exposure = f.resources[4];
    if (output.width != f.options.outputWidth || output.height != f.options.outputHeight ||
        input.width > output.width || input.height > output.height ||
        (f.options.quality == GLX_SR_QUALITY_DLAA && (input.width != output.width || input.height != output.height)) ||
        static_cast<bool>(exposure.present) != (f.options.exposurePolicy == GLX_SR_EXPOSURE_EXTERNAL_TEXTURE) ||
        (exposure.present && (exposure.width != 1 || exposure.height != 1)))
        return GLX_SR_INVALID_ARGUMENT;
    for (const auto& r : f.resources) {
        if (!r.present || r.semantic == GLX_SR_RESOURCE_OUTPUT_COLOR) continue;
        if (r.nativeResource == output.nativeResource) return GLX_SR_INVALID_ARGUMENT;
        if (r.semantic != GLX_SR_RESOURCE_EXPOSURE && (r.width != input.width || r.height != input.height))
            return GLX_SR_INVALID_ARGUMENT;
    }
    return GLX_SR_OK;
}

SrApiResult validatePrepareRequest(const SrFrameV1* frame, const SrBatchV1* batch) noexcept
{
    if (!hasHeader(frame) || !hasHeader(batch)) return GLX_SR_INVALID_ARGUMENT;
    return validateFrame(*frame);
}

#ifdef GLX_SR_TEST_MAPPINGS_ONLY
// Pure CPU projections of fixture replies and IDs. No mock state or success
// path is compiled into the DLL; the test executable supplies all identities.
SrApiResult mapSupportReply(uint64_t sessionGeneration, uint32_t featureKind, SrSupportV1* support,
    uint64_t expectedSession, sl::Result status, const sl::Version& version) noexcept
{
    if (!validSupportQuery(sessionGeneration, featureKind, support)) return GLX_SR_INVALID_ARGUMENT;
    if (sessionGeneration != expectedSession) return GLX_SR_STALE_IDENTITY;
    uint32_t availability;
    switch (status) {
    case sl::Result::eOk: availability = GLX_SR_AVAILABILITY_AVAILABLE; break;
    case sl::Result::eErrorFeatureNotSupported: availability = GLX_SR_AVAILABILITY_UNSUPPORTED; break;
    default: return GLX_SR_SDK_ERROR;
    }
    *support = {support->header, sessionGeneration, featureKind, availability,
        static_cast<uint32_t>(status), version.major, version.minor, version.build};
    return GLX_SR_OK;
}

SrApiResult mapOptimalReply(sl::Result status, const sl::DLSSOptimalSettings& reply,
    const SrOptionsV1& options, SrOptimalV1& optimal) noexcept
{
    return status == sl::Result::eOk && mapOptimalResult(reply, options, optimal) ? GLX_SR_OK : GLX_SR_SDK_ERROR;
}

SrApiResult composeReservation(const SrKeyV1* request, SrKeyV1* key, uint64_t expectedSession,
    uint64_t expectedDevice, uint32_t logicalId) noexcept
{
    if (!validReservation(request, key)) return GLX_SR_INVALID_ARGUMENT;
    if (request->sessionGeneration != expectedSession || request->deviceGeneration != expectedDevice)
        return GLX_SR_STALE_IDENTITY;
    if (!logicalId) return GLX_SR_INTERNAL;
    *key = *request;
    key->viewportId = logicalId;
    return GLX_SR_OK;
}

bool sameKey(const SrKeyV1& a, const SrKeyV1& b) noexcept
{
    return a.sessionGeneration == b.sessionGeneration && a.deviceGeneration == b.deviceGeneration &&
        a.resourceGeneration == b.resourceGeneration && a.cameraId == b.cameraId && a.viewId == b.viewId &&
        a.viewportId == b.viewportId && a.featureKind == b.featureKind;
}

SrApiResult composeFirstFrameBatch(const SrFrameV1* frame, SrBatchV1* batch, const SrKeyV1& reserved,
    const SrBatchV1* previous, uint64_t batchId, int32_t ticket) noexcept
{
    const auto validation = validatePrepareRequest(frame, batch);
    if (validation != GLX_SR_OK) return validation;
    const auto& key = frame->key;
    if (!sameKey(key, reserved)) return GLX_SR_STALE_IDENTITY;
    // The host frame route, not the SDK presentation index, generation or revision, prevents duplicates.
    if (previous && previous->key.cameraId == key.cameraId && previous->key.viewId == key.viewId &&
        previous->hostFrameId == frame->hostFrameId)
        return GLX_SR_BUSY;
    if (!batchId || ticket <= 0) return GLX_SR_INTERNAL;
    *batch = {batch->header, key, frame->hostFrameId, batchId, ticket, firstFrameOps};
    return GLX_SR_OK;
}
#else
bool validUtf8(const char* bytes, uint32_t count) noexcept
{
    // Counted, borrowed CPU buffers. No path lookup or authorization.
    return bytes && count && count <= static_cast<uint32_t>((std::numeric_limits<int>::max)()) &&
        !std::memchr(bytes, 0, count) &&
        MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes, static_cast<int>(count), nullptr, 0) > 0;
}

bool validEventKind(uint32_t kind) noexcept
{
    return kind >= GLX_SR_EVENT_FRAME && kind <= GLX_SR_EVENT_CLOSE;
}

bool validDispatch(const SrDispatchV1* dispatch) noexcept
{
    return hasHeader(dispatch) && dispatch->sessionGeneration && dispatch->deviceGeneration &&
        dispatch->dispatchTicket > 0 && validEventKind(dispatch->eventKind);
}
#endif
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
using Microsoft::WRL::ComPtr;
enum class Stage { idle, registering, active, draining, releasing, receipt, acked, closing, closed, fault };
struct Event {
    int32_t ticket{};
    bool entered{}, handed{}, recorded{};
    uint64_t target{};
};
std::mutex witnessMutex;
IUnityGraphicsD3D12v8* unity{};
int eventBase{-1};
uint64_t epoch{};
int32_t serial{};
Stage stage{};
SrKeyV1 key{};
UnityRenderBuffer buffer{};
ComPtr<ID3D12Resource> texture;
ComPtr<ID3D12Device> device;
ComPtr<ID3D12Fence> fence;
ID3D12CommandQueue* boundQueue{};
Event registration, frameEvent, releaseEvent, closeEvent;
SrBatchV1 preparedFrame{};
SrReceiptV1 published{};

bool sameKey(const SrKeyV1& candidate) noexcept
{
    return candidate.sessionGeneration == key.sessionGeneration && candidate.deviceGeneration == key.deviceGeneration &&
        candidate.resourceGeneration == key.resourceGeneration && candidate.cameraId == key.cameraId &&
        candidate.viewId == key.viewId && candidate.viewportId == key.viewportId && candidate.featureKind == key.featureKind;
}

uint32_t status(uint64_t session, uint64_t generation) noexcept
{
    if (stage == Stage::idle) return GLX_SR_NOT_INITIALIZED;
    if (session != key.sessionGeneration || generation != key.deviceGeneration) return GLX_SR_STALE_IDENTITY;
    if (!unity || epoch != generation || (device && FAILED(device->GetDeviceRemovedReason())) ||
        (fence && fence->GetCompletedValue() == UINT64_MAX)) {
        stage = Stage::fault;
        return GLX_SR_DEVICE_LOST;
    }
    return stage == Stage::fault ? GLX_SR_INVALID_STATE : GLX_SR_OK;
}

uint32_t keyStatus(const SrKeyV1& requested) noexcept
{
    const auto result = status(requested.sessionGeneration, requested.deviceGeneration);
    return result == GLX_SR_OK && !sameKey(requested) ? GLX_SR_STALE_IDENTITY : result;
}

bool currentFrame(const SrBatchV1& batch) noexcept
{
    return frameEvent.ticket && sameKey(batch.key) && batch.batchId == preparedFrame.batchId &&
        batch.hostFrameId == preparedFrame.hostFrameId && batch.dispatchTicket == frameEvent.ticket &&
        batch.opMask == preparedFrame.opMask;
}

uint64_t lastWorkTarget() noexcept
{
    return frameEvent.recorded ? frameEvent.target : registration.target;
}

Event* operation(uint32_t kind) noexcept
{
    if (kind == GLX_SR_EVENT_FRAME && (stage == Stage::active || stage == Stage::draining)) return &frameEvent;
    if (kind == GLX_SR_EVENT_RELEASE && stage == Stage::releasing) return &releaseEvent;
    if (kind == GLX_SR_EVENT_CLOSE && stage == Stage::closing) return &closeEvent;
    return nullptr;
}

uint32_t handoffEvent(const SrDispatchV1& dispatch, bool begin, uint32_t handoff = 0) noexcept
{
    std::lock_guard<std::mutex> lock(witnessMutex);
    const auto result = status(dispatch.sessionGeneration, dispatch.deviceGeneration);
    if (result != GLX_SR_OK) return result;
    auto* op = operation(dispatch.eventKind);
    if (!op || !op->ticket || op->ticket != dispatch.dispatchTicket) return GLX_SR_STALE_IDENTITY;
    if (begin) {
        if (op->entered) return GLX_SR_INVALID_STATE;
        op->entered = true;
    } else {
        if (!op->entered || op->handed) return GLX_SR_INVALID_STATE;
        if (handoff == GLX_SR_HANDOFF_HANDED) op->handed = true;
        else if (handoff == GLX_SR_HANDOFF_NOT_HANDED && !op->recorded) op->entered = false;
        else stage = Stage::fault;
    }
    return GLX_SR_OK;
}

void GLX_SR_CALL witnessEvent(int id, void* data) noexcept
{
    std::lock_guard<std::mutex> lock(witnessMutex);
    if (!unity || id < eventBase || id - eventBase > GLX_SR_EVENT_CLOSE) return;
    const auto kind = id - eventBase;
    auto* op = kind == 0 && stage == Stage::registering ? &registration : operation(kind);
    if (!op || !op->ticket || !op->entered || op->recorded || reinterpret_cast<intptr_t>(data) != op->ticket) return;
    auto* currentDevice = unity->GetDevice();
    auto* currentFence = unity->GetFrameFence();
    auto* queue = unity->GetCommandQueue();
    const auto next = unity->GetNextFrameFenceValue();
    UnityGraphicsD3D12RecordingState recording{};
    ComPtr<IUnknown> identity, queueOwner, fenceOwner, listOwner;
    if (!currentDevice || !currentFence || !queue || !next || next == UINT64_MAX ||
        next <= currentFence->GetCompletedValue() || FAILED(currentDevice->GetDeviceRemovedReason()) ||
        !unity->CommandRecordingState(&recording) || !recording.commandList ||
        recording.commandList->GetType() != D3D12_COMMAND_LIST_TYPE_DIRECT ||
        FAILED(currentDevice->QueryInterface(IID_PPV_ARGS(identity.GetAddressOf()))) ||
        FAILED(queue->GetDevice(IID_PPV_ARGS(queueOwner.GetAddressOf()))) ||
        FAILED(currentFence->GetDevice(IID_PPV_ARGS(fenceOwner.GetAddressOf()))) ||
        FAILED(recording.commandList->GetDevice(IID_PPV_ARGS(listOwner.GetAddressOf()))) ||
        identity.Get() != queueOwner.Get() || identity.Get() != fenceOwner.Get() || identity.Get() != listOwner.Get() ||
        (device && (device.Get() != currentDevice || fence.Get() != currentFence || boundQueue != queue)) ||
        (kind != 0 && next <= (kind == GLX_SR_EVENT_CLOSE ? releaseEvent.target : lastWorkTarget()))) {
        stage = Stage::fault;
        return;
    }
    if (kind == 0) {
        auto* resource = unity->TextureFromRenderBuffer(buffer);
        ComPtr<IUnknown> owner;
        if (!resource || resource->GetDesc().Dimension != D3D12_RESOURCE_DIMENSION_TEXTURE2D ||
            FAILED(resource->GetDevice(IID_PPV_ARGS(owner.GetAddressOf()))) || owner.Get() != identity.Get()) {
            stage = Stage::fault;
            return;
        }
        texture = resource;
        buffer = nullptr;
        device = currentDevice;
        fence = currentFence;
        boundQueue = queue;
        stage = Stage::active;
    } else if (kind == GLX_SR_EVENT_FRAME) {
        constexpr char label[] = "SR SDK-free frame dispatch";
        recording.commandList->SetMarker(0, label, sizeof(label) - 1);
    }
    op->target = next;
    op->recorded = true;
}
#endif
} // namespace

#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
void srWitnessDevice(IUnityGraphicsD3D12v8* api, int base, uint64_t generation) noexcept
{
    std::lock_guard<std::mutex> lock(witnessMutex);
    if (!api && stage != Stage::idle && stage != Stage::closed) stage = Stage::fault;
    unity = base >= 0 ? api : nullptr;
    epoch = generation;
    eventBase = base;
    if (unity) {
        const UnityD3D12PluginEventConfig config{kUnityD3D12GraphicsQueueAccess_DontCare, 0, false};
        for (int i = 0; i <= GLX_SR_EVENT_CLOSE; ++i) unity->ConfigureEvent(base + i, &config);
    }
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_test_stage_retirement(UnityRenderBuffer renderBuffer,
    SrKeyV1* result, void** callback, int32_t* eventId, int32_t* ticket)
{
    if (!renderBuffer || !hasHeader(result) || !callback || !eventId || !ticket) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(witnessMutex);
    if (!unity || !epoch || (stage != Stage::idle && stage != Stage::closed) || serial == INT32_MAX)
        return GLX_SR_UNAVAILABLE;
    if (stage == Stage::closed && (!fence || fence->GetCompletedValue() == UINT64_MAX ||
        FAILED(device->GetDeviceRemovedReason()) || fence->GetCompletedValue() < closeEvent.target))
        return GLX_SR_UNAVAILABLE;
    frameEvent = releaseEvent = closeEvent = {};
    preparedFrame = {};
    published = {};
    device.Reset();
    fence.Reset();
    boundQueue = nullptr;
    registration = {++serial, true};
    key = {result->header, static_cast<uint64_t>(serial), epoch, static_cast<uint64_t>(serial), 1, 0, 1, GLX_SR_FEATURE_SR};
    stage = Stage::registering;
    buffer = renderBuffer;
    *result = key;
    *callback = reinterpret_cast<void*>(witnessEvent);
    *eventId = eventBase;
    *ticket = serial;
    return GLX_SR_OK;
}
#endif

#ifndef GLX_SR_TEST_MAPPINGS_ONLY
// B1 deliberately has no session, admission path, graphics object access, or
// ticket state. Caller-provided scopes, digests and proof IDs are never trusted.
uint32_t GLX_SR_CALL glx_sr_session_open_v1(const SrSessionOpenV1* request, SrSessionStateV1* state)
{
    if (!hasHeader(request) || !hasHeader(state) ||
        (request->profileMask != GLX_SR_PROFILE_SR_ONLY && request->profileMask != GLX_SR_PROFILE_JOINT) ||
        request->hostScope < GLX_SR_SCOPE_SYNTHETIC || request->hostScope > GLX_SR_SCOPE_ADMITTED_PLAYER ||
        !request->deviceGeneration || request->reserved ||
        !validUtf8(request->runtimeRoot, request->runtimeRootBytes) ||
        !validUtf8(request->authorizationRef, request->authorizationRefBytes))
        return GLX_SR_INVALID_ARGUMENT;
    return GLX_SR_UNAVAILABLE;
}

uint32_t GLX_SR_CALL glx_sr_query_support_v1(uint64_t sessionGeneration, uint32_t featureKind, SrSupportV1* support)
{
    if (!validSupportQuery(sessionGeneration, featureKind, support)) return GLX_SR_INVALID_ARGUMENT;
    return GLX_SR_NOT_INITIALIZED;
}

uint32_t GLX_SR_CALL glx_sr_get_optimal_settings_v1(uint64_t sessionGeneration, const SrOptionsV1* options, SrOptimalV1* optimal)
{
    if (!validOptimalQuery(sessionGeneration, options, optimal)) return GLX_SR_INVALID_ARGUMENT;
    // Do not synthesize optimal sizes or admit diagnostic presets without a host.
    return GLX_SR_NOT_INITIALIZED;
}

uint32_t GLX_SR_CALL glx_sr_reserve_viewport_v1(const SrKeyV1* request, SrKeyV1* key)
{
    if (!validReservation(request, key)) return GLX_SR_INVALID_ARGUMENT;
    return GLX_SR_NOT_INITIALIZED;
}

uint32_t GLX_SR_CALL glx_sr_prepare_frame_v1(const SrFrameV1* frame, SrBatchV1* batch)
{
    const auto result = validatePrepareRequest(frame, batch);
    if (result != GLX_SR_OK) return result;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    std::lock_guard<std::mutex> lock(witnessMutex);
    const auto checked = keyStatus(frame->key);
    if (checked != GLX_SR_OK) return checked;
    if (stage != Stage::active) return GLX_SR_INVALID_STATE;
    if (!frame->hostFrameId) return GLX_SR_INVALID_ARGUMENT;
    if (reinterpret_cast<uintptr_t>(texture.Get()) != frame->resources[1].nativeResource) return GLX_SR_STALE_IDENTITY;
    if (frameEvent.ticket) return GLX_SR_BUSY;
    if (serial == INT32_MAX) return GLX_SR_UNAVAILABLE;
    frameEvent.ticket = ++serial;
    preparedFrame = {batch->header, key, frame->hostFrameId, static_cast<uint64_t>(serial), serial, firstFrameOps};
    *batch = preparedFrame;
    return GLX_SR_OK;
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}

uint32_t GLX_SR_CALL glx_sr_get_render_event_v1(uint32_t eventKind, void** callback, int32_t* eventId)
{
    if (!validEventKind(eventKind) || !callback || !eventId) return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    std::lock_guard<std::mutex> lock(witnessMutex);
    if (unity && operation(eventKind)) {
        *callback = reinterpret_cast<void*>(witnessEvent);
        *eventId = eventBase + eventKind;
        return GLX_SR_OK;
    }
#endif
    return GLX_SR_UNAVAILABLE;
}

uint32_t GLX_SR_CALL glx_sr_begin_handoff_v1(const SrDispatchV1* dispatch)
{
    if (!validDispatch(dispatch)) return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    return handoffEvent(*dispatch, true);
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}

uint32_t GLX_SR_CALL glx_sr_complete_handoff_v1(const SrDispatchV1* dispatch, uint32_t handoff)
{
    if (handoff > GLX_SR_HANDOFF_UNKNOWN || !validDispatch(dispatch)) return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    return handoffEvent(*dispatch, false, handoff);
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}

uint32_t GLX_SR_CALL glx_sr_cancel_unhanded_batch_v1(const SrBatchV1* batch)
{
    if (!validBatch(batch)) return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    std::lock_guard<std::mutex> lock(witnessMutex);
    const auto checked = keyStatus(batch->key);
    if (checked != GLX_SR_OK) return checked;
    if (!currentFrame(*batch)) return GLX_SR_STALE_IDENTITY;
    if (frameEvent.entered || frameEvent.recorded || frameEvent.handed) return GLX_SR_INVALID_STATE;
    frameEvent = {};
    preparedFrame = {};
    return GLX_SR_OK;
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}

uint32_t GLX_SR_CALL glx_sr_get_frame_result_v1(const SrBatchV1* batch, SrResultV1* result)
{
    if (!hasHeader(result) || !validBatch(batch)) return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    std::lock_guard<std::mutex> lock(witnessMutex);
    const auto checked = keyStatus(batch->key);
    if (checked != GLX_SR_OK) return checked;
    if (!currentFrame(*batch)) return GLX_SR_STALE_IDENTITY;
    if (!frameEvent.handed || !frameEvent.recorded) return GLX_SR_PENDING;
    const auto done = fence->GetCompletedValue();
    if (done == UINT64_MAX) { stage = Stage::fault; return GLX_SR_DEVICE_LOST; }
    if (done < frameEvent.target) return GLX_SR_PENDING;
    *result = {result->header, batch->batchId, batch->hostFrameId, batch->dispatchTicket,
        GLX_SR_OUTCOME_FAULTED, GLX_SR_HANDOFF_HANDED, GLX_SR_DISPOSITION_SUPPRESS_CONSUMPTION,
        0, GLX_SR_OBSERVATION_NO_CALL, GLX_SR_UNAVAILABLE, 0, frameEvent.target, done};
    return GLX_SR_OK;
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}

uint32_t GLX_SR_CALL glx_sr_begin_retirement_v1(const SrKeyV1* key)
{
    if (!validKey(key)) return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    std::lock_guard<std::mutex> lock(witnessMutex);
    const auto result = keyStatus(*key);
    if (result != GLX_SR_OK) return result;
    if (stage == Stage::registering) return GLX_SR_PENDING;
    if (stage != Stage::active) return GLX_SR_INVALID_STATE;
    stage = Stage::draining;
    return GLX_SR_OK;
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}

uint32_t GLX_SR_CALL glx_sr_prepare_release_v1(const SrKeyV1* key, int32_t* releaseTicket)
{
    if (!releaseTicket || !validKey(key)) return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    std::lock_guard<std::mutex> lock(witnessMutex);
    const auto result = keyStatus(*key);
    if (result != GLX_SR_OK) return result;
    if (stage != Stage::draining) return GLX_SR_INVALID_STATE;
    const auto done = fence->GetCompletedValue();
    if (done == UINT64_MAX) { stage = Stage::fault; return GLX_SR_DEVICE_LOST; }
    if ((frameEvent.ticket && (!frameEvent.handed || !frameEvent.recorded)) || done < lastWorkTarget())
        return GLX_SR_PENDING;
    if (serial == INT32_MAX) return GLX_SR_UNAVAILABLE;
    releaseEvent.ticket = *releaseTicket = ++serial;
    stage = Stage::releasing;
    return GLX_SR_OK;
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}

uint32_t GLX_SR_CALL glx_sr_get_release_receipt_v1(const SrKeyV1* key, int32_t releaseTicket, SrReceiptV1* receipt)
{
    if (!hasHeader(receipt) || releaseTicket <= 0 || !validKey(key)) return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    std::lock_guard<std::mutex> lock(witnessMutex);
    const auto result = keyStatus(*key);
    if (result != GLX_SR_OK) return result;
    if (releaseTicket != releaseEvent.ticket) return GLX_SR_STALE_IDENTITY;
    if (stage == Stage::releasing) {
        const auto done = fence->GetCompletedValue();
        if (done == UINT64_MAX) { stage = Stage::fault; return GLX_SR_DEVICE_LOST; }
        if (!releaseEvent.handed || !releaseEvent.recorded || done < releaseEvent.target) return GLX_SR_PENDING;
        published = {receipt->header, *key, releaseTicket, 0, lastWorkTarget(), releaseEvent.target, done};
        texture.Reset();
        stage = Stage::receipt;
    }
    if (stage != Stage::receipt) return GLX_SR_INVALID_STATE;
    *receipt = published;
    return GLX_SR_OK;
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}

uint32_t GLX_SR_CALL glx_sr_ack_host_retired_v1(const SrReceiptV1* receipt)
{
    if (!hasHeader(receipt) || !validKey(&receipt->key) || receipt->releaseTicket <= 0 || receipt->reserved ||
        !receipt->releaseTarget || receipt->lastWorkTarget > receipt->releaseTarget ||
        receipt->completed < receipt->releaseTarget || receipt->completed == UINT64_MAX)
        return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    std::lock_guard<std::mutex> lock(witnessMutex);
    const auto result = keyStatus(receipt->key);
    if (result != GLX_SR_OK) return result;
    if (stage != Stage::receipt || texture) return GLX_SR_INVALID_STATE;
    if (receipt->releaseTicket != published.releaseTicket || receipt->lastWorkTarget != published.lastWorkTarget ||
        receipt->releaseTarget != published.releaseTarget || receipt->completed != published.completed)
        return GLX_SR_STALE_IDENTITY;
    stage = Stage::acked;
    return GLX_SR_OK;
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}

uint32_t GLX_SR_CALL glx_sr_prepare_close_v1(uint64_t sessionGeneration, uint64_t deviceGeneration, int32_t* closeTicket)
{
    if (!sessionGeneration || !deviceGeneration || !closeTicket) return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    std::lock_guard<std::mutex> lock(witnessMutex);
    const auto result = status(sessionGeneration, deviceGeneration);
    if (result != GLX_SR_OK) return result;
    if (stage == Stage::closing || stage == Stage::closed) return GLX_SR_INVALID_STATE;
    if (stage != Stage::acked) return GLX_SR_PENDING;
    if (serial == INT32_MAX) return GLX_SR_UNAVAILABLE;
    closeEvent.ticket = *closeTicket = ++serial;
    stage = Stage::closing;
    return GLX_SR_OK;
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}

uint32_t GLX_SR_CALL glx_sr_get_close_result_v1(uint64_t sessionGeneration, uint64_t deviceGeneration, int32_t closeTicket, SrCloseV1* result)
{
    if (!hasHeader(result) || !sessionGeneration || !deviceGeneration || closeTicket <= 0) return GLX_SR_INVALID_ARGUMENT;
#ifdef GLX_SR_UNITY_RETIREMENT_WITNESS
    std::lock_guard<std::mutex> lock(witnessMutex);
    const auto checked = status(sessionGeneration, deviceGeneration);
    if (checked != GLX_SR_OK) return checked;
    if (closeTicket != closeEvent.ticket) return GLX_SR_STALE_IDENTITY;
    const auto done = fence->GetCompletedValue();
    if (done == UINT64_MAX) { stage = Stage::fault; return GLX_SR_DEVICE_LOST; }
    if (!closeEvent.handed || !closeEvent.recorded || done < closeEvent.target) return GLX_SR_PENDING;
    stage = Stage::closed;
    *result = {result->header, sessionGeneration, deviceGeneration, closeTicket, GLX_SR_OK, closeEvent.target, done};
    return GLX_SR_OK;
#else
    return GLX_SR_NOT_INITIALIZED;
#endif
}
#endif // GLX_SR_TEST_MAPPINGS_ONLY

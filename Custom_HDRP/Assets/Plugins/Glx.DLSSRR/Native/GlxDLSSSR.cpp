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
#ifdef GLX_SR_HOST
#include <algorithm>
#include <array>
#include <atomic>
#include <cwctype>
#include <dxgi1_4.h>
#include "IUnityGraphicsD3D12.h"
#include <mutex>
#include <string>
#include <vector>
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
    // HDRP presents this output with Y inverted relative to NGX's indicator coordinates.
    mapped.indicatorInvertAxisY = sl::Boolean::eTrue;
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
#ifdef GLX_SR_HOST
namespace editorPresent {
int state();
int openSdkCommon();
int closeSdkCommon();
int stop();
}
extern "C" bool glx_sr_host_unity_snapshot(IUnityGraphicsD3D12v8** d3d, uint64_t* generation, int* eventBase);
extern "C" void srHostBridgeDevice(IUnityGraphicsD3D12v8* api, int base, uint64_t generation) noexcept;
#ifdef GLX_RR_EDITOR_DEV_HOST
extern "C" bool glx_editor_joint_sdk_table(void** outTable);
#endif

namespace {
using Microsoft::WRL::ComPtr;
constexpr sl::Feature kFeature = sl::kFeatureDLSS;
struct Binary { const wchar_t* name; };
constexpr Binary binaries[] = {
    {L"sl.interposer.dll"},
    {L"sl.common.dll"},
    {L"sl.dlss.dll"},
    {L"nvngx_dlss.dll"},
    {L"NvLowLatencyVk.dll"}
};
constexpr size_t binaryCount = _countof(binaries);

struct ViewState {
    SrKeyV1 key{};
    bool draining{}, releasing{}, receiptReady{}, acked{};
    bool needsFree{}, everEvaluated{};
    uint64_t lastWorkTarget{};
    int32_t releaseTicket{};
    uint64_t releaseTarget{};
    SrReceiptV1 receipt{};
};

struct FrameState {
    SrFrameV1 frame{};
    SrBatchV1 batch{};
    bool prepared{}, entered{}, handed{}, recorded{}, cancelled{};
    uint32_t outcome{}, disposition{}, observation{}, failureCode{};
    int32_t sdkResult{};
    uint64_t fenceTarget{};
};

struct ReleaseState {
    bool active{}, entered{}, handed{}, recorded{};
    SrKeyV1 key{};
    int32_t ticket{};
    uint64_t target{};
    uint32_t failureCode{};
};

struct CloseState {
    bool prepared{}, entered{}, handed{}, recorded{};
    uint64_t sessionGeneration{}, deviceGeneration{};
    int32_t ticket{};
    uint64_t fenceTarget{};
    uint32_t stopStatus{};
};

struct Host {
    bool initialized{}, faulted{};
    IUnityGraphicsD3D12v8* d3d{};
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12Fence> fence;
    uint64_t deviceGeneration{}, sessionGeneration{}, sessionDeviceGeneration{};
    uint32_t hostScope{}, enabledMask{};
    uint32_t availability{GLX_SR_AVAILABILITY_UNKNOWN}, reasonCode{GLX_SR_UNAVAILABLE};
    uint32_t featureMajor{}, featureMinor{}, featurePatch{}, maxViewports{};
    int eventBase{-1};
    uint64_t nextViewportId{1}, nextBatchId{1}, nextFrameIndex{1};
    int32_t nextTicket{1};
    uint64_t maxRetireTarget{};
    std::wstring directory;
    std::string engine;
    std::vector<ViewState> views;
    FrameState frame;
    ReleaseState release;
    CloseState close;
    bool closed{};
    uint64_t closedSession{}, closedDevice{};
    int32_t closedTicket{};
    SrCloseV1 closedResult{};
    HMODULE module{};
    std::array<HANDLE, binaryCount> files{};
    PFun_slInit* init{};
    PFun_slShutdown* shutdown{};
    PFun_slSetD3DDevice* bind{};
    PFun_slGetFeatureRequirements* requirements{};
    PFun_slIsFeatureSupported* support{};
    PFun_slGetFeatureVersion* version{};
    PFun_slGetFeatureFunction* resolve{};
    PFun_slDLSSGetOptimalSettings* optimal{};
    PFun_slDLSSSetOptions* setOptions{};
    PFun_slGetNewFrameToken* getToken{};
    PFun_slSetConstants* setConstants{};
    PFun_slSetTagForFrame* setTag{};
    PFun_slEvaluateFeature* evaluate{};
    PFun_slFreeResources* freeResources{};
    bool sdkInitialized{}, commonOpened{}, jointSession{};
};

std::mutex hostGate;
Host host;
uint64_t sessionSerial{};
std::atomic<IUnityGraphicsD3D12v8*> bridgeD3d{nullptr};
std::atomic<int> bridgeEventBase{-1};
std::atomic<uint64_t> bridgeGeneration{0};

bool keysEqual(const SrKeyV1& a, const SrKeyV1& b) noexcept
{
    return a.sessionGeneration == b.sessionGeneration && a.deviceGeneration == b.deviceGeneration &&
        a.resourceGeneration == b.resourceGeneration && a.cameraId == b.cameraId && a.viewId == b.viewId &&
        a.viewportId == b.viewportId && a.featureKind == b.featureKind;
}

ViewState* findView(Host& h, const SrKeyV1& key) noexcept
{
    for (auto& v : h.views)
        if (keysEqual(v.key, key)) return &v;
    return nullptr;
}

uint32_t mapSlResult(sl::Result r) noexcept
{
    switch (r) {
    case sl::Result::eOk: return GLX_SR_OK;
    case sl::Result::eErrorFeatureNotSupported:
    case sl::Result::eErrorOSOutOfDate:
    case sl::Result::eErrorOSDisabledHWS:
    case sl::Result::eErrorDriverOutOfDate:
    case sl::Result::eErrorNoSupportedAdapterFound:
    case sl::Result::eErrorAdapterNotSupported:
    case sl::Result::eErrorMissingOrInvalidAPI:
        return GLX_SR_UNSUPPORTED;
    case sl::Result::eErrorNoPlugins:
    case sl::Result::eErrorFeatureMissing:
    case sl::Result::eErrorFeatureFailedToLoad:
    case sl::Result::eErrorFeatureMissingDependency:
        return GLX_SR_UNAVAILABLE;
    case sl::Result::eErrorInitNotCalled:
        return GLX_SR_NOT_INITIALIZED;
    case sl::Result::eErrorInvalidParameter:
    case sl::Result::eErrorMissingInputParameter:
    case sl::Result::eErrorMissingConstants:
    case sl::Result::eErrorDuplicatedConstants:
        return GLX_SR_INVALID_ARGUMENT;
    case sl::Result::eErrorInvalidState:
    case sl::Result::eErrorMissingResourceState:
    case sl::Result::eErrorFeatureManagerInvalidState:
        return GLX_SR_INVALID_STATE;
    default:
        return GLX_SR_SDK_ERROR;
    }
}

uint32_t failureOf(sl::Result r) noexcept
{
    const auto mapped = mapSlResult(r);
    return r != sl::Result::eOk && mapped == GLX_SR_OK ? GLX_SR_SDK_ERROR : mapped;
}

bool bridgeMatches(const Host& h) noexcept
{
    return h.d3d && h.eventBase >= 0 && bridgeD3d.load(std::memory_order_acquire) == h.d3d &&
        bridgeEventBase.load(std::memory_order_acquire) == h.eventBase &&
        bridgeGeneration.load(std::memory_order_acquire) == h.sessionDeviceGeneration;
}

uint32_t sessionStatus(uint64_t sessionGeneration, uint64_t deviceGeneration) noexcept
{
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    if (sessionGeneration != h.sessionGeneration || deviceGeneration != h.deviceGeneration)
        return GLX_SR_STALE_IDENTITY;
    if (!h.device || !h.fence || !bridgeMatches(h) || FAILED(h.device->GetDeviceRemovedReason()) ||
        h.fence->GetCompletedValue() == UINT64_MAX) {
        h.faulted = true;
        return GLX_SR_DEVICE_LOST;
    }
    return h.faulted ? GLX_SR_INVALID_STATE : GLX_SR_OK;
}

uint32_t keyStatus(const SrKeyV1& key) noexcept
{
    const auto status = sessionStatus(key.sessionGeneration, key.deviceGeneration);
    if (status != GLX_SR_OK) return status;
    return findView(host, key) ? GLX_SR_OK : GLX_SR_STALE_IDENTITY;
}

void unloadSdk(Host& h) noexcept
{
    if (h.module) {
        FreeLibrary(h.module);
        h.module = nullptr;
    }
    for (auto& file : h.files) {
        if (file && file != INVALID_HANDLE_VALUE) CloseHandle(file);
        file = nullptr;
    }
    h.init = nullptr;
    h.shutdown = nullptr;
    h.bind = nullptr;
    h.requirements = nullptr;
    h.support = nullptr;
    h.version = nullptr;
    h.resolve = nullptr;
    h.optimal = nullptr;
    h.setOptions = nullptr;
    h.getToken = nullptr;
    h.setConstants = nullptr;
    h.setTag = nullptr;
    h.evaluate = nullptr;
    h.freeResources = nullptr;
    h.sdkInitialized = false;
    h.commonOpened = false;
    h.jointSession = false;
}

uint32_t shutdownSdk(Host& h) noexcept
{
#ifdef GLX_RR_EDITOR_DEV_HOST
    if (h.jointSession) {
        h.sdkInitialized = false;
        return GLX_SR_OK;
    }
#endif
    if (h.commonOpened) {
        if (editorPresent::closeSdkCommon() > 2) {
            h.faulted = true;
            return GLX_SR_INVALID_STATE;
        }
        h.commonOpened = false;
    }
    if (!h.sdkInitialized) return GLX_SR_OK;
    sl::Result r = sl::Result::eErrorInvalidState;
    try {
        if (h.shutdown) r = h.shutdown();
    } catch (...) {
        r = sl::Result::eErrorExceptionHandler;
    }
    const auto stop = failureOf(r);
    if (stop != GLX_SR_OK) h.faulted = true;
    else h.sdkInitialized = false;
    return stop;
}

std::wstring decodeUtf8(const char* bytes, uint32_t count)
{
    const int n = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes, static_cast<int>(count), nullptr, 0);
    if (n <= 0) return {};
    std::wstring out(static_cast<size_t>(n), L'\0');
    if (MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes, static_cast<int>(count), out.data(), n) != n)
        return {};
    return out;
}

bool absoluteDirectory(const std::wstring& wide, std::wstring& out)
{
    if (wide.size() < 3 || wide.size() >= MAX_PATH - 32 || !std::iswalpha(wide[0]) || wide[1] != L':' ||
        (wide[2] != L'\\' && wide[2] != L'/'))
        return false;
    wchar_t buffer[MAX_PATH]{};
    const DWORD n = GetFullPathNameW(wide.c_str(), MAX_PATH, buffer, nullptr);
    if (!n || n >= MAX_PATH - 32) return false;
    out.assign(buffer, n);
    if (out.size() > 3 && out.back() == L'\\') out.pop_back();
    const DWORD attributes = GetFileAttributesW(out.c_str());
    return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY);
}

bool openSdkLocked(Host& h, IUnityGraphicsD3D12v8* d3d, const SrSessionOpenV1& request, uint64_t generation,
    uint32_t& failure) noexcept
{
    try {
        const auto wideRoot = decodeUtf8(request.runtimeRoot, request.runtimeRootBytes);
        if (wideRoot.empty() || !absoluteDirectory(wideRoot, h.directory)) {
            failure = GLX_SR_INVALID_ARGUMENT;
            return false;
        }
        h.engine.assign(request.authorizationRef, request.authorizationRefBytes);
        if (h.engine.empty() || h.engine.size() >= 128) {
            failure = GLX_SR_INVALID_ARGUMENT;
            return false;
        }
        auto* device = d3d->GetDevice();
        auto* fence = d3d->GetFrameFence();
        if (!device || !fence || FAILED(device->GetDeviceRemovedReason()) ||
            fence->GetCompletedValue() == UINT64_MAX) {
            failure = GLX_SR_UNAVAILABLE;
            return false;
        }
        h.d3d = d3d;
        h.device = device;
        h.fence = fence;
        h.deviceGeneration = generation;
        h.sessionDeviceGeneration = generation;

        sl::Result r = sl::Result::eOk;
#ifdef GLX_RR_EDITOR_DEV_HOST
        void* table[10]{};
        if (!glx_editor_joint_sdk_table(table)) {
            failure = GLX_SR_UNAVAILABLE;
            return false;
        }
        h.getToken = reinterpret_cast<PFun_slGetNewFrameToken*>(table[0]);
        h.setConstants = reinterpret_cast<PFun_slSetConstants*>(table[1]);
        h.setTag = reinterpret_cast<PFun_slSetTagForFrame*>(table[2]);
        h.evaluate = reinterpret_cast<PFun_slEvaluateFeature*>(table[3]);
        h.freeResources = reinterpret_cast<PFun_slFreeResources*>(table[4]);
        h.requirements = reinterpret_cast<PFun_slGetFeatureRequirements*>(table[5]);
        h.support = reinterpret_cast<PFun_slIsFeatureSupported*>(table[6]);
        h.version = reinterpret_cast<PFun_slGetFeatureVersion*>(table[7]);
        h.optimal = reinterpret_cast<PFun_slDLSSGetOptimalSettings*>(table[8]);
        h.setOptions = reinterpret_cast<PFun_slDLSSSetOptions*>(table[9]);
        h.jointSession = true;
        h.sdkInitialized = true;
        h.commonOpened = false;
#else
        wchar_t path[MAX_PATH]{};
        for (size_t i = 0; i < binaryCount; ++i) {
            const int written = swprintf_s(path, L"%s\\%s", h.directory.c_str(), binaries[i].name);
            if (written <= 0) { failure = GLX_SR_UNAVAILABLE; return false; }
            // Deny replacement and writes for the lifetime of the session.
            h.files[i] = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL, nullptr);
            if (h.files[i] == INVALID_HANDLE_VALUE) {
                h.files[i] = nullptr;
                failure = GLX_SR_UNAVAILABLE;
                return false;
            }
        }
        const int interposerWritten = swprintf_s(path, L"%s\\%s", h.directory.c_str(), binaries[0].name);
        if (interposerWritten <= 0) { failure = GLX_SR_UNAVAILABLE; return false; }
        h.module = LoadLibraryExW(path, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!h.module) { failure = GLX_SR_UNAVAILABLE; return false; }
#define GLX_SR_RESOLVE(member, name) h.member = reinterpret_cast<decltype(h.member)>(GetProcAddress(h.module, #name))
        GLX_SR_RESOLVE(init, slInit);
        GLX_SR_RESOLVE(shutdown, slShutdown);
        GLX_SR_RESOLVE(bind, slSetD3DDevice);
        GLX_SR_RESOLVE(requirements, slGetFeatureRequirements);
        GLX_SR_RESOLVE(support, slIsFeatureSupported);
        GLX_SR_RESOLVE(version, slGetFeatureVersion);
        GLX_SR_RESOLVE(resolve, slGetFeatureFunction);
        GLX_SR_RESOLVE(getToken, slGetNewFrameToken);
        GLX_SR_RESOLVE(setConstants, slSetConstants);
        GLX_SR_RESOLVE(setTag, slSetTagForFrame);
        GLX_SR_RESOLVE(evaluate, slEvaluateFeature);
        GLX_SR_RESOLVE(freeResources, slFreeResources);
#undef GLX_SR_RESOLVE
        if (!h.init || !h.shutdown || !h.bind || !h.requirements || !h.support || !h.version || !h.resolve ||
            !h.getToken || !h.setConstants || !h.setTag || !h.evaluate || !h.freeResources) {
            failure = GLX_SR_UNAVAILABLE;
            return false;
        }

        const wchar_t* pluginPath = h.directory.c_str();
        sl::Preferences prefs{};
        prefs.pathsToPlugins = &pluginPath;
        prefs.numPathsToPlugins = 1;
        prefs.pathToLogsAndData = nullptr;
        prefs.logLevel = sl::LogLevel::eOff;
        prefs.logMessageCallback = +[](sl::LogType, const char*) {};
        prefs.featuresToLoad = &kFeature;
        prefs.numFeaturesToLoad = 1;
        prefs.applicationId = request.appId;
        prefs.engine = sl::EngineType::eUnity;
        prefs.engineVersion = h.engine.c_str();
        prefs.renderAPI = sl::RenderAPI::eD3D12;
        prefs.flags = sl::PreferenceFlags::eDisableCLStateTracking | sl::PreferenceFlags::eUseManualHooking |
            sl::PreferenceFlags::eUseFrameBasedResourceTagging;
        r = h.init(prefs, sl::kSDKVersion);
        if (r != sl::Result::eOk) {
            failure = GLX_SR_UNAVAILABLE;
            return false;
        }
        h.sdkInitialized = true;
        r = h.bind(device);
        if (r != sl::Result::eOk) {
            failure = GLX_SR_UNAVAILABLE;
            return false;
        }

        void* address{};
        r = h.resolve(kFeature, "slDLSSGetOptimalSettings", address);
        if (r != sl::Result::eOk || !address) { failure = GLX_SR_UNAVAILABLE; return false; }
        h.optimal = reinterpret_cast<PFun_slDLSSGetOptimalSettings*>(address);
        address = nullptr;
        r = h.resolve(kFeature, "slDLSSSetOptions", address);
        if (r != sl::Result::eOk || !address) { failure = GLX_SR_UNAVAILABLE; return false; }
        h.setOptions = reinterpret_cast<PFun_slDLSSSetOptions*>(address);
#endif

        sl::FeatureRequirements reqs{};
        r = h.requirements(kFeature, reqs);
        uint32_t availability = GLX_SR_AVAILABILITY_UNAVAILABLE;
        uint32_t reason = GLX_SR_UNAVAILABLE;
        if (r != sl::Result::eOk) {
            availability = GLX_SR_AVAILABILITY_UNAVAILABLE;
            reason = failureOf(r);
        } else {
            h.maxViewports = reqs.maxNumViewports;
            if (!(static_cast<uint32_t>(reqs.flags) &
                static_cast<uint32_t>(sl::FeatureRequirementFlags::eD3D12Supported))) {
                availability = GLX_SR_AVAILABILITY_UNSUPPORTED;
                reason = GLX_SR_UNSUPPORTED;
            } else {
                sl::AdapterInfo adapter{};
                LUID luid = device->GetAdapterLuid();
                adapter.deviceLUID = reinterpret_cast<uint8_t*>(&luid);
                adapter.deviceLUIDSizeInBytes = sizeof(luid);
                r = h.support(kFeature, adapter);
                if (r == sl::Result::eOk) {
                    availability = GLX_SR_AVAILABILITY_AVAILABLE;
                    reason = GLX_SR_OK;
                } else if (r == sl::Result::eErrorFeatureNotSupported) {
                    availability = GLX_SR_AVAILABILITY_UNSUPPORTED;
                    reason = GLX_SR_UNSUPPORTED;
                } else {
                    availability = GLX_SR_AVAILABILITY_UNAVAILABLE;
                    reason = failureOf(r);
                }
            }
        }
        sl::FeatureVersion ver{};
        r = h.version(kFeature, ver);
        if (r == sl::Result::eOk) {
            h.featureMajor = ver.versionSL.major;
            h.featureMinor = ver.versionSL.minor;
            h.featurePatch = ver.versionSL.build;
        }
        h.availability = availability;
        h.reasonCode = reason;

        if (availability == GLX_SR_AVAILABILITY_AVAILABLE && !h.jointSession) {
            const int common = editorPresent::openSdkCommon();
            if (common != 0) {
                failure = GLX_SR_UNAVAILABLE;
                return false;
            }
            h.commonOpened = true;
        }
        return true;
    } catch (...) {
        failure = GLX_SR_UNAVAILABLE;
        return false;
    }
}

bool captureNextFence(Host& h, uint64_t& next, uint64_t& completed, uint32_t& failure) noexcept
{
    failure = GLX_SR_OK;
    next = completed = 0;
    if (!h.d3d || !h.device || !h.fence || !bridgeMatches(h)) { failure = GLX_SR_DEVICE_LOST; return false; }
    auto* actual = h.d3d->GetDevice();
    auto* actualFence = h.d3d->GetFrameFence();
    auto* queue = h.d3d->GetCommandQueue();
    if (!actual || actual != h.device.Get() || actualFence != h.fence.Get() || !queue ||
        FAILED(actual->GetDeviceRemovedReason())) {
        failure = GLX_SR_DEVICE_LOST;
        return false;
    }
    completed = actualFence->GetCompletedValue();
    if (completed == UINT64_MAX) { failure = GLX_SR_DEVICE_LOST; return false; }
    next = h.d3d->GetNextFrameFenceValue();
    if (!next || next == UINT64_MAX || next <= completed) {
        failure = GLX_SR_INVALID_STATE;
        return false;
    }
    ComPtr<ID3D12Device> queueDevice;
    if (FAILED(queue->GetDevice(IID_PPV_ARGS(queueDevice.GetAddressOf()))) || queueDevice.Get() != actual) {
        failure = GLX_SR_DEVICE_LOST;
        return false;
    }
    return true;
}

bool captureRecording(Host& h, ID3D12GraphicsCommandList*& list, uint64_t& next, uint64_t& completed,
    uint32_t& failure) noexcept
{
    list = nullptr;
    if (!captureNextFence(h, next, completed, failure)) return false;
    UnityGraphicsD3D12RecordingState rec{};
    if (!h.d3d->CommandRecordingState(&rec) || !rec.commandList ||
        rec.commandList->GetType() != D3D12_COMMAND_LIST_TYPE_DIRECT) {
        failure = GLX_SR_INVALID_STATE;
        return false;
    }
    ComPtr<ID3D12Device> listDevice;
    if (FAILED(rec.commandList->GetDevice(IID_PPV_ARGS(listDevice.GetAddressOf()))) ||
        listDevice.Get() != h.device.Get()) {
        failure = GLX_SR_DEVICE_LOST;
        return false;
    }
    list = rec.commandList;
    return true;
}

bool validateNativeResources(const Host& h, const SrFrameV1& f, uint32_t& failure) noexcept
{
    failure = GLX_SR_OK;
    for (uint32_t i = 0; i < 6; ++i) {
        const auto& r = f.resources[i];
        if (!r.present) continue;
        auto* resource = reinterpret_cast<ID3D12Resource*>(static_cast<uintptr_t>(r.nativeResource));
        if (!resource) { failure = GLX_SR_INVALID_ARGUMENT; return false; }
        const D3D12_RESOURCE_DESC desc = resource->GetDesc();
        if (desc.Dimension != D3D12_RESOURCE_DIMENSION_TEXTURE2D || desc.SampleDesc.Count != 1 ||
            !desc.Width || !desc.Height ||
            desc.Width < r.allocationWidth || desc.Height < r.allocationHeight) {
            failure = GLX_SR_INVALID_ARGUMENT;
            return false;
        }
        if (i == 1 && !(desc.Flags & D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS)) {
            failure = GLX_SR_INVALID_ARGUMENT;
            return false;
        }
        ComPtr<ID3D12Device> owner;
        if (FAILED(resource->GetDevice(IID_PPV_ARGS(owner.GetAddressOf()))) || owner.Get() != h.device.Get()) {
            failure = GLX_SR_STALE_IDENTITY;
            return false;
        }
    }
    return true;
}

void fillConstants(const SrConstantsV1& src, sl::Constants& dst) noexcept
{
    for (uint32_t i = 0; i < 4; ++i) {
        dst.cameraViewToClip.setRow(i, sl::float4(src.cameraViewToClip[i * 4], src.cameraViewToClip[i * 4 + 1],
            src.cameraViewToClip[i * 4 + 2], src.cameraViewToClip[i * 4 + 3]));
        dst.clipToCameraView.setRow(i, sl::float4(src.clipToCameraView[i * 4], src.clipToCameraView[i * 4 + 1],
            src.clipToCameraView[i * 4 + 2], src.clipToCameraView[i * 4 + 3]));
        dst.clipToPrevClip.setRow(i, sl::float4(src.clipToPrevClip[i * 4], src.clipToPrevClip[i * 4 + 1],
            src.clipToPrevClip[i * 4 + 2], src.clipToPrevClip[i * 4 + 3]));
        dst.prevClipToClip.setRow(i, sl::float4(src.prevClipToClip[i * 4], src.prevClipToClip[i * 4 + 1],
            src.prevClipToClip[i * 4 + 2], src.prevClipToClip[i * 4 + 3]));
    }
    dst.jitterOffset = sl::float2(src.jitterOffset[0], src.jitterOffset[1]);
    dst.mvecScale = sl::float2(src.mvecScale[0], src.mvecScale[1]);
    dst.cameraPinholeOffset = sl::float2(src.cameraPinholeOffset[0], src.cameraPinholeOffset[1]);
    dst.cameraPos = sl::float3(src.cameraPos[0], src.cameraPos[1], src.cameraPos[2]);
    dst.cameraUp = sl::float3(src.cameraUp[0], src.cameraUp[1], src.cameraUp[2]);
    dst.cameraRight = sl::float3(src.cameraRight[0], src.cameraRight[1], src.cameraRight[2]);
    dst.cameraFwd = sl::float3(src.cameraForward[0], src.cameraForward[1], src.cameraForward[2]);
    dst.cameraNear = src.cameraNear;
    dst.cameraFar = src.cameraFar;
    dst.cameraFOV = src.cameraFov;
    dst.cameraAspectRatio = src.cameraAspect;
    dst.motionVectorsInvalidValue = src.motionVectorsInvalidValue;
    dst.depthInverted = (src.flags & GLX_SR_DEPTH_INVERTED) ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    dst.motionVectorsJittered = (src.flags & GLX_SR_MV_JITTERED) ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    dst.reset = (src.flags & GLX_SR_RESET) ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    dst.cameraMotionIncluded = (src.flags & GLX_SR_CAMERA_MOTION_INCLUDED) ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    dst.orthographicProjection = (src.flags & GLX_SR_ORTHOGRAPHIC) ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    dst.motionVectors3D = (src.flags & GLX_SR_MV_3D) ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    dst.motionVectorsDilated = sl::Boolean::eFalse;
}

sl::ResourceLifecycle mapLifecycle(uint32_t lifecycle) noexcept
{
    switch (lifecycle) {
    case GLX_SR_LIFETIME_UNTIL_PRESENT: return sl::eValidUntilPresent;
    case GLX_SR_LIFETIME_UNTIL_EVALUATE: return sl::eValidUntilEvaluate;
    default: return sl::eOnlyValidNow;
    }
}

struct OpRef { int32_t* ticket{}; bool* entered{}; bool* handed{}; bool* recorded{}; };

bool findOp(Host& h, uint32_t kind, int32_t ticket, OpRef& op) noexcept
{
    if (kind == GLX_SR_EVENT_FRAME) {
        if (!h.frame.prepared || h.frame.cancelled || !h.frame.batch.dispatchTicket ||
            h.frame.batch.dispatchTicket != ticket) return false;
        op = {&h.frame.batch.dispatchTicket, &h.frame.entered, &h.frame.handed, &h.frame.recorded};
        return true;
    }
    if (kind == GLX_SR_EVENT_RELEASE) {
        if (!h.release.active || h.release.ticket != ticket) return false;
        op = {&h.release.ticket, &h.release.entered, &h.release.handed, &h.release.recorded};
        return true;
    }
    if (kind == GLX_SR_EVENT_CLOSE) {
        if (!h.close.prepared || h.close.ticket != ticket) return false;
        op = {&h.close.ticket, &h.close.entered, &h.close.handed, &h.close.recorded};
        return true;
    }
    return false;
}

void handleFrameEventLocked(int32_t ticket) noexcept
{
    auto& h = host;
    auto& f = h.frame;
    if (!f.prepared || f.cancelled || f.recorded || !f.entered || f.batch.dispatchTicket != ticket) return;
    f.outcome = GLX_SR_OUTCOME_FAULTED;
    f.disposition = GLX_SR_DISPOSITION_SUPPRESS_CONSUMPTION;
    f.observation = GLX_SR_OBSERVATION_OUTER_RESULT_ONLY;
    f.failureCode = GLX_SR_INTERNAL;
    f.sdkResult = 0;

    auto* viewState = findView(h, f.frame.key);
    ID3D12GraphicsCommandList* list{};
    uint64_t next{}, completed{};
    uint32_t contextFailure = GLX_SR_OK;
    if (!captureRecording(h, list, next, completed, contextFailure)) {
        f.failureCode = contextFailure == GLX_SR_OK ? GLX_SR_INTERNAL : contextFailure;
        if (contextFailure == GLX_SR_DEVICE_LOST) h.faulted = true;
        f.recorded = true;
        return;
    }
    if (!viewState || viewState->releasing || viewState->receiptReady || viewState->acked) {
        f.failureCode = GLX_SR_STALE_IDENTITY;
        f.recorded = true;
        return;
    }

    f.fenceTarget = next;
    if (next > viewState->lastWorkTarget) viewState->lastWorkTarget = next;
    constexpr sl::BufferType semantics[6] = {
        sl::kBufferTypeScalingInputColor, sl::kBufferTypeScalingOutputColor, sl::kBufferTypeDepth,
        sl::kBufferTypeMotionVectors, sl::kBufferTypeExposure, sl::kBufferTypeBiasCurrentColorHint
    };
    sl::Resource resources[6]{};
    sl::ResourceTag tags[6]{};
    sl::Extent extents[6]{};
    ID3D12Resource* nativeResources[6]{};
    uint32_t states[6]{};
    uint32_t tagCount = 0;
    for (uint32_t i = 0; i < 6; ++i) {
        const auto& r = f.frame.resources[i];
        if (!r.present) continue;
        auto* resource = reinterpret_cast<ID3D12Resource*>(static_cast<uintptr_t>(r.nativeResource));
        const D3D12_RESOURCE_DESC desc = resource->GetDesc();
        const auto state = static_cast<D3D12_RESOURCE_STATES>(r.entryState);
        h.d3d->RequestResourceState(resource, state);
        nativeResources[i] = resource;
        states[i] = r.entryState;
        resources[tagCount] = sl::Resource(sl::ResourceType::eTex2d, resource, r.entryState);
        resources[tagCount].width = static_cast<uint32_t>(desc.Width);
        resources[tagCount].height = desc.Height;
        resources[tagCount].nativeFormat = static_cast<uint32_t>(desc.Format);
        resources[tagCount].mipLevels = 1;
        resources[tagCount].arrayLayers = 1;
        extents[tagCount] = sl::Extent{r.y, r.x, r.width, r.height};
        tags[tagCount] = sl::ResourceTag(&resources[tagCount], semantics[i], mapLifecycle(r.lifecycle), &extents[tagCount]);
        ++tagCount;
    }

    sl::Result failure = sl::Result::eOk;
    bool viewportTouched = false;
    {
        sl::DLSSOptions options{};
        sl::Constants constants{};
        if (!mapOptimalOptions(f.frame.options, options)) {
            failure = sl::Result::eErrorInvalidParameter;
        } else {
            options.preExposure = f.frame.preExposure;
            options.exposureScale = f.frame.exposureScale;
            fillConstants(f.frame.constants, constants);
            const sl::ViewportHandle viewport(static_cast<uint32_t>(viewState->key.viewportId));
            uint32_t index = f.frame.sdkFrameIndex;
            if (!index) {
                if (h.nextFrameIndex == UINT32_MAX) index = 0;
                else index = static_cast<uint32_t>(h.nextFrameIndex++);
            }
            sl::FrameToken* token{};
            sl::Result r = sl::Result::eOk;
            if (!index) {
                failure = sl::Result::eErrorInvalidParameter;
            } else if ((r = h.getToken(token, &index)) != sl::Result::eOk || !token) {
                failure = r == sl::Result::eOk ? sl::Result::eErrorInvalidState : r;
            } else if (static_cast<uint32_t>(*token) != index) {
                failure = sl::Result::eErrorInvalidState;
            } else if ((viewportTouched = true, r = h.setOptions(viewport, options)) != sl::Result::eOk) {
                failure = r;
            } else if ((r = h.setConstants(constants, *token, viewport)) != sl::Result::eOk) {
                failure = r;
            } else if ((r = h.setTag(*token, viewport, tags, tagCount, list)) != sl::Result::eOk) {
                failure = r;
            } else {
                const sl::BaseStructure* args[] = {&viewport};
                failure = h.evaluate(kFeature, *token, args, 1, list);
            }
        }
    }
    for (uint32_t i = 0; i < 6; ++i) {
        if (!nativeResources[i]) continue;
        h.d3d->NotifyResourceState(nativeResources[i], static_cast<D3D12_RESOURCE_STATES>(states[i]), i == 1);
    }
    if (viewportTouched) viewState->needsFree = true;
    if (failure == sl::Result::eOk) {
        f.outcome = GLX_SR_OUTCOME_EVALUATED;
        f.disposition = GLX_SR_DISPOSITION_SR_OUTPUT;
        f.observation = GLX_SR_OBSERVATION_CORRELATED_SUCCESS;
        f.failureCode = GLX_SR_OK;
        f.sdkResult = 0;
        viewState->everEvaluated = true;
    } else {
        f.outcome = GLX_SR_OUTCOME_FAULTED;
        f.disposition = GLX_SR_DISPOSITION_SUPPRESS_CONSUMPTION;
        f.observation = GLX_SR_OBSERVATION_OUTER_RESULT_ONLY;
        f.failureCode = failureOf(failure);
        f.sdkResult = static_cast<int32_t>(failure);
    }
    f.recorded = true;
}

void handleReleaseEventLocked(int32_t ticket) noexcept
{
    auto& h = host;
    auto& op = h.release;
    if (!op.active || op.ticket != ticket || !op.entered || op.recorded) return;
    auto* view = findView(h, op.key);
    if (!view || !view->releasing) {
        op.failureCode = GLX_SR_STALE_IDENTITY;
        op.recorded = true;
        return;
    }
    uint64_t next{}, completed{};
    uint32_t failure = GLX_SR_OK;
    if (!captureNextFence(h, next, completed, failure)) {
        op.failureCode = failure == GLX_SR_OK ? GLX_SR_INTERNAL : failure;
        if (failure == GLX_SR_DEVICE_LOST) h.faulted = true;
        op.recorded = true;
        return;
    }
    if (view->lastWorkTarget && next < view->lastWorkTarget) {
        op.failureCode = GLX_SR_INVALID_STATE;
        op.recorded = true;
        return;
    }
    sl::Result r = sl::Result::eOk;
    if (view->needsFree && h.freeResources) {
        try { r = h.freeResources(kFeature, sl::ViewportHandle(view->key.viewportId)); }
        catch (...) { r = sl::Result::eErrorExceptionHandler; }
    }
    if (r == sl::Result::eOk) {
        view->needsFree = false;
        op.failureCode = GLX_SR_OK;
    } else {
        op.failureCode = failureOf(r);
    }
    if (view->lastWorkTarget > next) next = view->lastWorkTarget;
    op.target = next;
    if (next > h.maxRetireTarget) h.maxRetireTarget = next;
    op.recorded = true;
}

void handleCloseEventLocked(int32_t ticket) noexcept
{
    auto& h = host;
    auto& c = h.close;
    if (!c.prepared || c.ticket != ticket || !c.entered || c.recorded) return;
    c.stopStatus = sessionStatus(c.sessionGeneration, c.deviceGeneration);
    if (c.stopStatus == GLX_SR_OK) {
        const auto done = h.fence->GetCompletedValue();
        if (done == UINT64_MAX) c.stopStatus = GLX_SR_DEVICE_LOST;
        else if (done < c.fenceTarget) c.stopStatus = GLX_SR_INVALID_STATE;
        else c.stopStatus = shutdownSdk(h);
    }
    if (c.stopStatus != GLX_SR_OK) h.faulted = true;
    c.recorded = true;
}
}

void GLX_SR_CALL srHostEvent(int32_t eventId, void* data)
{
    try {
        std::lock_guard<std::mutex> lock(hostGate);
        auto& h = host;
        if (!h.initialized || h.eventBase < 0 || sessionStatus(h.sessionGeneration, h.sessionDeviceGeneration) != GLX_SR_OK) return;
        const int kind = eventId - h.eventBase;
        const auto payload = reinterpret_cast<uintptr_t>(data);
        if (!payload || payload >= INT32_MAX) return;
        const auto ticket = static_cast<int32_t>(payload);
        if (kind == GLX_SR_EVENT_FRAME) handleFrameEventLocked(ticket);
        else if (kind == GLX_SR_EVENT_RELEASE) handleReleaseEventLocked(ticket);
        else if (kind == GLX_SR_EVENT_CLOSE) handleCloseEventLocked(ticket);
    } catch (...) {
    }
}

extern "C" void srHostBridgeDevice(IUnityGraphicsD3D12v8* api, int base, uint64_t generation) noexcept
{
    if (!api || base < 0 || !generation) {
        bridgeD3d.store(nullptr, std::memory_order_release);
        bridgeEventBase.store(-1, std::memory_order_release);
        bridgeGeneration.store(0, std::memory_order_release);
        return;
    }
    bridgeD3d.store(api, std::memory_order_release);
    bridgeEventBase.store(base, std::memory_order_release);
    bridgeGeneration.store(generation, std::memory_order_release);
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_session_open_v1(const SrSessionOpenV1* request, SrSessionStateV1* state)
{
    if (!hasHeader(request) || !hasHeader(state) ||
        (request->profileMask != GLX_SR_PROFILE_SR_ONLY && request->profileMask != GLX_SR_PROFILE_JOINT) ||
        request->hostScope < GLX_SR_SCOPE_SYNTHETIC || request->hostScope > GLX_SR_SCOPE_ADMITTED_PLAYER ||
        !request->deviceGeneration || request->reserved ||
        !validUtf8(request->runtimeRoot, request->runtimeRootBytes) ||
        !validUtf8(request->authorizationRef, request->authorizationRefBytes))
        return GLX_SR_INVALID_ARGUMENT;

    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (h.initialized || h.faulted || h.module) return GLX_SR_INVALID_STATE;
    if (sessionSerial == UINT64_MAX) return GLX_SR_UNAVAILABLE;
    h.closed = false;
    h.d3d = nullptr;
    h.device.Reset();
    h.fence.Reset();
    h.deviceGeneration = h.sessionDeviceGeneration = h.sessionGeneration = 0;
    h.availability = GLX_SR_AVAILABILITY_UNKNOWN;
    h.reasonCode = GLX_SR_UNAVAILABLE;
    h.featureMajor = h.featureMinor = h.featurePatch = h.maxViewports = 0;
    h.hostScope = h.enabledMask = 0;
    h.eventBase = -1;
    h.maxRetireTarget = 0;
    h.directory.clear();
    h.engine.clear();
    h.views.clear();
    h.frame = {};
    h.release = {};
    h.close = {};
    h.jointSession = false;
    h.closedSession = h.closedDevice = 0;
    h.closedTicket = 0;
    h.closedResult = {};

    IUnityGraphicsD3D12v8* d3d{};
    uint64_t generation{};
    int eventBase{-1};
    uint32_t failure = GLX_SR_UNAVAILABLE;
    if (!glx_sr_host_unity_snapshot(&d3d, &generation, &eventBase) || !d3d || generation != request->deviceGeneration ||
        eventBase < 0 || editorPresent::state() != 1)
        return GLX_SR_UNAVAILABLE;
    bool ok = false;
    try { ok = openSdkLocked(h, d3d, *request, generation, failure); }
    catch (...) { ok = false; failure = GLX_SR_UNAVAILABLE; }
    if (!ok) {
        const auto stop = shutdownSdk(h);
        if (stop != GLX_SR_OK) return GLX_SR_SDK_ERROR;
        unloadSdk(h);
        h.d3d = nullptr;
        h.device.Reset();
        h.fence.Reset();
        h.directory.clear();
        h.engine.clear();
        return failure == GLX_SR_INVALID_ARGUMENT ? GLX_SR_INVALID_ARGUMENT : GLX_SR_UNAVAILABLE;
    }
    h.eventBase = eventBase;
    h.sessionGeneration = ++sessionSerial;
    h.enabledMask = request->profileMask;
    h.hostScope = request->hostScope;
    h.initialized = true;
    *state = {state->header, h.sessionGeneration, h.deviceGeneration, request->profileMask, request->hostScope};
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_query_support_v1(uint64_t sessionGeneration, uint32_t featureKind, SrSupportV1* support)
{
    if (!validSupportQuery(sessionGeneration, featureKind, support)) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    if (sessionGeneration != h.sessionGeneration) return GLX_SR_STALE_IDENTITY;
    *support = {support->header, sessionGeneration, featureKind, h.availability, h.reasonCode,
        h.featureMajor, h.featureMinor, h.featurePatch};
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_optimal_settings_v1(uint64_t sessionGeneration, const SrOptionsV1* options, SrOptimalV1* optimal)
{
    if (!validOptimalQuery(sessionGeneration, options, optimal)) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    if (sessionGeneration != h.sessionGeneration) return GLX_SR_STALE_IDENTITY;
    if (h.availability == GLX_SR_AVAILABILITY_UNSUPPORTED) return GLX_SR_UNSUPPORTED;
    if (h.availability != GLX_SR_AVAILABILITY_AVAILABLE || !h.optimal) return GLX_SR_UNAVAILABLE;
    sl::DLSSOptions mapped{};
    if (!mapOptimalOptions(*options, mapped)) return GLX_SR_INVALID_ARGUMENT;
    sl::DLSSOptimalSettings reply{};
    sl::Result r = sl::Result::eErrorInvalidState;
    try { r = h.optimal(mapped, reply); }
    catch (...) { r = sl::Result::eErrorExceptionHandler; }
    if (r != sl::Result::eOk) return GLX_SR_SDK_ERROR;
    if (!mapOptimalResult(reply, *options, *optimal)) return GLX_SR_SDK_ERROR;
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_reserve_viewport_v1(const SrKeyV1* request, SrKeyV1* key)
{
    if (!validReservation(request, key)) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    const auto status = sessionStatus(request->sessionGeneration, request->deviceGeneration);
    if (status != GLX_SR_OK) return status;
    for (const auto& v : h.views)
        if (v.key.sessionGeneration == request->sessionGeneration &&
            v.key.deviceGeneration == request->deviceGeneration &&
            v.key.resourceGeneration == request->resourceGeneration)
            return GLX_SR_STALE_IDENTITY;
    if (h.nextViewportId == UINT32_MAX) return GLX_SR_UNAVAILABLE;
    if (h.views.size() > 64) {
        h.views.erase(std::remove_if(h.views.begin(), h.views.end(),
            [](const ViewState& v) { return v.acked; }), h.views.end());
    }
    ViewState view{};
    view.key = *request;
    view.key.viewportId = static_cast<uint32_t>(h.nextViewportId++);
    h.views.push_back(view);
    *key = h.views.back().key;
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_prepare_frame_v1(const SrFrameV1* frame, SrBatchV1* batch)
{
    const auto validation = validatePrepareRequest(frame, batch);
    if (validation != GLX_SR_OK) return validation;
    if (!frame->resources[0].present || !frame->resources[1].present ||
        !frame->resources[2].present || !frame->resources[3].present)
        return GLX_SR_INVALID_ARGUMENT;
    if (!frame->hostFrameId) return GLX_SR_INVALID_ARGUMENT;

    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    const auto status = keyStatus(frame->key);
    if (status != GLX_SR_OK) return status;
    auto* view = findView(h, frame->key);
    if (!view || view->draining || view->releasing || view->receiptReady || view->acked)
        return GLX_SR_INVALID_STATE;
    if (h.frame.prepared && !h.frame.cancelled) {
        if (keysEqual(frame->key, h.frame.frame.key) && frame->hostFrameId == h.frame.frame.hostFrameId)
            return GLX_SR_BUSY;
        if (!h.frame.handed || !h.frame.recorded) return GLX_SR_BUSY;
    }
    uint32_t resourceFailure = GLX_SR_OK;
    if (!validateNativeResources(h, *frame, resourceFailure)) return resourceFailure;
    if (h.nextTicket <= 0 || h.nextTicket == INT32_MAX) return GLX_SR_UNAVAILABLE;
    if (h.nextBatchId == 0 || h.nextBatchId == UINT64_MAX) return GLX_SR_UNAVAILABLE;
    const int32_t ticket = h.nextTicket++;
    const uint64_t batchId = h.nextBatchId++;
    const uint32_t opMask = view->everEvaluated ? GLX_SR_OP_EVALUATE : firstFrameOps;
    h.frame = {};
    h.frame.frame = *frame;
    h.frame.batch = SrBatchV1{batch->header, frame->key, frame->hostFrameId, batchId, ticket, opMask};
    h.frame.prepared = true;
    *batch = h.frame.batch;
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_render_event_v1(uint32_t eventKind, void** callback, int32_t* eventId)
{
    if (!validEventKind(eventKind) || !callback || !eventId) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized || h.eventBase < 0) return GLX_SR_UNAVAILABLE;
    if (eventKind == GLX_SR_EVENT_RELEASE && (!h.release.active || h.release.handed))
        return GLX_SR_UNAVAILABLE;
    if (eventKind == GLX_SR_EVENT_CLOSE && (!h.close.prepared || h.close.recorded))
        return GLX_SR_UNAVAILABLE;
    *callback = reinterpret_cast<void*>(&srHostEvent);
    *eventId = h.eventBase + static_cast<int32_t>(eventKind);
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_begin_handoff_v1(const SrDispatchV1* dispatch)
{
    if (!validDispatch(dispatch)) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    const auto status = sessionStatus(dispatch->sessionGeneration, dispatch->deviceGeneration);
    if (status != GLX_SR_OK) return status;
    OpRef op{};
    if (!findOp(h, dispatch->eventKind, dispatch->dispatchTicket, op)) return GLX_SR_STALE_IDENTITY;
    if (*op.entered) return GLX_SR_INVALID_STATE;
    *op.entered = true;
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_complete_handoff_v1(const SrDispatchV1* dispatch, uint32_t handoff)
{
    if (handoff > GLX_SR_HANDOFF_UNKNOWN || !validDispatch(dispatch)) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    if (dispatch->sessionGeneration != h.sessionGeneration || dispatch->deviceGeneration != h.deviceGeneration)
        return GLX_SR_STALE_IDENTITY;
    OpRef op{};
    if (!findOp(h, dispatch->eventKind, dispatch->dispatchTicket, op)) return GLX_SR_STALE_IDENTITY;
    if (!*op.entered || *op.handed) return GLX_SR_INVALID_STATE;
    if (handoff == GLX_SR_HANDOFF_HANDED) {
        *op.handed = true;
        return GLX_SR_OK;
    }
    if (handoff == GLX_SR_HANDOFF_NOT_HANDED) {
        if (*op.recorded) return GLX_SR_INVALID_STATE;
        *op.entered = false;
        return GLX_SR_OK;
    }
    h.faulted = true;
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_cancel_unhanded_batch_v1(const SrBatchV1* batch)
{
    if (!validBatch(batch)) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    const auto status = keyStatus(batch->key);
    if (status != GLX_SR_OK) return status;
    const auto& f = h.frame;
    if (!f.prepared || f.cancelled || !keysEqual(batch->key, f.batch.key) ||
        batch->batchId != f.batch.batchId || batch->hostFrameId != f.batch.hostFrameId ||
        batch->dispatchTicket != f.batch.dispatchTicket || batch->opMask != f.batch.opMask)
        return GLX_SR_STALE_IDENTITY;
    if (f.entered || f.handed || f.recorded) return GLX_SR_INVALID_STATE;
    h.frame = {};
    return GLX_SR_OK;
}

static uint32_t readFrameResult(const SrBatchV1* batch, SrResultV1* result, bool requireCompletion)
{
    if (!hasHeader(result) || !validBatch(batch)) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    const auto status = keyStatus(batch->key);
    if (status != GLX_SR_OK) return status;
    const auto& f = h.frame;
    if (!f.prepared || f.cancelled || !keysEqual(batch->key, f.batch.key) ||
        batch->batchId != f.batch.batchId || batch->hostFrameId != f.batch.hostFrameId ||
        batch->dispatchTicket != f.batch.dispatchTicket || batch->opMask != f.batch.opMask)
        return GLX_SR_STALE_IDENTITY;
    if (!f.handed || !f.recorded) return GLX_SR_PENDING;
    const auto done = h.fence->GetCompletedValue();
    if (done == UINT64_MAX) { h.faulted = true; return GLX_SR_DEVICE_LOST; }
    if (requireCompletion && done < f.fenceTarget) return GLX_SR_PENDING;
    *result = {result->header, f.batch.batchId, f.batch.hostFrameId, f.batch.dispatchTicket,
        f.outcome, GLX_SR_HANDOFF_HANDED, f.disposition, f.sdkResult, f.observation, f.failureCode, 0,
        f.fenceTarget, done};
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_frame_result_v1(const SrBatchV1* batch, SrResultV1* result)
{
    return readFrameResult(batch, result, true);
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_recorded_frame_v1(const SrBatchV1* batch, SrResultV1* result)
{
    return readFrameResult(batch, result, false);
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_begin_retirement_v1(const SrKeyV1* key)
{
    if (!validKey(key)) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    const auto status = keyStatus(*key);
    if (status != GLX_SR_OK) return status;
    auto* view = findView(h, *key);
    if (!view || view->acked || view->receiptReady || view->releasing) return GLX_SR_INVALID_STATE;
    if (view->draining) return GLX_SR_OK;
    view->draining = true;
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_prepare_release_v1(const SrKeyV1* key, int32_t* releaseTicket)
{
    if (!releaseTicket || !validKey(key)) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    const auto status = keyStatus(*key);
    if (status != GLX_SR_OK) return status;
    auto* view = findView(h, *key);
    if (!view || !view->draining || view->releasing || view->receiptReady || view->acked)
        return GLX_SR_INVALID_STATE;
    const auto done = h.fence->GetCompletedValue();
    if (done == UINT64_MAX) { h.faulted = true; return GLX_SR_DEVICE_LOST; }
    if (h.frame.prepared && !h.frame.cancelled && keysEqual(h.frame.frame.key, *key)) {
        if (!h.frame.handed || !h.frame.recorded) return GLX_SR_PENDING;
    }
    if (h.release.active) return GLX_SR_PENDING;
    if (view->lastWorkTarget && done < view->lastWorkTarget) return GLX_SR_PENDING;
    if (h.nextTicket <= 0 || h.nextTicket == INT32_MAX) return GLX_SR_UNAVAILABLE;
    const int32_t ticket = h.nextTicket++;
    h.release = {};
    h.release.active = true;
    h.release.key = *key;
    h.release.ticket = ticket;
    h.release.failureCode = GLX_SR_OK;
    view->releasing = true;
    view->releaseTicket = ticket;
    *releaseTicket = ticket;
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_release_receipt_v1(const SrKeyV1* key, int32_t releaseTicket, SrReceiptV1* receipt)
{
    if (!hasHeader(receipt) || releaseTicket <= 0 || !validKey(key)) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    const auto status = keyStatus(*key);
    if (status != GLX_SR_OK) return status;
    auto* view = findView(h, *key);
    if (!view || !h.release.active || h.release.ticket != releaseTicket || !keysEqual(h.release.key, *key))
        return GLX_SR_STALE_IDENTITY;
    if (view->receiptReady) {
        *receipt = view->receipt;
        return GLX_SR_OK;
    }
    if (!view->releasing) return GLX_SR_INVALID_STATE;
    if (h.release.failureCode != GLX_SR_OK) {
        if (!h.release.recorded || !h.release.handed) return GLX_SR_PENDING;
        return h.release.failureCode;
    }
    if (!h.release.recorded || !h.release.handed) return GLX_SR_PENDING;
    const auto done = h.fence->GetCompletedValue();
    if (done == UINT64_MAX) { h.faulted = true; return GLX_SR_DEVICE_LOST; }
    if (!h.release.target || done < h.release.target) return GLX_SR_PENDING;
    if (view->lastWorkTarget > h.release.target) return GLX_SR_INVALID_STATE;
    const SrReceiptV1 built{receipt->header, *key, releaseTicket, 0, view->lastWorkTarget,
        h.release.target, done};
    view->receipt = built;
    view->receiptReady = true;
    view->releasing = false;
    view->releaseTarget = h.release.target;
    if (view->releaseTarget > h.maxRetireTarget) h.maxRetireTarget = view->releaseTarget;
    *receipt = built;
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_ack_host_retired_v1(const SrReceiptV1* receipt)
{
    if (!hasHeader(receipt) || !validKey(&receipt->key) || receipt->releaseTicket <= 0 || receipt->reserved ||
        !receipt->releaseTarget || receipt->lastWorkTarget > receipt->releaseTarget ||
        receipt->completed < receipt->releaseTarget || receipt->completed == UINT64_MAX)
        return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    const auto status = keyStatus(receipt->key);
    if (status != GLX_SR_OK) return status;
    auto* view = findView(h, receipt->key);
    if (!view || view->acked || !view->receiptReady) return GLX_SR_INVALID_STATE;
    if (receipt->releaseTicket != view->receipt.releaseTicket ||
        receipt->lastWorkTarget != view->receipt.lastWorkTarget ||
        receipt->releaseTarget != view->receipt.releaseTarget ||
        receipt->completed != view->receipt.completed || !keysEqual(receipt->key, view->receipt.key))
        return GLX_SR_STALE_IDENTITY;
    view->acked = true;
    view->receiptReady = false;
    h.release = {};
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_prepare_close_v1(uint64_t sessionGeneration, uint64_t deviceGeneration, int32_t* closeTicket)
{
    if (!sessionGeneration || !deviceGeneration || !closeTicket) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    const auto status = sessionStatus(sessionGeneration, deviceGeneration);
    if (status != GLX_SR_OK) return status;
    if (h.close.prepared && h.close.ticket > 0) {
        *closeTicket = h.close.ticket;
        return h.close.recorded ? GLX_SR_INVALID_STATE : GLX_SR_OK;
    }
    for (const auto& v : h.views)
        if (!v.acked) return GLX_SR_PENDING;
    if (h.frame.prepared && !h.frame.cancelled && !(h.frame.handed && h.frame.recorded))
        return GLX_SR_PENDING;
    if (h.release.active) return GLX_SR_PENDING;
    uint64_t floor = h.maxRetireTarget;
    for (const auto& v : h.views)
        if (v.lastWorkTarget > floor) floor = v.lastWorkTarget;
    const auto done = h.fence->GetCompletedValue();
    if (done == UINT64_MAX) { h.faulted = true; return GLX_SR_DEVICE_LOST; }
    if (done < floor) return GLX_SR_PENDING;
    if (h.nextTicket <= 0 || h.nextTicket == INT32_MAX) return GLX_SR_UNAVAILABLE;
    const int32_t ticket = h.nextTicket++;
    h.close = {};
    h.close.prepared = true;
    h.close.sessionGeneration = sessionGeneration;
    h.close.deviceGeneration = deviceGeneration;
    h.close.ticket = ticket;
    h.close.fenceTarget = floor;
    *closeTicket = ticket;
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_close_result_v1(uint64_t sessionGeneration, uint64_t deviceGeneration, int32_t closeTicket, SrCloseV1* result)
{
    if (!hasHeader(result) || !sessionGeneration || !deviceGeneration || closeTicket <= 0)
        return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    auto& h = host;
    if (h.closed && sessionGeneration == h.closedSession && deviceGeneration == h.closedDevice &&
        closeTicket == h.closedTicket) {
        *result = h.closedResult;
        return GLX_SR_OK;
    }
    if (!h.initialized) return GLX_SR_NOT_INITIALIZED;
    if (sessionGeneration != h.sessionGeneration || deviceGeneration != h.deviceGeneration)
        return GLX_SR_STALE_IDENTITY;
    if (!h.close.prepared || h.close.ticket != closeTicket) return GLX_SR_STALE_IDENTITY;
    if (!h.close.recorded || !h.close.handed) return GLX_SR_PENDING;
    if (h.close.stopStatus != GLX_SR_OK) return h.close.stopStatus;
    const auto status = sessionStatus(sessionGeneration, deviceGeneration);
    if (status != GLX_SR_OK) return status;
    const auto done = h.fence->GetCompletedValue();
    if (done == UINT64_MAX) { h.faulted = true; return GLX_SR_DEVICE_LOST; }
    if (done < h.close.fenceTarget) return GLX_SR_PENDING;
    const SrCloseV1 built{result->header, sessionGeneration, deviceGeneration, closeTicket,
        GLX_SR_OK, h.close.fenceTarget, done};
    unloadSdk(h);
    h.closed = true;
    h.closedSession = sessionGeneration;
    h.closedDevice = deviceGeneration;
    h.closedTicket = closeTicket;
    h.closedResult = built;
    h.initialized = false;
    h.views.clear();
    h.frame = {};
    h.release = {};
    h.close = {};
    h.device.Reset();
    h.fence.Reset();
    h.d3d = nullptr;
    *result = built;
    return GLX_SR_OK;
}

extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_force_reset_v1(void)
{
    std::lock_guard<std::mutex> lock(hostGate);
    return host.initialized || host.faulted || host.module ? GLX_SR_INVALID_STATE : GLX_SR_OK;
}

#ifdef GLX_RR_EDITOR_DEV_HOST
extern "C" GLX_SR_API uint32_t GLX_SR_CALL glx_sr_joint_active_session_v1(uint64_t* outSession, uint64_t* outDevice)
{
    if (!outSession || !outDevice) return GLX_SR_INVALID_ARGUMENT;
    std::lock_guard<std::mutex> lock(hostGate);
    *outSession = host.initialized ? host.sessionGeneration : 0;
    *outDevice = host.initialized ? host.deviceGeneration : 0;
    return host.initialized ? GLX_SR_OK : GLX_SR_NOT_INITIALIZED;
}
#endif
#else // GLX_SR_HOST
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

uint32_t GLX_SR_CALL glx_sr_get_recorded_frame_v1(const SrBatchV1* batch, SrResultV1* result)
{
    return glx_sr_get_frame_result_v1(batch, result);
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

uint32_t GLX_SR_CALL glx_sr_force_reset_v1(void)
{
    return GLX_SR_OK;
}
#endif // GLX_SR_HOST
#endif // GLX_SR_TEST_MAPPINGS_ONLY

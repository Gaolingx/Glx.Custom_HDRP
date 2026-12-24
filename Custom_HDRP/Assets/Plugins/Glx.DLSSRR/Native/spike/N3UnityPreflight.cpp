#include <d3d12.h>
#include <d3d12sdklayers.h>
#include <dxgi.h>
#include <wrl/client.h>
#include <array>
#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstring>

#include "../GlxDLSSRR.h"
#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D12.h"

#ifdef GLX_RR_N3_UNITY_LIVE
#include "IUnityLog.h"
#include "../GlxDLSSRR.cpp"
#endif

namespace {
IUnityInterfaces* interfaces{};
IUnityGraphics* unity{};
IUnityGraphicsD3D12v7* graphics{};
int beginId = -1;
int endId = -1;
struct Sample {
    uintptr_t list{};
    Microsoft::WRL::ComPtr<ID3D12Fence> fence;
    uint64_t target{};
};
Sample before, after;
std::atomic<bool> finished{};
std::atomic<bool> claimed{};

using Microsoft::WRL::ComPtr;
unsigned inputWidth = 640, inputHeight = 360, outputWidth = 960, outputHeight = 540;
constexpr unsigned outputSlot = GLX_RR_SEMANTIC_OUTPUT_COLOR;
constexpr unsigned fallbackSlot = GLX_RR_SEMANTIC_FALLBACK_COLOR;
constexpr DXGI_FORMAT formats[] = {DXGI_FORMAT_UNKNOWN, DXGI_FORMAT_R16G16B16A16_FLOAT,
    DXGI_FORMAT_R16G16B16A16_FLOAT, DXGI_FORMAT_D32_FLOAT, DXGI_FORMAT_R16G16_FLOAT,
    DXGI_FORMAT_R16G16B16A16_FLOAT, DXGI_FORMAT_R16G16B16A16_FLOAT, DXGI_FORMAT_R16G16B16A16_FLOAT,
    DXGI_FORMAT_R32_FLOAT, DXGI_FORMAT_R16G16B16A16_FLOAT, DXGI_FORMAT_UNKNOWN, DXGI_FORMAT_R16G16B16A16_FLOAT};
static_assert(std::size(formats) == fallbackSlot + 1);

struct Texture {
    ComPtr<ID3D12Resource> image, upload;
    D3D12_PLACED_SUBRESOURCE_FOOTPRINT footprint{};
    GlxRRResourceDesc binding{};
};
std::array<Texture, fallbackSlot + 1> textures;
ComPtr<ID3D12Resource> fallbackReadback;
UINT64 outputFootprintBytes{};
HRESULT textureResult = E_PENDING;
unsigned bindingCount{};

void transition(ID3D12GraphicsCommandList& list, ID3D12Resource& resource,
    D3D12_RESOURCE_STATES from, D3D12_RESOURCE_STATES to) noexcept
{
    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Transition = {&resource, D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, from, to};
    list.ResourceBarrier(1, &barrier);
}

HRESULT makeResource(ID3D12Device& device, const D3D12_RESOURCE_DESC& desc, D3D12_HEAP_TYPE type,
    D3D12_RESOURCE_STATES state, ComPtr<ID3D12Resource>& resource) noexcept
{
    const D3D12_HEAP_PROPERTIES heap{type, D3D12_CPU_PAGE_PROPERTY_UNKNOWN, D3D12_MEMORY_POOL_UNKNOWN, 1, 1};
    return device.CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, state, nullptr,
        IID_PPV_ARGS(resource.ReleaseAndGetAddressOf()));
}

HRESULT makeBuffer(ID3D12Device& device, UINT64 bytes, D3D12_HEAP_TYPE type, D3D12_RESOURCE_STATES state,
    ComPtr<ID3D12Resource>& resource) noexcept
{
    const D3D12_RESOURCE_DESC desc{D3D12_RESOURCE_DIMENSION_BUFFER, 0, bytes, 1, 1, 1, DXGI_FORMAT_UNKNOWN,
        {1, 0}, D3D12_TEXTURE_LAYOUT_ROW_MAJOR, D3D12_RESOURCE_FLAG_NONE};
    return makeResource(device, desc, type, state, resource);
}

std::array<uint32_t, 2> pixel(unsigned semantic, unsigned x, unsigned y) noexcept
{
    const unsigned delta = (x * 13 + y * 29) & 511;
    switch (semantic) {
    case fallbackSlot: return {0x38003c00u | (delta << 16) | delta, 0x3c003400u | delta};
    case outputSlot: return {0x30003000u, 0x3c003000u};
    case GLX_RR_SEMANTIC_DEPTH: return {0x3f000000u, 0};
    case GLX_RR_SEMANTIC_MOTION_VECTORS: return {0, 0};
    case GLX_RR_SEMANTIC_ALBEDO: return {0x38003400u, 0x3c003800u};
    case GLX_RR_SEMANTIC_SPECULAR_ALBEDO: return {0x28002800u, 0x3c002800u};
    case GLX_RR_SEMANTIC_NORMAL_ROUGHNESS: return {0, 0x38003c00u};
    case GLX_RR_SEMANTIC_SPECULAR_HIT_DISTANCE: return {0x40400000u, 0};
    default: return {0x34003800u | (delta << 16) | delta, 0x3c003000u | delta};
    }
}

D3D12_TEXTURE_COPY_LOCATION textureLocation(ID3D12Resource& resource) noexcept
{
    D3D12_TEXTURE_COPY_LOCATION location{};
    location.pResource = &resource;
    location.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
    return location;
}

D3D12_TEXTURE_COPY_LOCATION bufferLocation(ID3D12Resource& resource,
    const D3D12_PLACED_SUBRESOURCE_FOOTPRINT& footprint) noexcept
{
    D3D12_TEXTURE_COPY_LOCATION location{};
    location.pResource = &resource;
    location.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
    location.PlacedFootprint = footprint;
    return location;
}

HRESULT prepareTexture(ID3D12Device& device, unsigned semantic, Texture& texture, bool alternateInput) noexcept
{
    const bool full = semantic == outputSlot || semantic == fallbackSlot;
    const unsigned w = full ? outputWidth : inputWidth, h = full ? outputHeight : inputHeight;
    const auto state = semantic == outputSlot ? D3D12_RESOURCE_STATE_UNORDERED_ACCESS :
        semantic == fallbackSlot ? D3D12_RESOURCE_STATE_COPY_SOURCE : D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
    const auto flags = semantic == outputSlot ? D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS :
        semantic == GLX_RR_SEMANTIC_DEPTH ? D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL : D3D12_RESOURCE_FLAG_NONE;
    const D3D12_RESOURCE_DESC desc{D3D12_RESOURCE_DIMENSION_TEXTURE2D, 0, w, h, 1, 1, formats[semantic],
        {1, 0}, D3D12_TEXTURE_LAYOUT_UNKNOWN, flags};
    HRESULT hr = makeResource(device, desc, D3D12_HEAP_TYPE_DEFAULT, D3D12_RESOURCE_STATE_COPY_DEST, texture.image);
    if (FAILED(hr)) return hr;
    const auto actual = texture.image->GetDesc();
    if (actual.Format != desc.Format || actual.Width != w || actual.Height != h ||
        actual.DepthOrArraySize != 1 || actual.MipLevels != 1 || actual.SampleDesc.Count != 1 || actual.Flags != flags)
        return E_UNEXPECTED;
    UINT rows{};
    UINT64 rowBytes{}, total{};
    device.GetCopyableFootprints(&desc, 0, 1, 0, &texture.footprint, &rows, &rowBytes, &total);
    const unsigned bytesPerPixel = desc.Format == DXGI_FORMAT_R16G16B16A16_FLOAT ? 8 : 4;
    if (rows != h || rowBytes != w * bytesPerPixel || !total) return E_UNEXPECTED;
    hr = makeBuffer(device, total, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, texture.upload);
    if (FAILED(hr)) return hr;
    const D3D12_RANGE noReads{0, 0};
    void* mapped{};
    hr = texture.upload->Map(0, &noReads, &mapped);
    if (FAILED(hr)) return hr;
    for (unsigned y = 0; y < h; ++y) {
        auto* row = static_cast<unsigned char*>(mapped) + texture.footprint.Offset + y * texture.footprint.Footprint.RowPitch;
        for (unsigned x = 0; x < w; ++x) {
            const auto p = alternateInput && (semantic == GLX_RR_SEMANTIC_INPUT_COLOR ||
                semantic == GLX_RR_SEMANTIC_COLOR_BEFORE_TRANSPARENCY) ?
                std::array<uint32_t, 2>{0x40004000u, 0x3c004000u} : pixel(semantic, x, y);
            std::memcpy(row + x * bytesPerPixel, p.data(), bytesPerPixel);
        }
    }
    texture.upload->Unmap(0, nullptr);
    texture.binding = {reinterpret_cast<uintptr_t>(texture.image.Get()), 1, w, h,
        static_cast<uint32_t>(actual.Format), semantic, state, GLX_RR_LIFETIME_VALID_UNTIL_PRESENT, 0};
    if (semantic == outputSlot) outputFootprintBytes = total;
    return S_OK;
}

HRESULT uploadSyntheticTextures(ID3D12Device& device, ID3D12GraphicsCommandList& list,
    bool outputReadback = true, bool alternateInput = false) noexcept
{
    for (unsigned i = 1; i <= fallbackSlot; ++i) {
        if (formats[i] == DXGI_FORMAT_UNKNOWN) continue;
        const auto hr = prepareTexture(device, i, textures[i], alternateInput);
        if (FAILED(hr)) return hr;
        ++bindingCount;
    }
    if (outputReadback) {
        const auto hr = makeBuffer(device, outputFootprintBytes, D3D12_HEAP_TYPE_READBACK,
            D3D12_RESOURCE_STATE_COPY_DEST, fallbackReadback);
        if (FAILED(hr)) return hr;
    }
    for (const auto& texture : textures) {
        if (!texture.image) continue;
        const auto dst = textureLocation(*texture.image.Get());
        const auto src = bufferLocation(*texture.upload.Get(), texture.footprint);
        list.CopyTextureRegion(&dst, 0, 0, 0, &src, nullptr);
        transition(list, *texture.image.Get(), D3D12_RESOURCE_STATE_COPY_DEST,
            static_cast<D3D12_RESOURCE_STATES>(texture.binding.resourceState));
    }
    return S_OK;
}

void recordFallback(ID3D12GraphicsCommandList& list, bool copyFallback) noexcept
{
    auto& output = *textures[outputSlot].image.Get();
    transition(list, output, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COPY_DEST);
    if (copyFallback) list.CopyResource(&output, textures[fallbackSlot].image.Get());
    transition(list, output, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
}

void recordFallbackReadback(ID3D12GraphicsCommandList& list) noexcept
{
    auto& output = textures[outputSlot];
    const auto src = textureLocation(*output.image.Get());
    const auto dst = bufferLocation(*fallbackReadback.Get(), output.footprint);
    transition(list, *output.image.Get(), D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COPY_SOURCE);
    list.CopyTextureRegion(&dst, 0, 0, 0, &src, nullptr);
    transition(list, *output.image.Get(), D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
}

Sample current() noexcept
{
    UnityGraphicsD3D12RecordingState state{};
    if (!graphics || !graphics->CommandRecordingState(&state) || !state.commandList ||
        state.commandList->GetType() != D3D12_COMMAND_LIST_TYPE_DIRECT)
        return {};
    return {reinterpret_cast<uintptr_t>(state.commandList),
            Microsoft::WRL::ComPtr<ID3D12Fence>(graphics->GetFrameFence()), graphics->GetNextFrameFenceValue()};
}

#ifdef GLX_RR_N3_UNITY_LIVE
int optimalId = -1, allocateId = -1, releaseId = -1;
char pluginDirectory[MAX_PATH]{}, logDirectory[MAX_PATH]{}, optimalError[256]{};
struct OptimalReport {
    int32_t init{-1}, bind{-1}, support{-1}, optimal{-1}, shutdown{-1};
    uint32_t width{}, height{};
} optimalReport;
std::atomic<bool> optimalFinished{};

GlxRRViewportDesc smokeViewport() noexcept
{
    GlxRRViewportDesc desc{sizeof(desc), 42, 1280, 720, 1920, 1080,
        GLX_RR_MODE_QUALITY, GLX_RR_PRESET_F, 1, 1, 0};
    for (unsigned i = 0; i < 16; i += 5) {
        desc.worldToCameraView[i] = 1;
        desc.cameraViewToWorld[i] = 1;
    }
    return desc;
}

void initializeLive(ID3D12Device& device, OptimalReport& report) noexcept
{
    const GlxRRInitDesc init{sizeof(init), pluginDirectory, logDirectory, "0", "2022.3.62f1", 2, 0};
    report.init = glx_rr_init(&init);
    if (report.init != GLX_RR_OK) return;
    report.bind = glx_rr_set_d3d12_device(&device);
    if (report.bind != GLX_RR_OK) return;
    GlxRRAdapterInfo adapter{sizeof(adapter), {}, sizeof(LUID)};
    const auto luid = device.GetAdapterLuid();
    std::memcpy(adapter.deviceLuid, &luid, sizeof(luid));
    GlxRRSupport support{sizeof(support)};
    report.support = glx_rr_query_support(&adapter, &support);
    if (report.support != GLX_RR_OK || !support.supported) return;
    const auto viewport = smokeViewport();
    report.optimal = glx_rr_get_optimal_settings(&viewport, &report.width, &report.height);
}

void recordOptimal() noexcept
{
    auto* device = graphics ? graphics->GetDevice() : nullptr;
    if (!device || !current().list) {
        strcpy_s(optimalError, "Unity D3D12 command list/device unavailable");
    } else {
        auto& r = optimalReport;
        initializeLive(*device, r);
        if (r.optimal != GLX_RR_OK) glx_rr_get_last_error(optimalError, sizeof(optimalError));
        if (r.init == GLX_RR_OK) {
            r.shutdown = glx_rr_shutdown();
            if (r.shutdown != GLX_RR_OK && r.optimal == GLX_RR_OK)
                glx_rr_get_last_error(optimalError, sizeof(optimalError));
        }
    }
    optimalFinished.store(true, std::memory_order_release);
}

struct AllocationReport {
    OptimalReport init;
    Sample sample;
    HRESULT upload{E_PENDING};
    int32_t options{-1}, token{-1}, constants{-1}, tags{-1}, allocate{-1}, vram{-1}, free{-1};
    uint64_t estimatedBytes{}, completed{};
} allocation;
std::atomic<bool> allocationRecorded{}, allocationReleased{};
bool liveEvaluation{};
struct EvaluationReport {
    int32_t token{-1}, constants{-1}, options{-1}, tags{-1}, evaluate{-1};
    bool fallbackCopied{};
} evaluation;

template<class T>
T* sdkExport(const char* name) noexcept
{
    return reinterpret_cast<T*>(GetProcAddress(session.module, name));
}

GlxRRConstants smokeAbiConstants() noexcept
{
    GlxRRConstants c{};
    constexpr float nearPlane = .1f, farPlane = 100.f;
    const float a = nearPlane / (nearPlane - farPlane), b = -farPlane * a;
    c.cameraViewToClip[0] = 1.125f; c.cameraViewToClip[5] = 2.f;
    c.cameraViewToClip[10] = a; c.cameraViewToClip[11] = 1; c.cameraViewToClip[14] = b;
    c.clipToCameraView[0] = 1.f / 1.125f; c.clipToCameraView[5] = .5f;
    c.clipToCameraView[11] = 1.f / b; c.clipToCameraView[14] = 1; c.clipToCameraView[15] = -a / b;
    for (unsigned i = 0; i < 16; i += 5) c.prevClipToClip[i] = c.clipToPrevClip[i] = 1;
    c.mvecScaleX = c.mvecScaleY = 1;
    c.cameraRight[0] = c.cameraUp[1] = c.cameraForward[2] = 1;
    c.cameraNear = nearPlane; c.cameraFar = farPlane;
    c.cameraFOV = .927295218f; c.aspectRatio = 16.f / 9;
    c.depthInverted = c.reset = 1;
    return c;
}

sl::Constants smokeConstants() noexcept
{
    sl::Constants result{};
    n3::constants(smokeAbiConstants(), result);
    return result;
}

sl::Result tagLiveFrame(PFun_slSetTagForFrame& setTags, const sl::FrameToken& token,
    const sl::ViewportHandle& viewport, ID3D12GraphicsCommandList& list) noexcept
{
    std::array<sl::Resource, GLX_RR_SEMANTIC_SSS - 1> resources{};
    std::array<sl::ResourceTag, resources.size()> tags{};
    for (unsigned i = 0; i < tags.size(); ++i) {
        const auto& texture = textures[i + 1];
        const auto& binding = texture.binding;
        if (!texture.image || !n3::matchesSyntheticTexture(*texture.image.Get(), binding))
            return sl::Result::eErrorInvalidParameter;
        auto& resource = resources[i];
        resource.native = texture.image.Get();
        resource.state = binding.resourceState;
        resource.width = binding.width; resource.height = binding.height; resource.nativeFormat = binding.dxgiFormat;
        tags[i] = sl::ResourceTag(&resource, n3::types[i + 1], sl::ResourceLifecycle::eValidUntilPresent);
    }
    return setTags(token, viewport, tags.data(), static_cast<uint32_t>(tags.size()), &list);
}

void allocateLive(ID3D12Device& device, ID3D12GraphicsCommandList& list, bool omitBootstrapTags = false) noexcept
{
    auto& r = allocation;
    initializeLive(device, r.init);
    const auto desc = smokeViewport();
    if (r.init.optimal != GLX_RR_OK || r.init.width != desc.inputWidth || r.init.height != desc.inputHeight) return;
    inputWidth = desc.inputWidth; inputHeight = desc.inputHeight;
    outputWidth = desc.outputWidth; outputHeight = desc.outputHeight;
    r.upload = uploadSyntheticTextures(device, list);
    if (FAILED(r.upload)) return;
    PFun_slDLSSDSetOptions* setOptions{};
    if (lookup("slDLSSDSetOptions", setOptions).code != GLX_RR_OK) return;
    auto* frameToken = sdkExport<PFun_slGetNewFrameToken>("slGetNewFrameToken");
    auto* setConstants = sdkExport<PFun_slSetConstants>("slSetConstants");
    auto* setTags = sdkExport<PFun_slSetTagForFrame>("slSetTagForFrame");
    auto* allocateResources = sdkExport<PFun_slAllocateResources>("slAllocateResources");
    if (!frameToken || !setConstants || !setTags || !allocateResources) return;
    const sl::ViewportHandle viewport(desc.viewportId);
    sl::DLSSDOptions initial{};
    if (!options(desc, initial)) return;
    r.options = static_cast<int32_t>(setOptions(viewport, initial));
    if (r.options) return;
    constexpr uint32_t bootstrapIndex = 0;
    sl::FrameToken* token{};
    r.token = static_cast<int32_t>(frameToken(token, &bootstrapIndex));
    if (r.token || !token) return;
    const auto constants = smokeConstants();
    r.constants = static_cast<int32_t>(setConstants(constants, *token, viewport));
    if (r.constants) return;
    if (!omitBootstrapTags) {
        r.tags = static_cast<int32_t>(tagLiveFrame(*setTags, *token, viewport, list));
        if (r.tags) return;
    }
    r.allocate = static_cast<int32_t>(allocateResources(&list, sl::kFeatureDLSS_RR, viewport));
}

void evaluateLive(ID3D12GraphicsCommandList& list, bool omitViewport) noexcept
{
    if (allocation.allocate != static_cast<int32_t>(sl::Result::eOk)) return;
    const auto desc = smokeViewport();
    const sl::ViewportHandle viewport(desc.viewportId);
    auto* getToken = sdkExport<PFun_slGetNewFrameToken>("slGetNewFrameToken");
    auto* setConstants = sdkExport<PFun_slSetConstants>("slSetConstants");
    auto* setTags = sdkExport<PFun_slSetTagForFrame>("slSetTagForFrame");
    auto* evaluate = sdkExport<PFun_slEvaluateFeature>("slEvaluateFeature");
    PFun_slDLSSDSetOptions* setOptions{};
    sl::DLSSDOptions perFrame{};
    if (!getToken || !setConstants || !setTags || !evaluate || !options(desc, perFrame) ||
        lookup("slDLSSDSetOptions", setOptions).code != GLX_RR_OK) return;

    constexpr uint32_t index = 1;
    sl::FrameToken* token{};
    auto& r = evaluation;
    r.token = static_cast<int32_t>(getToken(token, &index));
    if (r.token || !token) return;
    const auto constants = smokeConstants();
    r.constants = static_cast<int32_t>(setConstants(constants, *token, viewport));
    if (r.constants) return;
    r.options = static_cast<int32_t>(setOptions(viewport, perFrame));
    if (r.options) return;
    r.tags = static_cast<int32_t>(tagLiveFrame(*setTags, *token, viewport, list));
    if (r.tags) return;
    const sl::BaseStructure* inputs[]{&viewport};
    r.evaluate = static_cast<int32_t>(evaluate(sl::kFeatureDLSS_RR, *token,
        omitViewport ? nullptr : inputs, omitViewport ? 0u : 1u, &list));
}

uint64_t allocationCompleted() noexcept
{
    return allocation.sample.fence ? allocation.sample.fence->GetCompletedValue() : 0;
}

void recordAllocate(bool omitBootstrapTags) noexcept
{
    allocation.sample = current();
    if (allocation.sample.list && allocation.sample.fence && allocation.sample.target) {
        auto* device = graphics->GetDevice();
        if (device) allocateLive(*device, *reinterpret_cast<ID3D12GraphicsCommandList*>(allocation.sample.list), omitBootstrapTags);
    }
    allocationRecorded.store(true, std::memory_order_release);
}

void recordRelease() noexcept
{
    auto& r = allocation;
    r.completed = allocationCompleted();
    if (r.completed == UINT64_MAX || (r.sample.target && r.completed < r.sample.target)) {
        allocationReleased.store(true, std::memory_order_release);
        return;
    }
    const sl::ViewportHandle viewport(smokeViewport().viewportId);
    if (r.allocate == 0) {
        PFun_slDLSSDGetState* queryState{};
        sl::DLSSDState state{};
        if (lookup("slDLSSDGetState", queryState).code == GLX_RR_OK) {
            r.vram = static_cast<int32_t>(queryState(viewport, state));
            r.estimatedBytes = state.estimatedVRAMUsageInBytes;
        }
    }
    if (r.allocate >= 0 && session.module) {
        auto* freeResources = sdkExport<PFun_slFreeResources>("slFreeResources");
        if (freeResources) r.free = static_cast<int32_t>(freeResources(sl::kFeatureDLSS_RR, viewport));
    }
    if (r.init.init == GLX_RR_OK) r.init.shutdown = glx_rr_shutdown();
    if (r.init.init != GLX_RR_OK || r.init.shutdown == GLX_RR_OK) {
        textures = {};
        fallbackReadback.Reset();
    }
    allocationReleased.store(true, std::memory_order_release);
}

int queueCreateId = -1, queueFrameId = -1, queueReleaseId = -1, queueBootstrapId = -1, queueBindOutputId = -1, queueShutdownId = -1;
int queueBatchCreateId = -1, viewProbeId = -1;
IUnityGraphicsD3D12v8* queueGraphics{};
SRWLOCK queueGate = SRWLOCK_INIT;
struct QueueGuard {
    QueueGuard() { AcquireSRWLockExclusive(&queueGate); }
    ~QueueGuard() { ReleaseSRWLockExclusive(&queueGate); }
};
struct QueueWitness {
    int32_t id{};
    uint32_t frameIndex{}, submitThread{}, recordThread{};
    uint64_t generation{}, completedWhenRecorded{};
    Sample sample;
    ComPtr<ID3D12Resource> readback;
    std::array<ComPtr<ID3D12Resource>, 2> overlapScratch;
    EvaluationReport sdk;
    uint32_t sdkFrame{UINT32_MAX};
};
struct QueueFixture {
    n4::SubmissionRing ring;
    n4::TextureSet registry{};
    Viewport viewport{};
    Sample upload, bootstrap, batchCreate;
    uint64_t expectedRelease{};
    uint32_t batchCreateCalls{};
    std::array<QueueWitness, 2> frames;
    HRESULT createResult{E_PENDING};
    uint32_t blocked{}, released{}, rejected{};
    bool stopping{}, live{}, controlledFailure{}, reuseViewport{}, hostOutput{}, omitBootstrapTags{}, overlapLoad{};
    uint32_t generationCount{2}, hostReleaseThread{}, hostBindResult{};
    std::array<uint32_t, 6> sdkCalls{};
    uint64_t hostDesc{};
    OptimalReport init;
    EvaluationReport bootstrapSdk;
    uint32_t bootstrapToken{UINT32_MAX};
    int32_t freeResult{-1}, shutdownResult{-1};
    uint64_t releaseCompleted{}, releaseReceipt{}, hostRetiredReceipt{};
    uint32_t shutdownBlocked{}, shutdownThread{};
} queueFixture;

void queueSdkFrame(const n4::FrameWork& work, ID3D12GraphicsCommandList& list, uint32_t index,
    const sl::DLSSDOptions& frameOptions, bool omitViewport, EvaluationReport& report, uint32_t& observedToken,
    n4::GenerationHost* host = nullptr, int32_t allocateTicket = 0) noexcept
{
    const auto& frame = work.frame;
    const sl::ViewportHandle viewport(frame.viewport);
    auto* getToken = sdkExport<PFun_slGetNewFrameToken>("slGetNewFrameToken");
    auto* setConstants = sdkExport<PFun_slSetConstants>("slSetConstants");
    auto* setTags = sdkExport<PFun_slSetTagForFrame>("slSetTagForFrame");
    PFun_slDLSSDSetOptions* setOptions{};
    if (!getToken || !setConstants || !setTags || lookup("slDLSSDSetOptions", setOptions).code != GLX_RR_OK) return;
    auto& calls = queueFixture.sdkCalls;
    sl::FrameToken* token{};
    ++calls[0];
    report.token = static_cast<int32_t>(getToken(token, &index));
    if (report.token || !token) return;
    observedToken = static_cast<uint32_t>(*token);
    if (observedToken != index) return;
    ++calls[1];
    report.constants = static_cast<int32_t>(setConstants(frame.constants, *token, viewport));
    if (report.constants) return;
    ++calls[2];
    report.options = static_cast<int32_t>(setOptions(viewport, frameOptions));
    if (report.options) return;
    std::array<sl::Resource, n3::fallback - 1> resources{};
    std::array<sl::ResourceTag, n3::fallback - 1> tags{};
    if (index || !queueFixture.omitBootstrapTags) {
        for (unsigned i = 0; i < frame.tagCount; ++i) {
            const auto& binding = frame.slots[i + 1];
            auto& resource = resources[i];
            resource.native = work.textures.slots[i + 1].Get();
            resource.state = binding.resourceState;
            resource.width = binding.width; resource.height = binding.height; resource.nativeFormat = binding.dxgiFormat;
            tags[i] = sl::ResourceTag(&resource, n3::types[i + 1], sl::ResourceLifecycle::eValidUntilPresent);
        }
        ++calls[3];
        report.tags = static_cast<int32_t>(setTags(*token, viewport, tags.data(), frame.tagCount, &list));
        if (report.tags) return;
    }
    if (!index) {
        if (auto* allocate = sdkExport<PFun_slAllocateResources>("slAllocateResources")) {
            if (host && !host->noteAllocationAttempt(1, allocateTicket)) return;
            ++calls[4];
            report.evaluate = static_cast<int32_t>(allocate(&list, sl::kFeatureDLSS_RR, viewport));
        }
    } else if (auto* evaluate = sdkExport<PFun_slEvaluateFeature>("slEvaluateFeature")) {
        ++calls[5];
        const sl::BaseStructure* inputs[]{&viewport};
        report.evaluate = static_cast<int32_t>(evaluate(sl::kFeatureDLSS_RR, *token,
            omitViewport ? nullptr : inputs, omitViewport ? 0u : 1u, &list));
    }
    list.SetComputeRootSignature(nullptr);
}

uint64_t completedValue(const Sample& sample) noexcept
{
    return sample.fence ? sample.fence->GetCompletedValue() : 0;
}

GlxRRResult queueDeviceState(QueueFixture& q) noexcept
{
    const auto result = q.ring.reclaim();
    if (result != GLX_RR_OK || completedValue(q.upload) != UINT64_MAX) return result;
    q.ring.markDeviceLost();
    return GLX_RR_E_DEVICE;
}

bool uploaded(const QueueFixture& q) noexcept
{
    const auto completed = completedValue(q.upload);
    return q.registry.generation && q.upload.target && completed != UINT64_MAX && completed >= q.upload.target;
}

void queueCreate(uintptr_t generation) noexcept
{
    auto& q = queueFixture;
    if (q.registry.generation || generation != q.released + 1 || generation > q.generationCount || !q.ring.resume()) return;
    q.createResult = E_UNEXPECTED;
    q.frames = {};
    q.upload = current();
    auto* device = graphics ? graphics->GetDevice() : nullptr;
    if (!q.upload.list || !q.upload.target || !q.upload.fence || !device) return;
    auto* list = reinterpret_cast<ID3D12GraphicsCommandList*>(q.upload.list);
    auto desc = smokeViewport();
    if (q.live) {
        if (generation == 1) initializeLive(*device, q.init);
        if (q.init.optimal != GLX_RR_OK || q.init.width != desc.inputWidth || q.init.height != desc.inputHeight) {
            if (q.init.init == GLX_RR_OK) q.shutdownResult = glx_rr_shutdown();
            return;
        }
        if (!q.reuseViewport) desc.viewportId += static_cast<uint32_t>(generation - 1);
    } else {
        desc.inputWidth = generation == 1 ? 64 : 80;
        desc.inputHeight = generation == 1 ? 36 : 45;
        desc.outputWidth = generation == 1 ? 96 : 128;
        desc.outputHeight = generation == 1 ? 54 : 72;
    }
    inputWidth = desc.inputWidth; inputHeight = desc.inputHeight;
    outputWidth = desc.outputWidth; outputHeight = desc.outputHeight;
    q.createResult = uploadSyntheticTextures(*device, *list, false, q.reuseViewport && generation == 2);
    if (FAILED(q.createResult)) {
        textures = {};
        if (q.live) q.shutdownResult = glx_rr_shutdown();
        return;
    }
    q.stopping = false;
    q.registry.generation = generation;
    q.hostBindResult = 0;
    q.hostDesc = 0;
    q.bootstrapSdk = {};
    q.bootstrapToken = UINT32_MAX;
    q.freeResult = -1;
    q.viewport = {static_cast<uint32_t>(generation), desc, false};
    for (unsigned i = 1; i <= fallbackSlot; ++i) {
        textures[i].binding.resourceGeneration = generation;
        q.registry.slots[i] = std::move(textures[i].image);
    }
}

GlxRRResult queueSubmit(uint64_t generation, uint32_t frameIndex, n4::BootstrapIds& ids, bool expiryProbe = false, bool wholeBatch = false)
{
    auto& q = queueFixture;
    ids = {};
    if (queueDeviceState(q) != GLX_RR_OK) return GLX_RR_E_DEVICE;
    if (!generation || generation != q.registry.generation || frameIndex < (generation - 1) * 2 + 1 ||
        frameIndex > generation * 2 || !uploaded(q)) return GLX_RR_E_INVALID_ARG;
    if (q.stopping) return GLX_RR_E_UNAVAILABLE;
    auto& witness = q.frames[(frameIndex - 1) % 2];
    if (expiryProbe ? (!witness.id || frameIndex % 2) : witness.id != 0) return GLX_RR_E_INVALID_ARG;
    std::array<GlxRRResourceDesc, 8> guides{};
    unsigned count{};
    for (unsigned i = 1; i < GLX_RR_SEMANTIC_SSS; ++i)
        if (i != outputSlot) guides[count++] = textures[i].binding;
    auto constants = smokeAbiConstants();
    constants.reset = frameIndex % 2;
    const GlxRRFrameDesc frame{sizeof(frame), q.viewport.desc.viewportId, frameIndex, 1, 1,
        constants, guides.data(), count, textures[fallbackSlot].binding, textures[outputSlot].binding};
    n4::FrameWork work{};
    const auto captured = n4::captureFrame(q.viewport, frame, q.registry, work, q.hostOutput);
    if (captured.code != GLX_RR_OK) return captured.code;
    auto result = GLX_RR_OK;
    if (frameIndex % 2) {
        ViewportCommand allocate{};
        const auto prepared = prepare(q.viewport, GLX_RR_EVENT_VIEWPORT_ALLOCATE, q.viewport.handle, nullptr, allocate);
        if (prepared.code != GLX_RR_OK) return prepared.code;
        ViewportCommand create{};
        if (wholeBatch) {
            const auto created = prepare({}, GLX_RR_EVENT_VIEWPORT_CREATE, 0, &q.viewport.desc, create);
            if (created.code != GLX_RR_OK) return created.code;
            create.viewport.handle = q.viewport.handle;
        }
        result = q.ring.enqueueBootstrap(frameIndex, allocate, work, ids, wholeBatch ? &create : nullptr);
    } else {
        result = q.ring.enqueue(frameIndex, work, ids.evaluate);
    }
    if (result == GLX_RR_OK && !expiryProbe) {
        witness.id = ids.evaluate;
        witness.frameIndex = frameIndex;
        witness.generation = generation;
        witness.submitThread = GetCurrentThreadId();
    }
    return result;
}

void queueBindOutput(void* buffer) noexcept
{
    auto& q = queueFixture;
    if (!queueGraphics || !uploaded(q) || q.stopping || !q.ring.drained() || q.hostOutput) return;
    auto* resource = static_cast<ID3D12Resource*>(buffer);
    if (!resource) { q.hostBindResult = 2; return; }
    const auto actual = resource->GetDesc();
    q.hostDesc = (uint64_t(actual.Format) << 32) | uint32_t(actual.Flags);
    auto binding = textures[outputSlot].binding;
    binding.nativeResource = reinterpret_cast<uintptr_t>(resource);
    if (!n3::matchesSyntheticTexture(*resource, binding, true)) { q.hostBindResult = 3; return; }
    q.hostBindResult = 1;
    q.registry.slots[outputSlot] = resource;
    textures[outputSlot].binding = binding;
    q.hostOutput = true;
}

void queueBatchCreate(int32_t id) noexcept
{
    auto& q = queueFixture;
    const auto* work = queueDeviceState(q) == GLX_RR_OK ? q.ring.claim(GLX_RR_EVENT_VIEWPORT_CREATE, id) : nullptr;
    if (!work) { ++q.rejected; return; }
    const auto& create = std::get<ViewportCommand>(*work);
    auto sample = current();
    if (q.batchCreateCalls || create.viewport.handle != q.viewport.handle || !sample.list || !sample.fence ||
        !sample.target || completedValue(sample) >= sample.target) {
        q.ring.finish(id, {GLX_RR_E_DEVICE, GLX_RR_OUTCOME_NOT_SUBMITTED});
        return;
    }
    q.batchCreate = std::move(sample);
    ++q.batchCreateCalls;
    q.ring.finish(id, {GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS}, {q.batchCreate.fence, q.batchCreate.target});
}

void queueBootstrap(int32_t id) noexcept
{
    auto& q = queueFixture;
    const auto* work = queueDeviceState(q) == GLX_RR_OK ? q.ring.claim(GLX_RR_EVENT_VIEWPORT_ALLOCATE, id) : nullptr;
    if (!work) { ++q.rejected; return; }
    const auto& batch = std::get<n4::BootstrapWork>(*work);
    const auto& frame = batch.firstFrame;
    auto sample = current();
    if ((q.expectedRelease && (!q.batchCreate.list || q.batchCreate.list != sample.list ||
        q.batchCreate.fence.Get() != sample.fence.Get() || q.batchCreate.target != sample.target)) ||
        q.bootstrap.list || frame.textures.generation != q.registry.generation ||
        batch.allocate.viewport.handle != q.viewport.handle || !sample.list || !sample.fence ||
        !sample.target || completedValue(sample) >= sample.target) {
        q.ring.finish(id, {GLX_RR_E_DEVICE, GLX_RR_OUTCOME_NOT_SUBMITTED});
        return;
    }
    auto& list = *reinterpret_cast<ID3D12GraphicsCommandList*>(sample.list);
    for (const unsigned i : {static_cast<unsigned>(GLX_RR_SEMANTIC_INPUT_COLOR), fallbackSlot}) {
        auto& texture = *frame.textures.slots[i].Get();
        const auto state = static_cast<D3D12_RESOURCE_STATES>(frame.frame.slots[i].resourceState);
        const auto dst = textureLocation(texture);
        const auto src = bufferLocation(*textures[i].upload.Get(), textures[i].footprint);
        transition(list, texture, state, D3D12_RESOURCE_STATE_COPY_DEST);
        list.CopyTextureRegion(&dst, 0, 0, 0, &src, nullptr);
        transition(list, texture, D3D12_RESOURCE_STATE_COPY_DEST, state);
    }
    if (q.hostOutput) queueGraphics->RequestResourceState(frame.textures.slots[outputSlot].Get(), D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    if (q.live) queueSdkFrame(frame, list, 0, batch.allocate.initial, false, q.bootstrapSdk, q.bootstrapToken);
    if (q.hostOutput) queueGraphics->NotifyResourceState(frame.textures.slots[outputSlot].Get(), D3D12_RESOURCE_STATE_UNORDERED_ACCESS, true);
    const bool allocated = !q.live || q.bootstrapSdk.evaluate == 0;
    q.ring.finish(id, allocated ? n3::Result{GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS} :
        n3::Result{GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_NOT_SUBMITTED}, {sample.fence, sample.target});
    q.bootstrap = std::move(sample);
}

void queueRecord(int32_t id) noexcept
{
    auto& q = queueFixture;
    const auto* work = queueDeviceState(q) == GLX_RR_OK ? q.ring.claim(GLX_RR_EVENT_EVALUATE, id) : nullptr;
    if (!work) { ++q.rejected; return; }
    const auto& ticket = std::get<n4::FrameWork>(*work);
    auto& witness = q.frames[(ticket.frame.index - 1) % 2];
    witness.recordThread = GetCurrentThreadId();
    witness.sample = current();
    const auto completedAtEntry = completedValue(witness.sample);
    auto* device = graphics ? graphics->GetDevice() : nullptr;
    if (!q.bootstrap.list || q.bootstrap.fence.Get() != witness.sample.fence.Get() ||
        (ticket.frame.index % 2 && (q.bootstrap.list != witness.sample.list || q.bootstrap.target != witness.sample.target)) ||
        witness.id != id || !device || !witness.sample.list || !witness.sample.fence || !witness.sample.target ||
        completedAtEntry >= witness.sample.target ||
        FAILED(makeBuffer(*device, outputFootprintBytes, D3D12_HEAP_TYPE_READBACK,
            D3D12_RESOURCE_STATE_COPY_DEST, witness.readback))) {
        q.ring.finish(id, {GLX_RR_E_DEVICE, GLX_RR_OUTCOME_NOT_SUBMITTED});
        return;
    }
    constexpr UINT64 scratchBytes = 32ull * 1024 * 1024;
    const bool load = q.overlapLoad && ticket.frame.index % 2 != 0;
    auto& scratch = witness.overlapScratch;
    if (load && (FAILED(makeBuffer(*device, scratchBytes, D3D12_HEAP_TYPE_DEFAULT, D3D12_RESOURCE_STATE_COPY_SOURCE, scratch[0])) ||
        FAILED(makeBuffer(*device, scratchBytes, D3D12_HEAP_TYPE_DEFAULT, D3D12_RESOURCE_STATE_COPY_DEST, scratch[1])))) {
        q.ring.finish(id, {GLX_RR_E_DEVICE, GLX_RR_OUTCOME_NOT_SUBMITTED});
        return;
    }
    auto& list = *reinterpret_cast<ID3D12GraphicsCommandList*>(witness.sample.list);
    auto& target = *ticket.textures.slots[outputSlot].Get();
    auto& fallback = *ticket.textures.slots[fallbackSlot].Get();
    const auto targetLocation = textureLocation(target);
    if (q.hostOutput) queueGraphics->RequestResourceState(&target, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    n3::Result result{GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS};
    transition(list, target, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COPY_DEST);
    if (q.live) {
        const auto sentinel = bufferLocation(*textures[outputSlot].upload.Get(), textures[outputSlot].footprint);
        list.CopyTextureRegion(&targetLocation, 0, 0, 0, &sentinel, nullptr);
        transition(list, target, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        if (q.bootstrapSdk.evaluate == 0)
            queueSdkFrame(ticket, list, ticket.frame.index, ticket.frame.perFrame,
                q.controlledFailure && ticket.frame.index == 4, witness.sdk, witness.sdkFrame);
        if (witness.sdk.evaluate != 0) {
            transition(list, target, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COPY_DEST);
            list.CopyResource(&target, &fallback);
            transition(list, target, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
            witness.sdk.fallbackCopied = true;
            result = {GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_SPATIAL_FALLBACK};
        }
    } else {
        const auto source = textureLocation(fallback);
        const D3D12_BOX marker{ticket.frame.index, 0, 0, ticket.frame.index + 1, 1, 1};
        const D3D12_BOX firstRow{1, 0, 0, outputWidth, 1, 1};
        const D3D12_BOX remainingRows{0, 1, 0, outputWidth, outputHeight, 1};
        list.CopyTextureRegion(&targetLocation, 0, 0, 0, &source, &marker);
        list.CopyTextureRegion(&targetLocation, 1, 0, 0, &source, &firstRow);
        list.CopyTextureRegion(&targetLocation, 0, 1, 0, &source, &remainingRows);
        transition(list, target, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    }
    transition(list, target, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COPY_SOURCE);
    const auto destination = bufferLocation(*witness.readback.Get(), textures[outputSlot].footprint);
    list.CopyTextureRegion(&destination, 0, 0, 0, &targetLocation, nullptr);
    transition(list, target, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    if (q.hostOutput) queueGraphics->NotifyResourceState(&target, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, true);
    if (load) {
        for (unsigned i = 0; i < 128; ++i) {
            auto& src = *scratch[i % 2].Get();
            auto& dst = *scratch[(i + 1) % 2].Get();
            list.CopyBufferRegion(&dst, 0, &src, 0, scratchBytes);
            transition(list, src, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_COPY_DEST);
            transition(list, dst, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_COPY_SOURCE);
        }
    }
    q.ring.finish(id, result, {witness.sample.fence, witness.sample.target});
    witness.completedWhenRecorded = completedValue(witness.sample);
}

void queueRelease(uintptr_t receipt) noexcept
{
    auto& q = queueFixture;
    if ((q.expectedRelease && receipt != q.expectedRelease) || !static_cast<uint32_t>(receipt) ||
        (static_cast<uint64_t>(receipt) >> 32) != q.registry.generation) {
        ++q.blocked;
        return;
    }
    if (queueDeviceState(q) != GLX_RR_OK || !q.stopping || !uploaded(q) || !q.ring.drained()) { ++q.blocked; return; }
    if (q.live) {
        const auto& lastFrame = q.frames[q.frames[1].sample.list ? 1 : 0].sample;
        q.releaseCompleted = completedValue(lastFrame.list ? lastFrame : q.upload);
        if (q.bootstrapSdk.evaluate >= 0 && q.freeResult != 0) {
            auto* freeResources = sdkExport<PFun_slFreeResources>("slFreeResources");
            if (!freeResources) return;
            q.freeResult = static_cast<int32_t>(freeResources(sl::kFeatureDLSS_RR, sl::ViewportHandle(q.viewport.desc.viewportId)));
            if (q.freeResult) return;
        }
    }
    q.hostReleaseThread = GetCurrentThreadId();
    q.hostOutput = false;
    q.frames = {};
    q.registry = {};
    textures = {};
    bindingCount = 0;
    q.upload = {};
    q.bootstrap = {};
    q.createResult = E_PENDING;
    q.releaseReceipt = receipt;
    ++q.released;
}

void queueExitWitness(const char* event) noexcept
{
    const auto& q = queueFixture;
    if (!q.live) return;
    wchar_t path[MAX_PATH]{};
    const auto length = GetEnvironmentVariableW(L"GLX_RR_EXIT_TRACE", path, MAX_PATH);
    if (!length || length >= MAX_PATH) return;
    char line[512]{};
    const auto bytes = std::snprintf(line, sizeof(line),
        "%s thread=%lu generation=%llu drained=%u released=%u receipt=%llu hostRetired=%llu sdkLoaded=%u shutdown=%d shutdownThread=%u\n",
        event, GetCurrentThreadId(), static_cast<unsigned long long>(q.registry.generation),
        static_cast<unsigned>(q.ring.drained()), q.released, static_cast<unsigned long long>(q.releaseReceipt),
        static_cast<unsigned long long>(q.hostRetiredReceipt),
        static_cast<unsigned>(session.initialized || GetModuleHandleW(L"sl.interposer.dll") != nullptr),
        q.shutdownResult, q.shutdownThread);
    if (bytes <= 0 || bytes >= sizeof(line)) return;
    auto file = CreateFileW(path, FILE_APPEND_DATA, FILE_SHARE_READ, nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return;
    DWORD written{};
    WriteFile(file, line, static_cast<DWORD>(bytes), &written, nullptr);
    CloseHandle(file);
}

enum class FallbackControl : int32_t { LiveAllocation, Copy, ForeignFence, SkipCopy };

struct AllocationHostFixture {
    n4::GenerationHost host;
    FallbackControl control{};
    ComPtr<ID3D12Fence> foreignFence;
    int32_t tickets[3]{};
    bool active{}, prepared{}, readbackVerified{}, retired{}, frameRecorded{}, finishAccepted{};
    uint32_t handle{}, token{UINT32_MAX};
    Sample upload, frame, release;
    OptimalReport init;
    EvaluationReport alloc;
    HRESULT uploadCode{E_PENDING};
    int32_t freeCode{-1}, shutdownCode{-1};
    uint32_t errors{}, freeCalls{}, shutdownCalls{};
} allocationHost;

void fallbackHostExit(const char* event) noexcept
{
    auto& a = allocationHost;
    if (!a.active || a.control == FallbackControl::LiveAllocation) return;
    if (!a.retired) a.host.markDeviceLost();
    char line[220]{};
    std::snprintf(line, sizeof(line), "[W2b fallback exit] %s mode=%d recorded=%d finish=%d retired=%d textureHeld=%d SDK=%d",
        event, int(a.control), int(a.frameRecorded), int(a.finishAccepted), int(a.retired), int(bool(textures[outputSlot].image)),
        int(session.module || GetModuleHandleW(L"sl.interposer.dll")));
    if (auto* logger = interfaces->Get<IUnityLog>()) UNITY_LOG(logger, line);
}

void allocationHostRecord(int event, uintptr_t ticket) noexcept
{
    auto& a = allocationHost;
    const auto s = current();
    if (event == queueCreateId) {
        auto* d = graphics->GetDevice();
        if (!d || !s.list || !s.fence || !s.target || a.upload.list) { ++a.errors; return; }
        a.upload = s;
        const auto v = smokeViewport();
        if (a.control == FallbackControl::LiveAllocation) {
            initializeLive(*d, a.init);
            if (a.init.optimal || a.init.width != v.inputWidth || a.init.height != v.inputHeight) { ++a.errors; return; }
        }
        if (a.host.bind(1, *d, *s.fence.Get()) != GLX_RR_OK ||
            (a.control == FallbackControl::ForeignFence && FAILED(d->CreateFence(UINT64_MAX - 1, D3D12_FENCE_FLAG_NONE,
                IID_PPV_ARGS(a.foreignFence.GetAddressOf()))))) { ++a.errors; return; }
        inputWidth = v.inputWidth; inputHeight = v.inputHeight; outputWidth = v.outputWidth; outputHeight = v.outputHeight;
        a.uploadCode = uploadSyntheticTextures(*d, *reinterpret_cast<ID3D12GraphicsCommandList*>(s.list));
        return;
    }
    if (ticket <= 0 || ticket > INT32_MAX) { ++a.errors; return; }
    const int32_t id = static_cast<int32_t>(ticket);
    if (event == queueShutdownId) {
        if (!a.host.claimShutdown(1, id)) { ++a.errors; return; }
        ++a.shutdownCalls;
        a.shutdownCode = a.control == FallbackControl::LiveAllocation ? glx_rr_shutdown() : GLX_RR_OK;
        if (!a.host.finishShutdown(1, id, static_cast<GlxRRResult>(a.shutdownCode))) ++a.errors;
        return;
    }
    const auto kind = event == queueBatchCreateId ? GLX_RR_EVENT_VIEWPORT_CREATE :
        event == queueBootstrapId ? GLX_RR_EVENT_VIEWPORT_ALLOCATE :
        event == queueFrameId ? GLX_RR_EVENT_EVALUATE : GLX_RR_EVENT_VIEWPORT_RELEASE;
    const auto* work = a.host.claim(1, kind, id);
    if (!work || !s.list || !s.fence || !s.target) { ++a.errors; return; }
    auto& list = *reinterpret_cast<ID3D12GraphicsCommandList*>(s.list);
    n3::Result result{GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS};
    if (kind == GLX_RR_EVENT_VIEWPORT_CREATE) a.frame = s;
    else if (kind == GLX_RR_EVENT_VIEWPORT_ALLOCATE) {
        if (s.list != a.frame.list || s.target != a.frame.target || s.fence.Get() != a.frame.fence.Get()) {
            ++a.errors; a.host.markDeviceLost(); return;
        }
        if (a.control == FallbackControl::LiveAllocation) {
            const auto& batch = std::get<n4::BootstrapWork>(*work);
            queueSdkFrame(batch.firstFrame, list, 0, batch.allocate.initial, false, a.alloc, a.token, &a.host, id);
            if (a.alloc.evaluate != 0) result = {GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_NOT_SUBMITTED};
        } else result = {GLX_RR_E_UNAVAILABLE, GLX_RR_OUTCOME_NOT_SUBMITTED};
    } else if (kind == GLX_RR_EVENT_EVALUATE) {
        if (s.list != a.frame.list || s.target != a.frame.target || s.fence.Get() != a.frame.fence.Get()) {
            ++a.errors; a.host.markDeviceLost(); return;
        }
        recordFallback(list, a.control != FallbackControl::SkipCopy);
        recordFallbackReadback(list);
        a.frameRecorded = true;
        result = {GLX_RR_E_UNAVAILABLE, GLX_RR_OUTCOME_SPATIAL_FALLBACK};
        a.finishAccepted = a.host.finish(1, id, result, {a.foreignFence ? a.foreignFence : s.fence, s.target});
        if (!a.finishAccepted && a.control != FallbackControl::ForeignFence) ++a.errors;
        return;
    } else {
        a.release = s;
        if (a.host.needsSdkFree(1, id)) {
            ++a.freeCalls;
            auto* free = sdkExport<PFun_slFreeResources>("slFreeResources");
            if (free) a.freeCode = int32_t(free(sl::kFeatureDLSS_RR, sl::ViewportHandle(smokeViewport().viewportId)));
            if (a.freeCode || !a.host.noteSdkFreed(1, id)) result = {GLX_RR_E_STREAMLINE, GLX_RR_OUTCOME_NOT_SUBMITTED};
        }
    }
    if (!a.host.finish(1, id, result, {s.fence, s.target})) ++a.errors;
}

void queueShutdown(uintptr_t receipt) noexcept
{
    auto& q = queueFixture;
    if (!q.live || q.released != q.generationCount || q.registry.generation || !q.ring.drained() || !receipt ||
        receipt != q.hostRetiredReceipt || q.shutdownThread || !graphics || !graphics->GetDevice() ||
        queueDeviceState(q) != GLX_RR_OK) {
        ++q.shutdownBlocked;
        return;
    }
    q.shutdownResult = glx_rr_shutdown();
    q.shutdownThread = GetCurrentThreadId();
    queueExitWitness("sdk-shutdown-event");
}
#endif

void UNITY_INTERFACE_API record(int id, void* data) noexcept
{
#ifdef GLX_RR_N3_UNITY_LIVE
    if (id == optimalId) { recordOptimal(); return; }
    if (id == allocateId) { recordAllocate(data != nullptr); return; }
    if (id == releaseId) { recordRelease(); return; }
    if (id == queueCreateId || id == queueFrameId || id == queueReleaseId || id == queueBootstrapId ||
        id == queueBindOutputId || id == queueShutdownId || id == queueBatchCreateId) {
        QueueGuard lock;
        const auto value = reinterpret_cast<uintptr_t>(data);
        if (allocationHost.active) { allocationHostRecord(id, value); return; }
        if (id == queueCreateId) queueCreate(value);
        else if (id == queueReleaseId) queueRelease(value);
        else if (id == queueShutdownId) queueShutdown(value);
        else if (id == queueBindOutputId) queueBindOutput(data);
        else if (!value || value > INT32_MAX) ++queueFixture.rejected;
        else if (id == queueBatchCreateId) queueBatchCreate(static_cast<int32_t>(value));
        else if (id == queueBootstrapId) queueBootstrap(static_cast<int32_t>(value));
        else queueRecord(static_cast<int32_t>(value));
        return;
    }
#endif
    if (id == beginId) {
        before = current();
        if (before.list && before.fence && before.target) {
            auto* list = reinterpret_cast<ID3D12GraphicsCommandList*>(before.list);
            const auto flags = reinterpret_cast<uintptr_t>(data);
            auto* device = graphics->GetDevice();
#ifdef GLX_RR_N3_UNITY_LIVE
            if (liveEvaluation) {
                allocation.sample = before;
                if (device) {
                    allocateLive(*device, *list);
                    evaluateLive(*list, (flags & 4) != 0);
                }
                list->SetComputeRootSignature(nullptr);
                textureResult = allocation.upload;
                if (textureResult == S_OK && evaluation.evaluate != 0) {
                    evaluation.fallbackCopied = (flags & 2) != 0;
                    recordFallback(*list, evaluation.fallbackCopied);
                }
                allocationRecorded.store(true, std::memory_order_release);
            } else
#endif
            {
                textureResult = device ? uploadSyntheticTextures(*device, *list) : E_POINTER;
                if (textureResult == S_OK) recordFallback(*list, (flags & 2) != 0);
            }
            constexpr D3D12_VIEWPORT viewport{0, 0, 1, 1, 0, 1};
            constexpr D3D12_RECT scissor{0, 0, 1, 1};
            list->RSSetViewports(1, &viewport);
            list->RSSetScissorRects(1, &scissor);
            if (flags & 1) {
                // The fixture owns these values; Unity's public API cannot read the previous native bindings.
                constexpr D3D12_VIEWPORT fixtureViewport{8, 8, 16, 16, 0, 1};
                constexpr D3D12_RECT fixtureScissor{12, 12, 20, 20};
                list->RSSetViewports(1, &fixtureViewport);
                list->RSSetScissorRects(1, &fixtureScissor);
            }
        }
    } else if (id == endId) {
        after = current();
        if (textureResult == S_OK && after.list == before.list && after.fence.Get() == before.fence.Get() &&
            after.target == before.target)
            recordFallbackReadback(*reinterpret_cast<ID3D12GraphicsCommandList*>(after.list));
        finished.store(true, std::memory_order_release);
    }
}

void UNITY_INTERFACE_API graphicsEvent(UnityGfxDeviceEventType event) noexcept
{
    if (event == kUnityGfxDeviceEventShutdown) {
#ifdef GLX_RR_N3_UNITY_LIVE
        QueueGuard lock;
        auto& q = queueFixture;
        if (q.registry.generation || !q.ring.drained() || (q.live && session.initialized)) q.ring.markDeviceLost();
        queueExitWitness("unity-d3d12-device-shutdown");
        fallbackHostExit("device-shutdown");
        queueGraphics = nullptr;
#endif
        graphics = nullptr;
        return;
    }
    if (event != kUnityGfxDeviceEventInitialize || graphics || beginId < 0 ||
        unity->GetRenderer() != kUnityGfxRendererD3D12) return;
    graphics = interfaces->Get<IUnityGraphicsD3D12v7>();
    if (!graphics) return;
    const UnityD3D12PluginEventConfig modifying{kUnityD3D12GraphicsQueueAccess_DontCare,
        kUnityD3D12EventConfigFlag_ModifiesCommandBuffersState, false};
    const UnityD3D12PluginEventConfig observing{kUnityD3D12GraphicsQueueAccess_DontCare, 0, false};
    graphics->ConfigureEvent(beginId, &modifying);
    graphics->ConfigureEvent(endId, &observing);
#ifdef GLX_RR_N3_UNITY_LIVE
    graphics->ConfigureEvent(optimalId, &observing);
    graphics->ConfigureEvent(allocateId, &modifying);
    graphics->ConfigureEvent(releaseId, &observing);
    graphics->ConfigureEvent(queueCreateId, &observing);
    graphics->ConfigureEvent(queueFrameId, &modifying);
    graphics->ConfigureEvent(queueReleaseId, &observing);
    graphics->ConfigureEvent(queueBootstrapId, &modifying);
    graphics->ConfigureEvent(queueBindOutputId, &observing);
    graphics->ConfigureEvent(queueShutdownId, &observing);
    graphics->ConfigureEvent(queueBatchCreateId, &observing);
    graphics->ConfigureEvent(viewProbeId, &observing);
    queueGraphics = interfaces->Get<IUnityGraphicsD3D12v8>();
#endif
}
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* registry)
{
    interfaces = registry;
    unity = interfaces->Get<IUnityGraphics>();
    if (!unity) return;
#ifdef GLX_RR_N3_UNITY_LIVE
    beginId = unity->ReserveEventIDRange(13);
#else
    beginId = unity->ReserveEventIDRange(2);
#endif
    if (beginId < 0) return;
    endId = beginId + 1;
#ifdef GLX_RR_N3_UNITY_LIVE
    optimalId = beginId + 2;
    allocateId = beginId + 3;
    releaseId = beginId + 4;
    queueCreateId = beginId + 5;
    queueFrameId = beginId + 6;
    queueReleaseId = beginId + 7;
    queueBootstrapId = beginId + 8;
    queueBindOutputId = beginId + 9;
    queueShutdownId = beginId + 10;
    queueBatchCreateId = beginId + 11;
    viewProbeId = beginId + 12;
#endif
    unity->RegisterDeviceEventCallback(graphicsEvent);
    graphicsEvent(kUnityGfxDeviceEventInitialize);
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
{
    if (unity && beginId >= 0) unity->UnregisterDeviceEventCallback(graphicsEvent);
#ifdef GLX_RR_N3_UNITY_LIVE
    QueueGuard lock;
    queueExitWitness("unity-plugin-unload");
    queueGraphics = nullptr;
#endif
    before = {};
    after = {};
    finished.store(false, std::memory_order_relaxed);
    beginId = endId = -1;
    graphics = nullptr;
}

extern "C" UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n3_preflight_event(int* first, int* last)
{
    *first = beginId;
    *last = endId;
    return beginId < 0 || claimed.exchange(true, std::memory_order_relaxed) ? nullptr : static_cast<UnityRenderingEventAndData>(record);
}

extern "C" int UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n3_preflight_result(uint64_t* values)
{
    if (!finished.load(std::memory_order_acquire)) return 0;
    values[0] = before.list;
    values[1] = after.list;
    values[2] = before.target;
    values[3] = after.target;
    values[4] = after.fence ? after.fence->GetCompletedValue() : 0;
    values[5] = static_cast<uint32_t>(textureResult);
    values[6] = bindingCount;
    if (!before.list || before.list != after.list || !before.fence || before.fence.Get() != after.fence.Get() ||
        !before.target || before.target != after.target || values[4] == UINT64_MAX)
        return -1;
    if (textureResult != S_OK) return -2;
    return values[4] < after.target ? 0 : 1;
}

extern "C" HRESULT UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n3_preflight_read_fallback(uint32_t* packedOutput, unsigned words)
{
    uint64_t state[7]{};
    if (!packedOutput || words != outputWidth * outputHeight * 2) return E_INVALIDARG;
    if (glx_n3_preflight_result(state) != 1 || !fallbackReadback) return E_UNEXPECTED;
    const D3D12_RANGE readRange{0, static_cast<SIZE_T>(outputFootprintBytes)};
    void* mapped{};
    const auto hr = fallbackReadback->Map(0, &readRange, &mapped);
    if (SUCCEEDED(hr)) {
        const auto& footprint = textures[outputSlot].footprint;
        const auto* firstRow = static_cast<const unsigned char*>(mapped) + footprint.Offset;
        const unsigned rowWords = outputWidth * 2;
        for (unsigned y = 0; y < outputHeight; ++y)
            std::memcpy(packedOutput + y * rowWords, firstRow + y * footprint.Footprint.RowPitch, rowWords * sizeof(uint32_t));
        const D3D12_RANGE noWrites{0, 0};
        fallbackReadback->Unmap(0, &noWrites);
    }
#ifdef GLX_RR_N3_UNITY_LIVE
    if (!liveEvaluation)
#endif
    {
        textures = {};
        fallbackReadback.Reset();
    }
    return hr;
}

#ifdef GLX_RR_N3_UNITY_LIVE
namespace {
bool claimLive(const char* runtimePath, const char* logPath) noexcept
{
    if (optimalId < 0 || !runtimePath || !logPath || std::strlen(runtimePath) >= sizeof(pluginDirectory) ||
        std::strlen(logPath) >= sizeof(logDirectory) || claimed.exchange(true, std::memory_order_relaxed)) return false;
    strcpy_s(pluginDirectory, runtimePath);
    strcpy_s(logDirectory, logPath);
    return true;
}
}

extern "C" UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_allocation_host_events(
    const char* runtimePath, const char* logPath, int32_t omitTags, int32_t* ids)
{
    QueueGuard lock;
    if (!graphics || !ids || !claimLive(runtimePath, logPath)) return nullptr;
    allocationHost.active = true;
    queueFixture.omitBootstrapTags = omitTags != 0;
    ids[0] = queueCreateId; ids[1] = queueBatchCreateId; ids[2] = queueBootstrapId;
    ids[3] = queueFrameId; ids[4] = queueReleaseId; ids[5] = queueShutdownId;
    return record;
}

extern "C" UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_fallback_host_events(int32_t control, int32_t* ids)
{
    QueueGuard lock;
    if (!graphics || queueCreateId < 0 || !ids || control < 1 || control > 3 ||
        session.module || GetModuleHandleW(L"sl.interposer.dll") || claimed.exchange(true, std::memory_order_relaxed)) return nullptr;
    allocationHost.active = true;
    allocationHost.control = static_cast<FallbackControl>(control);
    ids[0] = queueCreateId; ids[1] = queueBatchCreateId; ids[2] = queueBootstrapId;
    ids[3] = queueFrameId; ids[4] = queueReleaseId; ids[5] = queueShutdownId;
    return record;
}

extern "C" int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_allocation_host_prepare(int32_t* ids)
{
    QueueGuard lock;
    auto& a = allocationHost;
    if (!ids || !a.active || a.errors || a.prepared) return GLX_RR_E_INVALID_ARG;
    if (!a.upload.target || completedValue(a.upload) < a.upload.target) return GLX_RR_E_PENDING;
    if (completedValue(a.upload) == UINT64_MAX || a.uploadCode != S_OK) return GLX_RR_E_DEVICE;
    auto v = smokeViewport();
    GlxRRResourceDesc descs[n3::fallback + 1]{}, inputs[8]{};
    ID3D12Resource* trusted[n3::fallback + 1]{};
    unsigned count{};
    for (unsigned i = 1; i <= n3::fallback; ++i) {
        if (!textures[i].image) continue;
        descs[i] = textures[i].binding;
        trusted[i] = textures[i].image.Get();
        if (i != outputSlot && i != fallbackSlot) inputs[count++] = descs[i];
    }
    ComPtr<ID3D12Device> device;
    if (FAILED(trusted[outputSlot]->GetDevice(IID_PPV_ARGS(device.GetAddressOf())))) return GLX_RR_E_DEVICE;
    auto code = a.host.registerGeneration(1, 1, v, false, descs, trusted);
    if (code != GLX_RR_OK) return code;
    GlxRRFrameDesc frame{sizeof(frame), v.viewportId, 1, 1, 1, smokeAbiConstants(), inputs, count,
        descs[fallbackSlot], descs[outputSlot]};
    n4::BootstrapIds batch{};
    code = a.host.prepareFirst(1, 1, v, frame, a.handle, batch);
    if (code == GLX_RR_OK) {
        ids[0] = a.tickets[0] = batch.create;
        ids[1] = a.tickets[1] = batch.allocate;
        ids[2] = a.tickets[2] = batch.evaluate;
        a.prepared = true;
    }
    return code;
}

static GlxRRResult allocationFallbackMismatches(const AllocationHostFixture& a, uint64_t& mismatches)
{
    if (!a.frameRecorded || !a.frame.target) return GLX_RR_E_PENDING;
    const auto completed = completedValue(a.frame);
    if (completed == UINT64_MAX) return GLX_RR_E_DEVICE;
    if (completed < a.frame.target) return GLX_RR_E_PENDING;
    void* mapped{};
    const D3D12_RANGE range{0, static_cast<SIZE_T>(outputFootprintBytes)};
    if (FAILED(fallbackReadback->Map(0, &range, &mapped))) return GLX_RR_E_DEVICE;
    const auto& fp = textures[outputSlot].footprint;
    mismatches = 0;
    for (unsigned y = 0; y < outputHeight; ++y) {
        const auto* row = static_cast<const unsigned char*>(mapped) + fp.Offset + y * fp.Footprint.RowPitch;
        for (unsigned x = 0; x < outputWidth; ++x) {
            const auto expected = pixel(fallbackSlot, x, y);
            mismatches += std::memcmp(row + x * 8, expected.data(), 8) != 0;
        }
    }
    const D3D12_RANGE noWrites{0,0};
    fallbackReadback->Unmap(0, &noWrites);
    return GLX_RR_OK;
}

extern "C" int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_fallback_host_witness(uint64_t* values, uint32_t count)
{
    QueueGuard lock;
    auto& a = allocationHost;
    if (!values || count != 15 || !a.prepared || a.errors || a.retired || a.control == FallbackControl::LiveAllocation)
        return GLX_RR_E_INVALID_ARG;
    uint64_t mismatches{};
    const auto status = allocationFallbackMismatches(a, mismatches);
    if (status != GLX_RR_OK) return status;
    GlxRRExecutionOutcome outcome{};
    int32_t failure{}, release{}, shutdown{};
    const auto result = a.host.result(1, a.tickets[2], outcome, failure);
    uint64_t cancelled{}, releaseCode{}, shutdownCode{};
    if (a.control == FallbackControl::ForeignFence && result == GLX_RR_E_DEVICE) {
        cancelled = a.host.cancel(1, a.tickets, 3);
        releaseCode = a.host.destroy(1, a.handle, 1, release);
        shutdownCode = a.host.prepareShutdown(1, shutdown);
    }
    const uint64_t evidence[]{mismatches, uint64_t(outputWidth) * outputHeight, a.upload.target, a.frame.target,
        completedValue(a.frame), uint64_t(result), uint64_t(outcome), uint64_t(a.finishAccepted),
        a.foreignFence ? a.foreignFence->GetCompletedValue() : 0, cancelled, releaseCode, uint64_t(release), shutdownCode,
        uint64_t(shutdown), uint64_t(session.module || GetModuleHandleW(L"sl.interposer.dll"))};
    std::memcpy(values, evidence, sizeof(evidence));
    return GLX_RR_OK;
}

extern "C" int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_allocation_host_retire(int32_t* ticket, int32_t frameTicket)
{
    QueueGuard lock;
    auto& a = allocationHost;
    if (!ticket || !a.prepared || a.errors) return GLX_RR_E_INVALID_ARG;
    GlxRRExecutionOutcome outcome{}; int32_t failure{};
    auto status = a.host.result(1, frameTicket, outcome, failure);
    if (status != GLX_RR_OK) return status;
    if (outcome != GLX_RR_OUTCOME_SPATIAL_FALLBACK) return GLX_RR_E_INTERNAL;
    if (!a.readbackVerified) {
        uint64_t mismatches{};
        const auto readback = allocationFallbackMismatches(a, mismatches);
        if (readback != GLX_RR_OK) return readback;
        if (mismatches || a.host.beginRetirement(1, a.handle, 1) != GLX_RR_OK) return GLX_RR_E_INTERNAL;
        a.readbackVerified = true;
    }
    return a.host.destroy(1, a.handle, 1, *ticket);
}

extern "C" int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_allocation_host_receipt(int32_t releaseTicket, int32_t* shutdownTicket)
{
    QueueGuard lock;
    auto& a = allocationHost;
    if (!shutdownTicket || a.retired || a.errors) return GLX_RR_E_INVALID_ARG;
    *shutdownTicket = 0;
    int32_t premature{};
    if (a.host.prepareShutdown(1, premature) != GLX_RR_E_PENDING || premature) return GLX_RR_E_INTERNAL;
    const auto code = a.host.receipt(1, a.handle, 1, releaseTicket);
    if (code != GLX_RR_OK) return code;
    textures = {}; fallbackReadback.Reset();
    if (!a.host.acknowledge(1, a.handle, 1, releaseTicket)) return GLX_RR_E_INTERNAL;
    a.retired = true;
    return a.host.prepareShutdown(1, *shutdownTicket);
}

extern "C" int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_allocation_host_result(int32_t shutdownTicket,
    int32_t* stages, uint64_t* values)
{
    QueueGuard lock;
    auto& a = allocationHost;
    if (!stages || !values || a.errors) return GLX_RR_E_INTERNAL;
    GlxRRExecutionOutcome outcome{}; int32_t failure{};
    const auto status = a.host.result(1, shutdownTicket, outcome, failure);
    if (status != GLX_RR_OK) return status;
    const int32_t result[]{a.init.init, a.init.bind, a.init.support, a.init.optimal, a.alloc.token, a.alloc.constants,
        a.alloc.options, a.alloc.tags, a.alloc.evaluate, a.freeCode, a.shutdownCode};
    const uint64_t evidence[]{a.upload.target, a.frame.target, a.release.target, completedValue(a.release),
        a.freeCalls, a.shutdownCalls, queueFixture.sdkCalls[5], uint64_t(a.readbackVerified), uint64_t(a.retired),
        uint64_t(session.module != nullptr), a.token};
    std::memcpy(stages, result, sizeof(result)); std::memcpy(values, evidence, sizeof(evidence));
    return failure;
}

extern "C" UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_events(int32_t* ids)
{
    QueueGuard lock;
    if (!graphics || queueCreateId < 0 || claimed.exchange(true, std::memory_order_relaxed)) return nullptr;
    ids[0] = queueCreateId; ids[1] = queueFrameId; ids[2] = queueReleaseId;
    ids[3] = queueBootstrapId; ids[4] = queueBindOutputId; ids[5] = queueShutdownId;
    return record;
}

extern "C" UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_live_queue_events(
    const char* runtimePath, const char* logPath, int32_t failure, int32_t reuseViewport, int32_t firstFrameMode, int32_t* ids)
{
    QueueGuard lock;
    if (!graphics || !claimLive(runtimePath, logPath)) return nullptr;
    queueFixture.live = true;
    queueFixture.controlledFailure = failure != 0;
    queueFixture.reuseViewport = reuseViewport != 0;
    queueFixture.omitBootstrapTags = firstFrameMode == 2;
    queueFixture.overlapLoad = firstFrameMode == 3 || firstFrameMode == 4;
    queueFixture.generationCount = firstFrameMode == 1 || firstFrameMode == 2 || firstFrameMode == 4 ? 1 : 2;
    ids[0] = queueCreateId; ids[1] = queueFrameId; ids[2] = queueReleaseId;
    ids[3] = queueBootstrapId; ids[4] = queueBindOutputId; ids[5] = queueShutdownId;
    return record;
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_sdk_calls(uint32_t* calls)
{
    QueueGuard lock;
    const auto& counts = queueFixture.sdkCalls;
    std::memcpy(calls, counts.data(), counts.size() * sizeof(uint32_t));
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_lifecycle(int32_t* stages, uint64_t* completed)
{
    QueueGuard lock;
    const auto& q = queueFixture;
    const int32_t state[] = {q.init.init, q.init.bind, q.init.support, q.init.optimal,
        q.bootstrapSdk.token, q.bootstrapSdk.constants, q.bootstrapSdk.options, q.bootstrapSdk.tags,
        q.bootstrapSdk.evaluate, static_cast<int32_t>(q.bootstrapToken), q.freeResult, q.shutdownResult};
    std::memcpy(stages, state, sizeof(state));
    *completed = q.releaseCompleted;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_has_release_receipt(uint64_t key)
{
    QueueGuard lock;
    return key && queueFixture.releaseReceipt == key;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_ack_host_retired(uint64_t key)
{
    QueueGuard lock;
    auto& q = queueFixture;
    if (!key || q.releaseReceipt != key || q.released != q.generationCount || q.hostRetiredReceipt) return false;
    q.hostRetiredReceipt = key;
    return true;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_reload_hold()
{
    QueueGuard lock;
    const auto& q = queueFixture;
    return q.registry.generation != 0 || !q.ring.drained() ||
        (q.released != 0 && q.released != q.generationCount) ||
        (q.releaseReceipt != 0 && q.shutdownResult != GLX_RR_OK);
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_observe_exit(uint32_t event)
{
    QueueGuard lock;
    switch (event) {
    case 1: queueExitWitness("before-assembly-reload"); break;
    case 2: queueExitWitness("exiting-play-mode"); break;
    case 3: queueExitWitness("editor-quitting"); break;
    case 4: queueExitWitness("application-quitting"); break;
    case 5: queueExitWitness("entered-edit-mode"); break;
    case 6: queueExitWitness("after-assembly-reload"); break;
    case 7: queueExitWitness("reload-requested-while-active"); break;
    case 8: queueExitWitness("reload-unlock-after-retire"); break;
    case 9: queueExitWitness("permanent-no-receipt-observed"); break;
    case 10: queueExitWitness("device-removal-observed"); break;
    case 11: queueExitWitness("unforced-reload-requested-while-active"); break;
    case 12: queueExitWitness("host-lock-during-active"); break;
    case 13: queueExitWitness("host-unlock-after-retire"); break;
    }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_status(uint64_t* values)
{
    QueueGuard lock;
    auto& q = queueFixture;
    const auto deviceState = queueDeviceState(q);
    const uint64_t state[] = {q.registry.generation, static_cast<uint32_t>(q.createResult),
        q.upload.target, deviceState == GLX_RR_OK ? completedValue(q.upload) : UINT64_MAX, q.blocked, q.released, q.rejected,
        q.ring.drained(), session.initialized || GetModuleHandleW(L"sl.interposer.dll") != nullptr,
        queueGraphics != nullptr, q.hostOutput, q.hostReleaseThread, q.hostBindResult, q.hostDesc,
        q.shutdownBlocked, q.shutdownThread};
    std::memcpy(values, state, sizeof(state));
}

extern "C" GlxRRResult UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_submit(
    uint32_t generation, uint32_t frame, int32_t* evaluate, int32_t* allocate)
{
    QueueGuard lock;
    n4::BootstrapIds ids{};
    const auto result = queueSubmit(generation, frame, ids);
    *evaluate = ids.evaluate;
    *allocate = ids.allocate;
    return result;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_commit(int32_t first, int32_t paired)
{
    QueueGuard lock;
    return queueDeviceState(queueFixture) == GLX_RR_OK && queueFixture.ring.commitEmission(first, paired);
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_whole_batch(
    uint64_t expectedRelease, int32_t* tickets, int32_t* createEvent)
{
    QueueGuard lock;
    auto& q = queueFixture;
    if (!q.live || q.generationCount != 1 || q.expectedRelease || !static_cast<uint32_t>(expectedRelease) ||
        (expectedRelease >> 32) != q.registry.generation) return false;
    n4::BootstrapIds ids{};
    if (queueSubmit(1, 1, ids, false, true) != GLX_RR_OK) return false;
    q.expectedRelease = expectedRelease;
    tickets[0] = ids.create; tickets[1] = ids.allocate; tickets[2] = ids.evaluate;
    *createEvent = queueBatchCreateId;
    return true;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_whole_batch_commit(const int32_t* ids)
{
    QueueGuard lock;
    return queueDeviceState(queueFixture) == GLX_RR_OK && queueFixture.ring.commitEmissionBatch(ids, 3);
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_whole_batch_cancel_unhanded(const int32_t* ids)
{
    QueueGuard lock;
    return queueFixture.ring.cancelProvenUnhandedBatch(ids, 3);
}

extern "C" GlxRRResult UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_whole_batch_query(int32_t id, int32_t* outcome)
{
    QueueGuard lock;
    GlxRRExecutionOutcome execution{};
    int32_t failure{};
    const auto result = queueFixture.ring.query(id, execution, failure);
    *outcome = execution;
    return result == GLX_RR_OK ? static_cast<GlxRRResult>(failure) : result;
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_whole_batch_create_witness(uint64_t* values)
{
    QueueGuard lock;
    const auto& q = queueFixture;
    values[0] = q.batchCreateCalls;
    values[1] = q.batchCreate.list;
    values[2] = q.batchCreate.target;
}

extern "C" GlxRRResult UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_reserve_expiry(
    uint32_t generation, uint32_t frame, int32_t* id)
{
    QueueGuard lock;
    n4::BootstrapIds ids{};
    const auto result = queueSubmit(generation, frame, ids, true);
    *id = ids.evaluate;
    return result;
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_discard(uint32_t through)
{
    QueueGuard lock;
    queueFixture.ring.discardUnemittedThrough(through);
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_stop()
{
    QueueGuard lock;
    queueFixture.stopping = true;
    queueFixture.ring.stop();
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_overlap(
    int32_t first, int32_t second, uint64_t* firstTarget, uint64_t* secondCompleted)
{
    QueueGuard lock;
    for (const auto& witness : queueFixture.frames) {
        if (witness.id == first) *firstTarget = witness.sample.target;
        if (witness.id == second) *secondCompleted = witness.completedWhenRecorded;
    }
    return *firstTarget != 0 && *secondCompleted != UINT64_MAX;
}

extern "C" int UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_force_device_removal()
{
    QueueGuard lock;
    if (!graphics) return -1;
    auto* device = graphics->GetDevice();
    if (!device) return -2;
    ComPtr<ID3D12Device5> removable;
    if (FAILED(device->QueryInterface(IID_PPV_ARGS(removable.GetAddressOf()))) || !removable) return -3;
    removable->RemoveDevice();
    return 0;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_recorded(
    int32_t id, uint64_t* target, uint64_t* completed)
{
    QueueGuard lock;
    auto& q = queueFixture;
    GlxRRExecutionOutcome outcome{};
    int32_t failure{};
    if (q.ring.query(id, outcome, failure) != GLX_RR_OK ||
        (outcome != GLX_RR_OUTCOME_SUCCESS && outcome != GLX_RR_OUTCOME_SPATIAL_FALLBACK)) return false;
    for (const auto& witness : q.frames) {
        if (witness.id != id) continue;
        *target = witness.sample.target;
        *completed = completedValue(witness.sample);
        return true;
    }
    return false;
}

extern "C" GlxRRResult UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_queue_read(
    int32_t id, uint32_t* destination, uint32_t words, uint64_t* values)
{
    QueueGuard lock;
    auto& q = queueFixture;
    if (queueDeviceState(q) != GLX_RR_OK) return GLX_RR_E_DEVICE;
    GlxRRExecutionOutcome outcome{};
    int32_t failure{};
    const auto state = q.ring.query(id, outcome, failure);
    if (state != GLX_RR_OK) return state;
    if (outcome != GLX_RR_OUTCOME_SUCCESS && outcome != GLX_RR_OUTCOME_SPATIAL_FALLBACK)
        return static_cast<GlxRRResult>(failure);
    for (const auto& witness : q.frames) {
        if (witness.id != id) continue;
        const auto completed = completedValue(witness.sample);
        if (completed == UINT64_MAX) return GLX_RR_E_DEVICE;
        if (completed < witness.sample.target) return GLX_RR_E_PENDING;
        if (words != outputWidth * outputHeight * 2) return GLX_RR_E_INVALID_ARG;
        const D3D12_RANGE range{0, static_cast<SIZE_T>(outputFootprintBytes)};
        void* mapped{};
        if (!witness.readback || FAILED(witness.readback->Map(0, &range, &mapped))) return GLX_RR_E_DEVICE;
        const auto& footprint = textures[outputSlot].footprint;
        const auto* source = static_cast<const unsigned char*>(mapped) + footprint.Offset;
        const unsigned rowWords = outputWidth * 2;
        for (unsigned y = 0; y < outputHeight; ++y)
            std::memcpy(destination + y * rowWords, source + y * footprint.Footprint.RowPitch, rowWords * sizeof(uint32_t));
        const D3D12_RANGE noWrites{0, 0};
        witness.readback->Unmap(0, &noWrites);
        const uint64_t report[] = {witness.generation, witness.frameIndex, witness.sample.list, witness.sample.target,
            witness.completedWhenRecorded, completed, outputWidth, outputHeight, witness.submitThread, witness.recordThread,
            q.bootstrap.list, q.bootstrap.target, witness.sdkFrame, static_cast<uint32_t>(witness.sdk.token),
            static_cast<uint32_t>(witness.sdk.constants), static_cast<uint32_t>(witness.sdk.options),
            static_cast<uint32_t>(witness.sdk.tags), static_cast<uint32_t>(witness.sdk.evaluate), witness.sdk.fallbackCopied,
            static_cast<uint32_t>(outcome), static_cast<uint32_t>(failure), q.viewport.desc.viewportId};
        std::memcpy(values, report, sizeof(report));
        return GLX_RR_OK;
    }
    return GLX_RR_E_INVALID_ARG;
}

namespace {
struct TypedViewProbe {
    std::array<ComPtr<ID3D12Resource>, 4> resources;
    std::array<uint32_t, 4> formats{};
    ComPtr<ID3D12InfoQueue> debug;
    Sample sample;
    uint64_t firstMessage{};
    bool copy{}, recorded{};
} typedViews;

void UNITY_INTERFACE_API recordTypedViews(int id, void*) noexcept
{
    QueueGuard lock;
    auto& p = typedViews;
    if (id != viewProbeId || !queueGraphics || !p.resources[0] || p.recorded) return;
    p.sample = current();
    if (!p.sample.list || !p.sample.fence || !p.sample.target || completedValue(p.sample) == UINT64_MAX) return;
    const D3D12_RESOURCE_STATES states[]{D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,
        D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_COPY_DEST};
    for (unsigned i = 0; i < p.resources.size(); ++i) queueGraphics->RequestResourceState(p.resources[i].Get(), states[i]);
    if (p.copy) reinterpret_cast<ID3D12GraphicsCommandList*>(p.sample.list)->CopyResource(p.resources[3].Get(), p.resources[2].Get());
    for (unsigned i = 0; i < p.resources.size(); ++i) queueGraphics->NotifyResourceState(p.resources[i].Get(), states[i], false);
    p.recorded = true;
}
}

extern "C" UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_typed_views_prepare(
    ID3D12Resource* depth, ID3D12Resource* motion, ID3D12Resource* fallback, ID3D12Resource* output, int copy, int* eventId)
{
    QueueGuard lock;
    auto& p = typedViews;
    auto* device = graphics ? graphics->GetDevice() : nullptr;
    if (!queueGraphics || !device || !eventId || p.resources[0] || p.recorded) return nullptr;
    ID3D12Resource* const inputs[]{depth, motion, fallback, output};
    constexpr DXGI_FORMAT views[]{DXGI_FORMAT_D32_FLOAT, DXGI_FORMAT_R16G16_FLOAT,
        DXGI_FORMAT_R16G16B16A16_FLOAT, DXGI_FORMAT_R16G16B16A16_FLOAT};
    ComPtr<IUnknown> identity;
    if (FAILED(device->QueryInterface(IID_PPV_ARGS(identity.GetAddressOf())))) return nullptr;
    for (unsigned i = 0; i < _countof(inputs); ++i) {
        ComPtr<IUnknown> owner;
        if (!inputs[i] || FAILED(inputs[i]->GetDevice(IID_PPV_ARGS(owner.GetAddressOf()))) || owner.Get() != identity.Get())
            return nullptr;
        const auto desc = inputs[i]->GetDesc();
        const auto size = i < 2 ? 16u : 32u;
        if (!n3::sameUnityStorageFamily(desc.Format, views[i]) || desc.Width != size || desc.Height != size ||
            desc.Dimension != D3D12_RESOURCE_DIMENSION_TEXTURE2D || desc.SampleDesc.Count != 1 ||
            desc.DepthOrArraySize != 1 || desc.MipLevels != 1) return nullptr;
        p.formats[i] = desc.Format;
    }
    if (fallback == output) return nullptr;
    if (SUCCEEDED(device->QueryInterface(IID_PPV_ARGS(p.debug.GetAddressOf()))))
        p.firstMessage = p.debug->GetNumStoredMessagesAllowedByRetrievalFilter();
    for (unsigned i = 0; i < _countof(inputs); ++i) p.resources[i] = inputs[i];
    p.copy = copy != 0;
    *eventId = viewProbeId;
    return recordTypedViews;
}

extern "C" GlxRRResult UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_typed_views_result(uint64_t* result)
{
    QueueGuard lock;
    auto& p = typedViews;
    if (!p.recorded) return GLX_RR_E_PENDING;
    const auto completed = completedValue(p.sample);
    if (completed == UINT64_MAX) return GLX_RR_E_DEVICE;
    if (completed < p.sample.target) return GLX_RR_E_PENDING;
    uint64_t errors{};
    if (p.debug) for (auto i = p.firstMessage; i < p.debug->GetNumStoredMessagesAllowedByRetrievalFilter(); ++i) {
        alignas(D3D12_MESSAGE) char text[4096]{};
        SIZE_T bytes = sizeof(text);
        auto* message = reinterpret_cast<D3D12_MESSAGE*>(text);
        if (FAILED(p.debug->GetMessage(i, message, &bytes)) || message->Severity <= D3D12_MESSAGE_SEVERITY_ERROR) ++errors;
    }
    const uint64_t fields[]{p.sample.target, completed, p.formats[0], p.formats[1], p.formats[2], p.formats[3],
        p.copy, bool(p.debug), errors, p.sample.list != 0};
    std::memcpy(result, fields, sizeof(fields));
    p.resources = {};
    return GLX_RR_OK;
}

namespace {
struct OrderedReleaseFixture {
    n4::SubmissionRing ring;
    n4::RegisteredTextureGeneration resources;
    Viewport owner;
    Sample create, release;
    uint64_t generation{};
    unsigned creates{}, releases{};
    bool registered{};
} orderedRelease;

void UNITY_INTERFACE_API recordOrderedRelease(int event, void* data) noexcept
{
    QueueGuard lock;
    auto& q = orderedRelease;
    const auto ticket = reinterpret_cast<uintptr_t>(data);
    if (!ticket || ticket > INT32_MAX || (event != queueBatchCreateId && event != queueReleaseId)) return;
    const bool release = event == queueReleaseId;
    const auto sample = current();
    if (!sample.list || !sample.fence || !sample.target || sample.target == UINT64_MAX || completedValue(sample) == UINT64_MAX)
        return;
    const auto id = static_cast<int32_t>(ticket);
    if (!q.ring.claim(release ? GLX_RR_EVENT_VIEWPORT_RELEASE : GLX_RR_EVENT_VIEWPORT_CREATE, id)) return;
    if (!q.ring.finish(id, {GLX_RR_OK, GLX_RR_OUTCOME_SUCCESS}, {sample.fence, sample.target})) return;
    if (release) { q.release = sample; ++q.releases; }
    else { q.create = sample; ++q.creates; }
}
}

extern "C" UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_ordered_prepare(
    uint64_t generation, int* events, int32_t* ticket)
{
    QueueGuard lock;
    auto& q = orderedRelease;
    if (!graphics || !events || !ticket || generation <= q.generation || (q.generation && !q.ring.canShutdown()) ||
        !q.ring.resume()) return nullptr;
    auto desc = smokeViewport();
    ViewportCommand create{};
    if (prepare({}, GLX_RR_EVENT_VIEWPORT_CREATE, 0, &desc, create).code != GLX_RR_OK) return nullptr;
    create.viewport.handle = 1;
    if (q.ring.enqueue(generation, create, *ticket) != GLX_RR_OK || !q.ring.commitEmission(*ticket)) return nullptr;
    q.generation = generation;
    q.owner = create.viewport;
    q.create = q.release = {};
    events[0] = queueBatchCreateId;
    events[1] = queueReleaseId;
    return recordOrderedRelease;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_ordered_cancel_create(int32_t ticket)
{
    QueueGuard lock;
    return orderedRelease.ring.cancelProvenUnhandedBatch(&ticket, 1);
}

extern "C" GlxRRResult UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_ordered_register(
    const GlxRRResourceDesc* input, uint32_t count, int32_t lifetimeOnly, uint32_t* formats)
{
    QueueGuard lock;
    auto& q = orderedRelease;
    auto* device = graphics ? graphics->GetDevice() : nullptr;
    GlxRRResourceDesc descs[n3::fallback + 1]{};
    ID3D12Resource* trusted[n3::fallback + 1]{};
    if (!device || !input || !formats || count != _countof(descs)) return GLX_RR_E_INVALID_ARG;
    std::memcpy(descs, input, sizeof(descs));
    for (unsigned i = 1; i < count; ++i) {
        // Only the isolated Guide fixture supplies these live pointers from its retained lease.
        trusted[i] = reinterpret_cast<ID3D12Resource*>(descs[i].nativeResource);
        formats[i] = trusted[i] ? trusted[i]->GetDesc().Format : 0;
    }
    const auto result = q.resources.install(*device, q.owner, q.generation, false, descs, trusted,
        lifetimeOnly ? n4::RegistrationStorage::UnityLifetimeDiagnostic : n4::RegistrationStorage::Typed);
    if (result.code == GLX_RR_OK) q.registered = true;
    return result.code;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_ordered_stop()
{
    QueueGuard lock;
    auto& q = orderedRelease;
    return q.registered ? q.resources.beginRetirement(q.ring) : q.ring.beginRetirement(q.generation, q.owner);
}

extern "C" GlxRRResult UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_ordered_release(int32_t* ticket)
{
    QueueGuard lock;
    auto& q = orderedRelease;
    const auto reclaimed = q.ring.reclaim();
    if (reclaimed != GLX_RR_OK) return reclaimed;
    ViewportCommand release{};
    const auto status = prepare(q.owner, GLX_RR_EVENT_VIEWPORT_RELEASE, q.owner.handle, nullptr, release);
    return status.code == GLX_RR_OK ? q.ring.commitRelease(release, *ticket) : status.code;
}

extern "C" GlxRRResult UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_ordered_receipt(
    uint64_t generation, int32_t ticket, uint64_t* witness)
{
    QueueGuard lock;
    auto& q = orderedRelease;
    const auto reclaimed = q.ring.reclaim();
    const uint64_t values[]{q.create.target, completedValue(q.create), q.release.target, completedValue(q.release),
        q.creates, q.releases, q.ring.canShutdown()};
    std::memcpy(witness, values, sizeof(values));
    return reclaimed == GLX_RR_OK ? q.ring.releaseReceipt(generation, ticket) : reclaimed;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n4_ordered_ack(uint64_t generation, int32_t ticket)
{
    QueueGuard lock;
    auto& q = orderedRelease;
    if (!q.registered) return q.ring.acknowledgeHostRetirement(generation, ticket);
    if (!q.resources.acknowledgeRetirement(q.ring, generation, ticket)) return false;
    q.registered = false;
    return true;
}

extern "C" UNITY_INTERFACE_EXPORT ID3D12Device* UNITY_INTERFACE_API glx_n3_optimal_test_device(uint64_t* luid)
{
    if (!graphics || !luid) return nullptr;
    auto* device = graphics->GetDevice();
    if (!device || FAILED(device->GetDeviceRemovedReason())) return nullptr;
    const auto adapter = device->GetAdapterLuid();
    static_assert(sizeof(adapter) == sizeof(*luid));
    std::memcpy(luid, &adapter, sizeof(adapter));
    return device;
}

extern "C" UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n3_optimal_event(
    const char* runtimePath, const char* logPath, int* eventId)
{
    if (!claimLive(runtimePath, logPath)) return nullptr;
    *eventId = optimalId;
    return record;
}

extern "C" UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n3_allocation_events(
    const char* runtimePath, const char* logPath, int* allocate, int* release)
{
    if (!claimLive(runtimePath, logPath)) return nullptr;
    *allocate = allocateId; *release = releaseId;
    return record;
}

extern "C" UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n3_evaluate_events(
    const char* runtimePath, const char* logPath, int* first, int* last, int* release)
{
    if (!claimLive(runtimePath, logPath)) return nullptr;
    liveEvaluation = true;
    *first = beginId; *last = endId; *release = releaseId;
    return record;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n3_evaluate_result(int32_t* stages)
{
    if (!finished.load(std::memory_order_acquire)) return false;
    const auto& r = evaluation;
    const int32_t all[] = {r.token, r.constants, r.options, r.tags, r.evaluate, r.fallbackCopied,
        static_cast<int32_t>(sl::Result::eErrorMissingInputParameter)};
    std::memcpy(stages, all, sizeof(all));
    return true;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n3_allocation_drained()
{
    return allocationRecorded.load(std::memory_order_acquire) && allocationCompleted() >= allocation.sample.target;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n3_allocation_result(int32_t* stages, uint64_t* values)
{
    if (!allocationReleased.load(std::memory_order_acquire)) return false;
    const auto& r = allocation;
    const int32_t all[] = {r.init.init, r.init.bind, r.init.support, r.init.optimal, r.upload, r.options, r.token,
        r.constants, r.tags, r.allocate, r.vram, r.free, r.init.shutdown};
    std::memcpy(stages, all, sizeof(all));
    const uint64_t detail[] = {r.sample.list, r.sample.target, r.completed, r.init.width, r.init.height,
        bindingCount, r.estimatedBytes};
    std::memcpy(values, detail, sizeof(detail));
    return true;
}

extern "C" bool UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API glx_n3_optimal_result(int32_t* result, const char** error)
{
    if (!optimalFinished.load(std::memory_order_acquire)) return false;
    const auto& r = optimalReport;
    result[0] = r.init; result[1] = r.bind; result[2] = r.support; result[3] = r.optimal; result[4] = r.shutdown;
    result[5] = static_cast<int32_t>(r.width); result[6] = static_cast<int32_t>(r.height);
    *error = optimalError;
    return true;
}
#endif

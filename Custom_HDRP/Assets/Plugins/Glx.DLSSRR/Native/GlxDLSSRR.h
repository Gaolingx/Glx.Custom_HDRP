#pragma once
#include <stdint.h>

#define GLX_RR_CALL __stdcall
#ifdef GLX_RR_EXPORTS
#define GLX_RR_API __declspec(dllexport)
#else
#define GLX_RR_API __declspec(dllimport)
#endif

#ifdef __cplusplus
extern "C" {
#endif

// DESIGN section 4.3, C-ABI-01 (N1/N2/N3). Strings are borrowed UTF-8.
typedef void (GLX_RR_CALL *GlxRRRenderEventFunc)(int eventId, void* data);
typedef enum GlxRRRenderEventId {
    GLX_RR_EVENT_VIEWPORT_CREATE = 1, GLX_RR_EVENT_VIEWPORT_UPDATE = 2,
    GLX_RR_EVENT_VIEWPORT_ALLOCATE = 3, GLX_RR_EVENT_VIEWPORT_RELEASE = 4,
    GLX_RR_EVENT_EVALUATE = 5
} GlxRRRenderEventId;
typedef enum GlxRRMode {
    GLX_RR_MODE_OFF = 0, GLX_RR_MODE_QUALITY = 1, GLX_RR_MODE_BALANCED = 2,
    GLX_RR_MODE_PERFORMANCE = 3, GLX_RR_MODE_ULTRA_PERFORMANCE = 4, GLX_RR_MODE_DLAA = 5
} GlxRRMode;
typedef enum GlxRRPreset {
    GLX_RR_PRESET_DEFAULT = 0, GLX_RR_PRESET_D = 1, GLX_RR_PRESET_E = 2, GLX_RR_PRESET_F = 3
} GlxRRPreset;
typedef enum GlxRRResult {
    GLX_RR_OK = 0,
    GLX_RR_E_UNAVAILABLE = 1,
    GLX_RR_E_NOT_INITIALIZED = 2,
    GLX_RR_E_UNSUPPORTED = 3,
    GLX_RR_E_INVALID_ARG = 4,
    GLX_RR_E_DEVICE = 5,
    GLX_RR_E_STREAMLINE = 6,
    GLX_RR_E_INTERNAL = 7,
    GLX_RR_E_PENDING = 8
} GlxRRResult;

typedef enum GlxRRHostDiagnosticFlags {
    GLX_RR_DIAG_DRED_OPTED_IN = 0x01,
    GLX_RR_DIAG_DEVICE_SAMPLED = 0x02,
    GLX_RR_DIAG_DEVICE_REMOVED = 0x04,
    GLX_RR_DIAG_BREADCRUMB_PAYLOAD = 0x08,
    GLX_RR_DIAG_PAGE_FAULT_PAYLOAD = 0x10,
    GLX_RR_DIAG_CACHED_REMOVAL = 0x20,
    GLX_RR_DIAG_OWNERSHIP_AVAILABLE = 0x40
} GlxRRHostDiagnosticFlags;

#pragma pack(push, 8)
// Process opt-in: GLX_RR_DRED=1 before UnityPluginLoad. Settings apply only to devices
// created after the setters run. S_OK for settings is not proof of per-device capture.
// The host samples only after a Unity render-thread device observation. A new device epoch
// supersedes the cached removal snapshot. HRESULTs are E_PENDING when not attempted;
// a successful DRED query alone does not imply nonempty payload.
typedef struct GlxRRHostDiagnosticsV1 {
    uint32_t structSize, flags;
    uint64_t deviceGeneration;
    int32_t deviceRemovedReason, dredSettingsHr, dredInterfaceHr, breadcrumbHr, pageFaultHr;
    // Host registry + render submission ring only; never counts borrowed addresses,
    // Unity/SDK ownership, or other COM objects. Unique texture slots within each count.
    uint32_t registeredResourceCount; // Native registry COM references, including retirement.
    uint32_t activeResourceCount;     // Registered, published and accepting on the live device.
    uint32_t pendingResourceCount;    // Inactive registered slots or retained by any unreclaimed
                                     // submission. Can overlap registered and active counts.
    char summary[256];                // NUL-terminated ASCII; never contains transient pointers.
} GlxRRHostDiagnosticsV1;

typedef struct GlxRRInitDesc {
    uint32_t structSize;
    const char* pluginDir;
    const char* logDir;
    const char* appId;
    const char* engineVersion;
    uint32_t logLevel;
    uint32_t flags;
} GlxRRInitDesc;

typedef struct GlxRRAdapterInfo {
    uint32_t structSize;
    uint8_t deviceLuid[8];
    uint32_t luidSize;
} GlxRRAdapterInfo;

typedef struct GlxRRSupport {
    uint32_t structSize;
    int32_t supported;
    int32_t result;
    uint32_t maxViewports;
    uint64_t driverVersion;
    char reason[256];
} GlxRRSupport;

typedef struct GlxRRViewportDesc {
    uint32_t structSize, viewportId, inputWidth, inputHeight, outputWidth, outputHeight;
    int32_t dlssMode, preset, normalRoughnessMode, colorBuffersHDR, alphaUpscaling;
    float worldToCameraView[16], cameraViewToWorld[16];
} GlxRRViewportDesc;

typedef enum GlxRRBufferSemantic {
    GLX_RR_SEMANTIC_INPUT_COLOR = 1, GLX_RR_SEMANTIC_OUTPUT_COLOR = 2,
    GLX_RR_SEMANTIC_DEPTH = 3, GLX_RR_SEMANTIC_MOTION_VECTORS = 4,
    GLX_RR_SEMANTIC_ALBEDO = 5, GLX_RR_SEMANTIC_SPECULAR_ALBEDO = 6,
    GLX_RR_SEMANTIC_NORMAL_ROUGHNESS = 7, GLX_RR_SEMANTIC_SPECULAR_HIT_DISTANCE = 8,
    GLX_RR_SEMANTIC_COLOR_BEFORE_TRANSPARENCY = 9, GLX_RR_SEMANTIC_SSS = 10,
    GLX_RR_SEMANTIC_FALLBACK_COLOR = 11
} GlxRRBufferSemantic;
typedef enum GlxRRResourceLifetime {
    GLX_RR_LIFETIME_ONLY_VALID_NOW = 0, GLX_RR_LIFETIME_VALID_UNTIL_EVALUATE = 1,
    GLX_RR_LIFETIME_VALID_UNTIL_PRESENT = 2
} GlxRRResourceLifetime;
typedef enum GlxRRExecutionOutcome {
    GLX_RR_OUTCOME_NOT_SUBMITTED = 0, GLX_RR_OUTCOME_QUEUED = 1,
    GLX_RR_OUTCOME_SUCCESS = 2, GLX_RR_OUTCOME_SPATIAL_FALLBACK = 3,
    GLX_RR_OUTCOME_QUEUE_FAILED = 4
} GlxRRExecutionOutcome;

typedef struct GlxRRConstants {
    float cameraViewToClip[16], clipToCameraView[16], prevClipToClip[16], clipToPrevClip[16];
    float cameraViewToClipPrev[16]; // Reserved, zero.
    float jitterOffsetX, jitterOffsetY, mvecScaleX, mvecScaleY;
    float cameraPos[3], cameraUp[3], cameraRight[3], cameraForward[3];
    float cameraNear, cameraFar, cameraFOV, aspectRatio;
    int32_t depthInverted, motionVectorsJittered, reset;
} GlxRRConstants;
typedef struct GlxRRResourceDesc {
    uint64_t nativeResource, resourceGeneration;
    uint32_t width, height, dxgiFormat, semantic;
    int32_t resourceState, lifecycle, optional;
} GlxRRResourceDesc;
typedef struct GlxRRFrameDesc {
    uint32_t structSize, viewportId, frameIndex;
    float preExposure, exposureScale;
    GlxRRConstants constants;
    const GlxRRResourceDesc* resources; // Inputs and guides; tag rrOutput separately.
    uint32_t resourceCount;
    GlxRRResourceDesc fallbackColor, rrOutput;
} GlxRRFrameDesc;

typedef struct GlxRRGenerationKey {
    uint64_t deviceGeneration, resourceGeneration;
    uint32_t viewportId, reserved;
} GlxRRGenerationKey;
typedef struct GlxRRReleaseReceipt {
    uint64_t lastWorkTarget, releaseTarget, completed;
} GlxRRReleaseReceipt;
#pragma pack(pop)

// Caller sets structSize to sizeof(GlxRRHostDiagnosticsV1). GLX_RR_OK means the snapshot
// was copied, not that a device exists, is healthy, or has DRED payload.
GLX_RR_API GlxRRResult __cdecl glx_rr_host_diagnostics_v1(GlxRRHostDiagnosticsV1* out);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_get_host_device_generation(uint64_t* outGeneration);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_register_resource_generation(const GlxRRGenerationKey* key,
    const GlxRRViewportDesc* viewport, const GlxRRResourceDesc* resources, uint32_t count);
typedef struct GlxRRAllocationTickets { int32_t create, allocate; } GlxRRAllocationTickets;
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_prepare_allocation_only(const GlxRRGenerationKey* key,
    const GlxRRFrameDesc* frame, uint32_t* outHandle, GlxRRAllocationTickets* outTickets);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_prepare_shutdown(uint64_t deviceGeneration, int32_t* outTicket);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_cancel_unhanded_batch(const GlxRRGenerationKey* key, const int32_t* ids, uint32_t count);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_begin_retirement(const GlxRRGenerationKey* key, uint32_t handle);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_prepare_release(const GlxRRGenerationKey* key, uint32_t handle, int32_t* outReleaseTicket);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_get_release_receipt(const GlxRRGenerationKey* key, uint32_t handle,
    int32_t releaseTicket, GlxRRReleaseReceipt* outReceipt);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_ack_host_retired(const GlxRRGenerationKey* key, uint32_t handle, int32_t releaseTicket);

GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_submit_frame(const GlxRRFrameDesc* frame, int32_t* outSubmissionId);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_get_submission_result(int32_t submissionId, GlxRRExecutionOutcome* outOutcome, int32_t* outFailureCode);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_get_last_error(char* buffer, uint32_t bufferSize);

GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_create_viewport(const GlxRRViewportDesc* desc, uint32_t* outHandle, int32_t* outSubmissionId);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_allocate_viewport(uint32_t handle, int32_t* outSubmissionId);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_update_viewport(uint32_t handle, const GlxRRViewportDesc* desc, int32_t* outSubmissionId);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_destroy_viewport(uint32_t handle, int32_t* outSubmissionId);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_get_optimal_settings(const GlxRRViewportDesc* desc, uint32_t* outW, uint32_t* outH);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_get_optimal_settings_range(const GlxRRViewportDesc* desc, uint32_t* outW, uint32_t* outH, uint32_t* outMinW, uint32_t* outMinH, uint32_t* outMaxW, uint32_t* outMaxH);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_get_state(uint32_t handle, uint64_t* outEstimatedVramBytes);
GLX_RR_API GlxRRRenderEventFunc GLX_RR_CALL glx_rr_get_render_event_func(void);

GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_init(const GlxRRInitDesc* desc);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_shutdown(void);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_set_d3d12_device(void* d3d12Device);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_query_support(const GlxRRAdapterInfo* adapter, GlxRRSupport* out);

#ifdef __cplusplus
}
#endif

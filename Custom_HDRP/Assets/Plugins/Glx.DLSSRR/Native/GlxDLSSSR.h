#pragma once

#include <stdint.h>

#define GLX_SR_CALL __stdcall
#ifdef GLX_SR_EXPORTS
#define GLX_SR_API __declspec(dllexport)
#else
#define GLX_SR_API __declspec(dllimport)
#endif

#ifdef __cplusplus
extern "C" {
#endif

// DESIGN §12, SR-ABI-01. ABI fields and return values use fixed-width types,
// never a C enum's underlying type. Pointers are borrowed for the call only.
typedef enum SrApiResult {
    GLX_SR_OK = 0, GLX_SR_UNAVAILABLE = 1, GLX_SR_NOT_INITIALIZED = 2,
    GLX_SR_UNSUPPORTED = 3, GLX_SR_INVALID_ARGUMENT = 4, GLX_SR_STALE_IDENTITY = 5,
    GLX_SR_BUSY = 6, GLX_SR_PENDING = 7, GLX_SR_DEVICE_LOST = 8,
    GLX_SR_SDK_ERROR = 9, GLX_SR_INVALID_STATE = 10, GLX_SR_INTERNAL = 11
} SrApiResult;

enum {
    GLX_SR_ABI_VERSION = 1,
    GLX_SR_PROFILE_SR_ONLY = 1, GLX_SR_PROFILE_JOINT = 3,
    GLX_SR_FEATURE_SR = 1, GLX_SR_FEATURE_RR = 2,
    GLX_SR_SCOPE_SYNTHETIC = 1, GLX_SR_SCOPE_ISOLATED_HDRP = 2,
    GLX_SR_SCOPE_ADMITTED_EDITOR = 3, GLX_SR_SCOPE_ADMITTED_PLAYER = 4,
    GLX_SR_AVAILABILITY_UNKNOWN = 0, GLX_SR_AVAILABILITY_AVAILABLE = 1,
    GLX_SR_AVAILABILITY_UNSUPPORTED = 2, GLX_SR_AVAILABILITY_UNAVAILABLE = 3,
    GLX_SR_QUALITY_PERFORMANCE = 0, GLX_SR_QUALITY_BALANCED = 1,
    GLX_SR_QUALITY_QUALITY = 2, GLX_SR_QUALITY_ULTRA_PERFORMANCE = 3, GLX_SR_QUALITY_DLAA = 4,
    GLX_SR_PRESET_DEFAULT = 0, GLX_SR_PRESET_J = 1, GLX_SR_PRESET_K = 2,
    GLX_SR_PRESET_L = 3, GLX_SR_PRESET_M = 4,
    GLX_SR_EXPOSURE_SDK_AUTO = 0, GLX_SR_EXPOSURE_EXTERNAL_TEXTURE = 1,
    GLX_SR_RESOURCE_INPUT_COLOR = 1, GLX_SR_RESOURCE_OUTPUT_COLOR = 2,
    GLX_SR_RESOURCE_DEPTH = 3, GLX_SR_RESOURCE_MOTION_VECTORS = 4,
    GLX_SR_RESOURCE_EXPOSURE = 5, GLX_SR_RESOURCE_BIAS_HINT = 6,
    GLX_SR_LIFETIME_ONLY_NOW = 0, GLX_SR_LIFETIME_UNTIL_EVALUATE = 1,
    GLX_SR_LIFETIME_UNTIL_PRESENT = 2,
    GLX_SR_EVENT_FRAME = 1, GLX_SR_EVENT_RELEASE = 2, GLX_SR_EVENT_CLOSE = 3,
    GLX_SR_OP_CREATE = 1, GLX_SR_OP_ALLOCATE = 2, GLX_SR_OP_EVALUATE = 4,
    GLX_SR_HANDOFF_NOT_HANDED = 0, GLX_SR_HANDOFF_HANDED = 1, GLX_SR_HANDOFF_UNKNOWN = 2,
    GLX_SR_OUTCOME_PENDING = 0, GLX_SR_OUTCOME_EVALUATED = 1, GLX_SR_OUTCOME_SPATIAL_FALLBACK = 2,
    GLX_SR_OUTCOME_REJECTED = 3, GLX_SR_OUTCOME_FAULTED = 4,
    GLX_SR_DISPOSITION_NONE = 0, GLX_SR_DISPOSITION_SR_OUTPUT = 1,
    GLX_SR_DISPOSITION_SPATIAL_OUTPUT = 2, GLX_SR_DISPOSITION_SUPPRESS_CONSUMPTION = 3,
    GLX_SR_OBSERVATION_NO_CALL = 0, GLX_SR_OBSERVATION_OUTER_RESULT_ONLY = 1,
    GLX_SR_OBSERVATION_CORRELATED_SUCCESS = 2, GLX_SR_OBSERVATION_CORRELATED_FAILURE = 3,
    GLX_SR_FALLBACK_FULL_OUTPUT_SPATIAL_IF_SAFE = 1,
    GLX_SR_DEPTH_INVERTED = 1 << 0, GLX_SR_MV_JITTERED = 1 << 1,
    GLX_SR_RESET = 1 << 2, GLX_SR_CAMERA_MOTION_INCLUDED = 1 << 3,
    GLX_SR_ORTHOGRAPHIC = 1 << 4, GLX_SR_MV_3D = 1 << 5
};

#pragma pack(push, 8)
typedef struct SrHeaderV1 {
    uint32_t structSize, abiVersion;
} SrHeaderV1;

typedef struct SrSessionOpenV1 {
    SrHeaderV1 header;
    uint32_t profileMask, hostScope;
    uint64_t adapterLuid, deviceGeneration;
    const char* runtimeRoot;
    uint32_t runtimeRootBytes, authorizationRefBytes;
    const char* authorizationRef;
    uint8_t runtimeSetDigest[32];
    uint32_t appId, reserved;
} SrSessionOpenV1;

typedef struct SrSessionStateV1 {
    SrHeaderV1 header;
    uint64_t sessionGeneration, deviceGeneration;
    uint32_t enabledMask, hostScope;
} SrSessionStateV1;

typedef struct SrSupportV1 {
    SrHeaderV1 header;
    uint64_t sessionGeneration;
    uint32_t featureKind, availability, reasonCode, sdkMajor, sdkMinor, sdkPatch;
} SrSupportV1;

typedef struct SrOptionsV1 {
    SrHeaderV1 header;
    uint64_t optionsRevision;
    uint32_t quality, preset, outputWidth, outputHeight, colorHdr, alphaUpscaling, exposurePolicy, reserved;
} SrOptionsV1;

typedef struct SrOptimalV1 {
    SrHeaderV1 header;
    uint32_t optimalWidth, optimalHeight, minWidth, minHeight, maxWidth, maxHeight;
} SrOptimalV1;

typedef struct SrKeyV1 {
    SrHeaderV1 header;
    uint64_t sessionGeneration, deviceGeneration, resourceGeneration;
    int32_t cameraId;
    uint32_t viewId, viewportId, featureKind;
} SrKeyV1;

typedef struct SrConstantsV1 {
    float cameraViewToClip[16], clipToCameraView[16], clipToPrevClip[16], prevClipToClip[16];
    float jitterOffset[2], mvecScale[2], cameraPos[3], cameraUp[3], cameraRight[3], cameraForward[3];
    float cameraNear, cameraFar, cameraFov, cameraAspect, cameraPinholeOffset[2];
    uint32_t flags;
    float motionVectorsInvalidValue;
} SrConstantsV1;

typedef struct SrResourceV1 {
    uint64_t nativeResource, resourceGeneration;
    uint32_t semantic, present, allocationWidth, allocationHeight, x, y, width, height;
    uint32_t logicalDxgi, backingDxgi, subresource, entryState, lifecycle, viewProofId;
} SrResourceV1;

typedef struct SrFrameV1 {
    SrHeaderV1 header;
    SrKeyV1 key;
    uint64_t hostFrameId, requestRevision;
    uint32_t sdkFrameIndex, fallbackPolicy;
    SrOptionsV1 options;
    SrConstantsV1 constants;
    float preExposure, exposureScale;
    SrResourceV1 resources[6];
} SrFrameV1;

typedef struct SrBatchV1 {
    SrHeaderV1 header;
    SrKeyV1 key;
    uint64_t hostFrameId, batchId;
    int32_t dispatchTicket;
    uint32_t opMask;
} SrBatchV1;

typedef struct SrDispatchV1 {
    SrHeaderV1 header;
    uint64_t sessionGeneration, deviceGeneration;
    int32_t dispatchTicket;
    uint32_t eventKind;
} SrDispatchV1;

typedef struct SrResultV1 {
    SrHeaderV1 header;
    uint64_t batchId, hostFrameId;
    int32_t dispatchTicket;
    uint32_t outcome, handoff, disposition;
    int32_t sdkResult;
    uint32_t sdkObservation, failureCode, reserved;
    uint64_t fenceTarget, fenceObserved;
} SrResultV1;

typedef struct SrReceiptV1 {
    SrHeaderV1 header;
    SrKeyV1 key;
    int32_t releaseTicket;
    uint32_t reserved;
    uint64_t lastWorkTarget, releaseTarget, completed;
} SrReceiptV1;

typedef struct SrCloseV1 {
    SrHeaderV1 header;
    uint64_t sessionGeneration, deviceGeneration;
    int32_t closeTicket;
    uint32_t stopStatus;
    uint64_t fenceTarget, fenceObserved;
} SrCloseV1;
#pragma pack(pop)

typedef void (GLX_SR_CALL *SrRenderCallbackV1)(int32_t eventId, void* data);

// Callers zero io structures and initialize the top-level header. B1 never
// returns Ok or writes outputs: there is no admitted session or work queue.
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_session_open_v1(const SrSessionOpenV1* request, SrSessionStateV1* state);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_query_support_v1(uint64_t sessionGeneration, uint32_t featureKind, SrSupportV1* support);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_optimal_settings_v1(uint64_t sessionGeneration, const SrOptionsV1* options, SrOptimalV1* optimal);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_reserve_viewport_v1(const SrKeyV1* request, SrKeyV1* key);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_prepare_frame_v1(const SrFrameV1* frame, SrBatchV1* batch);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_render_event_v1(uint32_t eventKind, void** callback, int32_t* eventId);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_begin_handoff_v1(const SrDispatchV1* dispatch);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_complete_handoff_v1(const SrDispatchV1* dispatch, uint32_t handoff);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_cancel_unhanded_batch_v1(const SrBatchV1* batch);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_frame_result_v1(const SrBatchV1* batch, SrResultV1* result);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_recorded_frame_v1(const SrBatchV1* batch, SrResultV1* result);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_begin_retirement_v1(const SrKeyV1* key);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_prepare_release_v1(const SrKeyV1* key, int32_t* releaseTicket);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_release_receipt_v1(const SrKeyV1* key, int32_t releaseTicket, SrReceiptV1* receipt);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_ack_host_retired_v1(const SrReceiptV1* receipt);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_prepare_close_v1(uint64_t sessionGeneration, uint64_t deviceGeneration, int32_t* closeTicket);
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_get_close_result_v1(uint64_t sessionGeneration, uint64_t deviceGeneration, int32_t closeTicket, SrCloseV1* result);
// Idle check only; never retires or unloads an active or faulted session.
GLX_SR_API uint32_t GLX_SR_CALL glx_sr_force_reset_v1(void);

#ifdef __cplusplus
}
#endif

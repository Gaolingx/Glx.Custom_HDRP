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

// DESIGN section 4.3, C-ABI-01 (N1/N2). Strings are borrowed UTF-8.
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

#pragma pack(push, 8)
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
#pragma pack(pop)

GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_create_viewport(const GlxRRViewportDesc* desc, uint32_t* outHandle, int32_t* outSubmissionId);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_allocate_viewport(uint32_t handle, int32_t* outSubmissionId);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_update_viewport(uint32_t handle, const GlxRRViewportDesc* desc, int32_t* outSubmissionId);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_destroy_viewport(uint32_t handle, int32_t* outSubmissionId);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_get_optimal_settings(const GlxRRViewportDesc* desc, uint32_t* outW, uint32_t* outH);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_get_state(uint32_t handle, uint64_t* outEstimatedVramBytes);
GLX_RR_API GlxRRRenderEventFunc GLX_RR_CALL glx_rr_get_render_event_func(void);

GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_init(const GlxRRInitDesc* desc);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_shutdown(void);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_set_d3d12_device(void* d3d12Device);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_query_support(const GlxRRAdapterInfo* adapter, GlxRRSupport* out);

#ifdef __cplusplus
}
#endif

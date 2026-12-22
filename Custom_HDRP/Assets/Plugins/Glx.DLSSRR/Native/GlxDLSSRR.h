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

// DESIGN section 4.3, C-ABI-01 (N1 subset). Strings are borrowed UTF-8.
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
#pragma pack(pop)

GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_init(const GlxRRInitDesc* desc);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_shutdown(void);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_set_d3d12_device(void* d3d12Device);
GLX_RR_API GlxRRResult GLX_RR_CALL glx_rr_query_support(const GlxRRAdapterInfo* adapter, GlxRRSupport* out);

#ifdef __cplusplus
}
#endif

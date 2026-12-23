if(NOT WIN32 OR NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
    message(FATAL_ERROR "The N0 probe requires Windows x64")
endif()

if(NOT DEFINED UNITY_PLUGIN_API_DIR OR NOT EXISTS "${UNITY_PLUGIN_API_DIR}/IUnityGraphicsD3D12.h")
    message(FATAL_ERROR "Set UNITY_PLUGIN_API_DIR to the matching Unity Editor PluginAPI directory")
endif()

add_library(GlxDLSSRRN0Probe SHARED N0EventProbe.cpp)
target_compile_features(GlxDLSSRRN0Probe PRIVATE cxx_std_17)
target_include_directories(GlxDLSSRRN0Probe PRIVATE "${UNITY_PLUGIN_API_DIR}")
if(MSVC)
    target_compile_options(GlxDLSSRRN0Probe PRIVATE /utf-8)
endif()
set_target_properties(GlxDLSSRRN0Probe PROPERTIES OUTPUT_NAME "GlxDLSSRRN0Probe")

option(GLX_RR_N3_UNITY_PREFLIGHT "Build the SDK-independent N3 Unity command-list preflight" OFF)
if(GLX_RR_N3_UNITY_PREFLIGHT)
    add_library(GlxDLSSRRN3Preflight SHARED N3UnityPreflight.cpp)
    target_compile_features(GlxDLSSRRN3Preflight PRIVATE cxx_std_17)
    target_include_directories(GlxDLSSRRN3Preflight PRIVATE "${UNITY_PLUGIN_API_DIR}")
    if(MSVC)
        target_compile_options(GlxDLSSRRN3Preflight PRIVATE /utf-8)
    endif()
endif()

if(DEFINED STREAMLINE_INCLUDE_DIR)
    if(NOT EXISTS "${STREAMLINE_INCLUDE_DIR}/sl.h")
        message(FATAL_ERROR
            "STREAMLINE_INCLUDE_DIR must contain the Streamline SDK headers")
    endif()

    add_library(GlxDLSSRRN0SLDiagnostic SHARED N0StreamlineDiagnostic.cpp)
    target_compile_features(GlxDLSSRRN0SLDiagnostic PRIVATE cxx_std_17)
    target_include_directories(
        GlxDLSSRRN0SLDiagnostic PRIVATE
        "${UNITY_PLUGIN_API_DIR}"
        "${STREAMLINE_INCLUDE_DIR}")
    if(MSVC)
        target_compile_options(GlxDLSSRRN0SLDiagnostic PRIVATE /utf-8)
    endif()
    set_target_properties(
        GlxDLSSRRN0SLDiagnostic
        PROPERTIES OUTPUT_NAME "GlxDLSSRRN0SLDiagnostic")
endif()

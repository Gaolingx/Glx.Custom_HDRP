if(NOT WIN32 OR NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
    message(FATAL_ERROR "The N0 event probe requires Windows x64")
endif()

add_library(GlxDLSSRRN0Probe SHARED N0EventProbe.cpp)
target_compile_features(GlxDLSSRRN0Probe PRIVATE cxx_std_17)
set_target_properties(GlxDLSSRRN0Probe PROPERTIES OUTPUT_NAME "GlxDLSSRRN0Probe")

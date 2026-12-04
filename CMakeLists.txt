# joy_ride_turbo - ReXGlue Recompiled Project
#
# The SDK package provides rexglue_project and the rexglue_setup_* functions.

cmake_minimum_required(VERSION 3.25)
project(joy_ride_turbo LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 23)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# Target x86-64 microarchitecture for Release builds: x86-64-v3 enables AVX2 + FMA + BMI2 + LZCNT,
# unlocking ReXGlue's native FMA/AVX2 PPC vector math fast paths (2013+ CPUs). Pass
# -DJRT_CPU_ARCH=x86-64-v2 to build for older pre-AVX2 CPUs.
set(JRT_CPU_ARCH "x86-64-v3" CACHE STRING "Target x86-64 microarchitecture for Release builds")

if (REXSDK_DIR)
  add_subdirectory("${REXSDK_DIR}" rexglue-sdk)
else ()
  find_package(rexglue 0.12.0 REQUIRED CONFIG)
endif ()
rexglue_project(joy_ride_turbo OUTPUT_DIR generated/default)

# Host sources. src/main.cpp stays on the executable.
set(JOYRIDETURBO_HOST_SOURCES
  src/joy_ride_turbo_hooks.cpp
  src/sona_avatar_bridge.cpp
)

set(SONA_SDK_DIR "" CACHE PATH "Path to 360sona Native SDK (windows-x64)")
if (NOT SONA_SDK_DIR)
  file(GLOB _sona_candidates
    "${CMAKE_CURRENT_SOURCE_DIR}/thirdparty/sona-sdk/360sona-native-sdk-*"
    "${CMAKE_CURRENT_SOURCE_DIR}/../thirdparty/sona-sdk/360sona-native-sdk-*"
  )
  if (_sona_candidates)
    list(GET _sona_candidates 0 SONA_SDK_DIR)
  endif ()
endif ()
if (NOT EXISTS "${SONA_SDK_DIR}/include/sona.h")
  message(FATAL_ERROR
    "360sona Native SDK not found (SONA_SDK_DIR='${SONA_SDK_DIR}'). "
    "Download the free 360sona Native SDK from https://360sona.com and pass -DSONA_SDK_DIR=<path> "
    "or unpack it into thirdparty/sona-sdk/.")
endif ()

# OBJECT and never STATIC, an archive drops the REX_EXPORT symbols.
add_library(joy_ride_turbo_common OBJECT ${JOYRIDETURBO_HOST_SOURCES})
rexglue_setup_host_library(joy_ride_turbo_common)
target_include_directories(joy_ride_turbo_common PRIVATE "${SONA_SDK_DIR}/include")

if (WIN32)
  enable_language(RC)
  add_executable(joy_ride_turbo WIN32
    src/main.cpp
    src/xbox360_achievement_toast.cpp
    resources/joy_ride_turbo.rc
  )
else ()
  add_executable(joy_ride_turbo
    src/main.cpp
    src/xbox360_achievement_toast.cpp
  )
endif ()

rexglue_setup_target(joy_ride_turbo)
if (CMAKE_SYSTEM_PROCESSOR MATCHES "x86_64|AMD64" AND JRT_CPU_ARCH)
  foreach(_jrt_tgt joy_ride_turbo joy_ride_turbo_common joy_ride_turbo_recompiled)
    if (TARGET ${_jrt_tgt})
      target_compile_options(${_jrt_tgt} PRIVATE $<$<CONFIG:Release>:-march=${JRT_CPU_ARCH}>)
    endif ()
  endforeach()
endif ()
target_link_libraries(joy_ride_turbo PRIVATE
  joy_ride_turbo_common
  "${SONA_SDK_DIR}/lib/sona.lib"
)
if (WIN32)
  target_link_libraries(joy_ride_turbo PRIVATE winmm windowscodecs ole32)
endif ()

if (WIN32)
  add_custom_command(TARGET joy_ride_turbo POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different
      "${SONA_SDK_DIR}/bin/sona.dll"
      "$<TARGET_FILE_DIR:joy_ride_turbo>/sona.dll"
    COMMAND ${CMAKE_COMMAND} -E copy_if_different
      "${SONA_SDK_DIR}/sona-licence.json"
      "$<TARGET_FILE_DIR:joy_ride_turbo>/sona-licence.json"
    COMMAND ${CMAKE_COMMAND} -E make_directory
      "$<TARGET_FILE_DIR:joy_ride_turbo>/data"
    COMMAND ${CMAKE_COMMAND} -E copy_if_different
      "${SONA_SDK_DIR}/data/sona-catalogue.bin"
      "$<TARGET_FILE_DIR:joy_ride_turbo>/data/sona-catalogue.bin"
  )
endif ()

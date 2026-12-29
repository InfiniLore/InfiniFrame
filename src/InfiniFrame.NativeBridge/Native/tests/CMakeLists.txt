cmake_minimum_required(VERSION 4.0)
project(InfiniFrame.Native.Tests LANGUAGES CXX)

# Configure independently of the shared library so no WebView SDK or JS build is needed.
enable_testing()
include(FetchContent)
include(GoogleTest)
include("${CMAKE_CURRENT_SOURCE_DIR}/../.cmake/BuildOptions.cmake")

set(BUILD_GMOCK OFF)
set(INSTALL_GTEST OFF)
set(gtest_force_shared_crt ON)
FetchContent_Declare(googletest
        URL https://github.com/google/googletest/archive/refs/tags/v1.17.0.tar.gz
        URL_HASH SHA256=65fab701d9829d38cb77c14acdc431d2108bfdbf8979e40eb8ae567edf10b27c
        EXCLUDE_FROM_ALL
        SYSTEM)
FetchContent_MakeAvailable(googletest)

add_executable(InfiniFrame.Native.Tests
        DimensionsTests.cpp
        StringCopyTests.cpp
        ExportValidationTests.cpp
        CustomSchemeResponseTests.cpp
        ../src/Runtime/Internal/Interop/Exports/ExportErrorState.cpp)
target_compile_features(InfiniFrame.Native.Tests PRIVATE cxx_std_23)
set_target_properties(InfiniFrame.Native.Tests PROPERTIES CXX_EXTENSIONS OFF CXX_SCAN_FOR_MODULES OFF)
target_include_directories(InfiniFrame.Native.Tests PRIVATE ../src)
target_link_libraries(InfiniFrame.Native.Tests PRIVATE GTest::gtest_main)
infiniframe_enable_sanitizers(InfiniFrame.Native.Tests)

gtest_discover_tests(InfiniFrame.Native.Tests)

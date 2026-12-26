# Native build

## Build performance

`../native-build.ps1` keeps its CMake build directory by default. Re-running it therefore performs a normal incremental
CMake build; pass `-Clean` only when a fresh configure is needed.

The native project automatically uses `sccache` or `ccache` when either is on
`PATH`. Set `-DINFINIFRAME_COMPILER_CACHE=OFF` to disable that discovery, or set it to a specific executable for a
reproducible toolchain setup.

For local clean-build experiments, `-DINFINIFRAME_ENABLE_UNITY_BUILD=ON` enables CMake unity batches. It is deliberately
off by default because normal source files give the fastest and most isolated incremental rebuilds.

Generated JavaScript embedding files are written below the CMake binary directory (`generated/InfiniFrameJs`); they must
not be edited or committed.

## Native unit tests

The standalone test project requires CMake 4.0+ and a C++23 toolchain with the
platform SDK (MSVC, Apple Clang, GCC or Clang). It builds the portable helpers
directly, without the shared library, .NET, Node.js, GTK, a WebView or a display
server. The first configure downloads GoogleTest 1.17.0 and verifies its SHA-256
digest. For offline builds, pass
`-DFETCHCONTENT_SOURCE_DIR_GOOGLETEST=/path/to/googletest` with an unpacked
copy of that release.

Run these commands from `src/InfiniFrame.NativeBridge/Native`.

```sh
cmake -S tests -B build/unit-tests -DCMAKE_BUILD_TYPE=Release
cmake --build build/unit-tests --config Release --parallel
ctest --test-dir build/unit-tests -C Release --output-on-failure --no-tests=error
```

Add `-R SchemeResponse` to the CTest command to run a subset. For memory and
undefined behavior checks on GCC or Clang, configure a separate Debug build
with `-DINFINIFRAME_SANITIZER=AddressUndefined`.

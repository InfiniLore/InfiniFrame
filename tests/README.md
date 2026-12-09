# InfiniFrame Tests

This directory contains the unit, integration, and automation test suites for InfiniFrame.

## Test Organization

### Unit and Integration Tests (`InfiniTests.*`)

| Project                                  | Description                                                                                                                                              |
|------------------------------------------|----------------------------------------------------------------------------------------------------------------------------------------------------------|
| `InfiniTests/`               | Shared fixtures, platform helpers, mocks, and test-host infrastructure                                                                                   |
| `InfiniTests.InfiniFrame.Application/`  | Application lifecycle, registration, and run-loop tests                                                                                                  |
| `InfiniTests.InfiniFrame.Window/`       | Native window, feature, event, and lifecycle tests                                                                                                       |
| `InfiniTests.InfiniFrame.Blazor/`        | Blazor component tests                                                                                                                                   |
| `InfiniTests.InfiniFrame.BlazorWebView/` | BlazorWebView integration tests                                                                                                                          |
| `InfiniTests.InfiniFrame.Js/`            | JavaScript interop tests                                                                                                                                 |
| `InfiniTests.InfiniFrame.NativeBridge/`  | Native bridge layer tests                                                                                                                                |
| `InfiniTests.InfiniFrame.Shared/`        | Shared types and interfaces tests                                                                                                                        |
| `InfiniTests.InfiniFrame.SingleFile/`    | Single-file packaging tests                                                                                                                              |
| `InfiniTests.InfiniFrame.Tools.Pack/`    | Pack tool tests                                                                                                                                          |
| `InfiniTests.InfiniFrame.WebServer/`     | Web server integration tests                                                                                                                             |

### Automation / E2E Tests (`InfiniAutomationTests.*`)

End-to-end tests using **Playwright** for browser automation:

| Project                                          | Description                         |
|--------------------------------------------------|-------------------------------------|
| `InfiniAutomationTests/`                         | Core automation test infrastructure |
| `InfiniAutomationTests.WebApp/`                  | Web app automation tests            |
| `InfiniAutomationTests.WebApp.Angular/`          | Angular integration tests           |
| `InfiniAutomationTests.WebApp.React/`            | React integration tests             |
| `InfiniAutomationTests.WebApp.Vue/`              | Vue.js integration tests            |
| `InfiniAutomationTests.BlazorWebView.MudBlazor/` | MudBlazor integration tests         |

### Script Tests

Python unit tests for repository scripts (in `tests/scripts/`):
- `test_coverage_report.py`
- `test_update_native_vendor_deps.py`
- `test_validate_package_id_prefix.py`

## Running Tests

### Prerequisites

- .NET 10 and 11 SDKs
- Node.js 26 (for JS interop tests)
- Platform-specific dependencies (see [Getting Started](../docs/docs/guides/getting-started.md))

### Run All Tests

```bash
dotnet test --solution InfiniFrame.GitHubActions.Testing.slnf --max-parallel-test-modules 1 -- --fail-on-unobserved-task-exceptions
```

### Run Specific Test Project

```bash
dotnet test tests/InfiniTests.InfiniFrame.Window/InfiniTests.InfiniFrame.Window.csproj
```

### Run with Filter

```bash
dotnet test --filter "ClassName~SizeFeature"
```

### WebView2 Runtime

The Windows integration test provisions a pinned WebView2 runtime automatically. To reuse an existing extracted runtime, set `INFINIFRAME_TEST_WEBVIEW2_RUNTIME_PATH`.

## Test Framework

- **Unit tests:** [TUnit](https://github.com/thomhurst/TUnit)
- **Mocking:** TUnit.Mocks
- **Browser automation:** Playwright
- **Multi-target:** `net10.0`, `net11.0`

## Docker

## Linux Build Requirements

Linux CI uses the prebuilt image under `.github/ci/linux-image`. For a local
container smoke test, run `.github/ci/linux-image/validate.sh` with `x11` or
`wayland`.

The focused native build is:

```bash
cmake -S src/InfiniFrame.NativeBridge/Native -B src/InfiniFrame.NativeBridge/Native/build-linux -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build src/InfiniFrame.NativeBridge/Native/build-linux --parallel
```

If WebKit fails to start, verify `DISPLAY`, `/mnt/wslg`, and `pkg-config --modversion webkitgtk-6.0`; do not substitute a Windows-built native library.

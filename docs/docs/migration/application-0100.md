# Migrate from InfiniFrame 0.62.x to 0.100.x

This guide covers the intentional changes for applications upgrading from the
0.62.x line to the 0.100.x application-first API. It complements the
[Photino-to-InfiniFrame guide](photino-breaking-changes.md), which covers the
earlier migration from Photino.

The changes below are based on the published `v0.62.1` source and the 0.100
implementation. The old Blazor and WebServer hosting types were removed in
InfiniFrame #422 (`3d6fdf4c`); they are **not** present as obsolete types or
compatibility shims in 0.100.

## 1. Update target frameworks and package references

| | 0.62.x | 0.100.x |
|---|---|---|
| Supported .NET target frameworks | `net8.0`, `net9.0`, `net10.0` | `net10.0`, `net11.0` |
| Core package | `InfiniLore.InfiniFrame` | `InfiniLore.InfiniFrame` |
| Blazor WebView integration | `InfiniLore.InfiniFrame.BlazorWebView` | `InfiniLore.InfiniFrame.BlazorWebView` |
| ASP.NET Core integration | `InfiniLore.InfiniFrame.WebServer` | `InfiniLore.InfiniFrame.WebServer` |
| Single-file packaging | `InfiniLore.InfiniFrame.SingleFile` | `InfiniLore.InfiniFrame.SingleFile` |

Retarget projects from .NET 8 or 9 to .NET 10 or 11 before upgrading. The package
IDs for the main integrations remain the same. The 0.100 implementation is more
modular: application, window, security, and static-asset APIs are separate
modules, alongside the `Shared` and `NativeBridge` modules already present in
0.62.x. The new package IDs include `InfiniLore.InfiniFrame.Application`,
`InfiniLore.InfiniFrame.Window`, `InfiniLore.InfiniFrame.Security`, and
`InfiniLore.InfiniFrame.StaticAssets`. The core package references the modules
it needs, so typical apps should keep referencing the core package and whichever
integration package they use rather than adding implementation packages
individually.

### Migrate Blazor window controls

Remove the reference to `InfiniLore.InfiniFrame.Blazor` and rebuild your app.
Keep `InfiniLore.InfiniFrame.BlazorWebView` for in-process hosting. It now gets
`AddInfiniFrameJs()` from `InfiniLore.InfiniFrame.Js` and registers the service for you.
If you register interop yourself, reference `InfiniLore.InfiniFrame.Js` and keep
your existing `using InfiniFrame.Blazor` directive for `IInfiniFrameJs`.

The four Razor components are no longer shipped. Remove them to use the native
window frame, or follow the [custom window chrome guide](../guides/custom-window-chrome.md)
to replace them in your own layout.

| Former component | Application markup |
|---|---|
| `InfiniFrameWindowDragArea` | An element with `data-infiniframe-drag-region` |
| `InfiniFrameWindowButton` | A button that invokes the corresponding window action |
| `InfiniFrameWindowResizeThumb` | A positioned element with `data-infiniframe-resize` |
| `InfiniFrameWindowResizeThumbContainer` | Resize zones for the four edges and four corners |

### Application types

The canonical application types are
`InfiniFrame.Application.InfiniFrameApplication` and
`InfiniFrame.Application.InfiniFrameApplicationBuilder`. The shared
`IInfiniFrameApplication` contract remains in the root `InfiniFrame` namespace.

```xml
<PropertyGroup>
  <TargetFramework>net10.0</TargetFramework>
</PropertyGroup>
```

For platform development dependencies and GUI test requirements, see
[Getting Started](../guides/getting-started.md).

## 2. Move application hosting to `InfiniFrameApplication`

0.62.x offered separate Blazor and WebServer app owners. In 0.100, the core
application owns registered windows, the dependency-injection provider,
integration startup/shutdown, and the native application lifecycle. Use
`InfiniFrameApplication.CreateBuilder(args)` as the composition root.

`CreateBuilder` creates a managed builder. `WithWindow` registers window
configuration but does not construct a native window. `UseBlazorWebView` and
`UseWebServer` configure integrations. `Build()` creates the app/provider and
applies integrations, but does not start them or build windows. `Run()` or
`RunAsync()` starts integrations, builds the windows, runs the native lifecycle,
and disposes the app when it exits.

Create a fresh builder for each app; builders are single-use. An application can
be run once. For the full ownership, disposal, named-window, and shutdown
contract, see [Application Lifecycle](../guides/application-lifecycle.md).

### Removed hosting symbols and compatibility

The old host types and interfaces were removed in #422; 0.100 does not keep
them as obsolete wrappers. Migrate as follows:

| Removed 0.62.x API | 0.100.x replacement |
|---|---|
| `InfiniFrameBlazorApp`, `InfiniFrameBlazorAppBuilder`, `IInfiniFrameBlazorApp`, `IInfiniFrameBlazorAppBuilder` | `InfiniFrameApplication`, `InfiniFrameApplicationBuilder`, and the `UseBlazorWebView` integration. |
| `InfiniFrameWebApplication`, `InfiniFrameWebApplicationBuilder`, `IInfiniFrameWebApplicationBuilder` | `InfiniFrameApplication` plus `UseWebServer` / `InfiniFrameWebServerConfiguration`. |
| `WithInfiniFrameWindowBuilder(...)` | `WithWindow(...)` or `WithWindow(id, ...)`. |
| `Build(IServiceProvider)` and the old app's public `ServiceProvider` | Register services in `builder.Services`; consume them through DI. The new builder has no external-provider overload. |
| `Stop()`, `StopAsync()`, `UseAutoServerClose()` on the old WebServer app | Application-owned shutdown. `Shutdown()` closes all owned windows and registered servers stop as the app disposes; there is no per-server stop shim. |

`UseBlazorWebView` and `UseWebServer` are current extension methods.
`WithBlazorWebView` is also a current fluent alias for Blazor configuration, not
a compatibility shim for the removed `InfiniFrameBlazorAppBuilder`.

### Blazor WebView: before and after

**0.62.x**

```csharp
using InfiniFrame;
using InfiniFrame.BlazorWebView;
using InfiniFrameExample.Components;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var builder = InfiniFrameBlazorAppBuilder.CreateDefault(
            args,
            window => window.SetTitle("My Blazor app"));

        builder.RootComponents.Add<App>("app");
        builder.Build().Run();
    }
}
```

**0.100.x**

```csharp
using InfiniFrame.Application;
using InfiniFrame;
using InfiniFrame.BlazorWebView;
using InfiniFrameExample.Components;

var builder = InfiniFrameApplication.CreateBuilder(args)
    .WithWindow("main", window => window.SetTitle("My Blazor app"));

builder.UseBlazorWebView(blazor =>
    blazor.RootComponents.Add<App>("app"));

await builder.Build().RunAsync();
```

Register services through `builder.Services`. Configure the app window with
`WithWindow`; configure root components with `UseBlazorWebView`. The old
`InfiniFrameBlazorAppBuilder.WithInfiniFrameWindowBuilder(...)` maps to
`WithWindow(...)`. There is no 0.100 `Build(IServiceProvider)` overload or
public application `ServiceProvider` property; use the builder's service
collection and regular dependency injection.

### WebServer: before and after

**0.62.x**

```csharp
using InfiniFrame;
using InfiniFrame.WebServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var builder = InfiniFrameWebApplication.CreateBuilder(args);
        builder.WebApp.WebHost.UseUrls("http://127.0.0.1:5055");
        builder.WindowBuilder
            .SetStartPageUrl("http://127.0.0.1:5055")
            .SetTitle("My web app");

        var app = builder.Build();
        app.UseAutoServerClose();
        app.WebApp.MapGet("/", () => "Hello from InfiniFrame");
        app.Run();
    }
}
```

**0.100.x**

```csharp
using InfiniFrame;
using InfiniFrame.Application;
using InfiniFrame.WebServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

var builder = InfiniFrameApplication.CreateBuilder(args)
    .WithWindow("web", window => window.SetTitle("My web app"));

builder.UseWebServer("web", web =>
{
    web.WebHost.UseUrls("http://127.0.0.1:5055");
    web.ConfigureWebApplication(server =>
        server.MapGet("/", () => "Hello from InfiniFrame"));
});

await builder.Build().RunAsync();
```

The old `InfiniFrameWebApplication`, its builder/interface, `Stop()` /
`StopAsync()`, and `UseAutoServerClose()` are removed. `UseWebServer` starts
and stops its ASP.NET Core app as part of the owning `InfiniFrameApplication`
lifecycle. There is no per-server stop shim: `Shutdown()` requests
application-wide window closure, and registered servers stop during app
shutdown. Closing one targeted window does not stop its server while other
application windows remain.

`UseWebServer` now resolves the actual bound address after startup (including a
dynamic port) and navigates its selected windows there. It also trusts that
resolved origin for the selected windows. Remove the old manually coordinated
start URL when it duplicates this behavior.

### Core-only windows

The direct `InfiniFrameWindowBuilder.Create().Build()` API remains available for
standalone windows and does not have to be migrated. Move to
`InfiniFrameApplication` when you need app-owned DI/integrations or multiple
windows:

```csharp
using InfiniFrame.Application;

await InfiniFrameApplication.CreateBuilder(args)
    .WithWindow("main", window => window
        .SetTitle("My app")
        .SetStartPageUrl("https://example.com"))
    .Build()
    .RunAsync();
```

## 3. Window, run, shutdown, and disposal changes

- Register every application-owned window with `WithWindow(...)` before
  `Build()`. Use `WithWindow(id, ...)` when an integration must target it.
- `Build()` is a composition step, not a window-construction step. Windows are
  created when `Run()` / `RunAsync()` starts, after integration startup.
- The core application supports multiple named and unnamed windows. IDs are
  non-empty, ordinal, and case-sensitive. `GetWindow` finds live built windows;
  `TryGetWindow` returns null before construction, for unknown/closed IDs, and
  after disposal. See the [named-window contract](../guides/application-lifecycle.md#named-windows).
- The application may run only once, and a builder may build only one app.
  Run methods dispose the app on exit, including startup failure/cancellation.
  Await `RunAsync()`; do not reuse an application after it exits.
- `Shutdown()` is an idempotent application-wide shutdown request.
  `CloseAll()` closes currently built windows without marking shutdown requested.
  During startup, a shutdown request is observed when the startup action returns;
  an integration that ignores cancellation can delay shutdown.
- Prefer `await using` / `DisposeAsync()` for asynchronous services and windows.
  While running, request shutdown and await the run method rather than disposing
  concurrently.
- The old WebServer `UseAutoServerClose()` behavior was coupled to its single
  window. In 0.100, integrations belong to the application; closing one window
  does not stop the app or other windows. Use `Shutdown()` when you intend to
  close the whole application.

## 4. Multiple windows and integration limits

Core application multi-window support is independent of integration limits:

- **Core:** multiple named and unnamed windows can coexist. Closing one does
  not close siblings; the run drains after all live windows close.
- **Blazor WebView:** currently one `UseBlazorWebView` registration and one
  target window per application. Other core windows can coexist as non-Blazor
  windows. There is no multi-Blazor-window manager in 0.100.
- **WebServer:** one server registration can target several explicit window
  IDs; separate `UseWebServer` registrations can target different windows. A
  missing target ID is inferred only when exactly one window is registered.

See the [Blazor WebView](../guides/blazor-webview.md) and
[WebServer](../guides/web-server.md) guides for integration examples.

## 5. Threading and native runtime requirements

| Platform | Requirement in 0.100 |
|---|---|
| Windows | WebView2 Runtime must be installed. `Run()` requires an STA caller (for example `[STAThread]` on `Main`); `RunAsync()` creates an InfiniFrame-owned STA for native registration, window construction, and the message loop. |
| macOS | macOS 12.0 or newer, with AppKit/WKWebKit and the matching Xcode SDK (the 12.0 deployment target is unchanged from 0.62.1). AppKit work is dispatched to the process main thread, and the process main run loop must remain available. |
| Linux | GTK 4 and WebKitGTK 6.0; install `libgtk-4-dev`, `libwebkitgtk-6.0-dev`, `libnotify-dev`, X11/Wayland development headers, and `pkg-config`. GUI runs/tests need an X11 or Wayland display. GTK work is performed on InfiniFrame's native owner thread. |

The Linux native backend changed since 0.62.x from GTK 3 / WebKit2GTK 4.1
(`gtk+-3.0`, `webkit2gtk-4.1`) to GTK 4 / WebKitGTK 6.0
(`gtk4`, `webkitgtk-6.0`). Update build images and system packages; do not keep
the old GTK3/WebKit2GTK development dependencies. The GTK owner thread is
process-scoped. See [Linux prerequisites](../guides/getting-started.md#linux-notes)
and [macOS lifecycle](../guides/macos-application-lifecycle.md).

## 6. Single-file, trimming, and NativeAOT

The `InfiniLore.InfiniFrame.SingleFile` package remains the packaging entry point.
It embeds native runtime files and web assets for an explicit RID. Call
`InfiniFrameSingleFile.Initialize()` before `InfiniFrameApplicationBuilder.Build()`
so the native resolver is installed before the native application is created:

```csharp
using InfiniFrame.Application;
using InfiniFrame;
using InfiniFrame.SingleFile;

InfiniFrameSingleFile.Initialize();
await InfiniFrameApplication.CreateBuilder(args)
    .WithWindow("main", window => window.SetStartPageUrl("https://example.com"))
    .Build()
    .RunAsync();
```

For an embedded `wwwroot` used by a core window, call
`window.AddSingleFileRequirements()` in the `WithWindow` callback. For Blazor
WebView, call `blazor.AddSingleFileRequirements()` in the
`UseBlazorWebView` configuration callback so it can register the embedded
static-asset provider.

The single-file package and its MSBuild targets are validated separately from
the core NativeAOT consumer smoke publish. The 0.100 CI smoke validates the
core package on `net10.0`/`net11.0`; annotated reflection/dynamic-code APIs can
still require application-specific rooting or may be unsuitable for a fully
trimmed/AOT deployment. Validate your own publish profile and heed linker
warnings. See [Single-File Packaging](../guides/pack-tool.md) and
[Trimming and NativeAOT](../guides/trim-aot-compatibility.md).

## 7. Web messages, custom schemes, and security

The v2 JSON message envelope and URI trusted-origin policy were already present
in 0.62.x; they are not new wire/API versions introduced by this migration.
Applications already using `window.infiniframe.host.postData` with v2 envelopes
can keep that protocol:

```json
{ "id": "save", "command": "Post", "version": 2, "data": { "name": "Ada" } }
```

Send through `window.infiniframe.host.postData`; direct `chrome.webview` calls
are not a supported cross-platform API. `RegisterWebMessagePostHandler` handles
matching Post envelopes, `RegisterWebMessageGetHandler` handles Get requests,
and `RegisterWebMessageReceivedHandler` is used for Blazor's internal
`__bwv:` pass-through. Malformed/non-envelope/version-invalid messages are
rejected and logged. The default complete-message limit is 16 MiB UTF-8 bytes
per window and can be configured from 128 KiB to 64 MiB.
See the [web-message protocol guide](../guides/javascript-interop.md#public-transport-and-handler-behavior)
for exact routing and failure behavior.

URI trust is separate from browser `WebSecurity`; keep browser security enabled
and explicitly trust external origins you need. Blazor WebView uses its internal
`app://localhost/` origin and registers/trusts it through the integration.
`AppBaseUri` must use the `app://` scheme; a custom host is allowed. WebServer
resolves its bound address after startup and trusts that origin for its selected
windows. Custom schemes must be registered with a handler, and custom external
origins must be explicitly trusted where appropriate. See
[Browser security](../guides/browser-feature.md#uri-security-policy-trusted-origins)
and [custom scheme navigation/CORS](../guides/page-navigation-feature.md#cors-and-platform-behavior).

## Migration checklist

- [ ] Retarget to `net10.0` or `net11.0`; remove `net8.0`/`net9.0` targets.
- [ ] Keep the core package and add the needed `BlazorWebView`, `WebServer`, or
      `SingleFile` integration package.
- [ ] Replace removed standalone Blazor/WebServer builders with
      `InfiniFrameApplication.CreateBuilder(args)`.
- [ ] Move window setup to `WithWindow`; register named windows before using
      integration target IDs.
- [ ] Move Blazor root components to `UseBlazorWebView` and ASP.NET middleware/
      endpoints to `UseWebServer(...ConfigureWebApplication...)`.
- [ ] Replace per-window server stop assumptions with application-wide
      `Shutdown()` where that is intended.
- [ ] Use `RunAsync()` for async/top-level programs, or call synchronous
      `Run()` from a Windows STA thread.
- [ ] Update Linux images from GTK3/WebKit2GTK 4.1 to GTK4/WebKitGTK 6.0.
- [ ] For single-file output, initialize the resolver before `Build()` and
      publish for an explicit RID.
- [ ] Review trim/AOT warnings, trusted origins, custom schemes, and the v2
      web-message envelope.
- [ ] Build/test each target OS and RID; Windows cannot validate AppKit or GTK.


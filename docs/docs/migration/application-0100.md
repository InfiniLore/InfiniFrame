# Application API migration: 0.62.x to 0.100.0

This page records the intentional application-hosting breaks verified between the published
`v0.62.1` source and the 0.100 application-first API. It is separate from the
[Photino migration](photino-breaking-changes.md).

## Legacy Blazor and WebServer hosting APIs are removed

The 0.100 source and packages do not contain compatibility shims for the old standalone
hosting objects. The removal was part of the application-builder redesign in commit
`3d6fdf4c` (InfiniFrame #422); these APIs are removed, not obsolete or deprecated.

| 0.62.1 API | 0.100.0 replacement |
|---|---|
| `InfiniFrameBlazorAppBuilder.CreateDefault(...).Build()` and `InfiniFrameBlazorApp.Run()` / `RunAsync()` | `InfiniFrameApplication.CreateBuilder(args).WithWindow(...).UseBlazorWebView(...).Build().Run()` / `RunAsync()` |
| `InfiniFrameWebApplication.CreateBuilder(args)` returning `InfiniFrameWebApplicationBuilder`, then `Build()` / `Run()` / `RunAsync()` | `InfiniFrameApplication.CreateBuilder(args).WithWindow(id, ...).UseWebServer(id, ...).Build().Run()` / `RunAsync()` |
| `IInfiniFrameBlazorApp` and `IInfiniFrameBlazorAppBuilder` | No direct replacement interface; use the application contract `IInfiniFrameApplication` and `InfiniFrameApplicationBuilder`. |
| `IInfiniFrameWebApplicationBuilder` | No direct replacement interface; configure the shared application through `InfiniFrameApplicationBuilder` and the WebServer integration through `InfiniFrameWebServerConfiguration`. |
| Legacy web hosting's `WebApp`, `WindowBuilder`, and coupled `Window` ownership | `InfiniFrameWebServerConfiguration.WebHost` / `ConfigureWebApplication`, plus window registration on the application builder. |
| `InfiniFrameBlazorAppBuilder.WithInfiniFrameWindowBuilder(...)` | `InfiniFrameApplicationBuilder.WithWindow(...)` (or `WithWindow(id, ...)`). |
| `InfiniFrameBlazorAppBuilder.Build(IServiceProvider)` and public app `ServiceProvider` | No external-provider overload or public application provider in 0.100. Register services through `builder.Services`; consume them through normal DI. |
| `InfiniFrameWebApplication.Stop()` / `StopAsync()` / `UseAutoServerClose()` | No per-server stop shim. The app owns server shutdown; `IInfiniFrameApplication.Shutdown()` requests application-wide closure and registered servers stop during application disposal. |

Example migration:

```csharp
// 0.62.x (Blazor)
var oldBuilder = InfiniFrameBlazorAppBuilder.CreateDefault(args, ConfigureWindow);
oldBuilder.RootComponents.Add<App>("app");
oldBuilder.Build().Run();

// 0.100.0
await using var app = InfiniFrameApplication.CreateBuilder(args)
    .WithWindow(ConfigureWindow)
    .UseBlazorWebView(blazor => blazor.RootComponents.Add<App>("app"))
    .Build();
await app.RunAsync();
```

```csharp
// 0.62.x (WebServer)
InfiniFrameWebApplication.CreateBuilder(args)
    .Build()
    .Run();

// 0.100.0
await InfiniFrameApplication.CreateBuilder(args)
    .WithWindow("web", ConfigureWindow)
    .UseWebServer("web", web => web.ConfigureWebApplication(ConfigureServer))
    .Build()
    .RunAsync();
```

`UseBlazorWebView` and `UseWebServer` are current integration extension methods. The
`WithBlazorWebView` extension is also currently available as a fluent alias; it is not a
shim for the removed `InfiniFrameBlazorAppBuilder`.

## Lifecycle and multi-window changes

- The application builder now owns service-provider creation, integration startup/shutdown,
  and registered windows. `Build()` creates the application but defers integration startup
  and native window construction until `Run()` or `RunAsync()`.
- A built application is single-run and disposes itself at the end of its run. Create a new
  application (and builder) for a subsequent run.
- The core application now registers multiple windows. Named IDs are ordinal and
  case-sensitive. WebServer integrations must name their targets when there is more than
  one registered window; a single server can be bound to several windows or separate
  servers can target different windows.
- Blazor WebView is deliberately narrower: one registration and one target window per
  application. This is an integration limitation, not a core multi-window limitation.
- WebServer lifecycle is application-owned in 0.100. Closing one targeted window does not
  stop its server while other application windows remain; application shutdown stops all
  registered servers. Replace old per-window auto-stop behavior with explicit application
  shutdown logic if that behavior is required.
- Windows `Run()` requires an STA caller; `RunAsync()` supplies an InfiniFrame-owned STA
  thread. macOS AppKit work remains on the process main thread, and Linux GTK work runs on
  its native owner thread. See the [application lifecycle contract](../guides/application-lifecycle.md).


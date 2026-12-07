# Web Server Guide

`InfiniLore.InfiniFrame.WebServer` hosts an ASP.NET Core application alongside native InfiniFrame windows.
The standalone `InfiniFrameWebApplication` hosting API from 0.62.x was removed; see the
[0.100 application migration guide](../migration/application-0100.md).

## Installation

```bash
dotnet add package InfiniLore.InfiniFrame.WebServer
```

## Minimal Setup

```csharp
using InfiniFrame.Application;
using InfiniFrame;
using InfiniFrame.WebServer;

var app = InfiniFrameApplication.CreateBuilder(args)
    .WithWindow("web", window => window.SetTitle("My Desktop App"))
    .UseWebServer("web", web => web.ConfigureWebApplication(application =>
        application.MapGet("/", () => "Hello from InfiniFrame")))
    .Build();

await app.RunAsync();
```

`Run()` / `RunAsync()` start the server, open the window, and stop the server during application shutdown.

## Configuration

`InfiniFrameWebServerConfiguration` exposes `WebHost` for Kestrel configuration and
`ConfigureWebApplication` for configuring the built `WebApplication`:

```csharp
var builder = InfiniFrameApplication.CreateBuilder(args)
    .WithWindow("web", window => window
        .SetTitle("Web App")
        .SetSize(1280, 720));

builder.UseWebServer("web", web => {
    web.WebHost.UseUrls("http://127.0.0.1:5055");
    web.ConfigureWebApplication(application => {
        application.UseRouting();
        application.MapGet("/health", () => Results.Ok());
    });
});

await builder.Build().RunAsync();
```

The server's bound address is resolved after startup. Wildcard bindings are converted to a loopback URL before navigation and origin trust are configured.
With one registered window, the target ID may be omitted. With multiple registered windows,
pass explicit existing IDs. A single server can be bound to several windows, or separate
`UseWebServer` registrations can each serve a different window. See
[Application Lifecycle](application-lifecycle.md#multiple-windows-and-integrations).

## Dependency Injection

Application services are copied into the ASP.NET Core service collection. Window APIs can therefore be injected into handlers:

```csharp
using InfiniFrame;

application.MapGet("/close", (IInfiniFrameApplication frame) => {
    frame.GetWindow("web").Close();
    return Results.Ok();
});
```

`IInfiniFrameApplication` is available in the WebServer service provider. Resolve the
named window through it rather than injecting `IInfiniFrameWindow`: unlike the Blazor
WebView integration, WebServer does not register one implicit window singleton.

## Blazor Server

```csharp
using InfiniFrame.Application;
using InfiniFrame.WebServer;

var builder = InfiniFrameApplication.CreateBuilder(args)
    .WithWindow(window => window.SetTitle("Blazor Server"));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.UseWebServer(web => web.ConfigureWebApplication(application =>
    application.MapRazorComponents<App>().AddInteractiveServerRenderMode()));

await builder.Build().RunAsync();
```

For static assets, configure the appropriate ASP.NET Core static-file or static-asset middleware in `ConfigureWebApplication`.

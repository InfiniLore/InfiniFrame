# Application Lifecycle

The application API coordinates one native application instance, its windows, dependency
injection, and optional integrations. The canonical concrete types are
`InfiniFrame.Application.InfiniFrameApplication` and
`InfiniFrame.Application.InfiniFrameApplicationBuilder`. The shared
`InfiniFrame.IInfiniFrameApplication` contract is in the root `InfiniFrame` namespace.
The application implementation ships in `InfiniLore.InfiniFrame.Application`; the
shared interface is in `InfiniLore.InfiniFrame.Shared`. Blazor WebView and WebServer
extensions/configuration types live in their respective `InfiniFrame.BlazorWebView`
and `InfiniFrame.WebServer` namespaces and packages.

## Creating and running

```csharp
using InfiniFrame.Application;
using InfiniFrame.WebServer;

await using InfiniFrameApplication app = InfiniFrameApplication.CreateBuilder(args)
    .WithWindow("main", window => window.SetTitle("My app"))
    .UseWebServer("main", web => web.ConfigureWebApplication(server =>
        server.MapGet("/", () => "Hello")))
    .Build();

await app.RunAsync();
```

The calls have separate responsibilities:

| API | Responsibility |
|---|---|
| `CreateBuilder(args)` | Creates a managed composition root and service collection; it does not create the native application or windows. |
| `Initialize()` / `Initialize(logger)` | Creates the native application immediately without the builder/DI composition path. Windows may then be registered with `RegisterWindow` or `WithWindow`. |
| `WithWindow` / `RegisterWindow` | Registers window configuration. Native windows are not constructed yet. |
| `UseBlazorWebView` / `UseWebServer` | Adds integration services and startup/shutdown actions and binds the integration to registered windows. |
| `Build()` | Creates the native application and root service provider, queues windows, and applies integrations. It neither starts integrations nor constructs windows. Create a fresh builder for each application. |
| `Run()` / `RunAsync()` | Performs native platform registration as needed, starts integrations, constructs all registered windows, then enters the native application lifecycle. The app owns and disposes its windows and, for builder-created applications, its root provider. |

An application instance can be run **once**. Windows are built after integration startup
actions complete and immediately before the native event loop begins. A run attempt that
starts the lifecycle disposes the application when it exits, including startup failures
and cancellation. A second run is invalid; after a completed run the instance is disposed.
Only one `InfiniFrameApplication` may be alive in a process at a time; create a later
instance only after the previous instance has finished disposing.

Native platform registration is completed before any native window is built. Synchronous
`Run()` registers the native application before its integration startup actions when
windows require registration; `RunAsync()` starts integrations first and performs native
registration on its platform UI path before window construction.

## Lifecycle and cleanup

- `Shutdown()` is an idempotent shutdown request. `CloseAll()` requests closure of currently
  built windows without itself setting `IsShutdownRequested`.
- A shutdown request made during integration startup does not interrupt that startup action.
  Once startup returns, the application observes the request, skips window construction, and
  performs normal integration/provider cleanup.
- `RunAsync` cancellation before or during integration startup is passed to startup actions;
  cancellation during integration startup normally faults the run with
  `OperationCanceledException`. After integration startup, including during window
  construction or the native loop, cancellation requests graceful shutdown and the run
  task completes after teardown. A startup action that ignores its token can delay shutdown.
- Startup exceptions are propagated after application cleanup is attempted. If a later
  window fails to build, already constructed windows are disposed before the build failure
  is propagated. If both construction and partial-window cleanup fail, an
  `AggregateException` reports both failures.
- Application disposal attempts to dispose every built window and wait for native teardown
  before releasing the native application handle. It then runs registered integration
  shutdown actions and disposes the root service provider. Shutdown-action exceptions are
  logged and suppressed; provider-disposal failures propagate.
- If native window teardown or native application-handle release fails, disposal reports
  the failure and cannot guarantee that later integration/provider cleanup ran. Native
  teardown failures are not silently treated as success.
- Both `Dispose()` and `DisposeAsync()` are idempotent after successful disposal. Prefer
  `await using` / `DisposeAsync()` when asynchronous services or windows are involved.
- While a run is active, request `Shutdown()` (or cancel `RunAsync`) and wait for the run
  method to finish rather than disposing the application concurrently. The run method owns
  the native-loop drain and performs disposal itself.

## Platform threading

Native requirements differ by platform; they are not inferred from the managed async API:

| Platform | `Run()` | `RunAsync()` |
|---|---|---|
| Windows | Must be called on an STA thread. Registration, window construction, and the Win32/WebView2 message loop use that caller thread. | InfiniFrame creates an STA UI thread for native registration, window construction, and the message loop. Integration startup runs before that UI thread is started. |
| macOS | AppKit/WKWebView operations are dispatched to the process main thread. The process main run loop must remain available to service them; do not synchronously block it from another host loop. | AppKit operations are dispatched to the process main thread, while the managed call can await native-loop completion. The process main run loop still has to be serviced by the host. |
| Linux | Native registration initializes GTK on InfiniFrame's process-owned GTK thread; GTK window operations run on that thread. | Uses the same process-owned GTK thread for GTK work. The managed run task waits for native window teardown. |

`RunAsync` avoids requiring a caller-created Windows STA, but it does not make AppKit or
GTK thread requirements disappear. The GTK owner is native and process-scoped; its final
runtime cleanup is deferred to process exit.

## Named windows

Window IDs are application-local, non-empty and non-whitespace strings. Comparison and
uniqueness are ordinal and case-sensitive (`"main"` and `"Main"` are different IDs).
Unnamed windows are allowed and receive generated IDs internally; those IDs are not
available through `WindowRegistrations`.

Before construction, `WindowRegistrations` is a snapshot of pending registrations (`null`
denotes an unnamed registration), `Windows` is empty, and `TryGetWindow(id)` returns null.
`GetWindow(id)` throws `InvalidOperationException` until construction has completed. Once
built, both lookup methods find currently live windows: `GetWindow` throws
`KeyNotFoundException` for an unknown or closed ID, while `TryGetWindow` returns null.
After application disposal, `GetWindow` throws `ObjectDisposedException` and
`TryGetWindow` returns null. A naturally closed window is removed after its native teardown
completes; closing one window does not close its siblings.

## Multiple windows and integrations

The core application supports multiple named and unnamed windows. Closing one live window
does not close the others; the run lifecycle drains after all live windows are closed.

Integration constraints are narrower:

- **Blazor WebView:** currently permits one `UseBlazorWebView` registration and one target
  window for its shared WebView manager. Target that window by ID when the application has
  multiple windows. Other core windows can coexist and are not Blazor windows.
- **WebServer:** each `UseWebServer` registration starts one independent ASP.NET Core
  application. With exactly one registered window, the target may be omitted; otherwise
  supply explicit existing window IDs. One server can target several windows, and separate
  server registrations can target separate windows. Untargeted windows remain independent.


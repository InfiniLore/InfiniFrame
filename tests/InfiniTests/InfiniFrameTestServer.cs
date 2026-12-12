// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.Application;
using InfiniFrame.Utilities;
using InfiniFrame.WebServer;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace InfiniTests;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[MustDisposeResource]
public sealed class InfiniFrameTestServer : IAsyncDisposable {

    private readonly Thread _thread;
    private int _disposed;

    // -----------------------------------------------------------------------------------------------------------------
    // Constructors
    // -----------------------------------------------------------------------------------------------------------------
    private InfiniFrameTestServer(Thread thread) {
        _thread = thread;
    }
    public required IInfiniFrameWindow Window { get; init; }
    public required WebApplication WebApplication { get; init; }

    // -----------------------------------------------------------------------------------------------------------------
    // Methods
    // -----------------------------------------------------------------------------------------------------------------
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        try {
            await Window.CloseAsync();
        }
        catch (ApplicationException) {
            // ignored
        }
        catch (ObjectDisposedException) {
            // ignored
        }

        try {
            await WebApplication.StopAsync();
        }
        catch (OperationCanceledException) {
            // ignored
        }
        catch (ObjectDisposedException) {
            // ignored
        }

        bool stoppedInTime = _thread.Join(TimeSpan.FromSeconds(5));
        if (!stoppedInTime) {
            Console.WriteLine(
                $"[InfiniFrameServerTestUtility] Warning: server thread did not stop within 5s. " +
                $"ThreadId={_thread.ManagedThreadId}, State={_thread.ThreadState}. Interrupting thread.");
            _thread.Interrupt();
        }

    }

    [MustDisposeResource]
    public static InfiniFrameTestServer Create(
        Action<IWebHostBuilder>? appBuilder = null,
        Action<IInfiniFrameWindowBuilder>? windowBuilder = null,
        CancellationToken cancellationToken = default,
        string? inProcessScheme = null,
        Action<WebApplication>? configureApplication = null,
        bool mapStaticAssets = true
    ) {
        (Thread thread, Task<(IInfiniFrameWindow Window, WebApplication WebApplication)> ready) =
            Start(appBuilder, windowBuilder, inProcessScheme, configureApplication, mapStaticAssets);
        (IInfiniFrameWindow window, WebApplication webApplication) =
            ready.WaitAsync(cancellationToken).GetAwaiter().GetResult();
        return new InfiniFrameTestServer(thread) {
            Window = window,
            WebApplication = webApplication
        };
    }

    /// <summary>
    ///     Creates the test server without blocking the caller while the native window is created.
    ///     This is required when the caller must keep pumping the macOS main queue.
    /// </summary>
    [MustDisposeResource]
    public static async Task<InfiniFrameTestServer> CreateAsync(
        Action<IWebHostBuilder>? appBuilder = null,
        Action<IInfiniFrameWindowBuilder>? windowBuilder = null,
        CancellationToken cancellationToken = default,
        string? inProcessScheme = null,
        Action<WebApplication>? configureApplication = null,
        bool mapStaticAssets = true
    ) {
        (Thread thread, Task<(IInfiniFrameWindow Window, WebApplication WebApplication)> ready) =
            Start(appBuilder, windowBuilder, inProcessScheme, configureApplication, mapStaticAssets);
        (IInfiniFrameWindow window, WebApplication webApplication) = await ready.WaitAsync(cancellationToken);
        return new InfiniFrameTestServer(thread) {
            Window = window,
            WebApplication = webApplication
        };
    }

    private static (
        Thread Thread,
        Task<(IInfiniFrameWindow Window, WebApplication WebApplication)> Ready
    ) Start(
        Action<IWebHostBuilder>? appBuilder,
        Action<IInfiniFrameWindowBuilder>? windowBuilder,
        string? inProcessScheme,
        Action<WebApplication>? configureApplication,
        bool mapStaticAssets
    ) {
        var ready = new TaskCompletionSource<(IInfiniFrameWindow Window, WebApplication WebApplication)>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var thread = new Thread(() => {
            try {
                InfiniFrameApplicationBuilder builder = InfiniFrameApplication.CreateBuilder();
                builder.WithWindow(windowBuilder ?? (static _ => { }));
                var webApplicationReady = new TaskCompletionSource<WebApplication>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );

                builder.UseWebServer(web => {
                    if (inProcessScheme is not null)
                        web.UseInProcessServer(inProcessScheme);
                    appBuilder?.Invoke(web.WebHost);
                    web.ConfigureWebApplication(webApp => {
                        webApp.UseDefaultFiles();
                        webApp.UseStaticFiles();
                        #if !NET8_0
                        if (mapStaticAssets)
                            webApp.MapStaticAssets();
                        #endif
                        configureApplication?.Invoke(webApp);
                        webApplicationReady.TrySetResult(webApp);
                    });
                });

                InfiniFrameApplication application = builder.Build();
                application.WindowCreated += infiniFrameWindow => {
                    if (webApplicationReady.Task.IsCompletedSuccessfully)
                        ready.TrySetResult((infiniFrameWindow, webApplicationReady.Task.Result));
                };
                application.Run();
            }
            catch (Exception ex) when (ExceptionsUtility.IsNonFatalException(ex)) {
                if (!ready.TrySetException(ex))
                    Console.WriteLine($"[InfiniFrameServerTestUtility] Server thread failed after startup: {ex}");
            }
        }) {
            IsBackground = true
        };

        if (OperatingSystem.IsWindows())
            thread.SetApartmentState(ApartmentState.STA);

        thread.Start();
        return (thread, ready.Task);
    }
}

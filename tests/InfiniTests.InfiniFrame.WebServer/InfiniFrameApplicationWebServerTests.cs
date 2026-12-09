// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using InfiniFrame;
using InfiniFrame.Application;
using InfiniFrame.WebServer;
using InfiniTests.Native;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace InfiniTests.InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[NotInParallelInfiniTests]
public sealed class InfiniFrameApplicationWebServerTests {
    private static readonly HttpClient TestClient = new();

    [Test]
    [NotInParallelInfiniTests]
    public async Task WithWebServer_ReturnsApplicationAndDefersWindowBuild(CancellationToken ct = default) {
        // Arrange & Act
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(window => window.SetStartPageContent("<html><body>Web</body></html>"))
            .UseWebServer(builder => builder.WebHost.UseUrls("http://127.0.0.1:0"))
            .Build();

        // Assert
        await Assert.That(application.Windows).IsEmpty();
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task WithWebServer_RequiresExplicitIdsForMultipleWindows(CancellationToken ct = default) {
        // Arrange & Act
        // Assert
        await Assert.That(() => InfiniFrameApplication.CreateBuilder()
                .WithWindow("main", static _ => { })
                .WithWindow("settings", static _ => { })
                .UseWebServer(static _ => { })
                .Build())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("explicit window IDs");
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task WithWebServer_RejectsMissingAndDuplicateIds(CancellationToken ct = default) {
        // Arrange & Act
        // Assert
        await Assert.That(() => InfiniFrameApplication.CreateBuilder()
                .WithWindow("main", static _ => { })
                .UseWebServer(static _ => { }, "missing")
                .Build())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("missing");

        await Assert.That(() => InfiniFrameApplication.CreateBuilder()
                .WithWindow("main", static _ => { })
                .UseWebServer(static _ => { }, "main", "main")
                .Build())
            .Throws<ArgumentException>()
            .WithMessageContaining("duplicates");
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task WithWebServer_AcceptsSingleNamedWindow(CancellationToken ct = default) {
        // Arrange & Act
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow("server", static _ => { })
            .UseWebServer("server", static _ => { })
            .Build();

        // Assert
        await Assert.That(application.Windows).IsEmpty();
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task WithWebServer_AcceptsMultipleNamedWindows(CancellationToken ct = default) {
        // Arrange & Act
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow("first", static _ => { })
            .WithWindow("second", static _ => { })
            .UseWebServer(["first", "second"], static _ => { })
            .Build();

        // Assert
        await Assert.That(application.Windows).IsEmpty();
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task WithWebServer_BuildApplication_CanBeDisposedWithoutRunning(CancellationToken ct = default) {
        // Arrange & Act
        InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseWebServer(static _ => { })
            .Build();

        await application.DisposeAsync();

        // Assert
        await Assert.That(application.Windows).IsEmpty();
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task WithWebServer_ConfigureWebApplication_AcceptsCallback(CancellationToken ct = default) {
        // Arrange & Act
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseWebServer(configure => {
                configure.ConfigureWebApplication(static _ => { });
            })
            .Build();

        // Assert
        await Assert.That(application.Windows).IsEmpty();
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    public async Task WithWebServer_StartupAndShutdown_CompletesCleanly(CancellationToken ct = default) {
        // Arrange & Act
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() || Environment.Version.Major < 8) return;

        int port = PortUtils.GetOpenPortValue();
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow("server", static _ => { })
            .UseWebServer("server", server => server.WebHost.UseUrls($"http://127.0.0.1:{port}"))
            .Build();

        Task runTask = application.RunAsync(ct);
        try {
            for (int attempt = 0; attempt < 100; attempt++) {
                if (runTask.IsFaulted) await runTask;

                IInfiniFrameWindow? window = application.TryGetWindow("server");
                Uri? currentUri = window?.Features.PageNavigation.GetCurrentUri();
                if (window is not null && currentUri?.Port == port) {
                    // The URL is published before WebKit has finished its initial startup.
                    // Wait for the ready milestone before shutting down to avoid closing
                    // while native initialization/teardown callbacks are still in flight.
                    await window.Features.Lifecycle.WaitForReadyAsync(ct);
                    break;
                }

                await Task.Delay(100, ct);
            }

            // Assert
            await Assert.That(application.TryGetWindow("server")?.Features.Lifecycle.State)
                .IsEqualTo(InfiniFrameWindowLifecycleState.Ready);
            application.Shutdown();
            await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct);
        }
        finally {
            application.Shutdown();
            try { await runTask.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None); }
            catch (OperationCanceledException) { }
        }
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    public async Task WithWebServer_RunAsyncCancellationIsForwardedToIntegrationStartup(CancellationToken ct = default) {
        // Arrange
        var startup = new CancellationObservingHostedService();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow("server", static _ => { })
            .UseWebServer("server", server => {
                server.WebHost.UseUrls("http://127.0.0.1:0");
                server.WebHost.ConfigureServices(services =>
                    services.AddSingleton<IHostedService>(_ => startup));
            })
            .Build();

        // Act
        Task runTask = application.RunAsync(cts.Token);
        await startup.Started.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
        cts.Cancel();

        // Assert
        await Assert.That(async () => await runTask.WaitAsync(TimeSpan.FromSeconds(15), ct))
            .Throws<OperationCanceledException>();
        await startup.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
        await Assert.That(application.Windows).IsEmpty();
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    public async Task WithWebServer_ShutdownDuringStartupSkipsWindowConstruction(CancellationToken ct = default) {
        // Arrange
        var startup = new GatedHostedService();
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow("server", static _ => { })
            .UseWebServer("server", server => {
                server.WebHost.UseUrls("http://127.0.0.1:0");
                server.WebHost.ConfigureServices(services =>
                    services.AddSingleton<IHostedService>(_ => startup));
            })
            .Build();

        // Act
        Task runTask = application.RunAsync(ct);
        try {
            await startup.Started.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            application.Shutdown();
            startup.Release.TrySetResult();
            await runTask.WaitAsync(TimeSpan.FromSeconds(15), ct);

            // Assert
            await Assert.That(application.IsShutdownRequested).IsTrue();
            await Assert.That(application.Windows).IsEmpty();
            await Assert.That(application.TryGetWindow("server")).IsNull();
        }
        finally {
            application.Shutdown();
            startup.Release.TrySetResult();
            await runTask.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None);
        }
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    [SuppressMessage("ReSharper", "AccessToDisposedClosure")]
    public async Task WithWebServer_StartupFailureIsPropagatedAndServerIsDisposed(CancellationToken ct = default) {
        // Arrange
        var startup = new FailingHostedService();
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow("server", static _ => { })
            .UseWebServer("server", server => {
                server.WebHost.UseUrls("http://127.0.0.1:0");
                server.WebHost.ConfigureServices(services =>
                    services.AddSingleton<IHostedService>(_ => startup));
            })
            .Build();

        // Act & Assert
        await Assert.That(async () => await application.RunAsync(ct))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Intentional server startup failure");

        // Assert
        await startup.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
        await Assert.That(application.Windows).IsEmpty();
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    [OnlyRunOnMacOs]
    public async Task WithWebServer_MacOsRunAsync_PresentsWindowAndServesContent(CancellationToken ct = default) {
        // Arrange & Act
        int port = PortUtils.GetOpenPortValue();
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow("server", static builder => builder.SetTitle("InfiniFrame macOS WebServer regression"))
            .UseWebServer("server", server => {
                server.WebHost.UseUrls($"http://127.0.0.1:{port}");
                server.ConfigureWebApplication(static webApplication =>
                    webApplication.MapGet("/", static () => Results.Content(
                        "<html><body>InfiniFrame loaded</body></html>",
                        "text/html"
                    )));
            })
            .Build();

        Task runTask = application.RunAsync(ct);
        try {
            string? responseBody = null;

            for (int attempt = 0; attempt < 300; attempt++) {
                if (runTask.IsFaulted) await runTask;

                try {
                    using HttpResponseMessage response = await TestClient.GetAsync(
                        $"http://127.0.0.1:{port}/",
                        ct
                    );
                    if (response.IsSuccessStatusCode)
                        responseBody = await response.Content.ReadAsStringAsync(ct);
                }
                catch (HttpRequestException) {
                    // Kestrel may not be listening during the first few startup turns.
                }

                if (responseBody?.Contains("InfiniFrame loaded", StringComparison.Ordinal) == true
                    && application.TryGetWindow("server") is not null
                    && MacOsNative.IsApplicationRegisteredWithAppKit()
                    && MacOsNative.GetVisibleApplicationWindowCount() > 0)
                    break;

                await Task.Delay(100, ct);
            }

            // Assert
            await Assert.That(responseBody).Contains("InfiniFrame loaded");
            await Assert.That(application.TryGetWindow("server")).IsNotNull();
            await Assert.That(application.GetWindow("server").Features.PageNavigation.GetCurrentUri()?.Port)
                .IsEqualTo(port);
            await Assert.That(MacOsNative.IsApplicationRegisteredWithAppKit()).IsTrue();
            await Assert.That(MacOsNative.GetVisibleApplicationWindowCount()).IsGreaterThan(0);
        }
        finally {
            application.Shutdown();
            try { await runTask.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None); }
            catch (OperationCanceledException) { }
        }
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    [OnlyRunOnMacOs]
    [SuppressMessage("ReSharper", "AccessToDisposedClosure")]
    public async Task WithWebServer_MacOsRun_PresentsWindowAndServesContent(CancellationToken ct = default) {
        // Arrange & Act
        int port = PortUtils.GetOpenPortValue();
        using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow("server", static builder => builder.SetTitle("InfiniFrame macOS WebServer synchronous regression"))
            .UseWebServer("server", server => {
                server.WebHost.UseUrls($"http://127.0.0.1:{port}");
                server.ConfigureWebApplication(static webApplication =>
                    webApplication.MapGet("/", static () => Results.Content(
                        "<html><body>InfiniFrame loaded</body></html>",
                        "text/html"
                    )));
            })
            .Build();

        var observed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(async () => {
            try {
                for (int attempt = 0; attempt < 300; attempt++) {
                    try {
                        using HttpResponseMessage response = await TestClient.GetAsync(
                            $"http://127.0.0.1:{port}/",
                            ct
                        );
                        string body = await response.Content.ReadAsStringAsync(ct);
                        if (response.IsSuccessStatusCode
                            && body.Contains("InfiniFrame loaded", StringComparison.Ordinal)
                            && application.TryGetWindow("server") is not null
                            && MacOsNative.IsApplicationRegisteredWithAppKit()
                            && MacOsNative.GetVisibleApplicationWindowCount() > 0) {
                            observed.TrySetResult(true);
                            application.Shutdown();
                            return;
                        }
                    }
                    catch (HttpRequestException) {
                        // Kestrel may not be listening during the first startup turns.
                    }

                    await Task.Delay(100, ct);
                }

                observed.TrySetResult(false);
                application.Shutdown();
            }
            catch (Exception exception) {
                observed.TrySetException(exception);
                application.Shutdown();
            }
        }, ct);

        application.Run();

        await observed.Task;
        // Assert
        await Assert.That(observed.Task.Result).IsTrue();
    }

    private sealed class CancellationObservingHostedService : IHostedService {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CancellationObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task StartAsync(CancellationToken cancellationToken) {
            Started.TrySetResult();
            try {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException) {
                CancellationObserved.TrySetResult();
                throw;
            }
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class GatedHostedService : IHostedService {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task StartAsync(CancellationToken cancellationToken) {
            Started.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FailingHostedService : IHostedService, IDisposable {
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task StartAsync(CancellationToken cancellationToken)
            => Task.FromException(new InvalidOperationException("Intentional server startup failure."));

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose() => Disposed.TrySetResult();
    }
}

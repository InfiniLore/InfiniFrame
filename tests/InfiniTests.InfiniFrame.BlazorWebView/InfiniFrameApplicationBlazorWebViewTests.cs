// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.Application;
using InfiniFrame.Blazor;
using InfiniFrame.BlazorWebView;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using InfiniTests.InfiniFrame.BlazorWebView.RootComponents.TestComponents;

namespace InfiniTests.InfiniFrame.BlazorWebView;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------

[NotInParallelInfiniTests]
public sealed class InfiniFrameApplicationBlazorWebViewTests {
    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_RejectsMultipleTargetWindows() {
        // Arrange & Act
        // Assert
        await Assert.That(() => InfiniFrameApplication.CreateBuilder()
                .UseBlazorWebView(static _ => { }, "main", "settings"))
            .Throws<NotSupportedException>()
            .WithMessageContaining("only one window");
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_RejectsSecondRegistration_WithNoWindows() {
        // Arrange & Act
        // Assert
        await Assert.That(() => InfiniFrameApplication.CreateBuilder()
                .UseBlazorWebView(static _ => { })
                .UseBlazorWebView(static _ => { }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already been registered");
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_RejectsSecondRegistration_WithSameWindowId() {
        // Arrange & Act
        // Assert
        await Assert.That(() => InfiniFrameApplication.CreateBuilder()
                .WithWindow("main", static _ => { })
                .UseBlazorWebView("main", static _ => { })
                .UseBlazorWebView("main", static _ => { }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already been registered");
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_RejectsSecondRegistration_WithDifferentWindowIds() {
        // Arrange & Act
        // Assert
        await Assert.That(() => InfiniFrameApplication.CreateBuilder()
                .WithWindow("a", static _ => { })
                .WithWindow("b", static _ => { })
                .UseBlazorWebView("a", static _ => { })
                .UseBlazorWebView("b", static _ => { }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already been registered");
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_RejectsSecondRegistration_ViaWithBlazorWebView() {
        // Arrange & Act
        // Assert
        await Assert.That(() => InfiniFrameApplication.CreateBuilder()
                .UseBlazorWebView(static _ => { })
                .WithBlazorWebView(static _ => { }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already been registered");
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_PreservesRootComponentsOnSingleRegistration() {
        // Arrange & Act
        InfiniFrameApplicationBuilder builder = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { });

        IInfiniFrameRootComponentList? capturedRootComponents = null;
        builder.UseBlazorWebView(config => {
            config.RootComponents.Add<StubComponent>("stub");
            capturedRootComponents = config.RootComponents;
        });

        await using InfiniFrameApplication application = builder.Build();

        var resolved = application.RootServiceProvider.GetRequiredService<IInfiniFrameRootComponentList>();
        // Assert
        await Assert.That(resolved).IsSameReferenceAs(capturedRootComponents!);
        await Assert.That(resolved).Count().IsEqualTo(1);
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_SingleRegistration_TargetsCorrectWindow() {
        // Arrange & Act
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() || Environment.Version.Major < 8) return;

        bool windowResolved = false;
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow("blazor", builder => builder.SetTitle("Blazor Window"))
            .WithWindow("plain", builder => builder.SetStartPageContent("<html><body>Plain</body></html>"))
            .UseBlazorWebView("blazor", static _ => { })
            .Build();

        application.WindowCreated += window => {
            if (window.Features.Decorations.Title == "Blazor Window")
                windowResolved = true;
        };

        Task runTask = application.RunAsync(CancellationToken.None);
        try {
            for (int attempt = 0; attempt < 100 && !windowResolved; attempt++) {
                if (runTask.IsFaulted) await runTask;
                await Task.Delay(100, CancellationToken.None);
            }

            // Assert
            await Assert.That(windowResolved).IsTrue();
        }
        finally {
            application.Shutdown();
            await runTask.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        }
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_SingleRegistration_RegistersHandlers() {
        // Arrange & Act
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseBlazorWebView(static _ => { })
            .Build();

        // Assert
        await Assert.That(application.RootServiceProvider.GetRequiredService<IInfiniFrameWebViewManager>()).IsNotNull();
        await Assert.That(application.RootServiceProvider.GetRequiredService<InfiniFrameHttpHandler>()).IsNotNull();
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_SingleRegistration_ConfiguresStartupUrl() {
        // Arrange & Act
        Uri customBaseUri = new("app://my-app/");
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseBlazorWebView(config => config.Configure(opts => {
                opts.AppBaseUri = customBaseUri;
                opts.HostPage = "custom.html";
            }))
            .Build();

        var options =
            application.RootServiceProvider.GetRequiredService<IOptions<InfiniFrameBlazorAppConfiguration>>();
        // Assert
        await Assert.That(options.Value.AppBaseUri).IsEqualTo(customBaseUri);
        await Assert.That(options.Value.HostPage).IsEqualTo("custom.html");
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_SingleRegistration_SupportsDisposal() {
        // Arrange & Act
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseBlazorWebView(static _ => { })
            .Build();

        var manager = application.RootServiceProvider.GetRequiredService<IInfiniFrameWebViewManager>();
        // Assert
        await Assert.That(manager).IsNotNull();
        await Assert.That(application.Windows).IsEmpty();
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_UsesConfiguredAppBaseUriForHttpClient() {
        // Arrange & Act
        Uri customBaseUri = new("app://custom-host/");
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseBlazorWebView(configuration => configuration.Configure(options => options.AppBaseUri = customBaseUri))
            .Build();

        var client = application.RootServiceProvider.GetRequiredService<HttpClient>();

        // Assert
        await Assert.That(client.BaseAddress).IsEqualTo(customBaseUri);
        await Assert.That(application.RootServiceProvider.GetRequiredService<IOptions<InfiniFrameBlazorAppConfiguration>>().Value.AppBaseUri)
            .IsEqualTo(customBaseUri);
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task WithBlazorWebView_ReturnsApplicationAndDefersWindowBuild(CancellationToken ct = default) {
        // Arrange & Act
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(window => window.SetStartPageContent("<html><body>Blazor</body></html>"))
            .UseBlazorWebView(static _ => { })
            .Build();

        // Assert
        await Assert.That(application.Windows).IsEmpty();
        await Assert.That(application.RootServiceProvider.GetService<IInfiniFrameWindowBuilder>()).IsNull();
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    public async Task UseBlazorWebView_CombinesSingleUnnamedWindowConfiguration(CancellationToken ct = default) {
        // Arrange & Act
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() || Environment.Version.Major < 10) return;

        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(window => window.SetTitle("Combined Blazor window"))
            .UseBlazorWebView(static _ => { })
            .Build();

        Task runTask = application.RunAsync(ct);
        try {
            for (int attempt = 0; attempt < 100 && application.Windows.Count == 0; attempt++) {
                if (runTask.IsFaulted) await runTask;
                await Task.Delay(100, ct);
            }

            // Assert
            await Assert.That(application.Windows).Count().IsEqualTo(1);
            await Assert.That(application.Windows[0].Features.Decorations.Title).IsEqualTo("Combined Blazor window");
        }
        finally {
            application.Shutdown();
            foreach (IInfiniFrameWindow window in application.Windows) window.Close();
            await runTask.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        }
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_BuildApplication_RegistersAllExpectedServices() {
        // Arrange & Act
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseBlazorWebView(static _ => { })
            .Build();

        // Assert
        await Assert.That(application.RootServiceProvider.GetRequiredService<IInfiniFrameWebViewManager>()).IsNotNull();
        await Assert.That(application.RootServiceProvider.GetRequiredService<InfiniFrameHttpHandler>()).IsNotNull();
        await Assert.That(application.RootServiceProvider.GetRequiredService<HttpClient>()).IsNotNull();
        await Assert.That(application.RootServiceProvider.GetRequiredService<IInfiniFrameRootComponentList>()).IsNotNull();
        await Assert.That(application.RootServiceProvider.GetRequiredService<IInfiniFrameJsComponentConfiguration>()).IsNotNull();

        await using AsyncServiceScope scope = application.RootServiceProvider.CreateAsyncScope();
        IInfiniFrameJs interop = scope.ServiceProvider.GetRequiredService<IInfiniFrameJs>();
        await Assert.That(interop).IsTypeOf<InfiniFrameJs>();
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_BuildApplication_SetsDefaultAppBaseUri() {
        // Arrange & Act
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseBlazorWebView(static _ => { })
            .Build();

        var options =
            application.RootServiceProvider.GetRequiredService<IOptions<InfiniFrameBlazorAppConfiguration>>();
        await Assert.That(options.Value.AppBaseUri).IsEqualTo(new Uri("app://localhost/"));
        await Assert.That(options.Value.HostPage).IsEqualTo("index.html");
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_BuildApplication_RegistersRootComponentsFromConfiguration() {
        // Arrange & Act
        InfiniFrameApplicationBuilder builder = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { });

        builder.UseBlazorWebView(config => {
            config.RootComponents.Add<StubComponent>("app");
            config.RootComponents.Add<StubComponent>("secondary");
        });

        await using InfiniFrameApplication application = builder.Build();

        var resolved = application.RootServiceProvider.GetRequiredService<IInfiniFrameRootComponentList>();
        // Assert
        await Assert.That(resolved).Count().IsEqualTo(2);
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_BuildApplication_RegistersJsComponentConfiguration() {
        // Arrange & Act
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseBlazorWebView(static _ => { })
            .Build();

        var jsConfig =
            application.RootServiceProvider.GetRequiredService<IInfiniFrameJsComponentConfiguration>();
        // Assert
        await Assert.That(jsConfig).IsNotNull();
        await Assert.That(jsConfig.JSComponents).IsNotNull();
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_BuildApplication_HttpClientUsesConfiguredBaseUri() {
        // Arrange & Act
        Uri customUri = new("app://custom-scheme/");
        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseBlazorWebView(config => config.Configure(opts => opts.AppBaseUri = customUri))
            .Build();

        var client = application.RootServiceProvider.GetRequiredService<HttpClient>();
        // Assert
        await Assert.That(client.BaseAddress).IsEqualTo(customUri);
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task UseBlazorWebView_BuildApplication_CanBeDisposedWithoutRunning(CancellationToken ct = default) {
        // Arrange & Act
        InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseBlazorWebView(static _ => { })
            .Build();

        await application.DisposeAsync();

        // Assert
        await Assert.That(application.Windows).IsEmpty();
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    public async Task UseBlazorWebView_StartupAndShutdown_CompletesCleanly(CancellationToken ct = default) {
        // Arrange & Act
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() || Environment.Version.Major < 8) return;

        await using InfiniFrameApplication application = InfiniFrameApplication.CreateBuilder()
            .WithWindow(static _ => { })
            .UseBlazorWebView(static _ => { })
            .Build();

        Task runTask = application.RunAsync(ct);
        try {
            for (int attempt = 0; attempt < 100 && application.Windows.Count == 0; attempt++) {
                if (runTask.IsFaulted) await runTask;
                await Task.Delay(100, ct);
            }

            // Assert
            await Assert.That(application.Windows).Count().IsEqualTo(1);
            application.Shutdown();
            await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct);
        }
        finally {
            application.Shutdown();
            try { await runTask.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None); }
            catch (OperationCanceledException) { }
        }
    }
}

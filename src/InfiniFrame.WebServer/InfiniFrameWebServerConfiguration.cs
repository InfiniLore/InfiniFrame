// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using Microsoft.AspNetCore.TestHost;

namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public sealed class InfiniFrameWebServerConfiguration {
    private readonly WebApplicationBuilder _webApplicationBuilder;
    private string? _inProcessScheme;

    internal InfiniFrameWebServerConfiguration(WebApplicationBuilder webApp, IServiceCollection services) {
        _webApplicationBuilder = webApp;
        RootServices = services;
    }

    public IWebHostBuilder WebHost => _webApplicationBuilder.WebHost;
    internal IServiceCollection RootServices { get; }
    internal string? InProcessScheme => _inProcessScheme;

    private readonly List<Action<WebApplication>> _applicationConfiguration = [];

    public InfiniFrameWebServerConfiguration ConfigureWebApplication(Action<WebApplication> configure) {
        ArgumentNullException.ThrowIfNull(configure);
        _applicationConfiguration.Add(configure);
        return this;
    }

    /// <summary>
    ///     Hosts the ASP.NET Core pipeline in-process and serves it through the specified custom URI scheme,
    ///     without binding a loopback TCP port.
    /// </summary>
    /// <param name="scheme">The custom URI scheme used by the window. Defaults to <c>app</c>.</param>
    /// <returns>This configuration for chaining.</returns>
    /// <remarks>
    ///     Custom-scheme callbacks are synchronous and buffered. Long-running middleware can therefore block
    ///     the native request callback; use this mode for bounded in-process request/response work.
    /// </remarks>
    public InfiniFrameWebServerConfiguration UseInProcessServer(string scheme = "app") {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        string normalizedScheme = scheme.ToLowerInvariant();
        if (!IsValidCustomScheme(normalizedScheme))
            throw new ArgumentException("The in-process server scheme is not a valid custom URI scheme.", nameof(scheme));

        if (_inProcessScheme is not null) {
            return string.Equals(_inProcessScheme, normalizedScheme, StringComparison.Ordinal)
                ? this
                : throw new InvalidOperationException("The in-process server scheme has already been configured.");
        }

        _webApplicationBuilder.WebHost.UseTestServer();
        _inProcessScheme = normalizedScheme;
        return this;
    }

    internal void Apply(WebApplication application) {
        foreach (Action<WebApplication> configure in _applicationConfiguration) {
            configure(application);
        }
    }

    internal void AddRootServices() {
        foreach (ServiceDescriptor descriptor in RootServices) {
            _webApplicationBuilder.Services.Add(descriptor);
        }
    }

    internal WebApplication Build() => _webApplicationBuilder.Build();

    private static bool IsValidCustomScheme(string scheme) {
        if (scheme.Length == 0
            || !char.IsAsciiLetter(scheme[0])
            || string.Equals(scheme, "http", StringComparison.Ordinal)
            || string.Equals(scheme, "https", StringComparison.Ordinal)
            || string.Equals(scheme, "file", StringComparison.Ordinal))
            return false;

        return scheme.All(static character =>
            char.IsAsciiLetterOrDigit(character) || character is '+' or '-' or '.');
    }

    internal WebApplication BuildApplication() {
        AddRootServices();
        _webApplicationBuilder.WebHost.UseStaticWebAssets();
        WebApplication application = _webApplicationBuilder.Build();
        try {
            application.UseDefaultFiles();
            application.UseStaticFiles();
            Apply(application);
            return application;
        }
        catch {
            application.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }
}

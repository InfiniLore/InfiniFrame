// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using Microsoft.AspNetCore.TestHost;

namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public sealed class InfiniFrameWebServerConfiguration {
    private static readonly TimeSpan DefaultInProcessRequestTimeout = TimeSpan.FromSeconds(30);
    private readonly WebApplicationBuilder _webApplicationBuilder;
    private string? _inProcessScheme;
    private TimeSpan _inProcessRequestTimeout = DefaultInProcessRequestTimeout;

    internal InfiniFrameWebServerConfiguration(WebApplicationBuilder webApp, IServiceCollection services) {
        _webApplicationBuilder = webApp;
        RootServices = services;
    }

    public IWebHostBuilder WebHost => _webApplicationBuilder.WebHost;
    internal IServiceCollection RootServices { get; }
    internal string? InProcessScheme => _inProcessScheme;
    internal TimeSpan InProcessRequestTimeout => _inProcessRequestTimeout;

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
    /// <param name="requestTimeout">
    ///     Maximum time for one in-process request. Defaults to 30 seconds; configure a longer timeout for
    ///     intentionally long-running endpoints such as long polling.
    /// </param>
    /// <returns>This configuration for chaining.</returns>
    /// <remarks>
    ///     The native custom-scheme callback waits synchronously for response headers. Request and response
    ///     bodies stream through bounded pipes with backpressure; long-running middleware can still block the
    ///     native request callback. Requests are canceled after the configured timeout or when the web
    ///     application shuts down.
    /// </remarks>
    public InfiniFrameWebServerConfiguration UseInProcessServer(
        string scheme = "app",
        TimeSpan? requestTimeout = null
    ) {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        string normalizedScheme = scheme.ToLowerInvariant();
        if (!IsValidCustomScheme(normalizedScheme))
            throw new ArgumentException("The in-process server scheme is not a valid custom URI scheme.", nameof(scheme));
        TimeSpan normalizedRequestTimeout = requestTimeout ?? DefaultInProcessRequestTimeout;
        if (normalizedRequestTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(requestTimeout), "Request timeout must be greater than zero.");

        if (_inProcessScheme is not null) {
            return string.Equals(_inProcessScheme, normalizedScheme, StringComparison.Ordinal)
                    && _inProcessRequestTimeout == normalizedRequestTimeout
                ? this
                : throw new InvalidOperationException("In-process server settings have already been configured.");
        }

        _webApplicationBuilder.WebHost.UseTestServer();
        _inProcessScheme = normalizedScheme;
        _inProcessRequestTimeout = normalizedRequestTimeout;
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

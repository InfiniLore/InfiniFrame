// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame.Application;
using InfiniFrame.Security;
using InfiniFrame.Window.Features.WebMessaging.Handlers;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Primitives;

namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public static class InfiniFrameApplicationWebServerExtensions {
    extension(InfiniFrameApplicationBuilder builder) {
        public InfiniFrameApplicationBuilder UseWebServer(
            Action<InfiniFrameWebServerConfiguration> configure
        ) => builder.UseWebServer(configure, []);
        public InfiniFrameApplicationBuilder UseWebServer(
            string windowId,
            Action<InfiniFrameWebServerConfiguration> configure
        ) => builder.UseWebServer(configure, windowId);
        public InfiniFrameApplicationBuilder UseWebServer(
            IEnumerable<string> windowIds,
            Action<InfiniFrameWebServerConfiguration> configure
        ) {
            ArgumentNullException.ThrowIfNull(windowIds);
            return builder.UseWebServer(configure, windowIds.ToArray());
        }
        public InfiniFrameApplicationBuilder UseWebServer(
            Action<InfiniFrameWebServerConfiguration> configure,
            params string[] windowIds
        ) {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);

            var configuration = new InfiniFrameWebServerConfiguration(
                WebApplication.CreateBuilder(builder.Args),
                builder.Services
            );
            configure(configuration);

            builder.AddIntegration(application => {
                application.ValidateWindowIntegrationTargets(windowIds, "WebServer");
                WebApplication? webApplication = null;
                int serverCleanupStarted = 0;

                async Task StopServerAsync() {
                    if (Interlocked.Exchange(ref serverCleanupStarted, 1) != 0) return;
                    if (webApplication is null) return;

                    try {
                        await webApplication.StopAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    finally {
                        await webApplication.DisposeAsync().ConfigureAwait(false);
                    }
                }

                application.RegisterStartupAction(async ct => {
                    try {
                        WebApplication server = configuration.BuildApplication();
                        webApplication = server;
                        await server.StartAsync(ct).ConfigureAwait(false);
                        if (configuration.InProcessScheme is { } scheme) {
                            Uri origin = new($"{scheme}://localhost/");
                            TestServer testServer = server.GetTestServer();
                            CancellationToken serverStopping = server.Services
                                .GetRequiredService<IHostApplicationLifetime>()
                                .ApplicationStopping;
                            CustomSchemeOptions options = GetInProcessSchemeOptions(scheme);
                            application.ApplyWindowIntegration(windowIds, "WebServer", configure: windowBuilder => {
                                windowBuilder.SetStartPageUrl(origin.ToString());
                                windowBuilder.RegisterCustomSchemeHandler(
                                    scheme,
                                    options,
                                    (_, request) => DispatchInProcessRequest(
                                        testServer,
                                        request,
                                        configuration.InProcessRequestTimeout,
                                        serverStopping
                                    )
                                );
                                windowBuilder.RegisterGetWebMessageHandler();
                                InfiniFrameUriSecurityPolicyRegistry.ConfigureForBuilder(
                                    windowBuilder,
                                    configure: policyBuilder => policyBuilder.AddTrustedOrigin(origin)
                                );
                            });
                        }
                        else {
                            Uri address = ResolveStartedAddress(server);
                            application.ApplyWindowIntegration(windowIds, "WebServer", configure: windowBuilder => {
                                windowBuilder.SetStartPageUrl(address.ToString());
                                windowBuilder.RegisterGetWebMessageHandler();
                                InfiniFrameUriSecurityPolicyRegistry.ConfigureForBuilder(
                                    windowBuilder,
                                    configure: policyBuilder => policyBuilder.AddTrustedOrigin(address)
                                );
                            });
                        }
                    }
                    catch {
                        await StopServerAsync().ConfigureAwait(false);
                        throw;
                    }
                });

                application.RegisterShutdownAction(StopServerAsync);
            });
            return builder;
        }
    }

    private static CustomSchemeOptions GetInProcessSchemeOptions(string scheme)
        => string.Equals(scheme, "app", StringComparison.Ordinal)
            ? CustomSchemeOptions.ApplicationDefaults with { EnableManagedCookieJar = true }
            : new CustomSchemeOptions {
                HasAuthorityComponent = true,
                TreatAsSecure = true,
                EnableCors = true,
                EnableManagedCookieJar = true,
                AllowedOrigins = Array.AsReadOnly(new[] { $"{scheme}://localhost" })
            };

    internal static CustomSchemeResponse DispatchInProcessRequest(
        TestServer testServer,
        CustomSchemeRequest request,
        TimeSpan? requestTimeout = null,
        CancellationToken serverStopping = default
    ) {
        if (!Uri.TryCreate(request.Uri, UriKind.Absolute, out Uri? uri))
            throw new InvalidDataException("The custom-scheme request URI is invalid.");

        MemoryStream? requestBody = null;
        if (request.Body is not null) {
            requestBody = new MemoryStream();
            request.Body.CopyTo(requestBody);
            requestBody.Position = 0;
        }

        var responseBody = new MemoryStream();
        try {
            using var timeoutSource = new CancellationTokenSource(
                requestTimeout ?? TimeSpan.FromSeconds(30)
            );
            using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                serverStopping,
                timeoutSource.Token
            );
            HttpContext context = Task.Run(
                () => testServer.SendAsync(
                    httpContext => {
                        httpContext.Request.Method = request.Method;
                        httpContext.Request.Scheme = uri.Scheme;
                        httpContext.Request.Host = new HostString(uri.Authority);
                        httpContext.Request.Path = PathString.FromUriComponent(uri.AbsolutePath);
                        httpContext.Request.QueryString = QueryString.FromUriComponent(uri.Query);
                        foreach ((string name, string[] values) in request.Headers)
                            httpContext.Request.Headers[name] = new StringValues(values);
                        if (requestBody is not null) {
                            httpContext.Request.Body = requestBody;
                            if (!httpContext.Request.Headers.ContainsKey("Content-Length"))
                                httpContext.Request.ContentLength = requestBody.Length;
                        }

                        httpContext.Response.Body = responseBody;
                    },
                    requestCancellation.Token
                ),
                requestCancellation.Token
            ).GetAwaiter().GetResult();

            responseBody.Position = 0;
            Dictionary<string, string[]> headers = context.Response.Headers
                .Where(static header => !IsHopByHopHeader(header.Key))
                .ToDictionary(
                    static header => header.Key,
                    static header => header.Value.Select(static value => value ?? string.Empty).ToArray(),
                    StringComparer.OrdinalIgnoreCase
                );
            string? reasonPhrase = context.Features.Get<IHttpResponseFeature>()?.ReasonPhrase;
            return new CustomSchemeResponse {
                StatusCode = context.Response.StatusCode,
                ReasonPhrase = reasonPhrase,
                Headers = headers,
                Body = responseBody
            };
        }
        catch {
            responseBody.Dispose();
            throw;
        }
        finally {
            requestBody?.Dispose();
        }
    }

    private static bool IsHopByHopHeader(string name)
        => name.Equals("Connection", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Proxy-Authenticate", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
            || name.Equals("TE", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Trailer", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase);

    private static Uri ResolveStartedAddress(WebApplication application) {
        IEnumerable<string> addresses = application.Services
                .GetService<IServer>()?.Features
                .Get<IServerAddressesFeature>()?.Addresses
            ?? application.Urls;
        string? address = addresses.FirstOrDefault(candidate =>
            Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) && uri.Port != 0);
        if (address is null || !Uri.TryCreate(address, UriKind.Absolute, out Uri? result))
            throw new InvalidOperationException(
                "The ASP.NET Core web server started but its bound address could not be resolved. " +
                "Refusing to navigate a window to an unresolved port.");

        if (result.Host is not ("*" or "+" or "0.0.0.0" or "::")) return result;

        var loopback = new UriBuilder(result) { Host = "127.0.0.1" };
        return loopback.Uri;

    }
}

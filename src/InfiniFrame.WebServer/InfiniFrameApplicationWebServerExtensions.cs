// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Diagnostics;
using System.IO.Pipelines;
using InfiniFrame.Application;
using InfiniFrame.Security;
using InfiniFrame.Window.Features.WebMessaging.Handlers;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Primitives;

namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public static class InfiniFrameApplicationWebServerExtensions {
    // Must match JsHandlerNames.WindowReady, which is internal to InfiniFrame.Js.
    private const string WindowReadyMessageId = "__infiniframe:ready";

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
                InProcessWebSocketTunnel? webSocketTunnel = null;
                int serverCleanupStarted = 0;

                async Task StopServerAsync() {
                    if (Interlocked.Exchange(ref serverCleanupStarted, 1) != 0) return;
                    if (webApplication is null) return;

                    try {
                        if (webSocketTunnel is not null)
                            await webSocketTunnel.DisposeAsync().ConfigureAwait(false);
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
                        if (configuration.InProcessScheme is {} scheme) {
                            Uri origin = new($"{scheme}://localhost/");
                            TestServer testServer = server.GetTestServer();
                            CancellationToken serverStopping = server.Services
                                .GetRequiredService<IHostApplicationLifetime>()
                                .ApplicationStopping;
                            var tunnel = new InProcessWebSocketTunnel(
                                testServer,
                                scheme,
                                server.Services.GetRequiredService<ILogger<InProcessWebSocketTunnel>>(),
                                serverStopping
                            );
                            webSocketTunnel = tunnel;
                            CustomSchemeOptions options = GetInProcessSchemeOptions(scheme);
                            application.ApplyWindowIntegration(windowIds, "WebServer", configure: windowBuilder => {
                                windowBuilder.SetStartPageUrl(origin.ToString());
                                windowBuilder.RegisterCustomSchemeHandler(
                                    scheme,
                                    options,
                                    handler: (_, request) => DispatchInProcessRequest(
                                        testServer,
                                        request,
                                        configuration.InProcessRequestTimeout,
                                        serverStopping
                                    )
                                );
                                windowBuilder.RegisterRawWebMessageReceivedHandler(
                                    tunnel.HandleMessage
                                );
                                Action<IInfiniFrameWindow, string?>? existingReadyHandler =
                                    windowBuilder.EventsStore.WebMessagePostData.Snapshot
                                        .GetValueOrDefault(WindowReadyMessageId);
                                windowBuilder.RegisterWebMessagePostHandler(
                                    WindowReadyMessageId,
                                    handler: (window, payload) => {
                                        existingReadyHandler?.Invoke(window, payload);
                                        _ = Task.Run(() => tunnel.EnableWindowAsync(window));
                                    }
                                );
                                windowBuilder.RegisterWindowClosedHandler(window => tunnel.CloseWindow(window.Id));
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
            ? CustomSchemeOptions.ApplicationDefaults with {
                EnableManagedCookieJar = true,
                EnableStreamingResponses = true,
                MaximumRequestBodyBytes = null
            }
            : new CustomSchemeOptions {
                HasAuthorityComponent = true,
                TreatAsSecure = true,
                EnableCors = true,
                EnableManagedCookieJar = true,
                EnableStreamingResponses = true,
                MaximumRequestBodyBytes = null,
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

        var responsePipe = new Pipe(new PipeOptions(
            pauseWriterThreshold: 1024 * 1024,
            resumeWriterThreshold: 512 * 1024,
            minimumSegmentSize: 64 * 1024
        ));
        var responseHead = new TaskCompletionSource<InProcessResponseHead>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        // The native wait can be canceled before TestServer finishes the request and faults this source.
        ObserveFaultIfAbandoned(responseHead.Task);
        var lifetime = new InProcessResponseLifetime(
            requestTimeout ?? TimeSpan.FromSeconds(30),
            request.Body,
            serverStopping
        );
        var responseWriter = new PipeResponseWriterStream(responsePipe.Writer);
        Pipe? requestPipe = request.Body is null
            ? null
            : new Pipe(new PipeOptions(
                pauseWriterThreshold: 1024 * 1024,
                resumeWriterThreshold: 512 * 1024,
                minimumSegmentSize: 64 * 1024
            ));
        PipeInputStream? requestPipeReader = requestPipe is null
            ? null
            : new PipeInputStream(requestPipe.Reader, lifetime.RequestCancellationToken);
        long? knownRequestBodyLength = request.Body?.CanSeek == true
            ? checked(request.Body.Length - request.Body.Position)
            : null;
        
        CancellationToken lifetimeRequestCancellationToken = lifetime.RequestCancellationToken;
        Action completedCallback = lifetime.RequestCompleted;
        Task? requestCompletionTask = null;
        
        try {
            Task<HttpContext> requestTask = Task.Run(function: () => testServer.SendAsync(
                    configureContext: httpContext => {
                        httpContext.Request.Method = request.Method;
                        httpContext.Request.Scheme = uri.Scheme;
                        httpContext.Request.Host = new HostString(uri.Authority);
                        httpContext.Request.Path = PathString.FromUriComponent(uri.AbsolutePath);
                        httpContext.Request.QueryString = QueryString.FromUriComponent(uri.Query);
                        foreach ((string name, string[] values) in request.Headers) {
                            httpContext.Request.Headers[name] = new StringValues(values);
                        }

                        if (requestPipe is not null) {
                            if (!httpContext.Request.Headers.ContainsKey("Content-Length")
                                && knownRequestBodyLength.HasValue)
                                httpContext.Request.ContentLength = knownRequestBodyLength.Value;
                            httpContext.Request.Body = requestPipeReader!;
                        }
                        else
                            httpContext.Request.Body = Stream.Null;

                        responseWriter.SetResponseStarter(cancellationToken => {
                            responseHead.TrySetResult(CaptureResponseHead(httpContext));
                            return httpContext.Response.StartAsync(cancellationToken);
                        });
                        httpContext.Response.Body = responseWriter;
                        httpContext.Response.OnStarting(() => {
                            responseHead.TrySetResult(CaptureResponseHead(httpContext));
                            return Task.CompletedTask;
                        });
                    },
                    lifetimeRequestCancellationToken
                ),
                CancellationToken.None
            );
            requestCompletionTask = requestTask.ContinueWith(
                continuationAction: task => {
                    if (task.IsFaulted) {
                        Exception exception = task.Exception?.GetBaseException()
                            ?? new InvalidOperationException("The in-process HTTP request failed.");
                        responseWriter.Complete(exception);
                        responseHead.TrySetException(exception);
                    }
                    else if (task.IsCanceled) {
                        responseWriter.Complete(new OperationCanceledException(lifetimeRequestCancellationToken));
                        responseHead.TrySetCanceled(lifetimeRequestCancellationToken);
                    }
                    else {
                        responseHead.TrySetResult(CaptureResponseHead(task.Result));
                        responseWriter.Complete();
                    }

                    completedCallback();
                    requestPipeReader?.Dispose();
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );

            if (requestPipe is not null && request is { Body: { } requestBody })
                PumpRequestBody(requestBody, requestPipe.Writer, responseHead.Task, lifetimeRequestCancellationToken);
            else
                requestPipe?.Writer.Complete();

            InProcessResponseHead head = responseHead.Task
                .WaitAsync(lifetime.RequestCancellationToken)
                .GetAwaiter()
                .GetResult();
            return new CustomSchemeResponse {
                StatusCode = head.StatusCode,
                ReasonPhrase = head.ReasonPhrase,
                Headers = head.Headers,
                Body = new PipeResponseBodyStream(responsePipe.Reader, lifetime)
            };
        }
        catch {
            responseWriter.Complete();
            responsePipe.Reader.Complete();
            if (requestPipe is not null) {
                try {
                    requestPipe.Writer.Complete();
                    requestPipe.Reader.Complete();
                }
                catch (InvalidOperationException) {
                    // Intentionally ignored: the request pipe may already be completed/disposed
                    // due to cancellation or concurrent teardown, and we must preserve the
                    // original exception from the outer catch.
                }
            }

            lifetime.Dispose();
            // TestServer.StopAsync does not drain requests; let the canceled request unwind before
            // its host is disposed by the caller.
            if (requestCompletionTask is not null)
                DrainCanceledRequest(requestCompletionTask);
            throw;
        }
    }

    private static void DrainCanceledRequest(Task requestCompletionTask) {
        try {
            requestCompletionTask.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        catch (TimeoutException) {
            ObserveFaultIfAbandoned(requestCompletionTask);
        }
        catch (Exception exception) when (
            exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException)
        ) {
            // Preserve the original dispatch failure after observing request teardown.
        }
    }

    private static void ObserveFaultIfAbandoned(Task task) {
        _ = task.ContinueWith(
            static completedTask => _ = completedTask.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    private static void PumpRequestBody(
        Stream requestBody,
        PipeWriter destination,
        Task<InProcessResponseHead> responseHead,
        CancellationToken requestCancellation
    ) {
        var writer = new PipeResponseWriterStream(destination);
        var earlyResponseCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            requestCancellation
        );
        _ = responseHead.ContinueWith(
            continuationAction: static (_, state) => {
                using var cancellation = (CancellationTokenSource)state!;
                try {
                    cancellation.Cancel();
                }
                catch (ObjectDisposedException ex) {
                    Trace.TraceInformation(
                        "Cancellation token source was already disposed during request-body pump cancellation: {0}",
                        ex.Message
                    );
                }
            },
            earlyResponseCancellation,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try {
            while (!responseHead.IsCompleted && !earlyResponseCancellation.IsCancellationRequested) {
                int bytesRead = requestBody.Read(buffer, 0, buffer.Length);
                if (bytesRead == 0)
                    break;

                writer.WriteAsync(
                    buffer.AsMemory(0, bytesRead),
                    earlyResponseCancellation.Token
                ).AsTask().GetAwaiter().GetResult();
            }
        }
        catch (OperationCanceledException) when (responseHead.IsCompleted) {
            // A handler that answered without consuming the request body no longer needs upload bytes.
        }
        catch (IOException) when (responseHead.IsCompleted) {
            // The server stopped reading once it had enough data to produce its response.
        }
        finally {
            ArrayPool<byte>.Shared.Return(buffer);
            writer.Complete();
        }
    }

    private static InProcessResponseHead CaptureResponseHead(HttpContext context) {
        Dictionary<string, string[]> headers = context.Response.Headers
            .Where(static header => !IsHopByHopHeader(header.Key))
            .ToDictionary(
                keySelector: static header => header.Key,
                elementSelector: static header => header.Value.Select(static value => value ?? string.Empty).ToArray(),
                StringComparer.OrdinalIgnoreCase
            );
        string? reasonPhrase = context.Features.Get<IHttpResponseFeature>()?.ReasonPhrase;
        return new InProcessResponseHead(context.Response.StatusCode, reasonPhrase, headers);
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

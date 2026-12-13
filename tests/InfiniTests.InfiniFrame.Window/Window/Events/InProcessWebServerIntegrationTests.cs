// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Net.WebSockets;
using InfiniFrame;
using InfiniFrame.WebServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using InfiniTests.InfiniFrame.Window.Events.TestHelpers;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[NotInParallelInfiniTests]
public class InProcessWebServerIntegrationTests {
    private const string WebSocketTunnelPrefix = "__infiniframe:websocket-tunnel:v1\n";

    [Test]
    [DefaultTimeout(30_000)]
    public async Task UseInProcessServer_ServesWebViewRequestsWithoutBindingTcp(CancellationToken ct = default) {
        // Arrange
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pageScriptStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await InfiniFrameTestServer.CreateAsync(
            cancellationToken: ct,
            inProcessScheme: "app",
            mapStaticAssets: false,
            configureApplication: application => {
                application.MapGet("/", async context => {
                    context.Response.ContentType = "text/html; charset=utf-8";
                    await context.Response.WriteAsync(
                        """
                        <!doctype html>
                        <meta charset="utf-8">
                        <script>
                        void (async () => {
                            try {
                                await fetch("/_in-process-test-result?stage=started");
                                const response = await fetch("/api/echo?mode=test", {
                                    method: "POST",
                                    headers: {
                                        "Content-Type": "text/plain"
                                    },
                                    body: "{\"message\":\"in-process\"}"
                                });
                                const largeBody = "x".repeat(16 * 1024 * 1024 + 17);
                                const largeResponse = await fetch("/api/count", {
                                    method: "POST",
                                    headers: { "Content-Type": "text/plain" },
                                    body: largeBody
                                });
                                const result = {
                                    status: response.status,
                                    header: response.headers.get("X-Response-Id"),
                                    body: await response.text(),
                                    largeRequestLength: await largeResponse.text()
                                };
                                await fetch("/_in-process-test-result?payload=" + encodeURIComponent(JSON.stringify(result)));
                            } catch (error) {
                                await fetch("/_in-process-test-result?payload=" + encodeURIComponent(JSON.stringify({ error: String(error) })));
                            }
                        })();
                        </script>
                        """,
                        context.RequestAborted
                    );
                });
                application.MapPost("/api/echo", async context => {
                    using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true);
                    string requestBody = await reader.ReadToEndAsync(context.RequestAborted);
                    context.Response.StatusCode = StatusCodes.Status201Created;
                    context.Response.Headers["X-Response-Id"] = "server-123";
                    context.Response.Headers["Access-Control-Expose-Headers"] = "X-Response-Id";
                    context.Response.Headers["X-Request-Uri"] =
                        $"{context.Request.Scheme}://{context.Request.Host}{context.Request.Path}{context.Request.QueryString}";
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsync(requestBody, context.RequestAborted);
                });
                application.MapPost("/api/count", async context => {
                    long totalBytes = 0;
                    var buffer = new byte[64 * 1024];
                    int bytesRead;
                    while ((bytesRead = await context.Request.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
                        totalBytes += bytesRead;
                    await context.Response.WriteAsync(totalBytes.ToString(), context.RequestAborted);
                });
                application.MapGet("/_in-process-test-result", context => {
                    if (context.Request.Query["stage"] == "started") {
                        pageScriptStarted.TrySetResult();
                    } else {
                        string payload = context.Request.Query["payload"].ToString();
                        // Do not tear down TestServer while this result response is still
                        // completing; OnCompleted runs after the in-process request drains.
                        context.Response.OnCompleted(() => {
                            result.TrySetResult(payload);
                            return Task.CompletedTask;
                        });
                    }
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                    return Task.CompletedTask;
                });
            }
        );

        // Act
        await pageScriptStarted.Task.WaitAsync(ct);
        string? resultJson = await result.Task.WaitAsync(ct);

        // Assert
        await Assert.That(server.WebApplication.Services.GetRequiredService<IServer>().GetType())
            .IsEqualTo(typeof(TestServer));
        await Assert.That(server.WebApplication.Urls.Count).IsEqualTo(0);
        await Assert.That(resultJson).IsNotNull();
        using JsonDocument resultDocument = JsonDocument.Parse(resultJson!);
        await Assert.That(resultDocument.RootElement.TryGetProperty("error", out _)).IsFalse();
        await Assert.That(resultDocument.RootElement.GetProperty("status").GetInt32()).IsEqualTo(201);
        await Assert.That(resultDocument.RootElement.GetProperty("header").GetString()).IsEqualTo("server-123");
        await Assert.That(resultDocument.RootElement.GetProperty("body").GetString())
            .IsEqualTo("{\"message\":\"in-process\"}");
        await Assert.That(resultDocument.RootElement.GetProperty("largeRequestLength").GetString())
            .IsEqualTo((16 * 1024 * 1024 + 17).ToString());
    }

    [Test]
    [DefaultTimeout(10_000)]
    public async Task Diagnostic_CustomSchemeCanLoadRootMemoryResponse(CancellationToken ct = default) {
        var pageStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const string page = """
            <!doctype html>
            <meta charset="utf-8">
            <script>fetch("/diagnostic-started");</script>
            """;
        using var testWindow = InfiniFrameTestWindow.Create(windowBuilder => {
            windowBuilder
                .SetStartPageUrl("app://localhost/?diagnostic=1")
                .RegisterCustomSchemeHandler(
                    "app",
                    CustomSchemeOptions.ApplicationDefaults,
                    (_, request) => Uri.TryCreate(request.Uri, UriKind.Absolute, out Uri? uri)
                        && uri.AbsolutePath == "/"
                            ? new CustomSchemeResponse {
                                Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                                    ["Content-Type"] = ["text/html; charset=utf-8"]
                                },
                                Body = new MemoryStream(Encoding.UTF8.GetBytes(page))
                            }
                            : Uri.TryCreate(request.Uri, UriKind.Absolute, out uri)
                                && uri.AbsolutePath == "/diagnostic-started"
                                    ? MarkDiagnosticPageStarted(pageStarted)
                                    : new CustomSchemeResponse {
                                        StatusCode = StatusCodes.Status404NotFound,
                                        Body = Stream.Null
                                    }
                );
        }, ct);

        await pageStarted.Task.WaitAsync(ct);
    }

    private static CustomSchemeResponse MarkDiagnosticPageStarted(
        TaskCompletionSource pageStarted
    ) {
        pageStarted.TrySetResult();
        return new CustomSchemeResponse { StatusCode = StatusCodes.Status204NoContent };
    }

    [Test]
    [DefaultTimeout(10_000)]
    public async Task UseInProcessServer_MapsRequestAndResponseWithoutTcpListener(CancellationToken ct = default) {
        // Arrange
        var webApplicationBuilder = WebApplication.CreateBuilder();
        var configuration = new InfiniFrameWebServerConfiguration(
            webApplicationBuilder,
            new ServiceCollection()
        );
        configuration.UseInProcessServer();
        configuration.ConfigureWebApplication(application => application.MapPost(
            "/api/echo",
            async context => {
                using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true);
                string body = await reader.ReadToEndAsync(context.RequestAborted);
                context.Response.StatusCode = StatusCodes.Status201Created;
                context.Response.Headers["X-Request-Id"] = context.Request.Headers["X-Request-Id"].ToString();
                context.Response.Headers["X-Request-Uri"] =
                    $"{context.Request.Scheme}://{context.Request.Host}{context.Request.Path}{context.Request.QueryString}";
                context.Response.Headers.Append("Set-Cookie", "session=alpha; Path=/");
                context.Response.Headers.Append("Set-Cookie", "theme=dark; Path=/");
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(body, context.RequestAborted);
            }
        ));
        await using WebApplication application = configuration.BuildApplication();
        await application.StartAsync(ct);

        var request = new CustomSchemeRequest(
            "app",
            "app://localhost/api/echo?mode=test",
            "POST",
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                ["Content-Type"] = ["application/json"],
                ["X-Request-Id"] = ["test-123"]
            },
            new MemoryStream("{\"message\":\"in-process\"}"u8.ToArray())
        );

        // Act
        CustomSchemeResponse response = InfiniFrameApplicationWebServerExtensions.DispatchInProcessRequest(
            application.GetTestServer(),
            request
        );
        using Stream responseBody = response.Body!;
        using var responseText = new StreamReader(responseBody);
        string body = await responseText.ReadToEndAsync(ct);

        // Assert
        await Assert.That(application.Services.GetRequiredService<IServer>().GetType())
            .IsEqualTo(typeof(TestServer));
        await Assert.That(application.Urls.Count).IsEqualTo(0);
        await Assert.That(response.StatusCode).IsEqualTo(201);
        await Assert.That(response.Headers["X-Request-Id"]).IsEquivalentTo(["test-123"]);
        await Assert.That(response.Headers["X-Request-Uri"])
            .IsEquivalentTo(["app://localhost/api/echo?mode=test"]);
        await Assert.That(response.Headers["Set-Cookie"]).IsEquivalentTo([
            "session=alpha; Path=/",
            "theme=dark; Path=/"
        ]);
        await Assert.That(body).IsEqualTo("{\"message\":\"in-process\"}");
    }

    [Test]
    [DefaultTimeout(10_000)]
    public async Task InProcessResponse_StreamsLargeGeneratedBodyWithBackpressure(CancellationToken ct = default) {
        // Arrange
        const int chunkLength = 16 * 1024;
        const int chunkCount = 256;
        byte[] chunk = Enumerable.Repeat((byte)'r', chunkLength).ToArray();
        var webApplicationBuilder = WebApplication.CreateBuilder();
        var configuration = new InfiniFrameWebServerConfiguration(
            webApplicationBuilder,
            new ServiceCollection()
        );
        configuration.UseInProcessServer();
        configuration.ConfigureWebApplication(application => application.MapGet(
            "/api/stream",
            async context => {
                for (int index = 0; index < chunkCount; index++)
                    await context.Response.Body.WriteAsync(chunk, context.RequestAborted);
            }
        ));
        await using WebApplication application = configuration.BuildApplication();
        await application.StartAsync(ct);
        var request = new CustomSchemeRequest(
            "app",
            "app://localhost/api/stream",
            "GET",
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase),
            null
        );

        // Act
        CustomSchemeResponse response = InfiniFrameApplicationWebServerExtensions.DispatchInProcessRequest(
            application.GetTestServer(),
            request
        );
        await using Stream responseBody = response.Body!;
        var buffer = new byte[32 * 1024];
        long totalBytes = 0;
        int read;
        while ((read = await responseBody.ReadAsync(buffer, ct)) > 0)
            totalBytes += read;

        // Assert
        await Assert.That(responseBody.CanSeek).IsFalse();
        await Assert.That(totalBytes).IsEqualTo((long)chunkLength * chunkCount);
    }

    [Test]
    [DefaultTimeout(10_000)]
    public async Task InProcessRequest_StreamsGeneratedBodyIntoAspNetCore(CancellationToken ct = default) {
        // Arrange
        const int bodyLength = 2 * 1024 * 1024;
        var webApplicationBuilder = WebApplication.CreateBuilder();
        var configuration = new InfiniFrameWebServerConfiguration(
            webApplicationBuilder,
            new ServiceCollection()
        );
        configuration.UseInProcessServer();
        configuration.ConfigureWebApplication(application => application.MapPost(
            "/api/count",
            async context => {
                long totalBytes = 0;
                var buffer = new byte[32 * 1024];
                int read;
                while ((read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
                    totalBytes += read;
                await context.Response.WriteAsync(totalBytes.ToString(), context.RequestAborted);
            }
        ));
        await using WebApplication application = configuration.BuildApplication();
        await application.StartAsync(ct);
        using var requestBody = new GeneratedRequestBodyStream(bodyLength);
        var request = new CustomSchemeRequest(
            "app",
            "app://localhost/api/count",
            "POST",
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase),
            requestBody
        );

        // Act
        CustomSchemeResponse response = InfiniFrameApplicationWebServerExtensions.DispatchInProcessRequest(
            application.GetTestServer(),
            request
        );
        await using Stream responseBody = response.Body!;
        using var responseReader = new StreamReader(responseBody);
        string actualLength = await responseReader.ReadToEndAsync(ct);

        // Assert
        await Assert.That(actualLength).IsEqualTo(bodyLength.ToString());
    }

    [Test]
    [DefaultTimeout(10_000)]
    public async Task InProcessRequest_IsCanceledWhenTheServerStops(CancellationToken ct = default) {
        // Arrange
        var webApplicationBuilder = WebApplication.CreateBuilder();
        var configuration = new InfiniFrameWebServerConfiguration(
            webApplicationBuilder,
            new ServiceCollection()
        );
        configuration.UseInProcessServer();
        configuration.ConfigureWebApplication(application => application.MapGet(
            "/api/wait",
            async context => await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted)
        ));
        await using WebApplication application = configuration.BuildApplication();
        await application.StartAsync(ct);
        using var serverStopping = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var request = new CustomSchemeRequest(
            "app",
            "app://localhost/api/wait",
            "GET",
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase),
            null
        );

        // Act
        Exception? failure = null;
        try {
            CustomSchemeResponse response = InfiniFrameApplicationWebServerExtensions.DispatchInProcessRequest(
                application.GetTestServer(),
                request,
                TimeSpan.FromSeconds(5),
                serverStopping.Token
            );
            response.Body?.Dispose();
        }
        catch (OperationCanceledException exception) {
            failure = exception;
        }

        // Assert
        await Assert.That(failure).IsTypeOf<OperationCanceledException>();
    }

    [Test]
    [DefaultTimeout(15_000)]
    public async Task InProcessWebSocketTunnel_RelaysFragmentedMessagesWithBackpressure(CancellationToken ct = default) {
        // Arrange
        var webApplicationBuilder = WebApplication.CreateBuilder();
        var configuration = new InfiniFrameWebServerConfiguration(
            webApplicationBuilder,
            new ServiceCollection()
        );
        configuration.UseInProcessServer();
        configuration.ConfigureWebApplication(application => {
            application.UseWebSockets();
            application.MapGet("/socket", async context => {
                using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
                byte[] buffer = new byte[32 * 1024];
                while (true) {
                    WebSocketReceiveResult received = await socket.ReceiveAsync(buffer, context.RequestAborted);
                    if (received.MessageType == WebSocketMessageType.Close) {
                        await socket.CloseOutputAsync(
                            socket.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                            socket.CloseStatusDescription,
                            context.RequestAborted
                        );
                        return;
                    }

                    await socket.SendAsync(
                        buffer.AsMemory(0, received.Count),
                        received.MessageType,
                        received.EndOfMessage,
                        context.RequestAborted
                    );
                }
            });
        });
        await using WebApplication application = configuration.BuildApplication();
        await application.StartAsync(ct);

        var sentFrames = Channel.CreateUnbounded<string>();
        var windowId = Guid.NewGuid();
        var windowMock = MockFactory.CreateWindowMock();
        var featuresMock = MockFactory.CreateFeaturesMock();
        var messagingMock = MockFactory.CreateWebMessagingMock();
        windowMock.Id.Returns(windowId);
        windowMock.Features.Returns(featuresMock.Object);
        featuresMock.WebMessaging.Returns(messagingMock.Object);
        messagingMock.SendWebMessageText(Any<string>())
            .Callback(message => sentFrames.Writer.TryWrite(message));

        await using var tunnel = new InProcessWebSocketTunnel(
            application.GetTestServer(),
            "app",
            MockFactory.CreateLoggerMock<InProcessWebSocketTunnel>().Object,
            ct
        );
        var window = windowMock.Object;
        const string origin = "app://localhost";
        const string connectionId = "0123456789abcdef0123456789abcdef";

        // Act
        tunnel.HandleMessage(
            window,
            CreateTunnelFrame(new { type = "open", id = connectionId, url = "ws://localhost/socket" }),
            "https://untrusted.example"
        );
        await Assert.That(sentFrames.Reader.TryRead(out _)).IsFalse();
        tunnel.HandleMessage(
            window,
            CreateTunnelFrame(new {
                type = "open",
                id = connectionId,
                url = "ws://localhost/socket",
                protocols = Array.Empty<string>()
            }),
            origin
        );
        string opened = await sentFrames.Reader.ReadAsync(ct);

        tunnel.HandleMessage(
            window,
            CreateTunnelFrame(new {
                type = "send",
                id = connectionId,
                messageId = "11111111111111111111111111111111",
                fragmentIndex = 0,
                opcode = "text",
                end = false
            }, "Hello "),
            origin
        );
        string firstEcho = await ReadUntilSendAcknowledgementAsync(
            sentFrames.Reader,
            tunnel,
            window,
            connectionId,
            0,
            expectedEnd: false,
            ct
        );

        tunnel.HandleMessage(
            window,
            CreateTunnelFrame(new {
                type = "send",
                id = connectionId,
                messageId = "11111111111111111111111111111111",
                fragmentIndex = 1,
                opcode = "text",
                end = true
            }, "tunnel"),
            origin
        );
        string secondEcho = await ReadUntilSendAcknowledgementAsync(
            sentFrames.Reader,
            tunnel,
            window,
            connectionId,
            1,
            expectedEnd: true,
            ct
        );

        tunnel.HandleMessage(
            window,
            CreateTunnelFrame(new {
                type = "close",
                id = connectionId,
                code = 1000,
                reason = ""
            }),
            origin
        );

        // Assert
        using (JsonDocument openedHeader = GetTunnelHeader(opened))
            await Assert.That(openedHeader.RootElement.GetProperty("type").GetString()).IsEqualTo("open");
        await Assert.That(firstEcho + secondEcho).IsEqualTo("Hello tunnel");

        while (true) {
            string frame = await sentFrames.Reader.ReadAsync(ct);
            using JsonDocument header = GetTunnelHeader(frame);
            if (header.RootElement.GetProperty("type").GetString() == "close")
                break;
        }
    }

    [Test]
    [DefaultTimeout(15_000)]
    public async Task InProcessWebSocketTunnel_CompletesSignalRJsonHandshakeAndHubInvocation(CancellationToken ct = default) {
        // Arrange
        var hubRequestCompleted = new TaskCompletionSource<Exception?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var webApplicationBuilder = WebApplication.CreateBuilder();
        webApplicationBuilder.Services.AddSignalR();
        var configuration = new InfiniFrameWebServerConfiguration(
            webApplicationBuilder,
            new ServiceCollection()
        );
        configuration.UseInProcessServer();
        configuration.ConfigureWebApplication(application => {
            application.Use(async (context, next) => {
                if (context.Request.Path == "/hub") {
                    Exception? requestException = null;
                    try {
                        await next(context);
                    }
                    catch (Exception exception) {
                        requestException = exception;
                        throw;
                    }
                    finally {
                        // TestServer.StopAsync does not drain active requests. Keep the host's
                        // service provider alive until SignalR has completed OnDisconnectedAsync.
                        hubRequestCompleted.TrySetResult(requestException);
                    }
                    return;
                }

                await next(context);
            });
            application.MapHub<SignalREchoHub>("/hub");
        });
        await using WebApplication application = configuration.BuildApplication();
        await application.StartAsync(ct);

        using HttpClient client = application.GetTestServer().CreateClient();
        using var negotiateRequest = new HttpRequestMessage(HttpMethod.Post, "/hub/negotiate?negotiateVersion=1");
        using HttpResponseMessage negotiateResponse = await client.SendAsync(negotiateRequest, ct);
        negotiateResponse.EnsureSuccessStatusCode();
        using JsonDocument negotiateDocument = JsonDocument.Parse(await negotiateResponse.Content.ReadAsStringAsync(ct));
        string connectionToken = negotiateDocument.RootElement.GetProperty("connectionToken").GetString()!;

        var sentFrames = Channel.CreateUnbounded<string>();
        var windowId = Guid.NewGuid();
        var windowMock = MockFactory.CreateWindowMock();
        var featuresMock = MockFactory.CreateFeaturesMock();
        var messagingMock = MockFactory.CreateWebMessagingMock();
        windowMock.Id.Returns(windowId);
        windowMock.Features.Returns(featuresMock.Object);
        featuresMock.WebMessaging.Returns(messagingMock.Object);
        messagingMock.SendWebMessageText(Any<string>())
            .Callback(message => sentFrames.Writer.TryWrite(message));
        await using var tunnel = new InProcessWebSocketTunnel(
            application.GetTestServer(),
            "app",
            MockFactory.CreateLoggerMock<InProcessWebSocketTunnel>().Object,
            ct
        );
        var window = windowMock.Object;
        const string connectionId = "22222222222222222222222222222222";

        // Act
        tunnel.HandleMessage(
            window,
            CreateTunnelFrame(new {
                type = "open",
                id = connectionId,
                url = $"ws://localhost/hub?id={Uri.EscapeDataString(connectionToken)}",
                protocols = Array.Empty<string>()
            }),
            "app://localhost"
        );
        _ = await sentFrames.Reader.ReadAsync(ct); // WebSocket open

        tunnel.HandleMessage(
            window,
            CreateTunnelFrame(new {
                type = "send",
                id = connectionId,
                messageId = "22222222222222222222222222222223",
                fragmentIndex = 0,
                opcode = "text",
                end = true
            }, "{\"protocol\":\"json\",\"version\":1}\u001e"),
            "app://localhost"
        );
        string handshakeResponse = await ReadUntilSendAcknowledgementAsync(
            sentFrames.Reader,
            tunnel,
            window,
            connectionId,
            0,
            expectedEnd: true,
            ct
        );

        tunnel.HandleMessage(
            window,
            CreateTunnelFrame(new {
                type = "send",
                id = connectionId,
                messageId = "22222222222222222222222222222224",
                fragmentIndex = 0,
                opcode = "text",
                end = true
            }, "{\"type\":1,\"target\":\"Echo\",\"arguments\":[\"Hello SignalR\"]}\u001e"),
            "app://localhost"
        );
        string hubInvocation = await ReadUntilSendAcknowledgementAsync(
            sentFrames.Reader,
            tunnel,
            window,
            connectionId,
            0,
            expectedEnd: true,
            ct
        );

        tunnel.HandleMessage(
            window,
            CreateTunnelFrame(new { type = "close", id = connectionId, code = 1000, reason = "" }),
            "app://localhost"
        );

        // Assert
        await Assert.That(handshakeResponse).IsEqualTo("{}\u001e");
        await Assert.That(hubInvocation).Contains("\"target\":\"Echo\"");
        await Assert.That(hubInvocation).Contains("\"Hello SignalR\"");
        while (true) {
            string frame = await sentFrames.Reader.ReadAsync(ct);
            using JsonDocument header = GetTunnelHeader(frame);
            if (header.RootElement.GetProperty("type").GetString() == "close")
                break;
            if (header.RootElement.GetProperty("type").GetString() == "message") {
                tunnel.HandleMessage(
                    window,
                    CreateTunnelFrame(new {
                        type = "received",
                        id = connectionId,
                        messageId = header.RootElement.GetProperty("messageId").GetString(),
                        fragmentIndex = header.RootElement.GetProperty("fragmentIndex").GetInt32()
                    }),
                    "app://localhost"
                );
            }
        }

        Exception? hubRequestException = await hubRequestCompleted.Task.WaitAsync(
            TimeSpan.FromSeconds(5),
            ct
        );
        await Assert.That(hubRequestException).IsNull();
    }

    private static async Task<string> ReadUntilSendAcknowledgementAsync(
        ChannelReader<string> frames,
        InProcessWebSocketTunnel tunnel,
        IInfiniFrameWindow window,
        string connectionId,
        int acknowledgedFragment,
        bool expectedEnd,
        CancellationToken ct
    ) {
        var echoedText = new StringBuilder();
        bool sawAcknowledgement = false;
        bool sawExpectedMessageEnd = false;
        while (true) {
            string frame = await frames.ReadAsync(ct);
            using JsonDocument header = GetTunnelHeader(frame);
            JsonElement root = header.RootElement;
            string type = root.GetProperty("type").GetString()!;
            if (type == "message") {
                echoedText.Append(GetTunnelBody(frame));
                sawExpectedMessageEnd |= root.GetProperty("end").GetBoolean() == expectedEnd;
                tunnel.HandleMessage(
                    window,
                    CreateTunnelFrame(new {
                        type = "received",
                        id = connectionId,
                        messageId = root.GetProperty("messageId").GetString(),
                        fragmentIndex = root.GetProperty("fragmentIndex").GetInt32()
                    }),
                    "app://localhost"
                );
            }
            else if (type == "ack"
                && root.GetProperty("fragmentIndex").GetInt32() == acknowledgedFragment) {
                sawAcknowledgement = true;
            }
            if (sawAcknowledgement && sawExpectedMessageEnd)
                return echoedText.ToString();
        }
    }

    private static string CreateTunnelFrame(object header, string body = "")
        => $"{WebSocketTunnelPrefix}{JsonSerializer.Serialize(header)}\n{body}";

    private static JsonDocument GetTunnelHeader(string frame) {
        int separator = frame.IndexOf('\n', WebSocketTunnelPrefix.Length);
        return JsonDocument.Parse(frame.Substring(WebSocketTunnelPrefix.Length, separator - WebSocketTunnelPrefix.Length));
    }

    private static string GetTunnelBody(string frame) {
        int separator = frame.IndexOf('\n', WebSocketTunnelPrefix.Length);
        return frame[(separator + 1)..];
    }

}

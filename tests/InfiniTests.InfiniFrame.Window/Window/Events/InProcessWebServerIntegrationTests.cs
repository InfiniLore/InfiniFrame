// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using InfiniFrame;
using InfiniFrame.WebServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[NotInParallelInfiniTests]
public class InProcessWebServerIntegrationTests {
    [Test]
    [DefaultTimeout(30_000)]
    public async Task UseInProcessServer_ServesWebViewRequestsWithoutBindingTcp(CancellationToken ct = default) {
        // Arrange
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pageScriptStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using InfiniFrameTestServer server = InfiniFrameTestServer.Create(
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
                        window.addEventListener("load", () => {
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
                                    const result = {
                                        status: response.status,
                                        header: response.headers.get("X-Response-Id"),
                                        body: await response.text()
                                    };
                                    await fetch("/_in-process-test-result?payload=" + encodeURIComponent(JSON.stringify(result)));
                                } catch (error) {
                                    await fetch("/_in-process-test-result?payload=" + encodeURIComponent(JSON.stringify({ error: String(error) })));
                                }
                            })();
                        }, { once: true });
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
                application.MapGet("/_in-process-test-result", context => {
                    if (context.Request.Query["stage"] == "started")
                        pageScriptStarted.TrySetResult();
                    else
                        result.TrySetResult(context.Request.Query["payload"].ToString());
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
}

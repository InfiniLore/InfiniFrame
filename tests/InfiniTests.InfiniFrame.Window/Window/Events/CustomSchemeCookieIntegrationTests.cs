// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;
using System.Text;
using InfiniFrame;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[NotInParallelInfiniTests]
public class CustomSchemeCookieIntegrationTests {
    [Test]
    [DefaultTimeout(30_000)]
    public async Task CookieRoundTrip_IsCharacterizedForCustomSchemeRequests(CancellationToken ct = default) {
        // Arrange
        var pageRequested = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cookieHeaderResult = new TaskCompletionSource<string?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        int setCookieResponses = 0;
        int cookieReadRequests = 0;
        using var testWindow = InfiniFrameTestWindow.Create(builder: builder => {
            builder.RegisterWebMessagePostHandler(
                "cookie-test-result",
                (_, payload) => cookieHeaderResult.TrySetResult(payload)
            );
            builder.RegisterCustomSchemeHandler(
                "app",
                CustomSchemeOptions.ApplicationDefaults,
                handler: (_, request) => {
                    string path = Uri.TryCreate(request.Uri, UriKind.Absolute, out Uri? uri)
                        ? uri.AbsolutePath
                        : "/";
                    switch (path) {
                        case "/set-cookie":
                            Interlocked.Increment(ref setCookieResponses);
                            return new CustomSchemeResponse {
                                Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                                    ["Content-Type"] = ["text/plain"],
                                    ["Set-Cookie"] = [
                                        "session=alpha; Path=/; SameSite=Lax",
                                        "theme=dark; Path=/; SameSite=Lax"
                                    ]
                                },
                                Body = new MemoryStream("set"u8.ToArray())
                            };

                        case "/echo-cookie": {
                            Interlocked.Increment(ref cookieReadRequests);
                            string cookieHeader = request.Headers.TryGetValue("Cookie", out string[]? values)
                                ? string.Join("; ", values)
                                : "";
                            return new CustomSchemeResponse {
                                Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                                    ["Content-Type"] = ["text/plain"]
                                },
                                Body = new MemoryStream(Encoding.UTF8.GetBytes(cookieHeader))
                            };
                        }

                        case "/index.html":
                            pageRequested.TrySetResult(true);
                            return new CustomSchemeResponse {
                                Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                                    ["Content-Type"] = ["text/html; charset=utf-8"]
                                },
                                Body = new MemoryStream(
                                    """
                                    <!doctype html>
                                    <meta charset="utf-8">
                                    <title>Cookie test</title>
                                    <script>
                                    window.addEventListener("load", () => {
                                        void (async () => {
                                            try {
                                                await fetch("/set-cookie", { credentials: "include" });
                                                const cookie = await (await fetch("/echo-cookie", { credentials: "include" })).text();
                                                window.infiniframe.host.postData({
                                                    id: "cookie-test-result",
                                                    command: "Post",
                                                    version: 2,
                                                    data: cookie
                                                });
                                            } catch (error) {
                                                window.infiniframe.host.postData({
                                                    id: "cookie-test-result",
                                                    command: "Post",
                                                    version: 2,
                                                    data: `ERROR: ${error}`
                                                });
                                            }
                                        })();
                                    }, { once: true });
                                    </script>
                                    """u8.ToArray()
                                )
                            };
                        default:
                            return new CustomSchemeResponse {
                                StatusCode = 404,
                                Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                                    ["Content-Type"] = ["text/plain"]
                                }
                            };
                    }

                }
            );
            builder.SetStartPageUrl("app://localhost/index.html");
        }, ct);
        await pageRequested.Task.WaitAsync(ct);

        // Act
        string? cookieHeader = await cookieHeaderResult.Task.WaitAsync(ct);

        // Assert
        await Assert.That(setCookieResponses).IsEqualTo(1);
        await Assert.That(cookieReadRequests).IsEqualTo(1);
        await Assert.That(cookieHeader).IsNotNull();
        if (OperatingSystem.IsWindows())
            await Assert.That(cookieHeader).IsEqualTo(string.Empty);
        Console.WriteLine(
            $"Custom-scheme cookie round-trip on {RuntimeInformation.OSDescription}: '{cookieHeader}'"
        );
    }
}

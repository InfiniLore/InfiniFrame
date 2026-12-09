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
        // Arrange & Act
        CookieRoundTripResult result = await ObserveCookieRoundTrip(enableManagedCookieJar: false, ct);

        // Assert
        await Assert.That(result.SetCookieResponses).IsEqualTo(1);
        await Assert.That(result.CookieReadRequests).IsEqualTo(1);
        await Assert.That(result.CookieHeader).IsNotNull();
        if (OperatingSystem.IsWindows())
            await Assert.That(result.CookieHeader).IsEqualTo(string.Empty);
        Console.WriteLine(
            $"Custom-scheme cookie round-trip without managed jar on {RuntimeInformation.OSDescription}: '{result.CookieHeader}'"
        );
    }

    [Test]
    [DefaultTimeout(30_000)]
    public async Task ManagedCookieJar_SendsSetCookiesOnLaterCustomSchemeRequests(CancellationToken ct = default) {
        // Arrange & Act
        CookieRoundTripResult result = await ObserveCookieRoundTrip(enableManagedCookieJar: true, ct);

        // Assert
        await Assert.That(result.SetCookieResponses).IsEqualTo(1);
        await Assert.That(result.CookieReadRequests).IsEqualTo(1);
        await Assert.That(result.CookieHeader).IsNotNull();
        await Assert.That(result.CookieHeader!.Contains("session=alpha", StringComparison.Ordinal)).IsTrue();
        await Assert.That(result.CookieHeader.Contains("theme=dark", StringComparison.Ordinal)).IsTrue();
        Console.WriteLine(
            $"Managed custom-scheme cookie round-trip on {RuntimeInformation.OSDescription}: '{result.CookieHeader}'"
        );
    }

    private static async Task<CookieRoundTripResult> ObserveCookieRoundTrip(
        bool enableManagedCookieJar,
        CancellationToken ct
    ) {
        var pageRequested = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cookieHeaderResult = new TaskCompletionSource<string?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        int setCookieResponses = 0;
        int cookieReadRequests = 0;
        using var testWindow = InfiniFrameTestWindow.Create(builder: builder => {
            builder.RegisterCustomSchemeHandler(
                "app",
                CustomSchemeOptions.ApplicationDefaults with { EnableManagedCookieJar = enableManagedCookieJar },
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
                            cookieHeaderResult.TrySetResult(cookieHeader);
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
                                            await fetch("/echo-cookie", { credentials: "include" });
                                        } catch (error) {
                                            console.error(`Cookie integration request failed: ${error}`);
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
        string? cookieHeader = await cookieHeaderResult.Task.WaitAsync(ct);
        return new CookieRoundTripResult(setCookieResponses, cookieReadRequests, cookieHeader);
    }

    private readonly record struct CookieRoundTripResult(
        int SetCookieResponses,
        int CookieReadRequests,
        string? CookieHeader
    );
}

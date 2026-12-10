// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;
using System.Text;
using InfiniFrame;
using InfiniTests.InfiniFrame.Window.Events.TestHelpers;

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
        CookieRoundTripResult result = await ObserveCookieRoundTrip(
            enableManagedCookieJar: false,
            seedCookies: true,
            ct
        );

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
        CookieRoundTripResult result = await ObserveCookieRoundTrip(
            enableManagedCookieJar: true,
            seedCookies: true,
            ct
        );

        // Assert
        await Assert.That(result.SetCookieResponses).IsEqualTo(1);
        await Assert.That(result.CookieReadRequests).IsEqualTo(1);
        await Assert.That(result.CookieHeader).IsNotNull();
        await Assert.That(result.CookieHeader!.Contains("session=alpha", StringComparison.Ordinal)).IsTrue();
        await Assert.That(result.CookieHeader.Contains("theme=dark", StringComparison.Ordinal)).IsTrue();
        await Assert.That(result.CookieHeader.Contains("expired=gone", StringComparison.Ordinal)).IsFalse();
        Console.WriteLine(
            $"Managed custom-scheme cookie round-trip on {RuntimeInformation.OSDescription}: '{result.CookieHeader}'"
        );
    }

    [Test]
    [DefaultTimeout(30_000)]
    public async Task ManagedCookieJar_AppliesDomainRulesToCredentialedCrossOriginRequests(
        CancellationToken ct = default
    ) {
        // Arrange
        var pageRequested = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var includeCookieHeader = new TaskCompletionSource<string?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var omitCookieHeader = new TaskCompletionSource<string?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        using var testWindow = InfiniFrameTestWindow.Create(builder => {
            builder.RegisterCustomSchemeHandler(
                "app",
                CustomSchemeOptions.ApplicationDefaults with {
                    EnableManagedCookieJar = true,
                    AllowedOrigins = ["app://www.other.test"]
                },
                handler: (_, request) => {
                    Uri uri = new(request.Uri);
                    switch (uri.AbsolutePath) {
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
                                    <script>
                                    window.addEventListener("load", () => {
                                        void (async () => {
                                            try {
                                                await fetch("app://www.example.test/api/set-cookie", { credentials: "include" });
                                                await fetch("app://api.example.test/api/echo-cookie", { credentials: "include" });
                                                await fetch("app://api.example.test/api/omit-cookie", { credentials: "omit" });
                                            } catch (error) {
                                                console.error(`Credentialed cookie test failed: ${error}`);
                                            }
                                        })();
                                    }, { once: true });
                                    </script>
                                    """u8.ToArray()
                                )
                            };

                        case "/api/set-cookie":
                            return new CustomSchemeResponse {
                                Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                                    ["Content-Type"] = ["text/plain"],
                                    ["Set-Cookie"] = [
                                        "shared=domain; Domain=example.test; Path=/api; Secure; SameSite=Strict",
                                        "hostOnly=local; Path=/api; Secure"
                                    ]
                                },
                                Body = new MemoryStream("set"u8.ToArray())
                            };

                        case "/api/echo-cookie":
                        case "/api/omit-cookie": {
                            string cookieHeader = request.Headers.TryGetValue("Cookie", out string[]? values)
                                ? string.Join("; ", values)
                                : "";
                            if (uri.AbsolutePath.EndsWith("echo-cookie", StringComparison.Ordinal))
                                includeCookieHeader.TrySetResult(cookieHeader);
                            else
                                omitCookieHeader.TrySetResult(cookieHeader);

                            return new CustomSchemeResponse {
                                Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                                    ["Content-Type"] = ["text/plain"]
                                },
                                Body = new MemoryStream(Encoding.UTF8.GetBytes(cookieHeader))
                            };
                        }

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
            builder.SetStartPageUrl("app://www.other.test/index.html");
        }, ct);

        // Act
        await pageRequested.Task.WaitAsync(ct);
        string? includeCookies = await includeCookieHeader.Task.WaitAsync(ct);
        string? omittedCredentialsCookies = await omitCookieHeader.Task.WaitAsync(ct);

        // Assert
        await Assert.That(includeCookies).IsNotNull();
        await Assert.That(includeCookies!.Contains("shared=domain", StringComparison.Ordinal)).IsTrue();
        await Assert.That(includeCookies.Contains("hostOnly=local", StringComparison.Ordinal)).IsFalse();
        // Custom-scheme callbacks do not expose Fetch's credentials mode. The managed jar therefore
        // sends eligible cookies even when JavaScript requests credentials: "omit".
        await Assert.That(omittedCredentialsCookies).IsEqualTo(includeCookies);
    }

    [Test]
    [DefaultTimeout(30_000)]
    public async Task ManagedCookieJar_DoesNotPersistAcrossWindowRecreation(CancellationToken ct = default) {
        // Arrange & Act
        CookieRoundTripResult originalWindow = await ObserveCookieRoundTrip(
            enableManagedCookieJar: true,
            seedCookies: true,
            ct
        );
        CookieRoundTripResult recreatedWindow = await ObserveCookieRoundTrip(
            enableManagedCookieJar: true,
            seedCookies: false,
            ct
        );

        // Assert
        await Assert.That(originalWindow.CookieHeader!.Contains("session=alpha", StringComparison.Ordinal)).IsTrue();
        await Assert.That(recreatedWindow.SetCookieResponses).IsEqualTo(0);
        await Assert.That(recreatedWindow.CookieReadRequests).IsEqualTo(1);
        await Assert.That(recreatedWindow.CookieHeader).IsEqualTo(string.Empty);
    }

    private static async Task<CookieRoundTripResult> ObserveCookieRoundTrip(
        bool enableManagedCookieJar,
        bool seedCookies,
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
                                        "theme=dark; Path=/; SameSite=Lax",
                                        "expired=gone; Expires=Wed, 21 Oct 2015 07:28:00 GMT; Path=/"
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
                                Body = new MemoryStream(seedCookies
                                    ? """
                                      <!doctype html>
                                      <meta charset="utf-8">
                                      <title>Cookie test</title>
                                      <script>
                                      window.addEventListener("load", () => {
                                          void (async () => {
                                              try {
                                                  await fetch("/set-cookie", { credentials: "include" });
                                                  window.location.replace("/after-navigation");
                                              } catch (error) {
                                                  console.error(`Cookie integration request failed: ${error}`);
                                              }
                                          })();
                                      }, { once: true });
                                      </script>
                                      """u8.ToArray()
                                    : """
                                      <!doctype html>
                                      <meta charset="utf-8">
                                      <title>Recreated cookie test</title>
                                      <script>
                                      window.addEventListener("load", () => {
                                          void fetch("/echo-cookie", { credentials: "include" })
                                              .catch(error => console.error(`Cookie verification failed: ${error}`));
                                      }, { once: true });
                                      </script>
                                      """u8.ToArray())
                            };

                        case "/after-navigation":
                            return new CustomSchemeResponse {
                                Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                                    ["Content-Type"] = ["text/html; charset=utf-8"]
                                },
                                Body = new MemoryStream(
                                    """
                                    <!doctype html>
                                    <meta charset="utf-8">
                                    <script>
                                    window.addEventListener("load", () => {
                                        void fetch("/echo-cookie", { credentials: "include" })
                                            .catch(error => console.error(`Cookie verification failed: ${error}`));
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

}

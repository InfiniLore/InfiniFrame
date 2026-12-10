// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using CookieJar = global::InfiniFrame.Window.Events.CustomSchemeCookieJar;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class CustomSchemeCookieJarTests {
    [Test]
    public async Task AddsMatchingSecureCookiesToCustomSchemeRequests() {
        // Arrange
        var jar = new CookieJar();
        var responseHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
            ["Set-Cookie"] = [
                "session=alpha; Path=/; Secure; HttpOnly; SameSite=Lax",
                "scope=api; Path=/api; Secure"
            ]
        };
        jar.StoreResponseCookies("app", "app://localhost/api/login", treatAsSecure: true, responseHeaders);
        var requestHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        // Act
        jar.AddRequestCookies(
            "app",
            "app://localhost/api/status",
            "GET",
            treatAsSecure: true,
            requestHeaders
        );

        // Assert
        await Assert.That(requestHeaders.ContainsKey("Cookie")).IsTrue();
        await Assert.That(requestHeaders["Cookie"].Single().Contains("session=alpha", StringComparison.Ordinal)).IsTrue();
        await Assert.That(requestHeaders["Cookie"].Single().Contains("scope=api", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task AppliesSecureAndPathMatching() {
        // Arrange
        var jar = new CookieJar();
        var responseHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
            ["Set-Cookie"] = [
                "secure=alpha; Path=/; Secure",
                "api=beta; Path=/api"
            ]
        };
        jar.StoreResponseCookies("app", "app://localhost/api/login", treatAsSecure: true, responseHeaders);
        var insecureHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var otherPathHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        // Act
        jar.AddRequestCookies("app", "app://localhost/api/status", "GET", treatAsSecure: false, insecureHeaders);
        jar.AddRequestCookies("app", "app://localhost/assets/main.js", "GET", treatAsSecure: true, otherPathHeaders);

        // Assert
        await Assert.That(insecureHeaders.ContainsKey("Cookie")).IsTrue();
        await Assert.That(insecureHeaders["Cookie"].Single()).IsEqualTo("api=beta");
        await Assert.That(otherPathHeaders.ContainsKey("Cookie")).IsTrue();
        await Assert.That(otherPathHeaders["Cookie"].Single()).IsEqualTo("secure=alpha");
    }

    [Test]
    public async Task IsolatesSchemesAndSkipsCorsPreflights() {
        // Arrange
        var jar = new CookieJar();
        var responseHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
            ["Set-Cookie"] = ["session=alpha; Path=/"]
        };
        jar.StoreResponseCookies("app", "app://localhost/login", treatAsSecure: false, responseHeaders);
        var otherSchemeHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var preflightHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
            ["Access-Control-Request-Method"] = ["POST"]
        };

        // Act
        jar.AddRequestCookies("other", "other://localhost/api", "GET", treatAsSecure: false, otherSchemeHeaders);
        jar.AddRequestCookies("app", "app://localhost/api", "OPTIONS", treatAsSecure: false, preflightHeaders);

        // Assert
        await Assert.That(otherSchemeHeaders.ContainsKey("Cookie")).IsFalse();
        await Assert.That(preflightHeaders.ContainsKey("Cookie")).IsFalse();
    }

    [Test]
    public async Task KeepsSetCookieValuesSeparateAndDoesNotSendExpiredCookies() {
        // Arrange
        var jar = new CookieJar();
        var responseHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
            ["Set-Cookie"] = [
                "active=one; Path=/",
                "expired=old; Expires=Wed, 21 Oct 2015 07:28:00 GMT; Path=/"
            ]
        };
        jar.StoreResponseCookies(
            "app",
            "app://api.example.test/login",
            treatAsSecure: false,
            responseHeaders
        );
        var requestHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        // Act
        jar.AddRequestCookies(
            "app",
            "app://api.example.test/status",
            "GET",
            treatAsSecure: false,
            requestHeaders
        );

        // Assert
        await Assert.That(requestHeaders["Cookie"].Single()).IsEqualTo("active=one");
    }

    [Test]
    public async Task AppliesDomainPathAndSecureScopeToCredentialEligibleRequests() {
        // Arrange
        var jar = new CookieJar();
        var responseHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
            ["Set-Cookie"] = [
                "shared=domain; Domain=example.test; Path=/; Secure; SameSite=Strict",
                "api=path; Domain=example.test; Path=/api; Secure; SameSite=Lax",
                "hostOnly=local; Path=/; Secure"
            ]
        };
        jar.StoreResponseCookies(
            "app",
            "app://www.example.test/api/login",
            treatAsSecure: true,
            responseHeaders
        );
        var crossOriginApiHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var crossOriginAssetHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var insecureHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        // Act
        jar.AddRequestCookies(
            "app",
            "app://api.example.test/api/status",
            "GET",
            treatAsSecure: true,
            crossOriginApiHeaders
        );
        jar.AddRequestCookies(
            "app",
            "app://api.example.test/assets/main.js",
            "GET",
            treatAsSecure: true,
            crossOriginAssetHeaders
        );
        jar.AddRequestCookies(
            "app",
            "app://api.example.test/api/status",
            "GET",
            treatAsSecure: false,
            insecureHeaders
        );

        // Assert
        string crossOriginApiCookies = crossOriginApiHeaders["Cookie"].Single();
        await Assert.That(crossOriginApiCookies.Contains("shared=domain", StringComparison.Ordinal)).IsTrue();
        await Assert.That(crossOriginApiCookies.Contains("api=path", StringComparison.Ordinal)).IsTrue();
        await Assert.That(crossOriginApiCookies.Contains("hostOnly=local", StringComparison.Ordinal)).IsFalse();
        await Assert.That(crossOriginAssetHeaders["Cookie"].Single()).IsEqualTo("shared=domain");
        await Assert.That(insecureHeaders.ContainsKey("Cookie")).IsFalse();
    }

    [Test]
    public async Task NewWindowCookieJarDoesNotInheritThePreviousWindowsCookies() {
        // Arrange
        var originalWindowJar = new CookieJar();
        var responseHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
            ["Set-Cookie"] = ["session=alpha; Path=/"]
        };
        originalWindowJar.StoreResponseCookies(
            "app",
            "app://localhost/login",
            treatAsSecure: false,
            responseHeaders
        );
        var originalWindowHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        originalWindowJar.AddRequestCookies(
            "app",
            "app://localhost/status",
            "GET",
            treatAsSecure: false,
            originalWindowHeaders
        );
        var recreatedWindowJar = new CookieJar();
        var recreatedWindowHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        // Act
        recreatedWindowJar.AddRequestCookies(
            "app",
            "app://localhost/status",
            "GET",
            treatAsSecure: false,
            recreatedWindowHeaders
        );

        // Assert
        await Assert.That(originalWindowHeaders["Cookie"].Single()).IsEqualTo("session=alpha");
        await Assert.That(recreatedWindowHeaders.ContainsKey("Cookie")).IsFalse();
    }
}

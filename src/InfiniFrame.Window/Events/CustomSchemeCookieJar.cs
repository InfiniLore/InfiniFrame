// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Per-window HTTP-style cookie storage for custom URI schemes.</summary>
internal sealed class CustomSchemeCookieJar {
    private readonly ConcurrentDictionary<string, CookieContainer> _containers =
        new(StringComparer.OrdinalIgnoreCase);

    internal void AddRequestCookies(
        string scheme,
        string requestUri,
        string method,
        bool treatAsSecure,
        IDictionary<string, string[]> headers
    ) {
        ArgumentNullException.ThrowIfNull(headers);
        if (string.Equals(method, "OPTIONS", StringComparison.OrdinalIgnoreCase)
            && headers.ContainsKey("Access-Control-Request-Method"))
            return;

        if (!TryMapUri(requestUri, treatAsSecure, out Uri? cookieUri))
            return;

        string managedCookies = GetContainer(scheme).GetCookieHeader(cookieUri);
        if (managedCookies.Length == 0)
            return;

        string[] allValues = headers.TryGetValue("Cookie", out string[]? existingValues)
            ? existingValues
            : [];
        string mergedCookies = MergeCookieHeaders(allValues, managedCookies);
        if (mergedCookies.Length > 0)
            headers["Cookie"] = [mergedCookies];
    }

    internal void StoreResponseCookies(
        string scheme,
        string requestUri,
        bool treatAsSecure,
        IReadOnlyDictionary<string, string[]> headers
    ) {
        ArgumentNullException.ThrowIfNull(headers);
        if (!headers.TryGetValue("Set-Cookie", out string[]? setCookieHeaders)
            || setCookieHeaders.Length == 0
            || !TryMapUri(requestUri, treatAsSecure, out Uri? cookieUri))
            return;

        CookieContainer container = GetContainer(scheme);
        foreach (string setCookie in setCookieHeaders) {
            try {
                container.SetCookies(cookieUri, setCookie);
            }
            catch (CookieException) {
                // Ignore invalid cookies without failing the resource response.
            }
            catch (FormatException) {
                // Ignore malformed Set-Cookie syntax without failing the resource response.
            }
        }
    }

    private CookieContainer GetContainer(string scheme)
        => _containers.GetOrAdd(
            scheme,
            static _ => new CookieContainer(capacity: 4096, perDomainCapacity: 256, maxCookieSize: 16 * 1024)
        );

    private static bool TryMapUri(
        string requestUri,
        bool treatAsSecure,
        [NotNullWhen(true)] out Uri? cookieUri
    ) {
        cookieUri = null;
        if (!Uri.TryCreate(requestUri, UriKind.Absolute, out Uri? customUri)
            || string.IsNullOrEmpty(customUri.Host))
            return false;

        try {
            var builder = new UriBuilder(
                treatAsSecure ? Uri.UriSchemeHttps : Uri.UriSchemeHttp,
                customUri.Host,
                customUri.IsDefaultPort ? -1 : customUri.Port,
                customUri.AbsolutePath
            ) {
                Query = customUri.Query.TrimStart('?')
            };
            cookieUri = builder.Uri;
            return true;
        }
        catch (UriFormatException) {
            return false;
        }
    }

    private static string MergeCookieHeaders(IEnumerable<string> existingValues, string managedCookies) {
        var cookies = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string value in existingValues)
            AddCookies(cookies, value, overwrite: false);
        AddCookies(cookies, managedCookies, overwrite: true);
        return string.Join("; ", cookies.Select(static cookie => $"{cookie.Key}={cookie.Value}"));
    }

    private static void AddCookies(Dictionary<string, string> target, string header, bool overwrite) {
        foreach (string part in header.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            int equalsIndex = part.IndexOf('=');
            if (equalsIndex <= 0)
                continue;

            string name = part[..equalsIndex].Trim();
            string value = part[(equalsIndex + 1)..].Trim();
            if (name.Length == 0)
                continue;

            if (overwrite)
                target[name] = value;
            else
                target.TryAdd(name, value);
        }
    }
}

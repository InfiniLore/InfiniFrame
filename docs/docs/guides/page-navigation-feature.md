# Page Navigation Feature

The Page Navigation feature controls loading URLs, HTML strings, and intercepting navigation requests. It is available at build time for the initial page and at runtime for programmatic navigation.

## Contents

- [Builder Configuration](#builder-configuration)
- [Runtime Navigation](#runtime-navigation)
- [Current URL](#current-url)
- [Navigation Interception](#navigation-interception)
- [Custom URL Schemes](#custom-url-schemes)
- [Navigation Result](#navigation-result)

## Builder Configuration

Set the initial page content before `Build()`:

```csharp
var builder = InfiniFrameWindowBuilder.Create()
    .SetStartPageUrl("https://example.com")             // Load a URL as the initial page
    .SetStartPageUrl(new Uri("https://example.com"))    // Load a URI as the initial page
    .SetStartPageContent("<html><body>Hello</body></html>")  // Render HTML directly
```

| Method | Description |
|--------|-------------|
| `SetStartPageUrl(string?)` | Load a URL string as the initial page |
| `SetUrl(Uri?)` | Load a URI as the initial page |
| `SetStartPageContent(string?)` | Render raw HTML as the initial page |

`SetStartPageUrl` and `SetStartPageContent` are mutually exclusive; the last one set wins.

## Runtime Navigation

After `Build()`, navigate to new pages through the feature interface or extension methods:

```csharp
// Load a URL
window.Features.PageNavigation.Load("https://example.com");
await window.Features.PageNavigation.LoadAsync("https://example.com");

// Load a Uri
window.Features.PageNavigation.Load(new Uri("https://example.com"));

// Load raw HTML
window.Features.PageNavigation.LoadRawString("<h1>Hello</h1>");
await window.Features.PageNavigation.LoadRawStringAsync("<h1>Hello</h1>");

// Extension methods
window.Load("https://example.com");
window.LoadRawString("<h1>Hello</h1>");
```

### Safe navigation

`TryLoadUri` and `TryLoadPath` return `true` if the navigation was initiated successfully, `false` otherwise:

```csharp
bool loaded = window.Features.PageNavigation.TryLoadUri(new Uri("https://example.com"));
if (!loaded) {
    Console.WriteLine("Navigation failed to start");
}
```

## Current URL

Read the current page URL:

```csharp
string? url  = window.Features.PageNavigation.GetCurrentUrl();
Uri? uri     = window.Features.PageNavigation.GetCurrentUri();

// Extension methods
string? url2 = window.GetCurrentUrl();
Uri? uri2    = window.GetCurrentUri();
```

`GetCurrentUrl` returns the active top-level URL after any redirects. It is `null` when the window has loaded raw HTML via `LoadRawString` because there is no associated URL.

## Navigation Interception

Inspect and cancel navigation requests before they are committed by the browser engine:

```csharp
window.RegisterNavigationStartingHandler((window, args) => {
    Console.WriteLine($"Navigation to {args.Url} (userInitiated={args.IsUserInitiated})");

    // Block navigations to external origins
    if (!args.Url.StartsWith("app://"))
        return NavigationStartingResult.Cancel;

    return NavigationStartingResult.Allow;
});
```

### NavigationStartingEventArgs

| Property | Type | Description |
|----------|------|-------------|
| `Url` | `string` | The target URL |
| `IsUserInitiated` | `bool` | `true` for link clicks and form submissions |
| `IsRedirect` | `bool` | `true` for server redirects |
| `IsMainFrame` | `bool` | `true` for main frame navigations |

### Platform notes

- **Windows (WebView2):** Uses `ICoreWebView2NavigationStartingEventArgs`. `IsMainFrame` is always `true` because WebView2's `NavigationStartingEventArgs` does not expose this flag. `IsRedirect` maps to the `IsRedirected` property.
- **macOS (WKWebView):** Uses `WKNavigationDelegate.decidePolicyForNavigationAction:`. `IsUserInitiated` is `true` for `WKNavigationTypeLinkActivated` and `WKNavigationTypeFormSubmitted`.
- **Linux (WebKitGTK):** Uses the `decide-policy` signal. `IsMainFrame` is always `true` because WebKitGTK's `decide-policy` with `WEBKIT_POLICY_DECISION_TYPE_NAVIGATION_ACTION` only fires for main frame navigations.

## Custom URL Schemes

You can intercept requests for custom URL schemes (e.g. `app://`) and serve content from C# code. The existing URI-only handler remains available:

```csharp
builder.RegisterCustomSchemeHandler(
    "app",
    (window, uri) => (new MemoryStream(Encoding.UTF8.GetBytes("<h1>Hello</h1>")), "text/html")
);
```

- Up to 16 custom schemes can be registered before `Build()` is called.
- Additional handlers can be added after `Build()` via `window.RegisterCustomSchemeHandler(...)`.
- Scheme names are lowercased automatically.

### Request-aware handlers and security options

Request-aware handlers can read the method, headers, and buffered body, and return a status, headers, and body:

```csharp
builder.RegisterCustomSchemeHandler(
    "assets",
    new CustomSchemeOptions {
        HasAuthorityComponent = true,
        TreatAsSecure = true,
        EnableCors = true,
        AllowedOrigins = ["https://trusted.example"]
    },
    (window, request) => {
        string payload = request.Body is null
            ? ""
            : new StreamReader(request.Body, leaveOpen: true).ReadToEnd();

        return new CustomSchemeResponse {
            StatusCode = 200,
            Headers = new Dictionary<string, string[]> {
                ["Content-Type"] = ["application/json"]
            },
            Body = new MemoryStream(Encoding.UTF8.GetBytes(payload))
        };
    }
);
```

`CustomSchemeOptions` is applied at window creation. `app` retains its compatibility defaults (`HasAuthorityComponent`, secure-context treatment, and CORS enabled for `app://localhost`). Other schemes default to non-secure, no authority component, and CORS disabled; opt in explicitly. `AllowedOrigins` is an exact origin allow-list. With CORS enabled and the list empty, only same-origin requests receive CORS response headers.

The custom-scheme callback is synchronous. Request bodies are exposed as streams;
the default per-scheme limit is 16 MiB and can be changed through
`CustomSchemeOptions.MaximumRequestBodyBytes` (set it to `null` to remove the
total-byte quota while retaining streaming). Headers are limited to 128 entries
and 32 KiB of combined text. The request body stream is valid only during the
callback. Response bodies are limited to 256 MiB when buffered. Schemes with
`CustomSchemeOptions.EnableStreamingResponses` enabled use a pull-based native
stream instead of allocating one contiguous native response buffer; memory use
is bounded by the WebView's read chunks and the producer's backpressure.

Custom-scheme handlers can inspect incoming `Cookie` headers and return
`Set-Cookie` headers. By default, InfiniFrame does not rely on the WebView's
cookie store for custom schemes: the current WebView2 integration test observes
that a `Set-Cookie` response is not sent on the next request, while
Linux/WebKitGTK and macOS/WKWebView behavior still requires platform validation.

Opt a scheme into an InfiniFrame-managed cookie jar with
`CustomSchemeOptions.EnableManagedCookieJar`. The jar is isolated per window and
scheme, applies normal domain/path/secure matching, and captures `Set-Cookie`
before the native WebView handles the response. It is request-side storage; it
does not synchronize `document.cookie` or persist across windows/restarts.
Because native custom-scheme callbacks do not report the Fetch credentials
mode, enabling the jar opts that scheme into sending eligible cookies on
requests (except CORS preflights). Review this behavior before using it with
cross-origin origins.

The in-process Web Server integration enables the managed jar for its scheme.
For other schemes, leave it disabled unless the application wants this
explicit behavior.

### CORS and platform behavior

When CORS is enabled, InfiniFrame adds `Access-Control-Allow-Origin`, `Access-Control-Allow-Credentials`, and `Vary: Origin` only for an allowed origin. A disallowed origin receives no CORS allow headers.

**Platform notes:**
- **Windows (WebView2):** Supports authority-component, secure-context, and allowed-origin registration. Very old WebView2 runtimes may not support custom-scheme registration options.
- **Linux (WebKitGTK):** Supports secure-context and CORS scheme flags, but does not expose an equivalent authority-component setting.
- **macOS (WKWebView):** Does not expose equivalent secure-context or authority-component registration controls; InfiniFrame still applies configured CORS response headers.

### WebSockets and streaming

Custom schemes do not provide native WebSocket upgrades. The in-process Web
Server integration is a specific exception at the API level: it installs an
opt-in, same-origin WebSocket facade that relays frames to ASP.NET Core
`UseWebSockets()` through InfiniFrame web messages, without binding a port.
Same-origin `ws://`/`wss://` endpoints (or relative WebSocket URLs) are routed
through this tunnel; other destinations retain the platform WebSocket behavior.
This supports WebSocket-based SignalR clients when their server is configured
for WebSockets.

Tunnel data is fragmented into bounded web-message frames and acknowledged
before the next fragment is sent, providing backpressure. A single
server-to-page WebSocket message and the queued page-to-server send buffer are
limited to 256 MiB. The receive limit exists because the browser WebSocket API
delivers complete messages; split larger payloads at the application level.
The tunnel does not promise unlimited message sizes.

For custom-scheme handlers outside the in-process Web Server integration,
streaming response bodies are available only when `EnableStreamingResponses`
is enabled. Request bodies default to a 16 MiB quota; the in-process server
instead streams request bodies into its pipeline without a total-byte quota.

SignalR Long Polling may be an option for other custom-scheme backends, but
validate it with the application's handler: the callback is synchronous, and
waiting for a long poll can block the browser/native callback thread. For
push-style application events, use InfiniFrame web messaging. The network-backed
[Web Server integration](getting-started.md#option-3-web-server) remains an
alternative when a real local HTTP/WebSocket endpoint is appropriate.

## Navigation Result

`NavigationResult` provides information about the outcome of a navigation operation:

```csharp
public record NavigationResult(
    ulong OperationId,
    NavigationStatus Status,
    Uri? Uri,
    int NativeErrorCode,
    string? FailureReason
);
```

### NavigationStatus

| Value | Description |
|-------|-------------|
| `Succeeded` | Navigation completed successfully |
| `Failed` | Navigation failed (check `FailureReason`) |
| `Superseded` | A new navigation replaced this one before it completed |
| `WindowClosed` | The window was closed during navigation |

## See Also

- [JavaScript Interop](javascript-interop.md) Two-way C#/JS messaging
- [Window Features Architecture](window-features-architecture.md) How the feature system works
- [Core Window Guide](core-window.md) Builder API and feature overview

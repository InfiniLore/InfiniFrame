# JavaScript Interop Guide

InfiniFrame provides two layers of JS interop:

1. **Web messaging**: a versioned message channel between C# and the page's JavaScript
2. **InfiniFrame.Js**: Blazor-specific utilities for pointer capture and built-in window management message handlers

For executing arbitrary JavaScript from C# (as opposed to messaging), see the [JavaScript Execution feature](javascript-execution-feature.md). For an overview of the feature system, see [Window Features Architecture](window-features-architecture.md).

## Contents

- [Web Messaging](#web-messaging)
- [Public transport and handler behavior](#public-transport-and-handler-behavior)
- [InfiniFrame.Js](#infiniframejs)
- [Built-in JavaScript Message Handlers](#built-in-javascript-message-handlers)
- [Exchanging Structured Data](#exchanging-structured-data)

## Web Messaging

The messaging channel works the same way regardless of whether you are using plain HTML, a Blazor app, or an ASP.NET Core server.
Use this JavaScript API as the primary send path:

```js
window.infiniframe.host.postData({ id: "my:event", command: "Post", data: { value: 1 }, version: 2 });
```

Messages are validated against a versioned envelope contract:

```json
{ "id": "<non-empty string>", "command": "Post|Get", "version": 2, "data": "<optional payload>", "requestId": "<optional string>", "channel": "<optional metadata>" }
```

`id`, `command`, and `version` are required. `version` must be the integer `2`;
`command` must be `"Post"` or `"Get"`. `data` is optional and carries the handler
payload. `requestId` is optional and correlates Get responses. Handler routing uses
`id` and `command`; `channel` does not replace either routing field. Arbitrary values
posted directly to the underlying WebView API are not routed as application messages.

Legacy `id;payload` messaging is out of support. The v2 JSON envelope is the only
supported application-message protocol.

### Public transport and handler behavior

Use the cross-platform bridge (`window.infiniframe.host.postData`) to send application
messages. Pass an envelope object, or a string containing the serialized v2 envelope:

```js
window.infiniframe.host.postData({
    id: "save",
    command: "Post",
    version: 2,
    data: { name: "Ada" }
});

// Equivalent serialized-envelope form:
window.infiniframe.host.postData(
    JSON.stringify({ id: "save", command: "Post", version: 2, data: { name: "Ada" } })
);
```

Calling a platform API such as `chrome.webview.postMessage(...)` directly is not a
supported public contract. It is WebView2-specific and bypasses InfiniFrame's portable
bridge. An arbitrary raw string such as `chrome.webview.postMessage("text")` is not an
application message and will not reach an ID-specific handler. The `postData(string)`
form is for a serialized envelope (and internal Blazor transport), not an unwrapped
application payload.

Handlers have distinct roles:

- `RegisterWebMessagePostHandler(id, handler)` handles a validated v2 envelope whose
  `command` is `"Post"` and whose `id` matches. The handler receives only `data`: string
  values remain strings, structured values arrive as JSON text, and missing/null data
  arrives as null.
- `RegisterWebMessageGetHandler(id, handler)` handles matching `"Get"` envelopes and
  returns the response through the request/response transport.
- `RegisterWebMessageReceivedHandler(handler)` is a pass-through event used by the Blazor
  WebView integration for its internal `__bwv:` transport. It receives that original
  message string; it is **not** a general raw-WebView handler and is not invoked for
  ordinary Post/Get envelopes or malformed input.

For application messages (apart from Blazor's separately routed `__bwv:` transport),
malformed JSON, non-envelope strings, missing/invalid required fields, unsupported
versions or commands, and messages larger than the configured per-window limit are
rejected before application handlers run. On the managed JS-to-host path, the parser
logs a warning for rejected envelopes (empty/whitespace input is debug-logged) and drops
them; no handler is invoked and no Post error response is generated. Some native adapters
discard empty or non-string WebView payloads before managed parsing, so those may
produce no managed log.

The default per-window limit is 16 MiB. Configure a different limit on the window
builder, from 128 KiB through 64 MiB:

```csharp
var window = InfiniFrameWindowBuilder.Create()
    .SetMaxWebMessageSizeBytes(8 * 1024 * 1024)
    .Build();
```

The limit is measured in UTF-8 bytes over the **complete serialized message**, including
envelope metadata and payload—not just the `data` field. Oversized C# sends throw an
`ArgumentOutOfRangeException`; oversized JavaScript bridge sends throw a `RangeError`.
The effective value is sent to JavaScript with the window-ready acknowledgement, so
wait for `window.infiniframe.host`'s messaging-ready handshake before relying on a
custom value.

The bridge transparently splits messages into 64 KiB data chunks when needed and
reassembles them before normal message routing. Each encoded native frame is kept below
96 KiB. This avoids relying on the larger, platform-specific single-message limits:
WebView2 has historically imposed a roughly 1 MiB page-to-host limit, while limits in
the opposite direction and on WebKit-based adapters vary by runtime. Chunking applies
in both directions when using InfiniFrame's bridge; calling a platform WebView API
directly bypasses that protection. Native send failures are reported through the
platform diagnostics/logging. Blazor's internal `__bwv:` transport remains separately
routed.

### Sending from C# to JavaScript

```csharp
window.SendWebMessage("hello from C#");
await window.SendWebMessageAsync("async hello");
```

In the browser:

```js
window.infiniframe.host.receiveCallback(function(message) {
    console.log("Received from C#:", message);
});
```

`receiveCallback` is the raw host-to-page subscription API. Every registered
callback receives the complete message string after InfiniFrame reassembles any
transport chunks; intermediate chunk frames are not exposed. Multiple
callbacks may subscribe, and the registration currently lasts for the page
lifetime (there is no public unsubscribe API).

Raw non-envelope strings are still delivered to `receiveCallback` subscribers.
InfiniFrame's built-in named-message router separately accepts only valid
versioned envelopes, so it silently ignores non-envelope or malformed messages
without invoking a named handler. This is the host-to-page behavior; the
JavaScript-to-host validation and logging behavior is described above.

### Raw text messages

Use the raw-text APIs when an application already owns its message format and
does not want InfiniFrame to wrap the payload in a JSON envelope:

```js
window.infiniframe.host.postText(
    'ck:http\n{"method":"POST"}\n{"value":42}'
);
```

Register a raw handler in C#:

```csharp
window.RegisterRawWebMessageReceivedHandler((window, message, origin) => {
    // Parse the application-defined header and payload here.
});
```

The reverse direction uses `SendWebMessageText`; the page receives the complete
text through `receiveCallback`:

```csharp
window.SendWebMessageText("ck:http\n{\"status\":200}\n{\"value\":42}");
```

These APIs preserve the text payload without base64 encoding or envelope
wrapping. InfiniFrame may divide large messages into bounded transport frames;
frames are reassembled before delivery, and the configured per-window message
size limit still applies. `postData` and `SendWebMessage` retain their existing
envelope/routing behavior.

### Binary messages

Use the separate byte APIs for arbitrary bytes, including embedded NULs and
invalid UTF-8. They use a length-aware native callback/ABI and platform byte
objects; payload bytes are not sent through the string-message transport:

```js
const unsubscribe = window.infiniframe.host.receiveBytesCallback((bytes) => {
    console.log("Bytes from C#:", bytes); // Uint8Array
});
await window.infiniframe.host.postBytes(new Uint8Array([0x00, 0xff, 0xc3, 0x28]));
```

```csharp
window.RegisterBinaryWebMessageReceivedHandler((window, bytes, origin) => {
    // bytes is an owned byte[] and may be retained by the application.
});
window.SendWebMessageBytes(new byte[] { 0x00, 0xff, 0xc3, 0x28 });
await window.SendWebMessageBytesAsync(payload, cancellationToken);
```

The native ABI carries a byte pointer and explicit length. Async C# submission
copies caller memory before dispatch; JS snapshots the input view. C# outbound
sends are limited to four concurrent submissions and aggregate reserved payload
memory. Binary callbacks are separate from raw string callbacks and named
envelope handlers.

#### Adapter capability

| Adapter | Page → host | Host → page | Policy |
| --- | --- | --- | --- |
| WebView2 | `FileSystemFileHandle` additional-object handshake | `FileSystemFileHandle` additional-object message | Native file handles; requires WebView2 runtime support for environment interface 14 and webview interface 23 |
| WKWebView | Property-list byte array | `callAsyncJavaScript` object arguments on macOS 11+ (1-MiB maximum) | Native object arguments; older macOS reports unsupported |
| WebKitGTK 6.0 | JavaScriptCore `ArrayBuffer`/typed-array data | JavaScriptCore argument-based dispatch | Native typed-array data |

WebKitGTK requires version 2.40 or newer for argument-based JavaScript dispatch.
WebView2 file-handle transfers require a secure, non-opaque page origin and a
runtime that exposes the required filesystem-handle and additional-object APIs;
unsupported runtimes reject the transfer rather than moving its bytes over text.
WebView2 stages payloads in short-lived files under the current user's private
profile directory (outside `AppData`, whose filesystem reads are restricted by
some WebView2 runtimes) and removes them after transfer or window teardown.
WKWebView only accepts property-list values across its message and script
argument APIs, so it uses numeric byte arrays rather than a byte-buffer object
and limits each payload to 1 MiB. On macOS versions before 11, C# host-to-page
byte sends return an explicit unsupported status instead of sending bytes
through `SendWebMessageText`. WebSocket tunnel binary frames remain on their
existing documented `postText`/base64 path.

To compare legacy nested-envelope framing with raw-text framing, run
`npm run bench:raw-messaging` from `src/InfiniFrame.Js`. It reports frame count,
UTF-8 wire bytes, and average JavaScript create/reassemble time for representative
64 KiB, 1 MiB, and 8 MiB request payloads. The .NET host-side counterpart runs as
`RawMessageFramingBenchmarkTests` in the `InfiniTests.InfiniFrame.Js` suite and
reports framing and reassembly times for the same payload sizes. These timings
are diagnostic and machine-dependent; the benchmark also verifies byte-for-byte
reassembly and reports the transport size difference.

To measure the envelope router's non-envelope fast path, run
`npm run bench:envelope-router` from `src/InfiniFrame.Js`. It compares per-message
routing time and the UTF-8 byte-array allocation avoided for 1 MiB and 8 MiB raw
messages. The routed result is checked to remain unchanged; benchmark timings are
informational rather than pass/fail thresholds.

On Linux, this dispatch path requires WebKitGTK 2.40 or newer (the supported
WebKitGTK 6.0 development package satisfies this requirement). WKWebView uses
argument-based dispatch on macOS 11 and newer; macOS 10.15 remains supported
through the existing JSON-escaped evaluation fallback.

### Sending from JavaScript to C#

```js
window.infiniframe.host.postData({ id: "action", command: "Post", data: 42, version: 2 });
```

Register a named Post handler in C#:

```csharp
using InfiniFrame;
using InfiniFrame.Application;
using System.Text.Json;

var builder = InfiniFrameApplication.CreateBuilder(args)
    .WithWindow("main", window => window.RegisterWebMessagePostHandler("action", (window, payload) => {
        var message = JsonSerializer.Deserialize<MyMessage>(payload!);
        // handle the "action" envelope's data
    }));
```

### Named message handlers

Instead of parsing all messages in one handler, register named handlers through `IInfiniFrameWindowMessageHandlers`:

```csharp
// At build time, via the builder
var window = InfiniFrameWindowBuilder.Create()
    ...
    .Build();

window.MessageHandlers.RegisterMessageHandler("ping", (window, _) => {
    window.SendWebMessage("pong");
});

window.MessageHandlers.RegisterMessageHandler("set-title", (window, title) => {
    // handle title change; title is the parsed envelope data
});
```

```js
window.infiniframe.host.postData({ id: "ping", command: "Post", data: null, version: 2 });
window.infiniframe.host.postData({ id: "set-title", command: "Post", data: "New Title", version: 2 });
```

## InfiniFrame.Js

`InfiniLore.InfiniFrame.Js` provides Blazor-specific interop and registers built-in message handlers for window management from JavaScript.

### Installation

```bash
dotnet add package InfiniLore.InfiniFrame.Js
```

This package is automatically included by `InfiniLore.InfiniFrame.BlazorWebView`.

### DI Registration

The Blazor WebView integration registers this service automatically. For a standalone Blazor host, register it in the application service collection.

```csharp
services.AddInfiniFrameJs();
```

### IInfiniFrameJs

`IInfiniFrameJs` exposes pointer capture methods for Blazor components:

```csharp
public interface IInfiniFrameJs {
    Task SetPointerCaptureAsync(ElementReference element, long pointerId, CancellationToken ct);
    Task ReleasePointerCaptureAsync(ElementReference element, long pointerId, CancellationToken ct);
}
```

These wrap the browser's `element.setPointerCapture(pointerId)` / `element.releasePointerCapture(pointerId)` APIs, which are necessary for reliable drag interactions. The pointer capture keeps events flowing to the element even after the pointer leaves it.

```razor
@using InfiniFrame.Blazor
@inject IInfiniFrameJs InfiniJs

<div @ref="handle"
     @onpointerdown="StartDrag"
     @onpointerup="EndDrag">
    Drag me
</div>

@code {
    ElementReference handle;

    async Task StartDrag(PointerEventArgs e) {
        await InfiniJs.SetPointerCaptureAsync(handle, e.PointerId, default);
    }

    async Task EndDrag(PointerEventArgs e) {
        await InfiniJs.ReleasePointerCaptureAsync(handle, e.PointerId, default);
    }
}
```

## Built-in JavaScript Message Handlers

`InfiniFrame.Js` registers several message handlers that the client-side `InfiniFrame.js` script uses to control the native window from JavaScript.

### Including the script

```html
<script src="_content/InfiniLore.InfiniFrame.Js/InfiniFrame.js"></script>
```

### Available handlers

| Handler ID                       | Triggered by     | What it does                                             |
|----------------------------------|------------------|----------------------------------------------------------|
| `__infiniframe:window:minimize`  | `InfiniFrame.js` | Minimize the window                                      |
| `__infiniframe:window:maximize`  | `InfiniFrame.js` | Maximize the window                                      |
| `__infiniframe:window:close`     | `InfiniFrame.js` | Close the window                                         |
| `__infiniframe:fullscreen:enter` | `InfiniFrame.js` | Enter fullscreen                                         |
| `__infiniframe:fullscreen:exit`  | `InfiniFrame.js` | Exit fullscreen                                          |
| `__infiniframe:title:change`     | `InfiniFrame.js` | Update the native window title                           |
| `__infiniframe:open:external`    | `InfiniFrame.js` | Open links with `target="_blank"` in the default browser |

See [Custom Window Chrome](custom-window-chrome.md) for examples of application-defined window controls.

### Sending a window management message from custom JavaScript

All messages follow a versioned JSON envelope:

```js
window.infiniframe.host.postData({ id: "__infiniframe:window:minimize", command: "Post", data: null, version: 2 });
window.infiniframe.host.postData({ id: "__infiniframe:window:maximize", command: "Post", data: null, version: 2 });
window.infiniframe.host.postData({ id: "__infiniframe:window:close", command: "Post", data: null, version: 2 });
```

```js
// Title data is the new title string
window.infiniframe.host.postData({ id: "__infiniframe:title:change", command: "Post", data: "New Window Title", version: 2 });
```

```js
window.infiniframe.host.postData({ id: "__infiniframe:fullscreen:enter", command: "Post", data: null, version: 2 });
window.infiniframe.host.postData({ id: "__infiniframe:fullscreen:exit", command: "Post", data: null, version: 2 });
```

When using `InfiniFrame.js`, you can go through its API instead:

```js
window.infiniframe.messaging.sendMessageToHost("__infiniframe:window:minimize");
window.infiniframe.messaging.sendMessageToHost("__infiniframe:title:change", "New Title");
```

## Exchanging Structured Data

The message channel uses a JSON envelope, so structured data can be placed directly in `data`.

**C# to JS:**

```csharp
window.SendWebMessage(JsonSerializer.Serialize(new {
    id = "update",
    command = "Post",
    data = new { count = 42 },
    version = 2
}));
```

```js
window.infiniframe.host.receiveCallback(function(raw) {
    const envelope = JSON.parse(raw);
    if (envelope.id === "update") {
        updateUI(envelope.data.count);
    }
});
```

**JS to C#:**

```js
window.infiniframe.host.postData({
    id: "log",
    command: "Post",
    data: { message: "hello" },
    version: 2
});
```

```csharp
window.MessageHandlers.RegisterMessageHandler("log", (_, payload) => {
    using var doc = JsonDocument.Parse(payload!);
    string? message = doc.RootElement.GetProperty("message").GetString();
    Console.WriteLine(message);
});
```

## Examples

- `InfiniFrameExample.WebApp.Vue` (`examples/InfiniFrameExample.WebApp.Vue`) - registers all built-in message handlers for window management, fullscreen, title change, and external links
- `InfiniFrameExample.WebApp.React` (`examples/InfiniFrameExample.WebApp.React`) - custom scheme handler returning dynamic JavaScript, and a two-way messaging round-trip

## See Also

- [JavaScript Execution Feature](javascript-execution-feature.md) Execute arbitrary JS from C#
- [Window Features Architecture](window-features-architecture.md) How the feature system works
- [Core Window Guide](core-window.md) Builder API and feature overview

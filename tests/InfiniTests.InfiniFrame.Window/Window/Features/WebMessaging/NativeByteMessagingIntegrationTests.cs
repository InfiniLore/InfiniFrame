// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using InfiniFrame;

namespace InfiniTests.InfiniFrame.Window.Features.WebMessaging;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class NativeByteMessagingIntegrationTests {
    [Test]
    [NotInParallelInfiniTests]
    [DefaultTimeout(30_000)]
    public async Task NativeByteTransport_RoundTripsArbitraryAndEmptyPayloads(CancellationToken ct) {
        var pageReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hostPayloadAcks = new ConcurrentQueue<BytePayloadSummary>();
        var hostPayloadsAcknowledged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hostByteEvents = new ConcurrentQueue<ByteEventSummary>();
        var hostByteEventsReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pageBytePostError = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var receivedPagePayloads = new ConcurrentQueue<byte[]>();
        var pagePayloadsReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        const string page = """
                <!doctype html>
                <meta charset="utf-8">
                <script>
                if (window.chrome?.webview?.addEventListener) {
                    window.chrome.webview.addEventListener("message", async event => {
                        if (event.data?.__infiniframeNativeBytes === true && event.data.direction === "toPage") {
                            let fileSize = -1;
                            let fileError = "";
                            try {
                                fileSize = (await event.additionalObjects?.[0]?.getFile())?.size ?? -1;
                            } catch (error) {
                                fileError = String(error);
                            }
                            window.infiniframe.host.postData({
                                id: "native-byte-host-event",
                                command: "Post",
                                version: 2,
                                data: {
                                    direction: event.data.direction,
                                    length: event.data.length,
                                    additionalObjects: event.additionalObjects?.length ?? -1,
                                    fileSize,
                                    fileError
                                }
                            });
                        }
                    });
                }
                window.infiniframe.host.receiveBytesCallback(bytes => {
                    window.infiniframe.host.postData({
                        id: "native-byte-host-ack",
                        command: "Post",
                        version: 2,
                        data: {
                            length: bytes.length,
                            sum: bytes.reduce((total, byte) => total + byte, 0)
                        }
                    });
                });
                window.infiniframe.host.postData({
                    id: "native-byte-page-ready",
                    command: "Post",
                    version: 2,
                    data: true
                });
                (async () => {
                    try {
                        await window.infiniframe.host.postBytes(
                            Uint8Array.from({ length: 120000 }, (_, index) => index & 0xff)
                        );
                        await window.infiniframe.host.postBytes(new Uint8Array());
                    } catch (error) {
                        window.infiniframe.host.postData({
                            id: "native-byte-post-error",
                            command: "Post",
                            version: 2,
                            data: String(error)
                        });
                    }
                })();
                </script>
                """;

        using var windowUtility = InfiniFrameTestWindow.Create(builder: builder => {
            if (OperatingSystem.IsWindows()) {
                builder
                    .SetStartPageUrl("app://localhost/")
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
                                : new CustomSchemeResponse { StatusCode = 404, Body = Stream.Null }
                    );
            } else {
                // WKWebView and WebKitGTK have native byte routes that do not require a secure origin.
                builder.SetStartPageContent(page);
            }
            builder.RegisterWebMessagePostHandler("native-byte-page-ready", handler: (_, _) => pageReady.TrySetResult());
            builder.RegisterWebMessagePostHandler("native-byte-host-ack", handler: (_, payload) => {
                if (payload is null) return;
                BytePayloadSummary? summary = JsonSerializer.Deserialize<BytePayloadSummary>(
                    payload,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
                );
                if (summary is null) return;

                hostPayloadAcks.Enqueue(summary);
                if (hostPayloadAcks.Count == 2)
                    hostPayloadsAcknowledged.TrySetResult();
            });
            builder.RegisterWebMessagePostHandler("native-byte-host-event", handler: (_, payload) => {
                if (payload is null) return;
                ByteEventSummary? summary = JsonSerializer.Deserialize<ByteEventSummary>(
                    payload,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
                );
                if (summary is null) return;
                hostByteEvents.Enqueue(summary);
                if (hostByteEvents.Count == 2)
                    hostByteEventsReceived.TrySetResult();
            });
            builder.RegisterWebMessagePostHandler("native-byte-post-error", handler: (_, payload) => {
                if (payload is not null)
                    pageBytePostError.TrySetResult(payload);
            });
            builder.RegisterBinaryWebMessageReceivedHandler((_, bytes, _) => {
                receivedPagePayloads.Enqueue(bytes);
                if (receivedPagePayloads.Count == 2)
                    pagePayloadsReceived.TrySetResult();
            });
        }, ct);

        IInfiniFrameWindow window = windowUtility.Window;
        await window.WaitForReadyAsync(ct);
        await pageReady.Task.WaitAsync(ct);

        byte[] expected = Enumerable.Range(0, 120_000).Select(static value => (byte)value).ToArray();
        Task pagePayloadResult = await Task.WhenAny(pagePayloadsReceived.Task, pageBytePostError.Task).WaitAsync(ct);
        if (pagePayloadResult == pageBytePostError.Task)
            throw new InvalidOperationException($"Page native byte transport failed: {await pageBytePostError.Task}");
        await pagePayloadsReceived.Task.ConfigureAwait(false);
        byte[][] pagePayloads = receivedPagePayloads.OrderBy(static payload => payload.Length).ToArray();
        await Assert.That(pagePayloads.Length).IsEqualTo(2);
        await Assert.That(pagePayloads[0]).IsEmpty();
        await Assert.That(pagePayloads[1]).IsEquivalentTo(expected);

        await window.SendWebMessageBytesAsync(expected, ct);
        await window.SendWebMessageBytesAsync(ReadOnlyMemory<byte>.Empty, ct);
        if (OperatingSystem.IsWindows())
            await hostByteEventsReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await hostPayloadsAcknowledged.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        BytePayloadSummary[] hostPayloads = hostPayloadAcks.OrderBy(static summary => summary.Length).ToArray();
        await Assert.That(hostPayloads.Length).IsEqualTo(2);
        await Assert.That(hostPayloads[0].Length).IsEqualTo(0);
        await Assert.That(hostPayloads[0].Sum).IsEqualTo(0);
        await Assert.That(hostPayloads[1].Length).IsEqualTo(expected.Length);
        await Assert.That(hostPayloads[1].Sum).IsEqualTo(expected.Sum(static value => value));
        if (OperatingSystem.IsWindows()) {
            await Assert.That(hostByteEvents.Count).IsEqualTo(2);
            await Assert.That(hostByteEvents.All(static message =>
                message.Direction == "toPage"
                && message.AdditionalObjects == 1
                && message.FileSize == message.Length
                && message.FileError.Length == 0
            )).IsTrue();
        }
    }

    private sealed record BytePayloadSummary(int Length, long Sum);
    private sealed record ByteEventSummary(
        string Direction,
        int Length,
        int AdditionalObjects,
        int FileSize,
        string FileError
    );
}

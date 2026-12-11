// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using InfiniFrame;
using InfiniFrame.Js.Interop;
using InfiniFrame.NativeBridge;
using InfiniFrame.NativeBridge.NativeHandles;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[NotInParallelInfiniTests]
public class WebKitJavaScriptDispatchIntegrationTests {
    private const string ArgumentDispatchBody = "window.__infiniframe_dispatch(message);";
    private const string BenchmarkDispatchCommand = "__infiniframe:dispatch-benchmark";

    [Test]
    [DefaultTimeout(30_000)]
    public async Task HostMessages_ArriveAsArgumentsWithoutChangingPageWorldOrPayload(CancellationToken ct = default) {
        if (OperatingSystem.IsWindows())
            return;

        // Arrange
        var pageReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingResults = new ConcurrentDictionary<string, TaskCompletionSource<string?>>(
            StringComparer.Ordinal
        );
        var observedResults = new ConcurrentQueue<string?>();
        var dispatchBenchmark = new TaskCompletionSource<string?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        const string page = """
            <!doctype html>
            <meta charset="utf-8">
            <script>
            window.infiniframe.host.receiveCallback(value => {
                if (value === "__infiniframe:dispatch-benchmark") {
                    const dispatch = () => {};
                    const payload = "\u0001".repeat(64 * 1024);
                    const legacySource = `__infiniframe_dispatch(${JSON.stringify(payload)});`;
                    const argumentBody = "window.__infiniframe_dispatch(message);";
                    const iterations = 100;
                    const measureCompile = (createFunction, invoke) => {
                        const started = performance.now();
                        for (let index = 0; index < iterations; index++) {
                            const compiled = createFunction();
                            invoke(compiled);
                        }
                        return performance.now() - started;
                    };
                    const legacyCompileMs = measureCompile(
                        () => new Function("__infiniframe_dispatch", legacySource),
                        compiled => compiled(dispatch)
                    );
                    const argumentCompileMs = measureCompile(
                        () => new Function("window", "message", argumentBody),
                        compiled => compiled({ __infiniframe_dispatch: dispatch }, payload)
                    );
                    window.webkit.messageHandlers.infiniFrameInterop.postMessage(JSON.stringify({
                        id: "dispatch-benchmark",
                        command: "Post",
                        version: 2,
                        data: JSON.stringify({
                            iterations,
                            payloadBytes: new TextEncoder().encode(payload).length,
                            legacySourceBytes: new TextEncoder().encode(legacySource).length,
                            argumentBodyBytes: new TextEncoder().encode(argumentBody).length,
                            legacyCompileMs,
                            argumentCompileMs
                        })
                    }));
                    return;
                }

                let hash = 2166136261;
                for (let index = 0; index < value.length; index++) {
                    hash ^= value.charCodeAt(index);
                    hash = Math.imul(hash, 16777619);
                }
                window.webkit.messageHandlers.infiniFrameInterop.postMessage(JSON.stringify({
                    id: "dispatch-result",
                    command: "Post",
                    version: 2,
                    data: `${value.length}:${hash >>> 0}`
                }));
            });
            window.webkit.messageHandlers.infiniFrameInterop.postMessage(JSON.stringify({
                id: "dispatch-ready",
                command: "Post",
                version: 2,
                data: true
            }));
            </script>
            """;

        using var testWindow = InfiniFrameTestWindow.Create(builder => {
            builder
                .SetStartPageContent(page)
                .RegisterWebMessagePostHandler("dispatch-ready", (_, _) => pageReady.TrySetResult());
            builder.RegisterWebMessagePostHandler("dispatch-result", (_, payload) => {
                observedResults.Enqueue(payload);
                if (payload is not null && pendingResults.TryRemove(
                        payload,
                        out TaskCompletionSource<string?>? completion
                    ))
                    completion.TrySetResult(payload);
            });
            builder.RegisterWebMessagePostHandler(
                "dispatch-benchmark",
                (_, payload) => dispatchBenchmark.TrySetResult(payload)
            );
        }, ct);
        IInfiniFrameWindow window = testWindow.Window;
        await window.WaitForReadyAsync(ct);
        await pageReady.Task.WaitAsync(ct);

        string controlAndUnicodeMessage = "quote:\" slash:\\ newline:\n tab:\t control:\u0001 accent:é CJK:漢字 emoji:🙂";
        string largeControlMessage = new('\u0001', 1024 * 1024);
        string envelopeMessage = """{"id":"dispatch-test","command":"Post","version":2,"data":"quote:\" newline:\n unicode:雪🙂"}""";
        string chunkFrame = " "
            + InteropMessageChunkProtocol.CreateFrames(new string('x', 128 * 1024))[0];
        string[] messages = [controlAndUnicodeMessage, envelopeMessage, chunkFrame, largeControlMessage];

        // The old generated source escaped each U+0001 as six JavaScript source characters.
        // The new JavaScript body is constant-size; the payload is supplied separately as an argument.
        string benchmarkPayload = new('\u0001', 64 * 1024);
        string legacyScript = "__infiniframe_dispatch(\""
            + benchmarkPayload.Replace("\u0001", "\\u0001", StringComparison.Ordinal)
            + "\")";
        int legacyScriptBytes = Encoding.UTF8.GetByteCount(legacyScript);
        int argumentScriptBytes = Encoding.UTF8.GetByteCount(ArgumentDispatchBody);
        Console.WriteLine(
            $"WebKit dispatch source-size measurement: 64 KiB controls => legacy={legacyScriptBytes:N0} bytes, "
            + $"argument-body={argumentScriptBytes:N0} bytes (payload passed separately)."
        );

        // Act
        TaskCompletionSource<string?>[] receivedMessages = messages
            .Select(message => {
                var completion = new TaskCompletionSource<string?>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                string fingerprint = CreateFingerprint(message);
                if (!pendingResults.TryAdd(fingerprint, completion))
                    throw new InvalidOperationException("The dispatch test messages must have unique fingerprints.");
                return completion;
            })
            .ToArray();

        var dispatchResults = new InfiniFrameDispatchResult[messages.Length];
        for (int index = 0; index < messages.Length; index++) {
            string message = messages[index];
            dispatchResults[index] = await window.DispatchAsync(
                callback: () => {
                    using NativeHandleLease lease = window.AcquireNativeHandle();
                    InfiniFrameNativeInteropStatus status = InfiniFrameNative.SendWebMessage(lease.Handle, message);
                    if (status != InfiniFrameNativeInteropStatus.Success)
                        throw new InfiniFrameNativeInteropException(
                            InfiniFrameNative.GetLastErrorMessage() ?? "Could not dispatch the WebKit test message."
                        );
                },
                cancellationToken: ct
            );
        }

        // Assert
        try {
            await Task.WhenAll(receivedMessages.Select(static completion => completion.Task))
                .WaitAsync(TimeSpan.FromSeconds(5), ct);
        }
        catch (TimeoutException exception) {
            throw new InvalidOperationException(
                $"Timed out waiting for dispatch replies. Observed: {string.Join(", ", observedResults)}",
                exception
            );
        }

        for (int index = 0; index < messages.Length; index++) {
            string? observedFingerprint = await receivedMessages[index].Task;
            await Assert.That(dispatchResults[index]).IsEqualTo(InfiniFrameDispatchResult.Completed);
            await Assert.That(observedFingerprint).IsEqualTo(CreateFingerprint(messages[index]));
        }
        await Assert.That(legacyScriptBytes).IsGreaterThan(argumentScriptBytes);

        // Measure the JavaScript compilation cost of the old payload-interpolated source
        // against the constant argument-based body used by the native WebKit adapters.
        // The timing is diagnostic only; runtime noise must not make this integration test flaky.
        window.SendWebMessage(BenchmarkDispatchCommand);
        string? benchmarkJson = await dispatchBenchmark.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await Assert.That(benchmarkJson).IsNotNull();
        using JsonDocument benchmark = JsonDocument.Parse(benchmarkJson!);
        JsonElement benchmarkData = benchmark.RootElement;
        await Assert.That(benchmarkData.GetProperty("payloadBytes").GetInt32()).IsEqualTo(64 * 1024);
        await Assert.That(benchmarkData.GetProperty("legacySourceBytes").GetInt32())
            .IsGreaterThan(benchmarkData.GetProperty("argumentBodyBytes").GetInt32());
        Console.WriteLine(
            "WebKit JavaScript compilation measurement: "
            + $"payload={benchmarkData.GetProperty("payloadBytes").GetInt32():N0} bytes, "
            + $"legacy-source={benchmarkData.GetProperty("legacySourceBytes").GetInt32():N0} bytes, "
            + $"argument-body={benchmarkData.GetProperty("argumentBodyBytes").GetInt32():N0} bytes, "
            + $"legacy={benchmarkData.GetProperty("legacyCompileMs").GetDouble():F2} ms, "
            + $"argument={benchmarkData.GetProperty("argumentCompileMs").GetDouble():F2} ms "
            + $"for {benchmarkData.GetProperty("iterations").GetInt32()} compilations."
        );
    }

    private static string CreateFingerprint(string message) {
        uint hash = 2166136261;
        foreach (char character in message) {
            hash ^= character;
            hash = unchecked(hash * 16777619);
        }

        return $"{message.Length}:{hash.ToString(CultureInfo.InvariantCulture)}";
    }
}

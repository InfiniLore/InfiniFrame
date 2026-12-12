// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using InfiniFrame;
using InfiniTests.Substitutes;

namespace InfiniTests.InfiniFrame.Window.Features.WebMessaging;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class SendWebMessageAsyncTests {
    [Test]
    public async Task AtWindowStage_DirectAssignment(CancellationToken ct) {
        // Arrange
        var windowUtility = new RecordingInfiniFrameWindowSubstitute();
        IInfiniFrameWindow window = windowUtility.Window;
        const string message = "test-async-message-direct";

        // Act
        await window.Features.WebMessaging.SendWebMessageAsync(message, ct);
        IReadOnlyList<string> sentMessages = windowUtility.GetSentMessagesSnapshot();

        // Assert
        await Assert.That(sentMessages.Count).IsEqualTo(1);
        await Assert.That(sentMessages[0]).IsEqualTo(message);
    }

    [Test]
    public async Task AtWindowStage_ExtensionAssignment(CancellationToken ct) {
        // Arrange
        var windowUtility = new RecordingInfiniFrameWindowSubstitute();
        IInfiniFrameWindow window = windowUtility.Window;
        const string message = "test-async-message-extension";

        // Act
        await window.SendWebMessageAsync(message, ct);
        IReadOnlyList<string> sentMessages = windowUtility.GetSentMessagesSnapshot();

        // Assert
        await Assert.That(sentMessages.Count).IsEqualTo(1);
        await Assert.That(sentMessages[0]).IsEqualTo(message);
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task AtWindowStage_CanceledToken_ReturnsCanceled(CancellationToken ct) {
        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(ct);
        IInfiniFrameWindow window = windowUtility.Window;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act + Assert
        await Assert.ThrowsAsync<TaskCanceledException>(async () => {
            await window.Features.WebMessaging.SendWebMessageAsync("noop", cts.Token);
        });
        await Assert.ThrowsAsync<TaskCanceledException>(async () => {
            await window.SendWebMessageAsync("noop", cts.Token);
        });
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task AtWindowStage_CancellationWinsOverClosedWindow(CancellationToken ct) {
        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(ct);
        IInfiniFrameWindow window = windowUtility.Window;
        using var cts = new CancellationTokenSource();

        // Act
        window.Close();
        cts.Cancel();

        // Assert
        await Assert.ThrowsAsync<TaskCanceledException>(async () =>
            await window.Features.WebMessaging.SendWebMessageAsync("must-not-dispatch", cts.Token));
    }

    [Test]
    [NotInParallelInfiniTests]
    [DefaultTimeout(30_000)]
    public async Task AtWindowStage_ConcurrentSends_CompleteBeforeNativeClose(CancellationToken ct) {
        // Arrange
        const int messageCount = 64;
        var pageReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receivedMessages = new ConcurrentDictionary<string, TaskCompletionSource>(
            StringComparer.Ordinal
        );
        string[] messages = [.. Enumerable.Range(0, messageCount).Select(index => $"message-{index}")];
        foreach (string message in messages) {
            if (!receivedMessages.TryAdd(
                    message,
                    new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
                ))
                throw new InvalidOperationException("The concurrent send test messages must be unique.");
        }

        using var windowUtility = InfiniFrameTestWindow.Create(builder => {
            builder
                .SetStartPageContent(
                    """
                    <!doctype html>
                    <meta charset="utf-8">
                    <script>
                    window.infiniframe.host.receiveCallback(message => {
                        // Ack on the next task turn, after the native argument-based
                        // evaluation has returned from __infiniframe_dispatch.
                        window.setTimeout(() => {
                            window.infiniframe.host.postData({
                                id: "send-ack",
                                command: "Post",
                                version: 2,
                                data: message
                            });
                        });
                    });
                    window.infiniframe.host.postData({
                        id: "send-ready",
                        command: "Post",
                        version: 2,
                        data: true
                    });
                    </script>
                    """
                )
                .RegisterWebMessagePostHandler("send-ready", (_, _) => pageReady.TrySetResult());
            builder.RegisterWebMessagePostHandler("send-ack", (_, payload) => {
                if (payload is not null && receivedMessages.TryRemove(
                        payload,
                        out TaskCompletionSource? completion
                    ))
                    completion.TrySetResult();
            });
        }, ct);
        IInfiniFrameWindow window = windowUtility.Window;
        await window.WaitForReadyAsync(ct);
        await pageReady.Task.WaitAsync(ct);
        Task[] acknowledgements = receivedMessages.Values
            .Select(static completion => completion.Task)
            .ToArray();

        // Act
        await Task.WhenAll(messages
            .Select(message => window.Features.WebMessaging.SendWebMessageAsync(message, ct).AsTask()));
        await Task.WhenAll(acknowledgements)
            .WaitAsync(TimeSpan.FromSeconds(5), ct);

        // Assert
        await Assert.That(window.IsClosedOrClosing()).IsFalse();
    }
}

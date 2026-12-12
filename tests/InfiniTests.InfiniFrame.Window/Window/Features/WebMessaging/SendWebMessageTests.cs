// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text;
using InfiniFrame;
using InfiniFrame.Js.Interop;
using InfiniFrame.Window.Features.WebMessaging;
using InfiniTests.Substitutes;
using Microsoft.Extensions.Logging.Abstractions;

namespace InfiniTests.InfiniFrame.Window.Features.WebMessaging;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class SendWebMessageTests {
    [Test]
    public async Task AtWindowStage_DirectAssignment(CancellationToken ct) {
        // Arrange
        var windowUtility = new RecordingInfiniFrameWindowSubstitute();
        IInfiniFrameWindow window = windowUtility.Window;
        const string message = "test-message-direct";

        // Act
        window.Features.WebMessaging.SendWebMessage(message);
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
        const string message = "test-message-extension";

        // Act
        window.SendWebMessage(message);
        IReadOnlyList<string> sentMessages = windowUtility.GetSentMessagesSnapshot();

        // Assert
        await Assert.That(sentMessages.Count).IsEqualTo(1);
        await Assert.That(sentMessages[0]).IsEqualTo(message);
    }

    [Test]
    public async Task OversizedOutgoingMessage_IsRejectedBeforeNativeDispatch() {
        // Arrange
        var windowUtility = new RecordingInfiniFrameWindowSubstitute();
        int maximumBytes = WebMessageSizeLimits.MinimumSizeBytes;
        var feature = new WebMessagingInfiniFrameWindowFeature(
            windowUtility.Window,
            NullLogger<WebMessagingInfiniFrameWindowFeature>.Instance,
            maximumBytes
        );
        string oversizedMessage = new('x', maximumBytes + 1);

        // Act
        Action sendOversizedMessage = () => feature.SendWebMessage(oversizedMessage);

        // Assert
        await Assert.That(sendOversizedMessage)
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(windowUtility.GetSentMessagesSnapshot()).IsEmpty();
    }

    [Test]
    public async Task RawMessageChunkProtocol_CreatesBoundedUtf8Frames() {
        // Arrange
        string message = $"ck:http\n{{\"method\":\"POST\"}}\n{string.Concat(Enumerable.Repeat("🙂é", 40_000))}";

        // Act
        IReadOnlyList<string> frames = RawMessageChunkProtocol.CreateFrames(
            message,
            WebMessageSizeLimits.DefaultSizeBytes
        );

        // Assert
        await Assert.That(frames.Count).IsGreaterThan(1);
        foreach (string frame in frames) {
            await Assert.That(frame.StartsWith(RawMessageChunkProtocol.Prefix, StringComparison.Ordinal)).IsTrue();
            await Assert.That(Encoding.UTF8.GetByteCount(frame)).IsLessThanOrEqualTo(
                RawMessageChunkProtocol.MaximumFrameSizeBytes
            );
            await Assert.That(frame.Contains("\"data\"", StringComparison.Ordinal)).IsFalse();
        }
    }

    [Test]
    public async Task SendWebMessageText_RejectsMessagesBeyondPerWindowLimit() {
        // Arrange
        var windowUtility = new RecordingInfiniFrameWindowSubstitute();
        int maximumBytes = WebMessageSizeLimits.MinimumSizeBytes;
        var feature = new WebMessagingInfiniFrameWindowFeature(
            windowUtility.Window,
            NullLogger<WebMessagingInfiniFrameWindowFeature>.Instance,
            maximumBytes
        );
        string oversizedMessage = new('x', maximumBytes + 1);

        // Act
        Action sendOversizedMessage = () => feature.SendWebMessageText(oversizedMessage);

        // Assert
        await Assert.That(sendOversizedMessage).Throws<ArgumentOutOfRangeException>();
        await Assert.That(windowUtility.GetSentMessagesSnapshot()).IsEmpty();
    }

    [Test]
    public async Task SendWebMessageBytesAsync_ObservesPreCancelledToken() {
        var windowUtility = new RecordingInfiniFrameWindowSubstitute();
        var feature = new WebMessagingInfiniFrameWindowFeature(
            windowUtility.Window,
            NullLogger<WebMessagingInfiniFrameWindowFeature>.Instance
        );
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        CancellationToken token = cancellation.Token;

        await Assert.That(async () => await feature.SendWebMessageBytesAsync(new byte[] { 0, 255 }, token))
            .Throws<OperationCanceledException>();
        await Assert.That(windowUtility.GetSentMessagesSnapshot()).IsEmpty();
    }
}

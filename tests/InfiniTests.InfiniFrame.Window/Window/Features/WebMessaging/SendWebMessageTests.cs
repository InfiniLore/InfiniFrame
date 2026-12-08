// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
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
}

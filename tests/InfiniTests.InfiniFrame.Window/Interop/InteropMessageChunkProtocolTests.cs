// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text;
using InfiniFrame;
using InfiniFrame.Js.Interop;

namespace InfiniTests.InfiniFrame.Window.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public sealed class InteropMessageChunkProtocolTests {
    [Test]
    public async Task Reassembler_RoundTripsLargeUtf8EnvelopeAcrossOutOfOrderFrames() {
        // Arrange
        string payload = string.Concat(Enumerable.Repeat("InfiniFrame-🙂-", 60_000));
        string envelope = $"{{\"id\":\"large\",\"command\":\"Post\",\"version\":2,\"data\":\"{payload}\"}}";
        IReadOnlyList<string> frames = InteropMessageChunkProtocol.CreateFrames(envelope);
        var reassembler = new InteropMessageChunkProtocol.Reassembler();
        string? reassembled = null;

        // Act
        foreach (string frame in frames.Reverse()) {
            InteropMessageChunkProtocol.ChunkResult result = reassembler.Add(
                frame,
                WebMessageSizeLimits.DefaultSizeBytes,
                "https://example.test");
            if (result.IsComplete)
                reassembled = result.Message;
            else
                await Assert.That(result.IsInvalid).IsFalse();
        }

        // Assert
        await Assert.That(frames.Count).IsGreaterThan(1);
        await Assert.That(frames.All(frame =>
            Encoding.UTF8.GetByteCount(frame) <= InteropMessageChunkProtocol.MaximumFrameSizeBytes)).IsTrue();
        await Assert.That(reassembled).IsEqualTo(envelope);
        await Assert.That(InteropEnvelopeProtocol.ParseIncomingMessageWithLimit(
                reassembled!,
                WebMessageSizeLimits.DefaultSizeBytes).IsSuccess)
            .IsTrue();
    }

    [Test]
    public async Task Reassembler_RejectsTransferOverConfiguredWindowLimit() {
        // Arrange
        string message = new('x', WebMessageSizeLimits.MinimumSizeBytes + 1);
        IReadOnlyList<string> frames = InteropMessageChunkProtocol.CreateFrames(message);
        var reassembler = new InteropMessageChunkProtocol.Reassembler();

        // Act
        InteropMessageChunkProtocol.ChunkResult result = reassembler.Add(
            frames[0],
            WebMessageSizeLimits.MinimumSizeBytes,
            "https://example.test");

        // Assert
        await Assert.That(result.IsInvalid).IsTrue();
        await Assert.That(result.Error).Contains("configured per-window limit");
    }

    [Test]
    public async Task Reassembler_RejectsMalformedChunkFrame() {
        // Arrange
        var reassembler = new InteropMessageChunkProtocol.Reassembler();
        string malformedFrame = InteropMessageChunkProtocol.Prefix + "{not-json";

        // Act
        InteropMessageChunkProtocol.ChunkResult result = reassembler.Add(
            malformedFrame,
            WebMessageSizeLimits.DefaultSizeBytes,
            "https://example.test");

        // Assert
        await Assert.That(result.IsInvalid).IsTrue();
        await Assert.That(result.Error).Contains("malformed");
    }

    [Test]
    public async Task Reassembler_RejectsFramesOverNativeTransportLimit() {
        // Arrange
        var reassembler = new InteropMessageChunkProtocol.Reassembler();
        string oversizedFrame = InteropMessageChunkProtocol.Prefix
            + new string('x', InteropMessageChunkProtocol.MaximumFrameSizeBytes);

        // Act
        InteropMessageChunkProtocol.ChunkResult result = reassembler.Add(
            oversizedFrame,
            WebMessageSizeLimits.DefaultSizeBytes,
            "https://example.test");

        // Assert
        await Assert.That(result.IsInvalid).IsTrue();
        await Assert.That(result.Error).Contains("native transport frame limit");
    }
}

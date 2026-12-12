// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame.Js.Interop;
using InfiniFrame;

namespace InfiniTests.InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class BinaryMessageChunkProtocolTests {
    [Test]
    public async Task RoundTripsEmptyAndAllByteValues() {
        foreach (byte[] payload in new[] {
            Array.Empty<byte>(),
            Enumerable.Range(0, 256).Select(static value => (byte)value).ToArray()
        }) {
            IReadOnlyList<string> frames = BinaryMessageChunkProtocol.CreateFrames(payload, WebMessageSizeLimits.MaximumSizeBytes);
            var reassembler = new BinaryMessageChunkProtocol();
            BinaryMessageChunkResult result = default;
            foreach (string frame in frames.Reverse())
                result = reassembler.Add(frame, WebMessageSizeLimits.MaximumSizeBytes, "https://example.test");

            await Assert.That(result.IsComplete).IsTrue();
            await Assert.That(result.Payload).IsEquivalentTo(payload);
        }
    }

    [Test]
    public async Task ReassemblesArbitraryBytesByOffsetAndRejectsConflictingDuplicate() {
        byte[] payload = Enumerable.Range(0, 120_000).Select(static value => (byte)(value * 37)).ToArray();
        IReadOnlyList<string> frames = BinaryMessageChunkProtocol.CreateFrames(payload, WebMessageSizeLimits.MaximumSizeBytes);
        var reassembler = new BinaryMessageChunkProtocol();

        BinaryMessageChunkResult pending = reassembler.Add(frames[0], WebMessageSizeLimits.MaximumSizeBytes, "https://example.test");
        await Assert.That(pending.IsComplete).IsFalse();
        BinaryMessageChunkResult duplicate = reassembler.Add(frames[0], WebMessageSizeLimits.MaximumSizeBytes, "https://example.test");
        await Assert.That(duplicate.IsInvalid).IsFalse();

        BinaryMessageChunkResult complete = default;
        foreach (string frame in frames.Skip(1).Reverse())
            complete = reassembler.Add(frame, WebMessageSizeLimits.MaximumSizeBytes, "https://example.test");
        await Assert.That(complete.IsComplete).IsTrue();
        await Assert.That(complete.Payload).IsEquivalentTo(payload);

        var conflicting = new BinaryMessageChunkProtocol();
        _ = conflicting.Add(frames[0], WebMessageSizeLimits.MaximumSizeBytes, "https://example.test");
        string changed = frames[0][..^1] + (frames[0][^1] == 'A' ? "B" : "A");
        BinaryMessageChunkResult rejected = conflicting.Add(changed, WebMessageSizeLimits.MaximumSizeBytes, "https://example.test");
        await Assert.That(rejected.IsInvalid).IsTrue();
    }

    [Test]
    public async Task RejectsOriginChangesAndOversizedPayloads() {
        byte[] payload = new byte[60_000];
        IReadOnlyList<string> frames = BinaryMessageChunkProtocol.CreateFrames(payload, WebMessageSizeLimits.MaximumSizeBytes);
        var reassembler = new BinaryMessageChunkProtocol();
        _ = reassembler.Add(frames[0], WebMessageSizeLimits.MaximumSizeBytes, "https://one.test");
        BinaryMessageChunkResult changedOrigin = reassembler.Add(frames[1], WebMessageSizeLimits.MaximumSizeBytes, "https://two.test");
        await Assert.That(changedOrigin.IsInvalid).IsTrue();

        await Assert.That(() => BinaryMessageChunkProtocol.CreateFrames(
            new byte[WebMessageSizeLimits.MinimumSizeBytes + 1],
            WebMessageSizeLimits.MinimumSizeBytes
        )).Throws<ArgumentOutOfRangeException>();
    }
}

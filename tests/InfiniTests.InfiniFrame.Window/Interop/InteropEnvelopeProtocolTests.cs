// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text.Json;
using System.Text;
using InfiniFrame;
using InfiniFrame.Js.Interop;

namespace InfiniTests.InfiniFrame.Window.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class InteropEnvelopeProtocolTests {
    private const string GoldenVectorsFileName = "interop-envelope-golden-vectors.json";

    private static async Task<JsonDocument> GetGoldenVectorsAsync(CancellationToken ct = default) {
        string path = ResolveGoldenVectorsPath();
        return JsonDocument.Parse(await File.ReadAllTextAsync(path, ct));
    }

    private static string ResolveGoldenVectorsPath() {
        string outputLinkedPath = Path.Join(AppContext.BaseDirectory, "Interop", GoldenVectorsFileName);
        if (File.Exists(outputLinkedPath))
            return outputLinkedPath;

        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null) {
            string candidate = Path.Join(
                current.FullName,
                "src",
                "InfiniFrame.Js",
                "TypeScript",
                "Interop",
                "EnvelopeProtocol",
                GoldenVectorsFileName
            );
            if (File.Exists(candidate))
                return candidate;

            current = current.Parent;
        }

        throw new FileNotFoundException($"Could not locate {GoldenVectorsFileName}.");
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Test Methods
    // -----------------------------------------------------------------------------------------------------------------
    [Test]
    public async Task CreateEnvelope_GoldenVectors(CancellationToken ct = default) {
        // Arrange
        JsonDocument goldenVectorsDocument = await GetGoldenVectorsAsync(ct);
        JsonElement vectors = goldenVectorsDocument.RootElement.GetProperty("createVectors");

        // Act & Assert
        foreach (JsonElement vector in vectors.EnumerateArray()) {
            string id = vector.GetProperty("id").GetString()!;
            string expectedMessage = vector.GetProperty("expectedMessage").GetString()!;
            string? data = vector.GetProperty("data").ValueKind == JsonValueKind.Null
                ? null
                : vector.GetProperty("data").GetString();

            string message = InteropEnvelopeProtocol.CreateEnvelopeMessage(id, data);

            await Assert.That(message).IsEqualTo(expectedMessage);
        }
    }

    [Test]
    public async Task ParseEnvelope_GoldenVectors(CancellationToken ct = default) {
        // Arrange
        JsonDocument goldenVectorsDocument = await GetGoldenVectorsAsync(ct);
        JsonElement vectors = goldenVectorsDocument.RootElement.GetProperty("parseVectors");

        // Act & Assert
        foreach (JsonElement vector in vectors.EnumerateArray()) {
            string message = vector.GetProperty("message").GetString()!;
            bool expectedSuccess = vector.GetProperty("success").GetBoolean();

            InteropEnvelopeParseResult result = InteropEnvelopeProtocol.ParseIncomingMessage(message);

            await Assert.That(result.IsSuccess).IsEqualTo(expectedSuccess);

            if (!expectedSuccess) {
                string errorContains = vector.GetProperty("errorContains").GetString()!;
                await Assert.That(result.Error).Contains(errorContains);
                continue;
            }

            string expectedMessageId = vector.GetProperty("messageId").GetString()!;
            string? expectedPayload = vector.GetProperty("payload").ValueKind == JsonValueKind.Null
                ? null
                : vector.GetProperty("payload").GetString();

            await Assert.That(result.MessageId).IsEqualTo(expectedMessageId);
            await Assert.That(result.Payload).IsEqualTo(expectedPayload);
        }
    }

    [Test]
    public async Task Parse_TooLargeMessage_IsRejected(CancellationToken ct = default) {
        // Arrange
        string message = new('a', InteropEnvelopeProtocol.MaxMessageSizeBytes + 1);

        // Act
        InteropEnvelopeParseResult result = InteropEnvelopeProtocol.ParseIncomingMessage(message);

        // Assert
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("exceeds max size");
    }

    [Test]
    public async Task ParseEnvelope_AcceptsExactlyConfiguredUtf8ByteLimit() {
        // Arrange
        const int limit = WebMessageSizeLimits.MinimumSizeBytes;
        const string prefix = "{\"id\":\"test\",\"command\":\"Post\",\"version\":2,\"data\":\"";
        const string suffix = "\"}";
        int payloadBytes = limit - Encoding.UTF8.GetByteCount(prefix) - Encoding.UTF8.GetByteCount(suffix);
        string envelope = prefix + new string('a', payloadBytes) + suffix;

        // Act
        InteropEnvelopeParseResult result = InteropEnvelopeProtocol.ParseIncomingMessageWithLimit(envelope, limit);

        // Assert
        await Assert.That(Encoding.UTF8.GetByteCount(envelope)).IsEqualTo(limit);
        await Assert.That(result.IsSuccess).IsTrue();
    }

    [Test]
    public async Task ParseEnvelope_RejectsOneUtf8ByteOverConfiguredLimitIncludingEnvelopeOverhead() {
        // Arrange
        const int limit = WebMessageSizeLimits.MinimumSizeBytes;
        const string prefix = "{\"id\":\"test\",\"command\":\"Post\",\"version\":2,\"data\":\"";
        const string suffix = "\"}";
        int payloadBytes = limit - Encoding.UTF8.GetByteCount(prefix) - Encoding.UTF8.GetByteCount(suffix);
        string envelope = prefix + new string('a', payloadBytes + 1) + suffix;

        // Act
        InteropEnvelopeParseResult result = InteropEnvelopeProtocol.ParseIncomingMessageWithLimit(envelope, limit);

        // Assert
        await Assert.That(Encoding.UTF8.GetByteCount(envelope)).IsEqualTo(limit + 1);
        await Assert.That(result.IsFailure).IsTrue();
        await Assert.That(result.Error).Contains("exceeds max size");
    }

    [Test]
    public async Task ParseEnvelope_CountsMultibyteUtf8AcrossEnvelopeAndPayload() {
        // Arrange
        const int limit = WebMessageSizeLimits.MinimumSizeBytes;
        const string prefix = "{\"id\":\"test\",\"command\":\"Post\",\"version\":2,\"data\":\"";
        const string suffix = "\"}";
        int payloadBytes = limit - Encoding.UTF8.GetByteCount(prefix) - Encoding.UTF8.GetByteCount(suffix);
        string payload = string.Concat(Enumerable.Repeat("é", payloadBytes / 2));
        if (payloadBytes % 2 != 0)
            payload += "a";
        string envelope = prefix + payload + suffix;

        // Act
        InteropEnvelopeParseResult result = InteropEnvelopeProtocol.ParseIncomingMessageWithLimit(envelope, limit);

        // Assert
        await Assert.That(Encoding.UTF8.GetByteCount(envelope)).IsEqualTo(limit);
        await Assert.That(result.IsSuccess).IsTrue();
    }
}

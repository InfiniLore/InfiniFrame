// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;

namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Raw UTF-8 chunk framing for callers that already own their message format.</summary>
internal static class RawMessageChunkProtocol {
    internal const string Prefix = "__infiniframe:raw-chunk:v1:";
    internal const int MaximumFrameSizeBytes = 96 * 1024;
    internal static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static IReadOnlyList<string> CreateFrames(string message, int maximumMessageSizeBytes) {
        ArgumentNullException.ThrowIfNull(message);
        byte[] bytes = Encoding.UTF8.GetBytes(message);
        if (bytes.Length > maximumMessageSizeBytes)
            throw new ArgumentOutOfRangeException(
                nameof(message),
                bytes.Length,
                $"Raw web message exceeds the configured {maximumMessageSizeBytes}-byte per-window limit.");

        List<RawChunkPart> chunks = CreateUtf8Chunks(bytes);
        string transferId = Guid.NewGuid().ToString("N");
        var frames = new string[chunks.Count];
        for (int index = 0; index < chunks.Count; index++) {
            RawChunkPart chunk = chunks[index];
            string header = CreateHeader(
                transferId,
                index,
                chunks.Count,
                bytes.Length,
                chunk.Offset
            );
            string frame = $"{Prefix}{header}\n{chunk.Text}";
            if (Encoding.UTF8.GetByteCount(frame) > MaximumFrameSizeBytes)
                throw new InvalidOperationException("The generated raw web-message chunk exceeds the native frame limit.");
            frames[index] = frame;
        }

        return frames;
    }

    internal static bool IsFrame(string message)
        => message.StartsWith(Prefix, StringComparison.Ordinal);

    private static List<RawChunkPart> CreateUtf8Chunks(byte[] bytes) {
        const int chunkSize = WebMessageSizeLimits.TransportChunkDataSizeBytes;
        if (bytes.Length == 0)
            return [new RawChunkPart(0, "")];

        var chunks = new List<RawChunkPart>((bytes.Length + chunkSize - 1) / chunkSize);
        int offset = 0;
        while (offset < bytes.Length) {
            int end = Math.Min(offset + chunkSize, bytes.Length);
            while (end < bytes.Length && (bytes[end] & 0xC0) == 0x80)
                end--;

            int length = end - offset;
            if (length <= 0)
                throw new InvalidOperationException("Could not split the raw message at a UTF-8 character boundary.");

            chunks.Add(new RawChunkPart(offset, StrictUtf8.GetString(bytes, offset, length)));
            offset = end;
        }

        return chunks;
    }

    private static string CreateHeader(
        string transferId,
        int index,
        int totalChunks,
        int totalBytes,
        int offset
    ) {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) {
            writer.WriteStartObject();
            writer.WriteString("transferId", transferId);
            writer.WriteNumber("index", index);
            writer.WriteNumber("totalChunks", totalChunks);
            writer.WriteNumber("totalBytes", totalBytes);
            writer.WriteNumber("offset", offset);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
    }

}

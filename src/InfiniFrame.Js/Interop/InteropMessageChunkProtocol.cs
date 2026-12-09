// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;

namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------

/// <summary>Internal transport framing for messages larger than a single native WebView post.</summary>
internal static class InteropMessageChunkProtocol {
    internal const string Prefix = "__infiniframe:chunk:v1:";
    internal const int MaximumFrameSizeBytes = 96 * 1024;

    internal static IReadOnlyList<string> CreateFrames(string message) {
        ArgumentNullException.ThrowIfNull(message);
        byte[] bytes = Encoding.UTF8.GetBytes(message);
        if (bytes.Length <= WebMessageSizeLimits.TransportChunkDataSizeBytes)
            return [message];

        const int chunkSize = WebMessageSizeLimits.TransportChunkDataSizeBytes;
        int chunkCount = (bytes.Length + chunkSize - 1) / chunkSize;
        string transferId = Guid.NewGuid().ToString("N");
        string[] frames = new string[chunkCount];
        for (int index = 0; index < chunkCount; index++) {
            int offset = index * chunkSize;
            int length = Math.Min(chunkSize, bytes.Length - offset);
            string chunk = Convert.ToBase64String(bytes, offset, length);
            string frame = CreateFrame(transferId, index, chunkCount, bytes.Length, chunk);
            if (Encoding.UTF8.GetByteCount(frame) > MaximumFrameSizeBytes)
                throw new InvalidOperationException("The generated web-message chunk exceeds the native frame limit.");
            frames[index] = frame;
        }

        return frames;
    }

    internal static bool IsFrame(string message)
        => message.StartsWith(Prefix, StringComparison.Ordinal);

    private static string CreateFrame(
        string transferId,
        int index,
        int totalChunks,
        int totalBytes,
        string data
    ) {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) {
            writer.WriteStartObject();
            writer.WriteString("transferId", transferId);
            writer.WriteNumber("index", index);
            writer.WriteNumber("totalChunks", totalChunks);
            writer.WriteNumber("totalBytes", totalBytes);
            writer.WriteString("data", data);
            writer.WriteEndObject();
        }

        return Prefix + Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }
}

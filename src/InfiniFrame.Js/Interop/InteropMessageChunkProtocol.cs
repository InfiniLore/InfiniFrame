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
    private const int MaximumConcurrentTransfers = 4;
    private static readonly TimeSpan TransferLifetime = TimeSpan.FromSeconds(30);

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

    internal sealed class Reassembler {
        private readonly object _gate = new();
        private readonly Dictionary<string, ByteChunkAssembly> _assemblies = new(StringComparer.Ordinal);
        private int _reservedBytes;

        internal ChunkResult Add(
            string frame,
            int maximumMessageSizeBytes,
            string? origin
        ) {
            if (!IsFrame(frame))
                return ChunkResult.Invalid("Message does not have the InfiniFrame chunk prefix.");
            if (Encoding.UTF8.GetByteCount(frame) > MaximumFrameSizeBytes)
                return ChunkResult.Invalid("Chunk frame exceeds the native transport frame limit.");

            if (!TryParseFrame(frame.AsSpan(Prefix.Length), out ParsedFrame parsed, out string? error))
                return ChunkResult.Invalid(error!);

            lock (_gate) {
                RemoveExpiredAssemblies();
                if (parsed.TotalBytes > maximumMessageSizeBytes)
                    return ChunkResult.Invalid("Reassembled message exceeds the configured per-window limit.");

                if (!_assemblies.TryGetValue(parsed.TransferId, out ByteChunkAssembly? assembly)) {
                    int aggregateLimit = Math.Min(
                        WebMessageSizeLimits.MaximumSizeBytes,
                        maximumMessageSizeBytes * 2
                    );
                    if (_assemblies.Count >= MaximumConcurrentTransfers
                        || _reservedBytes + parsed.TotalBytes > aggregateLimit)
                        return ChunkResult.Invalid("Too many web-message transfers are active.");

                    assembly = new ByteChunkAssembly(parsed, origin);
                    _assemblies.Add(parsed.TransferId, assembly);
                    _reservedBytes += parsed.TotalBytes;
                }

                if (assembly.TotalChunks != parsed.TotalChunks
                    || assembly.TotalBytes != parsed.TotalBytes
                    || !string.Equals(assembly.Origin, origin, StringComparison.Ordinal)) {
                    RemoveAssembly(parsed.TransferId);
                    return ChunkResult.Invalid("Chunk metadata or origin changed during reassembly.");
                }

                byte[]? previous = assembly.Chunks[parsed.Index];
                if (previous is not null) {
                    if (!previous.AsSpan().SequenceEqual(parsed.Data)) {
                        RemoveAssembly(parsed.TransferId);
                        return ChunkResult.Invalid("Conflicting duplicate web-message chunk.");
                    }

                    return ChunkResult.Incomplete;
                }

                assembly.Chunks[parsed.Index] = parsed.Data;
                assembly.ReceivedCount++;
                assembly.ReceivedBytes += parsed.Data.Length;
                assembly.LastUpdated = DateTimeOffset.UtcNow;
                if (assembly.ReceivedBytes > assembly.TotalBytes) {
                    RemoveAssembly(parsed.TransferId);
                    return ChunkResult.Invalid("Reassembled web message exceeded its declared size.");
                }

                if (assembly.ReceivedCount != assembly.TotalChunks)
                    return ChunkResult.Incomplete;

                if (assembly.ReceivedBytes != assembly.TotalBytes) {
                    RemoveAssembly(parsed.TransferId);
                    return ChunkResult.Invalid("Reassembled web message did not match its declared size.");
                }

                byte[] completeBytes = new byte[assembly.TotalBytes];
                int destinationOffset = 0;
                foreach (byte[]? chunk in assembly.Chunks) {
                    if (chunk is null) {
                        RemoveAssembly(parsed.TransferId);
                        return ChunkResult.Invalid("Reassembled web message is missing a chunk.");
                    }

                    chunk.CopyTo(completeBytes, destinationOffset);
                    destinationOffset += chunk.Length;
                }

                RemoveAssembly(parsed.TransferId);
                try {
                    return ChunkResult.Complete(new UTF8Encoding(false, true).GetString(completeBytes));
                }
                catch (DecoderFallbackException) {
                    return ChunkResult.Invalid("Reassembled web message is not valid UTF-8.");
                }
            }
        }

        private static bool TryParseFrame(
            ReadOnlySpan<char> json,
            out ParsedFrame frame,
            out string? error
        ) {
            frame = default;
            error = null;
            try {
                using JsonDocument document = JsonDocument.Parse(json.ToString());
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("transferId", out JsonElement transferIdElement)
                    || transferIdElement.ValueKind != JsonValueKind.String
                    || !Guid.TryParseExact(transferIdElement.GetString(), "N", out _)
                    || !root.TryGetProperty("index", out JsonElement indexElement)
                    || !indexElement.TryGetInt32(out int index)
                    || !root.TryGetProperty("totalChunks", out JsonElement totalChunksElement)
                    || !totalChunksElement.TryGetInt32(out int totalChunks)
                    || !root.TryGetProperty("totalBytes", out JsonElement totalBytesElement)
                    || !totalBytesElement.TryGetInt32(out int totalBytes)
                    || !root.TryGetProperty("data", out JsonElement dataElement)
                    || dataElement.ValueKind != JsonValueKind.String) {
                    error = "Chunk frame is missing required fields.";
                    return false;
                }

                if (totalBytes <= 0
                    || totalChunks <= 0
                    || index < 0
                    || index >= totalChunks
                    || totalChunks != ((long)totalBytes + WebMessageSizeLimits.TransportChunkDataSizeBytes - 1)
                        / WebMessageSizeLimits.TransportChunkDataSizeBytes) {
                    error = "Chunk frame has invalid size or sequence metadata.";
                    return false;
                }

                string encodedData = dataElement.GetString()!;
                byte[] data = Convert.FromBase64String(encodedData);
                int expectedLength = Math.Min(
                    WebMessageSizeLimits.TransportChunkDataSizeBytes,
                    totalBytes - index * WebMessageSizeLimits.TransportChunkDataSizeBytes
                );
                if (data.Length != expectedLength) {
                    error = "Chunk frame data length does not match its sequence metadata.";
                    return false;
                }

                frame = new ParsedFrame(transferIdElement.GetString()!, index, totalChunks, totalBytes, data);
                return true;
            }
            catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException) {
                error = "Chunk frame JSON or base64 data is malformed.";
                return false;
            }
        }

        private void RemoveExpiredAssemblies() {
            DateTimeOffset expiration = DateTimeOffset.UtcNow - TransferLifetime;
            string[] expired = _assemblies
                .Where(pair => pair.Value.LastUpdated < expiration)
                .Select(pair => pair.Key)
                .ToArray();
            foreach (string transferId in expired)
                RemoveAssembly(transferId);
        }

        private void RemoveAssembly(string transferId) {
            if (_assemblies.Remove(transferId, out ByteChunkAssembly? assembly))
                _reservedBytes -= assembly.TotalBytes;
        }
    }

    internal readonly record struct ChunkResult(bool IsComplete, bool IsInvalid, string? Message, string? Error) {
        internal static ChunkResult Incomplete { get; } = new(false, false, null, null);
        internal static ChunkResult Complete(string message) => new(true, false, message, null);
        internal static ChunkResult Invalid(string error) => new(false, true, null, error);
    }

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

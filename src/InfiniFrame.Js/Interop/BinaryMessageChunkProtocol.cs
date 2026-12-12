// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;

namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
/// Versioned byte-message framing over the string-only native WebView messaging APIs.
/// Payload chunks are base64 encoded internally; application callers never encode bytes.
/// </summary>
internal sealed class BinaryMessageChunkProtocol {
    internal const string Prefix = "__infiniframe:bytes:v1:";
    private const int ChunkBytes = 48 * 1024;
    private const int MaximumFrameBytes = 96 * 1024;
    private const int MaximumConcurrentTransfers = 4;
    private static readonly TimeSpan TransferLifetime = TimeSpan.FromSeconds(30);
    private readonly Lock _gate = new();
    private readonly Dictionary<string, BinaryMessageAssembly> _assemblies = new(StringComparer.Ordinal);
    private int _reservedBytes;

    internal static IReadOnlyList<string> CreateFrames(ReadOnlySpan<byte> payload, int maximumBytes) {
        if (payload.Length > maximumBytes)
            throw new ArgumentOutOfRangeException(nameof(payload), payload.Length,
                $"Binary web message exceeds the configured {maximumBytes}-byte per-window limit.");

        string transferId = Guid.NewGuid().ToString("N");
        int chunks = Math.Max(1, (payload.Length + ChunkBytes - 1) / ChunkBytes);
        var frames = new string[chunks];
        for (int index = 0; index < chunks; index++) {
            int offset = index * ChunkBytes;
            int count = Math.Min(ChunkBytes, payload.Length - offset);
            string data = Convert.ToBase64String(payload.Slice(offset, count));
            string header = CreateHeader(new BinaryMessageHeader(transferId, index, chunks, payload.Length, offset));
            string frame = $"{Prefix}{header}\n{data}";
            if (Encoding.UTF8.GetByteCount(frame) > MaximumFrameBytes)
                throw new InvalidOperationException("The generated binary web-message frame exceeds the native frame limit.");
            frames[index] = frame;
        }

        return frames;
    }

    internal static bool IsFrame(string message) => message.StartsWith(Prefix, StringComparison.Ordinal);

    internal BinaryMessageChunkResult Add(string frame, int maximumBytes, string? origin) {
        if (Encoding.UTF8.GetByteCount(frame) > MaximumFrameBytes)
            return BinaryMessageChunkResult.Invalid("Binary chunk frame exceeds the native transport frame limit.");

        int separator = frame.IndexOf('\n', Prefix.Length);
        if (separator < 0)
            return BinaryMessageChunkResult.Invalid("Binary chunk frame is missing its payload separator.");

        BinaryMessageHeader? header = null;
        byte[] data;
        try {
            using JsonDocument document = JsonDocument.Parse(
                frame.Substring(Prefix.Length, separator - Prefix.Length)
            );
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return BinaryMessageChunkResult.Invalid("Binary chunk header is missing required fields.");
            string? transferId = root.TryGetProperty("transferId", out JsonElement transferIdElement)
                && transferIdElement.ValueKind == JsonValueKind.String
                    ? transferIdElement.GetString()
                    : null;
            if (transferId is null
                || transferIdElement.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("index", out JsonElement indexElement)
                || !indexElement.TryGetInt32(out int index)
                || !root.TryGetProperty("totalChunks", out JsonElement totalChunksElement)
                || !totalChunksElement.TryGetInt32(out int totalChunks)
                || !root.TryGetProperty("totalBytes", out JsonElement totalBytesElement)
                || !totalBytesElement.TryGetInt32(out int totalBytes)
                || !root.TryGetProperty("offset", out JsonElement offsetElement)
                || !offsetElement.TryGetInt32(out int offset))
                return Reject(transferId, "Binary chunk header is missing required fields.");
            header = new BinaryMessageHeader(transferId, index, totalChunks, totalBytes, offset);
            string encodedData = frame[(separator + 1)..];
            data = Convert.FromBase64String(encodedData);
            if (!string.Equals(Convert.ToBase64String(data), encodedData, StringComparison.Ordinal))
                return Reject(header.TransferId, "Binary chunk base64 payload is not canonical.");
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException) {
            return Reject(header?.TransferId, "Binary chunk header or base64 payload is malformed.");
        }

        if (!Guid.TryParseExact(header.TransferId, "N", out _)
            || header.Index < 0
            || header.TotalChunks <= 0
            || header.Index >= header.TotalChunks
            || header.TotalBytes < 0
            || header.TotalBytes > maximumBytes
            || header.TotalBytes > WebMessageSizeLimits.MaximumSizeBytes
            || header.Offset < 0
            || data.Length > ChunkBytes
            || (long)header.Offset + data.Length > header.TotalBytes
            || (header.TotalBytes == 0
                ? header.TotalChunks != 1 || header.Index != 0 || header.Offset != 0 || data.Length != 0
                : data.Length == 0))
            return Reject(header.TransferId, "Binary chunk metadata is invalid or exceeds the configured limit.");

        if (header.TotalChunks == 1) {
            if (header.Index != 0 || header.Offset != 0 || data.Length != header.TotalBytes)
                return Reject(header.TransferId, "Binary chunk payload does not match its declared size.");
            return BinaryMessageChunkResult.Complete(data);
        }
        if (header.TotalBytes == 0
            || header.TotalChunks != (header.TotalBytes + ChunkBytes - 1) / ChunkBytes
            || header.Offset != header.Index * ChunkBytes
            || data.Length != Math.Min(ChunkBytes, header.TotalBytes - header.Offset))
            return Reject(header.TransferId, "Binary chunk count, offset, or length is invalid.");

        lock (_gate) {
            RemoveExpired();
            if (!_assemblies.TryGetValue(header.TransferId, out BinaryMessageAssembly? assembly)) {
                int aggregateLimit = Math.Min(WebMessageSizeLimits.MaximumSizeBytes, maximumBytes * 2);
                if (_assemblies.Count >= MaximumConcurrentTransfers || _reservedBytes + header.TotalBytes > aggregateLimit)
                    return BinaryMessageChunkResult.Invalid("Too many binary web-message transfers are active.");
                assembly = new BinaryMessageAssembly(header, origin);
                _assemblies.Add(header.TransferId, assembly);
                _reservedBytes += header.TotalBytes;
            }

            if (assembly.TotalChunks != header.TotalChunks
                || assembly.TotalBytes != header.TotalBytes
                || !string.Equals(assembly.Origin, origin, StringComparison.Ordinal)) {
                Remove(header.TransferId);
                return BinaryMessageChunkResult.Invalid("Binary chunk metadata or origin changed during reassembly.");
            }

            byte[]? previous = assembly.Chunks[header.Index];
            if (previous is not null) {
                if (assembly.Offsets[header.Index] != header.Offset || !previous.AsSpan().SequenceEqual(data)) {
                    Remove(header.TransferId);
                    return BinaryMessageChunkResult.Invalid("Conflicting duplicate binary chunk.");
                }
                return BinaryMessageChunkResult.Incomplete;
            }

            assembly.Chunks[header.Index] = data;
            assembly.Offsets[header.Index] = header.Offset;
            assembly.ReceivedCount++;
            assembly.ReceivedBytes += data.Length;
            assembly.LastUpdated = DateTimeOffset.UtcNow;
            if (assembly.ReceivedCount != assembly.TotalChunks)
                return BinaryMessageChunkResult.Incomplete;

            if (assembly.ReceivedBytes != assembly.TotalBytes) {
                Remove(header.TransferId);
                return BinaryMessageChunkResult.Invalid("Reassembled binary message size does not match its declaration.");
            }

            var result = new byte[assembly.TotalBytes];
            for (int index = 0; index < assembly.TotalChunks; index++) {
                byte[]? chunk = assembly.Chunks[index];
                if (chunk is null || assembly.Offsets[index] != index * ChunkBytes) {
                    Remove(header.TransferId);
                    return BinaryMessageChunkResult.Invalid("Binary message contains missing or out-of-order chunks.");
                }
                chunk.CopyTo(result, assembly.Offsets[index]);
            }
            Remove(header.TransferId);
            return BinaryMessageChunkResult.Complete(result);
        }
    }

    internal void Clear() {
        lock (_gate) {
            _assemblies.Clear();
            _reservedBytes = 0;
        }
    }

    private void RemoveExpired() {
        DateTimeOffset cutoff = DateTimeOffset.UtcNow - TransferLifetime;
        foreach (string key in _assemblies.Where(pair => pair.Value.LastUpdated < cutoff).Select(pair => pair.Key).ToArray())
            Remove(key);
    }

    private void Remove(string id) {
        if (_assemblies.Remove(id, out BinaryMessageAssembly? assembly))
            _reservedBytes -= assembly.TotalBytes;
    }

    private BinaryMessageChunkResult Reject(string? transferId, string reason) {
        if (!Guid.TryParseExact(transferId, "N", out _)) return BinaryMessageChunkResult.Invalid(reason);

        lock (_gate)
            Remove(transferId);
        return BinaryMessageChunkResult.Invalid(reason);
    }

    private static string CreateHeader(BinaryMessageHeader header) {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) {
            writer.WriteStartObject();
            writer.WriteString("transferId", header.TransferId);
            writer.WriteNumber("index", header.Index);
            writer.WriteNumber("totalChunks", header.TotalChunks);
            writer.WriteNumber("totalBytes", header.TotalBytes);
            writer.WriteNumber("offset", header.Offset);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
    }

}

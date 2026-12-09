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
    private const int MaximumConcurrentTransfers = 4;
    private static readonly TimeSpan TransferLifetime = TimeSpan.FromSeconds(30);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static IReadOnlyList<string> CreateFrames(string message, int maximumMessageSizeBytes) {
        ArgumentNullException.ThrowIfNull(message);
        byte[] bytes = Encoding.UTF8.GetBytes(message);
        if (bytes.Length > maximumMessageSizeBytes)
            throw new ArgumentOutOfRangeException(
                nameof(message),
                bytes.Length,
                $"Raw web message exceeds the configured {maximumMessageSizeBytes}-byte per-window limit.");

        List<ChunkPart> chunks = CreateUtf8Chunks(bytes);
        string transferId = Guid.NewGuid().ToString("N");
        var frames = new string[chunks.Count];
        for (int index = 0; index < chunks.Count; index++) {
            ChunkPart chunk = chunks[index];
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

    private static List<ChunkPart> CreateUtf8Chunks(byte[] bytes) {
        const int chunkSize = WebMessageSizeLimits.TransportChunkDataSizeBytes;
        if (bytes.Length == 0)
            return [new ChunkPart(0, "")];

        var chunks = new List<ChunkPart>((bytes.Length + chunkSize - 1) / chunkSize);
        int offset = 0;
        while (offset < bytes.Length) {
            int end = Math.Min(offset + chunkSize, bytes.Length);
            while (end < bytes.Length && (bytes[end] & 0xC0) == 0x80)
                end--;

            int length = end - offset;
            if (length <= 0)
                throw new InvalidOperationException("Could not split the raw message at a UTF-8 character boundary.");

            chunks.Add(new ChunkPart(offset, StrictUtf8.GetString(bytes, offset, length)));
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

    internal sealed class Reassembler {
        private readonly object _gate = new();
        private readonly Dictionary<string, RawChunkAssembly> _assemblies = new(StringComparer.Ordinal);
        private int _reservedBytes;

        internal RawChunkResult Add(string frame, int maximumMessageSizeBytes, string? origin) {
            if (!TryParseFrame(frame, out ParsedFrame parsed, out string? error))
                return RawChunkResult.Invalid(error!);

            if (parsed.TotalBytes > maximumMessageSizeBytes)
                return RawChunkResult.Invalid("Raw message exceeds the configured per-window limit.");

            if (parsed.TotalChunks == 1) {
                if (parsed.Index != 0
                    || parsed.Offset != 0
                    || parsed.Data.Length > WebMessageSizeLimits.TransportChunkDataSizeBytes
                    || parsed.Data.Length != parsed.TotalBytes)
                    return RawChunkResult.Invalid("Raw message chunk metadata does not match its payload.");
                return Decode(parsed.Data);
            }

            if (parsed.TotalBytes == 0
                || parsed.TotalChunks > parsed.TotalBytes / (WebMessageSizeLimits.TransportChunkDataSizeBytes - 3) + 2)
                return RawChunkResult.Invalid("Raw message chunk count is invalid.");

            lock (_gate) {
                RemoveExpiredAssemblies();
                if (!_assemblies.TryGetValue(parsed.TransferId, out RawChunkAssembly? assembly)) {
                    int aggregateLimit = Math.Min(
                        WebMessageSizeLimits.MaximumSizeBytes,
                        maximumMessageSizeBytes * 2
                    );
                    if (_assemblies.Count >= MaximumConcurrentTransfers
                        || _reservedBytes + parsed.TotalBytes > aggregateLimit)
                        return RawChunkResult.Invalid("Too many raw web-message transfers are active.");

                    assembly = new RawChunkAssembly(parsed, origin);
                    _assemblies.Add(parsed.TransferId, assembly);
                    _reservedBytes += parsed.TotalBytes;
                }

                if (assembly.TotalChunks != parsed.TotalChunks
                    || assembly.TotalBytes != parsed.TotalBytes
                    || !string.Equals(assembly.Origin, origin, StringComparison.Ordinal)) {
                    RemoveAssembly(parsed.TransferId);
                    return RawChunkResult.Invalid("Raw chunk metadata or origin changed during reassembly.");
                }

                byte[]? previous = assembly.Chunks[parsed.Index];
                if (previous is not null) {
                    if (assembly.Offsets[parsed.Index] != parsed.Offset
                        || !previous.AsSpan().SequenceEqual(parsed.Data)) {
                        RemoveAssembly(parsed.TransferId);
                        return RawChunkResult.Invalid("Conflicting duplicate raw web-message chunk.");
                    }

                    return RawChunkResult.Incomplete;
                }

                if (parsed.Data.Length == 0
                    || parsed.Data.Length > WebMessageSizeLimits.TransportChunkDataSizeBytes
                    || parsed.Offset < 0
                    || (long)parsed.Offset + parsed.Data.Length > parsed.TotalBytes) {
                    RemoveAssembly(parsed.TransferId);
                    return RawChunkResult.Invalid("Raw chunk offset or payload size is invalid.");
                }

                assembly.Chunks[parsed.Index] = parsed.Data;
                assembly.Offsets[parsed.Index] = parsed.Offset;
                assembly.ReceivedCount++;
                assembly.ReceivedBytes += parsed.Data.Length;
                assembly.LastUpdated = DateTimeOffset.UtcNow;
                if (assembly.ReceivedBytes > assembly.TotalBytes) {
                    RemoveAssembly(parsed.TransferId);
                    return RawChunkResult.Invalid("Reassembled raw message exceeded its declared size.");
                }

                if (assembly.ReceivedCount != assembly.TotalChunks)
                    return RawChunkResult.Incomplete;

                if (assembly.ReceivedBytes != assembly.TotalBytes) {
                    RemoveAssembly(parsed.TransferId);
                    return RawChunkResult.Invalid("Reassembled raw message did not match its declared size.");
                }

                byte[] completeBytes = new byte[assembly.TotalBytes];
                int expectedOffset = 0;
                foreach (int index in Enumerable.Range(0, assembly.TotalChunks)) {
                    byte[]? chunk = assembly.Chunks[index];
                    if (chunk is null || assembly.Offsets[index] != expectedOffset) {
                        RemoveAssembly(parsed.TransferId);
                        return RawChunkResult.Invalid("Raw message chunks are missing or out of sequence.");
                    }

                    chunk.CopyTo(completeBytes, expectedOffset);
                    expectedOffset += chunk.Length;
                }

                RemoveAssembly(parsed.TransferId);
                return Decode(completeBytes);
            }
        }

        private static bool TryParseFrame(string frame, out ParsedFrame parsed, out string? error) {
            parsed = default;
            error = null;
            if (!frame.StartsWith(Prefix, StringComparison.Ordinal)) {
                error = "Message does not have the InfiniFrame raw chunk prefix.";
                return false;
            }

            if (Encoding.UTF8.GetByteCount(frame) > MaximumFrameSizeBytes) {
                error = "Raw chunk frame exceeds the native transport frame limit.";
                return false;
            }

            int headerEnd = frame.IndexOf('\n', Prefix.Length);
            if (headerEnd < 0) {
                error = "Raw chunk header is missing its payload separator.";
                return false;
            }

            try {
                string headerJson = frame.Substring(Prefix.Length, headerEnd - Prefix.Length);
                using JsonDocument document = JsonDocument.Parse(headerJson);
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
                    || !root.TryGetProperty("offset", out JsonElement offsetElement)
                    || !offsetElement.TryGetInt32(out int offset)) {
                    error = "Raw chunk header is missing required fields.";
                    return false;
                }

                if (totalBytes < 0
                    || totalChunks <= 0
                    || index < 0
                    || index >= totalChunks
                    || (totalBytes == 0 && (index != 0 || totalChunks != 1 || offset != 0))) {
                    error = "Raw chunk header has invalid size or sequence metadata.";
                    return false;
                }

                byte[] data = Encoding.UTF8.GetBytes(frame[(headerEnd + 1)..]);
                parsed = new ParsedFrame(
                    transferIdElement.GetString()!,
                    index,
                    totalChunks,
                    totalBytes,
                    offset,
                    data
                );
                return true;
            }
            catch (JsonException) {
                error = "Raw chunk header JSON is malformed.";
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
            if (_assemblies.Remove(transferId, out RawChunkAssembly? assembly))
                _reservedBytes -= assembly.TotalBytes;
        }

        private static RawChunkResult Decode(byte[] bytes) {
            try {
                return RawChunkResult.Complete(StrictUtf8.GetString(bytes));
            }
            catch (DecoderFallbackException) {
                return RawChunkResult.Invalid("Reassembled raw message is not valid UTF-8.");
            }
        }
    }

    internal readonly record struct RawChunkResult(bool IsComplete, bool IsInvalid, string? Message, string? Error) {
        internal static RawChunkResult Incomplete { get; } = new(false, false, null, null);
        internal static RawChunkResult Complete(string message) => new(true, false, message, null);
        internal static RawChunkResult Invalid(string error) => new(false, true, null, error);
    }

    private sealed class RawChunkAssembly(ParsedFrame firstFrame, string? origin) {
        internal int TotalChunks { get; } = firstFrame.TotalChunks;
        internal int TotalBytes { get; } = firstFrame.TotalBytes;
        internal string? Origin { get; } = origin;
        internal byte[]?[] Chunks { get; } = new byte[firstFrame.TotalChunks][];
        internal int[] Offsets { get; } = new int[firstFrame.TotalChunks];
        internal int ReceivedCount { get; set; }
        internal int ReceivedBytes { get; set; }
        internal DateTimeOffset LastUpdated { get; set; } = DateTimeOffset.UtcNow;
    }

    private readonly record struct ChunkPart(int Offset, string Text);
    private readonly record struct ParsedFrame(
        string TransferId,
        int Index,
        int TotalChunks,
        int TotalBytes,
        int Offset,
        byte[] Data
    );
}

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;

namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class RawMessageChunkReassembler {
    private const int MaximumConcurrentTransfers = 4;
    private static readonly TimeSpan TransferLifetime = TimeSpan.FromSeconds(30);
    private readonly object _gate = new();
    private readonly Dictionary<string, RawChunkAssembly> _assemblies = new(StringComparer.Ordinal);
    private int _reservedBytes;

    internal RawMessageChunkResult Add(string frame, int maximumMessageSizeBytes, string? origin) {
        if (!TryParseFrame(frame, out RawParsedFrame parsed, out string? error))
            return RawMessageChunkResult.Invalid(error!);

        if (parsed.TotalBytes > maximumMessageSizeBytes)
            return RawMessageChunkResult.Invalid("Raw message exceeds the configured per-window limit.");

        if (parsed.TotalChunks == 1) {
            if (parsed.Index != 0
                || parsed.Offset != 0
                || parsed.Data.Length > WebMessageSizeLimits.TransportChunkDataSizeBytes
                || parsed.Data.Length != parsed.TotalBytes)
                return RawMessageChunkResult.Invalid("Raw message chunk metadata does not match its payload.");
            return Decode(parsed.Data);
        }

        if (parsed.TotalBytes == 0
            || parsed.TotalChunks > parsed.TotalBytes / (WebMessageSizeLimits.TransportChunkDataSizeBytes - 3) + 2)
            return RawMessageChunkResult.Invalid("Raw message chunk count is invalid.");

        lock (_gate) {
            RemoveExpiredAssemblies();
            if (!_assemblies.TryGetValue(parsed.TransferId, out RawChunkAssembly? assembly)) {
                int aggregateLimit = Math.Min(
                    WebMessageSizeLimits.MaximumSizeBytes,
                    maximumMessageSizeBytes * 2
                );
                if (_assemblies.Count >= MaximumConcurrentTransfers
                    || _reservedBytes + parsed.TotalBytes > aggregateLimit)
                    return RawMessageChunkResult.Invalid("Too many raw web-message transfers are active.");

                assembly = new RawChunkAssembly(parsed, origin);
                _assemblies.Add(parsed.TransferId, assembly);
                _reservedBytes += parsed.TotalBytes;
            }

            if (assembly.TotalChunks != parsed.TotalChunks
                || assembly.TotalBytes != parsed.TotalBytes
                || !string.Equals(assembly.Origin, origin, StringComparison.Ordinal)) {
                RemoveAssembly(parsed.TransferId);
                return RawMessageChunkResult.Invalid("Raw chunk metadata or origin changed during reassembly.");
            }

            byte[]? previous = assembly.Chunks[parsed.Index];
            if (previous is not null) {
                if (assembly.Offsets[parsed.Index] != parsed.Offset
                    || !previous.AsSpan().SequenceEqual(parsed.Data)) {
                    RemoveAssembly(parsed.TransferId);
                    return RawMessageChunkResult.Invalid("Conflicting duplicate raw web-message chunk.");
                }

                return RawMessageChunkResult.Incomplete;
            }

            if (parsed.Data.Length == 0
                || parsed.Data.Length > WebMessageSizeLimits.TransportChunkDataSizeBytes
                || parsed.Offset < 0
                || (long)parsed.Offset + parsed.Data.Length > parsed.TotalBytes) {
                RemoveAssembly(parsed.TransferId);
                return RawMessageChunkResult.Invalid("Raw chunk offset or payload size is invalid.");
            }

            assembly.Chunks[parsed.Index] = parsed.Data;
            assembly.Offsets[parsed.Index] = parsed.Offset;
            assembly.ReceivedCount++;
            assembly.ReceivedBytes += parsed.Data.Length;
            assembly.LastUpdated = DateTimeOffset.UtcNow;
            if (assembly.ReceivedBytes > assembly.TotalBytes) {
                RemoveAssembly(parsed.TransferId);
                return RawMessageChunkResult.Invalid("Reassembled raw message exceeded its declared size.");
            }

            if (assembly.ReceivedCount != assembly.TotalChunks)
                return RawMessageChunkResult.Incomplete;

            if (assembly.ReceivedBytes != assembly.TotalBytes) {
                RemoveAssembly(parsed.TransferId);
                return RawMessageChunkResult.Invalid("Reassembled raw message did not match its declared size.");
            }

            byte[] completeBytes = new byte[assembly.TotalBytes];
            int expectedOffset = 0;
            foreach (int index in Enumerable.Range(0, assembly.TotalChunks)) {
                byte[]? chunk = assembly.Chunks[index];
                if (chunk is null || assembly.Offsets[index] != expectedOffset) {
                    RemoveAssembly(parsed.TransferId);
                    return RawMessageChunkResult.Invalid("Raw message chunks are missing or out of sequence.");
                }

                chunk.CopyTo(completeBytes, expectedOffset);
                expectedOffset += chunk.Length;
            }

            RemoveAssembly(parsed.TransferId);
            return Decode(completeBytes);
        }
    }

    private static bool TryParseFrame(string frame, out RawParsedFrame parsed, out string? error) {
        parsed = default;
        error = null;
        if (!RawMessageChunkProtocol.IsFrame(frame)) {
            error = "Message does not have the InfiniFrame raw chunk prefix.";
            return false;
        }

        if (Encoding.UTF8.GetByteCount(frame) > RawMessageChunkProtocol.MaximumFrameSizeBytes) {
            error = "Raw chunk frame exceeds the native transport frame limit.";
            return false;
        }

        int headerEnd = frame.IndexOf('\n', RawMessageChunkProtocol.Prefix.Length);
        if (headerEnd < 0) {
            error = "Raw chunk header is missing its payload separator.";
            return false;
        }

        try {
            string headerJson = frame.Substring(
                RawMessageChunkProtocol.Prefix.Length,
                headerEnd - RawMessageChunkProtocol.Prefix.Length
            );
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
                || totalBytes == 0 && (index != 0 || totalChunks != 1 || offset != 0)) {
                error = "Raw chunk header has invalid size or sequence metadata.";
                return false;
            }

            byte[] data = Encoding.UTF8.GetBytes(frame[(headerEnd + 1)..]);
            parsed = new RawParsedFrame(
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

    private static RawMessageChunkResult Decode(byte[] bytes) {
        try {
            return RawMessageChunkResult.Complete(RawMessageChunkProtocol.StrictUtf8.GetString(bytes));
        }
        catch (DecoderFallbackException) {
            return RawMessageChunkResult.Invalid("Reassembled raw message is not valid UTF-8.");
        }
    }
}

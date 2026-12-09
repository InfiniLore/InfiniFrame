// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;

namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class InteropMessageChunkReassembler {
    private const int MaximumConcurrentTransfers = 4;
    private static readonly TimeSpan TransferLifetime = TimeSpan.FromSeconds(30);
    private readonly object _gate = new();
    private readonly Dictionary<string, ByteChunkAssembly> _assemblies = new(StringComparer.Ordinal);
    private int _reservedBytes;

    internal InteropMessageChunkResult Add(
        string frame,
        int maximumMessageSizeBytes,
        string? origin
    ) {
        if (!InteropMessageChunkProtocol.IsFrame(frame))
            return InteropMessageChunkResult.Invalid("Message does not have the InfiniFrame chunk prefix.");
        if (Encoding.UTF8.GetByteCount(frame) > InteropMessageChunkProtocol.MaximumFrameSizeBytes)
            return InteropMessageChunkResult.Invalid("Chunk frame exceeds the native transport frame limit.");

        if (!TryParseFrame(frame.AsSpan(InteropMessageChunkProtocol.Prefix.Length), out ParsedFrame parsed, out string? error))
            return InteropMessageChunkResult.Invalid(error!);

        lock (_gate) {
            RemoveExpiredAssemblies();
            if (parsed.TotalBytes > maximumMessageSizeBytes)
                return InteropMessageChunkResult.Invalid("Reassembled message exceeds the configured per-window limit.");

            if (!_assemblies.TryGetValue(parsed.TransferId, out ByteChunkAssembly? assembly)) {
                int aggregateLimit = Math.Min(
                    WebMessageSizeLimits.MaximumSizeBytes,
                    maximumMessageSizeBytes * 2
                );
                if (_assemblies.Count >= MaximumConcurrentTransfers
                    || _reservedBytes + parsed.TotalBytes > aggregateLimit)
                    return InteropMessageChunkResult.Invalid("Too many web-message transfers are active.");

                assembly = new ByteChunkAssembly(parsed, origin);
                _assemblies.Add(parsed.TransferId, assembly);
                _reservedBytes += parsed.TotalBytes;
            }

            if (assembly.TotalChunks != parsed.TotalChunks
                || assembly.TotalBytes != parsed.TotalBytes
                || !string.Equals(assembly.Origin, origin, StringComparison.Ordinal)) {
                RemoveAssembly(parsed.TransferId);
                return InteropMessageChunkResult.Invalid("Chunk metadata or origin changed during reassembly.");
            }

            byte[]? previous = assembly.Chunks[parsed.Index];
            if (previous is not null) {
                if (!previous.AsSpan().SequenceEqual(parsed.Data)) {
                    RemoveAssembly(parsed.TransferId);
                    return InteropMessageChunkResult.Invalid("Conflicting duplicate web-message chunk.");
                }

                return InteropMessageChunkResult.Incomplete;
            }

            assembly.Chunks[parsed.Index] = parsed.Data;
            assembly.ReceivedCount++;
            assembly.ReceivedBytes += parsed.Data.Length;
            assembly.LastUpdated = DateTimeOffset.UtcNow;
            if (assembly.ReceivedBytes > assembly.TotalBytes) {
                RemoveAssembly(parsed.TransferId);
                return InteropMessageChunkResult.Invalid("Reassembled web message exceeded its declared size.");
            }

            if (assembly.ReceivedCount != assembly.TotalChunks)
                return InteropMessageChunkResult.Incomplete;

            if (assembly.ReceivedBytes != assembly.TotalBytes) {
                RemoveAssembly(parsed.TransferId);
                return InteropMessageChunkResult.Invalid("Reassembled web message did not match its declared size.");
            }

            byte[] completeBytes = new byte[assembly.TotalBytes];
            int destinationOffset = 0;
            foreach (byte[]? chunk in assembly.Chunks) {
                if (chunk is null) {
                    RemoveAssembly(parsed.TransferId);
                    return InteropMessageChunkResult.Invalid("Reassembled web message is missing a chunk.");
                }

                chunk.CopyTo(completeBytes, destinationOffset);
                destinationOffset += chunk.Length;
            }

            RemoveAssembly(parsed.TransferId);
            try {
                return InteropMessageChunkResult.Complete(new UTF8Encoding(false, true).GetString(completeBytes));
            }
            catch (DecoderFallbackException) {
                return InteropMessageChunkResult.Invalid("Reassembled web message is not valid UTF-8.");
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

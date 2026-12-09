// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class RawChunkAssembly(RawParsedFrame firstFrame, string? origin) {
    internal int TotalChunks { get; } = firstFrame.TotalChunks;
    internal int TotalBytes { get; } = firstFrame.TotalBytes;
    internal string? Origin { get; } = origin;
    internal byte[]?[] Chunks { get; } = new byte[firstFrame.TotalChunks][];
    internal int[] Offsets { get; } = new int[firstFrame.TotalChunks];
    internal int ReceivedCount { get; set; }
    internal int ReceivedBytes { get; set; }
    internal DateTimeOffset LastUpdated { get; set; } = DateTimeOffset.UtcNow;
}

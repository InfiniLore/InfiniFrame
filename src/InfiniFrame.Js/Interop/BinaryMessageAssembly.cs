// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class BinaryMessageAssembly(BinaryMessageHeader header, string? origin) {
    internal int TotalChunks { get; } = header.TotalChunks;
    internal int TotalBytes { get; } = header.TotalBytes;
    internal string? Origin { get; } = origin;
    internal byte[]?[] Chunks { get; } = new byte[header.TotalChunks][];
    internal int[] Offsets { get; } = new int[header.TotalChunks];
    internal int ReceivedCount { get; set; }
    internal int ReceivedBytes { get; set; }
    internal DateTimeOffset LastUpdated { get; set; } = DateTimeOffset.UtcNow;
}

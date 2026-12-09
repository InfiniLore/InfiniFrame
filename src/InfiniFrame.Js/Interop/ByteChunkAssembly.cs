// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public sealed class ByteChunkAssembly(ParsedFrame firstFrame, string? origin) {
    public int TotalChunks { get; } = firstFrame.TotalChunks;
    public int TotalBytes { get; } = firstFrame.TotalBytes;
    public string? Origin { get; } = origin;
    public byte[]?[] Chunks { get; } = new byte[firstFrame.TotalChunks][];
    public int ReceivedCount { get; set; }
    public int ReceivedBytes { get; set; }
    public DateTimeOffset LastUpdated { get; set; } = DateTimeOffset.UtcNow;
}

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal readonly record struct BinaryMessageChunkResult(byte[]? Payload, string? Error, bool IsComplete) {
    internal static BinaryMessageChunkResult Incomplete => new(null, null, false);
    internal static BinaryMessageChunkResult Complete(byte[] payload) => new(payload, null, true);
    internal static BinaryMessageChunkResult Invalid(string error) => new(null, error, false);
    internal bool IsInvalid => Error is not null;
}

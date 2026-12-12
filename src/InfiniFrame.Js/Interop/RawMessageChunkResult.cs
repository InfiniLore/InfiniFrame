// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal readonly record struct RawMessageChunkResult(
    bool IsComplete,
    bool IsInvalid,
    string? Message,
    string? Error
) {
    internal static RawMessageChunkResult Incomplete { get; } = new(false, false, null, null);
    internal static RawMessageChunkResult Complete(string message) => new(true, false, message, null);
    internal static RawMessageChunkResult Invalid(string error) => new(false, true, null, error);
}

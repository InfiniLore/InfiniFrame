// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal readonly record struct InteropMessageChunkResult(
    bool IsComplete,
    bool IsInvalid,
    string? Message,
    string? Error
) {
    internal static InteropMessageChunkResult Incomplete { get; } = new(false, false, null, null);
    internal static InteropMessageChunkResult Complete(string message) => new(true, false, message, null);
    internal static InteropMessageChunkResult Invalid(string error) => new(false, true, null, error);
}

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>A bounded, buffered request received by a custom-scheme handler.</summary>
/// <param name="Scheme">The normalized URI scheme.</param>
/// <param name="Uri">The complete request URI.</param>
/// <param name="Method">The HTTP method, or <c>GET</c> if the platform does not provide one.</param>
/// <param name="Headers">Request headers, preserving multiple values for each header name.</param>
/// <param name="Body">A memory-backed stream containing the buffered request body, if present.</param>
public sealed record CustomSchemeRequest(
    string Scheme,
    string Uri,
    string Method,
    IReadOnlyDictionary<string, string[]> Headers,
    Stream? Body
);

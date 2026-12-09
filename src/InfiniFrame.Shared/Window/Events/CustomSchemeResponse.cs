// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>The status, headers, and body returned by a request-aware custom-scheme handler.</summary>
public sealed record CustomSchemeResponse {
    /// <summary>The HTTP status code. Defaults to 200.</summary>
    public int StatusCode { get; init; } = 200;

    /// <summary>An optional HTTP reason phrase.</summary>
    public string? ReasonPhrase { get; init; }

    /// <summary>
    ///     Response headers. Repeated values are emitted as separate header lines where supported;
    ///     platform APIs that only accept one value join them with commas.
    /// </summary>
    public IReadOnlyDictionary<string, string[]> Headers { get; init; }
        = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     The response body stream. It is consumed before the native response completes and then disposed.
    ///     Schemes with streaming responses enabled pull from this stream in bounded chunks.
    /// </summary>
    public Stream? Body { get; init; }
}

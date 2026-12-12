// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Controls the security and origin behavior of one registered custom URI scheme.</summary>
public sealed record CustomSchemeOptions {
    /// <summary>Allows URLs for the scheme to contain an authority component, such as <c>scheme://host</c>.</summary>
    public bool HasAuthorityComponent { get; init; }

    /// <summary>Opts the scheme into secure-context treatment where the platform supports it.</summary>
    public bool TreatAsSecure { get; init; }

    /// <summary>Enables cross-origin access for the scheme where the platform supports it.</summary>
    public bool EnableCors { get; init; }

    /// <summary>Origins allowed to access resources from this scheme. Empty means same-origin only.</summary>
    public IReadOnlyList<string> AllowedOrigins { get; init; } = Array.Empty<string>();

    /// <summary>
    ///     Enables a per-window managed cookie jar for this scheme. InfiniFrame captures response
    ///     <c>Set-Cookie</c> headers and adds matching cookies to later requests. Since native
    ///     custom-scheme callbacks do not expose the browser's fetch credentials mode, enabling
    ///     this option opts the scheme into credentials-included behavior for eligible requests.
    /// </summary>
    public bool EnableManagedCookieJar { get; init; }

    /// <summary>
    ///     Enables pull-based response-body streaming for this scheme. Native WebViews read the
    ///     response in bounded chunks instead of requiring a single contiguous response buffer.
    ///     Request bodies remain subject to the native transport limit.
    /// </summary>
    public bool EnableStreamingResponses { get; init; }

    /// <summary>
    ///     Maximum request-body bytes delivered to the handler. Defaults to 16 MiB.
    ///     Set to <see langword="null"/> to enforce no total byte quota while the request
    ///     body is consumed as a stream.
    /// </summary>
    public long? MaximumRequestBodyBytes { get; init; } = CustomSchemeTransportLimits.MaximumRequestBodyBytes;

    /// <summary>The legacy application-scheme defaults retained for <c>app://localhost</c>.</summary>
    public static CustomSchemeOptions ApplicationDefaults { get; } = new() {
        HasAuthorityComponent = true,
        TreatAsSecure = true,
        EnableCors = true,
        AllowedOrigins = Array.AsReadOnly(new[] { "app://localhost" })
    };
}

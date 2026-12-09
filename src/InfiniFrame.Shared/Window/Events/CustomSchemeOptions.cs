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

    /// <summary>The legacy application-scheme defaults retained for <c>app://localhost</c>.</summary>
    public static CustomSchemeOptions ApplicationDefaults { get; } = new() {
        HasAuthorityComponent = true,
        TreatAsSecure = true,
        EnableCors = true,
        AllowedOrigins = Array.AsReadOnly(new[] { "app://localhost" })
    };
}

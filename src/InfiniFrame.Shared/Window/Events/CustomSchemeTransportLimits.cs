// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Bounds applied to buffered custom-scheme requests and response metadata.</summary>
public static class CustomSchemeTransportLimits {
    /// <summary>Maximum buffered incoming request body size, in bytes.</summary>
    public const int MaximumRequestBodyBytes = 16 * 1024 * 1024;
    /// <summary>Maximum number of headers accepted on one custom-scheme request.</summary>
    public const int MaximumHeaderCount = 128;
    /// <summary>Maximum UTF-8 bytes used by request or response header names and values.</summary>
    public const int MaximumHeaderBytes = 32 * 1024;
}

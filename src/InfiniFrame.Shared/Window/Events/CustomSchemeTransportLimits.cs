// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Default custom-scheme request-body and response-header limits.</summary>
public static class CustomSchemeTransportLimits {
    /// <summary>Default request-body quota for custom schemes that do not override it.</summary>
    public const int MaximumRequestBodyBytes = 16 * 1024 * 1024;
    /// <summary>Maximum response body size when a scheme uses buffered response mode.</summary>
    public const ulong MaximumBufferedResponseBodyBytes = 256UL * 1024 * 1024;
    /// <summary>Maximum number of headers accepted on one custom-scheme request.</summary>
    public const int MaximumHeaderCount = 128;
    /// <summary>Maximum UTF-8 bytes used by request or response header names and values.</summary>
    public const int MaximumHeaderBytes = 32 * 1024;
}

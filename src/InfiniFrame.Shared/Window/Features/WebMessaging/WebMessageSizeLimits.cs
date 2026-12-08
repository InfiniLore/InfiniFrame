// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------

/// <summary>Limits used by the versioned InfiniFrame web-message protocol.</summary>
public static class WebMessageSizeLimits {
    /// <summary>The default maximum serialized message size: 16 MiB.</summary>
    public const int DefaultSizeBytes = 16 * 1024 * 1024;

    /// <summary>The smallest configurable maximum: 128 KiB.</summary>
    public const int MinimumSizeBytes = 128 * 1024;

    /// <summary>The largest configurable assembled message size: 64 MiB.</summary>
    public const int MaximumSizeBytes = 64 * 1024 * 1024;

    /// <summary>The unencoded data size in each internal transport chunk: 64 KiB.</summary>
    public const int TransportChunkDataSizeBytes = 64 * 1024;
}

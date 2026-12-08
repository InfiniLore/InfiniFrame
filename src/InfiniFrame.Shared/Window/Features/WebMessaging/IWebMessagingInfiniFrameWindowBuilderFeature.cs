// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------

/// <summary>Configures per-window web-message size limits before the window is built.</summary>
public interface IWebMessagingInfiniFrameWindowBuilderFeature {
    /// <summary>Gets the maximum serialized message size accepted for this window, in UTF-8 bytes.</summary>
    int MaximumMessageSizeBytes { get; }

    /// <summary>
    /// Sets the maximum complete serialized message size accepted for this window.
    /// Values must be between <see cref="WebMessageSizeLimits.MinimumSizeBytes"/>
    /// and <see cref="WebMessageSizeLimits.MaximumSizeBytes"/>.
    /// </summary>
    void SetMaximumMessageSizeBytes(int maximumMessageSizeBytes);
}

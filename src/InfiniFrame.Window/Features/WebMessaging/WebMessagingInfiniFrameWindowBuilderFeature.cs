// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.Window.Features.WebMessaging;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------

/// <inheritdoc cref="IWebMessagingInfiniFrameWindowBuilderFeature"/>
public sealed class WebMessagingInfiniFrameWindowBuilderFeature : IWebMessagingInfiniFrameWindowBuilderFeature {
    /// <inheritdoc />
    public int MaximumMessageSizeBytes { get; private set; } = WebMessageSizeLimits.DefaultSizeBytes;

    /// <inheritdoc />
    public void SetMaximumMessageSizeBytes(int maximumMessageSizeBytes) {
        if (maximumMessageSizeBytes is < WebMessageSizeLimits.MinimumSizeBytes or > WebMessageSizeLimits.MaximumSizeBytes)
            throw new ArgumentOutOfRangeException(
                nameof(maximumMessageSizeBytes),
                maximumMessageSizeBytes,
                $"The maximum web-message size must be between " +
                $"{WebMessageSizeLimits.MinimumSizeBytes} and " +
                $"{WebMessageSizeLimits.MaximumSizeBytes} UTF-8 bytes.");

        MaximumMessageSizeBytes = maximumMessageSizeBytes;
    }
}

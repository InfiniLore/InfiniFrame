// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------

/// <summary>Fluent configuration methods for web messaging on a window builder.</summary>
public static class WebMessagingInfiniFrameWindowBuilderFeatureExtensions {
    /// <summary>Provides fluent extensions for the WebMessaging feature on the builder.</summary>
    extension(IInfiniFrameWindowBuilder builder) {
        /// <summary>
        /// Sets the maximum complete serialized web message accepted for this window.
        /// The default is 16 MiB; valid values range from 128 KiB to 64 MiB.
        /// </summary>
        /// <param name="maximumMessageSizeBytes">Maximum UTF-8 bytes for one message.</param>
        /// <returns>The same builder for chaining.</returns>
        public IInfiniFrameWindowBuilder SetMaxWebMessageSizeBytes(int maximumMessageSizeBytes) {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Features.WebMessaging.SetMaximumMessageSizeBytes(maximumMessageSizeBytes);
            return builder;
        }
    }
}

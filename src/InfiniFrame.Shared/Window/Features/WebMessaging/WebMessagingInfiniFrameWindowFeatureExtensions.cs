// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Fluent extension methods for <see cref="IWebMessagingInfiniFrameWindowFeature"/> on <see cref="IInfiniFrameWindow"/>.
/// </summary>
public static class WebMessagingInfiniFrameWindowFeatureExtensions {
    /// <summary>Provides fluent extensions for the WebMessaging feature on the window.</summary>
    /// <param name="window">The window instance.</param>
    extension(IInfiniFrameWindow window) {
        /// <summary>
        ///     Sends a message to the native window's browser control JavaScript context.
        /// </summary>
        /// <param name="message">The message to send as a string.</param>
        public void SendWebMessage(string message) {
            window.Features.WebMessaging.SendWebMessage(message);
        }
        /// <summary>
        ///     Sends a message asynchronously to the native window's browser control JavaScript context.
        /// </summary>
        /// <param name="message">The message to send as a string.</param>
        /// <param name="ct">A cancellation token to cancel the operation.</param>
        /// <returns>A <see cref="ValueTask" /> representing the asynchronous operation.</returns>
        public ValueTask SendWebMessageAsync(string message, CancellationToken ct = default) => window.Features.WebMessaging.SendWebMessageAsync(message, ct);
        /// <summary>Sends raw UTF-8 text without wrapping it in an envelope.</summary>
        /// <param name="message">The complete application-framed text message.</param>
        public void SendWebMessageText(string message) => window.Features.WebMessaging.SendWebMessageText(message);
        /// <summary>Asynchronously submits raw UTF-8 text without wrapping it in an envelope.</summary>
        /// <param name="message">The complete application-framed text message.</param>
        /// <param name="ct">A cancellation token to cancel local submission.</param>
        public ValueTask SendWebMessageTextAsync(string message, CancellationToken ct = default)
            => window.Features.WebMessaging.SendWebMessageTextAsync(message, ct);
        /// <summary>Sends arbitrary bytes to the page using the versioned byte transport.</summary>
        /// <param name="message">The bytes to send. The transport takes its own copy.</param>
        public void SendWebMessageBytes(ReadOnlyMemory<byte> message) => window.Features.WebMessaging.SendWebMessageBytes(message);
        /// <summary>Asynchronously submits arbitrary bytes to the page.</summary>
        /// <param name="message">The bytes to send. The transport takes its own copy before returning.</param>
        /// <param name="ct">A cancellation token to cancel local submission.</param>
        public ValueTask SendWebMessageBytesAsync(ReadOnlyMemory<byte> message, CancellationToken ct = default)
            => window.Features.WebMessaging.SendWebMessageBytesAsync(message, ct);
        /// <summary>
        ///     Sends a web message and waits for the JavaScript router to acknowledge receipt.
        /// </summary>
        /// <param name="message">The message to send as a string.</param>
        /// <param name="ct">A cancellation token to cancel the operation.</param>
        /// <returns>A <see cref="Task"/> that completes when the message has been acknowledged.</returns>
        public Task SendWebMessageWithAcknowledgementAsync(
            string message,
            CancellationToken ct = default
        ) => window.Features.WebMessaging.SendWebMessageWithAcknowledgementAsync(message, ct);
    }

}

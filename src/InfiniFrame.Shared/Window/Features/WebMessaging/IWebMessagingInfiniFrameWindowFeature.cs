// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Provides the web messaging channel for sending and receiving messages between C# and JavaScript.
/// </summary>
public interface IWebMessagingInfiniFrameWindowFeature {
    /// <summary>Gets the maximum complete serialized message size accepted for this window, in UTF-8 bytes.</summary>
    int MaximumMessageSizeBytes => WebMessageSizeLimits.DefaultSizeBytes;

    /// <summary>
    ///     Sends a message to the native window's browser control JavaScript context.
    /// </summary>
    /// <param name="message">The message to send as a string.</param>
    void SendWebMessage(string message);

    /// <summary>
    ///     Enqueues a message on the owning native UI loop. Completion means local browser submission only.
    /// </summary>
    /// <param name="message">The message to send as a string.</param>
    /// <param name="ct">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="ValueTask" /> representing the asynchronous operation.</returns>
    ValueTask SendWebMessageAsync(string message, CancellationToken ct = default);

    /// <summary>
    ///     Sends raw UTF-8 text through the raw chunk transport without creating a JSON envelope or
    ///     base64-encoding the text.
    /// </summary>
    /// <param name="message">The complete application-framed text message.</param>
    void SendWebMessageText(string message);

    /// <summary>Asynchronously submits raw UTF-8 text through the raw chunk transport.</summary>
    /// <param name="message">The complete application-framed text message.</param>
    /// <param name="ct">A cancellation token to cancel local submission.</param>
    ValueTask SendWebMessageTextAsync(string message, CancellationToken ct = default);

    /// <summary>
    /// Sends arbitrary bytes through the versioned byte transport. String-only WebView adapters use an
    /// internal base64 fallback; callers pass the original bytes and must not encode them themselves.
    /// The payload is copied before asynchronous submission and is limited by <see cref="MaximumMessageSizeBytes"/>.
    /// </summary>
    void SendWebMessageBytes(ReadOnlyMemory<byte> message);

    /// <summary>Asynchronously submits a copied byte payload through the versioned byte transport.</summary>
    ValueTask SendWebMessageBytesAsync(ReadOnlyMemory<byte> message, CancellationToken ct = default);

    /// <summary>
    ///     Sends an InfiniFrame envelope and waits until the JavaScript message router acknowledges receipt.
    /// </summary>
    /// <param name="message">The message to send as a string.</param>
    /// <param name="ct">A cancellation token to cancel the operation.</param>
    /// <returns>A <see cref="Task" /> that completes when the message has been acknowledged.</returns>
    Task SendWebMessageWithAcknowledgementAsync(string message, CancellationToken ct = default);
}

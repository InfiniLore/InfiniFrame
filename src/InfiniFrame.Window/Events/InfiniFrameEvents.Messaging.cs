// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text.Json;
using System.Runtime.InteropServices;
using InfiniFrame.Js.Interop;
using InfiniFrame.Utilities;
using Microsoft.Extensions.Logging;

namespace InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public partial class InfiniFrameEvents {
    private readonly InteropMessageChunkReassembler _webMessageReassembler = new();
    private readonly RawMessageChunkReassembler _rawWebMessageReassembler = new();

    // -----------------------------------------------------------------------------------------------------------------
    // Methods
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    ///     Invokes registered user-defined handler methods when the native window sends a message.
    /// </summary>
    public void OnWebMessageReceived(string message, string? origin = null) {
        while (true) {
            // Sender is a property of the events instance rather than a parameter of this method, so the failure is
            // reported as an invalid state instead of an ArgumentNullException with a misleading parameter name.
            IInfiniFrameWindow sender = Sender ?? throw new InvalidOperationException("The events instance is not attached to a window.");
            ArgumentNullException.ThrowIfNull(message);

            InfiniFrameWindowLifecycleState state = sender.LifecycleState;
            // Document scripts can post during parsing, before NavigationCompleted
            // advances the window from Creating to Ready. Native WebView message
            // delivery itself proves that the transport is live; only reject work
            // before creation or once close has been requested.
            if (state is < InfiniFrameWindowLifecycleState.Creating or >= InfiniFrameWindowLifecycleState.CloseRequested) {
                return;
            }

            if (string.IsNullOrWhiteSpace(message)) {
                Logger.LogDebug("Rejected empty web message");
                return;
            }

            int maximumMessageSizeBytes = GetMaximumMessageSizeBytes(sender);

            if (RawMessageChunkProtocol.IsFrame(message)) {
                RawMessageChunkResult rawChunk =
                    _rawWebMessageReassembler.Add(message, maximumMessageSizeBytes, origin);
                if (rawChunk.IsInvalid) {
                    Logger.LogWarning("Rejected raw web-message chunk: {Reason}", rawChunk.Error);
                    return;
                }

                if (!rawChunk.IsComplete) return;
                EventsStore.RawWebMessageReceived.Invoke(
                    sender,
                    new InfiniFrameWebMessageReceivedEvent(rawChunk.Message!, origin)
                );
                return;
            }

            if (InteropMessageChunkProtocol.IsFrame(message)) {
                InteropMessageChunkResult chunk = _webMessageReassembler.Add(message, maximumMessageSizeBytes, origin);
                if (chunk.IsInvalid) {
                    Logger.LogWarning("Rejected web-message chunk: {Reason}", chunk.Error);
                    return;
                }

                if (!chunk.IsComplete) return;

                message = chunk.Message!;
                continue;

            }

            InteropEnvelopeParseResult parseResult = InteropEnvelopeProtocol.ParseIncomingMessageWithLimit(message, maximumMessageSizeBytes);

            switch (parseResult) {
                case { IsBlazor: true }:
                case { IsIgnored: true }:
                    EventsStore.WebMessageReceived.Invoke(sender, new InfiniFrameWebMessageReceivedEvent(message, origin));
                    return;

                case { IsSuccess: false }:
                    Logger.LogWarning("Rejected invalid web message: {Reason}", parseResult.Error ?? "Unknown error");
                    return;
            }

            string messageId = parseResult.MessageId!;
            string? payload = parseResult.Payload;

            switch (parseResult.Command) {
                case InteropEnvelopeProtocol.PostCommand:
                    try {
                        if (!EventsStore.WebMessagePostData.TryInvoke(messageId, sender, payload)) {
                            Logger.LogWarning("Failed to handle post data request for message ID '{MessageId}'", messageId);
                        }
                    }
                    catch (Exception ex) when (ExceptionsUtility.IsNonFatalException(ex)) {
                        Logger.LogError(ex, "Unhandled exception while processing postMessage '{MessageId}'", messageId);
                    }

                    return;

                case InteropEnvelopeProtocol.GetCommand:
                    try {
                        if (!EventsStore.WebMessageGetData.TryInvoke(messageId, sender, payload, out string? response)) {
                            SendError(sender, parseResult.RequestId, $"No getMessage handler is registered for message ID '{messageId}'.");
                            return;
                        }

                        SendSuccess(sender, parseResult.RequestId, response);
                    }
                    catch (Exception ex) when (ExceptionsUtility.IsNonFatalException(ex)) {
                        Logger.LogError(ex, "Unhandled exception while processing getMessage '{MessageId}'", messageId);

                        SendError(sender, parseResult.RequestId, $"Unhandled exception while processing '{messageId}'.");
                    }

                    return;

                default:
                    Logger.LogWarning("Unhandled command '{Command}' for message ID '{MessageId}'", parseResult.Command, messageId);
                    return;
            }
        }
    }

    /// <summary>Copies and publishes an arbitrary native byte message during the callback lifetime.</summary>
    public void OnWebMessageBytesReceived(IntPtr bytes, nuint byteLength, string? origin = null) {
        IInfiniFrameWindow sender = Sender
            ?? throw new InvalidOperationException("The events instance is not attached to a window.");
        InfiniFrameWindowLifecycleState state = sender.LifecycleState;
        if (state is < InfiniFrameWindowLifecycleState.Creating or >= InfiniFrameWindowLifecycleState.CloseRequested)
            return;
        int maximumBytes = GetMaximumMessageSizeBytes(sender);
        if (byteLength > (nuint)maximumBytes) {
            Logger.LogWarning("Rejected binary web message exceeding the {MaximumBytes}-byte per-window limit", maximumBytes);
            return;
        }
        if (byteLength > 0 && bytes == IntPtr.Zero) {
            Logger.LogWarning("Rejected binary web message with a null data pointer");
            return;
        }

        byte[] payload = new byte[(int)byteLength];
        if (payload.Length > 0)
            Marshal.Copy(bytes, payload, 0, payload.Length);
        EventsStore.BinaryWebMessageReceived.Invoke(
            sender,
            new InfiniFrameBinaryWebMessageReceivedEvent(payload, origin)
        );
    }

    private static int GetMaximumMessageSizeBytes(IInfiniFrameWindow sender) {
        try {
            int configuredMaximum = sender.Features.WebMessaging.MaximumMessageSizeBytes;
            if (configuredMaximum is >= WebMessageSizeLimits.MinimumSizeBytes
                and <= WebMessageSizeLimits.MaximumSizeBytes)
                return configuredMaximum;
        }
        catch (Exception exception) when (exception is NotSupportedException or NullReferenceException) {
            // A minimal window implementation may not expose runtime features.
        }

        return WebMessageSizeLimits.DefaultSizeBytes;
    }

    private static void SendSuccess(IInfiniFrameWindow window, string? requestId, string? data) {
        string responsePayloadJson = JsonSerializer.Serialize(
            new InteropGetMessageSuccessResponse {
                RequestId = requestId,
                Success = true,
                Data = data
            },
            InteropGetMessageJsonContext.Default.InteropGetMessageSuccessResponse
        );

        string responseEnvelope = InteropEnvelopeProtocol.CreateEnvelopeMessage(
            JsHandlerNames.GetResponse,
            responsePayloadJson,
            InteropEnvelopeProtocol.GetCommand,
            requestId
        );

        window.SendWebMessage(responseEnvelope);
    }

    private static void SendError(IInfiniFrameWindow window, string? requestId, string error) {
        string responsePayloadJson = JsonSerializer.Serialize(
            new InteropGetMessageErrorResponse {
                RequestId = requestId,
                Success = false,
                Error = error
            },
            InteropGetMessageJsonContext.Default.InteropGetMessageErrorResponse
        );

        string responseEnvelope = InteropEnvelopeProtocol.CreateEnvelopeMessage(
            JsHandlerNames.GetResponse,
            responsePayloadJson,
            InteropEnvelopeProtocol.GetCommand,
            requestId
        );

        window.SendWebMessage(responseEnvelope);
    }
}

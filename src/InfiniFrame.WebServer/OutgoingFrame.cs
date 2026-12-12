// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Net.WebSockets;

namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed record OutgoingFrame(
    string MessageId,
    int FragmentIndex,
    WebSocketMessageType Type,
    byte[] Payload,
    bool EndOfMessage,
    bool IsClose,
    WebSocketCloseStatus CloseStatus,
    string CloseDescription
) {
    internal static OutgoingFrame Data(
        string messageId,
        int fragmentIndex,
        WebSocketMessageType type,
        byte[] payload,
        bool endOfMessage
    ) => new(messageId, fragmentIndex, type, payload, endOfMessage, false, WebSocketCloseStatus.NormalClosure, "");

    internal static OutgoingFrame Close(WebSocketCloseStatus closeStatus, string description)
        => new("", 0, WebSocketMessageType.Close, [], true, true, closeStatus, description);
}

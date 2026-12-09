// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using InfiniFrame.Utilities;
using Microsoft.AspNetCore.TestHost;

namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Relays opt-in browser WebSockets to a TestServer WebSocket endpoint over bounded web-message fragments.</summary>
internal sealed class InProcessWebSocketTunnel : IAsyncDisposable {
    internal const string EnableMessage = "__infiniframe:websocket-tunnel:enable:v1";
    private const string FramePrefix = "__infiniframe:websocket-tunnel:v1\n";
    private const int MaximumControlPayloadBytes = 64 * 1024;
    private const long MaximumWebSocketMessageBytes = 256L * 1024 * 1024;

    private readonly TestServer _testServer;
    private readonly string _scheme;
    private readonly Uri _trustedOrigin;
    private readonly CancellationToken _serverStopping;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<TunnelConnectionKey, TunnelConnection> _connections = new();

    internal InProcessWebSocketTunnel(
        TestServer testServer,
        string scheme,
        ILogger logger,
        CancellationToken serverStopping
    ) {
        _testServer = testServer;
        _scheme = scheme;
        _trustedOrigin = new Uri($"{scheme}://localhost/");
        _serverStopping = serverStopping;
        _logger = logger;
    }

    internal void HandleMessage(IInfiniFrameWindow window, string message, string? origin) {
        if (!IsTrustedOrigin(origin)
            || !message.StartsWith(FramePrefix, StringComparison.Ordinal))
            return;

        int separator = message.IndexOf('\n', FramePrefix.Length);
        if (separator < 0)
            return;

        string headerJson = message.Substring(FramePrefix.Length, separator - FramePrefix.Length);
        string payload = message[(separator + 1)..];
        if (Encoding.UTF8.GetByteCount(payload) > MaximumControlPayloadBytes) {
            _logger.LogWarning("Rejected an oversized WebSocket tunnel frame");
            return;
        }

        try {
            using JsonDocument document = JsonDocument.Parse(headerJson);
            JsonElement header = document.RootElement;
            if (header.ValueKind != JsonValueKind.Object
                || !TryReadString(header, "type", out string type)
                || !TryReadString(header, "id", out string connectionId)
                || !Guid.TryParseExact(connectionId, "N", out _))
                return;

            var key = new TunnelConnectionKey(window.Id, connectionId);
            switch (type) {
                case "open":
                    Open(window, key, header, origin!);
                    return;
                case "send":
                    QueueSend(key, header, payload);
                    return;
                case "close":
                    QueueClose(key, header);
                    return;
                case "received":
                    AcknowledgeReceivedFragment(key, header);
                    return;
            }
        }
        catch (JsonException exception) {
            _logger.LogWarning(exception, "Rejected malformed WebSocket tunnel control data");
        }
    }

    internal void CloseWindow(Guid windowId) {
        foreach ((TunnelConnectionKey key, TunnelConnection connection) in _connections) {
            if (key.WindowId != windowId)
                continue;
            CancelConnection(connection);
        }
    }

    internal async Task EnableWindowAsync(IInfiniFrameWindow window) {
        try {
            await window.SendWebMessageTextAsync(EnableMessage).ConfigureAwait(false);
        }
        catch (Exception exception) when (ExceptionsUtility.IsNonFatalException(exception)) {
            _logger.LogDebug(
                exception,
                "Could not enable the in-process WebSocket tunnel for closing window {WindowId}",
                window.Id
            );
        }
    }

    public async ValueTask DisposeAsync() {
        TunnelConnection[] connections = _connections.Values.ToArray();
        foreach (TunnelConnection connection in connections)
            CancelConnection(connection);

        Task[] running = connections
            .Select(static connection => connection.Runner)
            .Where(static task => task is not null)
            .Cast<Task>()
            .ToArray();
        if (running.Length == 0)
            return;
        try {
            await Task.WhenAll(running).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or TimeoutException) {
            // Best-effort close during application shutdown.
        }
    }

    private void Open(
        IInfiniFrameWindow window,
        TunnelConnectionKey key,
        JsonElement header,
        string origin
    ) {
        if (!TryReadString(header, "url", out string url)
            || !TryGetWebSocketUri(url, out Uri? webSocketUri)) {
            SendFrame(window, new TunnelFrameHeader(
                "error",
                key.ConnectionId,
                Reason: "Invalid in-process WebSocket URL."
            ));
            return;
        }

        string[] protocols = ReadStringArray(header, "protocols");
        var connection = new TunnelConnection(window, key, origin, _serverStopping);
        bool added;
        try {
            added = _connections.TryAdd(key, connection);
        }
        catch {
            connection.Dispose();
            throw;
        }

        if (!added) {
            connection.Dispose();
            SendFrame(window, new TunnelFrameHeader(
                "error",
                key.ConnectionId,
                Reason: "Duplicate WebSocket connection id."
            ));
            return;
        }

        connection.Runner = Task.Run(() => RunConnectionAsync(connection, webSocketUri!, protocols));
    }

    private void QueueSend(TunnelConnectionKey key, JsonElement header, string payload) {
        if (!_connections.TryGetValue(key, out TunnelConnection? connection)
            || !TryReadString(header, "messageId", out string messageId)
            || !Guid.TryParseExact(messageId, "N", out _)
            || !TryReadString(header, "opcode", out string opcode)
            || !header.TryGetProperty("fragmentIndex", out JsonElement fragmentIndexElement)
            || !fragmentIndexElement.TryGetInt32(out int fragmentIndex)
            || fragmentIndex < 0
            || !header.TryGetProperty("end", out JsonElement endElement)
            || endElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return;

        try {
            byte[] data = opcode switch {
                "text" => Encoding.UTF8.GetBytes(payload),
                "binary" => Convert.FromBase64String(payload),
                _ => []
            };
            if (opcode is not ("text" or "binary"))
                return;

            if (!connection.Outgoing.Writer.TryWrite(
                    OutgoingFrame.Data(
                        messageId,
                        fragmentIndex,
                        opcode == "text" ? WebSocketMessageType.Text : WebSocketMessageType.Binary,
                        data,
                        endElement.GetBoolean()
                    ))) {
                SendFrame(connection.Window, new TunnelFrameHeader(
                    "error",
                    connection.Key.ConnectionId,
                    Reason: "The WebSocket tunnel send queue is full."
                ));
            }
        }
        catch (FormatException exception) {
            _logger.LogWarning(exception, "Rejected invalid base64 WebSocket tunnel data");
        }
    }

    private void QueueClose(TunnelConnectionKey key, JsonElement header) {
        if (!_connections.TryGetValue(key, out TunnelConnection? connection))
            return;

        int code = header.TryGetProperty("code", out JsonElement codeElement)
            && codeElement.TryGetInt32(out int parsedCode)
            ? parsedCode
            : (int)WebSocketCloseStatus.NormalClosure;
        string reason = TryReadString(header, "reason", out string parsedReason) ? parsedReason : "";
        if (code != (int)WebSocketCloseStatus.NormalClosure && code is not (>= 3000 and <= 4999))
            return;
        if (Encoding.UTF8.GetByteCount(reason) > 123)
            return;

        connection.Outgoing.Writer.TryWrite(
            OutgoingFrame.Close(
                (WebSocketCloseStatus)code,
                reason
            )
        );
        connection.Outgoing.Writer.TryComplete();
    }

    private void AcknowledgeReceivedFragment(TunnelConnectionKey key, JsonElement header) {
        if (!_connections.TryGetValue(key, out TunnelConnection? connection)
            || !TryReadString(header, "messageId", out string messageId)
            || !header.TryGetProperty("fragmentIndex", out JsonElement fragmentIndexElement)
            || !fragmentIndexElement.TryGetInt32(out int fragmentIndex))
            return;

        connection.AcknowledgeReceivedFragment(messageId, fragmentIndex);
    }

    private async Task RunConnectionAsync(
        TunnelConnection connection,
        Uri webSocketUri,
        string[] protocols
    ) {
        using TunnelConnection ownedConnection = connection;
        try {
            string knownOrigin = connection.Origin;
            
            WebSocketClient client = _testServer.CreateWebSocketClient();
            foreach (string protocol in protocols)
                client.SubProtocols.Add(protocol);
            client.ConfigureRequest = request =>
                request.Headers.Origin = knownOrigin;

            using WebSocket socket = await client.ConnectAsync(
                webSocketUri,
                connection.Cancellation.Token
            ).ConfigureAwait(false);
            connection.Socket = socket;
            SendFrame(
                connection.Window,
                new TunnelFrameHeader(
                    "open",
                    connection.Key.ConnectionId,
                    Protocol: socket.SubProtocol ?? ""
                )
            );

            Task sendTask = SendLoopAsync(connection, socket);
            Task receiveTask = ReceiveLoopAsync(connection, socket);
            Task firstCompleted = await Task.WhenAny(sendTask, receiveTask).ConfigureAwait(false);
            if (firstCompleted == sendTask && !receiveTask.IsCompleted) {
                Task closeTimeout = Task.Delay(TimeSpan.FromSeconds(5), connection.Cancellation.Token);
                await Task.WhenAny(receiveTask, closeTimeout).ConfigureAwait(false);
                if (!receiveTask.IsCompleted)
                    CancelConnection(connection);
            }
            else if (firstCompleted == receiveTask) {
                connection.Outgoing.Writer.TryComplete();
            }

            try {
                await Task.WhenAll(sendTask, receiveTask).ConfigureAwait(false);
            }
            catch (OperationCanceledException) {
                _logger.LogDebug("In-process WebSocket tunnel connection canceled for {ConnectionId}", connection.Key.ConnectionId);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException) {
            _logger.LogWarning(exception, "In-process WebSocket tunnel connection failed");
            SendFrame(
                connection.Window,
                new TunnelFrameHeader(
                    "error",
                    connection.Key.ConnectionId,
                    Reason: exception.Message
                )
            );
        }
        finally {
            CancelConnection(connection);
            _connections.TryRemove(connection.Key, out _);
        }
    }

    private static async Task SendLoopAsync(TunnelConnection connection, WebSocket socket) {
        string? activeMessageId = null;
        int expectedFragmentIndex = 0;
        long activeMessageBytes = 0;
        var activeMessageType = WebSocketMessageType.Text;
        await foreach (OutgoingFrame frame in connection.Outgoing.Reader.ReadAllAsync(
            connection.Cancellation.Token
        ).ConfigureAwait(false)) {
            if (frame.IsClose) {
                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    await socket.CloseOutputAsync(
                        frame.CloseStatus,
                        frame.CloseDescription,
                        connection.Cancellation.Token
                    ).ConfigureAwait(false);
                return;
            }

            if (activeMessageId is null) {
                if (frame.FragmentIndex != 0)
                    throw new InvalidDataException("A WebSocket tunnel message must start at fragment zero");
                activeMessageId = frame.MessageId;
                expectedFragmentIndex = 0;
                activeMessageBytes = 0;
                activeMessageType = frame.Type;
            }
            if (!string.Equals(activeMessageId, frame.MessageId, StringComparison.Ordinal)
                || activeMessageType != frame.Type
                || expectedFragmentIndex != frame.FragmentIndex)
                throw new InvalidDataException("WebSocket tunnel fragments were interleaved or out of order");
            activeMessageBytes += frame.Payload.Length;
            if (activeMessageBytes > MaximumWebSocketMessageBytes)
                throw new InvalidDataException("The WebSocket message exceeded the 256 MiB limit");

            await socket.SendAsync(
                frame.Payload.AsMemory(),
                frame.Type,
                frame.EndOfMessage,
                connection.Cancellation.Token
            ).ConfigureAwait(false);
            SendFrame(
                connection.Window,
                new TunnelFrameHeader(
                    "ack",
                    connection.Key.ConnectionId,
                    MessageId: frame.MessageId,
                    FragmentIndex: frame.FragmentIndex,
                    ByteCount: frame.Payload.Length
                )
            );
            expectedFragmentIndex++;
            if (!frame.EndOfMessage) continue;

            activeMessageId = null;
            expectedFragmentIndex = 0;
            activeMessageBytes = 0;
        }
    }

    private static async Task ReceiveLoopAsync(TunnelConnection connection, WebSocket socket) {
        byte[] byteBuffer = ArrayPool<byte>.Shared.Rent(32 * 1024);
        char[] charBuffer = ArrayPool<char>.Shared.Rent(64 * 1024);
        string? activeMessageId = null;
        int fragmentIndex = 0;
        long activeMessageBytes = 0;
        var activeMessageType = WebSocketMessageType.Text;
        Decoder? decoder = null;
        try {
            while (!connection.Cancellation.IsCancellationRequested) {
                ValueWebSocketReceiveResult result = await socket.ReceiveAsync(
                    byteBuffer.AsMemory(0, byteBuffer.Length),
                    connection.Cancellation.Token
                ).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close) {
                    if (socket.State == WebSocketState.CloseReceived)
                        await socket.CloseOutputAsync(
                            socket.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                            socket.CloseStatusDescription,
                            connection.Cancellation.Token
                        ).ConfigureAwait(false);
                    SendFrame(
                        connection.Window,
                        new TunnelFrameHeader(
                            "close",
                            connection.Key.ConnectionId,
                            Code: (int)(socket.CloseStatus ?? WebSocketCloseStatus.NormalClosure),
                            Reason: socket.CloseStatusDescription ?? "",
                            WasClean: true
                        )
                    );
                    connection.Outgoing.Writer.TryComplete();
                    return;
                }

                if (activeMessageId is null) {
                    activeMessageId = CreateId();
                    activeMessageType = result.MessageType;
                    fragmentIndex = 0;
                    activeMessageBytes = 0;
                    if (activeMessageType == WebSocketMessageType.Text)
                        decoder = Encoding.UTF8.GetDecoder();
                }
                if (result.MessageType != activeMessageType)
                    throw new InvalidDataException("WebSocket message type changed between fragments");
                activeMessageBytes += result.Count;
                if (activeMessageBytes > MaximumWebSocketMessageBytes) {
                    connection.Outgoing.Writer.TryWrite(
                        OutgoingFrame.Close(WebSocketCloseStatus.MessageTooBig, "WebSocket message exceeds 256 MiB.")
                    );
                    connection.Outgoing.Writer.TryComplete();
                    return;
                }

                string payload;
                string opcode;
                if (activeMessageType == WebSocketMessageType.Text) {
                    int charCount = decoder!.GetChars(
                        byteBuffer,
                        0,
                        result.Count,
                        charBuffer,
                        0,
                        result.EndOfMessage
                    );
                    payload = new string(charBuffer, 0, charCount);
                    opcode = "text";
                }
                else {
                    payload = Convert.ToBase64String(byteBuffer, 0, result.Count);
                    opcode = "binary";
                }

                TaskCompletionSource acknowledgement = connection.ExpectReceivedFragment(
                    activeMessageId,
                    fragmentIndex
                );
                SendFrame(
                    connection.Window,
                    new TunnelFrameHeader(
                        "message",
                        connection.Key.ConnectionId,
                        MessageId: activeMessageId,
                        FragmentIndex: fragmentIndex,
                        Opcode: opcode,
                        End: result.EndOfMessage
                    ),
                    payload
                );
                await acknowledgement.Task.WaitAsync(connection.Cancellation.Token).ConfigureAwait(false);
                fragmentIndex++;
                if (!result.EndOfMessage) continue;

                activeMessageId = null;
                decoder = null;
                activeMessageBytes = 0;
            }
        }
        finally {
            ArrayPool<byte>.Shared.Return(byteBuffer);
            ArrayPool<char>.Shared.Return(charBuffer);
        }
    }

    private bool TryGetWebSocketUri(string value, out Uri? webSocketUri) {
        webSocketUri = null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? input)
            || input.UserInfo.Length > 0
            || !string.Equals(input.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || input.Scheme is not ("ws" or "wss")
            && !string.Equals(input.Scheme, _scheme, StringComparison.OrdinalIgnoreCase))
            return false;

        var builder = new UriBuilder(Uri.UriSchemeWs, "localhost", -1, input.AbsolutePath) {
            Query = input.Query.TrimStart('?')
        };
        webSocketUri = builder.Uri;
        return true;
    }

    private bool IsTrustedOrigin(string? origin) {
        if (string.IsNullOrWhiteSpace(origin)
            || !Uri.TryCreate(origin, UriKind.Absolute, out Uri? candidate))
            return false;
        return string.Equals(candidate.Scheme, _trustedOrigin.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(candidate.Host, _trustedOrigin.Host, StringComparison.OrdinalIgnoreCase)
            && candidate.Port == _trustedOrigin.Port;
    }

    private static string[] ReadStringArray(JsonElement root, string propertyName) {
        if (!root.TryGetProperty(propertyName, out JsonElement value)
            || value.ValueKind != JsonValueKind.Array)
            return [];
        return value.EnumerateArray()
            .Where(static element => element.ValueKind == JsonValueKind.String)
            .Select(static element => element.GetString()!)
            .ToArray();
    }

    private static bool TryReadString(JsonElement root, string propertyName, out string value) {
        value = "";
        if (!root.TryGetProperty(propertyName, out JsonElement element)
            || element.ValueKind != JsonValueKind.String)
            return false;
        value = element.GetString() ?? "";
        return value.Length > 0;
    }

    private static string CreateId() => Guid.NewGuid().ToString("N");

    private static void SendFrame(IInfiniFrameWindow window, TunnelFrameHeader header, string body = "") {
        try {
            string message = $"{FramePrefix}{SerializeHeader(header)}\n{body}";
            window.SendWebMessageText(message);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException) {
            // A closing window may not accept another host-to-page frame.
        }
    }

    private static string SerializeHeader(TunnelFrameHeader header) {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            writer.WriteString("type", header.Type);
            writer.WriteString("id", header.Id);
            WriteOptionalString(writer, "url", header.Url);
            if (header.Protocols is { } protocols) {
                writer.WritePropertyName("protocols");
                writer.WriteStartArray();
                foreach (string protocol in protocols)
                    writer.WriteStringValue(protocol);
                writer.WriteEndArray();
            }
            WriteOptionalString(writer, "protocol", header.Protocol);
            WriteOptionalString(writer, "messageId", header.MessageId);
            if (header.FragmentIndex is { } fragmentIndex)
                writer.WriteNumber("fragmentIndex", fragmentIndex);
            WriteOptionalString(writer, "opcode", header.Opcode);
            if (header.End is { } end)
                writer.WriteBoolean("end", end);
            if (header.ByteCount is { } byteCount)
                writer.WriteNumber("byteCount", byteCount);
            if (header.Code is { } code)
                writer.WriteNumber("code", code);
            WriteOptionalString(writer, "reason", header.Reason);
            if (header.WasClean is { } wasClean)
                writer.WriteBoolean("wasClean", wasClean);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
    }

    private static void WriteOptionalString(Utf8JsonWriter writer, string propertyName, string? value) {
        if (value is not null)
            writer.WriteString(propertyName, value);
    }

    private static void CancelConnection(TunnelConnection connection) {
        try {
            connection.Cancellation.Cancel();
        }
        catch (ObjectDisposedException) {
            // Expected during teardown if the cancellation source was already disposed by another path.
            // Intentionally ignored: connection cleanup continues by completing the outgoing writer.
        }
        connection.Outgoing.Writer.TryComplete();
    }

    private readonly record struct TunnelConnectionKey(Guid WindowId, string ConnectionId);

    private sealed record TunnelFrameHeader(
        string Type,
        string Id,
        string? Url = null,
        string[]? Protocols = null,
        string? Protocol = null,
        string? MessageId = null,
        int? FragmentIndex = null,
        string? Opcode = null,
        bool? End = null,
        int? ByteCount = null,
        int? Code = null,
        string? Reason = null,
        bool? WasClean = null
    );

    private sealed record OutgoingFrame(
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

    private sealed class TunnelConnection(
        IInfiniFrameWindow window,
        TunnelConnectionKey key,
        string origin,
        CancellationToken serverStopping
    ) : IDisposable {
        private readonly ConcurrentDictionary<(string MessageId, int FragmentIndex), TaskCompletionSource>
            _receivedFragmentAcks = new();

        internal IInfiniFrameWindow Window { get; } = window;
        internal TunnelConnectionKey Key { get; } = key;
        internal string Origin { get; } = origin;
        internal CancellationTokenSource Cancellation { get; } =
            CancellationTokenSource.CreateLinkedTokenSource(serverStopping);
        internal Channel<OutgoingFrame> Outgoing { get; } = Channel.CreateBounded<OutgoingFrame>(
            new BoundedChannelOptions(8) {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait
            }
        );
        internal WebSocket? Socket { get; set; }
        internal Task? Runner { get; set; }

        internal TaskCompletionSource ExpectReceivedFragment(string messageId, int fragmentIndex) {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _receivedFragmentAcks.TryAdd((messageId, fragmentIndex), completion) 
                ? completion 
                : throw new InvalidOperationException("Duplicate WebSocket receive fragment id");
        }

        internal void AcknowledgeReceivedFragment(string messageId, int fragmentIndex) {
            if (_receivedFragmentAcks.TryRemove((messageId, fragmentIndex), out TaskCompletionSource? completion))
                completion.TrySetResult();
        }

        public void Dispose() {
            Outgoing.Writer.TryComplete();
            Cancellation.Dispose();
            foreach (TaskCompletionSource completion in _receivedFragmentAcks.Values)
                completion.TrySetCanceled();
            _receivedFragmentAcks.Clear();
        }
    }
}

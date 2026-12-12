// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
using InfiniFrame.Js.Interop;
using InfiniFrame.NativeBridge;
using InfiniFrame.NativeBridge.NativeHandles;
using Microsoft.Extensions.Logging;

namespace InfiniFrame.Window.Features.WebMessaging;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Runtime feature implementation for sending web messages to the native WebView with acknowledgement tracking
///     and typed request/response support.
/// </summary>
public class WebMessagingInfiniFrameWindowFeature : IWebMessagingInfiniFrameWindowFeature {
    private const int MaximumConcurrentBinarySends = 4;
    private readonly ConcurrentDictionary<ulong, TaskCompletionSource> _acknowledgements = new();
    private readonly Lock _binarySendMemoryGate = new();
    private readonly ILogger<WebMessagingInfiniFrameWindowFeature> logger;
    private readonly IInfiniFrameWindow window;
    private long _nextAcknowledgementId;
    private int _binarySendReservedBytes;
    private int _binarySendActiveCount;

    /// <summary>
    ///     Initializes a new instance of the <see cref="WebMessagingInfiniFrameWindowFeature" /> class.
    /// </summary>
    /// <param name="window">The window instance to send web messages through.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="maximumMessageSizeBytes">The maximum complete message size for this window.</param>
    public WebMessagingInfiniFrameWindowFeature(
        IInfiniFrameWindow window,
        ILogger<WebMessagingInfiniFrameWindowFeature> logger,
        int maximumMessageSizeBytes = WebMessageSizeLimits.DefaultSizeBytes
    ) {
        this.window = window;
        this.logger = logger;
        MaximumMessageSizeBytes = maximumMessageSizeBytes;
        window.EventsStore.WebMessagePostData.Add(
            JsHandlerNames.WebMessageAckResponse,
            handler: (_, payload) => {
                if (ulong.TryParse(payload, out ulong id) && _acknowledgements.TryRemove(id, out TaskCompletionSource? completion))
                    completion.TrySetResult();
            }
        );
    }

    /// <inheritdoc />
    public int MaximumMessageSizeBytes { get; }
    /// <inheritdoc cref="IWebMessagingInfiniFrameWindowFeature.SendWebMessage" />
    public void SendWebMessage(string message) {
        IReadOnlyList<string> frames = CreateFrames(message);
        if (window.IsClosedOrClosing()) return;

        SendFrames(frames);
    }

    /// <inheritdoc />
    public void SendWebMessageText(string message) {
        IReadOnlyList<string> frames = CreateRawFrames(message);
        if (window.IsClosedOrClosing()) return;

        SendFrames(frames);
    }

    /// <inheritdoc />
    public void SendWebMessageBytes(ReadOnlyMemory<byte> message) {
        ValidateBinaryMessageSize(message);
        if (window.IsClosedOrClosing()) return;
        if (!TryReserveBinarySend(message.Length))
            throw new InvalidOperationException("The binary web-message concurrent-send or aggregate memory limit was reached.");

        try {
            byte[] copy = message.ToArray();
            NativeInvoke.InvokeSyncWithValidation(
                logger,
                window,
                window.ManagedThreadId,
                SendNativeBinaryMessage,
                copy
            );
        }
        finally {
            ReleaseBinarySend(message.Length);
        }
    }

    // ReSharper disable once ConvertIfStatementToReturnStatement
    /// <inheritdoc cref="IWebMessagingInfiniFrameWindowFeature.SendWebMessageAsync" />
    public ValueTask SendWebMessageAsync(string message, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(message);
        if (ct.IsCancellationRequested)
            return ValueTask.FromCanceled(ct);

        return SendLocallyAsync(message, ct);
    }

    /// <inheritdoc />
    public ValueTask SendWebMessageTextAsync(string message, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(message);
        if (ct.IsCancellationRequested)
            return ValueTask.FromCanceled(ct);

        return SendRawTextLocallyAsync(message, ct);
    }

    /// <inheritdoc />
    public ValueTask SendWebMessageBytesAsync(ReadOnlyMemory<byte> message, CancellationToken ct = default) {
        if (ct.IsCancellationRequested)
            return ValueTask.FromCanceled(ct);
        ValidateBinaryMessageSize(message);
        if (!TryReserveBinarySend(message.Length))
            return ValueTask.FromException(new InvalidOperationException(
                "The binary web-message concurrent-send or aggregate memory limit was reached."));

        // The asynchronous UI dispatch may happen after the caller releases or mutates its memory.
        try {
            byte[] ownedCopy = message.ToArray();
            return SendBinaryLocallyAndReleaseAsync(ownedCopy, ct);
        }
        catch {
            ReleaseBinarySend(message.Length);
            throw;
        }
    }

    public async Task SendWebMessageWithAcknowledgementAsync(string message, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(message);
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(window.IsClosedOrClosing(), window.GetType().Name);

        ulong id = unchecked((ulong)Interlocked.Increment(ref _nextAcknowledgementId));
        string? diagnosticKey = (window as InfiniFrameWindow)?.BeginDiagnosticOperation("WebMessageAcknowledgement", id);
        string finalState = "Failed";
        string? failureReason = null;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_acknowledgements.TryAdd(id, completion))
            throw new InvalidOperationException("Could not register the web-message acknowledgement.");

        try {
            string payload = CreateAcknowledgementPayload(id, message);
            string envelope = InteropEnvelopeProtocol.CreateEnvelopeMessage(JsHandlerNames.WebMessageAckRequest, payload);
            await SendLocallyAsync(envelope, ct).ConfigureAwait(false);

            // The close wait is deliberately not bound to the operation token: the token already cancels the
            // whole operation through WaitAsync(ct) below, and cancelling the close wait as well would turn a
            // cancellation into a spurious "window closed" failure.
            Task closed = window.WaitForCloseAsync(CancellationToken.None).AsTask();
            Task terminal = await Task.WhenAny(completion.Task, closed).WaitAsync(ct).ConfigureAwait(false);
            if (terminal == closed)
                throw new ObjectDisposedException(window.GetType().Name, "The window closed before JavaScript acknowledged the message.");

            await completion.Task.ConfigureAwait(false);
            finalState = "Acknowledged";
        }
        catch (OperationCanceledException exception) {
            finalState = "Cancelled";
            failureReason = exception.Message;
            throw;
        }
        catch (Exception exception) {
            failureReason = exception.Message;
            throw;
        }
        finally {
            #pragma warning disable CS8601// Possible null reference assignment.
            _acknowledgements.TryRemove(id, out _);
            #pragma warning restore CS8601// Possible null reference assignment.
            (window as InfiniFrameWindow)?.CompleteDiagnosticOperation(
                diagnosticKey, finalState, failureReason: failureReason
            );
        }
    }

    private async ValueTask SendLocallyAsync(string message, CancellationToken ct) {
        IReadOnlyList<string> frames = CreateFrames(message);
        await SendFramesLocallyAsync(frames, ct).ConfigureAwait(false);
    }

    private async ValueTask SendRawTextLocallyAsync(string message, CancellationToken ct) {
        IReadOnlyList<string> frames = CreateRawFrames(message);
        await SendFramesLocallyAsync(frames, ct).ConfigureAwait(false);
    }

    private async ValueTask SendBinaryLocallyAsync(byte[] message, CancellationToken ct) {
        if (window.IsClosedOrClosing()) return;
        InfiniFrameNativeInteropStatus nativeStatus = InfiniFrameNativeInteropStatus.Success;
        Exception? dispatchException = null;
        InfiniFrameDispatchResult result = await window.DispatchAsync(
            callback: () => {
                try {
                    using NativeHandleLease lease = window.AcquireNativeHandle();
                    nativeStatus = SendNativeBinaryMessage(lease.Handle, message);
                    if (nativeStatus is InfiniFrameNativeInteropStatus.NotSupported)
                        throw new NotSupportedException("The active native WebView adapter does not support host-to-page byte messaging.");
                    if (nativeStatus != InfiniFrameNativeInteropStatus.Success)
                        throw new InfiniFrameNativeInteropException(
                            InfiniFrameNative.GetLastErrorMessage() ?? $"Could not submit native byte message ({nativeStatus}).");
                }
                catch (Exception exception) {
                    dispatchException = exception;
                    throw;
                }
            },
            cancellationToken: ct
        ).ConfigureAwait(false);

        if (nativeStatus is InfiniFrameNativeInteropStatus.NotSupported)
            throw new NotSupportedException("The active native WebView adapter does not support host-to-page byte messaging.");
        if (nativeStatus is not InfiniFrameNativeInteropStatus.Success)
            throw new InfiniFrameNativeInteropException(
                InfiniFrameNative.GetLastErrorMessage() ?? $"Could not submit native byte message ({nativeStatus}).");
        if (dispatchException is not null)
            throw new InvalidOperationException("Native byte-message dispatch failed.", dispatchException);
        switch (result) {
            case InfiniFrameDispatchResult.Cancelled:
                throw new OperationCanceledException(ct);
            case InfiniFrameDispatchResult.Failed or InfiniFrameDispatchResult.TimedOut:
                throw new InvalidOperationException($"Binary web-message submission ended with {result}.");
        }
    }

    private async ValueTask SendBinaryLocallyAndReleaseAsync(byte[] message, CancellationToken ct) {
        try {
            await SendBinaryLocallyAsync(message, ct).ConfigureAwait(false);
        }
        finally {
            ReleaseBinarySend(message.Length);
        }
    }

    private async ValueTask SendFramesLocallyAsync(IReadOnlyList<string> frames, CancellationToken ct) {
        if (window.IsClosedOrClosing()) return;

        InfiniFrameDispatchResult result = await window.DispatchAsync(
            callback: () => {
                using NativeHandleLease lease = window.AcquireNativeHandle();
                if (frames.Select(frame => InfiniFrameNative.SendWebMessage(lease.Handle, frame)).Any(status => status != InfiniFrameNativeInteropStatus.Success)) {
                    throw new InfiniFrameNativeInteropException(
                        InfiniFrameNative.GetLastErrorMessage() ?? "Could not submit web message.");
                }
            },
            cancellationToken: ct
        ).ConfigureAwait(false);

        switch (result) {
            case InfiniFrameDispatchResult.Cancelled:
                throw new OperationCanceledException(ct);
            case InfiniFrameDispatchResult.Failed or InfiniFrameDispatchResult.TimedOut:
                throw new InvalidOperationException($"Web-message submission ended with {result}.");
        }
    }

    private void SendFrames(IEnumerable<string> frames) {
        foreach (string frame in frames) {
            NativeInvoke.InvokeSyncWithValidation(
                logger,
                window,
                window.ManagedThreadId,
                InfiniFrameNative.SendWebMessage,
                frame
            );
        }
    }

    private IReadOnlyList<string> CreateFrames(string message) {
        ArgumentNullException.ThrowIfNull(message);
        int messageSizeBytes = Encoding.UTF8.GetByteCount(message);
        if (messageSizeBytes > MaximumMessageSizeBytes)
            throw new ArgumentOutOfRangeException(
                nameof(message),
                messageSizeBytes,
                $"Serialized web message exceeds the configured {MaximumMessageSizeBytes}-byte per-window limit.");

        return InteropMessageChunkProtocol.CreateFrames(message);
    }

    private IReadOnlyList<string> CreateRawFrames(string message) {
        ArgumentNullException.ThrowIfNull(message);
        return RawMessageChunkProtocol.CreateFrames(message, MaximumMessageSizeBytes);
    }

    private void ValidateBinaryMessageSize(ReadOnlyMemory<byte> message) {
        if (message.Length > MaximumMessageSizeBytes)
            throw new ArgumentOutOfRangeException(
                nameof(message),
                message.Length,
                $"Binary web message exceeds the configured {MaximumMessageSizeBytes}-byte per-window limit.");
    }

    private bool TryReserveBinarySend(int messageSizeBytes) {
        lock (_binarySendMemoryGate) {
            int aggregateLimit = Math.Min(WebMessageSizeLimits.MaximumSizeBytes, MaximumMessageSizeBytes * 2);
            if (_binarySendActiveCount >= MaximumConcurrentBinarySends
                || _binarySendReservedBytes + messageSizeBytes > aggregateLimit)
                return false;
            _binarySendActiveCount++;
            _binarySendReservedBytes += messageSizeBytes;
            return true;
        }
    }

    private void ReleaseBinarySend(int messageSizeBytes) {
        lock (_binarySendMemoryGate) {
            _binarySendActiveCount--;
            _binarySendReservedBytes -= messageSizeBytes;
        }
    }

    private static InfiniFrameNativeInteropStatus SendNativeBinaryMessage(IntPtr handle, byte[] bytes) {
        GCHandle pin = default;
        try {
            IntPtr pointer = IntPtr.Zero;
            if (bytes.Length > 0) {
                pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                pointer = pin.AddrOfPinnedObject();
            }
            return InfiniFrameNative.SendWebMessageBytes(handle, pointer, (nuint)bytes.Length);
        }
        finally {
            if (pin.IsAllocated) pin.Free();
        }
    }

    private static string CreateAcknowledgementPayload(ulong id, string message) {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) {
            writer.WriteStartObject();
            writer.WriteString("OperationId", id.ToString(CultureInfo.InvariantCulture));
            writer.WriteString("Message", message);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

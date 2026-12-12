// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Threading.Channels;

namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class TunnelConnection(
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

    // ReSharper disable once UnusedAutoPropertyAccessor.Local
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

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Keeps request-body and cancellation resources alive until the response is consumed.</summary>
internal sealed class InProcessResponseLifetime : IDisposable {
    private readonly CancellationTokenSource _timeoutSource;
    private readonly CancellationTokenSource _requestCancellation;
    private readonly Stream? _requestBody;
    private int _requestCompleted;
    private int _responseStreamClosed;
    private int _disposed;

    internal InProcessResponseLifetime(
        TimeSpan timeout,
        Stream? requestBody,
        CancellationToken serverStopping
    ) {
        _timeoutSource = new CancellationTokenSource(timeout);
        _requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            serverStopping,
            _timeoutSource.Token
        );
        RequestCancellationToken = _requestCancellation.Token;
        _requestBody = requestBody;
    }

    internal CancellationToken RequestCancellationToken { get; }

    internal void RequestCompleted() {
        if (Interlocked.Exchange(ref _requestCompleted, 1) == 0)
            _requestBody?.Dispose();
        TryDispose();
    }

    internal void ResponseStreamClosed() {
        if (Interlocked.Exchange(ref _responseStreamClosed, 1) == 0) {
            try {
                _requestCancellation.Cancel();
            }
            catch (ObjectDisposedException) {
                // Dispose may race with cancellation during shutdown/teardown.
                // If the CTS is already disposed, there is nothing left to cancel.
            }
        }
        TryDispose();
    }

    public void Dispose() {
        RequestCompleted();
        ResponseStreamClosed();
    }

    private void TryDispose() {
        if (Volatile.Read(ref _requestCompleted) == 0 || Volatile.Read(ref _responseStreamClosed) == 0
            || Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _requestCancellation.Dispose();
        _timeoutSource.Dispose();
    }
}

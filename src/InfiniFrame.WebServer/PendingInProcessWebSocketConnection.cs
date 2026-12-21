// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class PendingInProcessWebSocketConnection(TunnelConnection connection) : IDisposable {
    private TunnelConnection? _ownedConnection = connection;

    internal TunnelConnection Connection
        => _ownedConnection ?? throw new InvalidOperationException("Connection ownership has already transferred.");

    internal void Transfer() {
        _ = Interlocked.Exchange(ref _ownedConnection, null)
            ?? throw new InvalidOperationException("Connection ownership has already transferred.");
    }

    public void Dispose()
        => Interlocked.Exchange(ref _ownedConnection, null)?.Dispose();
}

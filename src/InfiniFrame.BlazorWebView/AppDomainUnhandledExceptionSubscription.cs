// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.BlazorWebView;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class AppDomainUnhandledExceptionSubscription(
    UnhandledExceptionEventHandler handler
) : IDisposable {
    private UnhandledExceptionEventHandler? _handler = handler;

    public void Dispose() {
        UnhandledExceptionEventHandler? handler = Interlocked.Exchange(ref _handler, null);
        if (handler is null) return;

        AppDomain.CurrentDomain.UnhandledException -= handler;
    }
}

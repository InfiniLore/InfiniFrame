// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniTests.TestingPlatform.MacOs;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class MainQueueCallback(
    SendOrPostCallback callback,
    object? state
) {
    internal void Invoke() {
        SynchronizationContext? previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(MacOsMainQueueSynchronizationContext.Instance);

        try {
            callback(state);
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }
}

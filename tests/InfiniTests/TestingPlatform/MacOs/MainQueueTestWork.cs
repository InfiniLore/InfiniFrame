// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniTests.TestingPlatform.MacOs;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class MainQueueTestWork(
    Func<ValueTask> action,
    TaskCompletionSource completion,
    CancellationToken cancellationToken
) {
    internal void Start() {
        // A timed-out test may still be queued while AppKit is finishing a slow WebKit
        // operation. Do not start that abandoned test when the main queue recovers.
        if (cancellationToken.IsCancellationRequested) {
            completion.TrySetCanceled(cancellationToken);
            return;
        }

        SynchronizationContext? previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(MacOsMainQueueSynchronizationContext.Instance);

        try {
            ValueTask actionTask = action();
            if (actionTask.IsCompletedSuccessfully) {
                completion.TrySetResult();
                return;
            }

            _ = CompleteAsync(actionTask);
        }
        catch (Exception exception) {
            completion.TrySetException(exception);
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private async Task CompleteAsync(ValueTask actionTask) {
        try {
            await actionTask;
            completion.TrySetResult();
        }
        catch (Exception exception) {
            completion.TrySetException(exception);
        }
    }
}

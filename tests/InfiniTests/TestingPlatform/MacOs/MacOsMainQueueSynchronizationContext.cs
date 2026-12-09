// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;
using InfiniTests.Native;

namespace InfiniTests.TestingPlatform.MacOs;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class MacOsMainQueueSynchronizationContext : SynchronizationContext {
    internal static readonly MacOsMainQueueSynchronizationContext Instance = new();

    public override void Post(SendOrPostCallback d, object? state) {
        ArgumentNullException.ThrowIfNull(d);

        var callbackState = new MainQueueCallback(d, state);
        GCHandle handle = GCHandle.Alloc(callbackState);
        MacOsNative.DispatchAsync(
            MacOsMainThreadExecutor.MainQueueHandle,
            GCHandle.ToIntPtr(handle),
            MacOsMainThreadExecutor.DispatchWorkPointer
        );
    }

    public override void Send(SendOrPostCallback d, object? state) {
        ArgumentNullException.ThrowIfNull(d);

        if (MacOsNative.IsMainThread() == 1) {
            d(state);
            return;
        }

        using var completed = new ManualResetEventSlim();
        var sendState = new MainQueueSendState(d, state, completed);

        Post(
            d: static callbackState => {
                var sendState = (MainQueueSendState)callbackState!;
                try {
                    sendState.Callback(sendState.State);
                }
                catch (Exception exception) {
                    sendState.Exception = exception;
                }
                finally {
                    sendState.Completed.Set();
                }
            },
            sendState
        );

        if (!completed.Wait(MacOsMainThreadExecutor.MainQueueTimeout)) {
            throw new TimeoutException(
                "Timed out while waiting for the macOS main queue to execute a synchronous callback.");
        }

        if (sendState.Exception is not null)
            throw sendState.Exception;
    }
}

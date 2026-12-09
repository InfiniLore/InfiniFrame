// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame.NativeBridge.NativeHandles;
using Microsoft.Extensions.Logging;

namespace InfiniFrame.NativeBridge;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal static partial class NativeInvoke {
    /// <summary>
    ///     Invokes a synchronous callback on the window thread without argument validation, but with error checking.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The action to execute.</param>
    internal static void InvokeSyncWithoutValidation(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        Action callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: _ => {
                callback();
                return InfiniFrameNativeInteropStatus.Success;
            }
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback on the window thread without argument validation, with error checking.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute, receiving the window handle.</param>
    internal static void InvokeSyncWithoutValidation(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        Func<IntPtr, InfiniFrameNativeInteropStatus> callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle)
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback on the window thread without argument validation, with error checking.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    internal static void InvokeSyncWithoutValidation(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        Func<InfiniFrameNativeInteropStatus> callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: _ => callback()
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback that produces an output value, without argument validation.
    /// </summary>
    /// <typeparam name="T">The type of the output value.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <returns>The output value from the callback.</returns>
    internal static T? InvokeSyncWithoutValidation<T>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithOut<T> callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);

        (InfiniFrameNativeInteropStatus Status, T? Value) result = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => {
                InfiniFrameNativeInteropStatus status = callback(handle, out T value);
                return (status, value);
            });

        EnsureSuccess(logger, result.Status);
        return result.Value;
    }

    /// <summary>
    ///     Invokes a synchronous callback with a single argument, without argument validation.
    /// </summary>
    /// <typeparam name="T">The type of the argument.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg">The argument to pass.</param>
    internal static void InvokeSyncWithoutValidation<T>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithArgs<T> callback,
        T arg
    ) {
        ArgumentNullException.ThrowIfNull(callback);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg)
        );

        EnsureSuccess(logger, status);
    }
}

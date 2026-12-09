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
    ///     Invokes a synchronous callback on the window thread with validation of arguments and native status.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The action to execute.</param>
    internal static void InvokeSyncWithValidation(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        Action callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: _ => {
                callback();
                return InfiniFrameNativeInteropStatus.Success;
            });

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback on the window thread with validation and a window handle parameter.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute, receiving the window handle.</param>
    internal static void InvokeSyncWithValidation(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        Func<IntPtr, InfiniFrameNativeInteropStatus> callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback on the window thread with validation.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    internal static void InvokeSyncWithValidation(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        Func<InfiniFrameNativeInteropStatus> callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: _ => callback());

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback on the window thread that produces an output value, with validation.
    /// </summary>
    /// <typeparam name="T">The type of the output value.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute, producing an output value.</param>
    /// <returns>The output value from the callback.</returns>
    internal static T? InvokeSyncWithValidation<T>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithOut<T> callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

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
    ///     Invokes a synchronous callback with a single argument on the window thread, with validation.
    /// </summary>
    /// <typeparam name="T">The type of the argument.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg">The argument to pass.</param>
    internal static void InvokeSyncWithValidation<T>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithArgs<T> callback,
        T arg
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg)
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback with two arguments on the window thread, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first argument.</typeparam>
    /// <typeparam name="T2">The type of the second argument.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg1">The first argument.</param>
    /// <param name="arg2">The second argument.</param>
    internal static void InvokeSyncWithValidation<T1, T2>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithArgs<T1, T2> callback,
        T1 arg1,
        T2 arg2
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg1, arg2)
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback that returns two output values on the window thread, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first output value.</typeparam>
    /// <typeparam name="T2">The type of the second output value.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <returns>A tuple containing the two output values.</returns>
    internal static (T1?, T2?) InvokeSyncWithValidation<T1, T2>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncGetSize<T1, T2> callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        T1? arg1 = default;
        T2? arg2 = default;
        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, out arg1, out arg2)
        );

        EnsureSuccess(logger, status);

        return (arg1, arg2);
    }

    /// <summary>
    ///     Invokes a synchronous callback with three arguments on the window thread, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first argument.</typeparam>
    /// <typeparam name="T2">The type of the second argument.</typeparam>
    /// <typeparam name="T3">The type of the third argument.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg1">The first argument.</param>
    /// <param name="arg2">The second argument.</param>
    /// <param name="arg3">The third argument.</param>
    internal static void InvokeSyncWithValidation<T1, T2, T3>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithArgs<T1, T2, T3> callback,
        T1 arg1,
        T2 arg2,
        T3 arg3
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg1, arg2, arg3)
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback with four arguments on the window thread, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first argument.</typeparam>
    /// <typeparam name="T2">The type of the second argument.</typeparam>
    /// <typeparam name="T3">The type of the third argument.</typeparam>
    /// <typeparam name="T4">The type of the fourth argument.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg1">The first argument.</param>
    /// <param name="arg2">The second argument.</param>
    /// <param name="arg3">The third argument.</param>
    /// <param name="arg4">The fourth argument.</param>
    internal static void InvokeSyncWithValidation<T1, T2, T3, T4>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithArgs<T1, T2, T3, T4> callback,
        T1 arg1,
        T2 arg2,
        T3 arg3,
        T4 arg4
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg1, arg2, arg3, arg4)
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback for opening a folder dialog, returning the selected path, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first argument.</typeparam>
    /// <typeparam name="T2">The type of the second argument.</typeparam>
    /// <typeparam name="T3">The type of the third argument.</typeparam>
    /// <typeparam name="T4">The type of the output value.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg1">The first argument.</param>
    /// <param name="arg2">The second argument.</param>
    /// <param name="arg3">The third argument.</param>
    /// <returns>The output value from the callback.</returns>
    internal static T4? InvokeSyncWithValidation<T1, T2, T3, T4>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncShowOpenDialogFolders<T1, T2, T3, T4> callback,
        T1 arg1,
        T2 arg2,
        T3 arg3
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        T4? arg4 = default;

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg1, arg2, arg3, out arg4)
        );

        EnsureSuccess(logger, status);
        return arg4;
    }

    /// <summary>
    ///     Invokes a synchronous callback that returns four output values (e.g. window rectangle), with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first output value.</typeparam>
    /// <typeparam name="T2">The type of the second output value.</typeparam>
    /// <typeparam name="T3">The type of the third output value.</typeparam>
    /// <typeparam name="T4">The type of the fourth output value.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <returns>A tuple containing the four output values.</returns>
    internal static (T1?, T2?, T3?, T4?) InvokeSyncWithValidation<T1, T2, T3, T4>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncGetWindowRectangle<T1, T2, T3, T4> callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        T1? arg1 = default;
        T2? arg2 = default;
        T3? arg3 = default;
        T4? arg4 = default;

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, out arg1, out arg2, out arg3, out arg4)
        );

        EnsureSuccess(logger, status);
        return (arg1, arg2, arg3, arg4);
    }

    /// <summary>
    ///     Invokes a synchronous callback with five arguments on the window thread, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first argument.</typeparam>
    /// <typeparam name="T2">The type of the second argument.</typeparam>
    /// <typeparam name="T3">The type of the third argument.</typeparam>
    /// <typeparam name="T4">The type of the fourth argument.</typeparam>
    /// <typeparam name="T5">The type of the fifth argument.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg1">The first argument.</param>
    /// <param name="arg2">The second argument.</param>
    /// <param name="arg3">The third argument.</param>
    /// <param name="arg4">The fourth argument.</param>
    /// <param name="arg5">The fifth argument.</param>
    internal static void InvokeSyncWithValidation<T1, T2, T3, T4, T5>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithArgs<T1, T2, T3, T4, T5> callback,
        T1 arg1,
        T2 arg2,
        T3 arg3,
        T4 arg4,
        T5 arg5
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg1, arg2, arg3, arg4, arg5)
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback for showing a message dialog, producing an output value, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first argument.</typeparam>
    /// <typeparam name="T2">The type of the second argument.</typeparam>
    /// <typeparam name="T3">The type of the third argument.</typeparam>
    /// <typeparam name="T4">The type of the fourth argument.</typeparam>
    /// <typeparam name="T5">The type of the output value.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg1">The first argument.</param>
    /// <param name="arg2">The second argument.</param>
    /// <param name="arg3">The third argument.</param>
    /// <param name="arg4">The fourth argument.</param>
    /// <param name="arg5">The output value.</param>
    internal static void InvokeSyncWithValidation<T1, T2, T3, T4, T5>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncShowMessage<T1, T2, T3, T4, T5> callback,
        T1 arg1,
        T2 arg2,
        T3 arg3,
        T4 arg4,
        out T5? arg5
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        arg5 = default;
        T5? arg5Temp = default;

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg1, arg2, arg3, arg4, out arg5Temp)
        );

        arg5 = arg5Temp;
        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback with six arguments on the window thread, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first argument.</typeparam>
    /// <typeparam name="T2">The type of the second argument.</typeparam>
    /// <typeparam name="T3">The type of the third argument.</typeparam>
    /// <typeparam name="T4">The type of the fourth argument.</typeparam>
    /// <typeparam name="T5">The type of the fifth argument.</typeparam>
    /// <typeparam name="T6">The type of the sixth argument.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg1">The first argument.</param>
    /// <param name="arg2">The second argument.</param>
    /// <param name="arg3">The third argument.</param>
    /// <param name="arg4">The fourth argument.</param>
    /// <param name="arg5">The fifth argument.</param>
    /// <param name="arg6">The sixth argument.</param>
    internal static void InvokeSyncWithValidation<T1, T2, T3, T4, T5, T6>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithArgs<T1, T2, T3, T4, T5, T6> callback,
        T1 arg1,
        T2 arg2,
        T3 arg3,
        T4 arg4,
        T5 arg5,
        T6 arg6
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg1, arg2, arg3, arg4, arg5, arg6)
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback for showing a save-file dialog, returning the selected path, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first argument.</typeparam>
    /// <typeparam name="T2">The type of the second argument.</typeparam>
    /// <typeparam name="T3">The type of the third argument.</typeparam>
    /// <typeparam name="T4">The type of the fourth argument.</typeparam>
    /// <typeparam name="T5">The type of the fifth argument.</typeparam>
    /// <typeparam name="T6">The type of the output value.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg1">The first argument.</param>
    /// <param name="arg2">The second argument.</param>
    /// <param name="arg3">The third argument.</param>
    /// <param name="arg4">The fourth argument.</param>
    /// <param name="arg5">The fifth argument.</param>
    /// <returns>The output value from the callback.</returns>
    internal static T6? InvokeSyncWithValidation<T1, T2, T3, T4, T5, T6>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncShowSaveFile<T1, T2, T3, T4, T5, T6> callback,
        T1 arg1,
        T2 arg2,
        T3 arg3,
        T4 arg4,
        T5 arg5
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        T6? arg6 = default;
        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg1, arg2, arg3, arg4, arg5, out arg6));

        EnsureSuccess(logger, status);
        return arg6;
    }

    /// <summary>
    ///     Invokes a synchronous callback with seven arguments on the window thread, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first argument.</typeparam>
    /// <typeparam name="T2">The type of the second argument.</typeparam>
    /// <typeparam name="T3">The type of the third argument.</typeparam>
    /// <typeparam name="T4">The type of the fourth argument.</typeparam>
    /// <typeparam name="T5">The type of the fifth argument.</typeparam>
    /// <typeparam name="T6">The type of the sixth argument.</typeparam>
    /// <typeparam name="T7">The type of the seventh argument.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg1">The first argument.</param>
    /// <param name="arg2">The second argument.</param>
    /// <param name="arg3">The third argument.</param>
    /// <param name="arg4">The fourth argument.</param>
    /// <param name="arg5">The fifth argument.</param>
    /// <param name="arg6">The sixth argument.</param>
    /// <param name="arg7">The seventh argument.</param>
    internal static void InvokeSyncWithValidation<T1, T2, T3, T4, T5, T6, T7>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithArgs<T1, T2, T3, T4, T5, T6, T7> callback,
        T1 arg1,
        T2 arg2,
        T3 arg3,
        T4 arg4,
        T5 arg5,
        T6 arg6,
        T7 arg7
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(handle, arg1, arg2, arg3, arg4, arg5, arg6, arg7)
        );

        EnsureSuccess(logger, status);
    }

    /// <summary>
    ///     Invokes a synchronous callback with eight arguments on the window thread, with validation.
    /// </summary>
    /// <typeparam name="T1">The type of the first argument.</typeparam>
    /// <typeparam name="T2">The type of the second argument.</typeparam>
    /// <typeparam name="T3">The type of the third argument.</typeparam>
    /// <typeparam name="T4">The type of the fourth argument.</typeparam>
    /// <typeparam name="T5">The type of the fifth argument.</typeparam>
    /// <typeparam name="T6">The type of the sixth argument.</typeparam>
    /// <typeparam name="T7">The type of the seventh argument.</typeparam>
    /// <typeparam name="T8">The type of the eighth argument.</typeparam>
    /// <param name="logger">The logger instance.</param>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="arg1">The first argument.</param>
    /// <param name="arg2">The second argument.</param>
    /// <param name="arg3">The third argument.</param>
    /// <param name="arg4">The fourth argument.</param>
    /// <param name="arg5">The fifth argument.</param>
    /// <param name="arg6">The sixth argument.</param>
    /// <param name="arg7">The seventh argument.</param>
    /// <param name="arg8">The eighth argument.</param>
    internal static void InvokeSyncWithValidation<T1, T2, T3, T4, T5, T6, T7, T8>(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        FuncWithArgs<T1, T2, T3, T4, T5, T6, T7, T8> callback,
        T1 arg1,
        T2 arg2,
        T3 arg3,
        T4 arg4,
        T5 arg5,
        T6 arg6,
        T7 arg7,
        T8 arg8
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(windowHandleOwner);

        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback: handle => callback(
                handle,
                arg1,
                arg2,
                arg3,
                arg4,
                arg5,
                arg6,
                arg7,
                arg8)
        );

        EnsureSuccess(logger, status);
    }
}

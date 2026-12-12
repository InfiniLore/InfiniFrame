// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using InfiniFrame.NativeBridge.NativeHandles;
using Microsoft.Extensions.Logging;

namespace InfiniFrame.NativeBridge;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Provides helper methods for invoking native interop calls synchronously on the correct thread,
///     with optional argument validation and error handling.
/// </summary>
internal static partial class NativeInvoke {
    private const string NoNativeMessage = "No native error message provided.";
    private static readonly Regex MemoryAddressRegex = GeneratedMemoryAddressRegex();
    private static readonly Regex WindowsPathRegex = GeneratedWindowsPathRegex();
    private static readonly Regex UnixPathRegex = GeneratedUnixPathRegex();
    private static readonly Regex UserHomeRegex = GeneratedUserHomeRegex();
    private static readonly Regex SecretPairRegex = GeneratedSecretPairRegex();

    [ThreadStatic]
    private static string? _lastCrossThreadErrorMessage;

    /// <summary>
    ///     Executes a synchronous native invoking, marshaling to the window thread if necessary.
    /// </summary>
    /// <typeparam name="TResult">The return type of the callback.</typeparam>
    /// <param name="windowHandleOwner">The owner of the native window handle.</param>
    /// <param name="managedThreadId">The managed thread ID of the window thread.</param>
    /// <param name="callback">The function to execute.</param>
    /// <param name="access">The access level required for the native window handle.</param>
    /// <returns>The result of the callback.</returns>
    private static TResult? ExecuteInvokeSync<TResult>(
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        Func<IntPtr, TResult> callback,
        NativeHandleAccess access = NativeHandleAccess.Feature
    ) {
        ArgumentNullException.ThrowIfNull(windowHandleOwner);
        using NativeHandleLease lease = windowHandleOwner.AcquireNativeHandle(access);
        IntPtr nativeHandle = lease.Handle;

        TResult? result = default;
        Exception? callbackException = null;
        bool completed = false;

        Marshal.SetLastPInvokeError(0);

        // Linux runtime owns GTK/WebKit on a dedicated native UI thread. Managed thread IDs are not a reliable proxy
        // for native UI-thread affinity there, so Linux must always marshal through InfiniFrameNative.Invoke.
        // On Windows/macOS, same-thread execution is still valid and avoids extra dispatch overhead.
        if (!OperatingSystem.IsLinux() && Environment.CurrentManagedThreadId == managedThreadId) {
            try {
                result = callback(nativeHandle);
            }
            catch (Exception ex) when (ex is not (ApplicationException or OutOfMemoryException or AccessViolationException or StackOverflowException or ThreadAbortException or OperationCanceledException)) {
                callbackException = ex;
            }
            finally {
                completed = true;
            }
        }

        // Otherwise, we need to execute it on the window thread.
        else {
            string? nativeErrorMessage = null;
            InfiniFrameNative.Invoke(nativeHandle, callback: () => {
                try {
                    result = callback(nativeHandle);
                }
                catch (Exception ex) when (ex is not (ApplicationException or OutOfMemoryException or AccessViolationException or StackOverflowException or ThreadAbortException or OperationCanceledException)) {
                    callbackException = ex;
                }
                finally {
                    // Capture the native error message on the UI thread before it's lost.
                    nativeErrorMessage = InfiniFrameNative.GetLastErrorMessage();
                    completed = true;
                }
            });
            // Propagate the captured error message to the calling thread's context.
            if (nativeErrorMessage is not null) {
                _lastCrossThreadErrorMessage = nativeErrorMessage;
            }
        }

        if (!completed) throw new InvalidOperationException("InfiniFrameNative.Invoke must execute synchronously. The callback did not complete before Invoke returned.");

        if (callbackException is not null) ExceptionDispatchInfo.Capture(callbackException).Throw();

        return result;

    }

    internal static void InvokeSyncForLifecycle(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        NativeHandleAccess access,
        Func<IntPtr, InfiniFrameNativeInteropStatus> callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        InfiniFrameNativeInteropStatus status = ExecuteInvokeSync(windowHandleOwner,
            managedThreadId,
            callback,
            access);
        EnsureSuccess(logger, status);
    }

    internal static void InvokeSyncForLifecycle(
        ILogger logger,
        INativeWindowHandleOwner windowHandleOwner,
        int managedThreadId,
        NativeHandleAccess access,
        Action callback
    ) {
        ArgumentNullException.ThrowIfNull(callback);
        _ = ExecuteInvokeSync<object?>(windowHandleOwner, managedThreadId, callback: _ => {
            callback();
            return null;
        }, access);
    }

    /// <summary>
    ///     Ensures the native interop call succeeded; throws <see cref="ApplicationException" /> if it failed.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="status">The status returned from the native call.</param>
    private static void EnsureSuccess(ILogger logger, InfiniFrameNativeInteropStatus status) {
        if (status is InfiniFrameNativeInteropStatus.Success) {
            // The explicit interop status is authoritative. A managed callback executed inside a native dispatch can
            // leave an unrelated Win32 last-error value on the thread even though the enclosing operation succeeded.
            Marshal.SetLastPInvokeError(0);
            return;
        }
        if (status is InfiniFrameNativeInteropStatus.NotSupported)
            throw new NotSupportedException("The active native WebView adapter does not support this operation.");

        int fallbackLastError = Marshal.GetLastPInvokeError();

        string sanitizedStatus = Sanitize(status.ToString());
        logger.LogCritical("Native interop call failed with unknown status state. Fallback last error {FallbackLastError} whilst the received status is {FallbackStatus}", fallbackLastError, sanitizedStatus);

        string message;
        // First, try the thread-local error message (for same-thread calls).
        string? foundMessage = InfiniFrameNative.GetLastErrorMessage();
        // If empty, try the cross-thread captured message (for dispatched calls).
        if (string.IsNullOrEmpty(foundMessage)) {
            foundMessage = Interlocked.Exchange(ref _lastCrossThreadErrorMessage, null);
        }

        message = foundMessage is not null ? foundMessage : NoNativeMessage;


        InfiniFrameNativeInteropStatus actualStatus = status;

        string sanitizedMessage = Sanitize(message);
        string sanitizedActualStatus = Sanitize(actualStatus.ToString());

        logger.LogCritical("Native interop call failed. Status: {FallbackStatus}. Fallback last error {FallbackLastError}. {FallbackMessage}", sanitizedActualStatus, fallbackLastError, sanitizedMessage);
        throw new InfiniFrameNativeInteropException($"Native interop call failed with status {sanitizedActualStatus}. Fallback last error {fallbackLastError}. {sanitizedMessage}");
    }

    private static string Sanitize(string message) {
        if (string.IsNullOrWhiteSpace(message)) return NoNativeMessage;

        string sanitized = MemoryAddressRegex.Replace(message, "<address>");
        sanitized = WindowsPathRegex.Replace(sanitized, "<path>");
        sanitized = UnixPathRegex.Replace(sanitized, "<path>");
        sanitized = UserHomeRegex.Replace(sanitized, "/<user>");
        sanitized = SecretPairRegex.Replace(sanitized, "$1=<redacted>");

        return sanitized;
    }

    [GeneratedRegex(@"0x[0-9A-Fa-f]+")]
    private static partial Regex GeneratedMemoryAddressRegex();
    [GeneratedRegex(@"[A-Za-z]:\\[^\s""']+")]
    private static partial Regex GeneratedWindowsPathRegex();
    [GeneratedRegex(@"(?<![A-Za-z0-9+.-]:)(?:/[^/\s""']+){2,}")]
    private static partial Regex GeneratedUnixPathRegex();
    [GeneratedRegex(@"(?i)(?:^|[\\/])(users|home)[\\/][^\\/:\s""']+", RegexOptions.None, "en-US")]
    private static partial Regex GeneratedUserHomeRegex();
    [GeneratedRegex(@"(?i)\b(token|api[_-]?key|secret|password|passwd|pwd|bearer)\b\s*[:=]\s*[^\s,;""']+", RegexOptions.None, "en-US")]
    private static partial Regex GeneratedSecretPairRegex();

}

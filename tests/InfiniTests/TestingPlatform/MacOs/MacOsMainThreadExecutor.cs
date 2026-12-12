// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;
using InfiniTests.Native;
using TUnit.Core.Interfaces;

namespace InfiniTests.TestingPlatform.MacOs;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public sealed class MacOsMainThreadExecutor : ITestExecutor {
    private const string NativeWindowTestNamespace = "InfiniTests.InfiniFrame.Window";
    private const string LibDispatch = "/usr/lib/system/libdispatch.dylib";

    private static readonly Lazy<IntPtr> MainQueue = new(ResolveMainQueue);
    private static readonly DispatchWorkCallback DispatchWork = InvokeDispatchWork;
    internal static readonly IntPtr DispatchWorkPointer = Marshal.GetFunctionPointerForDelegate(DispatchWork);
    internal static readonly TimeSpan MainQueueTimeout = TimeSpan.FromSeconds(30);
    // AppKit and the test host share one main queue. Keep a lease for the complete async test lifetime so
    // continuations from separate tests cannot interleave on that queue.
    private static readonly SemaphoreSlim MainQueueTestLease = new(1, 1);

    // -----------------------------------------------------------------------------------------------------------------
    // Methods
    // -----------------------------------------------------------------------------------------------------------------
    public async ValueTask ExecuteTest(
        TestContext context,
        Func<ValueTask> action
    ) {
        if (!OperatingSystem.IsMacOS() || !RequiresMainQueue(context) || MacOsNative.IsMainThread() == 1) {
            await action();
            return;
        }

        CancellationToken cancellationToken = context.Execution.CancellationToken;
        await MainQueueTestLease.WaitAsync(cancellationToken);
        try {
            await DispatchToMainQueueAsync(action, cancellationToken);
        }
        finally {
            MainQueueTestLease.Release();
        }
    }

    private static bool RequiresMainQueue(TestContext context)
        => context.Metadata.TestDetails.HasAttribute<MacOsMainThreadTestExecutorAttribute>()
            || IsNativeWindowTest(context);

    private static bool IsNativeWindowTest(TestContext context) {
        string? testNamespace = context.Metadata.TestDetails.Class.ClassType.Namespace;
        return testNamespace is not null && (
            testNamespace.Equals(NativeWindowTestNamespace, StringComparison.Ordinal) ||
            testNamespace.StartsWith(NativeWindowTestNamespace + ".", StringComparison.Ordinal)
        );
    }

    private static IntPtr ResolveMainQueue() {
        if (!NativeLibrary.TryLoad(LibDispatch, out IntPtr libDispatchHandle)) {
            throw new DllNotFoundException($"Unable to load '{LibDispatch}'.");
        }

        if (NativeLibrary.TryGetExport(libDispatchHandle, "dispatch_get_main_queue", out IntPtr queueGetterPtr)) {
            var queueGetter = Marshal.GetDelegateForFunctionPointer<DispatchGetMainQueueCallback>(queueGetterPtr);
            return queueGetter();
        }

        foreach (string queueSymbol in new[] { "_dispatch_main_q", "__dispatch_main_q" }) {
            if (NativeLibrary.TryGetExport(libDispatchHandle, queueSymbol, out IntPtr queuePtr)) {
                return queuePtr;
            }
        }

        throw new EntryPointNotFoundException(
            "Unable to resolve the macOS main dispatch queue symbol in libdispatch.");
    }

    internal static IntPtr MainQueueHandle => MainQueue.Value;

    private static async ValueTask DispatchToMainQueueAsync(
        Func<ValueTask> action,
        CancellationToken cancellationToken
    ) {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // A test can time out while its main-queue continuation is still completing.
        // Observe any late fault without changing what an active waiter receives.
        _ = completion.Task.ContinueWith(
            static task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        var state = new MainQueueTestWork(action, completion, cancellationToken);
        GCHandle handle = GCHandle.Alloc(state);

        MacOsNative.DispatchAsync(MainQueue.Value, GCHandle.ToIntPtr(handle), DispatchWorkPointer);

        Task completedTask = await Task.WhenAny(
            completion.Task,
            Task.Delay(MainQueueTimeout, cancellationToken)
        );
        if (completedTask != completion.Task) {
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException(
                "Timed out while waiting for the macOS main queue to execute a window test. " +
                "The AppKit main thread is not pumping dispatch work in this test host.");
        }

        await completion.Task;
    }

    private static void InvokeDispatchWork(IntPtr context) {
        GCHandle handle = GCHandle.FromIntPtr(context);
        object target = handle.Target!;
        handle.Free();

        switch (target) {
            case MainQueueTestWork work:
                work.Start();
                break;
            case MainQueueCallback callback:
                callback.Invoke();
                break;
            default:
                throw new InvalidOperationException($"Unexpected macOS main queue work item type '{target.GetType()}'.");
        }
    }

}

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame.NativeBridge.NativeHandles;

namespace InfiniFrame.Window;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public sealed class PendingNativeWindowHandle(NativeWindowHandle handle) : IDisposable {
    private NativeWindowHandle? _ownedHandle = handle;

    internal NativeWindowHandle Handle
        => _ownedHandle ?? throw new InvalidOperationException("Native window handle ownership has already transferred.");

    internal void Transfer() {
        _ = Interlocked.Exchange(ref _ownedHandle, null)
            ?? throw new InvalidOperationException("Native window handle ownership has already transferred.");
    }

    public void Dispose()
        => Interlocked.Exchange(ref _ownedHandle, null)?.Dispose();
}

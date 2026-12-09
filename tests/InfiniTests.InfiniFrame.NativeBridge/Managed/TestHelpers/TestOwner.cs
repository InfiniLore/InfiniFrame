// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame.NativeBridge.NativeHandles;

namespace InfiniTests.InfiniFrame.NativeBridge.Managed.TestHelpers;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class TestOwner(IntPtr value) : INativeWindowHandleOwner, IDisposable {
    private readonly NativeWindowHandle _handle = new(value, false);
    private int _closed;

    public void Dispose() {
        Volatile.Write(ref _closed, 1);
        _handle.Dispose();
    }

    public NativeHandleLease AcquireNativeHandle(NativeHandleAccess access = NativeHandleAccess.Feature) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _closed) != 0, nameof(TestOwner));
        return new NativeHandleLease(_handle);
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame.NativeBridge.NativeHandles;

namespace InfiniTests.InfiniFrame.NativeBridge.TestHelpers;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class TestHandleOwner(IntPtr value) : INativeWindowHandleOwner {
    private readonly NativeWindowHandle _handle = new(value, false);

    public NativeHandleLease AcquireNativeHandle(NativeHandleAccess access = NativeHandleAccess.Feature) => new(_handle);
}

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using Microsoft.Win32.SafeHandles;

namespace InfiniFrame.NativeBridge.NativeHandles;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Owns a native InfiniFrame application instance.</summary>
public sealed class NativeApplicationHandle : SafeHandleZeroOrMinusOneIsInvalid {
    private int _releaseStatus = (int)InfiniFrameNativeInteropStatus.Success;

    internal NativeApplicationHandle(IntPtr handle) : base(true) {
        SetHandle(handle);
    }

    internal InfiniFrameNativeInteropStatus ReleaseStatus
        => (InfiniFrameNativeInteropStatus)Volatile.Read(ref _releaseStatus);

    internal bool TryRelease() {
        if (IsClosed) return ReleaseStatus == InfiniFrameNativeInteropStatus.Success;

        bool released = ReleaseHandle();
        if (released) SetHandleAsInvalid();
        return released;
    }

    protected override bool ReleaseHandle() {
        // This is the native SafeHandle release boundary; no managed equivalent exists.
        // codeql[cs/call-to-unmanaged-code]
        InfiniFrameNativeInteropStatus status = InfiniFrameNative.ApplicationDestructor(handle);
        Volatile.Write(ref _releaseStatus, (int)status);
        return status == InfiniFrameNativeInteropStatus.Success;
    }
}

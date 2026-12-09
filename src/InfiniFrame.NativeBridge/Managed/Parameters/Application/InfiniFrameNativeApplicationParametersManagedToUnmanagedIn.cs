// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge.Parameters.Application;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal ref struct InfiniFrameNativeApplicationParametersManagedToUnmanagedIn {
    private InfiniFrameNativeApplicationParametersUnmanaged _unmanaged;

    public void FromManaged(InfiniFrameNativeApplicationParameters managed) {
        _unmanaged = new InfiniFrameNativeApplicationParametersUnmanaged {
            WebView2RuntimePath = ToUtf8Ptr(managed.WebView2RuntimePath),
            NotificationRegistrationId = ToUtf8Ptr(managed.NotificationRegistrationId),
            AppUserModelId = ToUtf8Ptr(managed.AppUserModelId),
            DefaultNotificationIcon = ToUtf8Ptr(managed.DefaultNotificationIcon),
            Size = managed.Size
        };
    }

    public InfiniFrameNativeApplicationParametersUnmanaged ToUnmanaged() => _unmanaged;

    public void Free() {
        Marshal.FreeCoTaskMem(_unmanaged.WebView2RuntimePath);
        Marshal.FreeCoTaskMem(_unmanaged.NotificationRegistrationId);
        Marshal.FreeCoTaskMem(_unmanaged.AppUserModelId);
        Marshal.FreeCoTaskMem(_unmanaged.DefaultNotificationIcon);
    }

    private static IntPtr ToUtf8Ptr(string? value) => value is null
        ? IntPtr.Zero
        : Marshal.StringToCoTaskMemUTF8(value);
}

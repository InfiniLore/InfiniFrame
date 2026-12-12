// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge.Parameters.Application;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[StructLayout(LayoutKind.Sequential)]
internal struct InfiniFrameNativeApplicationParametersUnmanaged {
    internal IntPtr WebView2RuntimePath;
    internal IntPtr NotificationRegistrationId;
    internal IntPtr AppUserModelId;
    internal IntPtr DefaultNotificationIcon;
    internal int Size;
}

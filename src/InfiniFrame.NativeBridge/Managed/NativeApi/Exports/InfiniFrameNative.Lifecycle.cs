// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using InfiniFrame.NativeBridge.Parameters.Application;
using InfiniFrame.NativeBridge.Parameters.Window;

namespace InfiniFrame.NativeBridge;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public partial class InfiniFrameNative {
    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNativeApplication_ctor", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial InfiniFrameNativeInteropStatus ApplicationConstructorNative(out IntPtr value);

    internal static InfiniFrameNativeInteropStatus ApplicationConstructor(out IntPtr value)
        => ApplicationConstructorNative(out value);

    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNativeApplication_Register", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus ApplicationRegister(IntPtr instance);

    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNativeApplication_Configure", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial InfiniFrameNativeInteropStatus ApplicationConfigureNative(IntPtr instance, IntPtr parameters);

    internal static InfiniFrameNativeInteropStatus ApplicationConfigure(
        IntPtr instance,
        in InfiniFrameNativeApplicationParameters parameters
    ) {
        var marshaller = new InfiniFrameNativeApplicationParametersManagedToUnmanagedIn();
        marshaller.FromManaged(parameters);
        IntPtr unmanagedPtr = IntPtr.Zero;

        try {
            unmanagedPtr = Marshal.AllocHGlobal(
                Marshal.SizeOf<InfiniFrameNativeApplicationParametersUnmanaged>()
            );
            Marshal.StructureToPtr(marshaller.ToUnmanaged(), unmanagedPtr, false);
            return ApplicationConfigureNative(instance, unmanagedPtr);
        }
        finally {
            if (unmanagedPtr != IntPtr.Zero) Marshal.FreeHGlobal(unmanagedPtr);
            marshaller.Free();
        }
    }

    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNativeApplication_Run", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus ApplicationRun(IntPtr instance);

    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNativeApplication_Shutdown", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus ApplicationShutdown(IntPtr instance);

    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNativeApplication_dtor")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus ApplicationDestructor(IntPtr instance);

    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNativeApplication_GetWindowCount", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial InfiniFrameNativeInteropStatus ApplicationGetWindowCountNative(
        IntPtr instance,
        out nuint value
    );

    internal static InfiniFrameNativeInteropStatus ApplicationGetWindowCount(IntPtr instance, out nuint value)
        => ApplicationGetWindowCountNative(instance, out value);

    /// <summary>
    ///     Creates a new native window instance with the specified parameters.
    /// </summary>
    /// <param name="parameters">The initialization parameters.</param>
    /// <param name="value">The created native window instance handle.</param>
    /// <returns>A status code indicating success or failure.</returns>
    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNative_ctor", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial InfiniFrameNativeInteropStatus ConstructorNative(IntPtr parameters, out IntPtr value);

    internal static InfiniFrameNativeInteropStatus Constructor(
        in InfiniFrameNativeWindowParameters parameters,
        out IntPtr value
    ) {
        var marshaller = new InfiniFrameNativeWindowParametersManagedToUnmanagedIn();
        marshaller.FromManaged(parameters);
        var unmanaged = marshaller.ToUnmanaged();
        IntPtr unmanagedPtr = IntPtr.Zero;

        try {
            unmanagedPtr = Marshal.AllocHGlobal(
                Marshal.SizeOf<InfiniFrameNativeWindowParametersUnmanaged>()
            );
            Marshal.StructureToPtr(unmanaged, unmanagedPtr, false);
            return ConstructorNative(unmanagedPtr, out value);
        }
        finally {
            if (unmanagedPtr != IntPtr.Zero) Marshal.FreeHGlobal(unmanagedPtr);
            marshaller.Free();
        }
    }

    /// <summary>
    ///     Destroys the native window instance and releases its resources.
    /// </summary>
    /// <param name="instance">The native window instance handle.</param>
    /// <returns>A status code indicating success or failure.</returns>
    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNative_dtor")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus Destructor(IntPtr instance);

    /// <summary>
    ///     Closes the native window.
    /// </summary>
    /// <param name="instance">The native window instance handle.</param>
    /// <returns>A status code indicating success or failure.</returns>
    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNative_Close", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus Close(IntPtr instance);

    /// <summary>
    ///     Blocks until the native window has been closed and all resources are released.
    /// </summary>
    /// <param name="instance">The native window instance handle.</param>
    /// <returns>A status code indicating success or failure.</returns>
    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNative_WaitForExit", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus WaitForExit(IntPtr instance);

    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNative_SetReadyCallback", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus SetReadyCallback(IntPtr instance, ContextAction callback, IntPtr context);

    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNative_SetReadyFailureCallback", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus SetReadyFailureCallback(IntPtr instance, ContextAction callback, IntPtr context);

    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNative_SetTeardownCallback", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus SetTeardownCallback(IntPtr instance, ContextAction callback, IntPtr context);

    /// <summary>
    ///     Shuts down the native UI thread and releases all global resources.
    ///     Must be called before process exit on Linux to prevent GLib assertion failures.
    /// </summary>
    /// <returns>A status code indicating success or failure.</returns>
    [LibraryImport(ArtifactManifest.NativeLibraryName, EntryPoint = "InfiniFrameNative_Shutdown")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial InfiniFrameNativeInteropStatus Shutdown();
}

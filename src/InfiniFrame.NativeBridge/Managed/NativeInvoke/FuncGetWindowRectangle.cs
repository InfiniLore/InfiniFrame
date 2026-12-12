// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.NativeBridge;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Represents a native interop callback that returns four output values.</summary>
internal delegate InfiniFrameNativeInteropStatus FuncGetWindowRectangle<T1, T2, T3, T4>(
    IntPtr handle,
    out T1? arg,
    out T2? arg2,
    out T3? arg3,
    out T4? arg4
);

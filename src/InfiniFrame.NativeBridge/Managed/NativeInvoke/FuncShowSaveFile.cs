// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.NativeBridge;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Represents a native interop callback for showing a save-file dialog.</summary>
internal delegate InfiniFrameNativeInteropStatus FuncShowSaveFile<in T1, in T2, in T3, in T4, in T5, T6>(
    IntPtr handle,
    T1 arg,
    T2 arg2,
    T3 arg3,
    T4 arg4,
    T5 arg5,
    out T6? arg6
);

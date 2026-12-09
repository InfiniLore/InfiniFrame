// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.NativeBridge;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Represents a native interop callback for opening a folder dialog.</summary>
internal delegate InfiniFrameNativeInteropStatus FuncShowOpenDialogFolders<in T1, in T2, in T3, T4>(
    IntPtr handle,
    T1 arg,
    T2 arg2,
    T3 arg3,
    out T4? arg4
);

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate void FileDialogCompletedCallback(
    IntPtr context,
    ulong operationId,
    int result,
    int valueCount,
    IntPtr values
);

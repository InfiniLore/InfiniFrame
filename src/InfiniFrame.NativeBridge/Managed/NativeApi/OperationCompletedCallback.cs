// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate void OperationCompletedCallback(
    IntPtr context,
    ulong operationId,
    int result,
    int nativeCode,
    IntPtr failureUtf8
);

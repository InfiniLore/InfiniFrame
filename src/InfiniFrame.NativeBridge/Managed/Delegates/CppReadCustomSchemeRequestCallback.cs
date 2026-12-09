// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge.Delegates;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Reads a bounded chunk from a native custom-scheme request body.</summary>
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate int CppReadCustomSchemeRequestCallback(
    IntPtr bodyContext,
    IntPtr destination,
    ulong capacity,
    out ulong bytesRead
);

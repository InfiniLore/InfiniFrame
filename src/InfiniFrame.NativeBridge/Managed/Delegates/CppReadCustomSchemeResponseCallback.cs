// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge.Delegates;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Reads a bounded chunk from a managed custom-scheme response stream.</summary>
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate int CppReadCustomSchemeResponseCallback(
    IntPtr ownerContext,
    IntPtr destination,
    ulong capacity,
    out ulong bytesRead
);

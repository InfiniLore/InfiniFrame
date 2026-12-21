// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge.Delegates;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Receives a borrowed native byte payload and copies it into managed memory.</summary>
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate void CppWebMessageBytesReceivedCallback(
    IntPtr bytes,
    nuint byteLength,
    [MarshalAs(UnmanagedType.LPUTF8Str)] string? origin
);

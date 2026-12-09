// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge.Delegates;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Produces a custom-scheme response for borrowed request metadata.</summary>
/// <param name="request">Request fields and body, borrowed for the callback duration.</param>
/// <param name="response">Caller-owned descriptor, initially zeroed.</param>
/// <returns>Non-zero when a response was produced; zero for not found or handler failure.</returns>
[UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
public delegate int CppWebResourceRequestedCallback(
    ref CustomSchemeRequestDescriptor request,
    ref CustomSchemeResponseDescriptor response
);

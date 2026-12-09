// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge.Delegates;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>A borrowed request header entry passed to a custom-scheme callback.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct CustomSchemeHeaderDescriptor {
    public IntPtr NameUtf8;
    public IntPtr ValueUtf8;
}

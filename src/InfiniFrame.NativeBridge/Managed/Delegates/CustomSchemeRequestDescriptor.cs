// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge.Delegates;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Borrowed request metadata passed to a custom-scheme callback.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct CustomSchemeRequestDescriptor {
    public const uint CurrentAbiVersion = 1;
    public uint StructSize;
    public uint AbiVersion;
    public IntPtr UriUtf8;
    public IntPtr MethodUtf8;
    public IntPtr Headers;
    public uint HeaderCount;
    public IntPtr Body;
    public ulong BodyLength;
}

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices.Marshalling;

namespace InfiniFrame.NativeBridge.Parameters.Window;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[CustomMarshaller(
    typeof(InfiniFrameNativeWindowParameters),
    MarshalMode.ManagedToUnmanagedIn,
    typeof(InfiniFrameNativeWindowParametersManagedToUnmanagedIn)
)]
internal static class InfiniFrameNativeWindowParametersMarshaller { }

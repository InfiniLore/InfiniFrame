// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices.Marshalling;

namespace InfiniFrame.NativeBridge.Parameters.Application;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[CustomMarshaller(
    typeof(InfiniFrameNativeApplicationParameters),
    MarshalMode.ManagedToUnmanagedIn,
    typeof(InfiniFrameNativeApplicationParametersManagedToUnmanagedIn)
)]
internal static class InfiniFrameNativeApplicationParametersMarshaller { }

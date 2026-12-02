// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;
using InfiniFrame.NativeBridge;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class NativeTestExportsTests {

    [Test]
    public async Task NativeLibraryCopiedToTestOutput_ExportsCustomSchemeResponseHelpers(CancellationToken ct = default) {
        // Arrange
        string libraryPath = Path.Combine(
            AppContext.BaseDirectory,
            ArtifactManifest.ResolveNativeLibraryFileNameForCurrentPlatform());

        await Assert.That(File.Exists(libraryPath)).IsTrue();

        IntPtr library = NativeLibrary.Load(libraryPath);

        // Act & Assert
        try {
            string[] requiredExports = [
                "InfiniFrameNativeTests_ParseOrigin",
                "InfiniFrameNativeTests_IsSameOrigin",
                "InfiniFrameNativeTests_BuildHeaders"
            ];

            foreach (string exportName in requiredExports) {
                await Assert.That(NativeLibrary.TryGetExport(library, exportName, out _)).IsTrue();
            }
        }
        finally {
            NativeLibrary.Free(library);
        }
    }
}

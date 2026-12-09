// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame.BlazorWebView.FileProviders;

namespace InfiniTests.InfiniFrame.BlazorWebView.StaticAssets;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class ManifestDirectoryFileInfoTests {

    // -----------------------------------------------------------------------------------------------------------------
    // Test Methods
    // -----------------------------------------------------------------------------------------------------------------
    [Test]
    public async Task Properties_ShouldReturnDirectoryDefaults(CancellationToken ct = default) {
        // Arrange

        // Act
        var info = new ManifestDirectoryFileInfo("test-dir");

        // Assert
        await Assert.That(info.Exists).IsTrue();
        await Assert.That(info.Length).IsEqualTo(-1);
        await Assert.That(info.PhysicalPath).IsEqualTo(string.Empty);
        await Assert.That(info.Name).IsEqualTo("test-dir");
        await Assert.That(info.LastModified).IsEqualTo(DateTimeOffset.MinValue);
        await Assert.That(info.IsDirectory).IsTrue();
    }

    [Test]
    public async Task CreateReadStream_ShouldThrowInvalidOperationException(CancellationToken ct = default) {
        // Arrange
        var info = new ManifestDirectoryFileInfo("test-dir");

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(() => {
            info.CreateReadStream();
        }));
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.StaticAssets;
using InfiniTests.InfiniFrame.Window.StaticAssets.TestHelpers;

namespace InfiniTests.InfiniFrame.Window.StaticAssets;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class InfiniFrameStaticAssetsTests {

    // -----------------------------------------------------------------------------------------------------------------
    // Test Methods
    // -----------------------------------------------------------------------------------------------------------------
    [Test]
    public async Task DeepCopy_ShouldReturnNewInstanceWithSameValues(CancellationToken ct = default) {
        // Arrange
        var provider = new InfiniFrameStaticAssetsTestFileProvider();
        var assets = new InfiniFrameStaticAssets {
            FileProvider = provider,
            BaseUri = "app://localhost/",
            DefaultDocument = "index.html"
        };

        // Act
        IInfiniFrameStaticAssets copy = assets.DeepCopy();

        // Assert
        await Assert.That(copy).IsNotSameReferenceAs(assets);
        await Assert.That(copy.FileProvider).IsSameReferenceAs(provider);
        await Assert.That(copy.BaseUri).IsEqualTo("app://localhost/");
        await Assert.That(copy.DefaultDocument).IsEqualTo("index.html");
    }

    [Test]
    public async Task Properties_ShouldBeSettable(CancellationToken ct = default) {
        // Arrange
        var provider = new InfiniFrameStaticAssetsTestFileProvider();

        // Act
        var assets = new InfiniFrameStaticAssets {
            FileProvider = provider,
            BaseUri = "custom://host/",
            DefaultDocument = "home.html"
        };

        // Assert
        await Assert.That(assets.FileProvider).IsSameReferenceAs(provider);
        await Assert.That(assets.BaseUri).IsEqualTo("custom://host/");
        await Assert.That(assets.DefaultDocument).IsEqualTo("home.html");
    }
}

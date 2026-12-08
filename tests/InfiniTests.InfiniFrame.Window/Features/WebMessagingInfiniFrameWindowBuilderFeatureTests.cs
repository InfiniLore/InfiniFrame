// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.Window.Builder;

namespace InfiniTests.InfiniFrame.Window.Features;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public sealed class WebMessagingInfiniFrameWindowBuilderFeatureTests {
    [Test]
    public async Task MaximumMessageSize_DefaultsToSixteenMiB() {
        // Arrange
        var builder = InfiniFrameWindowBuilder.Create();

        // Act
        int maximumBytes = builder.Features.WebMessaging.MaximumMessageSizeBytes;

        // Assert
        await Assert.That(maximumBytes).IsEqualTo(16 * 1024 * 1024);
    }

    [Test]
    public async Task SetMaximumMessageSizeBytes_AcceptsConfiguredBoundaryValues() {
        // Arrange
        var builder = InfiniFrameWindowBuilder.Create();
        const int configuredBytes = WebMessageSizeLimits.MaximumSizeBytes;

        // Act
        builder.SetMaxWebMessageSizeBytes(configuredBytes);

        // Assert
        await Assert.That(builder.Features.WebMessaging.MaximumMessageSizeBytes).IsEqualTo(configuredBytes);
    }

    [Test]
    public async Task SetMaximumMessageSizeBytes_RejectsValuesOutsideSupportedRange() {
        // Arrange
        var builder = InfiniFrameWindowBuilder.Create();

        // Act & Assert
        await Assert.That(() =>
                builder.SetMaxWebMessageSizeBytes(WebMessageSizeLimits.MinimumSizeBytes - 1))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() =>
                builder.SetMaxWebMessageSizeBytes(WebMessageSizeLimits.MaximumSizeBytes + 1))
            .Throws<ArgumentOutOfRangeException>();
    }
}

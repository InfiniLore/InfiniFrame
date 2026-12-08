// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.Application;

namespace InfiniTests.InfiniFrame.Application;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class InfiniFrameApplicationBuilderTests {
    [Test]
    [NotInParallelInfiniTests]
    public async Task WithWindow_RegistersUnnamedWindowWithoutIntegrationId(CancellationToken ct = default) {
        // Arrange
        const string pageContent = "<html><body>App</body></html>";
        InfiniFrameApplicationBuilder builder = InfiniFrameApplication.CreateBuilder();

        // Act
        builder.WithWindow(static window => window.SetStartPageContent(pageContent));
        
        // Assert
        await Assert.That(builder.WindowRegistrations)
            .IsNotEmpty()
            .And.Count().IsEqualTo(1);
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task Build_CannotBeCalledTwiceOnTheSameBuilder(CancellationToken ct = default) {
        // Arrange
        InfiniFrameApplicationBuilder builder = InfiniFrameApplication.CreateBuilder();

        // Act
        await using InfiniFrameApplication application = builder.Build();

        // Assert
        await Assert.That(() => builder.Build()).Throws<InvalidOperationException>();
    }
}

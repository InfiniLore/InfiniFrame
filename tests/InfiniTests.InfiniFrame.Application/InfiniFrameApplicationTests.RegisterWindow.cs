// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using InfiniFrame.Application;

namespace InfiniTests.InfiniFrame.Application;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public sealed partial class InfiniFrameApplicationTests {
    [Test]
    [NotInParallelInfiniTests]
    public async Task RegisterWindow_DuplicateIdThrows(CancellationToken ct = default) {
        // Arrange
        await using InfiniFrameApplication application = InfiniFrameApplication.Initialize();

        // Act
        application.RegisterWindow("main", configure: static _ => {});

        // Assert
        // ReSharper disable once AccessToDisposedClosure
        await Assert.That(() => {
                application.RegisterWindow("main", configure: static _ => {});
            })
            .Throws<ArgumentException>();
    }

    [Test]
    [NotInParallelInfiniTests]
    [SuppressMessage("ReSharper", "AccessToDisposedClosure")]
    public async Task RegisterWindow_RejectsEmptyWhitespaceAndNullIdentifiers(CancellationToken ct = default) {
        // Arrange
        await using InfiniFrameApplication application = InfiniFrameApplication.Initialize();

        // Act & Assert
        await Assert.That(() => application.RegisterWindow("", static _ => { }))
            .Throws<ArgumentException>();
        await Assert.That(() => application.RegisterWindow("  ", static _ => { }))
            .Throws<ArgumentException>();
        await Assert.That(() => application.RegisterWindow(null!, static _ => { }))
            .Throws<ArgumentException>();
        await Assert.That(() => application.RegisterWindow("main", null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task RegisterWindow_IdentifiersAreOrdinalAndCaseSensitive(CancellationToken ct = default) {
        // Arrange
        await using InfiniFrameApplication application = InfiniFrameApplication.Initialize();

        // Act
        application.RegisterWindow("main", static _ => { });
        application.RegisterWindow("Main", static _ => { });

        // Assert
        await Assert.That(application.WindowRegistrations).Count().IsEqualTo(2);
    }
    
    [Test]
    [NotInParallelInfiniTests]
    public async Task RegisterWindow_AfterRunFails(CancellationToken ct = default) {
        // Arrange
        await using InfiniFrameApplication application = InfiniFrameApplication.Initialize();

        // Act
        await application.RunAsync(ct);

        // Assert
        await Assert.That(() => {
                // ReSharper disable once AccessToDisposedClosure
                application.RegisterWindow(static _ => {});
            })
            .Throws<InvalidOperationException>();
    }
}

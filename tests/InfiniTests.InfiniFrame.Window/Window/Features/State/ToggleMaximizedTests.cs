// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;

namespace InfiniTests.InfiniFrame.Window.Features.State;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class ToggleMaximizedTests {
    [Test]
    [NotInParallelInfiniTests]
    [SkipOnLinux]
    [DefaultTimeout(15_000)]
    public async Task AtWindowStage_DirectAssignment(CancellationToken ct) {
        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(ct);
        IInfiniFrameWindow window = windowUtility.Window;
        await window.WaitForReadyAsync(ct);
        bool initialValue = window.Features.State.IsMaximized;

        // Act
        window.Features.State.ToggleMaximized();

        // Assert
        bool updatedValue = await PollUtility.WaitForValueAsync(
            () => window.Features.State.IsMaximized,
            !initialValue,
            TimeSpan.FromSeconds(5),
            ct
        );
        await Assert.That(updatedValue).IsEqualTo(!initialValue);
    }

    [Test]
    [NotInParallelInfiniTests]
    [SkipOnLinux]
    [DefaultTimeout(15_000)]
    public async Task AtWindowStage_ExtensionAssignment(CancellationToken ct) {
        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(ct);
        IInfiniFrameWindow window = windowUtility.Window;
        await window.WaitForReadyAsync(ct);
        bool initialValue = window.Features.State.IsMaximized;

        // Act
        IInfiniFrameWindow returnedWindow = window.ToggleMaximized();

        // Assert
        await Assert.That(returnedWindow).IsSameReferenceAs(window);
        bool updatedValue = await PollUtility.WaitForValueAsync(
            () => window.Features.State.IsMaximized,
            !initialValue,
            TimeSpan.FromSeconds(5),
            ct
        );
        await Assert.That(updatedValue).IsEqualTo(!initialValue);
    }
}

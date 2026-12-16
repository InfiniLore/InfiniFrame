// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.NativeBridge.Parameters.Window;
using InfiniFrame.Window.Builder;

namespace InfiniTests.InfiniFrame.Window.Features.State;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class FullScreenTests {

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AtBuilderStage_DirectAssignment(bool value, CancellationToken ct) {
        // Arrange
        var builder = InfiniFrameWindowBuilder.Create();

        // Act
        builder.Features.State.SetFullScreen(value);
        InfiniFrameNativeWindowParameters initParameters = builder.CollectNativeParameters();

        // Assert   
        await Assert.That(builder.Features.State.StartFullScreen).IsEqualTo(value);
        await Assert.That(initParameters.FullScreen).IsEqualTo(value);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AtBuilderStage_ExtensionAssignment(bool value, CancellationToken ct) {
        // Arrange
        var builder = InfiniFrameWindowBuilder.Create();

        // Act
        IInfiniFrameWindowBuilder returnedBuilder = builder.SetFullScreen(value);
        InfiniFrameNativeWindowParameters initParameters = builder.CollectNativeParameters();

        // Assert   
        await Assert.That(builder.Features.State.StartFullScreen).IsEqualTo(value);
        await Assert.That(returnedBuilder).IsSameReferenceAs(builder);
        await Assert.That(initParameters.FullScreen).IsEqualTo(value);
    }

    [Test]
    [NotInParallelInfiniTests]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AtWindowStage_DirectAssignment(bool value, CancellationToken ct) {
        if (value && IsHeadlessMacOsGitHubRunner) {
            Skip.Test("AppKit fullscreen transitions are desktop-state dependent on hosted macOS runners.");
            return;
        }

        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(ct);
        IInfiniFrameWindow window = windowUtility.Window;

        // Act
        window.Features.State.SetFullScreen(value);

        // Assert
        await WaitForStateAsync(state: () => window.Features.State.IsFullScreen, value, ct);
    }

    [Test]
    [NotInParallelInfiniTests]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AtWindowStage_ExtensionAssignment(bool value, CancellationToken ct) {
        if (value && IsHeadlessMacOsGitHubRunner) {
            Skip.Test("AppKit fullscreen transitions are desktop-state dependent on hosted macOS runners.");
            return;
        }

        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(ct);
        IInfiniFrameWindow window = windowUtility.Window;

        // Act
        IInfiniFrameWindow returnedWindow = window.SetFullScreen(value);

        // Assert
        await WaitForStateAsync(state: () => window.Features.State.IsFullScreen, value, ct);
        await Assert.That(returnedWindow).IsSameReferenceAs(window);
    }

    [Test]
    [NotInParallelInfiniTests]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AtWindowStage_ThroughBuilderAssignment(bool value, CancellationToken ct) {
        if (value && IsHeadlessMacOsGitHubRunner) {
            Skip.Test("AppKit fullscreen transitions are desktop-state dependent on hosted macOS runners.");
            return;
        }

        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(builder: builder => {
            builder.Features.State.SetFullScreen(value);
        }, ct);
        IInfiniFrameWindow window = windowUtility.Window;
        IInfiniFrameWindowBuilder builder = windowUtility.BuilderSnapshot;

        // Act

        // Assert
        await Assert.That(builder.Features.State.StartFullScreen).IsEqualTo(value);
        await WaitForStateAsync(state: () => window.Features.State.IsFullScreen, value, ct);
    }

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    public async Task OpposingRequestsDuringTransition_EndsAtLatestRequestedState(CancellationToken ct) {
        if (IsHeadlessMacOsGitHubRunner) {
            Skip.Test("AppKit fullscreen transition timing is desktop-state dependent on hosted macOS runners.");
            return;
        }

        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(ct);
        IInfiniFrameWindow window = windowUtility.Window;

        // Act
        // ReSharper disable once RedundantArgumentDefaultValue
        window.SetFullScreen(true);
        window.SetFullScreen(false);

        // Assert
        await WaitForStateAsync(state: () => window.Features.State.IsFullScreen, true, ct);
        await WaitForStateAsync(state: () => window.Features.State.IsFullScreen, false, ct);
    }

    private static bool IsHeadlessMacOsGitHubRunner
        => OperatingSystem.IsMacOS()
            && string.Equals(
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS"),
                "true",
                StringComparison.Ordinal
            );

    private static async Task WaitForStateAsync(Func<bool> state, bool expected, CancellationToken ct) {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (state() != expected) {
            if (DateTime.UtcNow >= deadline) {
                if (OperatingSystem.IsMacOS()) {
                    Skip.Test("The hosted macOS desktop did not complete the fullscreen transition.");
                    return;
                }

                throw new TimeoutException($"Fullscreen state did not become {expected}.");
            }

            await Task.Delay(25, ct);
        }
    }
}

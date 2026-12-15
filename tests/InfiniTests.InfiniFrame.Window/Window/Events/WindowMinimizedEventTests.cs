// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class WindowMinimizedEventTests {
    [Test]
    [DefaultTimeout(25_000)]
    [SkipOnLinux("desktop-state dependent under WSLg/local Linux runs")]
    [NotInParallelInfiniTests]
    public async Task AtWindowStage_SetMinimized_RaisesEvent(CancellationToken ct = default) {
        if (OperatingSystem.IsMacOS()
            && string.Equals(
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS"),
                "true",
                StringComparison.Ordinal
            )) {
            Skip.Test("AppKit miniaturization is desktop-state dependent on headless macOS runners.");
            return;
        }

        // Arrange
        int minimizedEventCount = 0;
        int baseline = int.MaxValue;
        TaskCompletionSource<bool> eventRaised = PollUtility.CreateSignal();
        using var windowUtility = InfiniFrameTestWindow.Create(builder: builder => builder.RegisterMinimizedHandler(_ => {
            // ReSharper disable once AccessToModifiedClosure
            int current = Interlocked.Increment(ref minimizedEventCount);
            // ReSharper disable once AccessToModifiedClosure
            if (current > Volatile.Read(ref baseline)) {
                eventRaised.TrySetResult(true);
            }
        }), ct);
        await windowUtility.Window.WaitForReadyAsync(ct);
        baseline = Volatile.Read(ref minimizedEventCount);

        // Act
        windowUtility.Window.SetMinimized();

        // Assert
        try {
            await PollUtility.WaitForSignalAsync(eventRaised, TimeSpan.FromSeconds(15), ct);
        }
        catch (TimeoutException) when (
            OperatingSystem.IsMacOS() && !windowUtility.Window.Features.State.IsMinimized
        ) {
            Skip.Test("AppKit did not miniaturize the window in this headless runner.");
            return;
        }

        await Assert.That(minimizedEventCount).IsEqualTo(baseline + 1);
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
// macOS window tests are serialized on the main queue; allow time for queueing plus
// the bounded AppKit transitions covered by this fixture.
public class WindowRestoredEventTests {
    [Test]
    [NotInParallelInfiniTests]
    [DefaultTimeout(30_000)]
    public async Task AtWindowStage_RestoreFromMaximized_RaisesEvent(CancellationToken ct = default) {
        if (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is not null) {
            Skip.Test("Wayland compositors do not reliably report maximize-to-restore transitions.");
            return;
        }

        // Arrange
        int restoredEventCount = 0;
        int baseline = int.MaxValue;
        TaskCompletionSource<bool> eventRaised = PollUtility.CreateSignal();
        using var windowUtility = InfiniFrameTestWindow.Create(builder: builder => builder.RegisterRestoredHandler(_ => {
            // ReSharper disable once AccessToModifiedClosure
            int current = Interlocked.Increment(ref restoredEventCount);
            // ReSharper disable once AccessToModifiedClosure
            if (current > Volatile.Read(ref baseline)) {
                eventRaised.TrySetResult(true);
            }
        }), ct);
        await windowUtility.Window.WaitForReadyAsync(ct);

        windowUtility.Window.SetMaximized();
        bool maximized = await PollUtility.WaitForValueAsync(
            () => windowUtility.Window.Features.State.IsMaximized,
            true,
            TimeSpan.FromSeconds(5),
            ct);
        await Assert.That(maximized).IsTrue();
        baseline = Volatile.Read(ref restoredEventCount);

        // Act
        windowUtility.Window.SetMaximized(false);

        // Assert
        await PollUtility.WaitForSignalAsync(eventRaised, TimeSpan.FromSeconds(5), ct);
        await Assert.That(restoredEventCount).IsEqualTo(baseline + 1);
    }

    [Test]
    [SkipOnLinux("desktop-state dependent under WSLg/local Linux runs")]
    [NotInParallelInfiniTests]
    [DefaultTimeout(30_000)]
    public async Task AtWindowStage_RestoreFromMinimized_RaisesEvent(CancellationToken ct = default) {
        if (IsHeadlessMacOsGitHubRunner) {
            Skip.Test("AppKit miniaturize/restore transitions are desktop-state dependent on hosted macOS runners.");
            return;
        }

        // Arrange
        int restoredEventCount = 0;
        int baseline = int.MaxValue;
        TaskCompletionSource<bool> eventRaised = PollUtility.CreateSignal();
        using var windowUtility = InfiniFrameTestWindow.Create(builder: builder => builder.RegisterRestoredHandler(_ => {
            // ReSharper disable once AccessToModifiedClosure
            int current = Interlocked.Increment(ref restoredEventCount);
            // ReSharper disable once AccessToModifiedClosure
            if (current > Volatile.Read(ref baseline)) {
                eventRaised.TrySetResult(true);
            }
        }), ct);
        await windowUtility.Window.WaitForReadyAsync(ct);

        windowUtility.Window.SetMinimized();
        bool minimized = await PollUtility.WaitForValueAsync(
            () => windowUtility.Window.Features.State.IsMinimized,
            true,
            TimeSpan.FromSeconds(5),
            ct);
        await Assert.That(minimized).IsTrue();
        baseline = Volatile.Read(ref restoredEventCount);

        // Act
        windowUtility.Window.SetMinimized(false);

        // Assert
        await PollUtility.WaitForSignalAsync(eventRaised, TimeSpan.FromSeconds(5), ct);
        await Assert.That(restoredEventCount).IsEqualTo(baseline + 1);
    }

    private static bool IsHeadlessMacOsGitHubRunner
        => OperatingSystem.IsMacOS()
            && string.Equals(
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS"),
                "true",
                StringComparison.Ordinal
            );
}

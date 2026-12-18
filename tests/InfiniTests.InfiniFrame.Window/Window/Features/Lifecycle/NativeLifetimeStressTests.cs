// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.NativeBridge;

namespace InfiniTests.InfiniFrame.Window.Features.Lifecycle;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[NotInParallelInfiniTests]
public class NativeLifetimeStressTests {
    // Keep the stress deterministic across Linux runners with very different CPU counts.
    private const int ConcurrentFeatureCallerCount = 4;

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    [DefaultTimeout(20_000)]
    public async Task RepeatedCloseAndRecreate_ReusesMacWebKitHost(CancellationToken ct) {
        if (SkipHostedMacOs()) return;

        // Arrange
        // macOS keeps the complete AppKit/WebKit host alive across logical sessions.  Besides
        // catching the original display-link crash, this asserts that Close/WaitForCloseAsync expose
        // a completed logical session before the next compatible lease is constructed.
        const int iterations = 12;

        // Act
        for (int i = 0; i < iterations; i++) {
            ct.ThrowIfCancellationRequested();

            using var windowUtility = InfiniFrameTestWindow.Create(ct);
            IInfiniFrameWindow window = windowUtility.Window;
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            window.Close();
            await window.WaitForCloseAsync(ct);
        }

        // Assert
        if (InfiniFrameNativeTesting.MacPooledHostCount() == 0)
            throw new InvalidOperationException("Repeated compatible macOS sessions did not leave a reusable host in the pool.");

    }

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    [DefaultTimeout(20_000)]
    public async Task CloseMinimizedWindow_DoesNotPoisonNextWindow(CancellationToken ct) {
        if (string.Equals(
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS"),
                "true",
                StringComparison.Ordinal
            )) {
            Skip.Test("The hosted macOS desktop does not reliably minimize visible windows.");
            return;
        }

        // Arrange
        using (var minimized = InfiniFrameTestWindow.Create(ct)) {
            minimized.Window.SetMinimized();
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (!minimized.Window.Features.State.IsMinimized && DateTime.UtcNow < deadline)
                await Task.Delay(25, ct);

            if (!minimized.Window.Features.State.IsMinimized) {
                Skip.Test("The hosted macOS desktop did not allow this window to be minimized.");
                return;
            }

            // Act
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            minimized.Window.Close();
            await minimized.Window.WaitForCloseAsync(ct);
        }

        using var reused = InfiniFrameTestWindow.Create(ct);

        // Assert
        await Assert.That(reused.Window.Features.State.IsMinimized).IsFalse();
    }

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    [DefaultTimeout(30_000)]
    public async Task CloseFullscreenWindow_ExitsTransitionBeforeReuse(CancellationToken ct) {
        if (IsHeadlessMacOsGitHubRunner) {
            Skip.Test("AppKit fullscreen transitions are desktop-state dependent on hosted macOS runners.");
            return;
        }

        // Arrange
        using (var fullscreen = InfiniFrameTestWindow.Create(ct)) {
            // ReSharper disable once RedundantArgumentDefaultValue
            fullscreen.Window.SetFullScreen(true);
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (!fullscreen.Window.Features.State.IsFullScreen && DateTime.UtcNow < deadline)
                await Task.Delay(25, ct);

            if (!fullscreen.Window.Features.State.IsFullScreen) {
                Skip.Test("The hosted macOS desktop did not allow this window to enter fullscreen.");
                return;
            }

            // Act
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            fullscreen.Window.Close();
            await fullscreen.Window.WaitForCloseAsync(ct);
        }

        using var reused = InfiniFrameTestWindow.Create(ct);

        // Assert
        DateTime reuseDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (reused.Window.Features.State.IsFullScreen && DateTime.UtcNow < reuseDeadline)
            await Task.Delay(25, ct);
        await Assert.That(reused.Window.Features.State.IsFullScreen).IsFalse();
    }

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    [DefaultTimeout(30_000)]
    public async Task CloseImmediatelyAfterFullscreenRequest_Completes(CancellationToken ct) {
        if (IsHeadlessMacOsGitHubRunner) {
            Skip.Test("AppKit fullscreen transitions are desktop-state dependent on hosted macOS runners.");
            return;
        }

        // AppKit applies fullscreen asynchronously. Close before the style-mask transition
        // completes to verify teardown defers NSWindow visibility changes until AppKit settles.
        for (int iteration = 0; iteration < 2; iteration++) {
            using var windowUtility = InfiniFrameTestWindow.Create(ct);
            windowUtility.Window.SetFullScreen();
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            windowUtility.Window.Close();
            await windowUtility.Window.WaitForCloseAsync(ct);
        }

        using var nextWindow = InfiniFrameTestWindow.Create(ct);
        await Assert.That(nextWindow.Window.Features.State.IsFullScreen).IsFalse();
    }

    private static bool IsHeadlessMacOsGitHubRunner
        => OperatingSystem.IsMacOS()
            && string.Equals(
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS"),
                "true",
                StringComparison.Ordinal
            );

    private static bool SkipHostedMacOs() {
        if (!IsHeadlessMacOsGitHubRunner) return false;

        Skip.Test("macOS host lifetime stress is not deterministic on hosted AppKit/WebKit runners.");
        return true;
    }

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    [DefaultTimeout(30_000)]
    public async Task Pool_RemainsBounded_WhenMoreCompatibleSessionsClose(CancellationToken ct) {
        if (SkipHostedMacOs()) return;

        // Arrange
        const int hostPoolLimit = 8;

        // Act
        for (int i = 0; i < hostPoolLimit + 4; ++i) {
            int i1 = i;
            using var windowUtility = InfiniFrameTestWindow.Create(builder: builder =>
                builder.Features.Decorations.SetChromeless(i1 % 2 == 0), ct);
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            windowUtility.Window.Close();
            await windowUtility.Window.WaitForCloseAsync(ct);
        }

        // Assert
        if (InfiniFrameNativeTesting.MacPooledHostCount() > hostPoolLimit)
            throw new InvalidOperationException("The macOS host pool exceeded its configured bound.");
    }

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    public async Task IncompatibleConstructionSettings_DoNotReuseHost(CancellationToken ct) {
        if (SkipHostedMacOs()) return;

        // Arrange
        IntPtr titled;
        using (var first = InfiniFrameTestWindow.Create(ct)) {
            titled = first.Window.WindowHandle;

            // Act
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            first.Window.Close();
            await first.Window.WaitForCloseAsync(ct);
        }

        // Act (continued)
        using var borderless = InfiniFrameTestWindow.Create(builder: builder =>
            builder.Features.Decorations.SetChromeless(true), ct);

        // Assert
        if (borderless.Window.WindowHandle == titled)
            throw new InvalidOperationException("A chromeless session reused an incompatible titled macOS host.");

    }

    [Test]
    [DefaultTimeout(20_000)]
    public async Task FeatureCallsRacingClose_DoNotReachFreedNativeInstance(CancellationToken ct) {
        if (OperatingSystem.IsMacOS() && SkipHostedMacOs()) return;

        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(ct);
        IInfiniFrameWindow window = windowUtility.Window;
        var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        int completedCalls = 0;

        Task[] callers = [
            .. Enumerable.Range(0, ConcurrentFeatureCallerCount)
                .Select(workerIndex => Task.Run(action: () => {
                    _ = workerIndex;
                    while (stop is { IsCancellationRequested: false }) {
                        try {
                            _ = window.Features.State.IsFocused;
                            Interlocked.Increment(ref completedCalls);
                        }
                        catch (ObjectDisposedException) {
                            return;
                        }
                    }
                }, stop.Token))
        ];

        // Act
        await Task.Delay(50, ct);
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        window.Close();
        await window.WaitForCloseAsync(ct);
        // ReSharper disable once MethodHasAsyncOverload
        stop.Cancel();

        try {
            await Task.WhenAll(callers);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) {}

        // Assert
        await Assert.That(completedCalls).IsGreaterThan(0);
        await Assert.That((int)window.Features.Lifecycle.State)
            .IsGreaterThanOrEqualTo((int)InfiniFrameWindowLifecycleState.TeardownPending);
        await Assert.That(() => window.Features.State.IsFocused).Throws<ObjectDisposedException>();
    }

    [Test]
    [DefaultTimeout(20_000)]
    public async Task ConcurrentCloseRequests_ProduceSingleDeterministicShutdown(CancellationToken ct) {
        if (OperatingSystem.IsMacOS() && SkipHostedMacOs()) return;

        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(ct);
        IInfiniFrameWindow window = windowUtility.Window;

        Task[] closeRequests = [
            .. Enumerable.Range(0, 16)
                // ReSharper disable once AccessToDisposedClosure
                .Select(_ => Task.Run(window.Close, ct))
        ];

        // Act
        await Task.WhenAll(closeRequests);
        await window.WaitForCloseAsync(ct);

        // Assert
        await Assert.That((int)window.Features.Lifecycle.State)
            .IsGreaterThanOrEqualTo((int)InfiniFrameWindowLifecycleState.TeardownPending);

        // Act
        ((IDisposable)window).Dispose();

        // Assert
        await Assert.That(window.Features.Lifecycle.State).IsEqualTo(InfiniFrameWindowLifecycleState.Disposed);
    }
}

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
    public Task RepeatedCloseAndRecreate_ReusesMacWebKitHost(CancellationToken ct) {
        // Arrange
        // macOS keeps the complete AppKit/WebKit host alive across logical sessions.  Besides
        // catching the original display-link crash, this asserts that Close/WaitForClose expose
        // a completed logical session before the next compatible lease is constructed.
        const int iterations = 12;

        // Act
        for (int i = 0; i < iterations; i++) {
            ct.ThrowIfCancellationRequested();

            using var windowUtility = InfiniFrameTestWindow.Create(ct);
            IInfiniFrameWindow window = windowUtility.Window;
            window.Close();
            window.WaitForClose();
        }

        // Assert
        if (InfiniFrameNativeTesting.MacPooledHostCount() == 0)
            throw new InvalidOperationException("Repeated compatible macOS sessions did not leave a reusable host in the pool.");

        return Task.CompletedTask;
    }

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    [DefaultTimeout(20_000)]
    public async Task CloseMinimizedWindow_DoesNotPoisonNextWindow(CancellationToken ct) {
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
            minimized.Window.Close();
            minimized.Window.WaitForClose();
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
            fullscreen.Window.Close();
            fullscreen.Window.WaitForClose();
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
    public Task Pool_RemainsBounded_WhenMoreCompatibleSessionsClose(CancellationToken ct) {
        // Arrange
        const int hostPoolLimit = 8;

        // Act
        for (int i = 0; i < hostPoolLimit + 4; ++i) {
            int i1 = i;
            using var windowUtility = InfiniFrameTestWindow.Create(builder: builder =>
                builder.Features.Decorations.SetChromeless(i1 % 2 == 0), ct);
            windowUtility.Window.Close();
            windowUtility.Window.WaitForClose();
        }

        // Assert
        return InfiniFrameNativeTesting.MacPooledHostCount() > hostPoolLimit
            ? throw new InvalidOperationException("The macOS host pool exceeded its configured bound.")
            : Task.CompletedTask;
    }

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    public Task IncompatibleConstructionSettings_DoNotReuseHost(CancellationToken ct) {
        // Arrange
        IntPtr titled;
        using (var first = InfiniFrameTestWindow.Create(ct)) {
            titled = first.Window.WindowHandle;

            // Act
            first.Window.Close();
            first.Window.WaitForClose();
        }

        // Act (continued)
        using var borderless = InfiniFrameTestWindow.Create(builder: builder =>
            builder.Features.Decorations.SetChromeless(true), ct);

        // Assert
        if (borderless.Window.WindowHandle == titled)
            throw new InvalidOperationException("A chromeless session reused an incompatible titled macOS host.");

        return Task.CompletedTask;
    }

    [Test]
    [DefaultTimeout(20_000)]
    public async Task FeatureCallsRacingClose_DoNotReachFreedNativeInstance(CancellationToken ct) {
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
        window.Close();
        window.WaitForClose();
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
        window.WaitForClose();

        // Assert
        await Assert.That((int)window.Features.Lifecycle.State)
            .IsGreaterThanOrEqualTo((int)InfiniFrameWindowLifecycleState.TeardownPending);

        // Act
        ((IDisposable)window).Dispose();

        // Assert
        await Assert.That(window.Features.Lifecycle.State).IsEqualTo(InfiniFrameWindowLifecycleState.Disposed);
    }
}

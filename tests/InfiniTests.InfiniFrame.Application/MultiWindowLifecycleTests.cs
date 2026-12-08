// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using InfiniFrame;
using InfiniFrame.Application;

namespace InfiniTests.InfiniFrame.Application;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[NotInParallelInfiniTests]
public sealed class MultiWindowLifecycleTests {
    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    public async Task FileUriWindow_LoadsAlongsidePlainWindow(CancellationToken ct = default) {
        // Arrange & Act
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() || Environment.Version.Major < 8) return;

        string filePath = Path.Join(Path.GetTempPath(), $"{Guid.NewGuid():N}.html");
        await File.WriteAllTextAsync(filePath, "<html><body>File window</body></html>", ct);

        try {
            await using InfiniFrameApplication application = InfiniFrameApplication.Initialize()
                .WithWindow("file", builder => builder.SetStartPageUrl(new Uri(filePath).AbsoluteUri))
                .WithWindow("plain", builder => builder.SetStartPageContent("<html><body>Plain</body></html>"));

            Task runTask = application.RunAsync(ct);
            try {
                // WebView2 can take longer to publish the initial file URL when a
                // second window is being created on a busy hosted runner.
                for (int attempt = 0; attempt < 200; attempt++) {
                    if (runTask.IsFaulted) await runTask;

                    Uri? fileUri = application.TryGetWindow("file")?.Features.PageNavigation.GetCurrentUri();
                    if (fileUri?.IsFile == true) break;

                    await Task.Delay(100, ct);
                }

                // Assert
                await Assert.That(application.Windows).Count().IsEqualTo(2);
                await Assert.That(application.GetWindow("file").Features.PageNavigation.GetCurrentUri()?.IsFile)
                    .IsTrue();
            }
            finally {
                application.Shutdown();
                await runTask.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
            }
        }
        finally {
            File.Delete(filePath);
        }
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    [SuppressMessage("ReSharper", "AccessToDisposedClosure")]
    public async Task ClosingOneWindow_DoesNotCloseItsSiblings(CancellationToken ct = default) {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() || Environment.Version.Major < 8) return;

        // Arrange
        await using InfiniFrameApplication application = InfiniFrameApplication.Initialize()
            .WithWindow("main", builder => builder.SetStartPageContent("<html><body>Main</body></html>"))
            .WithWindow("settings", builder => builder.SetStartPageContent("<html><body>Settings</body></html>"));

        // Act
        Task runTask = application.RunAsync(ct);
        try {
            for (int attempt = 0; attempt < 100 && application.Windows.Count < 2; attempt++) {
                if (runTask.IsFaulted) await runTask;
                await Task.Delay(100, ct);
            }

            // Assert
            await Assert.That(application.Windows).Count().IsEqualTo(2);
            await Assert.That(application.TryGetWindow("unknown")).IsNull();
            await Assert.That(() => application.GetWindow("unknown")).Throws<KeyNotFoundException>();

            // Act
            await application.GetWindow("main").CloseAsync();

            for (int attempt = 0; attempt < 100 && application.TryGetWindow("main") is not null; attempt++)
                await Task.Delay(50, ct);

            // Assert
            await Assert.That(application.TryGetWindow("main")).IsNull();
            await Assert.That(() => application.GetWindow("main")).Throws<KeyNotFoundException>();
            await Assert.That(application.TryGetWindow("settings")).IsNotNull();
        }
        finally {
            application.Shutdown();
            await runTask.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        }
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    public async Task WindowLifecycleEvents_AreRaisedOncePerWindow(CancellationToken ct = default) {
        // Arrange & Act
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() || Environment.Version.Major < 8) return;

        await using InfiniFrameApplication application = InfiniFrameApplication.Initialize()
            .WithWindow("main", builder => builder.SetStartPageContent("<html><body>Main</body></html>"))
            .WithWindow("secondary", builder => builder.SetStartPageContent("<html><body>Secondary</body></html>"));

        int[] lifecycleCounts = new int[2];
        application.WindowCreated += _ => Interlocked.Increment(ref lifecycleCounts[0]);
        application.WindowDestroyed += _ => Interlocked.Increment(ref lifecycleCounts[1]);

        Task runTask = application.RunAsync(ct);
        try {
            for (int attempt = 0; attempt < 100 && Volatile.Read(ref lifecycleCounts[0]) < 2; attempt++) {
                if (runTask.IsFaulted) await runTask;
                await Task.Delay(100, ct);
            }

            // Assert
            await Assert.That(lifecycleCounts[0]).IsEqualTo(2);
            application.CloseAll();

            for (int attempt = 0; attempt < 100 && Volatile.Read(ref lifecycleCounts[1]) < 2; attempt++)
                await Task.Delay(100, ct);

            await Assert.That(lifecycleCounts[1]).IsEqualTo(2);
        }
        finally {
            application.Shutdown();
            await runTask.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        }
    }

    [Test]
    [NotInParallelInfiniTests]
    [Timeout(60_000)]
    public async Task ShutdownAndDisposeWithMultipleWindows_CanBeRepeated(CancellationToken ct = default) {
        // Arrange & Act
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() || Environment.Version.Major < 8) return;

        for (int iteration = 0; iteration < 2; iteration++) {
            await using InfiniFrameApplication application = InfiniFrameApplication.Initialize()
                .WithWindow("main", builder => builder.SetStartPageContent("<html><body>Main</body></html>"))
                .WithWindow("secondary", builder => builder.SetStartPageContent("<html><body>Secondary</body></html>"));

            Task runTask = application.RunAsync(ct);
            try {
                for (int attempt = 0; attempt < 100 && application.Windows.Count < 2; attempt++) {
                    if (runTask.IsFaulted) await runTask;
                    await Task.Delay(100, ct);
                }

                // Assert
                await Assert.That(application.Windows).Count().IsEqualTo(2);
                application.Shutdown();
                application.Shutdown();
                await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct);
            }
            finally {
                application.Shutdown();
                try { await runTask.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None); }
                catch (OperationCanceledException) { }
            }
        }
    }
}

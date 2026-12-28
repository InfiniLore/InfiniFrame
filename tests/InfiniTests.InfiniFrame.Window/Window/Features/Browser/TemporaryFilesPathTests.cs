// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.NativeBridge.Parameters.Window;
using InfiniFrame.Window.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace InfiniTests.InfiniFrame.Window.Features.Browser;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class TemporaryFilesPathTests {

    [Test]
    public async Task AtBuilderStage_PreservesPlatformStorageDefaults(CancellationToken ct) {
        // Arrange
        var builder = InfiniFrameWindowBuilder.Create();

        // Act
        InfiniFrameNativeWindowParameters initParameters = builder.CollectNativeParameters();

        // Assert
        await Assert.That(builder.Features.Browser.TemporaryFilesPath).IsNotEmpty();
        if (OperatingSystem.IsLinux())
            await Assert.That(initParameters.TemporaryFilesPath).IsNull();
        else
            await Assert.That(initParameters.TemporaryFilesPath).IsEqualTo(builder.Features.Browser.TemporaryFilesPath);
    }

    [Test]
    public async Task AtBuilderStage_ExtensionAssignmentIsAppliedToNativeParameters(CancellationToken ct) {
        // Arrange
        var builder = InfiniFrameWindowBuilder.Create();
        const string inputPath = "C:/temp/infiniframe-test";
        string expectedPath = Path.GetFullPath(inputPath);

        // Act
        IInfiniFrameWindowBuilder returnedBuilder = builder.SetTemporaryFilesPath(inputPath);
        InfiniFrameNativeWindowParameters initParameters = builder.CollectNativeParameters();

        // Assert
        await Assert.That(builder.Features.Browser.TemporaryFilesPath).IsEqualTo(expectedPath);
        await Assert.That(returnedBuilder).IsSameReferenceAs(builder);
        await Assert.That(initParameters.TemporaryFilesPath).IsEqualTo(expectedPath);
    }

    [Test]
    [OnlyRunOnLinux]
    [NotInParallelInfiniTests]
    [DefaultTimeout(30_000)]
    public async Task Linux_SeparateProfilesIsolateAndPersistLocalStorage(CancellationToken ct) {
        // Keep the origin identical across all three WebViews.
        await using var server = WebApplication.CreateSlimBuilder().Build();
        server.Urls.Add("http://127.0.0.1:0");
        server.MapGet("/", () => Results.Content("""
            <!doctype html>
            <script>
            const previous = localStorage.getItem("profile");
            localStorage.setItem("profile", location.search.slice(1));
            window.infiniframe.host.postData({
                id: "previous-profile", command: "Post", version: 2, data: previous ?? "empty"
            });
            </script>
            """, "text/html"));
        await server.StartAsync(ct);

        DirectoryInfo root = Directory.CreateTempSubdirectory("infiniframe-profiles-");
        try {
            await Assert.That(await VisitAsync("A")).IsEqualTo("empty");
            await Assert.That(await VisitAsync("B")).IsEqualTo("empty");
            await Assert.That(await VisitAsync("A")).IsEqualTo("A");
            foreach (string profile in new[] { "A", "B" }) {
                await Assert.That(Directory.Exists(Path.Join(root.FullName, profile, "data"))).IsTrue();
                await Assert.That(Directory.Exists(Path.Join(root.FullName, profile, "cache"))).IsTrue();
            }
        }
        finally {
            root.Delete(recursive: true);
        }

        async Task<string?> VisitAsync(string profile) {
            var previous = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var window = InfiniFrameTestWindow.Create(builder => builder
                .SetTemporaryFilesPath(Path.Join(root.FullName, profile))
                .SetStartPageUrl($"{server.Urls.Single()}/?{profile}")
                .RegisterWebMessagePostHandler("previous-profile", (_, value) => previous.TrySetResult(value)), ct);
            return await previous.Task.WaitAsync(ct);
        }
    }
}

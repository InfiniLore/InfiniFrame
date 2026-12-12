// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace InfiniTests.InfiniFrame.BlazorWebView.StaticAssets;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class TempStaticWebAssetsFixture : IDisposable {
    public TempStaticWebAssetsFixture() {
        Directory.CreateDirectory(ContentRoot);
        Directory.CreateDirectory(FrameworkContentRoot);
    }

    public string BaseDirectory { get; } =
        Path.Join(
            Path.GetTempPath(),
            "InfiniTests.InfiniFrame",
            $"pid-{Environment.ProcessId}",
            Guid.NewGuid().ToString("N")
        );

    public string ContentRoot => Path.Join(BaseDirectory, "content-root");
    public string FrameworkContentRoot => Path.Join(BaseDirectory, "framework-content-root");

    public void Dispose() {
        // Do NOT block teardown on Windows IO
        _ = Task.Run(() => {
            if (Directory.Exists(BaseDirectory))
                Directory.Delete(BaseDirectory, true);
        });
    }

    public async Task WriteManifestAsync(
        object manifest,
        string? fileName = null,
        CancellationToken ct = default
    ) {
        string manifestPath = Path.Join(
            BaseDirectory,
            fileName ?? $"{Guid.NewGuid():N}.staticwebassets.runtime.json"
        );

        string json = JsonSerializer.Serialize(manifest);
        await File.WriteAllTextAsync(manifestPath, json, ct);
    }
}

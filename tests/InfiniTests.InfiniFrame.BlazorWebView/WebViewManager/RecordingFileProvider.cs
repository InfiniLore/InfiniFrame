// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace InfiniTests.InfiniFrame.BlazorWebView.WebViewManager;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class RecordingFileProvider(string expectedPath, byte[] content) : IFileProvider {
    public string? LastSubpath { get; private set; }

    public IFileInfo GetFileInfo(string subpath) {
        LastSubpath = subpath;
        return string.Equals(subpath, expectedPath, StringComparison.Ordinal)
            ? new MemoryFileInfo(expectedPath, content)
            : new NotFoundFileInfo(subpath);
    }

    public IDirectoryContents GetDirectoryContents(string subpath) => NotFoundDirectoryContents.Singleton;
    public IChangeToken Watch(string filter) => NullChangeToken.Singleton;
}

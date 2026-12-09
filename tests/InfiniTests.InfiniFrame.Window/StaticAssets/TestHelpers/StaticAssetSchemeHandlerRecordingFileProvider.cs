// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace InfiniTests.InfiniFrame.Window.StaticAssets.TestHelpers;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class StaticAssetSchemeHandlerRecordingFileProvider(string expectedPath, byte[] content)
    : IFileProvider {
    public string? LastSubpath { get; private set; }

    public IFileInfo GetFileInfo(string subpath) {
        LastSubpath = subpath;
        return string.Equals(subpath, expectedPath, StringComparison.Ordinal)
            ? new StaticAssetSchemeHandlerMemoryFileInfo(expectedPath, content)
            : new NotFoundFileInfo(subpath);
    }

    public IDirectoryContents GetDirectoryContents(string subpath) => NotFoundDirectoryContents.Singleton;
    public IChangeToken Watch(string filter) => NullChangeToken.Singleton;
}

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using Microsoft.Extensions.FileProviders;

namespace InfiniTests.InfiniFrame.Window.StaticAssets.TestHelpers;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class AdditionalDirectoryTestFileInfo(string name) : IFileInfo {
    public bool Exists => true;
    public long Length => 0;
    public string? PhysicalPath => null;
    public string Name => name;
    public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
    public bool IsDirectory => true;
    public Stream CreateReadStream() => new MemoryStream();
}

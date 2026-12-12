// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace InfiniFrame.StaticAssets;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class DisposableCompositeFileProvider(IList<IFileProvider> providers, PhysicalFileProvider physicalProvider) : IFileProvider, IDisposable {
    private readonly CompositeFileProvider _inner = new(providers);

    public void Dispose() {
        physicalProvider.Dispose();
        foreach (IDisposable disposable in providers
                     .Where(provider => !ReferenceEquals(provider, physicalProvider))
                     .OfType<IDisposable>())
            disposable.Dispose();
    }

    public IDirectoryContents GetDirectoryContents(string subpath)
        => _inner.GetDirectoryContents(subpath);

    public IFileInfo GetFileInfo(string subpath)
        => _inner.GetFileInfo(subpath);

    public IChangeToken Watch(string filter)
        => _inner.Watch(filter);
}

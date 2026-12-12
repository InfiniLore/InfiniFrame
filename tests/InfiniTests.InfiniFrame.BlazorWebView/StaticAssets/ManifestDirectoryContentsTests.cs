// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections;
using InfiniFrame.BlazorWebView.FileProviders;
using Microsoft.Extensions.FileProviders;

namespace InfiniTests.InfiniFrame.BlazorWebView.StaticAssets;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class ManifestDirectoryContentsTests {
    [Test]
    public async Task Exists_ShouldAlwaysReturnTrue(CancellationToken ct = default) {
        // Arrange
        // ReSharper disable once CollectionNeverUpdated.Local
        var entries = new List<IFileInfo>();

        // Act
        var contents = new ManifestDirectoryContents(entries);

        // Assert
        await Assert.That(contents.Exists).IsTrue();
    }

    [Test]
    public async Task GetEnumerator_WithEmptyEntries_ShouldReturnEmptyEnumerator(CancellationToken ct = default) {
        // Arrange
        // ReSharper disable once CollectionNeverUpdated.Local
        var entries = new List<IFileInfo>();

        // Act
        var contents = new ManifestDirectoryContents(entries);
        IEnumerator<IFileInfo> enumerator = contents.GetEnumerator();
        using IDisposable enumerator1 = enumerator;

        // Assert
        await Assert.That(enumerator.MoveNext()).IsFalse();
    }

    [Test]
    public async Task GetEnumerator_WithEntries_ShouldEnumerateAll(CancellationToken ct = default) {
        // Arrange
        var file1 = new ManifestDirectoryFileInfo("file1");
        var file2 = new ManifestDirectoryFileInfo("file2");
        var entries = new List<IFileInfo> { file1, file2 };

        // Act
        var contents = new ManifestDirectoryContents(entries);
        List<IFileInfo> result = [.. contents];

        // Assert
        await Assert.That(result.Count).IsEqualTo(2);
        await Assert.That(result[0].Name).IsEqualTo("file1");
        await Assert.That(result[1].Name).IsEqualTo("file2");
    }

    [Test]
    public async Task NonGenericGetEnumerator_ShouldReturnSameResults(CancellationToken ct = default) {
        // Arrange
        var file1 = new ManifestDirectoryFileInfo("file1");
        var entries = new List<IFileInfo> { file1 };
        var contents = new ManifestDirectoryContents(entries);

        // Act
        IEnumerator enumerator = ((IEnumerable)contents).GetEnumerator();
        using var enumerator1 = enumerator as IDisposable;
        bool moved = enumerator.MoveNext();
        object? current = enumerator.Current;

        // Assert
        await Assert.That(moved).IsTrue();
        await Assert.That(current).IsNotNull();
    }
}

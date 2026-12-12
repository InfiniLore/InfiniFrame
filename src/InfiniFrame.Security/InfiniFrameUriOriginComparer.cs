// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.Security;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class InfiniFrameUriOriginComparer : IEqualityComparer<Uri> {
    internal static InfiniFrameUriOriginComparer Instance { get; } = new();

    public bool Equals(Uri? x, Uri? y) {
        if (ReferenceEquals(x, y)) return true;
        if (x is null || y is null) return false;

        return string.Equals(x.Scheme, y.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Host, y.Host, StringComparison.OrdinalIgnoreCase)
            && x.Port == y.Port;
    }

    public int GetHashCode(Uri obj) =>
        HashCode.Combine(
            obj.Scheme.ToUpperInvariant(),
            obj.Host.ToUpperInvariant(),
            obj.Port
        );
}

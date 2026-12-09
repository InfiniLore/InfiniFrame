// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections.Immutable;

namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Thread-safe keyed storage for configuration values owned by an events store.</summary>
public sealed record KeyedValueStore<TKey, TValue>
    where TKey : notnull {
    private ImmutableDictionary<TKey, TValue> _values = ImmutableDictionary<TKey, TValue>.Empty;

    /// <summary>Gets an immutable snapshot of the stored values.</summary>
    public ImmutableDictionary<TKey, TValue> Snapshot => _values;

    /// <summary>Adds or replaces the value associated with a key.</summary>
    public void Add(TKey key, TValue value) {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        ImmutableInterlocked.AddOrUpdate(ref _values, key, value, updateValueFactory: (_, _) => value);
    }

    /// <summary>Determines whether the key exists.</summary>
    public bool ContainsKey(TKey key) => _values.ContainsKey(key);
}

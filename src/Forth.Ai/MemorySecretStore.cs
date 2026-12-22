using System.Collections.Concurrent;

namespace Forth.Ai;

/// <summary>Keeps keys in memory until the process exits. Used by tests and as a fallback.</summary>
public sealed class MemorySecretStore : ISecretStore
{
    private readonly ConcurrentDictionary<string, string> _keys = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public bool PersistsAfterClose => false;

    /// <inheritdoc />
    public string? Get(string name) => _keys.TryGetValue(name, out var value) ? value : null;

    /// <inheritdoc />
    public void Set(string name, string secret) => _keys[name] = secret;

    /// <inheritdoc />
    public void Delete(string name) => _keys.TryRemove(name, out _);
}

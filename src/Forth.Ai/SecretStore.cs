namespace Forth.Ai;

/// <summary>Picks Credential Manager, secret-tool, or an in-memory store. Never a plain file.</summary>
public static class SecretStore
{
    /// <summary>Creates the best store this machine can use.</summary>
    public static ISecretStore Create()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var windows = new WindowsSecretStore();
                // Probe: a missing entry is fine; a missing DLL is not.
                if (CanRoundTrip(windows)) return new FallbackSecretStore(windows);
            }
            if (OperatingSystem.IsLinux() && LinuxSecretStore.IsAvailable())
            {
                var linux = new LinuxSecretStore();
                if (CanRoundTrip(linux)) return new FallbackSecretStore(linux);
            }
        }
        catch (Exception)
        {
            // Fall through to memory. Never write a key to a file.
        }
        return new MemorySecretStore();
    }

    /// <summary>True when a key written to <paramref name="store"/> can be read back.</summary>
    private static bool CanRoundTrip(ISecretStore store)
    {
        string name = SecretNames.Prefix + "probe";
        const string value = "probe";
        try
        {
            store.Set(name, value);
            bool ok = store.Get(name) == value;
            store.Delete(name);
            return ok;
        }
        catch (Exception)
        {
            try { store.Delete(name); } catch (Exception) { }
            return false;
        }
    }
}

/// <summary>Uses a persistent store and, if a call fails, keeps keys in memory instead.</summary>
public sealed class FallbackSecretStore : ISecretStore
{
    private readonly ISecretStore _inner;
    private readonly MemorySecretStore _memory = new();
    private bool _failed;

    /// <summary>Wraps a persistent store.</summary>
    public FallbackSecretStore(ISecretStore inner) => _inner = inner;

    /// <inheritdoc />
    public bool PersistsAfterClose => !_failed && _inner.PersistsAfterClose;

    /// <inheritdoc />
    public string? Get(string name)
    {
        if (_failed) return _memory.Get(name);
        try { return _inner.Get(name) ?? _memory.Get(name); }
        catch (Exception) { _failed = true; return _memory.Get(name); }
    }

    /// <inheritdoc />
    public void Set(string name, string secret)
    {
        if (!_failed)
        {
            try { _inner.Set(name, secret); return; }
            catch (Exception) { _failed = true; }
        }
        _memory.Set(name, secret);
    }

    /// <inheritdoc />
    public void Delete(string name)
    {
        _memory.Delete(name);
        if (_failed) return;
        try { _inner.Delete(name); }
        catch (Exception) { _failed = true; }
    }
}

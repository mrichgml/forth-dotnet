namespace Forth.Ai;

/// <summary>Stores API keys. Implementations must never write a key to a plain file.</summary>
public interface ISecretStore
{
    /// <summary>True when a stored key is still there after the IDE closes.</summary>
    bool PersistsAfterClose { get; }

    /// <summary>The key for <paramref name="name"/>, or null if none is stored.</summary>
    string? Get(string name);

    /// <summary>Saves <paramref name="secret"/> under <paramref name="name"/>.</summary>
    void Set(string name, string secret);

    /// <summary>Removes the key for <paramref name="name"/>, if any.</summary>
    void Delete(string name);
}

/// <summary>Builds the names used for AI keys: <c>Forth for .NET/ai/...</c>.</summary>
public static class SecretNames
{
    /// <summary>The prefix every AI key name starts with.</summary>
    public const string Prefix = "Forth for .NET/ai/";

    /// <summary>The store name for a provider's API key.</summary>
    public static string ForProvider(string providerId) => Prefix + providerId;
}

using Forth.Ai;
using Microsoft.Extensions.AI;

namespace Forth.Ide;

/// <summary>
/// Key store and chat-client factory. Tests replace these so they never touch the
/// real key store or the network.
/// </summary>
internal static class IdeServices
{
    private static ISecretStore? _secrets;

    /// <summary>Where API keys are kept.</summary>
    public static ISecretStore Secrets
    {
        get => _secrets ??= SecretStore.Create();
        set => _secrets = value;
    }

    /// <summary>When set, every chat request uses this instead of a real provider.</summary>
    public static Func<AiProvider, string?, IChatClient>? CreateChatClient { get; set; }

    /// <summary>Builds a client for <paramref name="provider"/>. Does not send a request.</summary>
    public static IChatClient CreateClient(AiProvider provider, string? apiKey) =>
        CreateChatClient?.Invoke(provider, apiKey) ?? ChatClientFactory.Create(provider, apiKey);

    /// <summary>When set, tests supply a fake ACP agent instead of starting a process.</summary>
    public static Func<SavedAiProvider, string, IReadOnlyDictionary<string, string>?, IAcpHost, Task<AcpClient>>? ConnectAgent { get; set; }
}

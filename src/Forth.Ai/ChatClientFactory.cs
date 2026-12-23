using System.ClientModel;
using Anthropic;
using Microsoft.Extensions.AI;
using OpenAI;

namespace Forth.Ai;

/// <summary>Builds an <see cref="IChatClient"/> for a provider. Claude uses an API key only.</summary>
public static class ChatClientFactory
{
    /// <summary>Anthropic's public API, used when a Claude provider has no URL.</summary>
    public const string DefaultClaudeUrl = "https://api.anthropic.com";

    /// <summary>
    /// Creates a chat client. Sets the Claude base URL explicitly so
    /// <c>ANTHROPIC_BASE_URL</c> cannot redirect the user's key.
    /// </summary>
    public static IChatClient Create(AiProvider provider, string? apiKey)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (string.IsNullOrWhiteSpace(provider.Model))
            throw new ArgumentException("Enter a model name.");

        return provider.Kind switch
        {
            AiProviderKind.Claude => CreateClaude(provider, apiKey),
            AiProviderKind.OpenAiCompatible => CreateOpenAiCompatible(provider, apiKey),
            _ => throw new ArgumentException("This provider kind is not supported yet."),
        };
    }

    private static IChatClient CreateClaude(AiProvider provider, string? apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("Claude needs an API key.");
        string url = string.IsNullOrWhiteSpace(provider.BaseUrl) ? DefaultClaudeUrl : provider.BaseUrl;
        ProviderUrl.Parse(url);
        // ApiKey and BaseUrl are set here so the SDK does not pick up a Claude.ai login,
        // Claude Code credentials, or ANTHROPIC_BASE_URL.
        var client = new AnthropicClient { ApiKey = apiKey, AuthToken = null, BaseUrl = url };
        return client.AsIChatClient(provider.Model);
    }

    private static IChatClient CreateOpenAiCompatible(AiProvider provider, string? apiKey)
    {
        var endpoint = ProviderUrl.Parse(provider.BaseUrl);
        // Ollama ignores the key, but the OpenAI client rejects an empty one.
        string key = provider.IsOllama
            ? "ollama"
            : string.IsNullOrWhiteSpace(apiKey)
                ? throw new ArgumentException("This provider needs an API key.")
                : apiKey;
        var client = new OpenAIClient(new ApiKeyCredential(key), new OpenAIClientOptions { Endpoint = endpoint });
        return client.GetChatClient(provider.Model).AsIChatClient();
    }
}

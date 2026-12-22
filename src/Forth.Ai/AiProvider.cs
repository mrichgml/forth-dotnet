namespace Forth.Ai;

/// <summary>How a provider is reached. More kinds can be added later.</summary>
public enum AiProviderKind
{
    /// <summary>Anthropic's Claude API, using an API key only.</summary>
    Claude,
    /// <summary>Any server that speaks the OpenAI chat API, including OpenAI and Ollama.</summary>
    OpenAiCompatible,
    /// <summary>A coding agent started as a child process and spoken to over ACP.</summary>
    Agent,
}

/// <summary>One model endpoint the IDE can talk to.</summary>
/// <param name="Id">A stable id, such as <c>claude</c> or <c>ollama</c>.</param>
/// <param name="Name">The name shown to the user.</param>
/// <param name="Kind">Which client to create.</param>
/// <param name="BaseUrl">The API root. Empty for Claude means Anthropic's default.</param>
/// <param name="Model">The model name. Empty until the user fills it in.</param>
public sealed record AiProvider(string Id, string Name, AiProviderKind Kind, string BaseUrl, string Model)
{
    /// <summary>Claude, with the current Opus model. The user can still edit the name.</summary>
    public static AiProvider Claude { get; } = new("claude", "Claude", AiProviderKind.Claude, "https://api.anthropic.com", "claude-opus-5-6");

    /// <summary>OpenAI. The model is left empty so the user chooses one.</summary>
    public static AiProvider OpenAi { get; } = new("openai", "OpenAI", AiProviderKind.OpenAiCompatible, "https://api.openai.com/v1", "");

    /// <summary>A local Ollama server. No API key is needed.</summary>
    public static AiProvider Ollama { get; } = new("ollama", "Ollama", AiProviderKind.OpenAiCompatible, "http://localhost:11434/v1", "");

    /// <summary>Any other OpenAI-compatible server. URL and model are left empty.</summary>
    public static AiProvider Custom { get; } = new("custom", "Custom", AiProviderKind.OpenAiCompatible, "", "");

    /// <summary>The built-in presets, in the order the IDE should offer them.</summary>
    public static IReadOnlyList<AiProvider> Presets { get; } = [Claude, OpenAi, Ollama, Custom];

    /// <summary>True when this provider is the local Ollama preset, which needs no key.</summary>
    public bool IsOllama => Id.Equals("ollama", StringComparison.OrdinalIgnoreCase)
        || (Kind == AiProviderKind.OpenAiCompatible && ProviderUrl.IsLoopback(BaseUrl) && BaseUrl.Contains(":11434", StringComparison.Ordinal));
}

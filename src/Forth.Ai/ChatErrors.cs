using System.ClientModel;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Anthropic.Exceptions;

namespace Forth.Ai;

/// <summary>Turns provider failures into short messages that never include a key.</summary>
public static class ChatErrors
{
    /// <summary>A cancellation that the user asked for.</summary>
    public const string Cancelled = "The reply was cancelled.";

    /// <summary>The model stopped because it hit the output limit.</summary>
    public const string LengthLimit = "The reply stopped because it reached the length limit.";

    /// <summary>The model refused to answer.</summary>
    public const string Refusal = "The model refused to answer.";

    /// <summary>The provider rejected tool declarations.</summary>
    public const string ToolsUnsupported = "This model does not support tools.";

    /// <summary>True when <paramref name="error"/> says the provider cannot use tools.</summary>
    public static bool IsToolsUnsupported(Exception error)
    {
        for (Exception? e = error; e != null; e = e.InnerException)
        {
            string text = e.Message ?? "";
            bool mentionsTools = LooksLike(text, "tool", "function");
            bool unsupported = LooksLike(text, "not support", "unsupported", "unknown", "invalid", "not allowed", "does not");
            if (mentionsTools && unsupported) return true;
        }
        return false;
    }

    /// <summary>Maps <paramref name="error"/> to a helpful message and strips <paramref name="secrets"/>.</summary>
    public static string Describe(Exception error, AiProvider? provider = null, params string?[] secrets)
    {
        if (error is OperationCanceledException) return Cancelled;

        for (Exception? e = error; e != null; e = e.InnerException)
        {
            if (e is AnthropicUnauthorizedException) return Redact("The API key was rejected. Check the key and try again.", secrets);
            if (e is AnthropicPaymentRequiredException) return Redact("The account has no credit left for this request.", secrets);
            if (e is AnthropicRateLimitException) return Redact("The provider is rate-limiting requests. Wait a moment and try again.", secrets);
            if (e is AnthropicNotFoundException) return Redact("The model name was not recognised. Check the model and try again.", secrets);
            if (e is Anthropic.Exceptions.AnthropicIOException) return NetworkMessage(provider, secrets);

            if (e is ClientResultException cre)
                return Redact(FromStatus(cre.Status, cre.Message, provider), secrets);

            if (e is HttpRequestException http)
            {
                if (http.StatusCode is { } status)
                    return Redact(FromStatus((int)status, http.Message, provider), secrets);
                return NetworkMessage(provider, secrets);
            }

            if (e is SocketException) return NetworkMessage(provider, secrets);
        }

        string text = error.Message ?? "";
        if (LooksLike(text, "401", "unauthorized", "invalid.?api.?key", "incorrect api key", "authentication"))
            return Redact("The API key was rejected. Check the key and try again.", secrets);
        if (LooksLike(text, "402", "insufficient.?quota", "credit", "billing", "payment"))
            return Redact("The account has no credit left for this request.", secrets);
        if (LooksLike(text, "429", "rate.?limit", "too many requests"))
            return Redact("The provider is rate-limiting requests. Wait a moment and try again.", secrets);
        if (LooksLike(text, "404", "model.?not.?found", "unknown model", "does not exist"))
            return Redact("The model name was not recognised. Check the model and try again.", secrets);
        if (LooksLike(text, "connection refused", "actively refused", "no connection", "name or service not known", "nodename nor servname"))
            return NetworkMessage(provider, secrets);

        return Redact("The request failed. Check the provider settings and try again.", secrets);
    }

    /// <summary>Removes keys and key-shaped tokens from <paramref name="text"/>.</summary>
    public static string Redact(string text, params string?[] secrets)
    {
        foreach (var secret in secrets)
        {
            if (string.IsNullOrEmpty(secret) || secret.Length < 4) continue;
            text = text.Replace(secret, "[redacted]", StringComparison.Ordinal);
        }
        text = Regex.Replace(text, @"sk-[A-Za-z0-9_\-]{8,}", "[redacted]");
        text = Regex.Replace(text, @"Bearer\s+\S+", "Bearer [redacted]", RegexOptions.IgnoreCase);
        return text;
    }

    private static string FromStatus(int status, string? message, AiProvider? provider) => status switch
    {
        401 or 403 => "The API key was rejected. Check the key and try again.",
        402 => "The account has no credit left for this request.",
        429 => "The provider is rate-limiting requests. Wait a moment and try again.",
        404 => "The model name was not recognised. Check the model and try again.",
        _ when LooksLike(message ?? "", "model") && status is 400 or 404 =>
            "The model name was not recognised. Check the model and try again.",
        _ when status >= 500 => "The provider had a temporary problem. Try again in a moment.",
        _ => "The request failed. Check the provider settings and try again.",
    };

    private static string NetworkMessage(AiProvider? provider, string?[] secrets)
    {
        if (provider?.IsOllama == true)
            return Redact("Ollama is not running. Start Ollama and try again.", secrets);
        return Redact("Could not reach the provider. Check the network and the URL.", secrets);
    }

    private static bool LooksLike(string text, params string[] patterns) =>
        patterns.Any(p => Regex.IsMatch(text, p, RegexOptions.IgnoreCase));
}

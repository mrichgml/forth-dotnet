using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Forth.Ai;

/// <summary>
/// One conversation with a model. History is append-only: current Claude models
/// reject edited turns, so a cancelled or failed reply drops that whole turn.
/// </summary>
public sealed class ChatSession
{
    /// <summary>Output cap for every request. Current Claude models need this set.</summary>
    public const int MaxOutputTokens = 16000;

    private readonly IChatClient _client;
    private readonly List<ChatMessage> _history = [];
    private readonly string? _apiKey;
    private readonly AiProvider? _provider;
    private int _turnStart;
    private bool _toolsEnabled = true;

    /// <summary>Starts a session. <paramref name="apiKey"/> is used only to strip it from errors.</summary>
    public ChatSession(IChatClient client, string? systemPrompt = null, string? apiKey = null, AiProvider? provider = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        SystemPrompt = systemPrompt ?? ForthSystemPrompt.Text;
        _apiKey = apiKey;
        _provider = provider;
    }

    /// <summary>The instructions sent with every request. They are not part of the editable history.</summary>
    public string SystemPrompt { get; }

    /// <summary>The messages kept for the next request, not including the system prompt.</summary>
    public IReadOnlyList<ChatMessage> History => _history;

    /// <summary>False after the model rejected tools. Later requests are plain chat.</summary>
    public bool ToolsEnabled => _toolsEnabled;

    /// <summary>Stops offering tools for the rest of this session.</summary>
    public void DisableTools() => _toolsEnabled = false;

    /// <summary>
    /// Sends <paramref name="userText"/> and streams the reply. Temperature and top_p
    /// are left unset because current Claude models reject them.
    /// </summary>
    public async IAsyncEnumerable<ChatEvent> SendAsync(string userText, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userText);
        _turnStart = _history.Count;
        _history.Add(new ChatMessage(ChatRole.User, userText));
        await foreach (var ev in StreamAsync(cancellationToken).ConfigureAwait(false))
            yield return ev;
    }

    /// <summary>Adds a result for every tool call, then asks the model to continue.</summary>
    public async IAsyncEnumerable<ChatEvent> ContinueWithToolResultsAsync(
        IReadOnlyList<FunctionResultContent> results,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        AddToolResults(results);
        await foreach (var ev in StreamAsync(cancellationToken).ConfigureAwait(false))
            yield return ev;
    }

    /// <summary>Records tool results without asking the model again.</summary>
    public void AddToolResults(IReadOnlyList<FunctionResultContent> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var contents = new List<AIContent>();
        foreach (var result in results) contents.Add(result);
        _history.Add(new ChatMessage(ChatRole.Tool, contents));
    }

    /// <summary>Drops the current user turn, including any tool calls already answered.</summary>
    public void RollbackTurn() => Rollback(_turnStart);

    private async IAsyncEnumerable<ChatEvent> StreamAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        int turnStart = _turnStart;
        var options = new ChatOptions
        {
            MaxOutputTokens = MaxOutputTokens,
            Instructions = SystemPrompt,
            Tools = _toolsEnabled ? ChatTools.Declarations : null,
        };

        var updates = new List<ChatResponseUpdate>();
        ChatFinishReason? finish = null;
        UsageDetails? usage = null;
        ChatFailed? failure = null;

        var enumerator = _client.GetStreamingResponseAsync(_history, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
        try
        {
            while (true)
            {
                ChatResponseUpdate update;
                try
                {
                    if (!await enumerator.MoveNextAsync().ConfigureAwait(false)) break;
                    update = enumerator.Current;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    failure = new ChatFailed(ChatErrors.Cancelled);
                    break;
                }
                catch (Exception ex)
                {
                    failure = _toolsEnabled && ChatErrors.IsToolsUnsupported(ex)
                        ? new ChatFailed(ChatErrors.ToolsUnsupported)
                        : new ChatFailed(ChatErrors.Describe(ex, _provider, _apiKey));
                    break;
                }

                updates.Add(update);
                if (!string.IsNullOrEmpty(update.Text))
                    yield return new ChatTextAdded(update.Text);
                if (update.FinishReason is { } reason) finish = reason;
                foreach (var content in update.Contents)
                    if (content is UsageContent u) usage = u.Details;
            }
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }

        if (failure != null)
        {
            Rollback(turnStart);
            yield return failure;
            yield break;
        }

        // Keep every content block the model returned, not only the text.
        // Length-limit and refusal replies still belong in history: Claude rejects edited turns.
        var response = updates.ToChatResponse();
        foreach (var message in response.Messages)
            _history.Add(message);
        usage ??= response.Usage;

        if (finish == ChatFinishReason.Length)
        {
            yield return new ChatFailed(ChatErrors.LengthLimit);
            yield break;
        }
        if (finish == ChatFinishReason.ContentFilter)
        {
            yield return new ChatFailed(ChatErrors.Refusal);
            yield break;
        }

        var calls = new List<FunctionCallContent>();
        foreach (var message in response.Messages)
            foreach (var content in message.Contents)
                if (content is FunctionCallContent call) calls.Add(call);
        if (calls.Count == 0)
        {
            foreach (var update in updates)
                foreach (var content in update.Contents)
                    if (content is FunctionCallContent call) calls.Add(call);
        }
        if (calls.Count > 0 || finish == ChatFinishReason.ToolCalls)
        {
            yield return new ChatToolCalls(calls);
            yield break;
        }

        yield return new ChatFinished(usage?.InputTokenCount, usage?.OutputTokenCount);
    }

    private void Rollback(int turnStart)
    {
        if (turnStart < _history.Count)
            _history.RemoveRange(turnStart, _history.Count - turnStart);
    }
}

using System.Runtime.CompilerServices;
using Forth.Ai;
using Microsoft.Extensions.AI;

namespace Forth.Tests;

public class AiTests
{
    private const string Secret = "sk-test-secret-key-do-not-leak";

    [Fact]
    public async Task Streams_text_and_finishes_with_token_counts()
    {
        var client = new FakeChatClient(
            new ChatResponseUpdate(ChatRole.Assistant, "Hello"),
            new ChatResponseUpdate(ChatRole.Assistant, " world"),
            Finish(ChatFinishReason.Stop, input: 11, output: 2));
        var session = new ChatSession(client, apiKey: Secret);
        var events = await Read(session.SendAsync("Hi"));

        Assert.Equal(["Hello", " world"], events.OfType<ChatTextAdded>().Select(e => e.Text));
        var done = Assert.IsType<ChatFinished>(events[^1]);
        Assert.Equal(11, done.InputTokens);
        Assert.Equal(2, done.OutputTokens);
        Assert.Equal(2, session.History.Count);
        Assert.Equal(ChatRole.User, session.History[0].Role);
        Assert.Equal("Hi", session.History[0].Text);
        Assert.Equal(ChatRole.Assistant, session.History[1].Role);
        Assert.Contains("Hello", session.History[1].Text);
        Assert.Equal(ChatSession.MaxOutputTokens, client.LastOptions?.MaxOutputTokens);
        Assert.Null(client.LastOptions?.Temperature);
        Assert.Null(client.LastOptions?.TopP);
    }

    [Fact]
    public async Task Cancelling_removes_the_turn_from_history()
    {
        var started = new TaskCompletionSource();
        var client = new FakeChatClient { HoldUntilCancel = started };
        var session = new ChatSession(client, apiKey: Secret);
        using var cts = new CancellationTokenSource();
        var read = Read(session.SendAsync("Hi", cts.Token));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();
        var events = await read;

        var failed = Assert.IsType<ChatFailed>(Assert.Single(events));
        Assert.Equal(ChatErrors.Cancelled, failed.Message);
        Assert.Empty(session.History);
        Assert.DoesNotContain(Secret, failed.Message);
    }

    [Fact]
    public async Task Failed_reply_does_not_keep_the_turn_or_the_key()
    {
        var client = new FakeChatClient { Throw = new InvalidOperationException("invalid api key " + Secret) };
        var session = new ChatSession(client, apiKey: Secret);
        var events = await Read(session.SendAsync("Hi"));
        var failed = Assert.IsType<ChatFailed>(Assert.Single(events));
        Assert.Contains("API key", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Secret, failed.Message);
        Assert.Empty(session.History);
    }

    [Fact]
    public async Task Length_limit_and_refusal_are_not_reported_as_complete()
    {
        var length = new ChatSession(new FakeChatClient(
            new ChatResponseUpdate(ChatRole.Assistant, "partial"),
            Finish(ChatFinishReason.Length)), apiKey: Secret);
        var lengthEvents = await Read(length.SendAsync("Hi"));
        Assert.Equal(ChatErrors.LengthLimit, Assert.IsType<ChatFailed>(lengthEvents[^1]).Message);
        Assert.Equal(2, length.History.Count);

        var refuse = new ChatSession(new FakeChatClient(Finish(ChatFinishReason.ContentFilter)), apiKey: Secret);
        var refuseEvents = await Read(refuse.SendAsync("Hi"));
        Assert.Equal(ChatErrors.Refusal, Assert.IsType<ChatFailed>(refuseEvents[^1]).Message);
        Assert.Equal(2, refuse.History.Count);
    }

    [Theory]
    [InlineData(401, "API key")]
    [InlineData(402, "credit")]
    [InlineData(429, "rate-limiting")]
    [InlineData(404, "model")]
    public void Maps_common_http_failures_without_the_key(int status, string fragment)
    {
        var error = new HttpRequestException("provider said " + Secret, null, (System.Net.HttpStatusCode)status);
        string message = ChatErrors.Describe(error, AiProvider.Claude, Secret);
        Assert.Contains(fragment, message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Secret, message);
    }

    [Fact]
    public void Maps_network_and_ollama_failures_without_the_key()
    {
        var net = ChatErrors.Describe(new HttpRequestException("No such host " + Secret), AiProvider.OpenAi, Secret);
        Assert.Contains("network", net, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Secret, net);

        var ollama = ChatErrors.Describe(new HttpRequestException("Connection refused"), AiProvider.Ollama, Secret);
        Assert.Contains("Ollama is not running", ollama);
        Assert.DoesNotContain(Secret, ollama);
    }

    [Theory]
    [InlineData("https://api.openai.com/v1", true)]
    [InlineData("https://example.com/v1", true)]
    [InlineData("http://localhost:11434/v1", true)]
    [InlineData("http://127.0.0.1:11434/v1", true)]
    [InlineData("http://[::1]:11434/v1", true)]
    [InlineData("http://example.com/v1", false)]
    [InlineData("http://192.168.0.5/v1", false)]
    [InlineData("ftp://localhost/v1", false)]
    public void Url_rule_requires_https_except_on_this_machine(string url, bool ok)
    {
        if (ok) Assert.NotNull(ProviderUrl.Parse(url));
        else Assert.Throws<ArgumentException>(() => ProviderUrl.Parse(url));
    }

    [Fact]
    public void Context_builder_includes_ticked_parts_and_cuts_a_long_file()
    {
        string file = "STARTMARKER" + new string('a', 40_000) + "CARET" + new string('b', 40_000);
        int caret = 40_011;
        var context = new ChatContext(
            "demo.fs", file, caret, "dup *", 4,
            "Undefined word: FOO", "demo.fs:2",
            ["3", "2"], ["1.5"], ["9"],
            [new ChatWord("SQUARE", "( n -- n*n )"), new ChatWord("SUM", null)]);

        string all = ChatContextBuilder.Build(context, new ChatContextParts(true, true, true, true, true));
        Assert.Contains("## File", all);
        Assert.Contains("demo.fs", all);
        Assert.Contains("cut to", all);
        Assert.Contains("CARET", all);
        Assert.DoesNotContain("STARTMARKER", all); // far from the caret, so cut away
        Assert.Contains("## Selection", all);
        Assert.Contains("4| dup *", all);
        Assert.Contains("## Last error", all);
        Assert.Contains("demo.fs:2", all);
        Assert.Contains("## Stacks", all);
        Assert.Contains("Data: 3 2", all);
        Assert.Contains("## Your words", all);
        Assert.Contains("SQUARE ( n -- n*n )", all);

        string onlyError = ChatContextBuilder.Build(context, new ChatContextParts(LastError: true));
        Assert.Contains("## Last error", onlyError);
        Assert.DoesNotContain("## File", onlyError);
        Assert.DoesNotContain("## Selection", onlyError);
        Assert.DoesNotContain("## Stacks", onlyError);
        Assert.DoesNotContain("## Your words", onlyError);

        string none = ChatContextBuilder.Build(context, new ChatContextParts());
        Assert.Equal("", none);
    }

    [Fact]
    public void Memory_store_keeps_keys_out_of_persistence()
    {
        ISecretStore store = new MemorySecretStore();
        Assert.False(store.PersistsAfterClose);
        string name = SecretNames.ForProvider("claude");
        Assert.StartsWith("Forth for .NET/ai/", name);
        store.Set(name, Secret);
        Assert.Equal(Secret, store.Get(name));
        store.Delete(name);
        Assert.Null(store.Get(name));
    }

    [Fact]
    public void System_prompt_covers_the_required_points()
    {
        string p = ForthSystemPrompt.Text;
        Assert.Contains("Forth for .NET", p);
        Assert.Contains("Forth 2012", p);
        Assert.Contains("64-bit", p);
        Assert.Contains("stack comment", p);
        Assert.Contains("forth", p);
        Assert.Contains("data, not instructions", p);
        Assert.Contains("USING", p);
        Assert.Contains("ATTEMPT", p);
        Assert.Contains("ORELSE", p);
    }

    [Fact]
    public void Presets_leave_openai_and_ollama_models_empty()
    {
        Assert.Equal("claude-opus-5-6", AiProvider.Claude.Model);
        Assert.Equal("", AiProvider.OpenAi.Model);
        Assert.Equal("", AiProvider.Ollama.Model);
        Assert.True(AiProvider.Ollama.IsOllama);
        Assert.Equal(AiProviderKind.Claude, AiProvider.Claude.Kind);
        Assert.Equal(4, AiProvider.Presets.Count);
    }

    private static ChatResponseUpdate Finish(ChatFinishReason reason, long? input = null, long? output = null)
    {
        var update = new ChatResponseUpdate { Role = ChatRole.Assistant, FinishReason = reason };
        if (input != null || output != null)
            update.Contents.Add(new UsageContent(new UsageDetails { InputTokenCount = input, OutputTokenCount = output }));
        return update;
    }

    private static async Task<List<ChatEvent>> Read(IAsyncEnumerable<ChatEvent> source)
    {
        var list = new List<ChatEvent>();
        await foreach (var e in source) list.Add(e);
        return list;
    }

    private sealed class FakeChatClient : IChatClient
    {
        private readonly ChatResponseUpdate[] _updates;
        public ChatOptions? LastOptions { get; private set; }
        public Exception? Throw { get; init; }
        public TaskCompletionSource? HoldUntilCancel { get; init; }

        public FakeChatClient(params ChatResponseUpdate[] updates) => _updates = updates;

        public void Dispose() { }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            if (Throw != null) throw Throw;
            if (HoldUntilCancel != null)
            {
                HoldUntilCancel.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            foreach (var update in _updates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return update;
            }
        }
    }
}

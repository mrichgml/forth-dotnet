using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Forth.Ai;
using Microsoft.Extensions.AI;

namespace Forth.Ide.Tests;

public class ChatToolTests : IDisposable
{
    private readonly string? _oldSettings;
    private readonly string _dir = Directory.CreateTempSubdirectory("forth-chat-tools-").FullName;

    public ChatToolTests()
    {
        _oldSettings = File.Exists(IdeSettings.FilePath) ? File.ReadAllText(IdeSettings.FilePath) : null;
        if (File.Exists(IdeSettings.FilePath)) File.Delete(IdeSettings.FilePath);
        new IdeSettings().Save();
        IdeServices.Secrets = new MemorySecretStore();
        IdeServices.CreateChatClient = (_, _) => throw new InvalidOperationException("set a fake client");
    }

    public void Dispose()
    {
        if (_oldSettings == null)
        {
            if (File.Exists(IdeSettings.FilePath)) File.Delete(IdeSettings.FilePath);
        }
        else File.WriteAllText(IdeSettings.FilePath, _oldSettings);
        IdeServices.CreateChatClient = (_, _) => throw new InvalidOperationException("IDE tests must not call a real AI provider.");
        IdeServices.Secrets = new MemorySecretStore();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [AvaloniaFact]
    public async Task Find_word_reads_the_dictionary_snapshot()
    {
        var fake = new ScriptedChatClient(
            [Call("c1", ChatTools.FindWord, ("name", "DUP")), FinishTools()],
            [Text("DUP copies the top item."), Finish()]);
        UseProvider(fake);

        var w = OpenChatWindow();
        w.Chat.InputBox.Text = "What does DUP do?";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains("find_word DUP", w.Chat.ConversationText);
        Assert.Contains("DUP", fake.LastToolResults);
        Assert.Contains("stack:", fake.LastToolResults);
        Assert.Contains("built in", fake.LastToolResults);
        Assert.Contains("DUP copies the top item.", w.Chat.ConversationText);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Read_tools_follow_the_tick_boxes()
    {
        var fake = new ScriptedChatClient(
            [
                Call("f", ChatTools.ReadCurrentFile),
                Call("e", ChatTools.GetLastError),
                Call("s", ChatTools.GetStacks),
                FinishTools(),
            ],
            [Text("done"), Finish()]);
        UseProvider(fake);

        var w = OpenChatWindow();
        var tab = w.CurrentTab!;
        tab.Editor.Document.Text = "\\ FILE-MARKER\n";
        var bad = await w.InterpretAsync("no-such-chat-word");
        Assert.False(bad.Ok);
        var ok = await w.InterpretAsync("7 8");
        Assert.True(ok.Ok, ok.Error);
        w.Chat.RefreshContextHints();

        w.Chat.SendFileBox.IsChecked = false;
        w.Chat.SendErrorBox.IsChecked = false;
        w.Chat.SendStacksBox.IsChecked = false;
        w.Chat.InputBox.Text = "Check context";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains("Current file is not ticked", fake.LastToolResults);
        Assert.Contains("Last error is not ticked", fake.LastToolResults);
        Assert.Contains("Stacks is not ticked", fake.LastToolResults);
        Assert.DoesNotContain("FILE-MARKER", fake.LastToolResults);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Ticked_read_tools_return_file_error_and_stacks()
    {
        var fake = new ScriptedChatClient(
            [Call("f", ChatTools.ReadCurrentFile), FinishTools()],
            [Text("saw file"), Finish()],
            [Call("e", ChatTools.GetLastError), FinishTools()],
            [Text("saw error"), Finish()],
            [Call("s", ChatTools.GetStacks), FinishTools()],
            [Text("saw stacks"), Finish()]);
        UseProvider(fake);

        var w = OpenChatWindow();
        w.CurrentTab!.Editor.Document.Text = "\\ UNSAVED-TOOL-FILE\n";
        w.Chat.RefreshContextHints();
        w.Chat.SendFileBox.IsChecked = true;
        w.Chat.InputBox.Text = "Read the file";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains("UNSAVED-TOOL-FILE", fake.LastToolResults);

        var bad = await w.InterpretAsync("no-such-chat-word");
        Assert.False(bad.Ok);
        w.Chat.RefreshContextHints();
        w.Chat.SendErrorBox.IsChecked = true;
        w.Chat.InputBox.Text = "Read the error";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains("no-such-chat-word", fake.LastToolResults, StringComparison.OrdinalIgnoreCase);

        var ok = await w.InterpretAsync("4 5");
        Assert.True(ok.Ok, ok.Error);
        w.Chat.RefreshContextHints();
        w.Chat.SendStacksBox.IsChecked = true;
        w.Chat.InputBox.Text = "Read the stacks";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains("4", fake.LastToolResults);
        Assert.Contains("5", fake.LastToolResults);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Run_forth_waits_for_approval_and_refusal_does_not_run()
    {
        string code = ".\" SHOULD-NOT-RUN\" CR";

        var fake = new ScriptedChatClient(
            [Call("r", ChatTools.RunForth, ("code", code)), FinishTools()],
            [Text("I will not run it."), Finish()]);
        UseProvider(fake);

        string path = Path.Combine(_dir, "main.fs");
        await File.WriteAllTextAsync(path, "\\ main\n");
        var w = OpenChatWindow();
        w.OpenFile(path);
        w.Chat.InputBox.Text = "Run this";
        var send = w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => w.Chat.HasChoice("Run") && w.Chat.HasChoice("Don't run"));
        Assert.Contains(code, w.Chat.ConversationText);
        Assert.Equal(1, fake.Requests);
        Assert.True(w.Chat.ClickChoice("Don't run"));
        await send.WaitAsync(TimeSpan.FromSeconds(10));
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains("refused", fake.LastToolResults, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SHOULD-NOT-RUN", fake.LastToolResults);
        Assert.Contains("I will not run it.", w.Chat.ConversationText);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Approved_run_uses_the_file_folder_and_leaves_the_live_engine_alone()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "helper.fs"), ": HELPER .\" included-ok\" ;\n");
        string path = Path.Combine(_dir, "main.fs");
        await File.WriteAllTextAsync(path, "\\ main\n");

        var fake = new ScriptedChatClient(
            [Call("r", ChatTools.RunForth, ("code", "INCLUDE helper.fs HELPER CR 99")), FinishTools()],
            [Text("ran"), Finish()]);
        UseProvider(fake);

        var w = OpenChatWindow();
        w.OpenFile(path);
        var setup = await w.InterpretAsync("12");
        Assert.True(setup.Ok, setup.Error);
        Assert.Null(w.Host.Dictionary.Find("HELPER"));

        w.Chat.InputBox.Text = "Try the helper";
        var send = w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => w.Chat.HasChoice("Run"));
        Assert.Equal(["12"], w.Stacks.Current.Data.Select(i => i.Text));
        Assert.True(w.Chat.ClickChoice("Run"));
        await send.WaitAsync(TimeSpan.FromSeconds(15));
        await IdeTests.Until(() => !w.Chat.IsBusy);

        Assert.Contains("included-ok", fake.LastToolResults);
        Assert.Contains("exit code: 0", fake.LastToolResults);
        Assert.Equal(["12"], w.Stacks.Current.Data.Select(i => i.Text));
        Assert.Null(w.Host.Dictionary.Find("HELPER"));
        Assert.Empty(Directory.GetFiles(_dir, "forth-chat-*.fs"));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Endless_loop_is_stopped_and_long_output_is_cut()
    {
        var fake = new ScriptedChatClient(
            [Call("r", ChatTools.RunForth, ("code", ": SPIN BEGIN AGAIN ; SPIN")), FinishTools()],
            [Text("loop stopped"), Finish()],
            [Call("r2", ChatTools.RunForth, ("code", ": MANY 30000 0 DO [CHAR] x EMIT LOOP ; MANY")), FinishTools()],
            [Text("output cut"), Finish()]);
        UseProvider(fake);

        string path = Path.Combine(_dir, "loop.fs");
        await File.WriteAllTextAsync(path, "\\ loop\n");
        var w = OpenChatWindow();
        w.OpenFile(path);

        w.Chat.InputBox.Text = "Run the loop";
        var send = w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => w.Chat.HasChoice("Run"));
        Assert.True(w.Chat.ClickChoice("Run"));
        await send.WaitAsync(TimeSpan.FromSeconds(25));
        await IdeTests.Until(() => !w.Chat.IsBusy, 20000);
        Assert.Contains("Stopped after 10 seconds.", fake.LastToolResults);

        w.Chat.InputBox.Text = "Print a lot";
        send = w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => w.Chat.HasChoice("Run"));
        Assert.True(w.Chat.ClickChoice("Run"));
        await send.WaitAsync(TimeSpan.FromSeconds(20));
        await IdeTests.Until(() => !w.Chat.IsBusy);
        string output = fake.LastToolResults.TrimEnd();
        Assert.True(output.Length <= ForthToolRunner.MaxChars, $"output was {output.Length}");
        Assert.True(output.Length >= ForthToolRunner.MaxChars - 20, $"output was only {output.Length}");
        Assert.DoesNotContain(new string('x', 30000), output);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Ten_tool_rounds_stop_the_loop()
    {
        var turns = new List<ChatResponseUpdate[]>();
        for (int i = 0; i < 12; i++)
            turns.Add([Call("c" + i, ChatTools.FindWord, ("name", "DUP")), FinishTools()]);
        var fake = new ScriptedChatClient(turns.ToArray());
        UseProvider(fake);

        var w = OpenChatWindow();
        w.Chat.InputBox.Text = "Keep looking";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains("Stopped after 10 tool rounds.", w.Chat.ConversationText);
        Assert.Equal(10, fake.Requests);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Stop_cancels_a_waiting_model_an_approval_and_a_running_program()
    {
        var hold = new TaskCompletionSource();
        var hanging = new ScriptedChatClient { HoldUntilCancel = hold };
        UseProvider(hanging);
        var w = OpenChatWindow();
        w.Chat.InputBox.Text = "Please wait";
        var send = w.Chat.SendFromUiAsync();
        await hold.Task.WaitAsync(TimeSpan.FromSeconds(5));
        w.Chat.Stop();
        await send.WaitAsync(TimeSpan.FromSeconds(5));
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains(ChatErrors.Cancelled, w.Chat.ConversationText);
        w.Close();

        var fake = new ScriptedChatClient(
            [Call("r", ChatTools.RunForth, ("code", ".\" no\"")), FinishTools()],
            [Text("should not arrive"), Finish()]);
        UseProvider(fake);
        w = OpenChatWindow();
        w.Chat.InputBox.Text = "Approve?";
        send = w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => w.Chat.HasChoice("Don't run"));
        w.Chat.Stop();
        await send.WaitAsync(TimeSpan.FromSeconds(5));
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains(ChatErrors.Cancelled, w.Chat.ConversationText);
        Assert.Equal(1, fake.Requests);
        w.Close();

        string path = Path.Combine(_dir, "run.fs");
        await File.WriteAllTextAsync(path, "\\ run\n");
        fake = new ScriptedChatClient(
            [Call("r", ChatTools.RunForth, ("code", ": SPIN BEGIN AGAIN ; SPIN")), FinishTools()],
            [Text("should not arrive"), Finish()]);
        UseProvider(fake);
        w = OpenChatWindow();
        w.OpenFile(path);
        w.Chat.InputBox.Text = "Run forever";
        send = w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => w.Chat.HasChoice("Run"));
        Assert.True(w.Chat.ClickChoice("Run"));
        await Task.Delay(400);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        w.Chat.Stop();
        await send.WaitAsync(TimeSpan.FromSeconds(8));
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(8), $"stop took {sw.Elapsed}");
        Assert.Contains(ChatErrors.Cancelled, w.Chat.ConversationText);
        Assert.Equal(1, fake.Requests);
        w.Close();
    }

    [AvaloniaFact]
    public async Task A_model_without_tools_falls_back_to_plain_chat()
    {
        var fake = new ScriptedChatClient { ThrowOnce = new InvalidOperationException("tools are not supported by this model") };
        fake.Reset([Text("plain answer"), Finish()]);
        UseProvider(fake);

        var w = OpenChatWindow();
        w.Chat.InputBox.Text = "Hello";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains("does not support tools", w.Chat.ConversationText);
        Assert.Contains("plain answer", w.Chat.ConversationText);
        Assert.Null(fake.LastOptions?.Tools);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Bad_tool_arguments_are_answered()
    {
        var fake = new ScriptedChatClient(
            [Call("c1", ChatTools.FindWord), FinishTools()],
            [Text("need a name"), Finish()]);
        UseProvider(fake);
        var w = OpenChatWindow();
        w.Chat.InputBox.Text = "Look up a word";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains("Missing argument", fake.LastToolResults);
        Assert.Contains("need a name", w.Chat.ConversationText);
        w.Close();
    }

    private static void UseProvider(ScriptedChatClient fake)
    {
        var settings = IdeSettings.Load();
        settings.AiProviders = [SavedAiProvider.From(AiProvider.Ollama with { Model = "test-model" })];
        settings.SelectedAiProviderId = "ollama";
        settings.ChatPrivacySeen = ["ollama"];
        settings.Save();
        IdeServices.CreateChatClient = (_, _) => fake;
    }

    private static MainWindow OpenChatWindow()
    {
        var w = new MainWindow();
        w.Show();
        w.SetChatOpen(true);
        w.Chat.ReloadProviders();
        return w;
    }

    private static ChatResponseUpdate Text(string text) => new(ChatRole.Assistant, text);

    private static ChatResponseUpdate Call(string id, string name, params (string Key, string Value)[] args)
    {
        var dict = new Dictionary<string, object?>();
        foreach (var (key, value) in args) dict[key] = value;
        var update = new ChatResponseUpdate { Role = ChatRole.Assistant };
        update.Contents.Add(new FunctionCallContent(id, name, dict));
        return update;
    }

    private static ChatResponseUpdate FinishTools() =>
        new() { Role = ChatRole.Assistant, FinishReason = ChatFinishReason.ToolCalls };

    private static ChatResponseUpdate Finish() =>
        new() { Role = ChatRole.Assistant, FinishReason = ChatFinishReason.Stop };

    private sealed class ScriptedChatClient : IChatClient
    {
        private readonly Queue<ChatResponseUpdate[]> _turns = new();
        public int Requests { get; private set; }
        public string LastToolResults { get; private set; } = "";
        public ChatOptions? LastOptions { get; private set; }
        public TaskCompletionSource? HoldUntilCancel { get; init; }
        public Exception? ThrowOnce { get; set; }

        public ScriptedChatClient(params ChatResponseUpdate[][] turns)
        {
            foreach (var turn in turns) _turns.Enqueue(turn);
        }

        public void Reset(params ChatResponseUpdate[][] turns)
        {
            _turns.Clear();
            foreach (var turn in turns) _turns.Enqueue(turn);
            Requests = 0;
            LastToolResults = "";
        }

        public void Dispose() { }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Requests++;
            LastOptions = options;
            LastToolResults = ReadToolResults(messages);
            if (ThrowOnce != null)
            {
                var ex = ThrowOnce;
                ThrowOnce = null;
                throw ex;
            }
            if (HoldUntilCancel != null)
            {
                HoldUntilCancel.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            if (_turns.Count == 0) yield break;
            foreach (var update in _turns.Dequeue())
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return update;
            }
        }

        private static string ReadToolResults(IEnumerable<ChatMessage> messages)
        {
            var sb = new System.Text.StringBuilder();
            ChatMessage? lastTool = null;
            foreach (var message in messages)
                if (message.Role == ChatRole.Tool) lastTool = message;
            if (lastTool == null) return "";
            foreach (var content in lastTool.Contents)
                if (content is FunctionResultContent result)
                    sb.AppendLine(result.Result?.ToString());
            return sb.ToString();
        }
    }
}

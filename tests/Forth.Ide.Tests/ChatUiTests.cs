using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Forth.Ai;
using Microsoft.Extensions.AI;

namespace Forth.Ide.Tests;

public class ChatUiTests : IDisposable
{
    private readonly string? _oldSettings;

    public ChatUiTests()
    {
        _oldSettings = File.Exists(IdeSettings.FilePath) ? File.ReadAllText(IdeSettings.FilePath) : null;
        ResetSettings();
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
    }

    [AvaloniaFact]
    public async Task Opening_and_closing_chat_keeps_the_stacks_visible()
    {
        var w = new MainWindow();
        w.Show();
        await Layout();
        Assert.False(w.ChatOpen);
        Assert.False(w.ChatPanelVisible);
        Assert.True(w.StacksVisible);

        double before = w.RightColumnWidth;
        w.SetChatOpen(true);
        await Layout();
        Assert.True(w.ChatOpen);
        Assert.True(w.ChatPanelVisible);
        Assert.True(w.StacksVisible);
        Assert.True(w.RightColumnWidth >= 400, $"right column was {w.RightColumnWidth}");
        Assert.True(w.Chat.SendFileBox.IsChecked);

        w.SetChatOpen(false);
        await Layout();
        Assert.False(w.ChatOpen);
        Assert.False(w.ChatPanelVisible);
        Assert.True(w.StacksVisible);
        Assert.Equal(before, w.RightColumnWidth, 1);
        Assert.False(IdeSettings.Load().ChatOpen);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Streamed_reply_appears_and_Stop_works()
    {
        var fake = new FakeChatClient(
            Text("Hello "),
            Text("from the model."),
            Finish(11, 4));
        UseProvider(fake);

        var w = OpenChatWindow();
        w.Chat.InputBox.Text = "Say hello";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);
        Assert.Contains("Hello from the model.", w.Chat.ConversationText);
        Assert.Contains("11 tokens in, 4 out", w.Chat.TokenText);
        w.Close();

        var hold = new TaskCompletionSource();
        var hanging = new FakeChatClient { HoldUntilCancel = hold };
        UseProvider(hanging);
        var w2 = OpenChatWindow();
        w2.Chat.InputBox.Text = "Please wait";
        var send = w2.Chat.SendFromUiAsync();
        await hold.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await IdeTests.Until(() => w2.Chat.IsBusy && (w2.Chat.SendButton.Content as string) == "Stop");
        w2.Chat.SendButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await send.WaitAsync(TimeSpan.FromSeconds(5));
        await IdeTests.Until(() => !w2.Chat.IsBusy);
        Assert.Contains(ChatErrors.Cancelled, w2.Chat.ConversationText);
        Assert.Equal("Send", w2.Chat.SendButton.Content as string);
        w2.Close();
    }

    [AvaloniaFact]
    public async Task Only_ticked_items_are_sent_and_unsaved_text_is_included()
    {
        var fake = new FakeChatClient(Text("ok"), Finish(3, 1));
        UseProvider(fake);

        var w = OpenChatWindow();
        var tab = w.CurrentTab!;
        tab.Editor.Document.Text = "\\ UNSAVED-FILE-MARKER\n: KEEP 1 ;\n";
        var r = await w.InterpretAsync("2 3");
        Assert.True(r.Ok, r.Error);
        w.Chat.RefreshContextHints();

        w.Chat.SendFileBox.IsChecked = true;
        w.Chat.SendSelectionBox.IsChecked = false;
        w.Chat.SendErrorBox.IsChecked = false;
        w.Chat.SendStacksBox.IsChecked = false;
        w.Chat.SendWordsBox.IsChecked = false;
        w.Chat.InputBox.Text = "What is in the file?";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);

        string sent = fake.LastUserText ?? "";
        Assert.Contains("UNSAVED-FILE-MARKER", sent);
        Assert.Contains("What is in the file?", sent);
        Assert.DoesNotContain("## Stacks", sent);
        Assert.DoesNotContain("## Last error", sent);

        w.Chat.NewChat();
        w.Chat.SendFileBox.IsChecked = false;
        w.Chat.SendStacksBox.IsChecked = true;
        w.Chat.InputBox.Text = "What is on the stack?";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);
        sent = fake.LastUserText ?? "";
        Assert.Contains("## Stacks", sent);
        Assert.DoesNotContain("UNSAVED-FILE-MARKER", sent);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Insert_at_caret_can_be_undone_once()
    {
        var fake = new FakeChatClient(Text("Try this:\n```forth\n: INSERTED 42 ;\n```\n"), Finish());
        UseProvider(fake);

        var w = OpenChatWindow();
        var tab = w.CurrentTab!;
        string before = tab.Text;
        tab.Editor.CaretOffset = tab.Text.Length;
        w.Chat.InputBox.Text = "Give me a word";
        await w.Chat.SendFromUiAsync();
        await IdeTests.Until(() => !w.Chat.IsBusy);

        var insert = FindButton(w.Chat, "Insert at caret");
        Assert.NotNull(insert);
        insert!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Contains(": INSERTED 42 ;", tab.Text);
        Assert.NotEqual(before, tab.Text);

        Assert.True(tab.Editor.Document.UndoStack.CanUndo);
        tab.Editor.Document.UndoStack.Undo();
        Assert.Equal(before, tab.Text);
        w.Close();
    }

    [AvaloniaFact]
    public void Keys_never_appear_in_settings_json()
    {
        const string secret = "sk-live-secret-must-not-be-written";
        var settings = new IdeSettings();
        var secrets = new MemorySecretStore();
        var win = new SettingsWindow(settings, secrets);
        win.Show();
        FindButton(win, "Add")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        win.NameBox.Text = "Claude";
        win.AddressBox.Text = "https://api.anthropic.com";
        win.ModelBox.Text = "claude-opus-5-6";
        win.KeyBox.Text = secret;
        Assert.NotEqual('\0', win.KeyBox.PasswordChar);
        FindButton(win, "OK")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        settings.Save();

        string json = File.ReadAllText(IdeSettings.FilePath);
        Assert.DoesNotContain(secret, json);
        Assert.DoesNotContain("Password", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(secret, secrets.Get(SecretNames.ForProvider(settings.AiProviders[0].Id)));

        var again = new SettingsWindow(settings, secrets);
        again.Show();
        again.ProviderList.SelectedIndex = 0;
        Assert.Equal("", again.KeyBox.Text);
        again.Close();
    }

    [AvaloniaFact]
    public void An_old_settings_file_still_loads()
    {
        File.WriteAllText(IdeSettings.FilePath, """
            {
              "BuildFolder": "/tmp/old-builds",
              "ProjectsFolder": "/tmp/old-projects"
            }
            """);
        var s = IdeSettings.Load();
        Assert.Equal("/tmp/old-builds", s.BuildFolder);
        Assert.Equal("/tmp/old-projects", s.ProjectsFolder);
        Assert.True(s.EffectiveChatSendFile);
        Assert.Empty(s.AiProviders);
        Assert.False(s.ChatOpen);
    }

    private static void ResetSettings()
    {
        if (File.Exists(IdeSettings.FilePath)) File.Delete(IdeSettings.FilePath);
        new IdeSettings().Save();
    }

    private static void UseProvider(FakeChatClient fake)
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

    private static async Task Layout()
    {
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(30);
        Dispatcher.UIThread.RunJobs();
    }

    private static Button? FindButton(Control root, string content)
    {
        foreach (var c in Walk(root))
            if (c is Button b && (b.Content as string) == content) return b;
        return null;
    }

    private static IEnumerable<Control> Walk(Control c)
    {
        yield return c;
        switch (c)
        {
            case Panel panel:
                foreach (var child in panel.Children.OfType<Control>())
                    foreach (var d in Walk(child)) yield return d;
                break;
            case Decorator { Child: Control child }:
                foreach (var d in Walk(child)) yield return d;
                break;
            case ContentControl { Content: Control child }:
                foreach (var d in Walk(child)) yield return d;
                break;
        }
    }

    private static ChatResponseUpdate Text(string text) => new(ChatRole.Assistant, text);

    private static ChatResponseUpdate Finish(long? input = null, long? output = null)
    {
        var update = new ChatResponseUpdate { Role = ChatRole.Assistant, FinishReason = ChatFinishReason.Stop };
        if (input != null || output != null)
            update.Contents.Add(new UsageContent(new UsageDetails { InputTokenCount = input, OutputTokenCount = output }));
        return update;
    }

    private sealed class FakeChatClient : IChatClient
    {
        private readonly ChatResponseUpdate[] _updates;
        public string? LastUserText { get; private set; }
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
            LastUserText = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text;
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

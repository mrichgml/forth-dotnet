using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using System.Text.Json.Nodes;
using Forth.Ai;
using Forth.Tools;
using Microsoft.Extensions.AI;

namespace Forth.Ide;

/// <summary>Callbacks the chat panel needs from the main window.</summary>
internal sealed class ChatHost
{
    public required IdeSettings Settings { get; init; }
    public required Func<ChatContext> CollectContext { get; init; }
    public required Func<DictionarySnapshot> Dictionary { get; init; }
    public required Func<Task> OpenSettings { get; init; }
    public required Action<string> InsertCode { get; init; }
    public required Action<string> OpenCode { get; init; }
    public required Func<string?> CurrentFilePath { get; init; }
    public required Func<Task<bool>> EnsureSavedAsync { get; init; }
    public required Func<string, string, Task<bool>> ConfirmAsync { get; init; }
    public required Func<MainWindow> Window { get; init; }
}

/// <summary>
/// The AI chat panel: provider picker, conversation, context ticks and a send box.
/// No request is made until the user presses Send or Test connection.
/// </summary>
public sealed class ChatView : UserControl
{
    private static readonly Regex Fence = new(@"```([^\n`]*)\n(.*?)```", RegexOptions.Singleline | RegexOptions.Compiled);

    private readonly ChatHost _host;
    private readonly ComboBox _providers = new() { MinWidth = 140 };
    private readonly Button _newChat = new() { Content = "New chat" };
    private readonly Button _settings = new() { Content = "Settings" };
    private readonly StackPanel _messages = new() { Spacing = 8, Margin = new Thickness(6) };
    private readonly ScrollViewer _scroll = new();
    private readonly TextBlock _empty = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(8),
        Foreground = IdeTheme.Muted,
    };
    private readonly Button _addProvider = new() { Content = "Add a provider", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 8, 8) };
    private readonly CheckBox _sendFile = new() { Content = "Current file" };
    private readonly CheckBox _sendSelection = new() { Content = "Selection" };
    private readonly CheckBox _sendError = new() { Content = "Last error" };
    private readonly CheckBox _sendStacks = new() { Content = "Stacks" };
    private readonly CheckBox _sendWords = new() { Content = "My words" };
    private readonly TextBlock _fileHint = new() { Foreground = IdeTheme.Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _input = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 56,
        MaxHeight = 120,
        FontFamily = IdeTheme.Mono,
        PlaceholderText = "Ask about this Forth code",
    };
    private readonly Button _send = new() { Content = "Send", MinWidth = 72 };
    private readonly TextBlock _tokens = new() { Foreground = IdeTheme.Muted, FontSize = 12, Margin = new Thickness(6, 0) };
    private readonly DispatcherTimer _flush = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly StringBuilder _pending = new();
    private readonly object _pendingLock = new();

    private ChatSession? _session;
    private string? _sessionProviderId;
    private CancellationTokenSource? _cts;
    private TextBlock? _streamText;
    private bool _stickToBottom = true;
    private bool _busy;
    private bool _loadingTicks;
    private bool _loadingProviders;
    private AcpClient? _agent;
    private IdeAgentHost? _agentHost;
    private readonly TextBlock _folder = new() { Foreground = IdeTheme.Muted, FontSize = 12, Margin = new Thickness(6, 0, 6, 2), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _agentNote = new()
    {
        Text = "An agent can read files and run commands by its own rules. The IDE only shows the questions the agent asks.",
        Foreground = IdeTheme.Muted,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(6, 0, 6, 2),
        IsVisible = false,
    };
    private readonly Button _restart = new() { Content = "Restart", IsVisible = false, Margin = new Thickness(6, 0, 6, 4) };
    private TaskCompletionSource<bool>? _writeAnswer;
    private TaskCompletionSource<string?>? _permissionAnswer;
    private TaskCompletionSource<bool>? _runAnswer;

    internal ChatView(ChatHost host)
    {
        _host = host;
        _scroll.Content = _messages;
        _scroll.ScrollChanged += (_, _) =>
        {
            _stickToBottom = _scroll.Offset.Y + _scroll.Viewport.Height >= _scroll.Extent.Height - 8;
        };

        _flush.Tick += (_, _) => FlushPending();
        _newChat.Click += (_, _) => NewChat();
        _settings.Click += async (_, _) => { await _host.OpenSettings(); ReloadProviders(); };
        _restart.Click += (_, _) => { _ = RestartAgentAsync(); };
        _addProvider.Click += async (_, _) => { await _host.OpenSettings(); ReloadProviders(); };
        _send.Click += (_, _) => { if (_busy) Stop(); else _ = SendAsync(); };
        _input.KeyDown += OnInputKey;
        _providers.SelectionChanged += (_, _) => OnProviderPicked();

        foreach (var box in new[] { _sendFile, _sendSelection, _sendError, _sendStacks, _sendWords })
            box.IsCheckedChanged += (_, _) => SaveTicks();

        var top = new DockPanel { Margin = new Thickness(6, 6, 6, 4) };
        var topButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _newChat, _settings } };
        DockPanel.SetDock(topButtons, Dock.Right);
        top.Children.Add(topButtons);
        top.Children.Add(_providers);

        var ticks = new WrapPanel { Margin = new Thickness(6, 2), Orientation = Orientation.Horizontal };
        ticks.Children.Add(_sendFile);
        ticks.Children.Add(_fileHint);
        ticks.Children.Add(_sendSelection);
        ticks.Children.Add(_sendError);
        ticks.Children.Add(_sendStacks);
        ticks.Children.Add(_sendWords);

        var bottom = new DockPanel { Margin = new Thickness(6) };
        DockPanel.SetDock(_send, Dock.Right);
        _send.Margin = new Thickness(6, 0, 0, 0);
        bottom.Children.Add(_send);
        bottom.Children.Add(_input);

        var emptyPanel = new StackPanel { Children = { _empty, _addProvider } };

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_folder, Dock.Top);
        DockPanel.SetDock(_agentNote, Dock.Top);
        DockPanel.SetDock(_restart, Dock.Top);
        DockPanel.SetDock(emptyPanel, Dock.Top);
        DockPanel.SetDock(ticks, Dock.Bottom);
        DockPanel.SetDock(_tokens, Dock.Bottom);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(_folder);
        root.Children.Add(_agentNote);
        root.Children.Add(_restart);
        root.Children.Add(emptyPanel);
        root.Children.Add(ticks);
        root.Children.Add(_tokens);
        root.Children.Add(bottom);
        root.Children.Add(_scroll);
        Content = root;

        LoadTicks();
        ReloadProviders();
        RefreshContextHints();
    }

    /// <summary>The conversation text, including code, for tests.</summary>
    public string ConversationText
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var child in _messages.Children)
                CollectText(child, sb);
            return sb.ToString();
        }
    }

    /// <summary>True while a reply is streaming.</summary>
    public bool IsBusy => _busy;

    /// <summary>The token-count line after a reply, or empty.</summary>
    public string TokenText => _tokens.Text ?? "";

    /// <summary>The send/stop button (used by the tests).</summary>
    public Button SendButton => _send;

    /// <summary>The question box (used by the tests).</summary>
    public TextBox InputBox => _input;

    /// <summary>The current-file tick box (used by the tests).</summary>
    public CheckBox SendFileBox => _sendFile;

    /// <summary>The selection tick box (used by the tests).</summary>
    public CheckBox SendSelectionBox => _sendSelection;

    /// <summary>The last-error tick box (used by the tests).</summary>
    public CheckBox SendErrorBox => _sendError;

    /// <summary>The stacks tick box (used by the tests).</summary>
    public CheckBox SendStacksBox => _sendStacks;

    /// <summary>The my-words tick box (used by the tests).</summary>
    public CheckBox SendWordsBox => _sendWords;

    /// <summary>The "Add a provider" button, shown when none is set up.</summary>
    public Button AddProviderButton => _addProvider;

    /// <summary>Updates ticks and the empty-provider message from the current IDE state.</summary>
    public void RefreshContextHints()
    {
        var ctx = _host.CollectContext();
        bool hasFile = !string.IsNullOrEmpty(ctx.FileText);
        _sendFile.IsEnabled = hasFile;
        _fileHint.Text = hasFile ? $"  {ctx.FileName ?? "untitled"} ({RoughSize(ctx.FileText!.Length)})" : "";

        _sendSelection.IsEnabled = !string.IsNullOrEmpty(ctx.Selection);
        _sendError.IsEnabled = !string.IsNullOrEmpty(ctx.LastError);
        _sendStacks.IsEnabled = (ctx.DataStack?.Count ?? 0) + (ctx.FloatStack?.Count ?? 0) + (ctx.ReturnStack?.Count ?? 0) > 0;
        _sendWords.IsEnabled = ctx.UserWords is { Count: > 0 };
    }

    /// <summary>Reloads the provider list from settings.</summary>
    public void ReloadProviders()
    {
        var settings = _host.Settings;
        _loadingProviders = true;
        _providers.ItemsSource = settings.AiProviders.Select(p => p.Name).ToList();
        int index = settings.AiProviders.FindIndex(p => p.Id == settings.SelectedAiProviderId);
        if (index < 0 && settings.AiProviders.Count > 0) index = 0;
        _providers.SelectedIndex = index;
        _loadingProviders = false;
        bool ready = CurrentProvider() is { } p && IsReady(p);
        _empty.IsVisible = !ready;
        _addProvider.IsVisible = !ready;
        _empty.Text = settings.AiProviders.Count == 0
            ? "No AI provider is set up yet. Add Claude, an OpenAI-compatible service, Ollama, or a coding agent, then you can chat here."
            : CurrentProvider()?.Kind == AiProviderKind.Agent
                ? "This agent still needs a command. Open Settings and fill it in."
                : CurrentProvider() is { } missing && NeedsKey(missing)
                    ? "This provider still needs an API key. Open Settings and paste it."
                    : "This provider still needs a model name. Open Settings and fill it in.";
        bool agent = CurrentProvider()?.Kind == AiProviderKind.Agent;
        _agentNote.IsVisible = agent;
        RefreshFolder();
        _send.IsEnabled = ready && !_busy || _busy;
        _input.IsEnabled = ready;
    }

    /// <summary>Adds a short note to the conversation.</summary>
    public void Note(string text) => AddNote(text);

    /// <summary>Starts a fresh conversation.</summary>
    public void NewChat()
    {
        Stop();
        _ = CloseAgentAsync();
        _session = null;
        _sessionProviderId = null;
        _messages.Children.Clear();
        _tokens.Text = "";
        _streamText = null;
        AnswerPending(cancelled: true);
    }

    /// <summary>Stops the agent process. Called when the panel or the IDE closes.</summary>
    public Task CloseAgentAsync() => ShutdownAgentAsync();

    /// <summary>Sends the text in the box (used by the tests).</summary>
    public Task SendFromUiAsync() => SendAsync();

    /// <summary>Stops a reply that is arriving (used by the tests).</summary>
    public void Stop()
    {
        _cts?.Cancel();
        _agent?.Cancel();
        AnswerPending(cancelled: true);
    }

    private SavedAiProvider? CurrentProvider()
    {
        var list = _host.Settings.AiProviders;
        int i = _providers.SelectedIndex;
        return i >= 0 && i < list.Count ? list[i] : null;
    }

    private void OnProviderPicked()
    {
        if (_loadingProviders) return;
        if (CurrentProvider() is { } p)
        {
            _host.Settings.SelectedAiProviderId = p.Id;
            _host.Settings.Save();
        }
        if (_sessionProviderId != null && CurrentProvider()?.Id != _sessionProviderId)
            NewChat();
        ReloadProviders();
    }

    private void LoadTicks()
    {
        _loadingTicks = true;
        var s = _host.Settings;
        _sendFile.IsChecked = s.EffectiveChatSendFile;
        _sendSelection.IsChecked = s.ChatSendSelection;
        _sendError.IsChecked = s.ChatSendError;
        _sendStacks.IsChecked = s.ChatSendStacks;
        _sendWords.IsChecked = s.ChatSendWords;
        _loadingTicks = false;
    }

    private void SaveTicks()
    {
        if (_loadingTicks) return;
        var s = _host.Settings;
        s.ChatSendFile = _sendFile.IsChecked == true;
        s.ChatSendSelection = _sendSelection.IsChecked == true;
        s.ChatSendError = _sendError.IsChecked == true;
        s.ChatSendStacks = _sendStacks.IsChecked == true;
        s.ChatSendWords = _sendWords.IsChecked == true;
        s.Save();
    }

    private void OnInputKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return;
        e.Handled = true;
        if (!_busy) _ = SendAsync();
    }

    private async Task SendAsync()
    {
        if (_busy) return;
        string question = (_input.Text ?? "").Trim();
        if (question.Length == 0) return;
        if (CurrentProvider() is not { } saved) return;
        if (saved.Kind == AiProviderKind.Agent)
        {
            await SendAgentAsync(saved, question);
            return;
        }
        var provider = saved.ToProvider();
        if (string.IsNullOrWhiteSpace(provider.Model)) return;

        RefreshContextHints();
        var parts = new ChatContextParts(
            File: _sendFile.IsChecked == true && _sendFile.IsEnabled,
            Selection: _sendSelection.IsChecked == true && _sendSelection.IsEnabled,
            LastError: _sendError.IsChecked == true && _sendError.IsEnabled,
            Stacks: _sendStacks.IsChecked == true && _sendStacks.IsEnabled,
            UserWords: _sendWords.IsChecked == true && _sendWords.IsEnabled);
        var ctx = _host.CollectContext();
        string payload = ChatContextBuilder.WithQuestion(ChatContextBuilder.Build(ctx, parts), question);

        MaybeShowPrivacy(provider);

        string? key = IdeServices.Secrets.Get(SecretNames.ForProvider(provider.Id));
        IChatClient client;
        try
        {
            client = IdeServices.CreateClient(provider, key);
        }
        catch (Exception ex)
        {
            AddNote(ChatErrors.Describe(ex, provider, key));
            return;
        }

        if (_session == null || _sessionProviderId != provider.Id)
        {
            _session = new ChatSession(client, apiKey: key, provider: provider);
            _sessionProviderId = provider.Id;
        }

        AddUser(question);
        _input.Text = "";
        _tokens.Text = "";
        BeginAssistant();
        SetBusy(true);
        _cts = new CancellationTokenSource();
        _flush.Start();
        try
        {
            await RunModelAsync(payload, _cts.Token);
        }
        finally
        {
            await Ui(() =>
            {
                _flush.Stop();
                FlushPending();
                FinishAssistant();
                SetBusy(false);
            });
            _cts.Dispose();
            _cts = null;
        }
    }

    private async Task RunModelAsync(string payload, CancellationToken cancellationToken)
    {
        IAsyncEnumerable<ChatEvent> stream = _session!.SendAsync(payload, cancellationToken);
        int rounds = 0;
        bool retriedWithoutTools = false;
        while (true)
        {
            ChatToolCalls? tools = null;
            bool failed = false;
            string? failMessage = null;
            try
            {
                await foreach (var ev in stream)
                {
                    if (ev is ChatTextAdded added)
                    {
                        lock (_pendingLock) _pending.Append(added.Text);
                        continue;
                    }
                    await Ui(() =>
                    {
                        switch (ev)
                        {
                            case ChatFinished done:
                                FlushPending();
                                FinishAssistant();
                                _tokens.Text = FormatTokens(done.InputTokens, done.OutputTokens);
                                break;
                            case ChatFailed f:
                                FlushPending();
                                FinishAssistant();
                                failMessage = f.Message;
                                failed = true;
                                if (f.Message != ChatErrors.ToolsUnsupported) AddNote(f.Message);
                                break;
                            case ChatToolCalls call:
                                FlushPending();
                                FinishAssistant();
                                tools = call;
                                break;
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
                _session.RollbackTurn();
                await Ui(() =>
                {
                    FlushPending();
                    FinishAssistant();
                    AddNote(ChatErrors.Cancelled);
                });
                return;
            }

            if (failed)
            {
                if (!retriedWithoutTools && rounds == 0 && failMessage == ChatErrors.ToolsUnsupported)
                {
                    retriedWithoutTools = true;
                    _session.DisableTools();
                    await Ui(() =>
                    {
                        AddNote("This model does not support tools, so the chat continues without them.");
                        BeginAssistant();
                    });
                    stream = _session.SendAsync(payload, cancellationToken);
                    continue;
                }
                if (failMessage == ChatErrors.ToolsUnsupported)
                    await Ui(() => AddNote(failMessage));
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                _session.RollbackTurn();
                await Ui(() => AddNote(ChatErrors.Cancelled));
                return;
            }

            if (tools == null) return;

            rounds++;
            var results = new List<FunctionResultContent>();
            bool cancelled = false;
            foreach (var call in tools.Calls)
            {
                if (cancelled || cancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    results.Add(new FunctionResultContent(call.CallId ?? "", "The tool call was cancelled."));
                    continue;
                }
                results.Add(await AnswerToolAsync(call, cancellationToken));
                if (cancellationToken.IsCancellationRequested) cancelled = true;
            }

            if (cancelled || cancellationToken.IsCancellationRequested)
            {
                // Answer the calls, then drop the turn so the next request is not rejected.
                _session.AddToolResults(results);
                _session.RollbackTurn();
                await Ui(() => AddNote(ChatErrors.Cancelled));
                return;
            }

            if (rounds >= ChatTools.MaxRounds)
            {
                _session.AddToolResults(results);
                await Ui(() => AddNote("Stopped after 10 tool rounds."));
                return;
            }

            await Ui(BeginAssistant);
            stream = _session.ContinueWithToolResultsAsync(results, cancellationToken);
        }
    }

    private async Task<FunctionResultContent> AnswerToolAsync(FunctionCallContent call, CancellationToken cancellationToken)
    {
        string id = call.CallId ?? "";
        string name = call.Name ?? "";
        await Ui(() => AddNote(ShortCall(name, call)));
        try
        {
            string text = name switch
            {
                ChatTools.FindWord => await OnUi(() => FindWord(call)),
                ChatTools.ReadCurrentFile => await OnUi(ReadCurrentFile),
                ChatTools.GetLastError => await OnUi(LastError),
                ChatTools.GetStacks => await OnUi(Stacks),
                ChatTools.RunForth => await RunForthToolAsync(call, cancellationToken),
                _ => $"Unknown tool '{name}'.",
            };
            return new FunctionResultContent(id, text);
        }
        catch (OperationCanceledException)
        {
            return new FunctionResultContent(id, "The tool call was cancelled.");
        }
        catch (Exception ex)
        {
            return new FunctionResultContent(id, "The tool failed: " + ex.Message);
        }
    }

    private static string ShortCall(string name, FunctionCallContent call)
    {
        if (name == ChatTools.FindWord && ChatTools.RequireString(call.Arguments, "name", out string word) == null)
            return "find_word " + word;
        return string.IsNullOrEmpty(name) ? "tool" : name;
    }

    private string FindWord(FunctionCallContent call)
    {
        string? bad = ChatTools.RequireString(call.Arguments, "name", out string name);
        if (bad != null) return bad;
        var word = _host.Dictionary().Find(name);
        if (word == null) return $"No word named {name} is in the dictionary.";
        string where = word.File == null ? "built in" : $"{word.File}:{word.Line}";
        return $"{word.Name}\nstack: {word.Effect ?? "(none)"}\n{word.Doc ?? ""}\nsource: {where}".Trim();
    }

    private string ReadCurrentFile()
    {
        if (_sendFile.IsChecked != true || !_sendFile.IsEnabled)
            return "Current file is not ticked, so the file was not read.";
        var ctx = _host.CollectContext();
        return ctx.FileText ?? "";
    }

    private string LastError()
    {
        if (_sendError.IsChecked != true || !_sendError.IsEnabled)
            return "Last error is not ticked, so the error was not read.";
        var ctx = _host.CollectContext();
        return string.IsNullOrEmpty(ctx.LastError) ? "There is no last error." : $"{ctx.ErrorLocation}: {ctx.LastError}";
    }

    private string Stacks()
    {
        if (_sendStacks.IsChecked != true || !_sendStacks.IsEnabled)
            return "Stacks is not ticked, so the stacks were not read.";
        var ctx = _host.CollectContext();
        return $"Data: {Join(ctx.DataStack)}\nFloat: {Join(ctx.FloatStack)}\nReturn: {Join(ctx.ReturnStack)}";
    }

    private static string Join(IReadOnlyList<string>? items) =>
        items == null || items.Count == 0 ? "(empty)" : string.Join(" ", items);

    private async Task<string> RunForthToolAsync(FunctionCallContent call, CancellationToken cancellationToken)
    {
        string? bad = ChatTools.RequireString(call.Arguments, "code", out string code);
        if (bad != null) return bad;

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Ui(() =>
        {
            _runAnswer = tcs;
            var yes = new Button { Content = "Run" };
            var no = new Button { Content = "Don't run" };
            yes.Click += (_, _) => { yes.IsEnabled = false; no.IsEnabled = false; tcs.TrySetResult(true); };
            no.Click += (_, _) => { yes.IsEnabled = false; no.IsEnabled = false; tcs.TrySetResult(false); };
            _messages.Children.Add(new TextBlock { Text = "The model wants to run this Forth:", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            _messages.Children.Add(Selectable(code));
            _messages.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { yes, no } });
            ScrollIfNeeded();
        });
        await using var reg = cancellationToken.Register(() => tcs.TrySetResult(false));
        bool run = await tcs.Task;
        _runAnswer = null;
        await Ui(() =>
        {
            foreach (var button in Buttons(_messages))
                if ((button.Content as string) is "Run" or "Don't run") button.IsEnabled = false;
        });
        if (cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException(cancellationToken);
        if (!run) return "The user refused to run this code.";

        string? path = await OnUi(() => _host.CurrentFilePath());
        string cwd = path != null ? Path.GetDirectoryName(path) ?? Path.GetTempPath() : Path.GetTempPath();
        var result = await ForthToolRunner.RunAsync(code, cwd, cancellationToken);
        string text = $"exit code: {result.ExitCode}\n{result.Output}";
        return text.Length <= ForthToolRunner.MaxChars ? text : text[..ForthToolRunner.MaxChars];
    }

    private static async Task<T> OnUi<T>(Func<T> read)
    {
        if (Dispatcher.UIThread.CheckAccess()) return read();
        return await Dispatcher.UIThread.InvokeAsync(read);
    }

    private void MaybeShowPrivacy(AiProvider provider)
    {
        var seen = _host.Settings.ChatPrivacySeen;
        if (seen.Contains(provider.Id)) return;
        seen.Add(provider.Id);
        _host.Settings.Save();
        if (provider.IsOllama && ProviderUrl.IsLoopback(provider.BaseUrl))
            AddNote("Ollama is running on this PC, so nothing leaves the computer.");
        else
            AddNote($"The ticked items will be sent to {provider.Name} ({provider.BaseUrl}).");
    }

    private void BeginAssistant()
    {
        _streamText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        _messages.Children.Add(_streamText);
        ScrollIfNeeded();
    }

    private static async Task Ui(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else await Dispatcher.UIThread.InvokeAsync(action);
    }

    private void FlushPending()
    {
        string chunk;
        lock (_pendingLock)
        {
            if (_pending.Length == 0) return;
            chunk = _pending.ToString();
            _pending.Clear();
        }
        if (_streamText != null) _streamText.Text += chunk;
        ScrollIfNeeded();
    }

    private void FinishAssistant()
    {
        if (_streamText == null) return;
        string text = _streamText.Text ?? "";
        int index = _messages.Children.IndexOf(_streamText);
        _messages.Children.Remove(_streamText);
        _streamText = null;
        if (index < 0) index = _messages.Children.Count;
        var rendered = RenderAssistant(text);
        _messages.Children.Insert(index, rendered);
        ScrollIfNeeded();
    }

    private Control RenderAssistant(string text)
    {
        var panel = new StackPanel { Spacing = 6 };
        int last = 0;
        foreach (Match m in Fence.Matches(text))
        {
            if (m.Index > last)
                panel.Children.Add(Selectable(text[last..m.Index].TrimEnd()));
            string code = m.Groups[2].Value.TrimEnd('\r', '\n');
            panel.Children.Add(CodeBlock(code));
            last = m.Index + m.Length;
        }
        if (last < text.Length)
            panel.Children.Add(Selectable(text[last..]));
        if (panel.Children.Count == 0)
            panel.Children.Add(Selectable(text));
        return panel;
    }

    private static SelectableTextBlock Selectable(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
    };

    private Control CodeBlock(string code)
    {
        var editor = new TextEditor
        {
            Document = new TextDocument(code),
            IsReadOnly = true,
            FontFamily = IdeTheme.Mono,
            FontSize = 13,
            WordWrap = false,
            MinHeight = 40,
            MaxHeight = 240,
            Padding = new Thickness(4),
        };
        editor.TextArea.TextView.LineTransformers.Add(new ChatColorizer(_host.Dictionary, code));

        var copy = new Button { Content = "Copy", Padding = new Thickness(8, 2) };
        var insert = new Button { Content = "Insert at caret", Padding = new Thickness(8, 2) };
        var open = new Button { Content = "Open in new tab", Padding = new Thickness(8, 2) };
        copy.Click += async (_, _) =>
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null) await clipboard.SetTextAsync(code);
        };
        insert.Click += (_, _) => _host.InsertCode(code);
        open.Click += (_, _) => _host.OpenCode(code);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(0, 0, 0, 4),
            Children = { copy, insert, open },
        };
        var dock = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Top);
        dock.Children.Add(buttons);
        dock.Children.Add(editor);
        return new Border
        {
            BorderBrush = IdeTheme.Muted,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
            Child = dock,
        };
    }

    private void AddUser(string text)
    {
        _messages.Children.Add(new TextBlock
        {
            Text = "You",
            FontWeight = FontWeight.SemiBold,
            Foreground = IdeTheme.Muted,
            FontSize = 12,
        });
        _messages.Children.Add(Selectable(text));
        ScrollIfNeeded();
    }

    private void AddNote(string text)
    {
        _messages.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Foreground = IdeTheme.Muted,
            FontStyle = FontStyle.Italic,
        });
        ScrollIfNeeded();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _send.Content = busy ? "Stop" : "Send";
        _input.IsEnabled = !busy && CurrentProvider() != null;
    }

    private void ScrollIfNeeded()
    {
        if (_stickToBottom) _scroll.ScrollToEnd();
    }

    private static string FormatTokens(long? input, long? output)
    {
        if (input == null && output == null) return "";
        if (input != null && output != null) return $"{input} tokens in, {output} out";
        if (input != null) return $"{input} tokens in";
        return $"{output} tokens out";
    }

    private static string RoughSize(int chars) =>
        chars < 1000 ? $"{chars} characters" : $"{chars / 1000.0:0.#}k characters";

    private static void CollectText(Control control, StringBuilder sb)
    {
        switch (control)
        {
            case TextBlock tb:
                sb.AppendLine(tb.Text);
                break;
            case TextEditor ed:
                sb.AppendLine(ed.Document.Text);
                break;
            case Border { Child: { } child }:
                CollectText(child, sb);
                break;
            case Panel panel:
                foreach (var c in panel.Children) CollectText(c, sb);
                break;
            case Decorator { Child: { } child }:
                CollectText(child, sb);
                break;
        }
    }

    private static bool NeedsKey(SavedAiProvider p) =>
        p.Kind == AiProviderKind.Claude
        && string.IsNullOrEmpty(IdeServices.Secrets.Get(SecretNames.ForProvider(p.Id)));

    private static bool IsReady(SavedAiProvider p) =>
        p.Kind == AiProviderKind.Agent
            ? !string.IsNullOrWhiteSpace(p.Command)
            : !string.IsNullOrWhiteSpace(p.Model)
              && !NeedsKey(p)
              && (p.Kind == AiProviderKind.Claude || p.ToProvider().IsOllama || !string.IsNullOrWhiteSpace(p.BaseUrl));

    private void RefreshFolder()
    {
        string? path = _host.CurrentFilePath();
        _folder.Text = path == null
            ? "Working folder: save the file first."
            : "Working folder: " + Path.GetDirectoryName(path);
        _folder.IsVisible = CurrentProvider()?.Kind == AiProviderKind.Agent;
    }

    /// <summary>Shows a tool or message update from the agent.</summary>
    public void OnAgentUpdate(JsonObject update)
    {
        string? kind = update["sessionUpdate"]?.GetValue<string>();
        if (kind == "agent_message_chunk")
        {
            string? text = update["content"]?["text"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(text))
            {
                lock (_pendingLock) _pending.Append(text);
            }
            return;
        }
        if (kind is "tool_call" or "tool_call_update")
        {
            string title = update["title"]?.GetValue<string>()
                ?? update["status"]?.GetValue<string>()
                ?? "tool";
            AddNote(title);
        }
    }

    /// <summary>Asks the user to accept or reject an agent write.</summary>
    public async Task<bool> AskWriteAsync(string path, string content, CancellationToken cancellationToken)
    {
        string oldText = "";
        try { oldText = _host.Window().ReadAgentFile(path); } catch (Exception) { }
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Ui(() =>
        {
            _writeAnswer = tcs;
            var accept = new Button { Content = "Accept" };
            var reject = new Button { Content = "Reject" };
            accept.Click += (_, _) => { tcs.TrySetResult(true); };
            reject.Click += (_, _) => { tcs.TrySetResult(false); };
            _messages.Children.Add(new TextBlock { Text = "The agent wants to write " + path, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold });
            _messages.Children.Add(new TextBlock { Text = "Old text", Foreground = IdeTheme.Muted, FontSize = 12 });
            _messages.Children.Add(Selectable(oldText));
            _messages.Children.Add(new TextBlock { Text = "New text", Foreground = IdeTheme.Muted, FontSize = 12 });
            _messages.Children.Add(Selectable(content));
            _messages.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { accept, reject } });
            ScrollIfNeeded();
        });
        await using var reg = cancellationToken.Register(() => tcs.TrySetResult(false));
        bool ok = await tcs.Task;
        _writeAnswer = null;
        if (ok) await Ui(() => _host.Window().AcceptAgentWrite(path, content));
        return ok;
    }

    /// <summary>Shows the agent's permission options as buttons.</summary>
    public async Task<string?> AskPermissionAsync(string title, string detail, IReadOnlyList<AcpPermissionOption> options, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Ui(() =>
        {
            _permissionAnswer = tcs;
            _messages.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (detail.Length > 0)
                _messages.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, FontFamily = IdeTheme.Mono, FontSize = 12 });
            var row = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var option in options)
            {
                var b = new Button { Content = option.Name, Margin = new Thickness(0, 0, 6, 4) };
                string id = option.OptionId;
                b.Click += (_, _) => tcs.TrySetResult(id);
                row.Children.Add(b);
            }
            _messages.Children.Add(row);
            ScrollIfNeeded();
        });
        await using var reg = cancellationToken.Register(() => tcs.TrySetResult(null));
        string? chosen = await tcs.Task;
        _permissionAnswer = null;
        return chosen;
    }

    /// <summary>True when a choice button with this label is showing. Used by the tests.</summary>
    public bool HasChoice(string label)
    {
        foreach (var button in Buttons(_messages))
            if (button.IsEnabled && (button.Content as string) == label) return true;
        return false;
    }

    /// <summary>Clicks a permission or write button by its label. Used by the tests.</summary>
    public bool ClickChoice(string label)
    {
        foreach (var button in Buttons(_messages))
        {
            if (button.IsEnabled && (button.Content as string) == label)
            {
                button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                return true;
            }
        }
        return false;
    }

    private static IEnumerable<Button> Buttons(Control root)
    {
        if (root is Button b) yield return b;
        if (root is Panel panel)
            foreach (var child in panel.Children.OfType<Control>())
                foreach (var nested in Buttons(child)) yield return nested;
        if (root is Decorator { Child: Control inner })
            foreach (var nested in Buttons(inner)) yield return nested;
    }

    private void AnswerPending(bool cancelled)
    {
        if (!cancelled) return;
        _writeAnswer?.TrySetResult(false);
        _permissionAnswer?.TrySetResult(null);
        _runAnswer?.TrySetResult(false);
    }

    private async Task SendAgentAsync(SavedAiProvider saved, string question)
    {
        if (!await _host.EnsureSavedAsync()) return;
        string? path = _host.CurrentFilePath();
        if (path == null) return;
        string cwd = Path.GetDirectoryName(path)!;
        RefreshFolder();

        if (AgentCommand.IsNpx(saved.Command) && !_host.Settings.NpxDownloadAccepted)
        {
            bool ok = await _host.ConfirmAsync("Download a program?",
                "The first run of npx downloads a program. The IDE will not install anything else. Continue?");
            if (!ok) return;
            _host.Settings.NpxDownloadAccepted = true;
            _host.Settings.Save();
        }

        RefreshContextHints();
        var parts = new ChatContextParts(
            File: _sendFile.IsChecked == true && _sendFile.IsEnabled,
            Selection: _sendSelection.IsChecked == true && _sendSelection.IsEnabled,
            LastError: _sendError.IsChecked == true && _sendError.IsEnabled,
            Stacks: _sendStacks.IsChecked == true && _sendStacks.IsEnabled,
            UserWords: _sendWords.IsChecked == true && _sendWords.IsEnabled);
        string payload = ChatContextBuilder.WithQuestion(ChatContextBuilder.Build(_host.CollectContext(), parts), question);

        MaybeShowAgentPrivacy(saved);

        try
        {
            await EnsureAgentAsync(saved, cwd);
        }
        catch (Exception ex)
        {
            ShowAgentError(ex);
            return;
        }

        AddUser(question);
        _input.Text = "";
        BeginAssistant();
        SetBusy(true);
        _cts = new CancellationTokenSource();
        _flush.Start();
        try
        {
            string stop = await _agent!.PromptAsync(payload, _cts.Token);
            await Ui(() =>
            {
                FlushPending();
                FinishAssistant();
                if (stop is "cancelled") AddNote("The reply was cancelled.");
                else if (stop is "refusal") AddNote("The agent refused to continue.");
                else if (stop is "max_tokens") AddNote("The reply stopped because it reached the length limit.");
            });
        }
        catch (Exception ex)
        {
            await Ui(() =>
            {
                FlushPending();
                FinishAssistant();
                ShowAgentError(ex);
            });
        }
        finally
        {
            await Ui(() =>
            {
                _flush.Stop();
                FlushPending();
                FinishAssistant();
                SetBusy(false);
            });
            _cts.Dispose();
            _cts = null;
        }
    }

    private void MaybeShowAgentPrivacy(SavedAiProvider saved)
    {
        var seen = _host.Settings.ChatPrivacySeen;
        if (seen.Contains(saved.Id)) return;
        seen.Add(saved.Id);
        _host.Settings.Save();
        AddNote($"The ticked items will be sent to {saved.Name} on this PC. The agent may then send them on, according to its own rules.");
    }

    private async Task EnsureAgentAsync(SavedAiProvider saved, string cwd)
    {
        if (_agent != null && _sessionProviderId == saved.Id && _agentHost?.WorkingFolder == cwd) return;
        await ShutdownAgentAsync();
        _agentHost = new IdeAgentHost(_host.Window(), this) { WorkingFolder = cwd };
        Dictionary<string, string>? env = null;
        var preset = AcpPreset.All.FirstOrDefault(p => p.Id == saved.Id || saved.Name == p.Name);
        if (preset is { UsesAnthropicKey: true } || saved.Id.StartsWith("claude-agent", StringComparison.OrdinalIgnoreCase))
        {
            string? key = IdeServices.Secrets.Get(SecretNames.ForProvider(saved.Id))
                ?? IdeServices.Secrets.Get(SecretNames.ForProvider("claude"));
            if (!string.IsNullOrEmpty(key))
                env = new Dictionary<string, string> { ["ANTHROPIC_API_KEY"] = key };
        }

        if (IdeServices.ConnectAgent != null)
            _agent = await IdeServices.ConnectAgent(saved, cwd, env, _agentHost);
        else
        {
            var launch = AgentCommand.Resolve(saved.Command, saved.Arguments);
            var process = AgentCommand.Start(launch, cwd, env);
            _agent = new AcpClient(process.StandardOutput.BaseStream, process.StandardInput.BaseStream, _agentHost, process.StandardError.BaseStream, process);
            _agent.Start();
        }
        _agent.Crashed += message => Dispatcher.UIThread.Post(() => ShowCrash(message));
        await _agent.InitializeAsync();
        await _agent.StartSessionAsync(cwd);
        _sessionProviderId = saved.Id;
        _restart.IsVisible = false;
    }

    private async Task RestartAgentAsync()
    {
        await ShutdownAgentAsync();
        _restart.IsVisible = false;
        AddNote("The agent was restarted. Send again to start a new session.");
    }

    private async Task ShutdownAgentAsync()
    {
        AnswerPending(cancelled: true);
        if (_agent != null)
        {
            await _agent.DisposeAsync();
            _agent = null;
        }
        _sessionProviderId = null;
    }

    private void ShowCrash(string message)
    {
        AddNote(message);
        _restart.IsVisible = true;
        _agent = null;
    }

    private void ShowAgentError(Exception ex)
    {
        if (ex is AcpAuthRequiredException)
        {
            var preset = AcpPreset.All.FirstOrDefault(p => p.Id == CurrentProvider()?.Id);
            string login = string.IsNullOrWhiteSpace(preset?.LoginHint) ? "the agent's own login command" : preset!.LoginHint;
            AddNote($"Sign-in is needed. Sign in from a terminal with {login}, then press Restart.");
        }
        else if (ex is FileNotFoundException missing)
            AddNote(missing.Message);
        else
        {
            string tail = _agent?.StderrTail.Trim() ?? "";
            AddNote(ex.Message + (tail.Length == 0 ? "" : " " + tail));
        }
        _restart.IsVisible = true;
    }

    /// <summary>Colours a chat code block with the same Forth colours as the main editor.</summary>
    private sealed class ChatColorizer(Func<DictionarySnapshot> dictionary, string text) : DocumentColorizingTransformer
    {
        private readonly ClassifiedDocument _classified = SourceClassifier.Classify(text, dictionary());

        protected override void ColorizeLine(DocumentLine line)
        {
            var lines = _classified.Lines;
            int index = line.LineNumber - 1;
            if (index < 0 || index >= lines.Count) return;
            foreach (var span in lines[index])
            {
                int start = line.Offset + span.Start;
                int end = Math.Min(start + span.Length, line.EndOffset);
                if (start >= end) continue;
                var brush = IdeTheme.For(span.Kind);
                bool unknown = span.Kind == TokenKind.Unknown;
                ChangeLinePart(start, end, e =>
                {
                    e.TextRunProperties.SetForegroundBrush(brush);
                    if (unknown) e.TextRunProperties.SetTextDecorations(TextDecorations.Underline);
                });
            }
        }
    }
}

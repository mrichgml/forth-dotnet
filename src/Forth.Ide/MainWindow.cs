using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Forth.Ai;
using Forth.Runtime;
using Forth.Tools;

namespace Forth.Ide;

/// <summary>
/// The IDE window: dictionary on the left, editor tabs in the centre with the console
/// and memory view below, the stack viewer and AI chat on the right, and a status bar.
/// </summary>
public sealed class MainWindow : Window
{
    private readonly TabControl _tabs = new();
    private readonly ConsoleView _console = new();
    private readonly StackView _stacks = new();
    private readonly ChatView _chat;
    private readonly DictionaryView _dictionary = new();
    private readonly MemoryView _memory;
    private readonly BuildOutputView _buildOutput = new();
    private readonly BuildRunner _builder = new();
    private readonly TabControl _bottomTabs = new();
    private TabItem _buildTab = null!;
    private BuiltProgram? _lastBuild;
    private readonly IdeSettings _settings = IdeSettings.Load();
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _state = new() { Margin = new Thickness(8, 3), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Control> _debugButtons = new();
    private EngineHost _host;
    private EditorTab? _pausedTab;
    private PauseInfo? _pause;
    private RunResult? _lastError;
    private Grid? _rightColumn;
    private GridSplitter? _chatSplit;
    private double _rightWidthBeforeChat = 320;
    private bool _chatOpen;

    public MainWindow()
    {
        Title = "Forth for .NET";
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://forth-ide/Assets/forth-256.png")));
        Width = 1280;
        Height = 800;
        MinWidth = 800;
        MinHeight = 500;

        Resources["TabItemHeaderFontSize"] = 14.0;
        Resources["TabItemMinHeight"] = 32.0;
        _host = CreateHost();
        _memory = new MemoryView(ResolveAddress, () => CanReadEngine ? _host.Engine.VM : null);
        _chat = new ChatView(new ChatHost
        {
            Settings = _settings,
            CollectContext = CollectChatContext,
            Dictionary = () => _host.Dictionary,
            OpenSettings = OpenSettingsAsync,
            InsertCode = InsertChatCode,
            OpenCode = OpenChatCode,
            CurrentFilePath = () => CurrentTab?.Path,
            EnsureSavedAsync = EnsureSavedForAgentAsync,
            ConfirmAsync = ConfirmAsync,
            Window = () => this,
        });
        Closed += (_, _) => _ = _chat.CloseAgentAsync();

        Content = BuildLayout();
        if (_settings.ChatOpen) SetChatOpen(true);
        AddKeyBindings();

        _builder.Output += (line, _) => _buildOutput.AppendLine(line);
        _builder.RunningChanged += () => Dispatcher.UIThread.Post(UpdateState);
        _console.LineEntered += OnConsoleLine;
        _dictionary.WordActivated += GoTo;
        _dictionary.Show(_host.Dictionary);
        _console.Append("Forth for .NET. Type Forth in the box below, or open a file and press F5 to run it.\n");
        NewFile();
        UpdateState();
        _memory.Refresh();
    }

    // =====================================================================
    // Public surface (also used by the UI tests)
    // =====================================================================

    public EngineHost Host => _host;

    public ConsoleView Console => _console;

    public StackView Stacks => _stacks;

    /// <summary>The AI chat panel (under the stacks).</summary>
    public ChatView Chat => _chat;

    /// <summary>True when the AI chat panel is showing.</summary>
    public bool ChatOpen => _chatOpen;

    /// <summary>True when the chat panel is in the visual tree and visible.</summary>
    public bool ChatPanelVisible => _rightColumn?.Children.Count > 2 && _rightColumn.Children[2].IsVisible;

    /// <summary>The width of the right-hand column, in pixels.</summary>
    public double RightColumnWidth => RightColumn() is { } col
        ? (col.ActualWidth > 0 ? col.ActualWidth : col.Width.Value)
        : 320;

    /// <summary>True when the stack viewer is showing.</summary>
    public bool StacksVisible => _stacks.IsVisible && _stacks.Bounds.Height > 0;

    public DictionaryView Dictionary => _dictionary;

    public MemoryView Memory => _memory;

    public BuildOutputView BuildOutput => _buildOutput;

    public BuildRunner Builder => _builder;

    /// <summary>The settings (File → Settings), loaded at start-up.</summary>
    public IdeSettings Settings => _settings;

    /// <summary>The program the last successful build made, if any.</summary>
    public BuiltProgram? LastBuild => _lastBuild;

    public string StatusText => _status.Text ?? "";

    public EditorTab? CurrentTab => (_tabs.SelectedItem as TabItem)?.Tag as EditorTab;

    public IEnumerable<EditorTab> Tabs => _tabs.Items.OfType<TabItem>().Select(t => (EditorTab)t.Tag!);

    /// <summary>The last pause, while paused.</summary>
    public PauseInfo? Pause => _pause;

    // =====================================================================
    // Layout
    // =====================================================================

    private Control BuildLayout()
    {
        var root = new DockPanel();

        var menu = BuildMenu();
        DockPanel.SetDock(menu, Dock.Top);
        root.Children.Add(menu);

        var toolbar = BuildToolbar();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);

        var statusBar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#007ACC")),
            Child = new DockPanel { Children = { _state, _status } },
        };
        DockPanel.SetDock(_state, Dock.Left);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        root.Children.Add(statusBar);

        var bottomTabs = _bottomTabs;
        _buildTab = new TabItem { Header = "Build", Content = _buildOutput };
        bottomTabs.Items.Add(new TabItem { Header = "Console", Content = _console });
        bottomTabs.Items.Add(new TabItem { Header = "Memory", Content = _memory });
        bottomTabs.Items.Add(_buildTab);
        bottomTabs.SelectionChanged += (_, _) => _memory.Refresh();

        var centre = new Grid { RowDefinitions = new RowDefinitions("3*,Auto,2*") };
        Grid.SetRow(_tabs, 0);
        var hsplit = new GridSplitter { Height = 5, ResizeDirection = GridResizeDirection.Rows, Background = Brushes.Transparent };
        Grid.SetRow(hsplit, 1);
        Grid.SetRow(bottomTabs, 2);
        centre.Children.Add(_tabs);
        centre.Children.Add(hsplit);
        centre.Children.Add(bottomTabs);

        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("240,Auto,*,Auto,320") };
        var left = Panel("Dictionary", _dictionary);
        _rightColumn = new Grid { RowDefinitions = new RowDefinitions("*,Auto,0") };
        var stacksPanel = Panel("Stacks", _stacks);
        _chatSplit = new GridSplitter { Height = 5, ResizeDirection = GridResizeDirection.Rows, Background = Brushes.Transparent, IsVisible = false };
        var chatPanel = Panel("AI chat", _chat);
        chatPanel.IsVisible = false;
        Grid.SetRow(stacksPanel, 0);
        Grid.SetRow(_chatSplit, 1);
        Grid.SetRow(chatPanel, 2);
        _rightColumn.Children.Add(stacksPanel);
        _rightColumn.Children.Add(_chatSplit);
        _rightColumn.Children.Add(chatPanel);
        var right = _rightColumn;
        var s1 = new GridSplitter { Width = 5, ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent };
        var s2 = new GridSplitter { Width = 5, ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(s1, 1);
        Grid.SetColumn(centre, 2);
        Grid.SetColumn(s2, 3);
        Grid.SetColumn(right, 4);
        main.Children.Add(left);
        main.Children.Add(s1);
        main.Children.Add(centre);
        main.Children.Add(s2);
        main.Children.Add(right);
        root.Children.Add(main);

        _tabs.SelectionChanged += (_, _) =>
        {
            _chat.RefreshContextHints();
            UpdateState();
        };
        return root;
    }

    private static Control Panel(string title, Control content)
    {
        var header = new TextBlock
        {
            Text = title.ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = IdeTheme.Muted,
            Margin = new Thickness(8, 6, 8, 2),
        };
        var dock = new DockPanel { Background = new SolidColorBrush(Color.Parse("#1E1E1E")) };
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        dock.Children.Add(content);
        return dock;
    }

    private Menu BuildMenu()
    {
        MenuItem Item(string header, Action run, string? gesture = null)
        {
            var m = new MenuItem { Header = header, Command = new RelayCommand(run) };
            if (gesture != null) m.InputGesture = KeyGesture.Parse(gesture);
            return m;
        }
        return new Menu
        {
            Items =
            {
                new MenuItem
                {
                    Header = "_File",
                    Items =
                    {
                        Item("_New", () => NewFile(), "Ctrl+N"),
                        Item("_Open…", () => _ = OpenAsync(), "Ctrl+O"),
                        Item("_Save", () => _ = SaveAsync(false), "Ctrl+S"),
                        Item("Save _As…", () => _ = SaveAsync(true), "Ctrl+Shift+S"),
                        Item("_Close tab", CloseTab, "Ctrl+W"),
                        new Separator(),
                        Item("Se_ttings…", () => Fire(OpenSettingsAsync), "Ctrl+OemComma"),
                        new Separator(),
                        Item("E_xit", Close),
                    },
                },
                new MenuItem
                {
                    Header = "_Navigate",
                    Items =
                    {
                        Item("_Go to definition", () => GoToDefinitionAtCaret(), "F12"),
                        Item("Navigate _back", () => NavigateBack(), "Ctrl+OemMinus"),
                        Item("Navigate _forward", () => NavigateForward(), "Ctrl+Shift+OemMinus"),
                    },
                },
                new MenuItem
                {
                    Header = "_Run",
                    Items =
                    {
                        Item("_Run file / Continue", RunOrContinue, "F5"),
                        Item("Run _selection or line", RunSelection, "Ctrl+Enter"),
                        Item("S_top", Stop, "Shift+F5"),
                        Item("_Pause", () => _host.Debugger.Pause(), "Ctrl+Pause"),
                        new Separator(),
                        Item("Step _over", () => Step(d => d.StepOver()), "F10"),
                        Item("Step _into", () => Step(d => d.StepInto()), "F11"),
                        Item("Step o_ut", () => Step(d => d.StepOut()), "Shift+F11"),
                        Item("Toggle _breakpoint", ToggleBreakpointAtCaret, "F9"),
                        Item("Break on _word at caret", ToggleWordBreakpoint, "Ctrl+F9"),
                        new Separator(),
                        Item("Reset _engine", ResetEngine),
                        Item("_Clear console", _console.Clear),
                    },
                },
                new MenuItem
                {
                    Header = "_Build",
                    Items =
                    {
                        Item("Build _IL assembly", () => Fire(() => BuildAsync(native: false)), "Ctrl+Shift+B"),
                        Item("Build _native executable", () => Fire(() => BuildAsync(native: true)), "Ctrl+Alt+B"),
                        Item("_Run last build", () => Fire(() => RunLastBuildAsync()), "Ctrl+F5"),
                        new Separator(),
                        Item("_Compare speed: interpreted, IL and native", () => Fire(() => CompareAsync())),
                        new Separator(),
                        Item("C_ancel build", CancelBuild),
                        Item("_Open build folder", () => Fire(() => OpenBuildFolderAsync())),
                    },
                },
                new MenuItem
                {
                    Header = "_View",
                    Items =
                    {
                        Item("_AI chat", ToggleChat, "Ctrl+Shift+A"),
                    },
                },
                new MenuItem
                {
                    Header = "_Help",
                    Items =
                    {
                        Item("Help on word at caret", ShowHelpAtCaret, "F1"),
                    },
                },
            },
        };
    }

    private Control BuildToolbar()
    {
        Button B(string text, string tip, Action run, bool debugOnly = false)
        {
            var b = new Button { Content = text, Padding = new Thickness(10, 3), Command = new RelayCommand(run) };
            ToolTip.SetTip(b, tip);
            if (debugOnly) _debugButtons.Add(b);
            return b;
        }
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(6, 4),
            Children =
            {
                B("▶ Run", "Run the file (F5); continue when paused", RunOrContinue),
                B("■ Stop", "Stop the program (Shift+F5)", Stop),
                B("Step over", "Run the next word as one step (F10)", () => Step(d => d.StepOver()), true),
                B("Step into", "Go into the next word (F11)", () => Step(d => d.StepInto()), true),
                B("Step out", "Run until this word returns (Shift+F11)", () => Step(d => d.StepOut()), true),
                B("● Breakpoint", "Toggle a breakpoint on this line (F9)", ToggleBreakpointAtCaret),
                new Border { Width = 12 },
                B("Build IL", "Compile the file to a .NET assembly in build/il (Ctrl+Shift+B)", () => Fire(() => BuildAsync(native: false))),
                B("Build native", "Compile the file to a native executable in build/native (Ctrl+Alt+B)", () => Fire(() => BuildAsync(native: true))),
                B("Run build", "Run the program the last build made (Ctrl+F5)", () => Fire(() => RunLastBuildAsync())),
                B("Compare speed", "Run MAIN interpreted, as IL and as native code, and compare the timings", () => Fire(() => CompareAsync())),
                new Border { Width = 12 },
                B("AI chat", "Show or hide the AI chat panel (Ctrl+Shift+A)", ToggleChat),
            },
        };
    }

    private void AddKeyBindings()
    {
        void Bind(string gesture, Action run) =>
            KeyBindings.Add(new KeyBinding { Gesture = KeyGesture.Parse(gesture), Command = new RelayCommand(run) });
        Bind("F5", RunOrContinue);
        Bind("Shift+F5", Stop);
        Bind("F9", ToggleBreakpointAtCaret);
        Bind("Ctrl+F9", ToggleWordBreakpoint);
        Bind("F10", () => Step(d => d.StepOver()));
        Bind("F11", () => Step(d => d.StepInto()));
        Bind("Shift+F11", () => Step(d => d.StepOut()));
        Bind("Ctrl+Enter", RunSelection);
        Bind("Ctrl+N", () => NewFile());
        Bind("Ctrl+O", () => _ = OpenAsync());
        Bind("Ctrl+S", () => _ = SaveAsync(false));
        Bind("Ctrl+Shift+S", () => _ = SaveAsync(true));
        Bind("Ctrl+W", CloseTab);
        Bind("F1", ShowHelpAtCaret);
        Bind("F12", () => GoToDefinitionAtCaret());
        Bind("Ctrl+OemMinus", () => NavigateBack());
        Bind("Alt+Left", () => NavigateBack());
        Bind("Ctrl+Shift+OemMinus", () => NavigateForward());
        Bind("Alt+Right", () => NavigateForward());
        Bind("Ctrl+OemComma", () => Fire(OpenSettingsAsync));
        Bind("Ctrl+Shift+B", () => Fire(() => BuildAsync(native: false)));
        Bind("Ctrl+Alt+B", () => Fire(() => BuildAsync(native: true)));
        Bind("Ctrl+F5", () => Fire(() => RunLastBuildAsync()));
        Bind("Ctrl+Shift+A", ToggleChat);
    }

    // =====================================================================
    // Engine
    // =====================================================================

    private EngineHost CreateHost()
    {
        var host = new EngineHost(debugHooks: true);
        host.Output += _console.Append;
        host.InputRequested += () => Dispatcher.UIThread.Post(UpdateState);
        host.Debugger.Paused += p => Dispatcher.UIThread.Post(() => OnPaused(p));
        host.Debugger.Resumed += () => Dispatcher.UIThread.Post(OnResumed);
        return host;
    }

    private bool CanReadEngine => !_host.IsRunning || _host.Debugger.IsPaused;

    private void ResetEngine()
    {
        if (_host.IsRunning) Stop();
        var old = _host;
        _host = CreateHost();
        old.Dispose();
        _console.Append("\n[engine reset]\n");
        AfterRun(null);
    }

    /// <summary>Runs the current file (or continues when paused).</summary>
    public void RunOrContinue()
    {
        if (_host.Debugger.IsPaused)
        {
            Step(d => d.Continue());
            return;
        }
        if (_host.IsRunning || CurrentTab is not { } tab) return;
        SyncBreakpoints();
        _console.Append($"\n— running {tab.Title.TrimEnd(' ', '•')} —\n");
        _ = Track(_host.RunTextAsync(tab.Text, tab.SourcePath));
    }

    /// <summary>Runs the selected text, or the caret's line, in the REPL.</summary>
    public void RunSelection()
    {
        if (_host.IsRunning || CurrentTab is not { } tab) return;
        var ed = tab.Editor;
        string text = ed.SelectionLength > 0 ? ed.SelectedText : ed.Document.GetText(ed.Document.GetLineByOffset(ed.CaretOffset));
        if (string.IsNullOrWhiteSpace(text)) return;
        _console.Append(text.TrimEnd() + "\n");
        _ = Track(_host.RunTextAsync(text, tab.SourcePath));
    }

    private void OnConsoleLine(string line)
    {
        if (_host.IsWaitingForInput)
        {
            _console.Append(line + "\n");
            _host.ProvideInput(line);
            return;
        }
        if (_host.IsRunning)
        {
            _status.Text = "A program is running. Stop it (Shift+F5) or wait for it to finish.";
            return;
        }
        _console.Append(line + " ");
        _ = Track(_host.InterpretLineAsync(line));
    }

    /// <summary>Runs a REPL line and waits for it (used by tests).</summary>
    public Task<RunResult> InterpretAsync(string line)
    {
        _console.Append(line + " ");
        return Track(_host.InterpretLineAsync(line));
    }

    /// <summary>Runs the current tab and waits for it (used by tests).</summary>
    public Task<RunResult> RunCurrentAsync()
    {
        SyncBreakpoints();
        var tab = CurrentTab!;
        return Track(_host.RunTextAsync(tab.Text, tab.SourcePath));
    }

    private async Task<RunResult> Track(Task<RunResult> run)
    {
        UpdateState();
        var r = await run;
        AfterRun(r);
        return r;
    }

    private void AfterRun(RunResult? r)
    {
        ClearPause();
        if (r != null)
        {
            if (r.Ok)
            {
                _console.Append(" ok\n");
                _status.Text = $"Done in {r.Elapsed.TotalMilliseconds:0} ms";
            }
            else
            {
                string where = r.Location != null ? $" at {r.Location}" : "";
                _console.Append($"\nError{where}: {r.Error}\n");
                if (r.ErrorLine != null) _console.Append($"  in: {r.ErrorLine.Trim()}\n");
                _status.Text = $"Error{where}: {r.Error}";
                ShowErrorLocation(r.Location);
            }
            if (r.Bye) _status.Text = "The program ran BYE. The engine keeps running in the IDE.";
            if (r.Ok) _lastError = null;
            else _lastError = r;
        }
        _stacks.Show(_host.Stacks);
        _dictionary.Show(_host.Dictionary);
        foreach (var t in Tabs) t.Reclassify();
        _memory.Refresh();
        _chat.RefreshContextHints();
        UpdateState();
    }

    private void ShowErrorLocation(string? location)
    {
        if (location == null) return;
        int colon = location.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(location[(colon + 1)..], out int line)) return;
        var tab = FindTab(location[..colon]);
        if (tab == null) return;
        Select(tab);
        tab.Editor.ScrollTo(line, 1);
        tab.Editor.TextArea.Caret.Line = line;
    }

    private void Stop()
    {
        if (!_host.IsRunning) return;
        _host.Stop();
        _status.Text = "Stopping…";
    }

    private void Step(Action<ForthDebugger> action)
    {
        if (!_host.Debugger.IsPaused) return;
        action(_host.Debugger);
    }

    private void OnPaused(PauseInfo p)
    {
        ClearPause();
        _pause = p;
        _stacks.Show(p.Stacks);
        _memory.Refresh();
        string word = p.Location.Word.Length > 0 ? $"in {p.Location.Word}" : "at top level";
        _status.Text = $"Paused ({p.Reason}) {word} before '{p.Location.Token}'" +
            (p.Location.Line > 0 ? $", line {p.Location.Line}" : "") +
            $", depth {p.Depth}.  F5 continue · F10 step over · F11 step into · Shift+F11 step out";
        if (p.Location.File != null && p.Location.Line > 0)
        {
            var tab = FindTab(p.Location.File) ?? (File.Exists(p.Location.File) ? OpenFile(p.Location.File) : null);
            if (tab != null)
            {
                Select(tab);
                tab.SetExecLine(p.Location.Line, p.Location.Column);
                _pausedTab = tab;
            }
        }
        _chat.RefreshContextHints();
        UpdateState();
    }

    private void OnResumed()
    {
        ClearPause();
        _chat.RefreshContextHints();
        UpdateState();
    }

    private void ClearPause()
    {
        _pause = null;
        _pausedTab?.SetExecLine(0);
        _pausedTab = null;
    }

    private void UpdateState()
    {
        bool paused = _host.Debugger.IsPaused;
        bool running = _host.IsRunning;
        _state.Text = _builder.IsRunning ? "BUILDING" : paused ? "PAUSED" : _host.IsWaitingForInput ? "WAITING FOR INPUT" : running ? "RUNNING" : "READY";
        _console.SetPrompt(_host.IsWaitingForInput ? "input>" : running ? "…" : "ok>");
        foreach (var b in _debugButtons) b.IsEnabled = paused;
        Title = CurrentTab is { } t ? $"{t.Title} — Forth for .NET" : "Forth for .NET";
    }

    private void SyncBreakpoints()
    {
        foreach (var t in Tabs) _host.Debugger.SetLineBreakpoints(t.SourcePath, t.Breakpoints);
    }

    private long? ResolveAddress(string s)
    {
        if (SourceClassifier.IsNumber(s, _host.Stacks.Base) && _host.Engine.TryParseNumber(s, out Int128 v, out _)) return (long)v;
        if (!CanReadEngine) return null;
        var w = _host.Engine.Find(s);
        return w != null && w.Body > 0 ? w.Body : null;
    }

    // =====================================================================
    // Build
    // =====================================================================

    /// <summary>The build folder for a source file: build/ beside it.</summary>
    public static string BuildFolder(string sourcePath) =>
        Path.Combine(Path.GetDirectoryName(sourcePath) ?? ".", "build");

    /// <summary>
    /// Where a build of <paramref name="sourcePath"/> goes. With a build folder set in
    /// Settings: &lt;that folder&gt;/&lt;name&gt;/il or native. Otherwise build/il or build/native
    /// beside the file, or, when that cannot be written (a file in Program Files, say), the
    /// same folders under Documents/Forth builds/&lt;name&gt;.
    /// </summary>
    public static string OutputFolder(string sourcePath, string kind, string? buildFolder = null)
    {
        if (!string.IsNullOrWhiteSpace(buildFolder))
        {
            string chosen = Path.Combine(buildFolder, Path.GetFileNameWithoutExtension(sourcePath), kind);
            Directory.CreateDirectory(chosen);
            return chosen;
        }
        string dir = Path.Combine(BuildFolder(sourcePath), kind);
        if (CanWrite(dir)) return dir;
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(docs)) docs = Path.GetTempPath();
        dir = Path.Combine(docs, "Forth builds", Path.GetFileNameWithoutExtension(sourcePath), kind);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Starts a Build menu command from a button or key. Anything that goes wrong is shown
    /// in the Build tab and the status bar, never silently dropped.
    /// </summary>
    private async void Fire(Func<Task> command)
    {
        try
        {
            await command();
        }
        catch (Exception ex)
        {
            Tell($"Something went wrong: {ex.Message}");
            _buildOutput.AppendLine(ex.ToString());
            UpdateState();
        }
    }

    /// <summary>Shows a message in the status bar and in the Build tab (and switches to it).</summary>
    private void Tell(string message)
    {
        _status.Text = message;
        _buildOutput.AppendLine(message);
        _bottomTabs.SelectedItem = _buildTab;
    }

    /// <summary>Saves the current tab (asking for a name if it has none) and returns its path.</summary>
    private async Task<string?> SavedSourceAsync()
    {
        if (CurrentTab is not { } tab) return null;
        if (tab.Path == null) await SaveAsync(true);
        else if (tab.IsDirty) tab.Save(tab.Path);
        if (tab.Path == null) Tell("Save the file first: a build compiles the saved file.");
        return tab.Path;
    }

    private static bool DefinesMain(EditorTab tab) =>
        tab.Classified.Definitions.Any(d => d.Name.Equals("MAIN", StringComparison.OrdinalIgnoreCase));

    private bool StartBuild(string what)
    {
        if (_builder.IsRunning)
        {
            Tell("A build is already running. Cancel it from the Build menu, or wait for it to finish.");
            return false;
        }
        _buildOutput.Clear();
        _bottomTabs.SelectedItem = _buildTab;
        _status.Text = what + "…";
        UpdateState();
        return true;
    }

    /// <summary>
    /// Compiles the current file with <c>forth build</c>: to a .NET assembly in build/il
    /// (a runnable program if the file defines MAIN, otherwise a library), or to a
    /// native executable in build/native. Returns true if the build worked.
    /// </summary>
    public async Task<bool> BuildAsync(bool native)
    {
        if (_builder.IsRunning)
        {
            StartBuild("");
            return false;
        }
        if (await SavedSourceAsync() is not { } source) return false;
        var tab = CurrentTab!;
        bool hasMain = DefinesMain(tab);
        if (native && !hasMain)
        {
            Tell("A native executable starts by running MAIN. Define a word called MAIN first.");
            return false;
        }
        string name = Path.GetFileNameWithoutExtension(source);
        string outDir = OutputFolder(source, native ? "native" : "il", _settings.BuildFolder);
        var args = new List<string> { "build", source };
        string output;
        if (native)
        {
            output = Path.Combine(outDir, name + (OperatingSystem.IsWindows() ? ".exe" : ""));
            args.AddRange(["--native", "-o", Path.Combine(outDir, name)]);
        }
        else
        {
            output = Path.Combine(outDir, name + ".dll");
            args.AddRange(["-o", output]);
            if (hasMain) args.Add("--exe");
        }

        string kind = native ? "native executable" : hasMain ? "IL program" : "IL library";
        if (!StartBuild($"Building {name} as a {kind}")) return false;
        _buildOutput.AppendLine($"— building {Path.GetFileName(source)} as a {kind} —");
        _buildOutput.AppendLine($"Output: {output}");
        if (native) _buildOutput.AppendLine("Native AOT compilation takes a minute or so, and needs the .NET SDK and a C linker.");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int code = await _builder.RunForthAsync(args, Path.GetDirectoryName(source)!);
        sw.Stop();
        bool ok = code == 0 && File.Exists(output);
        if (ok)
        {
            _lastBuild = new BuiltProgram(output, native, Runnable: native || hasMain);
            _buildOutput.AppendLine($"— build succeeded in {sw.Elapsed.TotalSeconds:0.0} s —");
            _status.Text = $"Built {output}" + (_lastBuild.Runnable ? ".  Ctrl+F5 runs it." : "");
        }
        else
        {
            _buildOutput.AppendLine($"— build failed (exit code {code}) —");
            _status.Text = "Build failed. See the Build tab.";
            await Task.Delay(50); // let the last lines reach the view
            ShowErrorLocation(FirstErrorLocation(_buildOutput.Text));
        }
        UpdateState();
        return ok;
    }

    /// <summary>The first "file:line: error" location in build output, if any.</summary>
    public static string? FirstErrorLocation(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, @"^(?<loc>.+:\d+): error");
            if (m.Success) return m.Groups["loc"].Value;
        }
        return null;
    }

    /// <summary>Runs the program the last build made, showing its output in the Build tab.</summary>
    public async Task<int> RunLastBuildAsync()
    {
        if (_lastBuild is not { } b || !File.Exists(b.Path))
        {
            Tell("Nothing to run yet. Build the file first (Build IL or Build native).");
            return -1;
        }
        if (!b.Runnable)
        {
            Tell("The last build made a library (the file has no MAIN), so there is nothing to run.");
            return -1;
        }
        if (!StartBuild($"Running {Path.GetFileName(b.Path)}")) return -1;
        _buildOutput.AppendLine($"— running {b.Path} —");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int code = b.Native
            ? await _builder.RunAsync(b.Path, [], Path.GetDirectoryName(b.Path)!)
            : await _builder.RunAsync(BuildRunner.DotnetHost(), [b.Path], Path.GetDirectoryName(b.Path)!);
        sw.Stop();
        _buildOutput.AppendLine($"— exit code {code}, {sw.Elapsed.TotalMilliseconds:0} ms —");
        _status.Text = $"{Path.GetFileName(b.Path)} finished with exit code {code} in {sw.Elapsed.TotalMilliseconds:0} ms";
        UpdateState();
        return code;
    }

    /// <summary>Runs <c>forth compare</c> on the current file: MAIN interpreted, as IL and as native code.</summary>
    public async Task<int> CompareAsync(bool includeNative = true)
    {
        if (_builder.IsRunning)
        {
            StartBuild("");
            return -1;
        }
        if (await SavedSourceAsync() is not { } source) return -1;
        if (!DefinesMain(CurrentTab!))
        {
            Tell("Compare speed runs MAIN. Define a word called MAIN first (see examples/benchmark.fs).");
            return -1;
        }
        if (!StartBuild($"Comparing {Path.GetFileName(source)}")) return -1;
        _buildOutput.AppendLine($"— comparing {Path.GetFileName(source)}: interpreted, IL and native —");
        _buildOutput.AppendLine("This runs MAIN four ways and builds a native executable, so it takes a minute or two.");
        var args = new List<string> { "compare", source };
        if (!includeNative) args.Add("--no-native");
        int code = await _builder.RunForthAsync(args, Path.GetDirectoryName(source)!);
        Tell(code == 0 ? "Comparison finished: the table is at the end of the Build tab." : "The comparison failed. See the Build tab.");
        UpdateState();
        return code;
    }

    private void CancelBuild()
    {
        if (!_builder.IsRunning) return;
        _builder.Cancel();
        _status.Text = "Build cancelled";
    }

    private async Task OpenBuildFolderAsync()
    {
        string? dir = _lastBuild != null ? Path.GetDirectoryName(_lastBuild.Path)
            : CurrentTab?.Path is { } p
                ? string.IsNullOrWhiteSpace(_settings.BuildFolder) ? BuildFolder(p) : Path.Combine(_settings.BuildFolder, Path.GetFileNameWithoutExtension(p))
                : null;
        if (dir == null || !Directory.Exists(dir))
        {
            Tell("There is no build folder yet. Build the file first.");
            return;
        }
        await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir));
    }

    // =====================================================================
    // Files and tabs
    // =====================================================================

    public EditorTab NewFile() => AddTab(new EditorTab(null, "\\ New Forth file\n\n", () => _host.Dictionary));

    public EditorTab OpenFile(string path)
    {
        path = Path.GetFullPath(path);
        var existing = FindTab(path);
        if (existing != null)
        {
            Select(existing);
            return existing;
        }
        // Replace an untouched new tab.
        if (Tabs.Count() == 1 && CurrentTab is { Path: null, IsDirty: false } blank) RemoveTab(blank);
        return AddTab(new EditorTab(path, File.ReadAllText(path), () => _host.Dictionary));
    }

    private EditorTab AddTab(EditorTab tab)
    {
        var header = new TextBlock { Text = tab.Title };
        var item = new TabItem { Header = header, Content = tab.Editor, Tag = tab };
        tab.DirtyChanged += () =>
        {
            header.Text = tab.Title;
            UpdateState();
        };
        tab.BreakpointsChanged += () => _host.Debugger.SetLineBreakpoints(tab.SourcePath, tab.Breakpoints);
        AttachHover(tab);
        AttachEditorCommands(tab);
        WatchTab(tab);
        _tabs.Items.Add(item);
        _tabs.SelectedItem = item;
        return tab;
    }

    private void RemoveTab(EditorTab tab)
    {
        var item = _tabs.Items.OfType<TabItem>().FirstOrDefault(i => i.Tag == tab);
        if (item != null) _tabs.Items.Remove(item);
    }

    private void CloseTab()
    {
        if (CurrentTab is { } tab)
        {
            RemoveTab(tab);
            if (!Tabs.Any()) NewFile();
        }
    }

    private EditorTab? FindTab(string path)
    {
        string full = Path.GetFullPath(path);
        return Tabs.FirstOrDefault(t => string.Equals(t.SourcePath, full,
            OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
    }

    private void Select(EditorTab tab) =>
        _tabs.SelectedItem = _tabs.Items.OfType<TabItem>().First(i => i.Tag == tab);

    private static readonly FilePickerFileType ForthFiles = new("Forth source") { Patterns = ["*.fs", "*.fth", "*.4th", "*.f", "*.fr"] };

    private async Task OpenAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Forth file",
            AllowMultiple = true,
            SuggestedStartLocation = await StartFolderAsync(),
            FileTypeFilter = [ForthFiles, FilePickerFileTypes.All],
        });
        foreach (var f in files)
            if (f.TryGetLocalPath() is { } p) OpenFile(p);
    }

    /// <summary>The folder Open and Save As start in (File → Settings).</summary>
    private async Task<IStorageFolder?> StartFolderAsync()
    {
        string dir = _settings.EffectiveProjectsFolder;
        try
        {
            Directory.CreateDirectory(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return await StorageProvider.TryGetFolderFromPathAsync(dir);
    }

    /// <summary>File → Settings: edit the default folders, and save them for next time.</summary>
    public async Task OpenSettingsAsync()
    {
        if (await new SettingsWindow(_settings, IdeServices.Secrets).ShowDialog<bool>(this))
        {
            _settings.Save();
            _chat.ReloadProviders();
            _status.Text = IdeServices.Secrets.PersistsAfterClose
                ? $"Settings saved to {IdeSettings.FilePath}"
                : $"Settings saved to {IdeSettings.FilePath}. Keys are kept only until the IDE closes.";
        }
    }

    /// <summary>Shows or hides the AI chat panel.</summary>
    public void ToggleChat() => SetChatOpen(!_chatOpen);

    /// <summary>Opens or closes the AI chat panel and remembers the choice.</summary>
    public void SetChatOpen(bool open)
    {
        if (_rightColumn == null || _chatSplit == null) return;
        var chatPanel = (Control)_rightColumn.Children[2];
        if (open == _chatOpen && chatPanel.IsVisible == open) return;

        if (open)
        {
            var col = RightColumn();
            if (col == null) return;
            double width = col.ActualWidth > 0 ? col.ActualWidth : col.Width.Value;
            _rightWidthBeforeChat = width > 0 ? width : 320;
            if (width < 400) col.Width = new GridLength(400);
            _rightColumn.RowDefinitions = new RowDefinitions("*,Auto,*");
            _chatSplit.IsVisible = true;
            chatPanel.IsVisible = true;
            _chat.ReloadProviders();
            _chat.RefreshContextHints();
        }
        else
        {
            if (RightColumn() is { } col) col.Width = new GridLength(_rightWidthBeforeChat);
            _rightColumn.RowDefinitions = new RowDefinitions("*,Auto,0");
            _chatSplit.IsVisible = false;
            chatPanel.IsVisible = false;
            _ = _chat.CloseAgentAsync();
        }
        _chatOpen = open;
        _settings.ChatOpen = open;
        _settings.Save();
    }

    private ColumnDefinition? RightColumn() =>
        _rightColumn?.Parent is Grid main && main.ColumnDefinitions.Count > 4 ? main.ColumnDefinitions[4] : null;

    private ChatContext CollectChatContext()
    {
        var tab = CurrentTab;
        string? fileText = tab?.Editor.Document.Text;
        string? fileName = tab == null ? null : (tab.Path != null ? Path.GetFileName(tab.Path) : tab.Title.TrimEnd(' ', '•'));
        int caret = tab?.Editor.CaretOffset ?? 0;
        string? selection = tab is { Editor.SelectionLength: > 0 } ? tab.Editor.SelectedText : null;
        int selLine = 1;
        if (tab != null && tab.Editor.SelectionLength > 0)
            selLine = tab.Editor.Document.GetLineByOffset(tab.Editor.SelectionStart).LineNumber;

        var stacks = _pause?.Stacks ?? _host.Stacks;
        var words = _host.Dictionary.Words
            .Where(w => !string.IsNullOrEmpty(w.File))
            .Select(w => new ChatWord(w.Name, w.Effect))
            .ToList();

        return new ChatContext(
            fileName, fileText, caret, selection, selLine,
            _lastError?.Error, _lastError?.Location,
            stacks.Data.Select(i => i.Text).ToList(),
            stacks.Floats.Select(i => i.Text).ToList(),
            stacks.Return.Select(i => i.Text).ToList(),
            words);
    }

    private void InsertChatCode(string code)
    {
        CurrentTab?.InsertAtCaret(code);
    }

    private void OpenChatCode(string code)
    {
        var tab = NewFile();
        tab.Editor.Document.Text = code;
    }

    private async Task SaveAsync(bool saveAs)
    {
        if (CurrentTab is not { } tab) return;
        string? path = tab.Path;
        if (path == null || saveAs)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Forth file",
                SuggestedFileName = Path.GetFileName(tab.SourcePath),
                DefaultExtension = "fs",
                SuggestedStartLocation = tab.Path != null ? await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(tab.Path)!) : await StartFolderAsync(),
                FileTypeChoices = [ForthFiles],
            });
            path = file?.TryGetLocalPath();
            if (path == null) return;
        }
        _ownSaves.Add(Path.GetFullPath(path));
        tab.Save(path);
        _status.Text = $"Saved {path}";
        SyncBreakpoints();
        WatchTab(tab);
    }

    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _ownSaves = new(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

    /// <summary>When set, disk-change prompts use this instead of a dialog. Used by the tests.</summary>
    public bool? DiskReloadChoice { get; set; }

    private void WatchTab(EditorTab tab)
    {
        if (tab.Path == null) return;
        string path = Path.GetFullPath(tab.Path);
        if (_watchers.ContainsKey(path)) return;
        string? dir = Path.GetDirectoryName(path);
        if (dir == null || !Directory.Exists(dir)) return;
        var watcher = new FileSystemWatcher(dir, Path.GetFileName(path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true,
        };
        watcher.Changed += (_, _) => Dispatcher.UIThread.Post(() => _ = OnDiskChangedAsync(path));
        watcher.Created += (_, _) => Dispatcher.UIThread.Post(() => _ = OnDiskChangedAsync(path));
        watcher.Renamed += (_, _) => Dispatcher.UIThread.Post(() => _ = OnDiskChangedAsync(path));
        _watchers[path] = watcher;
    }

    /// <summary>Handles a file change on disk. The IDE's own saves are ignored.</summary>
    public async Task OnDiskChangedAsync(string path)
    {
        path = Path.GetFullPath(path);
        await Task.Delay(80);
        if (_ownSaves.Remove(path)) return;
        var tab = FindTab(path);
        if (tab == null || !File.Exists(path)) return;
        string disk;
        try { disk = await File.ReadAllTextAsync(path); }
        catch (IOException) { return; }
        if (disk == tab.Text) return;
        if (!tab.IsDirty)
        {
            tab.ReloadFromDisk();
            _status.Text = $"{Path.GetFileName(path)} changed on disk and was reloaded.";
            _chat.Note($"{Path.GetFileName(path)} changed on disk and was reloaded.");
            return;
        }
        bool load = DiskReloadChoice ?? await ConfirmAsync("File changed on disk",
            $"{Path.GetFileName(path)} changed on disk and this tab has unsaved changes. Load the new version? Choose No to keep your edits.");
        if (load) tab.ReloadFromDisk();
    }

    /// <summary>Reads a file for an agent, using the open tab when that file is open.</summary>
    public string ReadAgentFile(string path)
    {
        path = Path.GetFullPath(path);
        var tab = FindTab(path);
        if (tab != null) return tab.Text;
        if (!File.Exists(path)) throw new FileNotFoundException("File not found", path);
        return File.ReadAllText(path);
    }

    /// <summary>Applies an accepted agent write as one undo step and saves the file.</summary>
    public void AcceptAgentWrite(string path, string content)
    {
        path = Path.GetFullPath(path);
        var tab = FindTab(path);
        if (tab == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            _ownSaves.Add(path);
            File.WriteAllText(path, content);
            tab = OpenFile(path);
            return;
        }
        tab.ReplaceAll(content);
        _ownSaves.Add(path);
        tab.Save();
    }

    private async Task<bool> EnsureSavedForAgentAsync()
    {
        if (CurrentTab is not { } tab) return false;
        if (tab.Path != null) return true;
        _status.Text = "Save the file first so the agent has a working folder.";
        await SaveAsync(true);
        return CurrentTab?.Path != null;
    }

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var win = new Window
        {
            Title = title,
            Width = 460,
            Height = 180,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children =
                        {
                            new Button { Content = "Yes", IsDefault = true },
                            new Button { Content = "No", IsCancel = true },
                        },
                    },
                },
            },
        };
        var buttons = ((StackPanel)((StackPanel)win.Content!).Children[1]).Children;
        var answer = new TaskCompletionSource<bool>();
        ((Button)buttons[0]!).Click += (_, _) => { answer.TrySetResult(true); win.Close(); };
        ((Button)buttons[1]!).Click += (_, _) => { answer.TrySetResult(false); win.Close(); };
        win.Closed += (_, _) => answer.TrySetResult(false);
        await win.ShowDialog(this);
        return await answer.Task;
    }

    // =====================================================================
    // Editor helpers: breakpoints, help, go to definition
    // =====================================================================

    private void ToggleBreakpointAtCaret()
    {
        if (CurrentTab is { } tab) tab.ToggleBreakpoint(tab.Editor.TextArea.Caret.Line);
    }

    private void ToggleWordBreakpoint()
    {
        if (CurrentTab?.WordAtCaret() is not { } word) return;
        bool on = !_host.Debugger.WordBreakpoints.Contains(word, StringComparer.OrdinalIgnoreCase);
        _host.Debugger.SetWordBreakpoint(word, on);
        _status.Text = on ? $"Will pause whenever {word} is called" : $"Removed the breakpoint on {word}";
    }

    private string? HelpFor(string word, EditorTab tab)
    {
        if (_host.Dictionary.Find(word) is { } w) return DictionaryView.Describe(w);
        var local = tab.Classified.Definitions.LastOrDefault(d => d.Name.Equals(word, StringComparison.OrdinalIgnoreCase));
        if (local != null) return $"{local.Name}\ndefined on line {local.StartLine + 1} of this file (run the file to compile it)";
        if (Forth.Engine.ForthEngine.IsInteropSyntax(word)) return $"{word}\n.NET member access";
        return null;
    }

    private void ShowHelpAtCaret()
    {
        if (CurrentTab is not { } tab || tab.WordAtCaret() is not { } word) return;
        _status.Text = (HelpFor(word, tab) ?? $"{word}: not a known word").Replace('\n', ' ');
    }

    private void AttachHover(EditorTab tab)
    {
        var tv = tab.Editor.TextArea.TextView;
        tv.PointerHover += (_, e) =>
        {
            var pos = tv.GetPositionFloor(e.GetPosition(tv) + tv.ScrollOffset);
            if (pos == null) return;
            int offset = tab.Editor.Document.GetOffset(pos.Value.Location);
            if (tab.WordAt(offset) is not { } word || HelpFor(word, tab) is not { } help) return;
            ToolTip.SetTip(tab.Editor, new TextBlock { Text = help, FontFamily = IdeTheme.Mono });
            ToolTip.SetIsOpen(tab.Editor, true);
            e.Handled = true;
        };
        tv.PointerHoverStopped += (_, _) => ToolTip.SetIsOpen(tab.Editor, false);
    }

    // ---- Go to definition (F12), like Visual Studio ----

    private readonly Stack<(EditorTab Tab, int Offset)> _back = new();
    private readonly Stack<(EditorTab Tab, int Offset)> _forward = new();
    private readonly Dictionary<string, (DateTime Stamp, ClassifiedDocument Doc)> _fileCache = new(DefinitionFinder.PathComparer);

    /// <summary>
    /// Goes to the definition of the word at the caret: in this file, a file it INCLUDEs,
    /// the dictionary's record of where the word was compiled, or another open file.
    /// Built-in words have no source, so the status bar says so instead.
    /// </summary>
    public DefinitionResult? GoToDefinitionAtCaret()
    {
        if (CurrentTab is not { } tab) return null;
        if (tab.WordAtCaret() is not { } word)
        {
            _status.Text = "Put the caret on a word, then press F12 to go to its definition.";
            return null;
        }
        var result = FindDefinition(tab, word, tab.Editor.TextArea.Caret.Line - 1);
        ShowDefinition(result, tab);
        return result;
    }

    /// <summary>Finds a word's definition as seen from <paramref name="tab"/>.</summary>
    public DefinitionResult FindDefinition(EditorTab tab, string word, int caretLine)
    {
        var finder = new DefinitionFinder(_host.Dictionary, LoadForDefinition);
        var others = Tabs.Where(t => t != tab).Select(t => (t.SourcePath, t.Classified));
        return finder.Find(word, tab.Path, tab.Classified, caretLine, others);
    }

    /// <summary>An open file's current text if it is open, otherwise the file on disk.</summary>
    private ClassifiedDocument? LoadForDefinition(string path)
    {
        if (FindTab(path) is { } open) return open.Classified;
        try
        {
            if (!File.Exists(path)) return null;
            var stamp = File.GetLastWriteTimeUtc(path);
            if (_fileCache.TryGetValue(path, out var c) && c.Stamp == stamp) return c.Doc;
            var doc = SourceClassifier.Classify(File.ReadAllText(path), _host.Dictionary);
            _fileCache[path] = (stamp, doc);
            return doc;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void ShowDefinition(DefinitionResult r, EditorTab from)
    {
        _status.Text = r.Message;
        if (!r.Found) return;
        EditorTab? target = r.File == null ? from : FindTab(r.File) ?? (File.Exists(r.File) ? OpenFile(r.File) : null);
        if (target == null)
        {
            _status.Text = $"{r.Word} is defined in {r.File}, but that file could not be opened.";
            return;
        }
        RememberPosition(from);
        MoveTo(target, r.Line + 1, r.Column + 1, r.Length);
    }

    private void RememberPosition(EditorTab tab)
    {
        _back.Push((tab, tab.Editor.CaretOffset));
        _forward.Clear();
    }

    /// <summary>Puts the caret on a 1-based line and column, selects <paramref name="length"/> characters, and focuses the editor.</summary>
    private void MoveTo(EditorTab tab, int line, int column, int length = 0)
    {
        Select(tab);
        var doc = tab.Editor.Document;
        line = Math.Clamp(line, 1, doc.LineCount);
        var dl = doc.GetLineByNumber(line);
        int offset = dl.Offset + Math.Clamp(column - 1, 0, dl.Length);
        length = Math.Clamp(length, 0, dl.EndOffset - offset);
        if (length > 0) tab.Editor.Select(offset, length);
        else tab.Editor.SelectionLength = 0;
        tab.Editor.CaretOffset = offset + length;
        tab.Editor.ScrollTo(line, column);
        tab.Editor.TextArea.Caret.BringCaretToView();
        Dispatcher.UIThread.Post(() => tab.Editor.TextArea.Focus());
    }

    private void MoveTo(EditorTab tab, int offset)
    {
        var loc = tab.Editor.Document.GetLocation(Math.Clamp(offset, 0, tab.Editor.Document.TextLength));
        MoveTo(tab, loc.Line, loc.Column);
    }

    /// <summary>Goes back to where you were before the last Go to definition (Ctrl+-).</summary>
    public bool NavigateBack() => Navigate(_back, _forward, "back");

    /// <summary>Undoes Navigate back (Ctrl+Shift+-).</summary>
    public bool NavigateForward() => Navigate(_forward, _back, "forward");

    private bool Navigate(Stack<(EditorTab Tab, int Offset)> from, Stack<(EditorTab Tab, int Offset)> to, string direction)
    {
        while (from.Count > 0)
        {
            var (tab, offset) = from.Pop();
            if (!Tabs.Contains(tab)) continue; // the tab was closed
            if (CurrentTab is { } cur) to.Push((cur, cur.Editor.CaretOffset));
            MoveTo(tab, offset);
            _status.Text = "";
            return true;
        }
        _status.Text = $"Nothing to go {direction} to.";
        return false;
    }

    /// <summary>The editor's right-click menu, and Ctrl+Click to go to a definition.</summary>
    private void AttachEditorCommands(EditorTab tab)
    {
        MenuItem Item(string header, Action run, string? gesture = null)
        {
            var m = new MenuItem { Header = header, Command = new RelayCommand(run) };
            if (gesture != null) m.InputGesture = KeyGesture.Parse(gesture);
            return m;
        }
        var goTo = Item("_Go to definition", () => GoToDefinitionAtCaret(), "F12");
        var menu = new ContextMenu
        {
            Items =
            {
                goTo,
                Item("Navigate _back", () => NavigateBack(), "Ctrl+OemMinus"),
                Item("_Help on word", ShowHelpAtCaret, "F1"),
                new Separator(),
                Item("Run _selection or line", RunSelection, "Ctrl+Enter"),
                Item("Toggle _breakpoint", ToggleBreakpointAtCaret, "F9"),
                Item("Break on _word", ToggleWordBreakpoint, "Ctrl+F9"),
                new Separator(),
                Item("Cu_t", () => tab.Editor.Cut(), "Ctrl+X"),
                Item("_Copy", () => tab.Editor.Copy(), "Ctrl+C"),
                Item("_Paste", () => tab.Editor.Paste(), "Ctrl+V"),
            },
        };
        menu.Opening += (_, _) =>
        {
            var word = tab.WordAtCaret();
            goTo.Header = word != null ? $"_Go to definition of {word}" : "_Go to definition";
            goTo.IsEnabled = word != null;
        };
        tab.Editor.ContextMenu = menu;

        var area = tab.Editor.TextArea;
        area.AddHandler(PointerPressedEvent, (_, e) =>
        {
            var point = e.GetCurrentPoint(area);
            bool ctrlClick = point.Properties.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Control);
            bool rightClick = point.Properties.IsRightButtonPressed;
            if (!ctrlClick && !rightClick) return;
            var tv = area.TextView;
            var pos = tv.GetPositionFloor(e.GetPosition(tv) + tv.ScrollOffset);
            if (pos == null) return;
            int offset = tab.Editor.Document.GetOffset(pos.Value.Location);
            // Right-click moves the caret to the word clicked (unless it is inside the selection), as in Visual Studio.
            if (rightClick)
            {
                var sel = tab.Editor.TextArea.Selection;
                if (sel.IsEmpty || !sel.Contains(offset)) tab.Editor.CaretOffset = offset;
                if (!sel.Contains(offset)) tab.Editor.SelectionLength = 0;
                return;
            }
            tab.Editor.CaretOffset = offset;
            GoToDefinitionAtCaret();
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>A word picked in the Dictionary panel: go to where it is defined.</summary>
    private void GoTo(WordInfo w)
    {
        DefinitionResult r;
        if (CurrentTab is { } tab)
        {
            r = FindDefinition(tab, w.Name, tab.Editor.TextArea.Caret.Line - 1);
            // The panel shows the compiled word: prefer its recorded file over a same-named word in this file.
            if (w.File != null && r.Found && r.File == null && !SameFile(tab.SourcePath, w.File))
                r = new DefinitionFinder(_host.Dictionary, LoadForDefinition).Find(w.Name, null, EmptyDocument, 0);
            ShowDefinition(r, tab);
        }
    }

    private static readonly ClassifiedDocument EmptyDocument = SourceClassifier.Classify("", DictionarySnapshot.Empty);

    private static bool SameFile(string a, string b) => DefinitionFinder.PathComparer.Equals(Path.GetFullPath(a), Path.GetFullPath(b));
}

/// <summary>A program made by the Build menu.</summary>
/// <param name="Path">The .dll or native executable.</param>
/// <param name="Native">True for a native executable.</param>
/// <param name="Runnable">False for a library (a file with no MAIN).</param>
public sealed record BuiltProgram(string Path, bool Native, bool Runnable);

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Forth.Ai;
using Microsoft.Extensions.AI;

namespace Forth.Ide;

/// <summary>File → Settings: folders, and the AI providers the chat panel uses.</summary>
public sealed class SettingsWindow : Window
{
    private readonly IdeSettings _settings;
    private readonly ISecretStore _secrets;
    private readonly TextBox _buildFolder = new() { PlaceholderText = "A build folder beside each file" };
    private readonly TextBox _projectsFolder = new() { PlaceholderText = IdeSettings.DefaultProjectsFolder };
    private readonly ListBox _providerList = new() { Height = 90 };
    private readonly TextBox _name = new();
    private readonly TextBox _address = new();
    private readonly TextBox _model = new() { PlaceholderText = "Model name" };
    private readonly TextBox _key = new() { PasswordChar = '•', PlaceholderText = "API key" };
    private readonly TextBox _command = new() { PlaceholderText = "Command" };
    private readonly TextBox _arguments = new() { PlaceholderText = "Arguments" };
    private readonly ComboBox _kind = new() { ItemsSource = new[] { "Claude", "OpenAI-compatible", "Coding agent" }, SelectedIndex = 0 };
    private readonly ComboBox _addPreset = new() { MinWidth = 180 };
    private readonly TextBlock _keyHint = new() { TextWrapping = TextWrapping.Wrap, Foreground = IdeTheme.Muted, FontSize = 12 };
    private readonly TextBlock _storeHint = new() { TextWrapping = TextWrapping.Wrap, Foreground = IdeTheme.Muted, FontSize = 12 };
    private readonly TextBlock _testResult = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private int _editIndex = -1;
    private bool _loading;
    private bool _committed;
    private readonly List<SavedAiProvider> _providerSnapshot;
    private readonly Dictionary<string, string?> _secretSnapshot;
    private readonly string? _selectedSnapshot;

    public SettingsWindow(IdeSettings settings, ISecretStore? secrets = null)
    {
        _settings = settings;
        _secrets = secrets ?? IdeServices.Secrets;
        Title = "Settings";
        Width = 640;
        Height = 720;
        MinHeight = 480;
        CanResize = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _buildFolder.Text = settings.BuildFolder ?? "";
        _projectsFolder.Text = settings.ProjectsFolder ?? "";

        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) =>
        {
            EnsureProviderFromForm();
            ApplyEditor();
            settings.BuildFolder = Clean(_buildFolder.Text);
            settings.ProjectsFolder = Clean(_projectsFolder.Text);
            _committed = true;
            Close(true);
        };
        cancel.Click += (_, _) => Close(false);
        Closing += (_, _) => { if (!_committed) Revert(); };

        _addPreset.ItemsSource = new[] { "Claude", "OpenAI", "Ollama", "Custom" }
            .Concat(AcpPreset.All.Select(p => p.Name)).ToList();
        _addPreset.SelectedIndex = 0;
        var add = new Button { Content = "Add" };
        var edit = new Button { Content = "Edit" };
        var remove = new Button { Content = "Remove" };
        var test = new Button { Content = "Test connection" };
        add.Click += (_, _) => AddProvider();
        edit.Click += (_, _) => LoadSelected();
        remove.Click += (_, _) => RemoveSelected();
        test.Click += async (_, _) => await TestConnectionAsync();
        _providerList.SelectionChanged += (_, _) => LoadSelected();

        RefreshList();
        UpdateStoreHint();
        _providerSnapshot = settings.AiProviders.Select(Clone).ToList();
        _secretSnapshot = settings.AiProviders.ToDictionary(p => p.Id, p => _secrets.Get(SecretNames.ForProvider(p.Id)));
        _selectedSnapshot = settings.SelectedAiProviderId;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(16, 8, 16, 16),
            Children = { ok, cancel },
        };
        var form = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 6,
                Children =
                {
                    Row("Build output folder", _buildFolder,
                        "Where Build IL and Build native put programs. Leave empty for a build folder beside each source file; " +
                        "otherwise each program gets its own subfolder here."),
                    Row("Folder for Open and Save", _projectsFolder,
                        "Where the Open and Save As dialogs start. Leave empty for Documents\\Forth."),
                    new TextBlock { Text = "AI chat", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) },
                    new TextBlock
                    {
                        Text = "Providers the chat panel can use. Keys are not saved in settings.json. Press OK to save. Closing the window discards changes.",
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = IdeTheme.Muted,
                        FontSize = 12,
                    },
                    _providerList,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _addPreset, add, edit, remove } },
                    Label("Name"), _name,
                    Label("Kind"), _kind,
                    Label("Address"), _address,
                    Label("Model"), _model,
                    Label("Command"), _command,
                    Label("Arguments"), _arguments,
                    Label("Key"), _key,
                    _keyHint,
                    _storeHint,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { test } },
                    new TextBlock
                    {
                        Text = "Test connection sends one very small paid request to the selected provider.",
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = IdeTheme.Muted,
                        FontSize = 12,
                    },
                    _testResult,
                },
            },
        };
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        root.Children.Add(form);
        Grid.SetRow(buttons, 1);
        root.Children.Add(buttons);
        Content = root;
    }

    /// <summary>The build folder text box (used by the tests).</summary>
    public TextBox BuildFolderBox => _buildFolder;

    /// <summary>The Open/Save folder text box (used by the tests).</summary>
    public TextBox ProjectsFolderBox => _projectsFolder;

    /// <summary>The provider list (used by the tests).</summary>
    public ListBox ProviderList => _providerList;

    /// <summary>The key box (used by the tests).</summary>
    public TextBox KeyBox => _key;

    /// <summary>The model box (used by the tests).</summary>
    public TextBox ModelBox => _model;

    /// <summary>The address box (used by the tests).</summary>
    public TextBox AddressBox => _address;

    /// <summary>The name box (used by the tests).</summary>
    public TextBox NameBox => _name;

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold };

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Trim('"');

    private void RefreshList()
    {
        _providerList.ItemsSource = _settings.AiProviders.Select(p => p.Name).ToList();
        if (_editIndex >= 0 && _editIndex < _settings.AiProviders.Count)
            _providerList.SelectedIndex = _editIndex;
    }

    private void AddProvider()
    {
        ApplyEditor();
        string choice = _addPreset.SelectedItem as string ?? "Claude";
        SavedAiProvider saved;
        var agent = AcpPreset.All.FirstOrDefault(p => p.Name == choice);
        if (agent != null)
        {
            saved = SavedAiProvider.From(agent);
            saved.Id = UniqueId(agent.Id);
        }
        else
        {
            var preset = choice switch
            {
                "OpenAI" => AiProvider.OpenAi,
                "Ollama" => AiProvider.Ollama,
                "Custom" => AiProvider.Custom,
                _ => AiProvider.Claude,
            };
            saved = SavedAiProvider.From(preset);
            saved.Id = UniqueId(preset.Id);
        }
        _settings.AiProviders.Add(saved);
        _editIndex = _settings.AiProviders.Count - 1;
        RefreshList();
        LoadSelected();
    }

    private string UniqueId(string stem)
    {
        if (_settings.AiProviders.All(p => p.Id != stem)) return stem;
        for (int i = 2; ; i++)
            if (_settings.AiProviders.All(p => p.Id != stem + i)) return stem + i;
    }

    private void LoadSelected()
    {
        int i = _providerList.SelectedIndex;
        if (i < 0 || i >= _settings.AiProviders.Count) return;
        if (!_loading && _editIndex >= 0 && _editIndex != i) ApplyEditor();
        _loading = true;
        _editIndex = i;
        var p = _settings.AiProviders[i];
        _name.Text = p.Name;
        _address.Text = p.BaseUrl;
        _model.Text = p.Model;
        _kind.SelectedIndex = p.Kind == AiProviderKind.Claude ? 0 : p.Kind == AiProviderKind.Agent ? 2 : 1;
        _command.Text = p.Command;
        _arguments.Text = p.Arguments;
        bool saved = !string.IsNullOrEmpty(_secrets.Get(SecretNames.ForProvider(p.Id)));
        _key.Text = "";
        bool agentKey = p.Kind == AiProviderKind.Agent && (p.Id.StartsWith("claude-agent", StringComparison.OrdinalIgnoreCase) || p.Name == "Claude Agent");
        _key.IsVisible = p.Kind != AiProviderKind.Agent || agentKey;
        _keyHint.Text = p.Kind == AiProviderKind.Agent && !agentKey
            ? "This agent uses its own sign-in. The IDE does not ask for an account password or token."
            : saved ? "Saved" : agentKey ? "Optional. Passed only to Claude Agent as ANTHROPIC_API_KEY." : "No key saved yet.";
        _loading = false;
        UpdateStoreHint();
    }

    private void EnsureProviderFromForm()
    {
        if (_editIndex >= 0) return;
        if (string.IsNullOrWhiteSpace(_name.Text) && string.IsNullOrWhiteSpace(_model.Text)
            && string.IsNullOrWhiteSpace(_key.Text) && string.IsNullOrWhiteSpace(_address.Text)
            && string.IsNullOrWhiteSpace(_command.Text))
            return;

        string name = string.IsNullOrWhiteSpace(_name.Text) ? "Claude" : _name.Text.Trim();
        var kind = _kind.SelectedIndex == 2 ? AiProviderKind.Agent : _kind.SelectedIndex == 1 ? AiProviderKind.OpenAiCompatible : AiProviderKind.Claude;
        var saved = new SavedAiProvider
        {
            Id = UniqueId(kind == AiProviderKind.Claude ? "claude" : kind == AiProviderKind.Agent ? "agent" : "custom"),
            Name = name,
            Kind = kind,
            BaseUrl = string.IsNullOrWhiteSpace(_address.Text) && kind == AiProviderKind.Claude
                ? ChatClientFactory.DefaultClaudeUrl
                : (_address.Text ?? "").Trim(),
            Model = string.IsNullOrWhiteSpace(_model.Text) && kind == AiProviderKind.Claude
                ? AiProvider.Claude.Model
                : (_model.Text ?? "").Trim(),
            Command = (_command.Text ?? "").Trim(),
            Arguments = (_arguments.Text ?? "").Trim(),
        };
        _settings.AiProviders.Add(saved);
        _editIndex = _settings.AiProviders.Count - 1;
    }

    private void Revert()
    {
        foreach (var provider in _settings.AiProviders)
        {
            if (!_secretSnapshot.ContainsKey(provider.Id))
                _secrets.Delete(SecretNames.ForProvider(provider.Id));
        }
        _settings.AiProviders.Clear();
        foreach (var provider in _providerSnapshot) _settings.AiProviders.Add(Clone(provider));
        _settings.SelectedAiProviderId = _selectedSnapshot;
        foreach (var (id, secret) in _secretSnapshot)
        {
            if (secret == null) _secrets.Delete(SecretNames.ForProvider(id));
            else _secrets.Set(SecretNames.ForProvider(id), secret);
        }
    }

    private static SavedAiProvider Clone(SavedAiProvider p) => new()
    {
        Id = p.Id, Name = p.Name, Kind = p.Kind, BaseUrl = p.BaseUrl, Model = p.Model,
        Command = p.Command, Arguments = p.Arguments,
    };

    private void ApplyEditor()
    {
        if (_editIndex < 0 || _editIndex >= _settings.AiProviders.Count) return;
        var p = _settings.AiProviders[_editIndex];
        p.Name = string.IsNullOrWhiteSpace(_name.Text) ? p.Name : _name.Text.Trim();
        p.BaseUrl = (_address.Text ?? "").Trim();
        p.Model = (_model.Text ?? "").Trim();
        p.Kind = _kind.SelectedIndex == 0 ? AiProviderKind.Claude : _kind.SelectedIndex == 2 ? AiProviderKind.Agent : AiProviderKind.OpenAiCompatible;
        p.Command = (_command.Text ?? "").Trim();
        p.Arguments = (_arguments.Text ?? "").Trim();
        string typed = _key.Text ?? "";
        if (typed.Length > 0)
        {
            _secrets.Set(SecretNames.ForProvider(p.Id), typed);
            _key.Text = "";
            _keyHint.Text = "Saved";
        }
        RefreshList();
    }

    private void RemoveSelected()
    {
        int i = _providerList.SelectedIndex;
        if (i < 0 || i >= _settings.AiProviders.Count) return;
        var p = _settings.AiProviders[i];
        _secrets.Delete(SecretNames.ForProvider(p.Id));
        _settings.AiProviders.RemoveAt(i);
        if (_settings.SelectedAiProviderId == p.Id) _settings.SelectedAiProviderId = null;
        _editIndex = -1;
        _name.Text = _address.Text = _model.Text = _key.Text = "";
        _keyHint.Text = "";
        RefreshList();
    }

    private async Task TestConnectionAsync()
    {
        EnsureProviderFromForm();
        ApplyEditor();
        if (_editIndex < 0) { _testResult.Text = "Select a provider first."; return; }
        var saved = _settings.AiProviders[_editIndex];
        if (saved.Kind == AiProviderKind.Agent)
        {
            try
            {
                var launch = AgentCommand.Resolve(saved.Command, saved.Arguments);
                _testResult.Text = $"Found {launch.ResolvedPath}. The agent starts when you send a chat message.";
            }
            catch (Exception ex) { _testResult.Text = ex.Message; }
            return;
        }
        var provider = saved.ToProvider();
        string? key = _secrets.Get(SecretNames.ForProvider(provider.Id));
        _testResult.Text = "Testing…";
        try
        {
            var client = IdeServices.CreateClient(provider, key);
            var session = new ChatSession(client, systemPrompt: "Reply with the single word ok.", apiKey: key, provider: provider);
            await foreach (var ev in session.SendAsync("ping"))
            {
                if (ev is ChatFailed failed) { _testResult.Text = failed.Message; return; }
                if (ev is ChatFinished) { _testResult.Text = "The provider answered."; return; }
            }
            _testResult.Text = "The provider answered.";
        }
        catch (Exception ex)
        {
            _testResult.Text = ChatErrors.Describe(ex, provider, key);
        }
    }

    private void UpdateStoreHint()
    {
        if (_secrets.PersistsAfterClose)
        {
            _storeHint.Text = OperatingSystem.IsWindows()
                ? "Keys are kept in Windows Credential Manager."
                : OperatingSystem.IsLinux()
                    ? "Keys are kept with secret-tool (the desktop key store)."
                    : "Keys are kept in the system key store.";
        }
        else
        {
            _storeHint.Text = "Keys are kept only until the IDE closes. They will be forgotten when you quit.";
        }
    }

    private Control Row(string label, TextBox box, string help)
    {
        var browse = new Button { Content = "Browse…" };
        var reset = new Button { Content = "Default" };
        browse.Click += async (_, _) =>
        {
            var start = Clean(box.Text) is { } p && Directory.Exists(p) ? await StorageProvider.TryGetFolderFromPathAsync(p) : null;
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = label, SuggestedStartLocation = start });
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path) box.Text = path;
        };
        reset.Click += (_, _) => box.Text = "";
        var line = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 0, 0), Children = { browse, reset } };
        DockPanel.SetDock(buttons, Dock.Right);
        line.Children.Add(buttons);
        line.Children.Add(box);
        return new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(0, 0, 0, 10),
            Children =
            {
                new TextBlock { Text = label, FontWeight = FontWeight.SemiBold },
                line,
                new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, Foreground = IdeTheme.Muted, FontSize = 12 },
            },
        };
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace Forth.Ide;

/// <summary>File → Settings: the folders the IDE uses by default.</summary>
public sealed class SettingsWindow : Window
{
    private readonly TextBox _buildFolder = new() { PlaceholderText = "A build folder beside each file" };
    private readonly TextBox _projectsFolder = new() { PlaceholderText = IdeSettings.DefaultProjectsFolder };

    public SettingsWindow(IdeSettings settings)
    {
        Title = "Settings";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _buildFolder.Text = settings.BuildFolder ?? "";
        _projectsFolder.Text = settings.ProjectsFolder ?? "";

        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) =>
        {
            settings.BuildFolder = Clean(_buildFolder.Text);
            settings.ProjectsFolder = Clean(_projectsFolder.Text);
            Close(true);
        };
        cancel.Click += (_, _) => Close(false);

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
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Margin = new Thickness(0, 10, 0, 0),
                    Children = { ok, cancel },
                },
            },
        };
    }

    /// <summary>The build folder text box (used by the tests).</summary>
    public TextBox BuildFolderBox => _buildFolder;

    /// <summary>The Open/Save folder text box (used by the tests).</summary>
    public TextBox ProjectsFolderBox => _projectsFolder;

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Trim('"');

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
                new TextBlock { Text = label, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                line,
                new TextBlock { Text = help, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = IdeTheme.Muted, FontSize = 12 },
            },
        };
    }
}

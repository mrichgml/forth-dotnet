using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Forth.Ai;

namespace Forth.Ide.Tests;

/// <summary>Settings stay only when the user presses OK, and a filled form is not discarded.</summary>
public class SettingsSaveTests : IDisposable
{
    private readonly string? _oldSettings;

    public SettingsSaveTests()
    {
        _oldSettings = File.Exists(IdeSettings.FilePath) ? File.ReadAllText(IdeSettings.FilePath) : null;
        if (File.Exists(IdeSettings.FilePath)) File.Delete(IdeSettings.FilePath);
        new IdeSettings().Save();
        IdeServices.Secrets = new MemorySecretStore();
    }

    public void Dispose()
    {
        if (_oldSettings == null)
        {
            if (File.Exists(IdeSettings.FilePath)) File.Delete(IdeSettings.FilePath);
        }
        else File.WriteAllText(IdeSettings.FilePath, _oldSettings);
        IdeServices.Secrets = new MemorySecretStore();
    }

    [AvaloniaFact]
    public void Ok_and_cancel_stay_below_the_settings_form()
    {
        var win = new SettingsWindow(new IdeSettings(), IdeServices.Secrets);
        win.Show();
        Dispatcher.UIThread.RunJobs();
        var ok = FindButton(win, "OK");
        var cancel = FindButton(win, "Cancel");
        Assert.NotNull(ok);
        Assert.NotNull(cancel);
        Assert.True(ok!.Bounds.Height > 0 && cancel!.Bounds.Height > 0);
        double okTop = Top(ok, win);
        var form = Walk(win).OfType<ScrollViewer>().Single();
        double formBottom = Top(form, win) + form.Bounds.Height;
        Assert.True(formBottom <= okTop + 0.5, $"the form ends at {formBottom} and OK starts at {okTop}");
        Assert.True(okTop + ok.Bounds.Height <= win.Bounds.Height + 0.5);
        win.Close();
    }

    [AvaloniaFact]
    public async Task Ok_saves_a_claude_provider_and_keeps_the_key_out_of_settings_json()
    {
        var w = new MainWindow();
        w.Show();
        var open = w.OpenSettingsAsync();
        var dialog = await WaitDialog(w, open);
        Click(dialog, "Add");
        dialog.KeyBox.Text = "sk-test-settings-save-key";
        Click(dialog, "OK");
        await open.WaitAsync(TimeSpan.FromSeconds(5));

        var loaded = IdeSettings.Load();
        var provider = Assert.Single(loaded.AiProviders);
        Assert.Equal("claude", provider.Id);
        Assert.Equal("claude-opus-5-6", provider.Model);
        string json = File.ReadAllText(IdeSettings.FilePath);
        Assert.DoesNotContain("sk-test-settings-save-key", json);
        Assert.Equal("sk-test-settings-save-key", IdeServices.Secrets.Get(SecretNames.ForProvider("claude")));
        Assert.Contains(IdeSettings.FilePath, w.StatusText);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Ok_keeps_a_filled_form_even_when_add_was_not_pressed()
    {
        var w = new MainWindow();
        w.Show();
        var open = w.OpenSettingsAsync();
        var dialog = await WaitDialog(w, open);
        dialog.NameBox.Text = "Claude";
        dialog.AddressBox.Text = "https://api.anthropic.com";
        dialog.ModelBox.Text = "claude-opus-5-6";
        dialog.KeyBox.Text = "sk-test-no-add";
        Click(dialog, "OK");
        await open.WaitAsync(TimeSpan.FromSeconds(5));

        var provider = Assert.Single(IdeSettings.Load().AiProviders);
        Assert.Equal("Claude", provider.Name);
        Assert.Equal("claude-opus-5-6", provider.Model);
        Assert.Equal("sk-test-no-add", IdeServices.Secrets.Get(SecretNames.ForProvider(provider.Id)));
        Assert.DoesNotContain("sk-test-no-add", File.ReadAllText(IdeSettings.FilePath));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Cancel_discards_a_provider_added_in_the_dialog()
    {
        var w = new MainWindow();
        w.Show();
        var open = w.OpenSettingsAsync();
        var dialog = await WaitDialog(w, open);
        Click(dialog, "Add");
        dialog.KeyBox.Text = "sk-test-cancel";
        Click(dialog, "Cancel");
        await open.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(w.Settings.AiProviders);
        Assert.Empty(IdeSettings.Load().AiProviders);
        Assert.Null(IdeServices.Secrets.Get(SecretNames.ForProvider("claude")));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Cancel_restores_a_key_that_the_dialog_removed()
    {
        var settings = IdeSettings.Load();
        settings.AiProviders.Add(SavedAiProvider.From(AiProvider.Claude));
        settings.SelectedAiProviderId = "claude";
        settings.Save();
        IdeServices.Secrets.Set(SecretNames.ForProvider("claude"), "sk-test-keep-key");

        var w = new MainWindow();
        w.Show();
        var open = w.OpenSettingsAsync();
        var dialog = await WaitDialog(w, open);
        dialog.ProviderList.SelectedIndex = 0;
        Click(dialog, "Remove");
        Click(dialog, "Cancel");
        await open.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(w.Settings.AiProviders);
        Assert.Single(IdeSettings.Load().AiProviders);
        Assert.Equal("sk-test-keep-key", IdeServices.Secrets.Get(SecretNames.ForProvider("claude")));
        w.Close();
    }

    [AvaloniaFact]
    public async Task Closing_the_window_discards_folder_changes()
    {
        var w = new MainWindow();
        w.Show();
        var open = w.OpenSettingsAsync();
        var dialog = await WaitDialog(w, open);
        dialog.BuildFolderBox.Text = "/tmp/forth-builds-should-not-save";
        dialog.Close();
        await open.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Null(w.Settings.BuildFolder);
        Assert.Null(IdeSettings.Load().BuildFolder);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Ok_saves_the_build_folder()
    {
        var w = new MainWindow();
        w.Show();
        var open = w.OpenSettingsAsync();
        var dialog = await WaitDialog(w, open);
        dialog.BuildFolderBox.Text = "/tmp/forth-builds-saved";
        Click(dialog, "OK");
        await open.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("/tmp/forth-builds-saved", IdeSettings.Load().BuildFolder);
        w.Close();
    }

    private static async Task<SettingsWindow> WaitDialog(MainWindow w, Task open)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            if (w.OwnedWindows.OfType<SettingsWindow>().FirstOrDefault() is { } dialog) return dialog;
            if (open.IsFaulted) throw open.Exception!.GetBaseException();
            await Task.Delay(20);
        }
        throw new TimeoutException("settings dialog did not open");
    }

    private static double Top(Control control, Control root)
    {
        double y = 0;
        for (Control? c = control; c != null && c != root; c = c.Parent as Control)
            y += c.Bounds.Y;
        return y;
    }

    private static Button? FindButton(Control root, string label)
    {
        foreach (var c in Walk(root))
            if (c is Button b && (b.Content as string) == label) return b;
        return null;
    }

    private static void Click(Control root, string label)
    {
        foreach (var c in Walk(root))
        {
            if (c is Button b && (b.Content as string) == label)
            {
                b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                return;
            }
        }
        throw new InvalidOperationException("button " + label);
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
}

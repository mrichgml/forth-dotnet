using Avalonia.Headless.XUnit;

namespace Forth.Ide.Tests;

public class AgentIdeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("forth-agent-ide-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [AvaloniaFact]
    public async Task Clean_tab_reloads_when_the_file_changes_on_disk()
    {
        string path = Path.Combine(_dir, "clean.fs");
        await File.WriteAllTextAsync(path, ": OLD 1 ;\n");
        var w = new MainWindow();
        w.Show();
        var tab = w.OpenFile(path);
        await File.WriteAllTextAsync(path, ": NEW 2 ;\n");
        await w.OnDiskChangedAsync(path);
        Assert.Contains(": NEW 2 ;", tab.Text);
        Assert.False(tab.IsDirty);
        Assert.Contains("reloaded", w.StatusText);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Dirty_tab_can_keep_unsaved_changes_or_load_the_new_file()
    {
        string path = Path.Combine(_dir, "dirty.fs");
        await File.WriteAllTextAsync(path, ": OLD 1 ;\n");
        var w = new MainWindow();
        w.Show();
        var tab = w.OpenFile(path);
        tab.Editor.Document.Text = ": MINE 3 ;\n";
        Assert.True(tab.IsDirty);

        await File.WriteAllTextAsync(path, ": DISK 4 ;\n");
        w.DiskReloadChoice = false;
        await w.OnDiskChangedAsync(path);
        Assert.Contains(": MINE 3 ;", tab.Text);
        Assert.True(tab.IsDirty);

        w.DiskReloadChoice = true;
        await w.OnDiskChangedAsync(path);
        Assert.Contains(": DISK 4 ;", tab.Text);
        Assert.False(tab.IsDirty);
        w.Close();
    }

    [AvaloniaFact]
    public void Own_save_does_not_look_like_an_outside_change()
    {
        string path = Path.Combine(_dir, "save.fs");
        File.WriteAllText(path, ": A 1 ;\n");
        var w = new MainWindow();
        w.Show();
        var tab = w.OpenFile(path);
        tab.Editor.Document.Text = ": B 2 ;\n";
        tab.Save();
        Assert.Equal(": B 2 ;\n", File.ReadAllText(path));
        w.Close();
    }

    [AvaloniaFact]
    public void Agent_read_uses_unsaved_tab_text()
    {
        string path = Path.Combine(_dir, "open.fs");
        File.WriteAllText(path, "saved");
        var w = new MainWindow();
        w.Show();
        var tab = w.OpenFile(path);
        tab.Editor.Document.Text = "unsaved";
        Assert.Equal("unsaved", w.ReadAgentFile(path));
        w.Close();
    }

    [AvaloniaFact]
    public void Accepting_an_agent_write_is_one_undo_and_saves()
    {
        string path = Path.Combine(_dir, "write.fs");
        File.WriteAllText(path, "old");
        var w = new MainWindow();
        w.Show();
        var tab = w.OpenFile(path);
        w.AcceptAgentWrite(path, "new");
        Assert.Equal("new", tab.Text);
        Assert.Equal("new", File.ReadAllText(path));
        Assert.True(tab.Editor.Document.UndoStack.CanUndo);
        tab.Editor.Document.UndoStack.Undo();
        Assert.Equal("old", tab.Text);
        w.Close();
    }
}

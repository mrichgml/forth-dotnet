using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Forth.Tools;

namespace Forth.Ide.Tests;

public class GoToDefinitionTests
{
    private static void CaretOn(EditorTab tab, string text, int nth = 0)
    {
        int at = -1;
        for (int i = 0; i <= nth; i++) at = tab.Text.IndexOf(text, at + 1, StringComparison.Ordinal);
        Assert.True(at >= 0, text);
        tab.Editor.CaretOffset = at + 1;
    }

    [AvaloniaFact]
    public void F12_jumps_to_a_definition_in_the_same_file_and_ctrl_minus_comes_back()
    {
        var w = new MainWindow();
        w.Show();
        var tab = w.CurrentTab!;
        tab.Editor.Document.Text = IdeTests.Example;
        tab.Reclassify();
        CaretOn(tab, " SQUARE +"); // the use in SUM-SQUARES, line 5
        tab.Editor.CaretOffset += 2;
        int before = tab.Editor.CaretOffset;

        w.KeyPressQwerty(PhysicalKey.F12, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, tab.Editor.TextArea.Caret.Line);
        Assert.Equal("SQUARE", tab.Editor.SelectedText);
        Assert.Contains("SQUARE is defined in this file, line 2", w.StatusText);

        Assert.True(w.NavigateBack());
        Assert.Equal(before, tab.Editor.CaretOffset);
        Assert.True(w.NavigateForward());
        Assert.Equal(2, tab.Editor.TextArea.Caret.Line);
        w.Close();
    }

    [AvaloniaFact]
    public void F12_opens_an_included_file()
    {
        string dir = Directory.CreateTempSubdirectory("forth-f12").FullName;
        File.WriteAllText(Path.Combine(dir, "lib.fs"), "\\ helpers\n\n: DOUBLE ( n -- 2n )  2* ;\n");
        File.WriteAllText(Path.Combine(dir, "main.fs"), "INCLUDE lib.fs\n21 DOUBLE .\n");
        var w = new MainWindow();
        w.Show();
        var main = w.OpenFile(Path.Combine(dir, "main.fs"));
        CaretOn(main, "DOUBLE");
        var r = w.GoToDefinitionAtCaret();
        Assert.True(r!.Found, r.Message);
        var lib = w.CurrentTab!;
        Assert.Equal(Path.Combine(dir, "lib.fs"), lib.Path);
        Assert.Equal(3, lib.Editor.TextArea.Caret.Line);
        Assert.Equal("DOUBLE", lib.Editor.SelectedText);

        Assert.True(w.NavigateBack());
        Assert.Same(main, w.CurrentTab);
        w.Close();
    }

    [AvaloniaFact]
    public void Built_in_words_show_a_friendly_message()
    {
        var w = new MainWindow();
        w.Show();
        var tab = w.CurrentTab!;
        tab.Editor.Document.Text = "1 DUP +";
        tab.Reclassify();
        CaretOn(tab, "DUP");
        var r = w.GoToDefinitionAtCaret();
        Assert.Equal(DefinitionResultKind.BuiltIn, r!.Kind);
        Assert.Contains("built into Forth for .NET", w.StatusText);
        Assert.Same(tab, w.CurrentTab);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Clicking_a_word_in_the_dictionary_goes_to_its_definition()
    {
        string dir = Directory.CreateTempSubdirectory("forth-dict").FullName;
        string file = Path.Combine(dir, "words.fs");
        File.WriteAllText(file, "\\ words\n: CUBE ( n -- n^3 )  DUP DUP * * ;\n");
        var w = new MainWindow();
        w.Show();
        // Compile the file without opening it: the dictionary must remember where CUBE came from.
        var r = await w.Host.IncludeFileAsync(file).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(r.Ok, r.Error);
        w.Dictionary.Show(w.Host.Dictionary);
        Assert.DoesNotContain(w.Tabs, t => t.Path == file);
        var cube = ((IEnumerable<WordInfo>)w.Dictionary.List.ItemsSource!).First(x => x.Name == "CUBE");
        w.Dictionary.List.SelectedItem = cube;
        w.Dictionary.Activate(cube);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(file, w.CurrentTab!.Path);
        Assert.Equal(2, w.CurrentTab.Editor.TextArea.Caret.Line);
        Assert.Equal("CUBE", w.CurrentTab.Editor.SelectedText);
        w.Close();
    }

    [AvaloniaFact]
    public void Editor_has_a_context_menu_with_go_to_definition()
    {
        var w = new MainWindow();
        w.Show();
        var menu = w.CurrentTab!.Editor.ContextMenu!;
        Assert.Contains(menu.Items.OfType<Avalonia.Controls.MenuItem>(), m => (m.Header as string)!.Contains("Go to definition"));
        w.Close();
    }
}

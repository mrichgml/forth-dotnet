using Forth.Engine;
using Forth.Runtime;

namespace Forth.Tests;

/// <summary>
/// Loads examples/notepad-winforms.fs (Windows Forms) without showing its window, and drives it:
/// typing, saving, loading and the menu commands. Windows only; elsewhere the test does nothing.
/// </summary>
public sealed class NotepadExampleTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("forth-notepad-test").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string ExamplePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "examples", "notepad-winforms.fs"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "examples", "notepad-winforms.fs");
    }

    /// <summary>Windows Forms needs a single-threaded apartment, as forth and the IDE provide.</summary>
    private static void RunSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        }, 64 * 1024 * 1024);
        if (OperatingSystem.IsWindows()) t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static string Text(ForthEngine forth, string code)
    {
        forth.Run(code + " str>");
        return forth.PopString();
    }

    [Fact]
    public void Notepad_example_loads_and_works_without_showing_a_window()
    {
        if (!OperatingSystem.IsWindows()) return;
        string path = Path.Combine(_dir, "note.txt");
        string other = Path.Combine(_dir, "other.txt");
        File.WriteAllText(other, "line one\r\nline two");

        RunSta(() =>
        {
            var forth = ForthEngine.CreateQuiet();
            forth.Run(": notepad-test ;");
            try
            {
                forth.IncludeFile(ExamplePath());
            }
            catch (ForthException ex)
            {
                throw new Xunit.Sdk.XunitException($"{forth.ErrorLocation}: {ex.Message}\n{forth.ErrorLine}");
            }
            forth.Run("build-window");

            Assert.Equal("Untitled - Forth Notepad", Text(forth, "form .Text"));
            Assert.Equal("Ln 1, Col 1", Text(forth, "position .Text"));
            Assert.Equal([5L], forth.Run("menubar .Items .Count"));
            forth.ClearStacks();

            // Typing marks the document as changed.
            forth.Run("editor $\" hello\" .Text!");
            Assert.Equal("*Untitled - Forth Notepad", Text(forth, "form .Text"));
            Assert.Equal([-1L], forth.Run("dirty @"));
            forth.ClearStacks();

            // Save to a file.
            forth.PushObject(path);
            forth.Run("save-to");
            Assert.Equal("hello", File.ReadAllText(path));
            Assert.Equal("note.txt - Forth Notepad", Text(forth, "form .Text"));

            // Open another file; the caret position shows in the status bar.
            forth.PushObject(other);
            forth.Run("load-file");
            Assert.Equal("line one\r\nline two", Text(forth, "editor .Text"));
            Assert.Equal("other.txt - Forth Notepad", Text(forth, "form .Text"));
            forth.Run("editor 12 .SelectionStart! update-status");
            Assert.Equal("Ln 2, Col 3", Text(forth, "position .Text"));

            // Menu commands.
            forth.Run("0 0 on-all");
            Assert.Equal([18L], forth.Run("editor .SelectionLength"));
            forth.ClearStacks();
            forth.Run("0 0 on-delete");
            Assert.Equal("", Text(forth, "editor .Text"));
            forth.Run("0 0 on-time");
            Assert.NotEqual("", Text(forth, "editor .Text"));
            forth.Run("0 0 on-undo");

            // Word wrap follows the menu item's tick.
            forth.Run("ToolStripMenuItem.new/0 dup true .Checked! 0 on-wrap");
            Assert.Equal([-1L], forth.Run("editor .WordWrap"));
            forth.ClearStacks();

            // The shortcut keys are set.
            Assert.Equal([-1L], forth.Run("menubar .Items 0 .Item/1 .DropDownItems 2 .Item/1 .ShortcutKeys Keys.Control Keys.S or ="));
            forth.ClearStacks();
            Assert.Empty(forth.Stack);

            forth.Run("form .Dispose/0");
        });
    }
}

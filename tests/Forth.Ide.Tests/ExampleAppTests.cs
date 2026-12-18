#pragma warning disable CS0618 // Bitmap.Save(string): the simple overload is all the screenshots need
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Forth.Engine;
using Forth.Runtime;

namespace Forth.Ide.Tests;

/// <summary>
/// Loads the cross-platform window examples (examples/notepad.fs and examples/blocks.fs)
/// in the headless Avalonia platform and drives them through their own Forth words.
/// With FORTH_IDE_SCREENSHOTS set, also saves screenshots for the documentation.
/// </summary>
public sealed class ExampleAppTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("forth-example-apps").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Example(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "examples", name))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "examples", name);
    }

    /// <summary>Includes an example with its test word defined, so it does not start itself.</summary>
    private static ForthEngine Load(string file, string testWord)
    {
        var forth = ForthEngine.CreateQuiet();
        forth.Run($": {testWord} ;");
        try
        {
            forth.IncludeFile(Example(file));
        }
        catch (ForthException ex)
        {
            throw new Xunit.Sdk.XunitException($"{forth.ErrorLocation}: {ex.Message}\n{forth.ErrorLine}");
        }
        return forth;
    }

    private static string Text(ForthEngine forth, string code)
    {
        forth.Run(code + " str>");
        return forth.PopString();
    }

    private static long Number(ForthEngine forth, string code)
    {
        forth.ClearStacks();
        var stack = forth.Run(code);
        Assert.Single(stack);
        forth.ClearStacks();
        return stack[0];
    }

    private static void Screenshot(Window w, string name)
    {
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("FORTH_IDE_SCREENSHOTS") is { } dir)
        {
            Directory.CreateDirectory(dir);
            frame!.Save(Path.Combine(dir, name));
        }
    }

    [AvaloniaFact]
    public void Notepad_example_edits_saves_and_asks_before_losing_work()
    {
        var forth = Load("notepad.fs", "notepad-test");
        forth.Run("build-window .Show/0");
        forth.Run("app-window");
        var w = Assert.IsType<Window>(forth.PopObject());

        Assert.Equal("Untitled - Forth Notepad", w.Title);
        Assert.Equal("Ln 1, Col 1", Text(forth, "position .Text"));
        Assert.Equal(4, Number(forth, "menubar .Items .Count"));

        // Typing marks the document as changed; the status bar follows the caret.
        forth.Run("editor $\\\" Hello from Forth!\\nSecond line\" .Text!");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();   // Avalonia raises TextChanged a moment later
        Assert.Equal("*Untitled - Forth Notepad", w.Title);
        forth.Run("editor 16 .CaretIndex! update-status");
        Assert.Equal("Ln 1, Col 17", Text(forth, "position .Text"));
        forth.Run("editor 20 .CaretIndex! update-status");
        Assert.Equal("Ln 2, Col 3", Text(forth, "position .Text"));
        Screenshot(w, "example-notepad.png");

        // Save and load.
        string path = Path.Combine(_dir, "note.txt");
        forth.PushObject(path);
        forth.Run("save-to");
        Assert.Equal("Hello from Forth!\nSecond line", File.ReadAllText(path));
        Assert.Equal("note.txt - Forth Notepad", w.Title);
        File.WriteAllText(path, "reloaded");
        forth.PushObject(path);
        forth.Run("load-file");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, Number(forth, "dirty @"));          // opening a file is not a change
        Assert.Equal("reloaded", Text(forth, "editor .Text"));
        Assert.Equal("note.txt - Forth Notepad", w.Title);

        // Edit menu commands.
        forth.Run("0 0 on-all 0 0 on-delete");
        Assert.Equal("", Text(forth, "editor .Text"));
        forth.Run("0 0 on-time");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.NotEqual("", Text(forth, "editor .Text"));

        // Word wrap follows the check-box item.
        forth.Run("MenuItem.new/0 dup true .IsChecked! 0 on-wrap");
        Assert.Equal(Avalonia.Media.TextWrapping.Wrap, ((TextBox)GetObject(forth, "editor")).TextWrapping);

        // New with unsaved changes asks first; "Don't save" then clears the text.
        Assert.Equal(-1, Number(forth, "dirty @"));
        forth.Run("0 0 on-new");
        Assert.NotEqual(0, Number(forth, "dialog"));
        Assert.NotEqual("", Text(forth, "editor .Text"));
        forth.Run("0 0 on-dlg-discard");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, Number(forth, "dialog"));
        Assert.Equal("", Text(forth, "editor .Text"));
        Assert.Equal("Untitled - Forth Notepad", w.Title);

        // Cancel keeps the text.
        forth.Run("editor $\" keep me\" .Text!");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        forth.Run("0 0 on-new 0 0 on-dlg-cancel");
        Assert.Equal("keep me", Text(forth, "editor .Text"));

        // Closing with unsaved changes asks too; "Don't save" closes the window.
        bool closed = false;
        w.Closed += (_, _) => closed = true;
        w.Close();
        Assert.False(closed);
        Assert.NotEqual(0, Number(forth, "dialog"));
        forth.Run("0 0 on-dlg-discard");
        Assert.True(closed);
        Assert.Empty(forth.Stack);
    }

    private static object? GetObject(ForthEngine forth, string code)
    {
        forth.Run(code);
        return forth.PopObject();
    }

    [AvaloniaFact]
    public void Blocks_example_moves_pieces_clears_rows_and_ends()
    {
        var forth = Load("blocks.fs", "blocks-test");
        forth.Run("42 Random.new/1 to rng  build-window .Show/0");
        var w = Assert.IsType<Window>(GetObject(forth, "app-window"));
        forth.Run("timer .Stop/0");                     // the test makes the moves itself
        Assert.Equal("Forth Blocks", w.Title);

        // A new piece starts at the top in the middle.
        Assert.Equal(3, Number(forth, "px @"));
        Assert.Equal(-1, Number(forth, "py @"));

        // Moving left stops at the wall.
        for (int i = 0; i < 12; i++) forth.Run("-1 0 shift drop");
        long left = Number(forth, "px @");
        Assert.Equal(0, Number(forth, "-1 0 shift"));
        Assert.Equal(left, Number(forth, "px @"));

        // Falling one row at a time, then a hard drop that scores 2 points a row.
        forth.Run("fall fall");
        Assert.Equal(1, Number(forth, "py @"));
        forth.Run("hard-drop draw");
        Assert.True(Number(forth, "score @") > 0);
        Assert.Equal(-1, Number(forth, "py @"));          // the next piece has started

        // A full bottom row is cleared, scores 100 at level 1, and the rows above move down.
        forth.Run(": fill-bottom cols 0 do 1 i rows 1- square ! loop ;  clear-well fill-bottom  2 3 rows 2 - square !");
        forth.Run("0 score ! clear-rows add-rows");
        Assert.Equal(100, Number(forth, "score @"));
        Assert.Equal(1, Number(forth, "lines @"));
        Assert.Equal(2, Number(forth, "3 rows 1- square @"));   // the square from the row above fell
        Assert.Equal(0, Number(forth, "3 rows 2 - square @"));

        // Ten rows reach level 2, which falls faster.
        forth.Run("9 lines ! 1 add-rows");
        Assert.Equal(2, Number(forth, "level @"));
        Assert.True(Number(forth, "speed") < 800);

        // Turning changes the piece's turn.
        forth.Run("new-game set-speed  turn @ rotate turn @");
        var turns = forth.Stack;
        forth.ClearStacks();
        Assert.NotEqual(turns[0], turns[1]);

        // Play a few pieces for the screenshot.
        forth.Run("-3 0 shift drop hard-drop  rotate 3 0 shift drop hard-drop  hard-drop  -1 0 shift drop rotate hard-drop  draw");
        Screenshot(w, "example-blocks.png");

        // When there is no room at the top, the game is over.
        forth.Run(": fill-top cols 0 do 1 i 0 square ! 1 i 1 square ! loop ;  fill-top spawn draw");
        Assert.Equal(-1, Number(forth, "over?  @"));
        Assert.Contains("GAME OVER", Text(forth, "message .Text"));

        // Enter starts a new game.
        forth.Run("new-game draw");
        Assert.Equal(0, Number(forth, "over? @"));
        Assert.Equal(0, Number(forth, "score @"));
        Assert.Empty(forth.Stack);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Examples_open_their_window_when_run_from_the_IDE()
    {
        var ide = new MainWindow { Width = 1000, Height = 700 };
        ide.Show();
        // The IDE runs Forth on its own thread; the example opens its window on the UI thread.
        var r = await ide.InterpretAsync($"include {Example("blocks.fs").Replace('\\', '/')}");
        Assert.True(r.Ok, r.Error + "\n" + ide.Console.OutputText);
        // Windows belong to the UI thread, so look at it from there.
        r = await ide.InterpretAsync(": check app-window .Title str> type space app-window .IsVisible .  timer .Stop/0  app-window .Close/0 ;");
        Assert.True(r.Ok, r.Error);
        r = await ide.InterpretAsync("Dispatcher.UIThread ' check Action.from .Invoke(Action)");
        Assert.True(r.Ok, r.Error);
        Assert.Contains("Forth Blocks -1", ide.Console.OutputText);
        ide.Close();
    }
}

using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Forth.Tools;

namespace Forth.Ide.Tests;

public class IdeTests
{
    internal const string Example = """
        \ Squares and sums: try F9 on a line, then F5
        : SQUARE ( n -- n*n )  DUP * ;
        : SUM-SQUARES ( n -- sum )
          0 SWAP 1+ 1 ?DO
            I SQUARE +
          LOOP ;
        : GREET ( -- )  ." Hello from Forth" CR ;
        $" a .NET string" .Length
        GREET  10 SUM-SQUARES
        """;

    internal static async Task Until(Func<bool> condition, int timeoutMs = 10000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException("condition not met");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Window_has_the_app_icon()
    {
        var w = new MainWindow();
        Assert.NotNull(w.Icon);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Repl_line_updates_console_stack_and_dictionary()
    {
        var w = new MainWindow();
        w.Show();
        var r = await w.InterpretAsync(": TRIPLE 3 * ;  7 TRIPLE 1 2");
        Assert.True(r.Ok, r.Error);
        Assert.Equal(["2", "1", "21"], w.Stacks.Current.Data.Select(i => i.Text));
        Assert.Contains(" ok", w.Console.OutputText);
        var words = (IEnumerable<WordInfo>)w.Dictionary.List.ItemsSource!;
        Assert.Equal("TRIPLE", words.First().Name);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Errors_are_reported_in_console_and_status()
    {
        var w = new MainWindow();
        w.Show();
        var r = await w.InterpretAsync("1 NOSUCHWORD");
        Assert.False(r.Ok);
        Assert.Contains("NOSUCHWORD", w.Console.OutputText);
        Assert.Contains("NOSUCHWORD", w.StatusText);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Running_a_file_colours_words_it_defines()
    {
        var w = new MainWindow();
        w.Show();
        var tab = w.CurrentTab!;
        tab.Editor.Document.Text = Example;
        tab.Reclassify();
        Assert.Equal(TokenKind.LocalWord, tab.Classified.Lines[8].First(s => s.Text == "GREET").Kind);
        Assert.Equal(TokenKind.DotNet, tab.Classified.Lines[7].First(s => s.Text == ".Length").Kind);
        var r = await w.RunCurrentAsync();
        Assert.True(r.Ok, r.Error);
        Assert.Equal(["385", "13"], w.Stacks.Current.Data.Select(i => i.Text));
        Assert.Contains("Hello from Forth", w.Console.OutputText);
        // After running, GREET is a dictionary word.
        Assert.Equal(TokenKind.Word, tab.Classified.Lines[8].First(s => s.Text == "GREET").Kind);
        Assert.Equal(3, tab.Classified.Definitions.Count);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Breakpoint_pauses_and_stepping_moves_the_marker()
    {
        var w = new MainWindow();
        w.Show();
        var tab = w.CurrentTab!;
        tab.Editor.Document.Text = Example;
        tab.ToggleBreakpoint(5);          // I SQUARE +
        var run = w.RunCurrentAsync();
        await Until(() => w.Pause != null);
        Assert.Equal(5, tab.ExecLine);
        Assert.Equal("I", w.Pause!.Location.Token);
        Assert.Contains("SUM-SQUARES", w.StatusText);

        w.Host.Debugger.StepOver();
        await Until(() => w.Pause is { Location.Token: "SQUARE" });
        w.Host.Debugger.StepInto();
        await Until(() => w.Pause is { Location.Token: "DUP" });
        Assert.Equal(2, tab.ExecLine);
        Assert.Equal("1", w.Stacks.Current.Data[0].Text);

        tab.ToggleBreakpoint(5);
        w.RunOrContinue();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(r.Ok, r.Error);
        Assert.Equal(0, tab.ExecLine);
        Assert.Equal("385", w.Stacks.Current.Data[0].Text);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Memory_view_dumps_a_variable()
    {
        var w = new MainWindow();
        w.Show();
        var r = await w.InterpretAsync("VARIABLE V  $41424344 V !");
        Assert.True(r.Ok, r.Error);
        w.Memory.Refresh();
        Assert.Contains("44 43 42 41", w.Memory.DumpText);
        w.Close();
    }
}

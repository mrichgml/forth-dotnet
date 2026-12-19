using Forth.Cli;
using Forth.Runtime;

namespace Forth.Tests;

/// <summary>
/// The interpreted mode (ForthEngine.Interpreted, forth --interpret): words run on the op
/// interpreter instead of being compiled to IL, and must behave exactly the same.
/// </summary>
public class InterpretedTests
{
    private static string RepoFile(params string[] parts)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Forth.slnx"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine([dir ?? throw new InvalidOperationException("repository not found"), .. parts]);
    }

    private static string Print(string source, bool interpreted)
    {
        var f = new ForthTestHost();
        f.Engine.Interpreted = interpreted;
        string output = "";
        var t = new Thread(() =>
        {
            try { output = f.Print(source); }
            catch (ForthException ex) { output = f.Output + $" error {ex.Code}"; }
        }, 64 * 1024 * 1024);
        t.Start();
        t.Join();
        return output + " | " + string.Join(" ", f.VM.DS[..f.VM.Sp]);
    }

    [Theory]
    [InlineData(": sq dup * ; 7 sq .")]
    [InlineData(": fib dup 2 < if exit then dup 1- recurse swap 2 - recurse + ; 20 fib .")]
    [InlineData(": t 10 0 do i . 2 +loop ; t")]
    [InlineData(": t 5 0 ?do 5 0 do i j * . loop loop ; t")]
    [InlineData(": t begin dup while 1- dup . repeat drop ; 5 t")]
    [InlineData(": t 0 begin 1+ dup 4 = until ; t .")]
    [InlineData(": t case 1 of .\" one\" endof 2 of .\" two\" endof .\" other\" endcase ; 1 t 2 t 3 t")]
    [InlineData(": t 10 0 do i 3 = if leave then i . loop ; t")]
    [InlineData(": t 10 0 do i 3 = if unloop exit then i . loop ; t")]
    [InlineData("variable v 5 v ! : t v @ 1+ v ! ; t t v @ .")]
    [InlineData("10 value x : t x 1+ to x ; t t x .")]
    [InlineData("3 constant three 1 2 2constant pair : t three pair + + ; t .")]
    [InlineData(": counter create , does> dup @ 1+ dup rot ! ; 0 counter c c c . c .")]
    [InlineData("defer d : a 1 ; : b 2 ; ' a is d : t d ; t . ' b is d t .")]
    [InlineData(": t 1 2 throw ; : u ['] t catch . ; 5 u .")]
    [InlineData(": t 1 0 / ; t")]
    [InlineData(": t s\" hello\" type 1.5e f. ; t")]
    [InlineData(": t <# 1234 0 # # #s #> type ; t")]
    [InlineData(": t ['] dup execute ; 3 t + .")]
    [InlineData(": t $\" .NET\" .Length ; t .")]
    [InlineData(": t 1 attempt 2 throw orelse 3 then ; t")]
    public void Interpreted_words_behave_like_compiled_ones(string source)
    {
        Assert.Equal(Print(source, interpreted: false), Print(source, interpreted: true));
    }

    [Fact]
    public void Interpreted_words_are_not_compiled_to_il()
    {
        var f = new ForthTestHost();
        f.Engine.Interpreted = true;
        f.Run(": sq dup * ;");
        Assert.Null(f.Engine.Find("SQ")!.Method);
        f.Engine.Interpreted = false;
        f.Run(": cube dup sq * ;");
        Assert.NotNull(f.Engine.Find("CUBE")!.Method);
        Assert.Equal([27L], f.Run("3 cube"));
    }

    [Fact]
    public void Interpreted_words_can_still_be_built_to_an_assembly()
    {
        var f = new ForthTestHost();
        f.Engine.Interpreted = true;
        f.Run(": sq dup * ; : main 9 sq . ;");
        string dir = Directory.CreateTempSubdirectory("forth-interp-").FullName;
        try
        {
            var r = f.Engine.Build(new Forth.Engine.Compilation.BuildOptions { OutputPath = Path.Combine(dir, "sq.dll"), EntryWord = "MAIN", Executable = true });
            Assert.Equal(2, r.WordCount);
            Assert.True(File.Exists(r.AssemblyPath));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Infinite_recursion_fails_cleanly_when_interpreted()
    {
        var f = new ForthTestHost();
        f.Engine.Interpreted = true;
        long code = 0;
        var t = new Thread(() => code = f.ErrorCode(": down 1+ recurse 1 + ; 0 down"), 16 * 1024 * 1024);
        t.Start();
        t.Join();
        Assert.Equal(ForthError.ReturnStackOverflow, code);
    }

    [Fact]
    public void Benchmark_example_gives_the_same_answers_every_way()
    {
        // Smaller sizes than MAIN uses, so the test is quick.
        string src = File.ReadAllText(RepoFile("examples", "benchmark.fs"));
        string check = src + "\n 20 fib . 3 sieves . 200 nested . 1000 collatz .";
        string compiled = Print(check, interpreted: false);
        Assert.Contains("6765 1028 ", compiled);
        Assert.Equal(compiled, Print(check, interpreted: true));
    }

    [Fact]
    public void Compare_table_lines_up_timings()
    {
        string interp = "Forth for .NET benchmark\nfib 34    900 ms   (5702887)\nsieve x2000  1000 ms   (1028)\n";
        string il = "Forth for .NET benchmark\nfib 34    100 ms   (5702887)\nsieve x2000  250 ms   (1028)\n";
        Assert.Equal([("fib 34", 900.0), ("sieve x2000", 1000.0)], CompareCommand.Timings(interp));
        var table = CompareCommand.Table([
            new(CompareCommand.Modes[0], true, interp, TimeSpan.FromMilliseconds(1900), null),
            new(CompareCommand.Modes[1], true, il, TimeSpan.FromMilliseconds(350), null),
            CompareCommand.ModeResult.Skipped(CompareCommand.Modes[3], "left out"),
        ]);
        var fib = table.Split('\n').First(l => l.StartsWith("fib 34"));
        Assert.Contains("900 ms", fib);
        Assert.Contains("100 ms", fib);
        Assert.Contains("9.0x", fib);
        Assert.Contains("Native: left out", table);
    }

    [Fact]
    public void Compare_command_runs_a_program_interpreted_and_as_il()
    {
        string dir = Directory.CreateTempSubdirectory("forth-compare-").FullName;
        string src = Path.Combine(dir, "tiny.fs");
        File.WriteAllText(src, ": main .\" busy 12 ms\" cr ;");
        var oldOut = Console.Out;
        var sw = new StringWriter();
        try
        {
            Console.SetOut(sw);
            Assert.Equal(0, CompareCommand.Run([src, "--no-native"]));
        }
        finally
        {
            Console.SetOut(oldOut);
            Directory.Delete(dir, true);
        }
        string output = sw.ToString();
        var row = output.Split('\n').Last(l => l.StartsWith("busy"));
        Assert.Equal(3, row.Split("12 ms").Length - 1); // interpreted, IL (REPL) and IL (dotnet)
        Assert.Contains("Native: left out", output);
    }
}

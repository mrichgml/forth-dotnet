using Forth.Runtime;
using Forth.Tools;

namespace Forth.Tests;

public class ToolsTests
{
    private static async Task<RunResult> Run(EngineHost host, string text, string path = "/tmp/test.fs")
    {
        var t = host.RunTextAsync(text, path);
        return await t.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Host_runs_code_and_reports_stacks_and_output()
    {
        using var host = new EngineHost();
        var output = new System.Text.StringBuilder();
        host.Output += s => { lock (output) output.Append(s); };
        var r = await host.InterpretLineAsync("1 2 3 .\" hi\" CR");
        Assert.True(r.Ok, r.Error);
        Assert.Equal(["3", "2", "1"], r.Stacks.Data.Select(i => i.Text));
        Assert.Contains("hi", output.ToString());
        r = await host.InterpretLineAsync("HEX FF");
        Assert.Equal("FF", r.Stacks.Data[0].Text);
        Assert.Equal("$FF", r.Stacks.Data[0].Hex);
        Assert.True(r.Stacks.Data[0].Changed);
        Assert.False(r.Stacks.Data[1].Changed);
        r = await host.InterpretLineAsync("DECIMAL 2DROP 2DROP");
        Assert.True(r.Ok, r.Error);
    }

    [Fact]
    public async Task Host_reports_errors_with_location()
    {
        using var host = new EngineHost();
        var r = await Run(host, "1 2\n: X FOO ;\n");
        Assert.False(r.Ok);
        Assert.Contains("FOO", r.Error);
        Assert.EndsWith(":2", r.Location);
    }

    [Fact]
    public async Task Snapshot_shows_objects_and_floats()
    {
        using var host = new EngineHost();
        var r = await host.InterpretLineAsync("$\" hello\" 1.5E0");
        Assert.True(r.Ok, r.Error);
        Assert.Equal("String", r.Stacks.Data[0].ObjectType);
        Assert.Equal("hello", r.Stacks.Data[0].ObjectText);
        Assert.Equal("1.5", r.Stacks.Floats[0].Text);
    }

    [Fact]
    public async Task Line_breakpoint_pauses_and_step_over_skips_calls()
    {
        using var host = new EngineHost();
        var pauses = new List<PauseInfo>();
        var paused = new SemaphoreSlim(0);
        host.Debugger.Paused += p => { lock (pauses) pauses.Add(p); paused.Release(); };
        string path = Path.GetFullPath("/tmp/bp.fs");
        host.Debugger.SetLineBreakpoint(path, 3, true);
        var run = host.RunTextAsync(": SQ DUP * ;\n: MAIN\n  3 SQ\n  4 SQ + ;\nMAIN", path);

        Assert.True(await paused.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(PauseReason.Breakpoint, pauses[0].Reason);
        Assert.Equal("MAIN", pauses[0].Location.Word);
        Assert.Equal("3", pauses[0].Location.Token);
        Assert.Equal(3, pauses[0].Location.Line);
        Assert.Equal(1, pauses[0].Depth);

        host.Debugger.StepOver();     // runs 3
        Assert.True(await paused.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("SQ", pauses[1].Location.Token);
        host.Debugger.StepOver();     // runs SQ as a whole
        Assert.True(await paused.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("4", pauses[2].Location.Token);
        Assert.Equal("9", pauses[2].Stacks.Data[0].Text);

        host.Debugger.Continue();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(r.Ok, r.Error);
        Assert.Equal("25", r.Stacks.Data[0].Text);
        Assert.Equal(0, host.Engine.VM.DebugDepth);
    }

    [Fact]
    public async Task Step_into_and_out_follow_calls()
    {
        using var host = new EngineHost();
        var pauses = new List<PauseInfo>();
        var paused = new SemaphoreSlim(0);
        host.Debugger.Paused += p => { lock (pauses) pauses.Add(p); paused.Release(); };
        host.Debugger.SetWordBreakpoint("MAIN", true);
        var run = host.RunTextAsync(": SQ DUP * ;\n: MAIN 3 SQ 1+ ;\nMAIN", "/tmp/step.fs");

        Assert.True(await paused.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("3", pauses[0].Location.Token);
        host.Debugger.StepInto();
        Assert.True(await paused.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("SQ", pauses[1].Location.Token);
        host.Debugger.StepInto();
        Assert.True(await paused.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("DUP", pauses[2].Location.Token);
        Assert.Equal("SQ", pauses[2].Location.Word);
        Assert.Equal(2, pauses[2].Depth);
        host.Debugger.StepOut();
        Assert.True(await paused.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("1+", pauses[3].Location.Token);
        Assert.Equal("9", pauses[3].Stacks.Data[0].Text);
        host.Debugger.Continue();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("10", r.Stacks.Data[0].Text);
    }

    [Fact]
    public async Task Stop_ends_a_paused_program_even_inside_catch_and_attempt()
    {
        using var host = new EngineHost();
        var paused = new SemaphoreSlim(0);
        host.Debugger.Paused += _ => paused.Release();
        host.Debugger.SetWordBreakpoint("INNER", true);
        var run = host.RunTextAsync(": INNER 1 ;\n: OUTER ATTEMPT ['] INNER CATCH ORELSE 2 THEN ;\nOUTER", "/tmp/stop.fs");
        Assert.True(await paused.WaitAsync(TimeSpan.FromSeconds(5)));
        host.Stop();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(r.Ok);
        Assert.Contains("interrupt", r.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(r.Stacks.Data);
        // The engine is usable afterwards.
        host.Debugger.SetWordBreakpoint("INNER", false);
        var r2 = await host.InterpretLineAsync("1 INNER +");
        Assert.True(r2.Ok, r2.Error);
        Assert.Equal("2", r2.Stacks.Data[0].Text);
    }

    [Fact]
    public async Task Stop_breaks_out_of_an_endless_loop()
    {
        using var host = new EngineHost();
        var run = host.RunTextAsync(": SPIN BEGIN 1 DROP AGAIN ;\nSPIN", "/tmp/spin.fs");
        await Task.Delay(300);
        Assert.True(host.IsRunning);
        host.Stop();
        var r = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(r.Ok);
    }

    [Fact]
    public async Task Input_is_provided_by_the_host()
    {
        using var host = new EngineHost();
        var asked = new SemaphoreSlim(0);
        host.InputRequested += () => asked.Release();
        var run = host.InterpretLineAsync("PAD 80 ACCEPT PAD SWAP TYPE KEY");
        Assert.True(await asked.WaitAsync(TimeSpan.FromSeconds(5)));
        host.ProvideInput("abc");
        Assert.True(await asked.WaitAsync(TimeSpan.FromSeconds(5)));
        host.ProvideInput("Z");
        var r = await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(r.Ok, r.Error);
        Assert.Equal((long)'Z', r.Stacks.Data[0].Value);
    }

    [Fact]
    public void Debug_hooks_do_not_change_results()
    {
        var e = new Forth.Engine.ForthEngine(TextWriter.Null) { DebugHooks = true };
        e.EvaluateText(": F DUP 2 < IF EXIT THEN DUP 1- RECURSE SWAP 2 - RECURSE + ;\n: G 10 0 DO I LOOP ;\n20 F G");
        Assert.Equal(11, e.VM.Sp);
        Assert.Equal(6765, e.VM.DS[0]);
        Assert.Equal(0, e.VM.DebugDepth);
    }

    [Fact]
    public void Classifier_colours_tokens()
    {
        var e = new Forth.Engine.ForthEngine(TextWriter.Null);
        e.EvaluateText(": OLD 1 ;");
        var dict = DictionarySnapshot.Take(e);
        var doc = SourceClassifier.Classify(
            "\\ a comment\n: NEW ( n -- n ) OLD DUP . .\" hi there\" IF THEN ;\nNEW 42 $FF 1.5E0 Math.Max/2 BOGUS\nVARIABLE V V @\n( multi\nline ) DROP",
            dict);
        TokenKind KindOf(int line, string text) => doc.Lines[line].First(s => s.Text == text).Kind;
        Assert.Equal(TokenKind.Comment, doc.Lines[0][0].Kind);
        Assert.Equal(TokenKind.Defining, KindOf(1, ":"));
        Assert.Equal(TokenKind.DefinedName, KindOf(1, "NEW"));
        Assert.Equal(TokenKind.Comment, KindOf(1, "( n -- n )"));
        Assert.Equal(TokenKind.Word, KindOf(1, "OLD"));
        Assert.Equal(TokenKind.String, KindOf(1, "hi there\""));
        Assert.Equal(TokenKind.Immediate, KindOf(1, "IF"));
        Assert.Equal(TokenKind.LocalWord, KindOf(2, "NEW"));
        Assert.Equal(TokenKind.Number, KindOf(2, "42"));
        Assert.Equal(TokenKind.Number, KindOf(2, "$FF"));
        Assert.Equal(TokenKind.Number, KindOf(2, "1.5E0"));
        Assert.Equal(TokenKind.DotNet, KindOf(2, "Math.Max/2"));
        Assert.Equal(TokenKind.Unknown, KindOf(2, "BOGUS"));
        Assert.Equal(TokenKind.LocalWord, doc.Lines[3].Last(s => s.Text == "V").Kind);
        Assert.Equal(TokenKind.Comment, doc.Lines[4][0].Kind);
        Assert.Equal(TokenKind.Comment, doc.Lines[5][0].Kind);
        Assert.Equal(TokenKind.Word, KindOf(5, "DROP"));
        var def = Assert.Single(doc.Definitions, d => d.Name == "NEW");
        Assert.Equal(1, def.StartLine);
        Assert.Equal(1, def.EndLine);
    }

    [Fact]
    public void FormatInBase_handles_negatives()
    {
        Assert.Equal("-FF", StackSnapshot.FormatInBase(-255, 16));
        Assert.Equal("101", StackSnapshot.FormatInBase(5, 2));
        Assert.Equal("-8000000000000000", StackSnapshot.FormatInBase(long.MinValue, 16));
    }
}

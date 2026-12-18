using Forth.Engine.Compilation;
using Forth.Runtime;

namespace Forth.Tests;

/// <summary>ATTEMPT ... ORELSE ... THEN: rollback of stacks, memory, dictionary and output.</summary>
public class ReversibleTests
{
    private const string Account = """
        variable balance  100 balance !
        : withdraw ( n -- ) balance @ over < if drop -1 throw then negate balance +! ;
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Failed_fast_path_is_rolled_back_and_safe_path_runs(bool optimize)
    {
        var h = new ForthTestHost(optimize: optimize);
        h.Run(Account);
        h.Run("""
            : risky ." risky " 30 balance +! 1000 withdraw ;
            : pay 1 2 ATTEMPT 99 risky ORELSE ." safe " 10 withdraw THEN ;
            """);
        Assert.Equal("safe ", h.Print("pay"));
        Assert.Equal(new long[] { 1, 2, 90 }, h.Run("balance @"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Successful_fast_path_keeps_its_effects(bool optimize)
    {
        var h = new ForthTestHost(optimize: optimize);
        h.Run(Account);
        h.Run(""": pay ATTEMPT ." fast " 5 withdraw ORELSE ." never " THEN ;""");
        Assert.Equal("fast ", h.Print("pay"));
        Assert.Equal(new long[] { 95 }, h.Run("balance @"));
    }

    [Fact]
    public void Nested_attempts_unwind_only_to_their_own_checkpoint()
    {
        var h = new ForthTestHost();
        h.Run(Account);
        h.Run("""
            : nested
              ATTEMPT
                ATTEMPT 7 balance ! 1 throw ORELSE ." inner " THEN
                balance @ .  50 balance !  2 throw
              ORELSE ." outer " balance @ . THEN ;
            """);
        Assert.Equal("outer 100 ", h.Print("nested"));
    }

    [Fact]
    public void Inner_success_is_undone_by_outer_failure()
    {
        var h = new ForthTestHost();
        h.Run(Account);
        h.Run(": n ATTEMPT ATTEMPT 7 balance ! ORELSE THEN 1 throw ORELSE THEN balance @ ;");
        Assert.Equal(new long[] { 100 }, h.Run("n"));
    }

    [Fact]
    public void Bulk_memory_writes_are_restored()
    {
        var h = new ForthTestHost();
        h.Run("""
            create buf 8 allot  buf 8 char a fill
            : scribble ATTEMPT buf 8 [char] z fill  s" 1234" buf swap move  [char] q buf 7 + c!  1 throw ORELSE THEN ;
            scribble
            """);
        Assert.Equal("aaaaaaaa", h.Print("buf 8 type"));
    }

    [Fact]
    public void Here_and_new_words_are_rolled_back()
    {
        var h = new ForthTestHost();
        h.Run(": define ATTEMPT 100 allot s\" : temp 1 ;\" evaluate 1 throw ORELSE THEN ;");
        long before = h.Run("here")[0];
        h.Run("drop define");
        Assert.Equal(new long[] { before }, h.Run("here"));
        Assert.Equal(ForthError.UndefinedWord, h.ErrorCode("temp"));
    }

    [Fact]
    public void Float_stack_is_restored()
    {
        var h = new ForthTestHost();
        h.Run(": fl 1e ATTEMPT fdrop 2e 3e 1 throw ORELSE THEN fdepth ;");
        Assert.Equal("1 1. ", h.Print("fl . f."));
    }

    [Fact]
    public void Exit_inside_attempt_commits()
    {
        var h = new ForthTestHost();
        h.Run(Account);
        h.Run(": early ATTEMPT 3 withdraw 42 exit ORELSE 0 THEN 0 ;");
        Assert.Equal(new long[] { 42, 97 }, h.Run("early balance @"));
        Assert.Equal("ok ", h.Print("early drop .\" ok \""));
    }

    [Fact]
    public void Output_of_a_failed_attempt_is_discarded()
    {
        var h = new ForthTestHost();
        h.Run(": loud ATTEMPT .\" hidden \" 1 throw ORELSE .\" shown \" THEN ;");
        Assert.Equal("shown ", h.Print("loud"));
    }

    [Fact]
    public void On_undo_runs_compensations_in_reverse_order()
    {
        var h = new ForthTestHost();
        h.Run(":noname .\" a \" ; constant ua  :noname .\" b \" ; constant ub");
        h.Run(": comp ATTEMPT ua on-undo ub on-undo 1 throw ORELSE .\" safe \" THEN ;");
        Assert.Equal("b a safe ", h.Print("comp"));
        h.Run(": ok-path ATTEMPT ua on-undo ORELSE THEN ;");
        Assert.Equal("", h.Print("ok-path"));
    }

    [Fact]
    public void Effects_that_cannot_be_undone_are_refused()
    {
        var h = new ForthTestHost();
        h.Run("USING System");
        h.Run(": io ATTEMPT $\" x\" Console.WriteLine/1 ORELSE .\" no \" THEN ;");
        Assert.Equal(ForthError.EffectInAttempt, h.ErrorCode("io"));
        h.Run(": k ATTEMPT key ORELSE 0 THEN ;");
        Assert.Equal(ForthError.EffectInAttempt, h.ErrorCode("k"));
        h.Run(": pure ATTEMPT 16e Math.Sqrt/1 f. $\" ab\" .ToUpper obj. ORELSE THEN ;");
        Assert.Equal("4. AB ", h.Print("pure"));
    }

    [Fact]
    public void Control_structures_cannot_cross_the_attempt()
    {
        var h = new ForthTestHost();
        Assert.Equal(ForthError.ControlStructureMismatch, h.ErrorCode(": a 10 0 do ATTEMPT leave ORELSE THEN loop ;"));
        Assert.Equal(ForthError.ControlStructureMismatch, h.ErrorCode(": b 1 if ATTEMPT then ORELSE THEN ;"));
        Assert.Equal(ForthError.ControlStructureMismatch, h.ErrorCode(": c ATTEMPT 1 THEN ;"));
    }

    [Fact]
    public void Loops_and_branches_inside_the_attempt_work()
    {
        var h = new ForthTestHost();
        h.Run(": sum ATTEMPT 0 10 0 do i 5 = if 1 throw then i + loop ORELSE -1 THEN ;");
        h.Run(": sum2 ATTEMPT 0 5 0 do i + loop ORELSE -1 THEN ;");
        Assert.Equal(new long[] { -1, 10 }, h.Run("sum sum2"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Compiled_attempts_behave_the_same(bool optimize)
    {
        var h = new ForthTestHost(optimize: optimize);
        h.Run(Account);
        h.Run("""
            : risky ." risky " 30 balance +! 1000 withdraw ;
            : pay ATTEMPT risky ORELSE ." safe " 10 withdraw THEN balance @ . ;
            : early ATTEMPT 1 withdraw 7 exit ORELSE 0 THEN 0 ;
            : main pay early . balance @ . ;
            """);
        string dir = Directory.CreateTempSubdirectory("forth-rev").FullName;
        try
        {
            var r = h.Engine.Build(new BuildOptions { OutputPath = Path.Combine(dir, "rev.dll"), Optimize = optimize });
            var alc = new System.Runtime.Loader.AssemblyLoadContext("rev", isCollectible: true);
            try
            {
                var type = alc.LoadFromAssemblyPath(r.AssemblyPath).GetType(r.TypeName, true)!;
                var vm = (ForthVM)type.GetMethod("CreateVM")!.Invoke(null, null)!;
                var output = new StringWriter();
                vm.Out = output;
                vm.ExecuteXt(h.Engine.Find("main")!.Xt);
                Assert.Equal("safe 90 7 89 ", output.ToString());
            }
            finally
            {
                alc.Unload();
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Assert.Equal("safe 90 7 89 ", h.Print("main"));
    }
}

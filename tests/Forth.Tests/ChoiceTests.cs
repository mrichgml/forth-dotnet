using Forth.Runtime;

namespace Forth.Tests;

/// <summary>
/// RVM-style choice and guards, after Bill Stoddart's RVM-Forth: --> , <CHOICE [] CHOICE>,
/// REV~ and MAGIC. Several tests are the examples from the RVM-Forth manual.
/// </summary>
public class ChoiceTests
{
    internal const string Pythagoras = """
        : pyth ( -- )  \ the first x y z in 3..10 with x*x + y*y = z*z
          <choice 3 [] 4 [] 5 [] 6 [] 7 [] 8 choice>
          <choice 3 [] 4 [] 5 [] 6 [] 7 [] 8 choice>
          <choice 3 [] 4 [] 5 [] 6 [] 7 [] 8 [] 9 [] 10 choice>
          >r 2dup dup * swap dup * + r@ dup * = --> r> rot . swap . . ;
        """;

    private static ForthTestHost Host(bool optimize = true, bool interpreted = false)
    {
        var h = new ForthTestHost(optimize: optimize);
        h.Engine.Interpreted = interpreted;
        return h;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Failing_guard_tries_each_alternative_then_is_infeasible(bool optimize)
    {
        // RVM-Forth manual, 6.2: T1 prints 10 5 8 and answers ko.
        var h = Host(optimize);
        h.Run(": t1 <choice 10 [] 5 [] 8 choice> . false --> ;");
        Assert.Equal(ForthError.Infeasible, h.ErrorCode("t1"));
        Assert.Equal("10 5 8 ", h.Output);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Guarded_choice_works_like_if_else(bool optimize)
    {
        // RVM-Forth manual, 6.2: ORDER puts the smaller of two numbers on top.
        var h = Host(optimize);
        h.Run("""
            variable x variable y
            : order ( n1 n2 -- n3 n4 )
              y ! x !
              <choice  x @ y @ < -->  y @ x @
              []       x @ y @ < invert -->  x @ y @
              choice> ;
            """);
        Assert.Equal([5L, 2L], h.Run("5 2 order"));
        Assert.Equal([5L, 2L, 5L, 2L], h.Run("2 5 order"));
    }

    [Fact]
    public void Later_choices_are_revised_first()
    {
        var h = Host();
        h.Run(Pythagoras);
        Assert.Equal("3 4 5 ", h.Print("pyth"));
    }

    [Fact]
    public void Rev_tilde_tries_the_flag_then_its_inverse()
    {
        // RVM-Forth manual, 6.4: TRUE REV~ IF S ELSE T THEN tries S first, then T.
        var h = Host();
        h.Run(": t true rev~ if .\" S \" 1 else .\" T \" 2 then dup 2 = --> ;");
        Assert.Equal([2L], h.Run("t"));
        Assert.Equal("S T ", h.Output);
    }

    [Fact]
    public void Magic_reverses_unconditionally()
    {
        var h = Host();
        h.Run(": t <choice .\" choice 1 \" [] .\" choice 2 \" [] .\" choice 3\" choice> magic ;");
        Assert.Equal(ForthError.Infeasible, h.ErrorCode("t"));
        Assert.Equal("choice 1 choice 2 choice 3", h.Output);
    }

    [Fact]
    public void Memory_and_all_stack_items_are_restored_on_backtracking()
    {
        // RVM-Forth only restores the top two stack items (manual 23.4, example T1); here all are.
        var h = Host();
        h.Run("""
            variable v
            : t ( -- )  1 2  0 v !
              <choice 3 [] 4 [] 5 choice>  dup v +!  + +  v @ .  8 = --> ;
            """);
        Assert.Equal("3 4 5 ", h.Print("t"));
        Assert.Equal([5L], h.Run("v @"));
    }

    [Fact]
    public void Here_and_new_words_are_undone()
    {
        var h = Host();
        h.Run(": t here <choice 100 allot [] 8 allot choice> here over - 8 = --> here swap - ;");
        Assert.Equal([8L], h.Run("t"));
    }

    [Fact]
    public void Exit_and_loops_inside_the_choice_region_work()
    {
        var h = Host();
        h.Run("""
            : t ( -- n )
              <choice 1 [] 2 [] 3 choice>
              0 over 0 do i + loop      \ sum 0..n-1
              dup 3 = if drop exit then
              false --> ;
            """);
        Assert.Equal([3L], h.Run("t"));
    }

    [Fact]
    public void Other_exceptions_pass_through_without_trying_other_alternatives()
    {
        var h = Host();
        h.Run(": t <choice .\" a \" [] .\" b \" choice> 7 throw ;");
        Assert.Equal(7, h.ErrorCode("t"));
        Assert.Equal("a ", h.Output);
        Assert.Equal([7L, 0L], h.Run("' t catch  0"));
        Assert.Equal(0, h.VM.TrailDepth - 0); // nothing left recording
    }

    [Fact]
    public void Catch_and_attempt_see_an_infeasible_computation()
    {
        var h = Host();
        h.Run(": none <choice 1 [] 2 choice> 3 = --> ;");
        Assert.Equal([(long)ForthError.Infeasible], h.Run("' none catch"));
        h.Run(": pay attempt none 1 orelse 2 then ;");
        Assert.Equal([(long)ForthError.Infeasible, 2L], h.Run("pay"));
    }

    [Fact]
    public void Choice_does_not_hold_back_output_or_refuse_effects()
    {
        var h = Host();
        h.Run(": t <choice .\" first \" [] .\" second \" choice> attempting? ;");
        Assert.Equal([0L], h.Run("t"));
        Assert.Equal("first ", h.Output);
    }

    [Fact]
    public void A_choice_in_a_word_that_has_returned_is_not_revisited()
    {
        // Full RVM backtracking would revisit SMALL; this version does not (see docs/choice.md).
        var h = Host();
        h.Run(": small <choice 1 [] 2 [] 3 choice> ;  : pick3 small dup 3 = --> ;");
        Assert.Equal(ForthError.Infeasible, h.ErrorCode("pick3"));
    }

    [Fact]
    public void Choice_inside_another_control_structure_is_refused()
    {
        var h = Host();
        Assert.Equal(ForthError.ControlStructureMismatch, h.ErrorCode(": t 1 if <choice 1 [] 2 choice> then ;"));
    }

    [Fact]
    public void Interpreted_mode_compiles_choice_points_to_il()
    {
        var h = Host(interpreted: true);
        h.Run(Pythagoras);
        Assert.Equal("3 4 5 ", h.Print("pyth"));
    }

    [Fact]
    public void Choice_points_work_with_debug_hooks()
    {
        var h = Host();
        h.Engine.DebugHooks = true;
        h.VM.Debugger = new Forth.Tools.ForthDebugger();
        h.Run(Pythagoras);
        Assert.Equal("3 4 5 ", h.Print("pyth"));
        Assert.Equal(0, h.VM.DebugDepth);
    }

    [Fact]
    public void Stack_comment_check_understands_choices()
    {
        var h = Host();
        h.Run(": small ( -- n ) <choice 1 [] 2 [] 3 choice> ;");
        Assert.DoesNotContain("Warning", h.Output);
        h.Run(": bad ( -- ) <choice 1 [] 2 choice> ;");
        Assert.Contains("Warning", h.Output);
    }

    [Fact]
    public void Choice_example_colours_the_map()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Forth.slnx"))) dir = Path.GetDirectoryName(dir);
        var h = Host();
        h.Engine.IncludeFile(Path.Combine(dir!, "examples", "choice.fs"));
        Assert.Contains("A red  B green  C green  D blue  E red", h.Output);
        Assert.Contains("one two three -> -516", h.Output);
        Assert.Contains("trying even... odd", h.Output);
    }
}

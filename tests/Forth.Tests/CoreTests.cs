using Forth.Runtime;

namespace Forth.Tests;

public class CoreTests
{
    [Theory]
    [InlineData("1 2 +", new long[] { 3 })]
    [InlineData("7 3 -", new long[] { 4 })]
    [InlineData("6 7 *", new long[] { 42 })]
    [InlineData("-7 2 /", new long[] { -3 })]
    [InlineData("-7 2 MOD", new long[] { -1 })]
    [InlineData("1 2 SWAP", new long[] { 2, 1 })]
    [InlineData("1 2 3 ROT", new long[] { 2, 3, 1 })]
    [InlineData("1 2 OVER", new long[] { 1, 2, 1 })]
    [InlineData("5 DUP", new long[] { 5, 5 })]
    [InlineData("1 2 = 3 3 =", new long[] { 0, -1 })]
    [InlineData("$FF #10 %101", new long[] { 255, 10, 5 })]
    [InlineData("'A'", new long[] { 65 })]
    [InlineData("1. ", new long[] { 1, 0 })]
    [InlineData("-1.", new long[] { -1, -1 })]
    public void Arithmetic_and_stack(string source, long[] expected)
    {
        Assert.Equal(expected, new ForthTestHost().Run(source));
    }

    [Fact]
    public void Colon_definitions_compile_and_run()
    {
        var f = new ForthTestHost();
        Assert.Equal(new long[] { 49 }, f.Run(": SQUARE DUP * ; 7 SQUARE"));
    }

    [Fact]
    public void Recursion_works()
    {
        var f = new ForthTestHost();
        Assert.Equal(new long[] { 3628800 }, f.Run(": FACT DUP 1 > IF DUP 1- RECURSE * THEN ; 10 FACT"));
    }

    [Fact]
    public void Redefinition_uses_previous_definition_inside_itself()
    {
        var f = new ForthTestHost();
        Assert.Equal(new long[] { 123, 234 }, f.Run(": GDX 123 ; : GDX GDX 234 ; GDX"));
    }

    [Fact]
    public void Loops_and_conditionals()
    {
        var f = new ForthTestHost();
        Assert.Equal("0 1 2 3 4 ", f.Print(": T 5 0 DO I . LOOP ; T"));
        Assert.Equal("10 8 6 4 2 0 ", f.Print(": T2 0 10 DO I . -2 +LOOP ; T2"));
        Assert.Equal(new long[] { 5 }, f.Run(": T3 0 BEGIN 1+ DUP 5 = UNTIL ; T3"));
        Assert.Equal(new long[] { 2 }, f.Run("DROP : T4 10 0 DO I 2 = IF I LEAVE THEN LOOP ; T4"));
    }

    [Fact]
    public void Question_do_skips_empty_loop()
    {
        var f = new ForthTestHost();
        Assert.Equal("", f.Print(": T 3 3 ?DO I . LOOP ; T"));
    }

    [Fact]
    public void Case_statement()
    {
        var f = new ForthTestHost();
        f.Run(": T CASE 1 OF 10 ENDOF 2 OF 20 ENDOF 99 SWAP ENDCASE ;");
        Assert.Equal(new long[] { 10, 20, 99 }, f.Run("1 T 2 T 3 T"));
    }

    [Fact]
    public void Create_does()
    {
        var f = new ForthTestHost();
        f.Run(": CONST CREATE , DOES> @ ; 42 CONST ANSWER");
        Assert.Equal(new long[] { 42, 84 }, f.Run("ANSWER : T ANSWER 2* ; T"));
    }

    [Fact]
    public void Variables_values_and_defer()
    {
        var f = new ForthTestHost();
        Assert.Equal(new long[] { 7 }, f.Run("VARIABLE V 7 V ! V @"));
        Assert.Equal(new long[] { 7, 5, 6 }, f.Run("5 VALUE X X 6 TO X X"));
        Assert.Equal(new long[] { 7, 5, 6, 3 }, f.Run("DEFER D ' 1+ IS D 2 D"));
    }

    [Fact]
    public void Catch_and_throw()
    {
        var f = new ForthTestHost();
        Assert.Equal(new long[] { 99 }, f.Run(": T 99 THROW ; ' T CATCH"));
        Assert.Equal(new long[] { 99, 5, 0 }, f.Run(": U 5 ; ' U CATCH"));
    }

    [Fact]
    public void Division_by_zero_is_caught_as_minus_ten()
    {
        var f = new ForthTestHost();
        Assert.Equal(new long[] { -10 }, f.Run(": T 1 0 / ; ' T CATCH"));
    }

    [Fact]
    public void Strings_and_output()
    {
        var f = new ForthTestHost();
        Assert.Equal("Hello, Forth", f.Print(": T .\" Hello, \" S\" Forth\" TYPE ; T"));
        Assert.Equal("a\tb", f.Print("S\\\" a\\tb\" TYPE"));
        Assert.Equal("-42 ", f.Print("-42 ."));
        Assert.Equal("FF ", f.Print("255 HEX . DECIMAL"));
        Assert.Equal("<3> 1 2 3 ", f.Print("1 2 3 .S"));
    }

    [Fact]
    public void Errors_have_standard_codes()
    {
        var f = new ForthTestHost();
        Assert.Equal(ForthError.UndefinedWord, f.ErrorCode("NO-SUCH-WORD"));
        Assert.Equal(ForthError.StackUnderflow, f.ErrorCode("DROP"));
        Assert.Equal(ForthError.InterpretingCompileOnly, f.ErrorCode("IF"));
        Assert.Equal(ForthError.ControlStructureMismatch, f.ErrorCode(": T IF ;"));
    }

    [Fact]
    public void Engine_recovers_after_an_error_during_compilation()
    {
        var f = new ForthTestHost();
        f.ErrorCode(": BROKEN 1 NOPE ;");
        Assert.False(f.Engine.IsCompiling);
        Assert.Equal(new long[] { 3 }, f.Run("1 2 +"));
    }

    [Fact]
    public void Repl_lines_can_continue_a_definition()
    {
        var f = new ForthTestHost();
        f.Engine.InterpretLine(": T");
        Assert.True(f.Engine.IsCompiling);
        f.Engine.InterpretLine("  42 ;");
        f.Engine.InterpretLine("T");
        Assert.Equal(42, f.VM.Pop());
    }

    [Fact]
    public void Deep_recursion_throws_instead_of_crashing()
    {
        var f = new ForthTestHost();
        long code = 0;
        // Not a tail call: in Release builds the JIT may turn "RECURSE ;" into a loop.
        var t = new Thread(() => code = f.Run(": DEEP RECURSE 0 DROP ; ' DEEP CATCH")[^1], 16 * 1024 * 1024);
        t.Start();
        t.Join();
        Assert.Equal(ForthError.ReturnStackOverflow, code);
    }

    [Fact]
    public void Marker_forgets_later_definitions()
    {
        var f = new ForthTestHost();
        f.Run("MARKER M : LATER 1 ; M");
        Assert.Equal(ForthError.UndefinedWord, f.ErrorCode("LATER"));
    }

    [Fact]
    public void Help_shows_stack_effect()
    {
        var f = new ForthTestHost();
        Assert.Contains("( x -- x x )", f.Print("HELP DUP"));
    }
}

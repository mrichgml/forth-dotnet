using Forth.Engine;

namespace Forth.Tests;

public class StackEffectTests
{
    [Theory]
    [InlineData("( n -- n*n )", 1, 1)]
    [InlineData("( a b -- )", 2, 0)]
    [InlineData("( d1 d2 -- d3 )", 4, 2)]
    [InlineData("( \"name\" -- )", 0, 0)]
    [InlineData("( x -- ) ( R: -- x )", 1, 0)]
    [InlineData("( F: r -- r r )", 0, 0)]
    [InlineData("( c-addr u -- ud flag )", 2, 3)]
    public void Parses_stack_comments(string effect, int @in, int @out) =>
        Assert.Equal((@in, @out), StackEffects.Parse(effect));

    [Theory]
    [InlineData("( x -- 0 | x x )")]
    [InlineData("( i*x xt -- j*x )")]
    [InlineData("( x1 ... xn n -- )")]
    [InlineData("no dashes")]
    public void Gives_up_on_variable_effects(string effect) => Assert.Null(StackEffects.Parse(effect));

    private static string Compile(string source)
    {
        var f = new ForthTestHost();
        return f.Print(source);
    }

    [Theory]
    [InlineData(": SQ ( n -- n*n ) DUP * ;")]
    [InlineData(": ABS2 ( n -- u ) DUP 0< IF NEGATE THEN ;")]
    [InlineData(": SUM ( n -- sum ) 0 SWAP 0 ?DO I + LOOP ;")]
    [InlineData(": CNT ( n -- n' ) BEGIN DUP 0> WHILE 1- REPEAT ;")]
    [InlineData(": FIND1 ( n -- f ) 10 0 DO DUP I = IF DROP TRUE UNLOOP EXIT THEN LOOP DROP FALSE ;")]
    [InlineData(": CL ( n -- c ) CASE 1 OF 10 ENDOF 2 OF 20 ENDOF 0 SWAP ENDCASE ;")]
    [InlineData(": FACT ( n -- n! ) DUP 1 > IF DUP 1- RECURSE * THEN ;")]
    [InlineData(": NOCOMMENT DUP DUP ;")]
    [InlineData(": EXE ( xt -- ) EXECUTE ;")]
    [InlineData(": STR ( -- c-addr u ) S\" hi\" ;")]
    public void Matching_definitions_give_no_warning(string source) =>
        Assert.DoesNotContain("Warning", Compile(source));

    [Theory]
    [InlineData(": SQ ( n -- n*n ) DUP DUP * ;", "changes it by +1")]
    [InlineData(": ADD3 ( a b c -- sum ) + ;", "changes the stack by -2, but its code changes it by -1")]
    [InlineData(": L ( n -- x ) 0 DO LOOP ;", "but its code changes it by -1")]
    public void Mismatches_are_reported(string source, string detail)
    {
        string output = Compile(source);
        Assert.Contains("Warning", output);
        Assert.Contains(detail, output);
    }

    [Fact]
    public void Stack_comment_is_recorded_as_the_words_effect()
    {
        var f = new ForthTestHost();
        f.Run(": SQ ( n -- n*n ) DUP * ;");
        Assert.Equal("( n -- n*n )", f.Engine.Find("SQ")!.Effect);
    }

    [Fact]
    public void Check_can_be_turned_off()
    {
        var f = new ForthTestHost();
        f.Engine.CheckStackEffects = false;
        Assert.DoesNotContain("Warning", f.Print(": SQ ( n -- n*n ) DUP DUP * ;"));
    }
}

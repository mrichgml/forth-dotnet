using Forth.Engine;
using Forth.Runtime;

namespace Forth.Tests;

public class EmbeddingTests
{
    [Fact]
    public void Run_returns_the_stack_bottom_first()
    {
        var forth = ForthEngine.CreateQuiet();
        Assert.Equal([1L, 2L, 3L], forth.Run("1 2 3"));
        Assert.Equal([1L, 5L], forth.Run("+"));
        forth.ClearStacks();
        Assert.Empty(forth.Stack);
    }

    [Fact]
    public void Run_handles_definitions_over_several_lines()
    {
        var forth = ForthEngine.CreateQuiet();
        forth.Run("""
            : square ( n -- n*n )
              dup * ;
            """);
        Assert.Equal([49L], forth.Run("7 square"));
        Assert.Equal(144, forth.Call("square", 12));
    }

    [Fact]
    public void Capture_returns_printed_text_and_restores_output()
    {
        var sw = new StringWriter();
        var forth = new ForthEngine(sw);
        Assert.Equal("Hello 42 ", forth.Capture(".\" Hello \" 42 ."));
        forth.Run("1 .");
        Assert.Equal("1 ", sw.ToString());
    }

    [Fact]
    public void Errors_throw_ForthException_and_empty_the_stack()
    {
        var forth = ForthEngine.CreateQuiet();
        forth.Run("1 2");
        var ex = Assert.Throws<ForthException>(() => forth.Run("nosuchword"));
        Assert.Equal(ForthError.UndefinedWord, ex.Code);
        ex = Assert.Throws<ForthException>(() => forth.Run("10 0 /"));
        Assert.Equal(-10, ex.Code);
        Assert.Equal("Division by zero", ex.Message);
        Assert.Empty(forth.Stack);
        Assert.Throws<ForthException>(() => forth.Call("nosuchword"));
        Assert.Throws<ForthException>(() => forth.Call("drop"));
        Assert.Equal(0, forth.Depth);
    }

    [Fact]
    public void Strings_floats_and_objects_cross_the_boundary()
    {
        var forth = ForthEngine.CreateQuiet();
        forth.PushString("héllo");
        forth.Execute("dup");
        Assert.Equal(6, forth.Pop());
        Assert.Equal("héllo", forth.PopString());
        forth.Run("s\" from forth\"");
        Assert.Equal("from forth", forth.PopString());
        forth.PushFloat(1.5);
        forth.Run("2e f*");
        Assert.Equal(3.0, forth.PopFloat());
        var list = new List<int> { 4, 5 };
        forth.PushObject(list);
        Assert.Same(list, forth.PopObject());
    }

    [Fact]
    public void Define_adds_a_word_written_in_CSharp()
    {
        var forth = ForthEngine.CreateQuiet();
        forth.Define("TRIPLE", vm => vm.Push(vm.Pop() * 3), "( n -- 3n )");
        Assert.Equal([21L], forth.Run("7 TRIPLE"));
        forth.ClearStacks();
        // Callable from compiled colon definitions too.
        forth.Run(": nine 3 triple ;");
        Assert.Equal(9, forth.Call("nine"));
    }

    [Fact]
    public void Define_with_a_delegate_marshals_arguments()
    {
        var forth = ForthEngine.CreateQuiet();
        forth.Define("ADD", (long a, long b) => a - b + 2 * b);   // a + b, with order checked
        forth.Define("SUB", (long a, long b) => a - b);
        forth.Define("SHOUT", (string s) => s.ToUpperInvariant() + "!");
        forth.Define("HYPOT", (double x, double y) => Math.Sqrt(x * x + y * y));
        forth.Define("EVEN?", (long n) => n % 2 == 0);
        int calls = 0;
        forth.Define("TICK", () => { calls++; });

        Assert.Equal(7, forth.Call("ADD", 3, 4));
        Assert.Equal(6, forth.Call("SUB", 10, 4));
        forth.Run("s\" hi\" SHOUT");
        Assert.Equal("HI!", forth.PopString());
        forth.Run("3e 4e HYPOT");
        Assert.Equal(5.0, forth.PopFloat());
        Assert.Equal(-1, forth.Call("EVEN?", 4));
        Assert.Equal(0, forth.Call("EVEN?", 3));
        forth.Run(": twice tick tick ; twice");
        Assert.Equal(2, calls);
        Assert.Equal("( a b -- x )", forth.Find("SUB")!.Effect);
        Assert.Equal("( -- ) ( F: x y -- r )", forth.Find("HYPOT")!.Effect);
    }

    [Fact]
    public void Exceptions_from_CSharp_words_become_Forth_errors()
    {
        var forth = ForthEngine.CreateQuiet();
        forth.Define("BOOM", new Action(() => throw new InvalidOperationException("bad")));
        var ex = Assert.Throws<ForthException>(() => forth.Run("BOOM"));
        Assert.Contains("bad", ex.Message);
        Assert.IsType<InvalidOperationException>(ex.InnerException);
        // And CATCH can handle them inside Forth.
        Assert.Equal([1L], forth.Run("' BOOM CATCH 0<> 1 AND"));
    }
}

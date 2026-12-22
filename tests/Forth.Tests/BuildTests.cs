using System.Reflection;
using System.Runtime.Loader;
using Forth.Engine;
using Forth.Engine.Compilation;
using Forth.Runtime;

namespace Forth.Tests;

/// <summary>
/// Saves programs to an assembly, loads it back and checks that the compiled
/// code prints exactly what the interpreter prints.
/// </summary>
public sealed class BuildTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("forth-build-test").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private const string Program = """
        : square ( n -- n*n ) dup * ;
        variable total
        : CONST CREATE , DOES> @ ;
        42 CONST ANSWER
        defer greeting
        : hello ." Hello" cr ;
        ' hello is greeting
        : fib ( n -- f ) dup 2 < if exit then dup 1- recurse swap 2 - recurse + ;
        : classify ( n -- ) case 0 of ." zero" endof 1 of ." one" endof ." many" endcase space ;
        create table 10 , 20 , 30 ,
        : sum-table 0 3 0 do table i cells + @ + loop ;
        2 constant two  5 value five
        : bump five 1+ to five ;
        : safe-div ( a b -- ) ['] / catch if 2drop ." div-error" else . then ;
        : main
          greeting
          7 square . cr
          0 total ! 11 1 do i total +! loop total @ . cr
          ANSWER . cr
          s" strings work" type cr
          10 0 do i 2 mod if i . then loop cr
          20 fib . cr
          0 classify 1 classify 7 classify cr
          sum-table . two . bump five . cr
          10 2 safe-div 1 0 safe-div cr
          -7 2 / . -7 2 mod . 7 -2 /mod . . cr
          1 begin dup 100 < while 2* repeat . cr
          5 0 do 5 0 do i j = if leave then i . loop loop cr
          -1 0 do i . -1 +loop cr ;
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Compiled_program_prints_what_the_interpreter_prints(bool optimize)
    {
        var host = new ForthTestHost(optimize: optimize);
        host.Run(Program);
        // Build first: running MAIN changes variables, and the build saves memory as it is.
        string compiled = RunCompiled(host.Engine, "main", optimize);
        string expected = host.Print("main");
        Assert.Contains("6765", expected);
        Assert.Equal(expected, compiled);
    }

    private const string InteropProgram = """
        USING System
        USING System.Text
        USING System.Collections.Generic
        USING Forth.Tests.Interop
        : joined ( -- str ) StringBuilder.new/0 5 0 do dup i .Append/1 drop loop .ToString/0 ;
        : sorted ( -- ) List<Int64>.new/0 dup 3 .Add/1 dup 1 .Add/1 dup 2 .Add/1 dup .Sort/0 0 .Item/1 . ;
        : add + ;
        : main
          joined obj. sorted
          3 9 Math.Max/2 . 2e Math.Sqrt/1 f.
          5 Counter.Describe/1 obj. $" s" Counter.Describe/1 obj.
          Color.Green . Counter.Answer .
          ['] add Func<Int32,Int32,Int32>.from 2 3 Counter.Sum/3 .
          $" abc" String.Length . ;
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Compiled_interop_prints_what_the_interpreter_prints(bool optimize)
    {
        var host = new ForthTestHost(optimize: optimize);
        host.Run(InteropProgram);
        string compiled = RunCompiled(host.Engine, "main", optimize);
        string expected = host.Print("main");
        Assert.Equal("01234 1 9 1.4142135623731 long string 1 42 5 3 ", expected);
        Assert.Equal(expected, compiled);
    }

    [Fact]
    public void Exported_words_get_typed_methods()
    {
        var host = new ForthTestHost();
        host.Run("""
            : square ( n -- n*n ) dup * ;
            : shout ( str -- str ) String.ToUpper/0 ;
            : hyp ( F: a b -- c ) fdup f* fswap fdup f* f+ fsqrt ;
            EXPORT square ( long -- long )
            EXPORT shout ( string -- string )
            EXPORT hyp ( double double -- double )
            """);
        var r = host.Engine.Build(new BuildOptions { OutputPath = Path.Combine(_dir, "exp.dll") });
        var alc = new AssemblyLoadContext("forth-export", isCollectible: true);
        try
        {
            var type = alc.LoadFromAssemblyPath(r.AssemblyPath).GetType(r.TypeName, throwOnError: true)!;
            Assert.Equal(49L, type.GetMethod("Square")!.Invoke(null, [7L]));
            Assert.Equal("HI", type.GetMethod("Shout")!.Invoke(null, ["hi"]));
            Assert.Equal(5.0, type.GetMethod("Hyp")!.Invoke(null, [3.0, 4.0]));
            Assert.Null(type.GetMethod("square", BindingFlags.Public | BindingFlags.Static));
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void Build_writes_dll_and_pdb()
    {
        var host = new ForthTestHost();
        host.Run(": main 1 2 + . ;");
        var r = host.Engine.Build(new BuildOptions { OutputPath = Path.Combine(_dir, "lib.dll") });
        Assert.True(File.Exists(r.AssemblyPath));
        Assert.True(File.Exists(r.PdbPath));
        Assert.True(r.WordCount > 0);
    }

    [Fact]
    public void Executable_needs_an_entry_word()
    {
        var host = new ForthTestHost();
        host.Run(": go ;");
        Assert.Throws<ForthException>(() => host.Engine.Build(new BuildOptions
        {
            OutputPath = Path.Combine(_dir, "exe.dll"),
            Executable = true,
        }));
    }

    [Fact]
    public void Engine_words_are_unsupported_in_compiled_code()
    {
        var host = new ForthTestHost();
        host.Run(": ev s\" 1 2 + .\" evaluate ; : main ['] ev catch . ;");
        string compiled = RunCompiled(host.Engine, "main", optimize: true);
        Assert.Equal("3 0 ", host.Print("main"));
        Assert.Equal("-21 ", compiled.TrimStart());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Compiled_choice_points_backtrack_like_the_interpreter(bool optimize)
    {
        var host = new ForthTestHost(optimize: optimize);
        host.Run(ChoiceTests.Pythagoras + "\n: main pyth cr 1 2 <choice 3 [] 4 [] 5 choice> + + dup . 8 = --> ;");
        string compiled = RunCompiled(host.Engine, "main", optimize);
        string expected = host.Print("main");
        Assert.Contains("3 4 5", expected);
        Assert.Contains("6 7 8", expected);
        Assert.Equal(expected, compiled);
    }

    private string RunCompiled(ForthEngine engine, string word, bool optimize)
    {
        string path = Path.Combine(_dir, $"prog{Guid.NewGuid():N}.dll");
        var r = engine.Build(new BuildOptions { OutputPath = path, Optimize = optimize });
        var alc = new AssemblyLoadContext("forth-test", isCollectible: true);
        try
        {
            var asm = alc.LoadFromAssemblyPath(r.AssemblyPath);
            var type = asm.GetType(r.TypeName, throwOnError: true)!;
            var vm = (ForthVM)type.GetMethod("CreateVM", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
            var output = new StringWriter();
            vm.Out = output;
            vm.ExecuteXt(engine.Find(word)!.Xt);
            vm.Out.Flush();
            return output.ToString();
        }
        finally
        {
            alc.Unload();
        }
    }
}

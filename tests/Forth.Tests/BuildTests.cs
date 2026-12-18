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

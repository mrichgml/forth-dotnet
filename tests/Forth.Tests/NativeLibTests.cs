using System.Runtime.InteropServices;
using Forth.Cli;
using Forth.Engine.Compilation;

namespace Forth.Tests;

/// <summary>
/// forth build --native-lib. The quick tests check the generated names and C header. The full
/// test compiles a real native library with Native AOT (about a minute), so it only runs when
/// FORTH_NATIVE_TESTS=1 is set, as CI does.
/// </summary>
public sealed class NativeLibTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("forth-nativelib-test").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private const string Source = """
        : square ( n -- n*n ) dup * ;
        : add ( a b -- a+b ) + ;
        : hypot ( F: x y -- r ) fdup f* fswap fdup f* f+ fsqrt ;
        : greet ( str -- str ) $" Hello, " swap String.Concat/2 ;
        : safe-div ( a b -- a/b ) / ;
        : even? ( n -- f ) 1 and 0= ;
        variable counter
        : bump ( -- ) 1 counter +! ;
        : count@ ( -- n ) counter @ ;
        EXPORT square ( long -- long )
        EXPORT add ( long long -- long )
        EXPORT hypot ( double double -- double )
        EXPORT greet ( string -- string )
        EXPORT safe-div ( long long -- long )
        EXPORT even? ( long -- bool )
        EXPORT bump ( -- )
        EXPORT count@ ( -- long )
        """;

    [Theory]
    [InlineData("square", "square")]
    [InlineData("safe-div", "safe_div")]
    [InlineData("Even?", "even_")]
    [InlineData("2*", "2_")]
    public void Word_names_become_C_identifiers(string word, string expected) =>
        Assert.Equal(expected, NativeLibBuilder.CIdentifier(word));

    [Fact]
    public void Header_declares_every_export()
    {
        var host = new ForthTestHost();
        host.Run(Source);
        var r = host.Engine.Build(new BuildOptions { OutputPath = Path.Combine(_dir, "h.dll") });
        Assert.Equal(8, r.ExportedMethods.Count);
        Assert.Contains(r.ExportedMethods, m => m.Export.Word.Name == "safe-div" && m.MethodName == "SafeDiv");

        var fns = r.ExportedMethods.Select(m => (m.Export, m.MethodName, "mathlib_" + NativeLibBuilder.CIdentifier(m.Export.Word.Name)));
        string h = NativeLibBuilder.Header("mathlib", "mathlib_", fns);
        Assert.Contains("MATHLIB_API int64_t mathlib_square(int64_t arg1);", h);
        Assert.Contains("MATHLIB_API double mathlib_hypot(double arg1, double arg2);", h);
        Assert.Contains("MATHLIB_API char* mathlib_greet(const char* arg1);", h);
        Assert.Contains("MATHLIB_API int32_t mathlib_even_(int64_t arg1);", h);
        Assert.Contains("MATHLIB_API void mathlib_bump(void);", h);
        Assert.Contains("MATHLIB_API const char* mathlib_last_error(void);", h);
        Assert.Contains("MATHLIB_API void mathlib_free(void* p);", h);
    }

    [Fact]
    public void A_library_needs_exports_and_simple_types()
    {
        string none = Path.Combine(_dir, "none.fs");
        File.WriteAllText(none, ": square dup * ;\n");
        Assert.Equal(1, BuildCommand.Run([none, "--native-lib", "-o", Path.Combine(_dir, "none")]));

        string obj = Path.Combine(_dir, "obj.fs");
        File.WriteAllText(obj, ": make ( -- list ) List<Int64>.new/0 ;\nEXPORT make ( -- object )\n");
        Assert.Equal(1, BuildCommand.Run([obj, "--native-lib", "-o", Path.Combine(_dir, "obj")]));

        Assert.Equal(2, BuildCommand.Run([none, "--native-lib", "--exe"]));
    }

    [Fact]
    public unsafe void Native_library_is_callable_through_C_function_pointers()
    {
        if (Environment.GetEnvironmentVariable("FORTH_NATIVE_TESTS") != "1") return;

        string src = Path.Combine(_dir, "mathlib.fs");
        File.WriteAllText(src, Source);
        string outBase = Path.Combine(_dir, "out", "mathlib");
        Assert.Equal(0, BuildCommand.Run([src, "--native-lib", "-o", outBase]));
        string ext = OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so";
        Assert.True(File.Exists(outBase + ".h"));

        nint lib = NativeLibrary.Load(outBase + ext);
        nint F(string name) => NativeLibrary.GetExport(lib, name);

        var square = (delegate* unmanaged<long, long>)F("mathlib_square");
        var add = (delegate* unmanaged<long, long, long>)F("mathlib_add");
        var hypot = (delegate* unmanaged<double, double, double>)F("mathlib_hypot");
        var greet = (delegate* unmanaged<byte*, byte*>)F("mathlib_greet");
        var safeDiv = (delegate* unmanaged<long, long, long>)F("mathlib_safe_div");
        var even = (delegate* unmanaged<long, int>)F("mathlib_even_");
        var bump = (delegate* unmanaged<void>)F("mathlib_bump");
        var count = (delegate* unmanaged<long>)F("mathlib_count_");
        var lastError = (delegate* unmanaged<byte*>)F("mathlib_last_error");
        var free = (delegate* unmanaged<void*, void>)F("mathlib_free");

        Assert.Equal(49, square(7));
        Assert.Equal(42, add(40, 2));
        Assert.Equal(5.0, hypot(3, 4));
        Assert.Equal(1, even(4));
        Assert.Equal(0, even(3));
        bump();
        bump();
        Assert.Equal(2, count());

        nint name = Marshal.StringToCoTaskMemUTF8("Wörld");
        byte* g = greet((byte*)name);
        Marshal.FreeCoTaskMem(name);
        Assert.Equal("Hello, Wörld", Marshal.PtrToStringUTF8((nint)g));
        free(g);
        Assert.True(lastError() == null);

        Assert.Equal(0, safeDiv(10, 0));
        Assert.Equal("Division by zero", Marshal.PtrToStringUTF8((nint)lastError()));
        Assert.Equal(5, safeDiv(10, 2));
        Assert.True(lastError() == null);
    }

    [Fact]
    public void Native_executable_runs()
    {
        if (Environment.GetEnvironmentVariable("FORTH_NATIVE_TESTS") != "1") return;

        string src = Path.Combine(_dir, "hello.fs");
        File.WriteAllText(src, ": main .\" Hello from native Forth\" cr 6 7 * . cr ;\n");
        string outBase = Path.Combine(_dir, "exe", "hello");
        Assert.Equal(0, BuildCommand.Run([src, "--native", "-o", outBase]));
        var psi = new System.Diagnostics.ProcessStartInfo(outBase + (OperatingSystem.IsWindows() ? ".exe" : ""))
        {
            RedirectStandardOutput = true,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
        Assert.Equal("Hello from native Forth\n42 \n", output.Replace("\r\n", "\n"));
    }
}

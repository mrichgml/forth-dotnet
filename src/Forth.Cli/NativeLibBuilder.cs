using System.Text;
using Forth.Engine;
using Forth.Engine.Compilation;

namespace Forth.Cli;

/// <summary>
/// <c>forth build --native-lib</c>: compiles a program to a native shared library (.dll, .so or
/// .dylib) whose EXPORTed words are plain C functions, plus a C header describing them.
/// </summary>
/// <remarks>
/// Like <c>--native</c>, this saves the program as IL and then compiles a small generated C#
/// project with Native AOT. The generated project wraps each exported method in an
/// <c>[UnmanagedCallersOnly]</c> function, converting strings and bools at the boundary and
/// turning exceptions into an error code the caller can read.
/// </remarks>
internal static class NativeLibBuilder
{
    /// <summary>How one .NET type crosses the C boundary.</summary>
    private sealed record CType(string C, string Unmanaged, Func<string, string> ToManaged, Func<string, string> FromManaged);

    private static readonly Dictionary<Type, CType> Types = new()
    {
        [typeof(long)] = Same("int64_t", "long"),
        [typeof(int)] = Same("int32_t", "int"),
        [typeof(short)] = Same("int16_t", "short"),
        [typeof(sbyte)] = Same("int8_t", "sbyte"),
        [typeof(byte)] = Same("uint8_t", "byte"),
        [typeof(ushort)] = Same("uint16_t", "ushort"),
        [typeof(uint)] = Same("uint32_t", "uint"),
        [typeof(ulong)] = Same("uint64_t", "ulong"),
        [typeof(nint)] = Same("intptr_t", "nint"),
        [typeof(nuint)] = Same("uintptr_t", "nuint"),
        [typeof(char)] = Same("uint16_t", "char"),
        [typeof(double)] = Same("double", "double"),
        [typeof(float)] = Same("float", "float"),
        [typeof(bool)] = new("int32_t", "int", v => $"({v} != 0)", v => $"({v} ? 1 : 0)"),
        [typeof(string)] = new("const char*", "byte*",
            v => $"Marshal.PtrToStringUTF8((IntPtr){v})",
            v => $"(byte*)Marshal.StringToCoTaskMemUTF8({v})"),
    };

    private static CType Same(string c, string cs) => new(c, cs, v => v, v => v);

    public static int Build(ForthEngine engine, string baseName, string? output, string? rid, bool optimize)
    {
        if (engine.Exports.Count == 0)
        {
            Console.Error.WriteLine("forth build --native-lib: nothing to export. Mark the words C code may call with EXPORT, for example");
            Console.Error.WriteLine("  EXPORT square ( long -- long )");
            return 1;
        }
        foreach (var ex in engine.Exports)
        {
            foreach (var t in ex.Parameters.Append(ex.Result).OfType<Type>())
            {
                if (!Types.ContainsKey(t))
                {
                    Console.Error.WriteLine($"forth build --native-lib: {ex.Word.Name} uses {t.Name}, which C code cannot pass. " +
                        "Use numbers, bool or string in exported signatures.");
                    return 1;
                }
            }
        }

        rid ??= BuildCommand.DefaultRid();
        string libName = Path.GetFileNameWithoutExtension(output ?? baseName);
        string outDir = Path.GetFullPath(output != null && Path.GetDirectoryName(output) is { Length: > 0 } d ? d : ".");
        string prefix = BuildCommand.SafeId(libName).ToLowerInvariant() + "_";
        string work = Path.Combine(Path.GetTempPath(), "forth-nativelib-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        try
        {
            string asmName = BuildCommand.SafeId(libName) + "Forth";
            var r = engine.Build(new BuildOptions
            {
                OutputPath = Path.Combine(work, asmName + ".dll"),
                Executable = false,
                Optimize = optimize,
            });
            var functions = r.ExportedMethods.Select(m => (m.Export, m.MethodName, CName: prefix + CIdentifier(m.Export.Word.Name))).ToList();
            var dup = functions.GroupBy(f => f.CName).FirstOrDefault(g => g.Count() > 1);
            if (dup != null)
            {
                Console.Error.WriteLine($"forth build --native-lib: two exported words both become the C function {dup.Key}. Rename one of them.");
                return 1;
            }

            File.WriteAllText(Path.Combine(work, "roots.xml"), BuildCommand.RootsDescriptor(engine.InteropTypes()));
            File.WriteAllText(Path.Combine(work, "Launcher.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Library</OutputType>
                    <TargetFramework>net{Environment.Version.Major}.{Environment.Version.Minor}</TargetFramework>
                    <AssemblyName>{libName}</AssemblyName>
                    <PublishAot>true</PublishAot>
                    <NativeLib>Shared</NativeLib>
                    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                    <InvariantGlobalization>true</InvariantGlobalization>
                    <ImplicitUsings>disable</ImplicitUsings>
                    <Nullable>disable</Nullable>
                  </PropertyGroup>
                  <ItemGroup>
                    <Reference Include="{asmName}"><HintPath>{asmName}.dll</HintPath></Reference>
                    <Reference Include="Forth.Runtime"><HintPath>Forth.Runtime.dll</HintPath></Reference>
                    <TrimmerRootAssembly Include="{asmName}" />
                    <TrimmerRootDescriptor Include="roots.xml" />
                    {BuildCommand.ReferenceItems(engine)}
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(work, "Exports.cs"), ExportsSource(r.TypeName, asmName, prefix, functions));

            Console.WriteLine($"Compiling {libName} to a native library for {rid} (this takes a minute)...");
            if (!BuildCommand.Publish(work, rid, outDir)) return 1;

            // The IL assembly's symbols are copied by publish but mean nothing next to a native library.
            File.Delete(Path.Combine(outDir, asmName + ".pdb"));
            string ext = rid.StartsWith("win") ? ".dll" : rid.StartsWith("osx") ? ".dylib" : ".so";
            string headerPath = Path.Combine(outDir, libName + ".h");
            File.WriteAllText(headerPath, Header(libName, prefix, functions));
            Console.WriteLine($"Wrote {Path.Combine(outDir, libName + ext)}");
            Console.WriteLine($"Wrote {headerPath}");
            return 0;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>square → square, my-word → my_word, 2* → _2_.</summary>
    internal static string CIdentifier(string word)
    {
        var sb = new StringBuilder();
        foreach (char c in word.ToLowerInvariant()) sb.Append(c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '_');
        return sb.ToString();
    }

    private static string ManagedName(Type t) => t switch
    {
        _ when t == typeof(long) => "long",
        _ when t == typeof(int) => "int",
        _ when t == typeof(short) => "short",
        _ when t == typeof(sbyte) => "sbyte",
        _ when t == typeof(byte) => "byte",
        _ when t == typeof(ushort) => "ushort",
        _ when t == typeof(uint) => "uint",
        _ when t == typeof(ulong) => "ulong",
        _ when t == typeof(nint) => "nint",
        _ when t == typeof(nuint) => "nuint",
        _ when t == typeof(char) => "char",
        _ when t == typeof(double) => "double",
        _ when t == typeof(float) => "float",
        _ when t == typeof(bool) => "bool",
        _ => "string",
    };

    private static string ExportsSource(string typeName, string asmName, string prefix,
        List<(Engine.Interop.Export Export, string MethodName, string CName)> functions)
    {
        var sb = new StringBuilder($$"""
            using System;
            using System.Diagnostics.CodeAnalysis;
            using System.Reflection;
            using System.Runtime.InteropServices;

            // Generated by forth build --native-lib.
            public static unsafe class Exports
            {
                private static readonly object Gate = new object();
                [ThreadStatic] private static IntPtr _lastError;
                private static Type _type;

                [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, "{{typeName}}", "{{asmName}}")]
                private static MethodInfo Method(string name)
                {
                    _type ??= Type.GetType("{{typeName}}, {{asmName}}", throwOnError: true);
                    return _type.GetMethod(name);
                }

                private static void ClearError()
                {
                    if (_lastError != IntPtr.Zero) Marshal.FreeCoTaskMem(_lastError);
                    _lastError = IntPtr.Zero;
                }

                private static void SetError(Exception e)
                {
                    ClearError();
                    string message = e.Message;
                    _lastError = Marshal.StringToCoTaskMemUTF8(string.IsNullOrEmpty(message) ? e.GetType().Name : message);
                }

                [UnmanagedCallersOnly(EntryPoint = "{{prefix}}last_error")]
                public static byte* LastError() => (byte*)_lastError;

                [UnmanagedCallersOnly(EntryPoint = "{{prefix}}free")]
                public static void Free(void* p) => Marshal.FreeCoTaskMem((IntPtr)p);

            """);
        int n = 0;
        foreach (var (ex, method, cname) in functions)
        {
            n++;
            var ps = ex.Parameters;
            string delegateType = ex.Result == null
                ? (ps.Length == 0 ? "Action" : $"Action<{string.Join(", ", ps.Select(ManagedName))}>")
                : $"Func<{string.Join(", ", ps.Select(ManagedName).Append(ManagedName(ex.Result)))}>";
            string unmanagedResult = ex.Result == null ? "void" : Types[ex.Result].Unmanaged;
            string paramList = string.Join(", ", ps.Select((t, i) => $"{Types[t].Unmanaged} arg{i + 1}"));
            string argList = string.Join(", ", ps.Select((t, i) => Types[t].ToManaged($"arg{i + 1}")));
            string call = $"(_f{n} ??= Method(\"{method}\").CreateDelegate<{delegateType}>())({argList})";
            sb.Append($$"""
                    private static {{delegateType}} _f{{n}};

                    [UnmanagedCallersOnly(EntryPoint = "{{cname}}")]
                    public static {{unmanagedResult}} F{{n}}({{paramList}})
                    {
                        lock (Gate)
                        {
                            try
                            {
                                ClearError();
                                {{(ex.Result == null ? call + ";" : "return " + Types[ex.Result].FromManaged(call) + ";")}}
                            }
                            catch (Exception e)
                            {
                                SetError(e);
                                {{(ex.Result == null ? "" : "return default;")}}
                            }
                        }
                    }

                """);
        }
        sb.Append("}\n");
        return sb.ToString();
    }

    internal static string Header(string libName, string prefix, IEnumerable<(Engine.Interop.Export Export, string MethodName, string CName)> functions)
    {
        string guard = BuildCommand.SafeId(libName).ToUpperInvariant() + "_H";
        string api = BuildCommand.SafeId(libName).ToUpperInvariant() + "_API";
        var sb = new StringBuilder($$"""
            /* {{libName}}.h: generated by forth build --native-lib. */
            #ifndef {{guard}}
            #define {{guard}}

            #include <stdint.h>

            #ifdef _WIN32
            #define {{api}} __declspec(dllimport)
            #else
            #define {{api}}
            #endif

            #ifdef __cplusplus
            extern "C" {
            #endif

            /* Every function sets an error message when the Forth code fails (it then returns 0 or NULL).
               {{prefix}}last_error() returns that message, or NULL if the last call worked.
               The text stays valid until the next call on the same thread. */
            {{api}} const char* {{prefix}}last_error(void);

            /* Frees a string returned by one of the functions below. */
            {{api}} void {{prefix}}free(void* p);

            /* All functions share one Forth system: calls from several threads take turns. */


            """);
        foreach (var (ex, _, cname) in functions)
        {
            string sig = string.Join(" ", ex.Parameters.Select(ManagedName)) + " -- " + (ex.Result is { } rt ? ManagedName(rt) : "");
            string ret = ex.Result == null ? "void" : ex.Result == typeof(string) ? "char*" : Types[ex.Result].C;
            string ps = ex.Parameters.Length == 0 ? "void" : string.Join(", ", ex.Parameters.Select((t, i) => $"{Types[t].C} arg{i + 1}"));
            sb.Append($"/* {ex.Word.Name} ( {sig.Trim()} ){(ex.Result == typeof(string) ? $"; free the result with {prefix}free" : "")} */\n");
            sb.Append($"{api} {ret} {cname}({ps});\n\n");
        }
        sb.Append($$"""
            #ifdef __cplusplus
            }
            #endif

            #endif /* {{guard}} */

            """);
        return sb.ToString();
    }
}

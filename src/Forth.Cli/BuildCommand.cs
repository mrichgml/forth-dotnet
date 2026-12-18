using System.Diagnostics;
using System.Runtime.InteropServices;
using Forth.Engine;
using Forth.Engine.Compilation;
using Forth.Runtime;

namespace Forth.Cli;

/// <summary><c>forth build</c>: compiles source files to a .dll, a runnable .dll, or a native executable.</summary>
internal static class BuildCommand
{
    public static int Run(string[] args)
    {
        var files = new List<string>();
        string? output = null, entry = null, rid = null;
        bool exe = false, native = false, nativeLib = false, optimize = true;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o" when i + 1 < args.Length: output = args[++i]; break;
                case "--entry" when i + 1 < args.Length: entry = args[++i]; break;
                case "-r" when i + 1 < args.Length: rid = args[++i]; break;
                case "--exe": exe = true; break;
                case "--native": native = true; break;
                case "--native-lib": nativeLib = true; break;
                case "--no-optimize": optimize = false; break;
                default:
                    if (args[i].StartsWith('-'))
                    {
                        Console.Error.WriteLine($"Unknown option {args[i]}. See forth --help.");
                        return 2;
                    }
                    files.Add(args[i]);
                    break;
            }
        }
        if (files.Count == 0)
        {
            Console.Error.WriteLine("forth build: no source files given. See forth --help.");
            return 2;
        }

        if (nativeLib && (native || exe))
        {
            Console.Error.WriteLine("forth build: --native-lib makes a library, so it cannot be combined with --exe or --native.");
            return 2;
        }
        exe |= native;
        string baseName = Path.GetFileNameWithoutExtension(files[0]);
        var stdout = new StreamWriter(Console.OpenStandardOutput());
        var engine = new ForthEngine(stdout, Console.In) { Optimize = optimize };
        try
        {
            // Top-level code runs now, at build time, exactly as it would in the REPL.
            foreach (var f in files) engine.IncludeFile(f);
            stdout.Flush();
            if (exe && entry == null) entry = "MAIN";

            if (nativeLib) return NativeLibBuilder.Build(engine, baseName, output, rid, optimize);

            if (!native)
            {
                string dll = output ?? baseName + ".dll";
                if (!dll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) dll += ".dll";
                var r = engine.Build(new BuildOptions { OutputPath = dll, EntryWord = entry, Executable = exe, Optimize = optimize });
                Console.WriteLine($"Wrote {r.AssemblyPath} ({r.WordCount} words, class {r.TypeName}).");
                if (exe) Console.WriteLine($"Run it with: dotnet {Path.GetFileName(r.AssemblyPath)}");
                return 0;
            }

            return BuildNative(engine, baseName, output, entry!, rid, optimize);
        }
        catch (ForthException ex)
        {
            stdout.Flush();
            if (engine.ErrorLocation != null) Console.Error.Write($"{engine.ErrorLocation}: ");
            Console.Error.WriteLine($"error {ex.Code}: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// An ILLink descriptor that keeps every member of the types .NET calls use, so
    /// calls that pick an overload at run time still work after trimming.
    /// </summary>
    internal static string RootsDescriptor(IEnumerable<Type> types)
    {
        var sb = new System.Text.StringBuilder("<linker>\n");
        foreach (var g in types.Select(t => t.IsGenericType ? t.GetGenericTypeDefinition() : t).Distinct().GroupBy(t => t.Assembly.GetName().Name))
        {
            sb.Append($"  <assembly fullname=\"{System.Security.SecurityElement.Escape(g.Key)}\">\n");
            foreach (var t in g)
            {
                sb.Append($"    <type fullname=\"{System.Security.SecurityElement.Escape(t.FullName)}\" preserve=\"all\" />\n");
            }
            sb.Append("  </assembly>\n");
        }
        sb.Append("</linker>\n");
        return sb.ToString();
    }

    /// <summary>Saves the program as IL, then compiles it with .NET Native AOT via a generated project.</summary>
    private static int BuildNative(ForthEngine engine, string baseName, string? output, string entry, string? rid, bool optimize)
    {
        rid ??= DefaultRid();
        string exeName = Path.GetFileNameWithoutExtension(output ?? baseName);
        string outDir = Path.GetFullPath(output != null && Path.GetDirectoryName(output) is { Length: > 0 } d ? d : ".");
        string work = Path.Combine(Path.GetTempPath(), "forth-native-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        try
        {
            string asmName = SafeId(exeName) + "Forth";
            var r = engine.Build(new BuildOptions
            {
                OutputPath = Path.Combine(work, asmName + ".dll"),
                EntryWord = entry,
                Executable = true,
                Optimize = optimize,
            });

            string refs = ReferenceItems(engine);
            File.WriteAllText(Path.Combine(work, "roots.xml"), RootsDescriptor(engine.InteropTypes()));
            File.WriteAllText(Path.Combine(work, "Launcher.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net{Environment.Version.Major}.{Environment.Version.Minor}</TargetFramework>
                    <AssemblyName>{exeName}</AssemblyName>
                    <PublishAot>true</PublishAot>
                    <InvariantGlobalization>true</InvariantGlobalization>
                    <ImplicitUsings>disable</ImplicitUsings>
                    <Nullable>disable</Nullable>
                  </PropertyGroup>
                  <ItemGroup>
                    <Reference Include="{asmName}"><HintPath>{asmName}.dll</HintPath></Reference>
                    <Reference Include="Forth.Runtime"><HintPath>Forth.Runtime.dll</HintPath></Reference>
                    <TrimmerRootAssembly Include="{asmName}" />
                    <TrimmerRootDescriptor Include="roots.xml" />
                    {refs}
                  </ItemGroup>
                </Project>
                """);
            // The saved assembly references System.Private.CoreLib (it was emitted at run time), which the
            // C# compiler cannot bind against reference assemblies. So the launcher finds the entry point
            // by name; the trimming attributes make sure Native AOT compiles it in.
            File.WriteAllText(Path.Combine(work, "Launcher.cs"), $$"""
                using System.Diagnostics.CodeAnalysis;
                public static class Launcher
                {
                    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, "{{r.TypeName}}", "{{asmName}}")]
                    public static int Main(string[] args)
                    {
                        var t = System.Type.GetType("{{r.TypeName}}, {{asmName}}", throwOnError: true)!;
                        return (int)t.GetMethod("Main")!.Invoke(null, new object[] { args })!;
                    }
                }
                """);

            Console.WriteLine($"Compiling {exeName} to native code for {rid} (this takes a minute)...");
            if (!Publish(work, rid, outDir)) return 1;
            string exePath = Path.Combine(outDir, exeName + (rid.StartsWith("win") ? ".exe" : ""));
            Console.WriteLine($"Wrote {exePath}");
            return 0;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>MSBuild Reference items for the assemblies the program REFERENCEd.</summary>
    internal static string ReferenceItems(ForthEngine engine) =>
        string.Join("\n", engine.Types.References.Where(x => x.Path != null).Select(x =>
        {
            string n = Path.GetFileNameWithoutExtension(x.Path!);
            return $"<Reference Include=\"{n}\"><HintPath>{n}.dll</HintPath></Reference>";
        }));

    /// <summary>Runs <c>dotnet publish</c> on the generated Launcher.csproj in <paramref name="work"/>.</summary>
    internal static bool Publish(string work, string rid, string outDir)
    {
        var psi = new ProcessStartInfo("dotnet", ["publish", "Launcher.csproj", "-c", "Release", "-r", rid, "-o", outDir, "--nologo", "-v", "quiet"])
        {
            WorkingDirectory = work,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("could not start dotnet");
        var stderrTask = p.StandardError.ReadToEndAsync();
        string stdout = p.StandardOutput.ReadToEnd();
        string stderr = stderrTask.Result;
        p.WaitForExit();
        if (p.ExitCode == 0) return true;
        Console.Error.WriteLine("Native AOT compilation failed:");
        Console.Error.WriteLine(stdout);
        Console.Error.WriteLine(stderr);
        return false;
    }

    internal static string DefaultRid()
    {
        string os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        string arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            _ => "x64",
        };
        return $"{os}-{arch}";
    }

    internal static string SafeId(string s)
    {
        var chars = s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        string id = new(chars);
        return id.Length == 0 || char.IsDigit(id[0]) ? "_" + id : id;
    }
}

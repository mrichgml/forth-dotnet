using System.IO.Compression;
using Forth.Engine.Interop;
using Forth.Runtime;
using Forth.Runtime.Primitives;
using static Forth.Engine.EngineRuntime;

namespace Forth.Engine.Words;

/// <summary>Words that load .NET assemblies, open namespaces, make strings and export words.</summary>
internal static class InteropWords
{
    [ForthWord("USING", Effect = "( \"namespace\" -- )", Doc = "Search a .NET namespace for short type names, as C# using does.")]
    public static void Using(ForthVM vm)
    {
        var e = E(vm);
        e.Types.Using(e.ParseRequiredName());
        e.Binder.Invalidate();
    }

    [ForthWord("REFERENCE", Effect = "( \"path-or-name\" -- )", Doc = "Load a .NET assembly from a .dll path (relative to the current file) or by assembly name.")]
    public static void Reference(ForthVM vm)
    {
        var e = E(vm);
        string name = e.ParseRequiredName();
        string? dir = e.CurrentSourceFile is { } f ? Path.GetDirectoryName(Path.GetFullPath(f)) : null;
        e.Types.Reference(name, dir);
        e.Binder.Invalidate();
    }

    [ForthWord("REFERENCE-PACKAGE", Effect = "( \"id\" \"version\" -- )", Doc = "Download a NuGet package (if not cached) and load its assemblies.")]
    public static void ReferencePackage(ForthVM vm)
    {
        var e = E(vm);
        string id = e.ParseRequiredName();
        string version = e.ParseRequiredName();
        foreach (var dll in NuGetPackages.Restore(id, version)) e.Types.Reference(dll, null);
        e.Binder.Invalidate();
    }

    [ForthWord("$\"", Immediate = true, Effect = "( \"ccc<quote>\" -- str )", Doc = "A .NET string literal.")]
    public static void StringQuote(ForthVM vm) => StringLiteral(vm, CompilingWords.ParseQuoted(vm));

    [ForthWord("$\\\"", Immediate = true, Effect = "( \"ccc<quote>\" -- str )", Doc = "A .NET string literal with escapes such as \\n and \\\", as in S\\\".")]
    public static void StringQuoteEscaped(ForthVM vm) => StringLiteral(vm, CompilingWords.ParseEscaped(vm));

    private static void StringLiteral(ForthVM vm, byte[] bytes)
    {
        if (vm.State == 0)
        {
            vm.PushObject(System.Text.Encoding.UTF8.GetString(bytes));
            return;
        }
        var c = E(vm).RequireCompiler();
        c.EmitLiteral(vm.AllocString(bytes));
        c.EmitLiteral(bytes.Length);
        c.EmitCall(typeof(ObjectWords).GetMethod(nameof(ObjectWords.ToStr))!);
    }

    [ForthWord("EXPORT", Effect = "( \"name\" \"( types -- type )\" -- )",
        Doc = "Give a word a typed public method in saved assemblies, e.g. EXPORT square ( long -- long ).")]
    public static void Export(ForthVM vm)
    {
        var e = E(vm);
        string name = e.ParseRequiredName();
        var w = e.Find(name) ?? throw new ForthException(ForthError.UndefinedWord, name);
        if (e.ParseNameString() != "(") throw new ForthException(ForthError.InteropBinding, "EXPORT needs a signature such as ( long long -- long )");
        var inputs = new List<Type>();
        var outputs = new List<Type>();
        bool afterDashes = false;
        while (true)
        {
            string tok = e.ParseNameString();
            if (tok.Length == 0) throw new ForthException(ForthError.InteropBinding, "EXPORT signature has no closing )");
            if (tok == ")") break;
            if (tok == "--")
            {
                afterDashes = true;
                continue;
            }
            var t = e.Types.Resolve(tok) ?? throw new ForthException(ForthError.InteropBinding, $"no .NET type named {tok}");
            (afterDashes ? outputs : inputs).Add(t);
        }
        if (outputs.Count > 1) throw new ForthException(ForthError.InteropBinding, "an exported word can return at most one value");
        e.Exports.RemoveAll(x => x.Word == w);
        e.Exports.Add(new Export(w, PascalCase(w.Name), inputs.ToArray(), outputs.Count == 1 ? outputs[0] : null));
    }

    /// <summary>my-word → MyWord, square → Square.</summary>
    internal static string PascalCase(string name)
    {
        var sb = new System.Text.StringBuilder();
        bool upper = true;
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            else
            {
                upper = true;
            }
        }
        if (sb.Length == 0 || char.IsDigit(sb[0])) sb.Insert(0, "Word");
        return sb.ToString();
    }

    // ---------------- Floating-point defining and compiling words ----------------

    [ForthWord("FLITERAL", Immediate = true, CompileOnly = true, Effect = "( F: r -- )")]
    public static void FLiteral(ForthVM vm) => E(vm).RequireCompiler().EmitFloatLiteral(vm.FPop());

    [ForthWord("FCONSTANT", Effect = "( \"name\" -- ) ( F: r -- )")]
    public static void FConstant(ForthVM vm) => FValue(vm);

    [ForthWord("FVALUE", Effect = "( \"name\" -- ) ( F: r -- )")]
    public static void FValue(ForthVM vm)
    {
        var e = E(vm);
        double r = vm.FPop();
        DefiningWords.CreateWord(e, e.ParseRequiredName(), WordKind.FValue);
        vm.CommaCell(BitConverter.DoubleToInt64Bits(r));
    }

    [ForthWord("FVARIABLE", Effect = "( \"name\" -- )")]
    public static void FVariable(ForthVM vm)
    {
        var e = E(vm);
        DefiningWords.CreateWord(e, e.ParseRequiredName(), WordKind.Create);
        vm.Allot(8);
    }
}

/// <summary>Downloads NuGet packages into a local cache for REFERENCE-PACKAGE.</summary>
internal static class NuGetPackages
{
    private static readonly string[] Frameworks =
    [
        "net10.0", "net9.0", "net8.0", "net7.0", "net6.0", "net5.0", "netcoreapp3.1", "netcoreapp3.0",
        "netstandard2.1", "netstandard2.0", "netstandard1.6", "netstandard1.3", "netstandard1.0",
    ];

    public static IEnumerable<string> Restore(string id, string version)
    {
        string lid = id.ToLowerInvariant(), lver = version.ToLowerInvariant();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string nugetCache = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(home, ".nuget", "packages");
        string dir = Path.Combine(nugetCache, lid, lver);
        if (!Directory.Exists(Path.Combine(dir, "lib")))
        {
            dir = Path.Combine(home, ".forth", "packages", lid, lver);
            if (!Directory.Exists(Path.Combine(dir, "lib"))) Download(lid, lver, dir);
        }
        foreach (var fw in Frameworks)
        {
            string lib = Path.Combine(dir, "lib", fw);
            if (Directory.Exists(lib)) return Directory.GetFiles(lib, "*.dll");
        }
        throw new ForthException(ForthError.InteropBinding, $"package {id} {version} has no library for .NET");
    }

    private static void Download(string lid, string lver, string dir)
    {
        string url = $"https://api.nuget.org/v3-flatcontainer/{lid}/{lver}/{lid}.{lver}.nupkg";
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("forth-dotnet");
        byte[] data;
        try
        {
            data = http.GetByteArrayAsync(url).GetAwaiter().GetResult();
        }
        catch (HttpRequestException ex)
        {
            throw new ForthException(ForthError.NonExistentFile, $"could not download {lid} {lver}: {ex.Message}");
        }
        Directory.CreateDirectory(dir);
        using var zip = new ZipArchive(new MemoryStream(data));
        zip.ExtractToDirectory(dir, overwriteFiles: true);
    }
}

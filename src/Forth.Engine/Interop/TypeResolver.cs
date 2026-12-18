using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Forth.Runtime;

namespace Forth.Engine.Interop;

/// <summary>
/// Finds .NET types by the names Forth code uses: C# keywords such as <c>long</c> and
/// <c>string</c>, full names, and short names in namespaces opened with <c>USING</c>.
/// Types in framework assemblies that are not loaded yet are found through an index
/// of the runtime's assemblies, built the first time it is needed.
/// </summary>
public sealed class TypeResolver
{
    private static readonly Dictionary<string, Type> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["long"] = typeof(long), ["int"] = typeof(int), ["short"] = typeof(short), ["sbyte"] = typeof(sbyte),
        ["byte"] = typeof(byte), ["ulong"] = typeof(ulong), ["uint"] = typeof(uint), ["ushort"] = typeof(ushort),
        ["char"] = typeof(char), ["bool"] = typeof(bool), ["string"] = typeof(string), ["object"] = typeof(object),
        ["double"] = typeof(double), ["float"] = typeof(float), ["decimal"] = typeof(decimal),
        ["nint"] = typeof(nint), ["nuint"] = typeof(nuint),
    };

    private static Dictionary<string, string>? _frameworkIndex;
    private static Dictionary<string, string>? _frameworkIndexIgnoreCase;
    private static readonly object IndexLock = new();

    private readonly Dictionary<string, Type?> _cache = new();

    /// <summary>Namespaces searched for short type names, most recent first.</summary>
    public List<string> Usings { get; } = new();

    /// <summary>Assemblies loaded with REFERENCE, with the paths they came from.</summary>
    public List<(Assembly Assembly, string? Path)> References { get; } = new();

    /// <summary>Opens a namespace for short type names.</summary>
    public void Using(string ns)
    {
        Usings.Remove(ns);
        Usings.Insert(0, ns);
        _cache.Clear();
    }

    /// <summary>Loads an assembly from a file path or by assembly name.</summary>
    public Assembly Reference(string pathOrName, string? baseDir)
    {
        Assembly asm;
        string? path = null;
        string candidate = baseDir != null && !Path.IsPathRooted(pathOrName) ? Path.Combine(baseDir, pathOrName) : pathOrName;
        if (File.Exists(candidate))
        {
            path = Path.GetFullPath(candidate);
            asm = Assembly.LoadFrom(path);
        }
        else if (File.Exists(pathOrName))
        {
            path = Path.GetFullPath(pathOrName);
            asm = Assembly.LoadFrom(path);
        }
        else if (!pathOrName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                asm = Assembly.Load(new AssemblyName(pathOrName));
            }
            catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                // Next to the forth program itself: the downloads ship the IDE's Avalonia
                // assemblies there, so REFERENCE Avalonia.Desktop works in Forth programs too.
                string beside = Path.Combine(AppContext.BaseDirectory, pathOrName + ".dll");
                if (File.Exists(beside))
                {
                    path = beside;
                    asm = Assembly.LoadFrom(path);
                }
                else
                {
                    // Windows Forms and WPF live in a separate shared framework that a plain .NET
                    // program does not load. Look for them there, so REFERENCE System.Windows.Forms works.
                    path = DesktopFrameworkDirectories()
                        .Select(d => Path.Combine(d, pathOrName + ".dll"))
                        .FirstOrDefault(File.Exists)
                        ?? throw new ForthException(ForthError.NonExistentFile, $"no assembly {pathOrName}");
                    asm = Assembly.LoadFrom(path);
                    path = null;    // part of .NET: nothing to copy beside a saved program
                }
            }
        }
        else
        {
            throw new ForthException(ForthError.NonExistentFile, pathOrName);
        }
        if (!References.Any(r => r.Assembly == asm)) References.Add((asm, path));
        _cache.Clear();
        return asm;
    }

    /// <summary>
    /// Folders of the Windows Desktop shared framework (Windows Forms, WPF) that match this
    /// runtime's major version, best match first. Empty on other operating systems.
    /// </summary>
    internal static IEnumerable<string> DesktopFrameworkDirectories()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        var sharedRoots = new List<string>();
        // ...\dotnet\shared\Microsoft.NETCore.App\10.0.1\System.Private.CoreLib.dll -> ...\dotnet\shared
        string? coreDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if (coreDir != null && Path.GetDirectoryName(Path.GetDirectoryName(coreDir)) is { } shared) sharedRoots.Add(shared);
        if (Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } root) sharedRoots.Add(Path.Combine(root, "shared"));
        sharedRoots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared"));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sharedRoot in sharedRoots)
        {
            string desktop = Path.Combine(sharedRoot, "Microsoft.WindowsDesktop.App");
            if (!Directory.Exists(desktop)) continue;
            var versions = Directory.GetDirectories(desktop)
                .Select(d => (Dir: d, Version: Version.TryParse(Path.GetFileName(d).Split('-')[0], out var v) ? v : null))
                .Where(x => x.Version != null && x.Version.Major == Environment.Version.Major)
                .OrderByDescending(x => x.Version!.Equals(new Version(Environment.Version.Major, Environment.Version.Minor, Environment.Version.Build)))
                .ThenByDescending(x => x.Version);
            foreach (var (dir, _) in versions)
            {
                if (seen.Add(dir)) yield return dir;
            }
        }
    }

    /// <summary>Resolves a type name, or returns null.</summary>
    public Type? Resolve(string name)
    {
        if (_cache.TryGetValue(name, out var cached)) return cached;
        Type? t = null;
        try
        {
            t = ResolveUncached(name);
        }
        catch (Exception ex) when (ex is ArgumentException or TypeLoadException or FileNotFoundException or BadImageFormatException)
        {
            t = null;
        }
        _cache[name] = t;
        return t;
    }

    private Type? ResolveUncached(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return null;
        if (name.EndsWith("[]", StringComparison.Ordinal))
        {
            return Resolve(name[..^2])?.MakeArrayType();
        }
        if (Aliases.TryGetValue(name, out var alias)) return alias;

        // Generic: Name<A,B>
        int lt = name.IndexOf('<');
        if (lt > 0 && name.EndsWith('>'))
        {
            var args = SplitTopLevel(name[(lt + 1)..^1]);
            var argTypes = new Type[args.Count];
            for (int i = 0; i < args.Count; i++)
            {
                if (Resolve(args[i]) is not { } at) return null;
                argTypes[i] = at;
            }
            var def = ResolveSimple(name[..lt] + "`" + args.Count);
            return def?.MakeGenericType(argTypes);
        }
        return ResolveSimple(name);
    }

    private Type? ResolveSimple(string name)
    {
        // A full name first, then each USING namespace.
        if (FindByFullName(name) is { } t) return t;
        foreach (var ns in Usings)
        {
            if (FindByFullName(ns + "." + name) is { } u) return u;
        }
        return null;
    }

    private Type? FindByFullName(string fullName)
    {
        foreach (var (asm, _) in References)
        {
            if (asm.GetType(fullName, false, false) is { IsPublic: true } t) return t;
        }
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.IsDynamic) continue;
            if (asm.GetType(fullName, false, false) is { IsPublic: true } t) return t;
        }

        // Not loaded yet: look the name up in the framework's assemblies.
        EnsureIndex();
        string? exact = _frameworkIndex!.GetValueOrDefault(fullName);
        string? path = exact ?? _frameworkIndexIgnoreCase!.GetValueOrDefault(fullName);
        if (path == null) return null;
        var loaded = Assembly.Load(AssemblyName.GetAssemblyName(path));
        return loaded.GetType(fullName, false, ignoreCase: exact == null) is { IsPublic: true } found ? found : null;
    }

    private static void EnsureIndex()
    {
        if (_frameworkIndex != null) return;
        lock (IndexLock)
        {
            if (_frameworkIndex != null) return;
            var index = new Dictionary<string, string>(StringComparer.Ordinal);
            var ignoreCase = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
            {
                foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    try
                    {
                        using var stream = File.OpenRead(path);
                        using var pe = new PEReader(stream);
                        if (!pe.HasMetadata) continue;
                        var md = pe.GetMetadataReader();
                        foreach (var h in md.TypeDefinitions)
                        {
                            var td = md.GetTypeDefinition(h);
                            if ((td.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public) continue;
                            string ns = md.GetString(td.Namespace);
                            string full = ns.Length == 0 ? md.GetString(td.Name) : ns + "." + md.GetString(td.Name);
                            index.TryAdd(full, path);
                            ignoreCase.TryAdd(full, path);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or BadImageFormatException or UnauthorizedAccessException)
                    {
                        // Skip unreadable files.
                    }
                }
            }
            _frameworkIndexIgnoreCase = ignoreCase;
            _frameworkIndex = index;
        }
    }

    /// <summary>Splits "A,B&lt;C,D&gt;,E" at top-level commas.</summary>
    internal static List<string> SplitTopLevel(string s)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '<' or '(' or '[') depth++;
            else if (c is '>' or ')' or ']') depth--;
            else if (c == ',' && depth == 0)
            {
                parts.Add(s[start..i].Trim());
                start = i + 1;
            }
        }
        if (s.Length > 0) parts.Add(s[start..].Trim());
        return parts;
    }
}

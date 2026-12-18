using System.Diagnostics.SymbolStore;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using Forth.Runtime;

namespace Forth.Engine.Compilation;

/// <summary>Options for <see cref="ForthEngine.Build"/>.</summary>
public sealed class BuildOptions
{
    /// <summary>Path of the .dll to write. A .pdb is written beside it.</summary>
    public required string OutputPath { get; init; }

    /// <summary>Word to run at start-up. Required for an executable.</summary>
    public string? EntryWord { get; init; }

    /// <summary>Write an executable (with Main and a runtimeconfig.json) rather than a library.</summary>
    public bool Executable { get; init; }

    /// <summary>Generate optimised IL (virtual stack).</summary>
    public bool Optimize { get; init; } = true;
}

/// <summary>What a build produced.</summary>
public sealed record BuildResult(string AssemblyPath, string PdbPath, string TypeName, int WordCount, int MethodCount)
{
    /// <summary>The public method generated for each EXPORTed word.</summary>
    public IReadOnlyList<ExportedMethod> ExportedMethods { get; init; } = [];
}

/// <summary>An EXPORTed word and the name of its public method in the saved assembly.</summary>
public sealed record ExportedMethod(Interop.Export Export, string MethodName);

/// <summary>
/// Writes the engine's current dictionary to a .NET assembly with PersistedAssemblyBuilder.
/// Every colon definition becomes an internal static method on a generated
/// <c>ForthProgram</c> class, and EXPORTed words get typed public wrappers; a generated <c>Init</c> method restores the data space and
/// the execution-token table, so the saved program behaves as it did in the engine.
/// </summary>
internal sealed class AssemblyWriter
{
    private static readonly ConstructorInfo ActionCtor = typeof(Action<ForthVM>).GetConstructor([typeof(object), typeof(IntPtr)])!;
    private static readonly MethodInfo MRegisterXt = typeof(ForthVM).GetMethod(nameof(ForthVM.RegisterXt))!;
    private static readonly MethodInfo MLoadImage = typeof(RuntimeSupport).GetMethod(nameof(RuntimeSupport.LoadImage))!;
    private static readonly MethodInfo MRunProgram = typeof(RuntimeSupport).GetMethod(nameof(RuntimeSupport.RunProgram))!;
    private static readonly MethodInfo MDefineSite = typeof(Forth.Runtime.Interop.RuntimeInterop).GetMethod(nameof(Forth.Runtime.Interop.RuntimeInterop.DefineSite))!;
    private static readonly MethodInfo MGetTypeFromHandle = typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!;
    private static readonly MethodInfo PopArgDef = typeof(Forth.Runtime.Interop.Marshaller).GetMethod(nameof(Forth.Runtime.Interop.Marshaller.PopArg))!;
    private static readonly MethodInfo PushResultDef = typeof(Forth.Runtime.Interop.Marshaller).GetMethod(nameof(Forth.Runtime.Interop.Marshaller.PushResult))!;
    private static readonly ConstructorInfo VmCtor = typeof(ForthVM).GetConstructor([typeof(int), typeof(int), typeof(TextWriter), typeof(TextReader)])!;

    private readonly ForthEngine _engine;
    private readonly BuildOptions _options;
    private readonly Dictionary<Word, MethodBuilder> _wordMethods = new();
    private readonly Dictionary<int, MethodBuilder> _doesMethods = new();
    private readonly HashSet<string> _usedNames = new(StringComparer.Ordinal);

    private AssemblyWriter(ForthEngine engine, BuildOptions options)
    {
        _engine = engine;
        _options = options;
    }

    public static BuildResult Write(ForthEngine engine, BuildOptions options) => new AssemblyWriter(engine, options).Write();

    private BuildResult Write()
    {
        string outPath = Path.GetFullPath(_options.OutputPath);
        string asmName = Path.GetFileNameWithoutExtension(outPath);
        string ns = SafeNamespace(asmName);
        string typeName = ns + ".ForthProgram";

        Word? entry = null;
        if (_options.EntryWord != null)
        {
            entry = _engine.Find(_options.EntryWord) ?? throw new ForthException(ForthError.UndefinedWord, _options.EntryWord);
        }
        else if (_options.Executable)
        {
            throw new ForthException(ForthError.UnsupportedOperation, "an executable needs an entry word (--entry NAME)");
        }

        var ab = new PersistedAssemblyBuilder(new AssemblyName(asmName), typeof(object).Assembly);
        var module = ab.DefineDynamicModule(asmName);
        var tb = module.DefineType(typeName, TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class);

        // 1. One method per part of every colon definition.
        var parts = new List<(Part Part, MethodBuilder Method, Definition Def)>();
        foreach (var def in _engine.Definitions)
        {
            for (int i = 0; i < def.Parts.Count; i++)
            {
                var part = def.Parts[i];
                string name = UniqueName(string.IsNullOrEmpty(part.Name) ? "noname" : part.Name);
                var mb = tb.DefineMethod(name, MethodAttributes.Assembly | MethodAttributes.Static, typeof(void), [typeof(ForthVM)]);
                mb.DefineParameter(1, ParameterAttributes.None, "vm");
                parts.Add((part, mb, def));
                if (i == 0) _wordMethods[def.Word] = mb;
                else _doesMethods[part.DoesId] = mb;
            }
        }

        // 2. Their bodies, with line numbers for the debugger.
        var docs = new Dictionary<string, ISymbolDocumentWriter>();
        var ctx = new SavedContext(this);
        foreach (var (part, mb, def) in parts)
        {
            ISymbolDocumentWriter? doc = null;
            if (def.SourceFile != null && File.Exists(def.SourceFile) && !docs.TryGetValue(def.SourceFile, out doc))
            {
                doc = module.DefineDocument(def.SourceFile);
                docs[def.SourceFile] = doc;
            }
            IlEmitter.Emit(part, mb.GetILGenerator(), mb, ctx, _options.Optimize, doc);
        }

        // 3. Init: restore memory and the execution-token table.
        var init = tb.DefineMethod("Init", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(ForthVM)]);
        init.DefineParameter(1, ParameterAttributes.None, "vm");
        EmitInit(init.GetILGenerator());

        // 4. CreateVM: a ready-to-use VM for callers from C#.
        int memSize = _engine.VM.Mem.Length;
        var create = tb.DefineMethod("CreateVM", MethodAttributes.Public | MethodAttributes.Static, typeof(ForthVM), Type.EmptyTypes);
        var cil = create.GetILGenerator();
        cil.Emit(OpCodes.Ldc_I4, memSize);
        cil.Emit(OpCodes.Ldc_I4, _engine.VM.DS.Length);
        cil.Emit(OpCodes.Ldnull);
        cil.Emit(OpCodes.Ldnull);
        cil.Emit(OpCodes.Newobj, VmCtor);
        cil.Emit(OpCodes.Dup);
        cil.Emit(OpCodes.Call, init);
        cil.Emit(OpCodes.Ret);

        // 5. Typed public methods for EXPORTed words, sharing one VM.
        if (_engine.Exports.Count > 0)
        {
            var vmField = tb.DefineField("VM", typeof(ForthVM), FieldAttributes.Public | FieldAttributes.Static);
            foreach (var ex in _engine.Exports) EmitExport(tb, ex, vmField, create);
        }

        // 6. Main, for executables.
        MethodBuilder? main = null;
        if (_options.Executable && entry != null)
        {
            main = tb.DefineMethod("Main", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(string[])]);
            main.DefineParameter(1, ParameterAttributes.None, "args");
            var mil = main.GetILGenerator();
            mil.Emit(OpCodes.Ldc_I4, memSize);
            EmitDelegate(mil, init);
            EmitXtDelegate(mil, entry);
            mil.Emit(OpCodes.Call, MRunProgram);
            mil.Emit(OpCodes.Ret);
        }

        tb.CreateType();

        // 7. Serialise the assembly and its portable PDB.
        var metadata = ab.GenerateMetadata(out BlobBuilder ilStream, out BlobBuilder fieldData, out MetadataBuilder pdbBuilder);
        var entryHandle = main != null ? MetadataTokens.MethodDefinitionHandle(main.MetadataToken) : default;
        string pdbPath = Path.ChangeExtension(outPath, ".pdb");
        var pdb = new PortablePdbBuilder(pdbBuilder, metadata.GetRowCounts(), entryHandle);
        var pdbBlob = new BlobBuilder();
        BlobContentId pdbId = pdb.Serialize(pdbBlob);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        using (var fs = File.Create(pdbPath)) pdbBlob.WriteContentTo(fs);

        var debug = new DebugDirectoryBuilder();
        debug.AddCodeViewEntry(Path.GetFileName(pdbPath), pdbId, pdb.FormatVersion);

        var peBuilder = new ManagedPEBuilder(
            header: main != null ? PEHeaderBuilder.CreateExecutableHeader() : PEHeaderBuilder.CreateLibraryHeader(),
            metadataRootBuilder: new MetadataRootBuilder(metadata),
            ilStream: ilStream,
            mappedFieldData: fieldData,
            debugDirectoryBuilder: debug,
            entryPoint: entryHandle);
        var peBlob = new BlobBuilder();
        peBuilder.Serialize(peBlob);
        using (var fs = File.Create(outPath)) peBlob.WriteContentTo(fs);

        // 8. Beside it: the runtime library and REFERENCE'd assemblies, and for executables a runtimeconfig.json.
        string outDir = Path.GetDirectoryName(outPath)!;
        string runtimeDll = typeof(ForthVM).Assembly.Location;
        if (!string.IsNullOrEmpty(runtimeDll))
        {
            File.Copy(runtimeDll, Path.Combine(outDir, Path.GetFileName(runtimeDll)), overwrite: true);
        }
        foreach (var (_, refPath) in _engine.Types.References)
        {
            if (refPath == null) continue;
            string dest = Path.Combine(outDir, Path.GetFileName(refPath));
            if (!string.Equals(Path.GetFullPath(refPath), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                File.Copy(refPath, dest, overwrite: true);
        }
        if (main != null)
        {
            var v = Environment.Version;
            File.WriteAllText(Path.ChangeExtension(outPath, ".runtimeconfig.json"),
                $$"""
                {
                  "runtimeOptions": {
                    "tfm": "net{{v.Major}}.{{v.Minor}}",
                    "framework": { "name": "Microsoft.NETCore.App", "version": "{{v.Major}}.{{v.Minor}}.0" }
                  }
                }
                """);
        }

        return new BuildResult(outPath, pdbPath, typeName, _wordMethods.Count, parts.Count) { ExportedMethods = _exported };
    }

    // ---------------- Init ----------------

    private void EmitInit(ILGenerator il)
    {
        var vm = _engine.VM;
        long here = vm.Here, strings = vm.StringSpace;
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldstr, Convert.ToBase64String(vm.Mem, 0, (int)here));
        il.Emit(OpCodes.Ldc_I8, here);
        il.Emit(OpCodes.Ldstr, Convert.ToBase64String(vm.Mem, (int)strings, vm.Mem.Length - (int)strings));
        il.Emit(OpCodes.Ldc_I8, strings);
        il.Emit(OpCodes.Call, MLoadImage);

        // Recreate the .NET call sites that compiled code refers to by number.
        foreach (var site in vm.Sites)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4, (int)site.Kind);
            EmitType(il, site.Type);
            il.Emit(OpCodes.Ldstr, site.Member);
            il.Emit(OpCodes.Ldc_I4, site.Argc);
            EmitTypeArray(il, site.Signature);
            EmitTypeArray(il, site.GenericArgs);
            il.Emit(OpCodes.Ldstr, site.Text);
            il.Emit(site.TypedInstance ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Call, MDefineSite);
        }

        // Register every xt in order so stored xts (DEFER, ' tables) keep their meaning.
        int count = vm.XtTable.Count;
        for (int xt = 1; xt < count; xt++)
        {
            il.Emit(OpCodes.Ldarg_0);
            var w = _engine.WordAtXt(xt);
            if (w == null) EmitUnsupported(il, $"xt {xt}");
            else EmitXtDelegate(il, w);
            il.Emit(OpCodes.Call, MRegisterXt);
            il.Emit(OpCodes.Pop);
        }
        il.Emit(OpCodes.Ret);
    }

    private static void EmitType(ILGenerator il, Type? t)
    {
        if (t == null)
        {
            il.Emit(OpCodes.Ldnull);
            return;
        }
        il.Emit(OpCodes.Ldtoken, t);
        il.Emit(OpCodes.Call, MGetTypeFromHandle);
    }

    private static void EmitTypeArray(ILGenerator il, Type[]? types)
    {
        if (types == null)
        {
            il.Emit(OpCodes.Ldnull);
            return;
        }
        il.Emit(OpCodes.Ldc_I4, types.Length);
        il.Emit(OpCodes.Newarr, typeof(Type));
        for (int i = 0; i < types.Length; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            EmitType(il, types[i]);
            il.Emit(OpCodes.Stelem_Ref);
        }
    }

    // ---------------- EXPORT ----------------

    /// <summary>
    /// <c>public static R Name(P1 a, ...)</c>: pushes the arguments onto the shared VM's
    /// stacks, runs the word, and pops the result.
    /// </summary>
    private void EmitExport(TypeBuilder tb, Interop.Export ex, FieldBuilder vmField, MethodBuilder create)
    {
        string methodName = UniqueName(ex.MethodName);
        _exported.Add(new ExportedMethod(ex, methodName));
        var mb = tb.DefineMethod(methodName, MethodAttributes.Public | MethodAttributes.Static, ex.Result ?? typeof(void), ex.Parameters);
        for (int i = 0; i < ex.Parameters.Length; i++) mb.DefineParameter(i + 1, ParameterAttributes.None, "arg" + (i + 1));
        var il = mb.GetILGenerator();

        var ready = il.DefineLabel();
        il.Emit(OpCodes.Ldsfld, vmField);
        il.Emit(OpCodes.Brtrue, ready);
        il.Emit(OpCodes.Call, create);
        il.Emit(OpCodes.Stsfld, vmField);
        il.MarkLabel(ready);

        for (int i = 0; i < ex.Parameters.Length; i++)
        {
            il.Emit(OpCodes.Ldsfld, vmField);
            il.Emit(OpCodes.Ldarg, i);
            il.Emit(OpCodes.Call, PushResultDef.MakeGenericMethod(ex.Parameters[i]));
        }

        il.Emit(OpCodes.Ldsfld, vmField);
        if (ex.Word.Kind == WordKind.Colon && _wordMethods.TryGetValue(ex.Word, out var target))
        {
            il.Emit(OpCodes.Call, target);
        }
        else
        {
            il.Emit(OpCodes.Ldc_I8, (long)ex.Word.Xt);
            il.Emit(OpCodes.Call, typeof(ForthVM).GetMethod(nameof(ForthVM.ExecuteXt))!);
        }

        if (ex.Result != null)
        {
            il.Emit(OpCodes.Ldsfld, vmField);
            il.Emit(OpCodes.Call, PopArgDef.MakeGenericMethod(ex.Result));
        }
        il.Emit(OpCodes.Ret);
    }

    /// <summary>Pushes an Action&lt;ForthVM&gt; that does what executing <paramref name="w"/> does.</summary>
    private void EmitXtDelegate(ILGenerator il, Word w)
    {
        switch (w.Kind)
        {
            case WordKind.Colon when _wordMethods.TryGetValue(w, out var mb):
                EmitDelegate(il, mb);
                return;
            case WordKind.Primitive when w.Method != null && IsRuntimeMethod(w.Method):
                EmitDelegate(il, w.Method);
                return;
            case WordKind.Constant:
                il.Emit(OpCodes.Ldc_I8, w.Value);
                il.Emit(OpCodes.Call, Support(nameof(RuntimeSupport.Constant)));
                return;
            case WordKind.TwoConstant:
                il.Emit(OpCodes.Ldc_I8, w.Value);
                il.Emit(OpCodes.Ldc_I8, w.Value2);
                il.Emit(OpCodes.Call, Support(nameof(RuntimeSupport.TwoConstant)));
                return;
            case WordKind.Create:
                il.Emit(OpCodes.Ldc_I8, w.Body);
                if (w.DoesId >= 0 && _doesMethods.TryGetValue(w.DoesId, out var does)) EmitDelegate(il, does);
                else il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Call, Support(nameof(RuntimeSupport.Create)));
                return;
            case WordKind.Value:
                il.Emit(OpCodes.Ldc_I8, w.Body);
                il.Emit(OpCodes.Call, Support(nameof(RuntimeSupport.Value)));
                return;
            case WordKind.TwoValue:
                il.Emit(OpCodes.Ldc_I8, w.Body);
                il.Emit(OpCodes.Call, Support(nameof(RuntimeSupport.TwoValue)));
                return;
            case WordKind.FValue:
                il.Emit(OpCodes.Ldc_I8, w.Body);
                il.Emit(OpCodes.Call, Support(nameof(RuntimeSupport.FValue)));
                return;
            case WordKind.Deferred:
                il.Emit(OpCodes.Ldc_I8, w.Body);
                il.Emit(OpCodes.Call, Support(nameof(RuntimeSupport.Deferred)));
                return;
            default:
                EmitUnsupported(il, string.IsNullOrEmpty(w.Name) ? "this word" : w.Name);
                return;
        }
    }

    private static void EmitDelegate(ILGenerator il, MethodInfo target)
    {
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ldftn, target);
        il.Emit(OpCodes.Newobj, ActionCtor);
    }

    private static void EmitUnsupported(ILGenerator il, string name)
    {
        il.Emit(OpCodes.Ldstr, name);
        il.Emit(OpCodes.Call, Support(nameof(RuntimeSupport.UnsupportedWord)));
    }

    private static MethodInfo Support(string name) => typeof(RuntimeSupport).GetMethod(name)!;

    internal static bool IsRuntimeMethod(MethodInfo m) => m.DeclaringType?.Assembly == typeof(ForthVM).Assembly;

    // ---------------- Names ----------------

    private readonly List<ExportedMethod> _exported = new();

    private string UniqueName(string name)
    {
        string n = name;
        for (int i = 2; !_usedNames.Add(n); i++) n = $"{name}_{i}";
        return n;
    }

    private static string SafeNamespace(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name) sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '.' ? c : '_');
        if (sb.Length == 0 || char.IsDigit(sb[0])) sb.Insert(0, '_');
        return sb.ToString();
    }

    /// <summary>Calls go to generated methods for colon words and to Forth.Runtime for primitives.</summary>
    private sealed class SavedContext(AssemblyWriter writer) : IEmitContext
    {
        public MethodInfo? DirectTarget(Word w) => w.Kind switch
        {
            WordKind.Colon => writer._wordMethods.GetValueOrDefault(w),
            WordKind.Primitive when w.Method != null && IsRuntimeMethod(w.Method) => w.Method,
            _ => null,
        };

        public bool AllowEngineCalls => false;

        public bool DebugHooks => false;
    }
}

using Forth.Runtime;
using Forth.Runtime.Primitives;
using static Forth.Engine.EngineRuntime;

namespace Forth.Engine.Words;

/// <summary>Words that create definitions: colon definitions, CREATE, VARIABLE, CONSTANT and friends.</summary>
internal static class DefiningWords
{
    // ---------------- Colon definitions ----------------

    [ForthWord(":", Effect = "( \"name\" -- colon-sys )", Doc = "Start a new definition.")]
    public static void Colon(ForthVM vm)
    {
        var e = E(vm);
        string name = e.ParseRequiredName();
        StartColon(e, name, reveal: true);
    }

    [ForthWord(":NONAME", Effect = "( -- xt colon-sys )", Doc = "Start a definition with no name; leaves its xt.")]
    public static void NoName(ForthVM vm)
    {
        var e = E(vm);
        var w = StartColon(e, "", reveal: false);
        vm.Push(w.Xt);
    }

    private static Word StartColon(ForthEngine e, string name, bool reveal)
    {
        if (e.Compiler != null) throw new ForthException(ForthError.CompilerNesting);
        var w = new Word(name, WordKind.Colon);
        e.RecordSource(w); // the line of the colon, not of the semicolon
        e.AssignXt(w, _ => throw new ForthException(ForthError.UnsupportedOperation, $"{name} is not finished"));
        e.Compiler = new Compiler(e, w, e.VM.Sp) { };
        e.PendingReveal = reveal;
        e.VM.State = -1;
        return w;
    }

    [ForthWord(";", Immediate = true, CompileOnly = true, Effect = "( colon-sys -- )", Doc = "End the current definition.")]
    public static void SemiColon(ForthVM vm)
    {
        var e = E(vm);
        var c = e.RequireCompiler();
        c.Finish();
        if (e.CheckStackEffects && StackEffects.Check(c.Definition) is { } warning) e.Warn(warning);
        e.Compiler = null;
        vm.State = 0;
        if (e.PendingReveal) e.Reveal(c.Word);
        else e.Latest = c.Word;
    }

    [ForthWord("[", Immediate = true, Effect = "( -- )", Doc = "Switch to interpreting.")]
    public static void LeftBracket(ForthVM vm) => vm.State = 0;

    [ForthWord("]", Effect = "( -- )", Doc = "Switch to compiling.")]
    public static void RightBracket(ForthVM vm) => vm.State = -1;

    [ForthWord("IMMEDIATE", Effect = "( -- )", Doc = "Make the latest definition immediate.")]
    public static void Immediate(ForthVM vm)
    {
        var w = E(vm).Latest ?? throw new ForthException(ForthError.UnsupportedOperation, "no definition to make immediate");
        w.Immediate = true;
    }

    [ForthWord("RECURSE", Immediate = true, CompileOnly = true, Effect = "( -- )")]
    public static void Recurse(ForthVM vm) => E(vm).RequireCompiler().EmitRecurse();

    [ForthWord("DOES>", Immediate = true, CompileOnly = true, Effect = "( -- )", Doc = "Give the latest CREATEd word the run-time behaviour that follows.")]
    public static void Does(ForthVM vm) => E(vm).RequireCompiler().Does();

    // ---------------- Data definitions ----------------

    internal static Word CreateWord(ForthEngine e, string name, WordKind kind)
    {
        var vm = e.VM;
        vm.Align();
        var w = new Word(name, kind) { Body = vm.Here };
        Action<ForthVM> run = kind switch
        {
            WordKind.Value => v => v.Push(v.FetchCell(w.Body)),
            WordKind.TwoValue => v =>
            {
                v.Push(v.FetchCell(w.Body + ForthVM.CellSize));
                v.Push(v.FetchCell(w.Body));
            },
            WordKind.Deferred => v => ControlRuntime.ExecuteDeferred(v, w.Body),
            WordKind.FValue => v => FloatWords.FetchFloatAt(v, w.Body),
            _ => v =>
            {
                v.Push(w.Body);
                w.Does?.Invoke(v);
            },
        };
        e.AssignXt(w, run);
        e.Reveal(w);
        return w;
    }

    [ForthWord("CREATE", Effect = "( \"name\" -- )", Doc = "Define a word that pushes the address of the data space that follows.")]
    public static void Create(ForthVM vm)
    {
        var e = E(vm);
        CreateWord(e, e.ParseRequiredName(), WordKind.Create);
    }

    [ForthWord("VARIABLE", Effect = "( \"name\" -- )")]
    public static void Variable(ForthVM vm)
    {
        var e = E(vm);
        CreateWord(e, e.ParseRequiredName(), WordKind.Create);
        vm.Allot(ForthVM.CellSize);
    }

    [ForthWord("2VARIABLE", Effect = "( \"name\" -- )")]
    public static void TwoVariable(ForthVM vm)
    {
        var e = E(vm);
        CreateWord(e, e.ParseRequiredName(), WordKind.Create);
        vm.Allot(2 * ForthVM.CellSize);
    }

    [ForthWord("BUFFER:", Effect = "( u \"name\" -- )")]
    public static void Buffer(ForthVM vm)
    {
        var e = E(vm);
        long u = vm.Pop();
        CreateWord(e, e.ParseRequiredName(), WordKind.Create);
        vm.Allot(u);
    }

    [ForthWord("CONSTANT", Effect = "( x \"name\" -- )")]
    public static void Constant(ForthVM vm)
    {
        var e = E(vm);
        long x = vm.Pop();
        KeepObjectAlive(vm, x);
        var w = new Word(e.ParseRequiredName(), WordKind.Constant) { Value = x };
        e.AssignXt(w, v => v.Push(x));
        e.Reveal(w);
    }

    /// <summary>
    /// A constant that holds a .NET object keeps a copy of its handle in data space,
    /// where the object table's collector can see it.
    /// </summary>
    private static void KeepObjectAlive(ForthVM vm, long x)
    {
        if (!Forth.Runtime.Interop.ObjectTable.IsHandle(x)) return;
        vm.Align();
        vm.CommaCell(x);
    }

    [ForthWord("2CONSTANT", Effect = "( x1 x2 \"name\" -- )")]
    public static void TwoConstant(ForthVM vm)
    {
        var e = E(vm);
        long x2 = vm.Pop(), x1 = vm.Pop();
        KeepObjectAlive(vm, x1);
        KeepObjectAlive(vm, x2);
        var w = new Word(e.ParseRequiredName(), WordKind.TwoConstant) { Value = x1, Value2 = x2 };
        e.AssignXt(w, v =>
        {
            v.Push(x1);
            v.Push(x2);
        });
        e.Reveal(w);
    }

    [ForthWord("VALUE", Effect = "( x \"name\" -- )")]
    public static void Value(ForthVM vm)
    {
        var e = E(vm);
        long x = vm.Pop();
        CreateWord(e, e.ParseRequiredName(), WordKind.Value);
        vm.CommaCell(x);
    }

    [ForthWord("2VALUE", Effect = "( x1 x2 \"name\" -- )")]
    public static void TwoValue(ForthVM vm)
    {
        var e = E(vm);
        long x2 = vm.Pop(), x1 = vm.Pop();
        CreateWord(e, e.ParseRequiredName(), WordKind.TwoValue);
        vm.CommaCell(x2);
        vm.CommaCell(x1);
    }

    [ForthWord("TO", Immediate = true, Effect = "( x \"name\" -- )", Doc = "Store a new value in a VALUE or 2VALUE.")]
    public static void To(ForthVM vm)
    {
        var e = E(vm);
        var w = FindRequired(e);
        var store = w.Kind switch
        {
            WordKind.Value => typeof(MemoryWords).GetMethod(nameof(MemoryWords.Store))!,
            WordKind.TwoValue => typeof(DoubleWords).GetMethod(nameof(DoubleWords.TwoStore))!,
            WordKind.FValue => typeof(FloatWords).GetMethod(nameof(FloatWords.FStore))!,
            _ => throw new ForthException(ForthError.ArgumentTypeMismatch, $"{w.Name} is not a VALUE, 2VALUE or FVALUE"),
        };
        if (vm.State == 0)
        {
            vm.Push(w.Body);
            store.CreateDelegate<Action<ForthVM>>()(vm);
        }
        else
        {
            var c = e.RequireCompiler();
            c.EmitLiteral(w.Body);
            c.EmitCall(store);
        }
    }

    [ForthWord("DEFER", Effect = "( \"name\" -- )")]
    public static void Defer(ForthVM vm)
    {
        var e = E(vm);
        CreateWord(e, e.ParseRequiredName(), WordKind.Deferred);
        vm.CommaCell(0);
    }

    private static Word DeferredByXt(ForthEngine e, long xt)
    {
        var w = e.WordByXt(xt);
        if (w.Kind != WordKind.Deferred) throw new ForthException(ForthError.ArgumentTypeMismatch, $"{w.Name} is not a DEFER");
        return w;
    }

    [ForthWord("DEFER@", Effect = "( xt1 -- xt2 )")]
    public static void DeferFetch(ForthVM vm) => vm.Push(vm.FetchCell(DeferredByXt(E(vm), vm.Pop()).Body));

    [ForthWord("DEFER!", Effect = "( xt2 xt1 -- )")]
    public static void DeferStore(ForthVM vm)
    {
        var w = DeferredByXt(E(vm), vm.Pop());
        vm.StoreCell(w.Body, vm.Pop());
    }

    [ForthWord("IS", Immediate = true, Effect = "( xt \"name\" -- )")]
    public static void Is(ForthVM vm)
    {
        var e = E(vm);
        var w = FindRequired(e);
        if (w.Kind != WordKind.Deferred) throw new ForthException(ForthError.ArgumentTypeMismatch, $"{w.Name} is not a DEFER");
        if (vm.State == 0)
        {
            vm.StoreCell(w.Body, vm.Pop());
        }
        else
        {
            var c = e.RequireCompiler();
            c.EmitLiteral(w.Body);
            c.EmitCall(typeof(MemoryWords).GetMethod(nameof(MemoryWords.Store))!);
        }
    }

    [ForthWord("ACTION-OF", Immediate = true, Effect = "( \"name\" -- xt )")]
    public static void ActionOf(ForthVM vm)
    {
        var e = E(vm);
        var w = FindRequired(e);
        if (w.Kind != WordKind.Deferred) throw new ForthException(ForthError.ArgumentTypeMismatch, $"{w.Name} is not a DEFER");
        if (vm.State == 0)
        {
            vm.Push(vm.FetchCell(w.Body));
        }
        else
        {
            var c = e.RequireCompiler();
            c.EmitLiteral(w.Body);
            c.EmitCall(typeof(MemoryWords).GetMethod(nameof(MemoryWords.Fetch))!);
        }
    }

    [ForthWord(">BODY", Effect = "( xt -- a-addr )")]
    public static void ToBody(ForthVM vm)
    {
        var w = E(vm).WordByXt(vm.Pop());
        if (w.Kind is not (WordKind.Create or WordKind.Value or WordKind.TwoValue or WordKind.Deferred))
            throw new ForthException(ForthError.ArgumentTypeMismatch, $"{w.Name} has no data field");
        vm.Push(w.Body);
    }

    [ForthWord("MARKER", Effect = "( \"name\" -- )", Doc = "Define a word that, when run, forgets itself and everything defined after it.")]
    public static void Marker(ForthVM vm)
    {
        var e = E(vm);
        string name = e.ParseRequiredName();
        var snapshot = e.TakeSnapshot();
        var w = new Word(name, WordKind.Primitive);
        e.AssignXt(w, _ => e.RestoreSnapshot(snapshot));
        e.Reveal(w);
    }

    internal static Word FindRequired(ForthEngine e)
    {
        string name = e.ParseRequiredName();
        return e.Find(name) ?? throw new ForthException(ForthError.UndefinedWord, name);
    }
}

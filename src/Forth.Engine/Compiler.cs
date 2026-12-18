using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Forth.Runtime;
using Forth.Runtime.Primitives;

namespace Forth.Engine;

/// <summary>Kinds of entry on the compile-time control-flow stack.</summary>
internal enum CsKind
{
    Orig,
    Dest,
    Do,
    Case,
    Of,
}

/// <summary>An entry on the control-flow stack.</summary>
internal sealed class CsItem
{
    public CsItem(CsKind kind, Label label)
    {
        Kind = kind;
        Label = label;
    }

    public CsKind Kind { get; }

    /// <summary>Orig/Dest: the branch target. Do: loop start. Case: end. Of: next test.</summary>
    public Label Label { get; }

    /// <summary>Do only: where LEAVE jumps (unloops, then continues after the loop).</summary>
    public Label Leave { get; init; }

    /// <summary>Do only: after the loop, past the UNLOOP (?DO skips here).</summary>
    public Label Done { get; init; }
}

/// <summary>
/// Compiles one colon definition (and any DOES&gt; parts) into DynamicMethods.
/// Each Forth word becomes a static method <c>void Word(ForthVM vm)</c>; calls to other
/// words are direct IL calls, so the JIT can inline and optimise across them.
/// </summary>
internal sealed class Compiler
{
    private static readonly MethodInfo MPush = typeof(ForthVM).GetMethod(nameof(ForthVM.Push))!;
    private static readonly MethodInfo MPopFlag = typeof(ForthVM).GetMethod(nameof(ForthVM.PopFlag))!;
    private static readonly MethodInfo MExecuteXt = typeof(ForthVM).GetMethod(nameof(ForthVM.ExecuteXt))!;
    private static readonly MethodInfo MFetchCell = typeof(ForthVM).GetMethod(nameof(ForthVM.FetchCell))!;
    private static readonly MethodInfo MEnsureStack = typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.EnsureSufficientExecutionStack))!;
    private static readonly MethodInfo MDo = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.Do))!;
    private static readonly MethodInfo MQDo = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.QDo))!;
    private static readonly MethodInfo MLoop = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.LoopStep1))!;
    private static readonly MethodInfo MPlusLoop = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.PlusLoopStep))!;
    private static readonly MethodInfo MUnloop = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.Unloop))!;
    private static readonly MethodInfo MOf = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.Of))!;
    private static readonly MethodInfo MDrop = typeof(StackWords).GetMethod(nameof(StackWords.Drop))!;
    private static readonly MethodInfo MSetDoes = typeof(EngineRuntime).GetMethod(nameof(EngineRuntime.SetDoes))!;

    private readonly ForthEngine _engine;
    private DynamicMethod _method;
    private ILGenerator _il;
    private int _pendingDoesId = -1;

    /// <summary>The control-flow stack (orig/dest/do-sys) for this definition.</summary>
    public List<CsItem> ControlStack { get; } = new();

    /// <summary>The word being defined.</summary>
    public Word Word { get; }

    /// <summary>The data stack depth when the definition started, to detect imbalance.</summary>
    public int StartDepth { get; }

    public Compiler(ForthEngine engine, Word word, int startDepth)
    {
        _engine = engine;
        Word = word;
        StartDepth = startDepth;
        _method = NewMethod(word.Name);
        _il = _method.GetILGenerator();
        _il.Emit(OpCodes.Call, MEnsureStack);
        word.Method = _method;
    }

    private static DynamicMethod NewMethod(string name) =>
        new(string.IsNullOrEmpty(name) ? "noname" : name, typeof(void), [typeof(ForthVM)], typeof(ForthVM).Module, skipVisibility: true);

    /// <summary>The method currently being generated (target of RECURSE).</summary>
    public MethodInfo CurrentMethod => _method;

    // ---------------- Basic emission ----------------

    public void EmitLiteral(long value)
    {
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Ldc_I8, value);
        _il.Emit(OpCodes.Call, MPush);
    }

    /// <summary>Emits a call to a static method taking only the VM.</summary>
    public void EmitCall(MethodInfo method)
    {
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Call, method);
    }

    public void EmitExecuteXt(long xt)
    {
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Ldc_I8, xt);
        _il.Emit(OpCodes.Call, MExecuteXt);
    }

    /// <summary>Compiles the execution semantics of <paramref name="w"/>.</summary>
    public void CompileWord(Word w)
    {
        switch (w.Kind)
        {
            case WordKind.Primitive:
            case WordKind.Colon:
                if (w.Method == null) EmitExecuteXt(w.Xt);
                else EmitCall(w.Method);
                break;
            case WordKind.Constant:
                EmitLiteral(w.Value);
                break;
            case WordKind.TwoConstant:
                EmitLiteral(w.Value);
                EmitLiteral(w.Value2);
                break;
            case WordKind.Create:
                if (w.Does == null) EmitLiteral(w.Body);
                else EmitExecuteXt(w.Xt);
                break;
            case WordKind.Value:
                _il.Emit(OpCodes.Ldarg_0);
                _il.Emit(OpCodes.Ldarg_0);
                _il.Emit(OpCodes.Ldc_I8, w.Body);
                _il.Emit(OpCodes.Call, MFetchCell);
                _il.Emit(OpCodes.Call, MPush);
                break;
            default:
                EmitExecuteXt(w.Xt);
                break;
        }
    }

    public void EmitExit() => _il.Emit(OpCodes.Ret);

    public void EmitRecurse() => EmitCall(_method);

    private void EmitBranchIfFalse(Label target)
    {
        EmitCall(MPopFlag);
        _il.Emit(OpCodes.Brfalse, target);
    }

    // ---------------- Control-flow stack ----------------

    private void PushCs(CsItem item) => ControlStack.Add(item);

    private CsItem PopCs(params CsKind[] kinds)
    {
        if (ControlStack.Count == 0) throw new ForthException(ForthError.ControlStructureMismatch);
        var item = ControlStack[^1];
        if (Array.IndexOf(kinds, item.Kind) < 0) throw new ForthException(ForthError.ControlStructureMismatch);
        ControlStack.RemoveAt(ControlStack.Count - 1);
        return item;
    }

    public void If()
    {
        var orig = new CsItem(CsKind.Orig, _il.DefineLabel());
        EmitBranchIfFalse(orig.Label);
        PushCs(orig);
    }

    public void Ahead()
    {
        var orig = new CsItem(CsKind.Orig, _il.DefineLabel());
        _il.Emit(OpCodes.Br, orig.Label);
        PushCs(orig);
    }

    public void Else()
    {
        var orig = PopCs(CsKind.Orig);
        Ahead();
        _il.MarkLabel(orig.Label);
    }

    public void Then() => _il.MarkLabel(PopCs(CsKind.Orig).Label);

    public void Begin()
    {
        var dest = new CsItem(CsKind.Dest, _il.DefineLabel());
        _il.MarkLabel(dest.Label);
        PushCs(dest);
    }

    public void Until() => EmitBranchIfFalse(PopCs(CsKind.Dest).Label);

    public void Again() => _il.Emit(OpCodes.Br, PopCs(CsKind.Dest).Label);

    public void While()
    {
        var dest = PopCs(CsKind.Dest);
        If();
        PushCs(dest);
    }

    public void Repeat()
    {
        Again();
        Then();
    }

    public void CsPick(int u)
    {
        if (u < 0 || u >= ControlStack.Count) throw new ForthException(ForthError.ControlStructureMismatch);
        PushCs(ControlStack[ControlStack.Count - 1 - u]);
    }

    public void CsRoll(int u)
    {
        if (u < 0 || u >= ControlStack.Count) throw new ForthException(ForthError.ControlStructureMismatch);
        int i = ControlStack.Count - 1 - u;
        var item = ControlStack[i];
        ControlStack.RemoveAt(i);
        ControlStack.Add(item);
    }

    public void Do(bool question)
    {
        var item = new CsItem(CsKind.Do, _il.DefineLabel())
        {
            Leave = _il.DefineLabel(),
            Done = _il.DefineLabel(),
        };
        if (question)
        {
            EmitCall(MQDo);
            _il.Emit(OpCodes.Brtrue, item.Done);
        }
        else
        {
            EmitCall(MDo);
        }
        _il.MarkLabel(item.Label);
        PushCs(item);
    }

    public void Loop(bool plus)
    {
        var item = PopCs(CsKind.Do);
        EmitCall(plus ? MPlusLoop : MLoop);
        _il.Emit(OpCodes.Brfalse, item.Label);
        _il.MarkLabel(item.Leave);
        EmitCall(MUnloop);
        _il.MarkLabel(item.Done);
    }

    public void Leave()
    {
        for (int i = ControlStack.Count - 1; i >= 0; i--)
        {
            if (ControlStack[i].Kind == CsKind.Do)
            {
                _il.Emit(OpCodes.Br, ControlStack[i].Leave);
                return;
            }
        }
        throw new ForthException(ForthError.ControlStructureMismatch);
    }

    public void Case() => PushCs(new CsItem(CsKind.Case, _il.DefineLabel()));

    public void Of()
    {
        var item = new CsItem(CsKind.Of, _il.DefineLabel());
        EmitCall(MOf);
        _il.Emit(OpCodes.Brfalse, item.Label);
        PushCs(item);
    }

    public void EndOf()
    {
        var of = PopCs(CsKind.Of);
        if (ControlStack.Count == 0 || ControlStack[^1].Kind != CsKind.Case)
            throw new ForthException(ForthError.ControlStructureMismatch);
        _il.Emit(OpCodes.Br, ControlStack[^1].Label);
        _il.MarkLabel(of.Label);
    }

    public void EndCase()
    {
        var c = PopCs(CsKind.Case);
        EmitCall(MDrop);
        _il.MarkLabel(c.Label);
    }

    // ---------------- DOES> and completion ----------------

    /// <summary>
    /// DOES&gt;: ends the current method with "make the latest word run the code that
    /// follows", then starts a new method for that code.
    /// </summary>
    public void Does()
    {
        int id = _engine.AllocateDoesSlot();
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Ldc_I4, id);
        _il.Emit(OpCodes.Call, MSetDoes);
        FinishCurrentMethod();
        _pendingDoesId = id;
        _method = NewMethod(Word.Name + " (does)");
        _il = _method.GetILGenerator();
        _il.Emit(OpCodes.Call, MEnsureStack);
    }

    private bool _mainDone;

    private void FinishCurrentMethod()
    {
        _il.Emit(OpCodes.Ret);
        var del = _method.CreateDelegate<Action<ForthVM>>();
        if (!_mainDone)
        {
            _mainDone = true;
            _engine.VM.XtTable[Word.Xt] = del;
        }
        else
        {
            _engine.SetDoesSlot(_pendingDoesId, del);
        }
    }

    /// <summary>Completes the definition (at <c>;</c>).</summary>
    public void Finish()
    {
        if (ControlStack.Count != 0) throw new ForthException(ForthError.ControlStructureMismatch);
        FinishCurrentMethod();
    }
}

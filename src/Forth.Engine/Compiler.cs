using System.Reflection;
using System.Reflection.Emit;
using Forth.Engine.Compilation;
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
    Attempt,
    OrElse,
    Choice,
}

/// <summary>An entry on the control-flow stack. Labels are numbers local to the current part.</summary>
internal sealed record CsItem(CsKind Kind, int Label, int Leave = -1, int Done = -1);

/// <summary>
/// Compiles one colon definition (and any DOES&gt; parts). The compiler records a list
/// of <see cref="Op"/>s; at <c>;</c> each part is turned into a DynamicMethod by
/// <see cref="IlEmitter"/>. The same recorded ops are used again by <c>forth build</c>
/// to write a saved assembly.
/// </summary>
internal sealed class Compiler
{
    private static readonly MethodInfo MDo = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.Do))!;
    private static readonly MethodInfo MQDo = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.QDo))!;
    private static readonly MethodInfo MLoop = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.LoopStep1))!;
    private static readonly MethodInfo MPlusLoop = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.PlusLoopStep))!;
    private static readonly MethodInfo MUnloop = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.Unloop))!;
    private static readonly MethodInfo MOf = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.Of))!;
    private static readonly MethodInfo MDrop = typeof(StackWords).GetMethod(nameof(StackWords.Drop))!;

    private readonly ForthEngine _engine;
    private Part _part;

    public Compiler(ForthEngine engine, Word word, int startDepth)
    {
        _engine = engine;
        Word = word;
        StartDepth = startDepth;
        Definition = new Definition(word, engine.CurrentSourceFile);
        _part = new Part(word.Name, -1);
        Definition.Parts.Add(_part);
    }

    /// <summary>The control-flow stack (orig/dest/do-sys) for this definition.</summary>
    public List<CsItem> ControlStack { get; } = new();

    /// <summary>The word being defined.</summary>
    public Word Word { get; }

    /// <summary>The recorded definition.</summary>
    public Definition Definition { get; }

    /// <summary>True until the first op is compiled (so a stack comment can still be recorded).</summary>
    public bool IsEmpty => Definition.Parts.Count == 1 && _part.Ops.Count == 0;

    /// <summary>The data stack depth when the definition started.</summary>
    public int StartDepth { get; }

    // ---------------- Recording ----------------

    private void Add(Op op) => _part.Ops.Add(op with { Line = _engine.CurrentLine });

    private int NewLabel() => _part.LabelCount++;

    public void EmitLiteral(long value) => Add(new LitOp(value));

    public void EmitFloatLiteral(double value) => Add(new FLitOp(value));

    /// <summary>
    /// Compiles a .NET call. A static member with one fitting overload is called directly;
    /// anything else goes through a call site that picks the overload at run time.
    /// </summary>
    public void EmitInterop(Forth.Runtime.Interop.InteropSite site)
    {
        var field = site.StaticField();
        if (field != null)
        {
            if (site.Kind == Forth.Runtime.Interop.SiteKind.Set && (field.IsLiteral || field.IsInitOnly))
                throw new ForthException(ForthError.InteropBinding, $"{site.Text}: {field.Name} is read-only");
            Add(new DirectInteropOp(site, null, field));
            return;
        }
        var target = site.UniqueTarget();
        if (target != null && Interop.DirectCall.CanEmit(target))
        {
            Add(new DirectInteropOp(site, target, null));
            return;
        }
        int id = _engine.VM.Sites.Count;
        _engine.VM.Sites.Add(site);
        Add(new InteropOp(id));
    }

    /// <summary>Records a call to a static helper <c>void M(ForthVM)</c>.</summary>
    public void EmitCall(MethodInfo method)
    {
        if (method.DeclaringType?.Assembly == typeof(Compiler).Assembly)
            Add(new EngineHelperOp(method, method.Name));
        else
            Add(new HelperOp(method));
    }

    /// <summary>Compiles the execution semantics of <paramref name="w"/>.</summary>
    public void CompileWord(Word w) => Add(new WordOp(w));

    /// <summary>Records a debug hook for the token about to be compiled.</summary>
    public void EmitDebugStep(int locationId) => Add(new DebugStepOp(locationId));

    public void EmitExit() => Add(new ExitOp());

    public void EmitRecurse() => Add(new RecurseOp());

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
        var orig = new CsItem(CsKind.Orig, NewLabel());
        Add(new BranchIfFalseOp(orig.Label));
        PushCs(orig);
    }

    public void Ahead()
    {
        var orig = new CsItem(CsKind.Orig, NewLabel());
        Add(new BranchOp(orig.Label));
        PushCs(orig);
    }

    public void Else()
    {
        var orig = PopCs(CsKind.Orig);
        Ahead();
        Add(new LabelOp(orig.Label));
    }

    public void Then()
    {
        var item = PopCs(CsKind.Orig, CsKind.OrElse);
        Add(item.Kind == CsKind.OrElse ? new AttemptEndOp(item.Label) : new LabelOp(item.Label));
    }

    private int _attempts;

    /// <summary>ATTEMPT: the code up to ORELSE runs with a checkpoint.</summary>
    public void Attempt()
    {
        int id = _attempts++;
        Add(new AttemptOp(id));
        PushCs(new CsItem(CsKind.Attempt, id));
    }

    /// <summary>ORELSE: what follows, up to THEN, runs only if the attempt failed and was rolled back.</summary>
    public void OrElse()
    {
        var a = PopCs(CsKind.Attempt);
        Add(new OrElseOp(a.Label));
        PushCs(new CsItem(CsKind.OrElse, a.Label));
    }

    private int _choices;

    /// <summary>The choice points in the current part, so CHOICE&gt; and [] can find their alternatives.</summary>
    private readonly Dictionary<int, ChoiceInfo> _choiceInfo = new();

    /// <summary>
    /// &lt;CHOICE: starts a choice point (after RVM-Forth). The first alternative follows.
    /// The choice point protects the rest of the definition, so it cannot be inside
    /// another control structure.
    /// </summary>
    public void ChoiceBegin()
    {
        if (ControlStack.Count != 0)
            throw new ForthException(ForthError.ControlStructureMismatch,
                "<CHOICE cannot be inside IF, a loop, ATTEMPT or another <CHOICE; put the choice in a word of its own");
        var info = new ChoiceInfo(_choices++) { End = NewLabel() };
        info.Alternatives.Add(NewLabel());
        _choiceInfo[info.Id] = info;
        Add(new ChoiceOp(info));
        Add(new LabelOp(info.Alternatives[0]));
        PushCs(new CsItem(CsKind.Choice, info.Id));
    }

    /// <summary>[]: ends one alternative of &lt;CHOICE and starts the next.</summary>
    public void ChoiceNext()
    {
        var item = PopCs(CsKind.Choice);
        var info = _choiceInfo[item.Label];
        Add(new BranchOp(info.End));
        int next = NewLabel();
        info.Alternatives.Add(next);
        Add(new LabelOp(next));
        PushCs(item);
    }

    /// <summary>CHOICE&gt;: ends the last alternative. Execution continues after it, still inside the choice point.</summary>
    public void ChoiceEnd()
    {
        var item = PopCs(CsKind.Choice);
        Add(new LabelOp(_choiceInfo[item.Label].End));
        HasChoice = true;
    }

    /// <summary>True once the current part has a choice point (DOES&gt; cannot follow it).</summary>
    private bool HasChoice { get; set; }

    public void Begin()
    {
        var dest = new CsItem(CsKind.Dest, NewLabel());
        Add(new LabelOp(dest.Label));
        PushCs(dest);
    }

    public void Until() => Add(new BranchIfFalseOp(PopCs(CsKind.Dest).Label));

    public void Again() => Add(new BranchOp(PopCs(CsKind.Dest).Label));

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
        var item = new CsItem(CsKind.Do, NewLabel(), NewLabel(), NewLabel());
        if (question) Add(new CondHelperOp(MQDo, item.Done, JumpIfTrue: true));
        else Add(new HelperOp(MDo));
        Add(new LabelOp(item.Label));
        PushCs(item);
    }

    public void Loop(bool plus)
    {
        var item = PopCs(CsKind.Do);
        Add(new CondHelperOp(plus ? MPlusLoop : MLoop, item.Label, JumpIfTrue: false));
        Add(new LabelOp(item.Leave));
        Add(new HelperOp(MUnloop));
        Add(new LabelOp(item.Done));
    }

    public void Leave()
    {
        for (int i = ControlStack.Count - 1; i >= 0; i--)
        {
            if (ControlStack[i].Kind == CsKind.Attempt)
                throw new ForthException(ForthError.ControlStructureMismatch, "LEAVE cannot jump out of ATTEMPT");
            if (ControlStack[i].Kind == CsKind.Do)
            {
                Add(new BranchOp(ControlStack[i].Leave));
                return;
            }
        }
        throw new ForthException(ForthError.ControlStructureMismatch);
    }

    public void Case() => PushCs(new CsItem(CsKind.Case, NewLabel()));

    public void Of()
    {
        var item = new CsItem(CsKind.Of, NewLabel());
        Add(new CondHelperOp(MOf, item.Label, JumpIfTrue: false));
        PushCs(item);
    }

    public void EndOf()
    {
        var of = PopCs(CsKind.Of);
        if (ControlStack.Count == 0 || ControlStack[^1].Kind != CsKind.Case)
            throw new ForthException(ForthError.ControlStructureMismatch);
        Add(new BranchOp(ControlStack[^1].Label));
        Add(new LabelOp(of.Label));
    }

    public void EndCase()
    {
        var c = PopCs(CsKind.Case);
        Add(new HelperOp(MDrop));
        Add(new LabelOp(c.Label));
    }

    // ---------------- DOES> and completion ----------------

    /// <summary>
    /// DOES&gt;: ends the current part with "make the latest word run the code that
    /// follows", then starts a new part for that code.
    /// </summary>
    public void Does()
    {
        if (ControlStack.Count != 0) throw new ForthException(ForthError.ControlStructureMismatch);
        if (HasChoice) throw new ForthException(ForthError.ControlStructureMismatch, "DOES> cannot follow <CHOICE ... CHOICE> in the same definition");
        int id = _engine.AllocateDoesSlot();
        Add(new SetDoesOp(id));
        _part = new Part(Word.Name + " (does)", id);
        Definition.Parts.Add(_part);
    }

    /// <summary>Completes the definition (at <c>;</c>): generates and installs the code.</summary>
    public void Finish()
    {
        if (ControlStack.Count != 0) throw new ForthException(ForthError.ControlStructureMismatch);
        if (_engine.Interpreted && Definition.Parts.TrueForAll(OpInterpreter.CanInterpret))
        {
            FinishInterpreted();
            return;
        }
        var methods = new DynamicMethod[Definition.Parts.Count];
        for (int i = 0; i < methods.Length; i++)
        {
            methods[i] = new DynamicMethod(
                string.IsNullOrEmpty(Definition.Parts[i].Name) ? "noname" : Definition.Parts[i].Name,
                typeof(void), [typeof(ForthVM)], typeof(ForthVM).Module, skipVisibility: true);
        }
        Word.Method = methods[0];
        var ctx = new DynamicContext();
        for (int i = 0; i < methods.Length; i++)
        {
            IlEmitter.Emit(Definition.Parts[i], methods[i].GetILGenerator(), methods[i], ctx, _engine.Optimize);
        }
        for (int i = 0; i < methods.Length; i++)
        {
            var del = methods[i].CreateDelegate<Action<ForthVM>>();
            var part = Definition.Parts[i];
            if (part.DoesId < 0) _engine.VM.XtTable[Word.Xt] = del;
            else _engine.SetDoesSlot(part.DoesId, del, Definition, i);
        }
        _engine.Definitions.Add(Definition);
    }

    /// <summary>
    /// Interpreted mode: no IL is generated; each part runs on <see cref="OpInterpreter"/>.
    /// The word has no <see cref="Word.Method"/>, so other code calls it through its xt.
    /// </summary>
    private void FinishInterpreted()
    {
        Word.Method = null;
        for (int i = 0; i < Definition.Parts.Count; i++)
        {
            var part = Definition.Parts[i];
            var del = OpInterpreter.Create(part, _engine.DebugHooks);
            if (part.DoesId < 0) _engine.VM.XtTable[Word.Xt] = del;
            else _engine.SetDoesSlot(part.DoesId, del, Definition, i);
        }
        _engine.Definitions.Add(Definition);
    }

    /// <summary>Calls go straight to primitives and to other words' DynamicMethods.</summary>
    private sealed class DynamicContext : IEmitContext
    {
        public MethodInfo? DirectTarget(Word w) => w.Method;

        public bool AllowEngineCalls => true;

        public bool DebugHooks => true;
    }
}

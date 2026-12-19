using System.Diagnostics.SymbolStore;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Forth.Runtime;
using Forth.Runtime.Primitives;

namespace Forth.Engine.Compilation;

/// <summary>What the emitter needs to know about where the code is going.</summary>
internal interface IEmitContext
{
    /// <summary>The method a call to <paramref name="w"/> should target, or null to dispatch through its xt.</summary>
    MethodInfo? DirectTarget(Word w);

    /// <summary>True for in-memory code, which may call back into the engine (DOES&gt;, COMPILE,).</summary>
    bool AllowEngineCalls { get; }

    /// <summary>True to keep debug hooks (DebugStepOp); saved assemblies drop them.</summary>
    bool DebugHooks { get; }
}

/// <summary>
/// Turns a <see cref="Part"/> into IL.
/// <para>
/// With optimisation on, the emitter keeps the top of the data stack in IL locals (a
/// "virtual stack") while it compiles straight-line code. Literals and simple
/// primitives such as DUP, SWAP, +, @ and = then work on locals instead of the VM's
/// stack array. The virtual stack is written back ("spilled") before anything that
/// needs the real stack: calls to other words, branches and labels. Items are pulled
/// from the real stack only when an inlined word needs more than the virtual stack
/// holds, so underflow is still detected exactly as before.
/// </para>
/// </summary>
internal sealed class IlEmitter
{
    private static readonly MethodInfo MPush = typeof(ForthVM).GetMethod(nameof(ForthVM.Push))!;
    private static readonly MethodInfo MPop = typeof(ForthVM).GetMethod(nameof(ForthVM.Pop))!;
    private static readonly MethodInfo MPopFlag = typeof(ForthVM).GetMethod(nameof(ForthVM.PopFlag))!;
    private static readonly MethodInfo MExecuteXt = typeof(ForthVM).GetMethod(nameof(ForthVM.ExecuteXt))!;
    private static readonly MethodInfo MFetchCell = typeof(ForthVM).GetMethod(nameof(ForthVM.FetchCell))!;
    private static readonly MethodInfo MStoreCell = typeof(ForthVM).GetMethod(nameof(ForthVM.StoreCell))!;
    private static readonly MethodInfo MFetchByte = typeof(ForthVM).GetMethod(nameof(ForthVM.FetchByte))!;
    private static readonly MethodInfo MStoreByte = typeof(ForthVM).GetMethod(nameof(ForthVM.StoreByte))!;
    private static readonly MethodInfo MAddCell = typeof(RuntimeSupport).GetMethod(nameof(RuntimeSupport.AddCell))!;
    private static readonly MethodInfo MIndexI = typeof(RuntimeSupport).GetMethod(nameof(RuntimeSupport.IndexI))!;
    private static readonly MethodInfo MIndexJ = typeof(RuntimeSupport).GetMethod(nameof(RuntimeSupport.IndexJ))!;
    private static readonly MethodInfo MUnsupported = typeof(RuntimeSupport).GetMethod(nameof(RuntimeSupport.Unsupported))!;
    private static readonly MethodInfo MEnsureStack = typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.EnsureSufficientExecutionStack))!;
    private static readonly MethodInfo MFPush = typeof(ForthVM).GetMethod(nameof(ForthVM.FPush))!;
    private static readonly MethodInfo MInteropInvoke = typeof(Forth.Runtime.Interop.RuntimeInterop).GetMethod(nameof(Forth.Runtime.Interop.RuntimeInterop.Invoke))!;
    private static readonly MethodInfo MBegin = typeof(Reversible).GetMethod(nameof(Reversible.Begin))!;
    private static readonly MethodInfo MCommit = typeof(Reversible).GetMethod(nameof(Reversible.Commit))!;
    private static readonly MethodInfo MRollback = typeof(Reversible).GetMethod(nameof(Reversible.Rollback))!;
    private static readonly MethodInfo MBeginChoice = typeof(Reversible).GetMethod(nameof(Reversible.BeginChoice))!;
    private static readonly MethodInfo MChoiceFailed = typeof(Reversible).GetMethod(nameof(Reversible.ChoiceFailed))!;
    private static readonly MethodInfo MSetDoes = typeof(EngineRuntime).GetMethod(nameof(EngineRuntime.SetDoes))!;

    private static readonly MethodInfo MDebugStep = typeof(DebugSupport).GetMethod(nameof(DebugSupport.Step))!;
    private static readonly MethodInfo MDebugEnter = typeof(DebugSupport).GetMethod(nameof(DebugSupport.Enter))!;
    private static readonly MethodInfo MDebugLeave = typeof(DebugSupport).GetMethod(nameof(DebugSupport.Leave))!;

    private static readonly Dictionary<MethodInfo, Action<IlEmitter>> Inline = BuildInlineTable();

    /// <summary>An entry on the virtual stack: a constant, or a local holding a value.</summary>
    private readonly record struct VItem(bool IsConst, long Const, LocalBuilder? Local);

    private readonly ILGenerator _il;
    private readonly MethodInfo _self;
    private readonly IEmitContext _ctx;
    private readonly bool _optimize;
    private readonly ISymbolDocumentWriter? _doc;
    private readonly List<VItem> _vs = new();
    private readonly Label[] _labels;
    private readonly Dictionary<int, (LocalBuilder Checkpoint, Label End)> _attemptState = new();
    private readonly Stack<int> _openAttempts = new();

    /// <summary>Open choice points (keyed like attempts, by -(id+1)): their locals and labels.</summary>
    private readonly Dictionary<int, (LocalBuilder Alt, Label Retry, int Count)> _choiceState = new();
    private Label? _retLabel;
    private bool _debug;

    private void EmitAttemptCall(int id, MethodInfo m)
    {
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Ldloc, _attemptState[id].Checkpoint);
        _il.Emit(OpCodes.Call, m);
    }

    private IlEmitter(Part part, ILGenerator il, MethodInfo self, IEmitContext ctx, bool optimize, ISymbolDocumentWriter? doc)
    {
        _il = il;
        _self = self;
        _ctx = ctx;
        _optimize = optimize;
        _doc = doc;
        _labels = new Label[part.LabelCount];
        for (int i = 0; i < _labels.Length; i++) _labels[i] = il.DefineLabel();
    }

    /// <summary>Emits the IL for one part.</summary>
    public static void Emit(Part part, ILGenerator il, MethodInfo self, IEmitContext ctx, bool optimize, ISymbolDocumentWriter? doc = null)
    {
        var e = new IlEmitter(part, il, self, ctx, optimize, doc);
        e._debug = ctx.DebugHooks && part.Ops.Exists(o => o is DebugStepOp);
        il.Emit(OpCodes.Call, MEnsureStack);
        if (e._debug) e.CallVm(MDebugEnter);
        int lastLine = 0;
        foreach (var op in part.Ops)
        {
            if (doc != null && op.Line > 0 && op.Line != lastLine)
            {
                il.MarkSequencePoint(doc, op.Line, 1, op.Line, 2);
                lastLine = op.Line;
            }
            e.EmitOp(op);
        }
        e.Spill();
        e.CloseChoices();
        if (e._retLabel is { } ret) il.MarkLabel(ret);
        e.EmitRet();
    }

    /// <summary>Returns from the method, first telling the debugger the word has finished.</summary>
    private void EmitRet()
    {
        if (_debug) CallVm(MDebugLeave);
        _il.Emit(OpCodes.Ret);
    }

    private void EmitOp(Op op)
    {
        switch (op)
        {
            case LitOp lit:
                if (_optimize) _vs.Add(new VItem(true, lit.Value, null));
                else PushNow(lit.Value);
                break;
            case WordOp w:
                EmitWord(w.Word);
                break;
            case HelperOp h:
                Spill();
                CallVm(h.Method);
                break;
            case CondHelperOp c:
                Spill();
                CallVm(c.Method);
                _il.Emit(c.JumpIfTrue ? OpCodes.Brtrue : OpCodes.Brfalse, _labels[c.Label]);
                break;
            case EngineHelperOp eh:
                Spill();
                if (_ctx.AllowEngineCalls) CallVm(eh.Method);
                else EmitUnsupported(eh.What);
                break;
            case BranchOp b:
                Spill();
                _il.Emit(OpCodes.Br, _labels[b.Label]);
                break;
            case BranchIfFalseOp bf:
                if (_optimize)
                {
                    Ensure(1);
                    var top = PopV();
                    Spill();
                    Load(top);
                    _il.Emit(OpCodes.Brfalse, _labels[bf.Label]);
                }
                else
                {
                    CallVm(MPopFlag);
                    _il.Emit(OpCodes.Brfalse, _labels[bf.Label]);
                }
                break;
            case LabelOp l:
                Spill();
                _il.MarkLabel(_labels[l.Label]);
                break;
            case ExitOp:
                Spill();
                if (_openAttempts.Count == 0)
                {
                    EmitRet();
                }
                else
                {
                    // EXIT inside ATTEMPT: the attempts succeeded; commit them and leave the try blocks.
                    foreach (int id in _openAttempts) EmitAttemptCall(id, MCommit);
                    _retLabel ??= _il.DefineLabel();
                    _il.Emit(OpCodes.Leave, _retLabel.Value);
                }
                break;
            case AttemptOp a:
            {
                Spill();
                var cp = _il.DeclareLocal(typeof(Reversible.Checkpoint));
                _il.Emit(OpCodes.Ldarg_0);
                _il.Emit(OpCodes.Call, MBegin);
                _il.Emit(OpCodes.Stloc, cp);
                _attemptState[a.Id] = (cp, _il.DefineLabel());
                _il.BeginExceptionBlock();
                _openAttempts.Push(a.Id);
                break;
            }
            case OrElseOp o:
            {
                Spill();
                var (cp, end) = _attemptState[o.Id];
                // Success: commit and skip the safe path.
                EmitAttemptCall(o.Id, MCommit);
                _il.Emit(OpCodes.Leave, end);
                // Failure: roll back, then fall through into the safe path.
                _il.BeginCatchBlock(typeof(Exception));
                var ex = _il.DeclareLocal(typeof(Exception));
                _il.Emit(OpCodes.Stloc, ex);
                _il.Emit(OpCodes.Ldarg_0);
                _il.Emit(OpCodes.Ldloc, cp);
                _il.Emit(OpCodes.Ldloc, ex);
                _il.Emit(OpCodes.Call, MRollback);
                _il.EndExceptionBlock();
                _openAttempts.Pop();
                break;
            }
            case AttemptEndOp e:
                Spill();
                _il.MarkLabel(_attemptState[e.Id].End);
                break;
            case RecurseOp:
                Spill();
                CallVm(_self);
                break;
            case FLitOp fl:
                Spill();
                _il.Emit(OpCodes.Ldarg_0);
                _il.Emit(OpCodes.Ldc_R8, fl.Value);
                _il.Emit(OpCodes.Call, MFPush);
                break;
            case InteropOp io:
                Spill();
                _il.Emit(OpCodes.Ldarg_0);
                _il.Emit(OpCodes.Ldc_I4, io.SiteId);
                _il.Emit(OpCodes.Call, MInteropInvoke);
                break;
            case DirectInteropOp di:
                Spill();
                Interop.DirectCall.Emit(_il, di);
                break;
            case SetDoesOp d:
                Spill();
                if (_ctx.AllowEngineCalls)
                {
                    _il.Emit(OpCodes.Ldarg_0);
                    _il.Emit(OpCodes.Ldc_I4, d.DoesId);
                    _il.Emit(OpCodes.Call, MSetDoes);
                }
                else
                {
                    EmitUnsupported("DOES> at run time");
                }
                EmitRet();
                break;
            case ChoiceOp ch:
                EmitChoice(ch.Info);
                break;
            case DebugStepOp ds:
                if (_ctx.DebugHooks)
                {
                    Spill();
                    _il.Emit(OpCodes.Ldarg_0);
                    _il.Emit(OpCodes.Ldc_I4, ds.Id);
                    _il.Emit(OpCodes.Call, MDebugStep);
                }
                break;
            default:
                throw new InvalidOperationException($"Unknown op {op}");
        }
    }

    // ---------------- Choice points (RVM-style <CHOICE ... CHOICE>) ----------------

    /// <summary>
    /// <code>
    ///   alt = 0
    /// retry:
    ///   cp = Reversible.BeginChoice(vm)
    ///   try {
    ///     switch (alt) { alternative 0 | 1 | ... }
    ///     ...rest of the definition...          (closed by CloseChoices)
    ///     Commit(vm, cp)
    ///   } catch (Exception ex) {
    ///     if (!ChoiceFailed(vm, cp, ex, alt, count)) rethrow;
    ///     alt++; leave retry
    ///   }
    /// </code>
    /// </summary>
    private void EmitChoice(ChoiceInfo info)
    {
        Spill();
        int key = -(info.Id + 1);
        var alt = _il.DeclareLocal(typeof(int));
        var cp = _il.DeclareLocal(typeof(Reversible.Checkpoint));
        var retry = _il.DefineLabel();
        _il.Emit(OpCodes.Ldc_I4_0);
        _il.Emit(OpCodes.Stloc, alt);
        _il.MarkLabel(retry);
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Call, MBeginChoice);
        _il.Emit(OpCodes.Stloc, cp);
        _attemptState[key] = (cp, _il.DefineLabel());
        _choiceState[key] = (alt, retry, info.Alternatives.Count);
        _il.BeginExceptionBlock();
        _openAttempts.Push(key);
        _il.Emit(OpCodes.Ldloc, alt);
        _il.Emit(OpCodes.Switch, info.Alternatives.Select(l => _labels[l]).ToArray());
        // Falls through to the first alternative, which follows.
    }

    /// <summary>At the end of the definition: the choice points' protected regions end here, innermost first.</summary>
    private void CloseChoices()
    {
        while (_openAttempts.Count > 0 && _choiceState.ContainsKey(_openAttempts.Peek()))
        {
            int key = _openAttempts.Pop();
            var (cp, after) = _attemptState[key];
            var (alt, retry, count) = _choiceState[key];
            // Success: the definition finished; the choice can no longer be revisited.
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldloc, cp);
            _il.Emit(OpCodes.Call, MCommit);
            _il.Emit(OpCodes.Leave, after);
            _il.BeginCatchBlock(typeof(Exception));
            var ex = _il.DeclareLocal(typeof(Exception));
            var pass = _il.DefineLabel();
            _il.Emit(OpCodes.Stloc, ex);
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldloc, cp);
            _il.Emit(OpCodes.Ldloc, ex);
            _il.Emit(OpCodes.Ldloc, alt);
            _il.Emit(OpCodes.Ldc_I4, count);
            _il.Emit(OpCodes.Call, MChoiceFailed);
            _il.Emit(OpCodes.Brfalse, pass);
            _il.Emit(OpCodes.Ldloc, alt);
            _il.Emit(OpCodes.Ldc_I4_1);
            _il.Emit(OpCodes.Add);
            _il.Emit(OpCodes.Stloc, alt);
            _il.Emit(OpCodes.Leave, retry);
            _il.MarkLabel(pass);
            _il.Emit(OpCodes.Rethrow);
            _il.EndExceptionBlock();
            _il.MarkLabel(after);
        }
    }

    private void EmitWord(Word w)
    {
        switch (w.Kind)
        {
            case WordKind.Primitive when _optimize && w.Method != null && Inline.TryGetValue(w.Method, out var inline):
                inline(this);
                return;
            case WordKind.Constant:
                PushConst(w.Value);
                return;
            case WordKind.TwoConstant:
                PushConst(w.Value);
                PushConst(w.Value2);
                return;
            case WordKind.Create when w.Does == null:
                PushConst(w.Body);
                return;
            case WordKind.Value:
                _il.Emit(OpCodes.Ldarg_0);
                _il.Emit(OpCodes.Ldc_I8, w.Body);
                _il.Emit(OpCodes.Call, MFetchCell);
                PushResult();
                return;
            case WordKind.Primitive:
            case WordKind.Colon:
                Spill();
                var target = _ctx.DirectTarget(w);
                if (target != null) CallVm(target);
                else ExecuteXt(w.Xt);
                return;
            default:
                Spill();
                ExecuteXt(w.Xt);
                return;
        }
    }

    // ---------------- Low-level helpers ----------------

    private void CallVm(MethodInfo m)
    {
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Call, m);
    }

    private void ExecuteXt(long xt)
    {
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Ldc_I8, xt);
        _il.Emit(OpCodes.Call, MExecuteXt);
    }

    private void PushNow(long value)
    {
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Ldc_I8, value);
        _il.Emit(OpCodes.Call, MPush);
    }

    private void EmitUnsupported(string what)
    {
        _il.Emit(OpCodes.Ldstr, what);
        _il.Emit(OpCodes.Call, MUnsupported);
    }

    private void PushConst(long v)
    {
        if (_optimize) _vs.Add(new VItem(true, v, null));
        else PushNow(v);
    }

    /// <summary>Stores the long on the IL stack into a new local and pushes it on the virtual stack.</summary>
    private void PushResult()
    {
        var loc = _il.DeclareLocal(typeof(long));
        _il.Emit(OpCodes.Stloc, loc);
        if (_optimize) _vs.Add(new VItem(false, 0, loc));
        else
        {
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldloc, loc);
            _il.Emit(OpCodes.Call, MPush);
        }
    }

    private void Load(VItem v)
    {
        if (v.IsConst) _il.Emit(OpCodes.Ldc_I8, v.Const);
        else _il.Emit(OpCodes.Ldloc, v.Local!);
    }

    /// <summary>Writes every virtual item to the real data stack, bottom first.</summary>
    private void Spill()
    {
        foreach (var v in _vs)
        {
            _il.Emit(OpCodes.Ldarg_0);
            Load(v);
            _il.Emit(OpCodes.Call, MPush);
        }
        _vs.Clear();
    }

    /// <summary>Makes sure at least n items are on the virtual stack, popping the rest from the real stack.</summary>
    private void Ensure(int n)
    {
        while (_vs.Count < n)
        {
            var loc = _il.DeclareLocal(typeof(long));
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Call, MPop);
            _il.Emit(OpCodes.Stloc, loc);
            _vs.Insert(0, new VItem(false, 0, loc));
        }
    }

    private VItem PopV()
    {
        var v = _vs[^1];
        _vs.RemoveAt(_vs.Count - 1);
        return v;
    }

    private VItem PeekV(int depth) => _vs[_vs.Count - 1 - depth];

    // ---------------- Inlined primitives ----------------

    private void Binary(OpCode op, Func<long, long, long> fold)
    {
        Ensure(2);
        var b = PopV();
        var a = PopV();
        if (a.IsConst && b.IsConst)
        {
            _vs.Add(new VItem(true, fold(a.Const, b.Const), null));
            return;
        }
        Load(a);
        Load(b);
        _il.Emit(op);
        PushResult();
    }

    private void Unary(Action<ILGenerator> emit, Func<long, long> fold)
    {
        Ensure(1);
        var a = PopV();
        if (a.IsConst)
        {
            _vs.Add(new VItem(true, fold(a.Const), null));
            return;
        }
        Load(a);
        emit(_il);
        PushResult();
    }

    /// <summary>Comparison producing a Forth flag (-1 or 0).</summary>
    private void Compare(Action<ILGenerator> cmp, Func<long, long, bool> fold)
    {
        Ensure(2);
        var b = PopV();
        var a = PopV();
        if (a.IsConst && b.IsConst)
        {
            _vs.Add(new VItem(true, fold(a.Const, b.Const) ? -1 : 0, null));
            return;
        }
        Load(a);
        Load(b);
        cmp(_il);
        _il.Emit(OpCodes.Conv_I8);
        _il.Emit(OpCodes.Neg);
        PushResult();
    }

    private void CompareZero(Action<ILGenerator> cmp, Func<long, bool> fold)
    {
        Ensure(1);
        var a = PopV();
        if (a.IsConst)
        {
            _vs.Add(new VItem(true, fold(a.Const) ? -1 : 0, null));
            return;
        }
        Load(a);
        _il.Emit(OpCodes.Ldc_I8, 0L);
        cmp(_il);
        _il.Emit(OpCodes.Conv_I8);
        _il.Emit(OpCodes.Neg);
        PushResult();
    }

    private static void Not(ILGenerator il)
    {
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ceq);
    }

    private void Permute(int take, params int[] result)
    {
        // result lists indices into the taken items (0 = deepest) to push, bottom first.
        Ensure(take);
        var items = _vs.GetRange(_vs.Count - take, take);
        _vs.RemoveRange(_vs.Count - take, take);
        foreach (int i in result) _vs.Add(items[i]);
    }

    private static Dictionary<MethodInfo, Action<IlEmitter>> BuildInlineTable()
    {
        var t = new Dictionary<MethodInfo, Action<IlEmitter>>();
        void Add(Type type, string name, Action<IlEmitter> a) =>
            t[type.GetMethod(name, BindingFlags.Public | BindingFlags.Static) ?? throw new MissingMethodException(type.Name, name)] = a;

        var s = typeof(StackWords);
        Add(s, nameof(StackWords.Dup), e => e.Permute(1, 0, 0));
        Add(s, nameof(StackWords.Drop), e => e.Permute(1));
        Add(s, nameof(StackWords.Swap), e => e.Permute(2, 1, 0));
        Add(s, nameof(StackWords.Over), e => e.Permute(2, 0, 1, 0));
        Add(s, nameof(StackWords.Rot), e => e.Permute(3, 1, 2, 0));
        Add(s, nameof(StackWords.MinusRot), e => e.Permute(3, 2, 0, 1));
        Add(s, nameof(StackWords.Nip), e => e.Permute(2, 1));
        Add(s, nameof(StackWords.Tuck), e => e.Permute(2, 1, 0, 1));
        Add(s, nameof(StackWords.TwoDup), e => e.Permute(2, 0, 1, 0, 1));
        Add(s, nameof(StackWords.TwoDrop), e => e.Permute(2));
        Add(s, nameof(StackWords.TwoSwap), e => e.Permute(4, 2, 3, 0, 1));
        Add(s, nameof(StackWords.TwoOver), e => e.Permute(4, 0, 1, 2, 3, 0, 1));

        var a = typeof(ArithmeticWords);
        Add(a, nameof(ArithmeticWords.Plus), e => e.Binary(OpCodes.Add, (x, y) => unchecked(x + y)));
        Add(a, nameof(ArithmeticWords.Minus), e => e.Binary(OpCodes.Sub, (x, y) => unchecked(x - y)));
        Add(a, nameof(ArithmeticWords.Star), e => e.Binary(OpCodes.Mul, (x, y) => unchecked(x * y)));
        Add(a, nameof(ArithmeticWords.And), e => e.Binary(OpCodes.And, (x, y) => x & y));
        Add(a, nameof(ArithmeticWords.Or), e => e.Binary(OpCodes.Or, (x, y) => x | y));
        Add(a, nameof(ArithmeticWords.Xor), e => e.Binary(OpCodes.Xor, (x, y) => x ^ y));
        Add(a, nameof(ArithmeticWords.Negate), e => e.Unary(il => il.Emit(OpCodes.Neg), x => unchecked(-x)));
        Add(a, nameof(ArithmeticWords.Invert), e => e.Unary(il => il.Emit(OpCodes.Not), x => ~x));
        Add(a, nameof(ArithmeticWords.OnePlus), e => e.Unary(il => { il.Emit(OpCodes.Ldc_I8, 1L); il.Emit(OpCodes.Add); }, x => unchecked(x + 1)));
        Add(a, nameof(ArithmeticWords.OneMinus), e => e.Unary(il => { il.Emit(OpCodes.Ldc_I8, 1L); il.Emit(OpCodes.Sub); }, x => unchecked(x - 1)));
        Add(a, nameof(ArithmeticWords.TwoStar), e => e.Unary(il => { il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Shl); }, x => x << 1));
        Add(a, nameof(ArithmeticWords.TwoSlash), e => e.Unary(il => { il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Shr); }, x => x >> 1));
        Add(a, nameof(ArithmeticWords.Eq), e => e.Compare(il => il.Emit(OpCodes.Ceq), (x, y) => x == y));
        Add(a, nameof(ArithmeticWords.Ne), e => e.Compare(il => { il.Emit(OpCodes.Ceq); Not(il); }, (x, y) => x != y));
        Add(a, nameof(ArithmeticWords.Lt), e => e.Compare(il => il.Emit(OpCodes.Clt), (x, y) => x < y));
        Add(a, nameof(ArithmeticWords.Gt), e => e.Compare(il => il.Emit(OpCodes.Cgt), (x, y) => x > y));
        Add(a, nameof(ArithmeticWords.ULt), e => e.Compare(il => il.Emit(OpCodes.Clt_Un), (x, y) => (ulong)x < (ulong)y));
        Add(a, nameof(ArithmeticWords.UGt), e => e.Compare(il => il.Emit(OpCodes.Cgt_Un), (x, y) => (ulong)x > (ulong)y));
        Add(a, nameof(ArithmeticWords.ZeroEq), e => e.CompareZero(il => il.Emit(OpCodes.Ceq), x => x == 0));
        Add(a, nameof(ArithmeticWords.ZeroNe), e => e.CompareZero(il => { il.Emit(OpCodes.Ceq); Not(il); }, x => x != 0));
        Add(a, nameof(ArithmeticWords.ZeroLt), e => e.CompareZero(il => il.Emit(OpCodes.Clt), x => x < 0));
        Add(a, nameof(ArithmeticWords.ZeroGt), e => e.CompareZero(il => il.Emit(OpCodes.Cgt), x => x > 0));
        Add(a, nameof(ArithmeticWords.True), e => e._vs.Add(new VItem(true, -1, null)));
        Add(a, nameof(ArithmeticWords.False), e => e._vs.Add(new VItem(true, 0, null)));

        var m = typeof(MemoryWords);
        Add(m, nameof(MemoryWords.Cells), e => e.Unary(il => { il.Emit(OpCodes.Ldc_I4_3); il.Emit(OpCodes.Shl); }, x => x * ForthVM.CellSize));
        Add(m, nameof(MemoryWords.CellPlus), e => e.Unary(il => { il.Emit(OpCodes.Ldc_I8, (long)ForthVM.CellSize); il.Emit(OpCodes.Add); }, x => x + ForthVM.CellSize));
        Add(m, nameof(MemoryWords.CharPlus), e => e.Unary(il => { il.Emit(OpCodes.Ldc_I8, 1L); il.Emit(OpCodes.Add); }, x => x + 1));
        Add(m, nameof(MemoryWords.Chars), _ => { });
        Add(m, nameof(MemoryWords.Bl), e => e._vs.Add(new VItem(true, 32, null)));
        Add(m, nameof(MemoryWords.Fetch), e => e.MemFetch(MFetchCell, isByte: false));
        Add(m, nameof(MemoryWords.CFetch), e => e.MemFetch(MFetchByte, isByte: true));
        Add(m, nameof(MemoryWords.Store), e => e.MemStore(MStoreCell));
        Add(m, nameof(MemoryWords.CStore), e => e.MemStore(MStoreByte));
        Add(m, nameof(MemoryWords.PlusStore), e => e.MemStore(MAddCell));

        var c = typeof(ControlRuntime);
        Add(c, nameof(ControlRuntime.I), e => e.LoopIndex(MIndexI));
        Add(c, nameof(ControlRuntime.J), e => e.LoopIndex(MIndexJ));
        return t;
    }

    private void MemFetch(MethodInfo fetch, bool isByte)
    {
        Ensure(1);
        var addr = PopV();
        _il.Emit(OpCodes.Ldarg_0);
        Load(addr);
        _il.Emit(OpCodes.Call, fetch);
        if (isByte) _il.Emit(OpCodes.Conv_U8);
        PushResult();
    }

    /// <summary>( x addr -- ): calls store(vm, addr, x).</summary>
    private void MemStore(MethodInfo store)
    {
        Ensure(2);
        var addr = PopV();
        var x = PopV();
        _il.Emit(OpCodes.Ldarg_0);
        Load(addr);
        Load(x);
        _il.Emit(OpCodes.Call, store);
    }

    private void LoopIndex(MethodInfo get)
    {
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Call, get);
        PushResult();
    }
}

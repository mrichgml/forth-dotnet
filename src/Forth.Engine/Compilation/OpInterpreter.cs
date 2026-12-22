using System.Reflection;
using System.Runtime.CompilerServices;
using Forth.Runtime;

namespace Forth.Engine.Compilation;

/// <summary>
/// Runs a compiled definition's ops directly, without generating IL. This is the
/// engine's "interpreted" mode (<see cref="ForthEngine.Interpreted"/>): it exists so
/// you can see how much the IL compiler gains, and as a fallback where IL cannot be
/// generated. Each op becomes one instruction in an array; a loop dispatches on them.
/// </summary>
internal static class OpInterpreter
{
    private enum Code : byte
    {
        Lit,
        Call,       // a void M(ForthVM) primitive or helper, as a delegate
        CondJump,   // a bool M(ForthVM) helper; jump when the result equals Flag
        Xt,         // execute an execution token
        Value,      // push the cell at an address
        Jump,
        JumpIfZero,
        Exit,
        Recurse,
        FLit,
        Interop,
        SetDoes,
        DebugStep,
    }

    private readonly struct Instr(Code code, long arg = 0, int target = 0, bool flag = false, Delegate? fn = null, double f = 0)
    {
        public readonly Code Code = code;
        public readonly long Arg = arg;
        public readonly int Target = target;
        public readonly bool Flag = flag;
        public readonly Delegate? Fn = fn;
        public readonly double F = f;
    }

    /// <summary>True if every op in <paramref name="part"/> can be interpreted.</summary>
    public static bool CanInterpret(Part part) =>
        part.Ops.TrueForAll(o => o is not (AttemptOp or OrElseOp or AttemptEndOp or ChoiceOp or DirectInteropOp));

    /// <summary>Builds a delegate that interprets <paramref name="part"/>.</summary>
    public static Action<ForthVM> Create(Part part, bool debugHooks)
    {
        var code = new List<Instr>(part.Ops.Count);
        var labelAt = new int[part.LabelCount];
        var jumps = new List<(int Index, int Label)>();
        bool debug = debugHooks && part.Ops.Exists(o => o is DebugStepOp);

        void Jump(Code c, int label, bool flag = false, Delegate? fn = null)
        {
            jumps.Add((code.Count, label));
            code.Add(new Instr(c, flag: flag, fn: fn));
        }

        foreach (var op in part.Ops)
        {
            switch (op)
            {
                case LitOp lit: code.Add(new Instr(Code.Lit, lit.Value)); break;
                case WordOp w: AddWord(code, w.Word); break;
                case HelperOp h: code.Add(new Instr(Code.Call, fn: VmAction(h.Method))); break;
                case EngineHelperOp eh: code.Add(new Instr(Code.Call, fn: VmAction(eh.Method))); break;
                case CondHelperOp c: Jump(Code.CondJump, c.Label, c.JumpIfTrue, c.Method.CreateDelegate<Func<ForthVM, bool>>()); break;
                case BranchOp b: Jump(Code.Jump, b.Label); break;
                case BranchIfFalseOp bf: Jump(Code.JumpIfZero, bf.Label); break;
                case LabelOp l: labelAt[l.Label] = code.Count; break;
                case ExitOp: code.Add(new Instr(Code.Exit)); break;
                case RecurseOp: code.Add(new Instr(Code.Recurse)); break;
                case FLitOp fl: code.Add(new Instr(Code.FLit, f: fl.Value)); break;
                case InteropOp io: code.Add(new Instr(Code.Interop, io.SiteId)); break;
                case SetDoesOp d: code.Add(new Instr(Code.SetDoes, d.DoesId)); break;
                case DebugStepOp ds:
                    if (debugHooks) code.Add(new Instr(Code.DebugStep, ds.Id));
                    break;
                default:
                    throw new InvalidOperationException($"The interpreter cannot run {op}");
            }
        }
        code.Add(new Instr(Code.Exit));

        var program = code.ToArray();
        foreach (var (index, label) in jumps)
        {
            var i = program[index];
            program[index] = new Instr(i.Code, i.Arg, labelAt[label], i.Flag, i.Fn, i.F);
        }

        Action<ForthVM>? self = null;
        self = vm => Run(program, vm, self!, debug);
        return self;
    }

    private static void AddWord(List<Instr> code, Word w)
    {
        switch (w.Kind)
        {
            case WordKind.Constant:
                code.Add(new Instr(Code.Lit, w.Value));
                break;
            case WordKind.TwoConstant:
                code.Add(new Instr(Code.Lit, w.Value));
                code.Add(new Instr(Code.Lit, w.Value2));
                break;
            case WordKind.Create when w.Does == null:
                code.Add(new Instr(Code.Lit, w.Body));
                break;
            case WordKind.Value:
                code.Add(new Instr(Code.Value, w.Body));
                break;
            case WordKind.Primitive when w.Method is { IsStatic: true } m && IsVmAction(m):
                code.Add(new Instr(Code.Call, fn: VmAction(m)));
                break;
            default:
                // Colon definitions, deferred words, DOES> words and so on: go through the
                // execution token, so redefinitions behave exactly as in compiled code.
                code.Add(new Instr(Code.Xt, w.Xt));
                break;
        }
    }

    private static bool IsVmAction(MethodInfo m)
    {
        var ps = m.GetParameters();
        return m.ReturnType == typeof(void) && ps.Length == 1 && ps[0].ParameterType == typeof(ForthVM);
    }

    private static Action<ForthVM> VmAction(MethodInfo m) => m.CreateDelegate<Action<ForthVM>>();

    private static void Run(Instr[] program, ForthVM vm, Action<ForthVM> self, bool debug)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        if (debug) DebugSupport.Enter(vm);
        int pc = 0;
        while (true)
        {
            ref readonly Instr i = ref program[pc++];
            switch (i.Code)
            {
                case Code.Lit:
                    vm.Push(i.Arg);
                    break;
                case Code.Call:
                    Unsafe.As<Action<ForthVM>>(i.Fn!)(vm);
                    break;
                case Code.CondJump:
                    if (Unsafe.As<Func<ForthVM, bool>>(i.Fn!)(vm) == i.Flag) pc = i.Target;
                    break;
                case Code.Xt:
                    vm.ExecuteXt(i.Arg);
                    break;
                case Code.Value:
                    vm.Push(vm.FetchCell(i.Arg));
                    break;
                case Code.Jump:
                    pc = i.Target;
                    break;
                case Code.JumpIfZero:
                    if (vm.Pop() == 0) pc = i.Target;
                    break;
                case Code.Exit:
                    if (debug) DebugSupport.Leave(vm);
                    return;
                case Code.Recurse:
                    self(vm);
                    break;
                case Code.FLit:
                    vm.FPush(i.F);
                    break;
                case Code.Interop:
                    Forth.Runtime.Interop.RuntimeInterop.Invoke(vm, (int)i.Arg);
                    break;
                case Code.SetDoes:
                    EngineRuntime.SetDoes(vm, (int)i.Arg);
                    if (debug) DebugSupport.Leave(vm);
                    return;
                case Code.DebugStep:
                    DebugSupport.Step(vm, (int)i.Arg);
                    break;
            }
        }
    }
}

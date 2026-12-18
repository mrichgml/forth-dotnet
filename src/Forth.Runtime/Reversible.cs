using System.Runtime.ExceptionServices;

namespace Forth.Runtime;

/// <summary>
/// Reversible execution: <c>ATTEMPT fast-path ORELSE safe-path THEN</c>. If the fast
/// path throws, the VM is rolled back to its state at ATTEMPT and the safe path runs.
/// <list type="bullet">
/// <item>The data, return and float stacks are copied at ATTEMPT and copied back.</item>
/// <item>Every store to data space while an attempt runs records the old bytes on a
/// trail; rollback replays the trail backwards.</item>
/// <item>HERE, string space and (in the REPL) the dictionary are restored, so words
/// defined by the fast path disappear.</item>
/// <item>Console output is held back until the outermost attempt succeeds, and thrown
/// away if it fails. Input and .NET calls with side effects are not allowed inside an
/// attempt; <c>ON-UNDO</c> registers a word to run if the attempt is rolled back.</item>
/// </list>
/// </summary>
public static class Reversible
{
    private readonly record struct TrailEntry(int Addr, byte[] Old);

    /// <summary>Per-VM trail and ON-UNDO list.</summary>
    private sealed class State
    {
        public readonly List<TrailEntry> Trail = new();
        public readonly List<long> Undo = new();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ForthVM, State> States = new();

    /// <summary>What ATTEMPT saved.</summary>
    public sealed class Checkpoint
    {
        internal long[] DS = [];
        internal int Sp;
        internal long[] RS = [];
        internal int Rp;
        internal double[] FS = [];
        internal int Fp;
        internal int DebugDepth;
        internal long Here;
        internal long StringSpace;
        internal long Hld;
        internal int TrailMark;
        internal int UndoMark;
        internal object? HostState;
        internal TextWriter Out = TextWriter.Null;
        internal StringWriter Buffer = new();
    }

    /// <summary>Records the bytes at [addr, addr+len) before they are overwritten.</summary>
    internal static void Record(ForthVM vm, int addr, int len)
    {
        var old = new byte[len];
        vm.Mem.AsSpan(addr, len).CopyTo(old);
        States.GetOrCreateValue(vm).Trail.Add(new TrailEntry(addr, old));
    }

    /// <summary>ATTEMPT: takes a checkpoint and starts recording.</summary>
    public static Checkpoint Begin(ForthVM vm)
    {
        var st = States.GetOrCreateValue(vm);
        var cp = new Checkpoint
        {
            DS = vm.DS[..vm.Sp],
            Sp = vm.Sp,
            RS = vm.RS[..vm.Rp],
            Rp = vm.Rp,
            FS = vm.FS[..vm.Fp],
            Fp = vm.Fp,
            DebugDepth = vm.DebugDepth,
            Here = vm.Here,
            StringSpace = vm.StringSpace,
            Hld = vm.Hld,
            TrailMark = st.Trail.Count,
            UndoMark = st.Undo.Count,
            HostState = vm.Host?.Checkpoint(),
            Out = vm.Out,
        };
        vm.Out = cp.Buffer;
        vm.TrailDepth++;
        return cp;
    }

    /// <summary>The fast path finished: keep its effects and release its output.</summary>
    public static void Commit(ForthVM vm, Checkpoint cp)
    {
        vm.Out = cp.Out;
        vm.Out.Write(cp.Buffer.ToString());
        vm.TrailDepth--;
        if (vm.TrailDepth == 0)
        {
            // Nothing can roll back past here any more.
            var st = States.GetOrCreateValue(vm);
            st.Trail.Clear();
            st.Undo.Clear();
        }
    }

    /// <summary>
    /// The fast path threw: put everything back as it was at ATTEMPT, run the ON-UNDO
    /// words, and return so the safe path runs. BYE and forbidden effects are rethrown
    /// after the rollback.
    /// </summary>
    public static void Rollback(ForthVM vm, Checkpoint cp, Exception ex)
    {
        var st = States.GetOrCreateValue(vm);
        vm.TrailDepth--;
        vm.Out = cp.Out;

        for (int i = st.Trail.Count - 1; i >= cp.TrailMark; i--)
        {
            var e = st.Trail[i];
            e.Old.CopyTo(vm.Mem.AsSpan(e.Addr));
        }
        st.Trail.RemoveRange(cp.TrailMark, st.Trail.Count - cp.TrailMark);

        cp.DS.CopyTo(vm.DS, 0);
        vm.Sp = cp.Sp;
        cp.RS.CopyTo(vm.RS, 0);
        vm.Rp = cp.Rp;
        cp.FS.CopyTo(vm.FS, 0);
        vm.Fp = cp.Fp;
        vm.DebugDepth = cp.DebugDepth;
        vm.Here = cp.Here;
        vm.StringSpace = cp.StringSpace;
        vm.Hld = cp.Hld;
        if (cp.HostState != null) vm.Host?.Rollback(cp.HostState);
        vm.LastException = ex is ForthException { InnerException: { } inner } ? inner : ex is ForthException ? null : ex;

        var undo = st.Undo.GetRange(cp.UndoMark, st.Undo.Count - cp.UndoMark);
        st.Undo.RemoveRange(cp.UndoMark, undo.Count);
        for (int i = undo.Count - 1; i >= 0; i--) vm.ExecuteXt(undo[i]);

        if (ex is ForthByeException || ex is ForthStopException || ex is ForthException { Code: ForthError.EffectInAttempt })
            ExceptionDispatchInfo.Capture(ex).Throw();
    }

    /// <summary>ON-UNDO: run xt if the current attempt is rolled back. Outside an attempt it does nothing.</summary>
    [ForthWord("ON-UNDO", Effect = "( xt -- )", Doc = "Run xt if the enclosing ATTEMPT fails and is rolled back.")]
    public static void OnUndo(ForthVM vm)
    {
        long xt = vm.Pop();
        if (vm.TrailDepth > 0) States.GetOrCreateValue(vm).Undo.Add(xt);
    }

    [ForthWord("ATTEMPTING?", Effect = "( -- flag )", Doc = "True while an ATTEMPT is in progress.")]
    public static void Attempting(ForthVM vm) => vm.PushFlag(vm.TrailDepth > 0);

    /// <summary>Fails with -515 if an attempt is in progress: <paramref name="what"/> cannot be undone.</summary>
    public static void CheckEffect(ForthVM vm, string what)
    {
        if (vm.TrailDepth > 0)
            throw new ForthException(ForthError.EffectInAttempt, $"{what} cannot be undone; move it out of ATTEMPT or use ON-UNDO");
    }

    /// <summary>Types whose methods have no side effects outside the arguments and result.</summary>
    public static bool IsPure(Type? t)
    {
        if (t == null) return false;
        if (t.IsPrimitive || t.IsEnum) return true;
        return t == typeof(Math) || t == typeof(MathF) || t == typeof(string) || t == typeof(decimal)
            || t == typeof(Convert) || t == typeof(BitConverter) || t == typeof(TimeSpan) || t == typeof(Guid)
            || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(char)
            || t == typeof(Int128) || t == typeof(UInt128) || t == typeof(Half);
    }
}

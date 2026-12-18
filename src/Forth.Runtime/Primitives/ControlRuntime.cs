namespace Forth.Runtime.Primitives;

/// <summary>
/// Run-time support called by compiled control structures (loops, CASE) and
/// the words that execute other words.
/// </summary>
public static class ControlRuntime
{
    /// <summary>DO: moves limit and index to the return stack.</summary>
    public static void Do(ForthVM vm)
    {
        long index = vm.Pop(), limit = vm.Pop();
        vm.RPush(limit);
        vm.RPush(index);
    }

    /// <summary>?DO: returns true when the loop should be skipped (limit = index).</summary>
    public static bool QDo(ForthVM vm)
    {
        long index = vm.Pop(), limit = vm.Pop();
        if (index == limit) return true;
        vm.RPush(limit);
        vm.RPush(index);
        return false;
    }

    /// <summary>
    /// +LOOP: adds n to the index and returns true when the loop is finished,
    /// i.e. the index crossed the boundary between limit-1 and limit.
    /// </summary>
    public static bool LoopStep(ForthVM vm, long n)
    {
        int ip = vm.Rp - 1;
        if (ip < 1) throw new ForthException(ForthError.ReturnStackUnderflow);
        long index = vm.RS[ip], limit = vm.RS[ip - 1];
        long d = unchecked(index - limit);
        long d2 = unchecked(d + n);
        vm.RS[ip] = unchecked(index + n);
        return ((d ^ d2) & (d ^ n)) < 0;
    }

    /// <summary>+LOOP: pops the increment from the data stack.</summary>
    public static bool PlusLoopStep(ForthVM vm) => LoopStep(vm, vm.Pop());

    /// <summary>LOOP: increments by one.</summary>
    public static bool LoopStep1(ForthVM vm)
    {
        int ip = vm.Rp - 1;
        if (ip < 1) throw new ForthException(ForthError.ReturnStackUnderflow);
        long index = unchecked(vm.RS[ip] + 1);
        vm.RS[ip] = index;
        return index == vm.RS[ip - 1];
    }

    [ForthWord("UNLOOP", CompileOnly = true, Effect = "( -- ) ( R: limit index -- )")]
    public static void Unloop(ForthVM vm)
    {
        if (vm.Rp < 2) throw new ForthException(ForthError.ReturnStackUnderflow);
        vm.Rp -= 2;
    }

    [ForthWord("I", CompileOnly = true, Effect = "( -- n )", Doc = "Index of the innermost DO loop.")]
    public static void I(ForthVM vm) => vm.Push(vm.RPeek());

    [ForthWord("J", CompileOnly = true, Effect = "( -- n )", Doc = "Index of the next outer DO loop.")]
    public static void J(ForthVM vm) => vm.Push(vm.RPeek(2));

    /// <summary>OF: ( x1 x2 -- | x1 ). Returns true (and drops both) when they are equal.</summary>
    public static bool Of(ForthVM vm)
    {
        long x2 = vm.Pop();
        if (vm.Peek() == x2)
        {
            vm.Pop();
            return true;
        }
        return false;
    }

    [ForthWord("EXECUTE", Effect = "( i*x xt -- j*x )")]
    public static void Execute(ForthVM vm) => vm.ExecuteXt(vm.Pop());

    [ForthWord("CATCH", Effect = "( i*x xt -- j*x 0 | i*x n )")]
    public static void Catch(ForthVM vm)
    {
        long xt = vm.Pop();
        int sp = vm.Sp, rp = vm.Rp, fp = vm.Fp, debugDepth = vm.DebugDepth;
        int depth = vm.Host?.InputDepth ?? 0;
        try
        {
            vm.ExecuteXt(xt);
            vm.Push(0);
        }
        catch (Exception ex) when (ex is not ForthByeException and not ForthStopException)
        {
            vm.DebugDepth = debugDepth;
            vm.Sp = Math.Min(sp, vm.DS.Length);
            vm.Rp = rp;
            vm.Fp = Math.Min(fp, vm.FS.Length);
            if (ex is not ForthException || ex.InnerException != null) vm.LastException = ex is ForthException ? ex.InnerException : ex;
            vm.Host?.RestoreInputDepth(depth);
            vm.Push(ForthException.CodeOf(ex));
        }
    }

    [ForthWord("THROW", Effect = "( k*x n -- k*x | i*x n )")]
    public static void Throw(ForthVM vm)
    {
        long n = vm.Pop();
        if (n != 0) throw new ForthException(n);
    }

    [ForthWord("ABORT", Effect = "( i*x -- )")]
    public static void Abort(ForthVM vm) => throw new ForthException(ForthError.Abort);

    /// <summary>Run-time part of ABORT": ( flag c-addr u -- ).</summary>
    public static void AbortQuote(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        if (vm.Pop() != 0) throw new ForthException(ForthError.AbortQuote, vm.GetString(a, u));
    }

    /// <summary>Used by compiled VALUE and DEFER references.</summary>
    public static void ExecuteDeferred(ForthVM vm, long body) => vm.ExecuteXt(vm.FetchCell(body));

    public static void PushTwo(ForthVM vm, long a, long b)
    {
        vm.Push(a);
        vm.Push(b);
    }
}

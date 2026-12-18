namespace Forth.Runtime.Primitives;

/// <summary>Double-cell (128-bit) numbers. The high cell is on top of the stack.</summary>
public static class DoubleWords
{
    [ForthWord("D+", Effect = "( d1 d2 -- d3 )")]
    public static void DPlus(ForthVM vm) { Int128 b = vm.PopDouble(); vm.PushDouble(unchecked(vm.PopDouble() + b)); }

    [ForthWord("D-", Effect = "( d1 d2 -- d3 )")]
    public static void DMinus(ForthVM vm) { Int128 b = vm.PopDouble(); vm.PushDouble(unchecked(vm.PopDouble() - b)); }

    [ForthWord("DNEGATE", Effect = "( d -- -d )")]
    public static void DNegate(ForthVM vm) => vm.PushDouble(unchecked(-vm.PopDouble()));

    [ForthWord("DABS", Effect = "( d -- ud )")]
    public static void DAbs(ForthVM vm) { Int128 d = vm.PopDouble(); vm.PushDouble(d < 0 ? unchecked(-d) : d); }

    [ForthWord("D0=", Effect = "( d -- flag )")]
    public static void DZeroEq(ForthVM vm) => vm.PushFlag(vm.PopDouble() == 0);

    [ForthWord("D0<", Effect = "( d -- flag )")]
    public static void DZeroLt(ForthVM vm) => vm.PushFlag(vm.PopDouble() < 0);

    [ForthWord("D=", Effect = "( d1 d2 -- flag )")]
    public static void DEq(ForthVM vm) { Int128 b = vm.PopDouble(); vm.PushFlag(vm.PopDouble() == b); }

    [ForthWord("D<", Effect = "( d1 d2 -- flag )")]
    public static void DLt(ForthVM vm) { Int128 b = vm.PopDouble(); vm.PushFlag(vm.PopDouble() < b); }

    [ForthWord("DU<", Effect = "( ud1 ud2 -- flag )")]
    public static void DULt(ForthVM vm) { UInt128 b = vm.PopUDouble(); vm.PushFlag(vm.PopUDouble() < b); }

    [ForthWord("D2*", Effect = "( d -- d*2 )")]
    public static void DTwoStar(ForthVM vm) => vm.PushDouble(vm.PopDouble() << 1);

    [ForthWord("D2/", Effect = "( d -- d/2 )")]
    public static void DTwoSlash(ForthVM vm) => vm.PushDouble(vm.PopDouble() >> 1);

    [ForthWord("DMAX", Effect = "( d1 d2 -- d3 )")]
    public static void DMax(ForthVM vm) { Int128 b = vm.PopDouble(); vm.PushDouble(Int128.Max(vm.PopDouble(), b)); }

    [ForthWord("DMIN", Effect = "( d1 d2 -- d3 )")]
    public static void DMin(ForthVM vm) { Int128 b = vm.PopDouble(); vm.PushDouble(Int128.Min(vm.PopDouble(), b)); }

    [ForthWord("M+", Effect = "( d1 n -- d2 )")]
    public static void MPlus(ForthVM vm) { long n = vm.Pop(); vm.PushDouble(unchecked(vm.PopDouble() + n)); }

    [ForthWord("M*/", Effect = "( d1 n1 +n2 -- d2 )", Doc = "Multiply d1 by n1 with a triple-cell intermediate, then divide by n2 (symmetric).")]
    public static void MStarSlash(ForthVM vm)
    {
        long n2 = vm.Pop(), n1 = vm.Pop();
        Int128 d = vm.PopDouble();
        if (n2 == 0) throw new ForthException(ForthError.DivisionByZero);
        var p = (System.Numerics.BigInteger)d * n1;
        vm.PushDouble((Int128)(p / n2));
    }

    [ForthWord("D.", Effect = "( d -- )")]
    public static void DDot(ForthVM vm) => vm.Out.Write(vm.FormatNumber(vm.PopDouble()) + " ");

    [ForthWord("D.R", Effect = "( d n -- )")]
    public static void DDotR(ForthVM vm)
    {
        long w = vm.Pop();
        string s = vm.FormatNumber(vm.PopDouble());
        vm.Out.Write(s.PadLeft((int)Math.Max(0, w)));
    }

    [ForthWord("2@", Effect = "( a-addr -- x1 x2 )", Doc = "x2 is stored at a-addr, x1 in the next cell.")]
    public static void TwoFetch(ForthVM vm)
    {
        long a = vm.Pop();
        vm.Push(vm.FetchCell(a + ForthVM.CellSize));
        vm.Push(vm.FetchCell(a));
    }

    [ForthWord("2!", Effect = "( x1 x2 a-addr -- )")]
    public static void TwoStore(ForthVM vm)
    {
        long a = vm.Pop(), x2 = vm.Pop(), x1 = vm.Pop();
        vm.StoreCell(a, x2);
        vm.StoreCell(a + ForthVM.CellSize, x1);
    }
}

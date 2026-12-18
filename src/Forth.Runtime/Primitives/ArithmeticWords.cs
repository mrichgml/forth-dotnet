namespace Forth.Runtime.Primitives;

/// <summary>Single-cell arithmetic, logic and comparison. Division is symmetric (truncating).</summary>
public static class ArithmeticWords
{
    [ForthWord("+", Effect = "( n1 n2 -- n3 )")]
    public static void Plus(ForthVM vm) { long b = vm.Pop(); vm.Push(unchecked(vm.Pop() + b)); }

    [ForthWord("-", Effect = "( n1 n2 -- n3 )")]
    public static void Minus(ForthVM vm) { long b = vm.Pop(); vm.Push(unchecked(vm.Pop() - b)); }

    [ForthWord("*", Effect = "( n1 n2 -- n3 )")]
    public static void Star(ForthVM vm) { long b = vm.Pop(); vm.Push(unchecked(vm.Pop() * b)); }

    [ForthWord("/", Effect = "( n1 n2 -- n3 )")]
    public static void Slash(ForthVM vm)
    {
        long b = vm.Pop(), a = vm.Pop();
        if (b == 0) throw new ForthException(ForthError.DivisionByZero);
        vm.Push(b == -1 ? unchecked(-a) : a / b);
    }

    [ForthWord("MOD", Effect = "( n1 n2 -- n3 )")]
    public static void Mod(ForthVM vm)
    {
        long b = vm.Pop(), a = vm.Pop();
        if (b == 0) throw new ForthException(ForthError.DivisionByZero);
        vm.Push(b == -1 ? 0 : a % b);
    }

    [ForthWord("/MOD", Effect = "( n1 n2 -- rem quot )")]
    public static void SlashMod(ForthVM vm)
    {
        long b = vm.Pop(), a = vm.Pop();
        if (b == 0) throw new ForthException(ForthError.DivisionByZero);
        if (b == -1) { vm.Push(0); vm.Push(unchecked(-a)); return; }
        vm.Push(a % b);
        vm.Push(a / b);
    }

    [ForthWord("*/", Effect = "( n1 n2 n3 -- n4 )")]
    public static void StarSlash(ForthVM vm)
    {
        long c = vm.Pop(), b = vm.Pop(), a = vm.Pop();
        if (c == 0) throw new ForthException(ForthError.DivisionByZero);
        vm.Push((long)((Int128)a * b / c));
    }

    [ForthWord("*/MOD", Effect = "( n1 n2 n3 -- rem quot )")]
    public static void StarSlashMod(ForthVM vm)
    {
        long c = vm.Pop(), b = vm.Pop(), a = vm.Pop();
        if (c == 0) throw new ForthException(ForthError.DivisionByZero);
        Int128 p = (Int128)a * b;
        vm.Push((long)(p % c));
        vm.Push((long)(p / c));
    }

    [ForthWord("NEGATE", Effect = "( n -- -n )")]
    public static void Negate(ForthVM vm) => vm.Push(unchecked(-vm.Pop()));

    [ForthWord("ABS", Effect = "( n -- u )")]
    public static void Abs(ForthVM vm) { long a = vm.Pop(); vm.Push(a < 0 ? unchecked(-a) : a); }

    [ForthWord("MIN", Effect = "( n1 n2 -- n3 )")]
    public static void Min(ForthVM vm) { long b = vm.Pop(); vm.Push(Math.Min(vm.Pop(), b)); }

    [ForthWord("MAX", Effect = "( n1 n2 -- n3 )")]
    public static void Max(ForthVM vm) { long b = vm.Pop(); vm.Push(Math.Max(vm.Pop(), b)); }

    [ForthWord("1+", Effect = "( n -- n+1 )")]
    public static void OnePlus(ForthVM vm) => vm.Push(unchecked(vm.Pop() + 1));

    [ForthWord("1-", Effect = "( n -- n-1 )")]
    public static void OneMinus(ForthVM vm) => vm.Push(unchecked(vm.Pop() - 1));

    [ForthWord("2*", Effect = "( x -- x*2 )")]
    public static void TwoStar(ForthVM vm) => vm.Push(vm.Pop() << 1);

    [ForthWord("2/", Effect = "( x -- x/2 )", Doc = "Arithmetic shift right by one bit.")]
    public static void TwoSlash(ForthVM vm) => vm.Push(vm.Pop() >> 1);

    [ForthWord("AND", Effect = "( x1 x2 -- x3 )")]
    public static void And(ForthVM vm) { long b = vm.Pop(); vm.Push(vm.Pop() & b); }

    [ForthWord("OR", Effect = "( x1 x2 -- x3 )")]
    public static void Or(ForthVM vm) { long b = vm.Pop(); vm.Push(vm.Pop() | b); }

    [ForthWord("XOR", Effect = "( x1 x2 -- x3 )")]
    public static void Xor(ForthVM vm) { long b = vm.Pop(); vm.Push(vm.Pop() ^ b); }

    [ForthWord("INVERT", Effect = "( x -- ~x )")]
    public static void Invert(ForthVM vm) => vm.Push(~vm.Pop());

    [ForthWord("LSHIFT", Effect = "( x u -- x<<u )")]
    public static void LShift(ForthVM vm)
    {
        ulong u = (ulong)vm.Pop();
        long x = vm.Pop();
        vm.Push(u >= 64 ? 0 : x << (int)u);
    }

    [ForthWord("RSHIFT", Effect = "( x u -- x>>u )", Doc = "Logical shift right.")]
    public static void RShift(ForthVM vm)
    {
        ulong u = (ulong)vm.Pop();
        ulong x = (ulong)vm.Pop();
        vm.Push(u >= 64 ? 0 : (long)(x >> (int)u));
    }

    [ForthWord("=", Effect = "( x1 x2 -- flag )")]
    public static void Eq(ForthVM vm) { long b = vm.Pop(); vm.PushFlag(vm.Pop() == b); }

    [ForthWord("<>", Effect = "( x1 x2 -- flag )")]
    public static void Ne(ForthVM vm) { long b = vm.Pop(); vm.PushFlag(vm.Pop() != b); }

    [ForthWord("<", Effect = "( n1 n2 -- flag )")]
    public static void Lt(ForthVM vm) { long b = vm.Pop(); vm.PushFlag(vm.Pop() < b); }

    [ForthWord(">", Effect = "( n1 n2 -- flag )")]
    public static void Gt(ForthVM vm) { long b = vm.Pop(); vm.PushFlag(vm.Pop() > b); }

    [ForthWord("U<", Effect = "( u1 u2 -- flag )")]
    public static void ULt(ForthVM vm) { ulong b = (ulong)vm.Pop(); vm.PushFlag((ulong)vm.Pop() < b); }

    [ForthWord("U>", Effect = "( u1 u2 -- flag )")]
    public static void UGt(ForthVM vm) { ulong b = (ulong)vm.Pop(); vm.PushFlag((ulong)vm.Pop() > b); }

    [ForthWord("0=", Effect = "( x -- flag )")]
    public static void ZeroEq(ForthVM vm) => vm.PushFlag(vm.Pop() == 0);

    [ForthWord("0<>", Effect = "( x -- flag )")]
    public static void ZeroNe(ForthVM vm) => vm.PushFlag(vm.Pop() != 0);

    [ForthWord("0<", Effect = "( n -- flag )")]
    public static void ZeroLt(ForthVM vm) => vm.PushFlag(vm.Pop() < 0);

    [ForthWord("0>", Effect = "( n -- flag )")]
    public static void ZeroGt(ForthVM vm) => vm.PushFlag(vm.Pop() > 0);

    [ForthWord("WITHIN", Effect = "( n lo hi -- flag )", Doc = "True if lo <= n < hi, with wrap-around.")]
    public static void Within(ForthVM vm)
    {
        long hi = vm.Pop(), lo = vm.Pop(), n = vm.Pop();
        vm.PushFlag(unchecked((ulong)(n - lo) < (ulong)(hi - lo)));
    }

    [ForthWord("TRUE", Effect = "( -- -1 )")]
    public static void True(ForthVM vm) => vm.Push(-1);

    [ForthWord("FALSE", Effect = "( -- 0 )")]
    public static void False(ForthVM vm) => vm.Push(0);

    // ---------------- Mixed and double precision ----------------

    [ForthWord("S>D", Effect = "( n -- d )")]
    public static void SToD(ForthVM vm) => vm.PushDouble(vm.Pop());

    [ForthWord("D>S", Effect = "( d -- n )")]
    public static void DToS(ForthVM vm) => vm.Push((long)vm.PopDouble());

    [ForthWord("M*", Effect = "( n1 n2 -- d )")]
    public static void MStar(ForthVM vm) { long b = vm.Pop(); vm.PushDouble((Int128)vm.Pop() * b); }

    [ForthWord("UM*", Effect = "( u1 u2 -- ud )")]
    public static void UMStar(ForthVM vm) { ulong b = (ulong)vm.Pop(); vm.PushUDouble((UInt128)(ulong)vm.Pop() * b); }

    [ForthWord("UM/MOD", Effect = "( ud u -- urem uquot )")]
    public static void UMSlashMod(ForthVM vm)
    {
        ulong d = (ulong)vm.Pop();
        UInt128 n = vm.PopUDouble();
        if (d == 0) throw new ForthException(ForthError.DivisionByZero);
        UInt128 q = n / d;
        if (q > ulong.MaxValue) throw new ForthException(ForthError.ResultOutOfRange);
        vm.Push((long)(ulong)(n % d));
        vm.Push((long)(ulong)q);
    }

    [ForthWord("SM/REM", Effect = "( d n -- rem quot )", Doc = "Symmetric division.")]
    public static void SMSlashRem(ForthVM vm)
    {
        long d = vm.Pop();
        Int128 n = vm.PopDouble();
        if (d == 0) throw new ForthException(ForthError.DivisionByZero);
        Int128 q = n / d;
        if (q > long.MaxValue || q < long.MinValue) throw new ForthException(ForthError.ResultOutOfRange);
        vm.Push((long)(n % d));
        vm.Push((long)q);
    }

    [ForthWord("FM/MOD", Effect = "( d n -- rem quot )", Doc = "Floored division.")]
    public static void FMSlashMod(ForthVM vm)
    {
        long d = vm.Pop();
        Int128 n = vm.PopDouble();
        if (d == 0) throw new ForthException(ForthError.DivisionByZero);
        Int128 q = n / d;
        Int128 r = n % d;
        if (r != 0 && ((r < 0) != (d < 0)))
        {
            q -= 1;
            r += d;
        }
        if (q > long.MaxValue || q < long.MinValue) throw new ForthException(ForthError.ResultOutOfRange);
        vm.Push((long)r);
        vm.Push((long)q);
    }
}

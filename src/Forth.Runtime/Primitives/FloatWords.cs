using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Forth.Runtime.Primitives;

/// <summary>
/// The Floating-Point and Floating-Point Extensions word sets. Floats are IEEE
/// doubles on a separate stack; in memory they take 8 bytes (single floats 4).
/// </summary>
public static class FloatWords
{
    /// <summary>Significant digits shown by F., FE. and FS. (SET-PRECISION changes it).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ForthVM, StrongBox> Precision = new();

    private sealed class StrongBox
    {
        public long Value = 15;
    }

    private static long GetPrecision(ForthVM vm) => Precision.GetOrCreateValue(vm).Value;

    // ---------------- Stack ----------------

    [ForthWord("FDROP", Effect = "( F: r -- )")]
    public static void FDrop(ForthVM vm) => vm.FPop();

    [ForthWord("FDUP", Effect = "( F: r -- r r )")]
    public static void FDup(ForthVM vm) => vm.FPush(vm.FPeek());

    [ForthWord("FSWAP", Effect = "( F: r1 r2 -- r2 r1 )")]
    public static void FSwap(ForthVM vm)
    {
        double b = vm.FPop(), a = vm.FPop();
        vm.FPush(b);
        vm.FPush(a);
    }

    [ForthWord("FOVER", Effect = "( F: r1 r2 -- r1 r2 r1 )")]
    public static void FOver(ForthVM vm) => vm.FPush(vm.FPeek(1));

    [ForthWord("FROT", Effect = "( F: r1 r2 r3 -- r2 r3 r1 )")]
    public static void FRot(ForthVM vm)
    {
        double c = vm.FPop(), b = vm.FPop(), a = vm.FPop();
        vm.FPush(b);
        vm.FPush(c);
        vm.FPush(a);
    }

    [ForthWord("F-ROT", Effect = "( F: r1 r2 r3 -- r3 r1 r2 )")]
    public static void FMinusRot(ForthVM vm)
    {
        double c = vm.FPop(), b = vm.FPop(), a = vm.FPop();
        vm.FPush(c);
        vm.FPush(a);
        vm.FPush(b);
    }

    [ForthWord("FNIP", Effect = "( F: r1 r2 -- r2 )")]
    public static void FNip(ForthVM vm)
    {
        double b = vm.FPop();
        vm.FPop();
        vm.FPush(b);
    }

    [ForthWord("FDEPTH", Effect = "( -- +n )")]
    public static void FDepth(ForthVM vm) => vm.Push(vm.Fp);

    // ---------------- Arithmetic ----------------

    [ForthWord("F+", Effect = "( F: r1 r2 -- r3 )")]
    public static void FPlus(ForthVM vm) { double b = vm.FPop(); vm.FPush(vm.FPop() + b); }

    [ForthWord("F-", Effect = "( F: r1 r2 -- r3 )")]
    public static void FMinus(ForthVM vm) { double b = vm.FPop(); vm.FPush(vm.FPop() - b); }

    [ForthWord("F*", Effect = "( F: r1 r2 -- r3 )")]
    public static void FStar(ForthVM vm) { double b = vm.FPop(); vm.FPush(vm.FPop() * b); }

    [ForthWord("F/", Effect = "( F: r1 r2 -- r3 )")]
    public static void FSlash(ForthVM vm) { double b = vm.FPop(); vm.FPush(vm.FPop() / b); }

    [ForthWord("F**", Effect = "( F: r1 r2 -- r3 )", Doc = "r1 raised to the power r2.")]
    public static void FPow(ForthVM vm) { double b = vm.FPop(); vm.FPush(Math.Pow(vm.FPop(), b)); }

    [ForthWord("FNEGATE", Effect = "( F: r1 -- r2 )")]
    public static void FNegate(ForthVM vm) => vm.FPush(-vm.FPop());

    [ForthWord("FABS", Effect = "( F: r1 -- r2 )")]
    public static void FAbs(ForthVM vm) => vm.FPush(Math.Abs(vm.FPop()));

    [ForthWord("FMAX", Effect = "( F: r1 r2 -- r3 )")]
    public static void FMax(ForthVM vm) { double b = vm.FPop(); vm.FPush(Math.Max(vm.FPop(), b)); }

    [ForthWord("FMIN", Effect = "( F: r1 r2 -- r3 )")]
    public static void FMin(ForthVM vm) { double b = vm.FPop(); vm.FPush(Math.Min(vm.FPop(), b)); }

    [ForthWord("FLOOR", Effect = "( F: r1 -- r2 )")]
    public static void Floor(ForthVM vm) => vm.FPush(Math.Floor(vm.FPop()));

    [ForthWord("FROUND", Effect = "( F: r1 -- r2 )", Doc = "Round to the nearest integer, ties to even.")]
    public static void FRound(ForthVM vm) => vm.FPush(Math.Round(vm.FPop(), MidpointRounding.ToEven));

    [ForthWord("FTRUNC", Effect = "( F: r1 -- r2 )", Doc = "Round towards zero.")]
    public static void FTrunc(ForthVM vm) => vm.FPush(Math.Truncate(vm.FPop()));

    [ForthWord("FSQRT", Effect = "( F: r1 -- r2 )")]
    public static void FSqrt(ForthVM vm) => vm.FPush(Math.Sqrt(vm.FPop()));

    [ForthWord("FEXP", Effect = "( F: r1 -- r2 )")]
    public static void FExp(ForthVM vm) => vm.FPush(Math.Exp(vm.FPop()));

    [ForthWord("FEXPM1", Effect = "( F: r1 -- r2 )", Doc = "e raised to r1, minus one.")]
    public static void FExpM1(ForthVM vm)
    {
        double x = vm.FPop();
        vm.FPush(Math.Abs(x) < 1e-5 ? x + x * x / 2 + x * x * x / 6 : Math.Exp(x) - 1);
    }

    [ForthWord("FLN", Effect = "( F: r1 -- r2 )")]
    public static void FLn(ForthVM vm) => vm.FPush(Math.Log(vm.FPop()));

    [ForthWord("FLNP1", Effect = "( F: r1 -- r2 )", Doc = "Natural logarithm of r1 plus one.")]
    public static void FLnP1(ForthVM vm)
    {
        double x = vm.FPop();
        vm.FPush(Math.Abs(x) < 1e-5 ? x - x * x / 2 + x * x * x / 3 : Math.Log(1 + x));
    }

    [ForthWord("FLOG", Effect = "( F: r1 -- r2 )", Doc = "Base-10 logarithm.")]
    public static void FLog(ForthVM vm) => vm.FPush(Math.Log10(vm.FPop()));

    [ForthWord("FALOG", Effect = "( F: r1 -- r2 )", Doc = "Ten raised to r1.")]
    public static void FALog(ForthVM vm) => vm.FPush(Math.Pow(10, vm.FPop()));

    [ForthWord("FSIN", Effect = "( F: r1 -- r2 )")]
    public static void FSin(ForthVM vm) => vm.FPush(Math.Sin(vm.FPop()));

    [ForthWord("FCOS", Effect = "( F: r1 -- r2 )")]
    public static void FCos(ForthVM vm) => vm.FPush(Math.Cos(vm.FPop()));

    [ForthWord("FSINCOS", Effect = "( F: r1 -- r2 r3 )")]
    public static void FSinCos(ForthVM vm)
    {
        double x = vm.FPop();
        vm.FPush(Math.Sin(x));
        vm.FPush(Math.Cos(x));
    }

    [ForthWord("FTAN", Effect = "( F: r1 -- r2 )")]
    public static void FTan(ForthVM vm) => vm.FPush(Math.Tan(vm.FPop()));

    [ForthWord("FASIN", Effect = "( F: r1 -- r2 )")]
    public static void FASin(ForthVM vm) => vm.FPush(Math.Asin(vm.FPop()));

    [ForthWord("FACOS", Effect = "( F: r1 -- r2 )")]
    public static void FACos(ForthVM vm) => vm.FPush(Math.Acos(vm.FPop()));

    [ForthWord("FATAN", Effect = "( F: r1 -- r2 )")]
    public static void FATan(ForthVM vm) => vm.FPush(Math.Atan(vm.FPop()));

    [ForthWord("FATAN2", Effect = "( F: r1 r2 -- r3 )", Doc = "The angle whose tangent is r1/r2.")]
    public static void FATan2(ForthVM vm) { double x = vm.FPop(); vm.FPush(Math.Atan2(vm.FPop(), x)); }

    [ForthWord("FSINH", Effect = "( F: r1 -- r2 )")]
    public static void FSinh(ForthVM vm) => vm.FPush(Math.Sinh(vm.FPop()));

    [ForthWord("FCOSH", Effect = "( F: r1 -- r2 )")]
    public static void FCosh(ForthVM vm) => vm.FPush(Math.Cosh(vm.FPop()));

    [ForthWord("FTANH", Effect = "( F: r1 -- r2 )")]
    public static void FTanh(ForthVM vm) => vm.FPush(Math.Tanh(vm.FPop()));

    [ForthWord("FASINH", Effect = "( F: r1 -- r2 )")]
    public static void FASinh(ForthVM vm) => vm.FPush(Math.Asinh(vm.FPop()));

    [ForthWord("FACOSH", Effect = "( F: r1 -- r2 )")]
    public static void FACosh(ForthVM vm) => vm.FPush(Math.Acosh(vm.FPop()));

    [ForthWord("FATANH", Effect = "( F: r1 -- r2 )")]
    public static void FATanh(ForthVM vm) => vm.FPush(Math.Atanh(vm.FPop()));

    // ---------------- Comparison ----------------

    [ForthWord("F0<", Effect = "( F: r -- ) ( -- flag )")]
    public static void FZeroLess(ForthVM vm) => vm.PushFlag(vm.FPop() < 0);

    [ForthWord("F0=", Effect = "( F: r -- ) ( -- flag )")]
    public static void FZeroEquals(ForthVM vm) => vm.PushFlag(vm.FPop() == 0);

    [ForthWord("F<", Effect = "( F: r1 r2 -- ) ( -- flag )")]
    public static void FLess(ForthVM vm) { double b = vm.FPop(); vm.PushFlag(vm.FPop() < b); }

    [ForthWord("F=", Effect = "( F: r1 r2 -- ) ( -- flag )")]
    public static void FEquals(ForthVM vm) { double b = vm.FPop(); vm.PushFlag(vm.FPop() == b); }

    [ForthWord("F>", Effect = "( F: r1 r2 -- ) ( -- flag )")]
    public static void FGreater(ForthVM vm) { double b = vm.FPop(); vm.PushFlag(vm.FPop() > b); }

    [ForthWord("F~", Effect = "( F: r1 r2 r3 -- ) ( -- flag )", Doc = "Approximate equality: absolute if r3 > 0, exact if r3 = 0, relative if r3 < 0.")]
    public static void FProximate(ForthVM vm)
    {
        double r3 = vm.FPop(), r2 = vm.FPop(), r1 = vm.FPop();
        bool f;
        if (r3 > 0) f = Math.Abs(r1 - r2) < r3;
        else if (r3 == 0 && !double.IsNegative(r3)) f = BitConverter.DoubleToInt64Bits(r1) == BitConverter.DoubleToInt64Bits(r2);
        else if (r3 == 0) f = BitConverter.DoubleToInt64Bits(r1) == BitConverter.DoubleToInt64Bits(r2);
        else f = Math.Abs(r1 - r2) < Math.Abs(r3) * (Math.Abs(r1) + Math.Abs(r2));
        vm.PushFlag(f);
    }

    // ---------------- Conversion ----------------

    [ForthWord("D>F", Effect = "( d -- ) ( F: -- r )")]
    public static void DToF(ForthVM vm) => vm.FPush((double)vm.PopDouble());

    [ForthWord("F>D", Effect = "( F: r -- ) ( -- d )", Doc = "Truncate towards zero.")]
    public static void FToD(ForthVM vm)
    {
        double r = vm.FPop();
        if (double.IsNaN(r) || Math.Abs(r) >= 1.7e38) throw new ForthException(ForthError.ResultOutOfRange);
        vm.PushDouble((Int128)Math.Truncate(r));
    }

    [ForthWord("S>F", Effect = "( n -- ) ( F: -- r )")]
    public static void SToF(ForthVM vm) => vm.FPush(vm.Pop());

    [ForthWord("F>S", Effect = "( F: r -- ) ( -- n )", Doc = "Truncate towards zero.")]
    public static void FToS(ForthVM vm)
    {
        double r = Math.Truncate(vm.FPop());
        if (double.IsNaN(r) || r < long.MinValue || r >= 9.2233720368547758e18) throw new ForthException(ForthError.ResultOutOfRange);
        vm.Push((long)r);
    }

    [ForthWord(">FLOAT", Effect = "( c-addr u -- true | false ) ( F: -- r | )")]
    public static void ToFloat(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        if (FloatParser.TryParseToFloat(vm.GetString(a, u), out double r))
        {
            vm.FPush(r);
            vm.PushFlag(true);
        }
        else
        {
            vm.PushFlag(false);
        }
    }

    // ---------------- Memory ----------------

    [ForthWord("F@", Effect = "( f-addr -- ) ( F: -- r )")]
    public static void FFetch(ForthVM vm) => vm.FPush(BitConverter.Int64BitsToDouble(vm.FetchCell(vm.Pop())));

    [ForthWord("F!", Effect = "( f-addr -- ) ( F: r -- )")]
    public static void FStore(ForthVM vm) => vm.StoreCell(vm.Pop(), BitConverter.DoubleToInt64Bits(vm.FPop()));

    [ForthWord("DF@", Effect = "( df-addr -- ) ( F: -- r )")]
    public static void DFFetch(ForthVM vm) => FFetch(vm);

    [ForthWord("DF!", Effect = "( df-addr -- ) ( F: r -- )")]
    public static void DFStore(ForthVM vm) => FStore(vm);

    [ForthWord("SF@", Effect = "( sf-addr -- ) ( F: -- r )")]
    public static void SFFetch(ForthVM vm)
    {
        long a = vm.Pop();
        vm.FPush(BinaryPrimitives.ReadSingleLittleEndian(vm.Bytes(a, 4)));
    }

    [ForthWord("SF!", Effect = "( sf-addr -- ) ( F: r -- )")]
    public static void SFStore(ForthVM vm)
    {
        long a = vm.Pop();
        BinaryPrimitives.WriteSingleLittleEndian(vm.Bytes(a, 4), (float)vm.FPop());
    }

    [ForthWord("FLOAT+", Effect = "( f-addr1 -- f-addr2 )")]
    public static void FloatPlus(ForthVM vm) => vm.Push(vm.Pop() + 8);

    [ForthWord("FLOATS", Effect = "( n1 -- n2 )")]
    public static void Floats(ForthVM vm) => vm.Push(vm.Pop() * 8);

    [ForthWord("DFLOAT+", Effect = "( df-addr1 -- df-addr2 )")]
    public static void DFloatPlus(ForthVM vm) => vm.Push(vm.Pop() + 8);

    [ForthWord("DFLOATS", Effect = "( n1 -- n2 )")]
    public static void DFloats(ForthVM vm) => vm.Push(vm.Pop() * 8);

    [ForthWord("SFLOAT+", Effect = "( sf-addr1 -- sf-addr2 )")]
    public static void SFloatPlus(ForthVM vm) => vm.Push(vm.Pop() + 4);

    [ForthWord("SFLOATS", Effect = "( n1 -- n2 )")]
    public static void SFloats(ForthVM vm) => vm.Push(vm.Pop() * 4);

    [ForthWord("FALIGNED", Effect = "( addr -- f-addr )")]
    public static void FAligned(ForthVM vm) => vm.Push(ForthVM.Aligned(vm.Pop()));

    [ForthWord("DFALIGNED", Effect = "( addr -- df-addr )")]
    public static void DFAligned(ForthVM vm) => vm.Push(ForthVM.Aligned(vm.Pop()));

    [ForthWord("SFALIGNED", Effect = "( addr -- sf-addr )")]
    public static void SFAligned(ForthVM vm) => vm.Push((vm.Pop() + 3) & ~3L);

    [ForthWord("FALIGN", Effect = "( -- )")]
    public static void FAlign(ForthVM vm) => vm.Align();

    [ForthWord("DFALIGN", Effect = "( -- )")]
    public static void DFAlign(ForthVM vm) => vm.Align();

    [ForthWord("SFALIGN", Effect = "( -- )")]
    public static void SFAlign(ForthVM vm) => vm.Allot(((vm.Here + 3) & ~3L) - vm.Here);

    /// <summary>Run-time part of FCONSTANT and FVALUE: push the float stored at <paramref name="body"/>.</summary>
    public static void FetchFloatAt(ForthVM vm, long body) => vm.FPush(BitConverter.Int64BitsToDouble(vm.FetchCell(body)));

    // ---------------- Output ----------------

    [ForthWord("PRECISION", Effect = "( -- u )")]
    public static void PrecisionWord(ForthVM vm) => vm.Push(GetPrecision(vm));

    [ForthWord("SET-PRECISION", Effect = "( u -- )")]
    public static void SetPrecision(ForthVM vm)
    {
        long u = vm.Pop();
        Precision.GetOrCreateValue(vm).Value = Math.Clamp(u, 1, 17);
    }

    [ForthWord("REPRESENT", Effect = "( c-addr u -- n flag1 flag2 ) ( F: r -- )",
        Doc = "Write the u most significant digits of r at c-addr; n is the decimal exponent, flag1 is true if r is negative, flag2 if the result is valid.")]
    public static void Represent(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        double r = vm.FPop();
        var (digits, exp, valid) = Digits(r, (int)Math.Max(u, 0));
        var dest = vm.Bytes(a, u);
        for (int i = 0; i < u; i++) dest[i] = i < digits.Length ? (byte)digits[i] : (byte)' ';
        vm.Push(exp);
        vm.PushFlag(double.IsNegative(r) && !double.IsNaN(r));
        vm.PushFlag(valid);
    }

    /// <summary>The first <paramref name="n"/> significant digits of |r| and the exponent, so r = 0.digits * 10^exp.</summary>
    private static (string Digits, int Exp, bool Valid) Digits(double r, int n)
    {
        if (double.IsNaN(r)) return ("NAN".PadRight(n)[..n], 0, false);
        if (double.IsInfinity(r)) return ("INF".PadRight(n)[..n], 0, false);
        r = Math.Abs(r);
        if (n == 0) return ("", r == 0 ? 0 : (int)Math.Floor(Math.Log10(r)) + 1, true);
        if (r == 0) return (new string('0', n), 1, true);
        string e = r.ToString("E" + (n - 1), CultureInfo.InvariantCulture);   // d.dddE+xxx
        int ePos = e.IndexOf('E');
        string d = e[..ePos].Replace(".", "");
        int exp = int.Parse(e[(ePos + 1)..], CultureInfo.InvariantCulture) + 1;
        return (d, exp, true);
    }

    [ForthWord("F.", Effect = "( F: r -- )", Doc = "Display r in fixed-point notation, then a space.")]
    public static void FDot(ForthVM vm) => vm.Out.Write(FormatFixed(vm.FPop(), (int)GetPrecision(vm)) + " ");

    [ForthWord("FS.", Effect = "( F: r -- )", Doc = "Display r in scientific notation, then a space.")]
    public static void FSDot(ForthVM vm) => vm.Out.Write(FormatScientific(vm.FPop(), (int)GetPrecision(vm), engineering: false) + " ");

    [ForthWord("FE.", Effect = "( F: r -- )", Doc = "Display r in engineering notation, then a space.")]
    public static void FEDot(ForthVM vm) => vm.Out.Write(FormatScientific(vm.FPop(), (int)GetPrecision(vm), engineering: true) + " ");

    public static string FormatFixed(double r, int precision)
    {
        if (double.IsNaN(r)) return "NaN";
        if (double.IsInfinity(r)) return r > 0 ? "Inf" : "-Inf";
        var (digits, exp, _) = Digits(r, precision);
        digits = digits.TrimEnd('0');
        var sb = new StringBuilder();
        if (double.IsNegative(r)) sb.Append('-');
        if (digits.Length == 0)
        {
            sb.Append("0.");
            return sb.ToString();
        }
        if (exp <= 0)
        {
            sb.Append("0.").Append('0', -exp).Append(digits);
        }
        else if (exp >= digits.Length)
        {
            sb.Append(digits).Append('0', exp - digits.Length).Append('.');
        }
        else
        {
            sb.Append(digits, 0, exp).Append('.').Append(digits, exp, digits.Length - exp);
        }
        return sb.ToString();
    }

    public static string FormatScientific(double r, int precision, bool engineering)
    {
        if (double.IsNaN(r)) return "NaN";
        if (double.IsInfinity(r)) return r > 0 ? "Inf" : "-Inf";
        var (digits, exp, _) = Digits(r, precision);
        int e = exp - 1;
        int lead = 1;
        if (engineering && r != 0)
        {
            int shift = ((e % 3) + 3) % 3;
            e -= shift;
            lead += shift;
        }
        if (digits.Length < lead) digits = digits.PadRight(lead, '0');
        var sb = new StringBuilder();
        if (double.IsNegative(r)) sb.Append('-');
        sb.Append(digits, 0, lead).Append('.').Append(digits.AsSpan(lead).TrimEnd('0')).Append('E').Append(e.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }
}

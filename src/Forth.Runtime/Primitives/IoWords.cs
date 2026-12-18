using System.Text;

namespace Forth.Runtime.Primitives;

/// <summary>Console input and output, number display and pictured numeric output.</summary>
public static class IoWords
{
    [ForthWord("EMIT", Effect = "( char -- )")]
    public static void EmitW(ForthVM vm) => vm.Emit(vm.Pop());

    [ForthWord("TYPE", Effect = "( c-addr u -- )")]
    public static void TypeW(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        vm.Type(a, u);
    }

    [ForthWord("CR", Effect = "( -- )")]
    public static void Cr(ForthVM vm)
    {
        vm.Out.WriteLine();
        vm.Out.Flush();
    }

    [ForthWord("SPACE", Effect = "( -- )")]
    public static void Space(ForthVM vm) => vm.Out.Write(' ');

    [ForthWord("SPACES", Effect = "( n -- )")]
    public static void Spaces(ForthVM vm)
    {
        long n = vm.Pop();
        if (n > 0) vm.Out.Write(new string(' ', (int)n));
    }

    [ForthWord(".", Effect = "( n -- )")]
    public static void Dot(ForthVM vm) => vm.Out.Write(vm.FormatNumber(vm.Pop()) + " ");

    [ForthWord("U.", Effect = "( u -- )")]
    public static void UDot(ForthVM vm) => vm.Out.Write(vm.FormatUnsigned((ulong)vm.Pop()) + " ");

    [ForthWord(".R", Effect = "( n width -- )")]
    public static void DotR(ForthVM vm)
    {
        long w = vm.Pop();
        vm.Out.Write(vm.FormatNumber(vm.Pop()).PadLeft((int)Math.Max(0, w)));
    }

    [ForthWord("U.R", Effect = "( u width -- )")]
    public static void UDotR(ForthVM vm)
    {
        long w = vm.Pop();
        vm.Out.Write(vm.FormatUnsigned((ulong)vm.Pop()).PadLeft((int)Math.Max(0, w)));
    }

    [ForthWord(".S", Effect = "( -- )", Doc = "Show the data stack without changing it.")]
    public static void DotS(ForthVM vm)
    {
        var sb = new StringBuilder();
        sb.Append('<').Append(vm.Sp).Append("> ");
        for (int i = 0; i < vm.Sp; i++) sb.Append(vm.FormatNumber(vm.DS[i])).Append(' ');
        vm.Out.Write(sb.ToString());
    }

    [ForthWord("?", Effect = "( a-addr -- )")]
    public static void Question(ForthVM vm) => vm.Out.Write(vm.FormatNumber(vm.FetchCell(vm.Pop())) + " ");

    [ForthWord("DUMP", Effect = "( addr u -- )")]
    public static void Dump(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        var bytes = vm.Bytes(a, u);
        for (int row = 0; row < bytes.Length; row += 16)
        {
            var sb = new StringBuilder();
            sb.Append((a + row).ToString("X8")).Append(": ");
            int n = Math.Min(16, bytes.Length - row);
            for (int i = 0; i < 16; i++) sb.Append(i < n ? bytes[row + i].ToString("X2") + " " : "   ");
            sb.Append(' ');
            for (int i = 0; i < n; i++)
            {
                byte b = bytes[row + i];
                sb.Append(b is >= 32 and < 127 ? (char)b : '.');
            }
            vm.Out.WriteLine(sb.ToString());
        }
    }

    [ForthWord("KEY", Effect = "( -- char )")]
    public static void Key(ForthVM vm)
    {
        Reversible.CheckEffect(vm, "KEY");
        vm.Out.Flush();
        int c = vm.In.Read();
        vm.Push(c < 0 ? 4 : c);
    }

    [ForthWord("ACCEPT", Effect = "( c-addr +n1 -- +n2 )", Doc = "Read a line of up to n1 characters.")]
    public static void Accept(ForthVM vm)
    {
        Reversible.CheckEffect(vm, "ACCEPT");
        long max = vm.Pop(), a = vm.Pop();
        vm.Out.Flush();
        string line = vm.In.ReadLine() ?? "";
        byte[] bytes = Encoding.UTF8.GetBytes(line);
        int n = (int)Math.Min(max, bytes.Length);
        bytes.AsSpan(0, n).CopyTo(vm.Bytes(a, n));
        vm.Push(n);
    }

    [ForthWord("MS", Effect = "( u -- )")]
    public static void Ms(ForthVM vm) => Thread.Sleep((int)Math.Max(0, vm.Pop()));

    [ForthWord("TIME&DATE", Effect = "( -- sec min hour day month year )")]
    public static void TimeAndDate(ForthVM vm)
    {
        var t = DateTime.Now;
        vm.Push(t.Second);
        vm.Push(t.Minute);
        vm.Push(t.Hour);
        vm.Push(t.Day);
        vm.Push(t.Month);
        vm.Push(t.Year);
    }

    [ForthWord("UTIME", Effect = "( -- ud )", Doc = "Microseconds since 1 January 1970 (UTC), as a double.")]
    public static void UTime(ForthVM vm) =>
        vm.PushDouble((DateTime.UtcNow - DateTime.UnixEpoch).Ticks / 10);

    [ForthWord("BYE", Effect = "( -- )")]
    public static void Bye(ForthVM vm) => throw new ForthByeException();

    // ---------------- Pictured numeric output ----------------

    [ForthWord("<#", Effect = "( -- )")]
    public static void LessNumber(ForthVM vm) => vm.Hld = ForthVM.PicEnd;

    [ForthWord("HOLD", Effect = "( char -- )")]
    public static void Hold(ForthVM vm) => HoldChar(vm, vm.Pop());

    private static void HoldChar(ForthVM vm, long c)
    {
        if (vm.Hld <= ForthVM.PicStart) throw new ForthException(ForthError.PicturedOutputOverflow);
        vm.Mem[--vm.Hld] = (byte)c;
    }

    [ForthWord("HOLDS", Effect = "( c-addr u -- )")]
    public static void Holds(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        for (long i = u - 1; i >= 0; i--) HoldChar(vm, vm.FetchByte(a + i));
    }

    [ForthWord("SIGN", Effect = "( n -- )")]
    public static void Sign(ForthVM vm)
    {
        if (vm.Pop() < 0) HoldChar(vm, '-');
    }

    [ForthWord("#", Effect = "( ud1 -- ud2 )")]
    public static void NumberSign(ForthVM vm)
    {
        UInt128 ud = vm.PopUDouble();
        uint b = (uint)vm.Base;
        int d = (int)(ud % b);
        HoldChar(vm, d < 10 ? '0' + d : 'A' + d - 10);
        vm.PushUDouble(ud / b);
    }

    [ForthWord("#S", Effect = "( ud1 -- 0 0 )")]
    public static void NumberSignS(ForthVM vm)
    {
        do NumberSign(vm);
        while (vm.Peek() != 0 || vm.Peek(1) != 0);
    }

    [ForthWord("#>", Effect = "( xd -- c-addr u )")]
    public static void NumberGreater(ForthVM vm)
    {
        vm.PopDouble();
        vm.Push(vm.Hld);
        vm.Push(ForthVM.PicEnd - vm.Hld);
    }
}

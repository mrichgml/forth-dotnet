using Forth.Runtime;
using static Forth.Engine.EngineRuntime;

namespace Forth.Engine.Words;

/// <summary>String extension words: SLITERAL, REPLACES, SUBSTITUTE and UNESCAPE.</summary>
internal static class StringExtWords
{
    /// <summary>THROW-style code returned by SUBSTITUTE when the result does not fit.</summary>
    private const long SubstituteOverflow = -78;

    [ForthWord("SLITERAL", Immediate = true, CompileOnly = true, Effect = "( c-addr u -- )", Doc = "Compile a string so that it is pushed at run time.")]
    public static void SLiteral(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        var c = E(vm).RequireCompiler();
        c.EmitLiteral(vm.AllocString(vm.Bytes(a, u)));
        c.EmitLiteral(u);
    }

    [ForthWord("REPLACES", Effect = "( c-addr1 u1 c-addr2 u2 -- )", Doc = "Make %name% (c-addr2 u2) expand to the text c-addr1 u1 in SUBSTITUTE.")]
    public static void Replaces(ForthVM vm)
    {
        long u2 = vm.Pop(), a2 = vm.Pop(), u1 = vm.Pop(), a1 = vm.Pop();
        E(vm).Substitutions[vm.GetString(a2, u2)] = vm.Bytes(a1, u1).ToArray();
    }

    [ForthWord("SUBSTITUTE", Effect = "( c-addr1 u1 c-addr2 u2 -- c-addr2 u3 n )", Doc = "Copy a string, expanding %name% substitutions; n is the count, or negative on overflow.")]
    public static void Substitute(ForthVM vm)
    {
        long u2 = vm.Pop(), a2 = vm.Pop(), u1 = vm.Pop(), a1 = vm.Pop();
        var subs = E(vm).Substitutions;
        byte[] src = vm.Bytes(a1, u1).ToArray();
        var output = new List<byte>();
        long count = 0;
        int i = 0;
        while (i < src.Length)
        {
            byte c = src[i];
            if (c != '%')
            {
                output.Add(c);
                i++;
                continue;
            }
            if (i + 1 < src.Length && src[i + 1] == '%')
            {
                output.Add((byte)'%');
                i += 2;
                continue;
            }
            int j = Array.IndexOf(src, (byte)'%', i + 1);
            if (j < 0)
            {
                for (; i < src.Length; i++) output.Add(src[i]);
                break;
            }
            string name = System.Text.Encoding.UTF8.GetString(src, i + 1, j - i - 1);
            if (subs.TryGetValue(name, out var text))
            {
                output.AddRange(text);
                count++;
                i = j + 1;
            }
            else
            {
                for (; i < j; i++) output.Add(src[i]);
            }
        }

        vm.Push(a2);
        if (output.Count > u2)
        {
            vm.Push(0);
            vm.Push(SubstituteOverflow);
            return;
        }
        output.ToArray().CopyTo(vm.Bytes(a2, output.Count));
        vm.Push(output.Count);
        vm.Push(count);
    }

    [ForthWord("UNESCAPE", Effect = "( c-addr1 u1 c-addr2 -- c-addr2 u2 )", Doc = "Copy a string, doubling each % so SUBSTITUTE leaves it unchanged.")]
    public static void Unescape(ForthVM vm)
    {
        long a2 = vm.Pop(), u1 = vm.Pop(), a1 = vm.Pop();
        var output = new List<byte>();
        foreach (byte b in vm.Bytes(a1, u1))
        {
            output.Add(b);
            if (b == '%') output.Add(b);
        }
        output.ToArray().CopyTo(vm.Bytes(a2, output.Count));
        vm.Push(a2);
        vm.Push(output.Count);
    }
}

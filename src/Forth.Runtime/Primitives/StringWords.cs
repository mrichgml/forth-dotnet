namespace Forth.Runtime.Primitives;

/// <summary>The String word set.</summary>
public static class StringWords
{
    [ForthWord("COMPARE", Effect = "( c-addr1 u1 c-addr2 u2 -- n )")]
    public static void Compare(ForthVM vm)
    {
        long u2 = vm.Pop(), a2 = vm.Pop(), u1 = vm.Pop(), a1 = vm.Pop();
        int c = vm.Bytes(a1, Math.Max(0, u1)).SequenceCompareTo(vm.Bytes(a2, Math.Max(0, u2)));
        vm.Push(Math.Sign(c));
    }

    [ForthWord("SEARCH", Effect = "( c-addr1 u1 c-addr2 u2 -- c-addr3 u3 flag )")]
    public static void Search(ForthVM vm)
    {
        long u2 = vm.Pop(), a2 = vm.Pop(), u1 = vm.Pop(), a1 = vm.Pop();
        int i = u2 == 0 ? 0 : vm.Bytes(a1, u1).IndexOf(vm.Bytes(a2, u2));
        if (i < 0)
        {
            vm.Push(a1);
            vm.Push(u1);
            vm.Push(0);
        }
        else
        {
            vm.Push(a1 + i);
            vm.Push(u1 - i);
            vm.Push(-1);
        }
    }

    [ForthWord("/STRING", Effect = "( c-addr1 u1 n -- c-addr2 u2 )")]
    public static void SlashString(ForthVM vm)
    {
        long n = vm.Pop(), u = vm.Pop(), a = vm.Pop();
        vm.Push(a + n);
        vm.Push(u - n);
    }

    [ForthWord("-TRAILING", Effect = "( c-addr u1 -- c-addr u2 )")]
    public static void MinusTrailing(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Peek();
        while (u > 0 && vm.FetchByte(a + u - 1) == ' ') u--;
        vm.Push(u);
    }
}

namespace Forth.Runtime.Primitives;

/// <summary>Data and return stack manipulation.</summary>
public static class StackWords
{
    [ForthWord("DUP", Effect = "( x -- x x )")]
    public static void Dup(ForthVM vm) => vm.Push(vm.Peek());

    [ForthWord("?DUP", Effect = "( x -- 0 | x x )")]
    public static void QDup(ForthVM vm)
    {
        long x = vm.Peek();
        if (x != 0) vm.Push(x);
    }

    [ForthWord("DROP", Effect = "( x -- )")]
    public static void Drop(ForthVM vm) => vm.Pop();

    [ForthWord("SWAP", Effect = "( a b -- b a )")]
    public static void Swap(ForthVM vm)
    {
        vm.Need(2);
        (vm.DS[vm.Sp - 1], vm.DS[vm.Sp - 2]) = (vm.DS[vm.Sp - 2], vm.DS[vm.Sp - 1]);
    }

    [ForthWord("OVER", Effect = "( a b -- a b a )")]
    public static void Over(ForthVM vm) => vm.Push(vm.Peek(1));

    [ForthWord("ROT", Effect = "( a b c -- b c a )")]
    public static void Rot(ForthVM vm)
    {
        vm.Need(3);
        var s = vm.DS;
        int t = vm.Sp;
        (s[t - 3], s[t - 2], s[t - 1]) = (s[t - 2], s[t - 1], s[t - 3]);
    }

    [ForthWord("-ROT", Effect = "( a b c -- c a b )")]
    public static void MinusRot(ForthVM vm)
    {
        vm.Need(3);
        var s = vm.DS;
        int t = vm.Sp;
        (s[t - 3], s[t - 2], s[t - 1]) = (s[t - 1], s[t - 3], s[t - 2]);
    }

    [ForthWord("NIP", Effect = "( a b -- b )")]
    public static void Nip(ForthVM vm)
    {
        long b = vm.Pop();
        vm.Pop();
        vm.Push(b);
    }

    [ForthWord("TUCK", Effect = "( a b -- b a b )")]
    public static void Tuck(ForthVM vm)
    {
        long b = vm.Pop();
        long a = vm.Pop();
        vm.Push(b);
        vm.Push(a);
        vm.Push(b);
    }

    [ForthWord("PICK", Effect = "( xu ... x0 u -- xu ... x0 xu )")]
    public static void Pick(ForthVM vm)
    {
        long u = vm.Pop();
        if (u < 0 || u >= vm.Sp) throw new ForthException(ForthError.StackUnderflow);
        vm.Push(vm.Peek((int)u));
    }

    [ForthWord("ROLL", Effect = "( xu xu-1 ... x0 u -- xu-1 ... x0 xu )")]
    public static void Roll(ForthVM vm)
    {
        long u = vm.Pop();
        if (u < 0 || u >= vm.Sp) throw new ForthException(ForthError.StackUnderflow);
        int i = vm.Sp - 1 - (int)u;
        long x = vm.DS[i];
        Array.Copy(vm.DS, i + 1, vm.DS, i, (int)u);
        vm.DS[vm.Sp - 1] = x;
    }

    [ForthWord("DEPTH", Effect = "( -- +n )")]
    public static void Depth(ForthVM vm) => vm.Push(vm.Sp);

    [ForthWord("2DUP", Effect = "( a b -- a b a b )")]
    public static void TwoDup(ForthVM vm)
    {
        vm.Need(2);
        long a = vm.Peek(1), b = vm.Peek();
        vm.Push(a);
        vm.Push(b);
    }

    [ForthWord("2DROP", Effect = "( a b -- )")]
    public static void TwoDrop(ForthVM vm)
    {
        vm.Need(2);
        vm.Sp -= 2;
    }

    [ForthWord("2SWAP", Effect = "( a b c d -- c d a b )")]
    public static void TwoSwap(ForthVM vm)
    {
        vm.Need(4);
        var s = vm.DS;
        int t = vm.Sp;
        (s[t - 4], s[t - 3], s[t - 2], s[t - 1]) = (s[t - 2], s[t - 1], s[t - 4], s[t - 3]);
    }

    [ForthWord("2OVER", Effect = "( a b c d -- a b c d a b )")]
    public static void TwoOver(ForthVM vm)
    {
        vm.Need(4);
        long a = vm.Peek(3), b = vm.Peek(2);
        vm.Push(a);
        vm.Push(b);
    }

    [ForthWord("2ROT", Effect = "( a b c d e f -- c d e f a b )")]
    public static void TwoRot(ForthVM vm)
    {
        vm.Need(6);
        var s = vm.DS;
        int t = vm.Sp;
        long a = s[t - 6], b = s[t - 5];
        Array.Copy(s, t - 4, s, t - 6, 4);
        s[t - 2] = a;
        s[t - 1] = b;
    }

    [ForthWord(">R", CompileOnly = true, Effect = "( x -- ) ( R: -- x )")]
    public static void ToR(ForthVM vm) => vm.RPush(vm.Pop());

    [ForthWord("R>", CompileOnly = true, Effect = "( -- x ) ( R: x -- )")]
    public static void RFrom(ForthVM vm) => vm.Push(vm.RPop());

    [ForthWord("R@", CompileOnly = true, Effect = "( -- x ) ( R: x -- x )")]
    public static void RFetch(ForthVM vm) => vm.Push(vm.RPeek());

    [ForthWord("2>R", CompileOnly = true, Effect = "( a b -- ) ( R: -- a b )")]
    public static void TwoToR(ForthVM vm)
    {
        long b = vm.Pop(), a = vm.Pop();
        vm.RPush(a);
        vm.RPush(b);
    }

    [ForthWord("2R>", CompileOnly = true, Effect = "( -- a b ) ( R: a b -- )")]
    public static void TwoRFrom(ForthVM vm)
    {
        long b = vm.RPop(), a = vm.RPop();
        vm.Push(a);
        vm.Push(b);
    }

    [ForthWord("2R@", CompileOnly = true, Effect = "( -- a b ) ( R: a b -- a b )")]
    public static void TwoRFetch(ForthVM vm)
    {
        vm.Push(vm.RPeek(1));
        vm.Push(vm.RPeek());
    }
}

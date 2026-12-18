using System.Text;
using Forth.Runtime;
using static Forth.Engine.EngineRuntime;

namespace Forth.Engine.Words;

/// <summary>Parsing, comments, the input source, files, exceptions and conditional compilation.</summary>
internal static class InterpreterWords
{
    // ---------------- Comments ----------------

    [ForthWord("(", Immediate = true, Effect = "( \"ccc<paren>\" -- )", Doc = "Comment up to the closing parenthesis; may span lines in a file.")]
    public static void Paren(ForthVM vm)
    {
        var e = E(vm);
        bool first = true;
        while (true)
        {
            var (a, n, found) = e.Parse((byte)')');
            // A comment straight after the name of a colon definition is its stack effect.
            if (first && found && e.Compiler is { IsEmpty: true } c && c.Word.Effect == null)
            {
                string text = vm.GetString(a, n).Trim();
                if (text.Contains("--")) c.Word.Effect = $"( {text} )";
            }
            first = false;
            if (found || vm.SourceId <= 0 || !e.Refill()) return;
        }
    }

    [ForthWord("\\", Immediate = true, Effect = "( \"ccc<eol>\" -- )", Doc = "Comment to the end of the line.")]
    public static void Backslash(ForthVM vm) => vm.ToIn = vm.SourceLen;

    [ForthWord(".(", Immediate = true, Effect = "( \"ccc<paren>\" -- )", Doc = "Display text up to the closing parenthesis.")]
    public static void DotParen(ForthVM vm)
    {
        var (a, n, _) = E(vm).Parse((byte)')');
        vm.Type(a, n);
    }

    // ---------------- Parsing ----------------

    [ForthWord("PARSE", Effect = "( char \"ccc<char>\" -- c-addr u )")]
    public static void Parse(ForthVM vm)
    {
        var (a, n, _) = E(vm).Parse((byte)vm.Pop());
        vm.Push(a);
        vm.Push(n);
    }

    [ForthWord("PARSE-NAME", Effect = "( \"name\" -- c-addr u )")]
    public static void ParseName(ForthVM vm)
    {
        var (a, n) = E(vm).ParseName();
        vm.Push(a);
        vm.Push(n);
    }

    [ForthWord("WORD", Effect = "( char \"<chars>ccc<char>\" -- c-addr )", Doc = "Parse a word into a counted string.")]
    public static void Word(ForthVM vm)
    {
        byte delim = (byte)vm.Pop();
        bool space = delim == ' ';
        long start = vm.SourceAddr, len = vm.SourceLen, i = vm.ToIn;
        bool IsDelim(byte b) => b == delim || (space && b <= 32);
        while (i < len && IsDelim(vm.Mem[start + i])) i++;
        long begin = i;
        while (i < len && !IsDelim(vm.Mem[start + i])) i++;
        long n = Math.Min(i - begin, 255);
        if (i < len) i++;
        vm.ToIn = i;
        vm.Mem[ForthVM.WordBuf] = (byte)n;
        Array.Copy(vm.Mem, start + begin, vm.Mem, ForthVM.WordBuf + 1, n);
        vm.Mem[ForthVM.WordBuf + 1 + n] = (byte)' ';
        vm.Push(ForthVM.WordBuf);
    }

    [ForthWord("FIND", Effect = "( c-addr -- c-addr 0 | xt 1 | xt -1 )")]
    public static void Find(ForthVM vm)
    {
        long a = vm.Pop();
        string name = vm.GetString(a + 1, vm.FetchByte(a));
        var w = E(vm).Find(name);
        if (w == null)
        {
            vm.Push(a);
            vm.Push(0);
        }
        else
        {
            vm.Push(w.Xt);
            vm.Push(w.Immediate ? 1 : -1);
        }
    }

    [ForthWord(">NUMBER", Effect = "( ud1 c-addr1 u1 -- ud2 c-addr2 u2 )")]
    public static void ToNumber(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        UInt128 ud = vm.PopUDouble();
        uint b = (uint)vm.Base;
        while (u > 0)
        {
            int d = ForthEngine.DigitValue((char)vm.FetchByte(a));
            if (d < 0 || d >= b) break;
            ud = unchecked(ud * b + (uint)d);
            a++;
            u--;
        }
        vm.PushUDouble(ud);
        vm.Push(a);
        vm.Push(u);
    }

    // ---------------- Input source ----------------

    [ForthWord("EVALUATE", Effect = "( i*x c-addr u -- j*x )")]
    public static void Evaluate(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        E(vm).Evaluate(a, u);
    }

    [ForthWord("REFILL", Effect = "( -- flag )")]
    public static void Refill(ForthVM vm) => vm.PushFlag(E(vm).Refill());

    [ForthWord("SAVE-INPUT", Effect = "( -- xn ... x1 n )")]
    public static void SaveInput(ForthVM vm)
    {
        var items = E(vm).SaveInput();
        foreach (var x in items) vm.Push(x);
        vm.Push(items.Length);
    }

    [ForthWord("RESTORE-INPUT", Effect = "( xn ... x1 n -- flag )", Doc = "Flag is false on success.")]
    public static void RestoreInput(ForthVM vm)
    {
        long n = vm.Pop();
        var items = new long[n];
        for (long i = n - 1; i >= 0; i--) items[i] = vm.Pop();
        vm.PushFlag(!E(vm).RestoreInput(items));
    }

    // ---------------- Files ----------------

    [ForthWord("INCLUDED", Effect = "( i*x c-addr u -- j*x )")]
    public static void Included(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        E(vm).IncludeFileInternal(vm.GetString(a, u));
    }

    [ForthWord("INCLUDE", Effect = "( i*x \"name\" -- j*x )")]
    public static void Include(ForthVM vm)
    {
        var e = E(vm);
        e.IncludeFileInternal(e.ParseRequiredName());
    }

    [ForthWord("REQUIRED", Effect = "( i*x c-addr u -- j*x )", Doc = "Include a file unless it has already been included.")]
    public static void Required(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        var e = E(vm);
        string path = vm.GetString(a, u);
        if (!e.AlreadyIncluded(path)) e.IncludeFileInternal(path);
    }

    [ForthWord("REQUIRE", Effect = "( i*x \"name\" -- j*x )")]
    public static void Require(ForthVM vm)
    {
        var e = E(vm);
        string path = e.ParseRequiredName();
        if (!e.AlreadyIncluded(path)) e.IncludeFileInternal(path);
    }

    // ---------------- Conditional compilation ----------------

    [ForthWord("[IF]", Immediate = true, Effect = "( flag -- )")]
    public static void BracketIf(ForthVM vm)
    {
        if (vm.Pop() == 0) SkipConditional(E(vm), stopAtElse: true);
    }

    [ForthWord("[ELSE]", Immediate = true)]
    public static void BracketElse(ForthVM vm) => SkipConditional(E(vm), stopAtElse: false);

    [ForthWord("[THEN]", Immediate = true)]
    public static void BracketThen(ForthVM vm) { }

    [ForthWord("[DEFINED]", Immediate = true, Effect = "( \"name\" -- flag )")]
    public static void BracketDefined(ForthVM vm)
    {
        var e = E(vm);
        vm.PushFlag(e.Find(e.ParseNameString()) != null);
    }

    [ForthWord("[UNDEFINED]", Immediate = true, Effect = "( \"name\" -- flag )")]
    public static void BracketUndefined(ForthVM vm)
    {
        var e = E(vm);
        vm.PushFlag(e.Find(e.ParseNameString()) == null);
    }

    private static void SkipConditional(ForthEngine e, bool stopAtElse)
    {
        int level = 0;
        while (true)
        {
            string w = e.ParseNameString();
            if (w.Length == 0)
            {
                if (!e.Refill()) return;
                continue;
            }
            if (w.Equals("[IF]", StringComparison.OrdinalIgnoreCase))
            {
                level++;
            }
            else if (w.Equals("[ELSE]", StringComparison.OrdinalIgnoreCase))
            {
                if (level == 0 && stopAtElse) return;
            }
            else if (w.Equals("[THEN]", StringComparison.OrdinalIgnoreCase))
            {
                if (level == 0) return;
                level--;
            }
        }
    }

    // ---------------- Environment and tools ----------------

    [ForthWord("ENVIRONMENT?", Effect = "( c-addr u -- false | i*x true )")]
    public static void EnvironmentQuery(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        string q = vm.GetString(a, u).ToUpperInvariant();
        switch (q)
        {
            case "/COUNTED-STRING": vm.Push(255); break;
            case "/HOLD": vm.Push(ForthVM.PicEnd - ForthVM.PicStart); break;
            case "/PAD": vm.Push(ForthVM.PadSize); break;
            case "ADDRESS-UNIT-BITS": vm.Push(8); break;
            case "FLOORED": vm.Push(0); break;
            case "MAX-CHAR": vm.Push(255); break;
            case "MAX-D": vm.PushDouble(Int128.MaxValue); break;
            case "MAX-N": vm.Push(long.MaxValue); break;
            case "MAX-U": vm.Push(-1); break;
            case "MAX-UD": vm.PushUDouble(UInt128.MaxValue); break;
            case "RETURN-STACK-CELLS": vm.Push(vm.RS.Length); break;
            case "STACK-CELLS": vm.Push(vm.DS.Length); break;
            case "WORDLISTS": vm.Push(64); break;
            case "FLOATING": vm.Push(-1); break;
            case "FLOATING-EXT": vm.Push(-1); break;
            case "FLOATING-STACK": vm.Push(vm.FS.Length); break;
            case "MAX-FLOAT": vm.FPush(double.MaxValue); break;
            default: vm.Push(0); return;
        }
        vm.Push(-1);
    }

    [ForthWord("WORDS", Effect = "( -- )", Doc = "List the words in the first word list of the search order.")]
    public static void Words(ForthVM vm)
    {
        var e = E(vm);
        var sb = new StringBuilder();
        int col = 0;
        var wl = e.SearchOrder.Count > 0 ? e.SearchOrder[0] : e.ForthWordList;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = wl.Words.Count - 1; i >= 0; i--)
        {
            string n = wl.Words[i].Name;
            if (!seen.Add(n)) continue;
            if (col + n.Length + 1 > 78)
            {
                sb.AppendLine();
                col = 0;
            }
            sb.Append(n).Append(' ');
            col += n.Length + 1;
        }
        vm.Out.WriteLine(sb.ToString());
    }

    [ForthWord("HELP", Effect = "( \"name\" -- )", Doc = "Show the stack effect and description of a word.")]
    public static void Help(ForthVM vm)
    {
        var e = E(vm);
        string name = e.ParseRequiredName();
        var w = e.Find(name) ?? throw new ForthException(ForthError.UndefinedWord, name);
        var sb = new StringBuilder(w.Name);
        if (w.Effect != null) sb.Append(' ').Append(w.Effect);
        if (w.Immediate) sb.Append("  immediate");
        if (w.CompileOnly) sb.Append("  compile-only");
        if (w.Doc != null) sb.AppendLine().Append("  ").Append(w.Doc);
        vm.Out.WriteLine(sb.ToString());
    }
}

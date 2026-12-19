using System.Text;
using Forth.Runtime;
using Forth.Runtime.Primitives;
using static Forth.Engine.EngineRuntime;

namespace Forth.Engine.Words;

/// <summary>Control structures, literals and words that compile other words.</summary>
internal static class CompilingWords
{
    private static Compiler C(ForthVM vm) => E(vm).RequireCompiler();

    // ---------------- Control structures ----------------

    [ForthWord("IF", Immediate = true, CompileOnly = true, Effect = "( flag -- )")]
    public static void If(ForthVM vm) => C(vm).If();

    [ForthWord("ELSE", Immediate = true, CompileOnly = true)]
    public static void Else(ForthVM vm) => C(vm).Else();

    [ForthWord("THEN", Immediate = true, CompileOnly = true)]
    public static void Then(ForthVM vm) => C(vm).Then();

    [ForthWord("ATTEMPT", Immediate = true, CompileOnly = true, Effect = "( -- )",
        Doc = "ATTEMPT fast ORELSE safe THEN: if fast throws, roll the stacks, memory and dictionary back and run safe.")]
    public static void Attempt(ForthVM vm) => C(vm).Attempt();

    [ForthWord("ORELSE", Immediate = true, CompileOnly = true, Effect = "( -- )", Doc = "Ends the fast path of ATTEMPT; the safe path follows, up to THEN.")]
    public static void OrElse(ForthVM vm) => C(vm).OrElse();

    [ForthWord("<CHOICE", Immediate = true, CompileOnly = true, Effect = "( -- )",
        Doc = "<CHOICE a [] b [] c CHOICE>: run a; if a guard (-->) fails later in this word, undo and run b, then c.")]
    public static void ChoiceBegin(ForthVM vm) => C(vm).ChoiceBegin();

    [ForthWord("[]", Immediate = true, CompileOnly = true, Effect = "( -- )", Doc = "Separates the alternatives of <CHOICE ... CHOICE>.")]
    public static void ChoiceNext(ForthVM vm) => C(vm).ChoiceNext();

    [ForthWord("CHOICE>", Immediate = true, CompileOnly = true, Effect = "( -- )", Doc = "Ends <CHOICE ... CHOICE>.")]
    public static void ChoiceEnd(ForthVM vm) => C(vm).ChoiceEnd();

    [ForthWord("REV~", Immediate = true, CompileOnly = true, Effect = "( flag -- flag' )",
        Doc = "Continue with flag; if a guard fails later in this word, undo and continue with the flag inverted.")]
    public static void RevTilde(ForthVM vm)
    {
        var c = C(vm);
        c.ChoiceBegin();
        c.ChoiceNext();
        c.CompileWord(E(vm).Find("INVERT") ?? throw new ForthException(ForthError.UndefinedWord, "INVERT"));
        c.ChoiceEnd();
    }

    [ForthWord("AHEAD", Immediate = true, CompileOnly = true)]
    public static void Ahead(ForthVM vm) => C(vm).Ahead();

    [ForthWord("BEGIN", Immediate = true, CompileOnly = true)]
    public static void Begin(ForthVM vm) => C(vm).Begin();

    [ForthWord("UNTIL", Immediate = true, CompileOnly = true, Effect = "( flag -- )")]
    public static void Until(ForthVM vm) => C(vm).Until();

    [ForthWord("AGAIN", Immediate = true, CompileOnly = true)]
    public static void Again(ForthVM vm) => C(vm).Again();

    [ForthWord("WHILE", Immediate = true, CompileOnly = true, Effect = "( flag -- )")]
    public static void While(ForthVM vm) => C(vm).While();

    [ForthWord("REPEAT", Immediate = true, CompileOnly = true)]
    public static void Repeat(ForthVM vm) => C(vm).Repeat();

    [ForthWord("DO", Immediate = true, CompileOnly = true, Effect = "( limit start -- )")]
    public static void Do(ForthVM vm) => C(vm).Do(question: false);

    [ForthWord("?DO", Immediate = true, CompileOnly = true, Effect = "( limit start -- )")]
    public static void QDo(ForthVM vm) => C(vm).Do(question: true);

    [ForthWord("LOOP", Immediate = true, CompileOnly = true)]
    public static void Loop(ForthVM vm) => C(vm).Loop(plus: false);

    [ForthWord("+LOOP", Immediate = true, CompileOnly = true, Effect = "( n -- )")]
    public static void PlusLoop(ForthVM vm) => C(vm).Loop(plus: true);

    [ForthWord("LEAVE", Immediate = true, CompileOnly = true)]
    public static void Leave(ForthVM vm) => C(vm).Leave();

    [ForthWord("CASE", Immediate = true, CompileOnly = true)]
    public static void Case(ForthVM vm) => C(vm).Case();

    [ForthWord("OF", Immediate = true, CompileOnly = true, Effect = "( x1 x2 -- | x1 )")]
    public static void Of(ForthVM vm) => C(vm).Of();

    [ForthWord("ENDOF", Immediate = true, CompileOnly = true)]
    public static void EndOf(ForthVM vm) => C(vm).EndOf();

    [ForthWord("ENDCASE", Immediate = true, CompileOnly = true, Effect = "( x -- )")]
    public static void EndCase(ForthVM vm) => C(vm).EndCase();

    [ForthWord("EXIT", Immediate = true, CompileOnly = true, Doc = "Return from the current definition.")]
    public static void Exit(ForthVM vm) => C(vm).EmitExit();

    [ForthWord("CS-PICK", Effect = "( u -- )")]
    public static void CsPick(ForthVM vm) => C(vm).CsPick((int)vm.Pop());

    [ForthWord("CS-ROLL", Effect = "( u -- )")]
    public static void CsRoll(ForthVM vm) => C(vm).CsRoll((int)vm.Pop());

    // ---------------- Literals and compilation ----------------

    [ForthWord("LITERAL", Immediate = true, CompileOnly = true, Effect = "( x -- )")]
    public static void Literal(ForthVM vm) => C(vm).EmitLiteral(vm.Pop());

    [ForthWord("2LITERAL", Immediate = true, CompileOnly = true, Effect = "( x1 x2 -- )")]
    public static void TwoLiteral(ForthVM vm)
    {
        long x2 = vm.Pop(), x1 = vm.Pop();
        var c = C(vm);
        c.EmitLiteral(x1);
        c.EmitLiteral(x2);
    }

    [ForthWord("COMPILE,", Effect = "( xt -- )")]
    public static void CompileComma(ForthVM vm) => EngineRuntime.CompileComma(vm);

    [ForthWord("'", Effect = "( \"name\" -- xt )")]
    public static void Tick(ForthVM vm) => vm.Push(DefiningWords.FindRequired(E(vm)).Xt);

    [ForthWord("[']", Immediate = true, CompileOnly = true, Effect = "( \"name\" -- )")]
    public static void BracketTick(ForthVM vm) => C(vm).EmitLiteral(DefiningWords.FindRequired(E(vm)).Xt);

    [ForthWord("POSTPONE", Immediate = true, CompileOnly = true, Effect = "( \"name\" -- )", Doc = "Compile the compilation semantics of name.")]
    public static void Postpone(ForthVM vm)
    {
        var e = E(vm);
        var w = DefiningWords.FindRequired(e);
        var c = e.RequireCompiler();
        if (w.Immediate)
        {
            c.CompileWord(w);
        }
        else
        {
            c.EmitLiteral(w.Xt);
            c.EmitCall(typeof(EngineRuntime).GetMethod(nameof(EngineRuntime.CompileComma))!);
        }
    }

    [ForthWord("[COMPILE]", Immediate = true, CompileOnly = true, Effect = "( \"name\" -- )")]
    public static void BracketCompile(ForthVM vm)
    {
        var e = E(vm);
        e.RequireCompiler().CompileWord(DefiningWords.FindRequired(e));
    }

    [ForthWord("CHAR", Effect = "( \"name\" -- char )")]
    public static void Char(ForthVM vm)
    {
        var (a, n) = E(vm).ParseName();
        vm.Push(n == 0 ? 0 : vm.FetchByte(a));
    }

    [ForthWord("[CHAR]", Immediate = true, CompileOnly = true, Effect = "( \"name\" -- )")]
    public static void BracketChar(ForthVM vm)
    {
        var (a, n) = E(vm).ParseName();
        C(vm).EmitLiteral(n == 0 ? 0 : vm.FetchByte(a));
    }

    // ---------------- String literals ----------------

    private static void StringLiteral(ForthVM vm, byte[] bytes)
    {
        if (vm.State == 0)
        {
            vm.Push(vm.TransientString(bytes));
            vm.Push(bytes.Length);
        }
        else
        {
            var c = C(vm);
            c.EmitLiteral(vm.AllocString(bytes));
            c.EmitLiteral(bytes.Length);
        }
    }

    internal static byte[] ParseQuoted(ForthVM vm)
    {
        var (a, n, _) = E(vm).Parse((byte)'"');
        return vm.Bytes(a, n).ToArray();
    }

    [ForthWord("S\"", Immediate = true, Effect = "( \"ccc<quote>\" -- c-addr u )")]
    public static void SQuote(ForthVM vm) => StringLiteral(vm, ParseQuoted(vm));

    [ForthWord("S\\\"", Immediate = true, Effect = "( \"ccc<quote>\" -- c-addr u )", Doc = "Like S\" but with backslash escapes such as \\n and \\\".")]
    public static void SBackslashQuote(ForthVM vm) => StringLiteral(vm, ParseEscaped(vm));

    [ForthWord("C\"", Immediate = true, CompileOnly = true, Effect = "( \"ccc<quote>\" -- )")]
    public static void CQuote(ForthVM vm)
    {
        byte[] bytes = ParseQuoted(vm);
        if (bytes.Length > 255) throw new ForthException(ForthError.ParsedStringOverflow);
        var counted = new byte[bytes.Length + 1];
        counted[0] = (byte)bytes.Length;
        bytes.CopyTo(counted, 1);
        C(vm).EmitLiteral(vm.AllocString(counted));
    }

    [ForthWord(".\"", Immediate = true, Effect = "( \"ccc<quote>\" -- )")]
    public static void DotQuote(ForthVM vm)
    {
        byte[] bytes = ParseQuoted(vm);
        if (vm.State == 0)
        {
            vm.Out.Write(Encoding.UTF8.GetString(bytes));
            return;
        }
        StringLiteral(vm, bytes);
        C(vm).EmitCall(typeof(IoWords).GetMethod(nameof(IoWords.TypeW))!);
    }

    [ForthWord("ABORT\"", Immediate = true, CompileOnly = true, Effect = "( flag \"ccc<quote>\" -- )")]
    public static void AbortQuote(ForthVM vm)
    {
        StringLiteral(vm, ParseQuoted(vm));
        C(vm).EmitCall(typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.AbortQuote))!);
    }

    internal static byte[] ParseEscaped(ForthVM vm)
    {
        var output = new List<byte>();
        long start = vm.SourceAddr, len = vm.SourceLen, i = vm.ToIn;
        byte At(long k) => vm.Mem[start + k];
        while (i < len && At(i) != '"')
        {
            byte b = At(i++);
            if (b != '\\' || i >= len)
            {
                output.Add(b);
                continue;
            }
            byte esc = At(i++);
            switch ((char)esc)
            {
                case 'a': output.Add(7); break;
                case 'b': output.Add(8); break;
                case 'e': output.Add(27); break;
                case 'f': output.Add(12); break;
                case 'l': output.Add(10); break;
                case 'm': output.Add(13); output.Add(10); break;
                case 'n': output.Add(10); break;
                case 'q': output.Add((byte)'"'); break;
                case 'r': output.Add(13); break;
                case 't': output.Add(9); break;
                case 'v': output.Add(11); break;
                case 'z': output.Add(0); break;
                case 'x':
                    int hi = i < len ? ForthEngine.DigitValue((char)At(i++)) : -1;
                    int lo = i < len ? ForthEngine.DigitValue((char)At(i++)) : -1;
                    if (hi is < 0 or > 15 || lo is < 0 or > 15) throw new ForthException(ForthError.InvalidNumericArgument, "bad \\x escape");
                    output.Add((byte)(hi * 16 + lo));
                    break;
                default: output.Add(esc); break;
            }
        }
        if (i < len) i++;
        vm.ToIn = i;
        return output.ToArray();
    }
}

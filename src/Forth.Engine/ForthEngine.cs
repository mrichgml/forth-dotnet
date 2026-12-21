using System.Reflection;
using System.Text;
using Forth.Engine.Interop;
using Forth.Runtime;

namespace Forth.Engine;

/// <summary>
/// The Forth system: dictionary, outer interpreter and compiler around a <see cref="ForthVM"/>.
/// The REPL, the IDE and the build tool all drive this class.
/// </summary>
public sealed partial class ForthEngine : IForthHost
{
    private readonly List<Word?> _wordsByXt = new() { null };
    private readonly List<WordList> _wordLists = new();
    private readonly List<InputFrame> _input = new();
    private readonly List<DoesSlot> _doesTable = new();
    private readonly HashSet<string> _included = new(StringComparer.OrdinalIgnoreCase);
    private int _nextFileId = 1;

    public ForthEngine(TextWriter? output = null, TextReader? input = null, int memorySize = 4 * 1024 * 1024)
    {
        VM = new ForthVM(memorySize, output: output, input: input) { Host = this };
        ForthWordList = NewWordList("FORTH");
        Current = ForthWordList;
        SearchOrder.Add(ForthWordList);
        _input.Add(new InputFrame { Kind = InputKind.User, Buffer = ForthVM.TibBase, Addr = ForthVM.TibBase });
        SyncSource();
        RegisterPrimitives(typeof(ForthVM).Assembly);
        RegisterPrimitives(typeof(ForthEngine).Assembly);
        Types = new TypeResolver();
        Binder = new InteropBinder(Types);
    }

    /// <summary>Finds .NET types for interop: USING namespaces and REFERENCE'd assemblies.</summary>
    public TypeResolver Types { get; }

    internal InteropBinder Binder { get; }

    /// <summary>Words marked with EXPORT, which get typed public methods in saved assemblies.</summary>
    public List<Export> Exports { get; } = new();

    /// <summary>The virtual machine: stacks, memory and I/O.</summary>
    public ForthVM VM { get; }

    public WordList ForthWordList { get; }

    /// <summary>The word list new definitions go into.</summary>
    public WordList Current { get; set; }

    /// <summary>Word lists searched in order; the first is searched first.</summary>
    public List<WordList> SearchOrder { get; } = new();

    /// <summary>The most recent definition (target of IMMEDIATE and DOES&gt;).</summary>
    public Word? Latest { get; internal set; }

    /// <summary>The definition being compiled, if any.</summary>
    internal Compiler? Compiler { get; set; }

    /// <summary>True while compiling (STATE is non-zero).</summary>
    public bool IsCompiling => VM.State != 0;

    /// <summary>Where the most recent uncaught error happened, such as "file.fs:12".</summary>
    public string? ErrorLocation { get; private set; }

    /// <summary>The text of the line being interpreted when the most recent error happened.</summary>
    public string? ErrorLine { get; private set; }

    /// <summary>All word lists, index = wid - 1.</summary>
    public IReadOnlyList<WordList> WordLists => _wordLists;

    // =====================================================================
    // Dictionary
    // =====================================================================

    internal WordList NewWordList(string? name)
    {
        var wl = new WordList(_wordLists.Count + 1, name);
        _wordLists.Add(wl);
        return wl;
    }

    internal WordList WordListById(long wid)
    {
        if (wid < 1 || wid > _wordLists.Count) throw new ForthException(ForthError.InvalidNumericArgument, "invalid word list id");
        return _wordLists[(int)wid - 1];
    }

    /// <summary>Finds a word by name in the search order.</summary>
    public Word? Find(string name)
    {
        foreach (var wl in SearchOrder)
        {
            var w = wl.Find(name);
            if (w != null) return w;
        }
        return null;
    }

    /// <summary>Returns the word for an execution token.</summary>
    public Word WordByXt(long xt)
    {
        if (xt <= 0 || xt >= _wordsByXt.Count || _wordsByXt[(int)xt] is not { } w)
            throw new ForthException(ForthError.InvalidExecutionToken);
        return w;
    }

    /// <summary>Assigns an execution token to a word and records how to run it.</summary>
    internal void AssignXt(Word w, Action<ForthVM> run)
    {
        w.Xt = VM.RegisterXt(run);
        while (_wordsByXt.Count < w.Xt) _wordsByXt.Add(null);
        _wordsByXt.Add(w);
    }

    /// <summary>Adds a finished word to the current word list and makes it the latest.</summary>
    internal void Reveal(Word w)
    {
        RecordSource(w);
        Current.Add(w);
        Latest = w;
    }

    /// <summary>Remembers the file and line a word is being defined on (for Go to Definition), if it is not known yet.</summary>
    internal void RecordSource(Word w)
    {
        if (w.SourceFile != null || CurrentSourceFile is not { } file) return;
        w.SourceFile = file;
        w.SourceLine = CurrentLine;
    }

    private void RegisterPrimitives(Assembly asm)
    {
        foreach (var type in asm.GetTypes())
        {
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                foreach (var attr in m.GetCustomAttributes<ForthWordAttribute>())
                {
                    var w = new Word(attr.Name, WordKind.Primitive)
                    {
                        Method = m,
                        Immediate = attr.Immediate,
                        CompileOnly = attr.CompileOnly,
                        Effect = attr.Effect,
                        Doc = attr.Doc,
                    };
                    AssignXt(w, m.CreateDelegate<Action<ForthVM>>());
                    Reveal(w);
                }
            }
        }
        Latest = null;
    }

    /// <summary>The code for one DOES&gt; clause, and where it was defined.</summary>
    internal sealed record DoesSlot(Action<ForthVM>? Code, Compilation.Definition? Definition, int PartIndex);

    internal int AllocateDoesSlot()
    {
        _doesTable.Add(new DoesSlot(null, null, -1));
        return _doesTable.Count - 1;
    }

    internal void SetDoesSlot(int id, Action<ForthVM> code, Compilation.Definition def, int partIndex) =>
        _doesTable[id] = new DoesSlot(code, def, partIndex);

    internal DoesSlot GetDoesSlot(int id) =>
        _doesTable[id].Code != null ? _doesTable[id] : throw new ForthException(ForthError.UnsupportedOperation, "DOES> code not complete");

    /// <summary>Every colon definition compiled so far, in order (used by forth build).</summary>
    internal List<Compilation.Definition> Definitions { get; } = new();

    /// <summary>Generate optimised IL (virtual stack). Turn off to compare behaviour.</summary>
    public bool Optimize { get; set; } = true;

    /// <summary>
    /// When true, new colon definitions are not compiled to IL: their recorded ops are run
    /// by a simple interpreter loop instead. Much slower; it exists to show what the IL
    /// compiler gains (see examples/benchmark.fs). Definitions that use ATTEMPT or
    /// compile-time-bound .NET calls are still compiled to IL. <c>forth build</c> is not
    /// affected: saved assemblies are always IL.
    /// </summary>
    public bool Interpreted { get; set; }

    /// <summary>
    /// When true, definitions are compiled with a debugger hook before each token, and the
    /// interpreter calls <see cref="ForthVM.Debugger"/> before each top-level token. Slower;
    /// meant for the IDE. Saved assemblies never contain the hooks.
    /// </summary>
    public bool DebugHooks { get; set; }

    /// <summary>Warn at <c>;</c> when a definition does not match its stack comment (see <see cref="StackEffects"/>).</summary>
    public bool CheckStackEffects { get; set; } = true;

    /// <summary>Warnings from the compiler, such as a stack comment that does not match the code.</summary>
    public event Action<string>? Warning;

    internal void Warn(string message)
    {
        VM.Out.WriteLine(message);
        Warning?.Invoke(message);
    }

    /// <summary>True if <paramref name="token"/> is written like a .NET member access (Type.Member, .Prop!, ...).</summary>
    public static bool IsInteropSyntax(string token) => Interop.InteropBinder.LooksLikeInterop(token);

    /// <summary>The 1-based line number in the current source file, or 0.</summary>
    internal int CurrentLine => Top.Kind == InputKind.File ? Top.LineNumber : 0;

    /// <summary>The current source file path, if any.</summary>
    internal string? CurrentSourceFile => Top.Kind == InputKind.File ? Top.Path : null;

    // =====================================================================
    // Input sources
    // =====================================================================

    private InputFrame Top => _input[^1];

    /// <inheritdoc/>
    public int InputDepth => _input.Count;

    /// <summary>Copies the top frame's source into the VM fields that SOURCE and &gt;IN use.</summary>
    private void SyncSource()
    {
        var f = Top;
        VM.SourceAddr = f.Addr;
        VM.SourceLen = f.Len;
        VM.SourceId = f.Kind switch { InputKind.User => 0, InputKind.String => -1, _ => f.SourceId };
    }

    private void PushFrame(InputFrame frame)
    {
        if (_input.Count >= ForthVM.MaxInputDepth) throw new ForthException(ForthError.UnsupportedOperation, "input sources nested too deeply");
        Top.ToIn = VM.ToIn;
        _input.Add(frame);
        VM.ToIn = 0;
        SyncSource();
    }

    private void PopFrame()
    {
        _input.RemoveAt(_input.Count - 1);
        VM.ToIn = Top.ToIn;
        SyncSource();
    }

    /// <summary>Drops nested input sources back to <paramref name="depth"/> (after an error or CATCH).</summary>
    public void RestoreInputDepth(int depth)
    {
        while (_input.Count > Math.Max(1, depth)) PopFrame();
    }

    private long NextBuffer() => ForthVM.TibBase + (long)_input.Count * ForthVM.TibSize;

    /// <summary>Loads a line of text into a frame's buffer and makes it the current source.</summary>
    private void LoadLine(InputFrame f, string line)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(line);
        if (bytes.Length > ForthVM.TibSize) throw new ForthException(ForthError.InputBufferOverflow);
        bytes.CopyTo(VM.Mem, f.Buffer);
        f.Addr = f.Buffer;
        f.Len = bytes.Length;
        if (f == Top)
        {
            VM.ToIn = 0;
            SyncSource();
        }
    }

    /// <summary>REFILL: reads the next line of the current source. Returns false at the end.</summary>
    public bool Refill()
    {
        var f = Top;
        switch (f.Kind)
        {
            case InputKind.File:
                if (f.Lines == null || f.NextLine >= f.Lines.Length) return false;
                LoadLine(f, f.Lines[f.NextLine++]);
                return true;
            case InputKind.User:
                VM.Out.Flush();
                string? line = VM.In.ReadLine();
                if (line == null) return false;
                LoadLine(f, line);
                return true;
            default:
                return false;
        }
    }

    // =====================================================================
    // Parsing
    // =====================================================================

    private static bool IsSpace(byte b) => b <= 32;

    /// <summary>PARSE-NAME: skips leading white space and returns the next word in the input.</summary>
    public (long Addr, long Len) ParseName()
    {
        long start = VM.SourceAddr, len = VM.SourceLen, i = VM.ToIn;
        var mem = VM.Mem;
        while (i < len && IsSpace(mem[start + i])) i++;
        long begin = i;
        while (i < len && !IsSpace(mem[start + i])) i++;
        long end = i;
        if (i < len) i++;
        VM.ToIn = i;
        return (start + begin, end - begin);
    }

    /// <summary>Parses the next word and returns it as a string ("" at end of line).</summary>
    public string ParseNameString()
    {
        var (a, n) = ParseName();
        return VM.GetString(a, n);
    }

    /// <summary>Parses the next word, failing with -16 if the line is empty.</summary>
    internal string ParseRequiredName()
    {
        string s = ParseNameString();
        if (s.Length == 0) throw new ForthException(ForthError.ZeroLengthName);
        return s;
    }

    /// <summary>PARSE: returns text up to (not including) the delimiter and steps past it.</summary>
    public (long Addr, long Len, bool Found) Parse(byte delim)
    {
        long start = VM.SourceAddr, len = VM.SourceLen, i = Math.Min(VM.ToIn, len);
        var mem = VM.Mem;
        long begin = i;
        bool space = delim == (byte)' ';
        while (i < len && !(mem[start + i] == delim || (space && IsSpace(mem[start + i])))) i++;
        long end = i;
        bool found = i < len;
        if (found) i++;
        VM.ToIn = i;
        return (start + begin, end - begin, found);
    }

    // =====================================================================
    // Outer interpreter
    // =====================================================================

    /// <summary>Interprets the rest of the current input source.</summary>
    internal void Interpret()
    {
        while (true)
        {
            var (a, n) = ParseName();
            if (n == 0) return;
            string name = VM.GetString(a, n);
            if (DebugHooks) DebugBeforeToken(name, (int)(a - VM.SourceAddr));
            InterpretToken(name);
        }
    }

    private void DebugBeforeToken(string name, int column)
    {
        if (Compiler != null)
        {
            if (VM.State == 0) return;
            if (name is "(" or "\\" or ".(" or "[") return;
            int id = AddDebugLocation(Compiler.Word.Name, name, column);
            Compiler.EmitDebugStep(id);
        }
        else if (VM.Debugger is { } d && VM.State == 0)
        {
            d.OnStep(VM, new DebugLocation("", CurrentSourceFile, CurrentLine, column, name), VM.DebugDepth);
        }
    }

    private int AddDebugLocation(string word, string token, int column)
    {
        VM.DebugLocations.Add(new DebugLocation(word, CurrentSourceFile, CurrentLine, column, token));
        return VM.DebugLocations.Count - 1;
    }

    private void InterpretToken(string name)
    {
        var w = Find(name);
        if (w != null)
        {
            if (VM.State == 0 || w.Immediate)
            {
                if (VM.State == 0 && w.CompileOnly) throw new ForthException(ForthError.InterpretingCompileOnly, name);
                VM.ExecuteXt(w.Xt);
            }
            else
            {
                RequireCompiler().CompileWord(w);
            }
            return;
        }

        if (TryParseNumber(name, out Int128 value, out bool isDouble))
        {
            if (VM.State == 0)
            {
                if (isDouble) VM.PushDouble(value);
                else VM.Push((long)value);
            }
            else
            {
                var c = RequireCompiler();
                if (isDouble)
                {
                    c.EmitLiteral((long)(ulong)(UInt128)value);
                    c.EmitLiteral((long)(value >> 64));
                }
                else
                {
                    c.EmitLiteral((long)value);
                }
            }
            return;
        }

        if (VM.Base == 10 && FloatParser.TryParseLiteral(name, out double f))
        {
            if (VM.State == 0) VM.FPush(f);
            else RequireCompiler().EmitFloatLiteral(f);
            return;
        }

        var site = Binder.TryBind(name, out string? hint);
        if (site != null)
        {
            if (VM.State == 0) site.Invoke(VM);
            else RequireCompiler().EmitInterop(site);
            return;
        }

        throw new ForthException(ForthError.UndefinedWord, hint == null ? name : $"{name} ({hint})");
    }

    internal Compiler RequireCompiler() =>
        Compiler ?? throw new ForthException(ForthError.InterpretingCompileOnly, "not compiling");

    /// <summary>
    /// Parses a number in the current BASE. Accepts a leading '-', the prefixes
    /// # (decimal), $ (hex) and % (binary), 'c' character literals, and a trailing '.'
    /// for a double-cell number.
    /// </summary>
    public bool TryParseNumber(string s, out Int128 value, out bool isDouble)
    {
        value = 0;
        isDouble = false;
        if (s.Length == 3 && s[0] == '\'' && s[2] == '\'')
        {
            value = s[1];
            return true;
        }

        int b = (int)VM.Base;
        int i = 0;
        if (i < s.Length)
        {
            switch (s[i])
            {
                case '#': b = 10; i++; break;
                case '$': b = 16; i++; break;
                case '%': b = 2; i++; break;
            }
        }
        bool neg = false;
        if (i < s.Length && s[i] == '-')
        {
            neg = true;
            i++;
        }
        int end = s.Length;
        if (end > i && s[end - 1] == '.')
        {
            isDouble = true;
            end--;
        }
        if (i >= end || b < 2 || b > 36) return false;

        UInt128 acc = 0;
        for (; i < end; i++)
        {
            int d = DigitValue(s[i]);
            if (d < 0 || d >= b) return false;
            acc = unchecked(acc * (uint)b + (uint)d);
        }
        value = neg ? unchecked(-(Int128)acc) : (Int128)acc;
        return true;
    }

    internal static int DigitValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'Z' => c - 'A' + 10,
        >= 'a' and <= 'z' => c - 'a' + 10,
        _ => -1,
    };

    // =====================================================================
    // Host entry points
    // =====================================================================

    /// <summary>
    /// Interprets one line of user input (as typed at the REPL). Errors propagate as
    /// <see cref="ForthException"/> after the engine has been reset to a usable state.
    /// </summary>
    public void InterpretLine(string line)
    {
        RunGuarded(() =>
        {
            RestoreInputDepth(1);
            LoadLine(Top, line);
            Interpret();
        });
    }

    /// <summary>Interprets multi-line source text, as INCLUDED does for a file.</summary>
    public void EvaluateText(string text, string sourceName = "<text>")
    {
        RunGuarded(() =>
        {
            RestoreInputDepth(1);
            IncludeLines(text.Replace("\r\n", "\n").Split('\n'), sourceName);
        });
    }

    /// <summary>Includes a source file.</summary>
    public void IncludeFile(string path)
    {
        RunGuarded(() =>
        {
            RestoreInputDepth(1);
            IncludeFileInternal(path);
        });
    }

    private void RunGuarded(Action action)
    {
        ErrorLocation = null;
        ErrorLine = null;
        try
        {
            action();
        }
        catch (Exception ex) when (ex is not ForthByeException)
        {
            RecordLocation();
            ResetAfterError();
            if (ex is ForthException) throw;
            if (ex is ForthStopException) throw new ForthException(ForthError.UserInterrupt, null, ex);
            VM.LastException = ex;
            throw new ForthException(ForthException.CodeOf(ex), $"{ex.GetType().Name}: {ex.Message}", ex);
        }
        finally
        {
            VM.Out.Flush();
        }
    }

    private void RecordLocation()
    {
        for (int i = _input.Count - 1; i >= 0; i--)
        {
            var f = _input[i];
            if (f.Kind == InputKind.File)
            {
                ErrorLocation = $"{f.Path}:{f.LineNumber}";
                break;
            }
        }
        ErrorLine = VM.GetString(VM.SourceAddr, VM.SourceLen);
    }

    /// <summary>Puts the engine back into interpret state with empty stacks (as ABORT/QUIT do).</summary>
    public void ResetAfterError()
    {
        VM.ResetStacks();
        VM.State = 0;
        Compiler = null;
        RestoreInputDepth(1);
    }

    /// <summary>EVALUATE: interprets a string held in memory.</summary>
    public void Evaluate(long addr, long len)
    {
        var frame = new InputFrame { Kind = InputKind.String, Addr = addr, Len = len };
        PushFrame(frame);
        try
        {
            Interpret();
        }
        finally
        {
            if (_input.Count > 1 && Top == frame) PopFrame();
        }
    }

    internal string ResolvePath(string path)
    {
        if (Path.IsPathRooted(path)) return path;
        for (int i = _input.Count - 1; i >= 0; i--)
        {
            if (_input[i].Kind == InputKind.File && _input[i].Path is { } p && Path.GetDirectoryName(Path.GetFullPath(p)) is { } dir)
            {
                string candidate = Path.Combine(dir, path);
                if (File.Exists(candidate)) return candidate;
                break;
            }
        }
        return Path.GetFullPath(path);
    }

    internal void IncludeFileInternal(string path)
    {
        string full = ResolvePath(path);
        if (!File.Exists(full)) throw new ForthException(ForthError.NonExistentFile, path);
        _included.Add(full);
        IncludeLines(File.ReadAllLines(full), full);
    }

    internal bool AlreadyIncluded(string path) => _included.Contains(ResolvePath(path));

    private void IncludeLines(string[] lines, string name)
    {
        var frame = new InputFrame
        {
            Kind = InputKind.File,
            Lines = lines,
            Path = name,
            SourceId = _nextFileId++,
            Buffer = NextBuffer(),
        };
        frame.Addr = frame.Buffer;
        PushFrame(frame);
        while (Refill()) Interpret();
        PopFrame();
    }

    // =====================================================================
    // SAVE-INPUT / RESTORE-INPUT
    // =====================================================================

    internal long[] SaveInput()
    {
        var f = Top;
        return f.Kind == InputKind.File ? [VM.ToIn, f.NextLine] : [VM.ToIn];
    }

    internal bool RestoreInput(long[] items)
    {
        var f = Top;
        if (f.Kind == InputKind.File)
        {
            if (items.Length != 2) return false;
            int lineIndex = (int)items[1];
            if (lineIndex != f.NextLine)
            {
                if (f.Lines == null || lineIndex < 1 || lineIndex > f.Lines.Length) return false;
                f.NextLine = lineIndex;
                LoadLine(f, f.Lines[lineIndex - 1]);
            }
            VM.ToIn = items[0];
            return true;
        }
        if (items.Length != 1) return false;
        VM.ToIn = items[0];
        return true;
    }
}

using System.Reflection;
using System.Text;
using Forth.Runtime;
using Forth.Runtime.Interop;

namespace Forth.Engine;

// A small, friendly API for running Forth inside a .NET application.
// Everything here is built on the lower-level members (VM, EvaluateText, Find, ...),
// which stay available for hosts that need more control. See docs/embedding.md.
public sealed partial class ForthEngine
{
    /// <summary>
    /// Creates an engine whose printed output is thrown away. Use <see cref="Capture"/> to
    /// collect output, or pass a <see cref="TextWriter"/> to the constructor to keep it.
    /// </summary>
    public static ForthEngine CreateQuiet() => new(TextWriter.Null, TextReader.Null);

    /// <summary>
    /// Interprets Forth source (one or more lines) and returns the data stack afterwards,
    /// bottom item first. The stack is left as it is, so later calls see the same values.
    /// On an error a <see cref="ForthException"/> is thrown and the stacks are emptied.
    /// </summary>
    public long[] Run(string code)
    {
        EvaluateText(code, "<run>");
        return Stack;
    }

    /// <summary>Interprets Forth source and returns everything it printed.</summary>
    public string Capture(string code)
    {
        var saved = VM.Out;
        var sw = new StringWriter();
        VM.Out = sw;
        try
        {
            EvaluateText(code, "<capture>");
        }
        finally
        {
            VM.Out.Flush();
            VM.Out = saved;
        }
        return sw.ToString();
    }

    /// <summary>The data stack, bottom item first (a copy).</summary>
    public long[] Stack => VM.DS.AsSpan(0, VM.Sp).ToArray();

    /// <summary>The floating-point stack, bottom item first (a copy).</summary>
    public double[] FloatStack => VM.FS.AsSpan(0, VM.Fp).ToArray();

    /// <summary>Number of items on the data stack.</summary>
    public int Depth => VM.Sp;

    /// <summary>Empties the data, float and return stacks.</summary>
    public void ClearStacks() => VM.ResetStacks();

    /// <summary>Pushes an integer onto the data stack.</summary>
    public void Push(long value) => VM.Push(value);

    /// <summary>Pushes a number onto the floating-point stack.</summary>
    public void PushFloat(double value) => VM.FPush(value);

    /// <summary>Pushes a .NET object as a handle (use it from Forth with interop words).</summary>
    public void PushObject(object? value) => VM.PushObject(value);

    /// <summary>
    /// Copies a string into Forth memory and pushes it as <c>( c-addr u )</c>, like <c>S"</c>.
    /// Strings up to 1024 bytes go in one of two scratch buffers that later strings reuse;
    /// longer ones are stored permanently.
    /// </summary>
    public void PushString(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        long addr = bytes.Length <= ForthVM.SBufSize ? VM.TransientString(bytes) : VM.AllocString(bytes);
        VM.Push(addr);
        VM.Push(bytes.Length);
    }

    /// <summary>Pops the top of the data stack.</summary>
    public long Pop() => VM.Pop();

    /// <summary>Pops the top of the floating-point stack.</summary>
    public double PopFloat() => VM.FPop();

    /// <summary>Pops a handle and returns the .NET object it refers to.</summary>
    public object? PopObject() => VM.PopObject();

    /// <summary>Pops a <c>( c-addr u )</c> pair and returns it as a string.</summary>
    public string PopString()
    {
        long len = VM.Pop();
        long addr = VM.Pop();
        return VM.GetString(addr, len);
    }

    /// <summary>
    /// Pushes <paramref name="args"/> (first argument deepest), runs the word, then pops and
    /// returns one result. Use <see cref="Execute"/> for words that leave nothing or several items.
    /// </summary>
    public long Call(string word, params long[] args)
    {
        Execute(word, args);
        return VM.Pop();
    }

    /// <summary>Pushes <paramref name="args"/> (first argument deepest) and runs the word.</summary>
    public void Execute(string word, params long[] args)
    {
        var w = Find(word) ?? throw new ForthException(ForthError.UndefinedWord, word);
        if (w.CompileOnly) throw new ForthException(ForthError.InterpretingCompileOnly, word);
        RunGuarded(() =>
        {
            foreach (long a in args) VM.Push(a);
            VM.ExecuteXt(w.Xt);
        });
    }

    /// <summary>
    /// Adds a word written in C#. The action works on the stacks directly, for example
    /// <c>vm =&gt; vm.Push(vm.Pop() * 2)</c>. Words defined this way run in the engine but
    /// are not included in assemblies saved with <c>forth build</c>.
    /// </summary>
    public Word Define(string name, Action<ForthVM> action, string? effect = null, string? doc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(action);
        var w = new Word(name, WordKind.Primitive) { Effect = effect, Doc = doc };
        AssignXt(w, action);
        Reveal(w);
        return w;
    }

    /// <summary>
    /// Adds a word that calls a .NET delegate, taking its arguments from the stacks and pushing
    /// its result. The last parameter is on top of the stack. Integers, bools and objects use
    /// the data stack, <c>double</c> and <c>float</c> use the float stack, and a <c>string</c>
    /// is a <c>( c-addr u )</c> pair. For example
    /// <c>forth.Define("ADD", (long a, long b) =&gt; a + b)</c> defines <c>ADD ( a b -- a+b )</c>.
    /// </summary>
    public Word Define(string name, Delegate function, string? doc = null)
    {
        ArgumentNullException.ThrowIfNull(function);
        MethodInfo m = function.Method;
        ParameterInfo[] ps = m.GetParameters();
        Type ret = m.ReturnType;
        string effect = EffectOf(ps, ret);
        return Define(name, vm =>
        {
            var args = new object?[ps.Length];
            for (int i = ps.Length - 1; i >= 0; i--)
                args[i] = PopTyped(vm, ps[i].ParameterType);
            object? result;
            try
            {
                result = function.DynamicInvoke(args);
            }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
                throw;
            }
            if (ret != typeof(void)) PushTyped(vm, ret, result);
        }, effect, doc);
    }

    private static object? PopTyped(ForthVM vm, Type t)
    {
        if (t == typeof(string))
        {
            long len = vm.Pop();
            long addr = vm.Pop();
            return vm.GetString(addr, len);
        }
        return Marshaller.Pop(vm, t);
    }

    private static void PushTyped(ForthVM vm, Type t, object? value)
    {
        if (t == typeof(string))
        {
            byte[] bytes = Encoding.UTF8.GetBytes((string?)value ?? "");
            long addr = bytes.Length <= ForthVM.SBufSize ? vm.TransientString(bytes) : vm.AllocString(bytes);
            vm.Push(addr);
            vm.Push(bytes.Length);
            return;
        }
        if (t == typeof(double) || t == typeof(float))
        {
            vm.FPush(Convert.ToDouble(value));
            return;
        }
        Marshaller.Push(vm, value);
    }

    private static string EffectOf(ParameterInfo[] ps, Type ret)
    {
        var data = new List<string>();
        var floats = new List<string>();
        foreach (var p in ps)
        {
            string n = string.IsNullOrEmpty(p.Name) ? "x" : p.Name;
            // Names such as "d" or "ud1" mean a double-cell number in stack comments.
            if (System.Text.RegularExpressions.Regex.IsMatch(n, "^[uU]?([xX]?[dD])[0-9]*$")) n += "_";
            if (p.ParameterType == typeof(string)) { data.Add(n + "-addr"); data.Add(n + "-u"); }
            else if (Marshaller.IsFloat(p.ParameterType)) floats.Add(n);
            else data.Add(n);
        }
        var outData = new List<string>();
        var outFloats = new List<string>();
        if (ret == typeof(string)) { outData.Add("c-addr"); outData.Add("u"); }
        else if (Marshaller.IsFloat(ret)) outFloats.Add("r");
        else if (ret != typeof(void)) outData.Add("x");

        var sb = new StringBuilder("( ");
        foreach (var s in data) sb.Append(s).Append(' ');
        sb.Append("--");
        foreach (var s in outData) sb.Append(' ').Append(s);
        if (floats.Count > 0 || outFloats.Count > 0)
        {
            sb.Append(" ) ( F:");
            foreach (var s in floats) sb.Append(' ').Append(s);
            sb.Append(" --");
            foreach (var s in outFloats) sb.Append(' ').Append(s);
        }
        sb.Append(" )");
        return sb.ToString();
    }
}

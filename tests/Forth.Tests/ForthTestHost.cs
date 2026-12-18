using Forth.Engine;
using Forth.Runtime;

namespace Forth.Tests;

/// <summary>Runs Forth code in a fresh engine and captures its output.</summary>
internal sealed class ForthTestHost
{
    private readonly StringWriter _out = new();

    public ForthTestHost(string input = "", bool optimize = true)
    {
        Engine = new ForthEngine(_out, new StringReader(input)) { Optimize = optimize };
    }

    public ForthEngine Engine { get; }

    public ForthVM VM => Engine.VM;

    public string Output => _out.ToString();

    /// <summary>Evaluates source text and returns the data stack (bottom first).</summary>
    public long[] Run(string source)
    {
        Engine.EvaluateText(source);
        return VM.DS[..VM.Sp];
    }

    /// <summary>Evaluates source text and returns everything it printed.</summary>
    public string Print(string source)
    {
        int start = _out.GetStringBuilder().Length;
        Engine.EvaluateText(source);
        return _out.ToString()[start..];
    }

    /// <summary>Evaluates source text and returns the THROW code it fails with.</summary>
    public long ErrorCode(string source)
    {
        var ex = Assert.Throws<ForthException>(() => Engine.EvaluateText(source));
        return ex.Code;
    }
}

using System.Reflection;

namespace Forth.Engine.Compilation;

/// <summary>
/// One instruction of a compiled definition. The compiler records these as words
/// are compiled; <see cref="IlEmitter"/> turns them into IL for either a
/// DynamicMethod (REPL) or a saved assembly (forth build).
/// </summary>
internal abstract record Op
{
    /// <summary>1-based source line the op came from, or 0 if unknown.</summary>
    public int Line { get; init; }
}

/// <summary>Push a constant.</summary>
internal sealed record LitOp(long Value) : Op;

/// <summary>Run a word's execution semantics.</summary>
internal sealed record WordOp(Word Word) : Op;

/// <summary>Call a static run-time helper <c>void M(ForthVM)</c> in Forth.Runtime.</summary>
internal sealed record HelperOp(MethodInfo Method) : Op;

/// <summary>Call a helper <c>bool M(ForthVM)</c> and branch on its result.</summary>
internal sealed record CondHelperOp(MethodInfo Method, int Label, bool JumpIfTrue) : Op;

/// <summary>Call an engine-only helper (needs the compiler); unavailable in saved assemblies.</summary>
internal sealed record EngineHelperOp(MethodInfo Method, string What) : Op;

internal sealed record BranchOp(int Label) : Op;

/// <summary>Pop a flag and branch when it is zero.</summary>
internal sealed record BranchIfFalseOp(int Label) : Op;

internal sealed record LabelOp(int Label) : Op;

internal sealed record ExitOp : Op;

internal sealed record RecurseOp : Op;

/// <summary>DOES&gt;: give the latest word the code in slot DoesId, then return.</summary>
internal sealed record SetDoesOp(int DoesId) : Op;

/// <summary>Push a floating-point constant.</summary>
internal sealed record FLitOp(double Value) : Op;

/// <summary>Run interop site <c>vm.Sites[SiteId]</c> (overloads chosen at run time).</summary>
internal sealed record InteropOp(int SiteId) : Op;

/// <summary>Call a .NET method or constructor, or read or write a static field, bound at compile time.</summary>
internal sealed record DirectInteropOp(Forth.Runtime.Interop.InteropSite Site, MethodBase? Target, FieldInfo? Field) : Op;

/// <summary>ATTEMPT: take a checkpoint and start the protected fast path.</summary>
internal sealed record AttemptOp(int Id) : Op;

/// <summary>ORELSE: end of the fast path; on success skip the safe path, on failure roll back.</summary>
internal sealed record OrElseOp(int Id) : Op;

/// <summary>THEN closing ATTEMPT ... ORELSE: end of the safe path.</summary>
internal sealed record AttemptEndOp(int Id) : Op;

/// <summary>
/// A choice point (&lt;CHOICE A [] B ... CHOICE&gt;, after RVM-Forth). Everything from here
/// to the end of the definition runs with a checkpoint; if a guard fails, the VM is
/// rolled back and the next alternative runs. The compiler fills in the alternatives.
/// </summary>
internal sealed record ChoiceOp(ChoiceInfo Info) : Op;

/// <summary>The alternatives of one choice point: the label at the start of each, and the end.</summary>
internal sealed class ChoiceInfo(int id)
{
    public int Id { get; } = id;

    public List<int> Alternatives { get; } = new();

    public int End { get; set; }
}

/// <summary>Debug hook before a token: calls the attached debugger with location <paramref name="Id"/>.</summary>
internal sealed record DebugStepOp(int Id) : Op;

/// <summary>One method's worth of ops: a colon definition's main body or one DOES&gt; part.</summary>
internal sealed class Part
{
    public Part(string name, int doesId)
    {
        Name = name;
        DoesId = doesId;
    }

    public string Name { get; }

    /// <summary>-1 for the main body; otherwise the DOES&gt; slot this part fills.</summary>
    public int DoesId { get; }

    public List<Op> Ops { get; } = new();

    /// <summary>The number of labels used.</summary>
    public int LabelCount { get; set; }
}

/// <summary>A complete colon definition as recorded by the compiler.</summary>
internal sealed class Definition
{
    public Definition(Word word, string? sourceFile)
    {
        Word = word;
        SourceFile = sourceFile;
    }

    public Word Word { get; }

    public string? SourceFile { get; }

    public List<Part> Parts { get; } = new();
}

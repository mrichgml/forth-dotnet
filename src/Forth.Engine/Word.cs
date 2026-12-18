using System.Reflection;
using Forth.Runtime;

namespace Forth.Engine;

/// <summary>How a word behaves when it is executed or compiled.</summary>
public enum WordKind
{
    /// <summary>A C# static method <c>void M(ForthVM)</c>.</summary>
    Primitive,
    /// <summary>A colon definition compiled to a DynamicMethod.</summary>
    Colon,
    /// <summary>Pushes a constant value.</summary>
    Constant,
    /// <summary>Pushes two constant cells.</summary>
    TwoConstant,
    /// <summary>A CREATEd word: pushes its data address, then runs its DOES&gt; code if any.</summary>
    Create,
    /// <summary>A VALUE: pushes the cell stored at its data address.</summary>
    Value,
    /// <summary>A 2VALUE: pushes the two cells stored at its data address.</summary>
    TwoValue,
    /// <summary>A DEFER: executes the xt stored at its data address.</summary>
    Deferred,
    /// <summary>An FVALUE or FCONSTANT: pushes the float stored at its data address.</summary>
    FValue,
}

/// <summary>A dictionary entry.</summary>
public sealed class Word
{
    public Word(string name, WordKind kind)
    {
        Name = name;
        Kind = kind;
    }

    public string Name { get; }
    public WordKind Kind { get; set; }

    /// <summary>Execution token: index into <see cref="ForthVM.XtTable"/>.</summary>
    public int Xt { get; set; }

    public bool Immediate { get; set; }
    public bool CompileOnly { get; set; }

    /// <summary>The static method a compiled call should invoke (Primitive and Colon words).</summary>
    public MethodInfo? Method { get; set; }

    /// <summary>The data field address for Create, Value and Deferred words.</summary>
    public long Body { get; set; }

    /// <summary>The value of a Constant word, or the first cell of a TwoConstant.</summary>
    public long Value { get; set; }

    /// <summary>The second cell of a TwoConstant.</summary>
    public long Value2 { get; set; }

    /// <summary>The DOES&gt; code of a Create word, if any.</summary>
    public Action<ForthVM>? Does { get; set; }

    /// <summary>The DOES&gt; slot number of <see cref="Does"/>, or -1.</summary>
    public int DoesId { get; set; } = -1;

    /// <summary>The word this one shadowed in its word list (for lookup after MARKER).</summary>
    public Word? Shadowed { get; set; }

    /// <summary>The word list the word belongs to.</summary>
    public WordList? List { get; set; }

    /// <summary>Stack-effect comment for help and the IDE.</summary>
    public string? Effect { get; set; }

    /// <summary>One-line description for help and the IDE.</summary>
    public string? Doc { get; set; }

    /// <summary>File and line where the word was defined, if from source.</summary>
    public string? SourceFile { get; set; }
    public int SourceLine { get; set; }

    public override string ToString() => Name;
}

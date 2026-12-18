namespace Forth.Runtime;

/// <summary>
/// Marks a static method <c>void M(ForthVM vm)</c> as a Forth word. The engine finds
/// these at start-up and adds them to the dictionary.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class ForthWordAttribute : Attribute
{
    public ForthWordAttribute(string name) => Name = name;

    /// <summary>The word's name in the dictionary.</summary>
    public string Name { get; }

    /// <summary>The word runs even while compiling.</summary>
    public bool Immediate { get; set; }

    /// <summary>The word may only be used inside a definition.</summary>
    public bool CompileOnly { get; set; }

    /// <summary>The stack-effect comment shown in help, such as "( a b -- c )".</summary>
    public string? Effect { get; set; }

    /// <summary>A one-line description shown in help.</summary>
    public string? Doc { get; set; }
}

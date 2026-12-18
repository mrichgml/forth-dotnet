namespace Forth.Engine;

/// <summary>Where the outer interpreter is reading from.</summary>
internal enum InputKind
{
    /// <summary>The terminal or the host (REPL lines). SOURCE-ID 0.</summary>
    User,
    /// <summary>A string being EVALUATEd. SOURCE-ID -1.</summary>
    String,
    /// <summary>A file or multi-line text being INCLUDEd. SOURCE-ID is a positive file id.</summary>
    File,
}

/// <summary>One level of the input source stack.</summary>
internal sealed class InputFrame
{
    public InputKind Kind;

    /// <summary>Address and length of the current line (or EVALUATE string) in memory.</summary>
    public long Addr;
    public long Len;

    /// <summary>Saved value of &gt;IN while a nested source is active.</summary>
    public long ToIn;

    public long SourceId;

    /// <summary>File sources: all lines, the index of the next line to read, and the path.</summary>
    public string[]? Lines;
    public int NextLine;
    public string? Path;

    /// <summary>File and user sources: the TIB buffer used for the current line.</summary>
    public long Buffer;

    /// <summary>1-based number of the current line, for error messages.</summary>
    public int LineNumber => NextLine;
}

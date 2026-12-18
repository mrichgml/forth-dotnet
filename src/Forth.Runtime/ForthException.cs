namespace Forth.Runtime;

/// <summary>Standard THROW codes (Forth 2012, table 9.1) used by the runtime.</summary>
public static class ForthError
{
    public const int Abort = -1;
    public const int AbortQuote = -2;
    public const int StackOverflow = -3;
    public const int StackUnderflow = -4;
    public const int ReturnStackOverflow = -5;
    public const int ReturnStackUnderflow = -6;
    public const int DoLoopsTooDeep = -7;
    public const int DictionaryOverflow = -8;
    public const int InvalidAddress = -9;
    public const int DivisionByZero = -10;
    public const int ResultOutOfRange = -11;
    public const int ArgumentTypeMismatch = -12;
    public const int UndefinedWord = -13;
    public const int InterpretingCompileOnly = -14;
    public const int InvalidForget = -15;
    public const int ZeroLengthName = -16;
    public const int PicturedOutputOverflow = -17;
    public const int ParsedStringOverflow = -18;
    public const int NameTooLong = -19;
    public const int ControlStructureMismatch = -22;
    public const int InvalidNumericArgument = -24;
    public const int ReturnStackImbalance = -25;
    public const int UnsupportedOperation = -21;
    public const int InvalidExecutionToken = -13;
    public const int CompilerNesting = -29;
    public const int NonExistentFile = -38;
    public const int UnexpectedEndOfFile = -39;
    public const int InvalidBase = -40;
    public const int InputBufferOverflow = -59;

    /// <summary>Returns the standard message for a THROW code, or null.</summary>
    public static string? Message(long code) => code switch
    {
        -1 => "Aborted",
        -2 => "Aborted",
        -3 => "Stack overflow",
        -4 => "Stack underflow",
        -5 => "Return stack overflow",
        -6 => "Return stack underflow",
        -7 => "Do-loops nested too deeply",
        -8 => "Dictionary overflow",
        -9 => "Invalid memory address",
        -10 => "Division by zero",
        -11 => "Result out of range",
        -12 => "Argument type mismatch",
        -13 => "Undefined word",
        -14 => "Interpreting a compile-only word",
        -15 => "Invalid FORGET",
        -16 => "Attempt to use zero-length string as a name",
        -17 => "Pictured numeric output string overflow",
        -18 => "Parsed string overflow",
        -19 => "Definition name too long",
        -21 => "Unsupported operation",
        -22 => "Control structure mismatch",
        -24 => "Invalid numeric argument",
        -25 => "Return stack imbalance",
        -29 => "Compiler nesting",
        -38 => "Non-existent file",
        -39 => "Unexpected end of file",
        -40 => "Invalid BASE for floating point conversion",
        -59 => "Input line too long",
        _ => null,
    };
}

/// <summary>A Forth exception, raised by THROW or by the runtime.</summary>
public class ForthException : Exception
{
    public long Code { get; }

    /// <summary>Extra detail, such as the undefined word's name or an ABORT" message.</summary>
    public string? Detail { get; }

    public ForthException(long code, string? detail = null)
        : base(BuildMessage(code, detail))
    {
        Code = code;
        Detail = detail;
    }

    private static string BuildMessage(long code, string? detail)
    {
        if (code == ForthError.AbortQuote && detail != null) return detail;
        string msg = ForthError.Message(code) ?? $"Exception {code}";
        return detail == null ? msg : $"{msg}: {detail}";
    }

    /// <summary>Maps any exception raised while running Forth code to a THROW code.</summary>
    public static long CodeOf(Exception e) => e switch
    {
        ForthException fe => fe.Code,
        DivideByZeroException => ForthError.DivisionByZero,
        OverflowException => ForthError.ResultOutOfRange,
        IndexOutOfRangeException or ArgumentOutOfRangeException => ForthError.InvalidAddress,
        InsufficientExecutionStackException => ForthError.ReturnStackOverflow,
        _ => ForthError.UnsupportedOperation,
    };
}

/// <summary>Thrown by BYE to ask the host to exit.</summary>
public sealed class ForthByeException : Exception
{
    public ForthByeException() : base("BYE") { }
}

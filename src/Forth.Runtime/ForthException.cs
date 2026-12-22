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
    public const int UserInterrupt = -28;
    public const int InvalidNumericArgument = -24;
    public const int ReturnStackImbalance = -25;
    public const int UnsupportedOperation = -21;
    public const int InvalidExecutionToken = -13;
    public const int CompilerNesting = -29;
    public const int NonExistentFile = -38;
    public const int UnexpectedEndOfFile = -39;
    public const int InvalidBase = -40;
    public const int InputBufferOverflow = -59;
    public const int FloatDivisionByZero = -42;
    public const int FloatOutOfRange = -43;
    public const int FloatStackOverflow = -44;
    public const int FloatStackUnderflow = -45;
    public const int FloatInvalidArgument = -46;

    /// <summary>A .NET exception escaped from a .NET call. EXCEPTION@ returns the exception object.</summary>
    public const int DotNetException = -512;

    /// <summary>A cell that should hold a .NET object reference holds something else.</summary>
    public const int NotAnObject = -513;

    /// <summary>A .NET type or member could not be found, or no overload fits the arguments.</summary>
    public const int InteropBinding = -514;

    /// <summary>Input, a .NET call or another effect that cannot be undone was tried inside ATTEMPT.</summary>
    public const int EffectInAttempt = -515;

    /// <summary>
    /// A guard (<c>--&gt;</c>) failed and no choice point had an alternative left: the
    /// computation is infeasible. The REPL answers "ko" (after RVM-Forth).
    /// </summary>
    public const int Infeasible = -516;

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
        -28 => "User interrupt",
        -29 => "Compiler nesting",
        -38 => "Non-existent file",
        -39 => "Unexpected end of file",
        -40 => "Invalid BASE for floating point conversion",
        -59 => "Input line too long",
        -42 => "Floating-point division by zero",
        -43 => "Floating-point result out of range",
        -44 => "Floating-point stack overflow",
        -45 => "Floating-point stack underflow",
        -46 => "Floating-point invalid argument",
        -512 => ".NET exception",
        -513 => "Not a .NET object",
        -514 => ".NET binding error",
        -515 => "Effect inside ATTEMPT",
        -516 => "Infeasible: no choice worked (ko)",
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

    public ForthException(long code, string? detail, Exception? inner)
        : base(BuildMessage(code, detail), inner)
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
        ForthStopException => ForthError.UserInterrupt,
        DivideByZeroException => ForthError.DivisionByZero,
        OverflowException => ForthError.ResultOutOfRange,
        IndexOutOfRangeException or ArgumentOutOfRangeException => ForthError.InvalidAddress,
        InsufficientExecutionStackException => ForthError.ReturnStackOverflow,
        NotSupportedException => ForthError.UnsupportedOperation,
        _ => ForthError.DotNetException,
    };
}

/// <summary>Thrown by BYE to ask the host to exit.</summary>
public sealed class ForthByeException : Exception
{
    public ForthByeException() : base("BYE") { }
}

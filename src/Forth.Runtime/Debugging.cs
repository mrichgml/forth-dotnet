namespace Forth.Runtime;

/// <summary>Where a debug step happens: the word being run and the token in the source.</summary>
/// <param name="Word">The colon definition the token is compiled into, or "" at the top level.</param>
/// <param name="File">The source file, or null for REPL lines.</param>
/// <param name="Line">1-based line, or 0 if unknown.</param>
/// <param name="Column">0-based column of the token in its line.</param>
/// <param name="Token">The token text.</param>
public sealed record DebugLocation(string Word, string? File, int Line, int Column, string Token);

/// <summary>
/// Receives a call before each token runs, when the engine compiles with debug hooks
/// (see ForthEngine.DebugHooks). An IDE implements this to support breakpoints and stepping.
/// </summary>
public interface IForthDebugger
{
    /// <summary>
    /// Called on the engine's thread before the token at <paramref name="loc"/> runs.
    /// <paramref name="depth"/> is 0 at the top level, 1 inside a word called from there, and so on.
    /// The debugger may block here (a pause) and may throw <see cref="ForthStopException"/> to stop.
    /// </summary>
    void OnStep(ForthVM vm, DebugLocation loc, int depth);
}

/// <summary>Thrown by a debugger to stop the running program. CATCH and ATTEMPT do not catch it.</summary>
public sealed class ForthStopException : Exception
{
    public ForthStopException() : base("Stopped") { }
}

/// <summary>Calls that debug-compiled code makes.</summary>
public static class DebugSupport
{
    /// <summary>Before a token: tells the debugger, if one is attached.</summary>
    public static void Step(ForthVM vm, int id)
    {
        var d = vm.Debugger;
        if (d != null) d.OnStep(vm, vm.DebugLocations[id], vm.DebugDepth);
    }

    /// <summary>On entry to a debug-compiled word.</summary>
    public static void Enter(ForthVM vm) => vm.DebugDepth++;

    /// <summary>On a normal return from a debug-compiled word.</summary>
    public static void Leave(ForthVM vm) => vm.DebugDepth--;
}

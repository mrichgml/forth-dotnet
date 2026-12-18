namespace Forth.Runtime;

/// <summary>
/// Services that need the compiler or the outer interpreter. Present while running
/// under the engine (REPL, IDE, build); absent in a stand-alone compiled program.
/// </summary>
public interface IForthHost
{
    /// <summary>Interprets the string at <paramref name="addr"/> as Forth source (EVALUATE).</summary>
    void Evaluate(long addr, long len);

    /// <summary>The number of nested input sources (saved by CATCH).</summary>
    int InputDepth { get; }

    /// <summary>Drops nested input sources back to <paramref name="depth"/> (when CATCH catches).</summary>
    void RestoreInputDepth(int depth);

    /// <summary>Saves the dictionary and input state for ATTEMPT.</summary>
    object Checkpoint();

    /// <summary>Puts back what <see cref="Checkpoint"/> saved, when an ATTEMPT fails.</summary>
    void Rollback(object state);
}

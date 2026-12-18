namespace Forth.Runtime;

/// <summary>
/// Services that need the compiler or the outer interpreter. Present while running
/// under the engine (REPL, IDE, build); absent in a stand-alone compiled program.
/// </summary>
public interface IForthHost
{
    /// <summary>Interprets the string at <paramref name="addr"/> as Forth source (EVALUATE).</summary>
    void Evaluate(long addr, long len);
}

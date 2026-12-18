namespace Forth.Engine;

public sealed partial class ForthEngine
{
    /// <summary>Whether the word being compiled is added to the dictionary at <c>;</c> (false for :NONAME).</summary>
    internal bool PendingReveal { get; set; }

    /// <summary>Text substitutions defined with REPLACES, for SUBSTITUTE.</summary>
    internal Dictionary<string, byte[]> Substitutions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The word with execution token <paramref name="xt"/>, or null.</summary>
    internal Word? WordAtXt(int xt) => xt > 0 && xt < _wordsByXt.Count ? _wordsByXt[xt] : null;

    /// <summary>
    /// Saves the current dictionary as a .NET assembly (forth build). Top-level code has
    /// already run; the saved program starts from this state and runs the entry word.
    /// </summary>
    public Compilation.BuildResult Build(Compilation.BuildOptions options) => Compilation.AssemblyWriter.Write(this, options);

    /// <summary>Dictionary state captured by MARKER.</summary>
    internal sealed record Snapshot(
        long Here,
        int WordListCount,
        int[] WordCounts,
        WordList[] Order,
        WordList Current,
        Word? Latest);

    internal Snapshot TakeSnapshot() => new(
        VM.Here,
        _wordLists.Count,
        _wordLists.Select(w => w.Count).ToArray(),
        SearchOrder.ToArray(),
        Current,
        Latest);

    internal void RestoreSnapshot(Snapshot s)
    {
        VM.Here = s.Here;
        for (int i = 0; i < s.WordListCount; i++) _wordLists[i].TruncateTo(s.WordCounts[i]);
        _wordLists.RemoveRange(s.WordListCount, _wordLists.Count - s.WordListCount);
        SearchOrder.Clear();
        SearchOrder.AddRange(s.Order);
        Current = s.Current;
        Latest = s.Latest;
    }
}

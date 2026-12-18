using Forth.Engine;

namespace Forth.Tools;

/// <summary>What the IDE knows about a word, copied so the UI can read it while the engine runs.</summary>
public sealed record WordInfo(string Name, WordKind Kind, bool Immediate, string? Effect, string? Doc, string? File, int Line, string WordList);

/// <summary>A copy of the dictionary (the words in the search order), taken on the engine's thread.</summary>
public sealed class DictionarySnapshot
{
    public static readonly DictionarySnapshot Empty = new([], 10);

    private readonly Dictionary<string, WordInfo> _byName;

    public DictionarySnapshot(IReadOnlyList<WordInfo> words, int numberBase)
    {
        Words = words;
        Base = numberBase;
        _byName = new Dictionary<string, WordInfo>(StringComparer.OrdinalIgnoreCase);
        // Words are listed oldest first; later definitions shadow earlier ones.
        foreach (var w in words) _byName[w.Name] = w;
    }

    /// <summary>Every visible word, oldest first.</summary>
    public IReadOnlyList<WordInfo> Words { get; }

    /// <summary>BASE when taken (for colouring numbers).</summary>
    public int Base { get; }

    public WordInfo? Find(string name) => _byName.TryGetValue(name, out var w) ? w : null;

    /// <summary>Copies the engine's dictionary. Call on the engine's thread.</summary>
    public static DictionarySnapshot Take(ForthEngine engine)
    {
        var list = new List<WordInfo>();
        var seen = new HashSet<WordList>();
        // Search order is first-searched first; list the last-searched first so that
        // the dictionary map ends with the word Find would return.
        for (int i = engine.SearchOrder.Count - 1; i >= 0; i--)
        {
            var wl = engine.SearchOrder[i];
            if (!seen.Add(wl)) continue;
            string wlName = wl.Name ?? $"wordlist {wl.Id}";
            foreach (var w in wl.Words)
            {
                if (string.IsNullOrEmpty(w.Name)) continue;
                list.Add(new WordInfo(w.Name, w.Kind, w.Immediate, w.Effect, w.Doc, w.SourceFile, w.SourceLine, wlName));
            }
        }
        int b = (int)engine.VM.FetchCell(Forth.Runtime.ForthVM.AddrBase);
        return new DictionarySnapshot(list, b is >= 2 and <= 36 ? b : 10);
    }
}

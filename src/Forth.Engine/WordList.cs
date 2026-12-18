namespace Forth.Engine;

/// <summary>A word list (vocabulary). Lookup is case-insensitive; the newest definition wins.</summary>
public sealed class WordList
{
    private readonly Dictionary<string, Word> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Word> _order = new();

    public WordList(int id, string? name)
    {
        Id = id;
        Name = name;
    }

    /// <summary>The word list identifier (wid) as seen by Forth code.</summary>
    public int Id { get; }

    public string? Name { get; }

    public int Count => _order.Count;

    /// <summary>Words in definition order, oldest first.</summary>
    public IReadOnlyList<Word> Words => _order;

    public Word? Find(string name) => _byName.TryGetValue(name, out var w) ? w : null;

    public void Add(Word w)
    {
        w.List = this;
        w.Shadowed = Find(w.Name);
        _byName[w.Name] = w;
        _order.Add(w);
    }

    /// <summary>Removes the newest words until only <paramref name="count"/> remain (MARKER).</summary>
    public void TruncateTo(int count)
    {
        while (_order.Count > count)
        {
            var w = _order[^1];
            _order.RemoveAt(_order.Count - 1);
            if (w.Shadowed != null) _byName[w.Name] = w.Shadowed;
            else _byName.Remove(w.Name);
        }
    }
}

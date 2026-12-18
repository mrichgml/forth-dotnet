using Forth.Runtime;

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

    /// <summary>
    /// The .NET types compiled code reaches by reflection: the types named by call sites
    /// that choose overloads at run time, and the types that .NET calls return. A Native
    /// AOT build keeps their metadata, so run-time binding still finds their members.
    /// </summary>
    public IReadOnlyCollection<Type> InteropTypes()
    {
        var types = new HashSet<Type>();
        void Add(Type? t)
        {
            if (t == null || t == typeof(void) || t.IsGenericParameter) return;
            if (t.IsArray || t.IsByRef || t.IsPointer) { Add(t.GetElementType()); return; }
            if (!types.Add(t)) return;
            if (t.IsGenericType) foreach (var a in t.GetGenericArguments()) Add(a);
        }
        foreach (var site in VM.Sites)
        {
            Add(site.Type);
            foreach (var t in site.Signature ?? []) Add(t);
            foreach (var t in site.GenericArgs ?? []) Add(t);
            if (site.Type != null)
            {
                foreach (var m in site.Type.GetMember(site.Member, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.IgnoreCase))
                {
                    if (m is System.Reflection.MethodInfo mi) Add(mi.ReturnType);
                    else if (m is System.Reflection.PropertyInfo pi) Add(pi.PropertyType);
                    else if (m is System.Reflection.FieldInfo fi) Add(fi.FieldType);
                }
            }
        }
        foreach (var def in Definitions)
        {
            foreach (var part in def.Parts)
            {
                foreach (var op in part.Ops)
                {
                    if (op is not Compilation.DirectInteropOp d) continue;
                    if (d.Target is System.Reflection.MethodInfo mi) Add(mi.ReturnType);
                    else if (d.Target is System.Reflection.ConstructorInfo ci) Add(ci.DeclaringType);
                    else if (d.Field != null) Add(d.Field.FieldType);
                }
            }
        }
        return types;
    }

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

    object IForthHost.Checkpoint() => (TakeSnapshot(), InputDepth);

    void IForthHost.Rollback(object state)
    {
        var (snapshot, depth) = ((Snapshot, int))state;
        RestoreSnapshot(snapshot);
        RestoreInputDepth(depth);
    }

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

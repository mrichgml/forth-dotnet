using Forth.Runtime;
using Forth.Runtime.Interop;

namespace Forth.Engine.Interop;

/// <summary>
/// Recognises interop tokens and turns them into <see cref="InteropSite"/>s:
/// <list type="bullet">
/// <item><c>Type.Member/n</c>, <c>Type.Member(T1,T2)</c>: static method call</item>
/// <item><c>Type.new/n</c>: constructor; <c>Type.from</c>: wrap an xt as a delegate</item>
/// <item><c>Type.Prop</c>, <c>Type.Prop!</c>: static property or field get and set</item>
/// <item><c>.Member/n</c>, <c>.Prop</c>, <c>.Prop!</c>: the same on the object below the arguments</item>
/// <item><c>.Event+</c>, <c>.Event-</c>: subscribe and unsubscribe an xt</item>
/// <item><c>Member&lt;T&gt;/n</c>: a generic method with explicit type arguments</item>
/// </list>
/// </summary>
internal sealed class InteropBinder
{
    private readonly TypeResolver _types;
    private readonly Dictionary<string, InteropSite> _interpretCache = new();

    public InteropBinder(TypeResolver types) => _types = types;

    public TypeResolver Types => _types;

    /// <summary>Forgets cached bindings (after USING or REFERENCE).</summary>
    public void Invalidate() => _interpretCache.Clear();

    /// <summary>
    /// Binds a token. Returns null if it is not interop syntax or names no known type.
    /// Throws a binding error if the type exists but the member does not.
    /// </summary>
    public InteropSite? TryBind(string token, out string? hint)
    {
        hint = null;
        if (_interpretCache.TryGetValue(token, out var cached)) return cached;
        if (!TrySplit(token, out string? typeName, out string memberPart)) return null;
        if (!TryParseMember(memberPart, out var m)) return null;

        Type? type = null;
        if (typeName != null)
        {
            type = _types.Resolve(typeName);
            if (type == null)
            {
                hint = $"no .NET type named {typeName}; check USING and REFERENCE";
                return null;
            }
        }

        Type[]? sig = null;
        if (m.Signature != null)
        {
            sig = new Type[m.Signature.Count];
            for (int i = 0; i < sig.Length; i++)
            {
                sig[i] = _types.Resolve(m.Signature[i])
                    ?? throw new ForthException(ForthError.InteropBinding, $"no .NET type named {m.Signature[i]} in {token}");
            }
        }
        Type[]? gen = null;
        if (m.GenericArgs != null)
        {
            gen = new Type[m.GenericArgs.Count];
            for (int i = 0; i < gen.Length; i++)
            {
                gen[i] = _types.Resolve(m.GenericArgs[i])
                    ?? throw new ForthException(ForthError.InteropBinding, $"no .NET type named {m.GenericArgs[i]} in {token}");
            }
        }

        var kind = m.Kind;
        if (type != null && kind == SiteKind.Get && m.Name.Equals("new", StringComparison.OrdinalIgnoreCase)) kind = SiteKind.New;
        if (type != null && kind == SiteKind.Call && m.Name.Equals("new", StringComparison.OrdinalIgnoreCase)) kind = SiteKind.New;
        if (type != null && kind == SiteKind.Get && m.Name.Equals("from", StringComparison.OrdinalIgnoreCase)) kind = SiteKind.MakeDelegate;

        var site = new InteropSite(kind, type, m.Name, m.Argc, sig, gen, token);
        try
        {
            site.Validate();
        }
        catch (ForthException ex) when (ex.Code == ForthError.InteropBinding && type != null
            && kind is SiteKind.Call or SiteKind.Get or SiteKind.Set or SiteKind.EventAdd or SiteKind.EventRemove)
        {
            // Type.Member naming an instance member: the object is on the stack, and its type is known.
            var typed = new InteropSite(kind, type, m.Name, m.Argc, sig, gen, token, typedInstance: true);
            if (!typed.HasInstanceMember()) throw;
            site = typed;
        }
        _interpretCache[token] = site;
        return site;
    }

    /// <summary>Splits "System.Text.StringBuilder.new/0" into type and member at the last top-level dot.</summary>
    /// <summary>True if <paramref name="token"/> has the shape of an interop token (used for highlighting).</summary>
    public static bool LooksLikeInterop(string token) =>
        TrySplit(token, out _, out string member) && TryParseMember(member, out _);

    private static bool TrySplit(string token, out string? typeName, out string member)
    {
        typeName = null;
        member = "";
        if (token.Length < 2) return false;
        int depth = 0, lastDot = -1;
        for (int i = 0; i < token.Length; i++)
        {
            char c = token[i];
            if (c is '<' or '(') depth++;
            else if (c is '>' or ')') depth--;
            else if (c == '.' && depth == 0) lastDot = i;
        }
        if (lastDot < 0 || lastDot == token.Length - 1) return false;
        member = token[(lastDot + 1)..];
        if (lastDot > 0) typeName = token[..lastDot];
        return true;
    }

    private sealed record MemberSpec(string Name, SiteKind Kind, int Argc, List<string>? Signature, List<string>? GenericArgs);

    private static bool TryParseMember(string s, out MemberSpec spec)
    {
        spec = null!;
        int i = 0;
        if (i >= s.Length || !(char.IsLetter(s[i]) || s[i] == '_')) return false;
        while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
        string name = s[..i];

        List<string>? gen = null;
        if (i < s.Length && s[i] == '<')
        {
            int close = MatchClose(s, i, '<', '>');
            if (close < 0) return false;
            gen = TypeResolver.SplitTopLevel(s[(i + 1)..close]);
            i = close + 1;
        }

        List<string>? sig = null;
        int argc = -1;
        var kind = SiteKind.Get;
        if (i < s.Length && s[i] == '(')
        {
            int close = MatchClose(s, i, '(', ')');
            if (close < 0) return false;
            string inner = s[(i + 1)..close];
            sig = inner.Trim().Length == 0 ? new List<string>() : TypeResolver.SplitTopLevel(inner);
            argc = sig.Count;
            kind = SiteKind.Call;
            i = close + 1;
        }
        else if (i < s.Length && s[i] == '/')
        {
            int start = ++i;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            if (i == start || !int.TryParse(s[start..i], out argc)) return false;
            kind = SiteKind.Call;
        }

        if (i < s.Length)
        {
            if (i != s.Length - 1 || sig != null || argc >= 0) return false;
            kind = s[i] switch
            {
                '!' => SiteKind.Set,
                '+' => SiteKind.EventAdd,
                '-' => SiteKind.EventRemove,
                _ => (SiteKind)(-1),
            };
            if ((int)kind < 0) return false;
        }
        spec = new MemberSpec(name, kind, argc, sig, gen);
        return true;
    }

    private static int MatchClose(string s, int open, char o, char c)
    {
        int depth = 0;
        for (int i = open; i < s.Length; i++)
        {
            if (s[i] == o) depth++;
            else if (s[i] == c && --depth == 0) return i;
        }
        return -1;
    }
}

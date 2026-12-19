using System.Reflection;
using System.Text.RegularExpressions;
using Forth.Engine.Compilation;
using Forth.Runtime;
using Forth.Runtime.Primitives;

namespace Forth.Engine;

/// <summary>
/// Checks a colon definition against its stack comment when <c>;</c> ends it.
/// <para>
/// The comment right after the name, such as <c>: SQUARE ( n -- n*n ) DUP * ;</c>, declares
/// how the word changes the data stack (here: takes 1, leaves 1). The checker adds up the
/// declared effects of the words in the body, following branches and loops. If it can work
/// out the total and it differs from the comment, the engine prints a warning. Anything it
/// cannot follow (EXECUTE, a .NET call, a word with no stack comment, branches that leave
/// different depths) makes it stay quiet rather than guess.
/// </para>
/// </summary>
public static partial class StackEffects
{
    private static readonly MethodInfo MDo = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.Do))!;
    private static readonly MethodInfo MQDo = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.QDo))!;
    private static readonly MethodInfo MLoop = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.LoopStep1))!;
    private static readonly MethodInfo MPlusLoop = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.PlusLoopStep))!;
    private static readonly MethodInfo MUnloop = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.Unloop))!;
    private static readonly MethodInfo MOf = typeof(ControlRuntime).GetMethod(nameof(ControlRuntime.Of))!;

    [GeneratedRegex(@"\(([^()]*)\)")]
    private static partial Regex GroupRx();

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex QuotedRx();

    /// <summary>
    /// The data-stack part of a stack comment: how many cells it takes and leaves.
    /// Null if the comment has alternatives (|), "i*x"-style items or "...".
    /// Double-cell items (d, ud, d1, ...) count as two cells. F: and R: groups are ignored.
    /// </summary>
    public static (int In, int Out)? Parse(string? effect)
    {
        if (string.IsNullOrWhiteSpace(effect)) return null;
        string? data = null;
        foreach (Match m in GroupRx().Matches(effect))
        {
            string g = m.Groups[1].Value.Trim();
            if (g.StartsWith("F:", StringComparison.OrdinalIgnoreCase) || g.StartsWith("R:", StringComparison.OrdinalIgnoreCase)
                || g.StartsWith("C:", StringComparison.OrdinalIgnoreCase)) continue;
            if (data != null) return null;
            data = g;
        }
        if (data == null) return effect.Contains("--") ? (0, 0) : null;
        data = QuotedRx().Replace(data, " ");
        if (data.Contains("F:") || data.Contains("R:")) return null;
        int sep = data.IndexOf("--", StringComparison.Ordinal);
        if (sep < 0 || data.IndexOf("--", sep + 2, StringComparison.Ordinal) >= 0) return null;
        int? a = Count(data[..sep]), b = Count(data[(sep + 2)..]);
        return a is { } i && b is { } o ? (i, o) : null;
    }

    private static int? Count(string side)
    {
        int n = 0;
        foreach (string t in side.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (t == "|" || t.Contains("...") || IsMultiple(t)) return null;
            n += IsDouble(t) ? 2 : 1;
        }
        return n;
    }

    private static bool IsMultiple(string t) =>
        t.Length == 3 && t[1] == '*' && "ijk".Contains(char.ToLowerInvariant(t[0]));

    private static bool IsDouble(string t)
    {
        string s = t.ToLowerInvariant();
        if (s.StartsWith('u')) s = s[1..];
        if (s.StartsWith("xd")) s = s[2..];
        else if (s.StartsWith('d')) s = s[1..];
        else return false;
        return s.All(char.IsAsciiDigit);
    }

    /// <summary>How a word changes the data-stack depth when compiled into a definition, or null if unknown.</summary>
    private static int? DeltaOf(Word w) => w.Kind switch
    {
        WordKind.Constant or WordKind.Value => 1,
        WordKind.TwoConstant or WordKind.TwoValue => 2,
        WordKind.FValue => 0,
        WordKind.Create when w.Does == null && w.DoesId < 0 => 1,
        WordKind.Primitive or WordKind.Colon => Parse(w.Effect) is { } e ? e.Out - e.In : null,
        _ => null,
    };

    private static int? DeltaOf(MethodInfo m)
    {
        if (m == MDo || m == MPlusLoop) return m == MDo ? -2 : -1;
        if (m == MUnloop || m == MLoop) return 0;
        var attr = m.GetCustomAttribute<ForthWordAttribute>();
        return attr != null && Parse(attr.Effect) is { } e ? e.Out - e.In : null;
    }

    /// <summary>The net data-stack change of a definition's main body, or null if it cannot be worked out.</summary>
    internal static int? Infer(Definition def, int? selfDelta)
    {
        var part = def.Parts[0];
        var labels = new Dictionary<int, int>();
        int? exit = null;
        int? d = 0; // null: this point cannot be reached by falling through

        bool Join(int label, int depth)
        {
            if (labels.TryGetValue(label, out int known)) return known == depth;
            labels[label] = depth;
            return true;
        }

        bool Exit(int depth)
        {
            if (exit is { } e && e != depth) return false;
            exit = depth;
            return true;
        }

        foreach (var op in part.Ops)
        {
            if (op is LabelOp l)
            {
                if (d is { } cur)
                {
                    if (!Join(l.Label, cur)) return null;
                }
                else if (labels.TryGetValue(l.Label, out int at)) d = at;
                else return null; // reached only by a later backward jump we cannot know yet
                continue;
            }
            if (d is not { } depth) continue; // unreachable code
            switch (op)
            {
                case LitOp:
                    d = depth + 1;
                    break;
                case FLitOp or DebugStepOp:
                    break;
                case WordOp w:
                    if (DeltaOf(w.Word) is not { } wd) return null;
                    d = depth + wd;
                    break;
                case RecurseOp:
                    if (selfDelta is not { } sd) return null;
                    d = depth + sd;
                    break;
                case HelperOp h:
                    if (DeltaOf(h.Method) is not { } hd) return null;
                    d = depth + hd;
                    break;
                case EngineHelperOp eh:
                    if (DeltaOf(eh.Method) is not { } ed) return null;
                    d = depth + ed;
                    break;
                case CondHelperOp c when c.Method == MQDo:
                    if (!Join(c.Label, depth - 2)) return null;
                    d = depth - 2;
                    break;
                case CondHelperOp c when c.Method == MLoop || c.Method == MPlusLoop:
                    int after = depth + (c.Method == MLoop ? 0 : -1);
                    if (!Join(c.Label, after)) return null;
                    d = after;
                    break;
                case CondHelperOp c when c.Method == MOf:
                    // Not equal: x1 stays and we jump to the next OF. Equal: both go.
                    if (!Join(c.Label, depth - 1)) return null;
                    d = depth - 2;
                    break;
                case BranchOp b:
                    if (!Join(b.Label, depth)) return null;
                    d = null;
                    break;
                case BranchIfFalseOp bf:
                    if (!Join(bf.Label, depth - 1)) return null;
                    d = depth - 1;
                    break;
                case ExitOp:
                    if (!Exit(depth)) return null;
                    d = null;
                    break;
                case SetDoesOp:
                    if (!Exit(depth)) return null;
                    d = null;
                    break;
                case ChoiceOp c:
                    // Every alternative starts with the same stack.
                    foreach (int alt in c.Info.Alternatives)
                        if (!Join(alt, depth)) return null;
                    break;
                default:
                    return null; // .NET calls, ATTEMPT, ...
            }
        }
        if (d is { } end && !Exit(end)) return null;
        return exit;
    }

    /// <summary>A warning if <paramref name="def"/> does not match its stack comment, otherwise null.</summary>
    internal static string? Check(Definition def)
    {
        var w = def.Word;
        if (w.Effect == null || Parse(w.Effect) is not { } declared) return null;
        int expected = declared.Out - declared.In;
        if (Infer(def, expected) is not { } actual || actual == expected) return null;
        static string Signed(int n) => n > 0 ? $"+{n}" : n.ToString();
        string name = w.Name.Length > 0 ? w.Name : ":NONAME";
        return $"Warning: {name} is declared {w.Effect}, which changes the stack by {Signed(expected)}, " +
               $"but its code changes it by {Signed(actual)}.";
    }
}

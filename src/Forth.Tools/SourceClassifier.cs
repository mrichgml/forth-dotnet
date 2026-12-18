using Forth.Engine;
using Forth.Runtime;

namespace Forth.Tools;

/// <summary>What a piece of source text is, for colouring.</summary>
public enum TokenKind
{
    /// <summary>A comment: <c>\ ...</c> or <c>( ... )</c>.</summary>
    Comment,
    /// <summary>The text of a string: after <c>."</c>, <c>S"</c>, <c>.(</c> and so on.</summary>
    String,
    /// <summary>A number or character literal.</summary>
    Number,
    /// <summary>A word in the dictionary.</summary>
    Word,
    /// <summary>An immediate word, such as IF or ;</summary>
    Immediate,
    /// <summary>A defining word (<c>:</c>, CREATE, VARIABLE ...).</summary>
    Defining,
    /// <summary>The name a defining word creates.</summary>
    DefinedName,
    /// <summary>A word defined earlier in the same document but not yet run.</summary>
    LocalWord,
    /// <summary>A .NET member access such as <c>Math.Max/2</c> or <c>.Length</c>.</summary>
    DotNet,
    /// <summary>Not a known word or number: probably a mistake.</summary>
    Unknown,
}

/// <summary>A classified span within one line.</summary>
/// <param name="Start">0-based column.</param>
/// <param name="Length">Number of characters.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Text">The text of the span.</param>
public readonly record struct ClassifiedSpan(int Start, int Length, TokenKind Kind, string Text);

/// <summary>A colon definition found in a document (for folding and go-to-definition).</summary>
/// <param name="Name">The word's name.</param>
/// <param name="StartLine">0-based line of the <c>:</c>.</param>
/// <param name="EndLine">0-based line of the <c>;</c>, or -1 if not closed.</param>
/// <param name="NameColumn">0-based column of the name.</param>
public sealed record DefinitionRange(string Name, int StartLine, int EndLine, int NameColumn);

/// <summary>The result of classifying a whole document.</summary>
public sealed class ClassifiedDocument
{
    internal ClassifiedDocument(List<List<ClassifiedSpan>> lines, List<DefinitionRange> definitions)
    {
        Lines = lines;
        Definitions = definitions;
    }

    /// <summary>Spans for each line (0-based), in column order.</summary>
    public IReadOnlyList<IReadOnlyList<ClassifiedSpan>> Lines { get; }

    /// <summary>Definitions in the document, in order.</summary>
    public IReadOnlyList<DefinitionRange> Definitions { get; }

    /// <summary>Files named after INCLUDE or REQUIRE, with their 0-based line.</summary>
    public IEnumerable<(string File, int Line)> Includes()
    {
        for (int ln = 0; ln < Lines.Count; ln++)
        {
            var spans = Lines[ln];
            for (int i = 0; i + 1 < spans.Count; i++)
            {
                if (spans[i].Text.Equals("INCLUDE", StringComparison.OrdinalIgnoreCase) || spans[i].Text.Equals("REQUIRE", StringComparison.OrdinalIgnoreCase))
                    if (spans[i + 1].Kind == TokenKind.String) yield return (spans[i + 1].Text, ln);
            }
        }
    }

    /// <summary>The span at a column, if any.</summary>
    public ClassifiedSpan? SpanAt(int line, int column)
    {
        if (line < 0 || line >= Lines.Count) return null;
        foreach (var s in Lines[line])
            if (column >= s.Start && column <= s.Start + s.Length) return s;
        return null;
    }
}

/// <summary>
/// A small Forth lexer for the editor. It knows the fixed syntax (comments, strings,
/// defining words, numbers, .NET tokens) and asks a <see cref="DictionarySnapshot"/>
/// about everything else, so colours follow the live dictionary.
/// </summary>
public static class SourceClassifier
{
    // Words followed by a string ending in a quote.
    private static readonly HashSet<string> QuoteWords = new(StringComparer.OrdinalIgnoreCase)
        { ".\"", "S\"", "C\"", "ABORT\"", "S\\\"", "$\"", "$\\\"" };

    // Defining words: the next token is a new name.
    private static readonly HashSet<string> DefiningWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ":", "CREATE", "VARIABLE", "2VARIABLE", "CONSTANT", "2CONSTANT", "VALUE", "2VALUE", "DEFER",
        "BUFFER:", "MARKER", "FVARIABLE", "FCONSTANT", "FVALUE", "EXPORT",
    };

    // Words whose next token names an existing word.
    private static readonly HashSet<string> TickWords = new(StringComparer.OrdinalIgnoreCase)
        { "'", "[']", "POSTPONE", "[COMPILE]", "TO", "IS", "ACTION-OF", "SEE" };

    // Words whose next token is plain text (a character, a namespace, a file).
    private static readonly HashSet<string> TextWords = new(StringComparer.OrdinalIgnoreCase)
        { "CHAR", "[CHAR]", "USING", "REFERENCE", "REFERENCE-PACKAGE", "INCLUDE", "REQUIRE" };

    /// <summary>Classifies every line of <paramref name="text"/>.</summary>
    /// <param name="text">The source.</param>
    /// <param name="dict">The dictionary to look words up in.</param>
    /// <param name="otherNames">Words defined elsewhere (such as in INCLUDEd files) to treat as known.</param>
    public static ClassifiedDocument Classify(string text, DictionarySnapshot dict, IEnumerable<string>? otherNames = null)
    {
        string[] lines = text.Replace("\r\n", "\n").Split('\n');

        // First pass: names defined in this document, so later uses are not "unknown".
        var local = new HashSet<string>(otherNames ?? [], StringComparer.OrdinalIgnoreCase);
        Lex(lines, dict, local, collectOnly: true, out _);
        var result = Lex(lines, dict, local, collectOnly: false, out var defs);
        return new ClassifiedDocument(result, defs);
    }

    private static List<List<ClassifiedSpan>> Lex(string[] lines, DictionarySnapshot dict, HashSet<string> local,
        bool collectOnly, out List<DefinitionRange> defs)
    {
        var result = new List<List<ClassifiedSpan>>(lines.Length);
        defs = new List<DefinitionRange>();
        bool inParen = false;
        string? pending = null; // the word whose argument comes next
        DefinitionRange? open = null;
        int openIndex = -1;

        for (int ln = 0; ln < lines.Length; ln++)
        {
            string line = lines[ln];
            var spans = new List<ClassifiedSpan>();
            int i = 0;

            if (inParen)
            {
                int close = line.IndexOf(')');
                int end = close < 0 ? line.Length : close + 1;
                if (end > 0) spans.Add(new ClassifiedSpan(0, end, TokenKind.Comment, line[..end]));
                if (close < 0)
                {
                    result.Add(spans);
                    continue;
                }
                inParen = false;
                i = end;
            }

            while (true)
            {
                while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
                if (i >= line.Length) break;
                int start = i;
                while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
                string tok = line[start..i];

                if (pending != null)
                {
                    string p = pending;
                    pending = null;
                    if (DefiningWords.Contains(p))
                    {
                        spans.Add(new ClassifiedSpan(start, tok.Length, TokenKind.DefinedName, tok));
                        local.Add(tok);
                        if (p == ":")
                        {
                            open = new DefinitionRange(tok, ln, -1, start);
                            defs.Add(open);
                            openIndex = defs.Count - 1;
                        }
                        else
                        {
                            defs.Add(new DefinitionRange(tok, ln, ln, start));
                        }
                        continue;
                    }
                    if (TextWords.Contains(p))
                    {
                        spans.Add(new ClassifiedSpan(start, tok.Length, TokenKind.String, tok));
                        continue;
                    }
                    // TickWords: fall through and classify the name normally.
                }

                if (tok == "\\")
                {
                    spans.Add(new ClassifiedSpan(start, line.Length - start, TokenKind.Comment, line[start..]));
                    break;
                }
                if (tok == "(")
                {
                    int close = line.IndexOf(')', i);
                    int end = close < 0 ? line.Length : close + 1;
                    spans.Add(new ClassifiedSpan(start, end - start, TokenKind.Comment, line[start..end]));
                    if (close < 0) inParen = true;
                    i = end;
                    if (inParen) break;
                    continue;
                }
                if (tok == ".(" || QuoteWords.Contains(tok))
                {
                    spans.Add(new ClassifiedSpan(start, tok.Length, TokenKind.Immediate, tok));
                    char term = tok == ".(" ? ')' : '"';
                    int sStart = Math.Min(i + 1, line.Length);
                    int close = FindClose(line, sStart, term, escapes: tok.Contains('\\'));
                    int end = close < 0 ? line.Length : close + 1;
                    if (end > sStart) spans.Add(new ClassifiedSpan(sStart, end - sStart, TokenKind.String, line[sStart..end]));
                    i = end;
                    continue;
                }

                // Inside a colon definition, CREATE and friends run later: their name is not here.
                if (DefiningWords.Contains(tok) && (open == null || tok == ":")) pending = tok;
                else if (TextWords.Contains(tok) || TickWords.Contains(tok)) pending = tok;

                TokenKind kind = ClassifyToken(tok, dict, local, DefiningWords.Contains(tok));
                spans.Add(new ClassifiedSpan(start, tok.Length, kind, tok));

                if (tok == ";" && open != null)
                {
                    defs[openIndex] = open with { EndLine = ln };
                    open = null;
                }
            }
            result.Add(collectOnly ? [] : spans);
        }
        return result;
    }

    private static int FindClose(string line, int from, char term, bool escapes)
    {
        for (int j = from; j < line.Length; j++)
        {
            if (escapes && line[j] == '\\') { j++; continue; }
            if (line[j] == term) return j;
        }
        return -1;
    }

    /// <summary>Classifies one token that is not part of a comment or string.</summary>
    public static TokenKind ClassifyToken(string tok, DictionarySnapshot dict, ISet<string>? local = null, bool defining = false)
    {
        if (defining) return TokenKind.Defining;
        var w = dict.Find(tok);
        if (w != null) return w.Immediate ? TokenKind.Immediate : TokenKind.Word;
        if (local != null && local.Contains(tok)) return TokenKind.LocalWord;
        if (IsNumber(tok, dict.Base) || FloatParser.TryParseLiteral(tok, out _)) return TokenKind.Number;
        if (ForthEngine.IsInteropSyntax(tok)) return TokenKind.DotNet;
        return TokenKind.Unknown;
    }

    /// <summary>Number syntax as the interpreter accepts it: prefixes # $ %, a sign, a trailing dot, 'c'.</summary>
    public static bool IsNumber(string s, int numberBase)
    {
        if (s.Length == 3 && s[0] == '\'' && s[2] == '\'') return true;
        int b = numberBase, i = 0;
        if (s.Length > 0)
        {
            switch (s[0])
            {
                case '#': b = 10; i++; break;
                case '$': b = 16; i++; break;
                case '%': b = 2; i++; break;
            }
        }
        if (i < s.Length && s[i] == '-') i++;
        int end = s.Length;
        if (end > i && s[end - 1] == '.') end--;
        if (i >= end) return false;
        for (; i < end; i++)
        {
            char c = char.ToUpperInvariant(s[i]);
            int d = c is >= '0' and <= '9' ? c - '0' : c is >= 'A' and <= 'Z' ? c - 'A' + 10 : 99;
            if (d >= b) return false;
        }
        return true;
    }
}

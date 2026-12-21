using System.Text.Json.Nodes;
using Forth.Engine;
using Forth.Tools;

namespace Forth.Lsp;

/// <summary>
/// A Language Server Protocol server for Forth. It never runs the code being edited: it
/// knows the built-in words from a fresh engine, and the words defined in open files and
/// in files they INCLUDE or REQUIRE.
/// </summary>
public sealed class LanguageServer
{
    private static readonly string[] TokenTypes = ["comment", "string", "number", "function", "keyword", "method"];
    private static readonly string[] TokenModifiers = ["declaration", "defaultLibrary"];

    private readonly JsonRpc _rpc;
    private readonly DictionarySnapshot _dict;
    private readonly Dictionary<string, Document> _docs = new();
    private readonly Dictionary<string, (DateTime Stamp, ClassifiedDocument Doc, string Text)> _fileCache = new();
    private bool _shutdown;

    public LanguageServer(Stream input, Stream output)
    {
        _rpc = new JsonRpc(input, output);
        _dict = DictionarySnapshot.Take(new ForthEngine(TextWriter.Null));
    }

    private sealed class Document(string uri, string text)
    {
        public string Uri { get; } = uri;
        public string Text { get; set; } = text;
        public ClassifiedDocument Classified { get; set; } = null!;
        public string? Path => System.Uri.TryCreate(Uri, UriKind.Absolute, out var u) && u.IsFile ? u.LocalPath : null;
    }

    /// <summary>Serves requests until "exit". Returns the process exit code.</summary>
    public int Run()
    {
        while (_rpc.Read() is { } msg)
        {
            string? method = msg["method"]?.GetValue<string>();
            JsonNode? id = msg["id"];
            try
            {
                if (method == "exit") return _shutdown ? 0 : 1;
                JsonNode? result = Handle(method, msg["params"] as JsonObject);
                if (id != null) _rpc.Write(new JsonObject { ["id"] = id.DeepClone(), ["result"] = result });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"forth-lsp: {method}: {ex}");
                if (id != null)
                    _rpc.Write(new JsonObject
                    {
                        ["id"] = id.DeepClone(),
                        ["error"] = new JsonObject { ["code"] = -32603, ["message"] = ex.Message },
                    });
            }
        }
        return 0;
    }

    private JsonNode? Handle(string? method, JsonObject? p) => method switch
    {
        "initialize" => Initialize(),
        "shutdown" => Shutdown(),
        "textDocument/didOpen" => DidOpen(p!),
        "textDocument/didChange" => DidChange(p!),
        "textDocument/didClose" => DidClose(p!),
        "textDocument/hover" => Hover(p!),
        "textDocument/completion" => Completion(p!),
        "textDocument/definition" => Definition(p!),
        "textDocument/documentSymbol" => Symbols(p!),
        "textDocument/foldingRange" => Folding(p!),
        "textDocument/semanticTokens/full" => SemanticTokens(p!),
        _ => null,
    };

    private JsonNode? Shutdown()
    {
        _shutdown = true;
        return null;
    }

    private static JsonObject Initialize() => new()
    {
        ["capabilities"] = new JsonObject
        {
            ["textDocumentSync"] = 1,
            ["hoverProvider"] = true,
            ["completionProvider"] = new JsonObject { ["resolveProvider"] = false },
            ["definitionProvider"] = true,
            ["documentSymbolProvider"] = true,
            ["foldingRangeProvider"] = true,
            ["semanticTokensProvider"] = new JsonObject
            {
                ["legend"] = new JsonObject
                {
                    ["tokenTypes"] = new JsonArray(TokenTypes.Select(t => (JsonNode)t).ToArray()),
                    ["tokenModifiers"] = new JsonArray(TokenModifiers.Select(t => (JsonNode)t).ToArray()),
                },
                ["full"] = true,
            },
        },
        ["serverInfo"] = new JsonObject { ["name"] = "forth-lsp", ["version"] = typeof(LanguageServer).Assembly.GetName().Version?.ToString() },
    };

    // ---------------- Documents ----------------

    private JsonNode? DidOpen(JsonObject p)
    {
        var td = p["textDocument"]!;
        var doc = new Document(td["uri"]!.GetValue<string>(), td["text"]!.GetValue<string>());
        _docs[doc.Uri] = doc;
        Analyse(doc);
        return null;
    }

    private JsonNode? DidChange(JsonObject p)
    {
        string uri = p["textDocument"]!["uri"]!.GetValue<string>();
        if (!_docs.TryGetValue(uri, out var doc)) return null;
        var changes = p["contentChanges"]!.AsArray();
        if (changes.Count > 0) doc.Text = changes[^1]!["text"]!.GetValue<string>();
        Analyse(doc);
        return null;
    }

    private JsonNode? DidClose(JsonObject p)
    {
        string uri = p["textDocument"]!["uri"]!.GetValue<string>();
        _docs.Remove(uri);
        _rpc.Write(new JsonObject
        {
            ["method"] = "textDocument/publishDiagnostics",
            ["params"] = new JsonObject { ["uri"] = uri, ["diagnostics"] = new JsonArray() },
        });
        return null;
    }

    private void Analyse(Document doc)
    {
        var first = SourceClassifier.Classify(doc.Text, _dict);
        var names = IncludedDefinitions(doc.Path, first, 0).Select(d => d.Def.Name)
            .Concat(_docs.Values.Where(d => d != doc && d.Classified != null).SelectMany(d => d.Classified.Definitions.Select(x => x.Name)))
            .ToList();
        doc.Classified = names.Count == 0 ? first : SourceClassifier.Classify(doc.Text, _dict, names);
        PublishDiagnostics(doc);
    }

    /// <summary>Definitions in files that <paramref name="classified"/> INCLUDEs, recursively.</summary>
    private IEnumerable<(string File, DefinitionRange Def)> IncludedDefinitions(string? fromPath, ClassifiedDocument classified, int depth)
    {
        if (depth > 8) yield break;
        string baseDir = fromPath != null ? System.IO.Path.GetDirectoryName(fromPath)! : Environment.CurrentDirectory;
        foreach (var (name, _) in classified.Includes())
        {
            string file = System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDir, name));
            if (Load(file) is not { } inc) continue;
            foreach (var d in inc.Doc.Definitions) yield return (file, d);
            foreach (var x in IncludedDefinitions(file, inc.Doc, depth + 1)) yield return x;
        }
    }

    private (ClassifiedDocument Doc, string Text)? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var stamp = File.GetLastWriteTimeUtc(file);
            if (_fileCache.TryGetValue(file, out var c) && c.Stamp == stamp) return (c.Doc, c.Text);
            string text = File.ReadAllText(file);
            var doc = SourceClassifier.Classify(text, _dict);
            _fileCache[file] = (stamp, doc, text);
            return (doc, text);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private void PublishDiagnostics(Document doc)
    {
        var list = new JsonArray();
        var lines = doc.Classified.Lines;
        for (int ln = 0; ln < lines.Count; ln++)
        {
            foreach (var s in lines[ln])
            {
                if (s.Kind != TokenKind.Unknown) continue;
                list.Add(new JsonObject
                {
                    ["range"] = Range(ln, s.Start, ln, s.Start + s.Length),
                    ["severity"] = 2,
                    ["source"] = "forth",
                    ["message"] = $"Unknown word: {s.Text}",
                });
            }
        }
        _rpc.Write(new JsonObject
        {
            ["method"] = "textDocument/publishDiagnostics",
            ["params"] = new JsonObject { ["uri"] = doc.Uri, ["diagnostics"] = list },
        });
    }

    // ---------------- Requests ----------------

    private Document? Doc(JsonObject p) =>
        _docs.TryGetValue(p["textDocument"]!["uri"]!.GetValue<string>(), out var d) ? d : null;

    private static (int Line, int Character) Pos(JsonObject p) =>
        (p["position"]!["line"]!.GetValue<int>(), p["position"]!["character"]!.GetValue<int>());

    private static ClassifiedSpan? WordAt(Document doc, int line, int ch)
    {
        var span = doc.Classified.SpanAt(line, ch);
        return span is { } s && s.Kind is not (TokenKind.Comment or TokenKind.String) ? s : null;
    }

    private JsonNode? Hover(JsonObject p)
    {
        if (Doc(p) is not { } doc) return null;
        var (line, ch) = Pos(p);
        if (WordAt(doc, line, ch) is not { } s) return null;
        string? text = null;
        if (_dict.Find(s.Text) is { } w)
        {
            text = $"```forth\n{w.Name}{(w.Effect != null ? "  " + w.Effect : "")}\n```\n";
            if (w.Doc != null) text += w.Doc + "\n\n";
            text += $"*{w.Kind}{(w.Immediate ? ", immediate" : "")}*";
        }
        else if (FindDefinition(doc, s.Text) is { } def)
        {
            string effect = EffectAfterName(def.Text, def.Def);
            text = $"```forth\n{def.Def.Name}{(effect.Length > 0 ? "  " + effect : "")}\n```\n" +
                   $"Defined in {System.IO.Path.GetFileName(def.File ?? "this file")} line {def.Def.StartLine + 1}";
        }
        else if (s.Kind == TokenKind.DotNet) text = $"`{s.Text}`: .NET member access";
        else if (s.Kind == TokenKind.Number) text = $"Number `{s.Text}`";
        if (text == null) return null;
        return new JsonObject
        {
            ["contents"] = new JsonObject { ["kind"] = "markdown", ["value"] = text },
            ["range"] = Range(line, s.Start, line, s.Start + s.Length),
        };
    }

    /// <summary>The ( ... ) comment right after a definition's name, if any.</summary>
    private static string EffectAfterName(string text, DefinitionRange def)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (def.StartLine >= lines.Length) return "";
        string rest = lines[def.StartLine][Math.Min(def.NameColumn + def.Name.Length, lines[def.StartLine].Length)..].TrimStart();
        if (!rest.StartsWith("( ")) return "";
        int close = rest.IndexOf(')');
        return close > 0 ? rest[..(close + 1)] : "";
    }

    private record DefinitionHit(string Uri, string? File, DefinitionRange Def, string Text);

    private DefinitionHit? FindDefinition(Document doc, string name)
    {
        bool Match(DefinitionRange d) => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
        if (doc.Classified.Definitions.LastOrDefault(Match) is { } here) return new(doc.Uri, doc.Path, here, doc.Text);
        foreach (var (file, d) in IncludedDefinitions(doc.Path, doc.Classified, 0).Reverse())
            if (Match(d) && Load(file) is { } inc) return new(new Uri(file).AbsoluteUri, file, d, inc.Text);
        foreach (var other in _docs.Values)
            if (other != doc && other.Classified.Definitions.LastOrDefault(Match) is { } d)
                return new(other.Uri, other.Path, d, other.Text);
        return null;
    }

    private JsonNode? Definition(JsonObject p)
    {
        if (Doc(p) is not { } doc) return null;
        var (line, ch) = Pos(p);
        if (WordAt(doc, line, ch) is not { } s) return null;
        if (FindDefinition(doc, s.Text) is not { } hit)
        {
            // Built-in words have no Forth source: say so, rather than leave the editor's bare "No definition found".
            if (_dict.Find(s.Text) is { } w)
                _rpc.Write(new JsonObject
                {
                    ["method"] = "window/showMessage",
                    ["params"] = new JsonObject
                    {
                        ["type"] = 3,
                        ["message"] = $"{w.Name} is built into Forth for .NET, so there is no Forth source to go to." +
                            (w.Effect != null ? $" Stack effect: {w.Effect}" : ""),
                    },
                });
            return null;
        }
        var d = hit.Def;
        return new JsonObject
        {
            ["uri"] = hit.Uri,
            ["range"] = Range(d.StartLine, d.NameColumn, d.StartLine, d.NameColumn + d.Name.Length),
        };
    }

    private JsonNode Completion(JsonObject p)
    {
        var items = new JsonArray();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Doc(p) is { } doc)
        {
            foreach (var d in doc.Classified.Definitions.Concat(IncludedDefinitions(doc.Path, doc.Classified, 0).Select(x => x.Def)))
                if (seen.Add(d.Name))
                    items.Add(new JsonObject { ["label"] = d.Name, ["kind"] = 3, ["detail"] = EffectAfterName(doc.Text, d) });
        }
        foreach (var w in _dict.Words)
        {
            if (!seen.Add(w.Name)) continue;
            var item = new JsonObject { ["label"] = w.Name, ["kind"] = w.Immediate ? 14 : 3 };
            if (w.Effect != null) item["detail"] = w.Effect;
            if (w.Doc != null) item["documentation"] = w.Doc;
            items.Add(item);
        }
        return new JsonObject { ["isIncomplete"] = false, ["items"] = items };
    }

    private JsonNode Symbols(JsonObject p)
    {
        var list = new JsonArray();
        if (Doc(p) is not { } doc) return list;
        foreach (var d in doc.Classified.Definitions)
        {
            int end = Math.Max(d.EndLine, d.StartLine);
            list.Add(new JsonObject
            {
                ["name"] = d.Name,
                ["detail"] = EffectAfterName(doc.Text, d),
                ["kind"] = 12,
                ["range"] = Range(d.StartLine, 0, end + 1, 0),
                ["selectionRange"] = Range(d.StartLine, d.NameColumn, d.StartLine, d.NameColumn + d.Name.Length),
            });
        }
        return list;
    }

    private JsonNode Folding(JsonObject p)
    {
        var list = new JsonArray();
        if (Doc(p) is not { } doc) return list;
        foreach (var d in doc.Classified.Definitions)
            if (d.EndLine > d.StartLine)
                list.Add(new JsonObject { ["startLine"] = d.StartLine, ["endLine"] = d.EndLine });
        return list;
    }

    private JsonNode SemanticTokens(JsonObject p)
    {
        var data = new JsonArray();
        if (Doc(p) is not { } doc) return new JsonObject { ["data"] = data };
        int prevLine = 0, prevStart = 0;
        var lines = doc.Classified.Lines;
        for (int ln = 0; ln < lines.Count; ln++)
        {
            foreach (var s in lines[ln])
            {
                (int type, int mods) = s.Kind switch
                {
                    TokenKind.Comment => (0, 0),
                    TokenKind.String => (1, 0),
                    TokenKind.Number => (2, 0),
                    TokenKind.Word => (3, 2),
                    TokenKind.Immediate or TokenKind.Defining => (4, 0),
                    TokenKind.DefinedName => (3, 1),
                    TokenKind.LocalWord => (3, 0),
                    TokenKind.DotNet => (5, 0),
                    _ => (-1, 0),
                };
                if (type < 0) continue;
                int deltaLine = ln - prevLine;
                int deltaStart = deltaLine == 0 ? s.Start - prevStart : s.Start;
                data.Add(deltaLine);
                data.Add(deltaStart);
                data.Add(s.Length);
                data.Add(type);
                data.Add(mods);
                prevLine = ln;
                prevStart = s.Start;
            }
        }
        return new JsonObject { ["data"] = data };
    }

    private static JsonObject Range(int l1, int c1, int l2, int c2) => new()
    {
        ["start"] = new JsonObject { ["line"] = l1, ["character"] = c1 },
        ["end"] = new JsonObject { ["line"] = l2, ["character"] = c2 },
    };
}

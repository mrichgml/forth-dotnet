using System.Text;
using System.Text.Json.Nodes;
using Forth.Lsp;

namespace Forth.Tests;

public class LspTests
{
    /// <summary>Sends <paramref name="messages"/> to a server and returns everything it sent back.</summary>
    private static List<JsonObject> Talk(params JsonObject[] messages)
    {
        var input = new MemoryStream();
        var writer = new JsonRpc(input, input);
        foreach (var m in messages) writer.Write(m);
        writer.Write(new JsonObject { ["id"] = 999, ["method"] = "shutdown" });
        writer.Write(new JsonObject { ["method"] = "exit" });
        input.Position = 0;
        var output = new MemoryStream();
        int code = new LanguageServer(input, output).Run();
        Assert.Equal(0, code);
        output.Position = 0;
        var reader = new JsonRpc(output, Stream.Null);
        var replies = new List<JsonObject>();
        while (reader.Read() is { } r) replies.Add(r);
        return replies;
    }

    private static int _id;

    private static JsonObject Request(string method, JsonObject p) => new() { ["id"] = ++_id, ["method"] = method, ["params"] = p };

    private static JsonObject Open(string uri, string text) => new()
    {
        ["method"] = "textDocument/didOpen",
        ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = "forth", ["version"] = 1, ["text"] = text } },
    };

    private static JsonObject At(string uri, int line, int ch) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = line, ["character"] = ch },
    };

    private static JsonNode? ResultOf(List<JsonObject> replies, JsonObject request) =>
        replies.First(r => r["id"]?.GetValue<int>() == request["id"]!.GetValue<int>())["result"];

    [Fact]
    public void Initialize_reports_capabilities()
    {
        var init = Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() });
        var caps = ResultOf(Talk(init), init)!["capabilities"]!;
        Assert.True(caps["hoverProvider"]!.GetValue<bool>());
        Assert.Contains("comment", caps["semanticTokensProvider"]!["legend"]!["tokenTypes"]!.AsArray().Select(x => x!.GetValue<string>()));
    }

    [Fact]
    public void Diagnostics_hover_definition_symbols_and_tokens()
    {
        string dir = Path.Combine(Path.GetTempPath(), "forth-lsp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "lib.fs"), "\\ library\n: helper ( n -- n ) 1+ ;\n");
        string uri = new Uri(Path.Combine(dir, "main.fs")).AbsoluteUri;
        string text = "INCLUDE lib.fs\n: square ( n -- n*n )\n  DUP * ;\n5 square helper typo .\n";

        var hoverDup = Request("textDocument/hover", At(uri, 2, 3));
        var hoverSquare = Request("textDocument/hover", At(uri, 3, 3));
        var defSquare = Request("textDocument/definition", At(uri, 3, 3));
        var defHelper = Request("textDocument/definition", At(uri, 3, 10));
        var defDup = Request("textDocument/definition", At(uri, 2, 3));
        var symbols = Request("textDocument/documentSymbol", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } });
        var folding = Request("textDocument/foldingRange", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } });
        var tokens = Request("textDocument/semanticTokens/full", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } });
        var completion = Request("textDocument/completion", At(uri, 3, 0));

        var replies = Talk(Open(uri, text), hoverDup, hoverSquare, defSquare, defHelper, defDup, symbols, folding, tokens, completion);

        var diag = replies.Single(r => r["method"]?.GetValue<string>() == "textDocument/publishDiagnostics")["params"]!["diagnostics"]!.AsArray();
        var only = Assert.Single(diag);
        Assert.Equal("Unknown word: typo", only!["message"]!.GetValue<string>());
        Assert.Equal(3, only["range"]!["start"]!["line"]!.GetValue<int>());

        Assert.Contains("( x -- x x )", ResultOf(replies, hoverDup)!["contents"]!["value"]!.GetValue<string>());
        Assert.Contains("square  ( n -- n*n )", ResultOf(replies, hoverSquare)!["contents"]!["value"]!.GetValue<string>());

        Assert.Equal(1, ResultOf(replies, defSquare)!["range"]!["start"]!["line"]!.GetValue<int>());
        var helperLoc = ResultOf(replies, defHelper)!;
        Assert.EndsWith("lib.fs", helperLoc["uri"]!.GetValue<string>());
        Assert.Equal(1, helperLoc["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Null(ResultOf(replies, defDup));
        Assert.Contains(replies, r => r["method"]?.GetValue<string>() == "window/showMessage"
            && r["params"]!["message"]!.GetValue<string>().Contains("DUP is built into Forth"));

        Assert.Equal("square", ResultOf(replies, symbols)!.AsArray()[0]!["name"]!.GetValue<string>());
        Assert.Equal(2, ResultOf(replies, folding)!.AsArray()[0]!["endLine"]!.GetValue<int>());
        var data = ResultOf(replies, tokens)!["data"]!.AsArray();
        Assert.Equal(0, data.Count % 5);
        Assert.True(data.Count > 20);
        var labels = ResultOf(replies, completion)!["items"]!.AsArray().Select(i => i!["label"]!.GetValue<string>()).ToList();
        Assert.Contains("square", labels);
        Assert.Contains("helper", labels);
        Assert.Contains("DUP", labels);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Changes_update_diagnostics()
    {
        string uri = "file:///tmp/change.fs";
        var change = new JsonObject
        {
            ["method"] = "textDocument/didChange",
            ["params"] = new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 2 },
                ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = "1 2 + ." }),
            },
        };
        var replies = Talk(Open(uri, "bogus"), change);
        var diags = replies.Where(r => r["method"]?.GetValue<string>() == "textDocument/publishDiagnostics").ToList();
        Assert.Equal(2, diags.Count);
        Assert.Single(diags[0]["params"]!["diagnostics"]!.AsArray());
        Assert.Empty(diags[1]["params"]!["diagnostics"]!.AsArray());
    }
}

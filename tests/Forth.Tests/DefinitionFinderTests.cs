using Forth.Engine;
using Forth.Tools;

namespace Forth.Tests;

public class DefinitionFinderTests
{
    private static readonly DictionarySnapshot Fresh = DictionarySnapshot.Take(new ForthEngine(TextWriter.Null));

    private static ClassifiedDocument Doc(string text) => SourceClassifier.Classify(text, Fresh);

    private static DefinitionFinder Finder(DictionarySnapshot? dict = null, Dictionary<string, string>? files = null) =>
        new(dict ?? Fresh, path => files != null && files.TryGetValue(path, out var t) ? Doc(t) : null);

    [Fact]
    public void Finds_colon_variable_and_constant_in_the_same_file()
    {
        var doc = Doc("VARIABLE COUNTER\n10 CONSTANT TEN\n: BUMP ( -- )\n  TEN COUNTER +! ;\nBUMP");
        var f = Finder();
        var r = f.Find("bump", null, doc, 4);
        Assert.Equal(DefinitionResultKind.Source, r.Kind);
        Assert.Null(r.File);
        Assert.Equal((2, 2, 4), (r.Line, r.Column, r.Length));
        Assert.Equal((0, 9), (f.Find("COUNTER", null, doc, 3).Line, f.Find("COUNTER", null, doc, 3).Column));
        Assert.Equal(1, f.Find("TEN", null, doc, 3).Line);
    }

    [Fact]
    public void A_redefinition_resolves_to_the_one_before_the_caret()
    {
        var doc = Doc(": GREET .\" hi\" ;\nGREET\n: GREET .\" hello\" ;\nGREET");
        var f = Finder();
        Assert.Equal(0, f.Find("GREET", null, doc, 1).Line);
        Assert.Equal(2, f.Find("GREET", null, doc, 3).Line);
    }

    [Fact]
    public void Finds_words_in_included_files_recursively()
    {
        string dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "defs"));
        string main = Path.Combine(dir, "main.fs"), lib = Path.Combine(dir, "lib.fs"), deep = Path.Combine(dir, "sub", "deep.fs");
        var files = new Dictionary<string, string>
        {
            [lib] = "INCLUDE sub/deep.fs\n: HELPER 1+ ;",
            [deep] = "\\ deep\n\n: DEEP-WORD 2* ;",
        };
        var doc = Doc("INCLUDE lib.fs\n5 HELPER DEEP-WORD .");
        var f = Finder(files: files);
        var r = f.Find("HELPER", main, doc, 1);
        Assert.Equal((lib, 1, 2), (r.File, r.Line, r.Column));
        r = f.Find("deep-word", main, doc, 1);
        Assert.Equal((deep, 2), (r.File, r.Line));
        Assert.Contains("deep.fs, line 3", r.Message);
    }

    [Fact]
    public void Include_cycles_do_not_hang()
    {
        string a = Path.GetFullPath("/tmp/a.fs"), b = Path.GetFullPath("/tmp/b.fs");
        var files = new Dictionary<string, string> { [a] = "INCLUDE b.fs\n: IN-A ;", [b] = "INCLUDE a.fs\n: IN-B ;" };
        var r = Finder(files: files).Find("IN-B", a, Doc(files[a]), 1);
        Assert.Equal(b, r.File);
    }

    [Fact]
    public async Task Uses_the_dictionary_for_words_compiled_from_other_files()
    {
        string lib = Path.GetFullPath("/tmp/compiled-lib.fs");
        string text = "\\ library\n: SQUARE ( n -- n*n ) DUP * ;\n";
        using var host = new EngineHost();
        var run = await host.RunTextAsync(text, lib).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(run.Ok, run.Error);
        // The file has since gained a line at the top: the name is found near the recorded line.
        var files = new Dictionary<string, string> { [lib] = "\\ new first line\n" + text };
        var r = Finder(host.Dictionary, files).Find("SQUARE", "/tmp/other.fs", Doc("3 SQUARE ."), 0);
        Assert.Equal((lib, 2), (host.Dictionary.Find("SQUARE")!.File, host.Dictionary.Find("SQUARE")!.Line));
        Assert.Equal((DefinitionResultKind.Source, lib, 2, 2), (r.Kind, r.File, r.Line, r.Column));
    }

    [Fact]
    public void Searches_other_open_documents_last()
    {
        var other = Doc("\n: ELSEWHERE ;");
        var r = Finder().Find("ELSEWHERE", "/tmp/x.fs", Doc("ELSEWHERE"), 0, [("/tmp/y.fs", other)]);
        Assert.Equal(("/tmp/y.fs", 1), (r.File, r.Line));
    }

    [Theory]
    [InlineData("DUP", DefinitionResultKind.BuiltIn, "built into Forth")]
    [InlineData("IF", DefinitionResultKind.BuiltIn, "built into Forth")]
    [InlineData("42", DefinitionResultKind.Number, "is a number")]
    [InlineData("Math.Max/2", DefinitionResultKind.DotNet, ".NET")]
    [InlineData("NO-SUCH-WORD", DefinitionResultKind.NotFound, "No definition found")]
    public void Explains_words_with_no_source(string word, DefinitionResultKind kind, string message)
    {
        var r = Finder().Find(word, null, Doc(word), 0);
        Assert.Equal(kind, r.Kind);
        Assert.False(r.Found);
        Assert.Contains(message, r.Message);
    }

    [Fact]
    public async Task Words_typed_in_the_console_have_no_file()
    {
        using var host = new EngineHost();
        var run = await host.InterpretLineAsync(": TYPED 1 ;").WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(run.Ok, run.Error);
        var r = Finder(host.Dictionary).Find("TYPED", null, Doc("TYPED"), 0);
        Assert.Equal(DefinitionResultKind.NoFile, r.Kind);
        Assert.Contains("console", r.Message);
    }
}

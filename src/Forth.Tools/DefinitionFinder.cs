using Forth.Engine;

namespace Forth.Tools;

/// <summary>Where a Go to Definition request ended up.</summary>
public enum DefinitionResultKind
{
    /// <summary>Found in Forth source: <see cref="DefinitionResult.File"/> and the position say where.</summary>
    Source,
    /// <summary>A word built into Forth for .NET (written in C#), so there is no Forth source.</summary>
    BuiltIn,
    /// <summary>A word that was defined without a file (typed in the console, or EVALUATEd).</summary>
    NoFile,
    /// <summary>A .NET member access such as <c>Math.Max/2</c>: it lives in a .NET assembly.</summary>
    DotNet,
    /// <summary>A number, not a word.</summary>
    Number,
    /// <summary>Not defined anywhere we can see.</summary>
    NotFound,
}

/// <summary>The answer to a Go to Definition request.</summary>
/// <param name="Kind">What was found.</param>
/// <param name="Word">The word that was asked about.</param>
/// <param name="File">For <see cref="DefinitionResultKind.Source"/>: the full path of the file, or null for the document that was searched from.</param>
/// <param name="Line">0-based line of the definition.</param>
/// <param name="Column">0-based column of the name (0 if only the line is known).</param>
/// <param name="Length">Length of the name at <paramref name="Column"/> (0 if only the line is known).</param>
/// <param name="Message">A sentence for the status bar.</param>
public sealed record DefinitionResult(DefinitionResultKind Kind, string Word, string? File, int Line, int Column, int Length, string Message)
{
    public bool Found => Kind == DefinitionResultKind.Source;
}

/// <summary>
/// Finds where a word is defined, the way Visual Studio's F12 does: first in the
/// document you are editing, then in the files it INCLUDEs or REQUIREs, then in the
/// dictionary (the word's recorded file and line), then in other open documents.
/// </summary>
/// <param name="dictionary">The live dictionary.</param>
/// <param name="load">
/// Returns the classified text of a file: the open editor's text if the file is open
/// (so unsaved edits count), otherwise the file on disk, or null if it cannot be read.
/// </param>
public sealed class DefinitionFinder(DictionarySnapshot dictionary, Func<string, ClassifiedDocument?> load)
{
    private const int MaxIncludeDepth = 8;

    /// <summary>Finds the definition of <paramref name="word"/>.</summary>
    /// <param name="word">The word under the caret.</param>
    /// <param name="currentPath">The full path of the current document, or null if it has never been saved.</param>
    /// <param name="current">The current document.</param>
    /// <param name="caretLine">0-based caret line: a word defined twice resolves to the definition in force there.</param>
    /// <param name="otherOpen">Other open documents, searched last.</param>
    public DefinitionResult Find(string word, string? currentPath, ClassifiedDocument current, int caretLine,
        IEnumerable<(string Path, ClassifiedDocument Doc)>? otherOpen = null)
    {
        // 1. This document. With a redefinition, the one before the caret is the one in force.
        var here = Matches(current, word).ToList();
        if (here.Count > 0)
        {
            var d = here.LastOrDefault(x => x.StartLine <= caretLine) ?? here[^1];
            return Hit(word, null, d, "this file");
        }

        // 2. Files this document INCLUDEs (and the files they include). Later includes win.
        var visited = new HashSet<string>(PathComparer);
        if (currentPath != null) visited.Add(currentPath);
        (string File, DefinitionRange Def)? included = null;
        foreach (var x in IncludedDefinitions(currentPath, current, 0, visited))
            if (x.Def.Name.Equals(word, StringComparison.OrdinalIgnoreCase)) included = x;
        if (included is { } inc) return Hit(word, inc.File, inc.Def, System.IO.Path.GetFileName(inc.File));

        // 3. The dictionary: words that have been run remember their file and line.
        var w = dictionary.Find(word);
        if (w != null && w.File != null && w.Line > 0)
        {
            string file = FullPath(w.File);
            // If the file is open or on disk, find the name near the recorded line (the file may have been edited since).
            if (load(file) is { } doc && Matches(doc, word).OrderBy(d => Math.Abs(d.StartLine - (w.Line - 1))).FirstOrDefault() is { } near)
                return Hit(word, file, near, System.IO.Path.GetFileName(file));
            if (System.IO.File.Exists(file) || load(file) != null)
                return new DefinitionResult(DefinitionResultKind.Source, word, file, w.Line - 1, 0, 0,
                    $"{word} is defined in {System.IO.Path.GetFileName(file)}, line {w.Line}");
        }

        // 4. Other open documents.
        foreach (var (path, doc) in otherOpen ?? [])
            if (Matches(doc, word).LastOrDefault() is { } d)
                return Hit(word, path, d, System.IO.Path.GetFileName(path));

        // Nothing with source: say why.
        if (w != null)
        {
            if (w.File == null && (w.Kind == WordKind.Primitive || SystemNames.Value.Contains(w.Name)))
                return new DefinitionResult(DefinitionResultKind.BuiltIn, word, null, 0, 0, 0,
                    $"{w.Name} is built into Forth for .NET, so there is no Forth source to go to.{Summary(w)} Press F1 for help on it.");
            if (w.File != null)
                return new DefinitionResult(DefinitionResultKind.NoFile, word, null, 0, 0, 0,
                    $"{w.Name} was defined in {System.IO.Path.GetFileName(w.File)}, but that file can no longer be found.");
            return new DefinitionResult(DefinitionResultKind.NoFile, word, null, 0, 0, 0,
                $"{w.Name} was defined in the console (or by EVALUATE), so there is no file to go to.{Summary(w)}");
        }
        if (SourceClassifier.IsNumber(word, dictionary.Base) || Forth.Runtime.FloatParser.TryParseLiteral(word, out _))
            return new DefinitionResult(DefinitionResultKind.Number, word, null, 0, 0, 0, $"{word} is a number, not a word.");
        if (ForthEngine.IsInteropSyntax(word))
            return new DefinitionResult(DefinitionResultKind.DotNet, word, null, 0, 0, 0,
                $"{word} is a .NET member, so its code is in a .NET assembly, not in Forth source.");
        return new DefinitionResult(DefinitionResultKind.NotFound, word, null, 0, 0, 0,
            $"No definition found for {word}. It is not in this file, its INCLUDEd files, the open files or the dictionary.");
    }

    // The words a new engine starts with: these have no Forth source.
    private static readonly Lazy<HashSet<string>> SystemNames = new(() =>
        new HashSet<string>(DictionarySnapshot.Take(new ForthEngine(TextWriter.Null)).Words.Select(w => w.Name), StringComparer.OrdinalIgnoreCase));

    private static string FullPath(string path)
    {
        try { return System.IO.Path.GetFullPath(path); }
        catch (Exception) { return path; }
    }

    private static string Summary(WordInfo w) => w.Effect != null ? $" Stack effect: {w.Effect}." : "";

    private static IEnumerable<DefinitionRange> Matches(ClassifiedDocument doc, string word) =>
        doc.Definitions.Where(d => d.Name.Equals(word, StringComparison.OrdinalIgnoreCase));

    private static DefinitionResult Hit(string word, string? file, DefinitionRange d, string where) =>
        new(DefinitionResultKind.Source, word, file, d.StartLine, d.NameColumn, d.Name.Length,
            $"{d.Name} is defined in {where}, line {d.StartLine + 1}");

    /// <summary>Definitions in the files <paramref name="doc"/> INCLUDEs or REQUIREs, in load order.</summary>
    private IEnumerable<(string File, DefinitionRange Def)> IncludedDefinitions(string? fromPath, ClassifiedDocument doc, int depth, HashSet<string> visited)
    {
        if (depth > MaxIncludeDepth) yield break;
        string baseDir = fromPath != null ? System.IO.Path.GetDirectoryName(fromPath)! : Environment.CurrentDirectory;
        foreach (var (name, _) in doc.Includes().ToList())
        {
            string file;
            try { file = System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDir, name)); }
            catch (Exception) { continue; }
            if (!visited.Add(file) || load(file) is not { } inc) continue;
            // A file's own includes load before the rest of it.
            foreach (var x in IncludedDefinitions(file, inc, depth + 1, visited)) yield return x;
            foreach (var d in inc.Definitions) yield return (file, d);
        }
    }

    /// <summary>File names compare without case except on Linux.</summary>
    public static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
}

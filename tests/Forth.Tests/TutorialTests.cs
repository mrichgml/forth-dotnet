using System.Text.RegularExpressions;

namespace Forth.Tests;

/// <summary>
/// Runs every ```forth block in docs/tutorial, lesson by lesson, and checks each
/// "\ prints ..." comment against what the block printed.
/// </summary>
public partial class TutorialTests
{
    [GeneratedRegex(@"```forth\r?\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex BlockRx();

    [GeneratedRegex(@"\\ prints (.+)$")]
    private static partial Regex PrintsRx();

    private static string TutorialDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "docs", "tutorial"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "docs", "tutorial");
    }

    public static TheoryData<string> Lessons()
    {
        var data = new TheoryData<string>();
        foreach (var f in Directory.GetFiles(TutorialDir(), "*.md").Order()) data.Add(Path.GetFileName(f));
        return data;
    }

    [Theory]
    [MemberData(nameof(Lessons))]
    public void Lesson_examples_run_and_print_what_they_say(string lesson)
    {
        string path = Path.Combine(TutorialDir(), lesson);
        string text = File.ReadAllText(path);
        var f = new ForthTestHost();
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                foreach (Match m in BlockRx().Matches(text))
                {
                    string block = m.Groups[1].Value;
                    string output;
                    try
                    {
                        output = f.Print(block);
                    }
                    catch (Exception ex)
                    {
                        throw new Xunit.Sdk.XunitException($"{lesson}: block failed: {ex.Message}\n{block}");
                    }
                    int pos = 0;
                    foreach (string line in block.Split('\n'))
                    {
                        var p = PrintsRx().Match(line.TrimEnd());
                        if (!p.Success) continue;
                        string expected = p.Groups[1].Value.Trim();
                        int at = output.IndexOf(expected, pos, StringComparison.Ordinal);
                        if (at < 0)
                            throw new Xunit.Sdk.XunitException($"{lesson}: expected \"{expected}\" in output\n---\n{output}\n---\nfrom block:\n{block}");
                        pos = at + expected.Length;
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }
        }, 64 * 1024 * 1024);
        thread.Start();
        thread.Join();
        if (error != null) throw error;
    }
}

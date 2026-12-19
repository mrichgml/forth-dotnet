using Forth.Runtime;

namespace Forth.Tests;

/// <summary>
/// Runs the Forth 2012 standard test suite (https://github.com/gerryjackson/forth2012-test-suite).
/// The suite is not part of this repository: set FORTH2012_SUITE to its <c>src</c> folder.
/// CI clones it before testing. Without the variable these tests pass trivially and say so.
/// </summary>
public class StandardSuiteTests
{
    private static string? SuiteDir()
    {
        string? dir = Environment.GetEnvironmentVariable("FORTH2012_SUITE");
        return dir != null && File.Exists(Path.Combine(dir, "tester.fr")) ? dir : null;
    }

    [Theory]
    [InlineData("core.fr")]
    [InlineData("core.fr", "coreplustest.fth")]
    [InlineData("core.fr", "utilities.fth", "errorreport.fth", "coreexttest.fth")]
    [InlineData("core.fr", "utilities.fth", "errorreport.fth", "doubletest.fth")]
    [InlineData("core.fr", "utilities.fth", "errorreport.fth", "exceptiontest.fth")]
    [InlineData("core.fr", "utilities.fth", "errorreport.fth", "searchordertest.fth")]
    [InlineData("core.fr", "utilities.fth", "errorreport.fth", "stringtest.fth")]
    public void Suite_reports_no_errors(params string[] files) => RunSuite(optimize: true, files);

    /// <summary>The same suite with the virtual-stack optimiser off, so both code paths are checked.</summary>
    [Theory]
    [InlineData("core.fr", "coreplustest.fth", "utilities.fth", "errorreport.fth", "coreexttest.fth", "doubletest.fth", "exceptiontest.fth", "searchordertest.fth", "stringtest.fth")]
    public void Suite_reports_no_errors_without_optimisation(params string[] files) => RunSuite(optimize: false, files);

    /// <summary>The same suite compiled with debugger hooks and a debugger attached, as the IDE runs it.</summary>
    [Theory]
    [InlineData("core.fr", "coreplustest.fth", "utilities.fth", "errorreport.fth", "coreexttest.fth", "doubletest.fth", "exceptiontest.fth", "searchordertest.fth", "stringtest.fth")]
    public void Suite_reports_no_errors_with_debug_hooks(params string[] files) => RunSuite(optimize: true, files, debug: true);

    /// <summary>The same suite with no IL at all: every word runs on the interpreter (forth --interpret).</summary>
    [Theory]
    [InlineData("core.fr", "coreplustest.fth", "utilities.fth", "errorreport.fth", "coreexttest.fth", "doubletest.fth", "exceptiontest.fth", "searchordertest.fth", "stringtest.fth")]
    public void Suite_reports_no_errors_when_interpreted(params string[] files) => RunSuite(optimize: true, files, interpreted: true);

    /// <summary>The interpreter with debugger hooks, as the IDE would run it.</summary>
    [Theory]
    [InlineData("core.fr", "coreplustest.fth", "utilities.fth", "errorreport.fth", "coreexttest.fth", "exceptiontest.fth")]
    public void Suite_reports_no_errors_when_interpreted_with_debug_hooks(params string[] files) => RunSuite(optimize: true, files, debug: true, interpreted: true);

    /// <summary>The floating-point tests in the suite's fp folder, including paranoia.</summary>
    [Theory]
    [InlineData("ak-fp-test.fth")]
    [InlineData("fatan2-test.fs")]
    [InlineData("ieee-arith-test.fs")]
    [InlineData("ieee-fprox-test.fs")]
    [InlineData("fpzero-test.4th")]
    [InlineData("fpio-test.4th")]
    [InlineData("to-float-test.4th")]
    [InlineData("paranoia.4th")]
    public void Floating_point_suite_reports_no_errors(string file)
    {
        string? dir = SuiteDir();
        if (dir == null) return;
        string fp = Path.Combine(dir, "fp");
        var f = new ForthTestHost();
        var thread = new Thread(() =>
        {
            f.Engine.IncludeFile(Path.Combine(fp, "ttester.fs"));
            f.Engine.IncludeFile(Path.Combine(fp, file));
        }, 64 * 1024 * 1024);
        thread.Start();
        thread.Join();

        Assert.DoesNotContain("INCORRECT RESULT", f.Output);
        Assert.DoesNotContain("WRONG NUMBER", f.Output);
        foreach (var line in f.Output.Split('\n').Where(l => l.Contains("#ERRORS:")))
            Assert.Contains("#ERRORS: 0", line);
        if (file == "paranoia.4th") Assert.Contains("No failures, defects nor flaws have been discovered", f.Output);
    }

    private static void RunSuite(bool optimize, string[] files, bool debug = false, bool interpreted = false)
    {
        string? dir = SuiteDir();
        if (dir == null)
        {
            Console.WriteLine("FORTH2012_SUITE is not set; skipping the standard test suite.");
            return;
        }

        var f = new ForthTestHost(optimize: optimize);
        f.Engine.Interpreted = interpreted;
        var debugger = new Forth.Tools.ForthDebugger();
        if (debug)
        {
            f.Engine.DebugHooks = true;
            f.VM.Debugger = debugger;
            debugger.SetWordBreakpoint("NO-SUCH-WORD", true);
        }
        long[] result = [];
        var thread = new Thread(() =>
        {
            f.Engine.IncludeFile(Path.Combine(dir, "tester.fr"));
            foreach (var file in files) f.Engine.IncludeFile(Path.Combine(dir, file));
            result = f.Run("#ERRORS @");
        }, 64 * 1024 * 1024);
        thread.Start();
        thread.Join();

        Assert.DoesNotContain("INCORRECT RESULT", f.Output);
        Assert.DoesNotContain("WRONG NUMBER OF RESULTS", f.Output);
        Assert.Equal(0, result[^1]);
        Assert.Equal(0, f.VM.DebugDepth);
    }
}

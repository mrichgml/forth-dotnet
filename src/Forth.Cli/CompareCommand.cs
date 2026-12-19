using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Forth.Engine;
using Forth.Engine.Compilation;
using Forth.Runtime;

namespace Forth.Cli;

/// <summary>
/// <c>forth compare</c>: runs one program four ways (interpreted, IL in memory, saved IL
/// assembly, native executable) and lines up the timings it prints in a table.
/// </summary>
internal static partial class CompareCommand
{
    /// <summary>The ways a program can run, in the order they are tried.</summary>
    internal static readonly string[] Modes = ["Interpreted", "IL (REPL)", "IL (dotnet)", "Native"];

    /// <summary>A result line such as <c>fib 30   1234 ms</c>, perhaps followed by more text.</summary>
    [GeneratedRegex(@"^\s*(?<label>\S.*?)\s+(?<ms>\d+(?:\.\d+)?)\s*ms\b")]
    private static partial Regex TimingLine();

    public static int Run(string[] args)
    {
        var files = new List<string>();
        string entry = "MAIN";
        string? rid = null;
        bool native = true;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--entry" when i + 1 < args.Length: entry = args[++i]; break;
                case "-r" when i + 1 < args.Length: rid = args[++i]; break;
                case "--no-native": native = false; break;
                default:
                    if (args[i].StartsWith('-'))
                    {
                        Console.Error.WriteLine($"Unknown option {args[i]}. See forth --help.");
                        return 2;
                    }
                    files.Add(args[i]);
                    break;
            }
        }
        if (files.Count == 0)
        {
            Console.Error.WriteLine("forth compare: no source files given. See forth --help.");
            return 2;
        }

        var results = new List<ModeResult>();
        results.Add(RunInProcess(Modes[0], files, entry, interpreted: true));
        results.Add(RunInProcess(Modes[1], files, entry, interpreted: false));

        string work = Path.Combine(Path.GetTempPath(), "forth-compare-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        try
        {
            results.Add(RunSavedIl(files, entry, work));
            results.Add(native ? RunNative(files, entry, rid, work) : ModeResult.Skipped(Modes[3], "left out (--no-native)"));
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        Console.WriteLine();
        Console.WriteLine(Table(results));
        return results.Any(r => r.Ok) ? 0 : 1;
    }

    // =====================================================================
    // The four ways to run
    // =====================================================================

    internal sealed record ModeResult(string Mode, bool Ok, string Output, TimeSpan Elapsed, string? Note)
    {
        public static ModeResult Skipped(string mode, string why) => new(mode, false, "", TimeSpan.Zero, why);
    }

    private static void Heading(string mode, string what)
    {
        Console.WriteLine();
        Console.WriteLine($"=== {mode}: {what} ===");
    }

    /// <summary>Loads the files into a fresh engine, then times the entry word.</summary>
    private static ModeResult RunInProcess(string mode, List<string> files, string entry, bool interpreted)
    {
        Heading(mode, interpreted ? "no IL; each word's ops run in an interpreter loop" : "each word compiled to IL in memory, as in the REPL");
        var tee = new TeeWriter(Console.Out);
        var engine = new ForthEngine(tee, TextReader.Null) { Interpreted = interpreted };
        try
        {
            foreach (var f in files) engine.IncludeFile(f);
            if (engine.Find(entry) == null) return Fail(mode, tee, $"there is no word called {entry}");
            var sw = Stopwatch.StartNew();
            engine.EvaluateText(entry, "<compare>");
            sw.Stop();
            tee.Flush();
            return new ModeResult(mode, true, tee.Captured, sw.Elapsed, null);
        }
        catch (ForthByeException)
        {
            tee.Flush();
            return new ModeResult(mode, true, tee.Captured, TimeSpan.Zero, null);
        }
        catch (ForthException ex)
        {
            string where = engine.ErrorLocation != null ? $"{engine.ErrorLocation}: " : "";
            return Fail(mode, tee, $"{where}error {ex.Code}: {ex.Message}");
        }
    }

    private static ModeResult Fail(string mode, TeeWriter tee, string message)
    {
        tee.Flush();
        Console.Error.WriteLine(message);
        return new ModeResult(mode, false, tee.Captured, TimeSpan.Zero, "failed: " + message);
    }

    /// <summary>Builds a runnable assembly and runs it with <c>dotnet</c>.</summary>
    private static ModeResult RunSavedIl(List<string> files, string entry, string work)
    {
        string mode = Modes[2];
        Heading(mode, "saved to an assembly, run with the dotnet command");
        string dir = Path.Combine(work, "il");
        Directory.CreateDirectory(dir);
        string dll = Path.Combine(dir, BuildCommand.SafeId(Path.GetFileNameWithoutExtension(files[0])) + ".dll");
        var engine = new ForthEngine(TextWriter.Null, TextReader.Null);
        try
        {
            foreach (var f in files) engine.IncludeFile(f);
            engine.Build(new BuildOptions { OutputPath = dll, EntryWord = entry, Executable = true, Optimize = true });
        }
        catch (ForthException ex)
        {
            Console.Error.WriteLine($"build failed: error {ex.Code}: {ex.Message}");
            return ModeResult.Skipped(mode, "build failed: " + ex.Message);
        }
        return RunProcess(mode, DotnetHost(), [dll]);
    }

    /// <summary>Builds a native executable with <c>forth build --native</c> and runs it.</summary>
    private static ModeResult RunNative(List<string> files, string entry, string? rid, string work)
    {
        string mode = Modes[3];
        Heading(mode, "compiled to machine code with .NET Native AOT");
        string dir = Path.Combine(work, "native");
        Directory.CreateDirectory(dir);
        string name = BuildCommand.SafeId(Path.GetFileNameWithoutExtension(files[0]));
        var args = new List<string>(files) { "--native", "--entry", entry, "-o", Path.Combine(dir, name) };
        if (rid != null) args.AddRange(["-r", rid]);
        if (BuildCommand.Run([.. args]) != 0)
            return ModeResult.Skipped(mode, "the native build failed (see above; it needs the .NET SDK and a C linker)");
        string exe = Path.Combine(dir, name + (OperatingSystem.IsWindows() ? ".exe" : ""));
        return RunProcess(mode, exe, []);
    }

    private static ModeResult RunProcess(string mode, string program, string[] args)
    {
        var psi = new ProcessStartInfo(program, args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        var captured = new StringBuilder();
        var sw = Stopwatch.StartNew();
        Process p;
        try
        {
            p = Process.Start(psi) ?? throw new Win32Exception();
        }
        catch (Win32Exception)
        {
            Console.Error.WriteLine($"could not start {program}");
            return ModeResult.Skipped(mode, $"could not start {Path.GetFileName(program)}");
        }
        using (p)
        {
            p.StandardInput.Close();
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) Console.Error.WriteLine(e.Data); };
            p.BeginErrorReadLine();
            string? line;
            while ((line = p.StandardOutput.ReadLine()) != null)
            {
                Console.WriteLine(line);
                captured.AppendLine(line);
            }
            p.WaitForExit();
            sw.Stop();
            bool ok = p.ExitCode == 0;
            return new ModeResult(mode, ok, captured.ToString(), sw.Elapsed, ok ? null : $"exit code {p.ExitCode}");
        }
    }

    /// <summary>The dotnet command: the one running us if we run under it, otherwise the one on PATH.</summary>
    internal static string DotnetHost()
    {
        if (Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host)) return host;
        string? self = Environment.ProcessPath;
        if (self != null && Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return self;
        return "dotnet";
    }

    // =====================================================================
    // The table
    // =====================================================================

    /// <summary>The "label  N ms" lines in a program's output, in order.</summary>
    internal static List<(string Label, double Ms)> Timings(string output)
    {
        var list = new List<(string, double)>();
        foreach (var line in output.Split('\n'))
        {
            var m = TimingLine().Match(line.TrimEnd('\r'));
            if (m.Success) list.Add((m.Groups["label"].Value.Trim(), double.Parse(m.Groups["ms"].Value, System.Globalization.CultureInfo.InvariantCulture)));
        }
        return list;
    }

    /// <summary>Lines up the timings of each mode; the last column compares interpreted with native (or the fastest).</summary>
    internal static string Table(IReadOnlyList<ModeResult> results)
    {
        var timings = results.Select(r => r.Ok ? Timings(r.Output) : []).ToList();
        var labels = new List<string>();
        foreach (var t in timings)
            foreach (var (label, _) in t)
                if (!labels.Contains(label)) labels.Add(label);

        var rows = new List<string[]>();
        var header = new List<string> { "" };
        header.AddRange(results.Select(r => r.Mode));
        header.Add("Speed-up");
        rows.Add([.. header]);

        foreach (var label in labels)
        {
            var row = new List<string> { label };
            var values = timings.Select(t => t.Where(x => x.Label == label).Select(x => (double?)x.Ms).FirstOrDefault()).ToList();
            row.AddRange(values.Select(v => v is { } ms ? $"{ms:0} ms" : "-"));
            row.Add(SpeedUp(values));
            rows.Add([.. row]);
        }

        var total = new List<string> { "whole run*" };
        total.AddRange(results.Select(r => r.Ok && r.Elapsed > TimeSpan.Zero ? $"{r.Elapsed.TotalMilliseconds:0} ms" : "-"));
        total.Add(SpeedUp(results.Select(r => r.Ok && r.Elapsed > TimeSpan.Zero ? (double?)r.Elapsed.TotalMilliseconds : null).ToList()));
        rows.Add([.. total]);

        int cols = rows[0].Length;
        var widths = Enumerable.Range(0, cols).Select(c => rows.Max(r => r[c].Length)).ToArray();
        var sb = new StringBuilder();
        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (c > 0) sb.Append("  ");
                sb.Append(c == 0 ? rows[r][c].PadRight(widths[c]) : rows[r][c].PadLeft(widths[c]));
            }
            sb.AppendLine();
            if (r == 0) sb.AppendLine(new string('-', widths.Sum() + 2 * (cols - 1)));
        }
        sb.AppendLine();
        sb.AppendLine("Speed-up: how many times faster the fastest way was than the interpreter.");
        sb.AppendLine("* whole run: the entry word only for the first two; the whole process (including");
        sb.AppendLine("  start-up) for the last two.");
        foreach (var r in results.Where(r => r.Note != null)) sb.AppendLine($"{r.Mode}: {r.Note}");
        return sb.ToString().TrimEnd();
    }

    private static string SpeedUp(List<double?> values)
    {
        if (values.Count == 0 || values[0] is not { } interp) return "";
        double best = values.Skip(1).Where(v => v is > 0).Select(v => v!.Value).DefaultIfEmpty(0).Min();
        return best > 0 ? $"{interp / best:0.0}x" : "";
    }

    /// <summary>Writes to the console and keeps a copy.</summary>
    private sealed class TeeWriter(TextWriter inner) : TextWriter
    {
        private readonly StringBuilder _copy = new();

        public override Encoding Encoding => inner.Encoding;

        public string Captured => _copy.ToString();

        public override void Write(char value)
        {
            inner.Write(value);
            _copy.Append(value);
        }

        public override void Write(string? value)
        {
            inner.Write(value);
            _copy.Append(value);
        }

        public override void Flush() => inner.Flush();
    }
}

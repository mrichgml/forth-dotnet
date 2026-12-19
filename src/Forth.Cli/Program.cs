using Forth.Engine;
using Forth.Runtime;

namespace Forth.Cli;

/// <summary>The <c>forth</c> command: an interactive REPL and a file runner.</summary>
public static class Program
{
    private const string Usage = """
        Usage:
          forth                     Start the interactive REPL
          forth <file.fs> [...]     Run source files, then exit
          forth run <file.fs> [...] Same as above
          forth -i <file.fs> [...]  Run source files, then start the REPL
          forth -e "<forth code>"   Evaluate code, then exit
          forth --interpret ...     Run without compiling words to IL (slower; to compare)
          forth build <file.fs> [...] [options]
                                    Compile to a .NET assembly. Options:
                                      -o <path>       output (default: <first file>.dll)
                                      --exe           make a runnable program (dotnet app.dll)
                                      --native        make a native executable (Native AOT)
                                      --native-lib    make a native shared library of the EXPORTed
                                                      words, with a C header (Native AOT)
                                      --entry <word>  word to run at start-up (default: MAIN)
                                      -r <rid>        native target, e.g. win-x64 (default: this machine)
                                      --no-optimize   turn off the virtual-stack optimiser
          forth compare <file.fs> [...] [--entry <word>] [--no-native]
                                    Run MAIN interpreted, as IL in memory, as a saved IL
                                    assembly and as a native executable, and show the
                                    "<name> <n> ms" lines it prints side by side
          forth --help              Show this help
        """;

    public static int Main(string[] args)
    {
        // Forth programs recurse on the .NET stack, so give the interpreter a large one.
        int exitCode = 0;
        var thread = new Thread(() => exitCode = Run(args), 256 * 1024 * 1024);
        // Windows Forms and WPF programs (and their file dialogs) need a single-threaded apartment.
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return exitCode;
    }

    private static int Run(string[] args)
    {
        if (args.Length > 0 && args[0] == "build") return BuildCommand.Run(args[1..]);
        if (args.Length > 0 && args[0] == "compare") return CompareCommand.Run(args[1..]);

        var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = false };
        var engine = new ForthEngine(output, Console.In);
        bool interactive = args.Length == 0;
        var files = new List<string>();
        var snippets = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-h" or "--help":
                    Console.WriteLine(Usage);
                    return 0;
                case "-i":
                    interactive = true;
                    break;
                case "--interpret":
                    engine.Interpreted = true;
                    interactive |= args.Length == 1;
                    break;
                case "-e" when i + 1 < args.Length:
                    snippets.Add(args[++i]);
                    break;
                case "run" when i == 0:
                    break;
                default:
                    files.Add(args[i]);
                    break;
            }
        }

        try
        {
            foreach (var f in files)
            {
                if (!TryRun(engine, () => engine.IncludeFile(f), output)) return 1;
            }
            foreach (var s in snippets)
            {
                if (!TryRun(engine, () => engine.EvaluateText(s, "<command line>"), output)) return 1;
            }
            if (interactive) Repl(engine, output);
        }
        catch (ForthByeException)
        {
        }
        finally
        {
            output.Flush();
        }
        return 0;
    }

    private static bool TryRun(ForthEngine engine, Action action, TextWriter output)
    {
        try
        {
            action();
            return true;
        }
        catch (ForthException ex)
        {
            ReportError(engine, ex, output);
            return false;
        }
    }

    private static void ReportError(ForthEngine engine, ForthException ex, TextWriter output)
    {
        output.Flush();
        var err = Console.Error;
        err.WriteLine();
        if (engine.ErrorLocation != null) err.Write($"{engine.ErrorLocation}: ");
        err.WriteLine($"error {ex.Code}: {ex.Message}");
        if (!string.IsNullOrWhiteSpace(engine.ErrorLine)) err.WriteLine($"  {engine.ErrorLine.Trim()}");
    }

    private static void Repl(ForthEngine engine, TextWriter output)
    {
        output.WriteLine("Forth for .NET. Type BYE to exit, HELP <word> for help, WORDS to list words.");
        output.Flush();
        while (true)
        {
            string? line = Console.ReadLine();
            if (line == null) break;
            try
            {
                engine.InterpretLine(line);
                output.WriteLine(engine.IsCompiling ? " compiled" : " ok");
            }
            catch (ForthException ex) when (ex.Code == ForthError.Infeasible)
            {
                // A guard failed and no choice was left: answer "ko", as RVM-Forth does.
                output.WriteLine(" ko");
            }
            catch (ForthException ex)
            {
                ReportError(engine, ex, output);
            }
            output.Flush();
        }
    }
}

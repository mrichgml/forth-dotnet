using System.Diagnostics;
using System.Text;

namespace Forth.Ai;

/// <summary>How to start an agent process after looking the command up on PATH.</summary>
/// <param name="FileName">The executable to start, such as <c>cmd.exe</c> or a full path.</param>
/// <param name="Arguments">The argument string passed to that executable.</param>
/// <param name="ResolvedPath">The file that was found for the user's command.</param>
/// <param name="UsesNpx">True when the command is npx, which may download a program.</param>
public sealed record AgentLaunch(string FileName, string Arguments, string ResolvedPath, bool UsesNpx);

/// <summary>Finds agent commands, including Windows <c>.cmd</c> files that <see cref="Process.Start(string)"/> cannot run by name.</summary>
public static class AgentCommand
{
    /// <summary>Looks up <paramref name="command"/> using PATH and PATHEXT.</summary>
    public static AgentLaunch Resolve(string command, string arguments, string? pathEnv = null, string? pathExt = null, bool? windows = null)
    {
        if (string.IsNullOrWhiteSpace(command))
            throw new ArgumentException("Enter the agent command.");

        bool win = windows ?? OperatingSystem.IsWindows();
        string? found = Find(command.Trim(), pathEnv, pathExt, win);
        if (found == null)
            throw new FileNotFoundException(MissingMessage(command.Trim()), command.Trim());

        bool npx = IsNpx(command) || IsNpx(found);
        string args = arguments ?? "";
        if (win && IsBatch(found))
        {
            string comspec = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            string inner = QuoteWindows(found) + (args.Length > 0 ? " " + args : "");
            return new AgentLaunch(comspec, "/d /s /c \"" + inner + "\"", found, npx);
        }

        return new AgentLaunch(found, args, found, npx);
    }

    /// <summary>The file PATH would run for <paramref name="command"/>, or null.</summary>
    public static string? Find(string command, string? pathEnv = null, string? pathExt = null, bool? windows = null)
    {
        bool win = windows ?? OperatingSystem.IsWindows();
        if (command.Contains(Path.DirectorySeparatorChar) || command.Contains(Path.AltDirectorySeparatorChar) || Path.IsPathRooted(command))
            return File.Exists(command) ? ExistingPath(command) : ProbeExtensions(command, pathExt, win);

        string path = pathEnv ?? Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(dir.Trim().Trim('"'), command);
            if (File.Exists(candidate) && (!win || Path.HasExtension(candidate)))
                return ExistingPath(candidate);
            string? withExt = ProbeExtensions(candidate, pathExt, win);
            if (withExt != null) return withExt;
        }
        return ProbeExtensions(command, pathExt, win);
    }

    /// <summary>What to install when the command is missing. The IDE never installs it.</summary>
    public static string MissingMessage(string command)
    {
        string name = Path.GetFileNameWithoutExtension(command);
        if (name.Equals("cursor-agent", StringComparison.OrdinalIgnoreCase))
            return "cursor-agent was not found. Install the Cursor agent and make sure cursor-agent is on PATH.";
        if (name.Equals("grok", StringComparison.OrdinalIgnoreCase))
            return "grok was not found. Install Grok Build and make sure grok is on PATH.";
        if (IsNpx(command))
            return "npx was not found. Install Node.js" + (command.Contains("claude", StringComparison.OrdinalIgnoreCase) ? " 22 or later" : "") + " and make sure npx is on PATH.";
        if (name.Equals("npx", StringComparison.OrdinalIgnoreCase))
            return "npx was not found. Install Node.js and make sure npx is on PATH.";
        return $"{command} was not found. Install that agent and make sure the command is on PATH.";
    }

    /// <summary>True when this command is npx.</summary>
    public static bool IsNpx(string command)
    {
        string name = Path.GetFileNameWithoutExtension(command.Trim().Trim('"'));
        return name.Equals("npx", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Starts the agent with redirected UTF-8 stdin, stdout and stderr.</summary>
    public static Process Start(AgentLaunch launch, string workingDirectory, IReadOnlyDictionary<string, string>? extraEnv = null)
    {
        var start = new ProcessStartInfo
        {
            FileName = launch.FileName,
            Arguments = launch.Arguments,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            CreateNoWindow = true,
        };
        if (extraEnv != null)
            foreach (var (key, value) in extraEnv)
                start.Environment[key] = value;
        return Process.Start(start) ?? throw new InvalidOperationException("The agent process did not start.");
    }

    /// <summary>Splits a user argument string, honouring quotes.</summary>
    public static string[] SplitArguments(string arguments)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(arguments)) return [];
        var sb = new StringBuilder();
        bool quote = false;
        foreach (char c in arguments)
        {
            if (c == '"') { quote = !quote; continue; }
            if (char.IsWhiteSpace(c) && !quote)
            {
                if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
                continue;
            }
            sb.Append(c);
        }
        if (sb.Length > 0) list.Add(sb.ToString());
        return [.. list];
    }

    private static string? ProbeExtensions(string candidate, string? pathExt, bool windows)
    {
        if (!windows) return File.Exists(candidate) ? ExistingPath(candidate) : null;
        string ext = pathExt ?? Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD";
        foreach (string e in ext.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string suffix in new[] { e, e.ToLowerInvariant(), e.ToUpperInvariant() }.Distinct(StringComparer.Ordinal))
            {
                string path = candidate.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? candidate : candidate + suffix;
                if (File.Exists(path)) return ExistingPath(path);
            }
        }
        return File.Exists(candidate) ? ExistingPath(candidate) : null;
    }

    /// <summary>The path with the file name as it is stored, so Windows PATHEXT casing is not kept.</summary>
    private static string ExistingPath(string path)
    {
        string full = Path.GetFullPath(path);
        try
        {
            string? dir = Path.GetDirectoryName(full);
            string name = Path.GetFileName(full);
            if (dir != null && name.Length > 0)
            {
                foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    if (string.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase))
                        return entry;
                }
            }
        }
        catch (Exception) { }
        return full;
    }

    private static bool IsBatch(string path) =>
        path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

    /// <summary>Quotes a Windows argument so cmd.exe sees one token.</summary>
    public static string QuoteWindows(string value)
    {
        if (value.Length > 0 && value.IndexOfAny([' ', '\t', '"']) < 0) return value;
        return "\"" + value.Replace("\"", "\\\"") + "\"";
    }
}

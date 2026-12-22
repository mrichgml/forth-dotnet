using System.Diagnostics;
using System.Text;

namespace Forth.Ide;

/// <summary>The result of running Forth in a separate process.</summary>
/// <param name="Output">Combined standard output and error, at most <see cref="ForthToolRunner.MaxChars"/> characters.</param>
/// <param name="ExitCode">The process exit code, or -1 if it was stopped or could not start.</param>
/// <param name="TimedOut">True when the 10 second limit killed the process.</param>
public sealed record ForthToolResult(string Output, int ExitCode, bool TimedOut);

/// <summary>
/// Runs a piece of Forth with the forth command in its own process, so the IDE engine
/// is not touched. Does not use the shared <see cref="BuildRunner"/> instance.
/// </summary>
public static class ForthToolRunner
{
    /// <summary>Longest combined output returned to the model.</summary>
    public const int MaxChars = 20_000;

    /// <summary>How long a run may take before the process tree is killed.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Writes <paramref name="code"/> to a temporary file, runs it, and deletes the file.</summary>
    public static async Task<ForthToolResult> RunAsync(string code, string workingDirectory, CancellationToken cancellationToken)
    {
        string folder = Directory.Exists(workingDirectory) ? workingDirectory : Path.GetTempPath();
        // Prefer the working folder so INCLUDE looks beside the file, then fall back to temp.
        string file = Path.Combine(folder, "forth-chat-" + Guid.NewGuid().ToString("n") + ".fs");
        try
        {
            await File.WriteAllTextAsync(file, code, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            file = Path.Combine(Path.GetTempPath(), "forth-chat-" + Guid.NewGuid().ToString("n") + ".fs");
            await File.WriteAllTextAsync(file, code, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var (exe, prefix) = BuildRunner.LocateForth();
            var start = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = folder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (string arg in prefix) start.ArgumentList.Add(arg);
            start.ArgumentList.Add(file);

            using var process = new Process { StartInfo = start };
            try
            {
                process.Start();
            }
            catch (Exception ex)
            {
                return new ForthToolResult("Could not start forth: " + ex.Message, -1, false);
            }

            process.StandardInput.Close();

            var output = new StringBuilder();
            var stdout = ReadCappedAsync(process.StandardOutput, output);
            var stderr = ReadCappedAsync(process.StandardError, output);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Timeout);
            bool timedOut = false;
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                timedOut = !cancellationToken.IsCancellationRequested;
                Kill(process);
                try { await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false); } catch (Exception) { }
            }

            try { await Task.WhenAll(stdout, stderr).ConfigureAwait(false); } catch (Exception) { }

            if (cancellationToken.IsCancellationRequested)
                cancellationToken.ThrowIfCancellationRequested();

            string text = output.ToString();
            if (timedOut)
            {
                const string note = "Stopped after 10 seconds.";
                if (text.Length + note.Length + 1 > MaxChars)
                    text = text[..Math.Max(0, MaxChars - note.Length - 1)];
                text = text.Length == 0 ? note : text + "\n" + note;
            }
            else if (text.Length > MaxChars)
            {
                text = text[..MaxChars];
            }

            int exit = timedOut ? -1 : process.ExitCode;
            return new ForthToolResult(text, exit, timedOut);
        }
        finally
        {
            try { File.Delete(file); } catch (Exception) { }
        }
    }

    private static async Task ReadCappedAsync(StreamReader reader, StringBuilder output)
    {
        char[] buf = new char[1024];
        try
        {
            while (true)
            {
                int n = await reader.ReadAsync(buf).ConfigureAwait(false);
                if (n == 0) return;
                lock (output)
                {
                    if (output.Length < MaxChars)
                        output.Append(buf, 0, Math.Min(n, MaxChars - output.Length));
                }
                // Keep draining so the process cannot block on a full pipe after the cap.
            }
        }
        catch (Exception) { }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception) { }
    }
}

using System.ComponentModel;
using System.Diagnostics;

namespace Forth.Ide;

/// <summary>
/// Runs <c>forth build</c>, <c>forth compare</c> and built programs as separate processes,
/// so a build (which runs the file's top-level code) can never hang or crash the IDE,
/// and can always be cancelled. Output arrives line by line on <see cref="Output"/>,
/// on a background thread.
/// </summary>
public sealed class BuildRunner
{
    private Process? _process;

    /// <summary>One line of output; <c>IsError</c> is true for the error stream.</summary>
    public event Action<string, bool>? Output;

    public bool IsRunning => _process != null;

    /// <summary>Raised (on a background thread or the caller's) when a run starts or ends.</summary>
    public event Action? RunningChanged;

    /// <summary>
    /// How to start the forth command: the forth executable beside the IDE (the
    /// downloads and the installer put them together), else forth.dll beside the IDE
    /// run with dotnet (the IDE references the forth project, so it is always there in
    /// a development build and in the dotnet tool), else forth on the PATH.
    /// </summary>
    public static (string File, string[] Prefix) LocateForth()
    {
        string dir = AppContext.BaseDirectory;
        string exe = Path.Combine(dir, OperatingSystem.IsWindows() ? "forth.exe" : "forth");
        if (File.Exists(exe)) return (exe, []);
        string dll = Path.Combine(dir, "forth.dll");
        if (File.Exists(dll)) return (DotnetHost(), [dll]);
        return ("forth", []);
    }

    /// <summary>The dotnet command: the one running the IDE, if it runs under dotnet, else the one on PATH.</summary>
    public static string DotnetHost()
    {
        if (Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host)) return host;
        string? self = Environment.ProcessPath;
        if (self != null && Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return self;
        return "dotnet";
    }

    /// <summary>Runs the forth command with <paramref name="args"/>; returns its exit code.</summary>
    public Task<int> RunForthAsync(IEnumerable<string> args, string workingDirectory)
    {
        var (file, prefix) = LocateForth();
        return RunAsync(file, [.. prefix, .. args], workingDirectory);
    }

    /// <summary>Runs any program; returns its exit code, or -1 if it could not be started.</summary>
    public async Task<int> RunAsync(string file, IReadOnlyList<string> args, string workingDirectory)
    {
        if (_process != null) throw new InvalidOperationException("A build is already running.");
        var psi = new ProcessStartInfo(file, args)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) Output?.Invoke(e.Data, false); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Output?.Invoke(e.Data, true); };
        try
        {
            p.Start();
        }
        catch (Win32Exception ex)
        {
            p.Dispose();
            Output?.Invoke($"Could not start {file}: {ex.Message}", true);
            return -1;
        }
        _process = p;
        RunningChanged?.Invoke();
        try
        {
            p.StandardInput.Close();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            await p.WaitForExitAsync();
            // WaitForExitAsync waits for the output to be read too.
            return p.ExitCode;
        }
        finally
        {
            _process = null;
            p.Dispose();
            RunningChanged?.Invoke();
        }
    }

    /// <summary>Stops the running build or program, and anything it started.</summary>
    public void Cancel()
    {
        try
        {
            _process?.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (Win32Exception)
        {
        }
    }
}

using System.Diagnostics;
using System.Text;

namespace Forth.Ai;

/// <summary>
/// Linux secret-tool (libsecret). The key is written on standard input so other
/// programs cannot see it in the process arguments.
/// </summary>
public sealed class LinuxSecretStore : ISecretStore
{
    /// <inheritdoc />
    public bool PersistsAfterClose => true;

    /// <summary>True when <c>secret-tool</c> is on the PATH.</summary>
    public static bool IsAvailable()
    {
        try
        {
            var psi = StartInfo(["--help"]);
            using var p = Process.Start(psi);
            if (p == null) return false;
            if (!p.WaitForExit(3000))
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception) { }
                return false;
            }
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public string? Get(string name)
    {
        var (exit, stdout, _) = Run(["lookup", "name", name], stdin: null);
        if (exit != 0) return null;
        return stdout.TrimEnd('\n', '\r');
    }

    /// <inheritdoc />
    public void Set(string name, string secret)
    {
        var (exit, _, stderr) = Run(["store", "--label", name, "name", name], stdin: secret);
        if (exit != 0)
            throw new InvalidOperationException("Could not save the key with secret-tool.");
        _ = stderr;
    }

    /// <inheritdoc />
    public void Delete(string name) => Run(["clear", "name", name], stdin: null);

    private static (int Exit, string Stdout, string Stderr) Run(string[] args, string? stdin)
    {
        var psi = StartInfo(args);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start secret-tool.");
        if (stdin != null)
        {
            p.StandardInput.Write(stdin);
            p.StandardInput.Close();
        }
        string stdout = p.StandardOutput.ReadToEnd();
        string stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, stdout, stderr);
    }

    private static ProcessStartInfo StartInfo(string[] args)
    {
        var psi = new ProcessStartInfo("secret-tool")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return psi;
    }
}

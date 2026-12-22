namespace Forth.Ai;

/// <summary>Keeps agent file access inside the session working folder, after resolving .. and links.</summary>
public static class WorkspacePath
{
    /// <summary>
    /// Returns the resolved absolute path when <paramref name="path"/> is inside
    /// <paramref name="workingFolder"/>. Throws <see cref="UnauthorizedAccessException"/> otherwise.
    /// </summary>
    public static string ResolveInside(string workingFolder, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("The path is empty.");
        if (!Path.IsPathRooted(path))
            throw new ArgumentException("ACP file paths must be absolute.");

        string root = ResolveExisting(Path.GetFullPath(workingFolder));
        string full = Path.GetFullPath(path);
        string resolved = ResolveMaybeMissing(full);
        if (!IsInside(root, resolved))
            throw new UnauthorizedAccessException("That path is outside the working folder.");
        return resolved;
    }

    /// <summary>True when <paramref name="path"/> is the folder or a file under it.</summary>
    public static bool IsInside(string workingFolder, string path)
    {
        string root = TrimSlash(Path.GetFullPath(workingFolder));
        string full = TrimSlash(Path.GetFullPath(path));
        var cmp = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return full.Equals(root, cmp) || full.StartsWith(root + Path.DirectorySeparatorChar, cmp);
    }

    private static string ResolveMaybeMissing(string full)
    {
        if (File.Exists(full) || Directory.Exists(full))
            return ResolveExisting(full);

        string? parent = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(parent)) return full;
        string resolvedParent = Directory.Exists(parent) ? ResolveExisting(parent) : ResolveMaybeMissing(parent);
        return Path.Combine(resolvedParent, Path.GetFileName(full));
    }

    private static string ResolveExisting(string full)
    {
        try
        {
            var info = File.Exists(full) ? (FileSystemInfo)new FileInfo(full) : new DirectoryInfo(full);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return target?.FullName ?? info.FullName;
        }
        catch (IOException)
        {
            return full;
        }
    }

    private static string TrimSlash(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}

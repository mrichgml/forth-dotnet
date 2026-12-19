using System.Text.Json;

namespace Forth.Ide;

/// <summary>
/// The IDE's settings, kept between runs in settings.json in the user's application-data
/// folder (on Windows %APPDATA%\Forth for .NET). Set FORTH_IDE_SETTINGS to use another file.
/// </summary>
public sealed class IdeSettings
{
    /// <summary>
    /// Where builds go. Empty: a build folder beside each source file. Otherwise this
    /// folder, with one subfolder per program (for example C:\Forth\builds\benchmark\il).
    /// </summary>
    public string? BuildFolder { get; set; }

    /// <summary>The folder Open and Save As start in. Empty: Documents\Forth.</summary>
    public string? ProjectsFolder { get; set; }

    /// <summary>The settings file.</summary>
    public static string FilePath =>
        Environment.GetEnvironmentVariable("FORTH_IDE_SETTINGS") is { Length: > 0 } p ? p
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Forth for .NET", "settings.json");

    /// <summary>Documents\Forth: where Open and Save As start when no folder is set.</summary>
    public static string DefaultProjectsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) is { Length: > 0 } d ? d : Path.GetTempPath(), "Forth");

    /// <summary>The folder Open and Save As start in.</summary>
    public string EffectiveProjectsFolder => string.IsNullOrWhiteSpace(ProjectsFolder) ? DefaultProjectsFolder : ProjectsFolder;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Reads the settings file; defaults if it is missing or unreadable.</summary>
    public static IdeSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<IdeSettings>(File.ReadAllText(FilePath), Json) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return new IdeSettings();
    }

    /// <summary>Writes the settings file.</summary>
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }
}

using System.Text.Json;
using Forth.Ai;

namespace Forth.Ide;

/// <summary>A saved AI provider. The key is not stored here.</summary>
public sealed class SavedAiProvider
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public AiProviderKind Kind { get; set; }
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";

    /// <summary>The program that starts a coding agent. Empty for model providers.</summary>
    public string Command { get; set; } = "";

    /// <summary>The arguments for <see cref="Command"/>.</summary>
    public string Arguments { get; set; } = "";

    /// <summary>The library record for this saved provider.</summary>
    public AiProvider ToProvider() => new(Id, Name, Kind, BaseUrl, Model);

    /// <summary>Copies a library provider into settings.</summary>
    public static SavedAiProvider From(AiProvider p) => new()
    {
        Id = p.Id, Name = p.Name, Kind = p.Kind, BaseUrl = p.BaseUrl, Model = p.Model,
    };

    /// <summary>Copies an ACP agent preset into settings.</summary>
    public static SavedAiProvider From(AcpPreset p) => new()
    {
        Id = p.Id, Name = p.Name, Kind = AiProviderKind.Agent, Command = p.Command, Arguments = p.Arguments,
    };
}

/// <summary>
/// The IDE's settings, kept between runs in settings.json in the user's application-data
/// folder (on Windows %APPDATA%\Forth for .NET). Set FORTH_IDE_SETTINGS to use another file.
/// API keys are never written here.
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

    /// <summary>True when the AI chat panel was open last time.</summary>
    public bool ChatOpen { get; set; }

    /// <summary>The providers the user has added. Empty until they add one.</summary>
    public List<SavedAiProvider> AiProviders { get; set; } = [];

    /// <summary>The provider selected in the chat panel.</summary>
    public string? SelectedAiProviderId { get; set; }

    /// <summary>Null on an old settings file: treat as ticked.</summary>
    public bool? ChatSendFile { get; set; }

    public bool ChatSendSelection { get; set; }
    public bool ChatSendError { get; set; }
    public bool ChatSendStacks { get; set; }
    public bool ChatSendWords { get; set; }

    /// <summary>Provider ids that have already shown the privacy line.</summary>
    public List<string> ChatPrivacySeen { get; set; } = [];

    /// <summary>True after the user agreed that the first npx run may download a program.</summary>
    public bool NpxDownloadAccepted { get; set; }

    /// <summary>Current file is sent unless the user unticked it.</summary>
    public bool EffectiveChatSendFile => ChatSendFile ?? true;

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
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<IdeSettings>(File.ReadAllText(FilePath), Json) ?? new();
                s.AiProviders ??= [];
                s.ChatPrivacySeen ??= [];
                return s;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return new IdeSettings();
    }

    /// <summary>Writes the settings file. Keys are not part of this object.</summary>
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }
}

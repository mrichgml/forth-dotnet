using System.Text.Json.Nodes;

namespace Forth.Ai;

/// <summary>A permission choice the agent offered.</summary>
/// <param name="OptionId">The id to send back if the user picks this option.</param>
/// <param name="Name">The label to show.</param>
/// <param name="Kind">allow_once, reject_once, and similar.</param>
public sealed record AcpPermissionOption(string OptionId, string Name, string Kind);

/// <summary>What the IDE must do when an agent asks to read, write, or get permission.</summary>
public interface IAcpHost
{
    /// <summary>The session working folder. Paths outside it are refused.</summary>
    string WorkingFolder { get; }

    /// <summary>Reads a file, using the open tab's text when that file is open.</summary>
    Task<string> ReadTextFileAsync(string path, int? line, int? limit, CancellationToken cancellationToken);

    /// <summary>
    /// Asks the user, then writes the file. Returns false when the user rejects the write.
    /// </summary>
    Task<bool> WriteTextFileAsync(string path, string content, CancellationToken cancellationToken);

    /// <summary>
    /// Shows the agent's permission options and waits. Returns the chosen option id,
    /// or null when the request was cancelled.
    /// </summary>
    Task<string?> RequestPermissionAsync(string title, string detail, IReadOnlyList<AcpPermissionOption> options, CancellationToken cancellationToken);

    /// <summary>A session update from the agent. Unknown types are ignored by the client before this is called.</summary>
    void OnSessionUpdate(JsonObject update);
}

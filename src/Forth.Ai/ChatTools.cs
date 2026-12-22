using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Forth.Ai;

/// <summary>The tools API models may call. Declarations only: the IDE invokes them after checking arguments.</summary>
public static class ChatTools
{
    /// <summary>How many tool rounds one question may take.</summary>
    public const int MaxRounds = 10;

    /// <summary>Looks up a word in the dictionary snapshot.</summary>
    public const string FindWord = "find_word";

    /// <summary>Reads the open tab, only while Current file is ticked.</summary>
    public const string ReadCurrentFile = "read_current_file";

    /// <summary>Reads the last error, only while Last error is ticked.</summary>
    public const string GetLastError = "get_last_error";

    /// <summary>Reads the stack snapshots, only while Stacks is ticked.</summary>
    public const string GetStacks = "get_stacks";

    /// <summary>Runs Forth in a separate process, after the user approves.</summary>
    public const string RunForth = "run_forth";

    /// <summary>The declarations sent with each model request.</summary>
    public static IList<AITool> Declarations { get; } =
    [
        Decl(FindWord, "Look up a Forth word: stack effect, description and source location.",
            """{"type":"object","properties":{"name":{"type":"string","description":"The word to look up"}},"required":["name"]}"""),
        Decl(ReadCurrentFile, "Read the text of the open editor tab, including unsaved changes. Only works while Current file is ticked.",
            """{"type":"object","properties":{}}"""),
        Decl(GetLastError, "Read the last failed run. Only works while Last error is ticked.",
            """{"type":"object","properties":{}}"""),
        Decl(GetStacks, "Read the data, float and return stacks from the last snapshot. Only works while Stacks is ticked.",
            """{"type":"object","properties":{}}"""),
        Decl(RunForth, "Run a piece of Forth in a separate process and return its output, errors and exit code. The user must approve each run.",
            """{"type":"object","properties":{"code":{"type":"string","description":"The Forth source to run"}},"required":["code"]}"""),
    ];

    /// <summary>Reads a required string argument. Returns an error message when it is missing or not a string.</summary>
    public static string? RequireString(IDictionary<string, object?>? arguments, string name, out string value)
    {
        value = "";
        if (arguments == null || !arguments.TryGetValue(name, out var raw) || raw == null)
            return $"Missing argument '{name}'.";
        if (raw is JsonElement el)
        {
            if (el.ValueKind != JsonValueKind.String) return $"Argument '{name}' must be a string.";
            value = el.GetString() ?? "";
        }
        else if (raw is string s) value = s;
        else return $"Argument '{name}' must be a string.";
        if (string.IsNullOrWhiteSpace(value)) return $"Argument '{name}' is empty.";
        return null;
    }

    private static AITool Decl(string name, string description, string schema) =>
        AIFunctionFactory.CreateDeclaration(name, description, JsonDocument.Parse(schema).RootElement.Clone());
}

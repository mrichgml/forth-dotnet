namespace Forth.Ai;

/// <summary>A coding agent the chat panel can start over ACP.</summary>
/// <param name="Id">A stable id, such as <c>cursor</c>.</param>
/// <param name="Name">The name shown to the user.</param>
/// <param name="Command">The program to run.</param>
/// <param name="Arguments">The arguments, editable by the user.</param>
/// <param name="NeedsNode">True when the command is npx and Node.js must be installed.</param>
/// <param name="NeedsNode22">True when Node.js 22 or later is needed.</param>
/// <param name="UsesAnthropicKey">True when the IDE should pass ANTHROPIC_API_KEY to this process only.</param>
/// <param name="LoginHint">The agent's own login command, for the sign-in message.</param>
public sealed record AcpPreset(
    string Id,
    string Name,
    string Command,
    string Arguments,
    bool NeedsNode,
    bool NeedsNode22,
    bool UsesAnthropicKey,
    string LoginHint)
{
    /// <summary>Cursor agent over ACP.</summary>
    public static AcpPreset Cursor { get; } = new("cursor", "Cursor", "cursor-agent", "acp", false, false, false, "cursor-agent login");

    /// <summary>Grok Build, the new name for Cursor, over stdio.</summary>
    public static AcpPreset Grok { get; } = new("grok", "Grok Build", "grok", "agent stdio", false, false, false, "grok login");

    /// <summary>Claude Agent through the ACP adapter. Not Claude Code, and not Claude.ai login.</summary>
    public static AcpPreset ClaudeAgent { get; } = new("claude-agent", "Claude Agent", "npx", "-y @agentclientprotocol/claude-agent-acp", true, true, true, "");

    /// <summary>Codex through the ACP adapter.</summary>
    public static AcpPreset Codex { get; } = new("codex", "Codex", "npx", "-y @agentclientprotocol/codex-acp", true, false, false, "the Codex login command");

    /// <summary>Gemini CLI in ACP mode.</summary>
    public static AcpPreset Gemini { get; } = new("gemini", "Gemini CLI", "npx", "-y @google/gemini-cli --acp", true, false, false, "the Gemini CLI login command");

    /// <summary>Any other ACP agent. Command and arguments are left empty.</summary>
    public static AcpPreset Custom { get; } = new("custom-agent", "Custom agent", "", "", false, false, false, "the agent's own login command");

    /// <summary>The built-in agent presets, in the order the IDE should offer them.</summary>
    public static IReadOnlyList<AcpPreset> All { get; } = [Cursor, Grok, ClaudeAgent, Codex, Gemini, Custom];
}

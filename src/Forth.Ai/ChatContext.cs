using System.Text;

namespace Forth.Ai;

/// <summary>A word the user defined, with its stack comment when known.</summary>
/// <param name="Name">The word's name.</param>
/// <param name="Effect">The stack comment, such as <c>( n -- n*n )</c>.</param>
public sealed record ChatWord(string Name, string? Effect);

/// <summary>IDE state that can be sent with a question. The UI decides which parts are ticked.</summary>
/// <param name="FileName">The current file's name, or null for an untitled tab.</param>
/// <param name="FileText">The current file's text.</param>
/// <param name="CaretIndex">0-based caret offset in <paramref name="FileText"/>, used when the file is cut.</param>
/// <param name="Selection">The selected text.</param>
/// <param name="SelectionStartLine">1-based line of the first selected line.</param>
/// <param name="LastError">The last error message.</param>
/// <param name="ErrorLocation">file:line of the last error.</param>
/// <param name="DataStack">Data stack, top first, as the stack viewer shows it.</param>
/// <param name="FloatStack">Float stack, top first.</param>
/// <param name="ReturnStack">Return stack, top first.</param>
/// <param name="UserWords">The user's own words and their stack effects.</param>
public sealed record ChatContext(
    string? FileName,
    string? FileText,
    int CaretIndex,
    string? Selection,
    int SelectionStartLine,
    string? LastError,
    string? ErrorLocation,
    IReadOnlyList<string>? DataStack,
    IReadOnlyList<string>? FloatStack,
    IReadOnlyList<string>? ReturnStack,
    IReadOnlyList<ChatWord>? UserWords);

/// <summary>Which parts of <see cref="ChatContext"/> to send.</summary>
/// <param name="File">Include the file name and text.</param>
/// <param name="Selection">Include the selection, with line numbers.</param>
/// <param name="LastError">Include the last error and its location.</param>
/// <param name="Stacks">Include the data, float and return stacks.</param>
/// <param name="UserWords">Include the user's words and stack effects.</param>
public sealed record ChatContextParts(
    bool File = false,
    bool Selection = false,
    bool LastError = false,
    bool Stacks = false,
    bool UserWords = false);

/// <summary>Turns the ticked parts of a <see cref="ChatContext"/> into one labelled block.</summary>
public static class ChatContextBuilder
{
    /// <summary>Longest file text sent with a message.</summary>
    public const int MaxFileChars = 60_000;

    /// <summary>
    /// Builds the context block, or an empty string when nothing is ticked.
    /// Place the result before the user's question.
    /// </summary>
    public static string Build(ChatContext context, ChatContextParts parts)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(parts);
        var sb = new StringBuilder();

        if (parts.File)
        {
            sb.AppendLine("## File");
            sb.AppendLine(string.IsNullOrEmpty(context.FileName) ? "(untitled)" : context.FileName);
            AppendFileText(sb, context.FileText ?? "", context.CaretIndex);
            sb.AppendLine();
        }

        if (parts.Selection && !string.IsNullOrEmpty(context.Selection))
        {
            sb.AppendLine("## Selection");
            AppendNumbered(sb, context.Selection, Math.Max(1, context.SelectionStartLine));
            sb.AppendLine();
        }

        if (parts.LastError && !string.IsNullOrEmpty(context.LastError))
        {
            sb.AppendLine("## Last error");
            if (!string.IsNullOrEmpty(context.ErrorLocation))
                sb.Append(context.ErrorLocation).Append(": ");
            sb.AppendLine(context.LastError);
            sb.AppendLine();
        }

        if (parts.Stacks)
        {
            sb.AppendLine("## Stacks");
            sb.Append("Data: ").AppendLine(FormatStack(context.DataStack));
            sb.Append("Float: ").AppendLine(FormatStack(context.FloatStack));
            sb.Append("Return: ").AppendLine(FormatStack(context.ReturnStack));
            sb.AppendLine();
        }

        if (parts.UserWords && context.UserWords is { Count: > 0 })
        {
            sb.AppendLine("## Your words");
            foreach (var word in context.UserWords)
            {
                sb.Append(word.Name);
                if (!string.IsNullOrWhiteSpace(word.Effect))
                    sb.Append(' ').Append(word.Effect);
                sb.AppendLine();
            }
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>Puts the context block in front of <paramref name="question"/>.</summary>
    public static string WithQuestion(string block, string question)
    {
        if (string.IsNullOrWhiteSpace(block)) return question;
        return block + "\n\n" + question;
    }

    private static void AppendFileText(StringBuilder sb, string text, int caret)
    {
        if (text.Length <= MaxFileChars)
        {
            sb.AppendLine(text);
            return;
        }

        caret = Math.Clamp(caret, 0, text.Length);
        int start = Math.Max(0, caret - MaxFileChars / 2);
        if (start + MaxFileChars > text.Length) start = text.Length - MaxFileChars;
        sb.AppendLine($"(The file was cut to {MaxFileChars} characters around the caret.)");
        sb.AppendLine(text.Substring(start, MaxFileChars));
    }

    private static void AppendNumbered(StringBuilder sb, string text, int startLine)
    {
        string[] lines = text.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
            sb.Append(startLine + i).Append("| ").AppendLine(lines[i]);
    }

    private static string FormatStack(IReadOnlyList<string>? items) =>
        items == null || items.Count == 0 ? "(empty)" : string.Join(" ", items);
}

using System.Text.Json.Nodes;
using Forth.Ai;

namespace Forth.Ide;

/// <summary>Connects ACP file and permission requests to the open IDE window.</summary>
internal sealed class IdeAgentHost : IAcpHost
{
    private readonly MainWindow _window;
    private readonly ChatView _chat;

    public IdeAgentHost(MainWindow window, ChatView chat)
    {
        _window = window;
        _chat = chat;
    }

    public string WorkingFolder { get; set; } = Path.GetTempPath();

    public Task<string> ReadTextFileAsync(string path, int? line, int? limit, CancellationToken cancellationToken) =>
        Ui(() => Slice(_window.ReadAgentFile(path), line, limit));

    public Task<bool> WriteTextFileAsync(string path, string content, CancellationToken cancellationToken) =>
        _chat.AskWriteAsync(path, content, cancellationToken);

    public Task<string?> RequestPermissionAsync(string title, string detail, IReadOnlyList<AcpPermissionOption> options, CancellationToken cancellationToken) =>
        _chat.AskPermissionAsync(title, detail, options, cancellationToken);

    public void OnSessionUpdate(JsonObject update) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _chat.OnAgentUpdate(update));

    private static async Task<T> Ui<T>(Func<T> read)
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) return read();
        return await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(read);
    }

    private static string Slice(string text, int? line, int? limit)
    {
        if (line == null && limit == null) return text;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        int start = Math.Max(0, (line ?? 1) - 1);
        int count = limit ?? Math.Max(0, lines.Length - start);
        return string.Join('\n', lines.Skip(start).Take(count));
    }
}

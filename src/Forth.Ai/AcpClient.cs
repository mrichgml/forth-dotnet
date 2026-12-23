using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace Forth.Ai;

/// <summary>The agent process ended or sent something that is not ACP.</summary>
public class AcpException : Exception
{
    public AcpException(string message) : base(message) { }
    public AcpException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>The agent asked the user to sign in before a session can start.</summary>
public sealed class AcpAuthRequiredException : AcpException
{
    public AcpAuthRequiredException(string message) : base(message) { }
}

/// <summary>
/// ACP protocol version 1 client. Talks JSON-RPC over the agent's stdin and stdout,
/// and answers the file and permission requests the agent sends back.
/// </summary>
public sealed class AcpClient : IAsyncDisposable
{
    public const int ProtocolVersion = 1;

    private readonly AcpJsonRpc _rpc;
    private readonly IAcpHost _host;
    private readonly Process? _process;
    private readonly Stream? _stderr;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly ConcurrentDictionary<int, CancellationTokenSource> _incoming = new();
    private readonly StringBuilder _stderrTail = new();
    private readonly object _stderrLock = new();
    private readonly CancellationTokenSource _lifetime = new();
    private int _nextId;
    private Task? _readLoop;
    private Task? _stderrLoop;
    private string? _sessionId;
    private int _protocol = ProtocolVersion;
    private bool _closed;

    /// <summary>Raised when the agent process exits or stdout ends unexpectedly.</summary>
    public event Action<string>? Crashed;

    /// <summary>Starts a client on already-open streams. Used by tests with a fake agent.</summary>
    public AcpClient(Stream input, Stream output, IAcpHost host, Stream? stderr = null, Process? process = null)
    {
        _rpc = new AcpJsonRpc(input, output);
        _host = host;
        _stderr = stderr;
        _process = process;
    }

    /// <summary>The last part of the agent's standard error, for error messages.</summary>
    public string StderrTail
    {
        get { lock (_stderrLock) return _stderrTail.ToString(); }
    }

    /// <summary>The session id after <see cref="StartSessionAsync"/>.</summary>
    public string? SessionId => _sessionId;

    /// <summary>Starts the read loops. Call before <see cref="InitializeAsync"/>.</summary>
    public void Start()
    {
        _readLoop = Task.Run(() => ReadLoopAsync(_lifetime.Token));
        if (_stderr != null)
            _stderrLoop = Task.Run(() => ReadStderrAsync(_lifetime.Token));
        if (_process != null)
        {
            _process.EnableRaisingEvents = true;
            _process.Exited += (_, _) => FailAll(CrashMessage("The agent process exited."));
        }
    }

    /// <summary>Negotiates protocol version 1 and client capabilities. Terminal is not offered.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var result = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = ProtocolVersion,
            ["clientCapabilities"] = new JsonObject
            {
                ["fs"] = new JsonObject { ["readTextFile"] = true, ["writeTextFile"] = true },
                ["terminal"] = false,
                ["auth"] = new JsonObject { ["terminal"] = false },
            },
            ["clientInfo"] = new JsonObject
            {
                ["name"] = "forth-ide",
                ["title"] = "Forth for .NET",
                ["version"] = "1.0.0",
            },
        }, cancellationToken).ConfigureAwait(false);

        _protocol = result["protocolVersion"]?.GetValue<int>() ?? 0;
        if (_protocol != ProtocolVersion)
        {
            await DisposeAsync().ConfigureAwait(false);
            throw new AcpException($"This agent uses ACP protocol version {_protocol}. The IDE supports version {ProtocolVersion}.");
        }
    }

    /// <summary>Calls authenticate with an advertised agent-handled method id.</summary>
    public Task AuthenticateAsync(string methodId, CancellationToken cancellationToken = default) =>
        RequestAsync("authenticate", new JsonObject { ["methodId"] = methodId }, cancellationToken);

    /// <summary>Creates a session in <paramref name="cwd"/>. MCP servers are an empty list.</summary>
    public async Task<string> StartSessionAsync(string cwd, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await RequestAsync("session/new", new JsonObject
            {
                ["cwd"] = Path.GetFullPath(cwd),
                ["mcpServers"] = new JsonArray(),
            }, cancellationToken).ConfigureAwait(false);
            _sessionId = result["sessionId"]?.GetValue<string>()
                ?? throw new AcpException("The agent did not return a session id.");
            return _sessionId;
        }
        catch (AcpException ex) when (ex.Message.Contains("Authentication required", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("-32000", StringComparison.Ordinal))
        {
            throw new AcpAuthRequiredException(ex.Message);
        }
    }

    /// <summary>Sends a user prompt and waits until the turn ends. Updates arrive through the host.</summary>
    public async Task<string> PromptAsync(string text, CancellationToken cancellationToken = default)
    {
        if (_sessionId == null) throw new InvalidOperationException("Start a session first.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await using var reg = linked.Token.Register(() =>
        {
            try { Cancel(); } catch (Exception) { /* shutting down */ }
        });

        try
        {
            var result = await RequestAsync("session/prompt", new JsonObject
            {
                ["sessionId"] = _sessionId,
                ["prompt"] = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = text } },
            }, linked.Token).ConfigureAwait(false);
            return result["stopReason"]?.GetValue<string>() ?? "end_turn";
        }
        catch (OperationCanceledException)
        {
            CancelPendingPermissions();
            return "cancelled";
        }
    }

    /// <summary>Cancels the current turn. Pending permission requests are answered as cancelled.</summary>
    public void Cancel()
    {
        if (_sessionId == null || _closed) return;
        try
        {
            _rpc.Write(new JsonObject
            {
                ["method"] = "session/cancel",
                ["params"] = new JsonObject { ["sessionId"] = _sessionId },
            });
        }
        catch (Exception) { /* process already gone */ }
        CancelPendingPermissions();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_closed) return;
        _closed = true;
        try { Cancel(); } catch (Exception) { }
        _lifetime.Cancel();
        FailAll("The agent connection closed.");
        try { _process?.StandardInput.Close(); } catch (Exception) { }
        KillProcessTree();
        if (_readLoop != null) try { await _readLoop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch (Exception) { }
        if (_stderrLoop != null) try { await _stderrLoop.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); } catch (Exception) { }
        _lifetime.Dispose();
        _process?.Dispose();
    }

    private async Task<JsonObject> RequestAsync(string method, JsonObject args, CancellationToken cancellationToken)
    {
        int id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        _rpc.Write(new JsonObject { ["id"] = id, ["method"] = method, ["params"] = args });
        await using var reg = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        JsonObject response;
        try { response = await tcs.Task.ConfigureAwait(false); }
        finally { _pending.TryRemove(id, out _); }

        if (response["error"] is JsonObject error)
        {
            int code = error["code"]?.GetValue<int>() ?? 0;
            string message = error["message"]?.GetValue<string>() ?? "The agent returned an error.";
            if (code == -32000) throw new AcpAuthRequiredException("Authentication required. " + message);
            throw new AcpException(message);
        }
        return response["result"] as JsonObject ?? new JsonObject();
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                JsonObject? message = await _rpc.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (message == null)
                {
                    if (!_closed) FailAll(CrashMessage("The agent closed its output."));
                    return;
                }
                Dispatch(message);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_closed) FailAll(CrashMessage("The agent sent a message the IDE could not read: " + ex.Message));
        }
    }

    private void Dispatch(JsonObject message)
    {
        if (message["method"] is JsonValue methodNode)
        {
            string method = methodNode.GetValue<string>();
            if (message["id"] != null)
            {
                _ = Task.Run(() => HandleRequestAsync(message, method, _lifetime.Token));
                return;
            }
            if (method == "session/update" && message["params"] is JsonObject p && p["update"] is JsonObject update)
            {
                string? kind = update["sessionUpdate"]?.GetValue<string>();
                if (kind is "agent_message_chunk" or "tool_call" or "tool_call_update" or "user_message_chunk")
                    _host.OnSessionUpdate(update);
            }
            return;
        }

        if (message["id"] != null && TryId(message["id"], out int id) && _pending.TryGetValue(id, out var tcs))
            tcs.TrySetResult(message);
    }

    private async Task HandleRequestAsync(JsonObject message, string method, CancellationToken cancellationToken)
    {
        var id = message["id"]!;
        int idKey = TryId(id, out int n) ? n : id.GetHashCode();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _incoming[idKey] = cts;
        try
        {
            var parms = message["params"] as JsonObject ?? new JsonObject();
            JsonObject result = method switch
            {
                "fs/read_text_file" => await ReadFileAsync(parms, cts.Token).ConfigureAwait(false),
                "fs/write_text_file" => await WriteFileAsync(parms, cts.Token).ConfigureAwait(false),
                "session/request_permission" => await PermissionAsync(parms, cts.Token).ConfigureAwait(false),
                _ => throw new AcpMethodNotFound(method),
            };
            Reply(id, result, null);
        }
        catch (AcpMethodNotFound)
        {
            Reply(id, null, Error(-32601, "Method not found"));
        }
        catch (OperationCanceledException)
        {
            if (method == "session/request_permission")
                Reply(id, CancelledPermission(), null);
            else
                Reply(id, null, Error(-32800, "Request cancelled"));
        }
        catch (UnauthorizedAccessException ex)
        {
            Reply(id, null, Error(-32602, ex.Message));
        }
        catch (FileNotFoundException ex)
        {
            Reply(id, null, Error(-32002, ex.Message));
        }
        catch (Exception ex)
        {
            Reply(id, null, Error(-32603, ex.Message));
        }
        finally
        {
            _incoming.TryRemove(idKey, out _);
            cts.Dispose();
        }
    }

    private async Task<JsonObject> ReadFileAsync(JsonObject parms, CancellationToken cancellationToken)
    {
        string path = parms["path"]?.GetValue<string>() ?? "";
        string resolved = WorkspacePath.ResolveInside(_host.WorkingFolder, path);
        int? line = parms["line"]?.GetValue<int>();
        int? limit = parms["limit"]?.GetValue<int>();
        string content = await _host.ReadTextFileAsync(resolved, line, limit, cancellationToken).ConfigureAwait(false);
        return new JsonObject { ["content"] = content };
    }

    private async Task<JsonObject> WriteFileAsync(JsonObject parms, CancellationToken cancellationToken)
    {
        string path = parms["path"]?.GetValue<string>() ?? "";
        string content = parms["content"]?.GetValue<string>() ?? "";
        string resolved = WorkspacePath.ResolveInside(_host.WorkingFolder, path);
        bool ok = await _host.WriteTextFileAsync(resolved, content, cancellationToken).ConfigureAwait(false);
        if (!ok) throw new AcpException("The write was rejected.");
        return new JsonObject();
    }

    private async Task<JsonObject> PermissionAsync(JsonObject parms, CancellationToken cancellationToken)
    {
        var tool = parms["toolCall"] as JsonObject ?? new JsonObject();
        string title = tool["title"]?.GetValue<string>() ?? "The agent wants permission";
        string detail = DescribeTool(tool);
        var options = new List<AcpPermissionOption>();
        if (parms["options"] is JsonArray arr)
        {
            foreach (var item in arr.OfType<JsonObject>())
            {
                string kind = item["kind"]?.GetValue<string>() ?? "";
                if (kind is "allow_always" or "reject_always") continue;
                options.Add(new AcpPermissionOption(
                    item["optionId"]?.GetValue<string>() ?? "",
                    item["name"]?.GetValue<string>() ?? kind,
                    kind));
            }
        }
        string? chosen = await _host.RequestPermissionAsync(title, detail, options, cancellationToken).ConfigureAwait(false);
        if (chosen == null) return CancelledPermission();
        return new JsonObject
        {
            ["outcome"] = new JsonObject { ["outcome"] = "selected", ["optionId"] = chosen },
        };
    }

    private static string DescribeTool(JsonObject tool)
    {
        var sb = new StringBuilder();
        if (tool["kind"]?.GetValue<string>() is { Length: > 0 } kind) sb.Append(kind);
        if (tool["rawInput"] != null)
        {
            if (sb.Length > 0) sb.Append(": ");
            sb.Append(tool["rawInput"]!.ToJsonString());
        }
        if (tool["locations"] is JsonArray locs)
        {
            foreach (var loc in locs.OfType<JsonObject>())
                sb.Append(' ').Append(loc["path"]?.GetValue<string>());
        }
        return sb.ToString();
    }

    private static JsonObject CancelledPermission() =>
        new() { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } };

    private void CancelPendingPermissions()
    {
        foreach (var cts in _incoming.Values)
            try { cts.Cancel(); } catch (Exception) { }
    }

    private void Reply(JsonNode id, JsonObject? result, JsonObject? error)
    {
        var message = new JsonObject { ["id"] = id.DeepClone() };
        if (error != null) message["error"] = error;
        else message["result"] = result ?? new JsonObject();
        try { _rpc.Write(message); } catch (Exception) { }
    }

    private static JsonObject Error(int code, string message) =>
        new() { ["code"] = code, ["message"] = message };

    private async Task ReadStderrAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var reader = new StreamReader(_stderr!, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
            char[] buf = new char[512];
            while (!cancellationToken.IsCancellationRequested)
            {
                int n = await reader.ReadAsync(buf, cancellationToken).ConfigureAwait(false);
                if (n == 0) return;
                lock (_stderrLock)
                {
                    _stderrTail.Append(buf, 0, n);
                    if (_stderrTail.Length > 4000)
                        _stderrTail.Remove(0, _stderrTail.Length - 4000);
                }
            }
        }
        catch (Exception) { }
    }

    private void FailAll(string message)
    {
        foreach (var tcs in _pending.Values)
            tcs.TrySetException(new AcpException(message));
        if (!_closed) Crashed?.Invoke(message);
    }

    private string CrashMessage(string lead)
    {
        string tail = StderrTail.Trim();
        return tail.Length == 0 ? lead : lead + " " + tail;
    }

    private void KillProcessTree()
    {
        if (_process == null) return;
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (Exception) { }
    }

    private static bool TryId(JsonNode? id, out int value)
    {
        value = 0;
        if (id is JsonValue v && v.TryGetValue(out int n)) { value = n; return true; }
        if (id is JsonValue s && s.TryGetValue(out string? text) && int.TryParse(text, out n)) { value = n; return true; }
        return false;
    }

    private sealed class AcpMethodNotFound(string method) : Exception(method);
}

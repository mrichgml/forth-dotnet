using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Forth.Ai;

namespace Forth.Tests;

public class AcpTests
{
    [Fact]
    public async Task Full_conversation_streams_text_and_tool_lines()
    {
        await using var pair = await AgentPair.Start(async agent =>
        {
            await agent.Handshake();
            var prompt = await agent.Read();
            Assert.Equal("session/prompt", prompt["method"]!.GetValue<string>());
            agent.NotifyUpdate(new JsonObject
            {
                ["sessionUpdate"] = "tool_call",
                ["toolCallId"] = "t1",
                ["title"] = "Reading the file",
                ["kind"] = "read",
            });
            agent.NotifyUpdate(TextChunk("Hello from the agent."));
            agent.NotifyUpdate(new JsonObject { ["sessionUpdate"] = "available_commands_update" });
            agent.Reply(prompt["id"]!, new JsonObject { ["stopReason"] = "end_turn" });
        });

        string stop = await pair.Client.PromptAsync("Hi");
        Assert.Equal("end_turn", stop);
        Assert.Contains("Hello from the agent.", pair.Host.Text.ToString());
        Assert.Contains("Reading the file", pair.Host.Activity.ToString());
    }

    [Fact]
    public async Task Cancelling_a_turn_sends_session_cancel()
    {
        var promptSeen = new TaskCompletionSource();
        var sawCancel = new TaskCompletionSource();
        await using var pair = await AgentPair.Start(async agent =>
        {
            await agent.Handshake();
            var prompt = await agent.Read();
            promptSeen.TrySetResult();
            var cancel = await agent.Read();
            Assert.Equal("session/cancel", cancel["method"]!.GetValue<string>());
            Assert.Null(cancel["id"]);
            sawCancel.TrySetResult();
            agent.Reply(prompt["id"]!, new JsonObject { ["stopReason"] = "cancelled" });
        });

        using var cts = new CancellationTokenSource();
        var prompt = pair.Client.PromptAsync("Wait", cts.Token);
        await promptSeen.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();
        pair.Client.Cancel();
        string stop = await prompt.WaitAsync(TimeSpan.FromSeconds(5));
        await sawCancel.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("cancelled", stop);
    }

    [Fact]
    public async Task Crash_in_the_middle_of_a_reply_is_reported()
    {
        await using var pair = await AgentPair.Start(async agent =>
        {
            await agent.Handshake();
            await agent.Read();
            agent.NotifyUpdate(TextChunk("partial"));
            agent.CloseOutput();
        });

        var crashed = new TaskCompletionSource<string>();
        pair.Client.Crashed += m => crashed.TrySetResult(m);
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => pair.Client.PromptAsync("Hi"));
        Assert.Contains("agent", ex.Message, StringComparison.OrdinalIgnoreCase);
        string msg = await crashed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("agent", msg, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("partial", pair.Host.Text.ToString());
    }

    [Fact]
    public async Task Permission_can_be_accepted_rejected_or_cancelled()
    {
        await PermissionRound("allow-once", chosen: "allow-once", cancel: false);
        await PermissionRound("reject-once", chosen: "reject-once", cancel: false);
        await PermissionRound(null, chosen: null, cancel: true);
    }

    [Fact]
    public async Task Always_allow_options_are_not_shown()
    {
        await using var pair = await AgentPair.Start(async agent =>
        {
            await agent.Handshake();
            var prompt = await agent.Read();
            agent.Request(10, "session/request_permission", PermissionParams(includeAlways: true));
            var answer = await agent.Read();
            Assert.Equal("allow-once", answer["result"]!["outcome"]!["optionId"]!.GetValue<string>());
            agent.Reply(prompt["id"]!, new JsonObject { ["stopReason"] = "end_turn" });
        });
        pair.Host.NextPermission = "allow-once";
        await pair.Client.PromptAsync("Go");
        Assert.DoesNotContain(pair.Host.SeenOptions, o => o.Kind is "allow_always" or "reject_always");
        Assert.Contains(pair.Host.SeenOptions, o => o.OptionId == "allow-once");
    }

    [Fact]
    public async Task Unknown_client_methods_are_method_not_found()
    {
        await using var pair = await AgentPair.Start(async agent =>
        {
            await agent.Handshake();
            var prompt = await agent.Read();
            agent.Request(11, "terminal/create", new JsonObject());
            var answer = await agent.Read();
            Assert.Equal(-32601, answer["error"]!["code"]!.GetValue<int>());
            agent.Reply(prompt["id"]!, new JsonObject { ["stopReason"] = "end_turn" });
        });
        await pair.Client.PromptAsync("Go");
    }

    [Fact]
    public async Task Reading_returns_unsaved_text_and_writes_wait_for_accept()
    {
        string dir = Directory.CreateTempSubdirectory("forth-acp-").FullName;
        string file = Path.Combine(dir, "a.fs");
        await File.WriteAllTextAsync(file, "saved");
        try
        {
            await using var pair = await AgentPair.Start(async agent =>
            {
                await agent.Handshake();
                var prompt = await agent.Read();
                agent.Request(20, "fs/read_text_file", new JsonObject { ["sessionId"] = "s1", ["path"] = file });
                var read = await agent.Read();
                Assert.Equal("unsaved editor text", read["result"]!["content"]!.GetValue<string>());

                agent.Request(21, "fs/write_text_file", new JsonObject { ["sessionId"] = "s1", ["path"] = file, ["content"] = "new text" });
                var write = await agent.Read();
                Assert.NotNull(write["result"]);

                agent.Request(22, "fs/write_text_file", new JsonObject { ["sessionId"] = "s1", ["path"] = file, ["content"] = "rejected" });
                var rejected = await agent.Read();
                Assert.NotNull(rejected["error"]);

                agent.Reply(prompt["id"]!, new JsonObject { ["stopReason"] = "end_turn" });
            }, dir);

            pair.Host.OpenText[file] = "unsaved editor text";
            pair.Host.AcceptWrites = true;
            pair.Host.RejectAfter = 1;
            await pair.Client.PromptAsync("Go");
            Assert.Equal("new text", pair.Host.LastAcceptedWrite);
            Assert.Equal("new text", await File.ReadAllTextAsync(file));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Write_reject_and_outside_path_are_refused()
    {
        string dir = Directory.CreateTempSubdirectory("forth-acp-").FullName;
        string outside = Path.Combine(Path.GetTempPath(), "forth-acp-outside-" + Guid.NewGuid().ToString("n") + ".fs");
        await File.WriteAllTextAsync(outside, "secret");
        try
        {
            await using var pair = await AgentPair.Start(async agent =>
            {
                await agent.Handshake();
                var prompt = await agent.Read();
                agent.Request(30, "fs/read_text_file", new JsonObject { ["sessionId"] = "s1", ["path"] = outside });
                var read = await agent.Read();
                Assert.Equal(-32602, read["error"]!["code"]!.GetValue<int>());

                string sneaky = Path.Combine(dir, "..", Path.GetFileName(outside));
                agent.Request(31, "fs/write_text_file", new JsonObject { ["sessionId"] = "s1", ["path"] = Path.GetFullPath(sneaky), ["content"] = "nope" });
                var write = await agent.Read();
                Assert.NotNull(write["error"]);
                agent.Reply(prompt["id"]!, new JsonObject { ["stopReason"] = "end_turn" });
            }, dir);
            pair.Host.AcceptWrites = true;
            await pair.Client.PromptAsync("Go");
            Assert.Equal("secret", await File.ReadAllTextAsync(outside));
        }
        finally
        {
            Directory.Delete(dir, true);
            File.Delete(outside);
        }
    }

    [Fact]
    public void Finds_a_cmd_file_using_pathext()
    {
        string dir = Directory.CreateTempSubdirectory("forth-cmd-").FullName;
        try
        {
            string cmd = Path.Combine(dir, "npx.cmd");
            File.WriteAllText(cmd, "@echo off\n");
            var launch = AgentCommand.Resolve("npx", "-y demo", pathEnv: dir, pathExt: ".COM;.EXE;.BAT;.CMD", windows: true);
            Assert.True(launch.UsesNpx);
            Assert.Equal(Path.GetFullPath(cmd), launch.ResolvedPath);
            Assert.Contains("cmd", launch.FileName, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("npx.cmd", launch.Arguments, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("-y demo", launch.Arguments);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Missing_command_explains_what_to_install()
    {
        var ex = Assert.Throws<FileNotFoundException>(() =>
            AgentCommand.Resolve("cursor-agent", "acp", pathEnv: Path.GetTempPath(), pathExt: ".EXE", windows: false));
        Assert.Contains("Install", ex.Message);
        Assert.Contains("cursor-agent", ex.Message);
    }

    private static async Task PermissionRound(string? hostChoice, string? chosen, bool cancel)
    {
        var seen = new TaskCompletionSource<JsonObject>();
        await using var pair = await AgentPair.Start(async agent =>
        {
            await agent.Handshake();
            var prompt = await agent.Read();
            agent.Request(40, "session/request_permission", PermissionParams(includeAlways: false));
            if (cancel)
            {
                var cancelNote = await agent.Read();
                Assert.Equal("session/cancel", cancelNote["method"]!.GetValue<string>());
            }
            var answer = await agent.Read();
            seen.TrySetResult(answer);
            agent.Reply(prompt["id"]!, new JsonObject { ["stopReason"] = cancel ? "cancelled" : "end_turn" });
        });
        pair.Host.NextPermission = hostChoice;
        pair.Host.HoldPermission = cancel;
        var promptTask = pair.Client.PromptAsync("Go");
        if (cancel)
        {
            await pair.Host.PermissionAsked.Task.WaitAsync(TimeSpan.FromSeconds(5));
            pair.Client.Cancel();
        }
        await promptTask.WaitAsync(TimeSpan.FromSeconds(5));
        var answer = await seen.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var outcome = answer["result"]!["outcome"]!.AsObject();
        if (cancel) Assert.Equal("cancelled", outcome["outcome"]!.GetValue<string>());
        else
        {
            Assert.Equal("selected", outcome["outcome"]!.GetValue<string>());
            Assert.Equal(chosen, outcome["optionId"]!.GetValue<string>());
        }
    }

    private static JsonObject PermissionParams(bool includeAlways)
    {
        var options = new JsonArray
        {
            new JsonObject { ["optionId"] = "allow-once", ["name"] = "Allow once", ["kind"] = "allow_once" },
            new JsonObject { ["optionId"] = "reject-once", ["name"] = "Reject", ["kind"] = "reject_once" },
        };
        if (includeAlways)
            options.Add(new JsonObject { ["optionId"] = "allow-always", ["name"] = "Always allow", ["kind"] = "allow_always" });
        return new JsonObject
        {
            ["sessionId"] = "s1",
            ["toolCall"] = new JsonObject { ["toolCallId"] = "t1", ["title"] = "Run a command", ["kind"] = "execute" },
            ["options"] = options,
        };
    }

    private static JsonObject TextChunk(string text) => new()
    {
        ["sessionUpdate"] = "agent_message_chunk",
        ["content"] = new JsonObject { ["type"] = "text", ["text"] = text },
    };

    private sealed class AgentPair : IAsyncDisposable
    {
        public required AcpClient Client { get; init; }
        public required MemoryHost Host { get; init; }
        public required FakeAgent Agent { get; init; }

        public static async Task<AgentPair> Start(Func<FakeAgent, Task> script, string? cwd = null)
        {
            var toAgent = new ChannelStream();
            var toClient = new ChannelStream();
            var host = new MemoryHost { WorkingFolder = cwd ?? Path.GetTempPath() };
            var client = new AcpClient(toClient, toAgent, host);
            client.Start();
            var agent = new FakeAgent(toAgent, toClient);
            var run = Task.Run(() => script(agent));
            var started = HandshakeClient(client, host.WorkingFolder);
            var finished = await Task.WhenAny(started, run, Task.Delay(5000));
            if (finished != started)
            {
                if (run.IsFaulted) throw run.Exception!.GetBaseException();
                throw new TimeoutException("ACP handshake timed out.");
            }
            await started;
            return new AgentPair { Client = client, Host = host, Agent = agent, Script = run };
        }

        public Task? Script { get; init; }

        private static async Task HandshakeClient(AcpClient client, string cwd)
        {
            await client.InitializeAsync();
            await client.StartSessionAsync(cwd);
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            Agent.CloseOutput();
            if (Script != null) try { await Script.WaitAsync(TimeSpan.FromSeconds(2)); } catch (Exception) { }
        }
    }

    private sealed class FakeAgent(Stream input, Stream output)
    {
        private readonly AcpJsonRpc _rpc = new(input, output);

        public async Task Handshake()
        {
            var init = await Read();
            Assert.Equal("initialize", init["method"]!.GetValue<string>());
            Assert.Equal(1, init["params"]!["protocolVersion"]!.GetValue<int>());
            Assert.False(init["params"]!["clientCapabilities"]!["terminal"]!.GetValue<bool>());
            Reply(init["id"]!, new JsonObject { ["protocolVersion"] = 1, ["authMethods"] = new JsonArray() });
            var session = await Read();
            Assert.Equal("session/new", session["method"]!.GetValue<string>());
            Assert.NotNull(session["params"]!["mcpServers"]);
            Reply(session["id"]!, new JsonObject { ["sessionId"] = "s1" });
        }

        public Task<JsonObject> Read() => _rpc.ReadAsync()!;

        public void Reply(JsonNode id, JsonObject result) =>
            _rpc.Write(new JsonObject { ["id"] = id.DeepClone(), ["result"] = result });

        public void Request(int id, string method, JsonObject parms) =>
            _rpc.Write(new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parms });

        public void NotifyUpdate(JsonObject update) =>
            _rpc.Write(new JsonObject
            {
                ["method"] = "session/update",
                ["params"] = new JsonObject { ["sessionId"] = "s1", ["update"] = update },
            });

        public void CloseOutput() => output.Close();
    }

    private sealed class MemoryHost : IAcpHost
    {
        public string WorkingFolder { get; set; } = Path.GetTempPath();
        public Dictionary<string, string> OpenText { get; } = new(StringComparer.Ordinal);
        public bool AcceptWrites { get; set; } = true;
        public int RejectAfter { get; set; } = int.MaxValue;
        public int WritesSeen { get; private set; }
        public string? LastAcceptedWrite { get; private set; }
        public string? NextPermission { get; set; }
        public bool HoldPermission { get; set; }
        public TaskCompletionSource PermissionAsked { get; } = new();
        public List<AcpPermissionOption> SeenOptions { get; } = [];
        public StringBuilder Text { get; } = new();
        public StringBuilder Activity { get; } = new();

        public Task<string> ReadTextFileAsync(string path, int? line, int? limit, CancellationToken cancellationToken)
        {
            if (OpenText.TryGetValue(path, out var open)) return Task.FromResult(Slice(open, line, limit));
            if (!File.Exists(path)) throw new FileNotFoundException("File not found", path);
            return Task.FromResult(Slice(File.ReadAllText(path), line, limit));
        }

        public Task<bool> WriteTextFileAsync(string path, string content, CancellationToken cancellationToken)
        {
            WritesSeen++;
            if (!AcceptWrites || WritesSeen > RejectAfter) return Task.FromResult(false);
            LastAcceptedWrite = content;
            File.WriteAllText(path, content);
            return Task.FromResult(true);
        }

        public async Task<string?> RequestPermissionAsync(string title, string detail, IReadOnlyList<AcpPermissionOption> options, CancellationToken cancellationToken)
        {
            SeenOptions.AddRange(options);
            PermissionAsked.TrySetResult();
            if (HoldPermission)
            {
                try { await Task.Delay(Timeout.Infinite, cancellationToken); }
                catch (OperationCanceledException) { return null; }
            }
            return NextPermission;
        }

        public void OnSessionUpdate(JsonObject update)
        {
            string? kind = update["sessionUpdate"]?.GetValue<string>();
            if (kind == "agent_message_chunk")
                Text.Append(update["content"]?["text"]?.GetValue<string>());
            else if (kind is "tool_call" or "tool_call_update")
                Activity.Append(update["title"]?.GetValue<string>() ?? update["status"]?.GetValue<string>());
        }

        private static string Slice(string text, int? line, int? limit)
        {
            if (line == null && limit == null) return text;
            var lines = text.Replace("\r\n", "\n").Split('\n');
            int start = Math.Max(0, (line ?? 1) - 1);
            int count = limit ?? (lines.Length - start);
            return string.Join('\n', lines.Skip(start).Take(Math.Max(0, count)));
        }
    }

    private sealed class ChannelStream : Stream
    {
        private readonly Channel<byte[]> _channel = Channel.CreateUnbounded<byte[]>();
        private byte[] _pending = [];
        private int _offset;
        private bool _closed;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_closed) throw new ObjectDisposedException(nameof(ChannelStream));
            var copy = new byte[count];
            Buffer.BlockCopy(buffer, offset, copy, 0, count);
            _channel.Writer.TryWrite(copy);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_offset >= _pending.Length)
            {
                if (!await _channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) return 0;
                if (!_channel.Reader.TryRead(out _pending!)) return 0;
                _offset = 0;
            }
            int n = Math.Min(buffer.Length, _pending.Length - _offset);
            _pending.AsMemory(_offset, n).CopyTo(buffer);
            _offset += n;
            return n;
        }

        protected override void Dispose(bool disposing)
        {
            _closed = true;
            _channel.Writer.TryComplete();
            base.Dispose(disposing);
        }

        public override void Close()
        {
            _closed = true;
            _channel.Writer.TryComplete();
            base.Close();
        }
    }
}

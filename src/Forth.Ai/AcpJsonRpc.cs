using System.Text;
using System.Text.Json.Nodes;

namespace Forth.Ai;

/// <summary>
/// Reads and writes ACP messages: one UTF-8 JSON-RPC object per line.
/// Unlike the language server, ACP does not use Content-Length headers.
/// </summary>
public sealed class AcpJsonRpc(Stream input, Stream output)
{
    private readonly StreamReader _reader = new(input, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
    private readonly object _writeLock = new();

    /// <summary>The next message, or null at end of input.</summary>
    public async Task<JsonObject?> ReadAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            string? line = await _reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == null) return null;
            if (line.Length == 0) continue;
            return JsonNode.Parse(line)?.AsObject()
                ?? throw new InvalidDataException("ACP message was not a JSON object.");
        }
    }

    /// <summary>Writes one JSON-RPC message and a trailing newline.</summary>
    public void Write(JsonObject message)
    {
        message["jsonrpc"] = "2.0";
        string line = message.ToJsonString();
        if (line.Contains('\n') || line.Contains('\r'))
            throw new InvalidOperationException("ACP messages must not contain embedded newlines.");
        byte[] body = Encoding.UTF8.GetBytes(line + "\n");
        lock (_writeLock)
        {
            output.Write(body);
            output.Flush();
        }
    }
}

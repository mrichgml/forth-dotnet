using System.Text;
using System.Text.Json.Nodes;

namespace Forth.Lsp;

/// <summary>Reads and writes LSP messages: a Content-Length header, a blank line, then JSON.</summary>
public sealed class JsonRpc(Stream input, Stream output)
{
    private readonly object _writeLock = new();

    /// <summary>The next message, or null at end of input.</summary>
    public JsonObject? Read()
    {
        int length = -1;
        while (true)
        {
            string? line = ReadHeaderLine();
            if (line == null) return null;
            if (line.Length == 0) break;
            int colon = line.IndexOf(':');
            if (colon > 0 && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                length = int.Parse(line[(colon + 1)..].Trim());
        }
        if (length < 0) throw new InvalidDataException("missing Content-Length");
        var buf = new byte[length];
        int read = 0;
        while (read < length)
        {
            int n = input.Read(buf, read, length - read);
            if (n == 0) return null;
            read += n;
        }
        return JsonNode.Parse(buf)?.AsObject();
    }

    private string? ReadHeaderLine()
    {
        var sb = new StringBuilder();
        while (true)
        {
            int b = input.ReadByte();
            if (b < 0) return sb.Length == 0 ? null : sb.ToString();
            if (b == '\n') return sb.ToString().TrimEnd('\r');
            sb.Append((char)b);
        }
    }

    public void Write(JsonObject message)
    {
        message["jsonrpc"] = "2.0";
        byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
        byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        lock (_writeLock)
        {
            output.Write(header);
            output.Write(body);
            output.Flush();
        }
    }
}

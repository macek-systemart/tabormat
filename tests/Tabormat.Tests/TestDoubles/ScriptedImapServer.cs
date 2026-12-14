using System.IO.Pipes;
using System.Text;
using System.Text.RegularExpressions;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// An IMAP server on a pipe (no TLS) that speaks just enough of the protocol for MailKit's <c>ImapClient</c> to log in, open a folder and
/// fetch summaries and messages, and answers what the test scripts: among it a size in the summary that has nothing to do with the message it then sends
/// and a literal longer than the part that was asked for (a hostile server). The bodies are made of lines of 70 <c>X</c> and CRLF (72 bytes each), so a body
/// of any length can be sent without holding it in memory; the bytes sent are counted and every command line is kept.
/// </summary>
public sealed class ScriptedImapServer : IAsyncDisposable
{
    public const int LineLength = 72;

    private static readonly byte[] BodyLine = Encoding.ASCII.GetBytes(new string('X', 70) + "\r\n");
    private static readonly Regex FetchRange = new(@"^(?<tag>\S+) UID FETCH (?<from>\d+)(:(?<to>\d+|\*))? ", RegexOptions.Compiled);
    private static readonly Regex Partial = new(@"BODY\.PEEK\[\]<(?<offset>\d+)\.(?<count>\d+)>", RegexOptions.Compiled);

    private readonly NamedPipeServerStream _pipe;
    private readonly string _pipeName = "tabormat-test-" + Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serveLoop;
    private readonly object _gate = new();
    private readonly List<string> _commands = [];
    private long _bytesSent;

    public ScriptedImapServer(params Message[] messages)
    {
        Messages = messages;
        _pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _serveLoop = Task.Run(ServeAsync);
    }

    /// <summary>A message: its UID, the size the summary says and the length of the body a fetch really sends (a multiple of <see cref="LineLength"/>).</summary>
    public sealed record Message(long Uid, long DeclaredSize, long BodyLength);

    public Message[] Messages { get; }

    public long UidValidity { get; init; } = 7;

    /// <summary>The UIDNEXT of the folder; null = the number after the highest UID.</summary>
    public long? UidNext { get; init; }

    /// <summary>The server sends only the part that was asked for (<c>BODY.PEEK[]&lt;0.n&gt;</c>); false = it sends the whole body whatever was asked.</summary>
    public bool HonourPartial { get; init; }

    /// <summary>When above zero, the answer to <c>UID SEARCH</c> is this many bytes of UIDs (a server that answers without end); otherwise the UIDs of the messages.</summary>
    public long SearchAnswerBytes { get; init; }

    /// <summary>When above zero, the answer to a listing (<c>UID FETCH</c> of UIDs and sizes) is this many bytes of summary lines.</summary>
    public long ListingAnswerBytes { get; init; }

    /// <summary>The client end of the connection: a pipe, not a socket, so nothing on the machine (an antivirus that filters mail protocols on the loopback) sits between the client and the server.</summary>
    public async Task<Stream> ConnectAsync()
    {
        var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(10_000);
        return client;
    }

    /// <summary>The bytes of message bodies (and of the endless answers) the server managed to write to the client.</summary>
    public long BytesSent => Interlocked.Read(ref _bytesSent);

    /// <summary>Every command line the clients sent, in order, with its tag.</summary>
    public IReadOnlyList<string> Commands
    {
        get { lock (_gate) return [.. _commands]; }
    }

    private async Task ServeAsync()
    {
        try
        {
            await _pipe.WaitForConnectionAsync(_stop.Token);
            await HandleAsync(_pipe);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The client hung up (it cut a download off) or the test is over.
        }
    }

    private static Task WriteAsync(Stream stream, string text, CancellationToken token) =>
        stream.WriteAsync(Encoding.ASCII.GetBytes(text), token).AsTask();

    private async Task HandleAsync(Stream stream)
    {
        var token = _stop.Token;
        using var reader = new StreamReader(stream, Encoding.ASCII);

        await WriteAsync(stream, "* OK [CAPABILITY IMAP4rev1 LOGIN] scripted IMAP ready\r\n", token);
        while (await reader.ReadLineAsync(token) is { } line)
        {
            lock (_gate) _commands.Add(line);

            var parts = line.Split(' ', 3);
            var tag = parts[0];
            var command = parts.Length > 1 ? parts[1].ToUpperInvariant() : string.Empty;
            switch (command)
            {
                case "CAPABILITY":
                    await WriteAsync(stream, $"* CAPABILITY IMAP4rev1 LOGIN\r\n{tag} OK done\r\n", token);
                    break;
                case "LOGIN":
                    await WriteAsync(stream, $"{tag} OK [CAPABILITY IMAP4rev1] logged in\r\n", token);
                    break;
                case "LIST":
                    await WriteAsync(stream, line.Contains("\"INBOX\"", StringComparison.Ordinal)
                        ? $"* LIST (\\HasNoChildren) \"/\" \"INBOX\"\r\n{tag} OK done\r\n"
                        : $"* LIST (\\Noselect) \"/\" \"\"\r\n{tag} OK done\r\n", token);
                    break;
                case "EXAMINE" or "SELECT":
                    var highest = Messages.Length == 0 ? 0 : Messages.Max(m => m.Uid);
                    await WriteAsync(
                        stream,
                        $"* {Messages.Length} EXISTS\r\n* 0 RECENT\r\n* FLAGS (\\Seen)\r\n* OK [UIDVALIDITY {UidValidity}] ok\r\n* OK [UIDNEXT {UidNext ?? highest + 1}] ok\r\n{tag} OK [READ-ONLY] done\r\n",
                        token);
                    break;
                case "UID" when parts.Length > 2 && parts[2].StartsWith("FETCH", StringComparison.OrdinalIgnoreCase):
                    await FetchAsync(stream, line, tag, token);
                    break;
                case "UID" when parts.Length > 2 && parts[2].StartsWith("SEARCH", StringComparison.OrdinalIgnoreCase):
                    if (SearchAnswerBytes > 0)
                    {
                        await WriteAsync(stream, "* SEARCH", token);
                        await SendRepeatedAsync(stream, " 1", SearchAnswerBytes, token);
                        await WriteAsync(stream, $"\r\n{tag} OK done\r\n", token);
                    }
                    else
                    {
                        await WriteAsync(stream, $"* SEARCH {string.Join(' ', Messages.Select(m => m.Uid))}\r\n{tag} OK done\r\n", token);
                    }

                    break;
                case "NOOP" or "CLOSE" or "CHECK":
                    await WriteAsync(stream, $"{tag} OK done\r\n", token);
                    break;
                case "LOGOUT":
                    await WriteAsync(stream, $"* BYE bye\r\n{tag} OK done\r\n", token);
                    return;
                default:
                    await WriteAsync(stream, $"{tag} BAD not supported\r\n", token);
                    break;
            }
        }
    }

    private async Task FetchAsync(Stream stream, string line, string tag, CancellationToken token)
    {
        var match = FetchRange.Match(line);
        if (!match.Success)
        {
            await WriteAsync(stream, $"{tag} BAD cannot parse\r\n", token);
            return;
        }

        var from = long.Parse(match.Groups["from"].Value);
        var toText = match.Groups["to"].Success ? match.Groups["to"].Value : match.Groups["from"].Value;
        var to = toText == "*" ? long.MaxValue : long.Parse(toText);
        var wanted = Messages
            .Select((message, index) => (message, seq: index + 1))
            .Where(m => m.message.Uid >= from && m.message.Uid <= to)
            .ToList();

        if (line.Contains("BODY.PEEK[]", StringComparison.Ordinal))
        {
            foreach (var (message, seq) in wanted)
            {
                var length = message.BodyLength;
                var origin = string.Empty;
                if (HonourPartial && Partial.Match(line) is { Success: true } part)
                {
                    length = Math.Min(length, long.Parse(part.Groups["count"].Value));
                    origin = $"<{part.Groups["offset"].Value}>";
                }

                await WriteAsync(stream, $"* {seq} FETCH (UID {message.Uid} BODY[]{origin} {{{length}}}\r\n", token);
                await SendBodyAsync(stream, length, token);
                await WriteAsync(stream, ")\r\n", token);
            }
        }
        else if (ListingAnswerBytes > 0)
        {
            await SendRepeatedAsync(stream, "* 1 FETCH (UID 1 RFC822.SIZE 10)\r\n", ListingAnswerBytes, token);
        }
        else
        {
            foreach (var (message, seq) in wanted)
            {
                await WriteAsync(stream, $"* {seq} FETCH (UID {message.Uid} RFC822.SIZE {message.DeclaredSize})\r\n", token);
            }
        }

        await WriteAsync(stream, $"{tag} OK done\r\n", token);
    }

    private async Task SendBodyAsync(Stream stream, long length, CancellationToken token)
    {
        var chunk = new byte[BodyLine.Length * 1_000];
        for (var i = 0; i < 1_000; i++)
        {
            BodyLine.CopyTo(chunk, i * BodyLine.Length);
        }

        var remaining = length;
        while (remaining > 0)
        {
            var count = (int)Math.Min(remaining, chunk.Length);
            await stream.WriteAsync(chunk.AsMemory(0, count), token);
            Interlocked.Add(ref _bytesSent, count);
            remaining -= count;
        }
    }

    /// <summary>Sends <paramref name="piece"/> over and over, about <paramref name="length"/> bytes, counted in <see cref="BytesSent"/>.</summary>
    private async Task SendRepeatedAsync(Stream stream, string piece, long length, CancellationToken token)
    {
        var chunk = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(piece, Math.Max(1, 65_536 / piece.Length))));
        for (long sent = 0; sent < length; sent += chunk.Length)
        {
            await stream.WriteAsync(chunk, token);
            Interlocked.Add(ref _bytesSent, chunk.Length);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _pipe.DisposeAsync();
        await Task.WhenAny(_serveLoop, Task.Delay(TimeSpan.FromSeconds(5)));
        _stop.Dispose();
    }
}

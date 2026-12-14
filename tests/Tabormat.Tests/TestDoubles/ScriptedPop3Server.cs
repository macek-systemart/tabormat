using System.IO.Pipes;
using System.Text;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// A POP3 server on a pipe (no TLS) that speaks just enough of the protocol for MailKit's <c>Pop3Client</c> and says what the test
/// scripts, among it a size in <c>LIST</c> that has nothing to do with the message it then sends (a hostile server). Every message body is made of
/// lines of 70 <c>X</c> and CRLF (72 bytes each), so a body of any length can be sent without holding it in memory, and the bytes sent are counted.
/// </summary>
public sealed class ScriptedPop3Server : IAsyncDisposable
{
    public const int LineLength = 72;

    private static readonly byte[] BodyLine = Encoding.ASCII.GetBytes(new string('X', 70) + "\r\n");

    private readonly NamedPipeServerStream _pipe;
    private readonly string _pipeName = "tabormat-test-" + Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serveLoop;
    private readonly object _gate = new();
    private readonly List<string> _commands = [];
    private long _bytesSent;

    /// <param name="messages">The messages of the mailbox, in order.</param>
    public ScriptedPop3Server(params Message[] messages)
    {
        Messages = messages;
        _pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _serveLoop = Task.Run(ServeAsync);
    }

    /// <summary>A message: its UIDL, the size <c>LIST</c> says and the length of the body <c>RETR</c> really sends (a multiple of <see cref="LineLength"/>).</summary>
    public sealed record Message(string Uidl, long DeclaredSize, long BodyLength);

    public Message[] Messages { get; }

    /// <summary>The number of messages <c>STAT</c> says when it differs from the lists (a server that lies about how many there are); null = the real number.</summary>
    public int? ReportedCount { get; init; }

    /// <summary>When above zero, <c>UIDL</c> answers with one UIDL of this many bytes that never ends its line (a server that answers without end).</summary>
    public long UidlAnswerBytes { get; init; }

    /// <summary>The client end of the connection: a pipe, not a socket, so nothing on the machine (an antivirus that filters mail protocols on the loopback) sits between the client and the server.</summary>
    public async Task<Stream> ConnectAsync()
    {
        var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(10_000);
        return client;
    }

    /// <summary>The bytes of message bodies (and of the endless answers) the server managed to write to the client.</summary>
    public long BytesSent => Interlocked.Read(ref _bytesSent);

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

        await WriteAsync(stream, "+OK scripted POP3 ready\r\n", token);
        while (await reader.ReadLineAsync(token) is { } line)
        {
            lock (_gate) _commands.Add(line);

            var parts = line.Split(' ', 2);
            switch (parts[0].ToUpperInvariant())
            {
                case "CAPA":
                    await WriteAsync(stream, "+OK\r\nUSER\r\nUIDL\r\n.\r\n", token);
                    break;
                case "USER" or "PASS":
                    await WriteAsync(stream, "+OK\r\n", token);
                    break;
                case "STAT":
                    await WriteAsync(stream, $"+OK {ReportedCount ?? Messages.Length} {Messages.Sum(m => m.DeclaredSize)}\r\n", token);
                    break;
                case "UIDL" when UidlAnswerBytes > 0:
                    await WriteAsync(stream, "+OK\r\n1 ", token);
                    await SendRepeatedAsync(stream, (byte)'u', UidlAnswerBytes, token);
                    await WriteAsync(stream, "\r\n.\r\n", token);
                    break;
                case "UIDL":
                    await WriteAsync(stream, "+OK\r\n" + string.Concat(Messages.Select((m, i) => $"{i + 1} {m.Uidl}\r\n")) + ".\r\n", token);
                    break;
                case "LIST":
                    await WriteAsync(stream, "+OK\r\n" + string.Concat(Messages.Select((m, i) => $"{i + 1} {m.DeclaredSize}\r\n")) + ".\r\n", token);
                    break;
                case "RETR":
                    await SendBodyAsync(stream, Messages[int.Parse(parts[1]) - 1], token);
                    break;
                case "QUIT":
                    await WriteAsync(stream, "+OK bye\r\n", token);
                    return;
                default:
                    await WriteAsync(stream, "-ERR not supported\r\n", token);
                    break;
            }
        }
    }

    private async Task SendBodyAsync(Stream stream, Message message, CancellationToken token)
    {
        await WriteAsync(stream, $"+OK {message.DeclaredSize} octets\r\n", token);

        // 1 000 lines (72 000 bytes) in one write.
        var chunk = new byte[BodyLine.Length * 1_000];
        for (var i = 0; i < 1_000; i++)
        {
            BodyLine.CopyTo(chunk, i * BodyLine.Length);
        }

        var remaining = message.BodyLength;
        while (remaining > 0)
        {
            var count = (int)Math.Min(remaining, chunk.Length);
            await stream.WriteAsync(chunk.AsMemory(0, count), token);
            Interlocked.Add(ref _bytesSent, count);
            remaining -= count;
        }

        await WriteAsync(stream, ".\r\n", token);
    }

    /// <summary>Sends <paramref name="length"/> bytes of <paramref name="value"/>, counted in <see cref="BytesSent"/>.</summary>
    private async Task SendRepeatedAsync(Stream stream, byte value, long length, CancellationToken token)
    {
        var chunk = new byte[65_536];
        Array.Fill(chunk, value);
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

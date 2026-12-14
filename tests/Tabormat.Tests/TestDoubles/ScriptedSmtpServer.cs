using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// An SMTP server on the loopback interface (no TLS) that speaks just enough of the protocol for MailKit's <c>SmtpClient</c> to
/// send one message and answers each command with the reply the test scripts. It lets the tests drive the real client, so the
/// exceptions they classify are the ones the library really throws (the mocks of <c>ISmtpClientWrapper</c> never reach it).
/// </summary>
public sealed class ScriptedSmtpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _acceptLoop;
    private readonly object _gate = new();
    private readonly List<string> _commands = [];
    private readonly StringBuilder _data = new();
    private readonly List<string> _messages = [];

    public ScriptedSmtpServer()
    {
        _listener.Start();
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>The server advertises <c>AUTH PLAIN</c> and accepts it with <see cref="AuthReply"/>.</summary>
    public bool AdvertiseAuth { get; init; }

    /// <summary>Further ESMTP extensions to advertise in the reply to <c>EHLO</c> (e.g. <c>PIPELINING</c>, <c>SMTPUTF8</c>).</summary>
    public string[] Extensions { get; init; } = [];

    public string AuthReply { get; init; } = "235 2.7.0 Authentication successful";
    public string MailFromReply { get; init; } = "250 2.1.0 OK";
    public string RcptToReply { get; init; } = "250 2.1.5 OK";
    public string DataReply { get; init; } = "354 End data with <CR><LF>.<CR><LF>";
    public string EndOfDataReply { get; init; } = "250 2.0.0 OK queued";

    /// <summary>The command lines the clients sent, in order (the <c>AUTH</c> credentials included, as the client sent them).</summary>
    public IReadOnlyList<string> Commands
    {
        get { lock (_gate) return [.. _commands]; }
    }

    /// <summary>The message (header and body) the client sent after <c>DATA</c>, with the terminating dot line removed.</summary>
    public string ReceivedData
    {
        get { lock (_gate) return _data.ToString(); }
    }

    /// <summary>Every message the clients sent after <c>DATA</c>, one string each (header and body, the terminating dot line removed), in the order they came.</summary>
    public IReadOnlyList<string> Messages
    {
        get { lock (_gate) return [.. _messages]; }
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                await HandleAsync(client);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or IOException)
        {
            // The test is over (the listener was stopped) or the client hung up.
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        var token = _stop.Token;
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };

        // The state of the transaction: like a real server the scripted one refuses RCPT without an accepted MAIL and DATA without
        // an accepted recipient (a pipelining client sends the commands before it has read the replies).
        var mailAccepted = false;
        var recipientsAccepted = 0;

        await writer.WriteLineAsync("220 scripted.test ESMTP");
        while (await reader.ReadLineAsync(token) is { } line)
        {
            lock (_gate) _commands.Add(line);

            switch (line.Split(' ', 2)[0].ToUpperInvariant())
            {
                case "EHLO":
                    await writer.WriteLineAsync("250-scripted.test greets you");
                    if (AdvertiseAuth) await writer.WriteLineAsync("250-AUTH PLAIN");
                    foreach (var extension in Extensions) await writer.WriteLineAsync($"250-{extension}");
                    await writer.WriteLineAsync("250 HELP");
                    break;
                case "MAIL":
                    mailAccepted = MailFromReply.StartsWith('2');
                    recipientsAccepted = 0;
                    await writer.WriteLineAsync(MailFromReply);
                    break;
                case "RCPT":
                    if (!mailAccepted)
                    {
                        await writer.WriteLineAsync("503 5.5.1 Need MAIL before RCPT");
                        break;
                    }
                    if (RcptToReply.StartsWith('2')) recipientsAccepted++;
                    await writer.WriteLineAsync(RcptToReply);
                    break;
                case "AUTH":
                    // "AUTH PLAIN <initial response>" (MailKit sends the initial response with the command)
                    await writer.WriteLineAsync(AuthReply);
                    break;
                case "DATA":
                    if (recipientsAccepted == 0)
                    {
                        await writer.WriteLineAsync("554 5.5.1 No valid recipients");
                        break;
                    }
                    await writer.WriteLineAsync(DataReply);
                    if (!DataReply.StartsWith("354", StringComparison.Ordinal)) break;
                    var message = new StringBuilder();
                    while (await reader.ReadLineAsync(token) is { } dataLine && dataLine != ".")
                    {
                        lock (_gate) _data.Append(dataLine).Append("\r\n");
                        message.Append(dataLine).Append("\r\n");
                    }
                    lock (_gate) _messages.Add(message.ToString());
                    await writer.WriteLineAsync(EndOfDataReply);
                    break;
                case "RSET" or "NOOP":
                    if (line.StartsWith("RSET", StringComparison.OrdinalIgnoreCase))
                    {
                        mailAccepted = false;
                        recipientsAccepted = 0;
                    }
                    await writer.WriteLineAsync("250 2.0.0 OK");
                    break;
                case "QUIT":
                    await writer.WriteLineAsync("221 2.0.0 Bye");
                    return;
                default:
                    await writer.WriteLineAsync("502 5.5.2 Command not recognized");
                    break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await Task.WhenAny(_acceptLoop, Task.Delay(TimeSpan.FromSeconds(5)));
        _stop.Dispose();
    }
}

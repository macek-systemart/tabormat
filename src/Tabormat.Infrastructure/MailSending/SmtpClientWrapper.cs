using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Tabormat.Infrastructure.Services;

namespace Tabormat.Infrastructure.MailSending;

public class SmtpClientWrapper : ISmtpClientWrapper
{
    private SmtpClient? _client;
    private int _timeout = 100_000; // MailKit's default

    // The client is made by the connect that is called: the SMTP server of the instance gets the plain MailKit client (its default check of the
    // certificate), a server an organizer named the client whose check fetches nothing from the network (ExternalSmtpClient).
    private SmtpClient Client => _client ?? throw new InvalidOperationException("The client is not connected.");

    public int Timeout
    {
        get => _client?.Timeout ?? _timeout;
        set
        {
            _timeout = value;
            if (_client is not null)
            {
                _client.Timeout = value;
            }
        }
    }

    public Task ConnectAsync(string host, int port, SecureSocketOptions options, CancellationToken cancellationToken = default)
    {
        _client = new SmtpClient { Timeout = _timeout };
        return _client.ConnectAsync(host, port, options, cancellationToken);
    }

    // The socket overload is the way to a server an organizer named (the caller connected it to the address its guard checked): its certificate is checked
    // without fetching anything from the addresses it names (ExternalSmtpClient). The SMTP server of the instance goes through the overload above.
    public Task ConnectAsync(Socket socket, string host, int port, SecureSocketOptions options, CancellationToken cancellationToken = default)
    {
        _client = new ExternalSmtpClient { Timeout = _timeout };
        return _client.ConnectAsync(socket, host, port, options, cancellationToken);
    }

    public Task AuthenticateAsync(string userName, string password, CancellationToken cancellationToken = default)
        => Client.AuthenticateAsync(userName, password, cancellationToken);

    public async Task<string?> SendAsync(MimeMessage message, CancellationToken cancellationToken = default)
    {
        var result = await Client.SendAsync(message, cancellationToken);
        return result.ResponseText;
    }

    public Task DisconnectAsync(bool quit, CancellationToken cancellationToken = default)
        => Client.DisconnectAsync(quit, cancellationToken);

    public void Dispose()
    {
        _client?.Dispose();
        GC.SuppressFinalize(this);
    }
}

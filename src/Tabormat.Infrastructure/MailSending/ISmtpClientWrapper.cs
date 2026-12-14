using System.Net.Sockets;
using MailKit.Security;
using MimeKit;

namespace Tabormat.Infrastructure.MailSending;

public interface ISmtpClientWrapper : IDisposable
{
    int Timeout { get; set; }
    /// <summary>Connects to the SMTP server of the instance and secures the connection as <paramref name="options"/> says (<see cref="MailTransportSecurity"/>).</summary>
    Task ConnectAsync(string host, int port, SecureSocketOptions options, CancellationToken cancellationToken = default);
    Task AuthenticateAsync(string userName, string password, CancellationToken cancellationToken = default);

    /// <summary>
    /// Connects over a socket the caller has already connected (to an address its guard checked) and secures it as <paramref name="options"/> says;
    /// <paramref name="host"/> is only the TLS server name and the name the certificate is checked against (D-095). This is the way to a server an
    /// organizer named, so its certificate is checked without fetching anything from the addresses the certificate names (no AIA download, no CRL or OCSP).
    /// </summary>
    Task ConnectAsync(Socket socket, string host, int port, SecureSocketOptions options, CancellationToken cancellationToken = default);

    /// <summary>Sends the message and returns the text the server answered with (SES: <c>Ok {id}</c>), which names the id of the message there.</summary>
    Task<string?> SendAsync(MimeMessage message, CancellationToken cancellationToken = default);
    Task DisconnectAsync(bool quit, CancellationToken cancellationToken = default);
}

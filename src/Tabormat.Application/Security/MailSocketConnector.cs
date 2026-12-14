using System.Net;
using System.Net.Sockets;

namespace Tabormat.Application.Security;

/// <summary>
/// Opens the TCP connection to a mail server the <see cref="IExternalMailHostPolicy"/> has accepted, to the addresses it checked and
/// not to the name (DNS rebinding: a name that answers with a public address for the check and with an internal one a moment later).
/// The caller hands the connected socket and the original host name to the mail client (MailKit's <c>ConnectAsync(Socket, host, port, …)</c>),
/// which takes the TLS server name and checks the certificate against that name.
/// </summary>
public static class MailSocketConnector
{
    /// <summary>
    /// Tries the addresses in the order they resolved and returns the first connected socket; when none connects, throws the error of
    /// the last one. The caller owns the socket. Bound by <paramref name="cancellationToken"/>, so the caller sets the deadline.
    /// </summary>
    public static async Task<Socket> ConnectAsync(ValidatedMailEndpoint endpoint, CancellationToken cancellationToken)
    {
        Exception? last = null;
        foreach (var address in endpoint.Addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, endpoint.Port), cancellationToken);
                return socket;
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                socket.Dispose();
                last = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw last ?? new SocketException((int)SocketError.HostNotFound);
    }
}

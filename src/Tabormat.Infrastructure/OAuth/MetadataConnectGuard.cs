using System.Net;
using System.Net.Sockets;
using Tabormat.Application.Security;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>
/// The guard refused the connection (a port that is not 443, an address that is not public): a rule, not a failure of the network, so asking again changes
/// nothing. It is an <see cref="HttpRequestException"/> because that is what the handler passes on, wrapped, from a connect callback.
/// </summary>
public sealed class ClientMetadataBlockedException(string message) : HttpRequestException(message);

/// <summary>
/// The SSRF guard of the download of a client ID metadata document (D-108), run where the connection is made. The address to connect to is resolved
/// here, every address is checked (<see cref="ExternalMailHostPolicy.IsPublicAddress"/>: one forbidden address refuses the whole host) and the socket
/// is opened to exactly those addresses, so a DNS answer that changes between a check and the connect (rebinding) cannot lead the connection anywhere
/// the check did not see. A check made before the request and a connect by name afterwards would not hold. The port is 443 and nothing else.
/// </summary>
public sealed class MetadataConnectGuard
{
    public const int HttpsPort = 443;

    private readonly IMailHostResolver _resolver;
    private readonly Func<IPAddress, bool> _isAllowedAddress;
    private readonly int _port;

    public MetadataConnectGuard(IMailHostResolver resolver)
        : this(resolver, ExternalMailHostPolicy.IsPublicAddress, HttpsPort)
    {
    }

    /// <summary>Tests only: another address rule and port (a listener on loopback proves that the connection goes to the checked address).</summary>
    internal MetadataConnectGuard(IMailHostResolver resolver, Func<IPAddress, bool> isAllowedAddress, int port)
    {
        _resolver = resolver;
        _isAllowedAddress = isAllowedAddress;
        _port = port;
    }

    /// <summary>The addresses the host may be connected to (all public), in the order they resolved. Throws when the port, the host or any address is not allowed.</summary>
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, int port, CancellationToken cancellationToken)
    {
        if (port != _port)
        {
            throw new ClientMetadataBlockedException("The port of a client metadata document must be 443.");
        }

        // An address in any notation the parser accepts (2130706433, 0x7f.1, 127.1) is the address it is, and is held to the same rules.
        IReadOnlyList<IPAddress> addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await _resolver.ResolveAsync(host, cancellationToken);
        if (addresses.Count == 0)
        {
            throw new HttpRequestException("The host of a client metadata document does not resolve.");
        }

        if (!addresses.All(_isAllowedAddress))
        {
            throw new ClientMetadataBlockedException("The host of a client metadata document resolves to an address that is not public.");
        }

        return addresses;
    }

    /// <summary>The <c>ConnectCallback</c> of the <see cref="SocketsHttpHandler"/> that downloads the document; the handler adds TLS (for the original host name) on the stream.</summary>
    public async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await ResolveAsync(endpoint.Host, endpoint.Port, cancellationToken);
        try
        {
            var socket = await MailSocketConnector.ConnectAsync(new ValidatedMailEndpoint(endpoint.Host, endpoint.Port, addresses), cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch (SocketException ex)
        {
            throw new HttpRequestException("The host of a client metadata document cannot be reached.", ex);
        }
    }
}

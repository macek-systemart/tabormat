using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Application.Security;

/// <summary>The protocol an organizer's own mail server is used for; each has its standard ports.</summary>
public enum MailProtocol
{
    Smtp,
    Imap,
    Pop3
}

/// <summary>
/// A mail server the policy has accepted: the original <see cref="Host"/> (for the TLS server name and the certificate check) and
/// the addresses it resolved to, every one of them checked. Connect to these addresses, never to the name again
/// (<see cref="MailSocketConnector"/>), otherwise a DNS answer that changes between the check and the connection (rebinding) would
/// lead the connection somewhere the check never saw.
/// </summary>
public sealed record ValidatedMailEndpoint(string Host, int Port, IReadOnlyList<IPAddress> Addresses);

/// <summary>Resolves a host name; the policy takes it as an interface so tests answer without a network.</summary>
public interface IMailHostResolver
{
    Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken);
}

public sealed class DnsMailHostResolver : IMailHostResolver
{
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        try
        {
            return await Dns.GetHostAddressesAsync(host, cancellationToken);
        }
        catch (SocketException)
        {
            return [];
        }
    }
}

/// <summary>
/// SSRF guard for every connection the platform makes to a mail server an organizer named (SMTP test and sending now, IMAP/POP3
/// polling in E5; D-095). Without it an organizer could point the server at the platform's own network (the database, the
/// cloud metadata service at 169.254.169.254) and read the answer out of the error messages.
/// <para>
/// The rules: the port is a standard one of the protocol; the host is a dotted DNS name or an IP literal (a name without a dot and the
/// names of private zones are refused before any DNS query); every address the name resolves to must be public (one forbidden
/// address refuses the whole host, so a name cannot hide an internal address among public ones); an IP literal is held to the same
/// rules. Forbidden: unspecified, loopback, RFC 1918, CGNAT 100.64/10, link-local, documentation and benchmarking ranges, multicast,
/// reserved/broadcast, IPv6 outside the global unicast 2000::/3 (so ULA, link-local, NAT64, IPv4-compatible and site-local too) and
/// the special parts of it (Teredo and the IETF block 2001::/23, 2001:db8::/32, 6to4 2002::/16, 3fff::/20); IPv4-mapped IPv6
/// is checked as the IPv4 address it carries.
/// </para>
/// <para>
/// <c>MailSecurity:AllowPrivateHosts</c> (only Development, E2E and IntegrationTests, <see cref="MailSecuritySettingsValidator"/>)
/// lifts the address, the name and the port rules so the test mail servers in Docker and on loopback can be used.
/// </para>
/// </summary>
public interface IExternalMailHostPolicy
{
    /// <summary>The dev/e2e relaxation (<c>MailSecurity:AllowPrivateHosts</c>) is on: the sender also lets a server without TLS through.</summary>
    bool IsRelaxed { get; }

    /// <exception cref="MailHostNotAllowedException">The host or the port is not allowed.</exception>
    Task<ValidatedMailEndpoint> ValidateAsync(string host, int port, MailProtocol protocol, CancellationToken cancellationToken = default);
}

public sealed class ExternalMailHostPolicy(IMailHostResolver resolver, IOptions<MailSecuritySettings> options) : IExternalMailHostPolicy
{
    private static readonly TimeSpan DnsTimeout = TimeSpan.FromSeconds(5);

    private static readonly Dictionary<MailProtocol, int[]> StandardPorts = new()
    {
        [MailProtocol.Smtp] = [25, 465, 587, 2525],
        [MailProtocol.Imap] = [993, 143],
        [MailProtocol.Pop3] = [995, 110]
    };

    private static readonly string[] InternalSuffixes =
        ["localhost", "local", "localdomain", "internal", "lan", "home.arpa", "intranet", "corp", "private"];

    private static readonly IPNetwork[] BlockedIPv4 = Parse(
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24",
        "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4");

    private static readonly IPNetwork GlobalUnicastIPv6 = IPNetwork.Parse("2000::/3");

    private static readonly IPNetwork[] BlockedIPv6 = Parse("2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20");

    private readonly bool _relaxed = options.Value.AllowPrivateHosts;

    public bool IsRelaxed => _relaxed;

    public async Task<ValidatedMailEndpoint> ValidateAsync(string host, int port, MailProtocol protocol, CancellationToken cancellationToken = default)
    {
        if (port is < 1 or > 65535 || (!_relaxed && !StandardPorts[protocol].Contains(port)))
        {
            throw new MailHostNotAllowedException(MailHostRejection.PortNotAllowed);
        }

        var name = NormalizeHost(host);
        if (IPAddress.TryParse(name, out var literal))
        {
            // An address in any notation the parser accepts (2130706433, 0x7f.1, 127.1) is the address it is; the rules apply to that.
            return Check(name, port, [literal]);
        }

        if (!_relaxed && !HasPublicNameShape(name))
        {
            throw new MailHostNotAllowedException(MailHostRejection.InternalHostName);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DnsTimeout);
        IReadOnlyList<IPAddress> addresses;
        try
        {
            addresses = await resolver.ResolveAsync(name, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MailHostNotAllowedException(MailHostRejection.NotResolvable);
        }

        return Check(name, port, addresses);
    }

    /// <summary>True when the address is one the platform may connect to: public, global unicast. Exposed for the tests of the table.</summary>
    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => !BlockedIPv4.Any(n => n.Contains(address)),
            AddressFamily.InterNetworkV6 => GlobalUnicastIPv6.Contains(address) && !BlockedIPv6.Any(n => n.Contains(address)),
            _ => false
        };
    }

    private ValidatedMailEndpoint Check(string host, int port, IReadOnlyList<IPAddress> addresses)
    {
        if (addresses.Count == 0)
        {
            throw new MailHostNotAllowedException(MailHostRejection.NotResolvable);
        }

        if (!_relaxed && !addresses.All(IsPublicAddress))
        {
            throw new MailHostNotAllowedException(MailHostRejection.AddressNotAllowed);
        }

        return new ValidatedMailEndpoint(host, port, addresses);
    }

    /// <summary>The host without a trailing dot and the brackets of an IPv6 literal, lower case, a Unicode name as punycode.</summary>
    private static string NormalizeHost(string? host)
    {
        var name = host?.Trim() ?? string.Empty;
        if (name.Length > 2 && name[0] == '[' && name[^1] == ']')
        {
            name = name[1..^1];
        }

        name = name.TrimEnd('.');
        if (name.Length is 0 or > 253 || name.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '/' or '\\' or '@' or '?' or '#' or '%' or '"' or '\''))
        {
            throw new MailHostNotAllowedException(MailHostRejection.InvalidHost);
        }

        if (name.Any(c => c > 127))
        {
            try
            {
                name = new IdnMapping().GetAscii(name);
            }
            catch (ArgumentException)
            {
                throw new MailHostNotAllowedException(MailHostRejection.InvalidHost);
            }
        }

        // A colon is only in an IPv6 literal, which the caller parses before it asks for a name.
        if (name.Contains(':') && !IPAddress.TryParse(name, out _))
        {
            throw new MailHostNotAllowedException(MailHostRejection.InvalidHost);
        }

        return name.ToLower(CultureInfo.InvariantCulture);
    }

    private static bool HasPublicNameShape(string name)
    {
        var labels = name.Split('.');
        if (labels.Length < 2)
        {
            return false;
        }

        if (labels.Any(l => l.Length is 0 or > 63 || l[0] == '-' || l[^1] == '-' || !l.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')))
        {
            throw new MailHostNotAllowedException(MailHostRejection.InvalidHost);
        }

        return !InternalSuffixes.Any(s => name == s || name.EndsWith("." + s, StringComparison.Ordinal));
    }

    private static IPNetwork[] Parse(params string[] cidrs) => [.. cidrs.Select(IPNetwork.Parse)];
}

namespace Tabormat.Api.Mcp;

/// <summary>
/// What a text of an AI call may name without the person at the keyboard (D-120, R3): the bank accounts, the sites, the exact addresses and the e-mail addresses that are the
/// organizer's own or the platform's, in the canonical form <see cref="McpOutboundTextGuard"/> compares them in. It is built per call by <see cref="McpTextAllowanceProvider"/> from the
/// data of the caller and from nothing else: the text of a tool has no stored version that could widen it (D-120, fourth correction round).
/// </summary>
/// <param name="Accounts">Canonical bank accounts (<c>prefix-number/bank</c> without zeros in front) and IBANs (upper case, no spaces).</param>
/// <param name="Hosts">Hosts in ASCII (punycode) form, lower case, without a leading <c>www.</c>. Every address on such a host is allowed, whatever its path.</param>
/// <param name="Mails">E-mail addresses, lower case, domain in ASCII form.</param>
/// <param name="Links">Exact addresses (<see cref="McpOutboundTextGuard.LinkKeyOf"/>: the host and the normalized path, no query) that are allowed on a host that is not allowed as a whole: the logo of
/// the organizer on the host of the API, which is no allowed host otherwise.</param>
public sealed record McpTextAllowance(
    IReadOnlySet<string> Accounts, IReadOnlySet<string> Hosts, IReadOnlySet<string> Mails, IReadOnlySet<string> Links)
{
    public static McpTextAllowance Empty { get; } = new(Set(), Set(), Set(), Set());

    public McpTextAllowance(IReadOnlySet<string> accounts, IReadOnlySet<string> hosts, IReadOnlySet<string> mails)
        : this(accounts, hosts, mails, Set())
    {
    }

    /// <summary>This allowance and everything <paramref name="other"/> allows.</summary>
    public McpTextAllowance Union(McpTextAllowance other) => new(
        Set(Accounts.Concat(other.Accounts)),
        Set(Hosts.Concat(other.Hosts)),
        Set(Mails.Concat(other.Mails)),
        Set(Links.Concat(other.Links)));

    /// <summary>
    /// This allowance with the given accounts (any written form), web addresses or hosts, e-mail addresses and exact addresses added (<paramref name="links"/> are full addresses,
    /// judged with their path; a web address in <paramref name="webs"/> allows its whole host).
    /// </summary>
    public McpTextAllowance With(IEnumerable<string?> accounts, IEnumerable<string?> webs, IEnumerable<string?> mails, IEnumerable<string?>? links = null)
    {
        var allowance = this;
        var keys = Set(allowance.Accounts);
        foreach (var account in accounts)
        {
            keys.UnionWith(McpOutboundTextGuard.AccountKeysOf(account));
        }

        var hosts = Set(allowance.Hosts);
        foreach (var web in webs)
        {
            if (McpOutboundTextGuard.HostOfAddress(web) is { } host)
            {
                hosts.Add(host);
            }
        }

        var addresses = Set(allowance.Mails);
        foreach (var mail in mails)
        {
            if (McpOutboundTextGuard.NormalizeMail(mail) is { } address)
            {
                addresses.Add(address);
            }
        }

        var exact = Set(allowance.Links);
        foreach (var link in links ?? [])
        {
            if (McpOutboundTextGuard.LinkKeyOf(link) is { } key)
            {
                exact.Add(key);
            }
        }

        return allowance with { Accounts = keys, Hosts = hosts, Mails = addresses, Links = exact };
    }

    private static HashSet<string> Set(IEnumerable<string>? values = null) => new(values ?? [], StringComparer.Ordinal);
}

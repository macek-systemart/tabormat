using System.Net;
using ARSoft.Tools.Net;
using ARSoft.Tools.Net.Dns;
using ARSoft.Tools.Net.Spf;
using MimeKit.Cryptography;
using Tabormat.Application.Settings;
using ArsoftDnsClient = ARSoft.Tools.Net.Dns.DnsClient;
using ArsoftDnsResolver = ARSoft.Tools.Net.Dns.IDnsResolver;

namespace Tabormat.Infrastructure.Services.SenderVerification;

/// <summary>
/// <see cref="ISpfChecker"/> on ARSoft.Tools.Net: the only .NET library with a complete <c>check_host</c> (D-089). The DNS resolver is
/// injected, the production one is a stub resolver on the configured DNS servers with the per-query timeout.
/// </summary>
internal sealed class ArsoftSpfChecker(ArsoftDnsResolver resolver) : ISpfChecker, IDisposable
{
    public static ArsoftSpfChecker Create(MailVerificationSettings settings)
    {
        // Without a configured server the system ones; with none at all every lookup fails and SPF is a temporary error.
        List<IPAddress> servers = settings.DnsServers.Length > 0
            ? [.. settings.DnsServers.Select(IPAddress.Parse)]
            : ArsoftDnsClient.GetLocalConfiguredDnsServers();

        return new ArsoftSpfChecker(new DnsStubResolver(servers, settings.DnsQueryTimeoutSeconds * 1000));
    }

    public async Task<SpfCheckResult> CheckAsync(
        IPAddress clientIp, string? helo, string domain, string sender, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // RFC 7208 §4.3: a malformed domain is "none", the record is not even looked up (ARSoft parses almost anything as a name).
        if (!IsValidDomain(domain))
        {
            return new SpfCheckResult(SpfStatus.None, domain, "The domain is not a valid DNS name.");
        }

        // A fresh validator per check: it keeps the state of the evaluation (DNS lookup counter) in its properties.
        var validator = new SpfValidator { DnsResolver = resolver };
        if (helo is not null && IsValidDomain(helo))
        {
            validator.HeloDomain = DomainName.Parse(helo);
        }

        var result = await validator.CheckHostAsync(clientIp, DomainName.Parse(domain), sender, expandExplanation: false, cancellationToken)
            .ConfigureAwait(false);

        // ARSoft turns every failure of the resolver, a cancellation included, into a temporary error: a cancelled check is no result.
        cancellationToken.ThrowIfCancellationRequested();
        return new SpfCheckResult(Map(result.Result), domain, result.Explanation);
    }

    /// <summary>
    /// A multi-label name of at most 253 characters whose labels are 1 to 63 letters, digits, hyphens or underscores (RFC 7208 §4.3;
    /// an underscore is not a host name character, but names like <c>_spf.example.com</c> exist). A trailing dot is allowed.
    /// </summary>
    internal static bool IsValidDomain(string domain)
    {
        var name = domain.TrimEnd('.');
        return name.Length is > 0 and <= 253
            && name.Contains('.', StringComparison.Ordinal)
            && name.Split('.').All(label => label.Length is > 0 and <= 63 && label.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
    }

    public void Dispose() => resolver.Dispose();

    internal static SpfStatus Map(SpfQualifier qualifier) => qualifier switch
    {
        SpfQualifier.Pass => SpfStatus.Pass,
        SpfQualifier.Fail => SpfStatus.Fail,
        SpfQualifier.SoftFail => SpfStatus.SoftFail,
        SpfQualifier.Neutral => SpfStatus.Neutral,
        SpfQualifier.None => SpfStatus.None,
        SpfQualifier.TempError => SpfStatus.TempError,
        SpfQualifier.PermError => SpfStatus.PermError,
        _ => SpfStatus.PermError,
    };
}

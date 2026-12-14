using Tabormat.Application.Models;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Services.SenderVerification;

/// <summary>
/// How the checks of a sender add up to the summary status and the sentence for the organizer (D-094). Pure: the same detail always
/// gives the same result, no MimeKit and no DNS.
/// </summary>
internal static class SenderVerificationRules
{
    private const int MaxDomainLength = 253;

    /// <summary>
    /// The summary of the checks:
    /// <list type="bullet">
    /// <item>DMARC pass = <see cref="SenderVerificationStatus.Verified"/>;</item>
    /// <item>DMARC temporary error = <see cref="SenderVerificationStatus.Unknown"/> (DNS failed, nothing can be said);</item>
    /// <item>DMARC fail with SPF evaluated = <see cref="SenderVerificationStatus.Failed"/>: the From domain neither signed the message nor sent it;</item>
    /// <item>a DKIM signature that fails while no other DKIM signature and no SPF check passed = <see cref="SenderVerificationStatus.Failed"/>
    /// (also without a DMARC policy): the message was changed after signing or the signature is forged;</item>
    /// <item>anything else (no DMARC policy, unusable From, DMARC that fails without SPF evaluated) = <see cref="SenderVerificationStatus.Unverified"/>.</item>
    /// </list>
    /// </summary>
    public static SenderVerificationResult Summarize(SpfCheck spf, IReadOnlyList<DkimCheck> dkim, DmarcCheck dmarc)
    {
        var domain = Clean(dmarc.AuthorDomain);

        var (status, cause, reason) = dmarc.Status switch
        {
            DmarcOutcome.Pass => (SenderVerificationStatus.Verified, SenderVerificationCause.None, VerifiedReason(domain, dmarc)),
            DmarcOutcome.TempError => UnknownOf(SenderVerificationCause.DnsTemporaryFailure),
            DmarcOutcome.NotEvaluated => UnknownOf(SenderVerificationCause.Error),
            _ => Unsuccessful(spf, dkim, dmarc.Status, domain),
        };

        return new SenderVerificationResult(status, reason, cause, spf, dkim, dmarc);
    }

    /// <summary>The result of a verification that did not run or did not finish.</summary>
    public static SenderVerificationResult Unknown(SenderVerificationCause cause) =>
        SenderVerificationResult.Unknown(cause, UnknownReason(cause));

    /// <summary>Strips control characters and caps the length of a domain name or selector that came from a message header.</summary>
    public static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var cleaned = new string(value.Trim().Where(c => !char.IsControl(c)).Take(MaxDomainLength).ToArray());
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static (SenderVerificationStatus, SenderVerificationCause, string) UnknownOf(SenderVerificationCause cause) =>
        (SenderVerificationStatus.Unknown, cause, UnknownReason(cause));

    private static string UnknownReason(SenderVerificationCause cause) => cause switch
    {
        SenderVerificationCause.Disabled => "Odesílatele se neověřovalo: ověřování je vypnuté.",
        SenderVerificationCause.DnsTemporaryFailure => "Odesílatele se nepodařilo ověřit: dočasná chyba při dotazu na DNS.",
        SenderVerificationCause.Timeout => "Odesílatele se nepodařilo ověřit: ověření trvalo příliš dlouho.",
        _ => "Odesílatele se nepodařilo ověřit: neočekávaná chyba.",
    };

    private static (SenderVerificationStatus, SenderVerificationCause, string) Unsuccessful(
        SpfCheck spf, IReadOnlyList<DkimCheck> dkim, DmarcOutcome dmarc, string? domain)
    {
        var spfEvaluated = spf.Status != SpfOutcome.NotEvaluated;

        if (dmarc == DmarcOutcome.Fail && spfEvaluated)
        {
            return (SenderVerificationStatus.Failed, SenderVerificationCause.None,
                $"Odesílatel může být podvržený: zpráva se tváří jako od domény {domain}, ale ta ji nepodepsala (DKIM) ani neodeslala ze svého serveru (SPF).");
        }

        // An invalid signature is evidence of its own, DMARC policy or not; another passing signature or SPF check outweighs it
        // (a mailing list that appends a footer breaks the original signature but adds its own).
        var broken = dkim.FirstOrDefault(d => d.Status == DkimOutcome.Fail);
        if (broken is not null && dkim.All(d => d.Status != DkimOutcome.Pass) && spf.Status != SpfOutcome.Pass)
        {
            return (SenderVerificationStatus.Failed, SenderVerificationCause.None,
                $"Odesílatel může být podvržený: podpis DKIM domény {Clean(broken.Domain) ?? "neuvedené"} je neplatný " +
                "(zpráva se po podpisu změnila, nebo podpis nepatří klíči domény).");
        }

        var reason = (dmarc, domain) switch
        {
            (_, null) => "Odesílatel nebyl ověřen: zpráva nemá použitelnou adresu odesílatele (hlavička From).",
            (DmarcOutcome.Fail, _) => $"Odesílatel nebyl ověřen: doména {domain} zprávu nepodepsala a SPF nešlo vyhodnotit.",
            (DmarcOutcome.PermError, _) => $"Odesílatel nebyl ověřen: zprávu ani politiku DMARC domény {domain} nelze vyhodnotit.",
            _ => $"Odesílatel nebyl ověřen: doména {domain} nepublikuje politiku DMARC, takže nejde potvrdit, že zprávu poslala ona.",
        };
        return (SenderVerificationStatus.Unverified, SenderVerificationCause.None, reason);
    }

    private static string VerifiedReason(string? domain, DmarcCheck dmarc)
    {
        var how = (dmarc.DkimAligned, dmarc.SpfAligned) switch
        {
            (true, true) => "podpis DKIM i SPF",
            (true, false) => "podpis DKIM",
            _ => "SPF",
        };
        return $"Odesílatel ověřen: zpráva prošla kontrolou DMARC domény {domain} ({how}).";
    }
}

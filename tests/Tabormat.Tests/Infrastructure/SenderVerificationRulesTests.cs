using Tabormat.Application.Models;
using Tabormat.Infrastructure.Services.SenderVerification;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Infrastructure;

/// <summary>The table of D-094: how SPF, DKIM and DMARC add up to the summary status. Pure, no MimeKit, no DNS.</summary>
[TestFixture]
public class SenderVerificationRulesTests
{
    private static readonly DkimCheck Signed = new("example.test", "s1", DkimOutcome.Pass);
    private static readonly DkimCheck Broken = new("example.test", "s1", DkimOutcome.Fail);

    private static SpfCheck Spf(SpfOutcome status) => new(status, status == SpfOutcome.NotEvaluated ? null : "example.test");

    private static DmarcCheck Dmarc(DmarcOutcome status, string? domain = "example.test", bool dkim = false, bool spf = false) =>
        new(status, status is DmarcOutcome.None or DmarcOutcome.NotEvaluated ? null : DmarcPolicyKind.Reject, domain, dkim, spf);

    private static IEnumerable<TestCaseData> Table()
    {
        // DMARC pass is the only way to Verified, whatever the rest says.
        yield return Case("dmarc pass", Spf(SpfOutcome.Fail), [Broken], Dmarc(DmarcOutcome.Pass, dkim: true), SenderVerificationStatus.Verified);
        yield return Case("dmarc pass by spf", Spf(SpfOutcome.Pass), [], Dmarc(DmarcOutcome.Pass, spf: true), SenderVerificationStatus.Verified);

        // DMARC fail with SPF evaluated: the From domain neither signed nor sent it.
        yield return Case("dmarc fail", Spf(SpfOutcome.Fail), [], Dmarc(DmarcOutcome.Fail), SenderVerificationStatus.Failed);
        yield return Case("dmarc fail, spf softfail", Spf(SpfOutcome.SoftFail), [Signed], Dmarc(DmarcOutcome.Fail), SenderVerificationStatus.Failed);
        yield return Case("dmarc fail, spf none", Spf(SpfOutcome.None), [], Dmarc(DmarcOutcome.Fail), SenderVerificationStatus.Failed);

        // ... but without SPF evaluated (IMAP/POP3) it only could not be confirmed.
        yield return Case("dmarc fail, no envelope", Spf(SpfOutcome.NotEvaluated), [], Dmarc(DmarcOutcome.Fail), SenderVerificationStatus.Unverified);
        yield return Case("dmarc fail, no envelope, broken signature", Spf(SpfOutcome.NotEvaluated), [Broken], Dmarc(DmarcOutcome.Fail), SenderVerificationStatus.Failed);

        // A temporary error says nothing.
        yield return Case("dmarc temp error", Spf(SpfOutcome.Pass), [Signed], Dmarc(DmarcOutcome.TempError), SenderVerificationStatus.Unknown);

        // No policy: unverified, unless a signature is broken and nothing else passes.
        yield return Case("no dmarc", Spf(SpfOutcome.Pass), [Signed], Dmarc(DmarcOutcome.None), SenderVerificationStatus.Unverified);
        yield return Case("no dmarc, nothing at all", Spf(SpfOutcome.NotEvaluated), [], Dmarc(DmarcOutcome.None), SenderVerificationStatus.Unverified);
        yield return Case("no dmarc, spf fail", Spf(SpfOutcome.Fail), [], Dmarc(DmarcOutcome.None), SenderVerificationStatus.Unverified);
        yield return Case("no dmarc, broken signature", Spf(SpfOutcome.None), [Broken], Dmarc(DmarcOutcome.None), SenderVerificationStatus.Failed);
        yield return Case("no dmarc, broken signature, spf pass", Spf(SpfOutcome.Pass), [Broken], Dmarc(DmarcOutcome.None), SenderVerificationStatus.Unverified);
        yield return Case("no dmarc, broken and good signature", Spf(SpfOutcome.None), [Broken, Signed], Dmarc(DmarcOutcome.None), SenderVerificationStatus.Unverified);
        yield return Case("no dmarc, signature rejected by policy", Spf(SpfOutcome.None), [new DkimCheck("example.test", "s1", DkimOutcome.Policy)], Dmarc(DmarcOutcome.None), SenderVerificationStatus.Unverified);
        yield return Case("no dmarc, key missing", Spf(SpfOutcome.None), [new DkimCheck("example.test", "s1", DkimOutcome.PermError)], Dmarc(DmarcOutcome.None), SenderVerificationStatus.Unverified);

        // A DMARC that cannot be evaluated (several From headers, a broken record) is not a verification either.
        yield return Case("dmarc perm error", Spf(SpfOutcome.Pass), [Signed], Dmarc(DmarcOutcome.PermError), SenderVerificationStatus.Unverified);
        yield return Case("no author domain", Spf(SpfOutcome.Pass), [], Dmarc(DmarcOutcome.PermError, domain: null), SenderVerificationStatus.Unverified);
    }

    private static TestCaseData Case(string name, SpfCheck spf, DkimCheck[] dkim, DmarcCheck dmarc, SenderVerificationStatus expected) =>
        new TestCaseData(spf, dkim, dmarc, expected).SetName(name);

    [TestCaseSource(nameof(Table))]
    public void Summarize_FollowsTheTable(SpfCheck spf, DkimCheck[] dkim, DmarcCheck dmarc, SenderVerificationStatus expected)
    {
        var result = SenderVerificationRules.Summarize(spf, dkim, dmarc);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(expected));
            Assert.That(result.Reason, Is.Not.Empty);
            Assert.That(result.Spf, Is.EqualTo(spf), "the detail comes through unchanged");
            Assert.That(result.Dkim, Is.EqualTo(dkim));
            Assert.That(result.Dmarc, Is.EqualTo(dmarc));
            Assert.That(result.Cause, Is.EqualTo(
                expected == SenderVerificationStatus.Unknown ? SenderVerificationCause.DnsTemporaryFailure : SenderVerificationCause.None));
        });
    }

    [TestCase(SenderVerificationCause.Disabled, "Odesílatele se neověřovalo: ověřování je vypnuté.")]
    [TestCase(SenderVerificationCause.DnsTemporaryFailure, "Odesílatele se nepodařilo ověřit: dočasná chyba při dotazu na DNS.")]
    [TestCase(SenderVerificationCause.Timeout, "Odesílatele se nepodařilo ověřit: ověření trvalo příliš dlouho.")]
    [TestCase(SenderVerificationCause.Error, "Odesílatele se nepodařilo ověřit: neočekávaná chyba.")]
    public void Unknown_HasAReasonPerCause_AndNoDetail(SenderVerificationCause cause, string reason)
    {
        var result = SenderVerificationRules.Unknown(cause);

        Assert.That(result, Is.EqualTo(SenderVerificationResult.Unknown(cause, reason)));
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unknown));
            Assert.That(result.Spf.Status, Is.EqualTo(SpfOutcome.NotEvaluated));
            Assert.That(result.Dkim, Is.Empty);
            Assert.That(result.Dmarc.Status, Is.EqualTo(DmarcOutcome.NotEvaluated));
        });
    }

    // The sentences are what the organizer reads: each reason names the domain it is about.
    [Test]
    public void Reasons_NameTheDomainAndTellWhatHappened()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                SenderVerificationRules.Summarize(Spf(SpfOutcome.Pass), [Signed], Dmarc(DmarcOutcome.Pass, "gmail.com", dkim: true, spf: true)).Reason,
                Is.EqualTo("Odesílatel ověřen: zpráva prošla kontrolou DMARC domény gmail.com (podpis DKIM i SPF)."));
            Assert.That(
                SenderVerificationRules.Summarize(Spf(SpfOutcome.Fail), [], Dmarc(DmarcOutcome.Fail, "gmail.com")).Reason,
                Is.EqualTo("Odesílatel může být podvržený: zpráva se tváří jako od domény gmail.com, ale ta ji nepodepsala (DKIM) ani neodeslala ze svého serveru (SPF)."));
            Assert.That(
                SenderVerificationRules.Summarize(Spf(SpfOutcome.NotEvaluated), [], Dmarc(DmarcOutcome.Fail, "gmail.com")).Reason,
                Is.EqualTo("Odesílatel nebyl ověřen: doména gmail.com zprávu nepodepsala a SPF nešlo vyhodnotit."));
            Assert.That(
                SenderVerificationRules.Summarize(Spf(SpfOutcome.None), [Broken], Dmarc(DmarcOutcome.None)).Reason,
                Does.StartWith("Odesílatel může být podvržený: podpis DKIM domény example.test je neplatný"));
            Assert.That(
                SenderVerificationRules.Summarize(Spf(SpfOutcome.None), [], Dmarc(DmarcOutcome.PermError, "gmail.com")).Reason,
                Is.EqualTo("Odesílatel nebyl ověřen: zprávu ani politiku DMARC domény gmail.com nelze vyhodnotit."));
        });
    }

    // Domains and selectors come out of message headers, anybody can put anything there: they are cut and cleaned before they are stored.
    [Test]
    public void Clean_StripsControlCharacters_AndCapsTheLength()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SenderVerificationRules.Clean(null), Is.Null);
            Assert.That(SenderVerificationRules.Clean("  "), Is.Null);
            Assert.That(SenderVerificationRules.Clean("\r\n\t"), Is.Null);
            Assert.That(SenderVerificationRules.Clean(" example.test\r\nBcc: x"), Is.EqualTo("example.testBcc: x"));
            Assert.That(SenderVerificationRules.Clean(new string('a', 1000)), Has.Length.EqualTo(253));
        });
    }
}

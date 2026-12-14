using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MimeKit;
using MimeKit.Cryptography;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Services.SenderVerification;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The verification of the sender of an incoming message (D-094) end to end: real MimeKit DKIM and DMARC over a dictionary of DNS
/// records, a fake SPF checker. No network.
/// </summary>
[TestFixture]
public class SenderVerifierTests
{
    private const string DmarcName = "_dmarc.example.test";
    private static readonly SenderEnvelope Envelope = new(IPAddress.Parse("192.0.2.10"), "mail.example.test", "bounce@example.test");

    private FakeDnsResolver _dns = null!;
    private FakeSpfChecker _spf = null!;
    private FakeTimeProvider _time = null!;
    private MailVerificationSettings _settings = null!;
    private RecordingLogger<SenderVerifier> _logger = null!;

    [SetUp]
    public void SetUp()
    {
        _dns = new FakeDnsResolver().Txt(DkimTestMail.KeyName("s1", "example.test"), DkimTestMail.KeyRecord);
        _spf = new FakeSpfChecker();
        _time = new FakeTimeProvider();
        _settings = new MailVerificationSettings();
        _logger = new RecordingLogger<SenderVerifier>();
    }

    private SenderVerifier CreateVerifier() => new(Options.Create(_settings), new Lazy<ISpfChecker>(_spf), new Lazy<IDnsResolver>(_dns), _time, _logger);

    /// <summary>A signed message whose body was changed after signing.</summary>
    private static string TamperedSigned()
    {
        var signed = DkimTestMail.Signed();
        Assert.That(signed, Does.Contain("registering"), "the test message has the word it tampers with");
        return signed.Replace("registering", "cancelling", StringComparison.Ordinal);
    }

    private Task<SenderVerificationResult> VerifyAsync(string raw, SenderEnvelope? envelope = null, CancellationToken cancellationToken = default) =>
        CreateVerifier().VerifyAsync(DkimTestMail.Parse(raw), envelope, cancellationToken);

    // DMARC passes when the From domain signed the message itself: the summary is Verified and the detail says through what.
    [Test]
    public async Task AlignedDkimPass_WithDmarcPolicy_IsVerified()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");

        var result = await VerifyAsync(DkimTestMail.Signed(), envelope: null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Verified));
            Assert.That(result.Cause, Is.EqualTo(SenderVerificationCause.None));
            Assert.That(result.Reason, Is.EqualTo("Odesílatel ověřen: zpráva prošla kontrolou DMARC domény example.test (podpis DKIM)."));
            Assert.That(result.Dkim, Is.EqualTo(new[] { new DkimCheck("example.test", "s1", DkimOutcome.Pass) }));
            Assert.That(result.Dmarc, Is.EqualTo(new DmarcCheck(DmarcOutcome.Pass, DmarcPolicyKind.Reject, "example.test", true, false)));
            Assert.That(result.Spf, Is.EqualTo(new SpfCheck(SpfOutcome.NotEvaluated, null)));
        });
    }

    // The author domain's server sent it: SPF of MAIL FROM aligned with From is enough, no signature needed.
    [Test]
    public async Task AlignedSpfPass_WithoutSignature_IsVerified()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=quarantine");
        _spf.Status = SpfStatus.Pass;

        var result = await VerifyAsync(DkimTestMail.Unsigned(), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Verified));
            Assert.That(result.Reason, Does.EndWith("(SPF)."));
            Assert.That(result.Spf, Is.EqualTo(new SpfCheck(SpfOutcome.Pass, "example.test")));
            Assert.That(result.Dmarc, Is.EqualTo(new DmarcCheck(DmarcOutcome.Pass, DmarcPolicyKind.Quarantine, "example.test", false, true)));
        });
    }

    [Test]
    public async Task AlignedDkimAndSpf_BothAreNamedInTheReason()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=none");
        _spf.Status = SpfStatus.Pass;

        var result = await VerifyAsync(DkimTestMail.Signed(), Envelope);

        Assert.That(result.Reason, Does.EndWith("(podpis DKIM i SPF)."));
    }

    // Somebody forges the From of a domain with DMARC: not signed by it, not sent from its server.
    [Test]
    public async Task ForgedFrom_DmarcFails_IsFailed()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");
        _spf.Status = SpfStatus.Fail;

        var result = await VerifyAsync(DkimTestMail.Unsigned(), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Failed));
            Assert.That(result.Reason, Does.StartWith("Odesílatel může být podvržený: zpráva se tváří jako od domény example.test"));
            Assert.That(result.Dmarc, Is.EqualTo(new DmarcCheck(DmarcOutcome.Fail, DmarcPolicyKind.Reject, "example.test", false, false)));
        });
    }

    // A signature of an unrelated domain passes on its own and still does not vouch for the From domain.
    [Test]
    public async Task DkimPassOfAnotherDomain_IsNotAligned_DmarcFails()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject").Txt(DkimTestMail.KeyName("m1", "mailer.example.net"), DkimTestMail.KeyRecord);
        _spf.Status = SpfStatus.Fail;

        var result = await VerifyAsync(DkimTestMail.Signed(signatures: [("mailer.example.net", "m1")]), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Failed));
            Assert.That(result.Dkim, Is.EqualTo(new[] { new DkimCheck("mailer.example.net", "m1", DkimOutcome.Pass) }));
            Assert.That(result.Dmarc.DkimAligned, Is.False);
        });
    }

    // The body changed after the signature: DKIM fails, and with the policy DMARC fails too.
    [Test]
    public async Task TamperedBody_DkimFails_IsFailed()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");

        var result = await VerifyAsync(TamperedSigned(), envelope: null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Failed));
            Assert.That(result.Dkim.Single().Status, Is.EqualTo(DkimOutcome.Fail));
        });
    }

    // Without a DMARC policy a broken signature is still evidence on its own, when nothing else passes.
    [Test]
    public async Task TamperedBody_WithoutDmarcPolicy_IsFailedByTheSignature()
    {

        var result = await VerifyAsync(TamperedSigned(), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Dmarc.Status, Is.EqualTo(DmarcOutcome.None));
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Failed));
            Assert.That(result.Reason, Does.StartWith("Odesílatel může být podvržený: podpis DKIM domény example.test je neplatný"));
        });
    }

    // ... but an SPF pass of the same message (a mailing list that appended a footer) outweighs the broken signature.
    [Test]
    public async Task TamperedBody_WithoutDmarcPolicy_ButSpfPasses_IsUnverified()
    {
        _spf.Status = SpfStatus.Pass;

        var result = await VerifyAsync(TamperedSigned(), Envelope);

        Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unverified));
    }

    // The selector's key does not exist (NXDOMAIN): a permanent error of that signature, not a temporary one.
    [Test]
    public async Task MissingDkimKey_IsPermError_AndDmarcDecides()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");
        _spf.Status = SpfStatus.Fail;

        var result = await VerifyAsync(DkimTestMail.Signed(signatures: [("example.test", "unknown")]), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Dkim.Single().Status, Is.EqualTo(DkimOutcome.PermError));
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Failed));
        });
    }

    // DNS fails while fetching the key of the signature that would have been aligned: nobody knows, so the summary is Unknown.
    [Test]
    public async Task DkimKeyLookupFails_IsUnknown_NotFailed()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject").Failing(DkimTestMail.KeyName("s1", "example.test"));

        var result = await VerifyAsync(DkimTestMail.Signed(), envelope: null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Dkim.Single().Status, Is.EqualTo(DkimOutcome.TempError));
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unknown));
            Assert.That(result.Cause, Is.EqualTo(SenderVerificationCause.DnsTemporaryFailure));
        });
    }

    [Test]
    public async Task DmarcLookupFails_IsUnknown()
    {
        _dns.Failing(DmarcName);

        var result = await VerifyAsync(DkimTestMail.Signed(), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unknown));
            Assert.That(result.Cause, Is.EqualTo(SenderVerificationCause.DnsTemporaryFailure));
            Assert.That(result.Reason, Is.EqualTo("Odesílatele se nepodařilo ověřit: dočasná chyba při dotazu na DNS."));
            Assert.That(result.Dmarc.Status, Is.EqualTo(DmarcOutcome.TempError));
        });
    }

    // A domain without DMARC cannot be told apart from a forger by the checks alone: not verified, not accused either.
    [Test]
    public async Task NoDmarcRecord_EvenWithPassingDkimAndSpf_IsUnverified()
    {
        _spf.Status = SpfStatus.Pass;

        var result = await VerifyAsync(DkimTestMail.Signed(), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unverified));
            Assert.That(result.Reason, Is.EqualTo(
                "Odesílatel nebyl ověřen: doména example.test nepublikuje politiku DMARC, takže nejde potvrdit, že zprávu poslala ona."));
            Assert.That(result.Dmarc, Is.EqualTo(new DmarcCheck(DmarcOutcome.None, null, "example.test", false, false)));
            Assert.That(result.Dkim.Single().Status, Is.EqualTo(DkimOutcome.Pass));
        });
    }

    // IMAP/POP3 mail has no envelope: SPF is not evaluated, so a failed DMARC cannot be called a forgery.
    [Test]
    public async Task NoEnvelope_UnsignedMessage_WithDmarcPolicy_IsUnverified_NotFailed()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");

        var result = await VerifyAsync(DkimTestMail.Unsigned(), envelope: null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unverified));
            Assert.That(result.Reason, Is.EqualTo("Odesílatel nebyl ověřen: doména example.test zprávu nepodepsala a SPF nešlo vyhodnotit."));
            Assert.That(result.Spf.Status, Is.EqualTo(SpfOutcome.NotEvaluated));
            Assert.That(_spf.Calls, Is.Empty);
        });
    }

    [Test]
    public async Task EnvelopeWithoutClientAddress_SpfIsNotEvaluated()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");

        var result = await VerifyAsync(DkimTestMail.Unsigned(), new SenderEnvelope(null, "mail.example.test", "bounce@example.test"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Spf.Status, Is.EqualTo(SpfOutcome.NotEvaluated));
            Assert.That(_spf.Calls, Is.Empty);
        });
    }

    [Test]
    public async Task MessageWithoutValidFrom_IsUnverified_WithItsOwnReason()
    {
        var raw = DkimTestMail.Unsigned().Replace("From: <parent@example.test>\r\n", string.Empty, StringComparison.Ordinal);

        var result = await VerifyAsync(raw, envelope: null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unverified));
            Assert.That(result.Reason, Is.EqualTo("Odesílatel nebyl ověřen: zpráva nemá použitelnou adresu odesílatele (hlavička From)."));
        });
    }

    // The defaults of the verifier that the design relies on: RSA-SHA1 off, at most 10 signatures.
    [Test]
    public async Task Sha1Signature_IsRejectedByPolicy()
    {
        var result = await VerifyAsync(DkimTestMail.Signed(algorithm: DkimSignatureAlgorithm.RsaSha1), envelope: null);

        Assert.That(result.Dkim.Single().Status, Is.EqualTo(DkimOutcome.Policy));
    }

    [Test]
    public async Task ManySignatures_OnlyTheFirstTenAreVerified()
    {
        var signatures = Enumerable.Repeat(("example.test", "s1"), 12).ToArray();

        var result = await VerifyAsync(DkimTestMail.Signed(signatures: signatures), envelope: null);

        Assert.That(result.Dkim, Has.Count.EqualTo(10));
    }

    [Test]
    public async Task Disabled_AnswersUnknownWithoutAnyQuery()
    {
        _settings.Enabled = false;

        var result = await VerifyAsync(DkimTestMail.Signed(), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unknown));
            Assert.That(result.Cause, Is.EqualTo(SenderVerificationCause.Disabled));
            Assert.That(result.Reason, Is.EqualTo("Odesílatele se neověřovalo: ověřování je vypnuté."));
            Assert.That(_dns.Queries, Is.Empty);
            Assert.That(_spf.Calls, Is.Empty);
        });
    }

    // SPF is looked up for the domain of MAIL FROM; a bounce has an empty one, so the HELO name is the identity (RFC 7208 §2.4).
    [TestCase("bounce@example.test", "mail.example.test", "example.test", "bounce@example.test")]
    [TestCase("<bounce@example.test>", "mail.example.test", "example.test", "bounce@example.test")]
    [TestCase("<>", "mail.example.test", "mail.example.test", "postmaster@mail.example.test")]
    [TestCase("", "mail.example.test", "mail.example.test", "postmaster@mail.example.test")]
    [TestCase(null, "mail.example.test", "mail.example.test", "postmaster@mail.example.test")]
    [TestCase("@example.test", "mail.example.test", "example.test", "postmaster@example.test")]
    [TestCase("no-domain", "mail.example.test", "mail.example.test", "postmaster@mail.example.test")]
    [TestCase("\"odd@local\"@example.test", "mail.example.test", "example.test", "\"odd@local\"@example.test")]
    public void SpfIdentity_FollowsRfc7208(string? mailFrom, string helo, string expectedDomain, string expectedSender)
    {
        var identity = SenderVerifier.SpfIdentityOf(new SenderEnvelope(IPAddress.Parse("192.0.2.10"), helo, mailFrom));

        Assert.That(identity, Is.Not.Null);
        Assert.That((identity!.Value.Domain, identity.Value.Sender, identity.Value.Helo), Is.EqualTo((expectedDomain, expectedSender, helo)));
    }

    [TestCase("", null)]
    [TestCase("<>", "  ")]
    public void SpfIdentity_NoDomainAnywhere_IsNotEvaluated(string mailFrom, string? helo) =>
        Assert.That(SenderVerifier.SpfIdentityOf(new SenderEnvelope(IPAddress.Loopback, helo, mailFrom)), Is.Null);

    [Test]
    public void SpfIdentity_UnwrapsAnIpv4AddressOfADualStackSocket()
    {
        var identity = SenderVerifier.SpfIdentityOf(
            new SenderEnvelope(IPAddress.Parse("192.0.2.10").MapToIPv6(), "mail.example.test", "bounce@example.test"));

        Assert.That(identity!.Value.Ip, Is.EqualTo(IPAddress.Parse("192.0.2.10")));
    }

    [Test]
    public async Task SpfChecker_GetsTheIdentityOfTheEnvelope()
    {
        await VerifyAsync(DkimTestMail.Unsigned(), Envelope);

        Assert.That(_spf.Calls, Is.EqualTo(new[] { (IPAddress.Parse("192.0.2.10"), (string?)"mail.example.test", "example.test", "bounce@example.test") }));
    }

    // Nothing the environment does may reach the caller as an exception: a resolver that throws ends as Unknown.
    [Test]
    public async Task ResolverThatThrows_IsUnknown_AndNeverEscapes()
    {
        _dns.Handler = (_, _) => throw new InvalidOperationException("resolver bug");

        var result = await VerifyAsync(DkimTestMail.Signed(), Envelope);

        // MimeKit reports a resolver that throws as a failed lookup of that name.
        Assert.That((result.Status, result.Cause), Is.EqualTo((SenderVerificationStatus.Unknown, SenderVerificationCause.DnsTemporaryFailure)));
    }

    // Anything unexpected (here: the settings cannot be read) is Unknown with the error cause, logged, and never an exception.
    [Test]
    public async Task UnexpectedError_IsUnknownWithTheErrorCause_AndIsLogged()
    {
        var verifier = new SenderVerifier(new ThrowingOptions(), new Lazy<ISpfChecker>(_spf), new Lazy<IDnsResolver>(_dns), _time, _logger);

        var result = await verifier.VerifyAsync(DkimTestMail.Parse(DkimTestMail.Signed()), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That((result.Status, result.Cause), Is.EqualTo((SenderVerificationStatus.Unknown, SenderVerificationCause.Error)));
            Assert.That(result.Reason, Is.EqualTo("Odesílatele se nepodařilo ověřit: neočekávaná chyba."));
            Assert.That(_logger.At(LogLevel.Warning).Single().Message, Is.EqualTo("Sender verification failed unexpectedly."));
        });
    }

    // A resolver that never answers: the limit for the whole verification ends it, in time, as Unknown (timeout).
    [Test]
    public async Task HangingResolver_EndsAsTimeout_AtTheTotalLimit()
    {
        var started = new TaskCompletionSource();
        _dns.Handler = async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new DnsTxtResponse(DnsQueryStatus.NonExistentDomain);
        };

        var pending = VerifyAsync(DkimTestMail.Unsigned(), envelope: null);
        await started.Task;
        Assert.That(pending.IsCompleted, Is.False, "still waiting for DNS");

        _time.Advance(TimeSpan.FromSeconds(_settings.TotalTimeoutSeconds));
        var result = await pending;

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unknown));
            Assert.That(result.Cause, Is.EqualTo(SenderVerificationCause.Timeout));
            Assert.That(result.Reason, Is.EqualTo("Odesílatele se nepodařilo ověřit: ověření trvalo příliš dlouho."));
        });
    }

    // The limit must not depend on the DNS client's good manners: one that never looks at the token still cannot hold the verification.
    [Test]
    public async Task ResolverThatIgnoresCancellation_StillEndsAsTimeout_AtTheTotalLimit()
    {
        var started = new TaskCompletionSource();
        _dns.Handler = (_, _) =>
        {
            started.TrySetResult();
            return new TaskCompletionSource<DnsTxtResponse>().Task;
        };

        var pending = VerifyAsync(DkimTestMail.Unsigned(), envelope: null);
        await started.Task;
        _time.Advance(TimeSpan.FromSeconds(_settings.TotalTimeoutSeconds));
        var result = await pending;

        Assert.That((result.Status, result.Cause), Is.EqualTo((SenderVerificationStatus.Unknown, SenderVerificationCause.Timeout)));
    }

    [Test]
    public async Task SpfCheckerThatIgnoresCancellation_IsATemporarySpfError_AtItsOwnLimit()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");
        var started = new TaskCompletionSource();
        _spf.Handler = _ =>
        {
            started.TrySetResult();
            return new TaskCompletionSource<SpfCheckResult>().Task;
        };

        var pending = VerifyAsync(DkimTestMail.Signed(), Envelope);
        await started.Task;
        _time.Advance(TimeSpan.FromSeconds(_settings.SpfTimeoutSeconds));
        var result = await pending;

        Assert.Multiple(() =>
        {
            Assert.That(result.Spf.Status, Is.EqualTo(SpfOutcome.TempError));
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Verified));
        });
    }

    // MimeKit calls a signature it could not read the message for a permanent error of that signature: that must not pass for "not signed".
    [Test]
    public async Task UnreadableMessage_IsUnknownWithTheErrorCause_NotUnsigned()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");
        var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(DkimTestMail.Signed()));
        var message = MimeMessage.Load(stream, MimeContentStorage.Source);
        await stream.DisposeAsync();

        var result = await CreateVerifier().VerifyAsync(message, envelope: null);

        Assert.Multiple(() =>
        {
            Assert.That((result.Status, result.Cause), Is.EqualTo((SenderVerificationStatus.Unknown, SenderVerificationCause.Error)));
            Assert.That(_logger.At(LogLevel.Warning).Single().Exception!.InnerException, Is.InstanceOf<NotSupportedException>());
        });
    }

    // A malformed signature is the sender's problem, not ours: it stays a (permanent) error of that signature and DMARC decides.
    [Test]
    public async Task MalformedSignature_IsAPermanentErrorOfItsOwn_NotUnknown()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");
        var garbled = DkimTestMail.Signed().Replace("b=", "b=!!!", StringComparison.Ordinal);

        var result = await VerifyAsync(garbled, Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Dkim.Single().Status, Is.EqualTo(DkimOutcome.PermError));
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Failed));
        });
    }

    // The DNS clients are built at the first message, inside the guard: a failure to build one is a result, and a disabled verification never builds them.
    [Test]
    public async Task DnsClientThatCannotBeBuilt_IsUnknownWithTheErrorCause()
    {
        var verifier = new SenderVerifier(
            Options.Create(_settings), new Lazy<ISpfChecker>(_spf), new Lazy<IDnsResolver>(() => throw new InvalidOperationException("no DNS configuration")), _time, _logger);

        var result = await verifier.VerifyAsync(DkimTestMail.Parse(DkimTestMail.Signed()), Envelope);

        Assert.That((result.Status, result.Cause), Is.EqualTo((SenderVerificationStatus.Unknown, SenderVerificationCause.Error)));
    }

    [Test]
    public async Task SpfCheckerThatCannotBeBuilt_IsATemporarySpfError()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");
        var verifier = new SenderVerifier(
            Options.Create(_settings), new Lazy<ISpfChecker>(() => throw new InvalidOperationException("no DNS configuration")), new Lazy<IDnsResolver>(_dns), _time, _logger);

        var result = await verifier.VerifyAsync(DkimTestMail.Parse(DkimTestMail.Signed()), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Spf.Status, Is.EqualTo(SpfOutcome.TempError));
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Verified));
        });
    }

    [Test]
    public async Task Disabled_NeverBuildsTheDnsClients()
    {
        _settings.Enabled = false;
        var built = false;
        var verifier = new SenderVerifier(
            Options.Create(_settings),
            new Lazy<ISpfChecker>(() => { built = true; return _spf; }),
            new Lazy<IDnsResolver>(() => { built = true; return _dns; }),
            _time, _logger);

        var result = await verifier.VerifyAsync(DkimTestMail.Parse(DkimTestMail.Signed()), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Cause, Is.EqualTo(SenderVerificationCause.Disabled));
            Assert.That(built, Is.False);
        });
    }

    // SPF alone runs out of its (shorter) limit: it is a temporary error, and the signature still verifies the sender.
    [Test]
    public async Task SpfTimeout_IsATemporarySpfError_AndDkimStillDecides()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");
        var started = new TaskCompletionSource();
        _spf.Handler = async ct =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new SpfCheckResult(SpfStatus.Pass, "example.test", null);
        };

        var pending = VerifyAsync(DkimTestMail.Signed(), Envelope);
        await started.Task;
        _time.Advance(TimeSpan.FromSeconds(_settings.SpfTimeoutSeconds));
        var result = await pending;

        Assert.Multiple(() =>
        {
            Assert.That(result.Spf, Is.EqualTo(new SpfCheck(SpfOutcome.TempError, "example.test")));
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Verified));
        });
    }

    // ... and when the signature does not save it, a temporary SPF error of the aligned domain makes the whole thing Unknown.
    [Test]
    public async Task SpfTimeout_WithoutAnAlignedSignature_IsUnknown_NotFailed()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");
        var started = new TaskCompletionSource();
        _spf.Handler = async ct =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new SpfCheckResult(SpfStatus.Pass, "example.test", null);
        };

        var pending = VerifyAsync(DkimTestMail.Unsigned(), Envelope);
        await started.Task;
        _time.Advance(TimeSpan.FromSeconds(_settings.SpfTimeoutSeconds));
        var result = await pending;

        Assert.Multiple(() =>
        {
            Assert.That(result.Spf.Status, Is.EqualTo(SpfOutcome.TempError));
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unknown));
            Assert.That(result.Cause, Is.EqualTo(SenderVerificationCause.DnsTemporaryFailure));
        });
    }

    [Test]
    public async Task SpfCheckerThatThrows_IsATemporarySpfError_AndIsLogged()
    {
        _dns.Txt(DmarcName, "v=DMARC1; p=reject");
        _spf.Handler = _ => throw new InvalidOperationException("spf bug");

        var result = await VerifyAsync(DkimTestMail.Signed(), Envelope);

        Assert.Multiple(() =>
        {
            Assert.That(result.Spf.Status, Is.EqualTo(SpfOutcome.TempError));
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Verified));
            Assert.That(_logger.At(LogLevel.Warning).Single().Exception, Is.InstanceOf<InvalidOperationException>());
        });
    }

    // The caller's own cancellation (shutdown) is not a verification result.
    [Test]
    public async Task CancelledByTheCaller_Throws()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.CatchAsync<OperationCanceledException>(async () =>
            await VerifyAsync(DkimTestMail.Unsigned(), Envelope, cts.Token));
    }

    [Test]
    public async Task CancelledByTheCallerWhileWaiting_Throws()
    {
        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource();
        _dns.Handler = async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new DnsTxtResponse(DnsQueryStatus.NonExistentDomain);
        };

        await Assert.CatchAsync<OperationCanceledException>(async () =>
        {
            var pending = VerifyAsync(DkimTestMail.Unsigned(), envelope: null, cts.Token);
            await started.Task;
            await cts.CancelAsync();
            await pending;
        });
    }

    // A failure that races with the caller's shutdown still surfaces as the cancellation the interface promises, not as itself.
    [Test]
    public async Task FailureWhileTheCallerCancels_SurfacesAsTheCancellation()
    {
        using var cts = new CancellationTokenSource();
        var verifier = new SenderVerifier(new CancellingOptions(cts), new Lazy<ISpfChecker>(_spf), new Lazy<IDnsResolver>(_dns), _time, _logger);

        await Assert.CatchAsync<OperationCanceledException>(async () =>
            await verifier.VerifyAsync(DkimTestMail.Parse(DkimTestMail.Unsigned()), Envelope, cts.Token));
    }

    [Test]
    public async Task NullMessage_IsACallerBug()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await CreateVerifier().VerifyAsync(null!, Envelope));
    }

    private sealed class ThrowingOptions : IOptions<MailVerificationSettings>
    {
        public MailVerificationSettings Value => throw new InvalidOperationException("options broke");
    }

    private sealed class CancellingOptions(CancellationTokenSource source) : IOptions<MailVerificationSettings>
    {
        public MailVerificationSettings Value
        {
            get
            {
                source.Cancel();
                throw new IOException("broke while the caller gave up");
            }
        }
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MimeKit;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Application.Settings;
using Tabormat.Shared.Enums;
using static Tabormat.Tests.TestDoubles.InboundMailTestData;

namespace Tabormat.Tests.Application;

/// <summary>
/// The steps of the processing of a stored message that do not touch the database (E2c, D-096): reading it, the loop rules, the check of
/// the sender, and the routing by the thread, over a mocked verifier and mocked lookups.
/// </summary>
[TestFixture]
public class InboundMailAnalyzerTests
{
    private const string MessageDomain = "mail.example.test";
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private Mock<ISenderVerifier> _verifier = null!;
    private Mock<IInboundMailRoutingRepository> _routing = null!;
    private InboundMailAnalyzer _analyzer = null!;

    [SetUp]
    public void SetUp()
    {
        _verifier = new Mock<ISenderVerifier>();
        _verifier.Setup(v => v.VerifyAsync(It.IsAny<MimeMessage>(), It.IsAny<SenderEnvelope?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result(SenderVerificationStatus.Verified, "Odesílatel ověřen."));

        _routing = new Mock<IInboundMailRoutingRepository>();
        _routing.Setup(r => r.FindApplicationsBySentMessagesAsync(
                It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InboundSentMessages([], false));

        _analyzer = new InboundMailAnalyzer(
            _verifier.Object,
            new InboundMailRouter(_routing.Object),
            Options.Create(new MailProcessingSettings { SystemDomains = ["tabormat.test"] }));
    }

    private static SenderVerificationResult Result(SenderVerificationStatus status, string reason) =>
        new(status, reason, SenderVerificationCause.None, new SpfCheck(SpfOutcome.Pass, "example.test"), [new DkimCheck("example.test", "s1", DkimOutcome.Pass)],
            new DmarcCheck(DmarcOutcome.Pass, DmarcPolicyKind.Reject, "example.test", true, true));

    private static InboundDelivery Delivery(InboundMessageSource source = InboundMessageSource.Imap) => new(OrganizerId, source);

    [Test]
    public void Analyze_ReadsTheMessage_AndHashesTheRawBytes()
    {
        var raw = Simple();

        var analysis = _analyzer.Analyze(raw, null);

        Assert.Multiple(() =>
        {
            Assert.That(analysis.Mail.Subject, Is.EqualTo("Dotaz"));
            Assert.That(analysis.Verdict, Is.EqualTo(new InboundMailVerdict(false, null, false)));
            Assert.That(analysis.RawSha256, Is.EqualTo(Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant()));
            Assert.That(analysis.RawSha256, Has.Length.EqualTo(64));
        });
    }

    [Test]
    public void Analyze_AMessageThatBreaksALimit_IsRefusedWithItsCategory()
    {
        var analyzer = new InboundMailAnalyzer(
            _verifier.Object,
            new InboundMailRouter(_routing.Object),
            Options.Create(new MailProcessingSettings { MaxParts = 2 }));

        var exception = Assert.Throws<InboundMailRejectedException>(() =>
            analyzer.Analyze(Multipart("mixed", [TextPart("plain", "a"), TextPart("plain", "b"), TextPart("plain", "c")]), null));

        Assert.That(exception!.Category, Is.EqualTo(InboundMailFailure.TooManyParts));
    }

    // The system domains of the settings, subdomains included.
    [TestCase("noreply@tabormat.test", Description = "a system domain")]
    [TestCase("x@mail.tabormat.test", Description = "a subdomain of a system domain")]
    public void Analyze_AnAutomaticMessageFromASystemDomain_IsDropped(string from)
    {
        var analysis = _analyzer.Analyze(Simple(from: from, extraHeaders: ["Auto-Submitted: auto-generated"]), null);

        Assert.That(analysis.Verdict.Drop, Is.True);
    }

    // The own SMTP server of the organizer sends the notifications of the platform from its sender address, which comes back to the mailbox.
    [Test]
    public void Analyze_AnAutomaticMessageFromTheOwnSenderAddressOfTheOrganizer_IsDropped()
    {
        var raw = Simple(from: "Kancelář <kancelar@example.test>", extraHeaders: ["Auto-Submitted: auto-generated"]);

        var analysis = _analyzer.Analyze(raw, "kancelar@example.test");

        Assert.That(analysis.Verdict, Is.EqualTo(new InboundMailVerdict(true, "OwnAutoSubmitted", true)));
    }

    // The domain of the own sender address is usually a public one: an automatic message from somebody else there is kept.
    [Test]
    public void Analyze_AnAutomaticMessageFromAnotherAddressOnTheDomainOfTheOwnSenderAddress_IsKept()
    {
        var raw = Simple(from: "jana@example.test", extraHeaders: ["Auto-Submitted: auto-replied"]);

        var analysis = _analyzer.Analyze(raw, "kancelar@example.test");

        Assert.That(analysis.Verdict, Is.EqualTo(new InboundMailVerdict(false, null, true)));
    }

    [Test]
    public async Task Verify_AMessageOfTheMailbox_HasNoSmtpEnvelope()
    {
        var analysis = _analyzer.Analyze(Simple(), null);

        await _analyzer.VerifyAsync(analysis);

        _verifier.Verify(v => v.VerifyAsync(It.IsAny<MimeMessage>(), null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Verify_GivesTheStatus_AndTheDetailAsJsonWithEnumNames()
    {
        var analysis = _analyzer.Analyze(Simple(), null);

        var verification = await _analyzer.VerifyAsync(analysis);

        using var json = JsonDocument.Parse(verification.Detail);
        Assert.Multiple(() =>
        {
            Assert.That(verification.Status, Is.EqualTo(SenderVerificationStatus.Verified));
            Assert.That(json.RootElement.GetProperty("Status").GetString(), Is.EqualTo("Verified"));
            Assert.That(json.RootElement.GetProperty("Spf").GetProperty("Status").GetString(), Is.EqualTo("Pass"));
            Assert.That(json.RootElement.GetProperty("Dkim")[0].GetProperty("Domain").GetString(), Is.EqualTo("example.test"));
        });
    }

    // jsonb cannot hold NUL; the strings of a result come from the message and from DNS.
    [Test]
    public async Task Verify_ANulInTheResult_NeverReachesTheJson()
    {
        _verifier.Setup(v => v.VerifyAsync(It.IsAny<MimeMessage>(), It.IsAny<SenderEnvelope?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result(SenderVerificationStatus.Unverified, "domena\0evil.test"));
        var analysis = _analyzer.Analyze(Simple(), null);

        var verification = await _analyzer.VerifyAsync(analysis);

        Assert.Multiple(() =>
        {
            Assert.That(verification.Detail, Does.Not.Contain("\\u0000").And.Not.Contain('\0'));
            Assert.That(() => JsonDocument.Parse(verification.Detail), Throws.Nothing);
            Assert.That(verification.Status, Is.EqualTo(SenderVerificationStatus.Unverified));
        });
    }

    [Test]
    public async Task Verify_AVerifierThatThrows_IsAnUnknownSender_NotALostMessage()
    {
        _verifier.Setup(v => v.VerifyAsync(It.IsAny<MimeMessage>(), It.IsAny<SenderEnvelope?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));
        var analysis = _analyzer.Analyze(Simple(), null);

        var verification = await _analyzer.VerifyAsync(analysis);

        using var json = JsonDocument.Parse(verification.Detail);
        Assert.Multiple(() =>
        {
            Assert.That(verification.Status, Is.EqualTo(SenderVerificationStatus.Unknown));
            Assert.That(json.RootElement.GetProperty("Cause").GetString(), Is.EqualTo("Error"));
        });
    }

    [Test]
    public async Task Verify_TheCancellationOfTheCaller_Surfaces()
    {
        _verifier.Setup(v => v.VerifyAsync(It.IsAny<MimeMessage>(), It.IsAny<SenderEnvelope?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        var analysis = _analyzer.Analyze(Simple(), null);

        await Assert.ThatAsync(() => _analyzer.VerifyAsync(analysis), Throws.InstanceOf<OperationCanceledException>());
    }

    // D-100: the camp and the application come from the thread of the message, for a message of either protocol.
    [TestCase(InboundMessageSource.Imap)]
    [TestCase(InboundMessageSource.Pop3)]
    public async Task Route_UsesTheThreadOfTheMessage_ForTheOrganizerOfTheMailbox(InboundMessageSource source)
    {
        var sent = Guid.NewGuid();
        var appId = Guid.NewGuid();
        var campId = Guid.NewGuid();
        _routing.Setup(r => r.FindApplicationsBySentMessagesAsync(OrganizerId, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(sent)), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InboundSentMessages([new InboundApplicationRef(appId, campId)], false));
        var analysis = _analyzer.Analyze(Simple(extraHeaders: [$"In-Reply-To: <{sent:N}@{MessageDomain}>"]), null);

        var routing = await _analyzer.RouteAsync(analysis, Delivery(source));

        Assert.That(routing, Is.EqualTo(new InboundRouting(campId, appId, InboundAssignmentSource.Thread)));
    }

    [Test]
    public async Task Route_TheReferencesOfTheMessage_AreLookedUpToo()
    {
        var sent = Guid.NewGuid();
        var appId = Guid.NewGuid();
        var campId = Guid.NewGuid();
        _routing.Setup(r => r.FindApplicationsBySentMessagesAsync(OrganizerId, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(sent)), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InboundSentMessages([new InboundApplicationRef(appId, campId)], false));
        var analysis = _analyzer.Analyze(Simple(extraHeaders: ["In-Reply-To: <other@mail.example.test>", $"References: <{sent:N}@{MessageDomain}> <other@mail.example.test>"]), null);

        var routing = await _analyzer.RouteAsync(analysis, Delivery());

        Assert.That(routing, Is.EqualTo(new InboundRouting(campId, appId, InboundAssignmentSource.Thread)));
    }

    // A message that names no e-mail of ours is not assigned, whoever it is addressed to: nothing but the thread is believed (the sender writes what it likes in To and Cc).
    [Test]
    public async Task Route_AMessageWithoutAThread_IsNotAssigned_WhateverItIsAddressedTo()
    {
        var analysis = _analyzer.Analyze(Simple(to: "kancelar@example.test", extraHeaders: ["Cc: Orli <orlici+k7m2q4abcd@example.test>"]), null);

        var routing = await _analyzer.RouteAsync(analysis, Delivery());

        Assert.Multiple(() =>
        {
            Assert.That(routing, Is.EqualTo(new InboundRouting(null, null, InboundAssignmentSource.None)));
            _routing.Verify(r => r.FindApplicationsBySentMessagesAsync(
                It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }
}

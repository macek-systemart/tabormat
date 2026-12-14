using Tabormat.Application.Services.InboundMail;
using static Tabormat.Tests.TestDoubles.InboundMailTestData;

namespace Tabormat.Tests.Application;

/// <summary>
/// The loop guard and the detection of automatic messages (E2c, D-096). A notification of the platform about the mailbox can be sent to a
/// contact address of the mailbox the platform downloads from; it must not come back as a message that causes the next notification.
/// </summary>
[TestFixture]
public class InboundMailRulesTests
{
    private static readonly string[] SystemDomains = ["tabormat.test", "notify.example.test"];

    private static InboundMailVerdict Evaluate(
        string[] extraHeaders, string from = "Jana <jana@example.test>", string? ownSenderAddress = null)
    {
        var raw = Simple(from: from, extraHeaders: extraHeaders);
        var mail = InboundMailParser.Parse(InboundMailReader.Read(raw, Limits), Limits);
        return InboundMailRules.Evaluate(mail, SystemDomains, ownSenderAddress);
    }

    [Test]
    public void AMessageOfAPerson_IsKept_AndIsNotAutomatic()
    {
        var verdict = Evaluate([]);

        Assert.That(verdict, Is.EqualTo(new InboundMailVerdict(false, null, false)));
    }

    [TestCase("X-Tabormat-Notification: mailbox")]
    [TestCase("X-Tabormat-Loop: 1")]
    public void OurOwnHeader_IsDropped_WhoeverSentIt(string header)
    {
        var verdict = Evaluate([header]);

        Assert.That(verdict, Is.EqualTo(new InboundMailVerdict(true, "LoopHeader", true)));
    }

    [TestCase("Auto-Submitted: auto-generated", "noreply@tabormat.test", Description = "a system domain")]
    [TestCase("Auto-Submitted: auto-replied", "x@mail.tabormat.test", Description = "a subdomain of a system domain")]
    [TestCase("Auto-Submitted: auto-notified", "bounce@notify.example.test", Description = "the second system domain")]
    [TestCase("auto-submitted: AUTO-GENERATED; foo=bar", "noreply@TABORMAT.test", Description = "case and parameters of the header")]
    public void AutomaticMessage_FromASystemDomain_IsDropped(string header, string from)
    {
        var verdict = Evaluate([header], from: from);

        Assert.That(verdict, Is.EqualTo(new InboundMailVerdict(true, "OwnAutoSubmitted", true)));
    }

    // The notification of the platform goes out through the own SMTP server of the organizer, so it comes back from the sender address of it.
    [TestCase("Auto-Submitted: auto-generated", "kancelar@example.test", "kancelar@example.test")]
    [TestCase("Auto-Submitted: auto-replied", "Kancelář <KANCELAR@Example.test>", "kancelar@example.test", Description = "case and a display name")]
    [TestCase("Auto-Submitted: auto-generated", "kancelar@example.test", " kancelar@example.test ", Description = "blanks around the saved address")]
    public void AutomaticMessage_FromTheOwnSenderAddressOfTheOrganizer_IsDropped(string header, string from, string ownSenderAddress)
    {
        var verdict = Evaluate([header], from: from, ownSenderAddress: ownSenderAddress);

        Assert.That(verdict, Is.EqualTo(new InboundMailVerdict(true, "OwnAutoSubmitted", true)));
    }

    // The sender address of an own SMTP server is usually at a public domain (a mailbox at a provider), so only the whole address is ours:
    // the out-of-office reply of anybody else on that domain is a message like any other.
    [Test]
    public void AutomaticMessage_FromAnotherAddressOfTheDomainOfTheOwnSenderAddress_IsKept_ButAutomatic()
    {
        var verdict = Evaluate(["Auto-Submitted: auto-replied"], from: "jana@example.test", ownSenderAddress: "kancelar@example.test");

        Assert.That(verdict, Is.EqualTo(new InboundMailVerdict(false, null, true)));
    }

    [Test]
    public void AMessageOfAPerson_FromTheOwnSenderAddress_IsKept_AndIsNotAutomatic()
    {
        var verdict = Evaluate([], from: "kancelar@example.test", ownSenderAddress: "kancelar@example.test");

        Assert.That(verdict, Is.EqualTo(new InboundMailVerdict(false, null, false)));
    }

    [Test]
    public void AutomaticMessage_WithoutAnOwnSenderAddress_IsNotTakenForOurOwn()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Evaluate(["Auto-Submitted: auto-generated"], ownSenderAddress: null), Is.EqualTo(new InboundMailVerdict(false, null, true)));
            Assert.That(Evaluate(["Auto-Submitted: auto-generated"], ownSenderAddress: "  "), Is.EqualTo(new InboundMailVerdict(false, null, true)));
        });
    }

    // Only the domain itself and its subdomains are ours: a look-alike is somebody else.
    [TestCase("noreply@tabormat.test.evil.example")]
    [TestCase("noreply@nottabormat.test")]
    public void AutomaticMessage_FromALookAlikeDomain_IsKept_ButAutomatic(string from)
    {
        var verdict = Evaluate(["Auto-Submitted: auto-generated"], from: from);

        Assert.That(verdict, Is.EqualTo(new InboundMailVerdict(false, null, true)));
    }

    [Test]
    public void AutoSubmittedNo_IsAMessageOfAPerson()
    {
        var verdict = Evaluate(["Auto-Submitted: no"], from: "noreply@tabormat.test");

        Assert.That(verdict, Is.EqualTo(new InboundMailVerdict(false, null, false)));
    }

    [TestCase("Auto-Submitted: auto-replied", Description = "an out-of-office reply")]
    [TestCase("Precedence: bulk")]
    [TestCase("Precedence: list")]
    [TestCase("Precedence: junk")]
    [TestCase("precedence:  BULK ")]
    public void MessageOfAMachine_IsKept_ButAutomatic(string header)
    {
        var verdict = Evaluate([header]);

        Assert.That(verdict, Is.EqualTo(new InboundMailVerdict(false, null, true)));
    }

    [Test]
    public void ADeliveryReport_IsKept_ButAutomatic()
    {
        var raw = Multipart("report; report-type=delivery-status", [TextPart("plain", "Nedoručeno")]);
        var mail = InboundMailParser.Parse(InboundMailReader.Read(raw, Limits), Limits);

        var verdict = InboundMailRules.Evaluate(mail, SystemDomains, "kancelar@example.test");

        Assert.That(verdict, Is.EqualTo(new InboundMailVerdict(false, null, true)));
    }
}

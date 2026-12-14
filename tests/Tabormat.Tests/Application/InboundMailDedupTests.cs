using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>
/// When two messages with one Message-ID are one message (E2c, D-096): the sender is compared without regard to the case, and two
/// copies of one sender are one message only when both are Verified (the From of anything less can be forged).
/// </summary>
[TestFixture]
public class InboundMailDedupTests
{
    [TestCase("jana@example.test", "jana@example.test", true)]
    [TestCase("Jana@Example.TEST", "jana@example.test", true)]
    [TestCase(" jana@example.test ", "jana@example.test", true)]
    [TestCase("jana@example.test", "petr@example.test", false)]
    [TestCase("jana@example.test", "jana@example.test.evil", false)]
    [TestCase("", "", true, Description = "a message without a From is the same sender as another one without")]
    [TestCase(null, "", true)]
    [TestCase("jana@example.test", "", false)]
    public void SameSender_IsTheSameAddress_WithoutRegardToTheCaseAndTheBlanks(string? stored, string? received, bool expected)
    {
        Assert.That(InboundMailDedup.SameSender(stored, received), Is.EqualTo(expected));
    }

    // Every pair of the four statuses, written out: only Verified with Verified proves that the sender's address is not forged in
    // either copy. Unverified (no DMARC) and Unknown (no DNS answer) prove nothing, and Failed is the forgery itself.
    [TestCase(SenderVerificationStatus.Verified, SenderVerificationStatus.Verified, true)]
    [TestCase(SenderVerificationStatus.Verified, SenderVerificationStatus.Unverified, false)]
    [TestCase(SenderVerificationStatus.Verified, SenderVerificationStatus.Unknown, false)]
    [TestCase(SenderVerificationStatus.Verified, SenderVerificationStatus.Failed, false)]
    [TestCase(SenderVerificationStatus.Unverified, SenderVerificationStatus.Verified, false)]
    [TestCase(SenderVerificationStatus.Unverified, SenderVerificationStatus.Unverified, false)]
    [TestCase(SenderVerificationStatus.Unverified, SenderVerificationStatus.Unknown, false)]
    [TestCase(SenderVerificationStatus.Unverified, SenderVerificationStatus.Failed, false)]
    [TestCase(SenderVerificationStatus.Unknown, SenderVerificationStatus.Verified, false)]
    [TestCase(SenderVerificationStatus.Unknown, SenderVerificationStatus.Unverified, false)]
    [TestCase(SenderVerificationStatus.Unknown, SenderVerificationStatus.Unknown, false)]
    [TestCase(SenderVerificationStatus.Unknown, SenderVerificationStatus.Failed, false)]
    [TestCase(SenderVerificationStatus.Failed, SenderVerificationStatus.Verified, false)]
    [TestCase(SenderVerificationStatus.Failed, SenderVerificationStatus.Unverified, false)]
    [TestCase(SenderVerificationStatus.Failed, SenderVerificationStatus.Unknown, false)]
    [TestCase(SenderVerificationStatus.Failed, SenderVerificationStatus.Failed, false)]
    public void IsProvenSameMessage_OnlyWhenBothCopiesAreVerified(SenderVerificationStatus received, SenderVerificationStatus stored, bool expected)
    {
        Assert.That(InboundMailDedup.IsProvenSameMessage(received, stored), Is.EqualTo(expected));
    }

    [Test]
    public void IsProvenSameMessage_TableCoversEveryStatusPair()
    {
        // A status added to the enum has to be put in the table above (and decided on): the table is 4 x 4 rows.
        Assert.That(Enum.GetValues<SenderVerificationStatus>(), Has.Length.EqualTo(4));
    }
}

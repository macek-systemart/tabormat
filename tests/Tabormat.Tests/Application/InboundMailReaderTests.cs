using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MimeKit;
using MimeKit.Cryptography;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Services.SenderVerification;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;
using static Tabormat.Tests.TestDoubles.InboundMailTestData;

namespace Tabormat.Tests.Application;

/// <summary>
/// The limits a stored message is read with (E2c, D-096): they are checked while the parser builds the tree, a message that breaks
/// one is refused with a category, and the tree that comes out is the one the sender verification and E3 work with.
/// </summary>
[TestFixture]
public class InboundMailReaderTests
{
    private static string Category(Action read) =>
        Assert.Throws<InboundMailRejectedException>(read)!.Category;

    private static string[][] TextParts(int count) =>
        Enumerable.Range(0, count).Select(i => TextPart("plain", $"část {i}")).ToArray();

    [Test]
    public void Message_WithinTheLimits_IsRead()
    {
        var message = InboundMailReader.Read(Multipart("mixed", TextParts(3)), Limits);

        Assert.That(InboundMimeParts.Enumerate(message).Count(), Is.EqualTo(3));
    }

    [Test]
    public void ReadFromAStream_IsTheSameTreeAsReadFromTheBytes_AndTheLimitsApplyToIt()
    {
        var content = Enumerable.Range(0, 5_000).Select(i => (byte)(i * 7)).ToArray();
        var raw = Multipart("mixed", [TextPart("plain", "text"), FilePart("application/pdf", "a.pdf", content), FilePart("application/zip", "b.zip", [1, 2, 3])]);

        var fromBytes = InboundMailReader.Read(raw, Limits);
        using var stream = new MemoryStream(raw, writable: false);
        var fromStream = InboundMailReader.Read(stream, Limits);

        byte[] Decoded(MimeEntity part)
        {
            using var output = new MemoryStream();
            InboundMimeParts.WriteDecodedTo(part, output);
            return output.ToArray();
        }

        Assert.Multiple(() =>
        {
            Assert.That(
                InboundMimeParts.Enumerate(fromStream).Select(Decoded),
                Is.EqualTo(InboundMimeParts.Enumerate(fromBytes).Select(Decoded)).AsCollection,
                "every part decodes to the same bytes, at the same index");
            Assert.That(Decoded(InboundMimeParts.FindPart(fromStream, 1)!), Is.EqualTo(content));
            using var again = new MemoryStream(raw, writable: false);
            Assert.That(Category(() => InboundMailReader.Read(again, Limits with { MaxParts = 2 })), Is.EqualTo(InboundMailFailure.TooManyParts));
        });
    }

    [Test]
    public void TooManyParts_IsRefused_BeforeTheTreeIsBuilt()
    {
        var limits = Limits with { MaxParts = 5 };

        Assert.Multiple(() =>
        {
            Assert.That(Category(() => InboundMailReader.Read(Multipart("mixed", TextParts(5)), limits)), Is.EqualTo(InboundMailFailure.TooManyParts), "the multipart itself is a part: 1 + 5 > 5");
            Assert.That(() => InboundMailReader.Read(Multipart("mixed", TextParts(4)), limits), Throws.Nothing);
        });
    }

    [Test]
    public void TooDeepNesting_IsRefused()
    {
        string[] Nested(int depth) => depth == 0
            ? TextPart("plain", "dno")
            : ["Content-Type: multipart/mixed; boundary=\"b" + depth + "\"", string.Empty, "--b" + depth, .. Nested(depth - 1), "--b" + depth + "--"];

        byte[] Message(int depth) => Eml(["From: a@example.test", "MIME-Version: 1.0", .. Nested(depth)]);

        var limits = Limits with { MaxDepth = 4 };

        Assert.Multiple(() =>
        {
            Assert.That(Category(() => InboundMailReader.Read(Message(6), limits)), Is.EqualTo(InboundMailFailure.TooDeep));
            Assert.That(() => InboundMailReader.Read(Message(4), limits), Throws.Nothing);
        });
    }

    [Test]
    public void TooManyHeaderLines_IsRefused()
    {
        var headers = Enumerable.Range(0, 100).Select(i => $"X-Filler-{i}: x").ToArray();
        var raw = Simple(extraHeaders: headers);

        Assert.That(Category(() => InboundMailReader.Read(raw, Limits with { MaxHeaders = 50 })), Is.EqualTo(InboundMailFailure.TooManyHeaders));
    }

    [Test]
    public void AHeaderLongerThanTheLimit_IsRefused_AsUnparsable()
    {
        var raw = Simple(extraHeaders: ["X-Long: " + new string('a', 5_000)]);

        Assert.That(Category(() => InboundMailReader.Read(raw, Limits with { MaxHeaderLength = 1_024 })), Is.EqualTo(InboundMailFailure.Unparsable));
    }

    [Test]
    public void NoMessageAtAll_IsUnparsable()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Category(() => InboundMailReader.Read([], Limits)), Is.EqualTo(InboundMailFailure.Unparsable));
            Assert.That(Category(() => InboundMailReader.Read(Eml("\0\0\0\0"), Limits)), Is.EqualTo(InboundMailFailure.Unparsable));
        });
    }

    [Test]
    public void TheCategory_NeverQuotesTheMessage()
    {
        var raw = Simple(extraHeaders: ["X-Long: SECRET-" + new string('a', 5_000)]);

        var exception = Assert.Throws<InboundMailRejectedException>(() => InboundMailReader.Read(raw, Limits with { MaxHeaderLength = 1_024 }));

        Assert.That(exception!.Message, Does.Not.Contain("SECRET"));
    }

    // The message is parsed into memory: nothing needs the stream or the bytes afterwards (D-094, the verifier may read on after its timeout).
    [Test]
    public void TheParsedMessage_NeedsNoStream_AndSurvivesTheBytesBeingOverwritten()
    {
        var raw = Multipart("mixed", [TextPart("plain", "Obsah"), FilePart("application/pdf", "a.pdf", Encoding.ASCII.GetBytes("pdf content"))]);

        var message = InboundMailReader.Read(raw, Limits);
        Array.Clear(raw);

        using var output = new MemoryStream();
        InboundMimeParts.WriteDecodedTo(InboundMimeParts.Enumerate(message).Last(), output);
        Assert.That(Encoding.ASCII.GetString(output.ToArray()), Is.EqualTo("pdf content"));
    }

    // The reader uses its own parser subclass, memory storage and cloned options; a signed message must verify through it as it does through
    // MimeMessage.Load, or every message would show as tampered with.
    [Test]
    public async Task ADkimSignedMessage_ReadByTheReader_StillVerifies()
    {
        var dns = new FakeDnsResolver()
            .Txt(DkimTestMail.KeyName("s1", "example.test"), DkimTestMail.KeyRecord)
            .Txt("_dmarc.example.test", "v=DMARC1; p=reject");
        var verifier = new SenderVerifier(
            Options.Create(new MailVerificationSettings()), new Lazy<ISpfChecker>(new FakeSpfChecker()), new Lazy<IDnsResolver>(dns),
            new FakeTimeProvider(), NullLogger<SenderVerifier>.Instance);
        var raw = Encoding.UTF8.GetBytes(DkimTestMail.Signed());

        var result = await verifier.VerifyAsync(InboundMailReader.Read(raw, Limits), envelope: null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Verified));
            Assert.That(result.Dkim, Is.EqualTo(new[] { new DkimCheck("example.test", "s1", DkimOutcome.Pass) }));
        });
    }
}

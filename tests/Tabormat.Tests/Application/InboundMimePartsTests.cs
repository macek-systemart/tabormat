using System.Text;
using MimeKit;
using Tabormat.Application.Services.InboundMail;
using static Tabormat.Tests.TestDoubles.InboundMailTestData;

namespace Tabormat.Tests.Application;

/// <summary>
/// The index of a part of a stored message (E2c, D-096): <c>InboundEmailAttachment.PartIndex</c> is written by the processor and used by
/// E3 to find the part again in the raw message, so the order of the parts must be fixed and the same after every read.
/// </summary>
[TestFixture]
public class InboundMimePartsTests
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF content of the file");
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 9, 8, 7];

    // multipart/mixed [ multipart/alternative [ plain, html ], pdf, multipart/related [ html, png ], message/rfc822 ]
    private static byte[] Nested() =>
        Eml([
            "From: a@example.test",
            "Subject: Vnořené",
            "MIME-Version: 1.0",
            "Content-Type: multipart/mixed; boundary=\"outer\"",
            "",
            "--outer",
            "Content-Type: multipart/alternative; boundary=\"alt\"",
            "",
            "--alt",
            .. TextPart("plain", "prostý"),
            "--alt",
            .. TextPart("html", "<p>html</p>"),
            "--alt--",
            "--outer",
            .. FilePart("application/pdf", "a.pdf", Pdf),
            "--outer",
            "Content-Type: multipart/related; boundary=\"rel\"",
            "",
            "--rel",
            .. TextPart("html", "<p>související</p>"),
            "--rel",
            .. FilePart("image/png", "b.png", Png, "inline", "b@x.test"),
            "--rel--",
            "--outer",
            "Content-Type: message/rfc822",
            "Content-Disposition: attachment; filename=\"c.eml\"",
            "",
            "From: inner@example.test",
            "",
            "uvnitř",
            "--outer--",
        ]);

    [Test]
    public void Enumerate_GivesTheLeavesDepthFirst_InTheOrderOfTheMessage()
    {
        var message = InboundMailReader.Read(Nested(), Limits);

        var types = InboundMimeParts.Enumerate(message).Select(part => part.ContentType.MimeType).ToList();

        Assert.That(types, Is.EqualTo(new[] { "text/plain", "text/html", "application/pdf", "text/html", "image/png", "message/rfc822" }));
    }

    // The same order MimeKit's BodyParts has; the walk is our own so that a change there cannot move a stored index, and this keeps them equal today.
    [Test]
    public void Enumerate_IsTheOrderOfBodyParts()
    {
        var message = InboundMailReader.Read(Nested(), Limits);

        Assert.That(InboundMimeParts.Enumerate(message).ToList(), Is.EqualTo(message.BodyParts.ToList()).Using<MimeEntity>(ReferenceEquals));
    }

    [Test]
    public void FindPart_GivesThePartAtTheIndex_OrNull()
    {
        var message = InboundMailReader.Read(Nested(), Limits);

        Assert.Multiple(() =>
        {
            Assert.That(InboundMimeParts.FindPart(message, 0)!.ContentType.MimeType, Is.EqualTo("text/plain"));
            Assert.That(InboundMimeParts.FindPart(message, 2)!.ContentType.MimeType, Is.EqualTo("application/pdf"));
            Assert.That(InboundMimeParts.FindPart(message, 5)!.ContentType.MimeType, Is.EqualTo("message/rfc822"));
            Assert.That(InboundMimeParts.FindPart(message, 6), Is.Null);
            Assert.That(InboundMimeParts.FindPart(message, -1), Is.Null);
            Assert.That(InboundMimeParts.FindPart(message, int.MaxValue), Is.Null);
        });
    }

    // What the processor stores and what E3 reads: the index of an attachment finds the same part in a fresh read of the raw message.
    [Test]
    public void ThePartIndexOfAnAttachment_FindsTheSamePart_InAFreshReadOfTheRawMessage()
    {
        var raw = Nested();
        var mail = InboundMailParser.Parse(InboundMailReader.Read(raw, Limits), Limits);

        var again = InboundMailReader.Read(raw, Limits);

        // The second html (in the multipart/related) is not the body, which is the first one: it is kept as an attachment, not lost.
        Assert.That(mail.Attachments.Select(a => a.FileName), Is.EqualTo(new[] { "a.pdf", "priloha-2.html", "b.png", "c.eml" }));
        foreach (var attachment in mail.Attachments)
        {
            var part = InboundMimeParts.FindPart(again, attachment.PartIndex);
            Assert.That(part, Is.Not.Null, attachment.FileName);
            Assert.That(part!.ContentType.MimeType, Is.EqualTo(attachment.ContentType), attachment.FileName);
            Assert.That(InboundMimeParts.DecodedSize(part), Is.EqualTo(attachment.Size), attachment.FileName);
        }
    }

    [Test]
    public void WriteDecodedTo_WritesTheContentOfAFile_AndTheWholeMessageOfAnAttachedOne()
    {
        var message = InboundMailReader.Read(Nested(), Limits);

        using var file = new MemoryStream();
        InboundMimeParts.WriteDecodedTo(InboundMimeParts.FindPart(message, 2)!, file);
        using var attached = new MemoryStream();
        InboundMimeParts.WriteDecodedTo(InboundMimeParts.FindPart(message, 5)!, attached);

        Assert.Multiple(() =>
        {
            Assert.That(file.ToArray(), Is.EqualTo(Pdf), "base64 is decoded");
            Assert.That(Encoding.UTF8.GetString(attached.ToArray()), Does.Contain("inner@example.test").And.Contain("uvnitř"));
        });
    }

    [Test]
    public void Enumerate_OfAMessageWithoutABody_IsEmpty()
    {
        Assert.That(InboundMimeParts.Enumerate(new MimeMessage()), Is.Empty);
    }

    [Test]
    public void Enumerate_OfAVeryDeepTree_NeedsNoRecursion()
    {
        var message = new MimeMessage();
        Multipart outer = new Multipart("mixed");
        message.Body = outer;
        for (var depth = 0; depth < 20_000; depth++)
        {
            var inner = new Multipart("mixed");
            outer.Add(inner);
            outer = inner;
        }

        outer.Add(new TextPart("plain") { Text = "dno" });

        Assert.That(InboundMimeParts.Enumerate(message).Count(), Is.EqualTo(1));
    }
}

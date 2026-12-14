using System.Text;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Tests.TestDoubles;
using static Tabormat.Tests.TestDoubles.InboundMailTestData;

namespace Tabormat.Tests.Application;

/// <summary>
/// What is read of a stored inbound message (E2c, D-096): the headers, the text, the attachments. The messages are raw text read through
/// <see cref="InboundMailReader"/>, as the processor does, so the charsets and the limits are those of production.
/// </summary>
[TestFixture]
public class InboundMailParserTests
{
    private static ParsedInboundMail Parse(byte[] raw, InboundMailLimits? limits = null)
    {
        limits ??= Limits;
        return InboundMailParser.Parse(InboundMailReader.Read(raw, limits), limits);
    }

    [Test]
    public void Headers_OfAPersonalMessage_AreRead()
    {
        var mail = Parse(Eml(
            "From: \"Nováková, Jana\" <Jana@Example.test>",
            "To: kancelar@example.test, \"Vedoucí\" <vedouci@example.test>",
            "Cc: kopie@example.test",
            "Reply-To: odpoved@example.test",
            "Subject: Dotaz na tábor",
            "Date: Wed, 02 Dec 2026 10:30:00 +0100",
            "Message-ID: <abc.123@mail.example.test>",
            "In-Reply-To: <parent-1@mail.example.test>",
            "References: <root-1@mail.example.test> <parent-1@mail.example.test>",
            "MIME-Version: 1.0",
            "Content-Type: text/plain; charset=utf-8",
            "",
            "Dobrý den"));

        Assert.Multiple(() =>
        {
            Assert.That(mail.MessageId, Is.EqualTo("abc.123@mail.example.test"));
            Assert.That(mail.InReplyTo, Is.EqualTo("parent-1@mail.example.test"));
            Assert.That(mail.References, Is.EqualTo("root-1@mail.example.test parent-1@mail.example.test"));
            Assert.That(mail.InReplyToIds, Is.EqualTo(new[] { "parent-1@mail.example.test" }));
            Assert.That(mail.ReferenceIds, Is.EqualTo(new[] { "parent-1@mail.example.test", "root-1@mail.example.test" }), "newest first");
            Assert.That(mail.FromAddress, Is.EqualTo("Jana@Example.test"), "the case of the sender is kept");
            Assert.That(mail.FromName, Is.EqualTo("Nováková, Jana"));
            Assert.That(mail.To, Does.Contain("kancelar@example.test").And.Contain("vedouci@example.test"));
            Assert.That(mail.Cc, Is.EqualTo("kopie@example.test"));
            Assert.That(mail.ReplyTo, Is.EqualTo("odpoved@example.test"));
            Assert.That(mail.Subject, Is.EqualTo("Dotaz na tábor"));
            Assert.That(mail.SentDate, Is.EqualTo(new DateTime(2026, 12, 2, 9, 30, 0, DateTimeKind.Utc)));
            Assert.That(mail.SentDate!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(mail.TextBody.TrimEnd(), Is.EqualTo("Dobrý den"));
            Assert.That(mail.HtmlBody, Is.Empty);
            Assert.That(mail.Attachments, Is.Empty);
        });
    }

    [Test]
    public void Headers_MissingOnes_AreEmptyAndNothingThrows()
    {
        var mail = Parse(Eml(
            "Subject: Bez odesílatele",
            "",
            "text"));

        Assert.Multiple(() =>
        {
            Assert.That(mail.FromAddress, Is.Empty);
            Assert.That(mail.FromName, Is.Empty);
            Assert.That(mail.MessageId, Is.Null);
            Assert.That(mail.InReplyTo, Is.Null);
            Assert.That(mail.References, Is.Empty);
            Assert.That(mail.To, Is.Empty);
            Assert.That(mail.ReplyTo, Is.Null);
            Assert.That(mail.SentDate, Is.Null);
        });
    }

    [Test]
    public void Date_ThatIsNotADate_IsNull()
    {
        var mail = Parse(Eml("From: a@example.test", "Date: not a date at all", "Message-ID: <d@x.test>", "", "text"));

        Assert.That(mail.SentDate, Is.Null);
    }

    // MimeKit 5 takes almost anything for a Message-Id ("not a valid id" becomes "notavalidid"); what is stored must be an identifier.
    [TestCase("<not a valid id>")]
    [TestCase("no-at-sign")]
    [TestCase("<@nothing.test>")]
    public void MessageId_ThatIsNoIdentifier_IsNull(string header)
    {
        var mail = Parse(Simple(messageId: header));

        Assert.That(mail.MessageId, Is.Null);
    }

    [Test]
    public void MessageId_LongerThanTheColumn_IsNull()
    {
        var mail = Parse(Simple(messageId: "<" + new string('a', 190) + "@" + new string('b', 300) + ".test>"));

        Assert.That(mail.MessageId, Is.Null, "the e-mail is then told apart by the hash of its bytes");
    }

    [Test]
    public void References_OfALongThread_KeepTheLastOnes_NewestFirst()
    {
        var ids = Enumerable.Range(1, InboundMailParser.MaxThreadIds + 50).Select(i => $"<m{i}@x.test>").ToArray();

        var mail = Parse(Simple(extraHeaders: [$"References: {string.Join(' ', ids)}"]));

        Assert.Multiple(() =>
        {
            Assert.That(mail.ReferenceIds, Has.Count.EqualTo(InboundMailParser.MaxThreadIds));
            Assert.That(mail.ReferenceIds[0], Is.EqualTo($"m{InboundMailParser.MaxThreadIds + 50}@x.test"));
            Assert.That(mail.References, Does.EndWith($"m{InboundMailParser.MaxThreadIds + 50}@x.test"));
            Assert.That(mail.References, Does.Not.Contain("<"));
        });
    }

    [Test]
    public void Subject_EncodedWord_IsDecoded_AndIsOneLine()
    {
        var mail = Parse(Simple(subject: "=?UTF-8?Q?Dotaz_na_t=C3=A1bor?="));

        Assert.That(mail.Subject, Is.EqualTo("Dotaz na tábor"));
    }

    [Test]
    public void Subject_WithAControlCharacter_BecomesOneCleanLine()
    {
        var mail = Parse(Simple(subject: "=?UTF-8?Q?a=0Ab=09c=00d?="));

        Assert.Multiple(() =>
        {
            Assert.That(mail.Subject, Does.StartWith("a").And.EndWith("d"));
            Assert.That(mail.Subject, Does.Not.Match(@"\p{Cc}"), "no line break, tab or NUL is left in a subject");
        });
    }

    // Without the code pages provider .NET decodes windows-1250 and ISO-8859-2 as Latin-1: wrong letters and no error.
    [TestCase("windows-1250", "P=F8=EDli=9A =9Elu=9Dou=E8k=FD k=F9=F2")]
    [TestCase("iso-8859-2", "P=F8=EDli=B9 =BElu=BBou=E8k=FD k=F9=F2")]
    public void Text_InACentralEuropeanCharset_IsDecoded(string charset, string quotedPrintable)
    {
        var mail = Parse(Eml(
            "From: a@example.test",
            "Message-ID: <cs@x.test>",
            "MIME-Version: 1.0",
            $"Content-Type: text/plain; charset={charset}",
            "Content-Transfer-Encoding: quoted-printable",
            "",
            quotedPrintable));

        Assert.That(mail.TextBody.TrimEnd(), Is.EqualTo("Příliš žluťoučký kůň"));
    }

    [Test]
    public void Text_WithNulAndAnUnpairedSurrogate_IsFitForTheDatabase()
    {
        // =00 is NUL; =ED=A0=80 is the UTF-8 form of a lone high surrogate, which a decoder turns into U+FFFD or keeps.
        var mail = Parse(Eml(
            "From: a@example.test",
            "Message-ID: <nul@x.test>",
            "MIME-Version: 1.0",
            "Content-Type: text/plain; charset=utf-8",
            "Content-Transfer-Encoding: quoted-printable",
            "",
            "a=00b=ED=A0=80c"));

        Assert.Multiple(() =>
        {
            Assert.That(mail.TextBody, Does.Not.Contain('\0'));
            Assert.That(mail.TextBody, Does.StartWith("ab"));
            Assert.That(mail.TextBody.Any(char.IsSurrogate), Is.False);
        });
    }

    [Test]
    public void Html_OnlyMessage_GivesTextFromTheHtml_AndKeepsTheHtml()
    {
        var mail = Parse(Multipart("alternative", [TextPart("html", "<html><head><style>p{color:red}</style></head><body><p>Dobrý <b>den</b></p><script>alert(1)</script><p>Druhý odstavec</p></body></html>")]));

        Assert.Multiple(() =>
        {
            Assert.That(mail.TextBody, Does.Contain("Dobrý den").And.Contain("Druhý odstavec"));
            Assert.That(mail.TextBody, Does.Not.Contain("<").And.Not.Contain("alert").And.Not.Contain("color"));
            Assert.That(mail.HtmlBody, Does.Contain("<b>den</b>"));
        });
    }

    [Test]
    public void Alternative_PlainAndHtml_KeepsBoth_AndTheTextIsThePlainOne()
    {
        var mail = Parse(Multipart("alternative", [TextPart("plain", "Prostý text"), TextPart("html", "<p>HTML text</p>")]));

        Assert.Multiple(() =>
        {
            Assert.That(mail.TextBody.TrimEnd(), Is.EqualTo("Prostý text"));
            Assert.That(mail.HtmlBody, Does.Contain("HTML text"));
            Assert.That(mail.Attachments, Is.Empty, "the two bodies are not attachments");
        });
    }

    [Test]
    public void Text_LongerThanTheLimit_IsCut_AndSaysSo()
    {
        var limits = Limits with { MaxTextChars = 1_000 };

        var mail = Parse(Simple(body: new string('x', 5_000)), limits);

        Assert.Multiple(() =>
        {
            Assert.That(mail.TextBody, Does.EndWith(InboundMailParser.TruncationNote));
            Assert.That(mail.TextBody.Length, Is.EqualTo(1_000 + InboundMailParser.TruncationNote.Length));
        });
    }

    [Test]
    public void Text_ExactlyTheLimit_IsNotCut()
    {
        var limits = Limits with { MaxTextChars = 1_000 };

        var mail = Parse(Simple(body: new string('x', 998)), limits);

        Assert.That(mail.TextBody, Does.Not.Contain("zkrácena"));
    }

    [Test]
    public void Html_LongerThanTheLimit_IsNotStored_ButTheTextIsStillMadeFromIt()
    {
        var limits = Limits with { MaxHtmlChars = 2_000 };
        var html = "<p>Začátek zprávy</p>" + string.Concat(Enumerable.Repeat("<p>řádek</p>", 500));

        var mail = Parse(Multipart("alternative", [TextPart("html", html)]), limits);

        Assert.Multiple(() =>
        {
            Assert.That(mail.HtmlBody, Is.Empty, "a cut HTML is no HTML");
            Assert.That(mail.TextBody, Does.StartWith("Začátek zprávy"));
            Assert.That(mail.TextBody, Does.EndWith(InboundMailParser.TruncationNote));
        });
    }

    [Test]
    public void Attachment_OfAMultipartMixed_HasItsMetadata()
    {
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.4 content of a file that is longer than a line of base64 .........................");

        var mail = Parse(Multipart("mixed", [TextPart("plain", "V příloze je přihláška."), FilePart("application/pdf", "Přihláška 2026.pdf", pdf)]));

        Assert.That(mail.Attachments, Has.Count.EqualTo(1));
        var attachment = mail.Attachments[0];
        Assert.Multiple(() =>
        {
            Assert.That(attachment.FileName, Is.EqualTo("Přihláška 2026.pdf"));
            Assert.That(attachment.ContentType, Is.EqualTo("application/pdf"));
            Assert.That(attachment.Size, Is.EqualTo(pdf.Length), "the decoded size, not the size of the base64 text");
            Assert.That(attachment.PartIndex, Is.EqualTo(1));
            Assert.That(attachment.IsInline, Is.False);
            Assert.That(attachment.ContentId, Is.Null);
            Assert.That(mail.TextBody.TrimEnd(), Is.EqualTo("V příloze je přihláška."));
        });
    }

    [Test]
    public void Attachment_InlineImageWithAContentId_IsInline_AndAnImageWithoutOneIsNot()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };

        var mail = Parse(Multipart("related",
        [
            TextPart("html", "<p>Podpis <img src=\"cid:logo@x.test\"></p>"),
            FilePart("image/png", "logo.png", png, "inline", "logo@x.test"),
            FilePart("image/png", "foto.png", png, "inline"),
        ]));

        Assert.That(mail.Attachments, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(mail.Attachments[0].ContentId, Is.EqualTo("logo@x.test"), "without the angle brackets");
            Assert.That(mail.Attachments[0].IsInline, Is.True);
            Assert.That(mail.Attachments[1].ContentId, Is.Null);
            Assert.That(mail.Attachments[1].IsInline, Is.False, "an inline part nothing refers to is just a file");
        });
    }

    [Test]
    public void Attachment_ATextFile_IsAnAttachment_NotTheBody()
    {
        var mail = Parse(Multipart("mixed",
        [
            TextPart("plain", "Skutečný text zprávy"),
            FilePart("text/plain", "poznamky.txt", Encoding.UTF8.GetBytes("poznámky"), "attachment"),
            FilePart("text/calendar", "termin.ics", Encoding.UTF8.GetBytes("BEGIN:VCALENDAR"), "attachment"),
        ]));

        Assert.Multiple(() =>
        {
            Assert.That(mail.TextBody.TrimEnd(), Is.EqualTo("Skutečný text zprávy"));
            Assert.That(mail.Attachments.Select(a => a.FileName), Is.EqualTo(new[] { "poznamky.txt", "termin.ics" }));
        });
    }

    [Test]
    public void Attachment_WithAHostileName_IsGivenASafeOne()
    {
        var mail = Parse(Multipart("mixed",
        [
            TextPart("plain", "text"),
            FilePart("application/octet-stream", "../../etc/cron.d/evil.sh", [1, 2, 3]),
            FilePart("application/octet-stream", "CON.txt", [1, 2, 3]),
        ]));

        Assert.Multiple(() =>
        {
            Assert.That(mail.Attachments[0].FileName, Is.EqualTo("evil.sh"));
            Assert.That(mail.Attachments[1].FileName, Is.EqualTo("_CON.txt"));
        });
    }

    // An attached message is one leaf: it is downloaded as a .eml and what is inside it is not walked (no body, no attachments of its own).
    [Test]
    public void Attachment_AnAttachedMessage_IsOneAttachment_AndItsContentIsNotTheBody()
    {
        var inner = string.Join("\r\n",
            "From: someone@example.test",
            "Subject: Přeposlaná zpráva",
            "MIME-Version: 1.0",
            "Content-Type: multipart/mixed; boundary=\"inner\"",
            "",
            "--inner",
            "Content-Type: text/plain; charset=utf-8",
            "",
            "text uvnitř přeposlané zprávy",
            "--inner",
            "Content-Type: application/pdf; name=\"vnitrni.pdf\"",
            "Content-Disposition: attachment; filename=\"vnitrni.pdf\"",
            "Content-Transfer-Encoding: base64",
            "",
            "AQID",
            "--inner--");

        var mail = Parse(Multipart("mixed",
        [
            TextPart("plain", "Přeposílám."),
            ["Content-Type: message/rfc822", "Content-Disposition: attachment; filename=\"zprava.eml\"", string.Empty, inner],
        ]));

        Assert.Multiple(() =>
        {
            Assert.That(mail.TextBody.TrimEnd(), Is.EqualTo("Přeposílám."));
            Assert.That(mail.Attachments, Has.Count.EqualTo(1));
            Assert.That(mail.Attachments[0].ContentType, Is.EqualTo("message/rfc822"));
            Assert.That(mail.Attachments[0].FileName, Is.EqualTo("zprava.eml"));
            Assert.That(mail.Attachments[0].Size, Is.GreaterThan(0));
        });
    }

    [Test]
    public void ASecondTextPart_IsNotTheBody_ButAnAttachment_SoNoTextIsLost()
    {
        var mail = Parse(Multipart("mixed",
        [
            TextPart("plain", "první"),
            TextPart("plain", "druhý"),
        ]));

        Assert.Multiple(() =>
        {
            Assert.That(mail.TextBody.TrimEnd(), Is.EqualTo("první"));
            Assert.That(mail.Attachments, Has.Count.EqualTo(1));
            Assert.That(mail.Attachments[0].FileName, Is.EqualTo("priloha-1.txt"));
            Assert.That(mail.Attachments[0].ContentType, Is.EqualTo("text/plain"));
        });
    }

    [Test]
    public void Attachment_WithoutAName_GetsOneFromItsType()
    {
        var mail = Parse(Multipart("mixed",
        [
            TextPart("plain", "text"),
            ["Content-Type: application/pdf", "Content-Transfer-Encoding: base64", string.Empty, "AQID"],
        ]));

        Assert.That(mail.Attachments[0].FileName, Is.EqualTo("priloha-1.pdf"));
    }

    [Test]
    public void LoopHeader_OnTheMessage_IsFound_ButNotOneOnAnAttachedMessage()
    {
        var onMessage = Parse(Simple(extraHeaders: ["X-Tabormat-Notification: mailbox"]));
        var loop = Parse(Simple(extraHeaders: ["X-Tabormat-Loop: 1"]));
        var forwarded = Parse(Multipart("mixed",
        [
            TextPart("plain", "Přeposílám upozornění."),
            ["Content-Type: message/rfc822", string.Empty, "From: noreply@tabormat.test", "X-Tabormat-Notification: mailbox", string.Empty, "text"],
        ]));

        Assert.Multiple(() =>
        {
            Assert.That(onMessage.HasLoopHeader, Is.True);
            Assert.That(loop.HasLoopHeader, Is.True);
            Assert.That(forwarded.HasLoopHeader, Is.False, "a forwarded notification is a mail like any other");
        });
    }

    [Test]
    public void AutomaticHeaders_AreRead()
    {
        var mail = Parse(Simple(extraHeaders: ["Auto-Submitted: auto-replied", "Precedence: bulk"]));
        var report = Parse(Multipart("report; report-type=delivery-status", [TextPart("plain", "Nedoručeno")]));

        Assert.Multiple(() =>
        {
            Assert.That(mail.AutoSubmitted, Is.EqualTo("auto-replied"));
            Assert.That(mail.Precedence, Is.EqualTo("bulk"));
            Assert.That(report.IsReport, Is.True);
            Assert.That(report.AutoSubmitted, Is.Null);
        });
    }

    [Test]
    public void EveryString_IsWithinTheColumnOfItsField()
    {
        var mail = Parse(Simple(
            subject: new string('s', 5_000),
            from: "\"" + new string('n', 2_000) + "\" <jana@example.test>"));

        Assert.Multiple(() =>
        {
            Assert.That(mail.Subject.Length, Is.LessThanOrEqualTo(1_000));
            Assert.That(mail.FromName.Length, Is.LessThanOrEqualTo(255));
            Assert.That(mail.FromAddress.Length, Is.LessThanOrEqualTo(320));
        });
    }
}

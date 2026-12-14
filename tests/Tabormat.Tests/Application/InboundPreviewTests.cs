using System.Diagnostics;
using Tabormat.Application.Services.InboundMail;
using static Tabormat.Tests.TestDoubles.InboundMailTestData;

namespace Tabormat.Tests.Application;

/// <summary>The preview the list of the mailbox shows under the subject (B-280, D-103): the start of the text without quotations and the signature.</summary>
[TestFixture]
// Two tests assert a one-second wall-clock limit (Stopwatch): parallel CPU load would make them fail for a wrong reason, so the fixture runs alone.
[NonParallelizable]
public class InboundPreviewTests
{
    private static string Lines(params string[] lines) => string.Join("\r\n", lines);

    [Test]
    public void ShortText_IsKeptAsItIs()
    {
        Assert.That(InboundPreview.Of("Dobrý den, ptám se na tábor."), Is.EqualTo("Dobrý den, ptám se na tábor."));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   \r\n\t\r\n  ")]
    public void EmptyBody_HasNoPreview(string? body)
    {
        Assert.That(InboundPreview.Of(body), Is.Empty);
    }

    [Test]
    public void WhiteSpace_IsCollapsedAndLinesAreJoinedWithOneSpace()
    {
        var text = Lines("  Dobrý   den,", "", "", "posílám  doklad.\t", "   Děkuji  ");

        Assert.That(InboundPreview.Of(text), Is.EqualTo("Dobrý den, posílám doklad. Děkuji"));
    }

    [Test]
    public void QuotedLines_AreSkipped_AndTheAnswerAboveTheQuotationIsWhatIsLeft()
    {
        var text = Lines(
            "Díky, přijdeme.",
            "",
            "Dne st 2. 12. 2026 v 10:00 Jana Nováková <jana@example.test> napsala:",
            "> Dobrý den,",
            "> kdy je odjezd?",
            ">> a co s sebou");

        Assert.That(InboundPreview.Of(text), Is.EqualTo("Díky, přijdeme."));
    }

    [Test]
    public void QuotedLines_AboveTheAnswer_AreSkipped_AndTheAnswerBelowIsWhatIsLeft()
    {
        var text = Lines(
            "On Wed, Dec 2, 2026 at 10:00 AM Jana Nováková <jana@example.test> wrote:",
            "> Dobrý den, kdy je odjezd?",
            "  > odsazená citace",
            "",
            "V neděli v 10:00 od školy.");

        Assert.That(InboundPreview.Of(text), Is.EqualTo("V neděli v 10:00 od školy."));
    }

    [TestCase("Dne 2. 12. 2026 Jana napsal(a):")]
    [TestCase("Dne 2. 12. 2026 Jana napsala:")]
    [TestCase("Jana Nováková <jana@example.test> napsal:")]
    [TestCase("On 2 Dec 2026, Jana wrote:")]
    public void LineThatIntroducesAQuotation_IsSkipped(string attribution)
    {
        Assert.That(InboundPreview.Of(Lines("Souhlasím.", attribution, "> původní text")), Is.EqualTo("Souhlasím."));
    }

    [Test]
    public void SentenceThatMerelyMentionsWriting_IsKept()
    {
        Assert.That(InboundPreview.Of("Jana napsala, že přijde."), Is.EqualTo("Jana napsala, že přijde."));
    }

    [TestCase("-- ")]
    [TestCase("--")]
    public void Signature_EndsThePreview(string delimiter)
    {
        var text = Lines("Posílám potvrzení.", delimiter, "Jana Nováková", "tel. 777 123 456");

        Assert.That(InboundPreview.Of(text), Is.EqualTo("Posílám potvrzení."));
    }

    [Test]
    public void BodyThatStartsWithTheSignature_HasNoPreview()
    {
        Assert.That(InboundPreview.Of(Lines("-- ", "Jana Nováková")), Is.Empty);
    }

    [Test]
    public void DashesThatAreNotASignature_AreText()
    {
        Assert.That(InboundPreview.Of(Lines("--- seznam ---", "-- poznámka")), Is.EqualTo("--- seznam --- -- poznámka"));
    }

    [TestCase("-----Original Message-----")]
    [TestCase("-----Původní zpráva-----")]
    [TestCase("------ Original Message ------")]
    public void OutlookQuotation_EndsThePreview(string separator)
    {
        var text = Lines("Přijdeme.", "", separator, "From: Jana", "Sent: Wednesday", "Dobrý den, kdy je odjezd?");

        Assert.That(InboundPreview.Of(text), Is.EqualTo("Přijdeme."));
    }

    [Test]
    public void BodyOfOnlyQuotations_HasNoPreview()
    {
        Assert.That(InboundPreview.Of(Lines("> a", ">> b", "", "> c")), Is.Empty);
    }

    [Test]
    public void LongText_IsCutAt140Characters_WithAnEllipsis()
    {
        var text = string.Concat(Enumerable.Repeat("abcdefghi ", 30)); // 300 characters

        var preview = InboundPreview.Of(text);

        Assert.Multiple(() =>
        {
            Assert.That(preview, Does.EndWith(InboundPreview.Ellipsis));
            Assert.That(preview, Has.Length.LessThanOrEqualTo(InboundPreview.MaxLength + 1));
            Assert.That(preview.TrimEnd('…'), Is.EqualTo(text[..InboundPreview.MaxLength].TrimEnd()));
        });
    }

    [Test]
    public void TextOfExactlyTheLimit_IsNotCut()
    {
        var text = new string('x', InboundPreview.MaxLength);

        Assert.That(InboundPreview.Of(text), Is.EqualTo(text));
    }

    [Test]
    public void TextOneCharacterOverTheLimit_IsCut()
    {
        var text = new string('x', InboundPreview.MaxLength + 1);

        Assert.That(InboundPreview.Of(text), Is.EqualTo(new string('x', InboundPreview.MaxLength) + InboundPreview.Ellipsis));
    }

    [Test]
    public void SurrogatePair_AtTheCut_IsNeverSplit()
    {
        // 139 letters and an emoji (two UTF-16 units: the cut at 140 would fall between them), then more text.
        var text = new string('x', InboundPreview.MaxLength - 1) + "😀" + " a další text";

        var preview = InboundPreview.Of(text);

        Assert.Multiple(() =>
        {
            Assert.That(preview, Is.EqualTo(new string('x', InboundPreview.MaxLength - 1) + InboundPreview.Ellipsis));
            Assert.That(preview.Any(char.IsSurrogate), Is.False, "no half of a pair is left");
        });
    }

    [Test]
    public void SurrogatePair_WhollyInsideTheLimit_IsKept()
    {
        var text = new string('x', InboundPreview.MaxLength - 2) + "😀" + " a další text";

        Assert.That(InboundPreview.Of(text), Does.Contain("😀").And.EndWith(InboundPreview.Ellipsis));
    }

    [Test]
    public void MegabyteOfText_IsReadOnlyAsFarAsNeeded()
    {
        var body = string.Concat(Enumerable.Repeat("Řádek textu, který se opakuje.\r\n", 40_000));
        var stopwatch = Stopwatch.StartNew();

        var preview = InboundPreview.Of(body);

        Assert.Multiple(() =>
        {
            Assert.That(preview, Does.StartWith("Řádek textu, který se opakuje. Řádek textu"));
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
        });
    }

    [Test]
    public void OneVeryLongLine_IsReadOnlyAsFarAsNeeded()
    {
        var body = new string('a', 5_000_000);
        var stopwatch = Stopwatch.StartNew();

        var preview = InboundPreview.Of(body);

        Assert.Multiple(() =>
        {
            Assert.That(preview, Is.EqualTo(new string('a', InboundPreview.MaxLength) + InboundPreview.Ellipsis));
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
        });
    }

    [Test]
    public void HtmlTagsInTheText_AreJustText_ItIsShownAsText()
    {
        // The preview is plain text and the page shows it as text: nothing here interprets markup.
        Assert.That(InboundPreview.Of("<script>alert(1)</script> Dobrý den"), Is.EqualTo("<script>alert(1)</script> Dobrý den"));
    }

    // ---- through the parser: what the processor really feeds it -----------------------------------------------------

    private static string PreviewOf(byte[] raw)
    {
        var mail = InboundMailParser.Parse(InboundMailReader.Read(raw, Limits), Limits);
        return InboundPreview.Of(mail.TextBody);
    }

    [Test]
    public void HtmlOnlyMessage_HasThePreviewOfItsTextVersion()
    {
        var preview = PreviewOf(Eml(
            "From: Jana Nováková <jana@example.test>",
            "To: kancelar@example.test",
            "Subject: Jen HTML",
            "MIME-Version: 1.0",
            "Content-Type: text/html; charset=utf-8",
            "",
            "<html><body><p>Dobrý den,</p><p>posílám <b>potvrzení</b> o bezinfekčnosti.</p><script>var x = 1;</script></body></html>"));

        Assert.Multiple(() =>
        {
            Assert.That(preview, Does.StartWith("Dobrý den,").And.Contain("potvrzení o bezinfekčnosti"));
            Assert.That(preview, Does.Not.Contain("<").And.Not.Contain("var x"), "markup and script are not in the preview");
        });
    }

    [Test]
    public void MessageWithQuotationAndSignature_HasThePreviewOfTheNewText()
    {
        var preview = PreviewOf(Simple(Lines(
            "Přijdeme v neděli.",
            "",
            "Dne st 2. 12. 2026 v 10:00 Vedoucí <vedouci@example.test> napsal(a):",
            "> Kdy přijdete?",
            "",
            "-- ",
            "Jana Nováková")));

        Assert.That(preview, Is.EqualTo("Přijdeme v neděli."));
    }

    [Test]
    public void MessageWithoutText_HasNoPreview()
    {
        Assert.That(PreviewOf(Simple(body: string.Empty)), Is.Empty);
    }
}

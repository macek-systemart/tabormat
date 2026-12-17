using NUnit.Framework;
using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

/// <summary>The quotations in the text of an e-mail: what the page of a conversation collapses and the preview skips. A mistake must never lose a text, only misplace it.</summary>
[TestFixture]
public class MailQuotationTests
{
    /// <summary>Own parts as they are, quoted ones with a mark in front: the split in one string.</summary>
    private static string Shape(string? text) => string.Join(" | ", MailQuotation.Split(text).Select(p => $"{(p.IsQuoted ? "Q:" : string.Empty)}{p.Text.Replace("\n", "/")}"));

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" \r\n \n")]
    public void NothingInTheText_HasNoParts(string? text) => Assert.That(MailQuotation.Split(text), Is.Empty);

    // A text without a quotation is shown exactly as it came, with its empty lines and its ends of lines.
    [TestCase("Dobrý den,\r\n\r\nděkuji.\r\n")]
    [TestCase("  Odsazený začátek\n\n\nkonec")]
    [TestCase("Cena > 500 Kč a < 900 Kč")]
    [TestCase("Maminka mi to napsala: přijedeme v sobotu.")]
    [TestCase("Od: zítřka platí nový program")]
    public void ATextWithoutAQuotation_IsOnePart_AsItCame(string text) =>
        Assert.That(MailQuotation.Split(text), Is.EqualTo(new[] { new MailTextPart(text, false) }));

    [TestCase("V sobotu ráno.\n\nDne 1. 12. 2026 10:00, Tábor <tabor@tabor.test> napsal(a):\n> Kdy přijedete?\n> Děkujeme.",
        "V sobotu ráno. | Q:Dne 1. 12. 2026 10:00, Tábor <tabor@tabor.test> napsal(a):/> Kdy přijedete?/> Děkujeme.", TestName = "AnswerAboveTheQuotation_Czech")]
    [TestCase("Saturday.\r\n\r\nOn Wed, Dec 2, 2026 at 10:00 AM Camp <camp@tabor.test> wrote:\r\n\r\n> When?\r\n",
        "Saturday. | Q:On Wed, Dec 2, 2026 at 10:00 AM Camp <camp@tabor.test> wrote://> When?", TestName = "AnswerAboveTheQuotation_English_CrLf_AndAnEmptyLine")]
    [TestCase("Ano.\nOn Wed, Dec 2, 2026 at 10:00 AM Letní tábor Sázava\n<tabor@tabor.test> wrote:\n> When?",
        "Ano. | Q:On Wed, Dec 2, 2026 at 10:00 AM Letní tábor Sázava/<tabor@tabor.test> wrote:/> When?", TestName = "IntroductionWrappedByTheClient")]
    [TestCase("> Kdy přijedete?\nV sobotu.\n> A co lékař?\nPošlu zítra.",
        "Q:> Kdy přijedete? | V sobotu. | Q:> A co lékař? | Pošlu zítra.", TestName = "AnswersBetweenTheQuotedLines_StayWhereTheyAre")]
    [TestCase(">> Starší\n> Novější", "Q:>> Starší/> Novější", TestName = "NestedQuotation_IsOne")]
    [TestCase("> První\n\n> Druhý", "Q:> První//> Druhý", TestName = "QuotationWithAGap_IsOne")]
    [TestCase("Věta před citací.\n> Citace", "Věta před citací. | Q:> Citace", TestName = "OwnSentenceBeforeAQuotation_IsNotAnIntroduction")]
    public void QuotedLines_AreAPart_WithTheLineThatIntroducesThem(string text, string expected) => Assert.That(Shape(text), Is.EqualTo(expected));

    [TestCase("Ano.\n\n-----Original Message-----\nFrom: tabor\n\nKdy přijedete?", "Ano. | Q:-----Original Message-----/From: tabor//Kdy přijedete?", TestName = "OriginalMessage_English")]
    [TestCase("Ano.\n-----Původní zpráva-----\nKdy?", "Ano. | Q:-----Původní zpráva-----/Kdy?", TestName = "OriginalMessage_Czech")]
    [TestCase("Ano.\n\n________________________________\nOd: Tábor <tabor@tabor.test>\nOdesláno: středa 2. prosince 2026 10:00\nKomu: Jana\nPředmět: Dotaz\n\nKdy přijedete?",
        "Ano. | Q:________________________________/Od: Tábor <tabor@tabor.test>/Odesláno: středa 2. prosince 2026 10:00/Komu: Jana/Předmět: Dotaz//Kdy přijedete?", TestName = "OutlookBlock_Czech_WithItsRule")]
    [TestCase("Yes.\n\nFrom: Camp <camp@tabor.test>\nSent: Wednesday, December 2, 2026 10:00 AM\nTo: Jana\nCc: Petr\nSubject: Question\n\nWhen?",
        "Yes. | Q:From: Camp <camp@tabor.test>/Sent: Wednesday, December 2, 2026 10:00 AM/To: Jana/Cc: Petr/Subject: Question//When?", TestName = "OutlookBlock_English")]
    [TestCase("Ano.\n\n*Od:* Tábor\n*Datum:* 2. 12. 2026\n*Předmět:* Dotaz\n\nKdy?", "Ano. | Q:*Od:* Tábor/*Datum:* 2. 12. 2026/*Předmět:* Dotaz//Kdy?", TestName = "HeaderBlock_WithBoldMadeOfStars")]
    public void TheOriginalUnderAnAnswer_IsQuotedToItsEnd(string text, string expected) => Assert.That(Shape(text), Is.EqualTo(expected));

    // The words of the block alone do not make one: "Od: …" in a sentence, a date without a subject, or a rule of a signature must not hide what the parent wrote.
    [TestCase("Od: Jana\nDěkuji za zprávu.\nPředmět: nevím")]
    [TestCase("Odjezd:\nOd: Praha\nDatum: 2. 7. 2026")]
    [TestCase("Dobrý den\n________________________________\nJana Nováková\nředitelka školy")]
    public void SomethingLikeAHeaderBlock_IsNotHidden(string text) =>
        Assert.That(MailQuotation.Split(text).Single().IsQuoted, Is.False);

    // Whatever the splitter thinks, nothing of the message is lost: the parts put together have all its words in their order.
    [Test]
    public void ThePartsTogether_HaveEveryWordOfTheText()
    {
        const string text = "Ahoj,\n\n> a\n> b\nmezi\n\n> c\nkonec\n-----Original Message-----\nOd: x\nd > e";

        var words = string.Join(' ', MailQuotation.Split(text).Select(p => p.Text)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        Assert.That(words, Is.EqualTo(text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
    }

    // Not an assertion about the collections: the message of a failed one would be the whole text, half a million characters.
    private static void AssertNotDivided(string text)
    {
        var parts = MailQuotation.Split(text);
        Assert.That(parts, Has.Count.EqualTo(1));
        Assert.That(!parts[0].IsQuoted && parts[0].Text == text, Is.True, "the text as it came");
    }

    // A hostile e-mail can be large and full of lines that almost introduce a quotation: the split must stay quick.
    [Test]
    [MaxTime(5000)]
    public void ALargeText_IsSplitQuickly()
    {
        var text = string.Concat(Enumerable.Repeat($"On {new string('a', 400)} wrot:\n{new string('-', 400)}\n> citace\n", 5000));

        AssertNotDivided(text);
    }

    // The largest text the mailbox keeps (MailProcessingSettings.MaxTextChars), made of nothing but quotations that join into one.
    [TestCase(">\n\n")]
    [TestCase("> x\n \n\n")]
    [MaxTime(5000)]
    public void ManyQuotationsWithEmptyLinesBetweenThem_AreOne_Quickly(string block)
    {
        var text = string.Concat(Enumerable.Repeat(block, 500_000 / block.Length));

        var parts = MailQuotation.Split(text);

        Assert.That(parts, Has.Count.EqualTo(1));
        Assert.That(parts[0].IsQuoted, Is.True);
        Assert.That(parts[0].Text.Count(c => c == '>'), Is.EqualTo(500_000 / block.Length), "every quoted line is there");
    }

    // Own and quoted lines in turn would be a hundred thousand parts for the page to draw: a text with so many is shown as it came.
    [TestCase("a\n>b\n")]
    [TestCase("a\n>\n")]
    [MaxTime(5000)]
    public void TooManyParts_AreNotDivided(string block)
    {
        var text = string.Concat(Enumerable.Repeat(block, 500_000 / block.Length));

        AssertNotDivided(text);
    }

    [Test]
    public void TheMostParts_AreStillDivided()
    {
        var most = string.Concat(Enumerable.Repeat("a\n>b\n", MailQuotation.MaxParts / 2));

        Assert.That(MailQuotation.Split(most), Has.Count.EqualTo(MailQuotation.MaxParts));
        Assert.That(MailQuotation.Split(most + "a"), Has.Count.EqualTo(1));
    }
}

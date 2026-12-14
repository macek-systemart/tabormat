using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

// D-054: the template of invoice numbers (text and tokens {RRRR}, {RR}, {N}..{NNNNNN}, {AKCE}) that the server renders
// and the frontend previews.
[TestFixture]
public class InvoiceNumberTemplateTests
{
    [TestCase("{RRRR}{NNNN}", 2026, 1, null, "20260001", TestName = "Render_DefaultTemplate")]
    [TestCase("{RRRR}{NNNN}", 2026, 12345, null, "202612345", TestName = "Render_SequenceWiderThanToken_IsNeverCut")]
    [TestCase("FV-{RR}-{NNN}", 2026, 7, null, "FV-26-007", TestName = "Render_TextPrefixAndShortYear")]
    [TestCase("{N}", 2026, 42, null, "42", TestName = "Render_SequenceOnly")]
    [TestCase("{NNNNNN}", 2031, 5, null, "000005", TestName = "Render_SixDigitSequence")]
    [TestCase("{AKCE}.{RRRR}.{NN}", 2026, 3, "LT", "LT.2026.03", TestName = "Render_EventCode")]
    [TestCase("FA_{RRRR}{NNNN}_X", 2027, 15, null, "FA_20270015_X", TestName = "Render_TextAroundTokens")]
    [TestCase("{RR}{NNNN}", 2005, 1, null, "050001", TestName = "Render_ShortYearKeepsLeadingZero")]
    public void Render_ProducesTheNumber(string text, int year, int sequence, string? eventCode, string expected)
    {
        var template = InvoiceNumberTemplate.Parse(text);

        Assert.That(template.Render(year, sequence, eventCode), Is.EqualTo(expected));
    }

    [Test]
    public void Default_IsPurelyNumericWithYear()
    {
        var template = InvoiceNumberTemplate.Parse(InvoiceNumberTemplate.Default);

        Assert.Multiple(() =>
        {
            Assert.That(InvoiceNumberTemplate.Default, Is.EqualTo("{RRRR}{NNNN}"));
            Assert.That(template.HasYear, Is.True);
            Assert.That(template.UsesEventCode, Is.False);
            Assert.That(template.SequenceWidth, Is.EqualTo(4));
        });
    }

    // The template a camp's own series starts from carries the event code, so its numbers differ from the organizer's.
    [Test]
    public void DefaultCamp_UsesTheEventCodeAndTheYear()
    {
        var template = InvoiceNumberTemplate.Parse(InvoiceNumberTemplate.DefaultCamp);

        Assert.Multiple(() =>
        {
            Assert.That(template.UsesEventCode, Is.True);
            Assert.That(template.HasYear, Is.True);
            Assert.That(template.Render(2026, 1, "LT"), Is.EqualTo("LT-2026-001"));
        });
    }

    // The counter starts again every year only when the template has a year (D-054 bod 4).
    [TestCase("{RRRR}{NNNN}", true)]
    [TestCase("{RR}-{NNN}", true)]
    [TestCase("FV{NNNNN}", false)]
    [TestCase("{AKCE}{NNN}", false)]
    public void HasYear_FollowsTheYearTokens(string text, bool hasYear) =>
        Assert.That(InvoiceNumberTemplate.Parse(text).HasYear, Is.EqualTo(hasYear));

    [Test]
    public void Parse_TrimsTheTemplate() =>
        Assert.That(InvoiceNumberTemplate.Parse("  FV{NNN} ").Text, Is.EqualTo("FV{NNN}"));

    [TestCase(null, "Zadejte šablonu čísla faktury.")]
    [TestCase("   ", "Zadejte šablonu čísla faktury.")]
    [TestCase("FV-{RRRR}", "Šablona musí obsahovat pořadové číslo: značku {N} až {NNNNNN}.")]
    [TestCase("{NNN}-{NN}", "Pořadové číslo ({N} až {NNNNNN}) smí být v šabloně jen jednou.")]
    [TestCase("{NNNNNNN}", "Neznámá značka {NNNNNNN}. Šablona zná {RRRR}, {RR}, {N} až {NNNNNN} a {AKCE}.")]
    [TestCase("{ROK}{NNN}", "Neznámá značka {ROK}. Šablona zná {RRRR}, {RR}, {N} až {NNNNNN} a {AKCE}.")]
    [TestCase("{rrrr}{NNN}", "Neznámá značka {rrrr}. Šablona zná {RRRR}, {RR}, {N} až {NNNNNN} a {AKCE}.")]
    [TestCase("FV{NNN", "Složená závorka v šabloně patří jen ke značce, například {RRRR}.")]
    [TestCase("FV}{NNN}", "Složená závorka v šabloně patří jen ke značce, například {RRRR}.")]
    [TestCase("{RR{NNN}}", "Složená závorka v šabloně patří jen ke značce, například {RRRR}.")]
    [TestCase("FV/{NNN}", "Znak „/“ v čísle faktury nejde použít. Mimo značky smí šablona obsahovat jen písmena bez diakritiky, číslice, pomlčku, podtržítko a tečku.")]
    [TestCase("FV {NNN}", "Znak „ “ v čísle faktury nejde použít. Mimo značky smí šablona obsahovat jen písmena bez diakritiky, číslice, pomlčku, podtržítko a tečku.")]
    [TestCase("Č{NNN}", "Znak „Č“ v čísle faktury nejde použít. Mimo značky smí šablona obsahovat jen písmena bez diakritiky, číslice, pomlčku, podtržítko a tečku.")]
    public void TryParse_InvalidTemplate_ExplainsWhyInCzech(string? text, string expectedError)
    {
        var parsed = InvoiceNumberTemplate.TryParse(text, out _, out var error);

        Assert.That(parsed, Is.False);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(InvoiceNumberTemplate.Validate(text), Is.EqualTo(expectedError));
    }

    // The template column holds 50 characters; the number column 100 (with an event code of up to 20 characters).
    [Test]
    public void TryParse_TemplateLongerThanItsColumn_IsRefused()
    {
        var fits = "F" + new string('X', InvoiceNumberTemplate.MaxLength - 6) + "{NNN}";
        var tooLong = "F" + fits;

        Assert.Multiple(() =>
        {
            Assert.That(fits, Has.Length.EqualTo(InvoiceNumberTemplate.MaxLength));
            Assert.That(InvoiceNumberTemplate.Validate(fits), Is.Null);
            Assert.That(InvoiceNumberTemplate.Validate(tooLong), Is.EqualTo("Šablona čísla faktury smí mít nejvýše 50 znaků."));
        });
    }

    [Test]
    public void TryParse_TemplateWhoseNumberCouldOutgrowItsColumn_IsRefused()
    {
        var sixEventCodes = string.Concat(Enumerable.Repeat("{AKCE}", 6)) + "{N}";

        Assert.That(InvoiceNumberTemplate.Validate(sixEventCodes),
            Is.EqualTo("Číslo faktury podle této šablony by mohlo mít víc než 100 znaků. Zkraťte text nebo ubírejte značky {AKCE}."));
        Assert.That(InvoiceNumberTemplate.Validate("{AKCE}{AKCE}{RRRR}{NNNNNN}"), Is.Null);
    }

    [Test]
    public void TryRender_EventCodeMissing_ReturnsTheCzechError()
    {
        var template = InvoiceNumberTemplate.Parse("{AKCE}-{NNN}");

        Assert.Multiple(() =>
        {
            Assert.That(template.UsesEventCode, Is.True);
            Assert.That(template.TryRender(2026, 1, "  ", out _, out var error), Is.False);
            Assert.That(error, Is.EqualTo(InvoiceNumberTemplate.EventCodeMissingError));
            Assert.Throws<InvalidOperationException>(() => template.Render(2026, 1));
        });
    }

    [TestCase("20260041", "{RRRR}{NNNN}", 2026, null, 41)]
    [TestCase("202612345", "{RRRR}{NNNN}", 2026, null, 12345)]
    [TestCase("20250041", "{RRRR}{NNNN}", 2026, null, null)]
    [TestCase("INV-2026-00012", "{RRRR}{NNNN}", 2026, null, null)]
    [TestCase("2026041", "{RRRR}{NNNN}", 2026, null, null)]
    [TestCase("FV-26-007", "FV-{RR}-{NNN}", 2026, null, 7)]
    [TestCase("FV-26-007", "FA-{RR}-{NNN}", 2026, null, null)]
    [TestCase("FV00012", "FV{NNNNN}", 1999, null, 12)]
    [TestCase("LT-2026-03", "{AKCE}-{RRRR}-{NN}", 2026, "LT", 3)]
    [TestCase("ZT-2026-03", "{AKCE}-{RRRR}-{NN}", 2026, "LT", null)]
    [TestCase("ZT-2026-03", "{AKCE}-{RRRR}-{NN}", 2026, null, 3)]
    [TestCase("LT26.20260004", "{AKCE}.{RRRR}{NNNN}", 2026, null, 4)]
    [TestCase("", "{RRRR}{NNNN}", 2026, null, null)]
    public void SequenceOf_ReadsTheSequenceOfANumberOfTheTemplate(string number, string text, int year, string? eventCode, int? expected) =>
        Assert.That(InvoiceNumberTemplate.Parse(text).SequenceOf(number, year, eventCode), Is.EqualTo(expected));

    // D-054 bod 5: the VS is the digits of the number when there are 1 to 10 of them.
    [TestCase("20260001", "20260001")]
    [TestCase("FV-26-007", "26007")]
    [TestCase("LT26.20260004", "2620260004")]
    [TestCase("INV-2026-00012", "202600012")]
    [TestCase("1", "1")]
    [TestCase("LT2620260004X1", null, Description = "11 digits")]
    [TestCase("FAKTURA", null, Description = "no digit")]
    [TestCase(null, null)]
    public void VariableSymbolOf_TakesTheDigitsOfTheNumber(string? number, string? expected) =>
        Assert.That(InvoiceNumberTemplate.VariableSymbolOf(number), Is.EqualTo(expected));

    [TestCase(null, null)]
    [TestCase("", null)]
    [TestCase("LT2026", null)]
    [TestCase("tabor_A-1", null)]
    [TestCase("LÉTO", "Zkratka akce smí mít nejvýše 20 znaků: písmena bez diakritiky, číslice, pomlčku a podtržítko.")]
    [TestCase("LT.26", "Zkratka akce smí mít nejvýše 20 znaků: písmena bez diakritiky, číslice, pomlčku a podtržítko.")]
    [TestCase("ABCDEFGHIJKLMNOPQRSTU", "Zkratka akce smí mít nejvýše 20 znaků: písmena bez diakritiky, číslice, pomlčku a podtržítko.")]
    public void ValidateEventCode_AllowsShortAsciiCodes(string? code, string? expectedError) =>
        Assert.That(InvoiceNumberTemplate.ValidateEventCode(code), Is.EqualTo(expectedError));

    [TestCase(null, null)]
    [TestCase("  ", null)]
    [TestCase(" LT ", "LT")]
    public void NormalizeEventCode_TrimsAndDropsEmpty(string? code, string? expected) =>
        Assert.That(InvoiceNumberTemplate.NormalizeEventCode(code), Is.EqualTo(expected));
}

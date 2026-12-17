using System.Text.Json;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// What every string of a result goes through before it leaves the server (D-114): invisible characters out, a Czech birth number typed into free text masked. The
/// cases of the birth number are the ones the rule has to get right (a valid number, a mistyped one, a phone number, a variable symbol, a bank account) and the
/// ones it admits it cannot (a nine-digit number written without a slash).
/// </summary>
[TestFixture]
public class McpTextTests
{
    private const string Mask = McpText.BirthNumberMask;

    [TestCase("Dítě má RČ 800512/0002 a alergii.", "Dítě má RČ " + Mask + " a alergii.")]
    [TestCase("rč 8005120002", "rč " + Mask)]
    [TestCase("rč 800512 / 0002", "rč " + Mask)]
    [TestCase("rč 800512 0002", "rč " + Mask)]
    [TestCase("Holka 055304/0004 (2005)", "Holka " + Mask + " (2005)")]
    [TestCase("nesmysl 990231/1234 a 990132/1234", "nesmysl " + Mask + " a " + Mask)]
    [TestCase("narozen 530101/123", "narozen " + Mask)]
    [TestCase("špatný kontrolní součet 800512/0000", "špatný kontrolní součet " + Mask)]
    [TestCase("dva: 800512/0002, 010101/0008.", "dva: " + Mask + ", " + Mask + ".")]
    public void ABirthNumber_IsMasked_AlsoWhenItIsMistypedOrSpaced(string text, string expected) =>
        Assert.That(McpText.MaskBirthNumbers(text), Is.EqualTo(expected));

    [TestCase("991399/1234", Description = "month 13: the date part is no date")]
    [TestCase("000000/0000", Description = "no date at all")]
    [TestCase("8005120000", Description = "ten digits, a date, no slash, not divisible by 11: just ten digits")]
    [TestCase("530101123", Description = "nine digits without a slash: a phone number looks the same (the documented limit)")]
    [TestCase("777123456", Description = "a phone number")]
    [TestCase("+420 777 123 456", Description = "a phone number with spaces")]
    [TestCase("777 123 456", Description = "a phone number in threes")]
    [TestCase("2026000123", Description = "a variable symbol of an invoice")]
    [TestCase("123456789/0800", Description = "a bank account")]
    [TestCase("1234567890/0800", Description = "a bank account with ten digits")]
    [TestCase("19-2000145399/0800", Description = "a bank account with a prefix")]
    [TestCase("000019-2000145399/0800", Description = "a bank account with a prefix of six digits")]
    [TestCase("123456/0800", Description = "a six-digit account (its date part is no date)")]
    [TestCase("12345 / 0800", Description = "five digits")]
    [TestCase("12345678901234", Description = "a long number")]
    [TestCase("")]
    [TestCase("Dítě je plavec a nemá žádné omezení.")]
    public void WhatIsNotABirthNumber_StaysAsItWas(string text) => Assert.That(McpText.MaskBirthNumbers(text), Is.EqualTo(text));

    [Test]
    public void AnAccountOfSixDigitsThatLooksLikeADate_IsMasked_AsTheLimitSays()
    {
        // The limit stated in the description of McpText: NNNNNN/NNNN with a valid date is read as a birth number even when it is an account and a bank code.
        Assert.That(McpText.MaskBirthNumbers("účet 250101/0100"), Is.EqualTo("účet " + Mask));
    }

    [Test]
    public void TheCharactersOfTheCategoryCf_AreRemoved_TheTagCharactersOfASmuggledInstructionIncluded()
    {
        var tags = string.Concat("ignore".Select(c => char.ConvertFromUtf32(0xE0000 + c)));
        var text = "A​b‌‍‎‏c‪‫‬‭‮d⁠⁦⁧⁨⁩e﻿­f" + tags + "g";

        Assert.That(McpText.StripInvisible(text), Is.EqualTo("Abcdefg"));
        Assert.That(McpText.Clean(text), Is.EqualTo("Abcdefg"));
    }

    [Test]
    public void VisibleCharacters_AreLeftAlone_EmojiAndCzechLettersIncluded()
    {
        const string text = "Příliš žluťoučký kůň 🐴 a „uvozovky“ – pomlčka, tabulátor\tnový\nřádek";

        Assert.That(McpText.Clean(text), Is.EqualTo(text));
        Assert.That(McpText.Clean(null), Is.EqualTo(string.Empty));
        Assert.That(McpText.Clean(string.Empty), Is.EqualTo(string.Empty));
    }

    [Test]
    public void AZeroWidthJoinerInsideAnEmoji_IsRemovedToo_TheOneThingTheCleaningBreaks()
    {
        Assert.That(McpText.Clean("👨‍👩"), Is.EqualTo("👨👩"));
    }

    [Test]
    public void ABirthNumberHiddenBehindInvisibleCharacters_IsFoundAfterTheyAreRemoved()
    {
        Assert.That(McpText.Clean("RČ 800512​/⁠0002"), Is.EqualTo("RČ " + Mask));
    }

    [TestCase("RČ 800512\uFE0F/0002", "RČ " + Mask, Description = "a variation selector")]
    [TestCase("RČ 800512 \u034F/0002", "RČ " + Mask, Description = "the combining grapheme joiner next to a space")]
    [TestCase("RČ 8005\uDB40\uDD0112/0002", "RČ " + Mask, Description = "a variation selector of the supplementary plane")]
    [TestCase("RČ 800512\u0001/0002", "RČ " + Mask, Description = "a control character")]
    [TestCase("krok 1\uFE0F\u20E3 a ❤\uFE0F 2", "krok 1\uFE0F\u20E3 a ❤\uFE0F 2", Description = "an emoji keeps its selector")]
    [TestCase("ř\u034Fš a 12\t34\n56", "ř\u034Fš a 12\t34\n56", Description = "letters and white space stay")]
    public void AnInvisibleMarkOfAnotherCategory_GoesOnlyFromANumber(string text, string expected) => Assert.That(McpText.Clean(text), Is.EqualTo(expected));

    [TestCase("rč ８００５１２/０００２", "rč " + Mask, Description = "full-width digits")]
    [TestCase("rč ٨٠٠٥١٢٠٠٠٢", "rč " + Mask, Description = "Arabic digits without a slash, the checksum read")]
    [TestCase("٠٠٠٠٠٠/٠٠٠", "٠٠٠٠٠٠/٠٠٠", Description = "no date")]
    public void TheDigitsOfAnyScript_AreRead_AndNeverBreakTheAnswer(string text, string expected) => Assert.That(McpText.Clean(text), Is.EqualTo(expected));

    [TestCase("číslo je 140503003…", "číslo je " + Mask + "…")]
    [TestCase("číslo je 1405030…", "číslo je " + Mask + "…")]
    [TestCase("číslo je 140503/00…", "číslo je " + Mask + "…")]
    [TestCase("číslo je 140503 / 0 …", "číslo je " + Mask + " …")]
    [TestCase("číslo je 142503/003…", "číslo je " + Mask + "…", Description = "a month from 2004 on, so the number had ten digits")]
    [TestCase("číslo je 530101/12…", "číslo je " + Mask + "…", Description = "nine digits, before 1954")]
    [TestCase("číslo je 14050\u200B3003…", "číslo je " + Mask + "…")]
    [TestCase("narozen 140503…", "narozen 140503…", Description = "a date alone is no number")]
    [TestCase("faktura 20260003…", "faktura 20260003…", Description = "a day 00 is no date")]
    [TestCase("volejte 777123456…", "volejte 777123456…", Description = "a phone number that is no date")]
    [TestCase("140503003… a dál", "140503003… a dál", Description = "the ellipsis does not end the text")]
    [TestCase("140503003", "140503003", Description = "nothing was cut")]
    public void ABirthNumberAPreviewWasCutIn_IsMasked(string text, string expected) => Assert.That(McpText.Clean(text), Is.EqualTo(expected));

    [Test]
    public void EveryPlaceAPreviewCanCutABirthNumberIn_LeavesAtMostTheDate()
    {
        foreach (var number in new[] { "1405030033", "140503/0033", "140503 / 0033" })
        {
            for (var before = 100; before <= InboundPreview.MaxLength; before++)
            {
                var preview = McpText.Clean(InboundPreview.Of(new string('x', before - 1) + " " + number + " a další text, který se do náhledu nevejde."));

                Assert.That(preview, Does.Not.Match("140503[ /]*[0-9]"), $"{number} after {before} characters");
            }
        }
    }

    [Test]
    public void EveryStringOfAResult_IsCleaned_NestedOnesAndTheOnesInListsToo()
    {
        var overview = new GuardiansOverview(Guid.NewGuid(),
            new GuardianContact("Jana​", "Nováková 800512/0002", Relationship.Mother, "jana@example.cz", "777123456"),
            null);
        var fields = new ApplicationCustomFields(Guid.NewGuid(),
        [
            new CustomFieldValueView(Guid.NewGuid(), "Alergie‮", CustomFieldType.ShortText, false, "Pyl, rč 800512/0002", null, null, null, ["a​b", "c"], "soubor⁦.pdf"),
        ], "notice");

        var first = Strings(McpToolResult.Ok(overview).StructuredContent!.Value).ToList();
        var second = Strings(McpToolResult.Ok(fields).StructuredContent!.Value).ToList();

        Assert.That(first, Does.Contain("Jana"));
        Assert.That(first, Does.Contain("Nováková " + Mask));
        Assert.That(first, Does.Contain("777123456"), "a phone number is not a birth number");
        Assert.That(second, Does.Contain("Alergie"));
        Assert.That(second, Does.Contain("Pyl, rč " + Mask));
        Assert.That(second, Does.Contain("ab"), "a string inside a list");
        Assert.That(second, Does.Contain("soubor.pdf"));
        Assert.That(first.Concat(second).Any(s => s.Contains('​') || s.Contains('‮') || s.Contains('⁦')), Is.False);
    }

    [Test]
    public void TheTextForClientsThatReadOnlyText_IsTheSameCleanedJson()
    {
        var result = McpToolResult.Ok(new ChildProfile(Guid.NewGuid(), "Petr​", "Novák", null, 9, Gender.Male, "česká", true));

        var text = ((ModelContextProtocol.Protocol.TextContentBlock)result.Content[0]).Text;

        Assert.That(text, Is.EqualTo(result.StructuredContent!.Value.GetRawText()));
        Assert.That(text, Does.Contain("\"Petr\"").And.Not.Contain("200B").And.Not.Contain('​'));
    }

    [Test]
    public void AnIdentifierMarkedVerbatim_IsWrittenAsItIs_WhileItsNeighboursAreCleaned()
    {
        var invoice = new InvoiceBrief(Guid.NewGuid(), "250101/0100", InvoiceStatus.Sent, 100m, 0m, 100m, "CZK​", new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), null);
        var numbering = new InvoiceNumberingView("camp", "{YY}{MM}{DD}/{NNNN}", 1, 2026, null, "800512/0002", "800512/0002", "error 800512/0002");

        var invoiceJson = McpToolResult.Ok(invoice).StructuredContent!.Value;
        var numberingJson = McpToolResult.Ok(numbering).StructuredContent!.Value;

        Assert.That(invoiceJson.GetProperty("invoiceNumber").GetString(), Is.EqualTo("250101/0100"), "an invoice number is an identifier, not a text");
        Assert.That(invoiceJson.GetProperty("currency").GetString(), Is.EqualTo("CZK"));
        Assert.That(numberingJson.GetProperty("eventCode").GetString(), Is.EqualTo("800512/0002"));
        Assert.That(numberingJson.GetProperty("nextInvoiceNumber").GetString(), Is.EqualTo("800512/0002"));
        Assert.That(numberingJson.GetProperty("nextInvoiceNumberError").GetString(), Is.EqualTo("error " + Mask), "the message is text");
    }

    [Test]
    public void TheConverters_DoNotTouchIdsDatesNumbersAndEnums()
    {
        var id = Guid.NewGuid();
        var date = new DateTime(2026, 12, 5, 8, 30, 0, DateTimeKind.Utc);
        var json = McpToolResult.Ok(new PaymentSummary(id, 1234.5m, "CZK", PaymentStatus.Paid, date, null)).StructuredContent!.Value;

        Assert.That(json.GetProperty("id").GetGuid(), Is.EqualTo(id));
        Assert.That(json.GetProperty("amount").GetDecimal(), Is.EqualTo(1234.5m));
        Assert.That(json.GetProperty("paidAt").GetDateTime(), Is.EqualTo(date));
        Assert.That(json.GetProperty("status").ValueKind, Is.AnyOf(JsonValueKind.String, JsonValueKind.Number));
        Assert.That(json.GetProperty("refundedAt").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    private static IEnumerable<string> Strings(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                yield return element.GetString()!;
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray().SelectMany(Strings))
                {
                    yield return item;
                }

                break;
            case JsonValueKind.Object:
                foreach (var item in element.EnumerateObject().SelectMany(p => Strings(p.Value)))
                {
                    yield return item;
                }

                break;
        }
    }
}

using NUnit.Framework;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>Shared Czech formatting helpers: plural forms, money and Prague timestamps.</summary>
[TestFixture]
public class FormattingHelpersTests
{
    private const char Nbsp = ' ';

    // ===== CzechPlural =====

    [TestCase(0, "chlapců")]
    [TestCase(1, "chlapec")]
    [TestCase(2, "chlapci")]
    [TestCase(4, "chlapci")]
    [TestCase(5, "chlapců")]
    [TestCase(11, "chlapců")]
    [TestCase(21, "chlapců")]
    [TestCase(22, "chlapců")]
    [TestCase(-1, "chlapec")]
    public void Select_PicksTheCzechFormForTheCount(long count, string expected)
    {
        Assert.That(CzechPlural.Select(count, "chlapec", "chlapci", "chlapců"), Is.EqualTo(expected));
    }

    [TestCase(1, "1 nová")]
    [TestCase(3, "3 nové")]
    [TestCase(5, "5 nových")]
    public void Format_PrefixesTheCount(long count, string expected)
    {
        Assert.That(CzechPlural.Format(count, "nová", "nové", "nových"), Is.EqualTo(expected));
    }

    // ===== InvoiceBatchText (bulk invoice toasts) =====

    // Regression: „Úspěšně vystaveno 1 faktur.“ – the count and the participle did not agree.
    [TestCase("vystaven", 1, "Úspěšně vystavena 1 faktura.")]
    [TestCase("vystaven", 3, "Úspěšně vystaveny 3 faktury.")]
    [TestCase("vystaven", 5, "Úspěšně vystaveno 5 faktur.")]
    [TestCase("odeslán", 2, "Úspěšně odeslány 2 faktury.")]
    [TestCase("nahrán", 1, "Úspěšně nahrána 1 faktura.")]
    public void InvoiceBatchText_AllSucceeded_AgreesWithTheCount(string stem, long succeeded, string expected)
    {
        Assert.That(InvoiceBatchText.Result(stem, succeeded, 0), Is.EqualTo(expected));
    }

    [TestCase("vystaven", 1, 1, "Vystavena 1 faktura, 1 selhala.")]
    [TestCase("odeslán", 3, 2, "Odeslány 3 faktury, 2 selhaly.")]
    [TestCase("nahrán", 0, 5, "Nahráno 0 faktur, 5 selhalo.")]
    public void InvoiceBatchText_SomeFailed_AgreesWithBothCounts(string stem, long succeeded, long failed, string expected)
    {
        Assert.That(InvoiceBatchText.Result(stem, succeeded, failed), Is.EqualTo(expected));
    }

    [Test]
    public void Format_GroupsThousandsTheCzechWay()
    {
        Assert.That(CzechPlural.Format(1234, "přihláška", "přihlášky", "přihlášek"), Is.EqualTo($"1{Nbsp}234 přihlášek"));
    }

    [Test]
    public void GenderBreakdown_UsesTheAgreeingFormForEachGender()
    {
        var text = CzechPlural.GenderBreakdown(new GenderBreakdownResponse { MaleCount = 1, FemaleCount = 3, OtherCount = 5 });

        Assert.That(text, Is.EqualTo("1 chlapec, 3 dívky, 5 jiných"));
    }

    [Test]
    public void GenderBreakdown_LeavesOutGendersWithoutChildren()
    {
        var text = CzechPlural.GenderBreakdown(new GenderBreakdownResponse { MaleCount = 0, FemaleCount = 2, OtherCount = 0 });

        Assert.That(text, Is.EqualTo("2 dívky"));
    }

    // ===== Money =====

    [Test]
    public void Format_WholeCrowns_HasNoDecimalsAndTheCrownSymbol()
    {
        Assert.That(Money.Format(4500m, "CZK"), Is.EqualTo($"4{Nbsp}500{Nbsp}Kč"));
    }

    [Test]
    public void Format_AmountWithHalere_KeepsThem()
    {
        Assert.That(Money.Format(1490.5m, "CZK"), Is.EqualTo($"1{Nbsp}490,50{Nbsp}Kč"));
    }

    [Test]
    public void FormatNumber_IsTheNumberPartOfFormat()
    {
        Assert.That(Money.FormatNumber(4500m), Is.EqualTo($"4{Nbsp}500"));
        Assert.That(Money.FormatNumber(99.9m), Is.EqualTo("99,90"));
    }

    [Test]
    public void FormatExact_AlwaysShowsHalere()
    {
        Assert.That(Money.FormatExact(4500m, "CZK"), Is.EqualTo($"4{Nbsp}500,00{Nbsp}Kč"));
    }

    [TestCase("CZK")]
    [TestCase("czk")]
    [TestCase("Kč")]
    [TestCase(null)]
    [TestCase("")]
    public void Format_NeverShowsTheIsoCodeForCrowns(string? currency)
    {
        var text = Money.Format(990m, currency);

        Assert.That(text, Is.EqualTo($"990{Nbsp}Kč"));
        Assert.That(text, Does.Not.Contain("CZK"));
    }

    [Test]
    public void Format_OtherCurrency_KeepsItsCode()
    {
        Assert.That(Money.Format(12m, "eur"), Is.EqualTo($"12{Nbsp}EUR"));
    }

    // ===== PragueTime =====

    [Test]
    public void FormatDateTime_SummerUtc_IsTwoHoursAhead()
    {
        var utc = new DateTime(2025, 6, 15, 23, 30, 0, DateTimeKind.Utc);

        Assert.That(PragueTime.FormatDateTime(utc), Is.EqualTo("16.06.2025 01:30"));
    }

    [Test]
    public void FormatDateTime_WinterUtc_IsOneHourAhead()
    {
        var utc = new DateTime(2026, 1, 10, 8, 5, 0, DateTimeKind.Utc);

        Assert.That(PragueTime.FormatDateTime(utc), Is.EqualTo("10.01.2026 09:05"));
    }

    [Test]
    public void FormatDateTime_UnspecifiedKind_IsTreatedAsUtc()
    {
        var fromApi = new DateTime(2025, 6, 15, 10, 30, 0, DateTimeKind.Unspecified);

        Assert.That(PragueTime.FormatDateTime(fromApi), Is.EqualTo("15.06.2025 12:30"));
    }

    [Test]
    public void FormatDateTime_LocalKind_IsConvertedFromTheSameInstant()
    {
        var utc = new DateTime(2025, 6, 15, 10, 30, 0, DateTimeKind.Utc);

        Assert.That(PragueTime.FormatDateTime(utc.ToLocalTime()), Is.EqualTo("15.06.2025 12:30"));
    }

    [Test]
    public void FormatDate_LateUtcEvening_IsTheNextPragueDay()
    {
        var utc = new DateTime(2025, 6, 15, 22, 30, 0, DateTimeKind.Utc);

        Assert.That(PragueTime.FormatDate(utc), Is.EqualTo("16.06.2025"));
    }
}
